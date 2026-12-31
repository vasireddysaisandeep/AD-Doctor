using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ADDoctor.Cloud;

namespace ADDoctor
{
    /// <summary>The results of a Microsoft 365 read: findings with their fix, a per-user view, and the data of each service.</summary>
    public class CloudView
    {
        const string Users = "Find a user", Health = "Service health", Score = "Secure Score", Missing = "Not collected";
        internal static readonly string[] Sections = { "Overview", "Findings", Users, CloudReportsView.Section, CloudChecks.Entra, CloudChecks.Exchange, CloudAccessView.Mailboxes, CloudChecks.SharePoint, CloudAccessView.Sites, CloudChecks.OneDrive,
            CloudChecks.Teams, CloudChecks.Intune, CloudChecks.Licenses,
            CloudInsights.SignIns, CloudInsights.Audit, CloudInsights.Usage, CloudInsights.Mail, CloudInsights.Sharing, CloudInsights.Alerts, Health, Score, Missing };

        readonly CloudData d;
        readonly Window win;
        readonly SectionPage page;
        bool focusFilter;              // put the cursor in the filter of "Find a user" when it opens
        readonly CloudInsights insights;
        readonly CloudReportsView reports;
        readonly CloudAccessView access;
        bool fromReport;               // the open user was opened from a report
        string userId, userFilter;     // the user that is open in "Find a user", and the filter of the list behind it

        public FrameworkElement Root { get { return page.Root; } }

        /// <param name="ownMenu">false when the sections are in the app's sidebar (cloud only)</param>
        /// <param name="shown">told which section is open</param>
        public CloudView(CloudData data, Window owner, Action reload, Action signOut, Action readExchange, Action<List<CloudSite>> readSites, CloudView before, string start, bool ownMenu, Action<string> shown)
        {
            d = data; win = owner;
            insights = new CloudInsights(d, Open, delegate (string s) { page.Show(s); });
            reports = new CloudReportsView(d, delegate (string upn) { fromReport = true; OpenUser(upn); }, delegate { page.Show(CloudReportsView.Section); });
            access = new CloudAccessView(d, Open, reports.Open, readExchange, readSites, delegate { page.Show(CloudAccessView.Sites); });
            List<SectionDef> defs = new List<SectionDef>();
            foreach (string s in Sections)
            {
                List<DomainAudit.Finding> f = s == "Findings" ? d.Findings : s == CloudAccessView.Mailboxes || s == CloudAccessView.Sites ? CloudAccessView.Of(d, s) : CloudInsights.Sections.Contains(s) ? CloudInsights.Of(d, s) : Of(s);
                int n = f.Count; string worst = SectionPage.Worst(f);
                if (s == Missing) { n = d.Errors.Count; worst = "warn"; }
                else if (s == Health) { n = d.Issues == null ? 0 : d.Issues.Count; worst = "warn"; }
                defs.Add(new SectionDef(s, GlyphOf(s), n, worst));
            }
            Defs = defs;
            StackPanel btns = U.Row(ExportFile.Button(Export, "Btn"), U.Btn(d.Sample ? "Close sample" : "Sign out", Glyph.Power, signOut, "Btn"));
            if (!d.Sample) btns.Children.Insert(1, U.Btn("Refresh", Glyph.Refresh, reload, "Btn"));
            foreach (FrameworkElement b in btns.Children) b.Margin = new Thickness(8, 0, 0, 0);
            page = new SectionPage("Microsoft 365", (d.TenantName ?? "Tenant") + "   ·   read-only   ·   read " + SectionPage.Ago(d.Collected.ToLocalTime()) +
                (d.SignedInAs == null ? "" : "   ·   " + d.SignedInAs), btns, defs, "m365-sections", Build, ownMenu, shown);
            ExportFile.SetTenant(page.Root, d.TenantName ?? "Tenant");
            if (before != null) { userId = before.userId; userFilter = before.userFilter; reports.CopyFrom(before.reports); access.CopyFrom(before.access); }
            page.Show(start);
        }

        /// <summary>The sections with the number of findings in each, for the menu.</summary>
        public List<SectionDef> Defs { get; private set; }

        public void Show(string section) { page.Show(section); }

        /// <summary>Opens the list of users with the cursor in its filter.</summary>
        public void Search()
        {
            userId = null; focusFilter = true;
            page.Show(Users);
        }

        /// <summary>The heading a section has in the sidebar (cloud only), null for the ones at the top.</summary>
        internal static string GroupOf(string s)
        {
            switch (s)
            {
                case "Overview": case "Findings": case Users: case CloudReportsView.Section: return null;
                case CloudChecks.Entra: case CloudChecks.Exchange: case CloudChecks.SharePoint: case CloudChecks.OneDrive:
                case CloudAccessView.Mailboxes: case CloudAccessView.Sites:
                case CloudChecks.Teams: case CloudChecks.Intune: case CloudChecks.Licenses: return "Services";
                case Health: case Score: case Missing: return "Status";
                default: return "Activity";
            }
        }

