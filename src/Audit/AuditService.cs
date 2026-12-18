using System;
using System.Collections.Generic;
using System.Globalization;

namespace ADDoctor
{
    /// <summary>One completed audit of a domain.</summary>
    public class AuditResult
    {
        public string Domain;
        public DomainAudit.AuditData Data;
        public DomainAudit.AuditOptions Options;
        public List<DomainAudit.Finding> Findings;
        public DateTime Started, Finished;
        public int? PreviousTotal;          // finding count of the last run on this PC, if any
        public DateTime? PreviousRun;
        public string Section;              // the Health menu section last shown
        public DnsData Dns;                 // DNS servers and zones read during the run (null if skipped)
        public DhcpData Dhcp;               // DHCP servers and scopes read during the run (null if skipped)
        public List<Compliance.FrameworkResult> Compliance;   // worked out the first time the Compliance section is opened
        public string ComplianceFramework;  // the framework last shown under Compliance
    }

    /// <summary>Runs the read-only audit with the credentials AD Doctor is already connected with.</summary>
    public static class AuditService
    {
        public static AuditResult Run(AdConnection c, Action<string, int> progress)
        {
            DomainAudit.AuditOptions o = new DomainAudit.AuditOptions();
            o.Server = c.Server;
            if (!string.IsNullOrEmpty(c.User))
            {
                // with supplied credentials the collector needs to know where to bind
                if (string.IsNullOrEmpty(o.Server)) o.Server = c.ConnectedDc ?? c.DomainDns;
                o.Username = c.User;
                o.Password = c.Password;
            }

            AuditResult r = new AuditResult();
            r.Domain = c.DomainDns;
            r.Options = o;
            r.Started = DateTime.Now;
            // the directory checks report 0-98%; squeeze them into 0-84% to leave room for DNS and DHCP
            Action<string, int> dirProgress = progress == null ? null : new Action<string, int>(delegate (string m, int pc) { progress(m, pc < 0 ? pc : pc * 84 / 98); });
            r.Data = new DomainAudit.Collector(o, dirProgress).Run();
            r.Dns = DnsService.Collect(c, progress, 85, 92);
            r.Dhcp = DhcpService.Collect(c, progress, 92, 97);
            r.Data.Errors.AddRange(r.Dns.Errors);
            r.Data.Errors.AddRange(r.Dhcp.Errors);
            if (progress != null) progress("Scoring findings", 98);
            List<DomainAudit.Finding> all = DomainAudit.Analyzer.Analyze(r.Data, o);
            all.AddRange(r.Dns.Findings);
            all.AddRange(r.Dhcp.Findings);
            string[] order = { "Critical", "High", "Medium", "Low" };
            r.Findings = new List<DomainAudit.Finding>();
            foreach (string sev in order)
                foreach (DomainAudit.Finding f in all) if (f.Severity == sev) r.Findings.Add(f);
            r.Finished = DateTime.Now;

            // compare with the previous run of this domain on this PC (counts only; nothing else is stored)
            string key = "audit." + (c.DomainDns ?? "").ToLowerInvariant();
            string prev = Settings.Get(key, "");
            string[] p = prev.Split('|');
            int n; DateTime d;
            if (p.Length == 2 && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out n) &&
                DateTime.TryParse(p[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d))
            {
                r.PreviousTotal = n;
                r.PreviousRun = d;
            }
            Settings.Set(key, r.Findings.Count.ToString(CultureInfo.InvariantCulture) + "|" + r.Finished.ToString("o", CultureInfo.InvariantCulture));
            return r;
        }
    }
}
