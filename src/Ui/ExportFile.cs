using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace ADDoctor
{
    /// <summary>"Export" for any table or list, as a PDF or HTML report or a CSV file: asks where to save, writes the file, reports errors.</summary>
    public static class ExportFile
    {
        public enum Format { Pdf, Html, Csv }

        /// <summary>Set by the main window, so a table anywhere in the app can confirm its export in the status bar.</summary>
        public static Action<string> Status;
        /// <summary>The domain that is open, for the header of a report.</summary>
        public static Func<string> Domain;

        /// <summary>What the table is about when it is part of an object view, for example "Group: Finance".</summary>
        public static Func<DataGrid, string> Subject;

        // how to export a table, when it is more than what the screen shows
        static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached("Source", typeof(Func<ExportTable>), typeof(ExportFile));

        // the tenant, for every table on a page that does not show the domain
        static readonly DependencyProperty TenantProperty = DependencyProperty.RegisterAttached("Tenant", typeof(string), typeof(ExportFile),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
        public static void SetTenant(FrameworkElement page, string name) { page.SetValue(TenantProperty, name); }

        /// <summary>Tells the right-click menu of a table what to export.</summary>
        public static void Attach(DataGrid g, Func<ExportTable> source) { g.SetValue(SourceProperty, source); }
        public static void Attach(DataGrid g, string title) { Attach(g, delegate { return FromGrid(g, title); }); }

        static ExportTable SourceOf(DataGrid g)
        {
            Func<ExportTable> f = (Func<ExportTable>)g.GetValue(SourceProperty);
            return f != null ? f() : FromGrid(g, "AD Doctor list");
        }

        /// <summary>A table the way it looks now: filtered and sorted.</summary>
        public static ExportTable FromGrid(DataGrid g, string title)
        {
            ExportTable t = new ExportTable { Title = title, Subtitle = Subject == null ? "" : Subject(g) };
            string tenant = (string)g.GetValue(TenantProperty);
            if (tenant != null) { t.SourceLabel = "Tenant"; t.Source = tenant; }
            List<string> header = new List<string>();
            foreach (DataGridColumn c in g.Columns) header.Add(Convert.ToString(c.Header, CultureInfo.CurrentCulture));
            t.Headers = header.ToArray();
            foreach (object o in g.Items)
            {
                GridRow r = o as GridRow;
                if (r != null) t.Add(r.Cells(header.Count), r.Mark);
            }
            return t;
        }

        // ============================================================ buttons and menus

        /// <summary>The three formats as menu entries.</summary>
        public static void AddItems(ItemsControl menu, string prefix, Func<Window> owner, Func<ExportTable> source)
        {
            string[] names = { "PDF report...", "Web page (HTML)...", "CSV for Excel..." };
            for (int i = 0; i < names.Length; i++)
            {
                Format f = (Format)i;
                MenuItem m = new MenuItem { Header = prefix + names[i] };
                m.Click += delegate { Save(owner(), source(), f); };
                menu.Items.Add(m);
            }
        }

        public static void AddItems(ContextMenu menu, DataGrid g)
        {
            AddItems(menu, "Export as ", delegate { return Window.GetWindow(g); }, delegate { return SourceOf(g); });
        }

        /// <summary>Makes a button open the choice of formats.</summary>
        static Button Drop(Button b, Func<ExportTable> source)
        {
            ContextMenu m = U.Menu();
            AddItems(m, "", delegate { return Window.GetWindow(b); }, source);
            m.PlacementTarget = b;
            m.Placement = PlacementMode.Bottom;
            b.Click += delegate { m.IsOpen = true; };
            return b;
        }

        public static Button Button(Func<ExportTable> source, string style)
        {
            Button b = U.Btn("Export", Glyph.Save, null, style);
            b.ToolTip = "Save this list as a PDF report, a web page or a CSV file";
            return Drop(b, source);
        }

        public static Button Button(DataGrid g, string title)
        {
            Attach(g, title);
            return Button(delegate { return SourceOf(g); }, "Btn");
        }

        public static Button IconButton(Func<ExportTable> source) { return Drop(U.IconBtn(Glyph.Save, "Export this list: PDF, HTML or CSV", null), source); }

        public static Button IconButton(DataGrid g, string title)
        {
            Attach(g, title);
            return IconButton(delegate { return SourceOf(g); });
        }

        // ============================================================ saving

        public static byte[] Build(ExportTable t, Format f)
        {
            if (f == Format.Pdf) return TablePdf.Build(t);
            string text = f == Format.Html ? TableHtml.Build(t) : CsvText.Build(t.Headers, t.Rows);
            using (MemoryStream m = new MemoryStream())
            {
                using (StreamWriter w = new StreamWriter(m, new UTF8Encoding(true))) w.Write(text);   // with a BOM, so Excel reads accents correctly
                return m.ToArray();
            }
        }

        static async void Save(Window owner, ExportTable t, Format f)
        {
            if (t.Rows.Count == 0) { ModernDialog.Alert(owner, "Nothing to export", "The list is empty.", false); return; }
            if (string.IsNullOrEmpty(t.Source) && Domain != null) t.Source = Domain() ?? "";
            string name = t.Title, ext = f == Format.Pdf ? "pdf" : f == Format.Html ? "html" : "csv";
            foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.Filter = f == Format.Pdf ? "PDF document (*.pdf)|*.pdf" : f == Format.Html ? "Web page (*.html)|*.html" : "CSV file (*.csv)|*.csv";
            dlg.FileName = name.Trim().Replace(' ', '_') + "_" + t.Created.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + "." + ext;
            if (dlg.ShowDialog(owner) != true) return;
            string file = dlg.FileName, rows = ExportTable.N(t.Rows.Count) + (t.Rows.Count == 1 ? " row" : " rows");
            Say("Writing " + rows + " to " + file + "...");
            try
            {
                await InBackground(delegate { File.WriteAllBytes(file, Build(t, f)); });
                Say(rows + " exported to " + file);
            }
            catch (Exception ex) { Say("Export failed."); ModernDialog.Alert(owner, "Export failed", ex.Message, true); return; }
            if (f == Format.Csv) return;
            try { Process.Start(file); } catch (Exception) { }   // no program for this file type: it is saved all the same
        }

        static void Say(string s) { if (Status != null) Status(s); }

        /// <summary>On a thread of its own: the PDF text uses WPF objects, which belong to the thread that made them.</summary>
        static Task InBackground(Action work)
        {
            TaskCompletionSource<bool> done = new TaskCompletionSource<bool>();
            Thread th = new Thread(delegate ()
            {
                Exception error = null;
                try { work(); } catch (Exception ex) { error = ex; }
                Dispatcher own = Dispatcher.FromThread(Thread.CurrentThread);
                if (own != null) own.InvokeShutdown();
                if (error != null) done.SetException(error); else done.SetResult(true);
            });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            return done.Task;
        }
    }
}