        internal static string GlyphOf(string s)
        {
            switch (s)
            {
                case "Overview": return Glyph.Dashboard;
                case "Findings": return Glyph.Warning;
                case Users: return Glyph.Search;
                case CloudReportsView.Section: return Glyph.Report;
                case CloudChecks.Entra: return Glyph.Shield;
                case CloudChecks.Exchange: return Glyph.Mail;
                case CloudChecks.SharePoint: return Glyph.Globe;
                case CloudAccessView.Mailboxes: return Glyph.Key;
                case CloudAccessView.Sites: return Glyph.Link;
                case CloudChecks.OneDrive: return Glyph.Cloud;
                case CloudChecks.Teams: return Glyph.Group;
                case CloudChecks.Intune: return Glyph.Computer;
                case CloudChecks.Licenses: return Glyph.Key;
                case Health: return Glyph.Server;
                case Score: return Glyph.Check;
                case Missing: return Glyph.Info;
                default: return CloudInsights.GlyphOf(s);
            }
        }

        List<DomainAudit.Finding> Of(string area) { return d.Findings.Where(f => f.Category == area).ToList(); }
        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static string YesNo(bool? b) { return !b.HasValue ? "-" : b.Value ? "Yes" : "No"; }

        internal static void Browse(string url, Action<string> onError)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { if (onError != null) onError("Could not open " + url + ": " + ex.Message); }
        }

        FrameworkElement Build(string section, StackPanel sp)
        {
            if (d.Sample) sp.Children.Add(U.Banner("Sample data from an invented tenant. Close the sample to sign in to your own.", Glyph.Info, "InfoBg", "InfoFg"));
            switch (section)
            {
                case "Overview": Overview(sp); return null;
                case "Findings": SectionPage.Findings(sp, d.Findings, Open, "No findings. Every check that could run passed."); return null;
                case Users: return FindUser(sp);
                case CloudReportsView.Section: return reports.Build(sp);
                case CloudAccessView.Mailboxes: access.BuildMailboxes(sp); return null;
                case CloudAccessView.Sites: access.BuildSites(sp); return null;
                case Health: ServiceHealth(sp); return null;
                case Score: SecureScore(sp); return null;
                case CloudInsights.SignIns: case CloudInsights.Audit: case CloudInsights.Usage: case CloudInsights.Mail: case CloudInsights.Sharing: case CloudInsights.Alerts:
                    insights.Build(section, sp); return null;
                case Missing:
                    SectionPage.NotCollected(sp, d.Errors, "Most gaps come from a missing role (Global Reader and Reports Reader cover everything here) or a missing license.");
                    return null;
            }
            if (section == CloudChecks.Exchange || section == CloudChecks.SharePoint || section == CloudChecks.OneDrive) CloudInsights.HiddenNames(sp, d);
            List<DomainAudit.Finding> f = Of(section);
            if (f.Count > 0) SectionPage.Findings(sp, f, Open, null);
            else if (!Tables(null, section)) sp.Children.Add(U.Dim("Nothing could be read here. See Not collected.", 12.5));
            else sp.Children.Add(U.Banner("No findings for " + section + ". Parts that could not be read are under Not collected.", Glyph.Check, "OkBg", "OkFg"));
            Tables(sp, section);
            List<ScoreControl> more = d.Controls == null ? new List<ScoreControl>() : d.Controls.Where(c => c.Area == section && c.Gap > 0).ToList();
            if (more.Count > 0)
            {
                sp.Children.Add(U.M(U.Text("More from Microsoft Secure Score", 16, FontWeights.SemiBold, "Text"), 0, 8, 0, 10));
                foreach (ScoreControl c in more) sp.Children.Add(AuditView.FindingCard(CloudChecks.FromScore(c), Open));
            }
            return null;
        }

        // ------------------------------------------------------------ overview

