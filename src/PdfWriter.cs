using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>
    /// Writes a PDF file with real text (it can be searched and copied) and the fonts of this PC embedded, so names in any
    /// script look right on every device. Measures are points from the top left corner. Needs no printer and no library.
    /// </summary>
    public class PdfWriter
    {
        class Font
        {
            public GlyphTypeface Face;
            public string Name;
            public bool Outlines;   // not allowed or not possible to embed: its letters are drawn as shapes
            public readonly SortedDictionary<ushort, string> Used = new SortedDictionary<ushort, string>();   // glyph, its text
        }

        class Page { public byte[] Body; public StringBuilder Footer = new StringBuilder(); }

        /// <summary>A text that has been broken into lines for a given width.</summary>
        public class Block
        {
            internal List<string> Lines;
            internal FormattedText Shaped;    // set for scripts that need shaping or another font
            internal bool Bold; internal double Size;
            public double Height;
            public bool Cut;                  // longer than the allowed number of lines
        }

        const string Family = "Segoe UI";
        public const double LineFactor = 1.33;
        const double Ascent = 1.079 - 0.03;

        public readonly double Width, Height;
        readonly List<Page> pages = new List<Page>();
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        readonly Typeface[] typefaces = new Typeface[2];
        readonly Font[] basic = new Font[2];
        readonly List<Color[]> gradients = new List<Color[]>();
        StringBuilder sb;

        public int PageCount { get { return pages.Count; } }

        public PdfWriter(double width, double height)
        {
            Width = width; Height = height;
            for (int i = 0; i < 2; i++)
            {
                typefaces[i] = new Typeface(new FontFamily(Family), FontStyles.Normal, i == 1 ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
                GlyphTypeface g;
                if (typefaces[i].TryGetGlyphTypeface(out g)) basic[i] = FontOf(g);
            }
        }

        // ============================================================ pages

        public void NewPage()
        {
            EndPage();
            pages.Add(new Page());
            sb = new StringBuilder();
        }

        void EndPage()
        {
            if (pages.Count > 0 && pages[pages.Count - 1].Body == null) pages[pages.Count - 1].Body = Zip(Content(sb));
        }

        /// <summary>From now on draws on top of a finished page: used for "Page 1 of 9".</summary>
        public void ReopenPage(int index) { EndPage(); sb = pages[index].Footer; }

        byte[] Content(StringBuilder s) { return Encoding.ASCII.GetBytes("q 1 0 0 -1 0 " + F(Height) + " cm\n" + s + "Q\n"); }

        static string F(double d) { return d.ToString("0.###", CultureInfo.InvariantCulture); }

        static string Rgb(Color c) { return F(c.R / 255.0) + " " + F(c.G / 255.0) + " " + F(c.B / 255.0); }

        // ============================================================ shapes

        public void Rect(double x, double y, double w, double h, Color fill)
        {
            sb.Append(Rgb(fill)).Append(" rg ").Append(F(x)).Append(' ').Append(F(y)).Append(' ').Append(F(w)).Append(' ').Append(F(h)).Append(" re f\n");
        }

        /// <summary>Rectangle that goes from one colour on the left to another on the right.</summary>
        public void Gradient(double x, double y, double w, double h, Color left, Color right)
        {
            gradients.Add(new[] { left, right });
            sb.Append("q ").Append(F(w)).Append(" 0 0 ").Append(F(h)).Append(' ').Append(F(x)).Append(' ').Append(F(y)).Append(" cm 0 0 1 1 re W n /S").Append(gradients.Count).Append(" sh Q\n");
        }

        public void Shape(Geometry g, Matrix at, Color? fill, Color? stroke, double strokeWidth)
        {
            sb.Append("q ").Append(F(at.M11)).Append(' ').Append(F(at.M12)).Append(' ').Append(F(at.M21)).Append(' ').Append(F(at.M22)).Append(' ')
              .Append(F(at.OffsetX)).Append(' ').Append(F(at.OffsetY)).Append(" cm ");
            if (fill.HasValue) sb.Append(Rgb(fill.Value)).Append(" rg ");
            if (stroke.HasValue) sb.Append(Rgb(stroke.Value)).Append(" RG 1 J 1 j ").Append(F(strokeWidth)).Append(" w ");
            PathGeometry p = g.GetFlattenedPathGeometry(0.02, ToleranceType.Absolute);
            foreach (PathFigure f in p.Figures)
            {
                Go(f.StartPoint, 'm');
                foreach (PathSegment s in f.Segments)
                {
                    LineSegment one = s as LineSegment;
                    PolyLineSegment many = s as PolyLineSegment;
                    if (one != null) Go(one.Point, 'l');
                    else if (many != null) foreach (Point q in many.Points) Go(q, 'l');
                }
                if (f.IsClosed) sb.Append("h ");
            }
            sb.Append(stroke.HasValue ? (fill.HasValue ? "B" : "S") : p.FillRule == FillRule.EvenOdd ? "f*" : "f").Append(" Q\n");
        }

        void Go(Point p, char op) { sb.Append(F(p.X)).Append(' ').Append(F(p.Y)).Append(' ').Append(op).Append(' '); }

        // ============================================================ text

        /// <summary>Letters that can be placed one after the other. Everything else is left to Windows: other fonts, Arabic, Devanagari...</summary>
        bool Simple(string s, bool bold)
        {
            Font f = basic[bold ? 1 : 0];
            if (f == null) return false;
            foreach (char c in s)
            {
                bool plain = c < 0x300 || (c >= 0x370 && c < 0x530) || (c >= 0x1E00 && c < 0x2000) || (c >= 0x2010 && c < 0x2028) || (c >= 0x2030 && c < 0x2060) || (c >= 0x20A0 && c < 0x2300);
                if (c != '\n' && (!plain || !f.Face.CharacterToGlyphMap.ContainsKey(c))) return false;
            }
            return true;
        }

        static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder b = null;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool bad = char.IsControl(c) && c != '\n';
                if (!bad) { if (b != null) b.Append(c); continue; }
                if (b == null) b = new StringBuilder(s, 0, i, s.Length);
                if (c == '\t' || (c == '\r' && (i + 1 >= s.Length || s[i + 1] != '\n'))) b.Append(' ');
            }
            return (b == null ? s : b.ToString()).Trim();
        }

        double Advance(char c, bool bold)
        {
            GlyphTypeface g = basic[bold ? 1 : 0].Face;
            return g.AdvanceWidths[g.CharacterToGlyphMap[c]];
        }

        FormattedText Shaped(string s, bool bold, double size)
        {
#pragma warning disable 618   // the newer constructor asks for a screen scale, which a file does not have
            return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typefaces[bold ? 1 : 0], size, Brushes.Black);
