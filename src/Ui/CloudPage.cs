using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ADDoctor.Cloud;

namespace ADDoctor
{
    /// <summary>
    /// The Microsoft 365 page before, during and after a read: setup and sign-in, progress, then CloudView with the results.
    /// It doesn't need a connection to Active Directory, and it only ever reads the tenant.
    /// </summary>
    public class CloudPage
    {
        readonly Window win;
        readonly Action<string> status;
        readonly ContentControl root = new ContentControl();
        readonly TextBlock step = U.Dim("", 13);

        CloudSession session;
        CloudData data;
        CloudView view;
        CancellationTokenSource running;   // not null while signing in or reading
        string error, title;

        public FrameworkElement Root { get { return root; } }

        /// <summary>False when the app's sidebar has the sections (cloud only), so the page leaves out its own menu.</summary>
        public bool OwnMenu = true;
        /// <summary>The open section, the numbers in the menu or the sign-in changed.</summary>
        public event Action Changed;
        /// <summary>The section that is open, or that opens once the tenant is read.</summary>
        public string Section { get; private set; }
        /// <summary>The sections with their number of findings, null before the tenant is read.</summary>
        public List<SectionDef> Sections { get { return view == null ? null : view.Defs; } }
        public string Tenant { get { return data == null ? null : data.TenantName ?? "Tenant"; } }
        public string Account { get { return data != null && data.Sample ? "Sample data" : session == null ? null : session.User; } }
        public bool SignedIn { get { return session != null; } }

        /// <summary>Opens a section. Before the tenant is read, it opens as soon as the data is there.</summary>
        public void Open(string section)
        {
            if (view != null && running == null) view.Show(section);
            else Shown(section);
        }

        /// <summary>Ctrl+K: look up a user.</summary>
        public void Search() { if (view != null && running == null) view.Search(); }

        void Shown(string section)
        {
            Section = section;
            RaiseChanged();
        }

        void RaiseChanged() { if (Changed != null) Changed(); }

        public CloudPage(Window owner, Action<string> setStatus)
        {
            win = owner; status = setStatus;
            Section = "Overview";
            step.HorizontalAlignment = HorizontalAlignment.Center;
            Render();
        }

        /// <summary>Draws the current state again (also after a theme change).</summary>
        public void Render()
        {
            if (running != null) root.Content = Progress();
            else if (data == null) root.Content = Setup();
            else
            {
                view = new CloudView(data, win, ReadAgain, SignOut, ReadExchange, ReadSites, view, Section, OwnMenu, Shown);
                root.Content = view.Root;
            }
            RaiseChanged();
        }

        /// <summary>F5: read the tenant again. Without a sign-in there is nothing to read.</summary>
        public void Refresh() { if (session != null && running == null) ReadAgain(); }

        // ------------------------------------------------------------ setup and sign-in

