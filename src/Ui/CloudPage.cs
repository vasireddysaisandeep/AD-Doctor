using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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

        /// <summary>The way to Microsoft Graph. A test puts an invented tenant here.</summary>
        Func<CloudSession, CancellationToken, IGraph> connect = (s, ct) => new GraphClient(s.Token, ct);

        CloudSession session;
        CloudData data;
        CloudView view;
        CancellationTokenSource running;   // not null while signing in or reading a tenant for the first time: there is nothing else to show
        Job job;                           // a read in the background while the results stay usable
        readonly ContentControl body = new ContentControl();
        readonly ContentControl strip = new ContentControl();   // above the results: what the job is doing
        string error, title;

        public FrameworkElement Root { get { return root; } }

        /// <summary>The open section, the numbers in the menu or the sign-in changed.</summary>
        public event Action Changed;
        /// <summary>The section that is open, or that opens once the tenant is read.</summary>
        public string Section { get; private set; }
        /// <summary>The sections with their number of findings, null before the tenant is read.</summary>
        public List<SectionDef> Sections { get { return view == null ? null : view.Defs; } }
        public string Tenant { get { return data == null ? null : data.TenantName ?? "Tenant"; } }
        public string Account { get { return data != null && data.Sample ? "Sample data" : session == null ? null : session.User; } }
        public bool SignedIn { get { return session != null; } }

        /// <summary>A read that runs in the background: the refresh, mailbox access or site access. One at a time.</summary>
        class Job
        {
            public string Title, Section;      // the section that shows the result, null for the whole tenant
            public readonly CancellationTokenSource Cancel = new CancellationTokenSource();
            public readonly TextBlock Step = U.Trim(U.Dim("", 12.5));
            public string Result;              // set when it is over
            public bool Failed;
        }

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
            DockPanel frame = new DockPanel();
            DockPanel.SetDock(strip, Dock.Top);
            frame.Children.Add(strip);
            frame.Children.Add(body);
            root.Content = frame;
            Render();
        }

        /// <summary>Draws the current state again (also after a theme change).</summary>
        public void Render()
        {
            if (running != null) body.Content = Progress();
            else if (data == null) body.Content = Setup();
            else
            {
                view = new CloudView(data, win, ReadAgain, SignOut, ReadExchange, ReadSites, view, Section, Shown);
                body.Content = view.Root;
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
            CloudData d = null, old = data;
            Func<Action<string>, Action<CancellationToken>> read = say => delegate (CancellationToken ct) { d = CloudCollector.Collect(connect(s, ct), new PublicDns(), say, ct); };
            Func<Task> keep = async delegate
            {
                d.SignedInAs = s.User;
                d.ExtraPermissions = s.ExtraPermissions;
                Keep(old, d);
                await Task.Run(delegate { CloudHistory.Update(d, CloudHistory.FileFor(AppPackage.DataDirectory, d.TenantId)); });
            };
            if (old == null)
            {
                if (!await Run("Reading Microsoft 365...", "Starting", read(t => Progressed(step, t))) || s != session) return;
                await keep();
                if (s == session) Show(d);
            }
            else
            {
                Job j = Begin("Reading Microsoft 365 again", null);
                if (j == null || !await Finish(j, read(t => Progressed(j.Step, t)))) return;
                await keep();   // the job is still open, so no other read can start on the old data
                if (job != j) return;
                Show(d);
                End(j, null);
            }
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
            Job j = Begin("Reading mailbox access", CloudAccessView.Mailboxes);
            if (j == null) return;
            string[] lines = null;
            Action<string> say = t => Progressed(j.Step, t);
            say("Starting PowerShell");
            if (!await Finish(j, ct => lines = ExchangeReader.Run(s.User, d.TenantId, say, ct))) return;
            ExchangeReader.Apply(d, lines, DateTime.UtcNow);   // here and not in the background, because the page shows this data
            view.Updated(CloudAccessView.Mailboxes);
            await Task.Run(delegate { CloudHistory.Update(d, CloudHistory.FileFor(AppPackage.DataDirectory, d.TenantId)); });
            End(j, "Mailbox access is read: " + d.Exchange.Boxes.Count.ToString("N0") + (d.Exchange.Boxes.Count == 1 ? " mailbox." : " mailboxes."));
        }

        /// <param name="goOn">go on where an earlier read of these sites stopped</param>
        async void ReadSites(List<CloudSite> sites, bool goOn)
        {
            CloudData d = data;
            CloudSession s = session;
            if (running != null || d == null || s == null) return;
            Job j = Begin("Reading site access", CloudAccessView.Sites);
            if (j == null) return;
            Dictionary<string, SiteAccess> before = goOn ? new Dictionary<string, SiteAccess>(d.SiteAccess, StringComparer.OrdinalIgnoreCase) : null;
            HashSet<string> read = new HashSet<string>();
            Action<SiteAccess> got = a => win.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (job != j || data != d) return;   // signed out, or another tenant is open now
                read.Add(a.Site.Id);
                if (d.Put(a)) view.Live(a);
            }));
            view.Reading = true;
            bool ok = await Finish(j, ct => SiteReader.Read(connect(s, ct), d, sites, before, got, t => Progressed(j.Step, t), ct));
            if (data != d) return;
            view.Reading = false;
            if (read.Count > 0) d.Findings = await Task.Run(() => CloudChecks.Run(d));   // also after a cancel: what was read so far stays
            if (data != d) return;
            view.Updated(CloudAccessView.Sites);
            if (ok) End(j, "Site access is read: " + (sites.Count == 1 ? sites[0].Label : sites.Count.ToString("N0") + " sites") + "." + (sites.Any(x => d.SiteAccess.ContainsKey(x.Id) && d.SiteAccess[x.Id].More) ? " There is more to read; Continue goes on from there." : ""));
        }

        void Progressed(TextBlock where, string text) { win.Dispatcher.BeginInvoke(new Action(delegate { where.Text = text; where.ToolTip = text; })); }

        void Show(CloudData d)
        {
            data = d;
            Render();
            status("Microsoft 365: " + d.Findings.Count + " finding(s)" + (d.Errors.Count > 0 ? ", " + d.Errors.Count + " part(s) not collected." : "."));
        }

        void SignOut()
        {
            StopJob();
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

        /// <summary>Starts a job, or says why not. The menu and the results stay usable while it runs.</summary>
        Job Begin(string title, string section)
        {
            if (job != null && job.Result == null)
            {
                ModernDialog.Alert(win, "One read at a time", job.Title + " is not finished yet. Wait for it, or cancel it at the top of the page.", false);
                return null;
            }
            job = new Job { Title = title, Section = section };
            ShowStrip();
            return job;
        }

        /// <summary>Runs the work of a job. False when it was cancelled, failed (the strip says why) or nobody waits for it any more.</summary>
        async Task<bool> Finish(Job j, Action<CancellationToken> work)
        {
            string failed = null;
            try { await Task.Run(delegate { work(j.Cancel.Token); j.Cancel.Token.ThrowIfCancellationRequested(); }); }
            catch (OperationCanceledException)
            {
                if (job != j) return false;
                status("Microsoft 365: cancelled.");
                job = null; ShowStrip();
                return false;
            }
            catch (Exception ex) { failed = ex.GetBaseException().Message; }
            if (job != j) return false;   // signed out meanwhile: the result belongs to nobody
            if (failed == null) return true;
            j.Failed = true;
            End(j, j.Title + " failed. " + failed);
            return false;
        }

        /// <summary>The job is over. The strip says so when the result is on another page than the one that is open.</summary>
        void End(Job j, string result)
        {
            if (job != j) return;
            if (result != null) status("Microsoft 365: " + result.Split('\n')[0]);
            j.Result = result ?? "";
            if (result == null || !j.Failed && Section == j.Section) job = null;
            ShowStrip();
        }

        /// <summary>Before another tenant opens or everything is closed: nothing of a read that still runs may arrive after this.</summary>
        void StopJob()
        {
            if (job != null) job.Cancel.Cancel();
            job = null;
            ShowStrip();
        }

        void ShowStrip()
        {
            Job j = job;
            if (j == null) { strip.Content = null; return; }
            DockPanel p = new DockPanel();
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(buttons, Dock.Right);
            p.Children.Add(buttons);
            TextBlock icon = U.Icon(j.Result == null ? Glyph.Clock : j.Failed ? Glyph.Error : Glyph.Check, 16, j.Result == null ? "Accent" : j.Failed ? "CritFg" : "OkFg");
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(icon, Dock.Left);
            p.Children.Add(icon);
            StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            p.Children.Add(text);
            if (j.Result == null)
            {
                Panel old = j.Step.Parent as Panel;
                if (old != null) old.Children.Remove(j.Step);
                text.Children.Add(U.Text(j.Title + ". You can use the other pages meanwhile.", 13, FontWeights.SemiBold, "Text"));
                text.Children.Add(j.Step);
                ProgressBar bar = new ProgressBar { IsIndeterminate = true, Height = 3, Margin = new Thickness(0, 6, 16, 0), BorderThickness = new Thickness(0) };
                bar.SetResourceReference(Control.ForegroundProperty, "Accent");
                bar.SetResourceReference(Control.BackgroundProperty, "Surface2");
                text.Children.Add(bar);
                if (j.Section != null) buttons.Children.Add(U.Btn("Show", null, delegate { Open(j.Section); }, "Btn"));
                buttons.Children.Add(U.Btn("Cancel", null, delegate { j.Cancel.Cancel(); Progressed(j.Step, "Cancelling"); }, "Btn"));
            }
            else
            {
                text.Children.Add(U.Wrap(U.Text(j.Result, 13, FontWeights.Normal, "Text")));
                Action close = delegate { if (job == j) { job = null; ShowStrip(); } };
                if (j.Section != null) buttons.Children.Add(U.Btn("Show", null, delegate { close(); Open(j.Section); }, "Btn"));
                buttons.Children.Add(U.Btn("Close", null, close, "Btn"));
            }
            foreach (FrameworkElement b in buttons.Children) b.Margin = new Thickness(8, 0, 0, 0);
            Border box = new Border { Child = p, Padding = new Thickness(24, 10, 28, 10), BorderThickness = new Thickness(0, 0, 0, 1) };
            box.SetResourceReference(Border.BackgroundProperty, j.Failed ? "CritBg" : j.Result != null ? "OkBg" : "InfoBg");
            box.SetResourceReference(Border.BorderBrushProperty, "Border");
            strip.Content = box;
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
