using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ADDoctor.Cloud;

namespace ADDoctor
{
    /// <summary>The activity sections of the Microsoft 365 page: what people and admins do in the tenant, and what stands out.</summary>
    public class CloudInsights
    {
        public const string SignIns = "Sign-ins", Audit = "Audit log", Usage = "Usage", Mail = "Email traffic", Sharing = "External sharing", Alerts = "Security alerts";
        public static readonly string[] Sections = { SignIns, Audit, Usage, Mail, Sharing, Alerts };
        const int MaxRows = 5000;   // a table with more is slow to build; the newest are shown

        readonly CloudData d;
        readonly Action<string, string> openUser;     // ("user", sign-in name), as from a finding
        readonly Action<string> show;                 // opens a section
        string kind;                                  // audit events: the kind picked with a tile

        public CloudInsights(CloudData data, Action<string, string> open, Action<string> showSection) { d = data; openUser = open; show = showSection; }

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
            { SignIns, new string[] { "SIGNIN-SPRAY", "SIGNIN-GUESSED", "SIGNIN-LEGACY", "SIGNIN-RISKY" } },
            { Audit, new string[] { "ROLE-GRANTED", "SECURITY-CHANGED", "CONSENT-GIVEN" } },
            { Usage, new string[] { "LICENSE-UNUSED" } },
            { Mail, new string[] { "MAIL-FAILED", "MAIL-BULK" } },
            { Sharing, new string[] { "EXTERNAL-SHARING", "SPO-ANYONE", "SPO-RESHARE", "GUEST-STALE" } },
            { Alerts, new string[] { "SEC-ALERTS" } }
        };

        /// <summary>The findings that belong to an activity section. They also count for their service.</summary>
        public static List<DomainAudit.Finding> Of(CloudData d, string section)
        {
            string[] ids;
            return Related.TryGetValue(section, out ids) ? d.Findings.Where(f => ids.Contains(f.Id.Substring(5))).ToList() : new List<DomainAudit.Finding>();
        }

        public void Build(string section, StackPanel sp)
        {
            switch (section)
            {
                case SignIns: if (Read(sp, d.SignIns != null)) SignInPage(sp); break;
                case Audit: if (Read(sp, d.Audits != null)) AuditPage(sp); break;
                case Usage: if (Read(sp, d.Services365 != null || d.UsageByDay != null || d.Activity != null)) UsagePage(sp); break;
                case Mail: if (Read(sp, d.MailByDay != null || d.Traces != null || d.Activity != null)) MailPage(sp); break;
                case Sharing: if (Read(sp, d.Activity != null || d.Users != null || d.SharePoint != null)) SharingPage(sp); break;
                case Alerts: if (Read(sp, d.Alerts != null)) AlertPage(sp); break;
            }
        }

        // ------------------------------------------------------------ helpers

