using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>
    /// Wraps like a WrapPanel, then widens the items so every row fills the available width. A last row with fewer items
    /// is widened no more than the row above it, so equal items stay lined up in columns, unless FillLast is set.
    /// </summary>
    public class FillPanel : Panel
    {
        /// <summary>Also stretch a last row with fewer items, and never leave one item alone below a row of three or more. For cards that need no lining up.</summary>
        public bool FillLast;

        readonly Dictionary<UIElement, double> basis = new Dictionary<UIElement, double>();

        /// <summary>Adds an item; its Width is the smallest width it gets and decides how many fit in a row.</summary>
        public void Add(FrameworkElement item)
        {
            basis[item] = item.Width + item.Margin.Left + item.Margin.Right;
            item.Width = double.NaN;   // from here on the panel decides
            Children.Add(item);
        }

        /// <summary>Calls place(item, x, width, row) for every item.</summary>
        void Layout(double available, Action<UIElement, double, double, int> place)
        {
            double scale = double.PositiveInfinity;
            int start = 0, row = 0;
            while (start < Children.Count)
            {
                int end = start;
                double sum = 0;
                while (end < Children.Count && (end == start || sum + basis[Children[end]] <= available)) sum += basis[Children[end++]];
                if (FillLast && end == Children.Count - 1 && end - start >= 3) sum -= basis[Children[--end]];
                double fill = sum > 0 && !double.IsInfinity(available) ? available / sum : 1;
                scale = end == Children.Count && !FillLast ? Math.Min(fill, scale) : fill;
                double x = 0;
                for (int i = start; i < end; i++)
                {
                    double width = basis[Children[i]] * scale;
                    place(Children[i], x, width, row);
                    x += width;
                }
                start = end;
                row++;
            }
        }

        List<double> RowHeights(double available)
        {
            List<double> heights = new List<double>();
            Layout(available, delegate (UIElement e, double x, double width, int row)
            {
                if (heights.Count == row) heights.Add(0);
                heights[row] = Math.Max(heights[row], e.DesiredSize.Height);
            });
            return heights;
        }

        protected override Size MeasureOverride(Size available)
        {
            double used = 0, height = 0;
            Layout(available.Width, delegate (UIElement e, double x, double width, int row)
            {
                e.Measure(new Size(width, double.PositiveInfinity));
                used = Math.Max(used, x + width);
            });
            foreach (double h in RowHeights(available.Width)) height += h;
            return new Size(Math.Min(used, available.Width), height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            List<double> heights = RowHeights(final.Width);
            double y = 0;
            int current = 0;
            Layout(final.Width, delegate (UIElement e, double x, double width, int row)
            {
                while (current < row) y += heights[current++];
                e.Arrange(new Rect(x, y, width, heights[row]));
            });
            return final;
        }
    }
}
