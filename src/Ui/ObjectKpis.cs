using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>
    /// Dashboard-style KPI tiles and a donut for a single object's Overview tab.
    /// Tiles jump to the tab that explains the number.
    /// </summary>
    public static class ObjectKpis
    {
        static readonly double Stretch = double.NaN;

        static Button T(string glyph, string value, string label, string sub, Severity? sev, Action click)
        {
            return DashboardView.Tile(glyph, value, label, sub, sev, click, Stretch);
        }

        static string Days(double d)
        {
            int n = (int)Math.Floor(Math.Abs(d));
            return n.ToString(CultureInfo.CurrentCulture) + (n == 1 ? " day" : " days");
        }

        static string ShortDate(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("dd MMM yyyy", CultureInfo.CurrentCulture) : "";
        }

        public static List<Button> Tiles(ObjectDetails d, IHost host)
        {
            List<Button> t = new List<Button>();
            switch (d.Kind)
            {
                case AdObjectKind.User: UserTiles(d, host, t); break;
                case AdObjectKind.Computer: ComputerTiles(d, host, t); break;
                case AdObjectKind.Group: GroupTiles(d, host, t); break;
                case AdObjectKind.Gpo: GpoTiles(d, host, t); break;
            }
            return t;
        }

        // ------------------------------------------------------------------ shared

        static Button LastLogonTile(ObjectDetails d, IHost host)
        {
            DateTime? best = d.Row.FileTime("lastLogonTimestamp");
            string where = "replicated value";
            foreach (DcLogonInfo i in d.DcLogons)
                if (i.Reachable && i.LastLogon.HasValue && (!best.HasValue || i.LastLogon.Value > best.Value)) { best = i.LastLogon; where = "on " + i.DcName.Split('.')[0]; }
            if (!best.HasValue)
                return T(Glyph.Clock, "Never", "Last sign-in", "no logon recorded", Severity.Info, delegate { host.ShowPage("Logons & lockout"); });
            double age = (DateTime.Now - best.Value).TotalDays;
            string value = age < 1 ? "Today" : age < 2 ? "Yesterday" : Days(age) + " ago";
            Severity? sev = age > DashboardService.InactiveDays ? (Severity?)Severity.Warning : null;
            return T(Glyph.Clock, value, "Last sign-in", ShortDate(best) + "  " + where, sev, delegate { host.ShowPage("Logons & lockout"); });
        }

        static Button GroupsTile(ObjectDetails d, IHost host)
        {
            int direct = 0;
            foreach (MemberRow m in d.EffectiveGroups) if (m.Direct) direct++;
            return T(Glyph.Group, d.EffectiveGroups.Count.ToString(CultureInfo.CurrentCulture), "Security groups",
                direct + " direct, " + (d.EffectiveGroups.Count - direct) + " nested", null, delegate { host.ShowPage("Member of"); });
        }

        // ------------------------------------------------------------------ users

        static void UserTiles(ObjectDetails d, IHost host, List<Button> t)
        {
            AdRow r = d.Row;
            t.Add(LastLogonTile(d, host));

            int uac = r.Int("userAccountControl");
            int cuac = r.Int("msDS-User-Account-Control-Computed");
            DateTime? exp = r.FileTime("msDS-UserPasswordExpiryTimeComputed");
            Action toOverview = null;   // password details are already on this (Overview) tab
            if ((uac & 0x10000) != 0)
                t.Add(T(Glyph.Key, "Never", "Password expiry", "set to never expire", Severity.Warning, toOverview));
            else if (r.Has("pwdLastSet") && r.Long("pwdLastSet") == 0)
                t.Add(T(Glyph.Key, "Change", "Password", "must change at next logon", Severity.Warning, toOverview));
            else if ((cuac & 0x800000) != 0)
                t.Add(T(Glyph.Key, "Expired", "Password", "since " + ShortDate(exp), Severity.Critical, toOverview));
            else if (exp.HasValue)
            {
                double left = (exp.Value - DateTime.Now).TotalDays;
                t.Add(T(Glyph.Key, Days(left), "Until password expires", "on " + ShortDate(exp), left < 7 ? (Severity?)Severity.Warning : Severity.OK, toOverview));
            }
            else
                t.Add(T(Glyph.Key, "OK", "Password", "no expiry computed", null, toOverview));

            int bad = 0;
            bool fromPdc = false;
            foreach (DcLogonInfo i in d.DcLogons)
            {
                if (!i.Reachable) continue;
                if (i.IsPdc) { bad = i.BadPwdCount; fromPdc = true; break; }
                bad = Math.Max(bad, i.BadPwdCount);
            }
            int threshold = host.Conn != null ? host.Conn.Policy.LockoutThreshold : 0;
            string value = bad.ToString(CultureInfo.CurrentCulture) + (threshold > 0 ? " / " + threshold : "");
            Severity sev = d.LockedOut ? Severity.Critical : bad > 0 ? Severity.Warning : Severity.OK;
            t.Add(T(d.LockedOut ? Glyph.Lock : Glyph.Unlock, value, d.LockedOut ? "Locked out" : "Bad passwords",
                d.LockedOut ? "unlock, then find the source" : (fromPdc ? "counted on the PDC" : "highest on any DC"), sev,
                delegate { host.ShowPage("Logons & lockout"); }));

            t.Add(GroupsTile(d, host));
        }

        // ------------------------------------------------------------------ computers

        static string ShortOs(string os)
        {
            if (string.IsNullOrEmpty(os)) return "Unknown";
            string s = os.Replace("Windows ", "").Replace("(TM)", "").Replace("®", "");
            foreach (string ed in new string[] { " Enterprise", " Professional", " Pro", " Standard", " Datacenter", " Education", " Home", " Evaluation", " LTSC" })
            {
                int i = s.IndexOf(ed, StringComparison.OrdinalIgnoreCase);
                if (i > 0) s = s.Substring(0, i);
            }
            return s.Trim();
        }

        static void ComputerTiles(ObjectDetails d, IHost host, List<Button> t)
        {
            AdRow r = d.Row;
            t.Add(LastLogonTile(d, host));

            DateTime? pwd = r.FileTime("pwdLastSet");
            if (pwd.HasValue)
            {
                double age = (DateTime.Now - pwd.Value).TotalDays;
                t.Add(T(Glyph.Key, Days(age), "Machine password age", "changed " + ShortDate(pwd), age > 60 ? (Severity?)Severity.Warning : Severity.OK, null));
            }
            else t.Add(T(Glyph.Key, "-", "Machine password", "never set", Severity.Warning, null));

            Action toBitLocker = delegate { host.ShowPage("BitLocker"); };
            if (d.BitLockerError != null)
                t.Add(T(Glyph.Lock, "?", "BitLocker keys", "not readable", Severity.Info, toBitLocker));
            else if (d.BitLockerKeys.Count == 0)
            {
                bool server = r.Str("operatingSystem").IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0;
                t.Add(T(Glyph.Lock, "None", "BitLocker key in AD", "no recovery key escrowed", server ? (Severity?)Severity.Info : Severity.Warning, toBitLocker));
            }
            else
                t.Add(T(Glyph.Lock, d.BitLockerKeys.Count.ToString(CultureInfo.CurrentCulture), "BitLocker keys",
                    "latest " + ShortDate(d.BitLockerKeys[0].Created), Severity.OK, toBitLocker));

            t.Add(T(Glyph.Computer, ShortOs(r.Str("operatingSystem")), "Operating system",
                (r.Str("operatingSystem") + " " + r.Str("operatingSystemVersion")).Trim(), null, null));

            t.Add(GroupsTile(d, host));
        }

        // ------------------------------------------------------------------ groups

        static void GroupTiles(ObjectDetails d, IHost host, List<Button> t)
        {
            int direct = 0, disabled = 0;
            foreach (MemberRow m in d.Members) { if (m.Direct) direct++; if (m.Disabled) disabled++; }
            Action members = delegate { host.ShowPage("Members"); };
            t.Add(T(Glyph.Group, d.Members.Count.ToString("N0", CultureInfo.CurrentCulture), "Members", "direct + nested", null, members));
            t.Add(T(Glyph.User, direct.ToString("N0", CultureInfo.CurrentCulture), "Direct members", (d.Members.Count - direct) + " via nested groups", null, members));
            int memberOf = d.Row.GetAll("memberOf").Count;
            t.Add(T(Glyph.Org, memberOf.ToString(CultureInfo.CurrentCulture), "Member of", "groups this group is in", null, delegate { host.ShowPage("Member of"); }));
            t.Add(T(Glyph.Power, disabled.ToString("N0", CultureInfo.CurrentCulture), "Disabled members", disabled > 0 ? "consider cleaning up" : "none",
                disabled > 0 ? (Severity?)Severity.Warning : Severity.OK, members));
        }

        // ------------------------------------------------------------------ GPOs

        static void GpoTiles(ObjectDetails d, IHost host, List<Button> t)
        {
            GpoInfo g = d.Gpo;
            if (g == null) return;
            int enabled = 0, enforced = 0;
            foreach (GpoLink l in g.Links) { if (l.LinkEnabled) enabled++; if (l.Enforced) enforced++; }
            t.Add(T(Glyph.Link, enabled.ToString(CultureInfo.CurrentCulture), "Active links",
                g.Links.Count + " total, " + enforced + " enforced", enabled == 0 ? (Severity?)Severity.Warning : null, delegate { host.ShowPage("Links"); }));

            List<string> apply = new List<string>();
            foreach (GpoPermission p in g.Permissions) if (p.Allow && p.Apply) apply.Add(p.Trustee);
            t.Add(T(Glyph.Shield, apply.Count.ToString(CultureInfo.CurrentCulture), "Applies to",
                apply.Count == 0 ? "nobody has Apply" : string.Join(", ", apply.GetRange(0, Math.Min(2, apply.Count)).ToArray()),
                apply.Count == 0 ? (Severity?)Severity.Warning : null, delegate { host.ShowPage("Delegation & filtering"); }));

            t.Add(T(Glyph.Gpo, "U" + g.AdUserVersion + "  C" + g.AdComputerVersion, "Version (AD)",
                g.SysvolError != null ? "SYSVOL unreadable" : "SYSVOL U" + g.SysvolUserVersion + "  C" + g.SysvolComputerVersion,
                g.SysvolError != null || (g.SysvolUserVersion >= 0 && (g.SysvolUserVersion != g.AdUserVersion || g.SysvolComputerVersion != g.AdComputerVersion)) ? (Severity?)Severity.Critical : null,
                delegate { host.ShowPage("Replication"); }));

            int sync = 0;
            foreach (GpoDcVersion v in g.DcVersions) if (v.Match) sync++;
            t.Add(T(Glyph.Server, sync + " / " + g.DcVersions.Count, "DCs in sync", sync == g.DcVersions.Count ? "AD and SYSVOL match" : "replication pending or broken",
                sync == g.DcVersions.Count ? Severity.OK : Severity.Warning, delegate { host.ShowPage("Replication"); }));
        }

        // ------------------------------------------------------------------ donut

        public static FrameworkElement Chart(ObjectDetails d, IHost host)
        {
            List<DashItem> items = new List<DashItem>();
            string title, center, page, glyph;

            if (d.Kind == AdObjectKind.User || d.Kind == AdObjectKind.Computer)
            {
                int gl = 0, dl = 0, un = 0, bi = 0, other = 0;
                foreach (MemberRow m in d.EffectiveGroups)
                {
                    string k = m.Kind ?? "";
                    if (k.StartsWith("Global")) gl++;
                    else if (k.StartsWith("Domain Local")) dl++;
                    else if (k.StartsWith("Universal")) un++;
                    else if (k.StartsWith("Builtin")) bi++;
                    else other++;
                }
                items.Add(new DashItem("Global", gl, DashboardService.Blue, null));
                items.Add(new DashItem("Domain local", dl, DashboardService.Teal, null));
                items.Add(new DashItem("Universal", un, DashboardService.Purple, null));
                items.Add(new DashItem("Builtin", bi, DashboardService.Orange, null));
                if (other > 0) items.Add(new DashItem("Other / foreign", other, DashboardService.Gray, null));
                title = "Security groups by scope"; center = "groups"; page = "Member of"; glyph = Glyph.Group;
            }
            else if (d.Kind == AdObjectKind.Group)
            {
                int users = 0, disabled = 0, comps = 0, groups = 0, other = 0;
                foreach (MemberRow m in d.Members)
                {
                    string k = m.Kind ?? "";
                    if (m.Disabled) disabled++;
                    else if (k.StartsWith("User")) users++;
                    else if (k.StartsWith("Computer")) comps++;
                    else if (k.StartsWith("Group")) groups++;
                    else other++;
                }
                items.Add(new DashItem("Users", users, DashboardService.Blue, null));
                items.Add(new DashItem("Computers", comps, DashboardService.Teal, null));
                items.Add(new DashItem("Groups", groups, DashboardService.Purple, null));
                items.Add(new DashItem("Disabled", disabled, DashboardService.Gray, null));
                if (other > 0) items.Add(new DashItem("Other", other, DashboardService.Slate, null));
                title = "Members by type"; center = "members"; page = "Members"; glyph = Glyph.Group;
            }
            else if (d.Kind == AdObjectKind.Gpo && d.Gpo != null)
            {
                int enf = 0, on = 0, off = 0;
                foreach (GpoLink l in d.Gpo.Links)
                {
                    if (!l.LinkEnabled) off++;
                    else if (l.Enforced) enf++;
                    else on++;
                }
                items.Add(new DashItem("Enabled", on, DashboardService.Green, null));
                items.Add(new DashItem("Enforced", enf, DashboardService.Blue, null));
                items.Add(new DashItem("Disabled", off, DashboardService.Gray, null));
                title = "Links"; center = "links"; page = "Links"; glyph = Glyph.Link;
            }
            else return null;

            string target = page;
            return DashboardView.Card(title, glyph, Charts.DonutWithLegend(items, center, delegate (DashItem i) { host.ShowPage(target); }), double.NaN);
        }
    }
}
