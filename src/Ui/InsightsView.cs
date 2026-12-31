using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>What the Insights page shows; kept by the main window, so Back and a theme change return to the same place.</summary>
    public class InsightsState
    {
        public string Section = InsightsView.Passwords;
        public PasswordInsight Passwords;
        public AdminInsight Admins;
        public PolicyInsight Policy;
        public GpoMap Map;
        public string OpenNode;      // OU chosen on the map
        public readonly Dictionary<string, string> Failed = new Dictionary<string, string>();   // section -> why it could not be read
        public readonly HashSet<string> Loading = new HashSet<string>();
        public Action Changed;       // draws the page again when something was read
    }

    /// <summary>The "Insights" page: one dashboard each for passwords, admins and the domain policy, and the map of OUs and Group Policies.</summary>
    public class InsightsView
    {
        public const string Passwords = "Passwords", Admins = "Admins", Policy = "Domain policy", Map = "OU and GPO map";

        readonly INetHost host;
        readonly InsightsState state;
        readonly Action<string, string> go;     // ("report", id) or ("activity", section)
        readonly SectionPage page;

        public FrameworkElement Root { get { return page.Root; } }

        public InsightsView(INetHost host, InsightsState state, Action<string, string> go)
        {
            this.host = host; this.state = state; this.go = go;
            Button r = U.Btn("Refresh", Glyph.Refresh, Reload, "Btn");
            r.ToolTip = "Read this section again (F5)";
            List<SectionDef> defs = new List<SectionDef>
            {
                new SectionDef(Passwords, Glyph.Key, 0, null), new SectionDef(Admins, Glyph.Shield, 0, null), new SectionDef(Policy, Glyph.Lock, 0, null), new SectionDef(Map, Glyph.Folder, 0, null)
            };
            page = new SectionPage("Insights", (host.Conn == null ? "" : host.Conn.DomainDns) + "   \u00B7   read-only", r, defs, "insights", Build, true, delegate (string s) { state.Section = s; });
            state.Changed = page.Refresh;
            page.Show(state.Section);
        }

        /// <summary>F5: reads the open section again.</summary>
        public void Reload()
        {
            if (state.Loading.Contains(state.Section)) return;
            state.Failed.Remove(state.Section);
            switch (state.Section)
            {
                case Passwords: state.Passwords = null; break;
                case Admins: state.Admins = null; break;
                case Policy: state.Policy = null; break;
                default: state.Map = null; break;
            }
            page.Refresh();
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static string When(DateTime? t) { return t.HasValue ? t.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : ""; }
        static string Plural(int n, string one, string many) { return N(n) + " " + (n == 1 ? one : many); }
        static void Intro(StackPanel sp, string text) { sp.Children.Add(U.M(U.Wrap(U.Dim(text, 12.5)), 0, -6, 0, 12)); }
        static void Notes(StackPanel sp, List<string> notes) { foreach (string n in notes) sp.Children.Add(U.Banner(n, Glyph.Warning, "WarnBg", "WarnFg")); }

        FrameworkElement Build(string section, StackPanel sp)
        {
            switch (section)
            {
                case Passwords:
                    if (state.Passwords == null) Load(sp, section, "the passwords of all users", InsightService.Passwords, x => state.Passwords = x); else PasswordPage(sp, state.Passwords);
                    return null;
                case Admins:
                    if (state.Admins == null) Load(sp, section, "the admin groups", InsightService.Admins, x => state.Admins = x); else AdminPage(sp, state.Admins);
                    return null;
                case Policy:
                    if (state.Policy == null) Load(sp, section, "the domain policy", InsightService.Policy, x => { Track(x); state.Policy = x; }); else PolicyPage(sp, state.Policy);
                    return null;
                default:
                    if (state.Map == null) { Load(sp, section, "OUs and Group Policies", InsightService.Map, x => state.Map = x); return null; }
                    return MapPage(sp, state.Map);
            }
        }

        /// <summary>Reads a section in the background. The page can be left meanwhile; the result waits in the state.</summary>
        void Load<T>(StackPanel sp, string section, string what, Func<AdConnection, T> read, Action<T> keep)
        {
            string why;
            if (state.Failed.TryGetValue(section, out why)) { sp.Children.Add(U.Banner("This could not be read: " + why, Glyph.Error, "CritBg", "CritFg")); return; }
            sp.Children.Add(SectionPage.Loading("Reading " + what + "..."));
            AdConnection c = host.Conn;
            if (c == null || !state.Loading.Add(section)) return;
            host.SetBusy(true, "Reading " + what + "...");
            Task.Run(() => read(c)).ContinueWith(delegate (Task<T> done)
            {
                state.Loading.Remove(section);
                bool failed = done.IsFaulted;
                string error = failed ? AdActions.Friendly(done.Exception.GetBaseException()) : null;
                host.SetBusy(false, failed ? "Could not read " + what + ": " + error : "Read " + what + ".");
                if (c != host.Conn) return;   // another domain was opened meanwhile
                if (failed) state.Failed[section] = error; else keep(done.Result);
                if (state.Section == section && state.Changed != null) state.Changed();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Track(PolicyInsight p)
        {
            string key = host.Conn.DomainDns.ToLowerInvariant(), now = Settings.Get("policy.now." + key, ""), log = Settings.Get("policy.log." + key, "");
            InsightService.Track(p, ref now, ref log);
            Settings.Set("policy.now." + key, now);
            Settings.Set("policy.log." + key, log);
        }

        void OpenRow(GridRow r) { string dn = r.Tag as string; if (!string.IsNullOrEmpty(dn)) host.OpenItem("dn", dn); }

        static FillPanel Tiles(StackPanel sp)
        {
            FillPanel p = new FillPanel { Margin = new Thickness(0, 0, -12, 14) };
            sp.Children.Add(p);
            return p;
        }

        /// <summary>Cards side by side while there is room, below each other when there isn't.</summary>
        static void Cards(StackPanel sp, params Border[] cards)
        {
            FillPanel p = new FillPanel { FillLast = true, Margin = new Thickness(0, 0, -14, 0) };
            foreach (Border b in cards) { b.Width = 400; b.Margin = new Thickness(0, 0, 14, 14); p.Add(b); }
            sp.Children.Add(p);
        }

        // ============================================================ passwords

        void PasswordPage(StackPanel sp, PasswordInsight p)
        {
            Intro(sp, Plural(p.Users.Count, "enabled account", "enabled accounts") + ". " + N(p.Disabled) + " disabled accounts are left out. Read at " + p.Read.ToString("HH:mm", CultureInfo.CurrentCulture) + ".");
            int expired = p.Users.Count(u => u.State == "Expired"), soon = p.EndingIn(7), never = p.Users.Count(u => u.State == "Never expires"),
                old = p.Users.Count(u => u.AgeDays > ReportService.OldPasswordDays), weak = p.Users.Count(u => u.Weak), must = p.Users.Count(u => u.State == "Must change");
            FillPanel tiles = Tiles(sp);
            tiles.Add(DashboardView.Tile(Glyph.Error, N(expired), "Expired", "can't sign in until changed", expired > 0 ? Severity.Critical : (Severity?)null, delegate { go("report", "pwd-expired"); }));
            tiles.Add(DashboardView.Tile(Glyph.Clock, N(soon), "End within 7 days", N(p.EndingIn(1)) + " within 24 hours, " + N(p.EndingIn(30)) + " in 30 days", soon > 0 ? Severity.Warning : (Severity?)null, delegate { go("report", "pwd-expiring"); }));
            tiles.Add(DashboardView.Tile(Glyph.Key, N(never), "Never expire", N(must) + " must change at next sign-in", null, delegate { go("report", "pwd-never"); }));
            tiles.Add(DashboardView.Tile(Glyph.Warning, N(old), "Older than " + ReportService.OldPasswordDays + " days", weak > 0 ? N(weak) + " with a weak setting" : "no weak settings", old > 0 ? Severity.Warning : (Severity?)null, delegate { go("report", "pwd-old"); }));

            int[] days = p.PerDay(30);
            List<Charts.Column> cols = new List<Charts.Column>();
            for (int i = 0; i < days.Length; i++)
            {
                DateTime day = p.Read.Date.AddDays(i);
                Charts.Column c = new Charts.Column { Label = day.Day.ToString(CultureInfo.CurrentCulture), Highlight = true, Top = days[i] > 0 ? N(days[i]) : "", Tip = day.ToString("ddd d MMM", CultureInfo.CurrentCulture) + ": " + Plural(days[i], "password ends", "passwords end") };
                c.Parts.Add(new DashItem("End", days[i], i < 7 ? DashboardService.Amber : DashboardService.Blue, null));
                cols.Add(c);
            }
            sp.Children.Add(SectionPage.Block("Passwords that end in the next 30 days", Glyph.Clock, days.Sum() == 0 ? (UIElement)U.Dim("None.", 12.5) : Charts.Columns(cols, 150)));

            string[] ageColors = { DashboardService.Green, DashboardService.Teal, DashboardService.Blue, DashboardService.Amber, DashboardService.Red, DashboardService.Slate };
            List<DashItem> ages = PasswordInsight.AgeNames.Select((name, i) => new DashItem(name, p.Users.Count(u => PasswordInsight.AgeSlot(u.AgeDays) == i), ageColors[i], null)).ToList();
            List<DashItem> states = new List<DashItem>
            {
                new DashItem("Valid", p.Users.Count(u => u.State == "Valid"), DashboardService.Green, null), new DashItem("Expires soon", p.Users.Count(u => u.State == "Expires soon"), DashboardService.Amber, "pwd-expiring"),
                new DashItem("Expired", expired, DashboardService.Red, "pwd-expired"), new DashItem("Must change", must, DashboardService.Purple, "pwd-mustchange"), new DashItem("Never expires", never, DashboardService.Slate, "pwd-never")
            };
            Cards(sp, U.TitledCard("State", Glyph.Key, Charts.DonutWithLegend(states, "accounts", delegate (DashItem i) { if (i.ListKey != null) go("report", i.ListKey); }), null),
                U.TitledCard("Age", Glyph.History, Charts.Bars(ages, null), null));

            List<GridRow> next = p.Users.Where(u => u.Expires > p.Read).OrderBy(u => u.Expires).Take(10).Select(u => new GridRow(u.Name, u.Sam, When(u.Expires)).WithTag(u.Dn)).ToList();
            List<GridRow> oldest = p.Users.Where(u => u.Set.HasValue).OrderBy(u => u.Set).Take(10).Select(u => new GridRow(u.Name, u.Sam, When(u.Set), N(u.AgeDays)).WithTag(u.Dn)).ToList();
            Cards(sp, U.TitledCard("Next to end", Glyph.Clock, SectionPage.TableOrNone(next, OpenRow, "No password ends.", "Name|1.2*", "Logon name|*", "Ends|130"), null),
                U.TitledCard("Oldest passwords", Glyph.Warning, SectionPage.TableOrNone(oldest, OpenRow, "None.", "Name|1.2*", "Logon name|*", "Set|130", "Days|65"), null));
        }

        // ============================================================ admins

        void AdminPage(StackPanel sp, AdminInsight a)
        {
            Intro(sp, "Everyone in the built-in admin groups, through nested groups too. Read at " + a.Read.ToString("HH:mm", CultureInfo.CurrentCulture) + ".");
            Notes(sp, a.Notes);
            int active = a.Admins.Count(i => i.Status != "Disabled"), off = a.With(AdminInsight.Off), idle = a.With(AdminInsight.Idle), old = a.With(AdminInsight.OldPwd);
            DateTime month = a.Read.AddDays(-30);
            int added = a.Changes.Count(c => c.Added && c.When >= month);
            FillPanel tiles = Tiles(sp);
            tiles.Add(DashboardView.Tile(Glyph.Shield, N(active), "Active admins", off == 0 ? "none is disabled" : N(off) + " disabled, not counted", null, delegate { go("report", "admin-all"); }));
            tiles.Add(DashboardView.Tile(Glyph.Clock, N(idle), "Inactive", "no sign-in for " + ReportService.InactiveDays + " days", idle > 0 ? Severity.Warning : (Severity?)null, delegate { go("report", "admin-inactive"); }));
            tiles.Add(DashboardView.Tile(Glyph.Key, N(old), "Old passwords", "older than " + ReportService.OldPasswordDays + " days", old > 0 ? Severity.Warning : (Severity?)null, delegate { go("report", "admin-old"); }));
            tiles.Add(DashboardView.Tile(Glyph.Warning, N(added), "Added in 30 days", N(a.Changes.Count(c => !c.Added && c.When >= month)) + " removed", added > 0 ? Severity.Warning : (Severity?)null, delegate { go("report", "admin-changes"); }));

            List<DashItem> groups = a.Groups.OrderByDescending(g => g.Users).Select(g => new DashItem(g.Name, g.Users, DashboardService.Purple, g.Dn)).ToList();
            List<DashItem> issues = AdminInsight.Kinds.Select(k => new DashItem(k, a.With(k), k == AdminInsight.NoPreAuth || k == AdminInsight.Weak ? DashboardService.Red : DashboardService.Amber, null)).Where(i => i.Count > 0).ToList();
            Cards(sp, U.TitledCard("Accounts per admin group", Glyph.Group, Charts.Bars(groups, delegate (DashItem i) { host.OpenItem("dn", i.ListKey); }), null),
                U.TitledCard("What to look at", Glyph.Warning, issues.Count == 0 ? (UIElement)U.Dim("Nothing stands out.", 12.5) : Charts.Bars(issues, null), null));

            List<GridRow> changes = a.Changes.Take(50).Select(c => { GridRow r = new GridRow(When(c.When), c.Added ? "Added" : "Removed", c.Member, c.Group, c.Dc).WithTag(c.MemberDn.IndexOf("\\0ADEL:", StringComparison.OrdinalIgnoreCase) >= 0 ? null : c.MemberDn); if (c.Added) r.Sev(Severity.Warning); return r; }).ToList();
            StackPanel ch = new StackPanel();
            ch.Children.Add(SectionPage.TableOrNone(changes, OpenRow, "No account was added or removed in the last " + ReportService.AdminChangeDays + " days.", "When|130", "Change|80", "Account|1.2*", "Admin group|1.2*", "Domain controller|*"));
            ch.Children.Add(WhoLink("See who did it", ActivityView.Sensitive));
            sp.Children.Add(SectionPage.Block("Added and removed in the last " + ReportService.AdminChangeDays + " days", Glyph.History, ch));

            List<GridRow> all = a.Admins.Select(i => { GridRow r = new GridRow(i.Name, i.Sam, i.Status, string.Join(", ", i.Groups.ToArray()), string.Join(", ", i.Issues.ToArray()), When(i.LastSignIn), When(i.PasswordSet)).WithTag(i.Dn);
                if (i.Issues.Count > 0) r.Sev(i.Issues.Contains(AdminInsight.NoPreAuth) || i.Issues.Contains(AdminInsight.Weak) ? Severity.Critical : Severity.Warning); return r; }).ToList();
            sp.Children.Add(SectionPage.Block("All admins", Glyph.Shield, SectionPage.TableOrNone(all, OpenRow, "No admin account was found.", "Name|1.2*", "Logon name|*", "Status|75", "Admin groups|1.5*", "Look at|1.7*", "Last sign-in|130", "Password set|130")));
        }

        /// <summary>The directory knows what changed and when; only the event logs know who did it.</summary>
        Button WhoLink(string text, string section)
        {
            Button b = U.Btn(text, Glyph.History, delegate { go("activity", section); }, "GhostBtn");
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Margin = new Thickness(0, 8, 0, 0);
            b.ToolTip = "Opens Activity, which reads the event logs of the domain controllers";
            return b;
        }

        // ============================================================ domain policy

        void PolicyPage(StackPanel sp, PolicyInsight p)
        {
            Intro(sp, "The password, lockout and join rules that apply to the whole domain, and when each was last changed.");
            Notes(sp, p.Notes);
            int weak = p.Settings.Count(s => s.Weak);
            List<PolicyChange> fresh = p.Changes.FindAll(c => c.Seen == p.Read);
            if (fresh.Count > 0) sp.Children.Add(U.Banner("Changed since " + When(p.Before) + ": " + string.Join("; ", fresh.Select(c => c.Name + " from " + c.Old + " to " + c.New).ToArray()) + ".", Glyph.Warning, "WarnBg", "WarnFg"));
            else if (weak == 0) sp.Children.Add(U.Banner("All settings meet the suggested values.", Glyph.Check, "OkBg", "OkFg"));

            List<GridRow> rows = p.Settings.Select(s => { GridRow r = new GridRow(s.Name, s.Value, s.Advice, s.Version <= 1 && s.Changed.HasValue ? "When the domain was created" : When(s.Changed), s.Dc); if (s.Weak) r.Sev(Severity.Warning); return r; }).ToList();
            StackPanel now = new StackPanel();
            now.Children.Add(SectionPage.Table(rows, null, 0, "Setting|1.3*", "Now|1.2*", "Suggested|1.1*", "Last changed|215", "On|*"));
            now.Children.Add(WhoLink("See who changed it", ActivityRules.Policy));
            sp.Children.Add(SectionPage.Block("Settings" + (weak > 0 ? "   \u00B7   " + N(weak) + " below the suggested value" : ""), Glyph.Lock, now));

            List<GridRow> log = p.Changes.Select(c => new GridRow(When(c.Seen), c.Name, c.Old, c.New)).ToList();
            sp.Children.Add(SectionPage.Block("Changes AD Doctor noticed", Glyph.History, SectionPage.TableOrNone(log, null,
                p.Before.HasValue ? "Nothing changed since AD Doctor first read this policy." : "This is the first time AD Doctor reads this policy. From now on, it compares the values each time you open this page.", "Noticed|130", "Setting|1.2*", "Before|*", "After|*")));

            if (p.Fine != null)
            {
                List<GridRow> fine = p.Fine.Rows.Select(r => { GridRow g = new GridRow(r.Cells).WithTag(r.Dn); if (r.Mark.HasValue) g.Sev(r.Mark.Value); return g; }).ToList();
                sp.Children.Add(SectionPage.Block("Policies for some users only", Glyph.Key, SectionPage.TableOrNone(fine, null, "No fine-grained password policy is visible. Reading them needs delegated rights.",
                    "Name|1.2*", "Priority|70", "Length|65", "Remembered|110", "Maximum age|110", "Complexity|90", "Locks after|90", "Applies to|1.6*")));
            }
            List<GridRow> gpos = p.Gpos.Select(g => new GridRow(When(g.Changed), g.DisplayName, g.StatusText, g.Links.Count == 0 ? "Not linked" : string.Join(", ", g.Links.Select(l => l.TargetName).ToArray())).WithTag(g.DistinguishedName)).ToList();
            StackPanel gp = new StackPanel();
            gp.Children.Add(SectionPage.TableOrNone(gpos, OpenRow, "No Group Policy was changed in this time.", "Changed|130", "Group Policy|1.3*", "Status|170", "Linked to|1.6*"));
            gp.Children.Add(WhoLink("See who changed them", ActivityRules.OusGpos));
            sp.Children.Add(SectionPage.Block("Group Policies changed in the last " + ReportService.RecentDays + " days", Glyph.Gpo, gp));
        }

        // ============================================================ OU and GPO map

        FrameworkElement MapPage(StackPanel sp, GpoMap m)
        {
            Intro(sp, "Which Group Policy is linked where. Choose an OU to see everything that reaches it, the winning policy first. Double-click opens the OU.");
            int unlinked = m.Gpos.Values.Count(g => g.Links.Count == 0), broken = m.Nodes.Sum(n => n.Links.Count(l => !m.Gpos.ContainsKey(l.GpoGuid)));
            List<string> facts = new List<string> { Plural(m.Nodes.Count(n => !n.Site) - 1, "OU", "OUs"), Plural(m.Gpos.Count, "Group Policy", "Group Policies"), Plural(m.Nodes.Sum(n => n.Links.Count), "link", "links"),
                Plural(m.Nodes.Count(n => n.Blocks), "place blocks inheritance", "places block inheritance") };
            TextBox find = SectionPage.Filter("Find an OU or a policy...");
            CheckBox only = new CheckBox { Content = "Only with links", VerticalAlignment = VerticalAlignment.Center };
            only.SetResourceReference(Control.ForegroundProperty, "Text");
            Button none = unlinked == 0 ? null : U.Btn(Plural(unlinked, "policy is not linked", "policies are not linked"), Glyph.Warning, delegate { go("report", "gpo-unlinked"); }, "Btn");
            Button bad = broken == 0 ? null : U.Btn(Plural(broken, "link to a deleted policy", "links to deleted policies"), Glyph.Error, delegate { go("report", "gpo-links"); }, "Btn");
            sp.Children.Add(SectionPage.Toolbar(find, only, none, bad));
            sp.Children.Add(U.M(U.Dim(string.Join("   \u00B7   ", facts.ToArray()), 12), 0, 0, 0, 8));

            DataGrid tree = U.Table("OU|1.4*", "Linked here|2.2*", "Reach it|85", "Blocks|75", "Users|70", "Computers|105");
            tree.SelectionMode = DataGridSelectionMode.Single;
            tree.CanUserSortColumns = false;   // the order is the tree
            U.OnOpen(tree, delegate (GridRow r) { MapNode n = (MapNode)r.Tag; if (!n.Site) host.OpenItem("dn", n.Dn); });
            List<GridRow> all = m.Nodes.Select(delegate (MapNode n)
            {
                GridRow r = new GridRow(new string('\u2003', n.Depth) + n.Name, string.Join(", ", n.Links.Select(l => (m.Gpos.ContainsKey(l.GpoGuid) ? l.GpoName : "deleted policy " + l.GpoGuid) + (l.Enforced ? " (enforced)" : "") + (l.LinkEnabled ? "" : " (link off)")).ToArray()),
                    N(n.Reach.Count(l => l.LinkEnabled && m.Gpos.ContainsKey(l.GpoGuid))), n.Blocks ? "Yes" : "", n.Users == 0 ? "" : N(n.Users), n.Computers == 0 ? "" : N(n.Computers)).WithTag(n);
                if (n.Links.Exists(l => !m.Gpos.ContainsKey(l.GpoGuid))) r.Sev(Severity.Warning);
                return r;
            }).ToList();
            Action fill = delegate
            {
                string f = find.Text.Trim();
                tree.ItemsSource = all.FindAll(r => (only.IsChecked != true || ((MapNode)r.Tag).Links.Count > 0) && (f.Length == 0 || (r.C0 + "\n" + r.C1).IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0));
            };
            ContentControl detail = new ContentControl();
            tree.SelectionChanged += delegate
            {
                GridRow r = tree.SelectedItem as GridRow;
                if (r == null) return;
                state.OpenNode = ((MapNode)r.Tag).Dn;
                detail.Content = NodeCard(m, (MapNode)r.Tag);
            };
            find.TextChanged += delegate { fill(); };
            only.Click += delegate { fill(); };
            fill();
            GridRow start = all.Find(r => ((MapNode)r.Tag).Dn == state.OpenNode) ?? all[0];
            tree.SelectedItem = start;

            Grid both = new Grid();
            both.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
            both.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star), MinHeight = 150 });
            both.Children.Add(U.Card(tree, 4));
            detail.Margin = new Thickness(0, 14, 0, 0);
            Grid.SetRow(detail, 1);
            both.Children.Add(detail);
            return both;
        }

        FrameworkElement NodeCard(GpoMap m, MapNode n)
        {
            int i = 0;
            List<GridRow> rows = n.Reach.Select(delegate (GpoLink l)
            {
                string status = m.StatusOf(l);
                GridRow r = new GridRow(N(++i), l.GpoName, l.TargetDn.Equals(n.Dn, StringComparison.OrdinalIgnoreCase) ? "Linked here" : l.TargetName, l.Enforced ? "Yes" : "", status);
                GpoInfo g;
                if (m.Gpos.TryGetValue(l.GpoGuid, out g)) r.WithTag(g.DistinguishedName); else r.Sev(Severity.Warning);
                return r;
            }).ToList();
            DataGrid t = SectionPage.Table(rows, OpenRow, 0, "#|45", "Group Policy|1.4*", "Comes from|1.4*", "Enforced|80", "Status|1.2*");
            DockPanel dp = new DockPanel();
            TextBlock head = U.Trim(U.Text(n.Name + "   \u00B7   " + (rows.Count == 0 ? "no Group Policy reaches it" : Plural(rows.Count, "Group Policy", "Group Policies") + ", the first one wins") + (n.Site ? "" : ". Policies linked to a site can come on top"), 13, FontWeights.SemiBold, "Text"));
            head.Margin = new Thickness(8, 6, 8, 8);
            DockPanel.SetDock(head, Dock.Top);
            dp.Children.Add(head);
            dp.Children.Add(t);
            return U.Card(dp, 4);
        }
    }
}
