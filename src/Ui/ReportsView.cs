using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ADDoctor
{
    /// <summary>What the Reports page shows; kept by the main window, so Back and a theme change return to the same report.</summary>
    public class ReportsState
    {
        public string Section = ReportsView.AllReports;
        public string OpenId;        // report that is open, null while a list of reports is showing
        public string Filter = "";
        public string By, Value;     // column of the chart, and the bar that was clicked
        public string Ou;            // only objects below this DN
        public readonly Dictionary<string, ReportResult> Results = new Dictionary<string, ReportResult>();
    }

    /// <summary>The "Reports" page: lists over the whole domain that can be filtered, opened and exported.</summary>
    public class ReportsView
    {
        public const string AllReports = "All reports";

        readonly IHost host;
        readonly ReportsState state;
        readonly Action<string> openDn;
        readonly SectionPage page;
        bool keepOpen;     // the section is being shown to open a report, not from a click on the menu
        int token;         // a report that finishes late must not replace a newer one

        public FrameworkElement Root { get { return page.Root; } }

        public ReportsView(IHost host, ReportsState state, Action<string> openDn)
        {
            this.host = host; this.state = state; this.openDn = openDn;
            List<SectionDef> defs = new List<SectionDef>();
            defs.Add(new SectionDef(AllReports, Glyph.Report, ReportService.All.Count, null));
            foreach (string s in ReportService.Categories)
                defs.Add(new SectionDef(s, GlyphOf(s), ReportService.All.FindAll(r => r.Category == s).Count, null));
            page = new SectionPage("Reports", host.Conn.DomainDns + "   ·   lists over the whole domain, read-only", null, defs, "reports", Build);
            Go(state.Section, state.OpenId);
        }

        static string GlyphOf(string category)
        {
            switch (category)
            {
                case ReportService.Users: return Glyph.User;
                case ReportService.Passwords: return Glyph.Key;
                case ReportService.Admins: return Glyph.Shield;
                case ReportService.Groups: return Glyph.Group;
                case ReportService.Computers: return Glyph.Computer;
                case ReportService.Ous: return Glyph.Folder;
                case ReportService.Contacts: return Glyph.List;
                case ReportService.Printers: return "\uE749";
                case ReportService.Gpos: return Glyph.Gpo;
                case ReportService.Deleted: return "\uE74D";
                default: return Glyph.Lock;
            }
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        void Go(string section, string reportId)
        {
            if (state.OpenId != reportId) { state.Filter = ""; state.By = state.Value = state.Ou = null; }
            state.OpenId = reportId;
            keepOpen = true;
            try { page.Show(section); } finally { keepOpen = false; }
        }

        /// <summary>F5: reads the open report again.</summary>
        public void Reload()
        {
            if (state.OpenId == null) return;
            state.Results.Remove(state.OpenId);
            Go(state.Section, state.OpenId);
        }

        FrameworkElement Build(string section, StackPanel sp)
        {
            state.Section = section;
            if (!keepOpen) state.OpenId = null;
            Report open = state.OpenId == null ? null : ReportService.All.Find(r => r.Id == state.OpenId);
            if (open != null) return ShowReport(open, section, sp);
            ++token;
            ShowList(section, sp);
            return null;
        }

        // ============================================================ list of reports

        void ShowList(string section, StackPanel sp)
        {
            List<Report> reports = ReportService.All.FindAll(r => section == AllReports || r.Category == section);
            StackPanel list = new StackPanel();
            Action<string> fill = delegate (string find)
            {
                list.Children.Clear();
                string last = null;
                StackPanel card = null;
                foreach (Report r in reports)
                {
                    if (find.Length > 0 && (r.Title + " " + r.Description + " " + r.Category).IndexOf(find, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    if (r.Category != last)
                    {
                        last = r.Category;
                        card = new StackPanel();
                        if (section == AllReports) list.Children.Add(SectionPage.Block(last, GlyphOf(last), card));
                        else list.Children.Add(U.Card(card, 10));
                    }
                    card.Children.Add(Item(r, section));
                }
                if (last == null) list.Children.Add(U.Dim("No report matches.", 13));
            };
            if (section == AllReports)
            {
                TextBox f = SectionPage.Filter("Find a report...");
                f.TextChanged += delegate { fill(f.Text.Trim()); };
                sp.Children.Add(SectionPage.Toolbar(f));
            }
            fill("");
            sp.Children.Add(list);
        }

        Button Item(Report r, string section)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel t = new StackPanel();
            t.Children.Add(U.Text(r.Title, 13.5, FontWeights.SemiBold, "Text"));
            t.Children.Add(U.M(U.Wrap(U.Dim(r.Description, 12)), 0, 2, 12, 0));
            g.Children.Add(t);
            TextBlock go = U.Icon(Glyph.ChevronRight, 12, "TextDim");
            Grid.SetColumn(go, 1);
            g.Children.Add(go);
            Button b = U.Btn(null, null, delegate { Go(section, r.Id); }, "GhostBtn");
            b.Content = g;
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(10, 8, 10, 8);
            System.Windows.Automation.AutomationProperties.SetName(b, r.Title);
            return b;
        }

        // ============================================================ one report

        FrameworkElement ShowReport(Report r, string section, StackPanel sp)
        {
            sp.Children.Clear();   // the report's own title replaces the section's
            Button back = U.Btn(section == AllReports ? AllReports : section, Glyph.Back, delegate { Go(section, null); }, "GhostBtn");
            back.HorizontalAlignment = HorizontalAlignment.Left;
            back.ToolTip = "Back to the list of reports";
            sp.Children.Add(U.M(back, 0, 0, 0, 6));
            sp.Children.Add(U.Text(r.Title, 18, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.M(U.Wrap(U.Dim(r.Description, 12.5)), 0, 3, 0, 12));

            DataGrid grid = U.Table(r.VisibleColumns);
            foreach (DataGridColumn col in grid.Columns) if (!col.Width.IsStar) col.MinWidth = col.Width.Value;   // on a narrow window: scroll, don't cut off dates
            U.OnOpen(grid, delegate (GridRow row) { string dn = ((ReportRow)row.Tag).Dn; if (!string.IsNullOrEmpty(dn)) openDn(dn); });
            TextBox filter = SectionPage.Filter("Filter this list...");
            filter.Text = state.Filter;
            Button export = ExportFile.Button(delegate { return Export(r, grid); }, "AccentBtn");
            ExportFile.Attach(grid, delegate { return Export(r, grid); });
            export.IsEnabled = false;
            Button refresh = U.Btn("Refresh", Glyph.Refresh, Reload, "Btn");
            Button where = U.Btn("Whole domain", Glyph.Folder, null, "Btn");
            where.Visibility = Visibility.Collapsed;   // until there is more than one place to choose from
            where.ToolTip = "Show only what is in one OU and the OUs below it";
            Border chip = new Border { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(SectionPage.Toolbar(filter, where, export, refresh, chip));
            DockPanel both = new DockPanel();
            ContentControl bars = new ContentControl();
            Button way = U.Btn("By", Glyph.ChevronDown, null, "Btn");
            Border side = SidePane(both, way, bars);
            both.Children.Add(U.Card(grid, 4));
            TextBlock info = U.Dim("Reading...", 12);
            sp.Children.Add(U.M(info, 0, 0, 0, 8));
            StackPanel notes = new StackPanel();
            sp.Children.Add(notes);

            Action<ReportResult> show = delegate (ReportResult res)
            {
                List<GridRow> all = new List<GridRow>();
                foreach (ReportRow x in res.Rows)
                {
                    GridRow row = new GridRow(x.Cells).WithTag(x);
                    if (x.Mark.HasValue) row.Sev(x.Mark.Value);
                    all.Add(row);
                }
                foreach (string n in res.Notes) notes.Children.Add(U.Banner(n, Glyph.Warning, "WarnBg", "WarnFg"));
                List<int> ways = Ways(r, res.Rows);
                if (state.By == null || !ways.Exists(i => r.Headers[i] == state.By)) { state.By = ways.Count == 0 ? null : r.Headers[ways[0]]; state.Value = null; }
                side.Tag = ways.Count > 0;
                Action apply = null;
                apply = delegate
                {
                    state.Filter = filter.Text;
                    string f = filter.Text.Trim();
                    List<GridRow> hits = f.Length == 0 ? all : all.FindAll(x => Matches((ReportRow)x.Tag, f));
                    if (state.Ou != null) hits = hits.FindAll(x => Below(((ReportRow)x.Tag).Dn, state.Ou));
                    SetText(where, state.Ou == null ? "Whole domain" : AdDecode.RdnValue(state.Ou));
                    int col = state.By == null ? -1 : Array.IndexOf(r.Headers, state.By);
                    if (col >= 0)
                    {
                        SetText(way, "By " + state.By.ToLower(CultureInfo.CurrentCulture));
                        bars.Content = Bars(hits, col, delegate (string v) { state.Value = state.Value == v ? null : v; apply(); });
                        if (state.Value != null) hits = hits.FindAll(x => Value((ReportRow)x.Tag, col) == state.Value);
                    }
                    chip.Child = state.Value == null ? null : U.Btn(state.By + ": " + state.Value + "   \u2715", null, delegate { state.Value = null; apply(); }, "Btn");
                    grid.ItemsSource = hits;
                    export.IsEnabled = hits.Count > 0;
                    info.Text = (all.Count == 0 ? "Nothing found" : (hits.Count == all.Count ? "" : N(hits.Count) + " of ") + N(all.Count) + (all.Count == 1 ? " row" : " rows")) +
                        "   ·   read at " + res.Read.ToString("HH:mm", CultureInfo.CurrentCulture) + (all.Count == 0 ? "" : "   ·   double-click a row to open it");
                };
                filter.TextChanged += delegate { apply(); };
                Menu(way, ways.Select(i => r.Headers[i]).ToList(), null, delegate (int i) { state.By = r.Headers[ways[i]]; state.Value = null; apply(); });
                List<string> places = Places(res.Rows);
                if (places.Count > 1)
                {
                    int top = places.Min(p => p.Split(',').Length);
                    List<string> names = places.Select(p => new string('\u2003', Math.Min(12, Math.Max(0, p.Split(',').Length - top))) + (p.StartsWith("DC=", StringComparison.OrdinalIgnoreCase) ? "Whole domain" : AdDecode.RdnValue(p))).ToList();
                    Menu(where, names, places, delegate (int i) { state.Ou = places[i].StartsWith("DC=", StringComparison.OrdinalIgnoreCase) ? null : places[i]; apply(); });
                    where.Visibility = Visibility.Visible;
                }
                apply();
            };

            int t = ++token;
            ReportResult known;
            if (state.Results.TryGetValue(r.Id, out known)) { show(known); return both; }

            AdConnection c = host.Conn;
            host.SetBusy(true, "Reading \u201C" + r.Title + "\u201D...");
            Task.Run(() => ReportService.Run(r, c)).ContinueWith(delegate (Task<ReportResult> done)
            {
                bool failed = done.IsFaulted;
                string error = failed ? AdActions.Friendly(done.Exception.GetBaseException()) : null;
                host.SetBusy(false, failed ? r.Title + " could not be read: " + error : r.Title + ": " + N(done.Result.Rows.Count) + " row(s).");
                if (c != host.Conn) return;   // another domain was opened meanwhile
                if (!failed) state.Results[r.Id] = done.Result;
                if (t != token) return;
                if (failed) { info.Text = ""; notes.Children.Add(U.Banner("This report could not be read: " + error, Glyph.Error, "CritBg", "CritFg")); }
                else show(done.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return both;
        }

        // ============================================================ chart and OU filter

        /// <summary>The card with the chart, right of the table while there is room for both.</summary>
        static Border SidePane(DockPanel both, Button way, ContentControl bars)
        {
            way.ToolTip = "Choose what to count by";
            way.HorizontalAlignment = HorizontalAlignment.Left;
            way.Margin = new Thickness(0, 0, 0, 10);
            DockPanel inner = new DockPanel();
            DockPanel.SetDock(way, Dock.Top);
            inner.Children.Add(way);
            inner.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = bars });
            Border side = U.Card(inner, 14);
            side.Width = 270;
            side.Margin = new Thickness(14, 0, 0, 0);
            side.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(side, Dock.Right);
            both.Children.Add(side);
            both.LayoutUpdated += delegate
            {
                Visibility v = side.Tag is bool && (bool)side.Tag && both.ActualWidth >= 820 ? Visibility.Visible : Visibility.Collapsed;
                if (side.Visibility != v) side.Visibility = v;
            };
            return side;
        }

        static void SetText(Button b, string text)
        {
            Panel p = b.Content as Panel;
            TextBlock t = p == null ? b.Content as TextBlock : p.Children.OfType<TextBlock>().LastOrDefault();   // the icon is a text block too, and comes first
            if (t != null) t.Text = text;
        }

        static void Menu(Button b, List<string> names, List<string> tips, Action<int> pick)
        {
            ContextMenu m = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom, MaxHeight = 460 };
            for (int i = 0; i < names.Count; i++)
            {
                int n = i;
                MenuItem item = new MenuItem { Header = new TextBlock { Text = names[i] } };   // a text block: "_" in a name is not a shortcut key
                if (tips != null) item.ToolTip = AdDecode.ContainerPath(tips[i]);
                item.Click += delegate { pick(n); };
                m.Items.Add(item);
            }
            b.Click += delegate { m.IsOpen = true; };
        }

        static string Value(ReportRow r, int col) { return string.IsNullOrEmpty(r.Cells[col]) ? "(empty)" : r.Cells[col]; }

        FrameworkElement Bars(List<GridRow> rows, int col, Action<string> click)
        {
            const int top = 12;
            List<KeyValuePair<string, int>> n = rows.GroupBy(x => Value((ReportRow)x.Tag, col)).Select(g => new KeyValuePair<string, int>(g.Key, g.Count())).OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
            StackPanel s = new StackPanel();
            s.Children.Add(Charts.Bars(n.Take(top).Select(k => new DashItem(k.Key, k.Value, k.Key == state.Value ? DashboardService.Orange : DashboardService.Blue, k.Key)).ToList(), delegate (DashItem i) { click(i.ListKey); }));
            if (n.Count > top) s.Children.Add(U.M(U.Dim("and " + N(n.Count - top) + " more", 12), 0, 8, 0, 0));
            return s;
        }

        // columns that differ on almost every row, or say the same as another one
        static readonly HashSet<string> NoChart = new HashSet<string> { "Name", "Logon name", "E-mail", "Phone", "Mobile", "Distinguished name", "Member distinguished name", "Description", "DNS name", "GUID", "SID", "Age (days)", "Days ago", "Share",
            "Port", "Comment", "Path", "Member", "Account" };

        /// <summary>The columns worth counting by: a few different values, no dates. The most telling one first.</summary>
        public static List<int> Ways(Report r, List<ReportRow> rows)
        {
            string[] h = r.Headers;
            List<KeyValuePair<int, int>> found = new List<KeyValuePair<int, int>>();
            for (int i = 0; i < h.Length; i++)
            {
                if (NoChart.Contains(h[i])) continue;
                HashSet<string> v = new HashSet<string>(rows.Select(x => Value(x, i)));
                if (v.Count < 2 || (v.Count > 12 && v.Count > rows.Count / 2)) continue;
                DateTime t;
                if (v.All(s => s == "(empty)" || s == "Never" || DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out t))) continue;
                found.Add(new KeyValuePair<int, int>(i, v.Count));
            }
            return found.OrderBy(k => k.Value > 2 ? 0 : 1).ThenBy(k => k.Key).Select(k => k.Key).ToList();
        }

        static bool Below(string dn, string ou) { return dn != null && dn.EndsWith("," + ou, StringComparison.OrdinalIgnoreCase); }

        /// <summary>Every OU or container the rows are in, with the ones above it, as a tree from the domain down.</summary>
        public static List<string> Places(List<ReportRow> rows)
        {
            Dictionary<string, string> found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ReportRow r in rows)
                for (string p = string.IsNullOrEmpty(r.Dn) ? null : AdDecode.ParentDn(r.Dn); p != null && !found.ContainsKey(p); p = AdDecode.ParentDn(p))
                {
                    found[p] = AdDecode.ContainerPath(p).Replace("/", "\u0001");
                    if (p.StartsWith("DC=", StringComparison.OrdinalIgnoreCase)) break;
                }
            return found.OrderBy(k => k.Value, StringComparer.OrdinalIgnoreCase).Select(k => k.Key).ToList();
        }

        static bool Matches(ReportRow r, string find)
        {
            foreach (string s in r.Cells) if ((s ?? "").IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>What narrows the list, for the header of an exported file.</summary>
        string FilterText()
        {
            return string.Join(", ", new[] { state.Filter.Trim(), state.Value == null ? "" : state.By + ": " + state.Value, state.Ou == null ? "" : "in " + AdDecode.ContainerPath(state.Ou) }.Where(s => s.Length > 0).ToArray());
        }

        ExportTable Export(Report r, DataGrid grid)
        {
            int[] shown = new int[r.VisibleColumns.Length];
            for (int i = 0; i < shown.Length; i++) shown[i] = i;
            ExportTable t = new ExportTable { Title = r.Title, Subtitle = r.Description, Source = host.Conn.DomainDns, Filter = FilterText(), Headers = r.Headers, DocColumns = shown };
            ReportResult res;
            if (state.Results.TryGetValue(r.Id, out res)) { t.Read = res.Read; t.Notes.AddRange(res.Notes); }
            foreach (object o in grid.Items) { ReportRow x = (ReportRow)((GridRow)o).Tag; t.Add(x.Cells, x.Mark); }   // sorted and filtered like the table
            return t;
        }
    }
}