        FrameworkElement Setup()
        {
            StackPanel sp = new StackPanel();
            sp.MaxWidth = 760;
            sp.Margin = new Thickness(28, 32, 28, 28);
            sp.Children.Add(U.Text("Microsoft 365", 26, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.M(U.Wrap(U.Dim("Finds problems in Entra ID, Exchange, SharePoint, OneDrive, Teams and Intune, and shows how to fix each one. " +
                "Look up a user to see everything that is wrong with the account in one place. AD Doctor only reads the tenant and can't change it.", 14)), 0, 4, 0, 0));
            if (error != null) sp.Children.Add(U.M(U.Banner(error, Glyph.Error, "CritBg", "CritFg"), 0, 16, 0, 0));

            StackPanel form = new StackPanel();
            TextBox client = U.Input("Application (client) ID", "Input"), tenant = U.Input("contoso.com", "Input");
            client.Text = Settings.Get("m365.client", "");
            tenant.Text = Settings.Get("m365.tenant", "");
            client.LostFocus += delegate { Settings.Set("m365.client", client.Text.Trim()); };   // still there after looking something up on another page
            tenant.LostFocus += delegate { Settings.Set("m365.tenant", tenant.Text.Trim()); };
            form.Children.Add(U.M(U.Dim("Application (client) ID", 12), 0, 0, 0, 4));
            form.Children.Add(U.M(client, 0, 0, 0, 12));
            form.Children.Add(U.M(U.Dim("Tenant (domain name or tenant ID)", 12), 0, 0, 0, 4));
            form.Children.Add(U.M(tenant, 0, 0, 0, 14));
            Button go = U.Btn("Sign in with Microsoft", Glyph.Key, delegate { SignIn(client.Text.Trim(), tenant.Text.Trim()); }, "AccentBtn");
            Button sample = U.Btn("View sample data", Glyph.List, ShowSample, "Btn");
            go.Margin = sample.Margin = new Thickness(0, 0, 8, 0);
            form.Children.Add(U.Row(go, sample));
            form.Children.Add(U.M(U.Wrap(U.Dim("The sign-in opens in your browser. Use an account with the Global Reader and Reports Reader roles; it doesn't need to be an administrator. " +
                "AD Doctor never sees the password, and forgets the sign-in when it closes.", 12.5)), 0, 12, 0, 0));
            Border card = U.TitledCard("Sign in", Glyph.Cloud, form, null);
            card.Margin = new Thickness(0, 20, 0, 14);
            sp.Children.Add(card);

            StackPanel steps = new StackPanel();
            string[] text =
            {
                "Open the Entra admin center > App registrations > New registration. Name it AD Doctor, and keep \"Single tenant\".",
                "Under Redirect URI, choose \"Public client/native (mobile & desktop)\" and enter http://localhost. Choose Register.",
                "Copy the \"Application (client) ID\" into the box above, and enter your tenant's domain name.",
                "The first sign-in has to be a Global Administrator, who ticks \"Consent on behalf of your organization\". After that, use the reader account."
            };
            for (int i = 0; i < text.Length; i++) steps.Children.Add(U.M(U.Wrap(U.Text((i + 1) + ".  " + text[i], 13, FontWeights.Normal, "Text")), 0, 0, 0, 8));
            Button open = U.Btn("Open Entra app registrations", Glyph.Globe, delegate { CloudView.Browse("https://entra.microsoft.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade", status); }, "Btn");
            open.HorizontalAlignment = HorizontalAlignment.Left;
            steps.Children.Add(open);
            Border setup = U.TitledCard("Set up once per tenant", Glyph.List, steps, null);
            setup.Margin = new Thickness(0, 0, 0, 14);
            sp.Children.Add(setup);

            StackPanel perms = new StackPanel();
            perms.Children.Add(U.Wrap(U.Dim("These are all the permissions AD Doctor asks for. Each one is read-only, so Microsoft refuses any change made with them. " +
                "Sites.Read.All would also allow reading files in sites that your account can open; AD Doctor uses it for the names, addresses and sharing of sites, never for what is in a file.", 12.5)));
            WrapPanel chips = new WrapPanel();
            chips.Margin = new Thickness(0, 10, 0, 0);
            foreach (string s in CloudSession.Scopes) chips.Children.Add(U.Chip(s, null, "Surface2", "Text"));
            perms.Children.Add(chips);
            sp.Children.Add(U.TitledCard("Permissions", Glyph.Shield, perms, null));

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = sp;
            return sv;
        }

        async void SignIn(string client, string tenant)
        {
            if (running != null) return;
            Settings.Set("m365.client", client);
            Settings.Set("m365.tenant", tenant);
            CloudSession s = null;
            bool ok = await Run("Waiting for you to sign in...", "Finish the sign-in in your browser. If the browser shows an error, cancel here and check the setup.", delegate (CancellationToken ct)
            {
                using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    limit.CancelAfter(TimeSpan.FromMinutes(5));
                    try { s = CloudSession.SignIn(client, tenant, delegate (string url) { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }, limit.Token); }
                    catch (OperationCanceledException)
                    {
                        if (ct.IsCancellationRequested) throw;
                        throw new TimeoutException("Nobody finished the sign-in within 5 minutes. If the browser showed an error, check the setup steps below.");
                    }
                }
            });
            if (!ok) return;
            session = s;
            ReadAgain();
        }

        async void ReadAgain()
        {
            if (running != null) return;
            if (session == null) { ShowSample(); return; }
            CloudSession s = session;
            CloudData d = null;
            bool ok = await Run("Reading Microsoft 365...", "Starting", delegate (CancellationToken ct)
            {
                d = CloudCollector.Collect(new GraphClient(s.Token, ct), new PublicDns(),
                    delegate (string p) { win.Dispatcher.BeginInvoke(new Action(delegate { step.Text = p; })); }, ct);
            });
            if (!ok || s != session) return;
            d.SignedInAs = s.User;
            d.ExtraPermissions = s.ExtraPermissions;
            Keep(data, d);
            await Task.Run(delegate { CloudHistory.Update(d, CloudHistory.FileFor(AppPackage.DataDirectory, d.TenantId)); });
            if (s != session) return;
            Show(d);
        }

