using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ADDoctor.Cloud
{
    public static partial class CloudReports
    {
        /// <summary>The name of the Defender product that raised an alert.</summary>
        public static string AlertSource(string s)
        {
            switch (s)
            {
                case "microsoftDefenderForOffice365": return "Defender for Office 365";
                case "microsoftDefenderForEndpoint": return "Defender for Endpoint";
                case "microsoftDefenderForIdentity": return "Defender for Identity";
                case "microsoftDefenderForCloudApps": case "microsoftAppGovernance": return "Defender for Cloud Apps";
                case "azureAdIdentityProtection": return "Entra ID Protection";
                case "dataLossPrevention": case "microsoftDataLossPrevention": return "Data loss prevention";
                default: return CloudText.Words(s);
            }
        }

        /// <summary>Microsoft Secure Score gives points in tenths.</summary>
        public static double Points(double p) { return Math.Round(p, 1); }

        static void AddSecurity()
        {
            Col<SecurityAlert>[] alert = {
                new Col<SecurityAlert>("Raised", 140, false, (d, a) => a.Created.HasValue ? (object)new Moment(a.Created.Value) : null), new Col<SecurityAlert>("Alert", 320, false, (d, a) => a.Title), new Col<SecurityAlert>("Severity", 90, true, (d, a) => CloudText.Words(a.Severity)),
                new Col<SecurityAlert>("Status", 100, true, (d, a) => CloudText.Words(a.Status)), new Col<SecurityAlert>("Source", 180, true, (d, a) => AlertSource(a.Source)), new Col<SecurityAlert>("People", 240, true, (d, a) => a.Users) };
            Add(Security, "alerts", "Security alerts", "Alerts from Microsoft Defender and Entra ID Protection in the last " + CloudData.AuditDays + " days", alert, null, null, d => d.Alerts);
            Add(Security, "alerts-open", "Open security alerts", "Not resolved yet, the most severe first", alert, null, null, d => d.Alerts == null ? null : d.Alerts.Where(a => a.Open).OrderBy(a => a.Severity == "high" ? 0 : a.Severity == "medium" ? 1 : 2));
            Col<ScoreControl>[] score = {
                new Col<ScoreControl>("Setting", 380, false, (d, c) => c.Title), new Col<ScoreControl>("Area", 130, true, (d, c) => c.Area == CloudChecks.Other ? c.Service ?? c.Area : c.Area), new Col<ScoreControl>("Points", 80, false, (d, c) => Points(c.Score)),
                new Col<ScoreControl>("Possible", 80, false, (d, c) => Points(c.Max)), new Col<ScoreControl>("To gain", 80, false, (d, c) => Points(c.Gap)), new Col<ScoreControl>("State", 100, true, (d, c) => ScoreState(c)) };
            Add(Security, "score", "Secure Score settings", "Every setting Microsoft rates, with the points it gives", score, null, null, d => d.Controls);
            Add(Security, "score-open", "Secure Score improvements", "Settings that would give more points, most first", score, null, null, d => d.Controls == null ? null : d.Controls.Where(c => c.Gap > 0).OrderByDescending(c => c.Gap));
            Add(Security, "health-issues", "Problems at Microsoft", "Known problems of the services. If one matches what users report, there is nothing to fix in the tenant", new Col<ServiceIssue>[] {
                new Col<ServiceIssue>("Problem", 380, false, (d, i) => i.Title), new Col<ServiceIssue>("Service", 160, true, (d, i) => i.Service), new Col<ServiceIssue>("Kind", 100, true, (d, i) => CloudText.Words(i.Kind)), new Col<ServiceIssue>("State", 160, true, (d, i) => CloudText.Words(i.Status)),
                new Col<ServiceIssue>("Since", 140, false, (d, i) => i.Started.HasValue ? (object)new Moment(i.Started.Value) : null), new Col<ServiceIssue>("Updated", 140, false, (d, i) => i.Updated.HasValue ? (object)new Moment(i.Updated.Value) : null), new Col<ServiceIssue>("Number", 100, false, (d, i) => i.Id) }, null, null, d => d.Issues);
            Add(Security, "health", "Microsoft services", "The state of every service as Microsoft reports it", new Col<ServiceState>[] {
                new Col<ServiceState>("Service", 280, false, (d, s) => s.Name), new Col<ServiceState>("Healthy", 90, true, (d, s) => s.Healthy), new Col<ServiceState>("State", 220, true, (d, s) => s.Healthy ? "Healthy" : CloudText.Words(s.Status)) }, null, null, d => d.Services == null ? null : d.Services.OrderBy(s => s.Healthy));
        }

        public static string ScoreState(ScoreControl c) { return c.Gap <= 0 ? "Done" : c.Score > 0 ? "Partly done" : "Not done"; }
    }
}
