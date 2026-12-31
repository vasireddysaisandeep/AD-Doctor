using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using ADDoctor.Cloud;

namespace ADDoctor
{
    /// <summary>A table row with as many cells as the report has columns.</summary>
    public class WideRow : GridRow
    {
        public string[] All { get; private set; }
        public WideRow(string[] cells) : base(cells) { All = cells; }
        public override string[] Cells(int n) { return All.Take(n).ToArray(); }
    }

    /// <summary>"Detailed reports" of the Microsoft 365 page: the list of reports, and one open report with breakdown, filter, columns and export.</summary>
    public class CloudReportsView
    {
        public const string Section = "Detailed reports";

        readonly CloudData d;
        readonly Action<string> openUser;
        readonly Action<string> show;   // shows a section again
        bool keep;                      // set while the section is shown to open a report; a click on the menu goes back to the list

        // what is open, so a change of theme or coming back from a user returns to the same place
        CloudReport open;
        CloudReport parent;             // the list of groups behind the members of one group
        string origin = Section;        // the section the report was opened from. It opens there, so the menu and the way back stay the same
        DashPick part, parentPart;      // the part of the rows that a number or a chart stands for; null for all of them
        string find = "", filter = "", by, value;
        int sort = -1;
        bool down, showTrend;
        readonly Dictionary<string, HashSet<string>> chosen = new Dictionary<string, HashSet<string>>();   // columns the user picked, per report

        public CloudReportsView(CloudData data, Action<string> openUser, Action<string> show) { d = data; this.openUser = openUser; this.show = show; }

        public string OpenTitle { get { return open == null ? null : open.Title; } }

        /// <summary>After a refresh or a change of theme: the same report over the new data. The members of one group are left, because the group may be gone.</summary>
        public void CopyFrom(CloudReportsView o)
        {
            open = o.parent ?? o.open; find = o.find; origin = o.origin; part = o.parent == null ? o.part : o.parentPart;
            if (o.parent == null) { filter = o.filter; by = o.by; value = o.value; sort = o.sort; down = o.down; }
            foreach (KeyValuePair<string, HashSet<string>> x in o.chosen) chosen[x.Key] = x.Value;
            keep = open != null;
        }

        /// <summary>Shows the section with the report that was open last.</summary>
        public void Return() { keep = true; show(origin); }

        /// <summary>True when the section has to show a report instead of its own page. A click on the menu goes back to the page.</summary>
        public bool Shows(string section)
        {
            if (!keep || origin != section) { if (section != Section) { keep = false; open = null; parent = null; part = null; } return false; }
            return open != null;
        }

        public void Open(string id) { OpenPart(new DashPick { Report = id }, Section); }

        /// <summary>Opens a report, or a part of it, inside the section it was clicked in.</summary>
        public void OpenPart(DashPick p, string section)
        {
            origin = section; part = p.Only == null ? null : p; parentPart = null;
            Go(CloudReports.Find(p.Report), null);
        }

        void Go(CloudReport r, CloudReport from)
        {
            open = r; parent = from; filter = ""; by = null; value = null; sort = -1; down = false; keep = true;
            show(origin);
        }

        void Back()
        {
            if (parent != null) { CloudReport p = parent; part = parentPart; parentPart = null; Go(p, null); return; }
            open = null; part = null;
            show(origin);
        }

