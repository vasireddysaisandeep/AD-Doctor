using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ADDoctor.Cloud;

namespace ADDoctor
{
    /// <summary>Draws a Microsoft 365 section like the on-premises dashboard: verdict and readings, number tiles, charts and what needs attention. Everything opens the list behind it.</summary>
    public class CloudDash
    {
        /// <summary>What a click opens: a list, or a finding by its key ("*" = all of them, "+" = the tips from Secure Score).</summary>
        public Action<DashPick> OpenList;
        public Action<string> OpenFinding;

        const double CardWidth = 340;
        const int Rows = 7;

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        public static string Key(DomainAudit.Finding f) { return f.Id + "|" + f.Title; }

        static string Color(Tone t)
        {
            switch (t)
            {
                case Tone.Good: return DashboardService.Green;
                case Tone.Warn: return DashboardService.Amber;
                case Tone.Bad: return DashboardService.Red;
                case Tone.One: return DashboardService.Blue;
                case Tone.Two: return DashboardService.Teal;
                case Tone.Three: return DashboardService.Orange;
                case Tone.Four: return DashboardService.Purple;
                default: return DashboardService.Gray;
            }
        }

        static string GlyphOf(string icon)
        {
            switch (icon)
            {
                case "user": return Glyph.User;
                case "group": return Glyph.Group;
                case "shield": return Glyph.Shield;
                case "computer": return Glyph.Computer;
                case "link": return Glyph.Link;
                case "globe": return Glyph.Globe;
                case "key": return Glyph.Key;
                case "lock": return Glyph.Lock;
                case "mail": return Glyph.Mail;
                case "list": return Glyph.List;
                case "folder": return Glyph.Folder;
                case "server": return Glyph.Server;
                case "clock": return Glyph.Clock;
                case "cloud": return Glyph.Cloud;
                case "warning": return Glyph.Warning;
                default: return Glyph.Dashboard;
            }
        }

        public static Severity SevOf(string s) { return s == "Critical" || s == "High" ? Severity.Critical : s == "Medium" ? Severity.Warning : Severity.Info; }

        Action Click(DashPick p) { return p == null ? (Action)null : delegate { OpenList(p); }; }

        /// <summary>The space between cards is on their right and bottom, so the panel reaches past the edge by that much.</summary>
        static FillPanel Panel(bool fillLast) { return new FillPanel { FillLast = fillLast, Margin = new Thickness(0, 0, -12, 0) }; }

        // ------------------------------------------------------------ the parts

        /// <summary>The dark strip: how many findings are urgent and which one to start with, then the readings.</summary>
        public Border Hero(List<DomainAudit.Finding> f, List<DashNumber> readings, string well)
        {
            int bad = f.Count(x => SevOf(x.Severity) == Severity.Critical), warn = f.Count(x => SevOf(x.Severity) == Severity.Warning);
            string title = bad > 0 ? N(bad) + (bad == 1 ? " urgent problem" : " urgent problems") : warn > 0 ? N(warn) + (warn == 1 ? " thing to look at" : " things to look at") : well;
            Border b = DashboardView.Hero(title, f.Count == 0 ? "No findings from the checks that could run" : "Start with: " + f[0].Title, bad > 0 ? DashboardService.Red : warn > 0 ? DashboardService.Amber : DashboardService.Green,
                f.Count == 0 ? (Action)null : delegate { OpenFinding(Key(f[0])); }, readings.Select(r =>
                {
                    Button x = DashboardView.Reading(r.Value, r.Label, r.Sub, Color(r.Tone), Click(r.Pick));
                    AutomationProperties.SetName(x, r.Label + ": " + r.Value);
                    return x;
                }).ToList());
            b.Margin = new Thickness(0, 0, 0, 12);
            return b;
        }

        public FrameworkElement Tiles(List<DashNumber> tiles)
        {
            FillPanel p = Panel(true);
            foreach (DashNumber t in tiles)
            {
                Button b = DashboardView.Tile(GlyphOf(t.Icon), t.Value, t.Label, t.Sub, t.Tone == Tone.Bad ? Severity.Critical : t.Tone == Tone.Warn ? (Severity?)Severity.Warning : null, Click(t.Pick));
                b.Margin = new Thickness(0, 0, 12, 12);
                AutomationProperties.SetName(b, t.Label + ": " + t.Value);
                p.Add(b);
            }
            return p;
        }

        Border Chart(DashChart c)
        {
            List<DashItem> items = c.Slices.Select((s, i) => new DashItem(s.Label, s.Count, Color(s.Tone), i.ToString(CultureInfo.InvariantCulture)) { Text = s.Text }).ToList();
            Action<DashItem> click = delegate (DashItem i) { OpenList(c.Slices[int.Parse(i.ListKey, CultureInfo.InvariantCulture)].Pick); };
            string glyph = GlyphOf(c.Icon);
            return DashboardView.Card(c.Title, glyph, c.Bars ? Charts.Bars(items, click, "Hue" + Theme.HueOf(glyph) + "Solid") : Charts.DonutWithLegend(items, c.Unit, click), CardWidth);
        }

        static Grid Line(UIElement icon, UIElement text, UIElement right)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = icon == null ? new GridLength(0) : new GridLength(26) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            TextBlock chev = U.Icon(Glyph.ChevronRight, 10, "TextDim");
            chev.HorizontalAlignment = HorizontalAlignment.Right;
            chev.VerticalAlignment = VerticalAlignment.Center;
            if (icon != null) row.Children.Add(icon);
            Grid.SetColumn(text, 1); row.Children.Add(text);
            if (right != null) { Grid.SetColumn(right, 2); row.Children.Add(right); }
            Grid.SetColumn(chev, 3); row.Children.Add(chev);
            return row;
        }

