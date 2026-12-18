using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>Tab on users, computers and groups: everything this principal may do through delegation (directly or via its groups).</summary>
    public class DelegatedRightsPage : IDetailPage
    {
        public string Title { get { return "Delegated rights"; } }
        public bool AppliesTo(ObjectDetails d) { return PageRegistry.IsAccount(d) || d.Kind == AdObjectKind.Group; }
        public string Badge(ObjectDetails d) { return null; }
        public FrameworkElement Build(ObjectDetails d, IHost host) { return new DelegationView(host, d, DelegationView.Principal).Root; }
    }

    /// <summary>Tab on the domain root, OUs and containers: who has been delegated rights here (granted here or inherited from above).</summary>
    public class DelegationOnPage : IDetailPage
    {
        public string Title { get { return "Delegation"; } }
        public bool AppliesTo(ObjectDetails d) { return d.Row != null && (d.Kind == AdObjectKind.OrganizationalUnit || d.Kind == AdObjectKind.Other); }
        public string Badge(ObjectDetails d) { return null; }
        public FrameworkElement Build(ObjectDetails d, IHost host) { return new DelegationView(host, d, DelegationView.Target).Root; }
    }

    /// <summary>
    /// Table of delegated permissions with filters. Three uses: the whole domain (All), what one principal can do (Principal)
    /// and who can manage one container (Target). "By user" expands groups so every row names a person.
    /// </summary>
    public class DelegationView
    {
        public const int All = 0, Principal = 1, Target = 2;

        public readonly DockPanel Root = new DockPanel();
        readonly IHost host;
        readonly ObjectDetails d;
        readonly int mode;
        readonly DataGrid grid;
        readonly Border summary = new Border();
        readonly CheckBox byUser = new CheckBox(), defaults = new CheckBox(), readOnly = new CheckBox(), deep = new CheckBox();
        readonly TextBox filter;
        DelegationScan scan;
        HashSet<string> sids;
        List<string[]> export = new List<string[]>();
        string exportHeader = "";
        bool loading;
        int fillToken;

        public DelegationView(IHost h, ObjectDetails details, int m)
        {
            host = h; d = details; mode = m;

            WrapPanel bar = new WrapPanel();
            bar.Margin = new Thickness(0, 0, 0, 4);
            filter = U.Input(mode == Principal ? "Filter by permission or location" : "Filter by user, trustee, permission or location", "Search");
            filter.Width = 340;
            filter.Margin = new Thickness(0, 0, 12, 8);
            filter.TextChanged += delegate { Fill(); };
            bar.Children.Add(filter);
            if (mode != Principal)
                AddCheck(bar, byUser, "By user", "List the people who end up with each right: groups are expanded to their user members (nested groups included)", delegate { Fill(); });
            AddCheck(bar, defaults, "Built-in principals", "Also show default trustees such as Domain Admins, SYSTEM, Account Operators and Authenticated Users", delegate { Fill(); });
            AddCheck(bar, readOnly, "Read-only rights", "Also show entries that only allow reading (read properties, list contents)", delegate { Fill(); });
            if (mode != Target)
                AddCheck(bar, deep, "Deep scan", "Also read the permissions set directly on every user, group and computer object. Slower in large domains.", delegate { Load(false); });
            bar.Children.Add(U.Btn(mode == Principal ? "Open trustee" : "Open user / trustee", Glyph.User, OpenTrustee, "Btn"));
            bar.Children.Add(U.Btn("Open location", Glyph.Folder, OpenTarget, "Btn"));
            bar.Children.Add(U.Btn("Export CSV", Glyph.Save, ExportCsv, "Btn"));
            bar.Children.Add(U.Btn("Rescan", Glyph.Refresh, delegate { Load(true); }, "Btn"));
            DockPanel.SetDock(bar, Dock.Top);
            Root.Children.Add(bar);

            string what = mode == Principal ? "Everything " + d.Name + " may do through delegation, directly or through any group it belongs to (nested groups included)."
                        : mode == Target ? "Who has been delegated rights on " + d.Name + ": granted here, or inherited from the domain or a parent OU."
                        : "Every permission granted on the domain root, OUs and containers.";
            Border info = U.Banner(what + " Each row is one access control entry, shown where it was granted, with the objects it applies to." +
                (mode != Principal ? " Tick 'By user' to see it person by person." : "") +
                " Highlighted rows are sensitive (full control, reset password, change group members, modify permissions, replication). Double-click a row for details.",
                Glyph.Shield, "InfoBg", "InfoFg");
            DockPanel.SetDock(info, Dock.Top);
            Root.Children.Add(info);

            summary.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(summary, Dock.Top);
            Root.Children.Add(summary);

            grid = U.Table("Trustee|*", "Type|130", "Access|65", "Permission|2*", "Applies to|230", "Granted on|*");
            U.OnOpen(grid, delegate (GridRow r) { ShowEntry(r.Tag); });
            Root.Children.Add(U.Card(grid, 4));

            bool started = false;
            Root.Loaded += delegate { if (!started) { started = true; Load(false); } };
        }

        static void AddCheck(WrapPanel bar, CheckBox box, string text, string tip, Action changed)
        {
            box.Content = text;
            box.ToolTip = tip;
            box.VerticalAlignment = VerticalAlignment.Center;
            box.Margin = new Thickness(0, 0, 14, 8);
            box.Click += delegate { changed(); };
            bar.Children.Add(box);
        }

        void ShowSummary(string text, Severity s)
        {
            summary.Child = U.Banner(text, Theme.SevGlyph(s), Theme.SevBg(s), Theme.SevFg(s));
            summary.Visibility = Visibility.Visible;
        }

        async void Load(bool force)
        {
            if (loading) return;
            AdConnection c = host.Conn;
            if (c == null) return;
            loading = true;
            bool deepScan = deep.IsChecked == true;
            ObjectDetails obj = d;
            HashSet<string> s = sids;
            bool needSids = mode == Principal && s == null;
            ShowSummary("Reading permissions on the domain root, OUs and containers" + (deepScan ? ", and on every user, group and computer" : "") + "...", Severity.Info);
            host.SetBusy(true, "Scanning delegated permissions...");
            try
            {
                DelegationScan result = await Task.Run(() => DelegationAnalyzer.Load(c, deepScan, force));
                if (needSids) s = await Task.Run(() => DelegationAnalyzer.PrincipalSids(c, obj));
                scan = result;
                sids = s;
                Fill();
                host.SetStatus("Delegation scan: " + result.ObjectsScanned.ToString("N0", CultureInfo.CurrentCulture) + " object(s) read.");
            }
            catch (Exception ex) { ShowSummary("Scan failed: " + AdActions.Friendly(ex), Severity.Critical); }
            finally
            {
                loading = false;
                host.SetBusy(false, null);
            }
        }

        bool OnTarget(DelegationEntry e)
        {
            if (string.Equals(e.TargetDn, d.Dn, StringComparison.OrdinalIgnoreCase)) return true;
            return e.Inherits && d.Dn.EndsWith("," + e.TargetDn, StringComparison.OrdinalIgnoreCase);
        }

        static void Paint(GridRow r, DelegationEntry e, bool dim)
        {
            if (!e.Allow) r.Sev(Severity.Critical);
            else if (e.Sensitive) r.Sev(Severity.Warning);
            else if (dim || e.DefaultTrustee || e.ReadOnly) r.Dim();
        }

        async void Fill()
        {
            if (scan == null) return;
            int token = ++fillToken;
            DelegationScan sc = scan;
            string f = filter.Text.Trim();
            bool showDefaults = defaults.IsChecked == true, showReadOnly = readOnly.IsChecked == true, users = mode != Principal && byUser.IsChecked == true;

            List<DelegationEntry> entries = new List<DelegationEntry>();
            int hidden = 0;
            foreach (DelegationEntry e in sc.Entries)
            {
                if (mode == Principal && (sids == null || !sids.Contains(e.TrusteeSid))) continue;
                if (mode == Target && !OnTarget(e)) continue;
                if ((!showDefaults && e.DefaultTrustee) || (!showReadOnly && e.ReadOnly)) { hidden++; continue; }
                entries.Add(e);
            }

            List<GridRow> rows = new List<GridRow>();
            List<string[]> exp = new List<string[]>();
            HashSet<string> who = new HashSet<string>(StringComparer.OrdinalIgnoreCase), targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> notes = new List<string>();
            int sensitive = 0;

            if (users)
            {
                AdConnection c = host.Conn;
                List<UserGrant> grants;
                host.SetBusy(true, "Expanding groups to their users...");
                try { grants = await Task.Run(() => DelegationAnalyzer.ExpandToUsers(c, entries, notes)); }
                catch (Exception ex)
                {
                    if (token == fillToken) ShowSummary("Could not expand groups: " + AdActions.Friendly(ex), Severity.Critical);
                    return;
                }
                finally { host.SetBusy(false, null); }
                if (token != fillToken) return;   // the filters changed while the groups were being read

                foreach (UserGrant g in grants)
                {
                    DelegationEntry e = g.Entry;
                    GridRow r = new GridRow(g.User + (g.Disabled ? "   (disabled)" : ""), g.Via, e.Allow ? "Allow" : "DENY", e.Permission, e.AppliesTo, e.TargetName).WithTag(g);
                    if (!r.Matches(f)) continue;
                    Paint(r, e, g.Disabled);
                    if (e.Sensitive) sensitive++;
                    who.Add(string.IsNullOrEmpty(g.UserDn) ? g.User : g.UserDn);
                    targets.Add(e.TargetDn);
                    rows.Add(r);
                    exp.Add(new string[] { g.User, g.Sam, g.Disabled ? "disabled" : "enabled", g.Via, e.Allow ? "Allow" : "Deny", e.Permission, e.AppliesTo,
                        e.TargetName, e.TargetKind, e.TargetDn, e.Sensitive ? "yes" : "" });
                }
                exportHeader = "User,Logon name,Account,Through,Access,Permission,Applies to,Granted on,Location type,Location DN,Sensitive";
            }
            else
            {
                foreach (DelegationEntry e in entries)
                {
                    GridRow r = new GridRow(e.Trustee, e.TrusteeKind, e.Allow ? "Allow" : "DENY", e.Permission, e.AppliesTo, e.TargetName).WithTag(e);
                    if (!r.Matches(f)) continue;
                    Paint(r, e, false);
                    if (e.Sensitive) sensitive++;
                    who.Add(e.TrusteeSid);
                    targets.Add(e.TargetDn);
                    rows.Add(r);
                    exp.Add(new string[] { e.Trustee, e.TrusteeKind, e.TrusteeSid, e.Allow ? "Allow" : "Deny", e.Permission, e.AppliesTo,
                        e.TargetName, e.TargetKind, e.TargetDn, e.Sensitive ? "yes" : "", e.DefaultTrustee ? "yes" : "" });
                }
                exportHeader = "Trustee,Type,SID,Access,Permission,Applies to,Granted on,Location type,Location DN,Sensitive,Built-in principal";
            }

            grid.Columns[0].Header = users ? "User" : "Trustee";
            grid.Columns[1].Header = users ? "Through" : "Type";
            grid.ItemsSource = rows;
            export = exp;

            StringBuilder sb = new StringBuilder();
            sb.Append(rows.Count.ToString("N0", CultureInfo.CurrentCulture)).Append(rows.Count == 1 ? " row" : " rows");
            if (mode != Principal) sb.Append(" for ").Append(who.Count.ToString("N0", CultureInfo.CurrentCulture)).Append(users ? " user(s)" : " principal(s)");
            if (mode != Target) sb.Append(" on ").Append(targets.Count).Append(" location(s)");
            sb.Append("; ").Append(sensitive.ToString("N0", CultureInfo.CurrentCulture)).Append(" sensitive.");
            if (hidden > 0) sb.Append("  ").Append(hidden.ToString("N0", CultureInfo.CurrentCulture)).Append(" entries hidden - tick 'Built-in principals' or 'Read-only rights' to include them.");
            foreach (string n in notes) sb.Append("  ").Append(n);
            sb.Append("  Scanned ").Append(sc.ObjectsScanned.ToString("N0", CultureInfo.CurrentCulture)).Append(" object(s) at ")
              .Append(sc.Generated.ToString("HH:mm", CultureInfo.CurrentCulture)).Append(sc.Deep ? " (deep scan)." : ".");
            if (!sc.Deep && mode != Target) sb.Append("  Rights granted directly on a single user, group or computer need 'Deep scan'.");
            if (sc.Unreadable > 0) sb.Append("  ").Append(sc.Unreadable).Append(" object(s) did not return their permissions (no read access).");
            if (sc.Errors.Count > 0) sb.Append("  Errors: ").Append(string.Join(" | ", sc.Errors.ToArray()));
            ShowSummary(sb.ToString(), sc.Errors.Count > 0 || sensitive > 0 ? Severity.Warning : Severity.OK);
        }

        static DelegationEntry EntryOf(object tag)
        {
            UserGrant g = tag as UserGrant;
            return g != null ? g.Entry : tag as DelegationEntry;
        }

        object SelectedTag()
        {
            GridRow r = grid.SelectedItem as GridRow;
            object tag = r != null ? r.Tag : null;
            if (EntryOf(tag) == null) { host.SetStatus("Select a row first."); return null; }
            return tag;
        }

        void OpenTrustee()
        {
            object tag = SelectedTag();
            if (tag == null) return;
            UserGrant g = tag as UserGrant;
            DelegationEntry e = EntryOf(tag);
            string dn = g != null && !string.IsNullOrEmpty(g.UserDn) ? g.UserDn : e.TrusteeDn;
            if (string.IsNullOrEmpty(dn)) { host.SetStatus(e.Trustee + " is a " + e.TrusteeKind.ToLowerInvariant() + " principal with no object in this domain."); return; }
            host.OpenDn(dn);
        }

        void OpenTarget()
        {
            object tag = SelectedTag();
            if (tag != null) host.OpenDn(EntryOf(tag).TargetDn);
        }

        void ShowEntry(object tag)
        {
            DelegationEntry e = EntryOf(tag);
            if (e == null) return;
            UserGrant g = tag as UserGrant;
            StringBuilder sb = new StringBuilder();
            if (g != null)
            {
                sb.AppendLine("User           " + g.User + (g.Disabled ? "   (disabled)" : ""));
                if (!string.IsNullOrEmpty(g.UserDn)) sb.AppendLine("User DN        " + g.UserDn);
                sb.AppendLine("Through        " + (g.Via == "Direct" ? "granted directly to the user" : "membership of " + g.Via));
                sb.AppendLine();
            }
            sb.AppendLine("Trustee        " + e.Trustee + "   (" + e.TrusteeKind + ")");
            sb.AppendLine("SID            " + e.TrusteeSid);
            if (!string.IsNullOrEmpty(e.TrusteeDn)) sb.AppendLine("Trustee DN     " + e.TrusteeDn);
            sb.AppendLine("Access         " + (e.Allow ? "Allow" : "DENY"));
            sb.AppendLine();
            sb.AppendLine("Permissions");
            foreach (string p in e.Permission.Split(new string[] { "; " }, StringSplitOptions.RemoveEmptyEntries)) sb.AppendLine("  - " + p);
            sb.AppendLine();
            sb.AppendLine("Applies to     " + e.AppliesTo);
            sb.AppendLine("Granted on     " + e.TargetName + "   (" + e.TargetKind + ")");
            sb.AppendLine("Location DN    " + e.TargetDn);
            sb.AppendLine("Access mask    0x" + e.Mask.ToString("X8", CultureInfo.InvariantCulture));
            if (e.Sensitive) sb.AppendLine().AppendLine("Sensitive: this right can be used to take over accounts, groups or the objects below this location.");
            if (e.TrusteeKind == "Orphaned SID") sb.AppendLine().AppendLine("The SID no longer resolves to an account, so this entry is probably left over from a deleted user or group and can be removed.");
            ModernDialog.ShowText(host.Win, "Delegated permission", sb.ToString());
        }

        static string Csv(string s)
        {
            return "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
        }

        void ExportCsv()
        {
            List<string[]> data = export;
            if (data.Count == 0) { host.SetStatus("Nothing to export."); return; }
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.Filter = "CSV file (*.csv)|*.csv";
            dlg.FileName = "Delegation_" + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".csv";
            if (dlg.ShowDialog(host.Win) != true) return;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(exportHeader);
                foreach (string[] row in data)
                {
                    for (int i = 0; i < row.Length; i++) sb.Append(i > 0 ? "," : "").Append(Csv(row[i]));
                    sb.AppendLine();
                }
                File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                host.SetStatus(data.Count + " row(s) exported to " + dlg.FileName);
            }
            catch (Exception ex) { ModernDialog.Alert(host.Win, "Export failed", ex.Message, true); }
        }
    }
}
