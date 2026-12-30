using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>What the Activity page shows; kept by the main window, so Back and a theme change return to the same place.</summary>
    public class ActivityState
    {
        public int Hours = 24;
        public string Section = ActivityView.Overview;
        public readonly Dictionary<int, ActivityData> Data = new Dictionary<int, ActivityData>();        // by period
        public readonly Dictionary<int, SignInData> SignIns = new Dictionary<int, SignInData>();
        public readonly Dictionary<string, string> Failed = new Dictionary<string, string>();             // what could not be read -> why
        public readonly HashSet<string> Loading = new HashSet<string>();
        public Action Changed;       // draws the page again when something was read
    }

    /// <summary>The "Activity" page: who signed in, who failed and who changed what in the whole domain, from the logs of its domain controllers.</summary>
    public class ActivityView
    {
        public const string Overview = "Overview", SignIns = "Sign-ins", Failures = "Failed sign-ins", OldProtocols = "Old protocols", Lockouts = "Lockouts", AllChanges = "All changes",
            Sensitive = "Sensitive changes", Coverage = "Log coverage", NotCollected = "Not collected";
        const int MaxRows = 5000;     // a table with more is slow to build; the newest are shown

        readonly INetHost host;
        readonly ActivityState state;
        readonly ContentControl root = new ContentControl();
        SectionPage page;
        ActivityData d;

        public FrameworkElement Root { get { return root; } }

        public ActivityView(INetHost host, ActivityState state)
        {
            this.host = host; this.state = state;
            state.Changed = Render;
            Render();
        }

        /// <summary>F5: reads the logs again.</summary>
        public void Reload()
        {
            if (state.Loading.Count > 0) return;
            state.Data.Remove(state.Hours); state.SignIns.Remove(state.Hours); state.Failed.Clear();
            Render();
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static string When(DateTime t) { return t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        static string PeriodName(int hours) { return hours == 24 ? "last 24 hours" : "last " + hours / 24 + " days"; }

        static string GlyphOf(string s)
        {
            switch (s)
            {
                case Overview: return Glyph.Dashboard;
                case SignIns: return Glyph.User;
                case Failures: return Glyph.Error;
                case OldProtocols: return Glyph.Key;
                case Lockouts: return Glyph.Lock;
                case AllChanges: return Glyph.List;
                case Sensitive: return Glyph.Warning;
                case Coverage: return Glyph.Clock;
                case NotCollected: return Glyph.Info;
                case ActivityRules.Users: return Glyph.User;
                case ActivityRules.Groups: return Glyph.Group;
                case ActivityRules.Computers: return Glyph.Computer;
                case ActivityRules.OusGpos: return Glyph.Gpo;
                case ActivityRules.Permissions: return Glyph.Shield;
                case ActivityRules.Dns: return Glyph.Dns;
                case ActivityRules.Policy: return Glyph.Lock;
                default: return Glyph.Folder;
            }
        }

        static string ColorOf(string s)
        {
            switch (s)
            {
                case ActivityRules.WrongPassword: case ActivityRules.Permissions: return DashboardService.Red;
                case ActivityRules.UnknownUser: case ActivityRules.Groups: return DashboardService.Purple;
                case ActivityRules.Blocked: case ActivityRules.Policy: return DashboardService.Amber;
                case ActivityRules.PasswordExpired: case ActivityRules.Users: return DashboardService.Blue;
                case ActivityRules.Computers: return DashboardService.Teal;
                case ActivityRules.OusGpos: return DashboardService.Orange;
                case ActivityRules.Dns: return DashboardService.Green;
                default: return DashboardService.Slate;
            }
        }

        // ============================================================ page

        FrameworkElement HeaderButtons()
        {
            StackPanel p = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (int hours in new[] { 24, 24 * 7, 24 * 30 })
            {
                int h = hours;
                Button b = U.Btn(h == 24 ? "24 hours" : h / 24 + " days", null, delegate { if (state.Hours == h) return; state.Hours = h; Render(); }, h == state.Hours ? "AccentBtn" : "Btn");
                b.ToolTip = "Show the " + PeriodName(h);
                p.Children.Add(b);
            }
            Button r = U.Btn("Refresh", Glyph.Refresh, Reload, "Btn");
            r.ToolTip = "Read the logs again (F5)";
            r.IsEnabled = state.Loading.Count == 0;
            p.Children.Add(r);
            return p;
        }

        void Render()
        {
            string dns = host.Conn == null ? "" : host.Conn.DomainDns;
            if (!state.Data.TryGetValue(state.Hours, out d))
            {
                string key = "data" + state.Hours, why;
                DockPanel dp = new DockPanel();
                Border head = U.PageHeader("Activity", dns + "   \u00B7   " + PeriodName(state.Hours), Glyph.History, HeaderButtons(), null);
                DockPanel.SetDock(head, Dock.Top);
                dp.Children.Add(head);
                if (state.Failed.TryGetValue(key, out why))
                    dp.Children.Add(U.M(U.Banner("The activity could not be read: " + why, Glyph.Error, "CritBg", "CritFg"), 24, 20, 28, 0));
                else
                {
                    dp.Children.Add(DashboardView.Loading(Glyph.History, "Reading the Security logs of " + dns + "...", "Sign-in failures, lockouts and changes of the " + PeriodName(state.Hours) + " from every domain controller. Large logs can take a few minutes; you can use the other pages meanwhile."));
                    int hours = state.Hours;
                    Load(key, "the activity", c => ActivityService.Collect(c, hours), x => state.Data[hours] = x);
                }
                root.Content = dp;
                return;
            }
            List<SectionDef> defs = new List<SectionDef>
            {
                new SectionDef(Overview, GlyphOf(Overview), 0, null), new SectionDef(SignIns, GlyphOf(SignIns), 0, null), new SectionDef(Failures, GlyphOf(Failures), d.Failures.Count, null),
                new SectionDef(OldProtocols, GlyphOf(OldProtocols), 0, null), new SectionDef(Lockouts, GlyphOf(Lockouts), d.Lockouts.Count, d.Lockouts.Count > 0 ? "warn" : null),
                new SectionDef(Sensitive, GlyphOf(Sensitive), d.Changes.Count(x => x.Admin), "warn"), new SectionDef(AllChanges, GlyphOf(AllChanges), d.Changes.Count, null)
            };
            foreach (string a in ActivityRules.Areas)
            {
                int n = d.Changes.Count(x => x.Area == a);
                if (n > 0 || a == ActivityRules.Users || a == ActivityRules.Groups || a == state.Section) defs.Add(new SectionDef(a, GlyphOf(a), n, null));
            }
            defs.Add(new SectionDef(Coverage, GlyphOf(Coverage), 0, null));
            int errors = Errors().Count;
            if (errors > 0 || state.Section == NotCollected) defs.Add(new SectionDef(NotCollected, GlyphOf(NotCollected), errors, "warn"));
            page = new SectionPage("Activity", dns + "   \u00B7   " + PeriodName(state.Hours) + "   \u00B7   read " + SectionPage.Ago(d.To) + " from " + d.Read.Count + " of " + d.Dcs.Count + " domain controllers",
                HeaderButtons(), defs, "activity", Build, true, delegate (string s) { state.Section = s; });
            root.Content = page.Root;
            page.Show(state.Section);
        }

        /// <summary>Reads something in the background. The page can be left meanwhile; the result waits in the state.</summary>
        void Load<T>(string key, string what, Func<AdConnection, T> read, Action<T> keep)
        {
            if (!state.Loading.Add(key)) return;
            AdConnection c = host.Conn;
            host.SetBusy(true, "Reading " + what + " from the domain controllers...");
            Task.Run(() => read(c)).ContinueWith(delegate (Task<T> done)
            {
                state.Loading.Remove(key);
                bool failed = done.IsFaulted;
                string error = failed ? AdActions.Friendly(done.Exception.GetBaseException()) : null;
                host.SetBusy(false, failed ? "Could not read " + what + ": " + error : "Read " + what + ".");
                if (c != host.Conn) return;   // another domain was opened meanwhile
                if (failed) state.Failed[key] = error; else keep(done.Result);
                if (state.Changed != null) state.Changed();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        List<DomainAudit.CollectError> Errors()
        {
            List<DomainAudit.CollectError> l = new List<DomainAudit.CollectError>(d.Errors);
            SignInData s;
            if (state.SignIns.TryGetValue(state.Hours, out s)) l.AddRange(s.Errors);
            return l;
        }

        FrameworkElement Build(string section, StackPanel sp)
        {
            if (d.Read.Count == 0 && section != NotCollected && section != Coverage)
            {
                sp.Children.Add(U.Banner("No domain controller let AD Doctor read its Security log, so there is nothing to show. " + (d.Errors.Count > 0 ? d.Errors[0].Check + ": " + d.Errors[0].Error : ""), Glyph.Error, "CritBg", "CritFg"));
                return null;
            }
            switch (section)
            {
                case Overview: OverviewPage(sp); return null;
                case SignIns: return SignInPage(sp);
                case Failures: return FailurePage(sp);
                case OldProtocols: return OldPage(sp);
                case Lockouts: return LockoutPage(sp);
                case Coverage: CoveragePage(sp); return null;
                case NotCollected: SectionPage.NotCollected(sp, Errors(), "The account needs to be in Event Log Readers or be an administrator on the domain controllers, and their firewall has to allow Remote Event Log Management."); return null;
                case Sensitive:
                    Intro(sp, "Changes to admin groups, accounts that became easier to attack, permissions on the domain itself, security policies, trusts and cleared logs.");
                    return ChangeTable(sp, d.Changes.FindAll(x => x.Admin), "sensitive changes", true);
                case AllChanges: return ChangeTable(sp, d.Changes, "changes", true);
                default:
                    return ChangeTable(sp, d.Changes.FindAll(x => x.Area == section), section + " changes", false);
            }
        }

        // ============================================================ helpers

        static void Intro(StackPanel sp, string text) { sp.Children.Add(U.M(U.Wrap(U.Dim(text, 12.5)), 0, -6, 0, 12)); }

        static void Notes(StackPanel sp, List<string> notes) { foreach (string n in notes) sp.Children.Add(U.Banner(n, Glyph.Warning, "WarnBg", "WarnFg")); }

        /// <summary>Says that an empty list may mean "not logged" when no DC recorded that kind of event.</summary>
        void NotLogged(StackPanel sp, params string[] topics)
        {
            foreach (AuditTopic t in d.Topics)
                if (t.SeenOn.Count == 0 && Array.IndexOf(topics, t.Name) >= 0)
                    sp.Children.Add(U.Banner(t.Name + ": no domain controller logged such an event in this period. Either nothing happened, or it isn't audited. The setting is " + t.Setting + ".", Glyph.Info, "InfoBg", "InfoFg"));
        }

        void OpenRow(GridRow r)
        {
            ActivityItem i = r.Tag as ActivityItem;
            if (i == null) { if (r.Tag is string) host.OpenItem("sam", (string)r.Tag); return; }
            if (i.Gone) { host.SetStatus(i.Target + " was deleted, so it can't be opened."); return; }
            if (i.TargetDn.Length > 0) host.OpenItem("dn", i.TargetDn);
            else if (i.Area == ActivityRules.Policy) host.SetStatus("There is no object to open for this change.");
            else host.OpenItem("sam", i.Target);
        }

        /// <summary>A filterable table that fills the rest of the page.</summary>
        FrameworkElement Fill(StackPanel sp, List<GridRow> rows, string none, string what, params string[] cols)
        {
            if (rows.Count == 0) { sp.Children.Add(U.Dim(none, 13)); return null; }
            if (rows.Count > MaxRows)
            {
                sp.Children.Add(U.M(U.Dim("Showing the first " + N(MaxRows) + " of " + N(rows.Count) + ". Choose a shorter period to see the rest.", 12), 0, 0, 0, 8));
                rows = rows.GetRange(0, MaxRows);
            }
            DataGrid g = U.Table(cols);
            foreach (DataGridColumn c in g.Columns) if (!c.Width.IsStar) c.MinWidth = c.Width.Value;   // on a narrow window: scroll, don't cut off dates
            U.OnOpen(g, OpenRow);
            return U.Card(U.FilteredGrid(g, rows, "Filter " + what + "..."), 12);
        }

        /// <summary>Cards side by side while there is room, below each other when there isn't.</summary>
        static void Cards(StackPanel sp, params Border[] cards)
        {
            FillPanel p = new FillPanel { FillLast = true, Margin = new Thickness(0, 0, -14, 0) };
            foreach (Border b in cards) { b.Width = 400; b.Margin = new Thickness(0, 0, 14, 14); p.Add(b); }
            sp.Children.Add(p);
        }

        /// <summary>Columns per hour or day, one colour per kind.</summary>
        static Border Chart(string title, string glyph, DateTime to, int hours, string[] kinds, IEnumerable<KeyValuePair<DateTime, string>> events, string unit, double height = 170)
        {
            List<DateTime> slots = ActivityRules.Slots(to, hours);
            int[,] n = new int[slots.Count, kinds.Length];
            foreach (KeyValuePair<DateTime, string> e in events) { int k = Array.IndexOf(kinds, e.Value); if (k >= 0) n[ActivityRules.SlotOf(slots, e.Key), k]++; }
            List<Charts.Column> cols = new List<Charts.Column>();
            for (int i = 0; i < slots.Count; i++)
            {
                string when = hours <= 24 ? slots[i].ToString("HH:mm", CultureInfo.CurrentCulture) : slots[i].ToString("ddd d MMM", CultureInfo.CurrentCulture);
                Charts.Column c = new Charts.Column { Label = hours <= 24 ? slots[i].ToString("HH", CultureInfo.CurrentCulture) : hours <= 24 * 7 ? slots[i].ToString("ddd", CultureInfo.CurrentCulture) : slots[i].Day.ToString(CultureInfo.CurrentCulture), Highlight = true };
                string tip = "";
                for (int k = 0; k < kinds.Length; k++)
                {
                    c.Parts.Add(new DashItem(kinds[k], n[i, k], ColorOf(kinds[k]), null));
                    if (n[i, k] > 0 && kinds.Length > 1) tip += "\n" + kinds[k] + ": " + N(n[i, k]);
                }
                c.Tip = when + ": " + N(c.Total) + " " + unit + tip;
                if (slots.Count <= 7 && c.Total > 0) c.Top = N(c.Total);
                cols.Add(c);
            }
            StackPanel body = new StackPanel();
            if (kinds.Length > 1) body.Children.Add(U.M(Charts.Key(kinds.Select(k => new DashItem(k, 0, ColorOf(k), null)).ToArray()), 0, 0, 0, 8));
            body.Children.Add(Charts.Columns(cols, height));
            return SectionPage.Block(title, glyph, body);
        }

        static List<DashItem> Top(IEnumerable<string> names, int max, string color)
        {
            return names.Where(x => x.Length > 0).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(max)
                .Select(g => new DashItem(g.Key, g.Count(), color, null)).ToList();
        }

        Border TopCard(string title, string glyph, List<DashItem> items, string hue, Action<DashItem> click)
        {
            return U.TitledCard(title, glyph, items.Count == 0 ? (UIElement)U.Dim("None.", 12.5) : Charts.Bars(items, click, "Hue" + hue + "Solid"), null);
        }

        void OpenSam(DashItem i) { host.OpenItem("sam", i.Label); }

        // ============================================================ sections

        void OverviewPage(StackPanel sp)
        {
            Notes(sp, d.Notes);
            if (d.Errors.Count > 0) sp.Children.Add(U.Banner("Some logs could not be read, so numbers can be too low. See Not collected.", Glyph.Warning, "WarnBg", "WarnFg"));
            int sensitive = d.Changes.Count(x => x.Admin), created = d.Changes.Count(x => x.Id == 4720);
            int gone = d.Changes.Count(x => x.Gone), accounts = d.Failures.Select(x => x.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            int adminAdds = d.Changes.Count(x => x.Admin && x.What == ActivityRules.Added);
            FillPanel tiles = new FillPanel { Margin = new Thickness(0, 0, -12, 14) };
            tiles.Add(DashboardView.Tile(Glyph.Error, N(d.Failures.Count), "Failed sign-ins", N(accounts) + (accounts == 1 ? " account" : " accounts"), null, delegate { page.Show(Failures); }));
            tiles.Add(DashboardView.Tile(Glyph.Lock, N(d.Lockouts.Count), "Lockouts", N(d.Lockouts.Select(x => x.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count()) + " accounts", d.Lockouts.Count > 0 ? Severity.Warning : (Severity?)null, delegate { page.Show(Lockouts); }));
            tiles.Add(DashboardView.Tile(Glyph.Warning, N(sensitive), "Sensitive changes", N(adminAdds) + " added to admin groups", sensitive > 0 ? Severity.Critical : (Severity?)null, delegate { page.Show(Sensitive); }));
            tiles.Add(DashboardView.Tile(Glyph.List, N(d.Changes.Count), "All changes", N(created) + " new users, " + N(gone) + " deleted", null, delegate { page.Show(AllChanges); }));
            sp.Children.Add(tiles);

            sp.Children.Add(Chart("Failed sign-ins", Glyph.Error, d.To, d.Hours, ActivityRules.Reasons, d.Failures.Select(x => new KeyValuePair<DateTime, string>(x.Time, x.Reason)), "failed sign-ins"));
            sp.Children.Add(Chart("Changes", Glyph.List, d.To, d.Hours, ActivityRules.Areas.Where(a => d.Changes.Exists(x => x.Area == a) || a == ActivityRules.Users).ToArray(), d.Changes.Select(x => new KeyValuePair<DateTime, string>(x.Time, x.Area)), "changes"));

            List<GridRow> last = d.Changes.Where(x => x.Admin).Take(8).Select(x => new GridRow(x.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), x.What, x.Target, x.Detail, x.By).WithTag(x)).ToList();
            sp.Children.Add(SectionPage.Block("Latest sensitive changes", Glyph.Warning, SectionPage.TableOrNone(last, OpenRow, "None in this period.", "Time|125", "What|1.2*", "Object|1.2*", "Detail|1.5*", "By|1.2*")));
            Cards(sp,
                TopCard("Most failed sign-ins", Glyph.User, Top(d.Failures.Where(x => x.Reason != ActivityRules.UnknownUser).Select(x => x.Target), 6, DashboardService.Blue), "User", OpenSam),
                TopCard("Where failures come from", Glyph.Computer, Top(d.Failures.Select(x => x.Source), 6, DashboardService.Teal), "Computer", null),
                TopCard("Who changes most", Glyph.Shield, Top(d.Changes.Select(x => x.By), 6, DashboardService.Slate), "Secure", delegate (DashItem i) { host.OpenItem("sam", i.Label.Substring(i.Label.IndexOf('\\') + 1)); }));
        }

        FrameworkElement FailurePage(StackPanel sp)
        {
            Intro(sp, "Every attempt that a domain controller refused. An attempt that two domain controllers logged is counted once. Computer accounts are left out.");
            NotLogged(sp, "Failed Kerberos sign-ins", "Failed NTLM sign-ins");
            List<GridRow> rows = d.Failures.Select(x => new GridRow(When(x.Time), x.Target, x.Reason, x.Detail, x.Source, x.What, x.Dc).WithTag(x.Reason == ActivityRules.UnknownUser ? null : (object)x.Target)).ToList();
            return Fill(sp, rows, "No failed sign-in in this period.", "failed sign-ins", "Time|140", "Account|1.1*", "Reason|175", "Detail|1.4*", "From|1*", "How|75", "DC|75");
        }

        FrameworkElement LockoutPage(StackPanel sp)
        {
            Intro(sp, "Accounts that were locked, the computer the wrong passwords came from, and who unlocked them. Open an account to see its bad passwords one by one under Security events.");
            NotLogged(sp, "Users, passwords and lockouts");
            Dictionary<string, int> times = d.Lockouts.GroupBy(x => x.Target, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            List<GridRow> rows = d.Lockouts.Select(x => new GridRow(When(x.Time), x.Target, x.Source.Length > 0 ? x.Source : "not logged", N(times[x.Target]), x.By, x.Detail.Replace("Unlocked ", ""), x.Dc).WithTag(x)).ToList();
            return Fill(sp, rows, "No lockout in this period.", "lockouts", "Time|140", "Account|1.2*", "Caused by computer|1.2*", "Lockouts|75", "Unlocked by|1.2*", "Unlocked at|125", "DC|90");
        }

        FrameworkElement ChangeTable(StackPanel sp, List<ActivityItem> items, string what, bool area)
        {
            NotLogged(sp, "Users, passwords and lockouts", "Security groups and members", "OUs, GPOs, moves, permissions and DNS");
            List<GridRow> rows = items.Select(delegate (ActivityItem x)
            {
                GridRow r = area ? new GridRow(When(x.Time), x.Area, x.What, x.Target, x.Detail, x.By, x.Dc) : new GridRow(When(x.Time), x.What, x.Target, x.Detail, x.By, x.Dc);
                r.WithTag(x);
                if (x.Admin) r.Sev(Severity.Warning);
                return r;
            }).ToList();
            return area
                ? Fill(sp, rows, "No such change in this period.", what, "Time|140", "Area|135", "What|1.7*", "Object|1.35*", "Detail|2*", "By|1.4*", "DC|65")
                : Fill(sp, rows, "No such change in this period.", what, "Time|140", "What|1.4*", "Object|1.3*", "Detail|2*", "By|1.3*", "DC|75");
        }

        /// <summary>Successful sign-ins are many, so they are read only when someone opens a section that needs them.</summary>
        SignInData NeedSignIns(StackPanel sp)
        {
            SignInData s;
            if (state.SignIns.TryGetValue(state.Hours, out s)) { Notes(sp, s.Notes); return s; }
            string key = "signins" + state.Hours, why;
            if (state.Failed.TryGetValue(key, out why)) { sp.Children.Add(U.Banner("The sign-ins could not be read: " + why, Glyph.Error, "CritBg", "CritFg")); return null; }
            sp.Children.Add(SectionPage.Loading("Reading the successful sign-ins of the " + PeriodName(state.Hours) + ". There are many, so this can take a few minutes. You can use the other pages meanwhile."));
            int hours = state.Hours;
            Load(key, "the sign-ins", c => ActivityService.CollectSignIns(c, hours), x => state.SignIns[hours] = x);
            return null;
        }

        FrameworkElement SignInPage(StackPanel sp)
        {
            SignInData s = NeedSignIns(sp);
            if (s == null) return null;
            Intro(sp, "Sign-ins that a domain controller accepted: Kerberos tickets for a new session and NTLM checks. One person can cause several a day.");
            NotLogged(sp, "Successful sign-ins");
            if (s.Users.Count > 0) sp.Children.Add(Chart(N(s.Times.Count) + " sign-ins by " + N(s.Users.Count) + " accounts", Glyph.User, s.To, s.Hours, new[] { ActivityRules.Users }, s.Times.Select(t => new KeyValuePair<DateTime, string>(t, ActivityRules.Users)), "sign-ins", 110));
            List<GridRow> rows = s.Users.Values.OrderByDescending(u => u.Last).Select(u => new GridRow(u.Name, N(u.Count), When(u.Last), Places(u.From), N(u.From.Count), u.Ntlm > 0 ? N(u.Ntlm) : "", u.Rc4 > 0 ? N(u.Rc4) : "").WithTag(u.Name)).ToList();
            return Fill(sp, rows, "No sign-in in this period.", "sign-ins", "Account|1.2*", "Sign-ins|75", "Last|140", "From|2*", "Devices|70", "NTLM|65", "Old encryption|105");
        }

        static string Places(Dictionary<string, int> from)
        {
            string s = string.Join(", ", from.OrderByDescending(x => x.Value).Take(3).Select(x => x.Key).ToArray());
            return from.Count > 3 ? s + " and " + N(from.Count - 3) + " more" : s;
        }

        FrameworkElement OldPage(StackPanel sp)
        {
            SignInData s = NeedSignIns(sp);
            if (s == null) return null;
            Intro(sp, "Who still uses NTLM, or Kerberos with RC4 or DES. Both are easier to attack and Microsoft is switching them off, so find these uses first. An empty Service with NTLM is normal: the log doesn't name it.");
            List<GridRow> rows = s.Old.Values.OrderByDescending(o => o.Count).Select(o => new GridRow(o.Protocol, o.Account, o.Service, o.From, N(o.Count), When(o.Last)).WithTag(o.Account)).ToList();
            return Fill(sp, rows, "No NTLM, RC4 or DES use was logged in this period.", "old protocols", "Protocol|80", "Account|1.3*", "Service|1.2*", "From|1.3*", "Times|75", "Last|140");
        }

        void CoveragePage(StackPanel sp)
        {
            Intro(sp, "AD Doctor shows what the domain controllers still have in their Security logs. Here is how far back they go and which kinds of events they record.");
            Notes(sp, d.Notes);
            List<GridRow> logs = new List<GridRow>();
            foreach (ActivityLog l in d.Logs)
                logs.Add(new GridRow(l.Dc, l.Oldest.HasValue ? l.Oldest.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "-", l.Oldest.HasValue ? Days(d.To - l.Oldest.Value) : "-", l.Records.ToString("N0", CultureInfo.CurrentCulture),
                    Mb(l.Bytes), l.MaxBytes > 0 ? Mb(l.MaxBytes) : "-", l.Mode));
            sp.Children.Add(SectionPage.Block("Security logs", Glyph.Clock, SectionPage.TableOrNone(logs, null, "No log could be read.", "DC|1.2*", "Oldest event|130", "Goes back|100", "Events|90", "Size|80", "Maximum|80", "When full|1.2*")));

            List<GridRow> topics = new List<GridRow>();
            foreach (AuditTopic t in d.Topics)
            {
                List<string> missing = d.Read.FindAll(x => !t.SeenOn.Contains(x));
                bool all = d.Read.Count > 0 && missing.Count == 0, none = t.SeenOn.Count == 0;
                string state = none ? "Nothing logged" : all ? "Logged" : t.EveryDc ? "Not on " + string.Join(", ", missing.ToArray()) : "Logged on " + string.Join(", ", t.SeenOn.ToArray());
                GridRow r = new GridRow(t.Name, state, t.Setting);
                if (none || (t.EveryDc && !all)) r.Sev(Severity.Warning);
                topics.Add(r);
            }
            StackPanel body = new StackPanel();
            body.Children.Add(U.M(U.Wrap(U.Dim("\u201CNothing logged\u201D means that nothing of the kind happened in this period or that it isn't audited; the log can't tell which. Set auditing in a GPO linked to the Domain Controllers OU, under Computer Configuration > Policies > Windows Settings > Security Settings > Advanced Audit Policy Configuration.", 12.5)), 0, 0, 0, 10));
            body.Children.Add(SectionPage.Table(topics, null, 0, "Events|1.5*", "This period|1*", "Audit setting|2.5*"));
            foreach (AuditTopic t in d.Topics) if (t.Note != null) body.Children.Add(U.M(U.Wrap(U.Dim(t.Name + ": " + char.ToLowerInvariant(t.Note[0]) + t.Note.Substring(1), 12.5)), 0, 10, 0, 0));
            sp.Children.Add(SectionPage.Block("What is recorded", Glyph.List, body));
        }

        static string Days(TimeSpan t) { return t.TotalDays >= 2 ? N((int)t.TotalDays) + " days" : N((int)t.TotalHours) + " hours"; }
        static string Mb(long bytes) { return (bytes / 1048576.0).ToString("N0", CultureInfo.CurrentCulture) + " MB"; }
    }
}
