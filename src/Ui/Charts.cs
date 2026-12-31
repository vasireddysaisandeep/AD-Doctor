using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shape = System.Windows.Shapes.Path;

namespace ADDoctor
{
    /// <summary>Lightweight vector charts (no third-party libraries): donut, legend and bar list. All clickable.</summary>
    public static class Charts
    {
        static string Pct(int v, int total)
        {
            if (total <= 0) return "0%";
            double p = 100.0 * v / total;
            return (p < 1 && v > 0 ? "<1" : Math.Round(p).ToString(CultureInfo.InvariantCulture)) + "%";
        }

        static Geometry Segment(double c, double R, double r, double startDeg, double sweepDeg)
        {
            if (sweepDeg >= 359.99)
            {
                GeometryGroup gg = new GeometryGroup();
                gg.FillRule = FillRule.EvenOdd;
                gg.Children.Add(new EllipseGeometry(new Point(c, c), R, R));
                gg.Children.Add(new EllipseGeometry(new Point(c, c), r, r));
                return gg;
            }
            double a0 = startDeg * Math.PI / 180.0, a1 = (startDeg + sweepDeg) * Math.PI / 180.0;
            Point p0 = new Point(c + R * Math.Cos(a0), c + R * Math.Sin(a0));
            Point p1 = new Point(c + R * Math.Cos(a1), c + R * Math.Sin(a1));
            Point p2 = new Point(c + r * Math.Cos(a1), c + r * Math.Sin(a1));
            Point p3 = new Point(c + r * Math.Cos(a0), c + r * Math.Sin(a0));
            bool large = sweepDeg > 180;
            PathFigure f = new PathFigure();
            f.StartPoint = p0;
            f.IsClosed = true;
            f.IsFilled = true;
            f.Segments.Add(new ArcSegment(p1, new Size(R, R), 0, large, SweepDirection.Clockwise, true));
            f.Segments.Add(new LineSegment(p2, true));
            f.Segments.Add(new ArcSegment(p3, new Size(r, r), 0, large, SweepDirection.Counterclockwise, true));
            PathGeometry pg = new PathGeometry();
            pg.Figures.Add(f);
            pg.Freeze();
            return pg;
        }

        public static FrameworkElement Donut(List<DashItem> items, double size, string centerLabel, Action<DashItem> click)
        {
            Grid g = new Grid();
            g.Width = size; g.Height = size;
            Canvas cv = new Canvas();
            cv.Width = size; cv.Height = size;
            g.Children.Add(cv);

            int total = 0;
            int nonZero = 0;
            foreach (DashItem i in items) { total += i.Count; if (i.Count > 0) nonZero++; }
            double c = size / 2, R = size / 2, r = R * 0.70;
            double gap = nonZero > 1 ? 1.6 : 0;

            if (total == 0)
            {
                Shape empty = new Shape();
                empty.Data = Segment(c, R, r, 0, 360);
                empty.SetResourceReference(Shape.FillProperty, "Surface2");
                cv.Children.Add(empty);
            }
            else
            {
                double angle = -90;
                foreach (DashItem i in items)
                {
                    if (i.Count <= 0) continue;
                    double sweep = 360.0 * i.Count / total;
                    double drawSweep = Math.Max(0.6, sweep - gap);
                    Shape p = new Shape();
                    p.Data = Segment(c, R, r, angle + gap / 2, drawSweep >= 359.99 && nonZero == 1 ? 360 : drawSweep);
                    p.Fill = Theme.Solid(i.Color);
                    p.Cursor = Cursors.Hand;
                    p.ToolTip = i.Label + ": " + i.Count.ToString("N0", CultureInfo.CurrentCulture) + " (" + Pct(i.Count, total) + ")";
                    DashItem local = i;
                    p.MouseEnter += delegate { p.Opacity = 0.78; };
                    p.MouseLeave += delegate { p.Opacity = 1; };
                    if (click != null) p.MouseLeftButtonUp += delegate { click(local); };
                    cv.Children.Add(p);
                    angle += sweep;
                }
            }

            StackPanel center = new StackPanel();
            center.HorizontalAlignment = HorizontalAlignment.Center;
            center.VerticalAlignment = VerticalAlignment.Center;
            center.IsHitTestVisible = false;
            TextBlock n = U.Text(total.ToString("N0", CultureInfo.CurrentCulture), size > 140 ? 28 : 24, FontWeights.SemiBold, "Text");
            n.HorizontalAlignment = HorizontalAlignment.Center;
            TextBlock l = U.Dim(centerLabel, 11.5);
            l.HorizontalAlignment = HorizontalAlignment.Center;
            center.Children.Add(n);
            center.Children.Add(l);
            g.Children.Add(center);
            return g;
        }

