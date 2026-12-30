using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>Columns of equal width for cards of different heights. The first row keeps the order; the other cards, tallest first, each go under the shortest column.</summary>
    public class MasonryPanel : Panel
    {
        /// <summary>The smallest width of a column; it decides how many fit.</summary>
        public double ColumnWidth = 230;
        public double Gap = 14;

        Size Place(double available, Action<UIElement, Rect> put)
        {
            if (double.IsInfinity(available)) available = ColumnWidth * Math.Max(1, Children.Count);
            int n = Math.Max(1, Math.Min(Math.Max(1, Children.Count), (int)((available + Gap) / (ColumnWidth + Gap))));
            double width = Math.Max(0, (available - Gap * (n - 1)) / n), highest = 0;
            double[] y = new double[n];
            if (put == null) foreach (UIElement e in Children) e.Measure(new Size(width, double.PositiveInfinity));
            List<UIElement> items = Children.Cast<UIElement>().ToList();
            foreach (UIElement e in items.Take(n).Concat(items.Skip(n).OrderByDescending(x => x.DesiredSize.Height)))
            {
                int c = 0;
                for (int i = 1; i < n; i++) if (y[i] < y[c] - 0.5) c = i;
                if (put != null) put(e, new Rect(c * (width + Gap), y[c], width, e.DesiredSize.Height));
                y[c] += e.DesiredSize.Height + Gap;
                highest = Math.Max(highest, y[c] - Gap);
            }
            return new Size(available, highest);
        }

        protected override Size MeasureOverride(Size available) { return Place(available.Width, null); }
        protected override Size ArrangeOverride(Size final) { Place(final.Width, delegate (UIElement e, Rect r) { e.Arrange(r); }); return final; }
    }
}
