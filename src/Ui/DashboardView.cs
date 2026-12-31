using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>Home dashboard: KPI tiles, donuts, bar charts and live lists. Everything drills down into the result list.</summary>
    public static class DashboardView
    {
        static string N(int n) { return PageRegistry.N(n); }

        static int Find(List<DashItem> items, string label)
        {
            foreach (DashItem i in items) if (i.Label == label) return i.Count;
            return 0;
        }

        public static FrameworkElement Loading(string domain)
        {
            return Loading(Glyph.Dashboard, "Building the dashboard for " + domain + "...",
                "Counting users, computers, groups and GPOs, checking DCs and SYSVOL. Large domains can take a minute.");
        }

        /// <summary>Centered "working on it" state with an indeterminate bar.</summary>
        public static FrameworkElement Loading(string glyph, string title, string text)
        {
            StackPanel sp = new StackPanel();
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;
            TextBlock ic = U.Icon(glyph, 44, "Accent");
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(ic);
            TextBlock t = U.Text(title, 18, FontWeights.SemiBold, "Text");
            t.Margin = new Thickness(0, 14, 0, 6);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(t);
            TextBlock s = U.Dim(text, 13);
            s.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(s);
            ProgressBar pb = new ProgressBar();
            pb.IsIndeterminate = true;
            pb.Height = 3;
            pb.Width = 260;
            pb.Margin = new Thickness(0, 18, 0, 0);
            pb.BorderThickness = new Thickness(0);
            pb.SetResourceReference(Control.ForegroundProperty, "Accent");
            pb.SetResourceReference(Control.BackgroundProperty, "Surface2");
            sp.Children.Add(pb);
            return sp;
        }

        /// <param name="health">the last health run of this domain on this PC, or null</param>
        public static FrameworkElement Build(DashboardData d, AdConnection c, RunStat health, Action openHealth, Action<string> showList, Action<string> openSam, Action<string> openDn, Action refresh)
        {
            Action<DashItem> drill = delegate (DashItem i) { if (i != null && i.ListKey != null) showList(i.ListKey); };
            DockPanel page = new DockPanel();
            Border head = U.PageHeader("Dashboard", c.DomainDns + ", " + d.Dcs.Count + (d.Dcs.Count == 1 ? " domain controller" : " domain controllers") + ", updated " +
                d.Generated.ToString("HH:mm", CultureInfo.CurrentCulture) + " in " + d.Duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s",
                Glyph.Dashboard, U.Row(U.Btn("Refresh", Glyph.Refresh, refresh, "Btn")), null);
            DockPanel.SetDock(head, Dock.Top);
            page.Children.Add(head);

            StackPanel root = new StackPanel();
            root.Margin = new Thickness(28, 20, 16, 24);

            if (d.Errors.Count > 0)
                root.Children.Add(U.M(U.Banner("Some data could not be collected: " + string.Join("  |  ", d.Errors.ToArray()), Glyph.Warning, "WarnBg", "WarnFg"), 0, 0, 12, 12));

            root.Children.Add(VitalSigns(d, health, openHealth, showList, openDn));

            // ---------------- what the domain holds
            FillPanel tiles = new FillPanel { FillLast = true };
            int active = Find(d.UserStatus, "Active");
            int stale = 0;
            foreach (DashItem i in d.ComputerStatus) if (i.ListKey == "comp.stale") stale = i.Count;
            int gpoProblems = 0;
            foreach (DashItem i in d.GpoHealth) if (i.ListKey != "gpo.healthy") gpoProblems += i.Count;
            int emptyGroups = 0;
            foreach (DashItem i in d.GroupTypes) if (i.ListKey == "grp.empty") emptyGroups = i.Count;
            int domainAdmins = 0;
            foreach (DashItem i in d.Privileged) if (i.ListKey == "priv.domainadmins") domainAdmins = i.Count;

            tiles.Add(Tile(Glyph.User, N(d.Users), "Users", N(active) + " active", null, delegate { showList("users.all"); }));
            tiles.Add(Tile(Glyph.Computer, N(d.Computers), "Computers", N(stale) + " stale " + DashboardService.InactiveDays + "d+", null, delegate { showList("comp.all"); }));
            tiles.Add(Tile(Glyph.Group, N(d.Groups), "Groups", N(emptyGroups) + " empty", null, delegate { showList("grp.all"); }));
            tiles.Add(Tile(Glyph.Gpo, N(d.Gpos), "GPOs", gpoProblems > 0 ? N(gpoProblems) + " need attention" : "all healthy", null, delegate { showList("gpo.all"); }));
            tiles.Add(Tile(Glyph.Shield, N(domainAdmins), "Domain Admins", "direct and nested users", domainAdmins > 10 ? (Severity?)Severity.Warning : null, delegate { showList("priv.domainadmins"); }));
            root.Children.Add(tiles);

            // ---------------- donuts
            FillPanel donuts = new FillPanel();
            donuts.Add(Card("User accounts", Glyph.User, Charts.DonutWithLegend(d.UserStatus, "users", drill), 340));
            donuts.Add(Card("Password health", Glyph.Key, Charts.DonutWithLegend(d.PasswordHealth, "enabled", drill), 340));
            donuts.Add(Card("Computers", Glyph.Computer, Charts.DonutWithLegend(d.ComputerStatus, "computers", drill), 340));
            donuts.Add(Card("GPO health", Glyph.Gpo, Charts.DonutWithLegend(d.GpoHealth, "GPOs", drill), 340));
            donuts.Add(Card("Groups", Glyph.Group, Charts.DonutWithLegend(d.GroupTypes, "groups", drill), 340));
            if (d.BitLocker.Count > 0)
                donuts.Add(Card("BitLocker (workstations)", Glyph.Lock, Charts.DonutWithLegend(d.BitLocker, "workstations", drill), 340));
            root.Children.Add(donuts);

            // ---------------- bars
            FillPanel bars = new FillPanel();
            FrameworkElement attention = d.Attention.Count == 0
                ? (FrameworkElement)U.Banner("Nothing needs attention right now.", Glyph.Check, "OkBg", "OkFg")
                : AttentionList(d.Attention, drill);
            bars.Add(Card("Needs attention", Glyph.Warning, attention, 340));
            bars.Add(Card("Computers by operating system", Glyph.Computer, Charts.Bars(d.OsBreakdown, drill, "HueComputerSolid"), 340));
            bars.Add(Card("Privileged access", Glyph.Shield, Charts.Bars(d.Privileged, drill, "HueSecureSolid"), 340));
            root.Children.Add(bars);

            // ---------------- live lists
            FillPanel lists = new FillPanel();
            lists.Add(Card("Lockouts in the last 24 hours", Glyph.Lock, LockoutList(d, openSam), 600));
            lists.Add(Card("Domain controllers", Glyph.Server, DcList(d, openDn), 340));
            lists.Add(Card("Password & lockout policy", Glyph.Key, PolicyList(c), 340));
            root.Children.Add(lists);

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = root;
            page.Children.Add(sv);
            return page;
        }

        // ============================================================ vital signs

        /// <summary>The strip that answers "is the domain well?": a verdict with its heartbeat, then the four readings to look at first.</summary>
        static FrameworkElement VitalSigns(DashboardData d, RunStat health, Action openHealth, Action<string> showList, Action<string> openDn)
        {
            int crit = 0, warn = 0;
            DashItem worst = null;
            foreach (DashItem i in d.Attention)
            {
                if (i.Severity == Severity.Critical) crit++;
                else if (i.Severity == Severity.Warning) warn++;
                else continue;
                if (worst == null || i.Severity > worst.Severity) worst = i;
            }
            int dcDown = d.Dcs.Count - d.DcOnline;

            string title = crit > 0 ? crit + (crit == 1 ? " urgent problem" : " urgent problems") : warn > 0 ? warn + (warn == 1 ? " thing to look at" : " things to look at") : "The domain looks well";
            List<Button> readings = new List<Button>();
            readings.Add(Reading(health == null ? "-" : health.Score.ToString(CultureInfo.CurrentCulture), "Health score",
                health == null ? "run the first check" : "grade " + AuditService.Grade(health.Score) + ", " + health.Run.ToLocalTime().ToString("dd MMM", CultureInfo.CurrentCulture),
                health == null ? DashboardService.Gray : AuditService.ScoreColor(health.Score), openHealth));
            readings.Add(Reading(d.DcOnline + " / " + d.Dcs.Count, "DCs online", dcDown > 0 ? dcDown + " unreachable" : "all reachable", dcDown > 0 ? DashboardService.Red : DashboardService.Green, delegate
            {
                if (dcDown > 0) showList("dc.down");
                else if (d.Dcs.Count == 1 && !string.IsNullOrEmpty(d.Dcs[0].ComputerDn)) openDn(d.Dcs[0].ComputerDn);
                else showList("dc.all");
            }));
            readings.Add(Reading(N(d.LockedNow), "Locked out now", d.LockedNow > 0 ? "review and unlock" : "nobody", d.LockedNow > 0 ? DashboardService.Red : DashboardService.Green, delegate { showList("users.locked"); }));
            readings.Add(Reading(N(d.PwdExpired), "Expired passwords", "enabled accounts", d.PwdExpired > 0 ? DashboardService.Amber : DashboardService.Green, delegate { showList("pwd.expired"); }));

            return Hero(title, worst != null ? "Start with " + worst.Label + " (" + N(worst.Count) + ")" : "No urgent problems or warnings",
                crit > 0 ? DashboardService.Red : warn > 0 ? DashboardService.Amber : DashboardService.Green, null, readings);
        }

        /// <summary>The dark strip on top of a dashboard: a verdict with its heartbeat, and the readings to look at first.</summary>
        /// <param name="click">what a click on the verdict opens, or null</param>
        internal static Border Hero(string title, string text, string color, Action click, List<Button> numbers)
        {
            FillPanel row = new FillPanel();       // verdict and readings side by side, or stacked when the window is narrow
            System.Windows.Controls.Primitives.UniformGrid readings = new System.Windows.Controls.Primitives.UniformGrid();
            readings.Rows = 1;
            readings.Width = 620;
            readings.VerticalAlignment = VerticalAlignment.Center;
            foreach (Button b in numbers) readings.Children.Add(b);
            StackPanel verdict = new StackPanel();
            verdict.VerticalAlignment = VerticalAlignment.Center;
            verdict.Children.Add(U.Trim(U.Text(title, 20, FontWeights.SemiBold, "HeroText")));
            verdict.Children.Add(U.Trim(U.Text(text, 12.5, FontWeights.Normal, "HeroDim")));
            verdict.Children.Add(Heartbeat(color));
            FrameworkElement first = verdict;
            if (click != null)
            {
                Button b = new Button { Content = verdict, ToolTip = text };
                Style st = U.S("HeroBtn");
                if (st != null) b.Style = st;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Click += delegate { click(); };
                System.Windows.Automation.AutomationProperties.SetName(b, text);
                first = b;
            }
            first.Width = 300;
            first.Margin = click != null ? new Thickness(0, 0, 8, 0) : new Thickness(10, 2, 14, 6);
            row.Add(first);
            if (numbers.Count > 0) row.Add(readings);

            Border strip = new Border();
            strip.CornerRadius = new CornerRadius(12);
            strip.Padding = new Thickness(12, 14, 8, 14);
            strip.Margin = new Thickness(0, 0, 12, 12);
            strip.SetResourceReference(Border.BackgroundProperty, "Hero");
            strip.Child = row;
            return strip;
        }

        internal static Button Reading(string value, string label, string sub, string color, Action click)
        {
            Button b = new Button();
            Style st = U.S("HeroBtn");
            if (st != null) b.Style = st;
            StackPanel sp = new StackPanel();
            sp.Children.Add(U.Trim(U.Text(label, 12.5, FontWeights.SemiBold, "HeroDim")));
            sp.Children.Add(U.Trim(U.Text(value, 28, FontWeights.SemiBold, "HeroText")));
            DockPanel line = new DockPanel();
            Border dot = new Border();
            dot.Width = 9; dot.Height = 9; dot.CornerRadius = new CornerRadius(5);
            dot.Margin = new Thickness(0, 1, 7, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Background = Theme.Solid(color);
            dot.BorderThickness = new Thickness(1);
            dot.SetResourceReference(Border.BorderBrushProperty, "HeroText");
            DockPanel.SetDock(dot, Dock.Left);
            line.Children.Add(dot);
            line.Children.Add(U.Trim(U.Text(sub, 12, FontWeights.Normal, "HeroDim")));
            sp.Children.Add(line);
            b.Content = sp;
            b.ToolTip = label + ": " + value + "  (" + sub + ")";
            if (click != null) b.Click += delegate { click(); };
            else { b.IsHitTestVisible = false; b.Focusable = false; }
            return b;
        }

        static FrameworkElement Heartbeat(string color)
        {
            Grid g = new Grid();
            g.Height = 30;
            g.Margin = new Thickness(0, 8, 0, 0);
            g.ClipToBounds = true;
            g.SnapsToDevicePixels = false;
            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
            string data = "M0,17 ";
            for (int i = 0; i < 6; i++)
                data += "h34 l5,-5 l5,5 h8 l4,4 l6,-19 l7,26 l5,-11 h10 l6,-6 l6,6 h34 ";
            p.Data = Geometry.Parse(data);
            p.HorizontalAlignment = HorizontalAlignment.Left;
            p.VerticalAlignment = VerticalAlignment.Top;
            p.StrokeThickness = 2;
            p.StrokeLineJoin = PenLineJoin.Round;
            p.Stroke = Theme.Solid(color);
            g.Children.Add(p);
            return g;
        }

        /// <summary>Titled card; width NaN = stretch to the available space.</summary>
        internal static Border Card(string title, string glyph, UIElement content, double width)
        {
            Border b = U.TitledCard(title, glyph, content, null);
            b.Width = width;
            b.Margin = new Thickness(0, 0, 12, 12);
            b.VerticalAlignment = VerticalAlignment.Stretch;
            return b;
        }

        internal static Button Tile(string glyph, string value, string label, string sub, Severity? sev, Action click)
        {
            return Tile(glyph, value, label, sub, sev, click, 196);
        }

        /// <summary>KPI tile (same look as the dashboard); width NaN = stretch.</summary>
        internal static Button Tile(string glyph, string value, string label, string sub, Severity? sev, Action click, double width)
        {
            string alert = !sev.HasValue ? null : sev.Value == Severity.Critical ? "Health" : sev.Value == Severity.Warning ? "Warn" : null;
            Button b = U.StatTile(glyph, value, label, sub, Theme.HueOf(glyph), alert, width);
            if (click != null) b.Click += delegate { click(); };
            else b.Cursor = System.Windows.Input.Cursors.Arrow;   // nothing to open: don't pretend it's clickable
            return b;
        }

        static FrameworkElement AttentionList(List<DashItem> items, Action<DashItem> drill)
        {
            StackPanel sp = new StackPanel();
            foreach (DashItem i in items)
            {
                DashItem local = i;
                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                TextBlock ic = U.Icon(Theme.SevGlyph(i.Severity), 13, Theme.SevFg(i.Severity));
                TextBlock l = U.Trim(U.Text(i.Label, 13, FontWeights.Normal, "Text"));
                Border count = U.Chip(N(i.Count), null, Theme.SevBg(i.Severity), Theme.SevFg(i.Severity));
                count.Margin = new Thickness(0);
                TextBlock chev = U.Icon(Glyph.ChevronRight, 10, "TextDim");
                chev.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(l, 1); Grid.SetColumn(count, 2); Grid.SetColumn(chev, 3);
                row.Children.Add(ic); row.Children.Add(l); row.Children.Add(count); row.Children.Add(chev);
                sp.Children.Add(Charts.Clickable(row, delegate { drill(local); }, true));
            }
            return sp;
        }

        static FrameworkElement LockoutList(DashboardData d, Action<string> openSam)
        {
            if (d.LockoutError != null && d.Lockouts.Count == 0)
                return U.Banner("Could not read the PDC Security log (" + d.LockoutError + "). You need 'Event Log Readers' on the DCs to see lockout events here.", Glyph.Warning, "WarnBg", "WarnFg");
            if (d.Lockouts.Count == 0)
                return U.Banner("No account lockouts in the last 24 hours.", Glyph.Check, "OkBg", "OkFg");

            // most frequent callers on top as a quick hint
            Dictionary<string, int> callers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (EventItem e in d.Lockouts)
            {
                string k = string.IsNullOrEmpty(e.Source) ? "(unknown)" : e.Source;
                int n; callers.TryGetValue(k, out n); callers[k] = n + 1;
            }
            List<KeyValuePair<string, int>> top = new List<KeyValuePair<string, int>>(callers);
            top.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });

            DockPanel dp = new DockPanel();
            WrapPanel chips = new WrapPanel();
            chips.Margin = new Thickness(0, 0, 0, 8);
            chips.Children.Add(U.M(U.Dim("Top callers:", 12), 0, 3, 8, 0));
            for (int i = 0; i < Math.Min(4, top.Count); i++)
                chips.Children.Add(U.Chip(top[i].Key + "  " + top[i].Value + "x", Glyph.Computer, "WarnBg", "WarnFg"));
            DockPanel.SetDock(chips, Dock.Top);
            dp.Children.Add(chips);

            DataGrid g = U.Table("Time|130", "User|*", "Caller computer|160", "DC|90");
            g.MaxHeight = 300;
            List<GridRow> rows = new List<GridRow>();
            foreach (EventItem e in d.Lockouts)
                rows.Add(new GridRow(e.Time.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture), e.Target, e.Source, e.Dc).WithTag(e.Target));
            g.ItemsSource = rows;
            U.OnOpen(g, delegate (GridRow r) { openSam(r.Tag as string); });
            dp.Children.Add(g);
            return dp;
        }

        static FrameworkElement DcList(DashboardData d, Action<string> openDn)
        {
            StackPanel sp = new StackPanel();
            foreach (DcStatus s in d.Dcs)
            {
                Grid row = new Grid();
                row.Margin = new Thickness(0, 1, 0, 1);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                Border dot = new Border();
                dot.Width = 9; dot.Height = 9; dot.CornerRadius = new CornerRadius(5);
                dot.HorizontalAlignment = HorizontalAlignment.Left;
                dot.Background = Theme.Solid(s.Online ? DashboardService.Green : DashboardService.Red);
                StackPanel txt = new StackPanel();
                DockPanel line = new DockPanel();   // DockPanel so long DC names trim instead of overflowing the card
                if (s.IsPdc)
                {
                    Border pdc = U.M(U.Chip("PDC", null, "InfoBg", "InfoFg"), 8, 0, 0, 0);
                    DockPanel.SetDock(pdc, Dock.Right);
                    line.Children.Add(pdc);
                }
                TextBlock dcName = U.Trim(U.Text(s.Name.Split('.')[0], 13, FontWeights.SemiBold, "Text"));
                dcName.ToolTip = s.Name;
                line.Children.Add(dcName);
                txt.Children.Add(line);
                txt.Children.Add(U.Trim(U.Dim(s.Site + (string.IsNullOrEmpty(s.Ip) ? "" : "   ·   " + s.Ip) + (s.Online ? "" : "   " + s.Error), 11.5)));
                TextBlock lat = U.Dim(s.Online ? s.LatencyMs + " ms" : "offline", 11.5);
                lat.VerticalAlignment = VerticalAlignment.Center;
                TextBlock chev = U.Icon(Glyph.ChevronRight, 10, "TextDim");
                chev.HorizontalAlignment = HorizontalAlignment.Right;
                chev.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(txt, 1); Grid.SetColumn(lat, 2); Grid.SetColumn(chev, 3);
                row.Children.Add(dot); row.Children.Add(txt); row.Children.Add(lat); row.Children.Add(chev);
                string dn = s.ComputerDn;
                Border click = Charts.Clickable(row, delegate { openDn(dn); }, !string.IsNullOrEmpty(dn));
                click.Margin = new Thickness(-8, 0, -8, 0);
                click.ToolTip = string.IsNullOrEmpty(dn) ? null : "Open " + s.Name;
                sp.Children.Add(click);
            }
            if (d.Dcs.Count == 0) sp.Children.Add(U.Dim("No domain controllers found.", 12.5));
            return sp;
        }

        static FrameworkElement PolicyList(AdConnection c)
        {
            DomainPolicy p = c.Policy;
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Max password age", p.MaxPwdAge.HasValue && p.MaxPwdAge.Value == TimeSpan.Zero ? "Never expires" : AdDecode.FmtSpan(p.MaxPwdAge)),
                new KeyValuePair<string, string>("Min password length", p.MinPwdLength.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("Password history", p.PwdHistory + " passwords"),
                new KeyValuePair<string, string>("Lockout threshold", p.LockoutThreshold == 0 ? "Disabled" : p.LockoutThreshold + " bad attempts"),
                new KeyValuePair<string, string>("Lockout duration", AdDecode.FmtSpan(p.LockoutDuration)),
                new KeyValuePair<string, string>("Reset counter after", AdDecode.FmtSpan(p.ObservationWindow)),
                new KeyValuePair<string, string>("PDC emulator", c.PdcName ?? "")
            };
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < items.Count; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock k = U.Dim(items[i].Key, 12.5);
                k.Margin = new Thickness(0, 5, 0, 5);
                TextBlock v = U.Trim(U.Text(items[i].Value, 12.5, FontWeights.SemiBold, "Text"));
                Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                g.Children.Add(k); g.Children.Add(v);
            }
            return g;
        }
    }
}