        async void ShowSample()
        {
            if (running != null) return;
            CloudData d = null;
            bool ok = await Run("Preparing the sample...", "", delegate (CancellationToken ct) { SampleTenant t = new SampleTenant(); d = CloudCollector.Collect(t, t, null, ct); t.ReadMore(d); });
            if (!ok) return;
            d.Sample = true;
            Show(d);
        }

        /// <summary>What was read on request stays after the tenant is read again.</summary>
        static void Keep(CloudData old, CloudData d)
        {
            if (old == null || old.Sample || old.TenantId != d.TenantId) return;
            if (d.Sites != null)
                foreach (CloudSite x in d.Sites)
                {
                    SiteAccess a;
                    if (!old.SiteAccess.TryGetValue(x.Id, out a)) continue;
                    a.Site = x;
                    foreach (SitePermission p in a.Permissions) p.Site = x;
                    d.SiteAccess[x.Id] = a;
                }
            if (old.Exchange != null) ExchangeReader.Apply(d, old.Exchange.Lines, old.Exchange.Read);   // works the findings out again too
            else if (d.SiteAccess.Count > 0) d.Findings = CloudChecks.Run(d);
        }

        async void ReadExchange()
        {
            CloudData d = data;
            CloudSession s = session;
            if (running != null || d == null || s == null) return;
            bool ok = await Run("Reading mailbox access...", "Starting PowerShell", delegate (CancellationToken ct)
            {
                string[] lines = ExchangeReader.Run(s.User, d.TenantId, Progressed, ct);
                Progressed("Putting it together");
                ExchangeReader.Apply(d, lines, DateTime.UtcNow);
                CloudHistory.Update(d, CloudHistory.FileFor(AppPackage.DataDirectory, d.TenantId));
            });
            if (ok) status("Microsoft 365: read " + d.Exchange.Boxes.Count + " mailbox(es) from Exchange.");
        }

        async void ReadSites(List<CloudSite> sites)
        {
            CloudData d = data;
            CloudSession s = session;
            if (running != null || d == null || s == null) return;
            bool ok = await Run("Reading site access...", "Starting", delegate (CancellationToken ct) { SiteReader.Read(new GraphClient(s.Token, ct), d, sites, Progressed, ct); });
            if (ok) status("Microsoft 365: read the permissions of " + sites.Count + " site(s).");
        }

        void Progressed(string text) { win.Dispatcher.BeginInvoke(new Action(delegate { step.Text = text; })); }

        void Show(CloudData d)
        {
            data = d;
            Render();
            status("Microsoft 365: " + d.Findings.Count + " finding(s)" + (d.Errors.Count > 0 ? ", " + d.Errors.Count + " part(s) not collected." : "."));
        }

        void SignOut()
        {
            session = null; data = null; view = null; error = null; Section = "Overview";
            Render();
            status("Signed out of Microsoft 365. Nothing that was read is kept.");
        }

        // ------------------------------------------------------------ background work

        /// <summary>Runs work off the UI thread with a progress page. False when it was cancelled or failed (the reason is shown).</summary>
        async Task<bool> Run(string heading, string text, Action<CancellationToken> work)
        {
            CancellationTokenSource c = new CancellationTokenSource();
            running = c;
            title = heading; step.Text = text; error = null;
            Render();
            try
            {
                await Task.Run(delegate { work(c.Token); });
                return true;
            }
            catch (OperationCanceledException) { status("Microsoft 365: cancelled."); }
            catch (Exception ex)
            {
                error = ex.GetBaseException().Message;
                status("Microsoft 365: " + error.Split('\n')[0]);
                // the earlier results stay on screen, so the reason needs its own message there
                if (data != null) ModernDialog.Alert(win, "Microsoft 365 could not be read", error, true);
            }
            finally
            {
                running = null;
                c.Dispose();
                Render();
            }
            return false;
        }

        FrameworkElement Progress()
        {
            Panel old = step.Parent as Panel;
            if (old != null) old.Children.Remove(step);   // one TextBlock is reused, so progress survives leaving the page
            StackPanel sp = (StackPanel)DashboardView.Loading(Glyph.Cloud, title, "");
            sp.Children.Add(U.M(step, 0, 14, 0, 0));
            Button cancel = U.Btn("Cancel", null, delegate { if (running != null) running.Cancel(); }, "Btn");
            cancel.HorizontalAlignment = HorizontalAlignment.Center;
            cancel.Margin = new Thickness(0, 16, 0, 0);
            sp.Children.Add(cancel);
            return sp;
        }
    }
}
