using System;
using System.Collections.Generic;
using System.Globalization;

namespace ADDoctor
{
    /// <summary>A list on its way to a file. CSV gets every column; the PDF and HTML reports start from DocColumns.</summary>
    public class ExportTable
    {
        public const string DateFormat = "yyyy-MM-dd HH:mm";

        public string Title = "AD Doctor list", Subtitle = "";
        public string SourceLabel = "Domain", Source = "";
        public DateTime Created = DateTime.Now;
        public DateTime? Read;                  // when the data was read, if that is known
        public string Filter = "";              // the list was narrowed down to this text
        public List<string> Notes = new List<string>();

        public string[] Headers = new string[0];
        public int[] DocColumns;                // columns a reader needs first; null = all of them
        public List<string[]> Rows = new List<string[]>();
        public List<Severity?> Marks = new List<Severity?>();   // row colours, may be shorter than Rows

        // number tiles; worked out from the rows unless the caller knows better
        public string TotalLabel = "Rows";
        public int? Total;
        public List<KeyValuePair<string, int>> Counts;

        /// <summary>Columns whose values are worth counting in the tiles, best first.</summary>
        static readonly string[] Countable = { "Status", "Password", "Impact", "Severity", "Access", "Type", "Operating system" };
        const int MaxTiles = 5;

        public void Add(string[] cells, Severity? mark) { Rows.Add(cells); Marks.Add(mark); }

        public string Cell(int row, int col) { string[] r = Rows[row]; return col < r.Length ? r[col] ?? "" : ""; }
        public Severity? Mark(int row) { return row < Marks.Count ? Marks[row] : null; }

        public int[] Columns
        {
            get
            {
                if (DocColumns != null) return DocColumns;
                int[] all = new int[Headers.Length];
                for (int i = 0; i < all.Length; i++) all[i] = i;
                return all;
            }
        }

        /// <summary>The tiles: the total first, then how often each status, type... occurs.</summary>
        public List<KeyValuePair<string, int>> Tiles()
        {
            List<KeyValuePair<string, int>> tiles = new List<KeyValuePair<string, int>>();
            tiles.Add(new KeyValuePair<string, int>(TotalLabel, Total ?? Rows.Count));
            tiles.AddRange(Counts ?? CountColumn());
            return tiles;
        }

        List<KeyValuePair<string, int>> CountColumn()
        {
            foreach (string header in Countable)
            {
                int col = Array.IndexOf(Headers, header);
                if (col < 0) continue;
                Dictionary<string, int> n = new Dictionary<string, int>();
                for (int i = 0; i < Rows.Count; i++)
                {
                    string v = Cell(i, col).Trim();
                    if (v.Length == 0) v = "Not set";
                    int before;
                    n.TryGetValue(v, out before);
                    n[v] = before + 1;
                }
                if (n.Count < 2) continue;
                List<KeyValuePair<string, int>> list = new List<KeyValuePair<string, int>>(n);
                list.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
                if (list.Count > MaxTiles)
                {
                    int rest = 0;
                    for (int i = MaxTiles - 1; i < list.Count; i++) rest += list[i].Value;
                    list.RemoveRange(MaxTiles - 1, list.Count - MaxTiles + 1);
                    list.Add(new KeyValuePair<string, int>("Other", rest));
                }
                return list;
            }
            return new List<KeyValuePair<string, int>>();
        }

        /// <summary>"Domain: corp.local", "Data read: ..." for the line under the title.</summary>
        public List<KeyValuePair<string, string>> Facts()
        {
            List<KeyValuePair<string, string>> f = new List<KeyValuePair<string, string>>();
            if (!string.IsNullOrEmpty(Source)) f.Add(new KeyValuePair<string, string>(SourceLabel, Source));
            if (Read.HasValue) f.Add(new KeyValuePair<string, string>("Data read", Read.Value.ToString(DateFormat, CultureInfo.InvariantCulture)));
            f.Add(new KeyValuePair<string, string>("Created", Created.ToString(DateFormat, CultureInfo.InvariantCulture) + " by " + Environment.UserName));
            if (!string.IsNullOrWhiteSpace(Filter)) f.Add(new KeyValuePair<string, string>("Filtered by", "\u201C" + Filter.Trim() + "\u201D"));
            return f;
        }

        public static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
    }
}
