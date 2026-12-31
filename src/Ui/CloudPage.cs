using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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

        CloudSession session;
        CloudData data;
        CloudView view;
        CancellationTokenSource running;   // not null while signing in or reading
        string error, title;
        List<SavedTenant> tenants;         // the ones in the list, by name
        SavedTenant current;               // the one that is signed in to
        bool managing;                     // the list is open on top of the results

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

        /// <summary>Opens a section. Before the tenant is read, it opens as soon as the data is there.</summary>
        public void Open(string section)
        {
            if (view != null && running == null && !managing) { view.Show(section); return; }
            Section = section;
            if (managing && running == null) CloseList(); else RaiseChanged();
        }

        /// <summary>Ctrl+K: look up a user.</summary>
        public void Search()
        {
            if (view == null || running != null) return;
            if (managing) CloseList();
            view.Search();
        }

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
            string saved = Settings.Get("m365.tenants", null);
            tenants = saved != null ? SavedTenants.Parse(saved) : SavedTenants.FromOlderVersion(Settings.Get("m365.client", ""), Settings.Get("m365.tenant", ""));
            step.HorizontalAlignment = HorizontalAlignment.Center;
            Render();
        }

        /// <summary>Draws the current state again (also after a theme change).</summary>
        public void Render()
        {
            if (running != null) root.Content = Progress();
            else if (data == null || managing) root.Content = Setup();
            else
            {
                view = new CloudView(data, win, ReadAgain, SignOut, ReadExchange, ReadSites, view, Section, Shown, TenantButton());
                root.Content = view.Root;
            }
            RaiseChanged();
        }

        /// <summary>F5: read the tenant again. Without a sign-in there is nothing to read.</summary>
        public void Refresh() { if (session != null && running == null && !managing) ReadAgain(); }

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

            Button sample = U.Btn("View sample data", Glyph.List, ShowSample, "Btn");
            Border card;
            if (managing)
            {
                Button back = U.Btn("Back to " + (current != null ? current.Title : Tenant), Glyph.Back, CloseList, "Btn");
                back.HorizontalAlignment = HorizontalAlignment.Left;
                sp.Children.Add(U.M(back, 0, 16, 0, 0));
            }
            if (tenants.Count > 0) card = U.TitledCard("Your tenants", Glyph.Cloud, TenantList(managing ? null : sample), null);
            else card = U.TitledCard("Sign in", Glyph.Cloud, FirstTenant(sample), null);
            card.Margin = new Thickness(0, managing ? 12 : 20, 0, 14);
            sp.Children.Add(card);

            StackPanel steps = new StackPanel();
            string[] text =
            {
                "Open the Entra admin center > App registrations > New registration. Name it AD Doctor, and keep \"Single tenant\".",
                "Under Redirect URI, choose \"Public client/native (mobile & desktop)\" and enter http://localhost. Choose Register.",
                "Copy the \"Application (client) ID\" into AD Doctor, together with the tenant's domain name.",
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

        const string SignInHelp = "The sign-in opens in your browser. Use an account with the Global Reader and Reports Reader roles; it doesn't need to be an administrator. " +
            "AD Doctor never sees the password, and forgets the sign-in when it closes.";

        /// <summary>Nothing is saved yet: the two boxes for the first tenant. It goes to the list once the sign-in worked.</summary>
        FrameworkElement FirstTenant(Button sample)
        {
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
            Button go = U.Btn("Sign in with Microsoft", Glyph.Key, delegate
            {
                if (running != null) return;
                Settings.Set("m365.client", client.Text.Trim());
                Settings.Set("m365.tenant", tenant.Text.Trim());
                SignIn(new SavedTenant { ClientId = client.Text.Trim(), Tenant = tenant.Text.Trim() });
            }, "AccentBtn");
            go.Margin = sample.Margin = new Thickness(0, 0, 8, 0);
            form.Children.Add(U.Row(go, sample));
            form.Children.Add(U.M(U.Wrap(U.Dim(SignInHelp + " After the first sign-in you can add more tenants and switch between them.", 12.5)), 0, 12, 0, 0));
            return form;
        }

        // ------------------------------------------------------------ the saved tenants

        /// <summary>One line per tenant with its buttons, then what else can be done.</summary>
        FrameworkElement TenantList(Button sample)
        {
            StackPanel sp = new StackPanel();
            foreach (SavedTenant x in tenants)
            {
                SavedTenant t = x;
                bool open = t == current && session != null;
                DockPanel line = new DockPanel();
                Button go = open ? U.Btn("Sign out", Glyph.Power, SignOut, "Btn") : U.Btn("Sign in", Glyph.Key, delegate { SignIn(t); }, "AccentBtn");
                Button edit = U.Btn("Edit", null, delegate { Edit(t); }, "Btn"), remove = U.Btn("Remove", null, delegate { Remove(t); }, "Btn");
                System.Windows.Automation.AutomationProperties.SetName(go, (open ? "Sign out of " : "Sign in to ") + t.Title);
                System.Windows.Automation.AutomationProperties.SetName(edit, "Edit " + t.Title);
                System.Windows.Automation.AutomationProperties.SetName(remove, "Remove " + t.Title);
                StackPanel buttons = U.Row(go, edit, remove);
                if (open && data == null) buttons.Children.Insert(0, U.Btn("Read again", Glyph.Refresh, ReadAgain, "AccentBtn"));   // the last read failed
                foreach (Button b in buttons.Children) b.Margin = new Thickness(8, 0, 0, 0);
                buttons.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(buttons, Dock.Right);
                line.Children.Add(buttons);
                StackPanel names = new StackPanel();
                names.VerticalAlignment = VerticalAlignment.Center;
                names.Children.Add(U.Trim(U.Text(t.Title, 14, FontWeights.SemiBold, "Text")));
                string sub = (t.Name.Length > 0 ? t.Tenant : "") + (open ? (t.Name.Length > 0 ? "   ·   " : "") + "signed in as " + session.User : "");
                if (sub.Length > 0) names.Children.Add(U.Trim(U.Dim(sub, 12.5)));
                names.ToolTip = t.Tenant + "\nApplication (client) ID " + t.ClientId;
                line.Children.Add(names);
                Border row = new Border { Child = line, Padding = new Thickness(0, 10, 0, 10), BorderThickness = new Thickness(0, 0, 0, 1) };
                row.SetResourceReference(Border.BorderBrushProperty, "Border");
                sp.Children.Add(row);
            }
            Button add = U.Btn("Add tenant", null, delegate { Edit(null); }, "Btn");
            StackPanel more = U.Row(add);
            add.Margin = new Thickness(0, 0, 8, 0);
            if (sample != null)
            {
                sample.Margin = add.Margin;
                more.Children.Add(sample);
            }
            sp.Children.Add(U.M(more, 0, 14, 0, 0));
            sp.Children.Add(U.M(U.Wrap(U.Dim(SignInHelp + " One tenant is open at a time: signing in to another one closes the first, and nothing that was read is kept.", 12.5)), 0, 12, 0, 0));
            return sp;
        }

        /// <summary>The switch at the top of the results: the open tenant, and a menu with the others.</summary>
        Button TenantButton()
        {
            if (tenants.Count == 0) return null;   // sample data before anything is set up
            string name = current != null && session != null ? current.Title : "Tenants";
            Button b = U.Btn(null, null, null, "Btn");
            TextBlock text = U.Trim(U.Text(name, 13, FontWeights.Normal, null));
            text.MaxWidth = 150;
            b.Content = U.Row(U.M(U.Icon(Glyph.Cloud, 14, null), 0, 0, 8, 0), text, U.M(U.Icon(Glyph.ChevronDown, 10, null), 8, 0, 0, 0));
            b.ToolTip = "Switch to another tenant";
            System.Windows.Automation.AutomationProperties.SetName(b, "Switch tenant, now " + name);
            ContextMenu menu = U.Menu();
            menu.PlacementTarget = b; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.MaxHeight = 460;
            foreach (SavedTenant x in tenants)
            {
                SavedTenant t = x;
                bool open = t == current && session != null;
                MenuItem m = new MenuItem { Header = U.Text((open ? "\u2713  " : "\u2003 ") + t.Title, 13, FontWeights.Normal, null), ToolTip = t.Tenant };   // as text: "_" in a name is no shortcut
                System.Windows.Automation.AutomationProperties.SetName(m, t.Title);
                m.Click += delegate { if (!open) SignIn(t); };
                menu.Items.Add(m);
            }
            menu.Items.Add(new Separator());
            MenuItem manage = new MenuItem { Header = "Add or manage tenants..." };
            manage.Click += delegate { if (running == null) { managing = true; Render(); } };
            menu.Items.Add(manage);
            b.Click += delegate { menu.IsOpen = true; };
            return b;
        }

        void CloseList() { managing = false; Render(); }

        /// <summary>Asks for the details of a tenant, a new one when t is null. A tenant that gets another address or app is signed out.</summary>
        void Edit(SavedTenant t)
        {
            if (running != null) return;
            TenantDialog dlg = new TenantDialog(win, t, tenants);
            if (dlg.ShowDialog() != true) return;
            SavedTenant e = dlg.Result;
            error = null;
            if (t == null) tenants.Add(e);
            else
            {
                bool other = e.Tenant != t.Tenant || e.ClientId != t.ClientId;
                if (e.Tenant != t.Tenant) t.TenantId = "";
                t.Name = e.Name; t.Tenant = e.Tenant; t.ClientId = e.ClientId;
                if (other && t == current) Forget();
            }
            SaveTenants();
            Render();
            status("Microsoft 365: saved " + (t ?? e).Title + ".");
        }

        void Remove(SavedTenant t)
        {
            if (running != null || !ModernDialog.Confirm(win, "Remove " + t.Title + "?", "AD Doctor forgets the tenant's details and the daily numbers behind its trends on this computer. " +
                "Nothing changes in Microsoft 365: the app registration stays until you delete it there.", "Remove")) return;
            string trend = CloudHistory.FileFor(AppPackage.DataDirectory, t.TenantId);
            tenants.Remove(t);
            if (t == current) Forget();
            SaveTenants();
            if (trend != null && !tenants.Any(x => x.TenantId == t.TenantId))
                try { File.Delete(trend); }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            error = null;
            Render();
            status("Microsoft 365: removed " + t.Title + " from the list.");
        }

        void SaveTenants()
        {
            tenants = SavedTenants.Sorted(tenants);
            Settings.Set("m365.tenants", SavedTenants.Format(tenants));
            Settings.Set("m365.client", ""); Settings.Set("m365.tenant", "");   // moved to the list
        }

        /// <summary>Drops the sign-in and everything that was read.</summary>
        void Forget()
        {
            session = null; data = null; view = null; current = null; error = null; managing = false; Section = "Overview";
        }

        /// <summary>Signs in to a tenant and reads it. The one that is open stays until the sign-in has worked, then all of it is dropped.</summary>
        async void SignIn(SavedTenant t)
        {
            if (running != null) return;
            string client = t.ClientId, tenant = t.Tenant;
            CloudSession s = null;
            bool ok = await Run(t.Title.Length > 0 ? "Waiting for you to sign in to " + t.Title + "..." : "Waiting for you to sign in...", "Finish the sign-in in your browser. If the browser shows an error, cancel here and check the setup.", delegate (CancellationToken ct)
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
            string section = Section;
            Forget();   // no part of one tenant may show up in another
            Section = section;
            session = s; current = t;
            if (t.Tenant.Length == 0) t.Tenant = s.TenantId ?? s.User;
            t.TenantId = s.TenantId ?? "";
            if (!tenants.Contains(t)) tenants.Add(t);
            SaveTenants();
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
            if (current != null && current.Name.Length == 0 && !string.IsNullOrEmpty(d.TenantName) && !tenants.Any(x => x.Title.Equals(d.TenantName, StringComparison.OrdinalIgnoreCase)))
            {
                current.Name = d.TenantName;
                SaveTenants();
            }
            Show(d);
        }

        async void ShowSample()
        {
            if (running != null) return;
            CloudData d = null;
            bool ok = await Run("Preparing the sample...", "", delegate (CancellationToken ct) { SampleTenant t = new SampleTenant(); d = CloudCollector.Collect(t, t, null, ct); t.ReadMore(d); });
            if (!ok) return;
            Forget();   // the sample is not the tenant that was signed in to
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
            Forget();
            Render();
            status("Signed out of Microsoft 365. Nothing that was read is kept.");
        }

        // ------------------------------------------------------------ background work

        /// <summary>Runs work off the UI thread with a progress page. False when it was cancelled or failed (the reason is shown).</summary>
        async Task<bool> Run(string heading, string text, Action<CancellationToken> work)
        {
            CancellationTokenSource c = new CancellationTokenSource();
            running = c;
            title = heading; step.Text = text; error = null; managing = false;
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
