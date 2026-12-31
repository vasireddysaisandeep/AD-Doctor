using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ADDoctor.Cloud;

namespace ADDoctor
{
    /// <summary>The charts over time of the activity sections of the Microsoft 365 page, and what one person did.</summary>
    public class CloudInsights
    {
        public const string SignIns = "Sign-ins", Audit = "Audit log", Usage = "Usage", Mail = "Email traffic", Sharing = "External sharing", Alerts = "Security alerts";
        public static readonly string[] Sections = { SignIns, Audit, Usage, Mail, Sharing, Alerts };
        const int MaxRows = 5000;   // a table with more is slow to build; the newest are shown

        readonly CloudData d;
        readonly Action<string, string> openUser;     // ("user", sign-in name), as from a finding
        readonly Action<DashPick> openList;

        public CloudInsights(CloudData data, Action<string, string> openUser, Action<DashPick> openList) { d = data; this.openUser = openUser; this.openList = openList; }

        public static string GlyphOf(string s)
        {
            switch (s)
            {
                case SignIns: return Glyph.Key;
                case Audit: return Glyph.List;
                case Usage: return Glyph.Dashboard;
                case Mail: return Glyph.Mail;
                case Sharing: return Glyph.Link;
                default: return Glyph.Shield;
            }
        }

        static readonly Dictionary<string, string[]> Related = new Dictionary<string, string[]>
        {
            { SignIns, new string[] { "SIGNIN-SPRAY", "SIGNIN-GUESSED", "SIGNIN-LEGACY", "SIGNIN-RISKY", "SIGNIN-UNUSUAL" } },
            { Audit, new string[] { "ROLE-GRANTED", "SECURITY-CHANGED", "CONSENT-GIVEN" } },
            { Usage, new string[] { "LICENSE-UNUSED" } },
            { Mail, new string[] { "MAIL-FAILED", "MAIL-BULK", "MAIL-SPOOF" } },
            { Sharing, new string[] { "EXTERNAL-SHARING", "SPO-ANYONE", "SPO-RESHARE", "GUEST-STALE", "LINK-ANYONE" } },
            { Alerts, new string[] { "SEC-ALERTS" } }
        };

        /// <summary>The findings that belong to an activity section. They also count for their service.</summary>
        public static List<DomainAudit.Finding> Of(CloudData d, string section)
        {
            string[] ids;
            return Related.TryGetValue(section, out ids) ? d.Findings.Where(f => ids.Contains(f.Id.Substring(5))).ToList() : new List<DomainAudit.Finding>();
        }

        /// <summary>What the page covers.</summary>
        public static string About(string section)
        {
            switch (section)
            {
                case SignIns: return "Sign-ins by people over the last " + CloudData.SignInDays + " days. An interrupted sign-in is not an error by itself: Microsoft asked for something more, such as MFA.";
                case Audit: return "Who changed what in Entra ID over the last " + CloudData.AuditDays + " days (7 days without Entra ID P1).";
                case Usage: return "Who uses what over the last " + CloudData.UsageDays + " days. Microsoft's usage reports are about two days behind.";
                case Mail: return "Mail by day and person comes from Microsoft's usage reports (last " + CloudData.UsageDays + " days). Delivery, spam and quarantine come from the message trace (last " + CloudData.MailDays + " days, one line per recipient).";
                case Sharing: return "Who shares files with outsiders, and which guests are in the tenant. Microsoft's reports count the files; they don't name them.";
                case Alerts: return "Alerts from Microsoft Defender and Entra ID Protection over the last " + CloudData.AuditDays + " days. Which ones exist depends on the licenses.";
                default: return null;
            }
        }

        /// <summary>The charts over time of a section.</summary>
        public Border[] Trends(string section)
        {
            switch (section)
            {
                case SignIns: return new Border[] { d.SignIns == null ? null : SignInDays() };
                case Audit: return new Border[] { d.Audits == null ? null : AuditDays() };
                case Usage: return UsageDays();
                case Mail: return new Border[] { MailDays() };
                case CloudChecks.SharePoint: return new Border[] { SiteViews(), SitesInUse() };
                default: return new Border[0];
            }
        }

        // ------------------------------------------------------------ helpers