        public FrameworkElement Build(StackPanel sp)
        {
            if (!keep) { open = null; parent = null; part = null; origin = Section; }
            keep = false;
            if (open != null) return OneReport(sp);
            List(sp);
            return null;
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        internal static string GlyphOf(string category)
        {
            switch (category)
            {
                case CloudReports.Users: return Glyph.User;
                case CloudReports.Passwords: return Glyph.Lock;
                case CloudReports.Mfa: return Glyph.Shield;
                case CloudReports.Admins: return Glyph.Shield;
                case CloudReports.Guests: return Glyph.Globe;
                case CloudReports.Licenses: return Glyph.Key;
                case CloudReports.Groups: case CloudReports.Teams: return Glyph.Group;
                case CloudReports.Mail: return Glyph.Mail;
                case CloudReports.Files: return Glyph.Folder;
                case CloudReports.Devices: return Glyph.Computer;
                case CloudReports.Apps: return Glyph.Link;
                case CloudReports.Security: return Glyph.Shield;
                default: return Glyph.Clock;
            }
        }

        // ============================================================ the list of reports

        void List(StackPanel sp)
        {
            sp.Children.Add(U.M(U.Wrap(U.Dim(N(CloudReports.All.Count) + " lists over the whole tenant, made from the data that was just read. The number is how many rows a list has now.", 12.5)), 0, 0, 0, 12));
            TextBox f = SectionPage.Filter("Find a report, for example guest or expire");
            f.Width = 340;
            sp.Children.Add(SectionPage.Toolbar(f));
            StackPanel body = new StackPanel();
            sp.Children.Add(body);
            Action fill = delegate
            {
                find = f.Text.Trim();
                body.Children.Clear();
                int shown = 0;
                foreach (string c in CloudReports.Categories)
                {
                    List<CloudReport> l = CloudReports.All.Where(r => r.Category == c && (find.Length == 0 || (r.Title + " " + r.Description + " " + r.Category).IndexOf(find, StringComparison.CurrentCultureIgnoreCase) >= 0)).ToList();
                    if (l.Count == 0) continue;
                    shown += l.Count;
                    FillPanel p = new FillPanel { Margin = new Thickness(0, 0, -8, 0) };
                    foreach (CloudReport r in l) p.Add(Item(r));
                    body.Children.Add(SectionPage.Block(c, GlyphOf(c), p));
                }
                if (shown == 0) body.Children.Add(U.Dim("No report matches.", 13));
            };
            f.Text = find;
            f.TextChanged += delegate { fill(); };
            fill();
        }

        Button Item(CloudReport r)
        {
            StackPanel t = new StackPanel();
            int? n = r.Count(d);
            DockPanel head = new DockPanel();
            TextBlock count = U.Text(n == null ? "-" : N(n.Value), 12.5, FontWeights.SemiBold, n > 0 ? "Accent" : "TextDim");
            count.ToolTip = n == null ? r.Missing(d) ?? "Could not be read. See Not collected." : null;
            count.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            head.Children.Add(count);
            head.Children.Add(U.Trim(U.Text(r.Title, 13.5, FontWeights.SemiBold, "Text")));
            t.Children.Add(head);
            t.Children.Add(U.M(U.Wrap(U.Dim(r.Description, 12)), 0, 2, 0, 0));
            Button b = U.Btn(null, null, delegate { Open(r.Id); }, "GhostBtn");
            b.Content = t;
            b.Width = 340;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.VerticalContentAlignment = VerticalAlignment.Top;
            b.Padding = new Thickness(10, 7, 10, 7);
            b.Margin = new Thickness(0, 0, 8, 2);
            System.Windows.Automation.AutomationProperties.SetName(b, r.Title);
            return b;
        }

        // ============================================================ one report

        /// <summary>The rows as filtered and sorted. The CSV file gets every column, the PDF and the web page start with the ones on the screen.</summary>
        ExportTable Export(CloudReport r, DataGrid grid, HashSet<string> cols)
        {
            ExportTable t = new ExportTable { Title = "Microsoft 365 " + r.Title, Subtitle = r.Description, SourceLabel = "Tenant", Source = d.TenantName ?? "Tenant", Read = d.Collected.ToLocalTime(),
                Headers = r.Columns.Select(c => c.Name).ToArray(), DocColumns = Enumerable.Range(0, r.Columns.Length).Where(i => cols.Contains(r.Columns[i].Name)).ToArray(),
                Filter = string.Join(", ", new[] { part == null ? "" : "only " + part.Label, filter, value == null ? "" : by + ": " + (value == "-" ? "empty" : value) }.Where(s => s.Length > 0).ToArray()) };
            if (d.Sample) t.Notes.Add("This is invented sample data, not a real tenant.");
            foreach (GridRow x in grid.ItemsSource.Cast<GridRow>()) t.Add(x.Cells(r.Columns.Length), x.Mark);
            return t;
        }

        FrameworkElement OneReport(StackPanel sp)
        {
            CloudReport r = open;
            for (int i = sp.Children.Count - 1; i >= 0; i--)   // the report's own title replaces the section's
                if (sp.Children[i] is TextBlock && ((TextBlock)sp.Children[i]).Text == origin) sp.Children.RemoveAt(i);
            Button back = U.Btn(parent == null ? origin : parent.Title, Glyph.Back, Back, "GhostBtn");
            back.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(U.M(back, 0, 0, 0, 6));
            sp.Children.Add(U.Text(r.Title, 18, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.M(U.Wrap(U.Dim(r.Description, 12.5)), 0, 3, 0, 12));

            List<CloudReportRow> all = r.Run(d);
            if (all == null) { sp.Children.Add(U.Banner(r.Missing(d) ?? "This could not be read. Not collected says why.", Glyph.Warning, "WarnBg", "WarnFg")); return null; }
            int total = all.Count;
            if (part != null) all = all.Where(x => part.Only(d, x.Item)).ToList();
            if (d.NamesHidden && all.Any(x => x.Values.Any(v => v is string && ((string)v).StartsWith("Name hidden", StringComparison.Ordinal)))) CloudInsights.HiddenNames(sp, d);

            HashSet<string> cols;
            if (!chosen.TryGetValue(r.Id, out cols)) chosen[r.Id] = cols = new HashSet<string>(r.Columns.Where(c => c.Shown).Select(c => c.Name));

            DataGrid grid = U.Table(r.Columns.Select(c => c.Name + "|" + c.Width).ToArray());
            for (int i = 0; i < r.Columns.Length; i++)
            {
                DataGridTextColumn c = (DataGridTextColumn)grid.Columns[i];
                c.Binding = new Binding("All[" + i + "]");
                c.SortMemberPath = i.ToString(CultureInfo.InvariantCulture);
                c.Visibility = cols.Contains(r.Columns[i].Name) ? Visibility.Visible : Visibility.Collapsed;
            }
            // the last wide column takes the space that is left
            Action stretch = delegate
            {
                for (int i = 0; i < r.Columns.Length; i++) { CloudColumn c = r.Columns[i]; grid.Columns[i].MinWidth = Math.Max(Math.Max(Math.Min(c.Width, 130), c.Width * 0.75), 26 + 8 * c.Name.Length); grid.Columns[i].Width = new DataGridLength(r.Columns[i].Width, DataGridLengthUnitType.Star); }
            };
            stretch();
            bool groups = all.Count > 0 && (all[0].Item is CloudGroup || all[0].Item is CloudTeam);
            bool people = all.Any(x => x.User != null);
            U.OnOpen(grid, delegate (GridRow row)
            {
                CloudReportRow x = (CloudReportRow)row.Tag;
                CloudGroup g = x.Item as CloudGroup ?? (x.Item is CloudTeam ? ((CloudTeam)x.Item).Group : null);
                if (g != null) { parentPart = part; part = null; Go(CloudReports.MembersOf(g), r); }
                else if (x.User != null) openUser(x.User);
            });

            TextBox box = SectionPage.Filter("Filter this list...");
            box.Text = filter;
            Button columns = U.Btn("Columns", Glyph.List, null, "Btn");
            ContextMenu pick = new ContextMenu { PlacementTarget = columns, Placement = PlacementMode.Bottom, MaxHeight = 460 };
            for (int i = 0; i < r.Columns.Length; i++)
            {
                string name = r.Columns[i].Name;
                DataGridColumn c = grid.Columns[i];
                MenuItem m = new MenuItem { StaysOpenOnClick = true };
                Action mark = delegate { m.Header = (cols.Contains(name) ? "\u2713  " : "\u2003 ") + name; };
                mark();
                m.Click += delegate
                {
                    if (!cols.Contains(name)) cols.Add(name); else if (cols.Count > 1) cols.Remove(name);
                    c.Visibility = cols.Contains(name) ? Visibility.Visible : Visibility.Collapsed;
                    mark();
                };
                pick.Items.Add(m);
            }
            columns.Click += delegate { pick.IsOpen = true; };
            columns.ToolTip = "Choose which columns to show";
            Func<ExportTable> table = delegate { return Export(r, grid, cols); };
            Button export = ExportFile.Button(table, "AccentBtn");
            export.ToolTip = "Save the rows below: PDF and web page with the columns you see, CSV with every column";
            ExportFile.Attach(grid, table);
            Border chip = new Border { VerticalAlignment = VerticalAlignment.Center };
            SortedDictionary<DateTime, int> past;
            Button trend = null;
            ContentControl line = new ContentControl();
            if (d.History.TryGetValue(r.Id, out past) && past.Count > 1)
            {
                trend = U.Btn("Trend", Glyph.Dashboard, null, "Btn");
                trend.ToolTip = "How the number of rows changed, from the days on which AD Doctor read this tenant";
                Action draw = delegate
                {
                    line.Content = !showTrend ? null : U.M(U.TitledCard("Rows on the days this tenant was read", Glyph.Dashboard, TrendChart.Make(past.Keys.ToList(), new List<TrendChart.Series> { new TrendChart.Series { Name = r.Title, Color = TrendChart.Color(0), Values = past.Values.Select(v => (double)v).ToList() } }, 150), null), 0, 0, 0, 12);
                };
                trend.Click += delegate { showTrend = !showTrend; draw(); };
                draw();
            }
            Button only = part == null ? null : U.Btn("Only: " + part.Label + "   \u2715", null, delegate { part = null; Go(r, null); }, "Btn");
            if (only != null) only.ToolTip = "Show all " + N(total) + " rows of this report";
            sp.Children.Add(SectionPage.Toolbar(box, columns, export, trend, only, chip));
            sp.Children.Add(line);
            TextBlock info = U.Dim("", 12);
            sp.Children.Add(U.M(info, 0, 0, 0, 8));

            // ---- breakdown on the right
            List<int> ways = Enumerable.Range(0, r.Columns.Length).Where(i => r.Columns[i].By && CloudReports.Count(all, i).Count > 1).ToList();
            if (by == null || r.Column(by) < 0)   // start with one that tells more than yes or no
            {
                List<int> rich = ways.Where(i => CloudReports.Count(all, i).Count > 2).ToList();
                by = ways.Count == 0 ? null : r.Columns[rich.Count > 0 ? rich[0] : ways[0]].Name;
            }
            ContentControl bars = new ContentControl();
            Button way = U.Btn("By " + (by ?? ""), Glyph.ChevronDown, null, "Btn");
            List<GridRow> rows = all.Select(x => (GridRow)new WideRow(Enumerable.Range(0, r.Columns.Length).Select(x.Text).ToArray()).WithTag(x)).ToList();

            Action apply = null;
            apply = delegate
            {
                filter = box.Text.Trim();
                List<GridRow> hits = filter.Length == 0 ? rows : rows.Where(x => ((WideRow)x).All.Any(s => s.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0)).ToList();
                int col = by == null ? -1 : r.Column(by);
                if (col >= 0)
                {
                    List<KeyValuePair<string, int>> count = CloudReports.Count(hits.Select(x => (CloudReportRow)x.Tag), col);
                    const int top = 12;
                    List<DashItem> items = count.Take(top).Select(k => new DashItem(k.Key == "-" ? "(empty)" : k.Key, k.Value, k.Key == value ? DashboardService.Orange : DashboardService.Blue, k.Key)).ToList();
                    StackPanel s = new StackPanel();
                    s.Children.Add(Charts.Bars(items, delegate (DashItem i) { value = i.ListKey == value ? null : i.ListKey; apply(); }));
                    if (count.Count > top) s.Children.Add(U.M(U.Dim("and " + N(count.Count - top) + " more", 12), 0, 8, 0, 0));
                    bars.Content = s;
                    if (value != null) hits = hits.Where(x => CloudReports.Keys((CloudReportRow)x.Tag, col).Contains(value)).ToList();
                }
                if (sort >= 0)
                {
                    int k = sort;
                    hits = hits.ToList();
                    List<GridRow> sorted = hits.OrderBy(x => ((CloudReportRow)x.Tag).Values[k], new Cells()).ToList();
                    if (down) sorted.Reverse();
                    hits = sorted;
                }
                grid.ItemsSource = hits;
                for (int i = 0; i < grid.Columns.Count; i++) grid.Columns[i].SortDirection = i == sort ? (ListSortDirection?)(down ? ListSortDirection.Descending : ListSortDirection.Ascending) : null;
                export.IsEnabled = hits.Count > 0;
                chip.Child = value == null ? null : U.Btn(by + ": " + (value == "-" ? "(empty)" : value) + "   \u2715", null, delegate { value = null; apply(); }, "Btn");
                info.Text = (all.Count == 0 ? "Nothing found" : (hits.Count == all.Count ? "" : N(hits.Count) + " of ") + N(all.Count) + (all.Count == 1 ? " row" : " rows")) +
                    (all.Count == 0 ? "" : groups ? "   \u00B7   double-click a row to see the members" : people ? "   \u00B7   double-click a row to open the person" : "");
            };
            grid.Sorting += delegate (object o, DataGridSortingEventArgs e)
            {
                e.Handled = true;   // sorted by value: the text of dates and sizes would give the wrong order
                int i = int.Parse(e.Column.SortMemberPath, CultureInfo.InvariantCulture);
                down = i == sort && !down; sort = i;
                apply();
            };
            box.TextChanged += delegate { apply(); };
            apply();

            Border card = U.Card(grid, 4);
            if (ways.Count == 0) return card;
            ContextMenu menu = new ContextMenu { PlacementTarget = way, Placement = PlacementMode.Bottom, MaxHeight = 460 };
            foreach (int i in ways)
            {
                string name = r.Columns[i].Name;
                MenuItem m = new MenuItem { Header = name };
                m.Click += delegate { Go2(name, way, apply); };
                menu.Items.Add(m);
            }
            way.Click += delegate { menu.IsOpen = true; };
            way.ToolTip = "Choose what to count by";
            way.HorizontalAlignment = HorizontalAlignment.Left;
            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = bars };
            DockPanel side = new DockPanel();
            DockPanel.SetDock(way, Dock.Top);
            way.Margin = new Thickness(0, 0, 0, 10);
            side.Children.Add(way);
            side.Children.Add(sv);
            Border right = U.Card(side, 14);
            right.Width = 280;
            right.Margin = new Thickness(14, 0, 0, 14);
            DockPanel both = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            both.Children.Add(right);
            both.Children.Add(card);
            both.SizeChanged += delegate { right.Visibility = both.ActualWidth >= 760 ? Visibility.Visible : Visibility.Collapsed; };   // on a small window the table needs the room
            return both;
        }

        void Go2(string name, Button way, Action apply)
        {
            by = name; value = null;
            TextBlock t = FindText(way.Content as UIElement);
            if (t != null) t.Text = "By " + name;
            apply();
        }

        static TextBlock FindText(UIElement e)
        {
            if (e is TextBlock) return (TextBlock)e;
            Panel p = e as Panel;
            return p == null ? null : p.Children.OfType<TextBlock>().LastOrDefault();   // the icon is a text block too, and comes first
        }

        class Cells : IComparer<object> { public int Compare(object a, object b) { return CloudReports.Compare(a, b); } }
    }
}
