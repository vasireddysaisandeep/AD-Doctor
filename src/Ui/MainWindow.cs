using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ADDoctor
{
    public class MainWindow : Window, INetHost
    {
        AdConnection conn;
        bool readOnly;                // change actions hidden and refused; switched in the account menu
        readonly bool readOnlyLocked; // started with /readonly: read-only can't be turned off in the app

        // sidebar
        TextBlock connName, connDetail;
        Border connDot;
        RadioButton navDashboard, navUsers, navComputers, navGroups, navGpos, navDelegation, navAudit, navDhcp, navDns, navReports, navActivity, navInsights;

        // results column
        ColumnDefinition resultsColumn;
        TextBox search;
        ListBox results;
        TextBlock resultTitle, resultInfo;
        Button resultExport;
        List<SearchHit> shownHits = new List<SearchHit>();   // everything behind the results list, for the export

        // main area
        ContentControl main;
        ProgressBar progress;
        TextBlock status;
        TabControl tabs;

        ObjectDetails current;
        SearchHit currentHit;
        int loadToken, searchToken;   // bumped on every navigation; stale async results are dropped
        string loadingDn;             // object currently being loaded (null when idle)
        readonly Stack<SearchHit> history = new Stack<SearchHit>();
        DashboardData dash;
        bool onDashboard = true;
        bool onDelegation;            // the domain-wide "Delegation" page is showing
        bool onAudit;                // the "Health" page is showing
        AuditResult audit;          // last completed audit of the connected domain
        AuditProgressView auditRun; // non-null while an audit is running
        string auditError;           // why the last audit failed, shown on the intro page
        bool backToAudit;            // Back from an object opened from the audit returns there
        string netPage;              // "DNS", "DHCP", "Reports", "Activity", "Insights" or "M365" while that page is showing, else null
        ReportsView reportsView;
        ReportsState reports = new ReportsState();   // open report and what was read, dropped when the domain changes
        InsightsView insightsView;
        InsightsState insights = new InsightsState();   // dropped when the domain changes
        ActivityView activityView;
        ActivityState activity = new ActivityState();   // period, section and what was read, dropped when the domain changes
        CloudPage cloud;             // Microsoft 365: kept when the domain changes, it has its own sign-in
        string backToNet;            // Back from an object opened from the DNS or DHCP page returns there
        DnsData dnsData;             // last read of the DNS servers (also refreshed by a Health run)
        DhcpData dhcpData;           // last read of the DHCP servers (also refreshed by a Health run)
        DnsView dnsView;
        DhcpView dhcpView;
        bool dnsLoading, dhcpLoading;
        string dnsSection, dhcpSection;   // section shown last, kept across Back and theme changes
        AppModel model;              // on-premises, cloud or hybrid: which menu the sidebar shows
        FrameworkElement question;   // the first-start question while it covers the window, else null
        string kind = "All";
        string pendingEventQuery;
        string lastTab;
        int busy;

        public MainWindow(bool forceReadOnly)
        {
            readOnlyLocked = forceReadOnly;
            model = ModelPage.Saved ?? AppModel.Hybrid;
            cloudSide = Settings.Get("side", "ad") == "m365";
            readOnly = forceReadOnly || Settings.Get("readonly", "0") == "1";
            UpdateTitle();
            Width = 1520; Height = 940;
            MinWidth = 960; MinHeight = 540;   // must fit a laptop at 175% scaling (1097 x 617)
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily(Theme.UiFont);
            FontSize = 13;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SetResourceReference(BackgroundProperty, "Bg");
            SetResourceReference(ForegroundProperty, "Text");
            Content = BuildLayout();
            ExportFile.Status = SetStatus;
            ExportFile.Domain = delegate { return conn == null ? "" : conn.DomainDns; };
            ExportFile.Subject = delegate (DataGrid g) { return current != null && tabs != null && tabs.IsAncestorOf(g) ? current.Kind + ": " + current.Name + "   \u00B7   " + current.Dn : ""; };
            ApplyModel();

            SourceInitialized += delegate { Theme.ApplyTitleBar(this); WindowFit.Apply(this); };
            Loaded += delegate { CheckForUpdate(); };
            Loaded += delegate { if (ModelPage.Saved == null) AskModel(); else StartModel(); };
            Theme.Changed += OnThemeChanged;
            PreviewKeyDown += OnKey;
            SizeChanged += delegate { if (resultsColumn.Width.Value > 0) ShowResultsColumn(true); };
        }

        // ============================================================ IHost

        public AdConnection Conn { get { return conn; } }
        public Window Win { get { return this; } }
        public void SetStatus(string text) { status.Text = text ?? ""; }

        public void SetBusy(bool on, string text)
        {
            busy += on ? 1 : -1;
            if (busy < 0) busy = 0;
            progress.Visibility = busy > 0 ? Visibility.Visible : Visibility.Hidden;
            if (text != null) status.Text = text;
        }

        public void ShowPage(string title) { SelectPage(title, false); }

        public string TakePendingEventQuery()
        {
            string q = pendingEventQuery;
            pendingEventQuery = null;
            return q;
        }

        // ============================================================ layout

        FrameworkElement BuildLayout()
        {
            Grid root = layout = new Grid();
            sideColumn = new ColumnDefinition { Width = new GridLength(SideWidth) };
            root.ColumnDefinitions.Add(sideColumn);
            resultsColumn = new ColumnDefinition { Width = new GridLength(0) };
            root.ColumnDefinitions.Add(resultsColumn);
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            FrameworkElement side = BuildSidebar();
            FrameworkElement list = BuildResults();
            FrameworkElement area = BuildMainArea();
            Grid.SetColumn(list, 1);
            Grid.SetColumn(area, 2);
            root.Children.Add(side);
            root.Children.Add(list);
            root.Children.Add(area);
            return root;
        }

        // ------------------------------------------------------------ on-premises, cloud or hybrid

        Grid layout;
        readonly List<UIElement> onPremItems = new List<UIElement>();   // sidebar parts that need a domain
        StackPanel cloudMenu;                                            // the Microsoft 365 sections, in place of the items above
        readonly Dictionary<string, RadioButton> cloudNav = new Dictionary<string, RadioButton>();
        readonly Dictionary<string, Border> cloudBadges = new Dictionary<string, Border>();

        /// <summary>First start: the question covers the whole window, and nothing connects before it is answered.</summary>
        void AskModel()
        {
            foreach (UIElement e in layout.Children) e.Visibility = Visibility.Hidden;
            question = ModelPage.Build(delegate (AppModel m)
            {
                layout.Children.Remove(question);
                question = null;
                foreach (UIElement e in layout.Children) e.Visibility = Visibility.Visible;
                ModelPage.Saved = model = m;
                ApplyModel();
                StartModel();
            });
            Grid.SetColumnSpan(question, 3);
            layout.Children.Add(question);
        }

        bool cloudSide;                   // hybrid: the switch at the top of the sidebar is on Microsoft 365
        Border sideSwitch;
        System.Windows.Controls.Primitives.UniformGrid sideSwitchHalves;
        RadioButton switchAd, switchCloud;
        AdPlace adPlace;                  // the Active Directory page that was open when the sidebar went to Microsoft 365

        /// <summary>The sidebar shows Microsoft 365 instead of Active Directory.</summary>
        bool InCloud { get { return model == AppModel.Cloud || (model == AppModel.Hybrid && cloudSide); } }

        /// <summary>Where someone was in Active Directory, to return to it after a look at Microsoft 365.</summary>
        class AdPlace
        {
            public bool Dashboard, Delegation, Audit, Results, BackToAudit;
            public string Net, BackToNet;
            public RadioButton Nav;
        }

        /// <summary>Opens the first page: Microsoft 365, or the domain of this PC. A domain is only looked for when its side is open.</summary>
        void StartModel()
        {
            if (InCloud) { SetStatus("Ready."); ShowNet("M365", false); }
            else
            {
                onDashboard = true; netPage = null;
                navDashboard.IsChecked = true;
                ShowResultsColumn(false);
                main.Content = EmptyState("Connecting...", "Looking for your domain.");
                Forget(ConnectFlow(Settings.Get("server", ""), "", "", true));
            }
        }

        /// <summary>Changes the answer to the first-start question. Hybrid keeps the side that is open.</summary>
        void SetModel(AppModel m)
        {
            if (model == m) return;
            bool was = InCloud;
            if (m == AppModel.Hybrid) KeepSide(was);
            ModelPage.Saved = model = m;
            OpenSide(was);
        }

        /// <summary>The switch at the top of the sidebar (hybrid). The side is remembered for the next start.</summary>
        void SetSide(bool m365)
        {
            if (model != AppModel.Hybrid || cloudSide == m365) return;
            KeepSide(m365);
            OpenSide(!m365);
        }

        void KeepSide(bool m365)
        {
            cloudSide = m365;
            Settings.Set("side", m365 ? "m365" : "ad");
        }

        /// <summary>Shows the menu and page of the side that is now chosen. The domain connection and the Microsoft 365 sign-in both stay.</summary>
        void OpenSide(bool wasCloud)
        {
            if (InCloud && !wasCloud)
            {
                ++connectToken; connecting = false;   // an attempt that is still running must not open its page or ask for a domain
                adPlace = new AdPlace { Dashboard = onDashboard, Delegation = onDelegation, Audit = onAudit, Net = netPage, Results = resultsColumn.Width.Value > 0,
                    BackToAudit = backToAudit, BackToNet = backToNet };
                foreach (UIElement e in onPremItems)
                {
                    RadioButton rb = e as RadioButton;
                    if (rb != null && rb.IsChecked == true) adPlace.Nav = rb;
                }
            }
            ApplyModel();
            if (InCloud == wasCloud) return;
            if (InCloud || conn == null) StartModel();
            else ReturnToAd();
        }

        void ReturnToAd()
        {
            AdPlace p = adPlace ?? new AdPlace { Dashboard = true, Nav = navDashboard };
            foreach (RadioButton rb in cloudNav.Values) rb.IsChecked = false;
            if (p.Nav != null) p.Nav.IsChecked = true;
            if (p.Dashboard) ShowDashboard(false);
            else if (p.Delegation) ShowDelegation();
            else if (p.Audit) ShowAudit();
            else if (p.Net != null) ShowNet(p.Net, false);
            else LeaveDashboard();   // the open object, or the empty state next to a list
            backToAudit = p.BackToAudit; backToNet = p.BackToNet;
            ShowResultsColumn(p.Results);
            SetStatus("Connected to " + conn.DomainDns + ".");
        }

        /// <summary>Shows the menu that belongs to the choice.</summary>
        void ApplyModel()
        {
            foreach (UIElement e in onPremItems) e.Visibility = InCloud ? Visibility.Collapsed : Visibility.Visible;
            if (sideCollapsed) quickSection.Visibility = Visibility.Collapsed;
            cloudMenu.Visibility = InCloud ? Visibility.Visible : Visibility.Collapsed;
            sideSwitch.Visibility = model == AppModel.Hybrid ? Visibility.Visible : Visibility.Collapsed;
            (cloudSide ? switchCloud : switchAd).IsChecked = true;
            UpdateTitle();
            UpdateAccount();
            UpdateCloudMenu();
        }

        /// <summary>Active Directory | Microsoft 365, under the name of the app. Two icons, one above the other, in the narrow sidebar.</summary>
        Border BuildSideSwitch()
        {
            sideSwitchHalves = new System.Windows.Controls.Primitives.UniformGrid();
            switchAd = SwitchHalf("Active Directory", Glyph.Server, false);
            switchCloud = SwitchHalf("Microsoft 365", Glyph.Cloud, true);
            sideSwitchHalves.Children.Add(switchAd);
            sideSwitchHalves.Children.Add(switchCloud);
            sideSwitch = new Border();
            sideSwitch.CornerRadius = new CornerRadius(9);
            sideSwitch.Padding = new Thickness(3);
            sideSwitch.Margin = new Thickness(0, 0, 0, 14);
            sideSwitch.SetResourceReference(Border.BackgroundProperty, "SideHover");
            sideSwitch.Child = sideSwitchHalves;
            LayOutSideSwitch();
            return sideSwitch;
        }

        RadioButton SwitchHalf(string text, string glyph, bool m365)
        {
            RadioButton rb = new RadioButton();
            Style st = U.S("SideSwitch");
            if (st != null) rb.Style = st;
            rb.GroupName = "side";
            rb.ToolTip = m365 ? "Show Microsoft 365" : "Show Active Directory";
            System.Windows.Automation.AutomationProperties.SetName(rb, text);
            Grid g = new Grid();
            g.Children.Add(U.Icon(glyph, 15, null));
            g.Children.Add(U.Text(text, 12.5, FontWeights.SemiBold, null));
            rb.Content = g;
            rb.Checked += delegate { SetSide(m365); };
            return rb;
        }

        void LayOutSideSwitch()
        {
            sideSwitchHalves.Columns = sideCollapsed ? 1 : 2;
            sideSwitchHalves.Rows = sideCollapsed ? 2 : 1;
            foreach (RadioButton rb in sideSwitchHalves.Children)
            {
                UIElementCollection parts = ((Grid)rb.Content).Children;
                parts[0].Visibility = sideCollapsed ? Visibility.Visible : Visibility.Collapsed;
                parts[1].Visibility = sideCollapsed ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        /// <summary>The Microsoft 365 sections as sidebar items, under small headings.</summary>
        StackPanel BuildCloudMenu()
        {
            StackPanel sp = new StackPanel();
            string group = null;
            foreach (string s in CloudView.Sections)
            {
                string section = s, g = CloudView.GroupOf(s);
                if (g != null && g != group)
                {
                    TextBlock h = U.Text(g, 12, FontWeights.SemiBold, "SideDim");
                    h.Margin = new Thickness(12, 14, 0, 5);
                    sideTexts.Add(h);
                    sp.Children.Add(h);
                }
                group = g;
                RadioButton rb = Nav(s, CloudView.GlyphOf(s), delegate { OpenCloud(section); });
                UIElement label = (UIElement)rb.Content;
                rb.Content = null;
                Border badge = U.Chip("0", null, "SideHover", "SideText");
                badge.Margin = new Thickness(6, 0, 0, 0);
                badge.Padding = new Thickness(7, 1, 7, 1);
                DockPanel row = new DockPanel();
                DockPanel.SetDock(badge, Dock.Right);
                row.Children.Add(badge);
                row.Children.Add(label);
                rb.Content = row;
                cloudNav[s] = rb;
                cloudBadges[s] = badge;
                sp.Children.Add(rb);
            }
            return sp;
        }

        void OpenCloud(string section)
        {
            if (netPage != "M365") ShowNet("M365", false);
            cloud.Open(section);
        }

        /// <summary>Marks the open section and refreshes the numbers and the tenant name.</summary>
        void UpdateCloudMenu()
        {
            if (!InCloud) return;
            RadioButton open;
            if (cloud != null && cloudNav.TryGetValue(cloud.Section, out open)) open.IsChecked = true;
            foreach (Border b in cloudBadges.Values) b.Visibility = Visibility.Collapsed;
            if (cloud != null && cloud.Sections != null && !sideCollapsed)
                foreach (SectionDef d in cloud.Sections)
                {
                    Border b;
                    if (d.Count == 0 || !cloudBadges.TryGetValue(d.Name, out b)) continue;
                    TextBlock t = (TextBlock)((StackPanel)b.Child).Children[0];
                    t.Text = d.Count > 999 ? "999+" : d.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
                    bool crit = d.Worst == "Critical";
                    b.SetResourceReference(Border.BackgroundProperty, crit ? "SideCritBg" : "SideHover");
                    t.SetResourceReference(TextBlock.ForegroundProperty, crit ? "SideCrit" : "SideText");
                    b.Visibility = Visibility.Visible;
                }
            UpdateAccount();
        }

        /// <summary>The button at the bottom of the sidebar: the domain, or the tenant while Microsoft 365 is shown.</summary>
        void UpdateAccount()
        {
            if (InCloud)
            {
                bool on = cloud != null && cloud.SignedIn;
                connName.Text = cloud != null && cloud.Tenant != null ? cloud.Tenant : on ? "Microsoft 365" : "Not signed in";
                connDetail.Text = cloud != null && cloud.Account != null ? cloud.Account : "Microsoft 365";
                connDetail.ToolTip = connDetail.Text;
                connDot.Background = Theme.Solid(on ? DashboardService.Green : DashboardService.Gray);
                return;
            }
            connName.Text = conn != null ? conn.DomainDns : connecting ? "Connecting..." : "Not connected";
            connDetail.Text = "";
            connDetail.ToolTip = conn != null ? conn.ConnectedDc : null;
            connDot.Background = Theme.Solid(conn != null ? DashboardService.Green : DashboardService.Gray);
            UpdateConnDetail();
        }

        /// <summary>On-premises / Cloud / Hybrid selector in the account menu.</summary>
        FrameworkElement ModelSwitch()
        {
            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(U.M(U.Dim("Menu", 11.5), 2, 0, 0, 6));
            System.Windows.Controls.Primitives.UniformGrid row = new System.Windows.Controls.Primitives.UniformGrid();
            row.Rows = 1;
            row.Columns = 3;
            Style seg = U.S("Seg");
            foreach (AppModel m in new AppModel[] { AppModel.OnPrem, AppModel.Cloud, AppModel.Hybrid })
            {
                AppModel choice = m;
                RadioButton rb = new RadioButton();
                if (seg != null) rb.Style = seg;
                rb.GroupName = "model";
                rb.Margin = new Thickness(0, 0, 3, 0);
                rb.Padding = new Thickness(2, 5, 2, 5);
                rb.ToolTip = m == AppModel.OnPrem ? "Active Directory only" : m == AppModel.Cloud ? "Microsoft 365 only" : "Active Directory and Microsoft 365";
                rb.Content = U.Text(ModelPage.Name(m), 12, FontWeights.Normal, null);
                rb.IsChecked = model == m;
                rb.Checked += delegate { accountMenu.IsOpen = false; SetModel(choice); };
                row.Children.Add(rb);
            }
            sp.Children.Add(row);
            return sp;
        }

        // ------------------------------------------------------------ sidebar

        const double SideWidth = 244, RailWidth = 64;
        ColumnDefinition sideColumn;
        bool sideCollapsed;
        readonly List<UIElement> sideTexts = new List<UIElement>();   // hidden in rail mode
        FrameworkElement quickSection;
        ScrollViewer navScroll;
        StackPanel quickPanel;
        TextBlock quickChevron, collapseIcon, collapseText;
        readonly Dictionary<string, Border> quickBadges = new Dictionary<string, Border>();
        System.Windows.Controls.Primitives.Popup accountMenu;

        // query name (AdSearch.QuickFilters), sidebar label, icon, dashboard list key, critical when > 0
        static readonly string[][] QuickNav =
        {
            new string[] { "Locked-out users", "Locked out", Glyph.Lock, "users.locked", "crit" },
            new string[] { "Disabled users", "Disabled users", Glyph.Power, "users.disabled", "" },
            new string[] { "Users - password never expires", "Password never expires", Glyph.Key, "pwd.never", "" },
            new string[] { "Users - must change password at next logon", "Must change password", Glyph.Refresh, "pwd.mustchange", "" },
            new string[] { "Users - inactive 90+ days", "Inactive users", Glyph.Clock, "users.inactive", "" },
            new string[] { "Users - admin protected (adminCount=1)", "Admin-protected users", Glyph.Shield, "users.admincount", "" },
            new string[] { "Computers - inactive 90+ days", "Stale computers", Glyph.Computer, "comp.stale", "" },
            new string[] { "Computers - disabled", "Disabled computers", Glyph.Power, "comp.disabled", "" },
            new string[] { "Computers - no BitLocker key in AD", "No BitLocker key", Glyph.Lock, "bl.none", "crit" },
            new string[] { "Groups - empty", "Empty groups", Glyph.Group, "grp.empty", "" },
            new string[] { "Groups - privileged (adminCount=1)", "Privileged groups", Glyph.Shield, "grp.privileged", "" }
        };

        TextBlock SideText(string text, double size, FontWeight weight, string brush)
        {
            TextBlock t = U.Trim(U.Text(text, size, weight, brush));
            sideTexts.Add(t);
            return t;
        }

        static FrameworkElement FixedIcon(string glyph, double size, string brush)
        {
            FrameworkElement e = U.IconEl(glyph, size, brush);
            TextBlock i = e as TextBlock;
            if (i != null)
            {
                i.Width = 20;
                i.TextAlignment = TextAlignment.Center;
                return i;
            }
            Grid box = new Grid();   // vector icon: same 20 px slot as the font icons
            box.Width = 20;
            box.Children.Add(e);
            return box;
        }

        RadioButton Nav(string text, string glyph, Action onCheck)
        {
            RadioButton rb = new RadioButton();
            Style st = U.S("SideNav");
            if (st != null) rb.Style = st;
            rb.GroupName = "nav";
            rb.ToolTip = text;
            rb.Content = U.Row(FixedIcon(glyph, 15, null), U.M(SideText(text, 13.5, FontWeights.Normal, null), 12, 0, 0, 0));
            // Click (not Checked) so re-clicking the current item still works
            rb.Click += delegate { onCheck(); };
            return rb;
        }

        Button QuickItem(string[] q)
        {
            string name = q[0], key = q[3];
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(FixedIcon(q[2], 13, null));
            TextBlock t = U.Trim(U.Text(q[1], 13, FontWeights.Normal, null));
            t.Margin = new Thickness(12, 0, 6, 0);
            Grid.SetColumn(t, 1);
            g.Children.Add(t);
            Border badge = U.Chip("", null, "SideHover", "SideText");
            badge.Margin = new Thickness(0);
            badge.Padding = new Thickness(7, 1, 7, 1);
            badge.Visibility = Visibility.Collapsed;
            badge.Tag = q[4];
            Grid.SetColumn(badge, 2);
            g.Children.Add(badge);
            quickBadges[key] = badge;

            Button b = U.Btn(null, null, delegate { QuickClick(name, key); }, "SideBtn");
            b.Content = g;
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(10, 7, 10, 7);
            b.ToolTip = name;
            return b;
        }

        void QuickClick(string name, string key)
        {
            // quick lists span object types: the next typed search should not stay limited to the previous category
            kind = "All";
            foreach (RadioButton r in new RadioButton[] { navUsers, navComputers, navGroups, navGpos, navDelegation, navAudit, navDhcp, navDns, navReports, navActivity, navInsights }) r.IsChecked = false;
            backToAudit = false; backToNet = null;
            if (onDelegation || onAudit || netPage != null) LeaveDashboard();   // the list replaces the Delegation page (the dashboard stays put behind its own drill-downs)
            if (dash != null && dash.Lists.ContainsKey(key)) { ++searchToken; ShowList(key); }   // instant, from the dashboard snapshot
            else DoQuick(name);
        }

        /// <summary>Counts next to the quick lists come from the latest dashboard snapshot.</summary>
        void UpdateQuickBadges()
        {
            foreach (KeyValuePair<string, Border> kv in quickBadges)
            {
                List<SearchHit> l = null;
                if (dash != null) dash.Lists.TryGetValue(kv.Key, out l);
                Border b = kv.Value;
                StackPanel p = b.Child as StackPanel;
                TextBlock t = p != null && p.Children.Count > 0 ? p.Children[p.Children.Count - 1] as TextBlock : null;
                if (l == null || t == null) { b.Visibility = Visibility.Collapsed; continue; }
                t.Text = l.Count > 999 ? "999+" : l.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
                bool crit = (b.Tag as string) == "crit" && l.Count > 0;
                b.SetResourceReference(Border.BackgroundProperty, crit ? "SideCritBg" : "SideHover");
                t.SetResourceReference(TextBlock.ForegroundProperty, crit ? "SideCrit" : "SideText");
                b.Visibility = Visibility.Visible;
            }
        }

        void SetSidebarCollapsed(bool collapsed)
        {
            sideCollapsed = collapsed;
            sideColumn.Width = new GridLength(collapsed ? RailWidth : SideWidth);
            Visibility v = collapsed ? Visibility.Collapsed : Visibility.Visible;
            foreach (UIElement e in sideTexts) e.Visibility = v;
            if (quickSection != null) quickSection.Visibility = InCloud ? Visibility.Collapsed : v;
            LayOutSideSwitch();
            navScroll.VerticalScrollBarVisibility = collapsed ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;   // a scroll bar would cut into the icons; the wheel still scrolls
            if (cloudMenu != null) UpdateCloudMenu();
            if (collapseIcon != null) collapseIcon.Text = collapsed ? "" : "";
            if (collapseText != null) collapseText.Text = collapsed ? "Expand" : "Collapse sidebar";
            Settings.Set("sidebar", collapsed ? "rail" : "full");
        }

        Button MenuRow(string glyph, string text, Action click)
        {
            Button b = U.Btn(null, null, delegate { accountMenu.IsOpen = false; click(); }, "NavBtn");
            b.Content = U.Row(FixedIcon(glyph, 14, null), U.M(U.Text(text, 13, FontWeights.Normal, null), 12, 0, 0, 0));
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(10, 8, 10, 8);
            b.SetResourceReference(Control.ForegroundProperty, "Text");
            return b;
        }

        /// <summary>Account flyout: connection details, admin utilities and the theme switch.</summary>
        DateTime menuClosedAt = DateTime.MinValue;

        void OpenAccountMenu()
        {
            // StaysOpen=false closes the popup on mouse-down; don't reopen it on the same click
            if ((DateTime.Now - menuClosedAt).TotalMilliseconds < 300) return;
            StackPanel sp = new StackPanel();
            StackPanel head = new StackPanel();
            head.Margin = new Thickness(10, 6, 10, 10);
            bool inCloud = InCloud;
            head.Children.Add(U.Trim(U.Text(inCloud ? connName.Text : conn != null ? conn.DomainDns : "Not connected", 14, FontWeights.SemiBold, "Text")));
            if (inCloud) head.Children.Add(U.Trim(U.Dim(connDetail.Text, 12)));
            else if (conn != null)
            {
                head.Children.Add(U.Trim(U.Dim("DC  " + conn.ConnectedDc, 12)));
                head.Children.Add(U.Trim(U.Dim((string.IsNullOrEmpty(conn.User) ? Environment.UserDomainName + "\\" + Environment.UserName : conn.User) +
                    (readOnly ? "   ·   read-only" : ""), 12)));
            }
            sp.Children.Add(head);
            sp.Children.Add(HairLine());
            if (!inCloud)   // Microsoft 365 is only read, so there is no domain, change or log to manage
            {
                sp.Children.Add(MenuRow(Glyph.Globe, "Connect to another domain...", ShowConnect));
                sp.Children.Add(MenuRow(Glyph.Info, "Domain information", ShowDomainInfo));
                sp.Children.Add(MenuRow(Glyph.Refresh, "Refresh dashboard", delegate { navDashboard.IsChecked = true; ShowDashboard(true); }));
                sp.Children.Add(MenuRow(Glyph.History, "Open action log", OpenLog));
                sp.Children.Add(HairLine());
                FrameworkElement mode = ModeSwitch();
                mode.Margin = new Thickness(10, 0, 10, 2);
                sp.Children.Add(mode);
            }
            FrameworkElement models = ModelSwitch();
            models.Margin = new Thickness(10, inCloud ? 0 : 8, 10, 2);
            sp.Children.Add(models);
            FrameworkElement theme = ThemeSwitch();
            theme.Margin = new Thickness(10, 0, 10, 6);
            sp.Children.Add(theme);
            sp.Children.Add(HairLine());
            TextBlock about = U.Wrap(U.Dim(Brand.Credit + "\n" + Brand.Copyright, 11.5));
            about.Margin = new Thickness(10, 4, 10, 6);
            sp.Children.Add(about);

            Border card = new Border();
            card.Width = 272;
            card.Margin = new Thickness(14);
            card.Padding = new Thickness(6);
            card.CornerRadius = new CornerRadius(12);
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Border");
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.22, Color = Colors.Black };
            card.Child = sp;
            System.Windows.Documents.TextElement.SetFontFamily(card, FontFamily);
            System.Windows.Documents.TextElement.SetFontSize(card, 13.0);

            accountMenu.Child = card;
            accountMenu.IsOpen = true;
        }

        static Border HairLine()
        {
            Border s = new Border();
            s.Height = 1;
            s.Margin = new Thickness(6, 4, 6, 4);
            s.SetResourceReference(Border.BackgroundProperty, "Border");
            return s;
        }

        /// <summary>Segmented Full access / Read-only selector. Locked to read-only when started with /readonly.</summary>
        FrameworkElement ModeSwitch()
        {
            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(0, 10, 0, 0);
            TextBlock label = U.Dim("Mode", 11.5);
            label.Margin = new Thickness(2, 0, 0, 6);
            sp.Children.Add(label);
            System.Windows.Controls.Primitives.UniformGrid row = new System.Windows.Controls.Primitives.UniformGrid();
            row.Rows = 1;
            row.Columns = 2;
            Style seg = U.S("Seg");
            for (int i = 0; i < 2; i++)
            {
                bool ro = i == 1;
                RadioButton rb = new RadioButton();
                if (seg != null) rb.Style = seg;
                rb.GroupName = "mode";
                rb.Margin = new Thickness(0, 0, 3, 0);
                rb.Padding = new Thickness(4, 5, 4, 5);
                rb.ToolTip = ro ? "Hide every change action, DNS and DHCP included. Viewing and the health check still work."
                                : "Show the fix actions. Every change still asks first and is written to the action log.";
                TextBlock txt = U.Text(ro ? "Read-only" : "Full access", 12, FontWeights.Normal, null);
                txt.HorizontalAlignment = HorizontalAlignment.Center;
                rb.Content = txt;
                rb.IsChecked = readOnly == ro;
                rb.IsEnabled = !readOnlyLocked;
                ToolTipService.SetShowOnDisabled(rb, true);
                rb.Checked += delegate { SetReadOnly(ro); };
                row.Children.Add(rb);
            }
            sp.Children.Add(row);
            if (readOnlyLocked)
            {
                TextBlock note = U.Wrap(U.Dim("Started with /readonly, so changes stay off until AD Doctor is restarted without it.", 11.5));
                note.Margin = new Thickness(2, 6, 0, 0);
                sp.Children.Add(note);
            }
            return sp;
        }

        // ---- sidebar mode button: shows Read-only / Full access at all times and switches it in one click
        Border modeBox;
        TextBlock modeIcon, modeText, modeHint;

        FrameworkElement BuildModeButton()
        {
            modeIcon = U.Icon(Glyph.Lock, 14, null);
            modeIcon.Width = 20;
            modeIcon.TextAlignment = TextAlignment.Center;
            modeIcon.VerticalAlignment = VerticalAlignment.Center;
            modeText = U.Trim(U.Text("", 12.5, FontWeights.SemiBold, null));
            modeHint = U.Trim(U.Text("", 11, FontWeights.Normal, "SideDim"));
            StackPanel texts = new StackPanel();
            texts.Margin = new Thickness(12, 0, 0, 0);
            texts.VerticalAlignment = VerticalAlignment.Center;
            texts.Children.Add(modeText);
            texts.Children.Add(modeHint);
            sideTexts.Add(texts);
            Button b = U.Btn(null, null, delegate
            {
                if (readOnlyLocked) ModernDialog.Alert(this, "Read-only mode", ReadOnlyMessage, false);
                else SetReadOnly(!readOnly);
            }, "SideBtn");
            b.Content = U.Row(modeIcon, texts);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(10, 6, 10, 6);
            b.Margin = new Thickness(0);
            modeBox = new Border();
            modeBox.CornerRadius = new CornerRadius(8);
            modeBox.Margin = new Thickness(0, 2, 0, 4);
            modeBox.Child = b;
            UpdateModeButton();
            return modeBox;
        }

        void UpdateModeButton()
        {
            if (modeBox == null) return;
            string fg = readOnly ? "SideWarn" : "SideStrong";
            modeBox.SetResourceReference(Border.BackgroundProperty, readOnly ? "SideWarnBg" : "SideHover");
            modeIcon.Text = readOnly ? Glyph.Lock : Glyph.Unlock;
            modeIcon.SetResourceReference(TextBlock.ForegroundProperty, fg);
            modeText.SetResourceReference(TextBlock.ForegroundProperty, fg);
            modeText.Text = readOnly ? "Read-only" : "Full access";
            modeHint.Text = readOnlyLocked ? "Started with /readonly"
                          : readOnly ? "Changes off · click to allow" : "Changes on · click for read-only";
            modeBox.ToolTip = readOnlyLocked
                ? "AD Doctor was started with /readonly, so changes stay off until it is restarted without it."
                : readOnly ? "Read-only: every change action is hidden. Click to switch to Full access."
                           : "Full access: fix actions are shown, and every change still asks first. Click to switch to Read-only.";
        }

        /// <summary>Switches read-only mode, remembers it for the next start, and redraws the page so the fix actions appear or go.</summary>
        void SetReadOnly(bool on)
        {
            if (readOnlyLocked || readOnly == on) return;
            readOnly = on;
            Settings.Set("readonly", on ? "1" : "0");
            UpdateTitle();
            UpdateConnDetail();
            UpdateModeButton();
            Redraw();
            SetStatus(on ? "Read-only mode is on: change actions are hidden." : "Full access: change actions are shown. Every change still asks first.");
        }

        void UpdateTitle()
        {
            string t = "AD Doctor " + Brand.Version;
            if (update != null && update.Available) t += "   ·   Update available: v" + update.Latest;
            else if (update != null && update.Checked) t += "   ·   Up to date";
            else if (update == null && UpdateCheck.Enabled) t += "   ·   Checking for updates...";
            if (readOnly && !InCloud) t += "   ·   Read-only";
            Title = t;
        }

        UpdateInfo update;
        TextBlock updateLink;

        /// <summary>Asks GitHub for the latest release; the answer goes in the title bar, and a download link in the status bar.</summary>
        async void CheckForUpdate()
        {
            if (!UpdateCheck.Enabled) { UpdateTitle(); return; }
            UpdateInfo u;
            try { u = await UpdateCheck.RunAsync(); }
            catch (Exception ex) { u = new UpdateInfo(); u.Error = ex.Message; }
            update = u;
            UpdateTitle();
            if (u.Available)
            {
                string url = u.Url ?? UpdateCheck.ReleasesUrl;
                updateLink.Inlines.Clear();
                System.Windows.Documents.Hyperlink h = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("Download v" + u.Latest));
                h.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
                h.Click += delegate
                {
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                    catch (Exception ex) { SetStatus("Could not open " + url + ": " + ex.Message); }
                };
                updateLink.Inlines.Add(h);
                updateLink.ToolTip = "AD Doctor " + u.Latest + " is out (you have " + Brand.Version + "). Opens the release page.";
                updateLink.Visibility = Visibility.Visible;
            }
            else if (!u.Checked) updateLink.Visibility = Visibility.Collapsed;
        }

        void UpdateConnDetail()
        {
            AdConnection c = conn;
            if (c == null || InCloud) return;
            connDetail.Text = (c.ConnectedDc ?? "").Split('.')[0] + "  ·  " + c.Dcs.Count + (c.Dcs.Count == 1 ? " DC" : " DCs") + (readOnly ? "  ·  read-only" : "");
        }

        string ReadOnlyMessage
        {
            get
            {
                return readOnlyLocked
                    ? "AD Doctor was started with /readonly, so changes are turned off."
                    : "Read-only mode is on, so changes are turned off. Switch to Full access in the account menu to make changes.";
            }
        }

        /// <summary>Segmented Light / Dark / System theme selector.</summary>
        FrameworkElement ThemeSwitch()
        {
            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(0, 10, 0, 0);
            TextBlock label = U.Dim("Theme", 11.5);
            label.Margin = new Thickness(2, 0, 0, 6);
            sp.Children.Add(label);
            System.Windows.Controls.Primitives.UniformGrid row = new System.Windows.Controls.Primitives.UniformGrid();
            row.Rows = 1;
            row.Columns = 3;
            string[][] modes = {
                new string[] { "light", "Light" },
                new string[] { "dark", "Dark" },
                new string[] { "system", "System" } };
            Style seg = U.S("Seg");
            foreach (string[] m in modes)
            {
                string mode = m[0];
                RadioButton rb = new RadioButton();
                if (seg != null) rb.Style = seg;
                rb.GroupName = "theme";
                rb.Margin = new Thickness(0, 0, 3, 0);
                rb.Padding = new Thickness(4, 5, 4, 5);
                rb.ToolTip = mode == "system" ? "Follow the Windows light/dark setting" : m[1] + " theme";
                TextBlock txt = U.Text(m[1], 12, FontWeights.Normal, null);
                txt.HorizontalAlignment = HorizontalAlignment.Center;
                rb.Content = txt;
                rb.IsChecked = Theme.Mode == mode;
                rb.Checked += delegate { if (Theme.Mode != mode) Theme.SetMode(mode); };
                row.Children.Add(rb);
            }
            sp.Children.Add(row);
            return sp;
        }

        FrameworkElement BuildSidebar()
        {
            Border sb = new Border();
            sb.SetResourceReference(Border.BackgroundProperty, "Sidebar");
            DockPanel dp = new DockPanel();
            dp.Margin = new Thickness(10, 16, 10, 10);
            sb.Child = dp;

            // ---- brand
            FrameworkElement logo = U.AppLogo(34);
            StackPanel brandText = new StackPanel();
            brandText.Margin = new Thickness(11, 0, 0, 0);
            brandText.VerticalAlignment = VerticalAlignment.Center;
            brandText.Children.Add(U.Text("AD Doctor", 16, FontWeights.SemiBold, "SideStrong"));
            brandText.Children.Add(U.Text("Identity troubleshooting", 11, FontWeights.Normal, "SideDim"));
            sideTexts.Add(brandText);
            StackPanel brand = U.Row(logo, brandText);
            brand.Margin = new Thickness(5, 0, 0, 18);
            DockPanel.SetDock(brand, Dock.Top);
            dp.Children.Add(brand);
            BuildSideSwitch();
            DockPanel.SetDock(sideSwitch, Dock.Top);
            dp.Children.Add(sideSwitch);

            // ---- footer: collapse toggle + account button
            StackPanel footer = new StackPanel();
            DockPanel.SetDock(footer, Dock.Bottom);


            collapseIcon = (TextBlock)FixedIcon("", 12, null);
            collapseText = SideText("Collapse sidebar", 12.5, FontWeights.Normal, null);
            Button collapse = U.Btn(null, null, delegate { SetSidebarCollapsed(!sideCollapsed); }, "SideBtn");
            collapse.Content = U.Row(collapseIcon, U.M(collapseText, 12, 0, 0, 0));
            collapse.Padding = new Thickness(10, 7, 10, 7);
            collapse.ToolTip = "Collapse / expand the sidebar";
            footer.Children.Add(collapse);
            Border line = HairLine();
            line.SetResourceReference(Border.BackgroundProperty, "SideLine");
            footer.Children.Add(line);
            FrameworkElement modeButton = BuildModeButton();
            onPremItems.Add(modeButton);
            footer.Children.Add(modeButton);

            Grid acct = new Grid();
            acct.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            acct.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            acct.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid av = new Grid();
            av.Width = 32; av.Height = 32;
            Border avBg = new Border();
            avBg.CornerRadius = new CornerRadius(16);
            avBg.SetResourceReference(Border.BackgroundProperty, "SideSel");
            TextBlock avIcon = U.Icon(Glyph.Globe, 15, "SideStrong");
            avIcon.HorizontalAlignment = HorizontalAlignment.Center;
            avBg.Child = avIcon;
            connDot = new Border();
            connDot.Width = 10; connDot.Height = 10; connDot.CornerRadius = new CornerRadius(5);
            connDot.BorderThickness = new Thickness(2);
            connDot.SetResourceReference(Border.BorderBrushProperty, "SideEdge");
            connDot.Background = Theme.Solid(DashboardService.Gray);
            connDot.HorizontalAlignment = HorizontalAlignment.Right;
            connDot.VerticalAlignment = VerticalAlignment.Bottom;
            av.Children.Add(avBg);
            av.Children.Add(connDot);
            acct.Children.Add(av);
            StackPanel acctText = new StackPanel();
            acctText.Margin = new Thickness(10, 0, 4, 0);
            acctText.VerticalAlignment = VerticalAlignment.Center;
            connName = U.Trim(U.Text("Not connected", 13, FontWeights.SemiBold, "SideStrong"));
            connDetail = U.Trim(U.Text("", 11.5, FontWeights.Normal, "SideDim"));
            connDetail.MaxHeight = 18;
            acctText.Children.Add(connName);
            acctText.Children.Add(connDetail);
            sideTexts.Add(acctText);
            Grid.SetColumn(acctText, 1);
            acct.Children.Add(acctText);
            TextBlock more = U.Icon("", 13, "SideDim");
            sideTexts.Add(more);
            Grid.SetColumn(more, 2);
            acct.Children.Add(more);
            Button accountBtn = U.Btn(null, null, OpenAccountMenu, "SideBtn");
            accountBtn.Content = acct;
            accountBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            accountBtn.Padding = new Thickness(7, 6, 7, 6);
            accountBtn.ToolTip = "Connection, on-premises / cloud / hybrid menu and theme";
            footer.Children.Add(accountBtn);

            accountMenu = new System.Windows.Controls.Primitives.Popup();
            accountMenu.PlacementTarget = accountBtn;
            accountMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            accountMenu.StaysOpen = false;
            accountMenu.AllowsTransparency = true;
            accountMenu.PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade;
            accountMenu.HorizontalOffset = -14;
            accountMenu.Closed += delegate { menuClosedAt = DateTime.Now; };
            // Esc closes the menu also when a control inside it has the keyboard focus
            accountMenu.PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; accountMenu.IsOpen = false; }
            };
            dp.Children.Add(footer);

            // ---- main navigation
            StackPanel nav = new StackPanel();
            navDashboard = Nav("Dashboard", Glyph.Dashboard, delegate { ShowDashboard(false); });
            navAudit = Nav("Health", Glyph.Health, ShowAudit);
            navUsers = Nav("Users", Glyph.User, delegate { Browse("Users"); });
            navComputers = Nav("Computers", Glyph.Computer, delegate { Browse("Computers"); });
            navGroups = Nav("Groups", Glyph.Group, delegate { Browse("Groups"); });
            navGpos = Nav("Group Policy", Glyph.Gpo, delegate { Browse("GPOs"); });
            navDhcp = Nav("DHCP", Glyph.Dhcp, delegate { ShowNet("DHCP", false); });
            navDns = Nav("DNS", Glyph.Dns, delegate { ShowNet("DNS", false); });
            navDelegation = Nav("Delegation", Glyph.Shield, ShowDelegation);
            navReports = Nav("Reports", Glyph.Report, delegate { ShowNet("Reports", false); });
            navActivity = Nav("Activity", Glyph.History, delegate { ShowNet("Activity", false); });
            navInsights = Nav("Insights", Glyph.Insights, delegate { ShowNet("Insights", false); });
            foreach (RadioButton rb in new RadioButton[] { navDashboard, navAudit, navActivity, navInsights, navReports, navUsers, navComputers, navGroups, navGpos, navDhcp, navDns, navDelegation })
            {
                nav.Children.Add(rb);
                onPremItems.Add(rb);
            }
            cloudMenu = BuildCloudMenu();
            nav.Children.Add(cloudMenu);

            // ---- quick lists (collapsible, with live counts)
            StackPanel qs = new StackPanel();
            qs.Margin = new Thickness(0, 18, 0, 0);
            Grid qh = new Grid();
            qh.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            qh.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            qh.Children.Add(U.Text("Quick lists", 12, FontWeights.SemiBold, "SideDim"));
            quickChevron = U.Icon("", 10, "SideDim");
            Grid.SetColumn(quickChevron, 1);
            qh.Children.Add(quickChevron);
            Button qhb = U.Btn(null, null, delegate
            {
                bool show = quickPanel.Visibility != Visibility.Visible;
                quickPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                quickChevron.Text = show ? "" : "";
                Settings.Set("quicklists", show ? "open" : "closed");
            }, "SideBtn");
            qhb.Content = qh;
            qhb.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            qhb.Padding = new Thickness(10, 6, 10, 6);
            qs.Children.Add(qhb);
            quickPanel = new StackPanel();
            foreach (string[] q in QuickNav) quickPanel.Children.Add(QuickItem(q));
            qs.Children.Add(quickPanel);
            if (Settings.Get("quicklists", "open") == "closed")
            {
                quickPanel.Visibility = Visibility.Collapsed;
                quickChevron.Text = "";
            }
            quickSection = qs;
            onPremItems.Add(qs);
            nav.Children.Add(qs);

            ScrollViewer sv = navScroll = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.Content = nav;
            sv.Margin = new Thickness(0, 0, -6, 8);
            // a scroll bar that suits the dark sidebar
            sv.Resources["Scroll"] = Theme.Solid("#40FFFFFF");
            sv.Resources["ScrollHover"] = Theme.Solid("#73FFFFFF");
            dp.Children.Add(sv);
            navDashboard.IsChecked = true;
            if (Settings.Get("sidebar", "full") == "rail") SetSidebarCollapsed(true);
            return sb;
        }

        FrameworkElement BuildResults()
        {
            Border col = new Border();
            col.SetResourceReference(Border.BackgroundProperty, "Surface");
            col.SetResourceReference(Border.BorderBrushProperty, "Border");
            col.BorderThickness = new Thickness(0, 0, 1, 0);
            DockPanel dp = new DockPanel();
            col.Child = dp;

            StackPanel top = new StackPanel();
            top.Margin = new Thickness(16, 16, 16, 6);
            search = U.Input("Search people, computers, groups, GPOs   (Ctrl+K)", "Search");
            search.PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; DoSearch(); }
                if (e.Key == Key.Down && results.Items.Count > 0) { e.Handled = true; results.Focus(); results.SelectedIndex = 0; }
            };
            // search box with a clear (x) button that appears once something is typed
            Grid sg = new Grid();
            sg.Children.Add(search);
            Button clear = U.IconBtn("", "Clear search (Esc)", delegate { ClearSearch(); search.Focus(); });
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            clear.VerticalAlignment = VerticalAlignment.Center;
            clear.Margin = new Thickness(0, 0, 4, 0);
            clear.Padding = new Thickness(7);
            clear.Visibility = Visibility.Collapsed;
            search.TextChanged += delegate { clear.Visibility = search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; };
            sg.Children.Add(clear);
            top.Children.Add(sg);
            resultTitle = U.Text("", 16, FontWeights.SemiBold, "Text");
            resultTitle.Margin = new Thickness(4, 14, 0, 0);
            resultTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            resultExport = ExportFile.IconButton(ResultsTable);
            resultExport.Margin = new Thickness(6, 8, 0, -6);
            resultExport.Visibility = Visibility.Collapsed;
            DockPanel titleRow = new DockPanel();
            DockPanel.SetDock(resultExport, Dock.Right);
            titleRow.Children.Add(resultExport);
            titleRow.Children.Add(resultTitle);
            top.Children.Add(titleRow);
            resultInfo = U.Dim("", 12);
            resultInfo.Margin = new Thickness(4, 2, 0, 0);
            top.Children.Add(resultInfo);
            DockPanel.SetDock(top, Dock.Top);
            dp.Children.Add(top);

            results = new ListBox();
            results.Background = Brushes.Transparent;
            results.BorderThickness = new Thickness(0);
            results.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(results, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetIsVirtualizing(results, true);
            // picking from the list is not a drill-down, so it doesn't add Back history
            results.SelectionChanged += delegate
            {
                ListBoxItem it = results.SelectedItem as ListBoxItem;
                if (it != null && it.Tag is SearchHit) Forget(LoadObject((SearchHit)it.Tag, false));
            };
            // clicking the already-selected row re-opens it (e.g. after Back, the dashboard or a failed load)
            results.PreviewMouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                ListBoxItem it = FindParent<ListBoxItem>(e.OriginalSource as DependencyObject);
                if (it == null || it != results.SelectedItem) return;
                SearchHit h = it.Tag as SearchHit;
                if (h == null) return;
                bool showing = !onDashboard && current != null && currentHit != null &&
                               string.Equals(currentHit.DistinguishedName, h.DistinguishedName, StringComparison.OrdinalIgnoreCase);
                bool inFlight = string.Equals(loadingDn, h.DistinguishedName, StringComparison.OrdinalIgnoreCase);
                if (!showing && !inFlight) Forget(LoadObject(h, false));
            };
            dp.Children.Add(results);
            return col;
        }

        FrameworkElement BuildMainArea()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            progress = new ProgressBar();
            progress.Height = 3;
            progress.IsIndeterminate = true;
            progress.BorderThickness = new Thickness(0);
            progress.Background = Brushes.Transparent;
            progress.SetResourceReference(Control.ForegroundProperty, "Accent");
            progress.Visibility = Visibility.Hidden;
            progress.VerticalAlignment = VerticalAlignment.Top;   // over the page header, so nothing moves when it shows
            Grid.SetRow(progress, 1);
            Panel.SetZIndex(progress, 5);
            g.Children.Add(progress);

            main = new ContentControl();
            main.Focusable = false;
            Grid.SetRow(main, 1);
            g.Children.Add(main);

            // ---- status bar: status text on the left, company credit on the right
            DockPanel statusBar = new DockPanel();
            statusBar.Margin = new Thickness(28, 6, 24, 7);
            TextBlock credit = U.Dim("Built by ", 11.5);
            credit.Inlines.Add(new System.Windows.Documents.Run(Brand.Company) { FontWeight = FontWeights.SemiBold });
            credit.Margin = new Thickness(16, 0, 0, 0);
            credit.ToolTip = Brand.Copyright;
            DockPanel.SetDock(credit, Dock.Right);
            statusBar.Children.Add(credit);
            updateLink = U.Text("", 11.5, FontWeights.SemiBold, "Accent");
            updateLink.Margin = new Thickness(16, 0, 0, 0);
            updateLink.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(updateLink, Dock.Right);
            statusBar.Children.Add(updateLink);
            status = U.Trim(U.Dim("Starting...", 11.5));
            statusBar.Children.Add(status);
            Border statusEdge = new Border();
            statusEdge.BorderThickness = new Thickness(0, 1, 0, 0);
            statusEdge.SetResourceReference(Border.BackgroundProperty, "Surface");
            statusEdge.SetResourceReference(Border.BorderBrushProperty, "Border");
            statusEdge.Child = statusBar;
            Grid.SetRow(statusEdge, 2);
            g.Children.Add(statusEdge);

            main.Content = EmptyState("Connecting...", "Looking for your domain.");
            return g;
        }

        FrameworkElement EmptyState(string title, string text)
        {
            StackPanel sp = new StackPanel();
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;
            sp.MaxWidth = 520;
            TextBlock ic = U.Icon(Glyph.Search, 44, "TextDim");
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(ic);
            TextBlock t = U.Text(title, 20, FontWeights.SemiBold, "Text");
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 14, 0, 6);
            sp.Children.Add(t);
            TextBlock s = U.Wrap(U.Dim(text, 13));
            s.TextAlignment = TextAlignment.Center;
            sp.Children.Add(s);
            if (Theme.StyleError != null)
                sp.Children.Add(U.M(U.Banner("Styles failed to load, using defaults: " + Theme.StyleError, Glyph.Warning, "WarnBg", "WarnFg"), 0, 16, 0, 0));
            return sp;
        }

        void ShowResultsColumn(bool show) { SetResultsWidth(show ? ResultsWidth : 0); }

        void SetResultsWidth(double width)
        {
            double was = resultsColumn.Width.Value;
            resultsColumn.Width = new GridLength(width);
            // the panel remembers its widest row, which would push the status chips out of a list that got slimmer
            if (width > 0 && width < was) results.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        }

        /// <summary>The result list is slimmer on a small window, so the object view keeps enough room.</summary>
        double ResultsWidth { get { return ActualWidth > 0 && ActualWidth < 1200 ? 290 : 350; } }

        // ============================================================ results row (also used by dialogs)

        static string KindGlyph(AdObjectKind k)
        {
            switch (k)
            {
                case AdObjectKind.User: return Glyph.User;
                case AdObjectKind.Computer: return Glyph.Computer;
                case AdObjectKind.Group: return Glyph.Group;
                case AdObjectKind.Gpo: return Glyph.Gpo;
                default: return Glyph.Folder;
            }
        }

        public static FrameworkElement ResultRow(SearchHit h)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(45) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border av = U.Avatar(h.Kind, h.Name, KindGlyph(h.Kind), 34, false, h.Disabled);
            av.HorizontalAlignment = HorizontalAlignment.Left;

            StackPanel txt = new StackPanel();
            txt.VerticalAlignment = VerticalAlignment.Center;
            txt.Children.Add(U.Trim(U.Text(h.Name, 13, FontWeights.SemiBold, h.Disabled ? "TextDim" : "Text")));
            string sec = h.Kind == AdObjectKind.Gpo ? h.SamAccountName :
                (string.IsNullOrEmpty(h.SamAccountName) ? "" : h.SamAccountName + "   ") + AdDecode.ContainerPath(AdDecode.ParentDn(h.DistinguishedName ?? ""));
            if (h.Kind == AdObjectKind.Group && !string.IsNullOrEmpty(h.Extra)) sec = h.Extra + "   " + sec;
            txt.Children.Add(U.Trim(U.Dim(sec, 11.5)));
            Grid.SetColumn(txt, 1);
            g.Children.Add(av);
            g.Children.Add(txt);

            Border chip = null;
            if (h.Extra == "LOCKED") chip = U.Chip("Locked", Glyph.Lock, "CritBg", "CritFg");
            else if (h.Disabled && h.Kind != AdObjectKind.Gpo) chip = U.Chip("Disabled", null, "Surface2", "TextDim");
            else if (h.Kind == AdObjectKind.Gpo && !string.IsNullOrEmpty(h.Extra)) chip = U.Chip(h.Extra, null, "WarnBg", "WarnFg");
            if (chip != null)
            {
                chip.Margin = new Thickness(6, 0, 0, 0);
                chip.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(chip, 2);
                g.Children.Add(chip);
            }
            g.ToolTip = h.DistinguishedName;
            return g;
        }

        void ShowResults(List<SearchHit> hits, string title)
        {
            ShowResultsColumn(true);
            results.Items.Clear();
            Style st = U.S("ResultItem");
            const int maxShown = 1000;   // rows are built eagerly; more than this makes the list sluggish
            int shown = 0;
            foreach (SearchHit h in hits)
            {
                if (++shown > maxShown) break;
                ListBoxItem it = new ListBoxItem();
                if (st != null) it.Style = st;
                it.Content = ResultRow(h);
                it.Tag = h;
                results.Items.Add(it);
            }
            shownHits = hits;
            resultExport.Visibility = hits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            resultTitle.Text = title;
            resultInfo.Text = hits.Count.ToString("N0") + " result(s)" +
                (hits.Count > maxShown ? "  -  showing the first " + maxShown.ToString("N0") + "; search to narrow down"
                 : hits.Count >= AdSearch.MaxResults ? "  -  limit reached; refine the search, or use Reports for the full list" : "");
            SetStatus(title + ": " + hits.Count + " result(s).");
        }

        ExportTable ResultsTable()
        {
            ExportTable t = new ExportTable { Title = resultTitle.Text, DocColumns = new[] { 0, 1, 2, 3, 4 },
                Headers = new string[] { "Name", "Logon name or GPO ID", "Type", "Details", "Location", "Distinguished name" } };
            foreach (SearchHit h in shownHits)
                t.Add(new string[] { h.Name, h.SamAccountName, h.Kind == AdObjectKind.Gpo ? "GPO" : h.Kind.ToString(), h.Extra,
                    AdDecode.ContainerPath(AdDecode.ParentDn(h.DistinguishedName ?? "")), h.DistinguishedName }, null);
            return t;
        }

        // ============================================================ connection

        void ShowConnect()
        {
            ConnectDialog dlg = new ConnectDialog(this, conn != null ? conn.Server : Settings.Get("server", ""), conn != null ? conn.User : "");
            if (dlg.ShowDialog() != true) return;
            Forget(ConnectFlow(dlg.Server, dlg.User, dlg.Password, false));
        }

        int connectToken;   // bumped by every attempt and by a change to cloud only; an outdated attempt is dropped
        bool connecting;

        async Task ConnectFlow(string server, string user, string pass, bool startup)
        {
            AdConnection c = new AdConnection();
            c.Server = string.IsNullOrEmpty(server) ? null : server;
            c.User = string.IsNullOrEmpty(user) ? null : user;
            c.Password = pass;
            SetBusy(true, "Connecting to " + (c.Server ?? "the current domain") + "...");
            string previousName = connName.Text;
            int token = ++connectToken;
            connecting = true;
            connName.Text = "Connecting...";
            try
            {
                await Task.Run(() => c.Connect());
                if (token != connectToken) return;
                conn = c;
                // new domain: drop everything that belonged to the previous one (objects, history, results, pending loads)
                current = null; currentHit = null; tabs = null; history.Clear();
                ++loadToken; ++searchToken; loadingDn = null;
                results.Items.Clear(); resultTitle.Text = ""; resultInfo.Text = "";
                shownHits = new List<SearchHit>(); resultExport.Visibility = Visibility.Collapsed;
                reports = new ReportsState(); reportsView = null;
                activity = new ActivityState(); activityView = null;
                insights = new InsightsState(); insightsView = null;
                GpoAnalyzer.Invalidate();
                DelegationAnalyzer.Invalidate();
                audit = null; auditRun = null; auditError = null; backToAudit = false; onAudit = false;
                dnsData = null; dhcpData = null; dnsView = null; dhcpView = null; netPage = null; backToNet = null;
                dnsSection = null; dhcpSection = null;
                if (navAudit != null) navAudit.IsChecked = false;
                if (navDns != null) { navDns.IsChecked = false; navDhcp.IsChecked = false; navReports.IsChecked = false; navActivity.IsChecked = false; navInsights.IsChecked = false; }
                Settings.Set("server", c.Server ?? "");
                connName.Text = c.DomainDns;
                UpdateConnDetail();
                connDetail.ToolTip = c.ConnectedDc;
                connDot.Background = Theme.Solid(DashboardService.Green);
                SetStatus("Connected to " + c.DomainDns + ".");
                dash = null;
                UpdateQuickBadges();   // clear the previous domain's counts
                navDashboard.IsChecked = true;
                ShowDashboard(true);
            }
            catch (Exception ex)
            {
                if (token != connectToken) return;
                connecting = false;   // the dialogs below may start another attempt
                if (conn != null && !startup)
                {
                    // keep working with the domain we were already connected to
                    connName.Text = previousName;
                    SetStatus("Connection failed - still connected to " + conn.DomainDns + ".");
                    ModernDialog.Alert(this, "Connection failed", AdActions.Friendly(ex) + "\n\nYou are still connected to " + conn.DomainDns + ".", true);
                    return;
                }
                conn = null;
                SetStatus("Not connected.");
                connName.Text = "Not connected";
                connDot.Background = Theme.Solid(DashboardService.Red);
                main.Content = EmptyState("Not connected", AdActions.Friendly(ex));
                if (ModernDialog.Confirm(this, startup ? "Could not connect automatically" : "Connection failed",
                    AdActions.Friendly(ex) + "\n\nConnect to a specific domain or DC, or with other credentials?", "Connect..."))
                    ShowConnect();
            }
            finally
            {
                if (token == connectToken) connecting = false;
                SetBusy(false, null);
            }
        }

        bool EnsureConnected()
        {
            if (conn != null) return true;
            ModernDialog.Alert(this, "Not connected", "Connect to a domain first.", false);
            return false;
        }

        void ShowDomainInfo()
        {
            if (!EnsureConnected()) return;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Domain           " + conn.DomainDns + "  (" + conn.NetbiosName + ")");
            sb.AppendLine("Domain DN        " + conn.DomainDn);
            sb.AppendLine("Domain SID       " + (conn.DomainSid != null ? conn.DomainSid.Value : ""));
            sb.AppendLine("Connected DC     " + conn.ConnectedDc);
            sb.AppendLine("PDC emulator     " + conn.PdcName);
            sb.AppendLine();
            sb.AppendLine("Domain controllers (" + conn.Dcs.Count + ")");
            foreach (DcInfo d in conn.Dcs) sb.AppendLine("  " + d);
            sb.AppendLine();
            sb.AppendLine("Action log       " + AdActions.LogFile);
            ModernDialog.ShowText(this, "Domain information", sb.ToString());
        }

        void OpenLog()
        {
            try { Process.Start("explorer.exe", "\"" + AdActions.LogDirectory + "\""); }
            catch (Exception ex) { ModernDialog.Alert(this, "Action log", ex.Message, true); }
        }

        // ============================================================ dashboard

        async void ShowDashboard(bool forceRefresh)
        {
            onDashboard = true;
            onDelegation = false;
            onAudit = false;
            netPage = null;
            backToAudit = false; backToNet = null;
            ++loadToken; ++searchToken;   // a late object load or search must not cover the dashboard
            loadingDn = null;
            ShowResultsColumn(false);
            if (conn == null) return;
            if (dash != null && !forceRefresh) { RenderDashboard(); return; }
            main.Content = DashboardView.Loading(conn.DomainDns);
            AdConnection c = conn;
            SetBusy(true, "Collecting domain statistics...");
            try
            {
                DashboardData d = await Task.Run(() => DashboardService.Collect(c));
                if (c != conn) return;
                dash = d;
                UpdateQuickBadges();
                if (onDashboard) RenderDashboard();
                SetStatus("Dashboard updated " + d.Generated.ToString("HH:mm:ss") + ".");
            }
            catch (Exception ex)
            {
                if (onDashboard) main.Content = EmptyState("Dashboard failed", AdActions.Friendly(ex));
            }
            finally { SetBusy(false, null); }
        }

        void RenderDashboard()
        {
            if (dash == null) return;
            try { main.Content = DashboardView.Build(dash, conn, LastHealthRun(), ShowAudit, ShowList, OpenSam, OpenDn, delegate { ShowDashboard(true); }); }
            catch (Exception ex) { main.Content = EmptyState("Dashboard failed to render", ex.Message); }
        }

        /// <summary>The newest health run of the connected domain on this PC, null when it never ran.</summary>
        RunStat LastHealthRun()
        {
            if (audit != null && audit.History.Count > 0) return audit.History[audit.History.Count - 1];
            string[] runs = Settings.Get(AuditService.HistoryKey(conn.DomainDns), "").Split('|');
            return RunStat.Parse(runs[runs.Length - 1]);
        }

        void ShowList(string key)
        {
            if (dash == null) return;
            List<SearchHit> l;
            if (!dash.Lists.TryGetValue(key, out l)) return;
            string title;
            if (!dash.ListTitles.TryGetValue(key, out title)) title = key;
            ShowResults(l, title);
            if (l.Count == 0) SetStatus(title + ": nothing to show.");
        }

        async void OpenSam(string sam)
        {
            if (string.IsNullOrEmpty(sam) || conn == null) return;
            AdConnection c = conn;
            try
            {
                List<AdRow> r = await Task.Run(() => c.Search(c.DomainDn,"(sAMAccountName=" + AdDecode.LdapEscape(sam) + ")",
                    new string[] { "distinguishedName" }, System.DirectoryServices.SearchScope.Subtree, 1));
                if (r.Count > 0) OpenDn(r[0].Str("distinguishedName"));
                else SetStatus("Account " + sam + " not found.");
            }
            catch (Exception ex) { SetStatus(AdActions.Friendly(ex)); }
        }

        // ============================================================ delegation (domain-wide)

        void ShowDelegation()
        {
            if (!EnsureConnected()) { navDelegation.IsChecked = false; return; }
            onDashboard = false;
            onDelegation = true;
            onAudit = false;
            netPage = null;
            backToAudit = false; backToNet = null;
            ++loadToken; ++searchToken;   // a late object load or search must not cover this page
            loadingDn = null;
            ShowResultsColumn(false);
            main.Content = BuildDelegationPage();
        }

        FrameworkElement BuildDelegationPage()
        {
            DockPanel dp = new DockPanel();
            Border head = U.PageHeader("Delegated permissions", conn.DomainDns + ", who can do what, and where", Glyph.Shield, null, null);
            DockPanel.SetDock(head, Dock.Top);
            dp.Children.Add(head);
            dp.Children.Add(U.M(new DelegationView(this, null, DelegationView.All).Root, 28, 20, 24, 16));
            return dp;
        }

        // ============================================================ audit (domain-wide)

        void ShowAudit()
        {
            if (!EnsureConnected()) { navAudit.IsChecked = false; return; }
            onDashboard = false;
            onDelegation = false;
            onAudit = true;
            netPage = null;
            backToAudit = false; backToNet = null;
            ++loadToken; ++searchToken;   // a late object load or search must not cover this page
            loadingDn = null;
            ShowResultsColumn(false);
            navAudit.IsChecked = true;
            RenderAudit();
        }

        void RenderAudit()
        {
            if (conn == null) return;
            if (auditRun != null) { main.Content = auditRun.Root; return; }
            if (audit != null)
            {
                try { main.Content = new AuditView(audit, OpenAuditItem, RunAudit).Root; }
                catch (Exception ex) { main.Content = EmptyState("Health failed to render", ex.Message); }
                return;
            }
            main.Content = AuditView.Intro(conn.DomainDns, RunAudit, auditError, NeedsElevationTip());
        }

        /// <summary>Running on a DC without elevation hides the local WMI/registry checks.</summary>
        bool NeedsElevationTip()
        {
            if (DomainAudit.Collector.IsElevated() || conn == null) return false;
            foreach (DcInfo d in conn.Dcs)
                if ((d.Name ?? "").Split('.')[0].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        async void RunAudit()
        {
            if (auditRun != null || !EnsureConnected()) return;
            AdConnection c = conn;
            AuditProgressView pv = new AuditProgressView(c.DomainDns);
            auditRun = pv;
            auditError = null;
            if (onAudit) main.Content = pv.Root;
            Action<string, int> progress = delegate (string m, int p)
            {
                Dispatcher.BeginInvoke(new Action(delegate { pv.Update(m, p); }));
            };
            SetBusy(true, "Running the health check of " + c.DomainDns + "...");
            try
            {
                AuditResult r = await Task.Run(() => AuditService.Run(c, progress));
                if (c != conn) return;
                audit = r;
                if (r.Dns != null) { dnsData = r.Dns; dnsView = null; }
                if (r.Dhcp != null) { dhcpData = r.Dhcp; dhcpView = null; }
                SetStatus("Health check finished: " + r.Findings.Count + " finding(s)" +
                    (r.Data.Errors.Count > 0 ? ", " + r.Data.Errors.Count + " check(s) not collected." : "."));
            }
            catch (Exception ex)
            {
                if (c != conn) return;
                auditError = AdActions.Friendly(ex);
                SetStatus("Health check failed.");
            }
            finally
            {
                if (auditRun == pv) auditRun = null;
                SetBusy(false, null);
                if (c == conn && onAudit) RenderAudit();
            }
        }

        /// <summary>Opens an object listed under a finding; Back returns to the audit.</summary>
        void OpenAuditItem(string kind, string value)
        {
            if (string.IsNullOrEmpty(value) || !EnsureConnected()) return;
            if (kind == "page") { ShowNet(value, false); return; }
            if (kind == "gpoguid") OpenGpo(value);
            else if (kind == "gponame") OpenGpoByName(value);
            else OpenSam(value);
            backToAudit = true;
        }

        async void OpenGpoByName(string name)
        {
            AdConnection c = conn;
            try
            {
                List<AdRow> r = await Task.Run(() => c.Search("CN=Policies,CN=System," + c.DomainDn,
                    "(&(objectClass=groupPolicyContainer)(displayName=" + AdDecode.LdapEscape(name) + "))",
                    new string[] { "distinguishedName" }, System.DirectoryServices.SearchScope.OneLevel, 1));
                if (r.Count > 0) OpenDn(r[0].Str("distinguishedName"));
                else SetStatus("GPO " + name + " not found.");
            }
            catch (Exception ex) { SetStatus(AdActions.Friendly(ex)); }
        }

        // ============================================================ DNS and DHCP (domain-wide)

        public bool ReadOnly { get { return readOnly; } }

        /// <summary>Opens the DNS or DHCP page; the servers are read the first time, or again when refresh is set.</summary>
        async void ShowNet(string which, bool refresh)
        {
            bool rep = which == "Reports";
            bool m365 = which == "M365";
            bool act = which == "Activity", ins = which == "Insights";
            RadioButton nb = m365 ? null : ins ? navInsights : act ? navActivity : rep ? navReports : which == "DNS" ? navDns : navDhcp;
            if (!m365 && !EnsureConnected()) { nb.IsChecked = false; return; }
            onDashboard = false;
            onDelegation = false;
            onAudit = false;
            netPage = which;
            backToAudit = false; backToNet = null;
            ++loadToken; ++searchToken;   // a late object load or search must not cover this page
            loadingDn = null;
            ShowResultsColumn(false);
            if (!m365) nb.IsChecked = true;   // Microsoft 365 marks its open section instead
            if (rep)
            {
                if (refresh && reportsView != null) reportsView.Reload(); else RenderNet();
                return;
            }
            if (ins)
            {
                if (refresh && insightsView != null) insightsView.Reload(); else RenderNet();
                return;
            }
            if (act)
            {
                if (refresh && activityView != null) activityView.Reload(); else RenderNet();
                return;
            }
            if (m365)
            {
                RenderNet();
                if (refresh) cloud.Refresh();
                return;
            }
            bool dns = which == "DNS";
            if (!refresh && (dns ? dnsData != null : dhcpData != null)) { RenderNet(); return; }
            if (dns ? dnsLoading : dhcpLoading) { RenderNet(); return; }

            AdConnection c = conn;
            if (dns) dnsLoading = true; else dhcpLoading = true;
            RenderNet();
            SetBusy(true, "Reading the " + which + " servers of " + c.DomainDns + "...");
            try
            {
                if (dns)
                {
                    DnsData d = await Task.Run(() => DnsService.Collect(c, null, 0, 100));
                    if (c != conn) return;
                    dnsData = d; dnsView = null;
                }
                else
                {
                    DhcpData d = await Task.Run(() => DhcpService.Collect(c, null, 0, 100));
                    if (c != conn) return;
                    dhcpData = d; dhcpView = null;
                }
                SetStatus(which + " read: " + (dns ? dnsData.Findings.Count : dhcpData.Findings.Count) + " finding(s).");
            }
            catch (Exception ex)
            {
                if (c != conn) return;
                SetStatus(which + " could not be read: " + AdActions.Friendly(ex));
                if (netPage == which) main.Content = EmptyState(which + " could not be read", AdActions.Friendly(ex));
                return;
            }
            finally
            {
                if (dns) dnsLoading = false; else dhcpLoading = false;
                SetBusy(false, null);
            }
            if (c == conn && netPage == which) RenderNet();
        }

        void RenderNet()
        {
            if (netPage == "M365")
            {
                if (cloud == null)
                {
                    cloud = new CloudPage(this, SetStatus);
                    cloud.Changed += UpdateCloudMenu;
                    UpdateCloudMenu();
                }
                else cloud.Render();   // colours follow the theme
                main.Content = cloud.Root;
                return;
            }
            if (conn == null || netPage == null) return;
            if (netPage == "Reports")
            {
                try { reportsView = new ReportsView(this, reports, delegate (string dn) { OpenItem("dn", dn); }); main.Content = reportsView.Root; }
                catch (Exception ex) { main.Content = EmptyState("Reports failed to render", ex.Message); }
                return;
            }
            if (netPage == "Insights")
            {
                try { insightsView = new InsightsView(this, insights, OpenList); main.Content = insightsView.Root; }
                catch (Exception ex) { main.Content = EmptyState("Insights failed to render", ex.Message); }
                return;
            }
            if (netPage == "Activity")
            {
                try { activityView = new ActivityView(this, activity); main.Content = activityView.Root; }
                catch (Exception ex) { main.Content = EmptyState("Activity failed to render", ex.Message); }
                return;
            }
            bool dns = netPage == "DNS";
            if (dns ? dnsData == null : dhcpData == null)
            {
                main.Content = dns
                    ? DashboardView.Loading(Glyph.Dns, "Reading the DNS servers of " + conn.DomainDns + "...", "Servers, zones, forwarders, scavenging and the domain controllers' DNS records. This usually takes under a minute.")
                    : DashboardView.Loading(Glyph.Dhcp, "Reading the DHCP servers of " + conn.DomainDns + "...", "Authorized servers, scopes and usage, options and failover. This usually takes under a minute.");
                return;
            }
            try
            {
                if (dns)
                {
                    if (dnsView != null) dnsSection = dnsView.Current;
                    dnsView = new DnsView(dnsData, this, delegate { ShowNet("DNS", true); }, dnsSection);
                    main.Content = dnsView.Root;
                }
                else
                {
                    if (dhcpView != null) dhcpSection = dhcpView.Current;
                    dhcpView = new DhcpView(dhcpData, this, delegate { ShowNet("DHCP", true); }, dhcpSection);
                    main.Content = dhcpView.Root;
                }
            }
            catch (Exception ex) { main.Content = EmptyState(netPage + " failed to render", ex.Message); }
        }

        /// <summary>Opens a report or a section of Activity from the Insights page.</summary>
        void OpenList(string kind, string name)
        {
            if (kind == "report") { reports.Section = ReportsView.AllReports; reports.OpenId = name; reports.Filter = ""; }
            else activity.Section = name;
            ShowNet(kind == "report" ? "Reports" : "Activity", false);
        }

        /// <summary>Opens an object or page named on the DNS, DHCP, Reports, Insights or Activity page; Back returns to that page.</summary>
        public void OpenItem(string kind, string value)
        {
            if (string.IsNullOrEmpty(value) || !EnsureConnected()) return;
            if (kind == "page") { ShowNet(value, false); return; }
            string from = netPage;
            if (from == "DNS" && dnsView != null) dnsSection = dnsView.Current;
            if (from == "DHCP" && dhcpView != null) dhcpSection = dhcpView.Current;
            if (kind == "dn") OpenDn(value);
            else if (kind == "gpoguid") OpenGpo(value);
            else if (kind == "gponame") OpenGpoByName(value);
            else OpenSam(value);
            backToNet = from;
        }

        /// <summary>Runs one DNS or DHCP change: confirm, apply off the UI thread, report. Every change is written to the action log.</summary>
        public async Task<bool> RunNetChange(string confirm, string done, Action<AdConnection> work)
        {
            if (readOnly) { ModernDialog.Alert(this, "Read-only mode", ReadOnlyMessage, false); return false; }
            AdConnection c = conn;
            if (c == null) return false;
            if (confirm != null && !ModernDialog.Confirm(this, "Confirm change", confirm, "Yes, do it")) return false;
            if (c != conn) { ModernDialog.Alert(this, "Change cancelled", "The domain changed while the dialog was open, so nothing was modified.", false); return false; }
            SetBusy(true, "Applying change...");
            bool ok = false;
            try { await Task.Run(() => work(c)); ok = true; }
            catch (Exception ex) { ModernDialog.Alert(this, "Change failed", ex is ArgumentException || ex is InvalidOperationException ? ex.Message : AdActions.Friendly(ex), true); }
            finally { SetBusy(false, null); }
            if (ok) SetStatus(done + "  (logged to " + Path.GetFileName(AdActions.LogFile) + ")");
            return ok;
        }

        // ============================================================ search & browse

        /// <summary>Leaving the dashboard: show the open object again (or an empty state) instead of the dashboard.</summary>
        void LeaveDashboard()
        {
            if (!onDashboard && !onDelegation && !onAudit && netPage == null) return;
            onDashboard = false;
            onDelegation = false;
            onAudit = false;
            netPage = null;
            if (current != null) ShowDetails(current);
            else main.Content = EmptyState("Pick something to inspect", "Search above or select an item from the list. Double-click items in any table to jump to them.");
        }

        void Browse(string k)
        {
            kind = k;
            backToAudit = false; backToNet = null;
            if (navAudit.IsChecked == true) navAudit.IsChecked = false;
            LeaveDashboard();
            ShowResultsColumn(true);
            DoSearch();
        }

        /// <summary>Empties the search box and, if a search had narrowed the list, shows the page's full list again.</summary>
        void ClearSearch()
        {
            bool had = search.Text.Length > 0;
            search.Clear();
            if (had && conn != null && !(onDashboard || onDelegation || onAudit || netPage != null)) DoSearch();
        }

        async void DoSearch()
        {
            if (!EnsureConnected()) return;
            string text = search.Text;
            backToAudit = false; backToNet = null;
            if (onDashboard || onDelegation || onAudit || netPage != null)
            {
                kind = "All";                      // the search box covers every object type
                navDashboard.IsChecked = false;
                navDelegation.IsChecked = false;
                navAudit.IsChecked = false;
                navDhcp.IsChecked = false;
                navDns.IsChecked = false;
                navReports.IsChecked = false;
                navActivity.IsChecked = false;
                navInsights.IsChecked = false;
                LeaveDashboard();
            }
            ShowResultsColumn(true);
            string k = kind;
            AdConnection c = conn;
            int t = ++searchToken;
            SetBusy(true, "Searching...");
            try
            {
                List<SearchHit> hits = await Task.Run(() => AdSearch.Find(c, text, k));
                if (t != searchToken) return;      // a newer search or navigation happened meanwhile
                string label = k == "All" ? "objects" : k == "GPOs" ? "GPOs" : k.ToLowerInvariant();
                ShowResults(hits, text.Trim().Length > 0 ? "“" + text.Trim() + "” in " + label : "All " + label);
            }
            catch (Exception ex) { if (t == searchToken) ModernDialog.Alert(this, "Search failed", AdActions.Friendly(ex), true); }
            finally { SetBusy(false, null); }
        }

        async void DoQuick(string name)
        {
            if (!EnsureConnected()) return;
            AdConnection c = conn;
            int t = ++searchToken;
            SetBusy(true, "Running “" + name + "”...");
            try
            {
                List<SearchHit> hits = await Task.Run(() => AdSearch.Quick(c, name));
                if (t != searchToken) return;
                ShowResults(hits, name);
            }
            catch (Exception ex) { if (t == searchToken) ModernDialog.Alert(this, "Query failed", AdActions.Friendly(ex), true); }
            finally { SetBusy(false, null); }
        }

        // ============================================================ object loading

        static ObjectDetails LoadDetails(AdConnection c, SearchHit hit)
        {
            switch (hit.Kind)
            {
                case AdObjectKind.User:
                case AdObjectKind.Computer: return UserAnalyzer.Load(c, hit.DistinguishedName, hit.Kind);
                case AdObjectKind.Group: return GroupAnalyzer.Load(c, hit.DistinguishedName);
                case AdObjectKind.Gpo: return GpoAnalyzer.Load(c, hit.DistinguishedName);
                default: return LoadGeneric(c, hit);
            }
        }

        static ObjectDetails LoadGeneric(AdConnection conn, SearchHit hit)
        {
            if (string.IsNullOrEmpty(hit.DistinguishedName)) throw new InvalidOperationException(hit.Name + ": " + (hit.Extra ?? "no directory object to show"));
            ObjectDetails d = new ObjectDetails();
            d.Kind = hit.Kind;
            d.Dn = hit.DistinguishedName;
            d.Row = conn.FindBase(d.Dn, new string[] { "*", "msDS-ReplAttributeMetaData", "canonicalName" });
            if (d.Row == null) throw new InvalidOperationException("Object not found: " + d.Dn);
            d.Name = d.Row.Str("name");
            d.FillAttributes("msDS-ReplAttributeMetaData");
            d.FillReplication();
            if (d.Row.Int("gPOptions") == 1)
                d.Add(Severity.Info, "Blocks inheritance", "GPOs linked above this container do not apply unless enforced.", "");
            try
            {
                foreach (GpoInfo g in GpoAnalyzer.LoadAll(conn, false))
                    foreach (GpoLink l in g.Links)
                        if (l.TargetDn.Equals(d.Dn, StringComparison.OrdinalIgnoreCase))
                            d.Add(l.LinkEnabled ? Severity.Info : Severity.Warning, "Linked GPO: " + g.DisplayName,
                                "Link order " + l.LinkOrder + (l.Enforced ? ", enforced" : "") + (l.LinkEnabled ? "" : ", link disabled"), "");
                foreach (GpoLink l in GpoAnalyzer.BrokenLinks(conn))
                    if (l.TargetDn.Equals(d.Dn, StringComparison.OrdinalIgnoreCase))
                        d.Add(Severity.Warning, "Broken GPO link", "Links to " + l.GpoGuid + ", which no longer exists.", "Remove the stale link in GPMC.");
            }
            catch { }
            if (d.Findings.Count == 0) d.Add(Severity.OK, "No checks for this object type", "See All attributes and Change history.", "");
            d.SortFindings();
            d.AddSummary("Name", d.Name);
            d.AddSummary("Object class", string.Join(", ", d.Row.GetStrings("objectClass").ToArray()));
            d.AddSummary("Location", AdDecode.ContainerPath(d.Dn));
            d.AddSummary("Created", AdDecode.Fmt(d.Row.Date("whenCreated")));
            d.AddSummary("Changed", AdDecode.Fmt(d.Row.Date("whenChanged")));
            d.AddSummary("Description", d.Row.Str("description"));
            return d;
        }

        async Task LoadObject(SearchHit hit, bool pushHistory)
        {
            if (hit == null || !EnsureConnected()) return;
            SearchHit prev = currentHit;
            bool fromView = !onDashboard && !onDelegation && !onAudit && netPage == null && current != null;
            onDashboard = false;
            onDelegation = false;
            onAudit = false;
            netPage = null;
            if (navDashboard.IsChecked == true) navDashboard.IsChecked = false;
            if (navDelegation.IsChecked == true) navDelegation.IsChecked = false;
            if (navAudit.IsChecked == true) navAudit.IsChecked = false;
            if (navDhcp.IsChecked == true) navDhcp.IsChecked = false;
            if (navDns.IsChecked == true) navDns.IsChecked = false;
            if (navReports.IsChecked == true) navReports.IsChecked = false;
            if (navActivity.IsChecked == true) navActivity.IsChecked = false;
            if (navInsights.IsChecked == true) navInsights.IsChecked = false;
            int token = ++loadToken;
            loadingDn = hit.DistinguishedName;
            AdConnection c = conn;
            SetBusy(true, "Loading " + hit.Name + " - querying every DC...");
            try
            {
                ObjectDetails d = await Task.Run(() => LoadDetails(c, hit));
                if (token != loadToken) return;
                // only real navigations (drill-downs from an open object) go into Back history, and only once they succeed
                if (pushHistory && fromView && prev != null &&
                    !string.Equals(prev.DistinguishedName, hit.DistinguishedName, StringComparison.OrdinalIgnoreCase))
                    history.Push(prev);
                currentHit = hit;
                ShowDetails(d);
                SetStatus("Loaded " + d.Name + " at " + DateTime.Now.ToString("HH:mm:ss") + " from " + c.ConnectedDc + ".");
            }
            catch (Exception ex)
            {
                if (token != loadToken) return;
                current = null;
                currentHit = hit;   // F5 retries it
                main.Content = EmptyState("Could not load " + hit.Name, AdActions.Friendly(ex));
                SetStatus("Failed to load " + hit.Name + ".");
            }
            finally
            {
                if (token == loadToken) loadingDn = null;
                SetBusy(false, null);
            }
        }

        void Reload()
        {
            if (onDashboard) { ShowDashboard(true); return; }
            if (onDelegation) { DelegationAnalyzer.Invalidate(); ShowDelegation(); return; }
            if (onAudit) { RenderAudit(); return; }   // re-running the audit is a deliberate action (Run again)
            if (netPage != null) { ShowNet(netPage, true); return; }
            if (currentHit != null) Forget(LoadObject(currentHit, false));
        }

        void GoBack()
        {
            if (history.Count == 0 && backToAudit && conn != null) { ShowAudit(); return; }
            if (history.Count == 0 && backToNet != null && conn != null) { ShowNet(backToNet, false); return; }
            if (history.Count == 0) { navDashboard.IsChecked = true; ShowDashboard(false); return; } // IsChecked does not raise Click
            Forget(LoadObject(history.Pop(), false));
        }

        public async void OpenDn(string dn)
        {
            if (string.IsNullOrEmpty(dn) || !dn.Contains("=") || !EnsureConnected()) return;
            AdConnection c = conn;
            try
            {
                AdRow r = await Task.Run(() => c.FindBase(dn,new string[] { "objectClass", "name", "displayName", "sAMAccountName", "distinguishedName", "userAccountControl" }));
                if (r == null) { SetStatus("Object not found: " + dn); return; }
                SearchHit h = new SearchHit();
                List<string> cls = r.GetStrings("objectClass");
                if (cls.Contains("groupPolicyContainer")) h.Kind = AdObjectKind.Gpo;
                else if (cls.Contains("computer")) h.Kind = AdObjectKind.Computer;
                else if (cls.Contains("group")) h.Kind = AdObjectKind.Group;
                else if (cls.Contains("user")) h.Kind = AdObjectKind.User;
                else if (cls.Contains("organizationalUnit")) h.Kind = AdObjectKind.OrganizationalUnit;
                else h.Kind = AdObjectKind.Other;
                h.Name = h.Kind == AdObjectKind.Gpo ? r.Str("displayName") : r.Str("name");
                h.SamAccountName = r.Str("sAMAccountName");
                h.DistinguishedName = r.Str("distinguishedName");
                h.Disabled = (r.Int("userAccountControl") & 2) != 0;
                await LoadObject(h, true);
            }
            catch (Exception ex) { SetStatus("Cannot open " + dn + ": " + AdActions.Friendly(ex)); }
        }

        public async void OpenGpo(string guid)
        {
            if (string.IsNullOrEmpty(guid) || !EnsureConnected()) return;
            AdConnection c = conn;
            try
            {
                GpoInfo g = await Task.Run(() => GpoAnalyzer.FindByGuid(c, guid));
                if (g == null) { SetStatus("GPO " + guid + " does not exist (broken link)."); return; }
                SearchHit h = new SearchHit();
                h.Kind = AdObjectKind.Gpo; h.Name = g.DisplayName; h.SamAccountName = g.Guid; h.DistinguishedName = g.DistinguishedName;
                await LoadObject(h, true);
            }
            catch (Exception ex) { SetStatus(AdActions.Friendly(ex)); }
        }

        // ============================================================ detail view

        void ShowDetails(ObjectDetails d)
        {
            current = d;
            DockPanel dp = new DockPanel();

            Border header = new Border();
            header.Padding = new Thickness(28, 18, 24, 0);
            header.BorderThickness = new Thickness(0, 0, 0, 1);
            header.SetResourceReference(Border.BackgroundProperty, "Surface");
            header.SetResourceReference(Border.BorderBrushProperty, "Border");
            header.Child = BuildHeader(d);
            DockPanel.SetDock(header, Dock.Top);
            dp.Children.Add(header);

            FrameworkElement issues = BuildIssues(d);
            issues.Margin = new Thickness(28, 16, 12, 0);
            DockPanel.SetDock(issues, Dock.Top);
            dp.Children.Add(issues);

            tabs = new TabControl();
            Style ps = U.S("Pivot");
            if (ps != null) tabs.Style = ps;
            tabs.Margin = new Thickness(28, 4, 24, 0);
            TabItem select = null;
            foreach (IDetailPage p in PageRegistry.Pages)
            {
                if (!p.AppliesTo(d)) continue;
                TabItem ti = new TabItem();
                StackPanel hdr = U.Row(U.Text(p.Title, 13.5, FontWeights.Normal, null));
                string badge = p.Badge(d);
                if (!string.IsNullOrEmpty(badge)) hdr.Children.Add(U.M(U.Dim(badge, 11.5), 6, 1, 0, 0));
                ti.Header = hdr;
                ti.Tag = p;
                tabs.Items.Add(ti);
                if (p.Title == lastTab) select = ti;
            }
            bool initialising = true;
            TabControl thisTabs = tabs;
            tabs.SelectionChanged += delegate (object s, SelectionChangedEventArgs e)
            {
                if (e.Source != thisTabs) return;
                TabItem ti = thisTabs.SelectedItem as TabItem;
                // remember only tabs the admin picked, not the automatic first tab of another object type
                if (!initialising && ti != null) lastTab = ((IDetailPage)ti.Tag).Title;
                EnsureTabContent(ti);
            };
            dp.Children.Add(tabs);
            if (select == null && tabs.Items.Count > 0) select = (TabItem)tabs.Items[0];
            if (select != null) { tabs.SelectedItem = select; EnsureTabContent(select); }
            initialising = false;
            main.Content = dp;
        }

        void EnsureTabContent(TabItem ti)
        {
            if (ti == null || current == null) return;
            IDetailPage p = (IDetailPage)ti.Tag;
            if (ti.Content != null) return;
            try { ti.Content = p.Build(current, this); }
            catch (Exception ex) { ti.Content = U.Banner("This view failed to render: " + ex.Message, Glyph.Error, "CritBg", "CritFg"); }
        }

        void SelectPage(string title, bool rebuild)
        {
            if (tabs == null) return;
            foreach (object o in tabs.Items)
            {
                TabItem ti = o as TabItem;
                if (ti == null || ((IDetailPage)ti.Tag).Title != title) continue;
                if (rebuild) ti.Content = null;
                if (tabs.SelectedItem == ti) EnsureTabContent(ti); else tabs.SelectedItem = ti;
                return;
            }
        }

        FrameworkElement BuildHeader(ObjectDetails d)
        {
            StackPanel wrap = new StackPanel();

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Button back = U.IconBtn(Glyph.Back, "Back (Alt+Left)", GoBack);
            back.VerticalAlignment = VerticalAlignment.Top;
            back.Margin = new Thickness(-8, 10, 10, 0);
            g.Children.Add(back);

            Border av = U.Avatar(d.Kind, d.Name, KindGlyph(d.Kind), 54, true, false);
            Grid.SetColumn(av, 1);
            av.HorizontalAlignment = HorizontalAlignment.Left;
            av.VerticalAlignment = VerticalAlignment.Top;
            g.Children.Add(av);

            StackPanel txt = new StackPanel();
            TextBlock title = U.Trim(U.Text(d.Name, 24, FontWeights.SemiBold, "Text"));
            txt.Children.Add(title);
            string sub = d.Kind.ToString();
            if (!string.IsNullOrEmpty(d.Sam) && d.Sam != d.Name) sub += "   ·   " + d.Sam;
            sub += "   ·   " + AdDecode.ContainerPath(d.Kind == AdObjectKind.OrganizationalUnit ? d.Dn : AdDecode.ParentDn(d.Dn) ?? d.Dn);
            txt.Children.Add(U.M(U.Trim(U.Dim(sub, 13)), 0, 2, 0, 8));

            WrapPanel chips = new WrapPanel();
            if (PageRegistry.IsAccount(d))
            {
                chips.Children.Add(d.Disabled ? U.Chip("Disabled", Glyph.Power, "CritBg", "CritFg") : U.Chip("Enabled", Glyph.Check, "OkBg", "OkFg"));
                if (d.LockedOut) chips.Children.Add(U.Chip("Locked out", Glyph.Lock, "CritBg", "CritFg"));
            }
            foreach (KeyValuePair<string, string> kv in d.Summary)
                if (kv.Key == "Type" || (d.Kind == AdObjectKind.Gpo && kv.Key == "Status") || (d.Kind == AdObjectKind.Computer && kv.Key == "OS"))
                    if (!string.IsNullOrEmpty(kv.Value)) chips.Children.Add(U.Chip(kv.Value, null, "Surface2", "Text"));
            int crit = 0, warn = 0;
            foreach (Finding f in d.Findings) { if (f.Severity == Severity.Critical) crit++; else if (f.Severity == Severity.Warning) warn++; }
            if (crit > 0) chips.Children.Add(U.Chip(crit + " critical", Glyph.Error, "CritBg", "CritFg"));
            if (warn > 0) chips.Children.Add(U.Chip(warn + " warning" + (warn > 1 ? "s" : ""), Glyph.Warning, "WarnBg", "WarnFg"));
            if (crit == 0 && warn == 0) chips.Children.Add(U.Chip("Healthy", Glyph.Check, "OkBg", "OkFg"));
            txt.Children.Add(chips);
            Grid.SetColumn(txt, 2);
            g.Children.Add(txt);
            wrap.Children.Add(g);

            // ---- command bar: actions, then utilities, hairline above
            Border bar = new Border();
            bar.BorderThickness = new Thickness(0, 1, 0, 0);
            bar.SetResourceReference(Border.BorderBrushProperty, "Border");
            bar.Padding = new Thickness(0, 6, 0, 6);
            bar.Margin = new Thickness(0, 14, 0, 0);
            WrapPanel cmd = BuildActions(d);
            if (cmd.Children.Count > 0)
            {
                Border split = new Border();
                split.Width = 1; split.Height = 20;
                split.Margin = new Thickness(6, 0, 10, 0);
                split.SetResourceReference(Border.BackgroundProperty, "Border");
                cmd.Children.Add(split);
            }
            cmd.Children.Add(U.IconBtn(Glyph.Refresh, "Refresh (F5)", Reload));
            cmd.Children.Add(U.IconBtn(Glyph.Copy, "Copy the distinguished name", delegate { try { Clipboard.SetText(d.Dn); SetStatus("DN copied."); } catch { } }));
            cmd.Children.Add(U.IconBtn(Glyph.Save, "Export", ActExport));
            bar.Child = cmd;
            wrap.Children.Add(bar);
            return wrap;
        }

        /// <summary>Starts a task without waiting for it. The tasks passed here handle their own errors.</summary>
        static void Forget(Task t) { }

        static Button Cmd(Button b)
        {
            b.Margin = new Thickness(0, 0, 4, 0);
            b.Padding = new Thickness(10, 6, 10, 6);
            return b;
        }

        /// <summary>Command-bar actions. The most urgent fix (unlock / enable) is the accent button.</summary>
        WrapPanel BuildActions(ObjectDetails d)
        {
            WrapPanel a = new WrapPanel();
            if (!readOnly)
            {
                if (d.Kind == AdObjectKind.User)
                {
                    a.Children.Add(Cmd(U.Btn("Unlock", Glyph.Unlock, ActUnlock, d.LockedOut ? "AccentBtn" : "GhostBtn")));
                    a.Children.Add(Cmd(U.Btn("Reset password", Glyph.Key, ActResetPassword, "GhostBtn")));
                }
                if (PageRegistry.IsAccount(d))
                {
                    a.Children.Add(Cmd(d.Disabled ? U.Btn("Enable", Glyph.Power, ActToggleEnabled, "AccentBtn") : U.Btn("Disable", Glyph.Power, ActToggleEnabled, "GhostBtn")));
                    a.Children.Add(Cmd(U.Btn("Add to group", Glyph.Add, ActAddToGroup, "GhostBtn")));
                    a.Children.Add(Cmd(U.Btn("Remove from group", Glyph.Remove, ActRemoveFromGroup, "GhostBtn")));
                }
                if (d.Kind == AdObjectKind.Group)
                {
                    a.Children.Add(Cmd(U.Btn("Add member", Glyph.Add, ActAddMember, "GhostBtn")));
                    a.Children.Add(Cmd(U.Btn("Remove member", Glyph.Remove, ActRemoveMember, "GhostBtn")));
                }
            }
            if (d.Kind == AdObjectKind.User)
                a.Children.Add(Cmd(U.Btn("Find lockout source", Glyph.Search, delegate { FindLockoutSource(); }, "GhostBtn")));
            if (d.Kind == AdObjectKind.Gpo && d.Gpo != null)
            {
                a.Children.Add(Cmd(U.Btn("Settings report", Glyph.Report, ActGpoReport, "GhostBtn")));
                string path = d.Gpo.FileSysPath;
                a.Children.Add(Cmd(U.Btn("Open SYSVOL folder", Glyph.Folder, delegate
                {
                    // gPCFileSysPath is data anyone who can edit the GPO controls: only ever open an existing folder,
                    // so a path pointing at a program or document can never be run from here
                    if (!IsSafeFolder(path)) { ModernDialog.Alert(this, "SYSVOL", "The GPO's file path is not a folder that can be opened:\n\n" + (path ?? "(empty)"), true); return; }
                    try { Process.Start("explorer.exe", "\"" + path + "\""); }
                    catch (Exception ex) { ModernDialog.Alert(this, "SYSVOL", ex.Message, true); }
                }, "GhostBtn")));
            }
            return a;
        }

        static bool IsSafeFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('"') >= 0 || !path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            try { return Directory.Exists(path); } catch { return false; }
        }

        FrameworkElement BuildIssues(ObjectDetails d)
        {
            StackPanel all = new StackPanel();
            FillPanel wp = new FillPanel { FillLast = true };
            wp.Margin = new Thickness(0, 0, 0, 6);
            all.Children.Add(wp);
            List<Finding> top = new List<Finding>();
            foreach (Finding f in d.Findings) if (f.Severity >= Severity.Warning) top.Add(f);
            int shown = 0;
            foreach (Finding f in top)
            {
                if (shown == 3) break;   // the full list lives on the Overview tab
                wp.Add(IssueCard(f));
                shown++;
            }
            if (top.Count > shown)
                all.Children.Add(U.M(U.Btn("+" + (top.Count - shown) + " more", Glyph.ChevronRight, delegate { SelectPage("Overview", false); }, "GhostBtn"), 0, -6, 0, 12));
            return all;
        }

        Border IssueCard(Finding f)
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Border stripe = new Border();
            stripe.CornerRadius = new CornerRadius(10, 0, 0, 10);
            stripe.SetResourceReference(Border.BackgroundProperty, Theme.SevFg(f.Severity));
            g.Children.Add(stripe);

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(14, 12, 14, 12);
            // DockPanel (not a horizontal StackPanel) so a long title can end in "..." instead of being clipped
            DockPanel head = new DockPanel();
            TextBlock hic = U.M(U.Icon(Theme.SevGlyph(f.Severity), 14, Theme.SevFg(f.Severity)), 0, 0, 8, 0);
            DockPanel.SetDock(hic, Dock.Left);
            head.Children.Add(hic);
            TextBlock t = U.Trim(U.Text(f.Title, 13.5, FontWeights.SemiBold, "Text"));
            t.ToolTip = f.Title;
            head.Children.Add(t);
            sp.Children.Add(head);
            if (f.Detail.Length > 0)
            {
                TextBlock det = U.Wrap(U.Dim(f.Detail.Replace("\n", " "), 12));
                det.MaxHeight = 50;
                det.TextTrimming = TextTrimming.CharacterEllipsis;
                det.Margin = new Thickness(0, 4, 0, 0);
                sp.Children.Add(det);
            }
            string action = FixLabel(f.FixAction);
            if (action != null)
            {
                Finding local = f;
                Button b = U.Btn(action, null, delegate { RunFix(local.FixAction); }, f.Severity == Severity.Critical ? "AccentBtn" : "Btn");
                b.HorizontalAlignment = HorizontalAlignment.Left;
                b.Margin = new Thickness(0, 10, 0, 0);
                b.Padding = new Thickness(10, 4, 10, 4);
                sp.Children.Add(b);
            }
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            Border card = U.Card(g, 0);
            card.Width = 270;
            card.Margin = new Thickness(0, 0, 12, 12);
            card.Cursor = Cursors.Hand;
            card.ToolTip = "Click for details and how to fix";
            Finding ff = f;
            card.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource is DependencyObject && FindParent<Button>((DependencyObject)e.OriginalSource) != null) return;
                ModernDialog.ShowText(this, ff.Title, ff.Detail + "\n\nHow to fix:\n" + ff.Fix);
            };
            return card;
        }

        static T FindParent<T>(DependencyObject o) where T : DependencyObject
        {
            while (o != null && !(o is T))
                o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o);
            return o as T;
        }

        string FixLabel(string action)
        {
            switch (action)
            {
                case "unlock": return readOnly ? null : "Unlock now";
                case "enable": return readOnly ? null : "Enable account";
                case "resetpwd": return readOnly ? null : "Reset password";
                case "lockoutsource": return "Find lockout source";
                default: return null;
            }
        }

        void RunFix(string action)
        {
            switch (action)
            {
                case "unlock": ActUnlock(); break;
                case "enable": ActToggleEnabled(); break;
                case "resetpwd": ActResetPassword(); break;
                case "lockoutsource": FindLockoutSource(); break;
            }
        }

        void FindLockoutSource()
        {
            pendingEventQuery = "lock";
            SelectPage("Security events", true);
        }

        // ============================================================ actions

        /// <param name="target">the object the admin chose to change (captured before any dialog opened)</param>
        /// <param name="work">receives the connection captured when the action started, so the change can never land in another domain</param>
        async Task RunAction(ObjectDetails target, string confirm, string done, Action<AdConnection> work)
        {
            // the buttons are hidden in read-only mode; refuse here too so no other path can make a change
            if (readOnly) { ModernDialog.Alert(this, "Read-only mode", ReadOnlyMessage, false); return; }
            AdConnection c = conn;
            if (confirm != null && !ModernDialog.Confirm(this, "Confirm change", confirm, "Yes, do it")) return;
            // never apply a change if the domain or the open object changed while a dialog was up
            if (c == null || c != conn || target == null || target != current)
            {
                ModernDialog.Alert(this, "Change cancelled", "The domain or the open object changed, so nothing was modified.", false);
                return;
            }
            SetBusy(true, "Applying change on " + c.ConnectedDc + "...");
            bool ok = false;
            try { await Task.Run(() => work(c)); ok = true; }
            catch (Exception ex) { ModernDialog.Alert(this, "Change failed", AdActions.Friendly(ex), true); }
            finally { SetBusy(false, null); }
            if (ok)
            {
                if (dash != null) { dash = null; UpdateQuickBadges(); } // numbers changed; dashboard recollects next time
                await LoadObject(currentHit, false);
                SetStatus(done + "  (logged to " + Path.GetFileName(AdActions.LogFile) + ")");
            }
        }

        async void ActUnlock()
        {
            ObjectDetails d = current;
            await RunAction(d,d.LockedOut ? null : d.Name + " is not locked out right now. Clear the lockout state anyway?",
                d.Name + " unlocked.", delegate (AdConnection c) { AdActions.Unlock(c, d.Dn); });
        }

        async void ActToggleEnabled()
        {
            ObjectDetails d = current;
            bool enable = d.Disabled;
            await RunAction(d,(enable ? "Enable " : "Disable ") + d.Name + "?", d.Name + (enable ? " enabled." : " disabled."),
                delegate (AdConnection c) { AdActions.SetEnabled(c, d.Dn, enable); });
        }

        async void ActResetPassword()
        {
            ObjectDetails d = current;
            PasswordDialog dlg = new PasswordDialog(this, d.Name, d.LockedOut);
            if (dlg.ShowDialog() != true) return;
            string pw = dlg.Password;
            bool must = dlg.MustChange, unlock = dlg.Unlock;
            await RunAction(d,null, "Password reset for " + d.Name + ".", delegate (AdConnection c) { AdActions.ResetPassword(c, d.Dn, pw, must, unlock); });
        }

        async void ActAddToGroup()
        {
            ObjectDetails d = current;
            PickObjectDialog dlg = new PickObjectDialog(this, conn, "Add " + d.Name + " to a group", "Groups");
            if (dlg.ShowDialog() != true || dlg.Selected == null) return;
            SearchHit g = dlg.Selected;
            await RunAction(d,"Add " + d.Name + " to “" + g.Name + "”?\n\nThe user must sign out and in (computers restart) to get the new membership.",
                d.Name + " added to " + g.Name + ".", delegate (AdConnection c) { AdActions.AddMember(c, g.DistinguishedName, d.Dn); });
        }

        async void ActRemoveFromGroup()
        {
            ObjectDetails d = current;
            List<string> groups = d.Row.GetStrings("memberOf");
            groups.Sort(StringComparer.OrdinalIgnoreCase);
            if (groups.Count == 0) { ModernDialog.Alert(this, "No memberships", d.Name + " has no direct group memberships besides the primary group.", false); return; }
            List<string> labels = new List<string>();
            foreach (string g in groups) labels.Add(AdDecode.RdnValue(g) + "      " + AdDecode.ContainerPath(AdDecode.ParentDn(g)));
            ListPickDialog dlg = new ListPickDialog(this, "Remove from group", "Direct memberships of " + d.Name + ":", labels);
            if (dlg.ShowDialog() != true || dlg.SelectedIndex < 0) return;
            string gdn = groups[dlg.SelectedIndex];
            await RunAction(d,"Remove " + d.Name + " from “" + AdDecode.RdnValue(gdn) + "”?", d.Name + " removed from " + AdDecode.RdnValue(gdn) + ".",
                delegate (AdConnection c) { AdActions.RemoveMember(c, gdn, d.Dn); });
        }

        async void ActAddMember()
        {
            ObjectDetails d = current;
            PickObjectDialog dlg = new PickObjectDialog(this, conn, "Add a member to " + d.Name, "All");
            if (dlg.ShowDialog() != true || dlg.Selected == null) return;
            SearchHit m = dlg.Selected;
            await RunAction(d,"Add “" + m.Name + "” to " + d.Name + "?", m.Name + " added to " + d.Name + ".",
                delegate (AdConnection c) { AdActions.AddMember(c, d.Dn, m.DistinguishedName); });
        }

        async void ActRemoveMember()
        {
            ObjectDetails d = current;
            List<MemberRow> direct = new List<MemberRow>();
            foreach (MemberRow m in d.Members) if (m.Direct && !m.Kind.Contains("primary group")) direct.Add(m);
            if (direct.Count == 0) { ModernDialog.Alert(this, "No direct members", "There are no direct members to remove.", false); return; }
            List<string> labels = new List<string>();
            foreach (MemberRow m in direct) labels.Add(m.Name + "   (" + m.Kind + ")   " + m.Sam);
            ListPickDialog dlg = new ListPickDialog(this, "Remove member", "Direct members of " + d.Name + ":", labels);
            if (dlg.ShowDialog() != true || dlg.SelectedIndex < 0) return;
            MemberRow target = direct[dlg.SelectedIndex];
            await RunAction(d,"Remove “" + target.Name + "” from " + d.Name + "?", target.Name + " removed from " + d.Name + ".",
                delegate (AdConnection c) { AdActions.RemoveMember(c, d.Dn, target.DistinguishedName); });
        }

        static Task<T> RunSta<T>(Func<T> f)
        {
            TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
            Thread t = new Thread(delegate ()
            {
                try { tcs.SetResult(f()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            return tcs.Task;
        }

        async void ActGpoReport()
        {
            ObjectDetails d = current;
            if (d == null || d.Gpo == null) return;
            string guid = d.Gpo.Guid;
            AdConnection c = conn;
            SetBusy(true, "Generating the GPMC settings report...");
            try
            {
                string file = await RunSta(() => GpoAnalyzer.GenerateHtmlReport(c, guid));
                Process.Start(file);
                SetStatus("Report opened: " + file);
            }
            catch (Exception ex) { ModernDialog.Alert(this, "Settings report", AdActions.Friendly(ex), true); }
            finally { SetBusy(false, null); }
        }

        void ActExport()
        {
            ObjectDetails d = current;
            if (d == null) return;
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.Filter = "HTML report (*.html)|*.html";
            string safe = d.Name ?? "object";
            foreach (char ch in Path.GetInvalidFileNameChars()) safe = safe.Replace(ch, '_');
            dlg.FileName = safe + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".html";
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, HtmlReport.Build(d, conn), new UTF8Encoding(true));
                Process.Start(dlg.FileName);
            }
            catch (Exception ex) { ModernDialog.Alert(this, "Export failed", ex.Message, true); }
        }

        // ============================================================ theme & keys

        /// <summary>Table row colours are resolved when rows are built, so the visible view is rebuilt on theme change.</summary>
        void OnThemeChanged() { Redraw(); }

        /// <summary>Rebuilds the page that is showing (after a theme or read-only change).</summary>
        void Redraw()
        {
            if (onDashboard) RenderDashboard();
            else if (onDelegation) main.Content = BuildDelegationPage();
            else if (onAudit) RenderAudit();
            else if (netPage != null) RenderNet();
            else if (current != null) ShowDetails(current);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (question != null) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (ctrl && (key == Key.K || key == Key.F))
            {
                e.Handled = true;
                if (InCloud) { cloud.Search(); return; }
                if (resultsColumn.Width.Value == 0) ShowResultsColumn(true);
                search.Focus(); search.SelectAll();
            }
            else if (key == Key.F5) { e.Handled = true; Reload(); }
            else if (alt && key == Key.Left) { e.Handled = true; if (!InCloud) GoBack(); }
            else if (key == Key.Escape && accountMenu != null && accountMenu.IsOpen) { e.Handled = true; accountMenu.IsOpen = false; }
            else if (key == Key.Escape && search.IsKeyboardFocused) { e.Handled = true; ClearSearch(); }
        }
    }
}
