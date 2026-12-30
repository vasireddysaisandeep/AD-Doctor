using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ADDoctor
{
    /// <summary>Lines over days, with a legend, a light grid and the values of the day under the mouse. All lines share one scale.</summary>
    public class TrendChart
    {
        public class Series { public string Name, Color; public List<double> Values = new List<double>(); }

        /// <summary>Colours in fixed order, told apart by colour-blind readers too; the dark theme has its own steps.</summary>
        public static string Color(int i)
        {
            string[] c = Theme.Dark ? new string[] { "#7C8AFF", "#D9692F", "#17A396" } : new string[] { "#5B6CF0", "#F07B3F", "#17A396" };
            return c[i % c.Length];
        }

        readonly List<DateTime> days;
        readonly List<Series> series;
        readonly Canvas plot = new Canvas(), hover = new Canvas();
        double top = 1;
        const double Left = 52, Bottom = 24, Up = 8, Right = 14;

        TrendChart(List<DateTime> d, List<Series> s) { days = d; series = s; }

        public static FrameworkElement Make(List<DateTime> days, List<Series> series, double height)
        {
            if (days.Count < 2) return U.Dim("Not enough days to draw.", 12.5);
            return new TrendChart(days, series).Build(height);
        }

        FrameworkElement Build(double height)
        {
            double max = 0;
            foreach (Series s in series) foreach (double v in s.Values) max = Math.Max(max, v);
            top = Nice(max);
            StackPanel sp = new StackPanel();
            if (series.Count > 1)
            {
                List<DashItem> key = new List<DashItem>();
                foreach (Series s in series) key.Add(new DashItem(s.Name, 0, s.Color, null));
                sp.Children.Add(U.M(Charts.Key(key.ToArray()), 0, 0, 0, 8));
            }
            Grid g = new Grid();
            g.Height = height;
            g.Background = Brushes.Transparent;   // so the mouse is seen between the lines
            g.ClipToBounds = true;
            hover.IsHitTestVisible = false;
            g.Children.Add(plot);
            g.Children.Add(hover);
            g.SizeChanged += delegate { hover.Children.Clear(); Draw(g.ActualWidth, g.ActualHeight); };
            g.MouseMove += delegate (object s, MouseEventArgs e) { Hover(e.GetPosition(g).X, g.ActualWidth, g.ActualHeight); };
            g.MouseLeave += delegate { hover.Children.Clear(); };
            sp.Children.Add(g);
            return sp;
        }

        /// <summary>The next round number that four grid lines divide evenly.</summary>
        static double Nice(double max)
        {
            if (max <= 4) return 4;
            double step = Math.Pow(10, Math.Floor(Math.Log10(max / 4)));
            foreach (double f in new double[] { 1, 2, 2.5, 5, 10 }) if (step * f * 4 >= max && (step * f) % 1 == 0) return step * f * 4;
            return step * 40;
        }

        double X(int i, double w) { return Left + (w - Left - Right) * i / (days.Count - 1); }
        double Y(double v, double h) { return Up + (h - Up - Bottom) * (1 - v / top); }

        static Line Rule(double x1, double y1, double x2, double y2, string brush)
        {
            Line l = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = 1, SnapsToDevicePixels = true };
            l.SetResourceReference(Shape.StrokeProperty, brush);
            return l;
        }

        static void Put(Canvas c, FrameworkElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }

        void Draw(double w, double h)
        {
            plot.Children.Clear();
            if (w < Left + Right + 40 || h < 60) return;
            for (int i = 0; i <= 4; i++)
            {
                double v = top * i / 4, y = Y(v, h);
                plot.Children.Add(Rule(Left, y, w - Right, y, "Border"));
                TextBlock t = U.Dim(v.ToString("N0", CultureInfo.CurrentCulture), 11);
                t.Width = Left - 10; t.TextAlignment = TextAlignment.Right;
                Put(plot, t, 0, y - 8);
            }
            int step = Math.Max(1, (int)Math.Ceiling(days.Count * 70 / (w - Left - Right)));
            for (int i = 0; i < days.Count; i += step)
            {
                TextBlock t = U.Dim(days[i].ToString("d MMM", CultureInfo.CurrentCulture), 11);
                t.Width = 60; t.TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Center;
                double x = i == 0 ? Left : X(i, w) - 30;
                if (x + 60 <= w) Put(plot, t, x, h - Bottom + 6);
            }
            foreach (Series s in series)
            {
                Polyline p = new Polyline { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, Stroke = Theme.Solid(s.Color) };
                for (int i = 0; i < days.Count && i < s.Values.Count; i++) p.Points.Add(new Point(X(i, w), Y(s.Values[i], h)));
                plot.Children.Add(p);
            }
        }

        void Hover(double x, double w, double h)
        {
            hover.Children.Clear();
            if (w < Left + Right + 40) return;
            int i = Math.Max(0, Math.Min(days.Count - 1, (int)Math.Round((x - Left) / (w - Left - Right) * (days.Count - 1))));
            double at = X(i, w);
            hover.Children.Add(Rule(at, Up, at, h - Bottom, "TextDim"));
            StackPanel sp = new StackPanel();
            sp.Children.Add(U.Text(days[i].ToString("ddd d MMM", CultureInfo.CurrentCulture), 12, FontWeights.SemiBold, "Text"));
            foreach (Series s in series)
            {
                if (i >= s.Values.Count) continue;
                Ellipse dot = new Ellipse { Width = 10, Height = 10, Fill = Theme.Solid(s.Color), StrokeThickness = 2 };
                dot.SetResourceReference(Shape.StrokeProperty, "Surface");
                Put(hover, dot, at - 5, Y(s.Values[i], h) - 5);
                sp.Children.Add(U.M(U.Row(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(3), Background = Theme.Solid(s.Color), Margin = new Thickness(0, 0, 6, 0) },
                    U.Text(s.Values[i].ToString("N0", CultureInfo.CurrentCulture) + "  ", 12, FontWeights.SemiBold, "Text"), U.Dim(s.Name, 12)), 0, 3, 0, 0));
            }
            Border tip = U.Card(sp, 8);
            tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Put(hover, tip, at + 12 + tip.DesiredSize.Width > w ? at - 12 - tip.DesiredSize.Width : at + 12, Up);
        }
    }
}
