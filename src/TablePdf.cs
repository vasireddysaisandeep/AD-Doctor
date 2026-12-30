using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>A list as a PDF report: title band, number tiles, a table with its header on every page, and page numbers.</summary>
    public class TablePdf
    {
        const double Margin = 34, PadX = 5, PadY = 3.6, Bottom = 40;
        const int MaxLines = 12;   // per cell; the CSV and HTML files have the full text

        static readonly Color Ink = C(0x111827), Dim = C(0x566074), Line = C(0xDCE3EE), Head = C(0xE9EEFA), White = C(0xFFFFFF), Accent = C(0x4F5BD5), Navy = C(0x262C6E),
            Soft = C(0xD3D9FF), CritBg = C(0xFDECEC), CritFg = C(0xC8312B), WarnBg = C(0xFFF4D9), WarnFg = C(0x9A5B00), WarnBar = C(0xD98A00);

        static Color C(int rgb) { return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }

        readonly ExportTable t;
        readonly PdfWriter p;
        readonly int[] cols;
        readonly double size;      // of the table text
        double[] widths;
        double y;
        bool cut;

        TablePdf(ExportTable table)
        {
            t = table;
            cols = t.Columns;
            size = cols.Length > 8 ? 7.5 : 8;
            bool a4 = RegionInfo.CurrentRegion.IsMetric;   // US Letter where inches are used
            p = new PdfWriter(a4 ? 841.89 : 792, a4 ? 595.28 : 612);
        }

        public static byte[] Build(ExportTable t)
        {
            TablePdf d = new TablePdf(t);
            d.FirstPage();
            d.Table();
            d.Footers();
            return d.p.Finish(t.Title);
        }

        double Inner { get { return p.Width - 2 * Margin; } }

        // ============================================================ first page

        void FirstPage()
        {
            p.NewPage();
            double textX = Margin + 58, textW = p.Width - Margin - textX;
            PdfWriter.Block title = p.Layout(t.Title, true, 20, textW, 2), sub = p.Layout(t.Subtitle, false, 9.5, textW, 3);
            double text = title.Height + (string.IsNullOrEmpty(t.Subtitle) ? 0 : sub.Height + 2);
            double band = Math.Max(82, text + 34);
            p.Gradient(0, 0, p.Width, band, Navy, Accent);
            Logo(Margin, (band - 44) / 2, 44);
            double top = (band - text) / 2;
            p.Draw(title, textX, top, White);
            if (text > title.Height) p.Draw(sub, textX, top + title.Height + 2, Soft);
            y = band + 13;

            double x = Margin;
            foreach (KeyValuePair<string, string> f in t.Facts())
            {
                string label = f.Key + ":";
                double lw = p.Measure(label, false, 9) + 4, w = lw + p.Measure(f.Value, true, 9);
                if (x > Margin && x + w > p.Width - Margin) { x = Margin; y += 14; }
                p.Text(label, false, 9, x, y, Dim);
                p.Draw(p.Layout(f.Value, true, 9, p.Width - Margin - x - lw, 1), x + lw, y, Ink);
                x += w + 22;
            }
            y += 24;

            List<KeyValuePair<string, int>> tiles = t.Tiles();
            const double gap = 9, th = 44;
            double tw = Math.Min(150, (Inner - gap * (tiles.Count - 1)) / tiles.Count);
            for (int i = 0; i < tiles.Count; i++)
            {
                double tx = Margin + i * (tw + gap);
                Color back = i == 0 ? Accent : C(0xF3F6FB);
                p.Shape(new RectangleGeometry(new System.Windows.Rect(0, 0, tw, th), 6, 6), new Matrix(1, 0, 0, 1, tx, y), back, null, 0);
                p.Text(ExportTable.N(tiles[i].Value), true, 16, tx + 11, y + 4, i == 0 ? White : Ink);
                p.Draw(p.Layout(tiles[i].Key, false, 8.5, tw - 20, 1), tx + 11, y + 26, i == 0 ? Soft : Dim);
            }
            y += th + 13;

            foreach (string n in t.Notes)
            {
                PdfWriter.Block b = p.Layout(n, false, 8.5, Inner - 20, 6);
                p.Rect(Margin, y, Inner, b.Height + 10, WarnBg);
                p.Rect(Margin, y, 3, b.Height + 10, WarnBar);
                p.Draw(b, Margin + 11, y + 5, WarnFg);
                y += b.Height + 16;
            }
        }

        void Logo(double x, double top, double side)
        {
            double k = side / 64;
            Matrix m = new Matrix(k, 0, 0, k, x, top);
            p.Shape(new RectangleGeometry(new System.Windows.Rect(0, 0, 64, 64), 14, 14), m, C(0x6673F2), null, 0);
            p.Shape(Geometry.Parse(LogoGear), m, C(0x828CF4), null, 0);
            p.Shape(Geometry.Parse(LogoHeart), m, C(0xE5404B), null, 0);
            p.Shape(Geometry.Parse(LogoLetters), m, null, White, 3);
            p.Shape(Geometry.Parse(LogoPulse), m, null, White, 2.2);
        }

        // the shapes of U.AppLogo, in plain colours
        const string LogoGear = "M29.18,6.15 L34.82,6.15 L35.67,11.31 L39.67,12.38 L42.98,8.33 L47.87,11.16 L46.02,16.05 L48.95,18.98 L53.84,17.13 L56.67,22.02 L52.62,25.33 L53.69,29.33 L58.85,30.18 L58.85,35.82 L53.69,36.67 " +
            "L52.62,40.67 L56.67,43.98 L53.84,48.87 L48.95,47.02 L46.02,49.95 L47.87,54.84 L42.98,57.67 L39.67,53.62 L35.67,54.69 L34.82,59.85 L29.18,59.85 L28.33,54.69 L24.33,53.62 L21.02,57.67 L16.13,54.84 L17.98,49.95 L15.05,47.02 " +
            "L10.16,48.87 L7.33,43.98 L11.38,40.67 L10.31,36.67 L5.15,35.82 L5.15,30.18 L10.31,29.33 L11.38,25.33 L7.33,22.02 L10.16,17.13 L15.05,18.98 L17.98,16.05 L16.13,11.16 L21.02,8.33 L24.33,12.38 L28.33,11.31 Z";
        const string LogoHeart = "M32,50.6 C32,50.6 13,39.2 13,28.75 C13,22.1 17.75,17.35 23.45,17.35 C27.25,17.35 30.48,19.82 32,23.05 C33.52,19.82 36.75,17.35 40.55,17.35 C46.25,17.35 51,22.1 51,28.75 C51,39.2 32,50.6 32,50.6 Z";
        const string LogoLetters = "M22.66,33 L27.17,22.5 L31.69,33 M24.91,29.22 H29.43 M33.79,22.5 V33 H36.66 A4.69,5.25 0 0 0 36.66,22.5 Z";
        const string LogoPulse = "M21,39.5 H28.56 L30.35,35.93 L32.83,43.08 L34.48,39.5 H43";

        // ============================================================ table

        void Table()
        {
            widths = Widths();
            Header();
            PdfWriter.Block[] cells = new PdfWriter.Block[cols.Length];
            for (int r = 0; r < t.Rows.Count; r++)
            {
                double h = 0;
                for (int i = 0; i < cols.Length; i++)
                {
                    cells[i] = p.Layout(t.Cell(r, cols[i]), i == 0, size, widths[i] - 2 * PadX, MaxLines);
                    cut |= cells[i].Cut;
                    h = Math.Max(h, cells[i].Height);
                }
                h = Math.Max(h, size * PdfWriter.LineFactor) + 2 * PadY;
                if (y + h > p.Height - Bottom) { NextPage(); Header(); }

                Severity? m = t.Mark(r);
                if (m == Severity.Critical || m == Severity.Warning)
                {
                    p.Rect(Margin, y, Inner, h, m == Severity.Critical ? CritBg : WarnBg);
                    p.Rect(Margin, y, 2.2, h, m == Severity.Critical ? CritFg : WarnBar);
                }
                double x = Margin;
                for (int i = 0; i < cols.Length; i++) { p.Draw(cells[i], x + PadX, y + PadY, Ink); x += widths[i]; }
                y += h;
                p.Rect(Margin, y - 0.25, Inner, 0.5, Line);
            }
            if (cut)
            {
                if (y + 20 > p.Height - Bottom) NextPage();
                p.Text("Texts that end in \u2026 were shortened. The HTML and CSV exports have them in full.", false, 8, Margin, y + 7, Dim);
            }
        }

        void NextPage()
        {
            p.NewPage();
            y = 22;
            double w = p.Measure(t.Source, false, 8.5);
            p.Draw(p.Layout(t.Title, true, 9.5, Inner - w - 20, 1), Margin, y, Ink);
            p.Text(t.Source, false, 8.5, p.Width - Margin - w, y + 1, Dim);
            y += 20;
        }

        void Header()
        {
            PdfWriter.Block[] cells = new PdfWriter.Block[cols.Length];
            double h = 0;
            for (int i = 0; i < cols.Length; i++) { cells[i] = p.Layout(t.Headers[cols[i]], true, size, widths[i] - 2 * PadX, 3); h = Math.Max(h, cells[i].Height); }
            h += 2 * PadY + 2;
            p.Rect(Margin, y, Inner, h, Head);
            double x = Margin;
            for (int i = 0; i < cols.Length; i++) { p.Draw(cells[i], x + PadX, y + PadY + 1, Navy); x += widths[i]; }
            y += h;
        }

        /// <summary>Column widths from the content: short columns get what they need, long ones share the rest.</summary>
        double[] Widths()
        {
            int n = cols.Length;
            double[] need = new double[n], w = new double[n];
            int step = Math.Max(1, t.Rows.Count / 400);
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                List<double> sample = new List<double>();
                for (int r = 0; r < t.Rows.Count; r += step) sample.Add(p.Measure(t.Cell(r, cols[i]), i == 0, size));
                sample.Sort();
                double typical = sample.Count == 0 ? 0 : sample[(int)((sample.Count - 1) * 0.97)];   // one very long name should not decide
                need[i] = Math.Max(typical, p.Measure(t.Headers[cols[i]], true, size)) + 2 * PadX + 1;
                sum += need[i];
            }
            if (sum <= Inner)
            {
                for (int i = 0; i < n; i++) w[i] = need[i] + (Inner - sum) / n;
                return w;
            }
            double left = Inner;
            int open = n;
            bool again = true;
            while (again && open > 0)
            {
                again = false;
                double share = left / open;
                for (int i = 0; i < n; i++) if (w[i] == 0 && need[i] <= share) { w[i] = need[i]; left -= need[i]; open--; again = true; }
            }
            double rest = 0;
            for (int i = 0; i < n; i++) if (w[i] == 0) rest += Math.Sqrt(need[i]);
            for (int i = 0; i < n; i++) if (w[i] == 0) w[i] = left * Math.Sqrt(need[i]) / rest;
            return w;
        }

        void Footers()
        {
            string left = "Created with AD Doctor " + Brand.Version + "   \u00B7   " + t.Created.ToString(ExportTable.DateFormat, CultureInfo.InvariantCulture);
            int n = p.PageCount;
            for (int i = 0; i < n; i++)
            {
                p.ReopenPage(i);
                p.Rect(Margin, p.Height - 31, Inner, 0.5, Line);
                p.Text(left, false, 8, Margin, p.Height - 26, Dim);
                string page = "Page " + ExportTable.N(i + 1) + " of " + ExportTable.N(n);
                p.Text(page, false, 8, p.Width - Margin - p.Measure(page, false, 8), p.Height - 26, Dim);
            }
        }
    }
}