        public static FrameworkElement Legend(List<DashItem> items, Action<DashItem> click)
        {
            int total = 0;
            foreach (DashItem i in items) total += i.Count;
            StackPanel sp = new StackPanel();
            foreach (DashItem i in items)
            {
                DashItem local = i;
                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(37) });
                Border dot = new Border();
                dot.Width = 10; dot.Height = 10; dot.CornerRadius = new CornerRadius(3);
                dot.Background = Theme.Solid(i.Color);
                dot.HorizontalAlignment = HorizontalAlignment.Left;
                TextBlock label = U.Trim(U.Text(i.Label, 12.5, FontWeights.Normal, "Text"));
                label.Margin = new Thickness(0, 0, 8, 0);
                label.ToolTip = i.Label;
                TextBlock count = U.Text(i.Count.ToString("N0", CultureInfo.CurrentCulture), 12.5, FontWeights.SemiBold, "Text");
                TextBlock pct = U.Dim(Pct(i.Count, total), 11.5);
                pct.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(label, 1); Grid.SetColumn(count, 2); Grid.SetColumn(pct, 3);
                row.Children.Add(dot); row.Children.Add(label); row.Children.Add(count); row.Children.Add(pct);
                sp.Children.Add(Clickable(row, delegate { if (click != null) click(local); }, i.Count > 0));
            }
            return sp;
        }

        /// <summary>Donut on the left, legend on the right.</summary>
        public static FrameworkElement DonutWithLegend(List<DashItem> items, string centerLabel, Action<DashItem> click)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            FrameworkElement d = Donut(items, 120, centerLabel, click);
            d.Margin = new Thickness(0, 0, 14, 0);
            d.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement l = Legend(items, click);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l, 1);
            g.Children.Add(d);
            g.Children.Add(l);
            return g;
        }

        /// <summary>Horizontal bars, longest first as given.</summary>
        public static FrameworkElement Bars(List<DashItem> items, Action<DashItem> click) { return Bars(items, click, null); }

        /// <param name="brushKey">one colour for every bar, when the bars only compare sizes; null = each item's own colour</param>
        public static FrameworkElement Bars(List<DashItem> items, Action<DashItem> click, string brushKey)
        {
            int max = 1;
            foreach (DashItem i in items) max = Math.Max(max, i.Count);
            StackPanel sp = new StackPanel();
            if (items.Count == 0) sp.Children.Add(U.Dim("Nothing to show.", 12.5));
            foreach (DashItem i in items)
            {
                DashItem local = i;
                StackPanel row = new StackPanel();
                DockPanel top = new DockPanel();
                TextBlock count = U.Text(i.Text ?? i.Count.ToString("N0", CultureInfo.CurrentCulture), 12.5, FontWeights.SemiBold, "Text");
                DockPanel.SetDock(count, Dock.Right);
                top.Children.Add(count);
                TextBlock name = U.Trim(U.Text(i.Label, 12.5, FontWeights.Normal, "Text"));
                name.Margin = new Thickness(0, 0, 10, 0);
                name.ToolTip = i.Label;
                top.Children.Add(name);
                Grid track = new Grid();
                track.Height = 8;
                track.Margin = new Thickness(0, 5, 0, 0);
                Border bg = new Border();
                bg.CornerRadius = new CornerRadius(4);
                bg.SetResourceReference(Border.BackgroundProperty, "Surface2");
                Border fill = new Border();
                fill.CornerRadius = new CornerRadius(4);
                if (brushKey == null) fill.Background = Theme.Solid(i.Color);
                else fill.SetResourceReference(Border.BackgroundProperty, brushKey);
                fill.HorizontalAlignment = HorizontalAlignment.Left;
                double frac = (double)i.Count / max;
                track.Children.Add(bg);
                track.Children.Add(fill);
                track.SizeChanged += delegate { fill.Width = Math.Max(i.Count > 0 ? 4 : 0, track.ActualWidth * frac); };
                row.Children.Add(top);
                row.Children.Add(track);
                sp.Children.Add(Clickable(row, delegate { if (click != null) click(local); }, i.Count > 0));
            }
            return sp;
        }

        // ============================================================ gauge, stacked bars, trend

        /// <summary>Open ring gauge (270 degrees, gap at the bottom) with the value and a caption in the middle.</summary>
        public static FrameworkElement Gauge(int value, int max, string color, double size, string caption)
        {
            Grid g = new Grid();
            g.Width = size; g.Height = size;
            Canvas cv = new Canvas();
            cv.Width = size; cv.Height = size;
            g.Children.Add(cv);
            double c = size / 2, R = size / 2, r = R * 0.80;
            const double start = 135, sweep = 270;

            Shape track = new Shape();
            track.Data = Segment(c, R, r, start, sweep);
            track.SetResourceReference(Shape.FillProperty, "Surface2");
            cv.Children.Add(track);

            double frac = max <= 0 ? 0 : Math.Max(0, Math.Min(1, (double)value / max));
            if (frac > 0)
            {
                Shape arc = new Shape();
                arc.Data = Segment(c, R, r, start, Math.Max(1.5, sweep * frac));
                arc.Fill = Theme.Solid(color);
                cv.Children.Add(arc);
            }

            StackPanel center = new StackPanel();
            center.HorizontalAlignment = HorizontalAlignment.Center;
            center.VerticalAlignment = VerticalAlignment.Center;
            TextBlock n = U.Text(value.ToString(CultureInfo.CurrentCulture), size * 0.26, FontWeights.SemiBold, null);
            n.Foreground = Theme.Solid(color);
            n.HorizontalAlignment = HorizontalAlignment.Center;
            center.Children.Add(n);
            TextBlock l = U.Dim(caption, 12);
            l.HorizontalAlignment = HorizontalAlignment.Center;
            center.Children.Add(l);
            g.Children.Add(center);
            return g;
        }

        /// <summary>One row of a stacked bar chart: a label and coloured parts that add up to its total.</summary>
        public class StackRow
        {
            public string Label, Key, Note;
            public List<DashItem> Parts = new List<DashItem>();
            public int Total { get { int t = 0; foreach (DashItem p in Parts) t += p.Count; return t; } }
        }

        /// <summary>Horizontal stacked bars on a shared scale. A row with nothing in it shows its note (e.g. "passed") instead.</summary>
        public static FrameworkElement StackedBars(List<StackRow> rows, Action<StackRow> click)
        {
            int max = 1;
            foreach (StackRow r in rows) max = Math.Max(max, r.Total);
            StackPanel sp = new StackPanel();
            foreach (StackRow r in rows)
            {
                StackRow local = r;
                int total = r.Total;
                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
                TextBlock label = U.Trim(U.Text(r.Label, 12.5, FontWeights.Normal, "Text"));
                row.Children.Add(label);

                Grid track = new Grid();
                track.Height = 10;
                track.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(track, 1);
                Border bg = new Border();
                bg.CornerRadius = new CornerRadius(5);
                bg.SetResourceReference(Border.BackgroundProperty, "Surface2");
                track.Children.Add(bg);
                StackPanel fill = new StackPanel();
                fill.Orientation = Orientation.Horizontal;
                fill.HorizontalAlignment = HorizontalAlignment.Left;
                List<Border> parts = new List<Border>();
                List<DashItem> shown = new List<DashItem>();
                foreach (DashItem p in r.Parts)
                {
                    if (p.Count <= 0) continue;
                    Border b = new Border();
                    b.Background = Theme.Solid(p.Color);
                    b.ToolTip = r.Label + ": " + p.Count.ToString("N0", CultureInfo.CurrentCulture) + " " + p.Label.ToLowerInvariant();
                    parts.Add(b); shown.Add(p);
                    fill.Children.Add(b);
                }
                if (parts.Count > 0)
                {
                    parts[0].CornerRadius = new CornerRadius(5, 0, 0, 5);
                    Border last = parts[parts.Count - 1];
                    last.CornerRadius = parts.Count == 1 ? new CornerRadius(5) : new CornerRadius(0, 5, 5, 0);
                }
                track.Children.Add(fill);
                if (total == 0 && !string.IsNullOrEmpty(r.Note))
                {
                    TextBlock ok = U.Text(r.Note, 11.5, FontWeights.SemiBold, "OkFg");
                    ok.Margin = new Thickness(8, 0, 0, 0);
                    ok.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(ok, 1);
                    row.Children.Add(ok);
                    track.Visibility = Visibility.Collapsed;
                }
                track.SizeChanged += delegate
                {
                    double w = track.ActualWidth * total / max;
                    for (int i = 0; i < parts.Count; i++) parts[i].Width = Math.Max(3, w * shown[i].Count / Math.Max(1, total));
                };
                row.Children.Add(track);

                TextBlock count = U.Text(total.ToString("N0", CultureInfo.CurrentCulture), 12.5, FontWeights.SemiBold, total > 0 ? "Text" : "TextDim");
                count.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(count, 2);
                row.Children.Add(count);
                sp.Children.Add(Clickable(row, delegate { if (click != null) click(local); }, click != null));
            }
            return sp;
        }

        /// <summary>Colour swatches with labels, in one line.</summary>
        public static FrameworkElement Key(params DashItem[] items)
        {
            WrapPanel w = new WrapPanel();
            foreach (DashItem i in items)
            {
                Border dot = new Border();
                dot.Width = 10; dot.Height = 10; dot.CornerRadius = new CornerRadius(3);
                dot.Background = Theme.Solid(i.Color);
                dot.Margin = new Thickness(0, 0, 6, 0);
                StackPanel sp = U.Row(dot, U.Dim(i.Label, 11.5));
                sp.Margin = new Thickness(0, 0, 14, 4);
                w.Children.Add(sp);
            }
            return w;
        }

        /// <summary>One column of the trend chart: stacked parts and a label under it.</summary>
        public class Column
        {
            public string Label, Top, Tip;
            public bool Highlight;
            public Action Click;
            public List<DashItem> Parts = new List<DashItem>();
            public int Total { get { int t = 0; foreach (DashItem p in Parts) t += p.Count; return t; } }
        }

        /// <summary>Vertical stacked columns, oldest on the left. The label over each column (Top) can carry e.g. the score.</summary>
        public static FrameworkElement Columns(List<Column> cols, double height)
        {
            int max = 1;
            foreach (Column c in cols) max = Math.Max(max, c.Total);
            Grid g = new Grid();
            g.Height = height;
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < cols.Count; i++)
            {
                Column c = cols[i];
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                TextBlock top = U.Text(c.Top ?? "", 11.5, FontWeights.SemiBold, c.Highlight ? "Text" : "TextDim");
                top.HorizontalAlignment = HorizontalAlignment.Center;
                top.Margin = new Thickness(0, 0, 0, 4);
                Grid.SetColumn(top, i);
                g.Children.Add(top);

                Grid slot = new Grid();
                slot.Background = Brushes.Transparent;
                slot.ToolTip = c.Tip;
                Grid.SetRow(slot, 1); Grid.SetColumn(slot, i);
                StackPanel stack = new StackPanel();
                stack.VerticalAlignment = VerticalAlignment.Bottom;
                stack.MaxWidth = 22;   // centred; narrower when there are many columns
                stack.Margin = new Thickness(1, 0, 1, 0);
                stack.Opacity = c.Highlight ? 1 : 0.8;
                List<Border> parts = new List<Border>();
                List<DashItem> shown = new List<DashItem>();
                // severest on top, so draw the parts in reverse
                for (int k = c.Parts.Count - 1; k >= 0; k--)
                {
                    if (c.Parts[k].Count <= 0) continue;
                    Border b = new Border();
                    b.Background = Theme.Solid(c.Parts[k].Color);
                    parts.Insert(0, b); shown.Insert(0, c.Parts[k]);
                    stack.Children.Insert(0, b);
                }
                if (parts.Count > 0) parts[0].CornerRadius = new CornerRadius(4, 4, 0, 0);
                if (c.Total == 0)
                {
                    Border zero = new Border();
                    zero.Height = 3;
                    zero.CornerRadius = new CornerRadius(2);
                    zero.Background = Theme.Solid(DashboardService.Green);
                    stack.Children.Add(zero);
                }
                int total = c.Total;
                slot.SizeChanged += delegate
                {
                    double h = Math.Max(0, slot.ActualHeight) * total / max;
                    for (int k = 0; k < parts.Count; k++) parts[k].Height = Math.Max(2, h * shown[k].Count / Math.Max(1, total));
                };
                slot.Children.Add(stack);
                if (c.Click != null && total > 0)
                {
                    slot.Cursor = Cursors.Hand;
                    slot.MouseEnter += delegate { slot.SetResourceReference(Panel.BackgroundProperty, "Hover"); };
                    slot.MouseLeave += delegate { slot.Background = Brushes.Transparent; };
                    slot.MouseLeftButtonUp += delegate { c.Click(); };
                }
                g.Children.Add(slot);

                TextBlock lab = U.Dim(c.Label ?? "", 11);
                lab.HorizontalAlignment = HorizontalAlignment.Center;
                lab.Margin = new Thickness(0, 6, 0, 0);
                if (c.Highlight) lab.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                Grid.SetRow(lab, 2); Grid.SetColumn(lab, i);
                g.Children.Add(lab);
            }
            return g;
        }

        /// <summary>Wraps content in a hover-highlighted, clickable row.</summary>
        public static Border Clickable(UIElement content, Action click, bool enabled)
        {
            Border b = new Border();
            b.Padding = new Thickness(8, 6, 8, 6);
            b.CornerRadius = new CornerRadius(6);
            b.Background = Brushes.Transparent;
            b.Child = content;
            if (!enabled) { b.Opacity = 0.55; return b; }
            b.Cursor = Cursors.Hand;
            b.MouseEnter += delegate { b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += delegate { click(); };
            return b;
        }
    }
}
