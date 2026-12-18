using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;

namespace ADDoctor
{
    /// <summary>Self-contained HTML export of everything shown for an object.</summary>
    public static class HtmlReport
    {
        static string E(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        public static string Build(ObjectDetails d, AdConnection c)
        {
            StringBuilder h = new StringBuilder();
            h.Append("<!doctype html><html><head><meta charset='utf-8'><title>").Append(E(d.Name)).Append(" - AD Doctor report</title><style>")
             .Append("body{font-family:Segoe UI,Arial,sans-serif;margin:32px;color:#1b1b1b;background:#f6f6f6}h1{margin:0 0 4px}h2{margin-top:32px;font-size:18px}")
             .Append("table{border-collapse:collapse;width:100%;font-size:13px;background:#fff;border-radius:8px;overflow:hidden}th,td{border-bottom:1px solid #e5e5e5;padding:7px 10px;text-align:left;vertical-align:top}th{background:#fafafa;color:#555}")
             .Append(".Critical{background:#fde7e9}.Warning{background:#fff4ce}.Info{background:#e5f1fb}.OK{background:#dff6dd}.muted{color:#666}")
             .Append("</style></head><body>");
            h.Append("<h1>").Append(E(d.Name)).Append("</h1><p class='muted'>").Append(E(d.Kind.ToString())).Append(" &middot; ").Append(E(d.Dn))
             .Append("<br>Domain ").Append(E(c.DomainDns)).Append(" via ").Append(E(c.ConnectedDc)).Append(" &middot; generated ")
             .Append(E(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))).Append(" by ").Append(E(Environment.UserName)).Append("</p>");

            h.Append("<h2>Summary</h2><table>");
            foreach (KeyValuePair<string, string> kv in d.Summary)
                h.Append("<tr><th style='width:200px'>").Append(E(kv.Key)).Append("</th><td>").Append(E(kv.Value)).Append("</td></tr>");
            h.Append("</table>");

            h.Append("<h2>Health checks</h2><table><tr><th>Severity</th><th>Finding</th><th>Details</th><th>How to fix</th></tr>");
            foreach (Finding f in d.Findings)
                h.Append("<tr class='").Append(f.Severity).Append("'><td>").Append(E(AdDecode.SeverityText(f.Severity))).Append("</td><td>").Append(E(f.Title))
                 .Append("</td><td>").Append(E(f.Detail).Replace("\n", "<br>")).Append("</td><td>").Append(E(f.Fix)).Append("</td></tr>");
            h.Append("</table>");

            if (d.DcLogons.Count > 0)
            {
                h.Append("<h2>Logon data per domain controller</h2><table><tr><th>DC</th><th>Site</th><th>Last logon</th><th>Bad pwd count</th><th>Last bad password</th><th>Lockout time</th><th>Password last set</th><th>Status</th></tr>");
                foreach (DcLogonInfo i in d.DcLogons)
                    h.Append("<tr><td>").Append(E(i.DcName + (i.IsPdc ? " (PDC)" : ""))).Append("</td><td>").Append(E(i.Site)).Append("</td><td>").Append(E(AdDecode.Fmt(i.LastLogon)))
                     .Append("</td><td>").Append(i.BadPwdCount).Append("</td><td>").Append(E(AdDecode.Fmt(i.BadPasswordTime))).Append("</td><td>").Append(E(AdDecode.Fmt(i.LockoutTime)))
                     .Append("</td><td>").Append(E(AdDecode.Fmt(i.PwdLastSet))).Append("</td><td>").Append(E(i.Reachable ? "OK" : i.Error)).Append("</td></tr>");
                h.Append("</table>");
            }

            if (d.EffectiveGroups.Count > 0)
            {
                h.Append("<h2>Effective security groups (token)</h2><table><tr><th>Group</th><th>Type</th><th>Direct</th></tr>");
                foreach (MemberRow m in d.EffectiveGroups)
                    h.Append("<tr><td>").Append(E(m.Name)).Append("</td><td>").Append(E(m.Kind)).Append("</td><td>").Append(m.Direct ? "yes" : "nested").Append("</td></tr>");
                h.Append("</table>");
            }

            if (d.Members.Count > 0)
            {
                h.Append("<h2>Members</h2><table><tr><th>Name</th><th>Logon name</th><th>Type</th><th>Membership</th><th>Disabled</th></tr>");
                foreach (MemberRow m in d.Members)
                    h.Append("<tr><td>").Append(E(m.Name)).Append("</td><td>").Append(E(m.Sam)).Append("</td><td>").Append(E(m.Kind)).Append("</td><td>")
                     .Append(m.Direct ? "Direct" : "Nested").Append("</td><td>").Append(m.Disabled ? "yes" : "").Append("</td></tr>");
                h.Append("</table>");
            }

            if (d.AppliedGpos.Count > 0)
            {
                h.Append("<h2>Group Policy (simulated)</h2><p class='muted'>").Append(E(d.AppliedGpoNote)).Append("</p><table><tr><th>#</th><th>GPO</th><th>Linked at</th><th>Enforced</th><th>Status</th><th>WMI filter</th></tr>");
                foreach (AppliedGpo a in d.AppliedGpos)
                    h.Append("<tr class='").Append(a.Applies ? "OK" : "Warning").Append("'><td>").Append(a.Precedence).Append("</td><td>").Append(E(a.GpoName)).Append("</td><td>").Append(E(a.LinkedAt))
                     .Append("</td><td>").Append(a.Enforced ? "yes" : "").Append("</td><td>").Append(E(a.Status)).Append("</td><td>").Append(E(a.WmiFilter)).Append("</td></tr>");
                h.Append("</table>");
            }

            if (d.Kind == AdObjectKind.Computer)
            {
                // key IDs only - recovery passwords are never written to exported reports
                h.Append("<h2>BitLocker recovery keys in AD</h2>");
                if (d.BitLockerError != null) h.Append("<p class='muted'>Not readable: ").Append(E(d.BitLockerError)).Append("</p>");
                else if (d.BitLockerKeys.Count == 0) h.Append("<p class='Warning' style='padding:8px'>No recovery key escrowed in AD.</p>");
                else
                {
                    h.Append("<table><tr><th>Stored</th><th>Key ID</th><th>Password ID</th><th>Password readable</th></tr>");
                    foreach (BitLockerKey k in d.BitLockerKeys)
                        h.Append("<tr><td>").Append(E(AdDecode.Fmt(k.Created))).Append("</td><td>").Append(E(k.ShortId)).Append("</td><td>")
                         .Append(E(k.PasswordId)).Append("</td><td>").Append(k.Readable ? "yes (omitted from report)" : "no").Append("</td></tr>");
                    h.Append("</table>");
                }
            }

            if (d.Gpo != null)
            {
                h.Append("<h2>Links</h2><table><tr><th>Location</th><th>Link enabled</th><th>Enforced</th><th>Link order</th></tr>");
                foreach (GpoLink l in d.Gpo.Links)
                    h.Append("<tr><td>").Append(E(l.TargetName)).Append("</td><td>").Append(l.LinkEnabled ? "yes" : "NO").Append("</td><td>").Append(l.Enforced ? "yes" : "")
                     .Append("</td><td>").Append(l.LinkOrder).Append("</td></tr>");
                h.Append("</table><h2>Delegation / security filtering</h2><table><tr><th>Trustee</th><th>Type</th><th>Read</th><th>Apply</th><th>Edit</th></tr>");
                foreach (GpoPermission p in d.Gpo.Permissions)
                    h.Append("<tr><td>").Append(E(p.Trustee)).Append("</td><td>").Append(p.Allow ? "Allow" : "DENY").Append("</td><td>").Append(p.Read ? "yes" : "")
                     .Append("</td><td>").Append(p.Apply ? "yes" : "").Append("</td><td>").Append(p.Edit ? "yes" : "").Append("</td></tr>");
                h.Append("</table><h2>Version per DC</h2><table><tr><th>DC</th><th>AD</th><th>SYSVOL</th><th>Status</th></tr>");
                foreach (GpoDcVersion v in d.Gpo.DcVersions)
                    h.Append("<tr class='").Append(v.Match ? "OK" : "Warning").Append("'><td>").Append(E(v.Dc)).Append("</td><td>").Append(E(v.AdVersion)).Append("</td><td>")
                     .Append(E(v.SysvolVersion)).Append("</td><td>").Append(E(v.Match ? "In sync" : (v.Error ?? "MISMATCH"))).Append("</td></tr>");
                h.Append("</table>");
            }

            if (d.AttrMeta.Count > 0)
            {
                h.Append("<h2>Attribute change history (replication metadata)</h2><table><tr><th>Attribute</th><th>Last changed</th><th>On DC</th><th>Version</th></tr>");
                foreach (ReplAttrMeta m in d.AttrMeta)
                    h.Append("<tr><td>").Append(E(m.Attribute)).Append("</td><td>").Append(E(AdDecode.Fmt(m.LastChange))).Append("</td><td>").Append(E(m.OriginatingDc))
                     .Append("</td><td>").Append(m.Version).Append("</td></tr>");
                h.Append("</table>");
            }

            h.Append("<h2>All attributes</h2><table><tr><th>Attribute</th><th>Value</th></tr>");
            foreach (AttributeRow a in d.Attributes)
                h.Append("<tr><td>").Append(E(a.Name)).Append("</td><td>").Append(E(a.Value)).Append("</td></tr>");
            h.Append("</table><p class='muted' style='margin-top:28px;font-size:12px'>").Append(E(Brand.Credit)).Append("<br>").Append(E(Brand.Copyright)).Append("</p></body></html>");
            return h.ToString();
        }
    }
}