        static string N(long n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static int I(long n) { return (int)Math.Min(int.MaxValue, n); }
        static string Pct(long part, long all) { return all <= 0 ? "0%" : Math.Round(100.0 * part / all).ToString("0", CultureInfo.CurrentCulture) + "%"; }

        static bool Read(StackPanel sp, bool read)
        {
            if (!read) sp.Children.Add(U.Dim("This could not be read. See Not collected for the reason.", 12.5));
            return read;
        }

        static void Intro(StackPanel sp, string text) { sp.Children.Add(U.M(U.Wrap(U.Dim(text, 12.5)), 0, 0, 0, 12)); }

        void Findings(StackPanel sp, string section)
        {
            foreach (DomainAudit.Finding f in Of(d, section)) sp.Children.Add(AuditView.FindingCard(f, openUser));
        }

        static FillPanel Tiles(StackPanel sp, params Button[] tiles)
        {
            FillPanel p = new FillPanel { Margin = new Thickness(0, 0, -12, 14) };
            foreach (Button b in tiles) if (b != null) p.Add(b);
            sp.Children.Add(p);
            return p;
        }

        static Button Tile(string glyph, string value, string label, string sub, Severity? sev, Action click) { return DashboardView.Tile(glyph, value, label, sub, sev, click); }

        /// <summary>Cards side by side while there is room, below each other when there isn't.</summary>
        static void Cards(StackPanel sp, params Border[] cards)
        {
            FillPanel p = new FillPanel { FillLast = true, Margin = new Thickness(0, 0, -14, 0) };
            foreach (Border b in cards)
            {
                if (b == null) continue;
                b.Width = 400;
                b.Margin = new Thickness(0, 0, 14, 14);
                p.Add(b);
            }
            sp.Children.Add(p);
        }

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

        static List<DashItem> Top<T>(IEnumerable<T> items, Func<T, string> key, int count)
        {
            return items.GroupBy(key).Where(g => !string.IsNullOrEmpty(g.Key)).OrderByDescending(g => g.Count()).Take(count).Select(g => new DashItem(g.Key, g.Count(), DashboardService.Blue, null)).ToList();
        }

        void HiddenNames(StackPanel sp)
        {
            HiddenNames(sp, d);
        }

        /// <summary>Says why names are missing and how to get them, on every page that has usage reports.</summary>
        internal static void HiddenNames(StackPanel sp, CloudData d)
        {
            if (d.NamesHidden) sp.Children.Add(U.Banner("Your tenant hides the names of people and sites in Microsoft's usage reports. This is Microsoft's default. To show them: " + CloudText.ShowNames, Glyph.Warning, "WarnBg", "WarnFg"));
        }

        static string Newest(int shown, int all, string text) { return all > shown ? text + " (newest " + N(shown) + " of " + N(all) + ")" : text; }

        // ------------------------------------------------------------ overview

        /// <summary>A row of tiles for the overview page. Nothing when no activity could be read.</summary>
        public void Overview(StackPanel sp)
        {
            List<Button> t = new List<Button>();
            if (d.SignIns != null)
            {
                int bad = d.SignIns.Count(s => s.Result == SignInResult.Failed);
                t.Add(Tile(Glyph.Key, N(bad), "Failed sign-ins", Pct(bad, d.SignIns.Count) + " of all, last " + CloudData.SignInDays + " days", SectionPage.TileSev(SectionPage.Worst(Of(d, SignIns))), delegate { show(SignIns); }));
            }
            if (d.Audits != null) t.Add(Tile(Glyph.List, N(d.Audits.Count), "Admin and user changes", "last " + CloudData.AuditDays + " days", null, delegate { show(Audit); }));
            if (d.Traces != null) { int q = d.Traces.Count(Stopped); t.Add(Tile(Glyph.Mail, N(q), "Spam and phishing", "last " + CloudData.MailDays + " days", null, delegate { show(Mail); })); }
            if (d.Alerts != null) { int o = d.Alerts.Count(a => a.Open); t.Add(Tile(Glyph.Shield, N(o), "Open security alerts", o == 0 ? "nothing to do" : "from Microsoft Defender", o == 0 ? Severity.OK : Severity.Critical, delegate { show(Alerts); })); }
            if (t.Count == 0) return;
            sp.Children.Add(U.M(U.Text("Activity", 16, FontWeights.SemiBold, "Text"), 0, 18, 0, 10));
            Tiles(sp, t.ToArray());
        }

        static bool Stopped(MailTrace t) { return t.Status == "quarantined" || t.Status == "filteredAsSpam"; }

        // ------------------------------------------------------------ sign-ins

        void SignInPage(StackPanel sp)
        {
            List<SignIn> l = d.SignIns;
            List<SignIn> failed = l.Where(s => s.Result == SignInResult.Failed).ToList(), good = l.Where(s => s.Result == SignInResult.Success).ToList();
            Intro(sp, "Sign-ins by people over the last " + CloudData.SignInDays + " days. An interrupted sign-in is not an error by itself: Microsoft asked for something more, such as MFA.");
            Tiles(sp, Tile(Glyph.Key, N(l.Count), "Sign-ins", N(l.Select(s => s.Upn).Distinct(StringComparer.OrdinalIgnoreCase).Count()) + " people", null, null),
                Tile(Glyph.Error, N(failed.Count), "Failed", Pct(failed.Count, l.Count) + " of all, " + N(failed.Count(s => s.Code >= 53000 && s.Code <= 53004)) + " by policy", failed.Count * 4 > l.Count ? Severity.Warning : (Severity?)null, null),
                Tile(Glyph.Globe, N(good.Select(s => s.Country).Where(c => !string.IsNullOrEmpty(c)).Distinct().Count()), "Countries", "with a sign-in that worked", null, null),
                Tile(Glyph.Warning, N(good.Count(s => s.Legacy)), "Legacy sign-ins", "can't do MFA", good.Any(s => s.Legacy) ? Severity.Critical : Severity.OK, null));

            List<Charts.Column> days = new List<Charts.Column>();
            for (int i = CloudData.SignInDays - 1; i >= 0; i--)
            {
                DateTime day = d.Collected.ToLocalTime().Date.AddDays(-i);
                List<SignIn> x = l.Where(s => s.When.ToLocalTime().Date == day).ToList();
                int ok = x.Count(s => s.Result == SignInResult.Success), bad = x.Count(s => s.Result == SignInResult.Failed), cut = x.Count - ok - bad;
                Charts.Column c = new Charts.Column { Label = day.ToString("ddd d", CultureInfo.CurrentCulture), Top = N(x.Count), Highlight = true, Tip = N(ok) + " worked, " + N(cut) + " interrupted, " + N(bad) + " failed" };
                c.Parts.Add(new DashItem("Failed", bad, DashboardService.Red, null));
                c.Parts.Add(new DashItem("Interrupted", cut, DashboardService.Amber, null));
                c.Parts.Add(new DashItem("Worked", ok, DashboardService.Blue, null));
                days.Add(c);
            }
            StackPanel chart = new StackPanel();
            chart.Children.Add(U.M(Charts.Key(new DashItem("Worked", 0, DashboardService.Blue, null), new DashItem("Interrupted", 0, DashboardService.Amber, null), new DashItem("Failed", 0, DashboardService.Red, null)), 0, 0, 0, 8));
            chart.Children.Add(Charts.Columns(days, 190));
            Cards(sp, U.TitledCard("Per day", Glyph.Clock, chart, null), U.TitledCard("Where sign-ins worked", Glyph.Globe, Charts.Bars(Top(good, s => s.Country == null ? null : CloudText.CountryName(s.Country), 6), null, "Accent"), null));
            Findings(sp, SignIns);

            sp.Children.Add(SectionPage.Block("Why sign-ins fail, and what to do", Glyph.Warning, Short(l.Where(s => s.Code != 0).GroupBy(s => s.Code).OrderByDescending(g => g.Count())
                .Select(g => new GridRow(SignInErrors.Reason(g.First()), N(g.Count()), N(g.Select(s => s.Upn).Distinct(StringComparer.OrdinalIgnoreCase).Count()), SignInErrors.Fix(g.Key), g.Key.ToString(CultureInfo.InvariantCulture))), "No sign-in failed.", "Reason|1.3*", "Times|70", "People|70", "What to do|2.4*", "Code|80")));
            sp.Children.Add(SectionPage.Block("People with the most failures", Glyph.User, Short(failed.GroupBy(s => s.Upn, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(50)
                .Select(g => new GridRow(g.Key, N(g.Count()), SignInErrors.Reason(g.GroupBy(s => s.Code).OrderByDescending(x => x.Count()).First().First()), N(g.Select(s => s.Ip).Distinct().Count()),
                    string.Join(", ", g.Select(s => CloudText.CountryName(s.Country) ?? "Unknown").Distinct().Take(4).ToArray()), CloudText.Time(g.First().When)).WithTag(g.Key)), "Nobody had a failed sign-in.", "User|1.4*", "Failed|70", "Mostly because|1.6*", "Addresses|80", "Countries|*", "Last|140")));
            sp.Children.Add(SectionPage.Block("Apps people sign in to", Glyph.List, Short(l.GroupBy(s => s.App).OrderByDescending(g => g.Count()).Take(100).Select(g => new GridRow(g.Key, N(g.Count()), N(g.Select(s => s.Upn).Distinct(StringComparer.OrdinalIgnoreCase).Count()),
                N(g.Count(s => s.Result == SignInResult.Failed)))), "None.", "App|*", "Sign-ins|90", "People|80", "Failed|80")));
            sp.Children.Add(SectionPage.Block(Newest(MaxRows, l.Count, "All sign-ins"), Glyph.Key, Table(l.Take(MaxRows).Select(SignInRow).ToList(), "None.", "sign-ins", "Time|140", "User|1.4*", "App|1.2*", "Result|1.6*", "From|1.2*", "IP address|130", "Client|130")));
        }

        static GridRow SignInRow(SignIn s)
        {
            GridRow r = new GridRow(CloudText.Time(s.When), s.Upn, s.App, SignInErrors.Reason(s), s.Place, s.Ip, s.Client).WithTag(s.Upn);
            return s.Result == SignInResult.Failed ? r.Sev(Severity.Critical) : s.Result == SignInResult.Interrupted || s.Legacy ? r.Sev(Severity.Warning) : r;
        }

        // ------------------------------------------------------------ audit log

        void AuditPage(StackPanel sp)
        {
            Intro(sp, "Who changed what in Entra ID over the last " + CloudData.AuditDays + " days (7 days without Entra ID P1). Pick a kind of change to see only those.");
            string[] kinds = { "Admin roles", "Security settings", "Apps", "Passwords and MFA", "Users", "Groups", "Devices", "Other" };
            string[] glyphs = { Glyph.Shield, Glyph.Lock, Glyph.Link, Glyph.Key, Glyph.User, Glyph.Group, Glyph.Computer, Glyph.List };
            List<Button> t = new List<Button>();
            t.Add(Tile(Glyph.List, N(d.Audits.Count), "All changes", kind == null ? "showing" : "show", null, delegate { kind = null; show(Audit); }));
            for (int i = 0; i < kinds.Length; i++)
            {
                string k = kinds[i];
                int n = d.Audits.Count(e => e.Kind == k);
                if (n > 0) t.Add(Tile(glyphs[i], N(n), k, kind == k ? "showing" : "show", null, delegate { kind = k; show(Audit); }));
            }
            Tiles(sp, t.ToArray());
            if (kind == null) Findings(sp, Audit);
            List<AuditEvent> l = kind == null ? d.Audits : d.Audits.Where(e => e.Kind == kind).ToList();
            sp.Children.Add(SectionPage.Block(Newest(MaxRows, l.Count, kind ?? "All changes"), Glyph.List, Table(l.Take(MaxRows).Select(AuditRow).ToList(), "No changes.", "changes", "Time|140", "Change|1.3*", "By|1.2*", "On|1.2*", "Details|1.8*", "Result|90")));
            if (kind == null)
                sp.Children.Add(SectionPage.Block("Who makes the most changes", Glyph.User, Short(l.GroupBy(e => e.Who, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(50)
                    .Select(g => new GridRow(g.Key, N(g.Count()), string.Join(", ", g.GroupBy(e => e.Activity).OrderByDescending(x => x.Count()).Take(3).Select(x => x.Key + " (" + N(x.Count()) + ")").ToArray()), CloudText.Time(g.First().When)).WithTag(g.Key)), "None.", "Who|1.2*", "Changes|80", "Mostly|2*", "Last|140")));
        }

        static GridRow AuditRow(AuditEvent e)
        {
            GridRow r = new GridRow(CloudText.Time(e.When), e.Activity, e.Who, e.Target, e.Detail.Length > 0 ? e.Detail : e.Success ? "" : e.Reason, e.Success ? "Done" : "Failed").WithTag(e.Target.IndexOf('@') > 0 && e.Target.IndexOf(',') < 0 ? e.Target : e.Who);
            return CloudChecks.GivesRole(e) || CloudChecks.ChangesSecurity(e) || CloudChecks.GivesConsent(e) ? r.Sev(Severity.Warning) : r;
        }

        // ------------------------------------------------------------ usage

        void UsagePage(StackPanel sp)
        {
            Intro(sp, "Who uses what over the last " + CloudData.UsageDays + " days. Microsoft's usage reports are about two days behind.");
            HiddenNames(sp);
            if (d.Services365 != null)
                Tiles(sp, d.Services365.Select(s => Tile(s.Name == "Exchange" ? Glyph.Mail : s.Name == "OneDrive" ? Glyph.Cloud : s.Name == "Teams" ? Glyph.Group : Glyph.Globe,
                    Pct(s.Active, s.Licensed), s.Name, N(s.Active) + " of " + N(s.Licensed) + " licensed people", null, null)).ToArray());
            if (d.UsageByDay != null && d.UsageByDay.Count > 1)
            {
                // two small charts: four lines in one are hard to follow
                List<DateTime> days = d.UsageByDay.Select(x => x.Date).ToList();
                Cards(sp, U.TitledCard("Active people per day: mail and Teams", Glyph.User, TrendChart.Make(days, new List<TrendChart.Series> { Line("Exchange", 0, d.UsageByDay.Select(x => x.Exchange)), Line("Teams", 1, d.UsageByDay.Select(x => x.Teams)) }, 190), null),
                    U.TitledCard("Active people per day: files", Glyph.Folder, TrendChart.Make(days, new List<TrendChart.Series> { Line("OneDrive", 0, d.UsageByDay.Select(x => x.OneDrive)), Line("SharePoint", 1, d.UsageByDay.Select(x => x.SharePoint)) }, 190), null));
            }
            Findings(sp, Usage);
            List<CloudUser> unused = CloudChecks.Unused(d);
            if (d.Users != null && d.Services365 != null)
                sp.Children.Add(SectionPage.Block("Licensed people without activity for " + CloudData.UnusedDays + " days", Glyph.Key, Short(unused.Select(u => new GridRow(u.Name, u.Upn, string.Join(", ", CloudChecks.SkuList(d, u).ToArray()), u.Activity.Last.HasValue ? CloudText.Date(u.Activity.Last) : "None", d.SignInsRead ? CloudText.Date(u.LastSignIn) : "-").WithTag(u.Upn)),
                    d.NamesHidden ? "Can't be shown while names are hidden." : "Everybody with a license uses it.", "Name|*", "Address|1.2*", "Licenses|1.2*", "Last activity|110", "Last sign-in|110")));
            if (d.Activity != null)
                sp.Children.Add(SectionPage.Block("Activity by person", Glyph.User, Table(d.Activity.OrderByDescending(a => a.Sent + a.Chats + a.ChannelMessages + a.Meetings + a.Files).Take(MaxRows).Select(a =>
                    new GridRow(a.Upn, N(a.Sent), N(a.Received), N(a.Chats), N(a.ChannelMessages), N(a.Meetings), N(a.Calls), N(a.Files), a.Last.HasValue ? CloudText.Date(a.Last) : "-").WithTag(a.Upn)).ToList(),
                    "No activity.", "people", "Person|*", "Mail sent|85", "Received|85", "Chats|75", "Channel posts|105", "Meetings|85", "Calls|70", "Files|70", "Last activity|110")));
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

        static string StatusColor(string s)
        {
            switch (s)
            {
                case "delivered": case "expanded": return DashboardService.Blue;
                case "failed": return DashboardService.Red;
                case "quarantined": case "filteredAsSpam": return DashboardService.Amber;
                default: return DashboardService.Gray;
            }
        }

        void MailPage(StackPanel sp)
        {
            Intro(sp, "Mail by day and person comes from Microsoft's usage reports (last " + CloudData.UsageDays + " days). Delivery, spam and quarantine come from the message trace (last " + CloudData.MailDays + " days, one line per recipient).");
            HiddenNames(sp);
            List<MailTrace> l = d.Traces;
            if (l != null)
            {
                int failed = l.Count(t => t.Status == "failed"), quarantined = l.Count(t => t.Status == "quarantined"), junk = l.Count(t => t.Status == "filteredAsSpam");
                Tiles(sp, Tile(Glyph.Mail, N(l.Count), "Messages", "last " + CloudData.MailDays + " days", null, null),
                    Tile(Glyph.Error, N(failed), "Not delivered", Pct(failed, l.Count) + " of all", failed * 20 >= Math.Max(1, l.Count) ? Severity.Warning : (Severity?)null, null),
                    Tile(Glyph.Shield, N(quarantined + junk), "Spam and phishing", N(quarantined) + " quarantined, " + N(junk) + " in junk mail", null, null),
                    d.OwnDomains == null ? null : Tile(Glyph.Globe, N(l.Count(t => !d.IsOwn(t.From))), "From outside", N(l.Count(t => d.IsOwn(t.From) && !d.IsOwn(t.To))) + " sent to outside", null, null));
            }
            else sp.Children.Add(U.Banner("The message trace could not be read, so delivery and spam aren't shown. See Not collected for what to do.", Glyph.Info, "InfoBg", "InfoFg"));

            Border trend = d.MailByDay == null || d.MailByDay.Count < 2 ? null : U.TitledCard("Mail per day", Glyph.Mail, TrendChart.Make(d.MailByDay.Select(x => x.Date).ToList(),
                new List<TrendChart.Series> { Line("Received", 0, d.MailByDay.Select(x => x.Received)), Line("Sent", 1, d.MailByDay.Select(x => x.Sent)) }, 190), null);
            Border status = l == null || l.Count == 0 ? null : U.TitledCard("What happened to it", Glyph.List, Charts.Bars(l.GroupBy(t => t.Status).OrderByDescending(g => g.Count()).Select(g => new DashItem(StatusText(g.Key), g.Count(), StatusColor(g.Key), null)).ToList(), null), null);
            Cards(sp, trend, status);
            Findings(sp, Mail);

            if (l != null)
            {
                Cards(sp, U.TitledCard("Most spam and phishing goes to", Glyph.User, Short(l.Where(Stopped).GroupBy(t => t.To, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(20).Select(g => new GridRow(g.Key, N(g.Count())).WithTag(g.Key)), "None was stopped.", "Recipient|*", "Messages|90"), null),
                    U.TitledCard("It comes from", Glyph.Globe, Short(l.Where(Stopped).GroupBy(t => MailTrace.DomainOf(t.From)).OrderByDescending(g => g.Count()).Take(20).Select(g => new GridRow(g.Key.Length == 0 ? "(no sender)" : g.Key, N(g.Count()))), "None was stopped.", "Sender domain|*", "Messages|90"), null));
                List<MailTrace> bad = l.Where(t => t.Status == "failed" || Stopped(t)).ToList();
                sp.Children.Add(SectionPage.Block(Newest(MaxRows, bad.Count, "Not delivered, quarantined or junk"), Glyph.Warning, Table(bad.Take(MaxRows).Select(t => new GridRow(CloudText.Time(t.When), t.From, t.To, t.Subject, StatusText(t.Status))
                    .Sev(t.Status == "failed" ? Severity.Critical : Severity.Warning).WithTag(d.IsOwn(t.From) ? t.From : t.To)).ToList(), "Every message was delivered.", "messages", "Time|140", "From|1.2*", "To|1.2*", "Subject|1.6*", "Result|130")));
            }
            if (d.Activity != null)
                Cards(sp, U.TitledCard("Top senders", Glyph.User, Short(d.Activity.Where(a => a.Sent > 0).OrderByDescending(a => a.Sent).Take(20).Select(a => new GridRow(a.Upn, N(a.Sent)).WithTag(a.Upn)), "No mail was sent.", "Person|*", "Sent|90"), null),
                    U.TitledCard("Top receivers", Glyph.User, Short(d.Activity.Where(a => a.Received > 0).OrderByDescending(a => a.Received).Take(20).Select(a => new GridRow(a.Upn, N(a.Received), N(a.Read)).WithTag(a.Upn)), "No mail was received.", "Person|*", "Received|90", "Read|80"), null));
        }

        // ------------------------------------------------------------ external sharing

        void SharingPage(StackPanel sp)
        {
            Intro(sp, "Who shares files with outsiders, and which guests are in the tenant. Microsoft's reports count the files; they don't name them.");
            HiddenNames(sp);
            List<CloudUser> guests = d.Users == null ? null : d.Users.Where(u => u.Guest).ToList();
            List<UserActivity> sharers = d.Activity == null ? null : d.Activity.Where(a => a.SharedOutside > 0).OrderByDescending(a => a.SharedOutside).ToList();
            List<CloudTeam> teams = d.Teams == null || d.Teams.Count > 0 && !d.Teams.Any(t => t.InReport) ? null :   // guests come from a usage report
                 d.Teams.Where(t => t.Guests > 0).OrderByDescending(t => t.Guests).ToList();
            Tiles(sp, sharers == null ? null : Tile(Glyph.Link, N(sharers.Sum(a => a.SharedOutside)), "Files shared outside", "last " + CloudData.UsageDays + " days", null, null),
                sharers == null ? null : Tile(Glyph.User, N(sharers.Count), "People sharing outside", "of " + N(d.Activity.Count), null, null),
                guests == null ? null : Tile(Glyph.Globe, N(guests.Count), "Guests", N(guests.Count(g => !g.Enabled)) + " blocked", null, null),
                teams == null ? null : Tile(Glyph.Group, N(teams.Count), "Teams with guests", "of " + N(d.Teams.Count), null, null));
            Findings(sp, Sharing);
            if (sharers != null)
                sp.Children.Add(SectionPage.Block("Who shares outside the organization", Glyph.Link, Table(sharers.Take(MaxRows).Select(a =>
                {
                    GridRow r = new GridRow(a.Upn, N(a.SharedOutside), N(a.SharedInside), N(a.Files), a.Last.HasValue ? CloudText.Date(a.Last) : "-").WithTag(a.Upn);
                    return a.SharedOutside >= CloudChecks.HeavySharing ? r.Sev(Severity.Warning) : r;
                }).ToList(), "Nobody shared a file outside.", "people", "Person|*", "Shared outside|120", "Shared inside|110", "Files used|90", "Last activity|110")));
            if (teams != null) sp.Children.Add(SectionPage.Block("Teams with guests", Glyph.Group, Short(teams.Select(t => new GridRow(t.Name, N(t.Guests), t.Public ? "Public" : "Private", CloudText.Date(t.LastActivity))), "No team has guests.", "Team|*", "Guests|80", "Access|90", "Last activity|110")));
            if (guests != null)
                sp.Children.Add(SectionPage.Block("Guests", Glyph.User, Table(guests.OrderBy(g => g.LastSignIn ?? DateTime.MinValue).Take(MaxRows).Select(g => new GridRow(g.Name, GuestAddress(g.Upn), g.Enabled ? "Allowed" : "Blocked", CloudText.Date(g.Created), !d.SignInsRead ? "-" : g.LastSignIn.HasValue ? CloudText.Date(g.LastSignIn) : "Never").WithTag(g.Upn)).ToList(),
                    "There are no guests.", "guests", "Name|*", "Address|1.3*", "Sign-in|80", "Invited|110", "Last sign-in|110")));
        }

        /// <summary>"sam_fabrikam.com#EXT#@contoso.onmicrosoft.com" to "sam@fabrikam.com".</summary>
        static string GuestAddress(string upn)
        {
            int i = upn.IndexOf("#EXT#", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return upn;
            string s = upn.Substring(0, i);
            int at = s.LastIndexOf('_');
            return at < 0 ? s : s.Substring(0, at) + "@" + s.Substring(at + 1);
        }

        // ------------------------------------------------------------ Defender alerts

        static string Source(string s)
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

        void AlertPage(StackPanel sp)
        {
            Intro(sp, "Alerts from Microsoft Defender and Entra ID Protection over the last " + CloudData.AuditDays + " days: phishing, malware, new forwarding rules, unusual activity. Which ones exist depends on the licenses.");
            List<SecurityAlert> open = d.Alerts.Where(a => a.Open).OrderBy(a => a.Severity == "high" ? 0 : a.Severity == "medium" ? 1 : 2).ToList();
            Tiles(sp, Tile(Glyph.Warning, N(open.Count), "Open", N(open.Count(a => a.Severity == "high")) + " high, " + N(open.Count(a => a.Severity == "medium")) + " medium", open.Count == 0 ? Severity.OK : open[0].Severity == "high" ? Severity.Critical : Severity.Warning, null),
                Tile(Glyph.Check, N(d.Alerts.Count - open.Count), "Resolved", "last " + CloudData.AuditDays + " days", null, null));
            if (open.Count == 0) sp.Children.Add(U.Banner("No open alerts.", Glyph.Check, "OkBg", "OkFg"));
            const int cards = 20;
            foreach (SecurityAlert a in open.Take(cards)) sp.Children.Add(AuditView.FindingCard(Card(a), openUser));
            if (d.Alerts.Count > 0)
                sp.Children.Add(SectionPage.Block("All alerts", Glyph.Shield, Table(d.Alerts.Select(a =>
                {
                    GridRow r = new GridRow(a.Created.HasValue ? CloudText.Time(a.Created.Value) : "-", a.Title, CloudText.Words(a.Severity), CloudText.Words(a.Status), Source(a.Source), string.Join(", ", a.Users.ToArray())).WithTag(a.Users.FirstOrDefault());
                    return !a.Open ? r : a.Severity == "high" ? r.Sev(Severity.Critical) : a.Severity == "medium" ? r.Sev(Severity.Warning) : r;
                }).ToList(), "None.", "alerts", "Time|140", "Alert|1.8*", "Severity|90", "Status|100", "Source|1.1*", "People|1.3*")));
        }

        static DomainAudit.Finding Card(SecurityAlert a)
        {
            return new DomainAudit.Finding
            {
                Id = "M365-ALERT", Severity = a.Severity == "high" ? "High" : a.Severity == "medium" ? "Medium" : "Low", Category = Source(a.Source), Title = a.Title,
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
