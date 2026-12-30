using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ADDoctor;

/// <summary>Opens the Reports page and every report with made-up rows, without a domain. Pictures go to bin\reports-*.png.</summary>
static class ReportsPageTest
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static MainWindow win;

    static void Set(string field, object value) { typeof(MainWindow).GetField(field, Hidden).SetValue(win, value); }
    static object Call(string method, params object[] args) { return typeof(MainWindow).GetMethod(method, Hidden).Invoke(win, args); }

    static FrameworkElement Draw()
    {
        FrameworkElement root = (FrameworkElement)win.Content;
        root.Measure(new Size(1360, 820));
        root.Arrange(new Rect(0, 0, 1360, 820));
        root.UpdateLayout();
        root.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));   // data bindings and generated rows
        root.UpdateLayout();
        return root;
    }

    static void Picture(string name)
    {
        FrameworkElement root = Draw();
        DrawingVisual v = new DrawingVisual();
        using (DrawingContext d = v.RenderOpen())
        {
            d.DrawRectangle(Theme.B("Bg"), null, new Rect(0, 0, 1360, 820));
            d.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 1360, 820) }, null, new Rect(0, 0, 1360, 820));
        }
        RenderTargetBitmap b = new RenderTargetBitmap(1360, 820, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        PngBitmapEncoder e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(b));
        using (FileStream f = File.Create("bin\\reports-" + name + ".png")) e.Save(f);
    }

    static T Find<T>(DependencyObject o, Predicate<T> ok) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            DependencyObject c = VisualTreeHelper.GetChild(o, i);
            if (c is T && ok((T)c)) return (T)c;
            T hit = Find<T>(c, ok);
            if (hit != null) return hit;
        }
        return null;
    }

    static ReportResult Sample(Report r)
    {
        string[] names = { "Anna Weber", "Ben Carter", "Carla Diaz", "Dev Patel", "Emma Novak", "Farid Khan" };
        ReportResult res = new ReportResult();
        for (int n = 0; n < names.Length; n++)
        {
            string[] cells = new string[r.Columns.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                string h = r.Headers[i];
                cells[i] = i == 0 ? names[n] : h == "Status" ? (n == 2 ? "Locked" : "Enabled") : h == "Logon name" ? names[n].Split(' ')[0].ToLowerInvariant() :
                    h == "Department" ? "Finance" : h == "Manager" ? "Grace Lee" : h.Contains("sign-in") || h.Contains("set") || h.Contains("ed") ? "2026-0" + (n + 1) + "-14 09:30" : h + " " + (n + 1);
            }
            res.Rows.Add(new ReportRow { Cells = cells, Dn = "CN=" + names[n] + ",DC=corp,DC=local", Mark = n == 2 ? Severity.Critical : (Severity?)null });
        }
        return res;
    }

    static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }

    [STAThread]
    static int Main()
    {
        try
        {
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Theme.Init(app, "light");
            Check(Theme.StyleError == null, "styles: " + Theme.StyleError);
            win = new MainWindow(false);
            win.Width = 1360; win.Height = 820;
            Set("conn", new AdConnection { DomainDns = "corp.local", DomainDn = "DC=corp,DC=local" });
            ReportsState state = new ReportsState();
            Set("reports", state);

            Call("ShowNet", "Reports", false);
            Picture("list");
            foreach (Report r in ReportService.All)
            {
                state.Results[r.Id] = Sample(r);
                state.Section = r.Category; state.OpenId = r.Id; state.Filter = "";
                Call("ShowNet", "Reports", false);
                if (r.Id == "users-all") Picture("users"); else Draw();
                DataGrid g = Find<DataGrid>((DependencyObject)win.Content, x => true);
                Check(g != null, r.Id + ": no table");
                Point edge = g.TranslatePoint(new Point(g.ActualWidth, g.ActualHeight), (UIElement)win.Content);
                Check(edge.X <= 1360 && edge.Y <= 820, r.Id + ": the table ends at " + edge + ", outside the window");
                Check(g.Items.Count == 6, r.Id + ": " + g.Items.Count + " rows");
                Check(g.Columns.Count == r.VisibleColumns.Length, r.Id + ": columns");
            }

            // the filter narrows what is exported
            TextBox filter = Find<TextBox>((DependencyObject)win.Content, x => (x.Tag as string) == "Filter this list...");
            Check(filter != null, "no filter box");
            filter.Text = "carla";
            Check(CsvFile.Rows(Find<DataGrid>((DependencyObject)win.Content, x => true)).Count == 1, "filter");

            // a list in the results column, with its export button
            Call("ShowResults", new List<SearchHit> { new SearchHit { Kind = AdObjectKind.User, Name = "Anna Weber", SamAccountName = "anna", DistinguishedName = "CN=Anna Weber,OU=Sales,DC=corp,DC=local" } }, "All users");
            Picture("results");
            Check(((Button)typeof(MainWindow).GetField("resultExport", Hidden).GetValue(win)).Visibility == Visibility.Visible, "results export button");

            Theme.SetMode("dark");
            state.Section = ReportService.Users; state.OpenId = "users-all"; state.Filter = "";
            Call("ShowNet", "Reports", false);
            Picture("dark");
            Console.WriteLine("Opened " + ReportService.All.Count + " reports");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("FAILED  " + ex); return 1; }
    }
}
