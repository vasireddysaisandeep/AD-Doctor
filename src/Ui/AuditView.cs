using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>
    /// Domain-wide "Health" page: the read-only security and configuration check,
    /// shown natively. Affected objects open in the object view, so a finding leads straight to its fix.
    /// </summary>
    public class AuditView
    {
        static readonly string[] Sevs = { "Critical", "High", "Medium", "Low" };

        readonly AuditResult r;
        readonly Action<string, string> open;      // (kind, value): "sam", "gpoguid" or "gponame"
        // Kept on the result (like the section), so Back from an affected object returns to the same filtered list.
        string sevFilter { get { return r.SevFilter; } set { r.SevFilter = value; } }
        string catFilter { get { return r.CatFilter; } set { r.CatFilter = value; } }

        public FrameworkElement Root { get; private set; }

        // ============================================================ colours

        static string SevHex(string s)
        {
            switch (s) { case "Critical": return "#E5484D"; case "High": return "#F07B3F"; case "Medium": return "#E8A13A"; default: return "#5B6CF0"; }
        }

        static string SevFgHex(string s)
        {
            if (Theme.Dark)
                switch (s) { case "Critical": return "#FF8E8E"; case "High": return "#FFA66E"; case "Medium": return "#FFC964"; default: return "#A6ACFF"; }
            switch (s) { case "Critical": return "#C8312B"; case "High": return "#B4501C"; case "Medium": return "#8A5A00"; default: return "#3F4AC4"; }
        }

        static Brush Tint(string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            c.A = Theme.Dark ? (byte)0x38 : (byte)0x22;
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        static Border SevChip(string sev)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(11);
            b.Padding = new Thickness(9, 2, 10, 2);
            b.Background = Tint(SevHex(sev));
            TextBlock t = U.Text(sev, 12, FontWeights.SemiBold, null);
            t.Foreground = Theme.Solid(SevFgHex(sev));
            b.Child = t;
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        // ============================================================ intro (before the first run)

        public static FrameworkElement Intro(string domain, Action run, string error, bool elevationTip)
        {
            StackPanel sp = new StackPanel();
            sp.MaxWidth = 760;
            sp.Margin = new Thickness(28, 40, 28, 28);
            sp.HorizontalAlignment = HorizontalAlignment.Center;

            Border ic = new Border();
            ic.Width = 56; ic.Height = 56; ic.CornerRadius = new CornerRadius(14);
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            ic.SetResourceReference(Border.BackgroundProperty, "Selected");
            FrameworkElement g = U.IconEl(Glyph.Health, 28, "Accent");
            g.HorizontalAlignment = HorizontalAlignment.Center;
            ic.Child = g;
            sp.Children.Add(ic);

            sp.Children.Add(U.M(U.Text("Health", 26, FontWeights.SemiBold, "Text"), 0, 16, 0, 4));
            sp.Children.Add(U.Wrap(U.Dim("A read-only security and configuration check of " + domain + ". Every finding is scored by severity, " +
                "comes with a recommendation, and lists the affected objects, which you can open here to fix them.", 14)));

            if (!string.IsNullOrEmpty(error))
                sp.Children.Add(U.M(U.Banner("The last health check failed: " + error, Glyph.Error, "CritBg", "CritFg"), 0, 16, 0, 0));
            if (elevationTip)
                sp.Children.Add(U.M(U.Banner("AD Doctor is running on a domain controller without administrator rights. " +
                    "To include the local service, LDAP signing and SMBv1 checks, restart it with Run as administrator.", Glyph.Warning, "WarnBg", "WarnFg"), 0, 16, 0, 0));

            string[][] areas =
            {
                new string[] { "Domain controllers", "Reachability, core services, Print Spooler, OS support, backup age, FSMO roles" },
                new string[] { "Replication", "Failing links and links not replicated in 24 hours" },
                new string[] { "Privileged access", "Admin groups (nested), Kerberoastable admins, krbtgt password age" },
                new string[] { "User accounts", "Stale, non-expiring or not-required passwords, AS-REP roastable, SPNs, SID history" },
                new string[] { "Computer accounts", "Stale, unsupported OS, unconstrained delegation, machine account quota" },
                new string[] { "Group Policy", "Unlinked and empty GPOs, GPP passwords in SYSVOL, SYSVOL state, FRS vs DFSR" },
                new string[] { "Security settings", "Password and lockout policy, LDAP signing, channel binding, SMBv1, LAPS, Recycle Bin" },
                new string[] { "Sites and trusts", "Sites without subnets or DCs, SID filtering, selective authentication" },
                new string[] { "DNS", "DC locator records, insecure dynamic updates, open zone transfers, scavenging and aging, forwarders" },
                new string[] { "DHCP", "Servers not answering, full scopes, failover state, missing gateway or DNS options, DHCP on DCs" },
                new string[] { "Compliance", "The results mapped to ISO 27001, NIST 800-53 and CSF, SOC 2, PCI DSS, HIPAA, CERT-In, GDPR and DPDP controls" }
            };
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < areas.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock k = U.Text(areas[i][0], 13, FontWeights.SemiBold, "Text");
                k.Margin = new Thickness(0, 5, 0, 5);
                k.VerticalAlignment = VerticalAlignment.Top;
                TextBlock v = U.Wrap(U.Dim(areas[i][1], 13));
                v.Margin = new Thickness(0, 5, 0, 5);
                Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                grid.Children.Add(k); grid.Children.Add(v);
            }
            Border card = U.TitledCard("What it checks", Glyph.List, grid, null);
            card.Margin = new Thickness(0, 20, 0, 18);
            sp.Children.Add(card);

            Button go = U.Btn("Run health check", Glyph.Shield, run, "AccentBtn");
            go.HorizontalAlignment = HorizontalAlignment.Left;
            go.Padding = new Thickness(18, 9, 18, 9);
            sp.Children.Add(go);
            sp.Children.Add(U.M(U.Wrap(U.Dim("Nothing in the directory is changed. It usually takes one to five minutes, longer in large domains. " +
                "Service, LDAP signing, SMBv1 and backup checks need administrator rights on the domain controllers, DNS needs DnsAdmins and DHCP needs DHCP Users; " +
                "anything that cannot be read is listed as not collected, never as a pass or a failure.", 12.5)), 0, 12, 0, 0));

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = sp;
            return sv;
        }

        // ============================================================ results

        /// <summary>The Health menu, in report order. Each section lists its own findings first, then the collected data.</summary>
        static readonly string[] Sections =
        {
            "Overview", "Findings", "Compliance", "Domain controllers", "Replication", "Privileged access", "User accounts",
            "Computer accounts", "Group Policy", "Security settings", "Sites and trusts", "DNS", "DHCP", "Not collected"
        };

        /// <summary>Finding categories shown under each section.</summary>
        static string[] CategoriesOf(string section)
        {
            switch (section)
            {
                case "Domain controllers": return new string[] { "Domain Controllers" };
                case "Replication": return new string[] { "Replication" };
                case "Privileged access": return new string[] { "Privileged Access" };
                case "User accounts": return new string[] { "User Accounts" };
                case "Computer accounts": return new string[] { "Computer Accounts" };
                case "Group Policy": return new string[] { "Group Policy" };
                case "Security settings": return new string[] { "Security Settings" };
                case "Sites and trusts": return new string[] { "Sites", "Trusts" };
                case "DNS": return new string[] { NetChecks.DnsCategory };
                case "DHCP": return new string[] { NetChecks.DhcpCategory };
                default: return new string[0];
            }
        }

        static string SectionOf(string category)
        {
            foreach (string s in Sections)
                if (Array.IndexOf(CategoriesOf(s), category) >= 0) return s;
            return "Findings";
        }

        static string SectionGlyph(string s)
        {
            switch (s)
            {
                case "Overview": return Glyph.Dashboard;
                case "Findings": return Glyph.Warning;
                case "Compliance": return Glyph.Report;
                case "Domain controllers": return Glyph.Server;
                case "Replication": return Glyph.Refresh;
                case "Privileged access": return Glyph.Key;
                case "User accounts": return Glyph.User;
                case "Computer accounts": return Glyph.Computer;
                case "Group Policy": return Glyph.Gpo;
                case "Security settings": return Glyph.Shield;
                case "Sites and trusts": return Glyph.Org;
                case "DNS": return Glyph.Dns;
                case "DHCP": return Glyph.Dhcp;
                default: return Glyph.Info;
            }
        }

        readonly Dictionary<string, RadioButton> menu = new Dictionary<string, RadioButton>();
        readonly ScrollViewer bodyScroll = new ScrollViewer();
        StackPanel filterHost, list;

        public AuditView(AuditResult result, Action<string, string> open, Action rerun)
        {
            r = result;
            this.open = open;

            DockPanel root = new DockPanel();

            // ---------------- header
            DockPanel head = new DockPanel();
            head.Margin = new Thickness(28, 22, 28, 14);
            DockPanel.SetDock(head, Dock.Top);
            StackPanel btns = U.Row(U.Btn("Run again", Glyph.Refresh, rerun, "Btn"));
            btns.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(btns, Dock.Right);
            head.Children.Add(btns);
            StackPanel titles = new StackPanel();
            titles.Children.Add(U.Text("Health", 26, FontWeights.SemiBold, "Text"));
            TimeSpan took = r.Finished - r.Started;
            titles.Children.Add(U.Trim(U.Dim(r.Domain + "   ·   run " + r.Finished.ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture) +
                " in " + (took.TotalMinutes >= 1 ? ((int)took.TotalMinutes) + " min " + took.Seconds + " s" : ((int)took.TotalSeconds) + " s") +
                "   ·   " + (r.Data.Meta.Collector ?? ""), 13)));
            if (r.PreviousTotal.HasValue)
            {
                int delta = r.Findings.Count - r.PreviousTotal.Value;
                string when = r.PreviousRun.HasValue ? r.PreviousRun.Value.ToLocalTime().ToString("dd MMM yyyy", CultureInfo.CurrentCulture) : "the last run";
                Border ch = delta < 0 ? U.Chip(N(-delta) + " fewer findings than on " + when, Glyph.Check, "OkBg", "OkFg")
                          : delta > 0 ? U.Chip(N(delta) + " more findings than on " + when, Glyph.Warning, "WarnBg", "WarnFg")
                          : U.Chip("Same number of findings as on " + when, Glyph.Info, "Surface2", "TextDim");
                ch.HorizontalAlignment = HorizontalAlignment.Left;
                ch.Margin = new Thickness(0, 8, 0, 0);
                titles.Children.Add(ch);
            }
            head.Children.Add(titles);
            root.Children.Add(head);

            // ---------------- section menu
            StackPanel nav = new StackPanel();
            nav.Margin = new Thickness(0, 0, 10, 0);
            foreach (string s in Sections)
            {
                string sec = s;
                int count = sec == "Findings" ? r.Findings.Count : sec == "Not collected" ? r.Data.Errors.Count : CountIn(sec);
                RadioButton rb = new RadioButton();
                Style st = U.S("Nav");
                if (st != null) rb.Style = st;
                rb.GroupName = "health-sections";
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(U.Icon(SectionGlyph(sec), 14, null));
                TextBlock t = U.Trim(U.Text(sec, 13, FontWeights.Normal, null));
                t.Margin = new Thickness(10, 0, 6, 0);
                Grid.SetColumn(t, 1);
                g.Children.Add(t);
                if (sec != "Overview" && count > 0)
                {
                    string worst = sec == "Not collected" ? null : WorstIn(sec);
                    Border badge = U.Chip(N(count), null, worst == "Critical" ? "CritBg" : sec == "Not collected" || worst == "High" || worst == "Medium" ? "WarnBg" : "Surface2",
                        worst == "Critical" ? "CritFg" : sec == "Not collected" || worst == "High" || worst == "Medium" ? "WarnFg" : "TextDim");
                    badge.Margin = new Thickness(0);
                    Grid.SetColumn(badge, 2);
                    g.Children.Add(badge);
                }
                rb.Content = g;
                rb.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                rb.Click += delegate { Show(sec); };
                menu[sec] = rb;
                nav.Children.Add(rb);
            }
            Border navHost = new Border();
            navHost.Width = 230;
            navHost.Padding = new Thickness(18, 4, 0, 16);
            navHost.Child = nav;
            DockPanel.SetDock(navHost, Dock.Left);
            root.Children.Add(navHost);

            // ---------------- section body
            bodyScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            root.Children.Add(bodyScroll);

            Root = root;
            Show(string.IsNullOrEmpty(r.Section) || Array.IndexOf(Sections, r.Section) < 0 ? "Overview" : r.Section);
        }

        /// <summary>Opens one section of the Health menu. The choice is kept on the result, so Back from an object returns to it.</summary>
        void Show(string section)
        {
            r.Section = section;
            RadioButton rb;
            if (menu.TryGetValue(section, out rb)) rb.IsChecked = true;

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(8, 4, 28, 28);
            if (section != "Overview" && section != "Findings")
                sp.Children.Add(U.M(U.Text(section, 18, FontWeights.SemiBold, "Text"), 0, 0, 0, 12));

            switch (section)
            {
                case "Overview": Overview(sp); break;
                case "Findings":
                    filterHost = new StackPanel();
                    list = new StackPanel();
                    list.Margin = new Thickness(0, 4, 0, 0);
                    sp.Children.Add(filterHost);
                    sp.Children.Add(list);
                    Render();
                    break;
                case "Compliance": sp.Children.Add(new ComplianceView(r, open).Root); break;
                case "Domain controllers": SectionFindings(sp, section); DomainControllers(sp); break;
                case "Replication": SectionFindings(sp, section); Replication(sp); break;
                case "Privileged access": SectionFindings(sp, section); Privileged(sp); break;
                case "User accounts": SectionFindings(sp, section); Users(sp); break;
                case "Computer accounts": SectionFindings(sp, section); Computers(sp); break;
                case "Group Policy": SectionFindings(sp, section); GroupPolicy(sp); break;
                case "Security settings": SectionFindings(sp, section); SecuritySettings(sp); break;
                case "Sites and trusts": SectionFindings(sp, section); SitesAndTrusts(sp); break;
                case "DNS": SectionFindings(sp, section); DnsSummary(sp); break;
                case "DHCP": SectionFindings(sp, section); DhcpSummary(sp); break;
                default: NotCollected(sp); break;
            }
            bodyScroll.Content = sp;
            bodyScroll.ScrollToTop();
        }

        int CountIn(string section)
        {
            string[] cats = CategoriesOf(section);
            int n = 0;
            foreach (DomainAudit.Finding f in r.Findings) if (Array.IndexOf(cats, f.Category) >= 0) n++;
            return n;
        }

        string WorstIn(string section)
        {
            string[] cats = CategoriesOf(section);
            int best = 99; string worst = null;
            foreach (DomainAudit.Finding f in r.Findings)
            {
                if (Array.IndexOf(cats, f.Category) < 0) continue;
                int i = Array.IndexOf(Sevs, f.Severity);
                if (i >= 0 && i < best) { best = i; worst = f.Severity; }
            }
            return worst;
        }

        // ============================================================ sections

        void Overview(StackPanel sp)
        {
            if (r.Data.Errors.Count > 0)
            {
                Border b = U.Banner(r.Data.Errors.Count + " check(s) could not be collected, so they are left out of the findings rather than reported as passed. " +
                    "See Not collected for the reasons.", Glyph.Warning, "WarnBg", "WarnFg");
                b.Cursor = Cursors.Hand;
                b.MouseLeftButtonUp += delegate { Show("Not collected"); };
                sp.Children.Add(U.M(b, 0, 0, 12, 12));
            }

            // ---------------- score, severity donut, trend
            WrapPanel top = new WrapPanel();
            top.Children.Add(Card("Health score", Glyph.Health, ScoreCard(), 330));
            top.Children.Add(Card("Findings by severity", Glyph.Warning, SeverityDonut(), 400));
            top.Children.Add(Card("Trend", Glyph.History, TrendChart(), 400));
            sp.Children.Add(top);

            // ---------------- one tile per area
            WrapPanel tiles = new WrapPanel();
            foreach (string s in Sections)
            {
                if (CategoriesOf(s).Length == 0) continue;
                string sec = s;
                int n = CountIn(sec);
                string w = WorstIn(sec);
                bool noDhcp = sec == "DHCP" && n == 0 && NoDhcpServers;
                tiles.Children.Add(DashboardView.Tile(SectionGlyph(sec), N(n), sec,
                    noDhcp ? "no DHCP server found" : n == 0 ? "all checks passed" : "impact: " + w.ToLowerInvariant(),
                    noDhcp ? (Severity?)null : TileSev(n, w), delegate { Show(sec); }));
            }
            if (r.Data.Errors.Count > 0)
                tiles.Children.Add(DashboardView.Tile(Glyph.Info, N(r.Data.Errors.Count), "Not collected", "checks that could not run",
                    Severity.Warning, delegate { Show("Not collected"); }));
            sp.Children.Add(tiles);

            // ---------------- areas, DCs, compliance
            WrapPanel mid = new WrapPanel();
            mid.Margin = new Thickness(0, 6, 0, 0);
            mid.Children.Add(Card("Findings by area", Glyph.List, AreaBars(), 520));
            mid.Children.Add(Card("Domain controllers", Glyph.Server, DcStatus(), 400));
            mid.Children.Add(Card("Compliance", Glyph.Report, ComplianceSummary(), 520));
            mid.Children.Add(Card("Domain summary", Glyph.Info, Summary(), 400));
            sp.Children.Add(mid);

            // ---------------- the most urgent findings, so the overview answers "what do I fix first"
            List<DomainAudit.Finding> first = new List<DomainAudit.Finding>();
            foreach (DomainAudit.Finding f in r.Findings)
                if ((f.Severity == "Critical" || f.Severity == "High") && first.Count < 5) first.Add(f);
            sp.Children.Add(U.M(U.Text(first.Count > 0 ? "Fix first" : "No critical or high findings", 16, FontWeights.SemiBold, "Text"), 0, 8, 0, 10));
            foreach (DomainAudit.Finding f in first) sp.Children.Add(FindingCard(f, open));
            if (first.Count > 0 && r.Findings.Count > first.Count)
            {
                Button all = U.Btn("Show all " + N(r.Findings.Count) + " findings", Glyph.ChevronRight, delegate { sevFilter = null; catFilter = null; Show("Findings"); }, "Btn");
                all.HorizontalAlignment = HorizontalAlignment.Left;
                sp.Children.Add(all);
            }
        }

        static Severity? TileSev(int count, string worst)
        {
            if (count == 0) return Severity.OK;
            switch (worst) { case "Critical": return Severity.Critical; case "High": case "Medium": return Severity.Warning; default: return Severity.Info; }
        }

        // ============================================================ overview charts

        FrameworkElement ScoreCard()
        {
            int score = AuditService.Score(Count("Critical", null), Count("High", null), Count("Medium", null), Count("Low", null));
            string color = AuditService.ScoreColor(score);
            StackPanel sp = new StackPanel();
            FrameworkElement gauge = Charts.Gauge(score, 100, color, 150, "out of 100");
            gauge.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(gauge);

            Border grade = new Border();
            grade.CornerRadius = new CornerRadius(11);
            grade.Padding = new Thickness(12, 3, 12, 3);
            grade.Background = Tint(color);
            grade.HorizontalAlignment = HorizontalAlignment.Center;
            grade.Margin = new Thickness(0, 6, 0, 0);
            TextBlock gt = U.Text("Grade " + AuditService.Grade(score) + "   ·   " + AuditService.Rating(score), 12.5, FontWeights.SemiBold, null);
            gt.Foreground = Theme.Solid(color);
            grade.Child = gt;
            sp.Children.Add(grade);

            RunStat prev = r.History.Count >= 2 ? r.History[r.History.Count - 2] : null;
            if (prev != null)
            {
                int d = score - prev.Score;
                string when = prev.Run.ToLocalTime().ToString("dd MMM", CultureInfo.CurrentCulture);
                Border ch = d > 0 ? U.Chip("up " + d + " since " + when, Glyph.Check, "OkBg", "OkFg")
                          : d < 0 ? U.Chip("down " + (-d) + " since " + when, Glyph.Warning, "WarnBg", "WarnFg")
                          : U.Chip("same as on " + when, Glyph.Info, "Surface2", "TextDim");
                ch.HorizontalAlignment = HorizontalAlignment.Center;
                ch.Margin = new Thickness(0, 8, 0, 0);
                sp.Children.Add(ch);
            }
            TextBlock how = U.Wrap(U.Dim("100 means no findings. Each finding lowers the score, Critical the most and Low the least, and any Critical finding keeps it under 75. Checks that could not run do not count.", 11.5));
            how.TextAlignment = TextAlignment.Center;
            how.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(how);
            return sp;
        }

        FrameworkElement SeverityDonut()
        {
            List<DashItem> items = new List<DashItem>();
            foreach (string s in Sevs) items.Add(new DashItem(s, Count(s, null), SevHex(s), s));
            if (r.Findings.Count == 0)
                return U.Banner("No findings. Every check that could run passed.", Glyph.Check, "OkBg", "OkFg");
            return Charts.DonutWithLegend(items, "findings", delegate (DashItem i)
            {
                if (i == null || i.Count == 0) return;
                sevFilter = i.ListKey; catFilter = null; Show("Findings");
            });
        }

        FrameworkElement TrendChart()
        {
            StackPanel sp = new StackPanel();
            if (r.History.Count < 2)
            {
                sp.Children.Add(U.Wrap(U.Dim("This is the first run of the health check for " + r.Domain + " on this PC. " +
                    "Run it again after fixing findings and the score and finding counts of each run appear here, up to the last " + AuditService.HistoryRuns + ".", 12.5)));
                if (r.PreviousTotal.HasValue)
                    sp.Children.Add(U.M(U.Dim("Earlier run: " + N(r.PreviousTotal.Value) + " findings.", 12.5), 0, 8, 0, 0));
                return sp;
            }
            List<Charts.Column> cols = new List<Charts.Column>();
            for (int i = 0; i < r.History.Count; i++)
            {
                RunStat h = r.History[i];
                Charts.Column c = new Charts.Column();
                DateTime local = h.Run.ToLocalTime();
                c.Label = local.ToString("dd MMM", CultureInfo.CurrentCulture);
                c.Top = h.Score.ToString(CultureInfo.CurrentCulture);
                c.Highlight = i == r.History.Count - 1;
                c.Parts.Add(new DashItem("Critical", h.Critical, SevHex("Critical"), null));
                c.Parts.Add(new DashItem("High", h.High, SevHex("High"), null));
                c.Parts.Add(new DashItem("Medium", h.Medium, SevHex("Medium"), null));
                c.Parts.Add(new DashItem("Low", h.Low, SevHex("Low"), null));
                c.Tip = local.ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture) + (c.Highlight ? " (this run)" : "") +
                    "\nScore " + h.Score + ", " + h.Total + " findings: " + h.Critical + " critical, " + h.High + " high, " + h.Medium + " medium, " + h.Low + " low";
                cols.Add(c);
            }
            sp.Children.Add(Charts.Columns(cols, 170));
            sp.Children.Add(U.M(Charts.Key(new DashItem("Critical", 0, SevHex("Critical"), null), new DashItem("High", 0, SevHex("High"), null),
                new DashItem("Medium", 0, SevHex("Medium"), null), new DashItem("Low", 0, SevHex("Low"), null)), 0, 10, 0, 0));
            sp.Children.Add(U.Wrap(U.Dim("Findings per run, with the score above each column. Kept on this PC only.", 11.5)));
            return sp;
        }

        FrameworkElement AreaBars()
        {
            List<Charts.StackRow> rows = new List<Charts.StackRow>();
            foreach (string s in Sections)
            {
                string[] cats = CategoriesOf(s);
                if (cats.Length == 0) continue;
                Charts.StackRow row = new Charts.StackRow();
                row.Label = s; row.Key = s; row.Note = s == "DHCP" && NoDhcpServers ? "no server" : "passed";
                foreach (string sev in Sevs)
                {
                    int n = 0;
                    foreach (DomainAudit.Finding f in r.Findings) if (f.Severity == sev && Array.IndexOf(cats, f.Category) >= 0) n++;
                    row.Parts.Add(new DashItem(sev, n, SevHex(sev), null));
                }
                rows.Add(row);
            }
            StackPanel sp = new StackPanel();
            sp.Children.Add(Charts.StackedBars(rows, delegate (Charts.StackRow row) { Show(row.Key); }));
            sp.Children.Add(U.M(Charts.Key(new DashItem("Critical", 0, SevHex("Critical"), null), new DashItem("High", 0, SevHex("High"), null),
                new DashItem("Medium", 0, SevHex("Medium"), null), new DashItem("Low", 0, SevHex("Low"), null)), 8, 10, 0, 0));
            return sp;
        }

        /// <summary>One line per DC: a status dot, its site and roles, and what is wrong with it, if anything.</summary>
        FrameworkElement DcStatus()
        {
            StackPanel sp = new StackPanel();
            int up = 0, warn = 0;
            List<UIElement> lines = new List<UIElement>();
            foreach (DomainAudit.DcInfo d in r.Data.DCs)
            {
                List<string> issues = new List<string>();
                if (d.Reachable && d.RemoteCollected)
                    foreach (KeyValuePair<string, string> kv in d.Services)
                    {
                        if (kv.Key == "Spooler") { if (kv.Value == "Running") issues.Add("Spooler running"); continue; }
                        if (kv.Value != "Running" && kv.Value != "NotInstalled") issues.Add(kv.Key + " " + kv.Value.ToLowerInvariant());
                    }
                if (d.SMB1 == true) issues.Add("SMBv1 on");
                if (d.BackupCollected && (!d.LastBackup.HasValue || (DateTime.UtcNow - d.LastBackup.Value).TotalDays > 7))
                    issues.Add(d.LastBackup.HasValue ? "backup " + (int)(DateTime.UtcNow - d.LastBackup.Value).TotalDays + " days old" : "never backed up");
                if (d.Reachable) up++;
                if (d.Reachable && issues.Count > 0) warn++;
                string color = !d.Reachable ? DashboardService.Red : issues.Count > 0 ? DashboardService.Amber : DashboardService.Green;

                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Border dot = new Border();
                dot.Width = 9; dot.Height = 9; dot.CornerRadius = new CornerRadius(5);
                dot.HorizontalAlignment = HorizontalAlignment.Left;
                dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Margin = new Thickness(0, 5, 0, 0);
                dot.Background = Theme.Solid(color);
                StackPanel txt = new StackPanel();
                DockPanel line = new DockPanel();
                StackPanel roles = new StackPanel();
                roles.Orientation = Orientation.Horizontal;
                DockPanel.SetDock(roles, Dock.Right);
                if (d.Roles.Count > 0) roles.Children.Add(U.M(U.Chip(d.Roles.Count == 5 ? "All FSMO" : d.Roles.Count + " FSMO", null, "InfoBg", "InfoFg"), 6, 0, 0, 0));
                if (d.IsGC) roles.Children.Add(U.M(U.Chip("GC", null, "Surface2", "TextDim"), 6, 0, 0, 0));
                if (d.ReadOnly) roles.Children.Add(U.M(U.Chip("RODC", null, "Surface2", "TextDim"), 6, 0, 0, 0));
                line.Children.Add(roles);
                string name = string.IsNullOrEmpty(d.Name) ? (d.HostName ?? "?") : d.Name;
                TextBlock nm = U.Trim(U.Text(name, 13, FontWeights.SemiBold, "Text"));
                nm.ToolTip = (d.HostName ?? name) + (string.IsNullOrEmpty(d.OS) ? "" : "\n" + d.OS);
                line.Children.Add(nm);
                txt.Children.Add(line);
                string sub = (d.Site ?? "") + (!d.Reachable ? "   ·   unreachable" : issues.Count > 0 ? "   ·   " + string.Join(", ", issues.ToArray()) : "   ·   healthy");
                TextBlock st = U.Trim(U.Text(sub, 11.5, FontWeights.Normal, !d.Reachable ? "CritFg" : issues.Count > 0 ? "WarnFg" : "TextDim"));
                st.ToolTip = sub;
                txt.Children.Add(st);
                Grid.SetColumn(txt, 1);
                row.Children.Add(dot); row.Children.Add(txt);
                lines.Add(Charts.Clickable(row, delegate { Show("Domain controllers"); }, true));
            }
            if (r.Data.DCs.Count == 0) return U.Dim("Domain controllers were not collected.", 12.5);

            int total = r.Data.DCs.Count;
            List<DashItem> mix = new List<DashItem>();
            mix.Add(new DashItem("Healthy", up - warn, DashboardService.Green, null));
            mix.Add(new DashItem("Need attention", warn, DashboardService.Amber, null));
            mix.Add(new DashItem("Unreachable", total - up, DashboardService.Red, null));
            Grid head = new Grid();
            head.Margin = new Thickness(0, 0, 0, 8);
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            FrameworkElement donut = Charts.Donut(mix, 92, "DCs", delegate { Show("Domain controllers"); });
            donut.Margin = new Thickness(0, 0, 16, 0);
            head.Children.Add(donut);
            FrameworkElement legend = Charts.Legend(mix, delegate { Show("Domain controllers"); });
            legend.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(legend, 1);
            head.Children.Add(legend);
            sp.Children.Add(head);

            StackPanel list = new StackPanel();
            foreach (UIElement e in lines) list.Children.Add(e);
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.MaxHeight = 260;
            sv.Content = list;
            sp.Children.Add(sv);
            return sp;
        }

        /// <summary>Pass / fail / not assessed per framework, as stacked bars that open the framework.</summary>
        FrameworkElement ComplianceSummary()
        {
            try { if (r.Compliance == null) r.Compliance = Compliance.ComplianceEngine.Evaluate(r); }
            catch (Exception ex) { return U.Banner("The compliance mapping could not be worked out: " + ex.Message, Glyph.Warning, "WarnBg", "WarnFg"); }

            List<Charts.StackRow> rows = new List<Charts.StackRow>();
            foreach (Compliance.FrameworkResult f in r.Compliance)
            {
                Charts.StackRow row = new Charts.StackRow();
                row.Label = f.Framework.Name;
                row.Key = f.Framework.Key;
                row.Parts.Add(new DashItem("Controls fail", f.Count(Compliance.ControlStatus.Fail), DashboardService.Red, null));
                row.Parts.Add(new DashItem("Controls pass", f.Count(Compliance.ControlStatus.Pass), DashboardService.Green, null));
                row.Parts.Add(new DashItem("Controls not assessed", f.Count(Compliance.ControlStatus.NotAssessed), DashboardService.Gray, null));
                rows.Add(row);
            }
            StackPanel sp = new StackPanel();
            sp.Children.Add(Charts.StackedBars(rows, delegate (Charts.StackRow row) { r.ComplianceFramework = row.Key; Show("Compliance"); }));
            sp.Children.Add(U.M(Charts.Key(new DashItem("Fail", 0, DashboardService.Red, null), new DashItem("Pass", 0, DashboardService.Green, null),
                new DashItem("Not assessed", 0, DashboardService.Gray, null)), 8, 10, 0, 0));
            sp.Children.Add(U.M(U.Wrap(U.Dim("Controls per framework, from what AD Doctor can see in AD, DNS and DHCP. Evidence, not a certification.", 11.5)), 8, 0, 0, 0));
            return sp;
        }

        void SectionFindings(StackPanel sp, string section)
        {
            string[] cats = CategoriesOf(section);
            int n = 0;
            foreach (DomainAudit.Finding f in r.Findings)
            {
                if (Array.IndexOf(cats, f.Category) < 0) continue;
                sp.Children.Add(FindingCard(f, open));
                n++;
            }
            if (n == 0 && section == "DHCP" && NoDhcpServers)
                sp.Children.Add(U.Banner("No DHCP server is authorized in Active Directory, so no DHCP check could run. If DHCP is served by a router, firewall or another system, AD Doctor cannot read it.", Glyph.Info, "InfoBg", "InfoFg"));
            else if (n == 0) sp.Children.Add(U.Banner("No findings in this area. Every check here that could run passed.", Glyph.Check, "OkBg", "OkFg"));
            sp.Children.Add(new Border { Height = 8 });
        }

        void DomainControllers(StackPanel sp)
        {
            sp.Children.Add(Block("Domain controllers", Glyph.Server, DcTable()));
            DomainAudit.FsmoInfo f = r.Data.Domain.FSMO;
            sp.Children.Add(Block("FSMO roles", Glyph.Key, Kv(
                Pair("PDC emulator", f.PDC), Pair("RID master", f.RID), Pair("Infrastructure master", f.Infrastructure),
                Pair("Schema master", f.Schema), Pair("Domain naming master", f.Naming))));
        }

        void Replication(StackPanel sp)
        {
            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.ReplLink l in r.Data.Replication)
            {
                GridRow row = new GridRow(l.Server, l.Partner, l.Partition, When(l.LastSuccess), N(l.ConsecutiveFailures),
                    l.LastResult == 0 ? "Success" : "Error " + l.LastResult).WithTag(l.Server);
                if (l.ConsecutiveFailures > 0) row.Sev(Severity.Critical);
                else if (!l.LastSuccess.HasValue || (DateTime.UtcNow - l.LastSuccess.Value).TotalHours > 24) row.Sev(Severity.Warning);
                rows.Add(row);
            }
            sp.Children.Add(Block("Replication links", Glyph.Refresh, TableOf(rows, OpenComputer,
                "Server|140", "Partner|140", "Partition|*", "Last success|150", "Failures|80", "Last result|110")));
        }

        void Privileged(StackPanel sp)
        {
            DomainAudit.PrivInfo p = r.Data.Privileged;
            WrapPanel w = new WrapPanel();
            w.Children.Add(Card("Privileged groups", Glyph.Shield, PrivBars(), 460));
            DomainAudit.AdminAccount a = p.Administrator;
            w.Children.Add(Card("Key accounts", Glyph.Key, Kv(
                Pair("krbtgt password", p.KrbtgtPwdLastSet.HasValue ? "changed " + Days(p.KrbtgtPwdLastSet.Value) + " ago" : "Not collected"),
                Pair("Built-in Administrator", string.IsNullOrEmpty(a.Sam) ? "Not collected" : a.Sam + (a.Enabled ? ", enabled" : ", disabled")),
                Pair("Administrator password", a.PwdLastSet.HasValue ? "changed " + Days(a.PwdLastSet.Value) + " ago" : "-"),
                Pair("Administrator last logon", When(a.LastLogon))), 460));
            sp.Children.Add(w);

            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.PrivGroup g in p.Groups)
                foreach (DomainAudit.PrivMember m in g.Members)
                {
                    GridRow row = new GridRow(g.Name, m.Sam, m.Enabled ? "Yes" : "No", When(m.PwdLastSet), m.PwdNeverExpires ? "Yes" : "No",
                        m.HasSPN ? "Yes" : "No", When(m.LastLogon)).WithTag(m.Sam);
                    if (m.HasSPN) row.Sev(Severity.Warning);
                    rows.Add(row);
                }
            sp.Children.Add(Block("Members (nesting resolved)", Glyph.Group, TableOf(rows, OpenSam,
                "Group|190", "Account|160", "Enabled|80", "Password set|150", "Never expires|110", "SPN|60", "Last logon|*")));
        }

        void Users(StackPanel sp)
        {
            DomainAudit.UserInfo u = r.Data.Users;
            sp.Children.Add(Block("Summary", Glyph.User, Kv(
                Pair("Users", N(u.Enabled) + " enabled of " + N(u.Total)),
                Pair("Stale (inactive > " + r.Options.StaleUserDays + " days)", N(u.Stale.Count)),
                Pair("Password never expires", N(u.PwdNeverExpires.Count)),
                Pair("Password not required", N(u.PwdNotRequired.Count)),
                Pair("Reversible encryption", N(u.ReversibleEncryption.Count)),
                Pair("AS-REP roastable", N(u.AsRepRoastable.Count)),
                Pair("With SPNs (Kerberoastable)", N(u.Kerberoastable.Count)),
                Pair("With SID history", N(u.SIDHistory.Count)))));

            List<GridRow> issues = new List<GridRow>();
            AddNames(issues, u.PwdNotRequired, "Password not required", Severity.Critical);
            AddNames(issues, u.ReversibleEncryption, "Reversible encryption", Severity.Critical);
            AddNames(issues, u.AsRepRoastable, "AS-REP roastable", Severity.Critical);
            AddNames(issues, u.SIDHistory, "SID history", Severity.Warning);
            AddNames(issues, u.PwdNeverExpires, "Password never expires", Severity.Info);
            sp.Children.Add(Block("Account issues", Glyph.Warning, TableOf(issues, OpenSam, "Account|220", "Issue|*")));

            List<GridRow> kerb = new List<GridRow>();
            foreach (DomainAudit.SpnUser k in u.Kerberoastable)
            {
                GridRow row = new GridRow(k.Sam, k.SPN, k.Privileged ? "Yes" : "No").WithTag(k.Sam);
                if (k.Privileged) row.Sev(Severity.Critical);
                kerb.Add(row);
            }
            sp.Children.Add(Block("Kerberoastable accounts", Glyph.Key, TableOf(kerb, OpenSam, "Account|200", "Service principal name|*", "Privileged|90")));

            List<GridRow> stale = new List<GridRow>();
            foreach (DomainAudit.StaleUser s in u.Stale) stale.Add(new GridRow(s.Sam, When(s.LastLogon)).WithTag(s.Sam));
            sp.Children.Add(Block("Stale users", Glyph.Clock, TableOf(stale, OpenSam, "Account|240", "Last logon|*")));
        }

        void Computers(StackPanel sp)
        {
            DomainAudit.ComputerInfo c = r.Data.Computers;
            WrapPanel w = new WrapPanel();
            w.Children.Add(Card("Summary", Glyph.Computer, Kv(
                Pair("Computers", N(c.Enabled) + " enabled of " + N(c.Total)),
                Pair("Stale (inactive > " + r.Options.StaleComputerDays + " days)", N(c.Stale.Count)),
                Pair("Unsupported OS", N(c.Unsupported.Count)),
                Pair("Unconstrained delegation", N(c.UnconstrainedDelegation.Count)),
                Pair("Machine account quota", N(r.Data.Domain.MachineAccountQuota))), 460));
            List<DashItem> os = new List<DashItem>();
            string[] pal = { DashboardService.Blue, DashboardService.Teal, DashboardService.Purple, DashboardService.Orange, DashboardService.Pink, DashboardService.Green, DashboardService.Amber, DashboardService.Slate };
            for (int i = 0; i < c.OSBreakdown.Count && i < 10; i++)
                os.Add(new DashItem(c.OSBreakdown[i].OS ?? "Unknown", c.OSBreakdown[i].Count, pal[i % pal.Length], null));
            w.Children.Add(Card("Operating systems", Glyph.Computer, os.Count > 0 ? Charts.Bars(os, null) : (UIElement)U.Dim("Not collected.", 12.5), 460));
            sp.Children.Add(w);

            List<GridRow> un = new List<GridRow>();
            foreach (DomainAudit.NamedOS n in c.Unsupported) un.Add(new GridRow(n.Name, n.OS).WithTag(n.Name).Sev(Severity.Warning));
            sp.Children.Add(Block("Unsupported operating systems", Glyph.Warning, TableOf(un, OpenComputer, "Computer|220", "Operating system|*")));

            List<GridRow> ud = new List<GridRow>();
            foreach (string n in c.UnconstrainedDelegation) ud.Add(new GridRow(n).WithTag(n).Sev(Severity.Critical));
            sp.Children.Add(Block("Unconstrained delegation (not DCs)", Glyph.Key, TableOf(ud, OpenComputer, "Computer|*")));

            List<GridRow> st = new List<GridRow>();
            foreach (DomainAudit.StaleComputer s in c.Stale) st.Add(new GridRow(s.Name, s.OS, When(s.LastLogon)).WithTag(s.Name));
            sp.Children.Add(Block("Stale computers", Glyph.Clock, TableOf(st, OpenComputer, "Computer|200", "Operating system|*", "Last logon|150")));
        }

        void GroupPolicy(StackPanel sp)
        {
            DomainAudit.GpoInfo g = r.Data.GPO;
            if (g == null) { sp.Children.Add(U.Banner("Group Policy was not collected. See Not collected for the reason.", Glyph.Warning, "WarnBg", "WarnFg")); return; }
            sp.Children.Add(Block("Summary", Glyph.Gpo, Kv(
                Pair("GPOs", N(g.Total) + " in total, " + N(g.Linked) + " linked"),
                Pair("Unlinked", N(g.Unlinked.Count)), Pair("Empty", N(g.Empty.Count)), Pair("Disabled", N(g.Disabled.Count)),
                Pair("GPP passwords in SYSVOL", N(g.CPassword.Count)),
                Pair("SYSVOL share", g.SysvolMissing.Count > 0 ? "Not reachable on " + string.Join(", ", g.SysvolMissing.ToArray()) : g.SysvolNotTested > 0 ? "Not checked on " + g.SysvolNotTested + " server(s); see Not collected" : "Reachable on every DC"),
                Pair("SYSVOL replication", g.SysvolDFSR == true ? "DFSR" : g.SysvolDFSR == false ? "FRS" : "Not collected"))));

            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.GpoRef x in g.Unlinked) rows.Add(new GridRow(x.Name, "Unlinked", When(x.Modified)).WithTag(x.Name));
            foreach (DomainAudit.GpoRef x in g.Empty) rows.Add(new GridRow(x.Name, "Empty", When(x.Modified)).WithTag(x.Name));
            foreach (DomainAudit.GpoRef x in g.Disabled) rows.Add(new GridRow(x.Name, "All settings disabled", When(x.Modified)).WithTag(x.Name));
            sp.Children.Add(Block("GPOs to review", Glyph.Gpo, TableOf(rows, delegate (GridRow row) { string n = row.Tag as string; if (!string.IsNullOrEmpty(n)) open("gponame", n); },
                "GPO|*", "Issue|180", "Modified|150")));

            List<GridRow> cp = new List<GridRow>();
            foreach (DomainAudit.PathRef x in g.CPassword) cp.Add(new GridRow(x.Path).Sev(Severity.Critical));
            sp.Children.Add(Block("GPP passwords (cpassword) in SYSVOL", Glyph.Lock, TableOf(cp, null, "File|*")));
        }

        void SecuritySettings(StackPanel sp)
        {
            DomainAudit.SecurityInfo s = r.Data.Security;
            DomainAudit.PasswordPolicyInfo p = s.PasswordPolicy;
            WrapPanel w = new WrapPanel();
            w.Children.Add(Card("Default password policy", Glyph.Lock, Kv(
                Pair("Minimum length", p.MinLength + " characters"),
                Pair("Complexity", p.Complexity ? "On" : "Off"),
                Pair("Maximum age", p.MaxAgeDays == 0 ? "Never expires" : p.MaxAgeDays + " days"),
                Pair("History", p.History + " passwords"),
                Pair("Lockout", p.LockoutThreshold == 0 ? "Disabled" : "after " + p.LockoutThreshold + " bad attempts"),
                Pair("Reversible encryption", p.ReversibleEncryption ? "On" : "Off"),
                Pair("Fine-grained policies", N(s.FGPPCount))), 460));
            string laps = !s.LapsWindows && !s.LapsLegacy ? "Not deployed" : (s.LapsWindows && s.LapsLegacy ? "Windows LAPS and legacy LAPS" : s.LapsWindows ? "Windows LAPS" : "Legacy LAPS");
            w.Children.Add(Card("Domain features", Glyph.Shield, Kv(
                Pair("LAPS", laps),
                Pair("LAPS coverage", s.LapsEligible > 0 ? N(s.LapsCovered) + " of " + N(s.LapsEligible) + " computers (" + (int)Math.Round(100.0 * s.LapsCovered / s.LapsEligible) + "%)" : "-"),
                Pair("AD Recycle Bin", r.Data.Domain.RecycleBin == true ? "Enabled" : r.Data.Domain.RecycleBin == false ? "Not enabled" : "Not collected"),
                Pair("Domain functional level", r.Data.Domain.DomainMode),
                Pair("Forest functional level", r.Data.Domain.ForestMode)), 460));
            sp.Children.Add(w);

            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.DcInfo d in r.Data.DCs)
            {
                string signing = !d.Reachable ? "-" : !d.LdapCollected ? "Not collected" : d.LdapSigning == 2 ? "Required" : d.LdapSigning == 1 ? "Negotiated" : "None";
                string cbt = !d.Reachable ? "-" : !d.LdapCollected ? "Not collected" : d.ChannelBinding == 2 ? "Always" : d.ChannelBinding == 1 ? "When supported" : "Never";
                string smb = !d.Reachable ? "-" : !d.SMB1.HasValue ? "Not collected" : d.SMB1.Value ? "Enabled" : "Disabled";
                GridRow row = new GridRow(d.Name, signing, cbt, smb).WithTag(d.Name);
                if ((d.LdapCollected && d.LdapSigning != 2) || d.SMB1 == true) row.Sev(Severity.Critical);
                rows.Add(row);
            }
            sp.Children.Add(Block("Domain controller hardening", Glyph.Server, TableOf(rows, OpenComputer,
                "Domain controller|*", "LDAP signing|140", "LDAPS channel binding|170", "SMBv1|120")));
        }

        void SitesAndTrusts(StackPanel sp)
        {
            List<GridRow> sites = new List<GridRow>();
            foreach (DomainAudit.SiteInfo s in r.Data.Sites)
            {
                GridRow row = new GridRow(s.Name, N(s.Subnets), N(s.DCs));
                if (s.Subnets == 0) row.Sev(Severity.Warning);
                sites.Add(row);
            }
            sp.Children.Add(Block("Sites", Glyph.Globe, TableOf(sites, null, "Site|*", "Subnets|100", "Domain controllers|150")));

            List<GridRow> trusts = new List<GridRow>();
            foreach (DomainAudit.TrustInfo t in r.Data.Trusts)
            {
                GridRow row = new GridRow(t.Name, t.Direction, t.Type, t.IntraForest ? "Yes" : "No", t.ForestTransitive ? "Yes" : "No",
                    t.SIDFiltering ? "On" : "Off", t.SelectiveAuth ? "On" : "Off");
                if (!t.IntraForest && !t.SIDFiltering) row.Sev(Severity.Critical);
                trusts.Add(row);
            }
            sp.Children.Add(Block("Trusts", Glyph.Link, TableOf(trusts, null,
                "Trusted domain|*", "Direction|110", "Type|110", "Same forest|100", "Forest trust|100", "SID filtering|110", "Selective auth|110")));
        }

        void DnsSummary(StackPanel sp)
        {
            DnsData d = r.Dns;
            if (d == null) { sp.Children.Add(U.Dim("DNS was not checked in this run.", 12.5)); return; }
            int up = 0, scav = 0, cf = 0, zones = 0;
            foreach (DnsServerInfo s in d.Servers) { if (s.Reachable) up++; if (s.ScavengingHours > 0) scav++; }
            foreach (DnsZoneInfo z in d.Zones) { if (z.IsSystem) continue; if (z.ZoneType == 4) cf++; else zones++; }
            sp.Children.Add(Block("DNS summary", Glyph.Dns, Kv(
                Pair("DNS servers read", up + " of " + d.Servers.Count),
                Pair("Zones", d.ZoneServer == null ? "Not collected" : zones + " (read from " + d.ZoneServer + ")"),
                Pair("Conditional forwarders", d.ZoneServer == null ? "Not collected" : cf.ToString(CultureInfo.CurrentCulture)),
                Pair("Servers that scavenge", scav.ToString(CultureInfo.CurrentCulture)))));
            Button b = U.Btn("Open DNS", Glyph.ChevronRight, delegate { open("page", "DNS"); }, "Btn");
            b.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(b);
        }

        /// <summary>True when DHCP was checked but no server is authorized in AD: nothing was assessed, so nothing "passed".</summary>
        bool NoDhcpServers { get { return r.Dhcp == null || r.Dhcp.Servers.Count == 0; } }

        void DhcpSummary(StackPanel sp)
        {
            DhcpData d = r.Dhcp;
            if (d == null) { sp.Children.Add(U.Dim("DHCP was not checked in this run.", 12.5)); return; }
            int up = 0, scopes = 0, fo = 0;
            foreach (DhcpServerInfo s in d.Servers) { if (s.Reachable) up++; scopes += s.Scopes.Count; fo += s.Failover.Count; }
            sp.Children.Add(Block("DHCP summary", Glyph.Dhcp, Kv(
                Pair("Authorized servers", d.Servers.Count == 0 ? "None authorized in Active Directory" : up + " of " + d.Servers.Count + " answered"),
                Pair("Scopes", scopes.ToString(CultureInfo.CurrentCulture)),
                Pair("Failover relationships", fo.ToString(CultureInfo.CurrentCulture)))));
            Button b = U.Btn("Open DHCP", Glyph.ChevronRight, delegate { open("page", "DHCP"); }, "Btn");
            b.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(b);
        }

        void NotCollected(StackPanel sp)
        {
            if (r.Data.Errors.Count == 0)
            {
                sp.Children.Add(U.Banner("Every check was collected.", Glyph.Check, "OkBg", "OkFg"));
                return;
            }
            sp.Children.Add(U.Banner("These checks could not run, so they are left out of the findings. They are never reported as a pass or a failure. " +
                "Most need administrator rights on the domain controllers, or WMI/RPC and SMB 445 open to them.", Glyph.Info, "Surface2", "TextDim"));
            sp.Children.Add(Block("Checks not collected", Glyph.Warning, ErrorTable()));
        }

        // ============================================================ section helpers

        void OpenSam(GridRow row) { string n = row.Tag as string; if (!string.IsNullOrEmpty(n)) open("sam", n); }

        void OpenComputer(GridRow row)
        {
            string n = row.Tag as string;
            if (string.IsNullOrEmpty(n)) return;
            n = n.Split('.')[0];
            open("sam", n.EndsWith("$", StringComparison.Ordinal) ? n : n + "$");
        }

        static void AddNames(List<GridRow> rows, List<string> names, string issue, Severity sev)
        {
            foreach (string n in names)
            {
                GridRow row = new GridRow(n, issue).WithTag(n);
                if (sev != Severity.Info) row.Sev(sev);
                rows.Add(row);
            }
        }

        static string When(DateTime? d)
        {
            if (!d.HasValue) return "Never";
            return d.Value.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture);
        }

        static KeyValuePair<string, string> Pair(string k, string v) { return new KeyValuePair<string, string>(k, string.IsNullOrEmpty(v) ? "-" : v); }

        static Border Card(string title, string glyph, UIElement content, double width)
        {
            Border b = DashboardView.Card(title, glyph, content, width);
            return b;
        }

        /// <summary>A full-width titled card.</summary>
        static Border Block(string title, string glyph, UIElement content)
        {
            Border b = U.TitledCard(title, glyph, content, null);
            b.Margin = new Thickness(0, 0, 0, 14);
            return b;
        }

        static FrameworkElement TableOf(List<GridRow> rows, Action<GridRow> onOpen, params string[] cols)
        {
            if (rows.Count == 0) return U.Dim("None.", 12.5);
            DataGrid g = U.Table(cols);
            g.ItemsSource = rows;
            g.MaxHeight = 420;
            if (onOpen != null) U.OnOpen(g, onOpen);
            if (rows.Count < 2 || onOpen == null) return g;
            StackPanel sp = new StackPanel();
            sp.Children.Add(g);
            sp.Children.Add(U.M(U.Dim(N(rows.Count) + " rows. Double-click a row to open it.", 12), 0, 6, 0, 0));
            return sp;
        }

        static FrameworkElement Kv(params KeyValuePair<string, string>[] items)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < items.Length; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock k = U.Dim(items[i].Key, 12.5);
                k.Margin = new Thickness(0, 4, 8, 4);
                k.VerticalAlignment = VerticalAlignment.Top;
                TextBlock v = U.Wrap(U.Text(items[i].Value, 12.5, FontWeights.SemiBold, "Text"));
                v.Margin = new Thickness(0, 4, 0, 4);
                Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                g.Children.Add(k); g.Children.Add(v);
            }
            return g;
        }

        int Count(string sev, string cat)
        {
            int n = 0;
            foreach (DomainAudit.Finding f in r.Findings)
                if ((sev == null || f.Severity == sev) && (cat == null || f.Category == cat)) n++;
            return n;
        }

        void Render()
        {
            // ---- severity tiles: click to filter, click again to show all
            filterHost.Children.Clear();
            WrapPanel tiles = new WrapPanel();
            foreach (string s in Sevs)
            {
                string sev = s;
                tiles.Children.Add(SevTile(sev, Count(sev, null), sevFilter == sev, delegate { sevFilter = sevFilter == sev ? null : sev; Render(); }));
            }
            filterHost.Children.Add(tiles);

            // ---- category chips
            List<string> cats = new List<string>();
            foreach (DomainAudit.Finding f in r.Findings) if (!cats.Contains(f.Category)) cats.Add(f.Category);
            cats.Sort(StringComparer.CurrentCulture);
            if (cats.Count > 1)
            {
                WrapPanel chips = new WrapPanel();
                chips.Margin = new Thickness(0, 2, 12, 8);
                chips.Children.Add(FilterChip("All areas", Count(sevFilter, null), catFilter == null, delegate { catFilter = null; Render(); }));
                foreach (string c in cats)
                {
                    string cat = c;
                    chips.Children.Add(FilterChip(cat, Count(sevFilter, cat), catFilter == cat, delegate { catFilter = catFilter == cat ? null : cat; Render(); }));
                }
                filterHost.Children.Add(chips);
            }

            // ---- findings
            list.Children.Clear();
            if (r.Findings.Count == 0)
            {
                list.Children.Add(U.Banner("No findings. Every check that could run passed.", Glyph.Check, "OkBg", "OkFg"));
                return;
            }
            int shown = 0;
            foreach (DomainAudit.Finding f in r.Findings)
            {
                if (sevFilter != null && f.Severity != sevFilter) continue;
                if (catFilter != null && f.Category != catFilter) continue;
                list.Children.Add(FindingCard(f, open));
                shown++;
            }
            if (shown == 0)
                list.Children.Add(U.Banner("No findings match this filter.", Glyph.Info, "Surface2", "TextDim"));
        }

        static Button SevTile(string sev, int count, bool selected, Action click)
        {
            Button b = new Button();
            Style st = U.S("TileBtn");
            if (st != null) b.Style = st;
            b.Width = 196;
            if (selected) b.BorderBrush = Theme.Solid(SevHex(sev));
            if (selected) b.BorderThickness = new Thickness(2);
            StackPanel sp = new StackPanel();
            Border ic = new Border();
            ic.Width = 32; ic.Height = 32; ic.CornerRadius = new CornerRadius(8);
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            ic.Background = count > 0 ? Tint(SevHex(sev)) : Theme.B("Surface2");
            TextBlock g = U.Icon(sev == "Critical" ? Glyph.Error : sev == "Low" ? Glyph.Info : Glyph.Warning, 15, null);
            g.Foreground = count > 0 ? Theme.Solid(SevFgHex(sev)) : Theme.B("TextDim");
            g.HorizontalAlignment = HorizontalAlignment.Center;
            ic.Child = g;
            sp.Children.Add(ic);
            TextBlock v = U.Text(N(count), 28, FontWeights.SemiBold, count > 0 ? null : "Text");
            if (count > 0) v.Foreground = Theme.Solid(SevFgHex(sev));
            v.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(v);
            sp.Children.Add(U.Text(sev, 13, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.Dim(selected ? "showing only these" : count > 0 ? "click to show only these" : "none", 12));
            b.Content = sp;
            b.ToolTip = sev + " findings: " + count;
            b.Click += delegate { click(); };
            return b;
        }

        static Border FilterChip(string text, int count, bool selected, Action click)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(14);
            b.Padding = new Thickness(12, 5, 12, 5);
            b.Margin = new Thickness(0, 0, 8, 8);
            b.BorderThickness = new Thickness(1);
            b.Cursor = Cursors.Hand;
            b.SetResourceReference(Border.BackgroundProperty, selected ? "Accent" : "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : "Border");
            TextBlock t = U.Text(text + "  " + count, 12.5, FontWeights.SemiBold, selected ? "AccentText" : "Text");
            b.Child = t;
            if (!selected)
            {
                b.MouseEnter += delegate { b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
                b.MouseLeave += delegate { b.SetResourceReference(Border.BackgroundProperty, "Surface"); };
            }
            b.MouseLeftButtonUp += delegate { click(); };
            return b;
        }

        // ============================================================ finding card

        /// <summary>One finding as a card. Also used by the DNS and DHCP pages.</summary>
        public static FrameworkElement FindingCard(DomainAudit.Finding f, Action<string, string> open)
        {
            Border outer = new Border();
            outer.CornerRadius = new CornerRadius(10);
            outer.BorderThickness = new Thickness(1);
            outer.Margin = new Thickness(0, 0, 0, 10);
            outer.SetResourceReference(Border.BackgroundProperty, "Surface");
            outer.SetResourceReference(Border.BorderBrushProperty, "Border");

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Border strip = new Border();
            strip.CornerRadius = new CornerRadius(9, 0, 0, 9);
            strip.Background = Theme.Solid(SevHex(f.Severity));
            g.Children.Add(strip);

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(16, 14, 18, 14);
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            DockPanel top = new DockPanel();
            if (f.Affected.Count > 0)
            {
                TextBlock cnt = U.Dim(f.Affected.Count + (f.Affected.Count >= 50 ? "+" : "") + " affected", 12);
                DockPanel.SetDock(cnt, Dock.Right);
                top.Children.Add(cnt);
            }
            StackPanel left = U.Row(SevChip(f.Severity), U.M(U.Dim(f.Category, 12.5), 10, 0, 0, 0));
            top.Children.Add(left);
            sp.Children.Add(top);

            sp.Children.Add(U.M(U.Wrap(U.Text(f.Title, 15, FontWeights.SemiBold, "Text")), 0, 8, 0, 2));
            sp.Children.Add(U.Wrap(U.Dim(f.Detail, 13)));

            Border rec = new Border();
            rec.CornerRadius = new CornerRadius(8);
            rec.Padding = new Thickness(12, 9, 12, 9);
            rec.Margin = new Thickness(0, 10, 0, 0);
            rec.SetResourceReference(Border.BackgroundProperty, "Surface2");
            DockPanel rd = new DockPanel();
            TextBlock ri = U.Icon(Glyph.Check, 13, "Accent");
            ri.VerticalAlignment = VerticalAlignment.Top;
            ri.Margin = new Thickness(0, 2, 10, 0);
            DockPanel.SetDock(ri, Dock.Left);
            rd.Children.Add(ri);
            StackPanel rt = new StackPanel();
            rt.Children.Add(U.Text("Recommended fix", 12, FontWeights.SemiBold, "Text"));
            rt.Children.Add(U.Wrap(U.Text(f.Recommendation, 13, FontWeights.Normal, "Text")));
            rd.Children.Add(rt);
            rec.Child = rd;
            sp.Children.Add(rec);

            if (f.Affected.Count > 0)
            {
                WrapPanel aff = new WrapPanel();
                aff.Margin = new Thickness(0, 12, 0, 0);
                FillAffected(aff, f, false, open);
                sp.Children.Add(aff);
            }

            if (!string.IsNullOrEmpty(f.Link))
            {
                string url = f.Link;
                Button go = U.Btn(f.LinkText, Glyph.Globe, delegate { CloudView.Browse(url, null); }, "Btn");
                go.HorizontalAlignment = HorizontalAlignment.Left;
                go.Margin = new Thickness(0, 12, 0, 0);
                go.ToolTip = url;
                sp.Children.Add(go);
            }

            outer.Child = g;
            return outer;
        }

        const int AffectedPreview = 12;

        static void FillAffected(WrapPanel aff, DomainAudit.Finding f, bool all, Action<string, string> open)
        {
            aff.Children.Clear();
            int n = 0;
            foreach (string item in f.Affected)
            {
                if (!all && n >= AffectedPreview) break;
                aff.Children.Add(AffectedChip(f, item, open));
                n++;
            }
            if (!all && f.Affected.Count > AffectedPreview)
            {
                Border more = U.Chip("+" + (f.Affected.Count - AffectedPreview) + " more", null, "Surface2", "Accent");
                more.Cursor = Cursors.Hand;
                more.ToolTip = "Show all";
                more.MouseLeftButtonUp += delegate { FillAffected(aff, f, true, open); };
                aff.Children.Add(more);
            }
        }

        static FrameworkElement AffectedChip(DomainAudit.Finding f, string item, Action<string, string> open)
        {
            string[] target = Target(f, item);
            Border b = new Border();
            b.CornerRadius = new CornerRadius(6);
            b.Padding = new Thickness(9, 4, 9, 4);
            b.Margin = new Thickness(0, 0, 6, 6);
            b.BorderThickness = new Thickness(1);
            b.SetResourceReference(Border.BorderBrushProperty, "Border");
            b.SetResourceReference(Border.BackgroundProperty, "Bg");
            TextBlock t = U.Text(item, 12.5, FontWeights.Normal, target != null ? "Accent" : "Text");
            if (target == null || open == null) { t.SetResourceReference(TextBlock.ForegroundProperty, "Text"); b.Child = t; b.ToolTip = item; return b; }
            b.Child = U.Row(t, U.M(U.Icon(Glyph.ChevronRight, 9, "Accent"), 6, 1, 0, 0));
            b.Cursor = Cursors.Hand;
            b.ToolTip = "Open " + item + " in AD Doctor";
            b.MouseEnter += delegate { b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
            b.MouseLeave += delegate { b.SetResourceReference(Border.BackgroundProperty, "Bg"); };
            b.MouseLeftButtonUp += delegate { open(target[0], target[1]); };
            return b;
        }

        /// <summary>Works out which directory object an affected item refers to, or null if it is not an object (a site, a trust, a file).</summary>
        static string[] Target(DomainAudit.Finding f, string item)
        {
            if (string.IsNullOrEmpty(item)) return null;
            switch (f.Category)
            {
                case "User Accounts":
                case "Privileged Access":
                    return new string[] { "sam", item };
                case "Computer Accounts":
                    {
                        int p = item.IndexOf(" (", StringComparison.Ordinal);   // "NAME (Windows 7 Professional)"
                        string name = p > 0 ? item.Substring(0, p) : item;
                        return new string[] { "sam", name + "$" };
                    }
                case "Domain Controllers":
                case "Security Settings":
                    return new string[] { "sam", item.Split('.')[0] + "$" };
                case "Replication":
                    {
                        int p = item.IndexOf(" <- ", StringComparison.Ordinal);   // "DC01 <- DC02"
                        return new string[] { "sam", (p > 0 ? item.Substring(0, p) : item) + "$" };
                    }
                case "Group Policy":
                    {
                        Match m = Regex.Match(item, @"\{([0-9A-Fa-f\-]{36})\}");   // cpassword file path inside a GPO folder
                        if (m.Success) return new string[] { "gpoguid", m.Groups[1].Value };
                        if (item.IndexOf('\\') >= 0) return null;
                        return new string[] { "gponame", item };
                    }
                default:
                    if ((f.Id ?? "").StartsWith("M365-", StringComparison.Ordinal))
                    {
                        // "name@contoso.com (detail)" or "DEVICE (name@contoso.com)" opens the Microsoft 365 user
                        Match m = f.Id.StartsWith("M365-APNS", StringComparison.Ordinal) || f.Id.StartsWith("M365-VPP", StringComparison.Ordinal) ? Match.Empty : Regex.Match(item, @"[^\s()]+@[^\s()]+");
                        if (m.Success) return new string[] { "clouduser", m.Value };
                    }
                    return null;
            }
        }

        // ============================================================ tables and summary

        FrameworkElement DcTable()
        {
            DataGrid g = U.Table("Domain controller|150", "Site|110", "Operating system|*", "Reachable|80", "Services|1.2*", "LDAP signing|105", "SMBv1|80", "Last backup|105", "Roles|*");
            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.DcInfo d in r.Data.DCs)
            {
                string services;
                if (!d.Reachable) services = "-";
                else if (!d.RemoteCollected) services = "Not collected";
                else
                {
                    List<string> down = new List<string>();
                    foreach (KeyValuePair<string, string> kv in d.Services)
                    {
                        if (kv.Key == "Spooler") { if (kv.Value == "Running") down.Add("Spooler running"); continue; }
                        if (kv.Value != "Running" && kv.Value != "NotInstalled") down.Add(kv.Key + " " + kv.Value.ToLowerInvariant());
                    }
                    services = down.Count == 0 ? "All running" : string.Join(", ", down.ToArray());
                }
                string signing = !d.Reachable ? "-" : !d.LdapCollected ? "Not collected" :
                    d.LdapSigning == 2 ? "Required" : d.LdapSigning == 1 ? "Negotiated" : "None";
                string smb = !d.Reachable ? "-" : !d.SMB1.HasValue ? "Not collected" : d.SMB1.Value ? "Enabled" : "Disabled";
                string backup = !d.Reachable ? "-" : !d.BackupCollected ? "Not collected" : !d.LastBackup.HasValue ? "Never" :
                    Days(d.LastBackup.Value) + " ago";
                string roles = string.Join(", ", d.Roles.ToArray()).Replace("Master", "").Replace("Emulator", "");
                GridRow row = new GridRow(d.Name + (d.ReadOnly ? " (RODC)" : ""), d.Site, d.OS, d.Reachable ? "Yes" : "No", services, signing, smb, backup, roles)
                    .WithTag(d.Name);
                if (!d.Reachable) row.Sev(Severity.Critical);
                rows.Add(row);
            }
            g.ItemsSource = rows;
            g.MaxHeight = 360;
            U.OnOpen(g, delegate (GridRow row) { string n = row.Tag as string; if (!string.IsNullOrEmpty(n)) open("sam", n + "$"); });
            if (rows.Count == 0) return U.Dim("No domain controllers were found.", 12.5);
            return g;
        }

        static string Days(DateTime utc)
        {
            int d = (int)(DateTime.UtcNow - utc).TotalDays;
            return d <= 0 ? "under a day" : d == 1 ? "1 day" : d + " days";
        }

        FrameworkElement Summary()
        {
            DomainAudit.AuditData a = r.Data;
            DomainAudit.PasswordPolicyInfo p = a.Security.PasswordPolicy;
            DomainAudit.SecurityInfo s = a.Security;
            string laps = !s.LapsWindows && !s.LapsLegacy ? "Not deployed"
                : (s.LapsWindows ? "Windows LAPS" : "Legacy LAPS") + (s.LapsEligible > 0 ? ", " + (int)Math.Round(100.0 * s.LapsCovered / s.LapsEligible) + "% of computers" : "");
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Domain", (a.Domain.Name ?? r.Domain) + (string.IsNullOrEmpty(a.Domain.NetBIOS) ? "" : "  (" + a.Domain.NetBIOS + ")")),
                new KeyValuePair<string, string>("Forest", (a.Meta.Forest ?? "") + "   ·   " + (a.Meta.Environment ?? "")),
                new KeyValuePair<string, string>("Functional level", (a.Domain.DomainMode ?? "?") + " / " + (a.Domain.ForestMode ?? "?")),
                new KeyValuePair<string, string>("Users", N(a.Domain.EnabledUsers) + " enabled of " + N(a.Domain.Users)),
                new KeyValuePair<string, string>("Computers", N(a.Domain.EnabledComputers) + " enabled of " + N(a.Domain.Computers)),
                new KeyValuePair<string, string>("Domain controllers", N(a.Domain.DCCount)),
                new KeyValuePair<string, string>("Password policy", "min " + p.MinLength + " chars, " + (p.Complexity ? "complexity on" : "complexity off") +
                    ", " + (p.MaxAgeDays == 0 ? "never expires" : "expires after " + p.MaxAgeDays + " days")),
                new KeyValuePair<string, string>("Lockout", p.LockoutThreshold == 0 ? "Disabled" : "after " + p.LockoutThreshold + " bad attempts"),
                new KeyValuePair<string, string>("Fine-grained policies", N(s.FGPPCount)),
                new KeyValuePair<string, string>("LAPS", laps),
                new KeyValuePair<string, string>("AD Recycle Bin", a.Domain.RecycleBin == true ? "Enabled" : a.Domain.RecycleBin == false ? "Not enabled" : "Not collected"),
                new KeyValuePair<string, string>("krbtgt password", a.Privileged.KrbtgtPwdLastSet.HasValue ? "changed " + Days(a.Privileged.KrbtgtPwdLastSet.Value) + " ago" : "Not collected"),
                new KeyValuePair<string, string>("Machine account quota", N(a.Domain.MachineAccountQuota))
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < items.Count; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock k = U.Dim(items[i].Key, 12.5);
                k.Margin = new Thickness(0, 4, 0, 4);
                k.VerticalAlignment = VerticalAlignment.Top;
                TextBlock v = U.Wrap(U.Text(items[i].Value, 12.5, FontWeights.SemiBold, "Text"));
                v.Margin = new Thickness(0, 4, 0, 4);
                Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                g.Children.Add(k); g.Children.Add(v);
            }
            return g;
        }

        FrameworkElement PrivBars()
        {
            List<DashItem> items = new List<DashItem>();
            foreach (DomainAudit.PrivGroup pg in r.Data.Privileged.Groups)
                items.Add(new DashItem(pg.Name, pg.Count, pg.Count == 0 ? DashboardService.Gray : DashboardService.Orange, pg.Name));
            if (items.Count == 0) return U.Dim("Privileged groups were not collected.", 12.5);
            StackPanel sp = new StackPanel();
            sp.Children.Add(Charts.Bars(items, delegate (DashItem i) { if (i != null) open("sam", i.ListKey); }));
            sp.Children.Add(U.M(U.Wrap(U.Dim("Members are counted with nesting resolved. Click a group to open it.", 12)), 0, 8, 0, 0));
            return sp;
        }

        FrameworkElement ErrorTable()
        {
            DataGrid g = U.Table("Check|240", "Reason|*");
            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.CollectError e in r.Data.Errors) rows.Add(new GridRow(e.Check, e.Error));
            g.ItemsSource = rows;
            g.MaxHeight = 280;
            return g;
        }
    }

    /// <summary>Progress page while the audit runs. Update() must be called on the UI thread.</summary>
    public class AuditProgressView
    {
        readonly ProgressBar bar = new ProgressBar();
        readonly TextBlock step;
        readonly StackPanel log = new StackPanel();
        readonly ScrollViewer logScroll = new ScrollViewer();

        public FrameworkElement Root { get; private set; }

        public AuditProgressView(string domain)
        {
            StackPanel sp = new StackPanel();
            sp.Width = 620;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement ic = U.IconEl(Glyph.Health, 48, "Accent");
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(ic);
            TextBlock t = U.Text("Checking the health of " + domain + "...", 18, FontWeights.SemiBold, "Text");
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 14, 0, 6);
            sp.Children.Add(t);
            step = U.Dim("Starting", 13);
            step.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(step);
            bar.Height = 4;
            bar.Minimum = 0; bar.Maximum = 100;
            bar.Margin = new Thickness(0, 16, 0, 14);
            bar.BorderThickness = new Thickness(0);
            bar.SetResourceReference(Control.ForegroundProperty, "Accent");
            bar.SetResourceReference(Control.BackgroundProperty, "Surface2");
            sp.Children.Add(bar);
            logScroll.MaxHeight = 240;
            logScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            logScroll.Content = log;
            sp.Children.Add(U.Card(logScroll, 12));
            sp.Children.Add(U.M(U.Wrap(U.Dim("Read-only. You can keep using AD Doctor while this runs; the results appear on this page.", 12)), 0, 10, 0, 0));
            Root = sp;
        }

        public void Update(string message, int percent)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (percent >= 0)
            {
                bar.Value = Math.Max(bar.Value, Math.Min(100, percent));
                step.Text = message.Trim();
            }
            bool warn = message.TrimStart().StartsWith("!", StringComparison.Ordinal);
            TextBlock line = U.Wrap(U.Text(message.TrimEnd(), 12, FontWeights.Normal, warn ? "WarnFg" : "TextDim"));
            line.Margin = new Thickness(0, 1, 0, 1);
            log.Children.Add(line);
            if (log.Children.Count > 300) log.Children.RemoveAt(0);
            logScroll.ScrollToEnd();
        }
    }
}
