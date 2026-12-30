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
        public string SevFilter, CatFilter; // the Findings filters last used, kept so Back from an object restores them
        public DnsData Dns;                 // DNS servers and zones read during the run (null if skipped)
        public DhcpData Dhcp;               // DHCP servers and scopes read during the run (null if skipped)
        public List<Compliance.FrameworkResult> Compliance;   // worked out the first time the Compliance section is opened
        public string ComplianceFramework;  // the framework last shown under Compliance
        public List<RunStat> History = new List<RunStat>();   // earlier runs of this domain on this PC, oldest first, this run last

        public int Count(string severity)
        {
            int n = 0;
            foreach (DomainAudit.Finding f in Findings) if (f.Severity == severity) n++;
            return n;
        }
    }

    /// <summary>Finding counts of one Health run, kept on this PC to draw the trend.</summary>
    public class RunStat
    {
        public DateTime Run;                // UTC
        public int Critical, High, Medium, Low;
        public int Total { get { return Critical + High + Medium + Low; } }
        public int Score { get { return AuditService.Score(Critical, High, Medium, Low); } }

        public override string ToString()
        {
            return Run.ToString("o", CultureInfo.InvariantCulture) + ";" + Critical + ";" + High + ";" + Medium + ";" + Low;
        }

        public static RunStat Parse(string s)
        {
            string[] p = (s ?? "").Split(';');
            RunStat r = new RunStat();
            int c, h, m, l;
            if (p.Length != 5 || !DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out r.Run) ||
                !int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out c) || !int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out h) ||
                !int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out m) || !int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out l))
                return null;
            r.Critical = c; r.High = h; r.Medium = m; r.Low = l;
            return r;
        }
    }

    /// <summary>Runs the read-only audit with the credentials AD Doctor is already connected with.</summary>
    public static class AuditService
    {
        /// <summary>Runs kept for the trend on the Health overview.</summary>
        public const int HistoryRuns = 10;

        /// <summary>The setting that holds those runs, oldest first.</summary>
        public static string HistoryKey(string domain) { return "audit.history." + (domain ?? "").ToLowerInvariant(); }

        /// <summary>
        /// Health score, 0-100: 100 with no findings, lower with each one. Weights: Critical 10, High 5, Medium 2, Low 0.5.
        /// The curve flattens, so large domains still move when findings are fixed (one High gives 91, ten Medium 71),
        /// and any Critical finding keeps the score under 75 (grade C or lower).
        /// </summary>
        public static int Score(int critical, int high, int medium, int low)
        {
            double penalty = critical * 10.0 + high * 5.0 + medium * 2.0 + low * 0.5;
            int score = (int)Math.Round(100.0 * 50.0 / (50.0 + penalty));
            return critical > 0 ? Math.Min(74, score) : score;
        }

        public static string Grade(int score)
        {
            return score >= 90 ? "A" : score >= 75 ? "B" : score >= 60 ? "C" : score >= 40 ? "D" : "F";
        }

        public static string Rating(int score)
        {
            return score >= 90 ? "Healthy" : score >= 75 ? "Good" : score >= 60 ? "Fair" : score >= 40 ? "Poor" : "At risk";
        }

        public static string ScoreColor(int score)
        {
            return score >= 90 ? DashboardService.Green : score >= 75 ? DashboardService.Teal : score >= 60 ? DashboardService.Amber
                 : score >= 40 ? DashboardService.Orange : DashboardService.Red;
        }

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

            // counts by severity of the last runs, for the trend chart
            string hkey = HistoryKey(c.DomainDns);
            foreach (string e in Settings.Get(hkey, "").Split('|'))
            {
                RunStat s = RunStat.Parse(e);
                if (s != null) r.History.Add(s);
            }
            RunStat now = new RunStat();
            now.Run = r.Finished.ToUniversalTime();
            now.Critical = r.Count("Critical"); now.High = r.Count("High"); now.Medium = r.Count("Medium"); now.Low = r.Count("Low");
            r.History.Add(now);
            while (r.History.Count > HistoryRuns) r.History.RemoveAt(0);
            List<string> keep = new List<string>();
            foreach (RunStat s in r.History) keep.Add(s.ToString());
            Settings.Set(hkey, string.Join("|", keep.ToArray()));
            return r;
        }
    }
}
