using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ADDoctor.Cloud;

namespace ADDoctor
{
    /// <summary>"Mailbox access" and "Site access": who can open what. Both are read when the user asks for it, because they take longer than the rest.</summary>
    public class CloudAccessView
    {
        public const string Mailboxes = "Mailbox access", Sites = "Site access";
        const int MaxRows = 20000;
        static readonly string[] MailIds = { "FORWARD-OUTSIDE", "SHARED-SIGNIN", "ACCESS-LEFT", "ACCESS-MANY" }, SiteIds = { "LINK-ANYONE", "SITE-EVERYONE" };

        readonly CloudData d;
        readonly Action<string, string> openUser;
        readonly CloudDash dash;
        readonly Action readExchange;
        readonly Action<List<CloudSite>, bool> readSites;   // true: go on where the last read of them stopped
        readonly Action again;
        string site;                    // the open site, also while it is being read for the first time
        SiteAccess on;                  // the state of it that is on the page, null when another page is
        ObservableCollection<GridRow> rows;
        ContentControl head;            // its buttons and numbers, which change while it is being read
        public bool Reading;

        public CloudAccessView(CloudData data, Action<string, string> openUser, CloudDash dash, Action readExchange, Action<List<CloudSite>, bool> readSites, Action showSites)
        {
            d = data; this.openUser = openUser; this.dash = dash; this.readExchange = readExchange; this.readSites = readSites; again = showSites;
        }

        public void CopyFrom(CloudAccessView o) { site = o.site; Reading = o.Reading; }

