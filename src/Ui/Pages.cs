using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>What a detail page can ask of the main window.</summary>
    public interface IHost
    {
        AdConnection Conn { get; }
        Window Win { get; }
        void OpenDn(string dn);
        void OpenGpo(string guid);
        void SetStatus(string text);
        void SetBusy(bool on, string text);
        string TakePendingEventQuery();
        void ShowPage(string title);
    }

    /// <summary>
    /// A tab on the object detail view. To add a new view, implement this and register it in PageRegistry.
    /// Pages are built lazily the first time their tab is opened.
    /// </summary>
    public interface IDetailPage
    {
        string Title { get; }
        bool AppliesTo(ObjectDetails d);
        string Badge(ObjectDetails d);
        FrameworkElement Build(ObjectDetails d, IHost host);
    }

    public static class PageRegistry
    {
        public static readonly List<IDetailPage> Pages = new List<IDetailPage>
        {
            new OverviewPage(), new LogonPage(), new MemberOfPage(), new MembersPage(), new AppliedGpoPage(),
            new DelegatedRightsPage(), new DelegationOnPage(),
            new BitLockerPage(), new GpoLinksPage(), new GpoDelegationPage(), new GpoReplicationPage(), new EventsPage(),
            new HistoryPage(), new AttributesPage()
        };

        internal static bool IsAccount(ObjectDetails d) { return d.Kind == AdObjectKind.User || d.Kind == AdObjectKind.Computer; }

        internal static DockPanel WithBanner(string text, UIElement content)
        {
            DockPanel dp = new DockPanel();
            Border b = U.Banner(text, Glyph.Info, "InfoBg", "InfoFg");
            DockPanel.SetDock(b, Dock.Top);
            dp.Children.Add(b);
            dp.Children.Add(content);
            return dp;
        }

        internal static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
    }

    // ===================================================================== Overview

    public class OverviewPage : IDetailPage
    {
        public string Title { get { return "Overview"; } }
        public bool AppliesTo(ObjectDetails d) { return true; }
        public string Badge(ObjectDetails d) { return null; }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            StackPanel root = new StackPanel();
            root.Margin = new Thickness(0, 0, 4, 12);

            // ---- KPI tiles (same look as the dashboard)
            List<Button> tiles = ObjectKpis.Tiles(d, host);
            if (tiles.Count > 0)
            {
                System.Windows.Controls.Primitives.UniformGrid ug = new System.Windows.Controls.Primitives.UniformGrid();
                ug.Columns = tiles.Count;
                ug.Rows = 1;
                ug.Margin = new Thickness(0, 0, 0, 2);
                foreach (Button t in tiles) ug.Children.Add(t);
                root.Children.Add(ug);
            }

            // ---- details as a key/value sheet (right column)
            Grid kv = new Grid();
            kv.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            kv.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
            foreach (KeyValuePair<string, string> p in d.Summary) if (!string.IsNullOrEmpty(p.Value) && p.Key != "DN") items.Add(p);
            for (int i = 0; i < items.Count; i++)
            {
                kv.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock l = U.Dim(items[i].Key, 12.5);
                l.Margin = new Thickness(0, 5, 8, 5);
                l.VerticalAlignment = VerticalAlignment.Top;
                TextBox v = U.Value(items[i].Value);
                v.Margin = new Thickness(0, 5, 0, 5);
                Grid.SetRow(l, i);
                Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                kv.Children.Add(l); kv.Children.Add(v);
            }
            StackPanel details = new StackPanel();
            details.Children.Add(kv);
            TextBox dn = U.Value(d.Dn);
            dn.Margin = new Thickness(0, 10, 0, 0);
            dn.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            dn.FontSize = 11.5;
            dn.SetResourceReference(Control.ForegroundProperty, "TextDim");
            details.Children.Add(dn);
            Border detailsCard = DashboardView.Card("Details", Glyph.Info, details, double.NaN);

            // ---- every check, most severe first
            StackPanel list = new StackPanel();
            for (int i = 0; i < d.Findings.Count; i++)
            {
                Finding f = d.Findings[i];
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Border ic = new Border();
                ic.Width = 22; ic.Height = 22; ic.CornerRadius = new CornerRadius(11);
                ic.VerticalAlignment = VerticalAlignment.Top;
                ic.HorizontalAlignment = HorizontalAlignment.Left;
                ic.SetResourceReference(Border.BackgroundProperty, Theme.SevBg(f.Severity));
                TextBlock glyph = U.Icon(Theme.SevGlyph(f.Severity), 11, Theme.SevFg(f.Severity));
                glyph.HorizontalAlignment = HorizontalAlignment.Center;
                ic.Child = glyph;
                StackPanel txt = new StackPanel();
                txt.Children.Add(U.Wrap(U.Text(f.Title, 13.5, FontWeights.SemiBold, "Text")));
                if (f.Detail.Length > 0) txt.Children.Add(U.M(U.Wrap(U.Dim(f.Detail, 12.5)), 0, 3, 0, 0));
                if (f.Fix.Length > 0)
                {
                    TextBlock fx = U.Wrap(U.Text("", 12.5, FontWeights.Normal, "Text"));
                    fx.Inlines.Add(new System.Windows.Documents.Run("How to fix: ") { FontWeight = FontWeights.SemiBold });
                    fx.Inlines.Add(new System.Windows.Documents.Run(f.Fix));
                    fx.Margin = new Thickness(0, 4, 0, 0);
                    txt.Children.Add(fx);
                }
                Grid.SetColumn(txt, 1);
                g.Children.Add(ic);
                g.Children.Add(txt);
                Border rowB = new Border();
                rowB.Padding = new Thickness(0, 10, 0, 10);
                rowB.BorderThickness = new Thickness(0, 0, 0, i < d.Findings.Count - 1 ? 1 : 0);
                rowB.SetResourceReference(Border.BorderBrushProperty, "Border");
                rowB.Child = g;
                list.Children.Add(rowB);
            }
            int crit = 0, warn = 0;
            foreach (Finding f in d.Findings)
            {
                if (f.Severity == Severity.Critical) crit++;
                else if (f.Severity == Severity.Warning) warn++;
            }
            WrapPanel counts = new WrapPanel();
            if (crit > 0) counts.Children.Add(U.Chip(crit + " critical", Glyph.Error, "CritBg", "CritFg"));
            if (warn > 0) counts.Children.Add(U.Chip(warn + " warning" + (warn > 1 ? "s" : ""), Glyph.Warning, "WarnBg", "WarnFg"));
            counts.Children.Add(U.Chip((d.Findings.Count - crit - warn) + " info / passed", Glyph.Check, "OkBg", "OkFg"));
            StackPanel checks = new StackPanel();
            counts.Margin = new Thickness(0, 0, 0, 6);
            checks.Children.Add(counts);
            checks.Children.Add(list);
            Border checksCard = DashboardView.Card("Health checks", Glyph.Check, checks, double.NaN);

            // ---- two columns: checks (wide) | chart + details
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 260 });
            StackPanel right = new StackPanel();
            FrameworkElement chart = ObjectKpis.Chart(d, host);
            if (chart != null) right.Children.Add(chart);
            if (d.Kind == AdObjectKind.Computer) right.Children.Add(DeviceCard.Build(d, host));
            right.Children.Add(detailsCard);
            Grid.SetColumn(right, 1);
            checksCard.VerticalAlignment = VerticalAlignment.Top;
            body.Children.Add(checksCard);
            body.Children.Add(right);
            root.Children.Add(body);

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = root;
            return sv;
        }
    }

    // ===================================================================== Device (live IP and signed-in user)

    /// <summary>
    /// AD does not record a computer's IP address or who signs in to it, so this card asks the device itself (WMI),
    /// and falls back to DNS and the DCs' Kerberos logon events. Loaded in the background the first time it is shown.
    /// </summary>
    public static class DeviceCard
    {
        public static Border Build(ObjectDetails d, IHost host)
        {
            StackPanel body = new StackPanel();
            Border card = DashboardView.Card("Device", Glyph.Computer, body, double.NaN);
            if (d.Device != null) Fill(body, d, host);
            else Load(body, d, host);
            return card;
        }

        static async void Load(StackPanel body, ObjectDetails d, IHost host)
        {
            body.Children.Clear();
            body.Children.Add(U.Dim("Asking the device who is signed in and which IP it has...", 12.5));
            ProgressBar pb = new ProgressBar();
            pb.IsIndeterminate = true; pb.Height = 3; pb.Margin = new Thickness(0, 8, 0, 4);
            pb.BorderThickness = new Thickness(0);
            pb.SetResourceReference(Control.ForegroundProperty, "Accent");
            pb.SetResourceReference(Control.BackgroundProperty, "Surface2");
            body.Children.Add(pb);
            AdConnection c = host.Conn;
            string dns = d.Row != null ? d.Row.Str("dNSHostName") : "";
            if (dns.Length == 0) dns = d.Name;
            try { d.Device = await Task.Run(() => DeviceInfo.Collect(c, dns)); }
            catch (Exception ex) { d.Device = new DeviceLive(); d.Device.Host = dns; d.Device.DeviceError = ex.Message; }
            Fill(body, d, host);
        }

        static void Fill(StackPanel body, ObjectDetails d, IHost host)
        {
            DeviceLive v = d.Device;
            body.Children.Clear();
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
            if (v.LiveIps.Count > 0) items.Add(new KeyValuePair<string, string>("IP address", v.IpText));
            else if (v.DnsIps.Count > 0) items.Add(new KeyValuePair<string, string>("IP address", v.IpText + "  (from DNS)"));
            else items.Add(new KeyValuePair<string, string>("IP address", "unknown (" + (v.DnsError ?? "no DNS record") + ")"));
            if (v.Reachable)
            {
                items.Add(new KeyValuePair<string, string>("Signed in now", string.IsNullOrEmpty(v.CurrentUser) ? "Nobody" : v.CurrentUser));
                string lu = v.LastUser ?? "";
                if (lu.StartsWith(".\\", StringComparison.Ordinal))
                {
                    // ".\name" = an account of the machine itself; a DC has no local accounts, so there it is the domain account
                    bool isDc = d.Row != null && (d.Row.Int("userAccountControl") & 0x2000) != 0;
                    lu = isDc ? (host.Conn != null && !string.IsNullOrEmpty(host.Conn.NetbiosName) ? host.Conn.NetbiosName : "domain") + "\\" + lu.Substring(2)
                              : lu.Substring(2) + " (local account)";
                }
                string last = lu.Length == 0 ? "Not recorded on the device"
                    : lu + (string.IsNullOrEmpty(v.LastUserName) ? "" : "  (" + v.LastUserName + ")");
                items.Add(new KeyValuePair<string, string>("Last signed-in user", last));
                if (v.LastBoot.HasValue) items.Add(new KeyValuePair<string, string>("Last boot", AdDecode.Fmt(v.LastBoot) + " (" + AdDecode.Ago(v.LastBoot) + ")"));
            }
            else
            {
                items.Add(new KeyValuePair<string, string>("Device", "Not reachable: " + (v.DeviceError ?? "unknown error")));
                items.Add(new KeyValuePair<string, string>("Last signed-in user", !string.IsNullOrEmpty(v.EventUser)
                    ? v.EventUser + "  (" + AdDecode.Fmt(v.EventUserTime) + ", " + AdDecode.Ago(v.EventUserTime) + ")"
                    : "Unknown"));
            }

            Grid kv = new Grid();
            kv.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            kv.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < items.Count; i++)
            {
                kv.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock l = U.Dim(items[i].Key, 12.5);
                l.Margin = new Thickness(0, 5, 8, 5);
                l.VerticalAlignment = VerticalAlignment.Top;
                TextBox val = U.Value(items[i].Value);
                val.Margin = new Thickness(0, 5, 0, 5);
                Grid.SetRow(l, i);
                Grid.SetRow(val, i); Grid.SetColumn(val, 1);
                kv.Children.Add(l); kv.Children.Add(val);
            }
            body.Children.Add(kv);

            string note;
            if (v.Reachable)
                note = "Read live from the device (WMI). The last signed-in user is the one Windows shows on its sign-in screen.";
            else if (!string.IsNullOrEmpty(v.EventUser))
                note = "The device could not be asked, so this is the last user who got a Kerberos ticket from its IP address" +
                       (string.IsNullOrEmpty(v.EventUserDc) ? "" : " (Security log on " + v.EventUserDc + ")") + ". If the IP comes from DHCP it may have belonged to another device then.";
            else
                note = "AD does not store who signs in to a computer. AD Doctor asks the device (needs local admin and WMI/RPC through the firewall) " +
                       "or, failing that, the DCs' Kerberos logon events from its IP (needs 'Audit Kerberos Authentication Service' and 'Event Log Readers')." +
                       (string.IsNullOrEmpty(v.EventError) ? "" : " Event log: " + v.EventError);
            body.Children.Add(U.M(U.Wrap(U.Dim(note, 11.5)), 0, 6, 0, 8));
            Button again = U.Btn("Check again", Glyph.Refresh, delegate { d.Device = null; Load(body, d, host); }, "Btn");
            again.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(again);
        }
    }

    // ===================================================================== Logon & lockout

    public class LogonPage : IDetailPage
    {
        public string Title { get { return "Logons & lockout"; } }
        public bool AppliesTo(ObjectDetails d) { return PageRegistry.IsAccount(d); }
        public string Badge(ObjectDetails d) { return null; }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            DataGrid g = U.Table("Domain controller|*", "Site|110", "Last logon|150", "Bad pwd|70", "Last bad password|150",
                                 "Lockout time|150", "Password set|150", "Logons|70", "Status|160");
            List<GridRow> rows = new List<GridRow>();
            DateTime? newest = null;
            foreach (DcLogonInfo i in d.DcLogons) if (i.LastLogon.HasValue && (!newest.HasValue || i.LastLogon > newest)) newest = i.LastLogon;
            foreach (DcLogonInfo i in d.DcLogons)
            {
                GridRow r = new GridRow(i.DcName + (i.IsPdc ? "   (PDC)" : ""), i.Site,
                    AdDecode.Fmt(i.LastLogon) + (newest.HasValue && i.LastLogon == newest ? "  (latest)" : ""),
                    i.Reachable ? i.BadPwdCount.ToString(CultureInfo.InvariantCulture) : "", AdDecode.Fmt(i.BadPasswordTime), AdDecode.Fmt(i.LockoutTime),
                    AdDecode.Fmt(i.PwdLastSet), i.Reachable ? i.LogonCount.ToString(CultureInfo.InvariantCulture) : "", i.Reachable ? "OK" : i.Error);
                if (!i.Reachable) r.Dim();
                else if (i.BadPwdCount > 0) r.Sev(Severity.Warning);
                if (i.IsPdc) r.Bold();
                rows.Add(r);
            }
            g.ItemsSource = rows;
            return PageRegistry.WithBanner("lastLogon and badPwdCount are not replicated - every DC keeps its own value, so all DCs are queried. The PDC (bold) holds the authoritative bad password count used for lockout.",
                U.Card(g, 4));
        }
    }

    // ===================================================================== Member of

    public class MemberOfPage : IDetailPage
    {
        public string Title { get { return "Member of"; } }
        public bool AppliesTo(ObjectDetails d) { return PageRegistry.IsAccount(d) || d.Kind == AdObjectKind.Group; }
        public string Badge(ObjectDetails d) { return d.EffectiveGroups.Count > 0 ? PageRegistry.N(d.EffectiveGroups.Count) : null; }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            Border tree = U.TitledCard("Nesting tree", Glyph.Org, U.Tree(d.MemberOfTree, host.OpenDn), null);
            if (d.Kind == AdObjectKind.Group) return tree;

            DataGrid g = U.Table("Group|*", "Type|190", "Membership|100");
            List<GridRow> rows = new List<GridRow>();
            foreach (MemberRow m in d.EffectiveGroups)
            {
                GridRow r = new GridRow(m.Name, m.Kind, m.Direct ? "Direct" : "Nested").WithTag(m.DistinguishedName);
                if (!m.Direct) r.Dim();
                rows.Add(r);
            }
            U.OnOpen(g, delegate (GridRow r) { host.OpenDn(r.Tag as string); });
            Border eff = U.TitledCard("Effective security groups (Kerberos token)", Glyph.Key, U.FilteredGrid(g, rows, "Filter groups"), null);
            return U.Columns(tree, eff);
        }
    }

    // ===================================================================== Members

    public class MembersPage : IDetailPage
    {
        public string Title { get { return "Members"; } }
        public bool AppliesTo(ObjectDetails d) { return d.Kind == AdObjectKind.Group; }
        public string Badge(ObjectDetails d) { return PageRegistry.N(d.Members.Count); }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            DataGrid g = U.Table("Name|*", "Logon name|150", "Type|140", "Membership|95", "Status|80");
            List<GridRow> rows = new List<GridRow>();
            foreach (MemberRow m in d.Members)
            {
                GridRow r = new GridRow(m.Name, m.Sam, m.Kind, m.Direct ? "Direct" : "Nested", m.Disabled ? "Disabled" : "").WithTag(m);
                if (m.Disabled || !m.Direct) r.Dim();
                rows.Add(r);
            }
            U.OnOpen(g, delegate (GridRow r) { host.OpenDn(((MemberRow)r.Tag).DistinguishedName); });
            Border list = U.TitledCard("All members (direct + nested)", Glyph.Group, U.FilteredGrid(g, rows, "Filter members"), null);
            Border tree = U.TitledCard("Nested groups", Glyph.Org, U.Tree(d.MembersTree, host.OpenDn), null);
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(tree, 2);
            grid.Children.Add(list);
            grid.Children.Add(tree);
            return grid;
        }
    }

    // ===================================================================== Applied GPOs

    public class AppliedGpoPage : IDetailPage
    {
        public string Title { get { return "Group Policy"; } }
        public bool AppliesTo(ObjectDetails d) { return PageRegistry.IsAccount(d); }
        public string Badge(ObjectDetails d)
        {
            int n = 0;
            foreach (AppliedGpo a in d.AppliedGpos) if (a.Applies) n++;
            return n > 0 ? n.ToString(CultureInfo.InvariantCulture) : null;
        }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            DataGrid g = U.Table("#|40", "GPO|*", "Linked at|240", "Enforced|75", "Result|290", "WMI filter|140");
            List<GridRow> rows = new List<GridRow>();
            foreach (AppliedGpo a in d.AppliedGpos)
            {
                GridRow r = new GridRow(a.Precedence.ToString(CultureInfo.InvariantCulture), a.GpoName, a.LinkedAt, a.Enforced ? "Yes" : "", a.Status, a.WmiFilter ?? "").WithTag(a.GpoGuid);
                if (a.Applies) r.Sev(string.IsNullOrEmpty(a.WmiFilter) ? Severity.OK : Severity.Info);
                else if (a.Status.StartsWith("Denied") || a.Status.Contains("broken") || a.Status.Contains("MS16-072") || a.Status.Contains("Read")) r.Sev(Severity.Warning);
                else r.Dim();
                rows.Add(r);
            }
            g.ItemsSource = rows;
            U.OnOpen(g, delegate (GridRow r) { host.OpenGpo(r.Tag as string); });
            return PageRegistry.WithBanner(d.AppliedGpoNote + "  Precedence 1 wins. Double-click a GPO to open it.", U.Card(g, 4));
        }
    }

    // ===================================================================== GPO pages

    public class GpoLinksPage : IDetailPage
    {
        public string Title { get { return "Links"; } }
        public bool AppliesTo(ObjectDetails d) { return d.Gpo != null; }
        public string Badge(ObjectDetails d) { return PageRegistry.N(d.Gpo.Links.Count); }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            DataGrid g = U.Table("Location|*", "Link enabled|100", "Enforced|85", "Link order|85", "Blocks inheritance|130");
            List<GridRow> rows = new List<GridRow>();
            foreach (GpoLink l in d.Gpo.Links)
            {
                GridRow r = new GridRow(l.TargetName, l.LinkEnabled ? "Yes" : "No", l.Enforced ? "Yes" : "", l.LinkOrder.ToString(CultureInfo.InvariantCulture),
                    l.TargetBlocksInheritance ? "Yes" : "").WithTag(l.TargetDn);
                if (!l.LinkEnabled) r.Dim();
                else if (l.Enforced) r.Sev(Severity.Info);
                rows.Add(r);
            }
            g.ItemsSource = rows;
            U.OnOpen(g, delegate (GridRow r) { host.OpenDn(r.Tag as string); });
            return PageRegistry.WithBanner("Where this GPO is linked. Link order 1 wins inside a container; enforced links win over everything below them.", U.Card(g, 4));
        }
    }

    public class GpoDelegationPage : IDetailPage
    {
        public string Title { get { return "Delegation & filtering"; } }
        public bool AppliesTo(ObjectDetails d) { return d.Gpo != null; }
        public string Badge(ObjectDetails d) { return null; }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            DataGrid g = U.Table("Trustee|*", "Type|70", "Read|60", "Apply GP|80", "Edit|60", "Inherited|80", "SID|280");
            List<GridRow> rows = new List<GridRow>();
            foreach (GpoPermission p in d.Gpo.Permissions)
            {
                GridRow r = new GridRow(p.Trustee, p.Allow ? "Allow" : "DENY", p.Read ? "Yes" : "", p.Apply ? "Yes" : "", p.Edit ? "Yes" : "", p.Inherited ? "Yes" : "", p.Sid);
                if (!p.Allow) r.Sev(Severity.Critical);
                else if (p.Apply) r.Sev(Severity.OK);
                rows.Add(r);
            }
            g.ItemsSource = rows;
            return PageRegistry.WithBanner("Security filtering = principals with Allow 'Apply group policy' (green). Since MS16-072, Authenticated Users or Domain Computers also need Read, or user settings silently do not apply.", U.Card(g, 4));
        }
    }

    public class GpoReplicationPage : IDetailPage
    {
        public string Title { get { return "Replication"; } }
        public bool AppliesTo(ObjectDetails d) { return d.Gpo != null; }
        public string Badge(ObjectDetails d)
        {
            int bad = 0;
            foreach (GpoDcVersion v in d.Gpo.DcVersions) if (!v.Match) bad++;
            return bad > 0 ? bad + " issue" + (bad > 1 ? "s" : "") : null;
        }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            DataGrid g = U.Table("Domain controller|*", "AD version|120", "SYSVOL version|130", "Status|320");
            List<GridRow> rows = new List<GridRow>();
            foreach (GpoDcVersion v in d.Gpo.DcVersions)
                rows.Add(new GridRow(v.Dc, v.AdVersion ?? "", v.SysvolVersion ?? "", v.Match ? "In sync" : (v.Error ?? "Mismatch - replication pending or broken"))
                    .Sev(v.Match ? Severity.OK : Severity.Warning));
            g.ItemsSource = rows;
            return PageRegistry.WithBanner("The AD part (GPC) and SYSVOL part (GPT) must have the same version on every DC. A mismatch means AD or DFSR replication has not finished or is broken.", U.Card(g, 4));
        }
    }

    // ===================================================================== Security events

    public class EventsPage : IDetailPage
    {
        public string Title { get { return "Security events"; } }
        public bool AppliesTo(ObjectDetails d) { return PageRegistry.IsAccount(d) || d.Kind == AdObjectKind.Group; }
        public string Badge(ObjectDetails d) { return null; }
        public FrameworkElement Build(ObjectDetails d, IHost host) { return new EventsView(d, host).Root; }
    }

    class EventsView
    {
        public readonly DockPanel Root = new DockPanel();
        readonly ObjectDetails d;
        readonly IHost host;
        readonly DataGrid grid;
        readonly Border summary = new Border();
        readonly CheckBox allDcs = new CheckBox();
        int hours = 24;

        public EventsView(ObjectDetails details, IHost h)
        {
            d = details; host = h;
            WrapPanel bar = new WrapPanel();
            bar.Margin = new Thickness(0, 0, 0, 4);
            if (d.Kind == AdObjectKind.User) bar.Children.Add(U.Btn("Find lockout source", Glyph.Lock, delegate { Run("lock"); }, "AccentBtn"));
            if (PageRegistry.IsAccount(d)) bar.Children.Add(U.Btn("Account changes", Glyph.History, delegate { Run("acct"); }, d.Kind == AdObjectKind.User ? "Btn" : "AccentBtn"));
            if (d.Kind == AdObjectKind.Group) bar.Children.Add(U.Btn("Membership changes", Glyph.History, delegate { Run("group"); }, "AccentBtn"));
            bar.Children.Add(new Border { Width = 12 });
            string group = "ev" + Guid.NewGuid().ToString("N");
            Style seg = U.S("Seg");
            foreach (KeyValuePair<string, int> kv in new KeyValuePair<string, int>[] {
                new KeyValuePair<string, int>("24 h", 24), new KeyValuePair<string, int>("7 days", 168), new KeyValuePair<string, int>("30 days", 720) })
            {
                RadioButton rb = new RadioButton();
                if (seg != null) rb.Style = seg;
                rb.Content = kv.Key;
                rb.GroupName = group;
                rb.IsChecked = kv.Value == 24;
                int hv = kv.Value;
                rb.Checked += delegate { hours = hv; };
                bar.Children.Add(rb);
            }
            allDcs.Content = "All DCs (slower)";
            allDcs.VerticalAlignment = VerticalAlignment.Center;
            allDcs.Margin = new Thickness(10, 0, 0, 8);
            bar.Children.Add(allDcs);
            Button export = U.Btn("Export CSV", Glyph.Save, delegate { CsvFile.Save(grid, (d.Sam ?? "object") + " security events"); }, "Btn");
            export.Margin = new Thickness(12, 0, 0, 8);
            bar.Children.Add(export);
            DockPanel.SetDock(bar, Dock.Top);
            Root.Children.Add(bar);

            Border info = U.Banner("Reads the Security log on the PDC (or every DC). Needs 'Event Log Readers' (or admin) on the DCs and auditing of Account Logon / Account Management.", Glyph.Info, "InfoBg", "InfoFg");
            DockPanel.SetDock(info, Dock.Top);
            Root.Children.Add(info);

            summary.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(summary, Dock.Top);
            Root.Children.Add(summary);

            grid = U.Table("Time|140", "DC|90", "Event|200", "Target|130", "By|160", "Source / caller|170", "Details|*");
            U.OnOpen(grid, delegate (GridRow r)   // hit-tests the row, so double-clicking a header doesn't open the last row
            {
                StringBuilder sb = new StringBuilder();
                string[] heads = { "Time", "DC", "Event", "Target", "By", "Source / caller", "Details" };
                string[] vals = { r.C0, r.C1, r.C2, r.C3, r.C4, r.C5, r.C6 };
                for (int i = 0; i < heads.Length; i++) sb.AppendLine(heads[i] + ": " + vals[i]);
                ModernDialog.ShowText(host.Win, "Event details", sb.ToString());
            });
            Root.Children.Add(U.Card(grid, 4));

            string pending = host.TakePendingEventQuery();
            if (pending != null)
            {
                bool ran = false;
                Root.Loaded += delegate { if (!ran) { ran = true; Run(pending); } };
            }
        }

        void ShowSummary(string text, Severity s)
        {
            summary.Child = U.Banner(text, Theme.SevGlyph(s), Theme.SevBg(s), Theme.SevFg(s));
            summary.Visibility = Visibility.Visible;
        }

        async void Run(string mode)
        {
            string sam = d.Sam;
            int h = hours;
            bool all = allDcs.IsChecked == true;
            List<string> errors = new List<string>();
            AdConnection c = host.Conn;
            grid.ItemsSource = null;
            ShowSummary("Reading the Security log on " + (all ? "all DCs" : "the PDC") + " for the last " + h + " hours...", Severity.Info);
            host.SetBusy(true, "Reading Security event logs...");
            try
            {
                List<EventItem> items = await Task.Run(() =>
                    mode == "lock" ? EventAnalyzer.LockoutSource(c, sam, h, all, errors) :
                    mode == "group" ? EventAnalyzer.GroupChanges(c, sam, h, all, errors) :
                    EventAnalyzer.AccountChanges(c, sam, h, all, errors));

                Dictionary<string, int> sources = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                List<GridRow> rows = new List<GridRow>();
                foreach (EventItem e in items)
                {
                    GridRow r = new GridRow(e.Time.ToString(AdDecode.DateFormat, CultureInfo.InvariantCulture), e.Dc, e.EventId + "  " + e.Description, e.Target, e.By, e.Source, e.Detail);
                    if (e.EventId == 4740 || e.EventId == 4725 || e.EventId == 4726) r.Sev(Severity.Critical).Bold();
                    else if (e.EventId == 4771 || e.EventId == 4776 || e.EventId == 4625) r.Sev(Severity.Warning);
                    rows.Add(r);
                    if (mode == "lock" && !string.IsNullOrEmpty(e.Source))
                    {
                        int n; sources.TryGetValue(e.Source, out n); sources[e.Source] = n + 1;
                    }
                }
                grid.ItemsSource = rows;

                StringBuilder sb = new StringBuilder();
                sb.Append(items.Count + " event(s) found.");
                Severity sev = items.Count > 0 ? Severity.OK : Severity.Info;
                if (sources.Count > 0)
                {
                    List<KeyValuePair<string, int>> top = new List<KeyValuePair<string, int>>(sources);
                    top.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });
                    sb.Append("  Likely source: ");
                    for (int i = 0; i < Math.Min(3, top.Count); i++) sb.Append((i > 0 ? ",  " : "") + top[i].Key + " (" + top[i].Value + "x)");
                    sb.Append(". Check that device for saved credentials, mapped drives, services or mobile mail with an old password.");
                    sev = Severity.Warning;
                }
                if (items.Count == 0 && errors.Count == 0) sb.Append("  Try a longer time range or 'All DCs', and check that auditing is enabled.");
                if (errors.Count > 0) { sb.Append("  Errors: " + string.Join(" | ", errors.ToArray())); if (items.Count == 0) sev = Severity.Critical; }
                ShowSummary(sb.ToString(), sev);
                host.SetStatus(items.Count + " security event(s) loaded.");
            }
            catch (Exception ex) { ShowSummary("Failed: " + AdActions.Friendly(ex), Severity.Critical); }
            finally { host.SetBusy(false, null); }
        }
    }

    // ===================================================================== BitLocker

    public class BitLockerPage : IDetailPage
    {
        public string Title { get { return "BitLocker"; } }
        public bool AppliesTo(ObjectDetails d) { return d.Kind == AdObjectKind.Computer; }
        public string Badge(ObjectDetails d) { return d.BitLockerError != null ? null : d.BitLockerKeys.Count.ToString(CultureInfo.InvariantCulture); }
        public FrameworkElement Build(ObjectDetails d, IHost host) { return new BitLockerView(d, host).Root; }
    }

    class BitLockerView
    {
        public readonly DockPanel Root = new DockPanel();
        readonly ObjectDetails d;
        readonly IHost host;
        readonly DataGrid keys;
        readonly TextBox filter;
        readonly Border live = new Border();
        bool reveal;
        string lastAudited;

        const string Mask = "••••••-••••••-••••••-••••••-...";

        public BitLockerView(ObjectDetails details, IHost h)
        {
            d = details; host = h;

            Border info = U.Banner("Recovery keys escrowed in Active Directory for this computer. Type the Key ID shown on the user's BitLocker " +
                "recovery screen to find the right key. Every time a recovery password is shown, it is written to the audit log.", Glyph.Key, "InfoBg", "InfoFg");
            DockPanel.SetDock(info, Dock.Top);
            Root.Children.Add(info);

            WrapPanel bar = new WrapPanel();
            bar.Margin = new Thickness(0, 0, 0, 4);
            filter = U.Input("Key ID (first 8 characters from the recovery screen)", "Search");
            filter.Width = 380;
            filter.Margin = new Thickness(0, 0, 10, 8);
            filter.TextChanged += delegate { Fill(); };
            bar.Children.Add(filter);
            Button show = null;
            show = U.Btn("Show recovery passwords", Glyph.Key, delegate
            {
                reveal = !reveal;
                bool anyReadable = false;
                foreach (BitLockerKey k in d.BitLockerKeys) if (k.Readable) anyReadable = true;
                if (reveal && anyReadable) AdActions.Audit(host.Conn, "Viewed BitLocker recovery passwords (all " + d.BitLockerKeys.Count + ")", d.Dn);
                ((TextBlock)((StackPanel)show.Content).Children[1]).Text = reveal ? "Hide recovery passwords" : "Show recovery passwords";
                Fill();
            }, "Btn");
            bar.Children.Add(show);
            bar.Children.Add(U.Btn("Check live encryption status", Glyph.Computer, delegate { CheckLive(); }, "AccentBtn"));
            DockPanel.SetDock(bar, Dock.Top);
            Root.Children.Add(bar);

            live.Visibility = Visibility.Collapsed;
            live.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(live, Dock.Top);
            Root.Children.Add(live);

            if (d.BitLockerError != null || d.BitLockerKeys.Count == 0) { show.Visibility = Visibility.Collapsed; filter.Visibility = Visibility.Collapsed; }
            if (d.BitLockerError != null)
            {
                Root.Children.Add(U.Banner("Could not read BitLocker recovery objects: " + d.BitLockerError, Glyph.Error, "CritBg", "CritFg"));
                return;
            }
            if (d.BitLockerKeys.Count == 0)
            {
                Root.Children.Add(U.Banner("No BitLocker recovery key is stored in AD for this computer (or you are not allowed to see it). " +
                    "If the drive is encrypted, back it up on the device with:  manage-bde -protectors -adbackup C: -id {KeyID}", Glyph.Warning, "WarnBg", "WarnFg"));
                return;
            }

            keys = U.Table("Stored|150", "Key ID|100", "Recovery password|*", "Password ID|300");
            keys.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
            U.OnOpen(keys, delegate (GridRow r) { ShowKey((BitLockerKey)r.Tag); });
            Root.Children.Add(U.Card(keys, 4));
            Fill();
        }

        void Fill()
        {
            if (keys == null) return;
            string f = filter.Text.Trim().Trim('{', '}').ToUpperInvariant();
            List<BitLockerKey> shown = new List<BitLockerKey>();
            foreach (BitLockerKey k in d.BitLockerKeys)
                if (f.Length == 0 || (k.PasswordId ?? "").Trim('{', '}').ToUpperInvariant().StartsWith(f, StringComparison.Ordinal)) shown.Add(k);
            // a filter only unmasks the password when it narrows down to exactly one key (and that view is audited below)
            bool unique = f.Length > 0 && shown.Count == 1;
            List<GridRow> rows = new List<GridRow>();
            foreach (BitLockerKey k in shown)
            {
                string pw = !k.Readable ? "(no permission to read)" : reveal || unique ? k.RecoveryPassword : Mask;
                GridRow r = new GridRow(AdDecode.Fmt(k.Created), k.ShortId, pw, k.PasswordId ?? "").WithTag(k);
                if (unique) r.Sev(Severity.OK).Bold();
                if (!k.Readable) r.Dim();
                rows.Add(r);
            }
            keys.ItemsSource = rows;
            if (f.Length > 0 && rows.Count == 1)
            {
                BitLockerKey k = (BitLockerKey)rows[0].Tag;
                if (k.Readable && lastAudited != k.PasswordId)
                {
                    lastAudited = k.PasswordId;   // log once per key, not on every keystroke
                    AdActions.Audit(host.Conn, "Viewed BitLocker recovery password " + k.ShortId, d.Dn);
                }
            }
            if (f.Length > 0) host.SetStatus(rows.Count == 0 ? "No key with ID starting " + f + " - the drive may have been re-encrypted after the last backup." : rows.Count + " matching key(s).");
        }

        void ShowKey(BitLockerKey k)
        {
            if (k == null) return;
            if (!k.Readable)
            {
                ModernDialog.Alert(host.Win, "No permission", "You can see that this key exists but not the recovery password. Ask for delegated read access to msFVE-RecoveryPassword.", false);
                return;
            }
            AdActions.Audit(host.Conn, "Viewed BitLocker recovery password " + k.ShortId, d.Dn);
            ModernDialog.ShowText(host.Win, "BitLocker recovery key - " + d.Name,
                "Key ID              " + k.ShortId + "\n" +
                "Password ID         " + k.PasswordId + "\n" +
                "Stored in AD        " + AdDecode.Fmt(k.Created) + "\n\n" +
                "Recovery password\n\n    " + k.RecoveryPassword + "\n\n" +
                "Read the 48 digits to the user in groups of six. Consider rotating the key afterwards (manage-bde -protectors -add C: -RecoveryPassword, then delete the old protector).");
        }

        async void CheckLive()
        {
            string host1 = d.Row.Str("dNSHostName");
            if (host1.Length == 0) host1 = d.Name;
            live.Child = U.Banner("Connecting to " + host1 + " over WMI...", Glyph.Clock, "InfoBg", "InfoFg");
            live.Visibility = Visibility.Visible;
            host.SetBusy(true, "Reading BitLocker status from " + host1 + "...");
            AdConnection c = host.Conn;
            try
            {
                List<BitLockerVolume> vols = await Task.Run(() => BitLockerService.LiveStatus(c, host1));
                if (vols.Count == 0) { live.Child = U.Banner(host1 + " reports no encryptable volumes.", Glyph.Info, "InfoBg", "InfoFg"); return; }
                DataGrid g = U.Table("Drive|80", "Protection|100", "Status|*", "Encrypted|90", "Method|140", "Lock|90");
                List<GridRow> rows = new List<GridRow>();
                bool allOn = true;
                foreach (BitLockerVolume v in vols)
                {
                    GridRow r = new GridRow(v.Drive, v.Protection, v.Conversion, v.Percent + "%", v.Method, v.Lock);
                    r.Sev(v.Protected ? Severity.OK : Severity.Warning);
                    if (!v.Protected) allOn = false;
                    rows.Add(r);
                }
                g.ItemsSource = rows;
                StackPanel sp = new StackPanel();
                sp.Children.Add(U.Banner(allOn ? "Live from " + host1 + ": every volume is protected." :
                    "Live from " + host1 + ": one or more volumes are NOT protected (protection off, suspended or not encrypted).",
                    allOn ? Glyph.Check : Glyph.Warning, allOn ? "OkBg" : "WarnBg", allOn ? "OkFg" : "WarnFg"));
                sp.Children.Add(U.Card(g, 4));
                live.Child = sp;
                host.SetStatus("BitLocker status read from " + host1 + ".");
            }
            catch (Exception ex)
            {
                live.Child = U.Banner("Could not read live status from " + host1 + ": " + ex.Message.Trim() +
                    "  (The device must be online, allow WMI/RPC through its firewall, and you need local admin rights on it.)", Glyph.Error, "CritBg", "CritFg");
            }
            finally { host.SetBusy(false, null); }
        }
    }

    // ===================================================================== Change history

    public class HistoryPage : IDetailPage
    {
        public string Title { get { return "Change history"; } }
        public bool AppliesTo(ObjectDetails d) { return d.AttrMeta.Count > 0 || d.ValueMeta.Count > 0; }
        public string Badge(ObjectDetails d) { return null; }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            DataGrid a = U.Table("Attribute|*", "Last changed|150", "On DC|130", "Ver|50");
            List<GridRow> ar = new List<GridRow>();
            foreach (ReplAttrMeta m in d.AttrMeta)
                ar.Add(new GridRow(m.Attribute, AdDecode.Fmt(m.LastChange), m.OriginatingDc, m.Version.ToString(CultureInfo.InvariantCulture)));
            Border left = U.TitledCard("Attribute changes", Glyph.History, U.FilteredGrid(a, ar, "Filter attributes"), null);
            if (d.ValueMeta.Count == 0)
                return PageRegistry.WithBanner("From AD replication metadata: what changed, when, and on which DC. AD does not record WHO made a change - use Security events for that.", left);

            DataGrid v = U.Table("Member|*", "State|80", "Added|140", "Removed|140", "On DC|110");
            List<GridRow> vr = new List<GridRow>();
            foreach (ReplValueMeta m in d.ValueMeta)
            {
                bool removed = m.Deleted.HasValue;
                GridRow r = new GridRow(AdDecode.RdnValue(m.ObjectDn) + (m.Attribute == "member" ? "" : "  [" + m.Attribute + "]"),
                    removed ? "Removed" : "Present", AdDecode.Fmt(m.Created), AdDecode.Fmt(m.Deleted), m.OriginatingDc).WithTag(m.ObjectDn);
                if (removed) r.Fg("CritFg");
                vr.Add(r);
            }
            U.OnOpen(v, delegate (GridRow r) { host.OpenDn(r.Tag as string); });
            Border right = U.TitledCard("Membership changes", Glyph.Group, U.FilteredGrid(v, vr, "Filter members"), null);
            return PageRegistry.WithBanner("From AD replication metadata: what changed, when, and on which DC. AD does not record WHO made a change - use Security events for that.",
                U.Columns(left, right));
        }
    }

    // ===================================================================== Attributes

    public class AttributesPage : IDetailPage
    {
        public string Title { get { return "All attributes"; } }
        public bool AppliesTo(ObjectDetails d) { return true; }
        public string Badge(ObjectDetails d) { return PageRegistry.N(d.Attributes.Count); }

        public FrameworkElement Build(ObjectDetails d, IHost host)
        {
            DataGrid g = U.Table("Attribute|260", "Value|*");
            List<GridRow> rows = new List<GridRow>();
            foreach (AttributeRow a in d.Attributes) rows.Add(new GridRow(a.Name, a.Value).WithTag(a.Raw));
            U.OnOpen(g, delegate (GridRow r) { ModernDialog.ShowText(host.Win, r.C0, r.C1 + "\n\nRaw: " + (r.Tag as string)); });
            return U.Card(U.FilteredGrid(g, rows, "Filter attributes"), 12);
        }
    }
}
