using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ADDoctor
{
    /// <summary>
    /// The DHCP page: authorized servers, scopes and usage, leases, reservations, failover and options, the DHCP findings,
    /// and a few confirmed changes (activate or deactivate a scope, add or remove a reservation, delete a lease).
    /// </summary>
    public class DhcpView
    {
        static readonly string[] Sections = { "Overview", "Findings", "Servers", "Scopes", "Leases", "Reservations", "Failover", "Options", "Not collected" };

        readonly DhcpData d;
        readonly INetHost h;
        readonly SectionPage page;

        static string scopeKey;            // "server|subnet" of the scope shown in Leases and Reservations
        static string leaseFilter;
        List<DhcpLease> leases;
        List<DhcpReservation> reservations;
        string leasesKey;
        int loadToken;

        public FrameworkElement Root { get { return page.Root; } }
        public string Current { get { return page.Current; } }

        public DhcpView(DhcpData data, INetHost host, Action reload, string section)
        {
            d = data;
            h = host;
            if (scopeKey != null && Scope(scopeKey) == null) scopeKey = null;

            List<SectionDef> defs = new List<SectionDef>();
            foreach (string s in Sections)
            {
                int n = 0; string worst = null;
                if (s == "Findings") { n = d.Findings.Count; worst = SectionPage.Worst(d.Findings); }
                else if (s == "Not collected") { n = d.Errors.Count; worst = "warn"; }
                else if (s == "Servers") n = d.Servers.Count;
                else if (s == "Scopes") n = d.AllScopes.Count();
                else if (s == "Failover") { n = d.Servers.SelectMany(x => x.Failover).Select(f => f.Name).Distinct().Count(); if (d.Servers.SelectMany(x => x.Failover).Any(f => !f.Normal)) worst = "High"; }
                defs.Add(new SectionDef(s, Glyph(s), n, worst));
            }
            StackPanel btns = U.Row(U.Btn("Refresh", ADDoctor.Glyph.Refresh, reload, "Btn"));
            page = new SectionPage("DHCP", d.Domain + "   ·   read " + SectionPage.Ago(d.Collected) + "   ·   " + d.Servers.Count + " authorized server(s)",
                btns, defs, "dhcp-sections", Build);
            page.Show(Array.IndexOf(Sections, section ?? "") >= 0 ? section : "Overview");
        }

        static string Glyph(string s)
        {
            switch (s)
            {
                case "Overview": return ADDoctor.Glyph.Dashboard;
                case "Findings": return ADDoctor.Glyph.Warning;
                case "Servers": return ADDoctor.Glyph.Server;
                case "Scopes": return ADDoctor.Glyph.Dhcp;
                case "Leases": return ADDoctor.Glyph.Computer;
                case "Reservations": return ADDoctor.Glyph.Lock;
                case "Failover": return ADDoctor.Glyph.Link;
                case "Options": return ADDoctor.Glyph.List;
                default: return ADDoctor.Glyph.Info;
            }
        }

        static string N(long n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static string Key(DhcpScope s) { return s.Server + "|" + s.Subnet.ToString(CultureInfo.InvariantCulture); }
        DhcpScope Scope(string key) { return d.AllScopes.FirstOrDefault(x => Key(x) == key); }
        static string Label(DhcpScope s) { return s.Id + (string.IsNullOrEmpty(s.Name) ? "" : "  " + s.Name) + "   on " + s.Server.Split('.')[0]; }

        FrameworkElement Build(string section, StackPanel sp)
        {
            switch (section)
            {
                case "Overview": Overview(sp); return null;
                case "Findings": SectionPage.Findings(sp, d.Findings, h.OpenItem, "No DHCP findings. Every DHCP check that could run passed."); return null;
                case "Servers": Servers(sp); return null;
                case "Scopes": Scopes(sp); return null;
                case "Leases": return Leases(sp, false);
                case "Reservations": return Leases(sp, true);
                case "Failover": Failover(sp); return null;
                case "Options": Options(sp); return null;
                default:
                    SectionPage.NotCollected(sp, d.Errors, "Reading DHCP needs membership of DHCP Users (or DHCP Administrators) on each server, and RPC open to them. " +
                        "DHCP is read with the Windows account AD Doctor runs as, even when you connected with other credentials.");
                    return null;
            }
        }

        // ============================================================ overview

        void Overview(StackPanel sp)
        {
            if (d.Servers.Count == 0)
            {
                sp.Children.Add(U.Banner("No DHCP server is authorized in Active Directory. If DHCP is served by a router, firewall or another system, " +
                    "AD Doctor cannot read it.", ADDoctor.Glyph.Info, "InfoBg", "InfoFg"));
                if (d.Errors.Count > 0) sp.Children.Add(U.Banner("The list of authorized servers could not be read. See Not collected.", ADDoctor.Glyph.Warning, "WarnBg", "WarnFg"));
                return;
            }
            if (d.Errors.Count > 0)
            {
                Border b = U.Banner(d.Errors.Count + " part(s) could not be read. See Not collected.", ADDoctor.Glyph.Warning, "WarnBg", "WarnFg");
                SectionPage.Hand(b);
                b.MouseLeftButtonUp += delegate { page.Show("Not collected"); };
                sp.Children.Add(b);
            }

            int up = d.Servers.Count(s => s.Reachable);
            List<DhcpScope> active = d.AllScopes.Where(x => x.Active).ToList();
            long inUse = active.Sum(x => (long)x.InUse), free = active.Sum(x => (long)x.Free);
            DhcpScope fullest = active.Where(x => x.HasStats).OrderByDescending(x => x.Percent).FirstOrDefault();
            string worst = SectionPage.Worst(d.Findings);
            FillPanel tiles = new FillPanel();
            tiles.Margin = new Thickness(0, 0, -12, 0);
            tiles.Add(DashboardView.Tile(ADDoctor.Glyph.Server, up + " / " + d.Servers.Count, "DHCP servers read", up < d.Servers.Count ? (d.Servers.Count - up) + " not read" : "all read",
                up < d.Servers.Count ? (Severity?)Severity.Warning : Severity.OK, delegate { page.Show("Servers"); }));
            tiles.Add(DashboardView.Tile(ADDoctor.Glyph.Dhcp, N(active.Count), "Active scopes", N(d.AllScopes.Count() - active.Count) + " inactive", null, delegate { page.Show("Scopes"); }));
            tiles.Add(DashboardView.Tile(ADDoctor.Glyph.Computer, N(inUse), "Addresses in use", N(free) + " free", null, delegate { page.Show("Scopes"); }));
            tiles.Add(DashboardView.Tile(ADDoctor.Glyph.Warning, fullest == null ? "-" : fullest.Percent + "%", "Fullest scope", fullest == null ? "no statistics" : fullest.Id,
                fullest == null ? (Severity?)null : fullest.Percent >= 95 ? Severity.Critical : fullest.Percent >= 80 ? Severity.Warning : Severity.OK,
                fullest == null ? null : new Action(delegate { scopeKey = Key(fullest); page.Show("Leases"); })));
            tiles.Add(DashboardView.Tile(ADDoctor.Glyph.Shield, N(d.Findings.Count), "Findings", worst == null ? "nothing to fix" : "impact: " + worst.ToLowerInvariant(),
                SectionPage.TileSev(worst), delegate { page.Show("Findings"); }));
            sp.Children.Add(tiles);

            List<DomainAudit.Finding> top = d.Findings.Where(f => f.Severity == "Critical" || f.Severity == "High").Take(5).ToList();
            sp.Children.Add(U.M(U.Text(top.Count > 0 ? "Fix first" : "No critical or high DHCP findings", 16, FontWeights.SemiBold, "Text"), 0, 14, 0, 10));
            foreach (DomainAudit.Finding f in top) sp.Children.Add(AuditView.FindingCard(f, h.OpenItem));
            if (d.Findings.Count > top.Count)
            {
                Button all = U.Btn("Show all " + N(d.Findings.Count) + " DHCP findings", ADDoctor.Glyph.ChevronRight, delegate { page.Show("Findings"); }, "Btn");
                all.HorizontalAlignment = HorizontalAlignment.Left;
                sp.Children.Add(all);
            }

            // busiest scopes
            List<GridRow> rows = new List<GridRow>();
            foreach (DhcpScope x in active.Where(s => s.HasStats).OrderByDescending(s => s.Percent).Take(8))
                rows.Add(ScopeRow(x));
            if (rows.Count > 0)
            {
                Border b = SectionPage.Block("Busiest scopes", ADDoctor.Glyph.Dhcp, SectionPage.Table(rows, OpenScope, 0, ScopeCols));
                b.Margin = new Thickness(0, 16, 0, 14);
                sp.Children.Add(b);
            }
        }

        // ============================================================ servers

        void Servers(StackPanel sp)
        {
            List<GridRow> rows = new List<GridRow>();
            foreach (DhcpServerInfo s in d.Servers)
            {
                List<string> fo = s.Failover.Select(f => f.Name + " (" + f.StateText + ")").ToList();
                GridRow r = new GridRow(s.Target, s.Address ?? "", s.Reachable ? "Read" : "Not read: " + s.Error, s.Reachable ? N(s.Scopes.Count) : "-",
                    s.Reachable ? N(s.Scopes.Where(x => x.Active).Sum(x => (long)x.InUse)) : "-", fo.Count == 0 ? (s.Reachable ? "None" : "-") : string.Join(", ", fo.ToArray()),
                    s.OnDc ? "Yes" : "No");
                if (!s.Reachable) r.Sev(Severity.Warning);
                rows.Add(r);
            }
            sp.Children.Add(SectionPage.TableOrNone(rows, null, "No DHCP server is authorized in Active Directory.",
                "DHCP server|*", "Address|120", "Status|1.3*", "Scopes|70", "In use|80", "Failover|*", "On a DC|80"));
        }

        // ============================================================ scopes

        static readonly string[] ScopeCols = { "Scope|120", "Name|*", "Server|*", "Range|1.3*", "State|90", "In use|80", "Free|80", "Used|70", "Failover|*" };

        static GridRow ScopeRow(DhcpScope x)
        {
            GridRow r = new GridRow(x.Id, x.Name ?? "", x.Server.Split('.')[0], x.RangeText, x.Active ? "Active" : "Inactive",
                x.HasStats ? N(x.InUse) : "-", x.HasStats ? N(x.Free) : "-", x.HasStats ? x.Percent + "%" : "-", x.Failover ?? "None").WithTag(x);
            if (!x.Active) r.Dim();
            else if (x.HasStats && x.Percent >= 95) r.Sev(Severity.Critical);
            else if (x.HasStats && x.Percent >= 80) r.Sev(Severity.Warning);
            return r;
        }

        void OpenScope(GridRow r)
        {
            DhcpScope x = r.Tag as DhcpScope;
            if (x == null) return;
            scopeKey = Key(x);
            page.Show("Leases");
        }

        void Scopes(StackPanel sp)
        {
            List<GridRow> rows = new List<GridRow>();
            foreach (DhcpScope x in d.AllScopes) rows.Add(ScopeRow(x));
            DataGrid g = SectionPage.Table(rows, OpenScope, 0, ScopeCols);
            g.SelectionMode = DataGridSelectionMode.Single;
            List<UIElement> bar = new List<UIElement>();
            bar.Add(U.Btn("Show leases", ADDoctor.Glyph.ChevronRight, delegate { GridRow r = g.SelectedItem as GridRow; if (r != null) OpenScope(r); }, "Btn"));
            if (!h.ReadOnly)
            {
                bar.Add(U.Btn("Activate", ADDoctor.Glyph.Power, delegate { SetScope(g, true); }, "Btn"));
                bar.Add(U.Btn("Deactivate", ADDoctor.Glyph.Power, delegate { SetScope(g, false); }, "Btn"));
            }
            bar.Add(ExportFile.Button(g, "DHCP scopes"));
            bar.Add(U.Dim("Double-click a scope to see its leases.", 12));
            sp.Children.Add(SectionPage.Toolbar(bar.ToArray()));
            sp.Children.Add(rows.Count == 0 ? (UIElement)U.Dim(d.Servers.Any(s => s.Reachable) ? "No scopes." : "No DHCP server could be read.", 12.5) : g);
        }

        async void SetScope(DataGrid g, bool enable)
        {
            GridRow r = g.SelectedItem as GridRow;
            DhcpScope x = r == null ? null : r.Tag as DhcpScope;
            if (x == null) { ModernDialog.Alert(h.Win, "Pick a scope", "Select a scope in the table first.", false); return; }
            if (x.Active == enable) { ModernDialog.Alert(h.Win, "Nothing to change", x.Id + " is already " + (enable ? "active." : "inactive."), false); return; }
            string msg = enable
                ? "Activate scope " + Label(x) + "?\n\nThe server starts handing out addresses from " + x.RangeText + " right away."
                : "Deactivate scope " + Label(x) + "?\n\nThe server stops handing out and renewing addresses in this scope. " + N(x.InUse) +
                  " client(s) currently hold a lease and lose their address when it runs out." +
                  (x.Failover != null ? "\n\nThe scope is in failover relationship \u201C" + x.Failover + "\u201D; the change is made on " + x.Server + " only." : "");
            bool ok = await h.RunNetChange(msg, "Scope " + x.Id + (enable ? " activated." : " deactivated."), delegate (AdConnection c) { DhcpService.SetScopeEnabled(c, x, enable); });
            if (ok) { x.State = enable ? (x.State >= 2 ? 2 : 0) : (x.State >= 2 ? 3 : 1); page.Refresh(); }
        }

        // ============================================================ leases and reservations

        FrameworkElement Leases(StackPanel sp, bool reservationsOnly)
        {
            List<DhcpScope> scopes = d.AllScopes.ToList();
            if (scopes.Count == 0) { sp.Children.Add(U.Dim(d.Servers.Any(s => s.Reachable) ? "No scopes." : "No DHCP server could be read. See Not collected.", 12.5)); return null; }
            DhcpScope scope = scopeKey == null ? null : Scope(scopeKey);
            if (scope == null) { scope = scopes.Where(x => x.Active).OrderByDescending(x => x.InUse).FirstOrDefault() ?? scopes[0]; scopeKey = Key(scope); }
            string section = reservationsOnly ? "Reservations" : "Leases";

            Button pick = U.Btn(Label(scope), ADDoctor.Glyph.Dhcp, delegate
            {
                ChooseDialog dlg = new ChooseDialog(h.Win, "Open a scope", "Scopes on the authorized DHCP servers:", scopes.Select(Label).ToList(), scopes.IndexOf(Scope(scopeKey)));
                if (dlg.ShowDialog() != true || dlg.SelectedIndex < 0) return;
                scopeKey = Key(scopes[dlg.SelectedIndex]); leaseFilter = null;
                page.Show(section);
            }, "Btn");
            pick.ToolTip = "Choose another scope";
            TextBox filter = SectionPage.Filter("Filter by address, name or MAC...");
            filter.Text = leaseFilter ?? "";
            Button reloadBtn = U.Btn("Reload", ADDoctor.Glyph.Refresh, delegate { leasesKey = null; page.Show(section); }, "Btn");
            DataGrid grid = reservationsOnly
                ? U.Table("IP address|130", "MAC address|160", "Name|*", "Description|*", "Status|190")
                : U.Table("IP address|130", "Name|*", "MAC address|160", "State|190", "Lease expires|150", "Description|*");
            grid.SelectionMode = DataGridSelectionMode.Single;
            List<UIElement> bar = new List<UIElement> { pick, filter, reloadBtn };
            if (!h.ReadOnly)
            {
                if (reservationsOnly)
                {
                    bar.Add(U.Btn("Add reservation", ADDoctor.Glyph.Add, delegate { AddReservation(Scope(scopeKey), null, null, null, section); }, "AccentBtn"));
                    bar.Add(U.Btn("Remove", ADDoctor.Glyph.Delete, delegate { RemoveReservation(grid, section); }, "Btn"));
                }
                else
                {
                    bar.Add(U.Btn("Reserve this address", ADDoctor.Glyph.Lock, delegate { ReserveLease(grid, section); }, "Btn"));
                    bar.Add(U.Btn("Delete lease", ADDoctor.Glyph.Delete, delegate { DeleteLease(grid, section); }, "Btn"));
                }
            }
            bar.Add(ExportFile.Button(grid, "DHCP " + section.ToLowerInvariant() + " " + scope.Id));
            sp.Children.Add(SectionPage.Toolbar(bar.ToArray()));
            sp.Children.Add(U.M(U.Dim(scope.RangeText + "   ·   " + (scope.Active ? "active" : "inactive") +
                (scope.HasStats ? "   ·   " + N(scope.InUse) + " in use, " + N(scope.Free) + " free (" + scope.Percent + "%)" : "") +
                (scope.Failover != null ? "   ·   failover: " + scope.Failover : ""), 12), 0, 0, 0, 4));
            TextBlock info = U.Dim("", 12);
            info.Margin = new Thickness(0, 0, 0, 8);
            sp.Children.Add(info);

            Action apply = delegate
            {
                if (leases == null) return;
                string f = filter.Text.Trim();
                leaseFilter = f;
                List<GridRow> rows = new List<GridRow>();
                int total = 0;
                if (reservationsOnly)
                {
                    foreach (DhcpReservation r in reservations)
                    {
                        total++;
                        DhcpLease l = leases.FirstOrDefault(x => x.Ip == r.Ip);
                        GridRow row = new GridRow(DhcpApi.Ip(r.Ip), r.Mac, r.Name ?? "", r.Comment ?? "", l != null ? l.StateText : "Reservation").WithTag(r);
                        if (row.Matches(f)) rows.Add(row);
                    }
                }
                else
                {
                    foreach (DhcpLease l in leases)
                    {
                        total++;
                        GridRow row = new GridRow(DhcpApi.Ip(l.Ip), l.Name ?? "", l.Mac, l.StateText, l.ExpiresText, l.Comment ?? "").WithTag(l);
                        if (l.State == 2) row.Sev(Severity.Warning);
                        if (row.Matches(f)) rows.Add(row);
                    }
                }
                grid.ItemsSource = rows;
                info.Text = N(rows.Count) + " of " + N(total) + (reservationsOnly ? " reservation(s)." : " lease(s), reservations included.") +
                    (!reservationsOnly && leases.Count >= DhcpService.LeaseMax ? " Only the first " + N(DhcpService.LeaseMax) + " are read." : "");
            };
            filter.TextChanged += delegate { apply(); };

            string key = scopeKey;
            if (leases != null && leasesKey == key) { apply(); return grid; }

            leases = null;
            info.Text = "Reading scope " + scope.Id + "...";
            int token = ++loadToken;
            AdConnection c = h.Conn;
            string server = scope.Server;
            uint subnet = scope.Subnet;
            h.SetBusy(true, "Reading leases of " + scope.Id + "...");
            Task<Tuple<List<DhcpLease>, List<DhcpReservation>>> t = Task.Run(() =>
            {
                List<DhcpReservation> res;
                List<DhcpLease> l = DhcpService.Leases(server, subnet, out res);
                return Tuple.Create(l, res);
            });
            t.ContinueWith(delegate (Task<Tuple<List<DhcpLease>, List<DhcpReservation>>> done)
            {
                h.SetBusy(false, null);
                if (token != loadToken || c != h.Conn) return;
                if (done.IsFaulted)
                {
                    Exception ex = done.Exception.GetBaseException();
                    info.Text = "Could not read the scope: " + (ex is DhcpException ? ex.Message : AdActions.Friendly(ex));
                    return;
                }
                leases = done.Result.Item1;
                reservations = done.Result.Item2;
                leasesKey = key;
                apply();
                h.SetStatus(N(leases.Count) + " lease(s) read from scope " + DhcpApi.Ip(subnet) + ".");
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return grid;
        }

        async void AddReservation(DhcpScope scope, string ip, string mac, string name, string section)
        {
            if (scope == null) return;
            ReservationDialog dlg = new ReservationDialog(h.Win, scope, ip, mac, name);
            if (dlg.ShowDialog() != true) return;
            string a = dlg.Ip, m = dlg.Mac, n = dlg.ClientName, desc = dlg.Description;
            bool ok = await h.RunNetChange("Reserve " + a + " for " + m + " (" + n + ") in scope " + Label(scope) + "?\n\n" +
                "The device gets this address the next time it renews its lease." + (scope.Failover != null ? "\n\nRemember to replicate the scope to the failover partner." : ""),
                "Reservation added: " + a + " for " + n + ".", delegate (AdConnection c) { DhcpService.AddReservation(c, scope, a, m, n, desc); });
            if (ok) { leasesKey = null; page.Show(section); }
        }

        void ReserveLease(DataGrid grid, string section)
        {
            GridRow row = grid.SelectedItem as GridRow;
            DhcpLease l = row == null ? null : row.Tag as DhcpLease;
            if (l == null) { ModernDialog.Alert(h.Win, "Pick a lease", "Select the lease to turn into a reservation first.", false); return; }
            if (l.Reserved) { ModernDialog.Alert(h.Win, "Already reserved", DhcpApi.Ip(l.Ip) + " is already a reservation.", false); return; }
            string name = l.Name ?? "";
            int dot = name.IndexOf('.');
            AddReservation(Scope(scopeKey), DhcpApi.Ip(l.Ip), l.Mac, dot > 0 ? name.Substring(0, dot) : name, section);
        }

        async void RemoveReservation(DataGrid grid, string section)
        {
            GridRow row = grid.SelectedItem as GridRow;
            DhcpReservation r = row == null ? null : row.Tag as DhcpReservation;
            if (r == null) { ModernDialog.Alert(h.Win, "Pick a reservation", "Select the reservation to remove first.", false); return; }
            DhcpScope scope = Scope(scopeKey);
            bool ok = await h.RunNetChange("Remove the reservation of " + DhcpApi.Ip(r.Ip) + " for " + r.Mac + (string.IsNullOrEmpty(r.Name) ? "" : " (" + r.Name + ")") + "?\n\n" +
                "Any lease the device holds on this address is removed with it, and the device may get a different address when it renews." +
                (scope != null && scope.Failover != null ? "\n\nRemember to replicate the scope to the failover partner." : ""),
                "Reservation removed: " + DhcpApi.Ip(r.Ip) + ".", delegate (AdConnection c) { DhcpService.RemoveReservation(c, r); });
            if (ok) { leasesKey = null; page.Show(section); }
        }

        async void DeleteLease(DataGrid grid, string section)
        {
            GridRow row = grid.SelectedItem as GridRow;
            DhcpLease l = row == null ? null : row.Tag as DhcpLease;
            if (l == null) { ModernDialog.Alert(h.Win, "Pick a lease", "Select the lease to delete first.", false); return; }
            if (l.Reserved) { ModernDialog.Alert(h.Win, "This is a reservation", "To free a reserved address, remove the reservation in Reservations.", false); return; }
            bool ok = await h.RunNetChange("Delete the lease of " + DhcpApi.Ip(l.Ip) + (string.IsNullOrEmpty(l.Name) ? "" : " (" + l.Name + ")") + "?\n\n" +
                "The address goes back to the pool. If the device is still on the network it keeps using the address until it renews, " +
                "so only delete leases of devices that are gone or that hold a wrong address.",
                "Lease deleted: " + DhcpApi.Ip(l.Ip) + ".", delegate (AdConnection c) { DhcpService.DeleteLease(c, l); });
            if (ok) { leasesKey = null; page.Show(section); }
        }

        // ============================================================ failover

        void Failover(StackPanel sp)
        {
            List<GridRow> rows = new List<GridRow>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DhcpServerInfo s in d.Servers)
                foreach (DhcpFailover f in s.Failover)
                {
                    if (!seen.Add(f.Name + "|" + s.Target)) continue;
                    GridRow r = new GridRow(f.Name, s.Target.Split('.')[0], f.Primary, f.Secondary, f.ModeText, f.StateText,
                        TimeSpan.FromSeconds(f.MaxClientLeadSeconds).TotalMinutes.ToString("0", CultureInfo.CurrentCulture) + " min",
                        string.Join(", ", f.Scopes.Select(DhcpApi.Ip).ToArray()));
                    if (!f.Normal) r.Sev(Severity.Critical);
                    rows.Add(r);
                }
            sp.Children.Add(U.M(U.Wrap(U.Dim("Each relationship is listed once per partner, as that server sees it. Both sides should show Normal.", 12.5)), 0, 0, 0, 10));
            sp.Children.Add(SectionPage.TableOrNone(rows, null, "No failover relationships. Scopes are served by one server each.",
                "Relationship|*", "Seen from|110", "Primary|*", "Secondary|*", "Mode|170", "State|170", "MCLT|80", "Scopes|*"));
        }

        // ============================================================ options

        void Options(StackPanel sp)
        {
            sp.Children.Add(U.M(U.Wrap(U.Dim("The options clients get from each scope. Values marked (server) are inherited from the server-level options.", 12.5)), 0, 0, 0, 10));
            List<GridRow> rows = new List<GridRow>();
            foreach (DhcpScope x in d.AllScopes)
            {
                string lease = "-";
                long secs;
                if (x.LeaseSeconds != null && x.LeaseSeconds.Count > 0 && long.TryParse(x.LeaseSeconds[0], out secs))
                {
                    TimeSpan ts = TimeSpan.FromSeconds(secs);
                    lease = secs == 0xFFFFFFFF ? "Unlimited" : ts.TotalDays >= 1 ? ts.TotalDays.ToString("0.#", CultureInfo.CurrentCulture) + " day(s)" : ts.TotalHours.ToString("0.#", CultureInfo.CurrentCulture) + " hour(s)";
                }
                GridRow r = new GridRow(x.Id, x.Name ?? "", x.Server.Split('.')[0],
                    x.Routers == null ? "Not set" : string.Join(", ", x.Routers.ToArray()) + (x.RouterFromServer ? " (server)" : ""),
                    x.DnsServers == null ? "Not set" : string.Join(", ", x.DnsServers.ToArray()) + (x.DnsFromServer ? " (server)" : ""),
                    x.DnsDomain == null ? "Not set" : string.Join(", ", x.DnsDomain.ToArray()), lease).WithTag(x);
                if (x.Active && (x.Routers == null || x.DnsServers == null)) r.Sev(Severity.Warning);
                rows.Add(r);
            }
            sp.Children.Add(SectionPage.TableOrNone(rows, OpenScope, "No scopes.", "Scope|120", "Name|*", "Server|*", "Router (003)|1.2*", "DNS servers (006)|1.4*", "DNS domain (015)|*", "Lease|100"));
        }
    }
}