        void Overview(StackPanel sp)
        {
            if (d.ExtraPermissions.Count > 0)
                sp.Children.Add(U.Banner("The app registration also has permissions that can change the tenant: " + string.Join(", ", d.ExtraPermissions.ToArray()) +
                    ". AD Doctor doesn't use them. Remove them in the Entra admin center to keep it read-only.", Glyph.Warning, "WarnBg", "WarnFg"));
            List<ServiceState> down = d.Services == null ? new List<ServiceState>() : d.Services.Where(s => !s.Healthy).ToList();
            if (down.Count > 0) sp.Children.Add(Link("Microsoft reports a problem with " + string.Join(", ", down.Select(s => s.Name).ToArray()) + ". Check this before you troubleshoot.", Health));
            if (d.Errors.Count > 0) sp.Children.Add(Link(N(d.Errors.Count) + " part(s) could not be read. See Not collected.", Missing));

            FillPanel tiles = new FillPanel { Margin = new Thickness(0, 0, -12, 0) };
            string worst = SectionPage.Worst(d.Findings);
            tiles.Add(Tile(Glyph.Warning, N(d.Findings.Count), "Findings", worst == null ? "nothing to fix" : "impact: " + worst.ToLowerInvariant(), SectionPage.TileSev(worst), "Findings"));
            if (d.Controls != null && d.MaxScore > 0)
                tiles.Add(Tile(Glyph.Check, (int)Math.Round(100 * d.Score / d.MaxScore) + "%", "Secure Score", d.Score.ToString("0.#", CultureInfo.CurrentCulture) + " of " + d.MaxScore.ToString("0.#", CultureInfo.CurrentCulture) + " points", null, Score));
            if (d.Services != null)
                tiles.Add(Tile(Glyph.Server, N(d.Services.Count - down.Count) + " / " + N(d.Services.Count), "Services healthy", down.Count == 0 ? "no outages" : N(down.Count) + " with a problem", down.Count == 0 ? Severity.OK : Severity.Warning, Health));
            if (d.Alerts != null)
            {
                int o = d.Alerts.Count(a => a.Open);
                tiles.Add(Tile(Glyph.Shield, N(o), "Security alerts", o == 0 ? "nothing to do" : "open, from Defender", o == 0 ? Severity.OK : Severity.Critical, CloudInsights.Alerts));
            }
            sp.Children.Add(tiles);

            Button find = U.Btn("Find a user and see what is wrong", Glyph.Search, delegate { userId = null; page.Show(Users); }, "AccentBtn");
            find.HorizontalAlignment = HorizontalAlignment.Left;
            find.Margin = new Thickness(0, 10, 0, 0);
            if (d.Users != null) sp.Children.Add(find);

            sp.Children.Add(U.M(U.Text("The tenant at a glance", 16, FontWeights.SemiBold, "Text"), 0, 18, 0, 2));
            sp.Children.Add(U.M(U.Dim("Click a number to see who or what is behind it.", 12.5), 0, 0, 0, 10));
            sp.Children.Add(CloudBirdsEye.Build(d, reports.Open, delegate (string s) { page.Show(s); }));

            List<DomainAudit.Finding> top = d.Findings.Where(f => f.Severity == "Critical" || f.Severity == "High").Take(6).ToList();
            sp.Children.Add(U.M(U.Text(top.Count > 0 ? "Fix first" : "No critical or high findings", 16, FontWeights.SemiBold, "Text"), 0, 18, 0, 10));
            foreach (DomainAudit.Finding f in top) sp.Children.Add(AuditView.FindingCard(f, Open));
            if (d.Findings.Count > top.Count)
            {
                Button all = U.Btn("Show all " + N(d.Findings.Count) + " findings", Glyph.ChevronRight, delegate { page.Show("Findings"); }, "Btn");
                all.HorizontalAlignment = HorizontalAlignment.Left;
                sp.Children.Add(all);
            }
        }

        Button Tile(string glyph, string value, string label, string sub, Severity? sev, string section)
        {
            return DashboardView.Tile(glyph, value, label, sub, sev, delegate { page.Show(section); }, 160);
        }

        Border Link(string text, string section)
        {
            Border b = U.Banner(text, Glyph.Warning, "WarnBg", "WarnFg");
            SectionPage.Hand(b);
            b.MouseLeftButtonUp += delegate { page.Show(section); };
            return b;
        }

        // ------------------------------------------------------------ one user

        /// <summary>A click on an affected user opens that user here.</summary>
        void Open(string kind, string upn) { fromReport = false; OpenUser(upn); }

        void OpenUser(string upn)
        {
            CloudUser u = d.Users == null ? null : d.Users.FirstOrDefault(x => x.Upn.Equals(upn, StringComparison.OrdinalIgnoreCase));
            if (u == null) { ModernDialog.Alert(win, "User not found", upn + " is not an account in this tenant.", false); return; }
            userId = u.Id;
            page.Show(Users);
        }

        void OpenOwner(GridRow r) { if (r.Tag is string && ((string)r.Tag).IndexOf('@') > 0) Open(null, (string)r.Tag); }

        string NoSignIns { get { return d.HasP1 ? "The last sign-in dates could not be read. See Not collected." : "Microsoft gives last sign-in dates only to tenants with Entra ID P1 or P2."; } }

        FrameworkElement FindUser(StackPanel sp)
        {
            if (d.Users == null) { sp.Children.Add(U.Dim("The users could not be read. See Not collected.", 12.5)); return null; }
            CloudUser u = userId == null ? null : d.Users.FirstOrDefault(x => x.Id == userId);
            if (u != null) { OneUser(sp, u); return null; }

            sp.Children.Add(U.M(U.Wrap(U.Dim("Type a name or address, then double-click the user to see what is wrong and how to fix it.", 12.5)), 0, 0, 0, 10));
            if (!d.SignInsRead) sp.Children.Add(U.M(U.Wrap(U.Dim(NoSignIns + " Last activity shows the last use of mail, Teams, OneDrive or SharePoint instead.", 12.5)), 0, 0, 0, 10));
            TextBox filter = SectionPage.Filter("Name, address or problem...");
            sp.Children.Add(SectionPage.Toolbar(filter));
            List<GridRow> rows = new List<GridRow>();
            foreach (CloudUser x in d.Users.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                List<DomainAudit.Finding> f = CloudChecks.ForUser(d, x);
                string worst = SectionPage.Worst(f);
                GridRow r = new GridRow(x.Name + (x.Guest ? " (guest)" : x.Shared ? " (" + x.Kind.ToLowerInvariant() + ")" : ""), x.Upn, CloudText.Date(d.SignInsRead ? x.LastSignIn : x.LastUse),
                    f.Count == 0 ? "None found" : string.Join("; ", f.Select(y => y.Title).ToArray())).WithTag(x);
                if (worst == "Critical" || worst == "High") r.Sev(Severity.Critical); else if (worst == "Medium") r.Sev(Severity.Warning);
                rows.Add(r);
            }
            DataGrid g = SectionPage.Table(rows, delegate (GridRow r) { userId = ((CloudUser)r.Tag).Id; page.Show(Users); }, 0, "Name|*", "Sign-in name|1.2*", (d.SignInsRead ? "Last sign-in" : "Last activity") + "|100", "Problems|1.8*");
            Action apply = delegate { userFilter = filter.Text.Trim(); g.ItemsSource = rows.Where(r => r.Matches(userFilter)).ToList(); };
            filter.TextChanged += delegate { apply(); };
            if (!string.IsNullOrEmpty(userFilter)) filter.Text = userFilter;
            if (focusFilter) filter.Loaded += delegate { filter.Focus(); filter.SelectAll(); };
            focusFilter = false;
            return g;
        }

