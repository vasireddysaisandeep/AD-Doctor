using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>Row object for every DataGrid (columns bind to C0..C9).</summary>
    public class GridRow
    {
        public string C0 { get; set; }
        public string C1 { get; set; }
        public string C2 { get; set; }
        public string C3 { get; set; }
        public string C4 { get; set; }
        public string C5 { get; set; }
        public string C6 { get; set; }
        public string C7 { get; set; }
        public string C8 { get; set; }
        public string C9 { get; set; }
        public Brush RowBrush { get; set; }
        public Brush FgBrush { get; set; }
        public FontWeight Weight { get; set; }
        public object Tag { get; set; }

        public GridRow(params string[] c)
        {
            string[] v = new string[10];
            for (int i = 0; i < 10; i++) v[i] = i < c.Length ? (c[i] ?? "") : "";
            C0 = v[0]; C1 = v[1]; C2 = v[2]; C3 = v[3]; C4 = v[4]; C5 = v[5]; C6 = v[6]; C7 = v[7]; C8 = v[8]; C9 = v[9];
            RowBrush = Brushes.Transparent;
            FgBrush = Theme.B("Text");
            Weight = FontWeights.Normal;
        }

        public GridRow Sev(Severity s) { RowBrush = Theme.B(Theme.SevBg(s)); return this; }
        public GridRow Dim() { FgBrush = Theme.B("TextDim"); return this; }
        public GridRow Fg(string key) { FgBrush = Theme.B(key); return this; }
        public GridRow Bold() { Weight = FontWeights.SemiBold; return this; }
        public GridRow WithTag(object t) { Tag = t; return this; }

        public bool Matches(string filter)
        {
            if (string.IsNullOrEmpty(filter)) return true;
            foreach (string s in new string[] { C0, C1, C2, C3, C4, C5, C6, C7, C8, C9 })
                if (s != null && s.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }

    /// <summary>Small factory helpers so the UI code stays readable.</summary>
    public static class U
    {
        public static Style S(string key) { return Application.Current.TryFindResource(key) as Style; }

        public static TextBlock Icon(string glyph, double size, string brushKey)
        {
            TextBlock t = new TextBlock();
            t.Text = Glyph.FontFallback(glyph);
            t.FontFamily = new FontFamily(Theme.IconFont);
            t.FontSize = size;
            t.VerticalAlignment = VerticalAlignment.Center;
            if (brushKey != null) t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return t;
        }

        /// <summary>
        /// Icon as an element: the font glyph, or for icons the font lacks (Glyph.Health) a vector path of the same size.
        /// With no brushKey the path takes the inherited text colour, so it follows hover and selection like a font icon.
        /// </summary>
        public static FrameworkElement IconEl(string glyph, double size, string brushKey)
        {
            string data = Glyph.VectorData(glyph);
            if (data == null) return Icon(glyph, size, brushKey);
            double stroke = Math.Max(1.0, size / 16.0);
            System.Windows.Shapes.Path main = IconPath(data, size, stroke, brushKey);
            string badge = Glyph.VectorBadge(glyph);
            if (badge == null) return main;

            // cut the icon's lines away around the badge: the badge shape plus a band of one stroke either side of its outline
            System.Windows.Shapes.Path b = IconPath(badge, size, stroke, brushKey);
            Geometry bg = b.Data;
            Geometry gap = new CombinedGeometry(GeometryCombineMode.Union, bg,
                bg.GetWidenedPathGeometry(new Pen(Brushes.Black, stroke * 3)));
            main.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, size, size)), gap);
            Grid g = new Grid();
            g.Width = size; g.Height = size;
            g.VerticalAlignment = VerticalAlignment.Center;
            g.HorizontalAlignment = HorizontalAlignment.Center;
            g.Children.Add(main);
            g.Children.Add(b);
            return g;
        }

        /// <summary>
        /// The AD Doctor logo, drawn as vectors to match assets\ADDoctor.svg / .ico: a red heart with "AD" and a heartbeat
        /// on it, and a user, a computer, a server and a gear in the corners, on an indigo tile. Laid out on a 64 x 64 grid.
        /// </summary>
        public static FrameworkElement AppLogo(double size)
        {
            Brush white = Brushes.White;
            LinearGradientBrush tile = new LinearGradientBrush(Color.FromRgb(0x66, 0x73, 0xF2), Color.FromRgb(0x3B, 0x3F, 0xB6), 45);
            LinearGradientBrush shine = new LinearGradientBrush(Color.FromArgb(41, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
            LinearGradientBrush heartFill = new LinearGradientBrush(Color.FromRgb(0xFF, 0x6B, 0x70), Color.FromRgb(0xD9, 0x2B, 0x3A), 90);
            Brush heartShadow = new SolidColorBrush(Color.FromArgb(71, 0x1E, 0x21, 0x78));

            DrawingGroup d = new DrawingGroup();
            d.Children.Add(new GeometryDrawing(tile, null, new RectangleGeometry(new Rect(0, 0, 64, 64), 14, 14)));
            d.Children.Add(new GeometryDrawing(shine, null, new RectangleGeometry(new Rect(0, 0, 64, 32), 14, 14)));

            // user, computer, server and gear in the corners, slightly softer than the heart
            DrawingGroup corners = new DrawingGroup();
            corners.Opacity = 0.92;
            corners.Children.Add(new GeometryDrawing(white, null, new EllipseGeometry(new Point(14, 12.2), 3.1, 3.1)));
            corners.Children.Add(new GeometryDrawing(white, null, Geometry.Parse("M8.6,20.6 C8.6,16.4 19.4,16.4 19.4,20.6 Z")));
            corners.Children.Add(new GeometryDrawing(null, LogoPen(white, 1.8), new RectangleGeometry(new Rect(44.4, 8.9, 11.2, 7.8), 1.6, 1.6)));
            corners.Children.Add(new GeometryDrawing(null, LogoPen(white, 1.8), Geometry.Parse("M50,16.7 V19 M47.4,20 H52.6")));
            corners.Children.Add(new GeometryDrawing(null, LogoPen(white, 1.7), new RectangleGeometry(new Rect(8.4, 43.6, 11.2, 5), 1.4, 1.4)));
            corners.Children.Add(new GeometryDrawing(null, LogoPen(white, 1.7), new RectangleGeometry(new Rect(8.4, 51, 11.2, 5), 1.4, 1.4)));
            corners.Children.Add(new GeometryDrawing(white, null, new EllipseGeometry(new Point(11.2, 46.1), 0.9, 0.9)));
            corners.Children.Add(new GeometryDrawing(white, null, new EllipseGeometry(new Point(11.2, 53.5), 0.9, 0.9)));
            corners.Children.Add(new GeometryDrawing(white, null, Geometry.Parse("F0 " +
                "M49.00,43.68 L51.00,43.68 L51.17,45.45 L52.39,45.95 L53.76,44.82 L55.18,46.24 L54.05,47.61 " +
                "L54.55,48.83 L56.32,49.00 L56.32,51.00 L54.55,51.17 L54.05,52.39 L55.18,53.76 L53.76,55.18 " +
                "L52.39,54.05 L51.17,54.55 L51.00,56.32 L49.00,56.32 L48.83,54.55 L47.61,54.05 L46.24,55.18 " +
                "L44.82,53.76 L45.95,52.39 L45.45,51.17 L43.68,51.00 L43.68,49.00 L45.45,48.83 L45.95,47.61 " +
                "L44.82,46.24 L46.24,44.82 L47.61,45.95 L48.83,45.45 Z M52.10,50 A2.1,2.1 0 1 0 47.90,50 A2.1,2.1 0 1 " +
                "0 52.10,50 Z")));
            d.Children.Add(corners);

            // the heart, with a soft shadow under it, and AD and a heartbeat on it
            Geometry heart = Geometry.Parse(
                "M32,47.88 C32,47.88 16.8,38.76 16.8,30.4 C16.8,25.08 20.6,21.28 25.16,21.28 C28.2,21.28 30.78,23.26 " +
                "32,25.84 C33.22,23.26 35.8,21.28 38.84,21.28 C43.4,21.28 47.2,25.08 47.2,30.4 C47.2,38.76 32,47.88 " +
                "32,47.88 Z");
            Geometry heartLow = heart.Clone();
            heartLow.Transform = new TranslateTransform(0, 1.6);
            d.Children.Add(new GeometryDrawing(heartShadow, null, heartLow));
            d.Children.Add(new GeometryDrawing(heartFill, null, heart));
            d.Children.Add(new GeometryDrawing(null, LogoPen(white, 2.9), Geometry.Parse("M23.2,34 L27.2,24.6 L31.2,34 M24.7,30.6 H29.7 M33.8,24.6 V34 H36.3 A4.4,4.7 0 0 0 36.3,24.6 Z")));
            d.Children.Add(new GeometryDrawing(null, LogoPen(white, 2.1), Geometry.Parse("M24.5,40.2 H29.2 L30.6,37.8 L32.6,42.6 L34,40.2 H39.5")));
            d.Freeze();
            Image img = new Image();
            img.Source = new DrawingImage(d);
            img.Width = size; img.Height = size;
            img.VerticalAlignment = VerticalAlignment.Center;
            return img;
        }

        static Pen LogoPen(Brush b, double width)
        {
            Pen p = new Pen(b, width);
            p.StartLineCap = PenLineCap.Round; p.EndLineCap = PenLineCap.Round; p.LineJoin = PenLineJoin.Round;
            return p;
        }

        static System.Windows.Shapes.Path IconPath(string data, double size, double stroke, string brushKey)
        {
            Geometry g = Geometry.Parse(data).Clone();
            g.Transform = new ScaleTransform(size / 24.0, size / 24.0);
            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
            p.Data = g;
            p.Width = size; p.Height = size;
            p.StrokeThickness = stroke;
            p.StrokeStartLineCap = PenLineCap.Round;
            p.StrokeEndLineCap = PenLineCap.Round;
            p.StrokeLineJoin = PenLineJoin.Round;
            p.VerticalAlignment = VerticalAlignment.Center;
            p.HorizontalAlignment = HorizontalAlignment.Center;
            if (brushKey != null) p.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, brushKey);
            else
            {
                System.Windows.Data.Binding b = new System.Windows.Data.Binding();
                b.Path = new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty);
                b.RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self);
                p.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, b);
            }
            return p;
        }

        public static TextBlock Text(string s, double size, FontWeight weight, string brushKey)
        {
            TextBlock t = new TextBlock();
            t.Text = s ?? "";
            t.FontSize = size;
            t.FontWeight = weight;
            t.VerticalAlignment = VerticalAlignment.Center;
            if (brushKey != null) t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return t;
        }

        public static TextBlock Text(string s) { return Text(s, 13, FontWeights.Normal, null); }
        public static TextBlock Dim(string s, double size) { return Text(s, size, FontWeights.Normal, "TextDim"); }

        public static TextBlock Wrap(TextBlock t) { t.TextWrapping = TextWrapping.Wrap; return t; }
        public static TextBlock Trim(TextBlock t) { t.TextTrimming = TextTrimming.CharacterEllipsis; return t; }

        public static T M<T>(T e, double l, double t, double r, double b) where T : FrameworkElement
        {
            e.Margin = new Thickness(l, t, r, b);
            return e;
        }

        public static Border Card(UIElement child, double padding)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(10);
            b.Padding = new Thickness(padding);
            b.BorderThickness = new Thickness(1);
            b.SetResourceReference(Border.BackgroundProperty, "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, "Border");
            b.Child = child;
            return b;
        }

        /// <summary>Card with a title row on top and content filling the rest.</summary>
        public static Border TitledCard(string title, string glyph, UIElement content, UIElement headerRight)
        {
            DockPanel dp = new DockPanel();
            DockPanel head = new DockPanel();
            head.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(head, Dock.Top);
            if (headerRight != null) { DockPanel.SetDock(headerRight, Dock.Right); head.Children.Add(headerRight); }
            StackPanel left = new StackPanel();
            left.Orientation = Orientation.Horizontal;
            if (glyph != null) left.Children.Add(M(IconEl(glyph, 14, "TextDim"), 0, 0, 8, 0));
            left.Children.Add(Text(title, 14, FontWeights.SemiBold, "Text"));
            head.Children.Add(left);
            dp.Children.Add(head);
            dp.Children.Add(content);
            return Card(dp, 16);
        }

        public static StackPanel Row(params UIElement[] items)
        {
            StackPanel p = new StackPanel();
            p.Orientation = Orientation.Horizontal;
            foreach (UIElement e in items) p.Children.Add(e);
            return p;
        }

        public static Button Btn(string text, string glyph, Action click, string style)
        {
            Button b = new Button();
            Style st = S(style ?? "Btn");
            if (st != null) b.Style = st;
            StackPanel c = new StackPanel();
            c.Orientation = Orientation.Horizontal;
            if (glyph != null)
            {
                TextBlock ic = Icon(glyph, 14, null);
                if (text != null) ic.Margin = new Thickness(0, 0, 8, 0);
                c.Children.Add(ic);
            }
            if (text != null) c.Children.Add(Text(text, 13, FontWeights.Normal, null));
            b.Content = c;
            if (click != null) b.Click += delegate { click(); };
            return b;
        }

        public static Button IconBtn(string glyph, string tip, Action click)
        {
            Button b = Btn(null, glyph, click, "IconBtn");
            b.ToolTip = tip;
            return b;
        }

        public static Border Chip(string text, string glyph, string bgKey, string fgKey)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(11);
            b.Padding = new Thickness(9, 3, 10, 3);
            b.Margin = new Thickness(0, 0, 6, 6);
            b.SetResourceReference(Border.BackgroundProperty, bgKey);
            StackPanel p = new StackPanel();
            p.Orientation = Orientation.Horizontal;
            if (glyph != null) p.Children.Add(M(Icon(glyph, 11, fgKey), 0, 0, 5, 0));
            p.Children.Add(Text(text, 12, FontWeights.SemiBold, fgKey));
            b.Child = p;
            return b;
        }

        public static Border Banner(string text, string glyph, string bgKey, string fgKey)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(8);
            b.Padding = new Thickness(12, 9, 12, 9);
            b.Margin = new Thickness(0, 0, 0, 12);
            b.SetResourceReference(Border.BackgroundProperty, bgKey);
            DockPanel dp = new DockPanel();
            TextBlock ic = Icon(glyph ?? Glyph.Info, 14, fgKey);
            ic.VerticalAlignment = VerticalAlignment.Top;
            ic.Margin = new Thickness(0, 2, 10, 0);
            DockPanel.SetDock(ic, Dock.Left);
            dp.Children.Add(ic);
            dp.Children.Add(Wrap(Text(text, 12.5, FontWeights.Normal, "Text")));
            b.Child = dp;
            return b;
        }

        public static TextBox Input(string placeholder, string style)
        {
            TextBox t = new TextBox();
            Style st = S(style ?? "Input");
            if (st != null) t.Style = st;
            t.Tag = placeholder;
            return t;
        }

        /// <summary>Selectable, borderless read-only text (so values can be copied).</summary>
        public static TextBox Value(string text)
        {
            TextBox t = new TextBox();
            t.Text = text ?? "";
            t.IsReadOnly = true;
            t.BorderThickness = new Thickness(0);
            t.Background = Brushes.Transparent;
            t.TextWrapping = TextWrapping.Wrap;
            t.Padding = new Thickness(0);
            t.SetResourceReference(Control.ForegroundProperty, "Text");
            return t;
        }

        // ------------------------------------------------------------- grids

        /// <summary>Column spec "Header|width" (width in px or * for fill).</summary>
        public static DataGrid Table(params string[] cols)
        {
            DataGrid g = new DataGrid();
            g.AutoGenerateColumns = false;
            g.IsReadOnly = true;
            g.CanUserAddRows = false;
            g.CanUserDeleteRows = false;
            g.CanUserResizeRows = false;
            g.SelectionMode = DataGridSelectionMode.Extended;
            g.SelectionUnit = DataGridSelectionUnit.FullRow;
            g.ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader;
            g.HeadersVisibility = DataGridHeadersVisibility.Column;
            g.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
            g.BorderThickness = new Thickness(0);
            g.Background = Brushes.Transparent;
            VirtualizingPanel.SetIsVirtualizing(g, true);
            Style trim = new Style(typeof(TextBlock));
            trim.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            for (int i = 0; i < cols.Length; i++)
            {
                string[] p = cols[i].Split('|');
                DataGridTextColumn c = new DataGridTextColumn();
                c.Header = p[0];
                c.Binding = new Binding("C" + i);
                c.ElementStyle = trim;
                string w = p.Length > 1 ? p[1] : "*";
                if (w == "*") c.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                else if (w.EndsWith("*")) c.Width = new DataGridLength(double.Parse(w.TrimEnd('*'), CultureInfo.InvariantCulture), DataGridLengthUnitType.Star);
                else c.Width = new DataGridLength(double.Parse(w, CultureInfo.InvariantCulture));
                if (c.Width.IsStar) c.MinWidth = 120;
                g.Columns.Add(c);
            }
            return g;
        }

        public static void OnOpen(DataGrid g, Action<GridRow> open)
        {
            g.MouseDoubleClick += delegate (object s, MouseButtonEventArgs e)
            {
                DependencyObject src = e.OriginalSource as DependencyObject;
                while (src != null && !(src is DataGridRow))
                    src = src is Visual ? VisualTreeHelper.GetParent(src) : LogicalTreeHelper.GetParent(src);
                DataGridRow row = src as DataGridRow;
                GridRow r = row != null ? row.Item as GridRow : null;
                if (r != null) open(r);
            };
            g.PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && g.SelectedItem is GridRow) { e.Handled = true; open((GridRow)g.SelectedItem); }
            };
        }

        /// <summary>Grid with a live filter box above it.</summary>
        public static DockPanel FilteredGrid(DataGrid g, List<GridRow> rows, string placeholder)
        {
            DockPanel dp = new DockPanel();
            TextBox f = Input(placeholder, "Input");
            f.Margin = new Thickness(0, 0, 0, 10);
            f.MaxWidth = 360;
            f.HorizontalAlignment = HorizontalAlignment.Left;
            f.Width = 360;
            DockPanel.SetDock(f, Dock.Top);
            g.ItemsSource = rows;
            f.TextChanged += delegate
            {
                string t = f.Text.Trim();
                List<GridRow> list = new List<GridRow>();
                foreach (GridRow r in rows) if (r.Matches(t)) list.Add(r);
                g.ItemsSource = list;
            };
            dp.Children.Add(f);
            dp.Children.Add(g);
            return dp;
        }

        public static TreeView Tree(List<GroupNode> nodes, Action<string> open)
        {
            TreeView tv = new TreeView();
            tv.Background = Brushes.Transparent;
            tv.BorderThickness = new Thickness(0);
            AddNodes(tv.Items, nodes);
            tv.MouseDoubleClick += delegate (object s, MouseButtonEventArgs e)
            {
                TreeViewItem it = tv.SelectedItem as TreeViewItem;
                if (it != null && it.Tag is string) { e.Handled = true; open((string)it.Tag); }   // handled: don't also collapse/expand the node
            };
            if (nodes.Count == 0) tv.Items.Add(new TreeViewItem { Header = Dim("(none)", 12) });
            return tv;
        }

        static void AddNodes(ItemCollection into, List<GroupNode> nodes)
        {
            foreach (GroupNode n in nodes)
            {
                StackPanel h = Row(M(Icon(Glyph.Group, 13, n.IsCircular ? "CritFg" : "Accent"), 0, 0, 8, 0), Text(n.Name, 13, FontWeights.Normal, n.IsCircular ? "CritFg" : "Text"));
                if (!string.IsNullOrEmpty(n.Scope)) h.Children.Add(M(Dim(n.Scope, 11.5), 8, 0, 0, 0));
                if (n.IsPrimary) h.Children.Add(M(Chip("primary", null, "InfoBg", "InfoFg"), 8, 2, 0, 0));
                if (n.IsCircular) h.Children.Add(M(Chip("circular", Glyph.Warning, "CritBg", "CritFg"), 8, 2, 0, 0));
                TreeViewItem t = new TreeViewItem();
                t.Header = h;
                t.Tag = n.DistinguishedName;
                t.ToolTip = n.DistinguishedName;
                t.IsExpanded = true;
                AddNodes(t.Items, n.Children);
                into.Add(t);
            }
        }

        public static Grid Columns(params UIElement[] items)
        {
            Grid g = new Grid();
            for (int i = 0; i < items.Length; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                if (i < items.Length - 1) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                Grid.SetColumn(items[i], i * 2);
                g.Children.Add(items[i]);
            }
            return g;
        }
    }
}
