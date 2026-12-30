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

    /// <summary>"Detailed reports" of the Microsoft 365 page: the tenant in numbers, the list of reports, and one open report with breakdown, filter, columns and export.</summary>
    class CloudReportsView
    {
        public const string Section = "Detailed reports";

        readonly CloudData d;
        readonly Window win;
        readonly Action<string> openUser;
        readonly Action show;           // shows this section again
        bool keep;                      // set while the section is shown to open a report; a click on the menu goes back to the list

        // what is open, so a change of theme or coming back from a user returns to the same place
        CloudReport open;
        CloudReport parent;             // the list of groups behind the members of one group
        string find = "", filter = "", by, value;
        int sort = -1;
        bool down;
        readonly Dictionary<string, HashSet<string>> chosen = new Dictionary<string, HashSet<string>>();   // columns the user picked, per report

        public CloudReportsView(CloudData data, Window owner, Action<string> openUser, Action show) { d = data; win = owner; this.openUser = openUser; this.show = show; }

        public string OpenTitle { get { return open == null ? null : open.Title; } }

        /// <summary>After a refresh or a change of theme: the same report over the new data. The members of one group are left, because the group may be gone.</summary>
        public void CopyFrom(CloudReportsView o)
        {
            open = o.parent ?? o.open; find = o.find;
            if (o.parent == null) { filter = o.filter; by = o.by; value = o.value; sort = o.sort; down = o.down; }
            foreach (KeyValuePair<string, HashSet<string>> x in o.chosen) chosen[x.Key] = x.Value;
            keep = open != null;
        }

        /// <summary>Shows the section with the report that was open last.</summary>
        public void Return() { keep = true; show(); }

        public void Open(string id) { Go(CloudReports.Find(id), null); }

        void Go(CloudReport r, CloudReport from)
        {
            open = r; parent = from; filter = ""; by = null; value = null; sort = -1; down = false; keep = true;
            show();
        }

        public FrameworkElement Build(StackPanel sp)
        {
            if (!keep) { open = null; parent = null; }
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
                default: return Glyph.Clock;
            }
        }

        // ============================================================ the tenant in numbers, and the list of reports

        void List(StackPanel sp)
        {
            sp.Children.Add(U.M(U.Wrap(U.Dim(N(CloudReports.All.Count) + " lists over the whole tenant, made from the data that was just read. Click a number to see who or what is behind it.", 12.5)), 0, 0, 0, 12));
            TextBox f = SectionPage.Filter("Find a report, for example guest or expire");
            f.Width = 340;
            sp.Children.Add(SectionPage.Toolbar(f));
            StackPanel body = new StackPanel();
            sp.Children.Add(body);
            FillPanel facts = new FillPanel { FillLast = true, Margin = new Thickness(0, 0, -14, 6) };
            foreach (KeyValuePair<string, List<CloudReports.Fact>> area in CloudReports.Facts(d)) facts.Add(FactCard(area.Key, area.Value));
            Action fill = delegate
            {
                find = f.Text.Trim();
                body.Children.Clear();
                if (find.Length == 0) body.Children.Add(facts);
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

        Border FactCard(string title, List<CloudReports.Fact> facts)
        {
            StackPanel p = new StackPanel();
            foreach (CloudReports.Fact x in facts)
            {
                CloudReports.Fact f = x;
                DockPanel row = new DockPanel();
                TextBlock n = U.Text(f.Count == null ? "-" : N(f.Count.Value), 13.5, FontWeights.SemiBold, f.Bad && f.Count > 0 ? "WarnFg" : "Text");
                DockPanel.SetDock(n, Dock.Right);
                row.Children.Add(n);
                row.Children.Add(U.Trim(U.Text(f.Name, 13, FontWeights.Normal, "Text")));
                Button b = U.Btn(null, null, delegate { Open(f.Report); }, "GhostBtn");
                b.Content = row;
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Padding = new Thickness(6, 4, 6, 4);
                if (f.Count == null) b.ToolTip = "Could not be read. See Not collected.";
                System.Windows.Automation.AutomationProperties.SetName(b, title + ": " + f.Name);
                p.Children.Add(b);
            }
            Border card = U.TitledCard(title, GlyphOf(title), p, null);
            card.Width = 270;
            card.Margin = new Thickness(0, 0, 14, 14);
            return card;
        }

        Button Item(CloudReport r)
        {
            StackPanel t = new StackPanel();
            t.Children.Add(U.Text(r.Title, 13.5, FontWeights.SemiBold, "Text"));
            t.Children.Add(U.M(U.Wrap(U.Dim(r.Description, 12)), 0, 2, 0, 0));
            Button b = U.Btn(null, null, delegate { Go(r, null); }, "GhostBtn");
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

        FrameworkElement OneReport(StackPanel sp)
        {
            CloudReport r = open;
            for (int i = sp.Children.Count - 1; i >= 0; i--)   // the report's own title replaces the section's
                if (sp.Children[i] is TextBlock && ((TextBlock)sp.Children[i]).Text == Section) sp.Children.RemoveAt(i);
            Button back = U.Btn(parent == null ? Section : parent.Title, Glyph.Back, delegate { Go(parent, null); }, "GhostBtn");
            back.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(U.M(back, 0, 0, 0, 6));
            sp.Children.Add(U.Text(r.Title, 18, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.M(U.Wrap(U.Dim(r.Description, 12.5)), 0, 3, 0, 12));

            List<CloudReportRow> all = r.Run(d);
            if (all == null) { sp.Children.Add(U.Banner("This could not be read. Not collected says why.", Glyph.Warning, "WarnBg", "WarnFg")); return null; }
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
                for (int i = 0; i < r.Columns.Length; i++) { grid.Columns[i].MinWidth = r.Columns[i].Width * 0.7; grid.Columns[i].Width = new DataGridLength(r.Columns[i].Width, DataGridLengthUnitType.Star); }
            };
            stretch();
            bool groups = all.Count > 0 && (all[0].Item is CloudGroup || all[0].Item is CloudTeam);
            bool people = all.Any(x => x.User != null);
            U.OnOpen(grid, delegate (GridRow row)
            {
                CloudReportRow x = (CloudReportRow)row.Tag;
                CloudGroup g = x.Item as CloudGroup ?? (x.Item is CloudTeam ? ((CloudTeam)x.Item).Group : null);
                if (g != null) Go(CloudReports.MembersOf(g), r);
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
            Button export = U.Btn("Export CSV", Glyph.Save, delegate
            {
                CsvFile.Save(win, "Microsoft 365 " + r.Title, r.Columns.Select(c => c.Name).ToArray(), grid.ItemsSource.Cast<GridRow>().Select(x => x.Cells(r.Columns.Length)).ToList());
            }, "AccentBtn");
            export.ToolTip = "Save the rows below as a CSV file, with every column, also the hidden ones";
            Border chip = new Border { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(SectionPage.Toolbar(box, columns, export, chip));
            TextBlock info = U.Dim("", 12);
            sp.Children.Add(U.M(info, 0, 0, 0, 8));

            // ---- breakdown on the right
            List<int> ways = Enumerable.Range(0, r.Columns.Length).Where(i => r.Columns[i].By && CloudReports.Count(all, i).Count > 1).ToList();
            if (by == null || r.Column(by) < 0) by = ways.Count == 0 ? null : r.Columns[ways[0]].Name;
            ContentControl bars = new ContentControl();
            Button way = U.Btn("By " + (by ?? ""), Glyph.ChevronRight, null, "Btn");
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

            Border table = U.Card(grid, 4);
            if (ways.Count == 0) return table;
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
            both.Children.Add(table);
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