        string NoUse { get { return d.NamesHidden ? "Can't be shown while the tenant hides names in usage reports. See Not collected." : "Not in the usage report"; } }

        static string Join(string between, params string[] parts) { string s = string.Join(between, parts.Where(p => !string.IsNullOrEmpty(p)).ToArray()); return s.Length == 0 ? "-" : s; }

        void OneUser(StackPanel sp, CloudUser u)
        {
            sp.Children.Add(SectionPage.Toolbar(fromReport && reports.OpenTitle != null ? U.Btn(reports.OpenTitle, Glyph.Back, delegate { fromReport = false; reports.Return(); }, "Btn") : null,
                U.Btn("All users", fromReport ? Glyph.List : Glyph.Back, delegate { userId = null; fromReport = false; page.Show(Users); }, "Btn")));
            sp.Children.Add(U.Text(u.Name, 22, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.M(U.Value(u.Upn), 0, 2, 0, 14));
            List<DomainAudit.Finding> f = CloudChecks.ForUser(d, u);
            SectionPage.Findings(sp, f, null, "Nothing wrong was found with this account." + (d.Errors.Count > 0 ? " Some parts could not be read, see Not collected." : "") + " Check Service health next.");
            List<ServiceState> down = d.Services == null ? new List<ServiceState>() : d.Services.Where(s => !s.Healthy).ToList();
            if (down.Count > 0) sp.Children.Add(Link("Microsoft also reports a problem with " + string.Join(", ", down.Select(s => s.Name).ToArray()) + ", which can affect this user.", Health));

            sp.Children.Add(SectionPage.Block("Profile", Glyph.User, SectionPage.Kv(
                "Job", Join(", ", u.JobTitle, u.Department, u.Company), "Manager", !d.ManagersRead ? "Could not be read" : u.Manager == null ? "None" : u.Manager.Name + " (" + u.Manager.Upn + ")" + (u.Manager.Enabled ? "" : ", blocked"),
                "Direct reports", !d.ManagersRead ? "Could not be read" : u.Team.Count == 0 ? "None" : string.Join(", ", u.Team.Select(x => x.Name).ToArray()),
                "Place", Join(", ", u.Office, u.City, u.State, u.Country), "Contact", Join(", ", u.Mail, u.Mobile),
                "Employee", Join(", ", u.EmployeeId == null ? null : "ID " + u.EmployeeId, u.EmployeeType, u.Hired.HasValue ? "since " + CloudText.Date(u.Hired) : null))));
            sp.Children.Add(SectionPage.Block("Account", Glyph.Key, SectionPage.Kv(
                "Sign-in", u.Enabled ? "Allowed" : u.Shared ? "Blocked, which is normal for a shared mailbox" : "Blocked",
                "Type", u.Kind + (u.Synced ? ", synced from Active Directory" : ", cloud only"),
                "Created", CloudText.Date(u.Created),
                "Last use of a service", CloudText.Date(u.LastUse),
                "Last sign-in", !d.SignInsRead ? NoSignIns : u.LastSignIn.HasValue ? CloudText.Date(u.LastSignIn) : "Never",
                "Password", (u.PasswordChanged.HasValue ? "Changed " + CloudText.Date(u.PasswordChanged) : "Change date not known") + (u.NeverExpires ? ", never expires" : "") + (u.WeakAllowed ? ", weak passwords allowed" : ""),
                "Password reset", u.SsprEnabled == null ? "Could not be read" : !u.SsprEnabled.Value ? "Not allowed by themselves" : u.SsprRegistered == true ? "Set up" : "Allowed, but not set up",
                "Invitation", !u.Guest ? null : u.Invitation == "PendingAcceptance" ? "Not accepted yet" : u.Invitation,
                "MFA methods", u.MfaCapable == null ? "Could not be read" : u.Methods.Count == 0 ? "None" : string.Join(", ", u.Methods.Select(CloudText.Words).ToArray()),
                "Admin roles", d.Roles == null ? "Could not be read" : u.Roles.Count == 0 ? "None" : string.Join(", ", u.Roles.ToArray()),
                "Usage location", u.UsageLocation,
                "Licenses", u.SkuIds.Count == 0 ? "None" : string.Join(", ", u.SkuIds.Distinct().Select(x => d.SkuName(x) + (u.GroupSkus.Contains(x) ? " (by group)" : "")).ToArray()))));
            sp.Children.Add(SectionPage.Block("Storage", Glyph.Cloud, SectionPage.Kv(
                "Mailbox", u.Mailbox == null ? NoUse : CloudText.Size(u.Mailbox.Used) + " of " + CloudText.Size(u.Mailbox.StopAllAt) + (u.Mailbox.Archive ? ", archive on" : ", no archive"),
                "OneDrive", u.Drive == null ? NoUse : CloudText.Size(u.Drive.Used) + " of " + CloudText.Size(u.Drive.Quota) + ", " + u.Drive.Files.ToString("N0", CultureInfo.CurrentCulture) + " files")));
            if (d.Exchange != null)
            {
                ExchangeBox own = d.Exchange.Boxes.FirstOrDefault(b => b.User == u);
                List<MailAccess> can = d.Exchange.Access.Where(a => a.User == u).ToList();
                if (own != null)
                    sp.Children.Add(SectionPage.Block("Who else can use this mailbox", Glyph.Key, SectionPage.TableOrNone(own.Access.Select(a => new GridRow(a.Name, a.Address, a.Right, a.State).WithTag(a.User == null ? null : a.User.Upn)).ToList(), OpenOwner, "Nobody.", "Person or group|*", "Address|1.2*", "Right|140", "State|90")));
                if (own != null && (own.ForwardTo != null || own.Rules.Count > 0))
                    sp.Children.Add(SectionPage.Block("Forwarding", Glyph.Link, SectionPage.TableOrNone((own.ForwardTo == null ? new GridRow[0] : new GridRow[] { new GridRow("All mail", own.ForwardTo, own.ForwardOutside ? "Outside" : "Inside", "On") })
                        .Concat(own.Rules.Select(r => new GridRow("Rule: " + r.Name, string.Join(", ", r.To.ToArray()), r.Outside ? "Outside" : "Inside", r.Enabled ? "On" : "Off"))).ToList(), null, "None.", "What|*", "To|1.4*", "Where|90", "State|70")));
                if (can.Count > 0)
                    sp.Children.Add(SectionPage.Block("Mailboxes this person can use", Glyph.Mail, SectionPage.TableOrNone(can.Select(a => new GridRow(a.Box.Name, a.Box.Address, a.Box.Kind, a.Right).WithTag(a.Box.Upn)).ToList(), OpenOwner, "None.", "Mailbox|*", "Address|1.2*", "Type|110", "Right|140")));
            }
            if (d.MembersRead)
                sp.Children.Add(SectionPage.Block("Groups and teams", Glyph.Group, SectionPage.TableOrNone(u.Groups.Union(u.Owned).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(x =>
                    new GridRow(x.Name, x.Kind + (x.IsTeam ? ", team" : ""), u.Owned.Contains(x) ? "Owner" : "Member", x.Dynamic ? "By rule" : x.Synced ? "Active Directory" : "Assigned", x.RoleAssignable ? "Can hold admin roles" : x.SkuIds.Count > 0 ? "Gives licenses" : "")).ToList(),
                    null, "No groups.", "Group|1.4*", "Type|170", "Role|80", "Membership|130", "Note|150")));
            sp.Children.Add(SectionPage.Block("Devices managed by Intune", Glyph.Computer, DeviceTable(u.Devices, false)));
            if (d.EntraDevices != null)
                sp.Children.Add(SectionPage.Block("Devices in Entra ID", Glyph.Computer, SectionPage.TableOrNone(u.Registered.Select(x => new GridRow(x.Name, x.Os + " " + x.Version, x.Join, x.Compliant == null ? "-" : YesNo(x.Compliant), CloudText.Date(x.LastSignIn), x.Enabled ? "Yes" : "No")).ToList(),
                    null, "No devices.", "Device|*", "System|180", "Join type|170", "Compliant|90", "Last sign-in|110", "Enabled|80")));
            OfficeInstall[] office = d.Installs == null ? new OfficeInstall[0] : d.Installs.Where(x => u.Upn.Equals(x.Owner, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (office.Length > 0)
                sp.Children.Add(SectionPage.Block("Office installations", Glyph.List, SectionPage.Table(office.Select(x => new GridRow(x.Product, x.Windows.ToString(), x.Mac.ToString(), x.Ios.ToString(), x.Android.ToString(), CloudText.Date(x.Last))).ToList(), null, 0,
                    "Product|*", "Windows|80", "Mac|70", "iPhone, iPad|100", "Android|80", "Last activated|120")));
            insights.OneUser(sp, u);
        }

        // ------------------------------------------------------------ data of each service

        /// <summary>Adds the tables of an area. With no panel it only answers whether anything of the area was read.</summary>
        bool Tables(StackPanel sp, string area)
        {
            bool any = false;
            Action<string, string, bool, Func<UIElement>> add = delegate (string title, string glyph, bool read, Func<UIElement> make)
            {
                if (!read) return;
                any = true;
                if (sp != null) sp.Children.Add(SectionPage.Block(title, glyph, make()));
            };
            switch (area)
            {
                case CloudChecks.Entra:
                    add("Tenant", Glyph.Info, d.Users != null, () => SectionPage.Kv("Users", N(d.Users.Count(u => !u.Guest)) + " members, " + N(d.Users.Count(u => u.Guest)) + " guests",
                        "Security defaults", d.SecurityDefaults == null ? "Could not be read" : d.SecurityDefaults.Value ? "On" : "Off",
                        "Directory sync", !d.Synced ? "Not used" : "Last run " + (d.LastSync.HasValue ? SectionPage.Ago(d.LastSync.Value.ToLocalTime()) : "unknown")));
                    add("Admin roles", Glyph.Shield, d.Roles != null, () => SectionPage.TableOrNone(d.Roles.OrderByDescending(r => r.Privileged).ThenBy(r => r.Name)
                        .Select(r => new GridRow(r.Name, r.Privileged ? "High" : "", N(r.UserIds.Count), N(r.Apps), Names(r.UserIds))).ToList(), null, "No role has members.", "Role|1.2*", "Privilege|80", "People|70", "Apps|60", "Members|2*"));
                    add("Conditional Access", Glyph.Lock, d.Policies != null, () => SectionPage.TableOrNone(d.Policies.Select(p => new GridRow(p.Name, p.StateText, p.AllUsers ? "All users" : "Selected users", p.AllApps ? "All apps" : "Selected apps",
                        p.Blocks ? "Block" : p.RequiresMfa ? "Require MFA" : "Other", N(p.ExcludedUsers) + " users, " + N(p.ExcludedGroups) + " groups or roles")).ToList(), null, "No policies.", "Policy|1.6*", "State|100", "Users|120", "Apps|120", "Action|110", "Excluded|*"));
                    add("App permissions approved by users or admins", Glyph.Link, d.Grants != null, () => SectionPage.TableOrNone(d.Grants.Select(g =>
                    {
                        GridRow r = new GridRow(g.App, g.Scope, g.Everyone ? "Everyone" : N(g.Users) + " user(s)");
                        return CloudChecks.Powerful(g) ? r.Sev(Severity.Warning) : r;
                    }).ToList(), null, "Only Microsoft's own apps have permissions.", "App|*", "Permission|*", "Approved for|120"));
                    add("App registrations", Glyph.Key, d.Apps != null, () => SectionPage.TableOrNone(d.Apps.Where(a => a.Credentials > 0).OrderBy(a => a.LastExpiry)
                        .Select(a => new GridRow(a.Name, N(a.Credentials), CloudText.Date(a.LastExpiry))).ToList(), null, "No app has a secret or certificate.", "App|*", "Secrets and certificates|170", "Last one expires|140"));
                    break;
                case CloudChecks.Exchange:
                    add("Mail domains", Glyph.Dns, d.Domains != null, () => SectionPage.TableOrNone(d.Domains.Select(m => !m.Checked ? new GridRow(m.Name, "Not checked", "Not checked", "Not checked") :
                        new GridRow(m.Name, m.SpfCount > 1 ? N(m.SpfCount) + " records" : m.Spf ?? "Missing", m.Dkim ? "Set up" : m.UsesMicrosoft ? "Missing" : "Sent by another service", m.Dmarc ?? "Missing")).ToList(), null, "No custom mail domains.", "Domain|*", "SPF|1.5*", "DKIM|150", "DMARC|1.5*"));
                    add("Mailboxes, fullest first", Glyph.Mail, d.Mailboxes != null, () => Rows(d.Mailboxes.OrderByDescending(m => CloudText.Percent(m.Used, m.StopAllAt)).Select(m => Full(new GridRow(m.Name, m.Owner, CloudText.Size(m.Used),
                        CloudText.Percent(m.Used, m.StopAllAt) + "%", m.Archive ? "On" : "Off", CloudText.Date(m.LastActivity)).WithTag(m.Owner), CloudText.Percent(m.Used, m.StopAllAt))), "No mailboxes.", "Name|*", "Address|1.2*", "Size|90", "Used|70", "Archive|80", "Last activity|110"));
                    break;
                case CloudChecks.SharePoint:
                    add("Sharing and access", Glyph.Globe, d.SharePoint != null, () => SectionPage.Kv("External sharing", Sharing(d.SharePoint["sharingCapability"].Str), "Guests may reshare", YesNo(d.SharePoint["isResharingByExternalUsersEnabled"].Bool),
                        "Legacy authentication", YesNo(d.SharePoint["isLegacyAuthProtocolsEnabled"].Bool), "Sign out idle sessions", YesNo(d.SharePoint["idleSessionSignOut"]["isEnabled"].Bool)));
                    int unnamed = d.Sites == null || d.NamesHidden ? 0 : d.Sites.Count(x => x.Name == null && string.IsNullOrEmpty(x.Url));
                    if (sp != null && unnamed > 0)
                        sp.Children.Add(U.M(U.Banner("Microsoft gives the names of sites only for those the signed-in account can open. " + N(unnamed) + (unnamed == 1 ? " site has" : " sites have") + " no name here. Sign in with an account that is a member or site administrator of them to see it.", Glyph.Info, "InfoBg", "InfoFg"), 0, 0, 0, 14));
                    add("Sites, fullest first", Glyph.Folder, d.Sites != null, () => Rows(d.Sites.OrderByDescending(x => CloudText.Percent(x.Used, x.Quota)).ThenByDescending(x => x.Used).Select(x => Full(new GridRow(x.Label, string.IsNullOrEmpty(x.Template) ? "-" : x.Template, x.Owner, CloudText.Size(x.Used),
                        CloudText.Percent(x.Used, x.Quota) + "%", x.Files.ToString("N0", CultureInfo.CurrentCulture), x.LastActivity.HasValue ? CloudText.Date(x.LastActivity) : CloudText.NoActivity), CloudText.Percent(x.Used, x.Quota))), "No sites.", "Site|2*", "Type|130", "Owner|*", "Size|90", "Used|70", "Files|80", "Last activity|140"));
                    break;
                case CloudChecks.OneDrive:
                    add("OneDrives, fullest first", Glyph.Cloud, d.Drives != null, () => Rows(d.Drives.OrderByDescending(x => CloudText.Percent(x.Used, x.Quota)).Select(x => Full(new GridRow(x.Name, x.Owner, CloudText.Size(x.Used),
                        CloudText.Percent(x.Used, x.Quota) + "%", x.Files.ToString("N0", CultureInfo.CurrentCulture), x.LastActivity.HasValue ? CloudText.Date(x.LastActivity) : CloudText.NoActivity).WithTag(x.Owner), CloudText.Percent(x.Used, x.Quota))), "No OneDrives.", "Name|*", "Owner|1.2*", "Size|90", "Used|70", "Files|80", "Last activity|140"));
                    break;
                case CloudChecks.Teams:
                    add("Teams", Glyph.Group, d.Teams != null, () => Rows(d.Teams.Select(t =>
                    {
                        GridRow r = new GridRow(t.Name, t.Public ? "Public" : "Private", N(t.ActiveOwners), t.InReport ? N(t.Guests) : "-", !t.InReport ? "-" : t.LastActivity.HasValue ? CloudText.Date(t.LastActivity) : CloudText.NoActivity, Names(t.OwnerIds));
                        return t.ActiveOwners == 0 ? r.Sev(Severity.Warning) : r;
                    }), "No teams.", "Team|1.4*", "Access|80", "Active owners|100", "Guests|70", "Last activity|130", "Owners|1.4*"));
                    break;
                case CloudChecks.Intune:
                    add("Devices", Glyph.Computer, d.Devices != null, () => DeviceTable(d.Devices, true));
                    add("Compliance policies", Glyph.List, d.CompliancePolicies != null, () => SectionPage.TableOrNone(d.CompliancePolicies.Select(p => new GridRow(p.Name, p.Platform, p.Assignments == 0 ? "Not assigned" : N(p.Assignments) + " assignment(s)")).ToList(), null, "No policies.", "Policy|*", "Platform|160", "Assigned|160"));
                    add("Apple", Glyph.Key, d.ApnsRead, () => SectionPage.Kv("Push certificate", d.ApnsExpires.HasValue ? "Expires " + CloudText.Date(d.ApnsExpires) : "Not set up", "Apple Account", d.ApnsAppleId,
                        "App tokens", d.VppTokens == null ? "Could not be read" : N(d.VppTokens.Count)));
                    break;
                case CloudChecks.Licenses:
                    add("Subscriptions", Glyph.Key, d.Skus != null, () => SectionPage.TableOrNone(d.Skus.OrderByDescending(k => k.Used).Select(k => new GridRow(k.Name, N(k.Used), N(k.Enabled), k.Enabled > 0 ? N(Math.Max(0, k.Enabled - k.Used)) : "-", k.Status)).ToList(), null, "No subscriptions.", "License|*", "Assigned|90", "Bought|90", "Free|80", "Status|110"));
                    break;
            }
            return any;
        }

        FrameworkElement Rows(IEnumerable<GridRow> rows, string none, params string[] cols)
        {
            List<GridRow> l = rows.ToList();
            if (l.Count == 0) return U.Dim(none, 12.5);
            DataGrid g = SectionPage.Table(l, OpenOwner, 420, cols);
            return U.FilteredGrid(g, l, "Filter...");
        }

        FrameworkElement DeviceTable(List<CloudDevice> devices, bool owner)
        {
            return Rows(devices.OrderBy(v => v.Compliance == "noncompliant" ? 0 : 1).ThenBy(v => v.Name).Select(v =>
            {
                GridRow r = new GridRow(v.Name, owner ? v.Owner : "", (v.Os ?? "") + " " + v.Version, v.ComplianceText, v.IsWindows || v.IsMac ? YesNo(v.Encrypted) : "-", CloudText.Date(v.LastSync)).WithTag(owner ? v.Owner : null);
                return v.Jailbroken || v.Compliance == "noncompliant" ? r.Sev(Severity.Warning) : r;
            }), "No devices are managed by Intune.", "Device|*", owner ? "User|1.2*" : "|1", "System|1.2*", "Compliance|130", "Encrypted|90", "Last check-in|120");
        }

        static GridRow Full(GridRow r, int percent) { return percent >= 99 ? r.Sev(Severity.Critical) : percent >= 90 ? r.Sev(Severity.Warning) : r; }

        Dictionary<string, string> upnById;
        string Names(List<string> ids)
        {
            if (upnById == null)
            {
                upnById = new Dictionary<string, string>();
                if (d.Users != null) foreach (CloudUser u in d.Users) upnById[u.Id] = u.Upn;
            }
            string n;
            return string.Join(", ", ids.Select(i => upnById.TryGetValue(i, out n) ? n : i).ToArray());
        }

        static string Sharing(string s)
        {
            switch (s)
            {
                case "disabled": return "Off: only people in the organization";
                case "existingExternalUserSharingOnly": return "Existing guests only";
                case "externalUserSharingOnly": return "New and existing guests, who must sign in";
                case "externalUserAndGuestSharing": return "Anyone with the link, without signing in";
                default: return s;
            }
        }

        // ------------------------------------------------------------ service health and Secure Score

        void ServiceHealth(StackPanel sp)
        {
            if (d.Services == null) { sp.Children.Add(U.Dim("Service health could not be read. See Not collected.", 12.5)); return; }
            sp.Children.Add(U.M(U.Wrap(U.Dim("Known problems on Microsoft's side. If one matches what users report, there is nothing to fix in the tenant.", 12.5)), 0, 0, 0, 12));
            if (d.Issues != null)
                foreach (ServiceIssue i in d.Issues)
                {
                    StackPanel c = new StackPanel();
                    c.Children.Add(U.Wrap(U.Text(i.Impact, 13, FontWeights.Normal, "Text")));
                    c.Children.Add(U.M(U.Wrap(U.Dim(i.Service + "   ·   " + CloudText.Words(i.Kind) + "   ·   " + CloudText.Words(i.Status) + "   ·   " + i.Id + "   ·   since " +
                        (i.Started.HasValue ? SectionPage.Ago(i.Started.Value.ToLocalTime()) : "-") + ", updated " + (i.Updated.HasValue ? SectionPage.Ago(i.Updated.Value.ToLocalTime()) : "-"), 12)), 0, 8, 0, 0));
                    sp.Children.Add(SectionPage.Block(i.Title, i.Kind == "incident" ? Glyph.Error : Glyph.Info, c));
                }
            sp.Children.Add(SectionPage.Block("All services", Glyph.Server, SectionPage.TableOrNone(d.Services.OrderBy(s => s.Healthy).Select(s =>
            {
                GridRow r = new GridRow(s.Name, s.Healthy ? "Healthy" : CloudText.Words(s.Status));
                return s.Healthy ? r : r.Sev(Severity.Warning);
            }).ToList(), null, "No services.", "Service|*", "State|220")));
        }

        void SecureScore(StackPanel sp)
        {
            if (d.Controls == null) { sp.Children.Add(U.Dim("Secure Score could not be read. See Not collected.", 12.5)); return; }
            sp.Children.Add(U.M(U.Wrap(U.Dim("Microsoft checks these settings once a day, including Exchange and Teams policies that no read-only permission covers. Your score is " + d.Score.ToString("0.#", CultureInfo.CurrentCulture) + " of " +
                d.MaxScore.ToString("0.#", CultureInfo.CurrentCulture) + ". The items below are not counted as findings, and can overlap with them.", 12.5)), 0, 0, 0, 12));
            List<ScoreControl> open = d.Controls.Where(c => c.Gap > 0).ToList();
            if (open.Count == 0) { sp.Children.Add(U.Banner("Every control has full points.", Glyph.Check, "OkBg", "OkFg")); return; }
            const int cards = 40;
            foreach (ScoreControl c in open.Take(cards)) sp.Children.Add(AuditView.FindingCard(CloudChecks.FromScore(c), Open));
            if (open.Count > cards)
                sp.Children.Add(SectionPage.Block("Smaller improvements", Glyph.List, SectionPage.Table(open.Skip(cards).Select(c => new GridRow(c.Title, c.Area, "+" + c.Gap.ToString("0.#", CultureInfo.CurrentCulture))).ToList(), null, 420, "Control|*", "Area|130", "Points|80")));
        }

        // ------------------------------------------------------------ export

        /// <summary>Quoted, and with a leading ' where Excel would run the text as a formula (names come from the tenant).</summary>
        ExportTable Export()
        {
            ExportTable t = new ExportTable { Title = d.Sample ? "Microsoft 365 findings (sample)" : "Microsoft 365 findings", Subtitle = "What to fix in the tenant, and how.",
                SourceLabel = "Tenant", Source = d.TenantName ?? "Tenant", Read = d.Collected.ToLocalTime(), Headers = new[] { "Impact", "Area", "Finding", "Detail", "Recommended fix", "Affected" },
                TotalLabel = "Findings", Total = d.Findings.Count, Counts = new List<KeyValuePair<string, int>>() };
            foreach (string s in new[] { "Critical", "High", "Medium", "Low" })
                t.Counts.Add(new KeyValuePair<string, int>(s, d.Findings.FindAll(f => f.Severity == s).Count));
            if (d.Sample) t.Notes.Add("This is invented sample data, not a real tenant.");
            if (d.Errors.Count > 0) t.Notes.Add("Some parts could not be read. They are at the end of the list as \u201CNot collected\u201D.");
            foreach (DomainAudit.Finding f in d.Findings)
                t.Add(new[] { f.Severity, f.Category, f.Title, f.Detail, f.Recommendation, string.Join("; ", f.Affected.ToArray()) }, null);
            foreach (DomainAudit.CollectError e in d.Errors) t.Add(new[] { "Not collected", "", e.Check, e.Error, "", "" }, null);
            return t;
        }
    }
}
