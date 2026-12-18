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
            double c = size / 2, R = size / 2, r = R * 0.64;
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
            TextBlock n = U.Text(total.ToString("N0", CultureInfo.CurrentCulture), size > 140 ? 24 : 18, FontWeights.SemiBold, "Text");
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
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
                Border dot = new Border();
                dot.Width = 10; dot.Height = 10; dot.CornerRadius = new CornerRadius(3);
                dot.Background = Theme.Solid(i.Color);
                dot.HorizontalAlignment = HorizontalAlignment.Left;
                TextBlock label = U.Trim(U.Text(i.Label, 12.5, FontWeights.Normal, "Text"));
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
            FrameworkElement d = Donut(items, 132, centerLabel, click);
            d.Margin = new Thickness(0, 0, 18, 0);
            d.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement l = Legend(items, click);
            l.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(l, 1);
            g.Children.Add(d);
            g.Children.Add(l);
            return g;
        }

        /// <summary>Horizontal bars, longest first as given.</summary>
        public static FrameworkElement Bars(List<DashItem> items, Action<DashItem> click)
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
                TextBlock count = U.Text(i.Count.ToString("N0", CultureInfo.CurrentCulture), 12.5, FontWeights.SemiBold, "Text");
                DockPanel.SetDock(count, Dock.Right);
                top.Children.Add(count);
                top.Children.Add(U.Trim(U.Text(i.Label, 12.5, FontWeights.Normal, "Text")));
                Grid track = new Grid();
                track.Height = 8;
                track.Margin = new Thickness(0, 5, 0, 0);
                Border bg = new Border();
                bg.CornerRadius = new CornerRadius(4);
                bg.SetResourceReference(Border.BackgroundProperty, "Surface2");
                Border fill = new Border();
                fill.CornerRadius = new CornerRadius(4);
                fill.Background = Theme.Solid(i.Color);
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