#pragma warning restore 618
        }

        public double Measure(string s, bool bold, double size)
        {
            s = Clean(s);
            if (!Simple(s, bold)) return Shaped(s, bold, size).WidthIncludingTrailingWhitespace;
            double w = 0, max = 0;
            foreach (char c in s) if (c == '\n') w = 0; else { w += Advance(c, bold) * size; if (w > max) max = w; }
            return max;
        }

        /// <summary>Breaks a text into lines: at spaces, else after punctuation, else anywhere.</summary>
        public Block Layout(string s, bool bold, double size, double width, int maxLines)
        {
            s = Clean(s);
            Block b = new Block { Bold = bold, Size = size };
            if (!Simple(s, bold))
            {
                FormattedText whole = Shaped(s, bold, size);
                whole.MaxTextWidth = Math.Max(1, width);
                double full = whole.Height;
                whole.MaxLineCount = maxLines;
                whole.Trimming = TextTrimming.CharacterEllipsis;
                b.Shaped = whole;
                b.Height = whole.Height;
                b.Cut = full > whole.Height + 0.1;
                return b;
            }
            b.Lines = new List<string>();
            foreach (string para in s.Split('\n'))
            {
                int start = 0, space = -1, mark = -1;
                double w = 0;
                for (int i = 0; i < para.Length; i++)
                {
                    w += Advance(para[i], bold) * size;
                    if (para[i] == ' ') { space = i; continue; }   // a space may stick out on the right
                    if (w > width + 0.01 && i > start)
                    {
                        int next = space >= start ? space + 1 : mark >= start && mark < i ? mark + 1 : i;
                        b.Lines.Add(para.Substring(start, next - start).TrimEnd());
                        start = next; space = mark = -1; w = 0; i = start - 1;
                        if (b.Lines.Count > maxLines) break;
                        continue;
                    }
                    if (",;/\\.-_@=".IndexOf(para[i]) >= 0) mark = i;
                }
                if (b.Lines.Count > maxLines) break;
                b.Lines.Add(para.Substring(start).TrimEnd());
            }
            if (b.Lines.Count > maxLines)
            {
                b.Cut = true;
                b.Lines.RemoveRange(maxLines, b.Lines.Count - maxLines);
                string last = b.Lines[maxLines - 1];
                while (last.Length > 0 && Measure(last + "\u2026", bold, size) > width) last = last.Substring(0, last.Length - 1);
                b.Lines[maxLines - 1] = last.TrimEnd() + "\u2026";
            }
            b.Height = b.Lines.Count * size * LineFactor;
            return b;
        }

        public void Draw(Block b, double x, double y, Color color)
        {
            if (b.Shaped != null) { DrawShaped(b.Shaped, x, y, color); return; }
            for (int i = 0; i < b.Lines.Count; i++) Line(b.Lines[i], b.Bold, b.Size, x, y + i * b.Size * LineFactor, color);
        }

        /// <summary>One line of text; y is its top edge.</summary>
        public void Text(string s, bool bold, double size, double x, double y, Color color)
        {
            s = Clean(s).Replace('\n', ' ');
            if (Simple(s, bold)) Line(s, bold, size, x, y, color); else DrawShaped(Shaped(s, bold, size), x, y, color);
        }

        void Line(string s, bool bold, double size, double x, double y, Color color)
        {
            if (s.Length == 0) return;
            Font f = basic[bold ? 1 : 0];
            y += Ascent * size;
            if (f.Outlines)
            {
                foreach (char c in s) { Outline(f, f.Face.CharacterToGlyphMap[c], size, x, y, color); x += Advance(c, bold) * size; }
                return;
            }
            Begin(f, size, x, y, color);
            foreach (char c in s)
            {
                ushort g = f.Face.CharacterToGlyphMap[c];
                if (!f.Used.ContainsKey(g)) f.Used[g] = c.ToString();
                sb.Append(g.ToString("X4"));
            }
            sb.Append("> Tj ET\n");
        }

        void Begin(Font f, double size, double x, double y, Color color)
        {
            sb.Append(Rgb(color)).Append(" rg BT /").Append(f.Name).Append(' ').Append(F(size)).Append(" Tf 1 0 0 -1 ").Append(F(x)).Append(' ').Append(F(y)).Append(" Tm <");
        }

        void Outline(Font f, ushort glyph, double size, double x, double y, Color color)
        {
            Geometry g = f.Face.GetGlyphOutline(glyph, size, size);
            if (!g.IsEmpty()) Shape(g, new Matrix(1, 0, 0, 1, x, y), color, null, 0);
        }

        /// <summary>Lets Windows pick the fonts and shape the text, then writes the glyphs it chose.</summary>
        void DrawShaped(FormattedText t, double x, double y, Color color)
        {
            DrawingGroup d = new DrawingGroup();
            using (DrawingContext dc = d.Open()) dc.DrawText(t, new Point(x, y));
            Walk(d, Matrix.Identity, color);
        }

        void Walk(DrawingGroup d, Matrix m, Color color)
        {
            if (d.Transform != null) m = d.Transform.Value * m;
            foreach (Drawing c in d.Children)
            {
                DrawingGroup inner = c as DrawingGroup;
                GlyphRunDrawing run = c as GlyphRunDrawing;
                if (inner != null) Walk(inner, m, color);
                else if (run != null) Glyphs(run.GlyphRun, m, color);
            }
        }

        void Glyphs(GlyphRun r, Matrix m, Color color)
        {
            Font f = FontOf(r.GlyphTypeface);
            bool rtl = (r.BidiLevel & 1) == 1;
            double size = r.FontRenderingEmSize, pen = 0;
            for (int i = 0; i < r.GlyphIndices.Count; i++)
            {
                double adv = r.AdvanceWidths[i];
                if (rtl) pen -= adv;
                Point o = r.GlyphOffsets != null && i < r.GlyphOffsets.Count ? r.GlyphOffsets[i] : new Point();
                Point p = m.Transform(new Point(r.BaselineOrigin.X + pen + (rtl ? -o.X : o.X), r.BaselineOrigin.Y - o.Y));
                if (!rtl) pen += adv;
                ushort g = r.GlyphIndices[i];
                if (f.Outlines) { Outline(f, g, size, p.X, p.Y, color); continue; }
                string text = TextOf(r, i);
                string known;
                if (!f.Used.TryGetValue(g, out known) || known.Length == 0) f.Used[g] = text;
                Begin(f, size, p.X, p.Y, color);
                sb.Append(g.ToString("X4")).Append("> Tj ET\n");
            }
        }

        /// <summary>The characters behind a glyph; empty for the second and later glyphs of one letter.</summary>
        static string TextOf(GlyphRun r, int glyph)
        {
            if (r.Characters == null) return "";
            if (r.ClusterMap == null || r.ClusterMap.Count == 0) return glyph < r.Characters.Count ? r.Characters[glyph].ToString() : "";
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < r.ClusterMap.Count && i < r.Characters.Count; i++) if (r.ClusterMap[i] == glyph) b.Append(r.Characters[i]);
            return b.ToString();
        }

        Font FontOf(GlyphTypeface g)
        {
            string key = g.FontUri + "|" + g.StyleSimulations;
            Font f;
            if (fonts.TryGetValue(key, out f)) return f;
            f = new Font { Face = g, Name = "F" + (fonts.Count + 1) };
            try
            {
                f.Outlines = g.EmbeddingRights == FontEmbeddingRight.RestrictedLicense || g.ComputeSubset(new List<ushort> { 0, 1 }).Length == 0;
            }
            catch (Exception) { f.Outlines = true; }   // for example a PostScript-flavoured font
            fonts.Add(key, f);
            return f;
        }

        // ============================================================ the file

        static byte[] Zip(byte[] data)
        {
            using (MemoryStream m = new MemoryStream())
            {
                m.WriteByte(0x78); m.WriteByte(0x9C);
                using (DeflateStream z = new DeflateStream(m, CompressionMode.Compress, true)) z.Write(data, 0, data.Length);
                uint a = 1, b = 0;
                foreach (byte x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
                foreach (uint v in new[] { b >> 8, b & 255, a >> 8, a & 255 }) m.WriteByte((byte)v);
                return m.ToArray();
            }
        }

        static string Hex(string s)
        {
            StringBuilder h = new StringBuilder();
            foreach (char c in s) h.Append(((int)c).ToString("X4"));
            return h.ToString();
        }

        MemoryStream file;
        readonly List<long> offsets = new List<long>();   // of object 1, 2, 3...

        int Reserve() { offsets.Add(0); return offsets.Count; }

        void Write(string s) { byte[] b = Encoding.ASCII.GetBytes(s); file.Write(b, 0, b.Length); }

        int Object(int id, string body) { offsets[id - 1] = file.Position; Write(id + " 0 obj\n" + body + "\nendobj\n"); return id; }

        int Stream(byte[] zipped, string extra)
        {
            int id = Reserve();
            offsets[id - 1] = file.Position;
            Write(id + " 0 obj\n<< /Length " + zipped.Length + " /Filter /FlateDecode" + extra + " >>\nstream\n");
            file.Write(zipped, 0, zipped.Length);
            Write("\nendstream\nendobj\n");
            return id;
        }

        public byte[] Finish(string title)
        {
            EndPage();
            file = new MemoryStream();
            Write("%PDF-1.7\n");
            file.Write(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' }, 0, 6);
            int catalog = Reserve(), tree = Reserve(), resources = Reserve(), info = Reserve();

            StringBuilder kids = new StringBuilder();
            foreach (Page p in pages)
            {
                int body = Stream(p.Body, ""), footer = Stream(Zip(Content(p.Footer)), "");
                int id = Reserve();
                Object(id, "<< /Type /Page /Parent " + tree + " 0 R /MediaBox [0 0 " + F(Width) + " " + F(Height) + "] /Resources " + resources + " 0 R /Contents [" + body + " 0 R " + footer + " 0 R] >>");
                kids.Append(id).Append(" 0 R ");
            }
            Object(tree, "<< /Type /Pages /Count " + pages.Count + " /Kids [" + kids + "] >>");

            StringBuilder res = new StringBuilder("<< /Font << ");
            foreach (Font f in fonts.Values) if (!f.Outlines && f.Used.Count > 0) res.Append('/').Append(f.Name).Append(' ').Append(Embed(f)).Append(" 0 R ");
            res.Append(">> /Shading << ");
            for (int i = 0; i < gradients.Count; i++)
                res.Append("/S").Append(i + 1).Append(" << /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 1 0] /Function << /FunctionType 2 /Domain [0 1] /N 1 /C0 [")
                   .Append(Rgb(gradients[i][0])).Append("] /C1 [").Append(Rgb(gradients[i][1])).Append("] >> >> ");
            Object(resources, res + ">> >>");
            Object(info, "<< /Title <FEFF" + Hex(title) + "> /Creator (AD Doctor " + Brand.Version + ") /CreationDate (D:" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z) >>");
            Object(catalog, "<< /Type /Catalog /Pages " + tree + " 0 R /Lang (en) /ViewerPreferences << /DisplayDocTitle true >> >>");

            long xref = file.Position;
            StringBuilder x = new StringBuilder("xref\n0 " + (offsets.Count + 1) + "\n0000000000 65535 f \n");
            foreach (long o in offsets) x.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            Write(x + "trailer\n<< /Size " + (offsets.Count + 1) + " /Root " + catalog + " 0 R /Info " + info + " 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            return file.ToArray();
        }

        int Embed(Font f)
        {
            List<ushort> glyphs = new List<ushort>(f.Used.Keys);
            if (!glyphs.Contains(0)) glyphs.Insert(0, 0);
            byte[] data = f.Face.ComputeSubset(glyphs);
            int program = Stream(Zip(data), " /Length1 " + data.Length);

            string name = "ADDOCT+" + f.Name;
            foreach (string n in f.Face.FamilyNames.Values) { name = "ADDOCT+" + System.Text.RegularExpressions.Regex.Replace(n, "[^A-Za-z0-9]", "") + f.Name; break; }

            StringBuilder w = new StringBuilder(), map = new StringBuilder();
            List<string> chars = new List<string>();
            foreach (KeyValuePair<ushort, string> g in f.Used)
            {
                w.Append(g.Key).Append(" [").Append(F(f.Face.AdvanceWidths[g.Key] * 1000)).Append("] ");
                if (g.Value.Length > 0) chars.Add("<" + g.Key.ToString("X4") + "> <" + Hex(g.Value) + ">\n");
            }
            for (int i = 0; i < chars.Count; i += 100)
            {
                int n = Math.Min(100, chars.Count - i);
                map.Append(n).Append(" beginbfchar\n").Append(string.Concat(chars.GetRange(i, n))).Append("endbfchar\n");
            }
            int unicode = Stream(Zip(Encoding.ASCII.GetBytes("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n" +
                "/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n" + map + "endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n")), "");

            int top = (int)Math.Round(f.Face.Baseline * 1000);
            int descriptor = Object(Reserve(), "<< /Type /FontDescriptor /FontName /" + name + " /Flags 4 /FontBBox [-600 -400 2000 1200] /ItalicAngle 0 /Ascent " + top + " /Descent " +
                (top - (int)Math.Round(f.Face.Height * 1000)) + " /CapHeight " + (int)Math.Round(f.Face.CapsHeight * 1000) + " /StemV 80 /FontFile2 " + program + " 0 R >>");
            int cid = Object(Reserve(), "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /" + name + " /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor " + descriptor +
                " 0 R /DW 1000 /W [" + w + "] /CIDToGIDMap /Identity >>");
            return Object(Reserve(), "<< /Type /Font /Subtype /Type0 /BaseFont /" + name + " /Encoding /Identity-H /DescendantFonts [" + cid + " 0 R] /ToUnicode " + unicode + " 0 R >>");
        }
    }
}
