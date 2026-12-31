// Draws the main pages from invented sample data and saves them as pictures, light and dark, so a change to the look can
// be checked without a domain. Fails when a page can't be drawn. Build and run it with tests\ui-preview.bat.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ADDoctor
{
    static class UiPreview
    {
        static MainWindow app;
        static Window host;
        static FrameworkElement ui;
        static string folder, theme;
        static int failures;

        [STAThread]
        static int Main(string[] args)
        {
            folder = args.Length > 0 ? args[0] : "bin\\preview";
            Directory.CreateDirectory(folder);
            Application a = new Application();
            a.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());   // as in the running app
            Theme.Init(a, "light");
            if (Theme.StyleError != null) { Console.WriteLine("Styles failed to load: " + Theme.StyleError); return 1; }

            // the main window is never shown, so it doesn't look for a domain; its content is drawn in a plain window
            app = new MainWindow(false);
            ui = (FrameworkElement)app.Content;
            app.Content = null;
            host = new Window();
            host.WindowStyle = WindowStyle.None;
            host.ShowInTaskbar = false;
            host.Left = -4000; host.Top = 0;
            host.FontFamily = app.FontFamily; host.FontSize = app.FontSize;
            host.UseLayoutRounding = true;
            host.SetResourceReference(Control.BackgroundProperty, "Bg");
            host.SetResourceReference(Control.ForegroundProperty, "Text");
            host.SizeToContent = SizeToContent.Manual;
            Canvas free = new Canvas();   // lets a page be larger than the screen this runs on
            free.Children.Add(ui);
            host.Content = free;
            host.Show();

            AdConnection c = Connection();
            Set("conn", c);
            ((TextBlock)Get("connName")).Text = c.DomainDns;
            ((Border)Get("connDot")).Background = Theme.Solid(DashboardService.Green);
            Call("UpdateConnDetail");
            Set("dash", Dashboard());
            Call("UpdateQuickBadges");
            app.SetStatus("Sample data");
            AuditResult audit = Audit();
            Set("audit", audit);
            Set("dnsData", Dns());

            SaveModelPages();

            foreach (bool dark in new bool[] { false, true })
            {
                theme = dark ? "dark" : "light";
                typeof(Theme).GetMethod("Switch", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { dark });
                app.SetStatus("Sample data");
                ((RadioButton)Get("navDashboard")).IsChecked = true;
                Call("ShowDashboard", false); Save("dashboard", 1520, 940);
                if (!dark) Save("dashboard-laptop", 1024, 640);
                audit.Section = "Overview"; Call("ShowAudit"); Save("health", 1520, 940);
                audit.Section = "Findings"; Call("RenderAudit"); Save("findings", 1520, 940);
                audit.Section = "Compliance"; Call("RenderAudit"); Save("compliance", 1520, 940);
                Call("ShowNet", "DNS", false); Save("dns", 1520, 940);
                Call("ShowNet", "Reports", false); Save("reports", 1520, 940);
                foreach (string page in new string[] { ActivityView.Overview, ActivityView.SignIns, ActivityView.Failures, ActivityView.OldProtocols, ActivityView.Lockouts, ActivityView.Sensitive, ActivityView.AllChanges, ActivityView.Coverage })
                {
                    ActivityState st = Activity(24 * 7);
                    st.Section = page;
                    Set("activity", st);
                    Call("ShowNet", "Activity", false); Save("activity-" + page.ToLowerInvariant().Replace(' ', '-'), 1520, 940);
                    if (!dark && (page == ActivityView.Overview || page == ActivityView.SignIns)) Save("activity-" + page.ToLowerInvariant() + "-laptop", 1024, 640);
                }
                foreach (string page in new string[] { InsightsView.Passwords, InsightsView.Admins, InsightsView.Policy, InsightsView.Map })
                {
                    InsightsState st = Insights();
                    st.Section = page;
                    Set("insights", st);
                    string name = "insights-" + page.ToLowerInvariant().Replace(' ', '-');
                    Call("ShowNet", "Insights", false); Save(name, 1520, page == InsightsView.Map ? 940 : 1300);
                    if (!dark) Save(name + "-laptop", 1024, 640);
                }
                OneReport(); Save("report-users", 1520, 940);
                Call("SetSide", true);
                typeof(CloudPage).GetMethod("ShowSample", Any).Invoke(Get("cloud"), null);
                WaitForSample();
                if (!dark) { Call("SetSidebarCollapsed", true); Save("m365-narrow-sidebar", 1024, 640); Call("SetSidebarCollapsed", false); }
                Save("m365", 1520, 940);
                object cloudView = typeof(CloudPage).GetField("view", Any).GetValue(Get("cloud"));
                SectionPage cloudPage = (SectionPage)typeof(CloudView).GetField("page", Any).GetValue(cloudView);
                cloudPage.Show("Overview"); Save("m365-overview", 1520, 2100);
                foreach (string s in CloudInsights.Sections) { cloudPage.Show(s); Save("m365-" + s.ToLowerInvariant().Replace(' ', '-'), 1520, 1700); }
                foreach (string s in CloudView.Sections)
                    if (Array.IndexOf(CloudInsights.Sections, s) < 0 && s != "Overview" && s != CloudReportsView.Section) { cloudPage.Show(s); Save("m365-" + s.ToLowerInvariant().Replace(' ', '-'), 1520, 1700); }
                cloudPage.Show("Exchange"); Save("m365-dashboard", 1520, 1180);
                if (!dark) { cloudPage.Show("Entra ID"); Save("m365-entra-laptop", 1024, 640); }
                // what a click opens: a part of a chart, a finding, and all of them
                CloudDash dash = (CloudDash)typeof(CloudView).GetField("dash", Any).GetValue(cloudView);
                cloudPage.Show("Entra ID");
                dash.OpenList(ADDoctor.Cloud.CloudDashboards.Make((ADDoctor.Cloud.CloudData)typeof(CloudView).GetField("d", Any).GetValue(cloudView), "Entra ID").Charts[0].Slices[1].Pick); Save("m365-click-chart", 1520, 940);
                cloudPage.Show("Exchange"); dash.OpenFinding("*"); Save("m365-click-findings", 1520, 940);
                cloudPage.Show(CloudReportsView.Section); Save("m365-reports", 1520, 1700);
                object cloudReports = typeof(CloudView).GetField("reports", Any).GetValue(cloudView);
                foreach (string id in new string[] { "users", "mfa", "groups", "lic-assigned", "audit" })
                {
                    typeof(CloudReportsView).GetMethod("Open", Any).Invoke(cloudReports, new object[] { id });
                    Save("m365-report-" + id, 1520, 940);
                }
                typeof(CloudView).GetMethod("Open", Any).Invoke(cloudView, new object[] { "user", "grady.archie@contoso.com" });
                Save("m365-one-user", 1520, 2200);
                Call("SetSide", false);
                ((RadioButton)Get("navUsers")).IsChecked = true;
                Call("LeaveDashboard");
                ObjectDetails u = User();
                Call("ShowResults", Users(), "All users");
                Call("ShowDetails", u); Save("user", 1520, 940);
                if (!dark)
                {
                    Call("SetResultsWidth", 290.0);   // what a window this small gets
                    Save("user-laptop", 1024, 640);
                }
                ((RadioButton)Get("navComputers")).IsChecked = true;
                Call("ShowResults", Computers(), "All computers");
                Call("ShowDetails", Computer()); Save("computer", 1700, 1050);
                Set("current", null);
                Call("ShowResultsColumn", false);
                // the page takes a recent scan from memory instead of asking the domain
                typeof(DelegationAnalyzer).GetField("cacheConn", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, c);
                typeof(DelegationAnalyzer).GetField("cacheStd", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, Delegations());
                ((RadioButton)Get("navComputers")).IsChecked = false;
                ((RadioButton)Get("navDelegation")).IsChecked = true;
                Call("ShowDelegation"); WaitForSample(); Save("delegation", 1520, 940);
                ((RadioButton)Get("navDelegation")).IsChecked = false;
                Call("LeaveDashboard");
            }
            ReadInBackground();
            Console.WriteLine(failures == 0 ? "All pages were drawn." : failures + " page(s) failed.");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>The first-start question, and Microsoft 365 with its sections in the sidebar. Restores the hybrid menu.</summary>
        static void SaveModelPages()
        {
            foreach (bool dark in new bool[] { false, true })
            {
                theme = dark ? "dark" : "light";
                typeof(Theme).GetMethod("Switch", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { dark });
                Call("AskModel"); Save("first-start", 1520, 940);
                if (!dark) Save("first-start-laptop", 1024, 640);
                ((Panel)ui).Children.Remove((UIElement)Get("question"));
                Set("question", null);
                foreach (UIElement e in ((Panel)ui).Children) e.Visibility = Visibility.Visible;

                Set("model", AppModel.Cloud); Call("ApplyModel");
                Call("ShowNet", "M365", false); Save("cloud-setup", 1520, 940);
                // with saved tenants: the list, and the switch at the top of the results (in memory only, the settings of this PC stay as they are)
                object cloudTenants = Get("cloud");
                FieldInfo saved = typeof(CloudPage).GetField("tenants", Any);
                object before = saved.GetValue(cloudTenants);
                const string appId = "1b2c3d4e-0000-0000-0000-000000000000";
                saved.SetValue(cloudTenants, new System.Collections.Generic.List<ADDoctor.Cloud.SavedTenant> {
                    new ADDoctor.Cloud.SavedTenant { Name = "Contoso", Tenant = "contoso.com", ClientId = appId },
                    new ADDoctor.Cloud.SavedTenant { Name = "Fabrikam", Tenant = "fabrikam.com", ClientId = appId },
                    new ADDoctor.Cloud.SavedTenant { Name = "Northwind Traders Europe", Tenant = "northwindtraders.onmicrosoft.com", ClientId = appId } });
                ((CloudPage)cloudTenants).Render(); Save("cloud-tenants", 1520, 940);
                if (!dark) Save("cloud-tenants-laptop", 1024, 640);
                typeof(CloudPage).GetMethod("ShowSample", Any).Invoke(cloudTenants, null);
                WaitForSample(); Save("cloud-tenant-switch", 1520, 940);
                if (!dark) Save("cloud-tenant-switch-laptop", 1024, 640);
                typeof(CloudPage).GetField("managing", Any).SetValue(cloudTenants, true);
                ((CloudPage)cloudTenants).Render(); Save("cloud-tenants-manage", 1520, 940);
                typeof(CloudPage).GetMethod("SignOut", Any).Invoke(cloudTenants, null);
                saved.SetValue(cloudTenants, before); ((CloudPage)cloudTenants).Render();
                typeof(CloudPage).GetMethod("ShowSample", Any).Invoke(Get("cloud"), null);
                WaitForSample();
                Save("cloud-overview", 1520, 940);
                if (!dark) Save("cloud-overview-laptop", 1024, 640);
                foreach (string s in CloudView.Sections) { Call("OpenCloud", s); Save("cloud-" + s.ToLowerInvariant().Replace(' ', '-'), 1520, 940); }
                typeof(CloudPage).GetMethod("SignOut", Any).Invoke(Get("cloud"), null);

                Set("model", AppModel.OnPrem); Call("ApplyModel");
                ((RadioButton)Get("navDashboard")).IsChecked = true;
                Call("ShowDashboard", false); Save("onprem-dashboard", 1520, 940);
                Set("model", AppModel.Hybrid); Call("ApplyModel");
            }
        }

        /// <summary>While a very large site is read, the menu and the other pages work, the open site grows, and nothing arrives after signing out.</summary>
        static void ReadInBackground()
        {
            theme = "light";
            typeof(Theme).GetMethod("Switch", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { false });
            Call("SetSide", true);
            object cloud = Get("cloud");
            Action<string, object> put = (f, v) => typeof(CloudPage).GetField(f, Any).SetValue(cloud, v);
            Func<string, object> field = f => typeof(CloudPage).GetField(f, Any).GetValue(cloud);
            typeof(CloudPage).GetMethod("ShowSample", Any).Invoke(cloud, null);
            WaitForSample();
            // the sample, as if it were a real tenant with one more site
            ADDoctor.Cloud.CloudData d = (ADDoctor.Cloud.CloudData)field("data");
            ADDoctor.Cloud.CloudSite site = new ADDoctor.Cloud.CloudSite { Id = ADDoctor.Cloud.BigSite.Id, Name = "Archive" };
            d.Sample = false; d.Sites.Add(site);
            ADDoctor.Cloud.BigSite big = new ADDoctor.Cloud.BigSite { Delay = 30 };
            put("session", System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ADDoctor.Cloud.CloudSession)));
            put("connect", new Func<ADDoctor.Cloud.CloudSession, CancellationToken, ADDoctor.Cloud.IGraph>((s, ct) => big));
            Call("OpenCloud", CloudAccessView.Sites);
            typeof(CloudPage).GetMethod("Render").Invoke(cloud, null);
            Pump(100);

            object access = typeof(CloudView).GetField("access", Any).GetValue(field("view"));
            typeof(CloudAccessView).GetField("site", Any).SetValue(access, site.Id);   // what a double-click on the site does
            MethodInfo read = typeof(CloudPage).GetMethod("ReadSites", Any);
            Func<ADDoctor.Cloud.SiteAccess> got = delegate { ADDoctor.Cloud.SiteAccess a; return d.SiteAccess.TryGetValue(site.Id, out a) ? a : null; };
            Action<bool> start = on => read.Invoke(cloud, new object[] { new List<ADDoctor.Cloud.CloudSite> { site }, on });
            start(false);
            Until(() => got() != null, 20);
            Must(Shows("Who can open the libraries") && Shows("Archive Owners"), "the libraries show before the files are read");
            Pump(5000);
            int early = got().Permissions.Count;
            Must(early > 2 && got().More && Shows("Scan 0.pdf"), "shared files show while the read goes on: " + early);
            Save("m365-large-site-reading", 1520, 940);
            foreach (string s in new string[] { "Detailed reports", "Exchange", "Findings", "Overview" })
            {
                Call("OpenCloud", s); Pump(150);
                Must(((CloudPage)cloud).Section == s && Shows("Reading site access") && !Shows("Who can open the libraries"), "the menu opens " + s + " during the read");
                if (s == "Detailed reports") Must(Shows("Find a report") || Shows("Shared files and folders"), "the reports are on the page");
                if (s == "Exchange") Save("m365-menu-while-reading", 1520, 940);
            }
            Call("OpenCloud", CloudAccessView.Sites); Pump(200);
            Must(Shows("Scan 0.pdf"), "coming back shows the site");
            Longest = 0;
            Pump(4000);
            Must(Longest < 700, "the window answers while the site is read; longest wait " + Longest + " ms");

            object job = field("job");
            ((CancellationTokenSource)job.GetType().GetField("Cancel").GetValue(job)).Cancel();
            Until(() => field("job") == null, 20); Pump(500);
            Must(got().More && got().Permissions.Count >= early && Shows("This list is not complete") && Shows("Continue"), "a cancelled read stays, with a button to go on");
            Save("m365-large-site-stopped", 1520, 940);

            // go on, and end on another page
            big.Delay = 0;
            Call("OpenCloud", "Teams");
            start(true);
            Until(() => !got().More && Shows("Site access is read"), 120);
            Must(((CloudPage)cloud).Section == "Teams" && got().Items == big.Files && got().Permissions.Count == big.SharedFiles + 2, "the rest was read without leaving the page: " + got().Permissions.Count);
            Save("m365-read-finished", 1520, 940);
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            Call("OpenCloud", CloudAccessView.Sites); Pump(1);
            Must(w.ElapsedMilliseconds < 3000 && Shows("Scan 0.pdf") && !Shows("not complete"), "the complete site opens in " + w.ElapsedMilliseconds + " ms");
            Save("m365-large-site", 1520, 940);

            // switching to another tenant during a read: nothing of the first one may arrive or stay
            big.Delay = 30;
            start(false);
            Pump(1500);
            put("save", new Action<string, string>(delegate { }));   // in memory only
            put("connect", new Func<ADDoctor.Cloud.CloudSession, CancellationToken, ADDoctor.Cloud.IGraph>((s, ct) => { throw new InvalidOperationException("Fabrikam does not answer"); }));
            object tenants = field("tenants"), session = field("session");
            ADDoctor.Cloud.SavedTenant other = new ADDoctor.Cloud.SavedTenant { Name = "Fabrikam", Tenant = "fabrikam.com", ClientId = "1b2c3d4e-0000-0000-0000-000000000000" };
            typeof(CloudPage).GetMethod("Opened", Any).Invoke(cloud, new object[] { other, System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ADDoctor.Cloud.CloudSession)) });
            int then = d.SiteAccess[site.Id].Permissions.Count;
            Pump(3000);
            Must(field("data") == null && field("job") == null && field("view") == null && field("current") == other && d.SiteAccess[site.Id].Permissions.Count == then
                && !Shows("Reading site access") && !Shows("Archive") && Shows("Fabrikam does not answer"), "switching tenants ends the read and drops the first tenant");
            put("tenants", tenants); put("current", null); put("error", null); put("session", session); put("data", d);
            put("connect", new Func<ADDoctor.Cloud.CloudSession, CancellationToken, ADDoctor.Cloud.IGraph>((s, ct) => big));
            typeof(CloudPage).GetMethod("Render").Invoke(cloud, null);

            // signing out during a read: nothing of it may arrive afterwards
            big.Delay = 30;
            start(false);
            Pump(1500);
            typeof(CloudPage).GetMethod("SignOut", Any).Invoke(cloud, null);
            int before = d.SiteAccess[site.Id].Permissions.Count;
            Pump(3000);
            Must(field("data") == null && field("job") == null && !Shows("Reading site access") && d.SiteAccess[site.Id].Permissions.Count == before && Shows("Set up once per tenant"), "signing out ends the read");
            Call("SetSide", false);
        }

        static long Longest;

        /// <summary>Lets the page work for a while and measures the longest time it didn't answer.</summary>
        static void Pump(int ms)
        {
            System.Diagnostics.Stopwatch all = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                System.Diagnostics.Stopwatch one = System.Diagnostics.Stopwatch.StartNew();
                host.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.ApplicationIdle);
                Longest = Math.Max(Longest, one.ElapsedMilliseconds);
                Thread.Sleep(10);
            }
            while (all.ElapsedMilliseconds < ms);
        }

        static void Until(Func<bool> done, int seconds)
        {
            for (int i = 0; i < seconds * 10 && !done(); i++) Pump(100);
        }

        static void Must(bool ok, string what)
        {
            if (!ok) failures++;
            Console.WriteLine((ok ? "OK      " : "FAILED  ") + what);
        }

        static bool Shows(string text) { return Has(ui, text); }
        static bool Has(DependencyObject o, string text)
        {
            UIElement e = o as UIElement;
            if (e != null && !e.IsVisible) return false;
            TextBlock t = o as TextBlock;
            if (t != null && t.Text.Contains(text)) return true;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Has(VisualTreeHelper.GetChild(o, i), text)) return true;
            return false;
        }

        /// <summary>The sample tenant is read in the background.</summary>
        static void WaitForSample()
        {
            for (int i = 0; i < 40; i++) { Thread.Sleep(50); host.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.ApplicationIdle); }
        }

        // ------------------------------------------------------------ helpers

        const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        static object Get(string field) { return typeof(MainWindow).GetField(field, Any).GetValue(app); }
        static void Set(string field, object value) { typeof(MainWindow).GetField(field, Any).SetValue(app, value); }
        static void Call(string method, params object[] args) { typeof(MainWindow).GetMethod(method, Any).Invoke(app, args); }

        static void Save(string name, int width, int height)
        {
            ui.Width = width; ui.Height = height;
            for (int i = 0; i < 3; i++) host.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.ApplicationIdle);
            string bad = Broken(ui);
            if (bad != null) { failures++; Console.WriteLine("FAILED  " + name + " (" + theme + "): " + bad); }
            DrawingVisual v = new DrawingVisual();
            using (DrawingContext g = v.RenderOpen())
            {
                g.DrawRectangle(Theme.B("Bg"), null, new Rect(0, 0, width, height));
                g.DrawRectangle(new VisualBrush(ui) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, ui.ActualWidth, ui.ActualHeight));
            }
            const double scale = 1.25;
            RenderTargetBitmap r = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            r.Render(v);
            JpegBitmapEncoder e = new JpegBitmapEncoder();
            e.QualityLevel = 88;
            e.Frames.Add(BitmapFrame.Create(r));
            using (FileStream f = File.Create(Path.Combine(folder, name + "-" + theme + ".jpg"))) e.Save(f);
            if (bad == null) Console.WriteLine("OK      " + name + " (" + theme + ")");
        }

        /// <summary>The text of the app's own "could not draw this" messages, if one is on the page.</summary>
        static string Broken(DependencyObject o)
        {
            TextBlock t = o as TextBlock;
            if (t != null && (t.Text.Contains("failed to render") || t.Text.Contains("failed to load"))) return t.Text;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                string s = Broken(VisualTreeHelper.GetChild(o, i));
                if (s != null) return s;
            }
            return null;
        }

        // ------------------------------------------------------------ sample data

        const string Dn = "DC=corp,DC=contoso,DC=com";

        static AdConnection Connection()
        {
            AdConnection c = new AdConnection();
            c.DomainDn = Dn; c.DomainDns = "corp.contoso.com"; c.NetbiosName = "CORP";
            c.ConnectedDc = "DC01.corp.contoso.com"; c.PdcName = c.ConnectedDc;
            c.Policy.MaxPwdAge = TimeSpan.FromDays(90); c.Policy.MinPwdLength = 12; c.Policy.PwdHistory = 24;
            c.Policy.LockoutThreshold = 10; c.Policy.LockoutDuration = TimeSpan.FromMinutes(15); c.Policy.ObservationWindow = TimeSpan.FromMinutes(15);
            foreach (string n in new string[] { "DC01", "DC02", "DC03" })
                c.Dcs.Add(new DcInfo { Name = n + ".corp.contoso.com", Site = n == "DC03" ? "Pune" : "Hyderabad", IsPdc = n == "DC01", ComputerDn = "CN=" + n + ",OU=Domain Controllers," + Dn });
            return c;
        }

        static readonly string[] People = { "Aarav Menon", "Ananya Rao", "Benjamin Carter", "Camila Nelson", "Daniel Evans", "Divya Iyer", "Emily Walker", "Farah Khan",
            "Grace Lin", "Harish Kumar", "Isaac Owens", "Jia Wei", "Karan Shah", "Leila Haddad", "Megan Bowen", "Nikhil Verma", "Olivia Stone", "Priya Nair", "svc-backup", "svc-sql" };

        static List<SearchHit> Users()
        {
            List<SearchHit> l = new List<SearchHit>();
            for (int i = 0; i < People.Length; i++)
                l.Add(new SearchHit { Kind = AdObjectKind.User, Name = People[i], SamAccountName = People[i].ToLowerInvariant().Replace(' ', '.'),
                    DistinguishedName = "CN=" + People[i] + ",OU=" + (i % 3 == 0 ? "Finance" : i % 3 == 1 ? "Sales" : "Engineering") + "," + Dn, Disabled = i == 4 || i == 11, Extra = i == 1 || i == 7 ? "LOCKED" : null });
            return l;
        }

        static void Fill(DashboardData d, string key, string title, int count)
        {
            List<SearchHit> l = d.List(key, title), from = Users();
            for (int i = 0; i < count; i++) l.Add(from[i % from.Count]);
        }

        static DashboardData Dashboard()
        {
            DashboardData d = new DashboardData();
            d.Duration = TimeSpan.FromSeconds(3.4);
            d.Users = 1284; d.Computers = 946; d.Groups = 312; d.Gpos = 47; d.LockedNow = 2; d.PwdExpired = 14; d.DcOnline = 3;
            d.UserStatus.Add(new DashItem("Active", 1071, DashboardService.Green, "users.active"));
            d.UserStatus.Add(new DashItem("Inactive 90d+", 88, DashboardService.Amber, "users.inactive"));
            d.UserStatus.Add(new DashItem("Locked out", 2, DashboardService.Red, "users.locked"));
            d.UserStatus.Add(new DashItem("Disabled", 123, DashboardService.Gray, "users.disabled"));
            d.PasswordHealth.Add(new DashItem("Valid", 1012, DashboardService.Green, "pwd.ok"));
            d.PasswordHealth.Add(new DashItem("Expiring 14d", 61, DashboardService.Amber, "pwd.expiring"));
            d.PasswordHealth.Add(new DashItem("Expired", 14, DashboardService.Red, "pwd.expired"));
            d.PasswordHealth.Add(new DashItem("Must change", 9, DashboardService.Purple, "pwd.mustchange"));
            d.PasswordHealth.Add(new DashItem("Never expires", 65, DashboardService.Slate, "pwd.never"));
            d.ComputerStatus.Add(new DashItem("Active", 861, DashboardService.Green, "comp.active"));
            d.ComputerStatus.Add(new DashItem("Stale 90d+", 52, DashboardService.Amber, "comp.stale"));
            d.ComputerStatus.Add(new DashItem("Disabled", 33, DashboardService.Gray, "comp.disabled"));
            d.GpoHealth.Add(new DashItem("Healthy", 38, DashboardService.Green, "gpo.healthy"));
            d.GpoHealth.Add(new DashItem("Version mismatch", 0, DashboardService.Red, "gpo.mismatch"));
            d.GpoHealth.Add(new DashItem("Unlinked", 6, DashboardService.Amber, "gpo.unlinked"));
            d.GpoHealth.Add(new DashItem("Empty", 3, DashboardService.Slate, "gpo.empty"));
            d.GroupTypes.Add(new DashItem("Security", 218, DashboardService.Blue, "grp.security"));
            d.GroupTypes.Add(new DashItem("Distribution", 57, DashboardService.Teal, "grp.distribution"));
            d.GroupTypes.Add(new DashItem("Empty", 37, DashboardService.Amber, "grp.empty"));
            d.BitLocker.Add(new DashItem("Key in AD", 702, DashboardService.Green, "bl.has"));
            d.BitLocker.Add(new DashItem("No key in AD", 96, DashboardService.Red, "bl.none"));
            foreach (string[] o in new string[][] { new string[] { "Windows 11 Enterprise", "512" }, new string[] { "Windows 10 Enterprise", "286" },
                new string[] { "Windows Server 2022 Standard", "84" }, new string[] { "Windows Server 2019 Standard", "49" }, new string[] { "Windows Server 2025 Datacenter", "15" } })
                d.OsBreakdown.Add(new DashItem(o[0], int.Parse(o[1]), DashboardService.Blue, "os." + o[0]));
            d.Privileged.Add(new DashItem("Domain Admins", 6, DashboardService.Red, "priv.domainadmins"));
            d.Privileged.Add(new DashItem("Enterprise Admins", 2, DashboardService.Red, "priv.ea"));
            d.Privileged.Add(new DashItem("Administrators", 11, DashboardService.Orange, "priv.admins"));
            d.Privileged.Add(new DashItem("Backup Operators", 3, DashboardService.Orange, "priv.backup"));
            Attention(d, "Locked-out users", 2, Severity.Critical, "users.locked");
            Attention(d, "Expired passwords", 14, Severity.Critical, "pwd.expired");
            Attention(d, "Workstations without BitLocker key", 96, Severity.Warning, "bl.none");
            Attention(d, "Stale computers", 52, Severity.Warning, "comp.stale");
            Attention(d, "Inactive users", 88, Severity.Warning, "users.inactive");
            Attention(d, "Empty groups", 37, Severity.Info, "grp.empty");
            int ms = 2;
            foreach (DcInfo i in Connection().Dcs)
                d.Dcs.Add(new DcStatus { Name = i.Name, Site = i.Site, IsPdc = i.IsPdc, Online = true, LatencyMs = ms += 3, ComputerDn = i.ComputerDn, Ip = "10.20.0." + (10 + ms) });
            for (int i = 0; i < 5; i++)
                d.Lockouts.Add(new EventItem { Time = DateTime.Now.AddMinutes(-37 * (i + 1)), Target = i % 2 == 0 ? "ananya.rao" : "farah.khan", Source = i % 2 == 0 ? "LAP-0212" : "MAIL-GW", Dc = "DC01", EventId = 4740 });
            Fill(d, "users.disabled", "Disabled users", 123); Fill(d, "pwd.never", "Password never expires", 65); Fill(d, "pwd.mustchange", "Must change password", 9);
            Fill(d, "users.admincount", "Admin-protected users", 18); Fill(d, "comp.disabled", "Disabled computers", 33); Fill(d, "grp.privileged", "Privileged groups", 13);
            return d;
        }

        static void Attention(DashboardData d, string label, int count, Severity s, string key)
        {
            d.Attention.Add(new DashItem(label, count, DashboardService.Red, key) { Severity = s });
            Fill(d, key, label, count);
        }

        static AuditResult Audit()
        {
            DateTime now = DateTime.Now;
            DomainAudit.AuditData a = new DomainAudit.AuditData();
            a.Meta.Domain = "corp.contoso.com"; a.Meta.NetBIOS = "CORP"; a.Meta.GeneratedOn = now; a.Meta.Collector = "CORP\\admin on ADMIN-PC";
            a.Domain.Name = "corp.contoso.com"; a.Domain.NetBIOS = "CORP"; a.Domain.DomainMode = a.Domain.ForestMode = "Windows2016"; a.Domain.DCCount = 3;
            a.Domain.Users = 1284; a.Domain.EnabledUsers = 1161; a.Domain.Computers = 946; a.Domain.EnabledComputers = 913; a.Domain.MachineAccountQuota = 10; a.Domain.RecycleBin = true;
            a.Domain.FSMO.PDC = a.Domain.FSMO.RID = a.Domain.FSMO.Infrastructure = a.Domain.FSMO.Schema = a.Domain.FSMO.Naming = "DC01";
            foreach (string n in new string[] { "DC01", "DC02", "DC03" })
            {
                DomainAudit.DcInfo d = new DomainAudit.DcInfo { Name = n, HostName = n + ".corp.contoso.com", IP = "10.20.0.1" + n[3], Site = n == "DC03" ? "Pune" : "Hyderabad", OS = "Windows Server 2022",
                    IsGC = true, Reachable = true, RemoteCollected = true, LdapCollected = true, BackupCollected = true, LdapSigning = 2, ChannelBinding = n == "DC03" ? 0 : 2, SMB1 = false, LastBackup = now.AddDays(n == "DC03" ? -12 : -1) };
                foreach (string s in new string[] { "NTDS", "DNS", "KDC", "Netlogon", "DFSR" }) d.Services[s] = "Running";
                d.Services["Spooler"] = n == "DC02" ? "Running" : "Stopped";
                a.DCs.Add(d);
            }
            a.Replication.Add(new DomainAudit.ReplLink { Server = "DC01", Partner = "DC02", Partition = Dn, LastSuccess = now.AddMinutes(-6) });
            DomainAudit.PrivGroup g = new DomainAudit.PrivGroup { Name = "Domain Admins", Count = 6 };
            foreach (string s in new string[] { "administrator", "karan.shah", "grace.lin", "svc-backup", "nikhil.verma", "isaac.owens" })
                g.Members.Add(new DomainAudit.PrivMember { Sam = s, Enabled = true, PwdLastSet = now.AddDays(-140), PwdNeverExpires = s == "svc-backup", HasSPN = s == "svc-backup", LastLogon = now.AddDays(-1) });
            a.Privileged.Groups.Add(g);
            a.Privileged.KrbtgtPwdLastSet = now.AddDays(-412);
            a.Users.Total = 1284; a.Users.Enabled = 1161;
            a.Users.Stale.Add(new DomainAudit.StaleUser { Sam = "jia.wei", LastLogon = now.AddDays(-230) });
            a.Users.PwdNeverExpires.AddRange(new string[] { "svc-sql", "svc-backup", "leila.haddad" });
            a.Users.Kerberoastable.Add(new DomainAudit.SpnUser { Sam = "svc-backup", SPN = "BackupSvc/bkp01", Privileged = true });
            a.Computers.Total = 946; a.Computers.Enabled = 913;
            a.Computers.UnconstrainedDelegation.Add("PRINT01");
            a.GPO = new DomainAudit.GpoInfo { Total = 47, Linked = 41, SysvolOk = true, SysvolDFSR = true };
            a.GPO.Unlinked.Add(new DomainAudit.GpoRef { Name = "Old proxy settings", Modified = now.AddYears(-2) });
            a.Security.PasswordPolicy = new DomainAudit.PasswordPolicyInfo { MinLength = 12, MaxAgeDays = 90, History = 24, Complexity = true, LockoutThreshold = 10 };
            a.Security.FGPPCount = 1; a.Security.LapsWindows = true; a.Security.LapsEligible = 900; a.Security.LapsCovered = 720;
            a.Sites.Add(new DomainAudit.SiteInfo { Name = "Hyderabad", Subnets = 6, DCs = 2 });
            a.Sites.Add(new DomainAudit.SiteInfo { Name = "Pune", Subnets = 2, DCs = 1 });

            AuditResult r = new AuditResult();
            r.Domain = "corp.contoso.com"; r.Data = a; r.Options = new DomainAudit.AuditOptions();
            r.Started = now.AddSeconds(-74); r.Finished = now;
            r.Findings = DomainAudit.Analyzer.Analyze(a, r.Options);
            r.Dns = Dns(); r.Dhcp = new DhcpData();
            r.PreviousTotal = r.Findings.Count + 4; r.PreviousRun = now.AddDays(-7);
            for (int i = 5; i >= 0; i--)
                r.History.Add(new RunStat { Run = now.AddDays(-7 * i).ToUniversalTime(), Critical = i / 2, High = r.Count("High") + i / 2, Medium = r.Count("Medium") + i, Low = r.Count("Low") });
            return r;
        }

        static AdRow Row(params object[] pairs)
        {
            AdRow r = new AdRow();
            for (int i = 0; i < pairs.Length; i += 2) r.Props[(string)pairs[i]] = new List<object> { pairs[i + 1] };
            return r;
        }

        /// <summary>The list of all users, with its chart and the OU filter.</summary>
        static void OneReport()
        {
            Report r = ReportService.All.Find(x => x.Id == "users-all");
            Random rnd = new Random(5);
            string[] depts = { "Finance", "Sales", "Sales", "Engineering", "Engineering", "Engineering", "Support" };
            ReportResult res = new ReportResult();
            for (int i = 0; i < 120; i++)
            {
                string who = People[i % People.Length] + (i < People.Length ? "" : " " + (i / People.Length + 1)), dept = depts[rnd.Next(depts.Length)];
                string[] c = new string[r.Columns.Length];
                for (int k = 0; k < c.Length; k++)
                {
                    string h = r.Headers[k];
                    c[k] = k == 0 ? who : h == "Logon name" ? who.ToLowerInvariant().Replace(' ', '.') : h == "Status" ? (i % 11 == 4 ? "Disabled" : i % 17 == 1 ? "Locked" : "Enabled") : h == "Department" ? dept : h == "Manager" ? People[rnd.Next(6)] :
                        h == "Title" ? "Engineer" : h == "Account expires" ? "Never" : h == "Location" ? "corp.contoso.com/" + dept : h.Contains("sign-in") || h.Contains("set") || h.Contains("Created") ? DateTime.Now.AddDays(-rnd.Next(300)).ToString("yyyy-MM-dd HH:mm") : "";
                }
                res.Rows.Add(new ReportRow { Cells = c, Dn = "CN=" + who + ",OU=" + dept + "," + Dn });
            }
            ReportsState st = new ReportsState { Section = r.Category, OpenId = r.Id };
            st.Results[r.Id] = res;
            Set("reports", st);
            Call("ShowNet", "Reports", false);
        }

        static InsightsState Insights()
        {
            Random rnd = new Random(3);
            ReportContext x = new ReportContext { Now = DateTime.Now, MaxPwdAge = TimeSpan.FromDays(90) };
            Func<string, int, double, AdRow> user = (n, uac, age) => Row("name", n, "sAMAccountName", n.ToLowerInvariant().Replace(' ', '.'), "distinguishedName", "CN=" + n + ",OU=Sales," + Dn, "userAccountControl", uac,
                "pwdLastSet", age < 0 ? 0L : x.Now.AddDays(-age).ToFileTimeUtc(), "lastLogonTimestamp", x.Now.AddDays(-rnd.Next(age > 300 ? 200 : 20)).ToFileTimeUtc());
            List<AdRow> rows = new List<AdRow>();
            for (int i = 0; i < 900; i++) rows.Add(user(People[i % People.Length] + (i < People.Length ? "" : " " + (i / People.Length + 1)), i % 19 == 0 ? 0x10200 : i % 23 == 0 ? 514 : i % 151 == 0 ? 0x220 : 512, i % 61 == 0 ? -1 : i % 19 == 0 ? 100 + rnd.Next(900) : rnd.NextDouble() * 93));
            InsightsState st = new InsightsState { Passwords = InsightService.Passwords(rows, x) };

            AdminInsight a = new AdminInsight();
            string[] names = { "Domain Admins", "Enterprise Admins", "Schema Admins", "Administrators", "Account Operators", "Server Operators", "Backup Operators" };
            Dictionary<string, AdRow> users = new Dictionary<string, AdRow>();
            Dictionary<string, List<string>> via = new Dictionary<string, List<string>>();
            for (int i = 0; i < 14; i++)
            {
                AdRow r = user(People[i + 6], i == 3 ? 514 : i == 12 || i == 13 ? 0x10200 : i == 5 ? 0x400200 : 512, i == 13 ? 1430 : i == 12 ? 610 : 12 + 9 * i);
                if (i > 11) r.Props["servicePrincipalName"] = new List<object> { "MSSQLSvc/db01" };
                string dn = r.Str("distinguishedName");
                users[dn] = r;
                via[dn] = new List<string> { names[i % 2 == 0 ? 0 : i % names.Length] };
                if (i < 3) via[dn].Add("Enterprise Admins");
            }
            InsightService.Fill(a, new List<string>(names).ConvertAll(n => Row("name", n, "distinguishedName", "CN=" + n + ",CN=Users," + Dn)), users, via, x);
            for (int i = 0; i < 5; i++) a.Changes.Add(new ReportService.MemberChange { Group = names[i % 3 == 0 ? 0 : i], MemberDn = "CN=" + People[15 - i] + ",OU=Sales," + Dn, Added = i != 1 && i != 4, When = x.Now.AddDays(-2.3 - 13 * i), Dc = i == 2 ? "DC02" : "DC01" });
            st.Admins = a;

            PolicyInsight p = new PolicyInsight();
            AdRow d = Row("minPwdLength", 10, "pwdHistoryLength", 24, "maxPwdAge", -90 * TimeSpan.TicksPerDay, "minPwdAge", -TimeSpan.TicksPerDay, "pwdProperties", 1, "lockoutThreshold", 10, "lockoutDuration", -15 * TimeSpan.TicksPerMinute, "lockOutObservationWindow", -15 * TimeSpan.TicksPerMinute, "ms-DS-MachineAccountQuota", 10);
            List<ReplAttrMeta> meta = new List<ReplAttrMeta>();
            foreach (string s in d.Props.Keys) meta.Add(new ReplAttrMeta { Attribute = s, LastChange = x.Now.AddDays(s == "minPwdLength" ? -3 : -700), Version = s.StartsWith("ms-DS") ? 1 : 4, OriginatingDc = "DC01" });
            p.Settings = InsightService.Settings(d, meta);
            p.Before = x.Now.AddDays(-12);
            p.Changes.Add(new PolicyChange { Seen = p.Read, Name = "Minimum password length", Old = "12 characters", New = "10 characters" });
            p.Changes.Add(new PolicyChange { Seen = x.Now.AddDays(-80), Name = "Lock the account after", Old = "Never", New = "10 wrong passwords" });
            p.Fine = ReportService.PsoList(new List<AdRow> { Row("name", "Admins", "msDS-PasswordSettingsPrecedence", 10, "msDS-MinimumPasswordLength", 16, "msDS-PasswordHistoryLength", 24, "msDS-MaximumPasswordAge", -60 * TimeSpan.TicksPerDay, "msDS-PasswordComplexityEnabled", true, "msDS-LockoutThreshold", 5, "msDS-PSOAppliesTo", "CN=Domain Admins,CN=Users," + Dn) });

            List<GpoInfo> gpos = new List<GpoInfo>();
            string[] titles = { "Default Domain Policy", "Workstation baseline", "Server baseline", "Browser settings", "Drive maps", "BitLocker", "Old proxy settings", "Default Domain Controllers Policy" };
            for (int i = 0; i < titles.Length; i++) gpos.Add(new GpoInfo { Guid = "{" + i + "}", DisplayName = titles[i], DistinguishedName = "CN={" + i + "},CN=Policies,CN=System," + Dn, Changed = x.Now.AddDays(-4 - 9 * i), WmiFilterName = i == 5 ? "Laptops" : null, Flags = i == 4 ? 2 : 0 });
            Dictionary<string, GpoAnalyzer.LinkHolder> holders = new Dictionary<string, GpoAnalyzer.LinkHolder>(StringComparer.OrdinalIgnoreCase);
            Action<string, string, bool, int[]> link = delegate (string dn, string name, bool blocks, int[] which)
            {
                GpoAnalyzer.LinkHolder h = new GpoAnalyzer.LinkHolder { Dn = dn, Name = name, BlockInheritance = blocks };
                foreach (int i in which)
                {
                    GpoLink l = new GpoLink { GpoGuid = "{" + i + "}", GpoName = i < titles.Length ? titles[i] : "{" + i + "}", TargetDn = dn, TargetName = name, LinkEnabled = i != 6, Enforced = i == 1, LinkOrder = h.Links.Count + 1 };
                    h.Links.Add(l);
                    if (i < gpos.Count) gpos[i].Links.Add(l);
                }
                holders[dn] = h;
            };
            link(Dn, "corp.contoso.com", false, new[] { 0, 3 }); link("OU=Computers," + Dn, "Computers", false, new[] { 1 }); link("OU=Laptops,OU=Computers," + Dn, "Laptops", false, new[] { 5, 6 }); link("OU=Servers," + Dn, "Servers", true, new[] { 2 });
            link("OU=Sales," + Dn, "Sales", false, new[] { 4, 9 }); link("OU=Domain Controllers," + Dn, "Domain Controllers", false, new[] { 7 }); link("CN=Pune,CN=Sites,CN=Configuration," + Dn, "Site: Pune", false, new[] { 3 });
            foreach (AdRow r in rows) r.Props["objectClass"] = new List<object> { "user" };
            for (int i = 0; i < 700; i++) rows.Add(Row("distinguishedName", "CN=PC" + i + (i % 5 == 0 ? ",OU=Servers," : i % 2 == 0 ? ",OU=Laptops,OU=Computers," : ",OU=Desktops,OU=Computers,") + Dn, "objectClass", "computer"));
            st.Map = InsightService.Map(Dn, "corp.contoso.com", gpos, new[] { "OU=Computers," + Dn, "OU=Laptops,OU=Computers," + Dn, "OU=Desktops,OU=Computers," + Dn, "OU=Servers," + Dn, "OU=Sales," + Dn, "OU=Finance," + Dn, "OU=Engineering," + Dn, "OU=Domain Controllers," + Dn }, rows, holders);
            st.OpenNode = "OU=Laptops,OU=Computers," + Dn;
            p.Gpos = gpos.GetRange(0, 3);
            st.Policy = p;
            return st;
        }

        static ActivityState Activity(int hours)
        {
            DateTime now = DateTime.Now;
            ActivityData d = new ActivityData { Hours = hours, To = now, From = now.AddHours(-hours), Topics = ActivityRules.NewTopics() };
            Random rnd = new Random(7);
            foreach (string dc in new string[] { "DC01", "DC02", "DC03" })
            {
                d.Dcs.Add(dc); d.Read.Add(dc);
                d.Logs.Add(new ActivityLog { Dc = dc, Oldest = now.AddDays(dc == "DC03" ? -4.2 : -19), Records = 812345, Bytes = 512L << 20, MaxBytes = 1024L << 20, Mode = "Overwrites the oldest" });
                foreach (AuditTopic t in d.Topics) if (t.Name.IndexOf("Distribution") < 0 && !(dc == "DC03" && t.Name.StartsWith("Failed"))) t.SeenOn.Add(dc);
            }
            d.Notes.Add("The Security log of DC03 goes back only to " + now.AddDays(-4.2).ToString("yyyy-MM-dd HH:mm") + ". Anything older is gone. A larger log keeps more.");
            string[] from = { "LAP-0212", "MAIL-GW", "10.20.4.17", "10.20.7.88", "APP01" };
            for (int i = 0; i < 240; i++)
            {
                string reason = ActivityRules.Reasons[Math.Min(4, (int)(rnd.NextDouble() * rnd.NextDouble() * 6))];
                d.Failures.Add(new ActivityItem { Id = 4771, Time = now.AddHours(-hours * rnd.NextDouble()), Dc = "DC0" + rnd.Next(1, 4), What = i % 4 == 0 ? "NTLM" : "Kerberos", Reason = reason, Detail = reason == ActivityRules.WrongPassword ? "Bad password" : reason,
                    Target = reason == ActivityRules.UnknownUser ? "test" + rnd.Next(20) : People[(int)(People.Length * rnd.NextDouble() * rnd.NextDouble())].ToLowerInvariant().Replace(' ', '.'), Source = from[rnd.Next(from.Length)] });
            }
            d.Failures.Sort((a, b) => b.Time.CompareTo(a.Time));
            for (int i = 0; i < 9; i++)
                d.Lockouts.Add(new ActivityItem { Id = 4740, Time = now.AddHours(-hours * (i + 0.4) / 9), Dc = "DC01", Area = ActivityRules.Users, Target = i % 3 == 0 ? "farah.khan" : "ananya.rao", Source = i % 3 == 0 ? "MAIL-GW" : "LAP-0212", By = i % 2 == 0 ? "CORP\\helpdesk1" : "", Detail = i % 2 == 0 ? "Unlocked 2026-12-29 09:12" : "" });
            string[][] c = { new string[] { ActivityRules.Groups, ActivityRules.Added, "Domain Admins", "Nikhil Verma", "CORP\\karan.shah", "x" }, new string[] { ActivityRules.Users, "User created", "olivia.stone", "", "CORP\\helpdesk1", "" },
                new string[] { ActivityRules.Users, "Password reset", "daniel.evans", "", "CORP\\helpdesk1", "" }, new string[] { ActivityRules.OusGpos, "GPO changed", "Workstation baseline", "Settings edited", "CORP\\karan.shah", "" },
                new string[] { ActivityRules.Users, "User changed", "svc-sql", "No Kerberos pre-authentication: on", "CORP\\karan.shah", "x" }, new string[] { ActivityRules.Computers, "Computer created", "LAP-0344$", "", "CORP\\join-svc", "" },
                new string[] { ActivityRules.Policy, "Password policy changed", "corp.contoso.com", "Lockout after 10", "CORP\\administrator", "x" }, new string[] { ActivityRules.OusGpos, "OU moved", "Contractors", "From Sales to the domain root", "CORP\\karan.shah", "" },
                new string[] { ActivityRules.Permissions, "Permissions changed", "Finance", "OU", "CORP\\administrator", "" }, new string[] { ActivityRules.Groups, ActivityRules.Removed, "CRM Users", "Jia Wei", "CORP\\helpdesk2", "" } };
            for (int i = 0; i < 64; i++)
            {
                string[] x = c[i < 10 ? i : rnd.Next(c.Length)];
                d.Changes.Add(new ActivityItem { Id = x[1] == "User created" ? 4720 : x[1] == "Password reset" ? 4724 : 1, Time = now.AddHours(-hours * (i + rnd.NextDouble()) / 64), Dc = "DC01", Area = x[0], What = x[1], Target = x[2], Detail = x[3], By = x[4], Admin = x[5] == "x" });
            }
            SignInData s = new SignInData { Hours = hours, To = now, From = d.From };
            for (int i = 0; i < 1800; i++)
            {
                DateTime t = now.Date.AddDays(-rnd.Next(hours / 24)).AddHours(8 + 10 * rnd.NextDouble());
                RawEvent r = new RawEvent { Id = i % 9 == 0 ? 4776 : 4768, Time = t > now ? now : t, Dc = "DC01" };
                r.Data["TargetUserName"] = People[rnd.Next(People.Length)].ToLowerInvariant().Replace(' ', '.');
                r.Data["TicketEncryptionType"] = r.Data["TargetUserName"] == "svc-sql" ? "0x17" : "0x12";
                r.Data["IpAddress"] = "::ffff:10.20.4." + (10 + rnd.Next(5)); r.Data["Workstation"] = "APP0" + rnd.Next(1, 3);
                ActivityRules.AddSignIn(s, r);
            }
            ActivityState st = new ActivityState { Hours = hours };
            st.Data[hours] = d; st.SignIns[hours] = s;
            return st;
        }

        static DnsData Dns()
        {
            DnsData d = new DnsData();
            d.Domain = "corp.contoso.com"; d.Collected = DateTime.Now; d.ZoneServer = "DC01.corp.contoso.com";
            foreach (DcInfo i in Connection().Dcs)
            {
                d.Servers.Add(new DnsServerInfo { Name = i.Name, Reachable = true, ScavengingHours = 168, ZoneCount = 9 });
                d.DcChecks.Add(new DnsDcCheck { Dc = i.Name, HostRecord = true, LdapSrv = i.Site != "Pune", KerberosSrv = true });
            }
            d.Zones.Add(new DnsZoneInfo { Name = "corp.contoso.com", Server = d.ZoneServer, ZoneType = 1, DsIntegrated = true, AllowUpdate = 2, Aging = true, StaleCount = 23 });
            d.Zones.Add(new DnsZoneInfo { Name = "partner.example", Server = d.ZoneServer, ZoneType = 4 });
            d.Findings.Add(new DomainAudit.Finding { Id = "DNS-SRV", Severity = "High", Category = NetChecks.DnsCategory, Title = "DC03 has no LDAP SRV record", Detail = "Clients can't find this domain controller through DNS.",
                Recommendation = "Restart Netlogon on DC03, or run nltest /dsregdns, and check that the zone accepts secure updates.", Affected = new List<string> { "DC03" } });
            return d;
        }

        static ObjectDetails User()
        {
            ObjectDetails d = new ObjectDetails();
            d.Kind = AdObjectKind.User; d.Name = "Ananya Rao"; d.Sam = "ananya.rao"; d.Dn = "CN=Ananya Rao,OU=Sales," + Dn; d.LockedOut = true;
            d.Row = new AdRow();
            DateTime now = DateTime.Now;
            Prop(d.Row, "userAccountControl", 512); Prop(d.Row, "msDS-User-Account-Control-Computed", 16);
            Prop(d.Row, "lastLogonTimestamp", now.AddHours(-3).ToFileTimeUtc()); Prop(d.Row, "pwdLastSet", now.AddDays(-84).ToFileTimeUtc());
            Prop(d.Row, "msDS-UserPasswordExpiryTimeComputed", now.AddDays(6.5).ToFileTimeUtc());
            Prop(d.Row, "department", "Sales"); Prop(d.Row, "mail", "ananya.rao@contoso.com");
            d.FillAttributes();
            foreach (DcInfo i in Connection().Dcs)
                d.DcLogons.Add(new DcLogonInfo { DcName = i.Name, Site = i.Site, IsPdc = i.IsPdc, Reachable = true, LastLogon = now.AddHours(-3), BadPwdCount = i.IsPdc ? 10 : 4 });
            foreach (string[] g in new string[][] { new string[] { "Domain Users", "Global" }, new string[] { "Sales Team", "Global" }, new string[] { "CRM Users", "Domain Local" }, new string[] { "VPN Access", "Universal" }, new string[] { "Users", "Builtin" } })
                d.EffectiveGroups.Add(new MemberRow { Name = g[0], Sam = g[0], Kind = g[1], DistinguishedName = "CN=" + g[0] + "," + Dn, Direct = g[0] != "Users" });
            d.AddSummary("Logon name", "CORP\\ananya.rao"); d.AddSummary("UPN", "ananya.rao@contoso.com"); d.AddSummary("Department", "Sales"); d.AddSummary("Status", "Enabled, locked out");
            d.AddSummary("Password last set", now.AddDays(-84).ToString("yyyy-MM-dd HH:mm")); d.AddSummary("Location", "corp.contoso.com/Sales");
            d.Add(Severity.Critical, "Account is locked out", "10 bad passwords counted on DC01, last from LAP-0212.", "Unlock the account, then find the device that keeps sending the old password.").FixAction = "unlock";
            d.Add(Severity.Warning, "Password expires in 6 days", "The password was last set 84 days ago.", "Ask the user to change it before it expires, especially if they work over VPN.");
            d.Add(Severity.Info, "Group membership", "5 security groups. Estimated Kerberos token: about 1320 bytes.", "");
            d.Add(Severity.OK, "Kerberos pre-authentication is on", "", "");
            return d;
        }

        static List<SearchHit> Computers()
        {
            List<SearchHit> l = new List<SearchHit>();
            foreach (string n in new string[] { "DC01", "DC02", "DC03", "FILE01", "LAP-0187", "LAP-0203", "LAP-0212", "LAP-0240", "PC-1021", "PC-1044", "PRINT01", "SQL01" })
                l.Add(new SearchHit { Kind = AdObjectKind.Computer, Name = n, SamAccountName = n + "$", Disabled = n == "PC-1044",
                    DistinguishedName = "CN=" + n + ",OU=" + (n.StartsWith("DC") ? "Domain Controllers" : n.EndsWith("01") ? "Servers" : "Workstations") + "," + Dn });
            return l;
        }

        static ObjectDetails Computer()
        {
            ObjectDetails d = new ObjectDetails();
            DateTime now = DateTime.Now;
            d.Kind = AdObjectKind.Computer; d.Name = "LAP-0212"; d.Sam = "LAP-0212$"; d.Dn = "CN=LAP-0212,OU=Workstations," + Dn;
            d.Row = new AdRow();
            Prop(d.Row, "userAccountControl", 4096); Prop(d.Row, "dNSHostName", "LAP-0212.corp.contoso.com");
            Prop(d.Row, "operatingSystem", "Windows 11 Enterprise"); Prop(d.Row, "operatingSystemVersion", "10.0 (26100)");
            Prop(d.Row, "lastLogonTimestamp", now.AddHours(-3).ToFileTimeUtc()); Prop(d.Row, "pwdLastSet", now.AddDays(-12).ToFileTimeUtc());
            d.FillAttributes();
            foreach (DcInfo i in Connection().Dcs)
                d.DcLogons.Add(new DcLogonInfo { DcName = i.Name, Site = i.Site, IsPdc = i.IsPdc, Reachable = true, LastLogon = now.AddHours(-3) });
            d.EffectiveGroups.Add(new MemberRow { Name = "Domain Computers", Sam = "Domain Computers", Kind = "Global", DistinguishedName = "CN=Domain Computers,CN=Users," + Dn, Direct = true });
            d.BitLockerKeys.Add(new BitLockerKey { Created = now.AddDays(-140), PasswordId = "{7C1E52A0-0000-0000-0000-000000000000}" });
            d.Device = new DeviceLive { Host = "LAP-0212.corp.contoso.com", Reachable = true, CurrentUser = "CORP\\ananya.rao", LastUser = "CORP\\ananya.rao", LastUserName = "Ananya Rao", LastBoot = now.AddDays(-2) };
            d.Device.LiveIps.Add("10.20.4.112");
            d.AddSummary("DNS name", "LAP-0212.corp.contoso.com"); d.AddSummary("Operating system", "Windows 11 Enterprise 10.0 (26100)"); d.AddSummary("Status", "Enabled");
            d.AddSummary("Password last set", now.AddDays(-12).ToString("yyyy-MM-dd HH:mm")); d.AddSummary("Location", "corp.contoso.com/Workstations");
            d.Add(Severity.Warning, "LAPS password not stored", "No local administrator password of this computer is stored in AD.", "Check that the LAPS policy is linked to the computer's OU.");
            d.Add(Severity.OK, "BitLocker recovery key is in AD", "1 key, saved 140 days ago.", "");
            d.Add(Severity.OK, "Computer account is active", "Last sign-in 3 hours ago, password changed 12 days ago.", "");
            return d;
        }

        static DelegationScan Delegations()
        {
            DelegationScan s = new DelegationScan { ObjectsScanned = 86 };
            foreach (string[] e in new string[][] {
                new string[] { "Helpdesk", "Group", "Reset Password", "Descendant user objects", "Sales", "S" },
                new string[] { "Helpdesk", "Group", "Reset Password", "Descendant user objects", "Finance", "S" },
                new string[] { "Helpdesk", "Group", "Write lockoutTime", "Descendant user objects", "Sales", "" },
                new string[] { "Helpdesk", "Group", "Write pwdLastSet", "Descendant user objects", "Sales", "" },
                new string[] { "HR Onboarding", "Group", "Create/delete user objects", "This object and all descendants", "Finance", "" },
                new string[] { "HR Onboarding", "Group", "Write department", "Descendant user objects", "Finance", "" },
                new string[] { "Workstation Admins", "Group", "Create/delete computer objects", "This object and all descendants", "Workstations", "" },
                new string[] { "Workstation Admins", "Group", "Full control", "Descendant computer objects", "Workstations", "S" },
                new string[] { "Team Leads", "Group", "Write member", "Descendant group objects", "Engineering", "S" },
                new string[] { "Karan Shah", "User", "Full control", "This object and all descendants", "Servers", "S" },
                new string[] { "svc-sync", "User", "Replicating Directory Changes", "This object only", "corp.contoso.com", "S" },
                new string[] { "svc-sync", "User", "Replicating Directory Changes All", "This object only", "corp.contoso.com", "S" },
                new string[] { "svc-backup", "User", "Modify permissions", "This object and all descendants", "Servers", "S" },
                new string[] { "Print Operators EMEA", "Group", "Create/delete printQueue objects", "This object and all descendants", "Servers", "" } })
                s.Entries.Add(new DelegationEntry { Trustee = "CORP\\" + e[0], TrusteeSid = "S-1-5-21-1-" + e[0], TrusteeKind = e[1], Allow = true, Permission = e[2], AppliesTo = e[3],
                    TargetName = e[4], TargetKind = e[4].Contains(".") ? "Domain" : "OU", TargetDn = e[4].Contains(".") ? Dn : "OU=" + e[4] + "," + Dn, Sensitive = e[5] == "S", Inherits = true });
            return s;
        }

        static void Prop(AdRow r, string name, object value) { r.Props[name] = new List<object> { value }; }
    }
}
