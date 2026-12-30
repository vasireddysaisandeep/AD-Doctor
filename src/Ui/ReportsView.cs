using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>What the Reports page shows; kept by the main window, so Back and a theme change return to the same report.</summary>
    public class ReportsState
    {
        public string Section = ReportsView.AllReports;
        public string OpenId;        // report that is open, null while a list of reports is showing
        public string Filter = "";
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
                default: return Glyph.Lock;
            }
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        void Go(string section, string reportId)
        {
            if (state.OpenId != reportId) state.Filter = "";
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
            sp.Children.Add(SectionPage.Toolbar(filter, export, refresh));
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
                Action apply = delegate
                {
                    state.Filter = filter.Text;
                    string f = filter.Text.Trim();
                    List<GridRow> hits = f.Length == 0 ? all : all.FindAll(x => Matches((ReportRow)x.Tag, f));
                    grid.ItemsSource = hits;
                    export.IsEnabled = hits.Count > 0;
                    info.Text = (all.Count == 0 ? "Nothing found" : (hits.Count == all.Count ? "" : N(hits.Count) + " of ") + N(all.Count) + (all.Count == 1 ? " row" : " rows")) +
                        "   ·   read at " + res.Read.ToString("HH:mm", CultureInfo.CurrentCulture) + (all.Count == 0 ? "" : "   ·   double-click a row to open it");
                };
                filter.TextChanged += delegate { apply(); };
                apply();
            };

            int t = ++token;
            ReportResult known;
            if (state.Results.TryGetValue(r.Id, out known)) { show(known); return U.Card(grid, 4); }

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
            return U.Card(grid, 4);
        }

        static bool Matches(ReportRow r, string find)
        {
            foreach (string s in r.Cells) if ((s ?? "").IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        ExportTable Export(Report r, DataGrid grid)
        {
            int[] shown = new int[r.VisibleColumns.Length];
            for (int i = 0; i < shown.Length; i++) shown[i] = i;
            ExportTable t = new ExportTable { Title = r.Title, Subtitle = r.Description, Source = host.Conn.DomainDns, Filter = state.Filter, Headers = r.Headers, DocColumns = shown };
            ReportResult res;
            if (state.Results.TryGetValue(r.Id, out res)) { t.Read = res.Read; t.Notes.AddRange(res.Notes); }
            foreach (object o in grid.Items) { ReportRow x = (ReportRow)((GridRow)o).Tag; t.Add(x.Cells, x.Mark); }   // sorted and filtered like the table
            return t;
        }
    }
}