        /// <summary>One line for each finding: how bad it is, what it is, and how many are affected. A click shows the finding with its fix.</summary>
        public StackPanel Findings(List<DomainAudit.Finding> f, int max, int tips)
        {
            StackPanel sp = new StackPanel();
            if (f.Count == 0) sp.Children.Add(U.Banner("Nothing needs attention right now.", Glyph.Check, "OkBg", "OkFg"));
            foreach (DomainAudit.Finding x in f.Take(max))
            {
                DomainAudit.Finding one = x;
                Severity s = SevOf(x.Severity);
                TextBlock ic = U.Icon(Theme.SevGlyph(s), 13, Theme.SevFg(s));
                ic.VerticalAlignment = VerticalAlignment.Center;
                TextBlock t = U.Trim(U.Text(x.Title, 13, FontWeights.Normal, "Text"));
                t.VerticalAlignment = VerticalAlignment.Center;
                Border chip = U.Chip(x.Severity, null, Theme.SevBg(s), Theme.SevFg(s));
                chip.Margin = new Thickness(8, 0, 0, 0);
                Border row = Charts.Clickable(Line(ic, t, chip), delegate { OpenFinding(Key(one)); }, true);
                row.ToolTip = x.Title + (x.Affected.Count > 0 ? "\n" + N(x.Affected.Count) + " affected" : "") + "\nClick to see what to do";
                row.Margin = new Thickness(-8, 0, -8, 0);
                sp.Children.Add(row);
            }
            if (f.Count > max) sp.Children.Add(More("Show all " + N(f.Count), "*"));
            if (tips > 0) sp.Children.Add(More(N(tips) + (tips == 1 ? " more tip" : " more tips") + " from Microsoft Secure Score", "+"));
            return sp;
        }

        Border More(string text, string key)
        {
            Border b = Charts.Clickable(Line(null, U.Text(text, 13, FontWeights.SemiBold, "Accent"), null), delegate { OpenFinding(key); }, true);
            b.Margin = new Thickness(-8, 0, -8, 0);
            return b;
        }

        static FrameworkElement Settings(List<KeyValuePair<string, string>> l)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            for (int i = 0; i < l.Count; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock k = U.Wrap(U.Dim(l[i].Key, 12.5)), v = U.Wrap(U.Text(l[i].Value, 12.5, FontWeights.SemiBold, "Text"));
                k.Margin = new Thickness(0, 5, 12, 5); v.Margin = new Thickness(0, 5, 0, 5);
                Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                g.Children.Add(k); g.Children.Add(v);
            }
            return g;
        }

        FrameworkElement Lists(List<DashNumber> l)
        {
            FillPanel p = new FillPanel { Margin = new Thickness(-8, 0, -8, 0) };
            foreach (DashNumber x in l)
            {
                bool warn = x.Tone == Tone.Warn;
                StackPanel right = U.Row();
                if (warn) right.Children.Add(U.M(U.Icon(Glyph.Warning, 11, "WarnFg"), 8, 0, 5, 0));   // not by colour alone
                right.Children.Add(U.M(U.Text(x.Value, 13, FontWeights.SemiBold, warn ? "WarnFg" : x.Tone == Tone.Off ? "TextDim" : "Text"), warn ? 0 : 8, 0, 0, 0));
                Border b = Charts.Clickable(Line(null, U.Trim(U.Text(x.Label, 12.5, FontWeights.Normal, x.Tone == Tone.Off ? "TextDim" : "Text")), right), Click(x.Pick), true);
                b.ToolTip = CloudReports.Find(x.Pick.Report).Description;
                b.Width = 230;
                p.Add(b);
            }
            return p;
        }

        // ------------------------------------------------------------ the page

        /// <param name="tips">how many tips Secure Score has beyond the findings</param>
        /// <param name="over">wide cards such as trends, shown above the charts</param>
        public void Build(StackPanel sp, Dashboard b, List<DomainAudit.Finding> f, int tips, params Border[] over)
        {
            sp.Children.Add(Hero(f, b.Readings, "Everything looks well"));
            if (b.Tiles.Count > 0) sp.Children.Add(Tiles(b.Tiles));
            FillPanel wide = Panel(true);
            foreach (Border x in over.Where(x => x != null)) { x.Width = 460; x.Margin = new Thickness(0, 0, 12, 12); x.VerticalAlignment = VerticalAlignment.Stretch; wide.Add(x); }
            if (wide.Children.Count > 0) sp.Children.Add(wide);
            FillPanel cards = Panel(false);
            foreach (DashChart c in b.Charts.Where(c => !c.Bars)) cards.Add(Chart(c));
            if (f.Count > 0 || tips > 0) cards.Add(DashboardView.Card("Needs attention", Glyph.Warning, Findings(f, Rows, tips), CardWidth));
            foreach (DashChart c in b.Charts.Where(c => c.Bars)) cards.Add(Chart(c));
            if (b.Settings.Count > 0) cards.Add(DashboardView.Card("Settings", Glyph.Info, Settings(b.Settings), CardWidth));
            sp.Children.Add(cards);
            if (b.Lists.Count > 0) sp.Children.Add(SectionPage.Block("More lists", Glyph.Report, Lists(b.Lists)));
        }
    }
}
