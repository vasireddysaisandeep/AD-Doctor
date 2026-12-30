using System.Collections.Generic;
using System.Text;

namespace ADDoctor
{
    /// <summary>Turns a table into CSV text that Excel opens safely.</summary>
    public static class CsvText
    {
        /// <summary>
        /// One quoted cell. Directory values are written by many people, so a text that Excel would run as a formula
        /// (=, @, or + and - in front of anything but a number) gets a leading apostrophe.
        /// </summary>
        public static string Cell(string s)
        {
            s = s ?? "";
            if (LooksLikeFormula(s)) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        static bool LooksLikeFormula(string s)
        {
            string t = s.TrimStart(' ', '\t', '\r', '\n');
            if (t.Length < 2) return false;
            if (t[0] == '=' || t[0] == '@') return true;
            if (t[0] != '+' && t[0] != '-') return false;
            // phone numbers such as "+91 (40) 1234-567" and negative numbers stay as they are
            for (int i = 1; i < t.Length; i++)
                if (!char.IsDigit(t[i]) && " ()-./,".IndexOf(t[i]) < 0) return true;
            return false;
        }

        public static string Build(IList<string> header, IEnumerable<string[]> rows)
        {
            StringBuilder sb = new StringBuilder();
            Line(sb, header, header.Count);
            foreach (string[] r in rows) Line(sb, r, header.Count);
            return sb.ToString();
        }

        static void Line(StringBuilder sb, IList<string> cells, int count)
        {
            for (int i = 0; i < count; i++) sb.Append(i > 0 ? "," : "").Append(Cell(i < cells.Count ? cells[i] : ""));
            sb.Append("\r\n");
        }
    }
}
