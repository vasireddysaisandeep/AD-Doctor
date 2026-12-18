using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ADDoctor.Compliance;

namespace ADDoctor
{
    /// <summary>
    /// Health > Compliance: the Health results seen through the controls of one framework or regulation.
    /// Each control shows pass, fail or not assessed, with the checks and findings behind it.
    /// </summary>
    public class ComplianceView
    {
        readonly AuditResult r;
        readonly Action<string, string> open;
        readonly List<FrameworkResult> results;
        readonly StackPanel root = new StackPanel();
        ControlStatus? statusFilter;

        public FrameworkElement Root { get { return root; } }

        public ComplianceView(AuditResult result, Action<string, string> open)
        {
            r = result;
            this.open = open;
            if (r.Compliance == null) r.Compliance = ComplianceEngine.Evaluate(r);
            results = r.Compliance;
            Render();
        }

        FrameworkResult Current
        {
            get
            {
                foreach (FrameworkResult f in results) if (f.Framework.Key == r.ComplianceFramework) return f;
                return results[0];
            }
        }

        void Render()
        {
            root.Children.Clear();
            root.Children.Add(U.Banner("This maps the Health checks to the controls of each framework. It is evidence for the Active Directory, DNS and DHCP part of " +
                "those controls, not a certification or an audit opinion. Pass means no problem was found in what AD Doctor can see; most controls also need " +
                "policies, processes and evidence from other systems. A check that could not run is shown as not assessed, never as a pass.",
                Glyph.Info, "InfoBg", "InfoFg"));

            // ---- framework chips
            FrameworkResult cur = Current;
            WrapPanel chips = new WrapPanel();
            chips.Margin = new Thickness(0, 2, 0, 8);
            foreach (FrameworkResult f in results)
            {
                FrameworkResult fr = f;
                int fails = fr.Count(ControlStatus.Fail);
                chips.Children.Add(Chip(fr.Framework.Name, fails > 0 ? fails + " failing" : null, fr == cur,
                    delegate { r.ComplianceFramework = fr.Framework.Key; statusFilter = null; Render(); }));
            }
            root.Children.Add(chips);

            // ---- framework header
            Framework fw = cur.Framework;
            StackPanel about = new StackPanel();
            about.Children.Add(U.Wrap(U.Text(fw.Edition, 13, FontWeights.SemiBold, "Text")));
            about.Children.Add(U.M(U.Wrap(U.Dim(fw.Basis, 12.5)), 0, 6, 0, 0));
            about.Children.Add(U.M(U.Wrap(U.Dim(fw.Caveat, 12.5)), 0, 6, 0, 0));
            Button export = U.Btn("Export CSV", Glyph.Save, delegate { ExportCsv(cur); }, "Btn");
            Border head = U.TitledCard(fw.Name, Glyph.Report, about, export);
            head.Margin = new Thickness(0, 0, 0, 12);
            root.Children.Add(head);

            // ---- status tiles
            WrapPanel tiles = new WrapPanel();
            tiles.Margin = new Thickness(0, 0, 0, 6);
            tiles.Children.Add(Tile(ControlStatus.Fail, cur.Count(ControlStatus.Fail)));
            tiles.Children.Add(Tile(ControlStatus.Pass, cur.Count(ControlStatus.Pass)));
            tiles.Children.Add(Tile(ControlStatus.NotAssessed, cur.Count(ControlStatus.NotAssessed)));
            root.Children.Add(tiles);

            // ---- controls, failing first
            int shown = 0;
            foreach (ControlStatus s in new ControlStatus[] { ControlStatus.Fail, ControlStatus.Pass, ControlStatus.NotAssessed })
            {
                if (statusFilter.HasValue && statusFilter.Value != s) continue;
                foreach (ControlResult c in cur.Controls)
                    if (c.Status == s) { root.Children.Add(ControlCard(c)); shown++; }
            }
            if (shown == 0) root.Children.Add(U.Banner("No controls with this status.", Glyph.Info, "Surface2", "TextDim"));
        }

        // ============================================================ pieces

        static string Label(ControlStatus s)
        {
            switch (s) { case ControlStatus.Fail: return "Fail"; case ControlStatus.Pass: return "Pass"; default: return "Not assessed"; }
        }

        static string BgKey(ControlStatus s) { return s == ControlStatus.Fail ? "CritBg" : s == ControlStatus.Pass ? "OkBg" : "Surface2"; }
        static string FgKey(ControlStatus s) { return s == ControlStatus.Fail ? "CritFg" : s == ControlStatus.Pass ? "OkFg" : "TextDim"; }
        static string GlyphOf(ControlStatus s) { return s == ControlStatus.Fail ? Glyph.Error : s == ControlStatus.Pass ? Glyph.Check : Glyph.Info; }

