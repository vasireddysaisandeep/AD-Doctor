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

    // the main window's content, laid out in a plain window: showing the main window itself would start connecting to a domain
    static Border frame;
    static FrameworkElement content;

    static void ShowContent()
    {
        content = (FrameworkElement)win.Content;
        win.Content = null;
        frame = new Border { Width = 1360, Height = 820, Child = content };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        Canvas c = new Canvas();
        c.Children.Add(frame);
        Window w = new Window { Content = c, FontFamily = win.FontFamily, FontSize = win.FontSize, UseLayoutRounding = true, ShowActivated = false };
        w.SetResourceReference(Control.ForegroundProperty, "Text");
        w.Show();
    }

    static void Draw()
    {
        frame.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));   // layout, data bindings and generated rows
        frame.UpdateLayout();
    }

    static void Picture(string name)
    {
        Draw();
        RenderTargetBitmap b = new RenderTargetBitmap(1360, 820, 96, 96, PixelFormats.Pbgra32);
        b.Render(frame);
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

    static ExportTable LongList(Report r, int rows)
    {
        string[] names = { "Anna Weber", "Ben Carter", "Carla D\u00EDaz", "Dev Patel", "\u0906\u0930\u094D\u092F\u0928 \u0936\u0930\u094D\u092E\u093E", "\u0C38\u0C3E\u0C2F\u0C3F \u0C38\u0C02\u0C26\u0C40\u0C2A\u0C4D",
            "\u0645\u062D\u0645\u062F \u0639\u0644\u064A", "\u738B\u5C0F\u660E", "\u0418\u0432\u0430\u043D \u041F\u0435\u0442\u0440\u043E\u0432", "Maximiliane Hohenstein-Schwarzenberg (external consultant)", "<b>Eve</b> & Co" };
        string[] depts = { "Finance", "Human resources", "Information technology", "Sales" };
        ExportTable t = new ExportTable { Title = r.Title, Subtitle = r.Description, Source = "corp.local", Read = DateTime.Now, Headers = r.Headers, DocColumns = new[] { 0, 1, 2, 3, 4, 5, 6, 7 } };
        t.Notes.Add("Sample note: one domain controller did not answer, so sign-in times may be older than shown.");
        for (int i = 0; i < rows; i++)
        {
            string name = names[i % names.Length];
            bool locked = i % 17 == 3;
            string[] c = new string[r.Headers.Length];
            string[] v = { name, "user" + i.ToString("D4"), locked ? "Locked" : i % 9 == 5 ? "Disabled" : "Enabled", "2026-05-" + (i % 28 + 1).ToString("D2") + " 08:15", "2026-03-" + (i % 28 + 1).ToString("D2") + " 14:40",
                i % 6 == 0 ? "2026-12-31 00:00" : "", depts[i % 4], names[(i + 3) % 4], "Engineer", "user" + i + "@corp.local", "2024-01-10 09:00", "corp.local/Staff/" + depts[i % 4], "CN=" + name + ",OU=" + depts[i % 4] + ",OU=Staff,DC=corp,DC=local" };
            Array.Copy(v, c, Math.Min(v.Length, c.Length));
            t.Add(c, locked ? Severity.Critical : (Severity?)null);
        }
        return t;
    }

    static void SaveBoth(string name, ExportTable t)
    {
        Check(t.Rows.Count > 0, name + ": nothing to export");
        File.WriteAllBytes("bin\\reports-" + name + ".pdf", ExportFile.Build(t, ExportFile.Format.Pdf));
        File.WriteAllBytes("bin\\reports-" + name + ".html", ExportFile.Build(t, ExportFile.Format.Html));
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
            ShowContent();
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
                DataGrid g = Find<DataGrid>(frame, x => true);
                Check(g != null, r.Id + ": no table");
                Point edge = g.TranslatePoint(new Point(g.ActualWidth, g.ActualHeight), frame);
                Check(edge.X <= 1360 && edge.Y <= 820, r.Id + ": the table ends at " + edge + ", outside the window");
                Check(g.Items.Count == 6, r.Id + ": " + g.Items.Count + " rows");
                Check(g.Columns.Count == r.VisibleColumns.Length, r.Id + ": columns");
            }

            // PDF and HTML of every report, and a long list with names in many scripts
            foreach (Report r in ReportService.All)
            {
                ExportTable t = new ExportTable { Title = r.Title, Headers = r.Headers };
                foreach (ReportRow x in state.Results[r.Id].Rows) t.Add(x.Cells, x.Mark);
                Check(ExportFile.Build(t, ExportFile.Format.Pdf).Length > 5000, r.Id + ": PDF");
            }
            Report users = ReportService.All.Find(x => x.Id == "users-all");
            foreach (int n in new[] { 180, 20000 })
            {
                System.Diagnostics.Stopwatch time = System.Diagnostics.Stopwatch.StartNew();
                byte[] pdf = ExportFile.Build(LongList(users, n), ExportFile.Format.Pdf), html = ExportFile.Build(LongList(users, n), ExportFile.Format.Html);
                Console.WriteLine(n + " rows: PDF " + pdf.Length / 1024 + " KB, HTML " + html.Length / 1024 + " KB, " + time.ElapsedMilliseconds + " ms");
                if (n > 1000) continue;
                File.WriteAllBytes("bin\\reports-users.pdf", pdf);
                File.WriteAllBytes("bin\\reports-users.html", html);
            }

            // the pages with an export of their own
            ADDoctor.Cloud.SampleTenant tenant = new ADDoctor.Cloud.SampleTenant();
            ADDoctor.Cloud.CloudData cloud = ADDoctor.Cloud.CloudCollector.Collect(tenant, tenant, null, System.Threading.CancellationToken.None);
            cloud.Sample = true;
            SaveBoth("cloud", (ExportTable)typeof(CloudView).GetMethod("Export", Hidden).Invoke(new CloudView(cloud, win, delegate { }, delegate { }, delegate { }, delegate { }, null, "Overview", false, null), null));
            // one Microsoft 365 list: the CSV has every column, the PDF the ones on the screen
            ADDoctor.Cloud.CloudReport people = ADDoctor.Cloud.CloudReports.All[0];
            CloudReportsView lists = null;
            lists = new CloudReportsView(cloud, delegate { }, delegate { });
            lists.Open(people.Id);
            StackPanel page = new StackPanel();
            page.Children.Add(lists.Build(page));
            frame.Child = page;
            Draw();
            DataGrid users365 = Find<DataGrid>(frame, x => true);
            ExportTable all365 = (ExportTable)typeof(CloudReportsView).GetMethod("Export", Hidden).Invoke(lists, new object[] { people, users365, new HashSet<string> { people.Columns[0].Name, people.Columns[1].Name } });
            Check(all365.Headers.Length == people.Columns.Length && all365.Columns.Length == 2 && all365.Rows.Count == users365.Items.Count, "Microsoft 365 list export");
            all365.DocColumns = null;
            SaveBoth("cloud-list", all365);
            frame.Child = content;
            AuditResult audit = new AuditResult { Data = new ADDoctor.DomainAudit.AuditData(), Options = new ADDoctor.DomainAudit.AuditOptions(), Findings = new List<ADDoctor.DomainAudit.Finding>(), Domain = "corp.local", Finished = DateTime.Now };
            ComplianceView compliance = new ComplianceView(audit, delegate { });
            SaveBoth("compliance", (ExportTable)typeof(ComplianceView).GetMethod("Export", Hidden).Invoke(compliance, new object[] { audit.Compliance[0] }));

            // the Export button offers the three formats
            Button export = Find<Button>(frame, x => (x.ToolTip as string ?? "").StartsWith("Save this list as a PDF"));
            Check(export != null, "no export button");
            export.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Draw();
            ContextMenu menu = null;
            foreach (PresentationSource s in PresentationSource.CurrentSources) if (s.RootVisual != null && menu == null) menu = Find<ContextMenu>(s.RootVisual, x => x.IsOpen);
            Check(menu != null && menu.Items.Count == 3, "export menu");
            RenderTargetBitmap mb = new RenderTargetBitmap(320, 160, 96, 96, PixelFormats.Pbgra32);
            mb.Render(menu);
            PngBitmapEncoder me = new PngBitmapEncoder();
            me.Frames.Add(BitmapFrame.Create(mb));
            using (FileStream f = File.Create("bin\\reports-menu.png")) me.Save(f);
            menu.IsOpen = false;

            // the filter narrows what is exported
            TextBox filter = Find<TextBox>(frame, x => (x.Tag as string) == "Filter this list...");
            Check(filter != null, "no filter box");
            filter.Text = "carla";
            Check(ExportFile.FromGrid(Find<DataGrid>(frame, x => true), "x").Rows.Count == 1, "filter");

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