        public static List<DomainAudit.Finding> Of(CloudData d, string section)
        {
            string[] ids = section == Mailboxes ? MailIds : SiteIds;
            return d.Findings.Where(f => ids.Contains(f.Id.Substring(5))).ToList();
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static void Intro(StackPanel sp, string text) { sp.Children.Add(U.M(U.Wrap(U.Dim(text, 12.5)), 0, 0, 0, 12)); }

        static UIElement Left(params UIElement[] items) { StackPanel r = U.Row(items); r.Margin = new Thickness(0, 0, 0, 14); return r; }

        // ------------------------------------------------------------ mailboxes

        public void BuildMailboxes(StackPanel sp)
        {
            ExchangeData x = d.Exchange;
            if (x == null) { MailSetup(sp); return; }
            Intro(sp, "Who can open or send from the mailbox of somebody else, and where mail is forwarded to. Read from Exchange Online " + SectionPage.Ago(x.Read.ToLocalTime()) + ".");
            if (!d.Sample) sp.Children.Add(Left(U.Btn("Read again from Exchange", Glyph.Refresh, readExchange, "Btn")));
            dash.Build(sp, CloudDashboards.Make(d, Mailboxes), Of(d, Mailboxes), 0, x.Changes == null ? null : Changes(x.Changes));
        }

        Border Changes(List<AccessChange> l)
        {
            List<AccessChange> people = l.Where(c => !c.System).ToList();
            if (people.Count == 0) return null;
            // one column per week keeps 90 days readable
            DateTime end = d.Exchange.Read.ToLocalTime().Date;
            List<Charts.Column> weeks = new List<Charts.Column>();
            for (int w = ExchangeReader.ChangeDays / 7; w >= 0; w--)
            {
                DateTime to = end.AddDays(1 - 7 * w), from = to.AddDays(-7);
                int plus = people.Count(c => c.Added && c.When.ToLocalTime() >= from && c.When.ToLocalTime() < to), minus = people.Count(c => !c.Added && c.When.ToLocalTime() >= from && c.When.ToLocalTime() < to);
                Charts.Column col = new Charts.Column { Label = from.ToString("d MMM", CultureInfo.CurrentCulture), Top = plus + minus == 0 ? "" : N(plus + minus), Highlight = true, Click = delegate { dash.OpenList(new DashPick { Report = "access-changes", Label = "week of " + from.ToString("d MMM", CultureInfo.CurrentCulture), Only = (z, c) => !((AccessChange)c).System && ((AccessChange)c).When.ToLocalTime() >= from && ((AccessChange)c).When.ToLocalTime() < to }); }, Tip = N(plus) + " given, " + N(minus) + " removed" };
                col.Parts.Add(new DashItem("Removed", minus, DashboardService.Gray, null));
                col.Parts.Add(new DashItem("Given", plus, DashboardService.Blue, null));
                weeks.Add(col);
            }
            StackPanel chart = new StackPanel();
            chart.Children.Add(U.M(Charts.Key(new DashItem("Given", 0, DashboardService.Blue, null), new DashItem("Removed", 0, DashboardService.Gray, null)), 0, 0, 0, 8));
            chart.Children.Add(Charts.Columns(weeks, 160));
            return U.TitledCard("Permission changes by people, per week", Glyph.Clock, chart, null);
        }

        void MailSetup(StackPanel sp)
        {
            Intro(sp, "Shows who can open each mailbox (Full Access), who can send from it (Send As, Send on Behalf), where mail is forwarded to, inbox rules that forward, mail flow rules, connectors, and who changed permissions.");
            StackPanel s = new StackPanel();
            s.Children.Add(U.Wrap(U.Text("Microsoft offers this only through its Exchange Online PowerShell module, not through the read-only connection AD Doctor uses for the rest. AD Doctor runs commands that read, and loads no others.", 13, FontWeights.Normal, "Text")));
            s.Children.Add(U.M(U.Text("1.  Once on this PC: open Windows PowerShell and run", 13, FontWeights.SemiBold, "Text"), 0, 14, 0, 6));
            TextBox cmd = U.Value(ExchangeReader.Install);
            Button copy = U.Btn("Copy", Glyph.Copy, delegate { try { Clipboard.SetText(ExchangeReader.Install); } catch (System.Runtime.InteropServices.ExternalException) { } }, "Btn");
            copy.Margin = new Thickness(10, 0, 0, 0);
            s.Children.Add(U.Row(cmd, copy));
            s.Children.Add(U.M(U.Wrap(U.Text("2.  Read from Exchange. A PowerShell window opens and Microsoft asks you to sign in once more.", 13, FontWeights.SemiBold, "Text")), 0, 14, 0, 6));
            Button go = U.Btn("Read from Exchange", Glyph.Mail, readExchange, "AccentBtn");
            go.HorizontalAlignment = HorizontalAlignment.Left;
            s.Children.Add(go);
            s.Children.Add(U.M(U.Wrap(U.Dim("Global Reader covers most of it. Send As and inbox rules can need the Exchange Administrator role; what your account may not read is listed under Not collected. Every mailbox is asked on its own, so a tenant with hundreds of them takes several minutes.", 12.5)), 0, 12, 0, 0));
            sp.Children.Add(SectionPage.Block("Read it from Exchange Online", Glyph.Mail, s));
        }

        FrameworkElement Table(List<GridRow> rows, string none, params string[] cols)
        {
            if (rows.Count == 0) return U.Dim(none, 12.5);
            return U.FilteredGrid(SectionPage.Table(rows, delegate (GridRow r) { string who = r.Tag as string; if (who != null && who.IndexOf('@') > 0) openUser("user", who); }, 420, cols), rows, "Filter...");
        }

        // ------------------------------------------------------------ sites

        public void BuildSites(StackPanel sp)
        {
            if (d.Sites == null) { sp.Children.Add(U.Dim("The sites could not be read. See Not collected.", 12.5)); return; }
            CloudInsights.HiddenNames(sp, d);
            SiteAccess a;
            on = null;
            if (site != null && d.SiteAccess.TryGetValue(site, out a)) { OneSite(sp, a); return; }
            if (!Reading) site = null;
            Intro(sp, "Who can open each SharePoint site, which files and folders are shared, and with whom. AD Doctor looks at names and sharing, never at what is in a file. Only the sites your account can open can be read, and Microsoft shows all permissions only to owners of a site.");
            List<CloudSite> sites = d.Sites.Where(SiteReader.CanRead).OrderByDescending(s => s.Used).ToList();
            List<SiteAccess> read = d.SiteAccess.Values.ToList();
            const int some = 25;
            if (!d.Sample && sites.Count > 0 && !Reading)
            {
                List<CloudSite> part = sites.Where(s => d.SiteAccess.ContainsKey(s.Id) && d.SiteAccess[s.Id].More).ToList();
                Button first = sites.Count > some ? U.Btn("Read the " + some + " largest sites", Glyph.Folder, delegate { readSites(sites.Take(some).ToList(), false); }, "AccentBtn") : null;
                Button all = U.Btn(sites.Count > some ? "Read all " + N(sites.Count) + " sites" : "Read the sites", Glyph.Folder, delegate { readSites(sites, false); }, first == null ? "AccentBtn" : "Btn");
                if (first != null) all.Margin = new Thickness(8, 0, 0, 0);
                StackPanel bar = (StackPanel)(first == null ? Left(all) : Left(first, all));
                if (part.Count > 0) bar.Children.Insert(0, U.M(U.Btn(part.Count == 1 ? "Continue with " + part[0].Label : "Continue with " + N(part.Count) + " sites", Glyph.Refresh, delegate { readSites(part, true); }, "Btn"), 0, 0, 8, 0));
                sp.Children.Add(bar);
                if (part.Count > 0) sp.Children.Add(U.Banner(part.Count == 1 ? part[0].Label + " is only partly read. Continue goes on where the read stopped." : N(part.Count) + " sites are only partly read, because they are very large or the read was cancelled. Continue goes on where the read stopped.", Glyph.Info, "InfoBg", "InfoFg"));
            }
            if (read.Count > 0)
            {
                List<SitePermission> p = read.SelectMany(x => x.Permissions).ToList();
                int anyone = p.Count(x => x.Link && x.Kind == "Anyone"), guests = p.Count(x => x.Guests);
                List<DashNumber> n = new List<DashNumber> {
                    Number("Sites read", N(read.Count(x => x.Permissions.Count > 0)), "of " + N(d.Sites.Count), Tone.Good, "access-sites"),
                    Number("Shared files and folders", N(read.Sum(x => x.Shared)), "of " + N(read.Sum(x => x.Items)) + " looked at", Tone.One, "access-files"),
                    Number("Links for anyone", N(anyone), anyone > 0 ? "work without sign-in" : "none", anyone > 0 ? Tone.Bad : Tone.Good, "links-anyone"),
                    Number("Given to outsiders", N(guests), guests > 0 ? "guests or outside addresses" : "none", guests > 0 ? Tone.Warn : Tone.Good, "access-outside") };
                List<DomainAudit.Finding> f = Of(d, Sites);
                sp.Children.Add(dash.Hero(f, n, "Sharing looks well"));
                if (f.Count > 0) sp.Children.Add(SectionPage.Block("Needs attention", Glyph.Warning, dash.Findings(f, 7, 0)));
            }
            List<GridRow> rows = d.Sites.OrderByDescending(s => s.Used).Select(s =>
            {
                SiteAccess x;
                if (!d.SiteAccess.TryGetValue(s.Id, out x)) return new GridRow(s.Label, CloudText.Size(s.Used), SiteReader.CanRead(s) ? "Not read yet" : "Can't be read", "-", "-", "-").WithTag(s);
                bool none = x.Permissions.Count == 0;
                GridRow r = new GridRow(s.Label, CloudText.Size(s.Used), x.Error ?? (x.More ? "Partly read" : "Read"), none ? "-" : N(x.Shared), none ? "-" : N(x.Count("Anyone")), none ? "-" : N(x.Permissions.Count(p => p.Guests))).WithTag(s);
                return x.Count("Anyone") > 0 ? r.Sev(Severity.Warning) : r;
            }).ToList();
            sp.Children.Add(U.M(U.Dim("Double-click a site to see its permissions.", 12.5), 0, 0, 0, 8));
            sp.Children.Add(SectionPage.Block("Sites", Glyph.Globe, rows.Count == 0 ? (FrameworkElement)U.Dim("No sites.", 12.5) : U.FilteredGrid(SectionPage.Table(rows, delegate (GridRow r)
            {
                CloudSite s = (CloudSite)r.Tag;
                if (!SiteReader.CanRead(s)) return;
                if (!Reading || d.SiteAccess.ContainsKey(s.Id)) site = s.Id;
                if (d.SiteAccess.ContainsKey(s.Id)) again(); else if (!d.Sample) readSites(new List<CloudSite> { s }, false);
            }, 520, "Site|2*", "Size|90", "State|1.4*", "Shared items|100", "Anyone links|100", "Outsiders|90"), rows, "Filter sites...")));
        }

        void OneSite(StackPanel sp, SiteAccess a)
        {
            on = a;
            head = new ContentControl();
            sp.Children.Add(head);
            Head();
            List<SitePermission> all = a.Permissions.Where(p => p.Item == null).ToList(), items = a.Permissions.Where(p => p.Item != null).ToList();
            sp.Children.Add(SectionPage.Block("Who can open the libraries", Glyph.Group, Table(all.Select(p => new GridRow(p.Library, Given(p), p.For, p.Right)).ToList(), "Nothing could be read.", "Library|*", "Given to|150", "Who|2*", "Right|110")));
            rows = new ObservableCollection<GridRow>(items.OrderBy(p => p.Link && p.Kind == "Anyone" ? 0 : p.Guests ? 1 : 2).ThenBy(p => p.Item, StringComparer.CurrentCultureIgnoreCase).Take(MaxRows).Select(Row));
            StackPanel files = new StackPanel();
            if (items.Count > MaxRows) files.Children.Add(U.M(U.Wrap(U.Dim("The table shows the first " + N(MaxRows) + " of " + N(items.Count) + " rows. Detailed reports > Shared files and folders has all of them.", 12.5)), 0, 0, 0, 10));
            files.Children.Add(rows.Count == 0 && !Reading && !a.More ? (UIElement)U.Dim("No file or folder has permissions of its own.", 12.5) :
                U.FilteredGrid(SectionPage.Table(new List<GridRow>(), null, 420, "File or folder|1.6*", "Library|*", "Given to|150", "Who|1.6*", "Right|110", "Expires|100"), rows, "Filter shared files..."));
            sp.Children.Add(SectionPage.Block("Shared files and folders", Glyph.Link, files));
        }

        static GridRow Row(SitePermission p)
        {
            GridRow r = new GridRow((p.Folder ? "Folder: " : "") + p.Item, p.Library, Given(p), p.For, p.Right, p.Expires.HasValue ? CloudText.Date(p.Expires) : p.Link ? "Never" : "-");
            return p.Link && p.Kind == "Anyone" ? r.Sev(Severity.Critical) : p.Guests ? r.Sev(Severity.Warning) : r;
        }

        /// <summary>The top of an open site: what can be done, how far it was read, and what is missing.</summary>
        void Head()
        {
            SiteAccess a = on;
            StackPanel sp = new StackPanel();
            List<CloudSite> me = new List<CloudSite> { a.Site };
            bool idle = !d.Sample && !Reading;
            sp.Children.Add(SectionPage.Toolbar(U.Btn("All sites", Glyph.Back, delegate { site = null; again(); }, "Btn"),
                idle && a.More ? U.Btn("Continue", Glyph.Refresh, delegate { readSites(me, true); }, "AccentBtn") : null,
                idle ? U.Btn("Read again", Glyph.Refresh, delegate { readSites(me, false); }, "Btn") : null,
                string.IsNullOrEmpty(a.Site.Url) || !a.Site.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? null : U.Btn("Open the site", Glyph.Globe, delegate { CloudView.Browse(a.Site.Url, null); }, "Btn")));
            sp.Children.Add(U.Text(a.Site.Label, 22, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.M(U.Dim((string.IsNullOrEmpty(a.Site.Url) ? "" : a.Site.Url + "   \u00B7   ") + "read " + SectionPage.Ago(a.Read.ToLocalTime()), 12.5), 0, 2, 0, 4));
            int anyone = a.Count("Anyone");
            sp.Children.Add(U.M(U.Text(N(a.Items) + " files and folders looked at   \u00B7   " + N(a.Shared) + " shared   \u00B7   " + N(anyone) + (anyone == 1 ? " link" : " links") + " for anyone", 13, FontWeights.SemiBold, "Text"), 0, 0, 0, 14));
            if (a.Error != null) sp.Children.Add(U.Banner(a.Error, Glyph.Warning, "WarnBg", "WarnFg"));
            if (Reading) sp.Children.Add(U.Banner("Shared files appear below as they are found, links for anyone and folders first.", Glyph.Info, "InfoBg", "InfoFg"));
            else if (a.Missing != null) sp.Children.Add(U.Banner("This list is not complete. " + a.Missing + (a.More ? " Continue goes on where the read stopped." : ""), Glyph.Warning, "WarnBg", "WarnFg"));
            head.Content = sp;
        }

        /// <summary>More of a site was read. The open site gets the new rows at the end, so the filter and the place in the table stay.</summary>
        public void Live(SiteAccess a)
        {
            if (site != a.Site.Id) return;
            if (on == null || on.Read != a.Read) { again(); return; }   // the first answer for this site
            int had = on.Permissions.Count;
            bool rights = a.Permissions.Skip(had).Any(p => p.Item == null);
            if (rights) { again(); return; }
            foreach (SitePermission p in a.Permissions.Skip(had)) if (rows.Count < MaxRows) rows.Add(Row(p));
            on = a;
            Head();
        }

        /// <summary>The read is over. True when the open site only needed its top changed.</summary>
        public bool Ended()
        {
            SiteAccess a;
            if (on == null || !d.SiteAccess.TryGetValue(on.Site.Id, out a)) return false;
            Live(a);
            if (rows.Count == 0) again(); else Head();
            return true;
        }

        static DashNumber Number(string label, string value, string sub, Tone tone, string report) { return new DashNumber { Label = label, Value = value, Sub = sub, Tone = tone, Pick = new DashPick { Report = report } }; }

        static string Given(SitePermission p) { return p.Link ? "Link: " + p.Kind.ToLowerInvariant() : p.Kind; }
    }
}
