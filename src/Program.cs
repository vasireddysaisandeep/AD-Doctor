using System;
using System.Windows;
using System.Windows.Threading;

[assembly: System.Reflection.AssemblyTitle("AD Doctor")]
[assembly: System.Reflection.AssemblyDescription("Active Directory user, group and GPO troubleshooting tool")]
[assembly: System.Reflection.AssemblyProduct("AD Doctor")]
[assembly: System.Reflection.AssemblyCompany(ADDoctor.Brand.Company)]
[assembly: System.Reflection.AssemblyCopyright(ADDoctor.Brand.Copyright)]
[assembly: System.Reflection.AssemblyVersion("2.5.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.5.0.0")]

namespace ADDoctor
{
    /// <summary>Branding shown in the window title, sidebar, account menu, HTML exports and the EXE's file properties. Change it here only.</summary>
    public static class Brand
    {
        public const string Company = "Parityfox Services LLP";
        public const string Copyright = "Copyright © 2026 " + Company;
        public const string Credit = "AD Doctor · built by " + Company;

        /// <summary>"2.5.0" from AssemblyVersion (the fourth part is left off when it is 0).</summary>
        public static string Version
        {
            get
            {
                System.Version v = typeof(Brand).Assembly.GetName().Version;
                return v.Revision > 0 ? v.ToString(4) : v.ToString(3);
            }
        }
    }

    static class Program
    {
        /// <summary>
        /// ADDoctor.exe                 normal mode (view + fix actions)
        /// ADDoctor.exe /readonly       helpdesk mode: all fix actions hidden, and read-only can't be switched off in the app
        /// ADDoctor.exe /light | /dark  force a theme (otherwise follows Windows / last choice)
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            bool readOnly = false;
            string theme = Settings.Get("theme", "system");
            foreach (string a in args)
            {
                string x = a.Trim().TrimStart('/', '-').ToLowerInvariant();
                if (x == "readonly" || x == "ro") readOnly = true;
                if (x == "light" || x == "dark") theme = x;
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            bool showingError = false;
            int errorCount = 0;
            app.DispatcherUnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e)
            {
                e.Handled = true;
                // a fault that repeats on every layout pass must not open an endless stream of dialogs
                if (showingError) return;
                if (++errorCount > 5)
                {
                    MessageBox.Show("AD Doctor hit repeated errors and will close:\n\n" + e.Exception.Message, "AD Doctor", MessageBoxButton.OK, MessageBoxImage.Error);
                    app.Shutdown();
                    return;
                }
                showingError = true;
                try { ModernDialog.Alert(app.MainWindow, "Unexpected error", e.Exception.Message + "\n\n" + e.Exception.StackTrace, true); }
                catch { MessageBox.Show(e.Exception.ToString(), "AD Doctor"); }
                finally { showingError = false; }
            };
            // the dashboard runs many blocking LDAP/SMB calls in parallel; avoid thread-pool starvation
            System.Threading.ThreadPool.SetMinThreads(64, 64);
            try
            {
                Theme.Init(app, theme);
                MainWindow w = new MainWindow(readOnly);
                app.MainWindow = w;
                app.Run(w);
            }
            catch (Exception ex)
            {
                MessageBox.Show("AD Doctor could not start:\n\n" + ex, "AD Doctor", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
