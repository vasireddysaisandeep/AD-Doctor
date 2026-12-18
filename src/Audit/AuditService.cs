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
            r.Data = new DomainAudit.Collector(o, progress).Run();
            if (progress != null) progress("Scoring findings", 98);
            r.Findings = DomainAudit.Analyzer.Analyze(r.Data, o);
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
