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

        public Severity? Mark { get; private set; }   // the row colour, for exports
        public GridRow Sev(Severity s) { Mark = s; RowBrush = Theme.B(Theme.SevBg(s)); return this; }
        public GridRow Dim() { FgBrush = Theme.B("TextDim"); return this; }
        public GridRow Fg(string key) { FgBrush = Theme.B(key); return this; }
        public GridRow Bold() { Weight = FontWeights.SemiBold; return this; }
        public GridRow WithTag(object t) { Tag = t; return this; }

        /// <summary>The first n cells, as shown (used by the exports).</summary>
        public virtual string[] Cells(int n)
        {
            string[] all = { C0, C1, C2, C3, C4, C5, C6, C7, C8, C9 };
            Array.Resize(ref all, Math.Min(n, all.Length));
            return all;
        }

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
        /// on it (health), in front of a soft gear (management), on an indigo tile. Laid out on a 64 x 64 grid.
        /// </summary>
        public static FrameworkElement AppLogo(double size)
        {
            Brush white = Brushes.White;
            LinearGradientBrush tile = new LinearGradientBrush(Color.FromRgb(0x66, 0x73, 0xF2), Color.FromRgb(0x3B, 0x3F, 0xB6), 45);
            LinearGradientBrush shine = new LinearGradientBrush(Color.FromArgb(41, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90);
            LinearGradientBrush heartFill = new LinearGradientBrush(Color.FromRgb(0xFF, 0x6B, 0x70), Color.FromRgb(0xD9, 0x2B, 0x3A), 90);
            Brush gearFill = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
            Brush heartShadow = new SolidColorBrush(Color.FromArgb(71, 0x1E, 0x21, 0x78));

            DrawingGroup d = new DrawingGroup();
            d.Children.Add(new GeometryDrawing(tile, null, new RectangleGeometry(new Rect(0, 0, 64, 64), 14, 14)));
            d.Children.Add(new GeometryDrawing(shine, null, new RectangleGeometry(new Rect(0, 0, 64, 32), 14, 14)));
            // the soft gear behind the heart
            d.Children.Add(new GeometryDrawing(gearFill, null, Geometry.Parse(
                "M29.18,6.15 L34.82,6.15 L35.67,11.31 L39.67,12.38 L42.98,8.33 L47.87,11.16 L46.02,16.05 L48.95,18.98 " +
                "L53.84,17.13 L56.67,22.02 L52.62,25.33 L53.69,29.33 L58.85,30.18 L58.85,35.82 L53.69,36.67 " +
                "L52.62,40.67 L56.67,43.98 L53.84,48.87 L48.95,47.02 L46.02,49.95 L47.87,54.84 L42.98,57.67 " +
                "L39.67,53.62 L35.67,54.69 L34.82,59.85 L29.18,59.85 L28.33,54.69 L24.33,53.62 L21.02,57.67 " +
                "L16.13,54.84 L17.98,49.95 L15.05,47.02 L10.16,48.87 L7.33,43.98 L11.38,40.67 L10.31,36.67 " +
                "L5.15,35.82 L5.15,30.18 L10.31,29.33 L11.38,25.33 L7.33,22.02 L10.16,17.13 L15.05,18.98 L17.98,16.05 " +
                "L16.13,11.16 L21.02,8.33 L24.33,12.38 L28.33,11.31 Z")));
            // the heart, with a soft shadow under it, and AD and a heartbeat on it
            Geometry heart = Geometry.Parse(
                "M32,50.6 C32,50.6 13,39.2 13,28.75 C13,22.1 17.75,17.35 23.45,17.35 C27.25,17.35 30.48,19.82 32,23.05 " +
                "C33.52,19.82 36.75,17.35 40.55,17.35 C46.25,17.35 51,22.1 51,28.75 C51,39.2 32,50.6 32,50.6 Z");
            Geometry heartLow = heart.Clone();
            heartLow.Transform = new TranslateTransform(0, 1.6);
            d.Children.Add(new GeometryDrawing(heartShadow, null, heartLow));
            d.Children.Add(new GeometryDrawing(heartFill, null, heart));
            d.Children.Add(new GeometryDrawing(null, LogoPen(white, 3), Geometry.Parse(
                "M22.66,33 L27.17,22.5 L31.69,33 M24.91,29.22 H29.43 M33.79,22.5 V33 H36.66 A4.69,5.25 0 0 0 36.66,22.5 Z")));
            d.Children.Add(new GeometryDrawing(null, LogoPen(white, 2.2), Geometry.Parse("M21,39.5 H28.56 L30.35,35.93 L32.83,43.08 L34.48,39.5 H43")));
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
            if (size >= 16) t.FontFamily = new FontFamily(Theme.DisplayFont);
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

        /// <summary>Card with a title band on top, in the colour of its subject, and content filling the rest.</summary>
        public static Border TitledCard(string title, string glyph, UIElement content, UIElement headerRight)
        {
            string hue = "Hue" + Theme.HueOf(glyph);
            DockPanel dp = new DockPanel();
            DockPanel head = new DockPanel();
            DataGrid table = TableIn(content);
            if (headerRight == null && table != null)
                headerRight = ExportFile.IconButton(table, title);
            if (headerRight != null)
            {
                Button hb = headerRight as Button;
                if (hb != null) hb.Margin = new Thickness(12, -3, -6, -3);   // no taller than the title
                DockPanel.SetDock(headerRight, Dock.Right);
                head.Children.Add(headerRight);
            }
            if (glyph != null)
            {
                FrameworkElement ic = M(IconEl(glyph, 15, hue), 0, 0, 9, 0);
                DockPanel.SetDock(ic, Dock.Left);
                head.Children.Add(ic);
            }
            head.Children.Add(Trim(Text(title, 14, FontWeights.SemiBold, hue)));
            Border band = new Border();
            band.Padding = new Thickness(16, 10, 16, 10);
            band.CornerRadius = new CornerRadius(9, 9, 0, 0);
            band.BorderThickness = new Thickness(0, 0, 0, 1);
            band.SetResourceReference(Border.BackgroundProperty, hue + "Band");
            band.SetResourceReference(Border.BorderBrushProperty, "Border");
            band.Child = head;
            DockPanel.SetDock(band, Dock.Top);
            dp.Children.Add(band);
            Border body = new Border();
            body.Padding = new Thickness(16, 14, 16, 16);
            body.Child = content;
            dp.Children.Add(body);
            return Card(dp, 0);
        }

        /// <summary>The bar at the top of every page: icon, title and a line under it, buttons on the right.</summary>
        public static Border PageHeader(string title, string subtitle, string glyph, UIElement right, UIElement extra)
        {
            DockPanel dp = new DockPanel();
            if (right != null)
            {
                FrameworkElement r = right as FrameworkElement;
                if (r != null) { r.VerticalAlignment = VerticalAlignment.Center; r.Margin = new Thickness(16, 0, 0, 0); }
                StackPanel row = right as StackPanel;
                if (row != null) foreach (UIElement c in row.Children) { Button b = c as Button; if (b != null) b.Margin = new Thickness(8, 0, 0, 0); }
                DockPanel.SetDock(right, Dock.Right);
                dp.Children.Add(right);
            }
            string hue = "Hue" + Theme.HueOf(glyph);
            Border tile = IconTile(glyph, 42, 20, hue + "Bg", hue);
            tile.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(tile, Dock.Left);
            dp.Children.Add(tile);
            StackPanel texts = new StackPanel();
            texts.VerticalAlignment = VerticalAlignment.Center;
            DockPanel first = new DockPanel();
            TextBlock t = Trim(Text(title, 21, FontWeights.SemiBold, "Text"));
            DockPanel.SetDock(t, Dock.Left);
            first.Children.Add(t);
            if (extra != null) first.Children.Add(extra);
            texts.Children.Add(first);
            if (!string.IsNullOrEmpty(subtitle)) texts.Children.Add(Trim(Dim(subtitle, 12.5)));
            dp.Children.Add(texts);
            Border b2 = new Border();
            b2.Padding = new Thickness(28, 14, 28, 14);
            b2.BorderThickness = new Thickness(0, 0, 0, 1);
            b2.SetResourceReference(Border.BackgroundProperty, "Surface");
            b2.SetResourceReference(Border.BorderBrushProperty, "Border");
            b2.Child = dp;
            return b2;
        }

        /// <summary>An icon centred on a rounded square.</summary>
        public static Border IconTile(string glyph, double size, double iconSize, string bgKey, string fgKey)
        {
            Border b = new Border();
            b.Width = size; b.Height = size;
            b.CornerRadius = new CornerRadius(Math.Round(size / 4));
            b.SetResourceReference(Border.BackgroundProperty, bgKey);
            FrameworkElement ic = IconEl(glyph, iconSize, fgKey);
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            b.Child = ic;
            return b;
        }

        /// <summary>Round picture of an object: a person's initials, or the icon of its kind, in the colour of its kind.</summary>
        public static Border Avatar(AdObjectKind kind, string name, string glyph, double size, bool solid, bool disabled)
        {
            string hue = "Hue" + Theme.HueOf(kind);
            string fg = disabled ? "TextDim" : solid ? null : hue;
            Border b = new Border();
            b.Width = size; b.Height = size;
            b.CornerRadius = new CornerRadius(size / 2);
            b.SetResourceReference(Border.BackgroundProperty, disabled ? "Surface2" : solid ? hue + "Solid" : hue + "Bg");
            string ini = kind == AdObjectKind.User ? Initials(name) : "";
            TextBlock t = ini.Length > 0 ? Text(ini, Math.Round(size * 0.37), FontWeights.SemiBold, fg) : Icon(glyph, Math.Round(size * 0.42), fg);
            if (fg == null) t.Foreground = Brushes.White;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            b.Child = t;
            return b;
        }

        /// <summary>"Megan Bowen" and "megan.bowen" give MB, "svc-backup" SB, "krbtgt" K.</summary>
        internal static string Initials(string name)
        {
            string s = "";
            bool start = true;
            foreach (char c in name ?? "")
            {
                if (char.IsLetterOrDigit(c)) { if (start && s.Length < 2) s += char.ToUpperInvariant(c); start = false; }
                else start = true;
            }
            return s;
        }

        /// <summary>A number tile. Edge and icon carry the subject's colour (hue).</summary>
        /// <param name="alert">the hue of the number and edge when it needs attention: "Warn", "High" or "Health" (red); else null</param>
        public static Button StatTile(string glyph, string value, string label, string sub, string hue, string alert, double width)
        {
            Button b = new Button();
            Style st = S("TileBtn");
            if (st != null) b.Style = st;
            b.Width = width;
            b.Padding = new Thickness(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;

            DockPanel dp = new DockPanel();
            Border edge = new Border();
            edge.Height = 4;
            edge.CornerRadius = new CornerRadius(9, 9, 0, 0);
            edge.SetResourceReference(Border.BackgroundProperty, "Hue" + (alert ?? hue) + "Solid");
            DockPanel.SetDock(edge, Dock.Top);
            dp.Children.Add(edge);

            Grid g = new Grid();
            g.Margin = new Thickness(16, 12, 14, 14);
            Border ic = IconTile(glyph, 38, 18, "Hue" + hue + "Solid", null);
            TextBlock it = ic.Child as TextBlock;
            if (it != null) it.Foreground = Brushes.White;
            System.Windows.Documents.TextElement.SetForeground(ic, Brushes.White);   // for the drawn icons
            ic.HorizontalAlignment = HorizontalAlignment.Right;
            ic.VerticalAlignment = VerticalAlignment.Top;
            StackPanel sp = new StackPanel();
            sp.Children.Add(M(Trim(Text(label, 13, FontWeights.SemiBold, "Hue" + hue)), 0, 0, 46, 0));
            TextBlock v = Trim(Text(value, 30, FontWeights.SemiBold, alert == null ? "Text" : "Hue" + alert));
            v.Margin = new Thickness(0, 1, 40, 0);
            sp.Children.Add(v);
            sp.Children.Add(Trim(Dim(sub, 12)));
            g.Children.Add(sp);
            g.Children.Add(ic);
            dp.Children.Add(g);
            b.Content = dp;
            b.ToolTip = label + ": " + value + (string.IsNullOrEmpty(sub) ? "" : "  (" + sub + ")");
            return b;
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
            g.SetResourceReference(Control.BackgroundProperty, "Surface");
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
            g.ContextMenu = TableMenu(g);
            return g;
        }

        /// <summary>Right-click menu of every table.</summary>
        static ContextMenu TableMenu(DataGrid g)
        {
            MenuItem copy = new MenuItem { Header = "Copy selected rows" };
            copy.Command = ApplicationCommands.Copy;
            copy.CommandTarget = g;
            ContextMenu m = Menu();
            m.Items.Add(copy);
            ExportFile.AddItems(m, g);
            return m;
        }

        /// <summary>Empty pop-up menu in the colours of the theme.</summary>
        public static ContextMenu Menu()
        {
            ContextMenu m = new ContextMenu();
            m.SetResourceReference(Control.BackgroundProperty, "Surface");
            m.SetResourceReference(Control.ForegroundProperty, "Text");
            m.SetResourceReference(Control.BorderBrushProperty, "Border");
            return m;
        }

        /// <summary>The table that is the content of a card, if there is one. A FilteredGrid is left out: it has its own export button.</summary>
        static DataGrid TableIn(UIElement content)
        {
            StackPanel p = content as StackPanel;
            if (p != null) foreach (UIElement e in p.Children) if (e is DataGrid) return (DataGrid)e;
            return content as DataGrid;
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
        public static DockPanel FilteredGrid(DataGrid g, IList<GridRow> rows, string placeholder)
        {
            DockPanel dp = new DockPanel();
            TextBox f = Input(placeholder, "Input");
            f.Margin = new Thickness(0, 0, 0, 10);
            f.MaxWidth = 360;
            f.HorizontalAlignment = HorizontalAlignment.Left;
            f.Width = 360;
            Button export = ExportFile.Button(g, placeholder.StartsWith("Filter ", StringComparison.Ordinal) ? char.ToUpper(placeholder[7], CultureInfo.CurrentCulture) + placeholder.Substring(8).TrimEnd('.') : "AD Doctor list");
            export.Margin = new Thickness(8, 0, 0, 10);
            WrapPanel bar = new WrapPanel();
            bar.Children.Add(f);
            bar.Children.Add(export);
            DockPanel.SetDock(bar, Dock.Top);
            g.ItemsSource = rows;
            f.TextChanged += delegate
            {
                string t = f.Text.Trim();
                if (t.Length == 0) { g.ItemsSource = rows; return; }
                List<GridRow> list = new List<GridRow>();
                foreach (GridRow r in rows) if (r.Matches(t)) list.Add(r);
                g.ItemsSource = new System.Collections.ObjectModel.ObservableCollection<GridRow>(list);
            };
            // rows that are found later join the ones on the screen when they match
            System.Collections.ObjectModel.ObservableCollection<GridRow> growing = rows as System.Collections.ObjectModel.ObservableCollection<GridRow>;
            if (growing != null) growing.CollectionChanged += delegate (object o, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            {
                System.Collections.ObjectModel.ObservableCollection<GridRow> on = g.ItemsSource as System.Collections.ObjectModel.ObservableCollection<GridRow>;
                if (on == null || on == growing || e.NewItems == null) return;
                foreach (GridRow r in e.NewItems) if (r.Matches(f.Text.Trim())) on.Add(r);
            };
            dp.Children.Add(bar);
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
