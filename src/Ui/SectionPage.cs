using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ADDoctor
{
    /// <summary>What the DNS and DHCP pages need from the main window.</summary>
    public interface INetHost : IHost
    {
        bool ReadOnly { get; }
        /// <summary>Asks for confirmation (if given), runs the change off the UI thread, shows errors. True when it worked.</summary>
        Task<bool> RunNetChange(string confirm, string done, Action<AdConnection> work);
        /// <summary>Opens an object listed under a finding ("sam", name) or another page ("page", "DNS").</summary>
        void OpenItem(string kind, string value);
    }

    public class SectionDef
    {
        public string Name, Glyph;
        public int Count;
        public string Worst;            // worst finding severity in the section, or "warn" for not-collected style badges
        public SectionDef(string name, string glyph, int count, string worst) { Name = name; Glyph = glyph; Count = count; Worst = worst; }
    }

    /// <summary>A page with a title, a section menu on the left and the selected section on the right (like Health).</summary>
    public class SectionPage
    {
        readonly Dictionary<string, RadioButton> menu = new Dictionary<string, RadioButton>();
        readonly ScrollViewer body = new ScrollViewer();
        readonly Func<string, StackPanel, FrameworkElement> build;   // may return a large table that fills the rest of the page
        readonly ContentControl host = new ContentControl();
        public FrameworkElement Root { get; private set; }
        public string Current { get; private set; }
        readonly Action<string> shown;   // told about every section that opens, also through a link on the page

        public SectionPage(string title, string subtitle, UIElement headerRight, List<SectionDef> sections, string groupName, Func<string, StackPanel, FrameworkElement> build, bool ownMenu = true, Action<string> shown = null)
        {
            this.build = build; this.shown = shown;
            DockPanel root = new DockPanel();

            Border head = U.PageHeader(title, subtitle, PageGlyph(title), headerRight, null);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            StackPanel nav = new StackPanel();
            foreach (SectionDef s in sections)
            {
                SectionDef sec = s;
                RadioButton rb = new RadioButton();
                Style st = U.S("Nav");
                if (st != null) rb.Style = st;
                rb.GroupName = groupName;
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(U.Icon(sec.Glyph, 14, null));
                TextBlock t = U.Trim(U.Text(sec.Name, 13, FontWeights.Normal, null));
                t.Margin = new Thickness(10, 0, 6, 0);
                Grid.SetColumn(t, 1);
                g.Children.Add(t);
                if (sec.Count > 0)
                {
                    string w = sec.Worst;
                    bool crit = w == "Critical", warn = w == "High" || w == "Medium" || w == "warn";
                    Border badge = U.Chip(sec.Count.ToString("N0", CultureInfo.CurrentCulture), null, crit ? "CritBg" : warn ? "WarnBg" : "Surface2", crit ? "CritFg" : warn ? "WarnFg" : "TextDim");
                    badge.Margin = new Thickness(0);
                    Grid.SetColumn(badge, 2);
                    g.Children.Add(badge);
                }
                rb.Content = g;
                rb.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                rb.Click += delegate { Show(sec.Name); };
                menu[sec.Name] = rb;
                nav.Children.Add(rb);
            }
            if (ownMenu)   // else the sections are in the sidebar
            {
                Border navHost = MenuPane(nav);
                DockPanel.SetDock(navHost, Dock.Left);
                root.Children.Add(navHost);
            }

            body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            root.Children.Add(host);
            Root = root;
        }

        /// <summary>The section menu down the left side of a page, on its own white pane.</summary>
        internal static Border MenuPane(UIElement menu)
        {
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = menu;
            Border b = new Border();
            b.Width = 236;
            b.Padding = new Thickness(12, 12, 6, 12);
            b.BorderThickness = new Thickness(0, 0, 1, 0);
            b.SetResourceReference(Border.BackgroundProperty, "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, "Border");
            b.Child = sv;
            return b;
        }

        static string PageGlyph(string title)
        {
            switch (title)
            {
                case "DNS": return Glyph.Dns;
                case "DHCP": return Glyph.Dhcp;
                case "Activity": return Glyph.History;
                case "Insights": return Glyph.Insights;
                case "Microsoft 365": return "\uE753";   // cloud
                default: return Glyph.Report;
            }
        }

        public void Show(string section)
        {
            Current = section;
            if (shown != null) shown(section);
            RadioButton rb;
            if (menu.TryGetValue(section, out rb)) rb.IsChecked = true;
            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(24, 20, 28, 28);
            if (section != "Overview" && section != "Findings")
                sp.Children.Add(U.M(U.Text(section, 18, FontWeights.SemiBold, "Text"), 0, 0, 0, 12));
            FrameworkElement fill;
            try { fill = build(section, sp); }
            catch (Exception ex)
            {
                sp.Children.Add(U.Banner("This section failed to render: " + ex.Message, Glyph.Error, "CritBg", "CritFg"));
                fill = null;
            }
            if (fill != null)
            {
                // a large table with its own scrolling fills the space under the section header
                body.Content = null;
                DockPanel dp = new DockPanel();
                dp.Margin = new Thickness(24, 20, 28, 12);
                sp.Margin = new Thickness(0);
                DockPanel.SetDock(sp, Dock.Top);
                dp.Children.Add(sp);
                dp.Children.Add(fill);
                host.Content = dp;
            }
            else
            {
                body.Content = sp;
                body.ScrollToTop();
                host.Content = body;
            }
        }

        /// <summary>The numbers in the menu changed, but not the section that is open.</summary>
        public void Tell() { if (shown != null) shown(Current); }

        double mark;
        /// <summary>Remembers how far the page is scrolled, before something on it opens.</summary>
        public void Mark(string section) { if (host.Content == body && Current == section) mark = body.VerticalOffset; }

        /// <summary>Shows a section where it was left.</summary>
        public void BackTo(string section)
        {
            double y = mark;
            Show(section);
            if (host.Content != body) return;
            body.UpdateLayout();
            body.ScrollToVerticalOffset(y);
        }

        /// <summary>Re-renders the current section (after a change or a reload).</summary>
        public void Refresh() { if (Current != null) Show(Current); }

        // ------------------------------------------------------------ shared helpers for the DNS and DHCP pages

        public static Border Block(string title, string glyph, UIElement content)
        {
            Border b = U.TitledCard(title, glyph, content, null);
            b.Margin = new Thickness(0, 0, 0, 14);
            return b;
        }

        public static FrameworkElement Kv(params string[] pairs)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                int row = i / 2;
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock k = U.Dim(pairs[i], 12.5);
                k.Margin = new Thickness(0, 4, 8, 4);
                TextBlock v = U.Wrap(U.Text(string.IsNullOrEmpty(pairs[i + 1]) ? "-" : pairs[i + 1], 12.5, FontWeights.SemiBold, "Text"));
                v.Margin = new Thickness(0, 4, 0, 4);
                Grid.SetRow(k, row); Grid.SetRow(v, row); Grid.SetColumn(v, 1);
                g.Children.Add(k); g.Children.Add(v);
            }
            return g;
        }

        public static DataGrid Table(List<GridRow> rows, Action<GridRow> onOpen, double maxHeight, params string[] cols)
        {
            DataGrid g = U.Table(cols);
            g.ItemsSource = rows;
            if (maxHeight > 0) g.MaxHeight = maxHeight;
            if (onOpen != null) U.OnOpen(g, onOpen);
            return g;
        }

        public static FrameworkElement TableOrNone(List<GridRow> rows, Action<GridRow> onOpen, string none, params string[] cols)
        {
            if (rows.Count == 0) return U.Dim(none ?? "None.", 12.5);
            return Table(rows, onOpen, 420, cols);
        }

        public static void Findings(StackPanel sp, List<DomainAudit.Finding> findings, Action<string, string> open, string none)
        {
            if (findings.Count == 0) { sp.Children.Add(U.Banner(none, Glyph.Check, "OkBg", "OkFg")); return; }
            foreach (DomainAudit.Finding f in findings) sp.Children.Add(AuditView.FindingCard(f, open));
        }

        public static string Worst(List<DomainAudit.Finding> f)
        {
            string[] order = { "Critical", "High", "Medium", "Low" };
            foreach (string s in order) foreach (DomainAudit.Finding x in f) if (x.Severity == s) return s;
            return null;
        }

        public static Severity? TileSev(string worst)
        {
            if (worst == "Critical" || worst == "High") return Severity.Critical;
            if (worst == "Medium") return Severity.Warning;
            if (worst == "Low") return Severity.Info;
            return Severity.OK;
        }

        public static void NotCollected(StackPanel sp, List<DomainAudit.CollectError> errors, string why)
        {
            if (errors.Count == 0) { sp.Children.Add(U.Banner("Everything was read.", Glyph.Check, "OkBg", "OkFg")); return; }
            sp.Children.Add(U.M(U.Banner("These parts could not be read, so they are left out of the findings rather than reported as a pass. " + why,
                Glyph.Info, "Surface2", "TextDim"), 0, 0, 0, 12));
            List<GridRow> rows = new List<GridRow>();
            foreach (DomainAudit.CollectError e in errors) rows.Add(new GridRow(e.Check, e.Error));
            sp.Children.Add(Block("Not collected", Glyph.Warning, Table(rows, null, 0, "What|260", "Why|*")));
        }

        /// <summary>A row of controls above a table: filter box, pickers and action buttons.</summary>
        public static WrapPanel Toolbar(params UIElement[] items)
        {
            WrapPanel w = new WrapPanel();
            w.Margin = new Thickness(0, 0, 0, 10);
            foreach (UIElement e in items)
            {
                if (e == null) continue;
                FrameworkElement fe = e as FrameworkElement;
                if (fe != null) fe.Margin = new Thickness(0, 0, 8, 6);
                w.Children.Add(e);
            }
            return w;
        }

        public static TextBox Filter(string placeholder)
        {
            TextBox f = U.Input(placeholder, "Input");
            f.Width = 260;
            return f;
        }

        /// <summary>Loading placeholder shown while a table is read in the background.</summary>
        public static FrameworkElement Loading(string text)
        {
            StackPanel p = U.Row(U.Icon(Glyph.Clock, 14, "TextDim"), U.M(U.Dim(text, 13), 8, 0, 0, 0));
            p.Margin = new Thickness(0, 8, 0, 8);
            return p;
        }

        public static string Ago(DateTime local)
        {
            return local.ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture);
        }

        public static void Hand(FrameworkElement e) { e.Cursor = Cursors.Hand; }
    }
}