        static string N(long n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        void OpenRow(GridRow r) { string who = r.Tag as string; if (who != null && who.IndexOf('@') > 0) openUser("user", who); }

        FrameworkElement Table(List<GridRow> rows, string none, string what, params string[] cols)
        {
            if (rows.Count == 0) return U.Dim(none, 12.5);
            FrameworkElement g = U.FilteredGrid(SectionPage.Table(rows, OpenRow, 420, cols), rows, "Filter " + what + "...");
            return g;
        }

        FrameworkElement Short(IEnumerable<GridRow> rows, string none, params string[] cols)
        {
            return SectionPage.TableOrNone(rows.ToList(), OpenRow, none, cols);
        }

        /// <summary>Says why names are missing and how to get them, on every page that has usage reports.</summary>
        internal static void HiddenNames(StackPanel sp, CloudData d)
        {
            if (d.NamesHidden) sp.Children.Add(U.Banner("Your tenant hides the names of people and sites in Microsoft's usage reports. This is Microsoft's default. To show them: " + CloudText.ShowNames, Glyph.Warning, "WarnBg", "WarnFg"));
        }

        static bool Stopped(MailTrace t) { return t.Status == "quarantined" || t.Status == "filteredAsSpam"; }

        // ------------------------------------------------------------ charts over time

        Border SignInDays()
        {
            List<SignIn> l = d.SignIns;
            List<Charts.Column> days = new List<Charts.Column>();
            for (int i = CloudData.SignInDays - 1; i >= 0; i--)
            {
                DateTime day = d.Collected.ToLocalTime().Date.AddDays(-i);
                List<SignIn> x = l.Where(s => s.When.ToLocalTime().Date == day).ToList();
                int ok = x.Count(s => s.Result == SignInResult.Success), bad = x.Count(s => s.Result == SignInResult.Failed), cut = x.Count - ok - bad;
                Charts.Column c = new Charts.Column { Label = day.ToString("ddd d", CultureInfo.CurrentCulture), Top = N(x.Count), Highlight = true, Click = delegate { openList(new DashPick { Report = "signins", Label = day.ToString("ddd d MMM", CultureInfo.CurrentCulture), Only = (z, i2) => ((SignIn)i2).When.ToLocalTime().Date == day }); }, Tip = N(ok) + " worked, " + N(cut) + " interrupted, " + N(bad) + " failed" };
                c.Parts.Add(new DashItem("Failed", bad, DashboardService.Red, null));
                c.Parts.Add(new DashItem("Interrupted", cut, DashboardService.Amber, null));
                c.Parts.Add(new DashItem("Worked", ok, DashboardService.Blue, null));
                days.Add(c);
            }
            StackPanel chart = new StackPanel();
            chart.Children.Add(U.M(Charts.Key(new DashItem("Worked", 0, DashboardService.Blue, null), new DashItem("Interrupted", 0, DashboardService.Amber, null), new DashItem("Failed", 0, DashboardService.Red, null)), 0, 0, 0, 8));
            chart.Children.Add(Charts.Columns(days, 190));
            return U.TitledCard("Sign-ins per day", Glyph.Clock, chart, null);
        }

        Border AuditDays()
        {
            List<Charts.Column> days = new List<Charts.Column>();
            DateTime end = d.Collected.ToLocalTime().Date;
            for (int i = CloudData.AuditDays - 1; i >= 0; i--)
            {
                DateTime day = end.AddDays(-i);
                int n = d.Audits.Count(x => x.When.ToLocalTime().Date == day);
                Charts.Column c = new Charts.Column { Label = i % 5 == 0 ? day.ToString("d MMM", CultureInfo.CurrentCulture) : "", Top = n == 0 ? "" : N(n), Highlight = true, Tip = day.ToString("ddd d MMM", CultureInfo.CurrentCulture) + ": " + N(n),
                    Click = delegate { openList(new DashPick { Report = "audit", Label = day.ToString("ddd d MMM", CultureInfo.CurrentCulture), Only = (z, x) => ((AuditEvent)x).When.ToLocalTime().Date == day }); } };
                c.Parts.Add(new DashItem("Changes", n, DashboardService.Blue, null));
                days.Add(c);
            }
            return U.TitledCard("Changes per day", Glyph.Clock, Charts.Columns(days, 170), null);
        }

        static GridRow AuditRow(AuditEvent e)
        {
            GridRow r = new GridRow(CloudText.Time(e.When), e.Activity, e.Who, e.Target, e.Detail.Length > 0 ? e.Detail : e.Success ? "" : e.Reason, e.Success ? "Done" : "Failed").WithTag(e.Target.IndexOf('@') > 0 && e.Target.IndexOf(',') < 0 ? e.Target : e.Who);
            return CloudChecks.GivesRole(e) || CloudChecks.ChangesSecurity(e) || CloudChecks.GivesConsent(e) ? r.Sev(Severity.Warning) : r;
        }

        Border[] UsageDays()
        {
            if (d.UsageByDay == null || d.UsageByDay.Count < 2) return new Border[] { SiteViews(), SitesInUse() };
            // two small charts: four lines in one are hard to follow
            List<DateTime> days = d.UsageByDay.Select(x => x.Date).ToList();
            return new Border[] {
                U.TitledCard("Active people per day: mail and Teams", Glyph.User, TrendChart.Make(days, new List<TrendChart.Series> { Line("Exchange", 0, d.UsageByDay.Select(x => x.Exchange)), Line("Teams", 1, d.UsageByDay.Select(x => x.Teams)) }, 190), null),
                U.TitledCard("Active people per day: files", Glyph.Folder, TrendChart.Make(days, new List<TrendChart.Series> { Line("OneDrive", 0, d.UsageByDay.Select(x => x.OneDrive)), Line("SharePoint", 1, d.UsageByDay.Select(x => x.SharePoint)) }, 190), null) };
        }

        Border SiteViews()
        {
            return d.SiteDays == null || d.SiteDays.Count < 2 ? null : U.TitledCard("SharePoint pages opened per day", Glyph.Globe, TrendChart.Make(d.SiteDays.Select(x => x.Date).ToList(), new List<TrendChart.Series> { Line("Page views", 0, d.SiteDays.Select(x => x.Views)) }, 170), null);
        }

        Border SitesInUse()
        {
            return d.SiteDays == null || d.SiteDays.Count < 2 ? null : U.TitledCard("SharePoint sites in use per day", Glyph.Folder, TrendChart.Make(d.SiteDays.Select(x => x.Date).ToList(), new List<TrendChart.Series> { Line("Active sites", 1, d.SiteDays.Select(x => x.Active)) }, 170), null);
        }

        Border MailDays()
        {
            return d.MailByDay == null || d.MailByDay.Count < 2 ? null : U.TitledCard("Mail per day", Glyph.Mail, TrendChart.Make(d.MailByDay.Select(x => x.Date).ToList(),
                new List<TrendChart.Series> { Line("Received", 0, d.MailByDay.Select(x => x.Received)), Line("Sent", 1, d.MailByDay.Select(x => x.Sent)) }, 190), null);
        }

        static TrendChart.Series Line(string name, int color, IEnumerable<long> values)
        {
            return new TrendChart.Series { Name = name, Color = TrendChart.Color(color), Values = values.Select(v => (double)v).ToList() };
        }

        // ------------------------------------------------------------ mail

        static string StatusText(string s)
        {
            switch (s)
            {
                case "delivered": return "Delivered";
                case "expanded": return "Sent on to a group";
                case "failed": return "Not delivered";
                case "quarantined": return "Quarantined";
                case "filteredAsSpam": return "Put in junk mail";
                case "pending": return "Waiting";
                case "gettingStatus": return "Status not known yet";
                default: return CloudText.Words(s);
            }
        }

        // ------------------------------------------------------------ Defender alerts

        /// <summary>The open alerts as cards with what to do, the most severe first.</summary>
        public static List<DomainAudit.Finding> OpenAlerts(CloudData d)
        {
            return d.Alerts == null ? new List<DomainAudit.Finding>() : CloudReports.Find("alerts-open").Items(d).Select(a => Card((SecurityAlert)a)).ToList();
        }

        static DomainAudit.Finding Card(SecurityAlert a)
        {
            return new DomainAudit.Finding
            {
                Id = "M365-ALERT", Severity = a.Severity == "high" ? "High" : a.Severity == "medium" ? "Medium" : "Low", Category = CloudReports.AlertSource(a.Source), Title = a.Title,
                Detail = a.Detail + (a.Created.HasValue ? "\nRaised " + CloudText.Time(a.Created.Value) + ", " + CloudText.Words(a.Status).ToLowerInvariant() + "." : ""),
                Recommendation = string.IsNullOrEmpty(a.Fix) ? "Open the alert in the Defender portal to see what happened and which steps Microsoft recommends." : a.Fix, Affected = a.Users,
                Link = a.Url ?? "https://security.microsoft.com/alerts", LinkText = "Open in Defender"
            };
        }

        // ------------------------------------------------------------ one user

        /// <summary>What one person did, for "Find a user".</summary>
        public void OneUser(StackPanel sp, CloudUser u)
        {
            UserActivity a = u.Activity;
            if (d.Activity != null)
                sp.Children.Add(SectionPage.Block("Activity, last " + CloudData.UsageDays + " days", Glyph.Clock, a == null ? U.Dim(d.NamesHidden ? "Can't be shown while names are hidden in reports." : "Not in the usage reports.", 12.5) : SectionPage.Kv(
                    "Mail", N(a.Sent) + " sent, " + N(a.Received) + " received" + LastUse(a.Exchange), "Teams", N(a.Chats) + " chats, " + N(a.ChannelMessages) + " channel posts, " + N(a.Meetings) + " meetings, " + N(a.Calls) + " calls" + LastUse(a.Teams),
                    "Files", N(a.Files) + " viewed or edited" + LastUse(new DateTime?[] { a.OneDrive, a.SharePoint }.Max()), "Shared files", N(a.SharedInside) + " inside, " + N(a.SharedOutside) + " outside the organization")));
            if (d.SignIns != null)
                sp.Children.Add(SectionPage.Block("Sign-ins, last " + CloudData.SignInDays + " days", Glyph.Key, Table(CloudChecks.SignInsOf(d, u).Take(MaxRows).Select(s =>
                {
                    GridRow r = new GridRow(CloudText.Time(s.When), s.App, SignInErrors.Reason(s), s.Place, s.Ip, s.Client);
                    return s.Result == SignInResult.Failed ? r.Sev(Severity.Critical) : s.Result == SignInResult.Interrupted || s.Legacy ? r.Sev(Severity.Warning) : r;
                }).ToList(), "No sign-ins.", "sign-ins", "Time|140", "App|1.2*", "Result|1.6*", "From|1.2*", "IP address|130", "Client|130")));
            if (d.Audits != null)
                sp.Children.Add(SectionPage.Block("Changes by or to this account, last " + CloudData.AuditDays + " days", Glyph.List, Short(d.Audits.Where(e => e.Who.Equals(u.Upn, StringComparison.OrdinalIgnoreCase) || e.Target.IndexOf(u.Upn, StringComparison.OrdinalIgnoreCase) >= 0).Take(MaxRows).Select(e => { GridRow r = AuditRow(e); r.Tag = null; return r; }),
                    "No changes.", "Time|140", "Change|1.3*", "By|1.2*", "On|1.2*", "Details|1.8*", "Result|90")));
            if (d.Traces != null)
            {
                List<MailTrace> bad = d.Traces.Where(t => (t.Status == "failed" || Stopped(t)) && (t.From.Equals(u.Upn, StringComparison.OrdinalIgnoreCase) || t.To.Equals(u.Upn, StringComparison.OrdinalIgnoreCase))).ToList();
                if (bad.Count > 0)
                    sp.Children.Add(SectionPage.Block("Mail not delivered, quarantined or junk", Glyph.Mail, Short(bad.Take(MaxRows).Select(t => new GridRow(CloudText.Time(t.When), t.From, t.To, t.Subject, StatusText(t.Status))), "None.", "Time|140", "From|1.2*", "To|1.2*", "Subject|1.6*", "Result|130")));
            }
        }

        static string LastUse(DateTime? last) { return last.HasValue ? ", last used " + CloudText.Date(last) : ""; }
    }
}
