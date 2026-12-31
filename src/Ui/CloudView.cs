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
        readonly CloudDash dash;
        string detail;                 // the finding that is open in a section: its key, "*" for all, "+" for the tips from Secure Score; null for the page itself
        bool plain;                    // the section shows its own page, not a list or a finding that was opened on it
        bool keepDetail;               // set while the section is shown to open a finding; a click on the menu goes back to the page
        string severity;               // the filter of "Findings"
        Action back; string backTo;    // from the open user back to the report or finding it was opened from
        string userId, userFilter;     // the user that is open in "Find a user", and the filter of the list behind it

        public FrameworkElement Root { get { return page.Root; } }

        /// <param name="shown">told which section is open</param>
        /// <param name="tenants">the switch to another tenant, null if none is saved</param>
        public CloudView(CloudData data, Window owner, Action reload, Action signOut, Action readExchange, Action<List<CloudSite>, bool> readSites, CloudView before, string start, Action<string> shown, Button tenants)
        {
            d = data; win = owner;
            reports = new CloudReportsView(d, delegate (string upn) { back = reports.Return; backTo = reports.OpenTitle; OpenUser(upn); }, delegate (string s)
            {
                if (reports.OpenTitle == null) { page.BackTo(s); return; }
                page.Mark(s);
                page.Show(s);
            });
            Action<DashPick> list = delegate (DashPick p) { reports.OpenPart(p, page.Current); };
            dash = new CloudDash { OpenList = list, OpenFinding = delegate (string key) { ShowDetail(page.Current, key); } };
            insights = new CloudInsights(d, Open, list);
            access = new CloudAccessView(d, Open, dash, readExchange, readSites, delegate { page.Show(CloudAccessView.Sites); });
            Count();
            StackPanel btns = U.Row(ExportFile.Button(Export, "Btn"), U.Btn(d.Sample ? "Close sample" : "Sign out", Glyph.Power, signOut, "Btn"));
            if (!d.Sample) btns.Children.Insert(1, U.Btn("Refresh", Glyph.Refresh, reload, "Btn"));
            if (tenants != null) btns.Children.Insert(0, tenants);
            foreach (FrameworkElement b in btns.Children) b.Margin = new Thickness(8, 0, 0, 0);
            page = new SectionPage("Microsoft 365", (d.TenantName ?? "Tenant") + "   ·   read-only   ·   read " + SectionPage.Ago(d.Collected.ToLocalTime()) +
                (d.SignedInAs == null ? "" : "   ·   " + d.SignedInAs), btns, Defs, "m365-sections", Build, false, shown);   // the sections are in the app's sidebar
            ExportFile.SetTenant(page.Root, d.TenantName ?? "Tenant");
            if (before != null) { userId = before.userId; userFilter = before.userFilter; detail = before.detail; keepDetail = detail != null; severity = before.severity; reports.CopyFrom(before.reports); access.CopyFrom(before.access); }
            page.Show(start);
        }

        /// <summary>Counts the findings of each section for the menu.</summary>
        void Count()
        {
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
        }

        /// <summary>The sections with the number of findings in each, for the menu.</summary>
        public List<SectionDef> Defs { get; private set; }

        public void Show(string section) { page.Show(section); }

        /// <summary>The sites are being read in the background.</summary>
        public bool Reading { set { access.Reading = value; if (value && plain && page.Current == CloudAccessView.Sites) { page.Mark(page.Current); page.BackTo(page.Current); } } }

        /// <summary>More of a site is known, while it is being read. An open site grows in place; other pages show it when they open.</summary>
        public void Live(SiteAccess a)
        {
            if (plain && page.Current == CloudAccessView.Sites) access.Live(a);
        }

        /// <summary>A read in the background put its results into the data. The page that is open is drawn again only when it shows them, so nobody is interrupted elsewhere.</summary>
        public void Updated(string section)
        {
            Count();
            string s = page.Current;
            if (!plain || s != section && s != "Overview" && s != "Findings") { page.Tell(); return; }
            if (s == CloudAccessView.Sites && access.Ended()) { page.Tell(); return; }
            page.Mark(s);
            page.BackTo(s);
        }

        /// <summary>Opens the list of users with the cursor in its filter.</summary>
        public void Search()
        {
            userId = null; focusFilter = true; back = null;
            page.Show(Users);
        }

        /// <summary>The heading a section has in the sidebar, null for the ones at the top.</summary>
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
            string open = keepDetail ? detail : null;
            detail = open; keepDetail = false;
            plain = false;
            if (reports.Shows(section)) { detail = null; return reports.Build(sp); }
            if (open != null) { Detail(sp, section, open); return null; }
            plain = true;
            switch (section)
            {
                case "Overview": Overview(sp); return null;
                case "Findings": AllFindings(sp); return null;
                case Users: return FindUser(sp);
                case CloudReportsView.Section: return reports.Build(sp);
                case CloudAccessView.Mailboxes: access.BuildMailboxes(sp); return null;
                case CloudAccessView.Sites: access.BuildSites(sp); return null;
                case Missing:
                    SectionPage.NotCollected(sp, d.Errors, "Most gaps come from a missing role (Global Reader and Reports Reader cover everything here) or a missing license.");
                    return null;
            }
            Dashboard b = CloudDashboards.Make(d, section);
            if (!b.Any) { sp.Children.Add(U.Dim("This could not be read. See Not collected for the reason.", 12.5)); return null; }
            string about = section == Health ? "Known problems on Microsoft's side. If one matches what users report, there is nothing to fix in the tenant." :
                section == Score ? "Microsoft checks these settings once a day, including Exchange and Teams policies that no read-only permission covers. They can overlap with the findings." : CloudInsights.About(section);
            if (about != null) sp.Children.Add(U.M(U.Wrap(U.Dim(about, 12.5)), 0, -6, 0, 12));
            if (Array.IndexOf(new[] { CloudChecks.Exchange, CloudChecks.SharePoint, CloudChecks.OneDrive, CloudInsights.Usage, CloudInsights.Mail, CloudInsights.Sharing }, section) >= 0) CloudInsights.HiddenNames(sp, d);
            int unnamed = section != CloudChecks.SharePoint || d.Sites == null || d.NamesHidden ? 0 : d.Sites.Count(x => x.Name == null && string.IsNullOrEmpty(x.Url));
            if (unnamed > 0)
                sp.Children.Add(U.Banner("Microsoft gives the names of sites only for those the signed-in account can open. " + N(unnamed) + (unnamed == 1 ? " site has" : " sites have") + " no name here. Sign in with an account that is a member or site administrator of them to see it.", Glyph.Info, "InfoBg", "InfoFg"));
            if (section == CloudInsights.Mail && d.Traces == null) sp.Children.Add(U.Banner("The message trace could not be read, so delivery and spam aren't shown. See Not collected for what to do.", Glyph.Info, "InfoBg", "InfoFg"));
            dash.Build(sp, b, FindingsOf(section), Tips(section).Count, insights.Trends(section));
            return null;
        }

        // ------------------------------------------------------------ findings

        /// <summary>What needs attention in a section, the worst first.</summary>
        List<DomainAudit.Finding> FindingsOf(string section)
        {
            switch (section)
            {
                case "Overview": case "Findings": return d.Findings;
                case CloudAccessView.Mailboxes: case CloudAccessView.Sites: return CloudAccessView.Of(d, section);
                case CloudInsights.Alerts: return CloudInsights.OpenAlerts(d);
                case Health: return d.Issues == null ? new List<DomainAudit.Finding>() : d.Issues.OrderBy(i => i.Kind == "incident" ? 0 : 1).Select(Problem).ToList();
                case Score: return d.Controls == null ? new List<DomainAudit.Finding>() : d.Controls.Where(c => c.Gap > 0).OrderByDescending(c => c.Gap).Select(CloudChecks.FromScore).ToList();
                default: return CloudInsights.Sections.Contains(section) ? CloudInsights.Of(d, section) : Of(section);
            }
        }

        /// <summary>Settings of a service that Secure Score would give more points for.</summary>
        List<DomainAudit.Finding> Tips(string section)
        {
            return d.Controls == null ? new List<DomainAudit.Finding>() : d.Controls.Where(c => c.Area == section && c.Gap > 0).OrderByDescending(c => c.Gap).Select(CloudChecks.FromScore).ToList();
        }

        static DomainAudit.Finding Problem(ServiceIssue i)
        {
            return new DomainAudit.Finding
            {
                Id = "M365-" + i.Id, Severity = i.Kind == "incident" ? "High" : "Medium", Category = i.Service, Title = i.Title,
                Detail = i.Impact + "\n" + CloudText.Words(i.Kind) + " " + i.Id + ", " + CloudText.Words(i.Status).ToLowerInvariant() + ", since " + (i.Started.HasValue ? SectionPage.Ago(i.Started.Value.ToLocalTime()) : "-") + ", updated " + (i.Updated.HasValue ? SectionPage.Ago(i.Updated.Value.ToLocalTime()) : "-") + ".",
                Recommendation = "Microsoft is working on it, so there is nothing to change in the tenant. Tell the people who are affected, and look here again later.",
                Link = "https://admin.microsoft.com/#/servicehealth", LinkText = "Open Service health"
            };
        }

        void ShowDetail(string section, string key) { if (detail == null) page.Mark(section); detail = key; keepDetail = true; page.Show(section); }

        /// <summary>One finding with its fix, or all of a section, with the way back.</summary>
        void Detail(StackPanel sp, string section, string key)
        {
            for (int i = sp.Children.Count - 1; i >= 0; i--)   // the way back names the section
                if (sp.Children[i] is TextBlock && ((TextBlock)sp.Children[i]).Text == section) sp.Children.RemoveAt(i);
            List<DomainAudit.Finding> all = FindingsOf(section), tips = Tips(section), show = key == "*" ? all : key == "+" ? tips : all.Where(f => CloudDash.Key(f) == key).ToList();
            sp.Children.Add(SectionPage.Toolbar(U.Btn(section, Glyph.Back, delegate { page.BackTo(section); }, "GhostBtn"),
                key == "*" || section == "Findings" || all.Count < 2 ? null : U.Btn("All " + N(all.Count), Glyph.List, delegate { ShowDetail(section, "*"); }, "Btn")));
            if (key == "*" || key == "+") sp.Children.Add(U.M(U.Text(key == "*" ? "Needs attention: " + section : "More from Microsoft Secure Score", 18, FontWeights.SemiBold, "Text"), 0, 0, 0, 12));
            if (show.Count == 0) sp.Children.Add(U.Banner("This is fixed: the last read no longer found it.", Glyph.Check, "OkBg", "OkFg"));
            const int cards = 40;
            foreach (DomainAudit.Finding f in show.Take(cards))
                sp.Children.Add(AuditView.FindingCard(f, delegate (string kind, string upn) { OpenUser(upn, delegate { ShowDetail(section, key); }, key == "*" || key == "+" ? section : f.Title); }));
            if (show.Count > cards) sp.Children.Add(U.M(U.Dim(N(show.Count - cards) + " more with less impact are not shown here." + (section == Score ? " \u201CCan be improved\u201D on the page before lists all of them." : ""), 12.5), 0, 4, 0, 0));
        }

        /// <summary>Every finding in one line, by service. The tiles on top filter by impact.</summary>
        void AllFindings(StackPanel sp)
        {
            if (d.Findings.Count == 0) { sp.Children.Add(U.Banner("No findings. Every check that could run passed.", Glyph.Check, "OkBg", "OkFg")); return; }
            FillPanel tiles = new FillPanel { FillLast = true, Margin = new Thickness(0, 0, -12, 0) };
            foreach (string s in new[] { null, "Critical", "High", "Medium", "Low" })
            {
                string sev = s;
                int n = s == null ? d.Findings.Count : d.Findings.Count(f => f.Severity == sev);
                Button b = DashboardView.Tile(s == null ? Glyph.List : s == "Critical" ? Glyph.Error : s == "Low" ? Glyph.Info : Glyph.Warning, N(n), s ?? "All findings", severity == s ? "showing" : n == 0 ? "none" : "show only these",
                    n == 0 ? (Severity?)null : s == "Critical" ? Severity.Critical : s == "High" ? Severity.Warning : (Severity?)null, delegate { severity = sev; page.Show("Findings"); });
                b.Margin = new Thickness(0, 0, 12, 12);
                tiles.Add(b);
            }
            sp.Children.Add(tiles);
            // two columns of about the same length: the next longest card goes to the shorter one
            StackPanel[] cols = { new StackPanel { Width = 480 }, new StackPanel { Width = 480 } };
            int[] length = { 0, 0 };
            foreach (IGrouping<string, DomainAudit.Finding> g in d.Findings.Where(f => severity == null || f.Severity == severity).GroupBy(f => f.Category).OrderByDescending(g => g.Count()))
            {
                int to = length[0] <= length[1] ? 0 : 1;
                Border card = DashboardView.Card(g.Key + "  (" + N(g.Count()) + ")", GlyphOf(g.Key), dash.Findings(g.ToList(), int.MaxValue, 0), 480);
                card.Width = double.NaN;
                cols[to].Children.Add(card);
                length[to] += g.Count() + 3;   // the header and the space around it take about three lines
            }
            FillPanel cards = new FillPanel { FillLast = true, Margin = new Thickness(0, 0, -12, 0) };
            foreach (StackPanel c in cols) if (c.Children.Count > 0) cards.Add(c);
            sp.Children.Add(cards);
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

            Dashboard score = CloudDashboards.Make(d, Score), health = CloudDashboards.Make(d, Health), entra = CloudDashboards.Make(d, CloudChecks.Entra);
            int open = d.Alerts == null ? 0 : d.Alerts.Count(a => a.Open);
            sp.Children.Add(dash.Hero(d.Findings, new List<DashNumber> { score.Readings[0], health.Readings[0],
                new DashNumber { Label = "Security alerts", Value = d.Alerts == null ? "-" : N(open), Sub = d.Alerts == null ? "not collected" : open == 0 ? "nothing to do" : "open, from Defender", Tone = d.Alerts == null ? Tone.Off : open == 0 ? Tone.Good : Tone.Bad, Pick = new DashPick { Report = "alerts-open" } },
                entra.Readings[0] }, "The tenant looks well"));

            Button find = U.Btn("Find a user and see what is wrong", Glyph.Search, delegate { userId = null; page.Show(Users); }, "AccentBtn");
            find.HorizontalAlignment = HorizontalAlignment.Left;
            find.Margin = new Thickness(0, 2, 0, 0);
            if (d.Users != null) sp.Children.Add(find);

            sp.Children.Add(U.M(U.Text("The tenant at a glance", 16, FontWeights.SemiBold, "Text"), 0, 18, 0, 2));
            sp.Children.Add(U.M(U.Dim("Click a number to see who or what is behind it.", 12.5), 0, 0, 0, 10));
            sp.Children.Add(CloudBirdsEye.Build(d, delegate (string id) { reports.OpenPart(new DashPick { Report = id }, "Overview"); }, delegate (string s) { page.Show(s); }));

            sp.Children.Add(U.M(SectionPage.Block("Fix first", Glyph.Warning, dash.Findings(d.Findings, 8, 0)), 0, 14, 0, 0));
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
        void Open(string kind, string upn) { OpenUser(upn, null, null); }

        void OpenUser(string upn, Action from, string title) { back = from; backTo = title; OpenUser(upn); }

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
            back = null;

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
            sp.Children.Add(SectionPage.Toolbar(back != null ? U.Btn(backTo, Glyph.Back, delegate { Action go = back; back = null; go(); }, "Btn") : null,
                U.Btn("All users", back != null ? Glyph.List : Glyph.Back, delegate { userId = null; back = null; page.Show(Users); }, "Btn")));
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