        Button Tile(ControlStatus s, int count)
        {
            Button b = new Button();
            Style st = U.S("TileBtn");
            if (st != null) b.Style = st;
            b.Width = 196;
            bool selected = statusFilter.HasValue && statusFilter.Value == s;
            if (selected) { b.SetResourceReference(Button.BorderBrushProperty, "Accent"); b.BorderThickness = new Thickness(2); }
            StackPanel sp = new StackPanel();
            Border ic = new Border();
            ic.Width = 32; ic.Height = 32; ic.CornerRadius = new CornerRadius(8);
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            ic.SetResourceReference(Border.BackgroundProperty, count > 0 ? BgKey(s) : "Surface2");
            TextBlock g = U.Icon(GlyphOf(s), 15, count > 0 ? FgKey(s) : "TextDim");
            g.HorizontalAlignment = HorizontalAlignment.Center;
            g.VerticalAlignment = VerticalAlignment.Center;
            ic.Child = g;
            sp.Children.Add(ic);
            sp.Children.Add(U.M(U.Text(count.ToString(CultureInfo.CurrentCulture), 28, FontWeights.SemiBold, count > 0 ? FgKey(s) : "Text"), 0, 10, 0, 0));
            sp.Children.Add(U.Text(s == ControlStatus.Fail ? "Failing controls" : s == ControlStatus.Pass ? "Passing controls" : "Not assessed", 13, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.Dim(selected ? "showing only these" : count > 0 ? "click to show only these" : "none", 12));
            b.Content = sp;
            b.Click += delegate { statusFilter = selected ? (ControlStatus?)null : s; Render(); };
            return b;
        }

        static Border Chip(string text, string sub, bool selected, Action click)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(14);
            b.Padding = new Thickness(12, 5, 12, 5);
            b.Margin = new Thickness(0, 0, 8, 8);
            b.BorderThickness = new Thickness(1);
            b.Cursor = Cursors.Hand;
            b.SetResourceReference(Border.BackgroundProperty, selected ? "Accent" : "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : "Border");
            StackPanel p = U.Row(U.Text(text, 12.5, FontWeights.SemiBold, selected ? "AccentText" : "Text"));
            if (sub != null) p.Children.Add(U.M(U.Text(sub, 12, FontWeights.Normal, selected ? "AccentText" : "CritFg"), 8, 0, 0, 0));
            b.Child = p;
            if (!selected)
            {
                b.MouseEnter += delegate { b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
                b.MouseLeave += delegate { b.SetResourceReference(Border.BackgroundProperty, "Surface"); };
            }
            b.MouseLeftButtonUp += delegate { click(); };
            return b;
        }

        FrameworkElement ControlCard(ControlResult c)
        {
            StackPanel sp = new StackPanel();

            DockPanel top = new DockPanel();
            Border status = U.Chip(Label(c.Status) + (c.Partial ? " (partly assessed)" : ""), GlyphOf(c.Status), BgKey(c.Status), FgKey(c.Status));
            status.Margin = new Thickness(10, 0, 0, 0);
            status.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(status, Dock.Right);
            top.Children.Add(status);
            StackPanel title = new StackPanel();
            title.Children.Add(U.Text(c.Control.Id, 12.5, FontWeights.SemiBold, "Accent"));
            title.Children.Add(U.M(U.Wrap(U.Text(c.Control.Title, 15, FontWeights.SemiBold, "Text")), 0, 2, 0, 2));
            title.Children.Add(U.Wrap(U.Dim(c.Control.Summary, 12.5)));
            top.Children.Add(title);
            sp.Children.Add(top);

            if (!string.IsNullOrEmpty(c.Control.Note))
                sp.Children.Add(U.M(U.Banner(c.Control.Note, Glyph.Info, "Surface2", "TextDim"), 0, 10, 0, 0));

            // the checks behind the control
            if (c.Checks.Count > 0)
            {
                StackPanel rows = new StackPanel();
                rows.Margin = new Thickness(0, 10, 0, 0);
                rows.Children.Add(U.M(U.Text("Evidence from Health (" + c.Checks.Count + " check" + (c.Checks.Count == 1 ? "" : "s") + ")", 12, FontWeights.SemiBold, "TextDim"), 0, 0, 0, 4));
                foreach (CheckOutcome o in c.Checks)
                {
                    DockPanel row = new DockPanel();
                    row.Margin = new Thickness(0, 3, 0, 3);
                    TextBlock ic = U.Icon(GlyphOf(o.Status), 12, FgKey(o.Status));
                    ic.Width = 22;
                    ic.VerticalAlignment = VerticalAlignment.Top;
                    ic.Margin = new Thickness(0, 2, 0, 0);
                    DockPanel.SetDock(ic, Dock.Left);
                    row.Children.Add(ic);
                    StackPanel t = new StackPanel();
                    string state = o.Status == ControlStatus.Fail ? (o.Findings.Count == 1 ? o.Findings[0].Severity : o.Findings.Count + " findings")
                                 : o.Status == ControlStatus.Pass ? "passed" : "not assessed";
                    t.Children.Add(U.Wrap(U.Text(o.Check.Name + "  ·  " + state, 13, FontWeights.Normal, "Text")));
                    if (o.Reason != null) t.Children.Add(U.Wrap(U.Dim(o.Reason, 12)));
                    row.Children.Add(t);
                    rows.Children.Add(row);
                }
                sp.Children.Add(rows);
            }

            // findings, collapsed until asked for
            List<DomainAudit.Finding> findings = c.Findings;
            if (findings.Count > 0)
            {
                StackPanel host = new StackPanel();
                host.Margin = new Thickness(0, 10, 0, 0);
                Button toggle = null;
                toggle = U.Btn("Show " + findings.Count + " finding" + (findings.Count == 1 ? "" : "s"), Glyph.ChevronRight, delegate
                {
                    if (host.Children.Count > 0) { host.Children.Clear(); SetText(toggle, "Show " + findings.Count + " finding" + (findings.Count == 1 ? "" : "s")); return; }
                    foreach (DomainAudit.Finding f in findings) host.Children.Add(AuditView.FindingCard(f, open));
                    SetText(toggle, "Hide findings");
                }, "Btn");
                toggle.HorizontalAlignment = HorizontalAlignment.Left;
                toggle.Margin = new Thickness(0, 10, 0, 0);
                sp.Children.Add(toggle);
                sp.Children.Add(host);
            }

            Border card = U.Card(sp, 16);
            card.Margin = new Thickness(0, 0, 0, 10);
            return card;
        }

        static void SetText(Button b, string text)
        {
            StackPanel c = b.Content as StackPanel;
            if (c == null || c.Children.Count == 0) return;
            TextBlock t = c.Children[c.Children.Count - 1] as TextBlock;
            if (t != null) t.Text = text;
        }

        // ============================================================ export

        static string Csv(string s) { return "\"" + (s ?? "").Replace("\"", "\"\"") + "\""; }

        void ExportCsv(FrameworkResult fr)
        {
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.Filter = "CSV file (*.csv)|*.csv";
            dlg.FileName = "Compliance_" + fr.Framework.Key + "_" + (r.Domain ?? "domain") + "_" + r.Finished.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".csv";
            Window owner = Window.GetWindow(root);
            if (dlg.ShowDialog(owner) != true) return;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(string.Join(",", new string[] { Csv("Framework"), Csv("Edition"), Csv("Domain"), Csv("Run"), Csv("Control"), Csv("Title"),
                    Csv("Control status"), Csv("Check"), Csv("Check status"), Csv("Findings"), Csv("Not assessed because") }));
                string run = r.Finished.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                foreach (ControlResult c in fr.Controls)
                {
                    string cs = Label(c.Status) + (c.Partial ? " (partly assessed)" : "");
                    if (c.Checks.Count == 0)
                    {
                        sb.AppendLine(string.Join(",", new string[] { Csv(fr.Framework.Name), Csv(fr.Framework.Edition), Csv(r.Domain), Csv(run), Csv(c.Control.Id),
                            Csv(c.Control.Title), Csv(cs), Csv(""), Csv(""), Csv(""), Csv(c.Control.Note) }));
                        continue;
                    }
                    foreach (CheckOutcome o in c.Checks)
                    {
                        List<string> titles = new List<string>();
                        foreach (DomainAudit.Finding f in o.Findings) titles.Add(f.Severity + ": " + f.Title);
                        sb.AppendLine(string.Join(",", new string[] { Csv(fr.Framework.Name), Csv(fr.Framework.Edition), Csv(r.Domain), Csv(run), Csv(c.Control.Id),
                            Csv(c.Control.Title), Csv(cs), Csv(o.Check.Name), Csv(Label(o.Status)), Csv(string.Join("; ", titles.ToArray())), Csv(o.Reason) }));
                    }
                }
                File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex) { ModernDialog.Alert(owner, "Export failed", ex.Message, true); }
        }
    }
}
