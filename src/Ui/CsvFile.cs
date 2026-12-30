using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>"Export CSV" for any table or list: asks where to save, writes the file, reports errors.</summary>
    public static class CsvFile
    {
        /// <summary>Set by the main window, so a table anywhere in the app can confirm its export in the status bar.</summary>
        public static Action<string> Status;

        public static void Save(Window owner, string name, IList<string> header, ICollection<string[]> rows)
        {
            if (rows.Count == 0) { ModernDialog.Alert(owner, "Nothing to export", "The list is empty.", false); return; }
            foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.Filter = "CSV file (*.csv)|*.csv";
            dlg.FileName = name.Trim().Replace(' ', '_') + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".csv";
            if (dlg.ShowDialog(owner) != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, CsvText.Build(header, rows), new UTF8Encoding(true));   // with a BOM, so Excel reads accents correctly
                if (Status != null) Status(rows.Count.ToString("N0", CultureInfo.CurrentCulture) + " row(s) exported to " + dlg.FileName);
            }
            catch (Exception ex) { ModernDialog.Alert(owner, "Export failed", ex.Message, true); }
        }

        /// <summary>Exports a table the way it looks now: filtered and sorted.</summary>
        public static void Save(DataGrid g, string name)
        {
            List<string> header = new List<string>();
            foreach (DataGridColumn c in g.Columns) header.Add(Convert.ToString(c.Header, CultureInfo.CurrentCulture));
            Save(Window.GetWindow(g), name, header, Rows(g));
        }

        public static List<string[]> Rows(DataGrid g)
        {
            List<string[]> rows = new List<string[]>();
            foreach (object o in g.Items)
            {
                GridRow r = o as GridRow;
                if (r != null) rows.Add(r.Cells(g.Columns.Count));
            }
            return rows;
        }

        public static Button Button(DataGrid g, string name)
        {
            Button b = U.Btn("Export CSV", Glyph.Save, delegate { Save(g, name); }, "Btn");
            b.ToolTip = "Save this list as a CSV file for Excel";
            return b;
        }
    }
}
