using System;
using System.Collections.Generic;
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
        const int MaxRows = 5000;
        static readonly string[] MailIds = { "FORWARD-OUTSIDE", "SHARED-SIGNIN", "ACCESS-LEFT", "ACCESS-MANY" }, SiteIds = { "LINK-ANYONE", "SITE-EVERYONE" };

        readonly CloudData d;
        readonly Action<string, string> openUser;
        readonly Action<string> openReport;
        readonly Action readExchange;
        readonly Action<List<CloudSite>> readSites;
        readonly Action again;
        string site;                    // the open site

        public CloudAccessView(CloudData data, Action<string, string> openUser, Action<string> openReport, Action readExchange, Action<List<CloudSite>> readSites, Action showSites)
        {
            d = data; this.openUser = openUser; this.openReport = openReport; this.readExchange = readExchange; this.readSites = readSites; again = showSites;
        }

        public void CopyFrom(CloudAccessView o) { site = o.site; }

        public static List<DomainAudit.Finding> Of(CloudData d, string section)
        {
            string[] ids = section == Mailboxes ? MailIds : SiteIds;
            return d.Findings.Where(f => ids.Contains(f.Id.Substring(5))).ToList();
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static Button Tile(string glyph, string value, string label, string sub, Severity? sev, Action click) { return DashboardView.Tile(glyph, value, label, sub, sev, click); }
        static DashItem Item(string label, int n, int color) { return new DashItem(label, n, Colors[color % Colors.Length], label); }
        static readonly string[] Colors = { DashboardService.Blue, DashboardService.Orange, "#17A396", DashboardService.Amber, DashboardService.Gray };

        static void Tiles(StackPanel sp, params Button[] tiles)
        {
            FillPanel p = new FillPanel { Margin = new Thickness(0, 0, -12, 14) };
            foreach (Button b in tiles) if (b != null) p.Add(b);
            sp.Children.Add(p);
        }

        static void Cards(StackPanel sp, params Border[] cards)
        {
            FillPanel p = new FillPanel { FillLast = true, Margin = new Thickness(0, 0, -14, 0) };
            foreach (Border b in cards.Where(b => b != null)) { b.Width = 400; b.Margin = new Thickness(0, 0, 14, 14); p.Add(b); }
            sp.Children.Add(p);
        }

        static void Intro(StackPanel sp, string text) { sp.Children.Add(U.M(U.Wrap(U.Dim(text, 12.5)), 0, 0, 0, 12)); }

        /// <summary>The biggest groups, and the rest as one.</summary>
        static List<DashItem> Parts<T>(IEnumerable<T> items, Func<T, string> key)
        {
            List<IGrouping<string, T>> g = items.GroupBy(key).OrderByDescending(x => x.Count()).ToList();
            List<DashItem> l = g.Take(g.Count > 5 ? 4 : 5).Select((x, i) => Item(x.Key, x.Count(), i)).ToList();
            if (g.Count > 5) l.Add(Item("Other", g.Skip(4).Sum(x => x.Count()), 4));
            return l;
        }

        static UIElement Left(params UIElement[] items) { StackPanel r = U.Row(items); r.Margin = new Thickness(0, 0, 0, 14); return r; }

        // ------------------------------------------------------------ mailboxes

        public void BuildMailboxes(StackPanel sp)
        {
            ExchangeData x = d.Exchange;
            if (x == null) { MailSetup(sp); return; }
            Intro(sp, "Who can open or send from the mailbox of somebody else, and where mail is forwarded to. Read from Exchange Online " + SectionPage.Ago(x.Read.ToLocalTime()) + ".");
            if (!d.Sample) sp.Children.Add(Left(U.Btn("Read again from Exchange", Glyph.Refresh, readExchange, "Btn")));
            List<MailAccess> all = x.Access.ToList();
            List<ExchangeBox> open = x.Boxes.Where(b => b.Access.Count > 0).ToList(), forward = x.Boxes.Where(b => b.ForwardTo != null).ToList();
            List<ForwardRule> rules = x.Forwards.Where(r => r.Enabled).ToList();
            int outside = forward.Count(b => b.ForwardOutside) + rules.Count(r => r.Outside);
            Tiles(sp, Tile(Glyph.Mail, N(open.Count), "Mailboxes others can use", "of " + N(x.Boxes.Count), null, delegate { openReport("access"); }),
                Tile(Glyph.User, N(all.Select(a => a.Address ?? a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()), "People and groups with access", N(all.Count) + " rights in total", null, delegate { openReport("access"); }),
                Tile(Glyph.Group, N(x.Boxes.Count(b => b.Shared)), "Shared mailboxes", N(x.Boxes.Count(b => b.Kind == "Room" || b.Kind == "Equipment")) + " rooms and equipment", null, delegate { openReport("access-shared"); }),
                Tile(Glyph.Link, N(forward.Count + rules.Count), "Forwarding", outside == 0 ? "none to outside" : N(outside) + " to outside", outside > 0 ? Severity.Critical : (Severity?)null, delegate { openReport(forward.Count > 0 || !x.RulesRead ? "box-forward" : "rules-forward"); }));
            if (all.Count > 0)
                Cards(sp, U.TitledCard("Rights by type of mailbox", Glyph.Mail, Charts.DonutWithLegend(Parts(all, a => a.Box.Kind), "rights", null), null),
                    U.TitledCard("Rights by kind", Glyph.Key, Charts.DonutWithLegend(Parts(all, a => a.Right), "rights", null), null));
            foreach (DomainAudit.Finding f in Of(d, Mailboxes)) sp.Children.Add(AuditView.FindingCard(f, openUser));
            if (!string.IsNullOrEmpty(x.AutoForward))
                Intro(sp, "Tenant setting for automatic forwarding to outside: " + (x.AutoForward == "On" ? "allowed for everybody." : x.AutoForward == "Off" ? "blocked for everybody." : "decided by Microsoft, which blocks it by default."));

            if (all.Count > 0)
                Cards(sp, U.TitledCard("Mailboxes with the most people", Glyph.Mail, Bars(open.OrderByDescending(b => b.Access.Select(a => a.Address ?? a.Name).Distinct().Count()).Take(8).Select(b => new DashItem(b.Name, b.Access.Select(a => a.Address ?? a.Name).Distinct().Count(), DashboardService.Blue, null))), null),
                    U.TitledCard("People who can use the most mailboxes", Glyph.User, Bars(all.GroupBy(a => a.Address ?? a.Name, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Select(a => a.Box).Distinct().Count()).Take(8).Select(g => new DashItem(g.First().Name, g.Select(a => a.Box).Distinct().Count(), DashboardService.Blue, null))), null));
            sp.Children.Add(SectionPage.Block("Who can use which mailbox", Glyph.Key, Table(all.OrderBy(a => a.Box.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Take(MaxRows).Select(a =>
            {
                GridRow r = new GridRow(a.Box.Name, a.Box.Kind, a.Name, a.Address, a.Right, a.State).WithTag(a.User == null ? null : a.User.Upn);
                return a.Gone || a.User != null && !a.User.Enabled ? r.Sev(Severity.Warning) : r;
            }).ToList(), "Nobody has access to the mailbox of somebody else.", "Mailbox|1.2*", "Type|100", "Person or group|1.2*", "Address|1.4*", "Right|130", "State|90")));
            sp.Children.Add(SectionPage.Block("Forwarding", Glyph.Link, Table(forward.Select(b => Mark(new GridRow(b.Name, "All mail", b.ForwardTo, b.ForwardOutside ? "Outside" : "Inside", b.KeepsCopy ? "Yes" : "No", "On"), b.ForwardOutside, b.User))
                .Concat(x.Forwards.OrderByDescending(r => r.Outside).Select(r => Mark(new GridRow(r.Box.Name, "Rule: " + r.Name, string.Join(", ", r.To.ToArray()), r.Outside ? "Outside" : "Inside", r.Deletes ? "No" : "Yes", r.Enabled ? "On" : "Off"), r.Outside && r.Enabled, r.Box.User))).ToList(),
                x.RulesRead ? "No mailbox forwards mail." : "No mailbox forwards all its mail. The inbox rules could not be read, see Not collected.", "Mailbox|1.2*", "What|1.3*", "To|1.6*", "Where|90", "Keeps the mail|110", "State|70")));
            if (x.Changes != null) Changes(sp, x.Changes);
            if (x.Rules != null)
                sp.Children.Add(SectionPage.Block("Mail flow rules", Glyph.List, Table(x.Rules.Select(r => new GridRow(r.Priority.ToString(CultureInfo.CurrentCulture), r.Name, r.State, r.To.Count == 0 ? "-" : string.Join(", ", r.To.ToArray()), (r.Description ?? "").Replace("\r", "").Replace("\n", " ").Replace("\t", "").Trim())).ToList(),
                    "No mail flow rules.", "Order|60", "Rule|1.2*", "State|90", "Copies or redirects to|*", "What it does|2.4*")));
            if (x.Connectors != null)
                sp.Children.Add(SectionPage.Block("Connectors", Glyph.Server, Table(x.Connectors.Select(c => new GridRow(c.Name, c.Direction, c.Type, c.Detail, c.Enabled ? "On" : "Off")).ToList(), "No connectors: mail goes straight to and from Microsoft 365.", "Connector|1.2*", "Direction|130", "Other side|140", "Domains and servers|2*", "State|70")));
        }

        static GridRow Mark(GridRow r, bool bad, CloudUser u) { r.WithTag(u == null ? null : u.Upn); return bad ? r.Sev(Severity.Critical) : r; }
        static FrameworkElement Bars(IEnumerable<DashItem> items) { return Charts.Bars(items.ToList(), null, "Accent"); }

        void Changes(StackPanel sp, List<AccessChange> l)
        {
            List<AccessChange> people = l.Where(c => !c.System).ToList();
            // one column per week keeps 90 days readable
            DateTime end = d.Exchange.Read.ToLocalTime().Date;
            List<Charts.Column> weeks = new List<Charts.Column>();
            for (int w = ExchangeReader.ChangeDays / 7; w >= 0; w--)
            {
                DateTime to = end.AddDays(1 - 7 * w), from = to.AddDays(-7);
                int plus = people.Count(c => c.Added && c.When.ToLocalTime() >= from && c.When.ToLocalTime() < to), minus = people.Count(c => !c.Added && c.When.ToLocalTime() >= from && c.When.ToLocalTime() < to);
                Charts.Column col = new Charts.Column { Label = from.ToString("d MMM", CultureInfo.CurrentCulture), Top = plus + minus == 0 ? "" : N(plus + minus), Highlight = true, Tip = N(plus) + " given, " + N(minus) + " removed" };
                col.Parts.Add(new DashItem("Removed", minus, DashboardService.Gray, null));
                col.Parts.Add(new DashItem("Given", plus, DashboardService.Blue, null));
                weeks.Add(col);
            }
            StackPanel chart = new StackPanel();
            chart.Children.Add(U.M(Charts.Key(new DashItem("Given", 0, DashboardService.Blue, null), new DashItem("Removed", 0, DashboardService.Gray, null)), 0, 0, 0, 8));
            chart.Children.Add(Charts.Columns(weeks, 160));
            if (people.Count > 0) sp.Children.Add(SectionPage.Block("Permission changes by people, per week", Glyph.Clock, chart));
            sp.Children.Add(SectionPage.Block("Changes of permissions, last " + ExchangeReader.ChangeDays + " days", Glyph.List, Table(l.Take(MaxRows).Select(c => new GridRow(CloudText.Time(c.When), c.Added ? "Given" : "Removed", c.Right, c.Mailbox, c.Person, c.System ? "Microsoft 365" : c.Who).WithTag(c.Who)).ToList(),
                "Nobody changed a mailbox permission.", "Time|140", "Change|90", "Right|130", "Mailbox|1.2*", "Person or group|1.2*", "Changed by|1.2*")));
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
            if (site != null && d.SiteAccess.TryGetValue(site, out a)) { OneSite(sp, a); return; }
            site = null;
            Intro(sp, "Who can open each SharePoint site, which files and folders are shared, and with whom. AD Doctor looks at names and sharing, never at what is in a file. Only the sites your account can open can be read, and Microsoft shows all permissions only to owners of a site.");
            List<CloudSite> sites = d.Sites.Where(SiteReader.CanRead).OrderByDescending(s => s.Used).ToList();
            List<SiteAccess> read = d.SiteAccess.Values.ToList();
            const int some = 25;
            if (!d.Sample && sites.Count > 0)
            {
                Button first = sites.Count > some ? U.Btn("Read the " + some + " largest sites", Glyph.Folder, delegate { readSites(sites.Take(some).ToList()); }, "AccentBtn") : null;
                Button all = U.Btn(sites.Count > some ? "Read all " + N(sites.Count) + " sites" : "Read the sites", Glyph.Folder, delegate { readSites(sites); }, first == null ? "AccentBtn" : "Btn");
                if (first != null) all.Margin = new Thickness(8, 0, 0, 0);
                sp.Children.Add(first == null ? Left(all) : Left(first, all));
            }
            if (read.Count > 0)
            {
                List<SitePermission> p = read.SelectMany(x => x.Permissions).ToList();
                int anyone = p.Count(x => x.Link && x.Kind == "Anyone"), guests = p.Count(x => x.Guests);
                Tiles(sp, Tile(Glyph.Globe, N(read.Count(x => x.Permissions.Count > 0)), "Sites read", "of " + N(d.Sites.Count), null, delegate { openReport("access-sites"); }),
                    Tile(Glyph.Folder, N(read.Sum(x => x.Shared)), "Shared files and folders", "of " + N(read.Sum(x => x.Items)) + " looked at", null, delegate { openReport("access-files"); }),
                    Tile(Glyph.Link, N(anyone), "Links that work for anyone", "no sign-in needed", anyone > 0 ? Severity.Warning : Severity.OK, delegate { openReport("links-anyone"); }),
                    Tile(Glyph.User, N(guests), "Given to outsiders", "guests or outside addresses", null, delegate { openReport("access-outside"); }));
                foreach (DomainAudit.Finding f in Of(d, Sites)) sp.Children.Add(AuditView.FindingCard(f, openUser));
            }
            List<GridRow> rows = d.Sites.OrderByDescending(s => s.Used).Select(s =>
            {
                SiteAccess x;
                if (!d.SiteAccess.TryGetValue(s.Id, out x)) return new GridRow(s.Label, CloudText.Size(s.Used), SiteReader.CanRead(s) ? "Not read yet" : "Can't be read", "-", "-", "-").WithTag(s);
                bool none = x.Permissions.Count == 0;
                GridRow r = new GridRow(s.Label, CloudText.Size(s.Used), x.Error ?? "Read", none ? "-" : N(x.Shared), none ? "-" : N(x.Count("Anyone")), none ? "-" : N(x.Permissions.Count(p => p.Guests))).WithTag(s);
                return x.Count("Anyone") > 0 ? r.Sev(Severity.Warning) : r;
            }).ToList();
            sp.Children.Add(U.M(U.Dim("Double-click a site to see its permissions.", 12.5), 0, 0, 0, 8));
            sp.Children.Add(SectionPage.Block("Sites", Glyph.Globe, rows.Count == 0 ? (FrameworkElement)U.Dim("No sites.", 12.5) : U.FilteredGrid(SectionPage.Table(rows, delegate (GridRow r)
            {
                CloudSite s = (CloudSite)r.Tag;
                if (!SiteReader.CanRead(s)) return;
                site = s.Id;
                if (d.SiteAccess.ContainsKey(s.Id)) again(); else if (!d.Sample) readSites(new List<CloudSite> { s });
            }, 520, "Site|2*", "Size|90", "State|1.4*", "Shared items|100", "Anyone links|100", "Outsiders|90"), rows, "Filter sites...")));
        }

        void OneSite(StackPanel sp, SiteAccess a)
        {
            sp.Children.Add(SectionPage.Toolbar(U.Btn("All sites", Glyph.Back, delegate { site = null; again(); }, "Btn"), d.Sample ? null : U.Btn("Read again", Glyph.Refresh, delegate { readSites(new List<CloudSite> { a.Site }); }, "Btn"),
                string.IsNullOrEmpty(a.Site.Url) || !a.Site.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? null : U.Btn("Open the site", Glyph.Globe, delegate { CloudView.Browse(a.Site.Url, null); }, "Btn")));
            sp.Children.Add(U.Text(a.Site.Label, 22, FontWeights.SemiBold, "Text"));
            sp.Children.Add(U.M(U.Dim((string.IsNullOrEmpty(a.Site.Url) ? "" : a.Site.Url + "   \u00B7   ") + "read " + SectionPage.Ago(a.Read.ToLocalTime()), 12.5), 0, 2, 0, 14));
            if (a.Error != null) sp.Children.Add(U.Banner(a.Error, Glyph.Warning, "WarnBg", "WarnFg"));
            List<SitePermission> all = a.Permissions.Where(p => p.Item == null).ToList(), items = a.Permissions.Where(p => p.Item != null).ToList();
            sp.Children.Add(SectionPage.Block("Who can open the libraries", Glyph.Group, Table(all.Select(p => new GridRow(p.Library, Given(p), p.For, p.Right)).ToList(), "Nothing could be read.", "Library|*", "Given to|150", "Who|2*", "Right|110")));
            sp.Children.Add(SectionPage.Block("Shared files and folders", Glyph.Link, Table(items.OrderBy(p => p.Link && p.Kind == "Anyone" ? 0 : p.Guests ? 1 : 2).ThenBy(p => p.Item, StringComparer.CurrentCultureIgnoreCase).Take(MaxRows).Select(p =>
            {
                GridRow r = new GridRow((p.Folder ? "Folder: " : "") + p.Item, p.Library, Given(p), p.For, p.Right, p.Expires.HasValue ? CloudText.Date(p.Expires) : p.Link ? "Never" : "-");
                return p.Link && p.Kind == "Anyone" ? r.Sev(Severity.Critical) : p.Guests ? r.Sev(Severity.Warning) : r;
            }).ToList(), "No file or folder has permissions of its own.", "File or folder|1.6*", "Library|*", "Given to|150", "Who|1.6*", "Right|110", "Expires|100")));
        }

        static string Given(SitePermission p) { return p.Link ? "Link: " + p.Kind.ToLowerInvariant() : p.Kind; }
    }
}
