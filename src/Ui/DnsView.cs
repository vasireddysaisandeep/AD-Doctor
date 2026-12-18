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
    /// The DNS page: servers, zones, records, scavenging and forwarders of the DNS servers on the domain controllers,
    /// the DNS findings, and a few confirmed changes (add or delete a record, scavenge now, clear the cache).
    /// </summary>
    public class DnsView
    {
        static readonly string[] Sections = { "Overview", "Findings", "Servers", "Zones", "Records", "Scavenging", "Forwarders", "Not collected" };

        readonly DnsData d;
        readonly INetHost h;
        readonly Action reload;          // collect everything again
        readonly SectionPage page;

        // state of the Records section, kept while the page is open
        static string recZone, recServer, recFilter;
        List<DnsRecord> records;
        string recordsKey;
        int loadToken;

        public FrameworkElement Root { get { return page.Root; } }

        public DnsView(DnsData data, INetHost host, Action reload, string section)
        {
            d = data;
            h = host;
            this.reload = reload;
            if (recServer != d.ZoneServer) { recServer = d.ZoneServer; records = null; }
            if (recZone != null && !d.Zones.Any(z => z.Name == recZone)) recZone = null;

            List<SectionDef> defs = new List<SectionDef>();
            foreach (string s in Sections)
            {
                int n = 0; string worst = null;
                if (s == "Findings") { n = d.Findings.Count; worst = SectionPage.Worst(d.Findings); }
                else if (s == "Not collected") { n = d.Errors.Count; worst = "warn"; }
                else if (s == "Zones") n = d.Zones.Count(z => !z.IsSystem && z.ZoneType != 4);
                else if (s == "Servers") n = d.Servers.Count;
                defs.Add(new SectionDef(s, Glyph(s), n, worst));
            }
            StackPanel btns = U.Row(U.Btn("Refresh", ADDoctor.Glyph.Refresh, reload, "Btn"));
            page = new SectionPage("DNS", d.Domain + "   ·   read " + SectionPage.Ago(d.Collected) + (d.ZoneServer != null ? "   ·   zones from " + d.ZoneServer : ""),
                btns, defs, "dns-sections", Build);
            page.Show(Array.IndexOf(Sections, section ?? "") >= 0 ? section : "Overview");
        }

        public string Current { get { return page.Current; } }

        static string Glyph(string s)
        {
            switch (s)
            {
                case "Overview": return ADDoctor.Glyph.Dashboard;
                case "Findings": return ADDoctor.Glyph.Warning;
                case "Servers": return ADDoctor.Glyph.Server;
                case "Zones": return ADDoctor.Glyph.Dns;
                case "Records": return ADDoctor.Glyph.List;
                case "Scavenging": return ADDoctor.Glyph.Clock;
                case "Forwarders": return ADDoctor.Glyph.ChevronRight;
                default: return ADDoctor.Glyph.Info;
            }
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        FrameworkElement Build(string section, StackPanel sp)
        {
            switch (section)
            {
                case "Overview": Overview(sp); return null;
                case "Findings": SectionPage.Findings(sp, d.Findings, h.OpenItem, "No DNS findings. Every DNS check that could run passed."); return null;
                case "Servers": Servers(sp); return null;
                case "Zones": Zones(sp); return null;
                case "Records": return Records(sp);
                case "Scavenging": Scavenging(sp); return null;
                case "Forwarders": Forwarders(sp); return null;
                default:
                    SectionPage.NotCollected(sp, d.Errors, "Reading DNS needs DnsAdmins (or administrator) rights on the DNS servers, and WMI/RPC open to them.");
                    return null;
            }
        }

        // ============================================================ overview

        void Overview(StackPanel sp)
        {
            int up = d.Servers.Count(s => s.Reachable);
            if (d.Servers.Count > 0 && up == 0)
                sp.Children.Add(U.Banner("No DNS server could be read. AD Doctor reads DNS over WMI, which needs DnsAdmins or administrator rights on the domain controllers. " +
                    "See Not collected for the reasons.", ADDoctor.Glyph.Warning, "WarnBg", "WarnFg"));
            else if (d.Errors.Count > 0)
            {
                Border b = U.Banner(d.Errors.Count + " part(s) could not be read. See Not collected.", ADDoctor.Glyph.Warning, "WarnBg", "WarnFg");
                SectionPage.Hand(b);
                b.MouseLeftButtonUp += delegate { page.Show("Not collected"); };
                sp.Children.Add(b);
            }

            List<DnsZoneInfo> zones = d.Zones.Where(z => !z.IsSystem).ToList();
            int stale = zones.Where(z => z.StaleCount > 0).Sum(z => z.StaleCount);
            int scav = d.Servers.Count(s => s.ScavengingHours > 0);
            string worst = SectionPage.Worst(d.Findings);
            WrapPanel tiles = new WrapPanel();
            tiles.Children.Add(DashboardView.Tile(ADDoctor.Glyph.Server, up + " / " + d.Servers.Count, "DNS servers read", up < d.Servers.Count ? (d.Servers.Count - up) + " not read" : "all read",
                up < d.Servers.Count ? (Severity?)Severity.Warning : Severity.OK, delegate { page.Show("Servers"); }));
            tiles.Children.Add(DashboardView.Tile(ADDoctor.Glyph.Dns, N(zones.Count(z => z.ZoneType != 4)), "Zones", N(zones.Count(z => z.ZoneType == 4)) + " conditional forwarders", null, delegate { page.Show("Zones"); }));
            tiles.Children.Add(DashboardView.Tile(ADDoctor.Glyph.Warning, N(d.Findings.Count), "Findings", worst == null ? "nothing to fix" : "impact: " + worst.ToLowerInvariant(),
                SectionPage.TileSev(worst), delegate { page.Show("Findings"); }));
            tiles.Children.Add(DashboardView.Tile(ADDoctor.Glyph.Clock, N(stale), "Stale A records", scav == 0 ? "no server scavenges" : scav + " server(s) scavenge",
                stale > 0 ? (Severity?)Severity.Warning : Severity.OK, delegate { page.Show("Scavenging"); }));
            sp.Children.Add(tiles);

            List<DomainAudit.Finding> top = d.Findings.Where(f => f.Severity == "Critical" || f.Severity == "High").Take(5).ToList();
            sp.Children.Add(U.M(U.Text(top.Count > 0 ? "Fix first" : "No critical or high DNS findings", 16, FontWeights.SemiBold, "Text"), 0, 14, 0, 10));
            foreach (DomainAudit.Finding f in top) sp.Children.Add(AuditView.FindingCard(f, h.OpenItem));
            if (d.Findings.Count > top.Count)
            {
                Button all = U.Btn("Show all " + N(d.Findings.Count) + " DNS findings", ADDoctor.Glyph.ChevronRight, delegate { page.Show("Findings"); }, "Btn");
                all.HorizontalAlignment = HorizontalAlignment.Left;
                sp.Children.Add(all);
            }

            if (d.DcChecks.Count > 0)
            {
                List<GridRow> rows = new List<GridRow>();
                foreach (DnsDcCheck k in d.DcChecks)
                {
                    GridRow r = new GridRow(k.Dc, YesNo(k.HostRecord), YesNo(k.LdapSrv), YesNo(k.KerberosSrv)).WithTag(k.Dc);
                    if (k.HostRecord == false || k.LdapSrv == false || k.KerberosSrv == false) r.Sev(Severity.Critical);
                    rows.Add(r);
                }
                Border b = SectionPage.Block("Domain controllers in DNS", ADDoctor.Glyph.Server,
                    SectionPage.Table(rows, OpenDc, 300, "Domain controller|*", "Host (A) record|140", "LDAP SRV record|140", "Kerberos SRV record|150"));
                b.Margin = new Thickness(0, 16, 0, 14);
                sp.Children.Add(b);
            }
        }

        static string YesNo(bool? b) { return !b.HasValue ? "Not checked" : b.Value ? "Registered" : "Missing"; }

        void OpenDc(GridRow r)
        {
            string n = r.Tag as string;
            if (!string.IsNullOrEmpty(n)) h.OpenItem("sam", n.Split('.')[0] + "$");
        }

        // ============================================================ servers

        DataGrid serverGrid;

        void Servers(StackPanel sp)
        {
            List<GridRow> rows = new List<GridRow>();
            foreach (DnsServerInfo s in d.Servers)
            {
                GridRow r = new GridRow(s.Name, s.Reachable ? "Read" : "Not read: " + s.Error,
                    !s.Reachable ? "-" : s.Forwarders.Count == 0 ? "None (root hints)" : string.Join(", ", s.Forwarders.ToArray()),
                    !s.Reachable ? "-" : s.NoRecursion ? "Off" : "On",
                    !s.Reachable ? "-" : s.ScavengingHours > 0 ? "Every " + Hours(s.ScavengingHours) : "Off",
                    !s.Reachable ? "-" : N(s.ZoneCount), s.Version ?? "").WithTag(s);
                if (!s.Reachable) r.Sev(Severity.Warning);
                rows.Add(r);
            }
            serverGrid = SectionPage.Table(rows, null, 360, "DNS server|*", "Status|1.2*", "Forwarders|*", "Recursion|90", "Scavenging|130", "Zones|70", "Version|120");
            serverGrid.SelectionMode = DataGridSelectionMode.Single;
            if (rows.Count > 0) serverGrid.SelectedIndex = 0;
            if (!h.ReadOnly)
                sp.Children.Add(SectionPage.Toolbar(
                    U.Btn("Scavenge now", ADDoctor.Glyph.Delete, ScavengeNow, "Btn"),
                    U.Btn("Clear cache", ADDoctor.Glyph.Refresh, ClearCache, "Btn"),
                    U.Dim("Select a server, then pick an action. You are asked to confirm first.", 12)));
            sp.Children.Add(rows.Count == 0 ? (UIElement)U.Dim("No domain controllers were found.", 12.5) : serverGrid);
        }

        static string Hours(int hours) { return hours % 24 == 0 ? (hours / 24) + " day(s)" : hours + " hour(s)"; }

        DnsServerInfo SelectedServer()
        {
            GridRow r = serverGrid == null ? null : serverGrid.SelectedItem as GridRow;
            DnsServerInfo s = r == null ? null : r.Tag as DnsServerInfo;
            if (s == null) { ModernDialog.Alert(h.Win, "Pick a server", "Select a DNS server in the table first.", false); return null; }
            if (!s.Reachable) { ModernDialog.Alert(h.Win, "Server not read", s.Name + " could not be read, so no changes can be made there.", true); return null; }
            return s;
        }

        async void ScavengeNow()
        {
            DnsServerInfo s = SelectedServer();
            if (s == null) return;
            string warn = s.ScavengingHours == 0 && !d.Zones.Any(z => z.Aging)
                ? "\n\nNo zone has aging turned on, so nothing will be removed." : "";
            await h.RunNetChange("Start scavenging on " + s.Name + " now?\n\nThe server deletes every record in zones with aging on whose timestamp is older " +
                "than the zone's no-refresh plus refresh interval. Deleted records come back only when their owner registers again." + warn,
                "Scavenging started on " + s.Name + ". Check DNS event 2501 for the result.", delegate (AdConnection c) { DnsService.StartScavenging(c, s.Name); });
        }

        async void ClearCache()
        {
            DnsServerInfo s = SelectedServer();
            if (s == null) return;
            await h.RunNetChange("Clear the DNS server cache on " + s.Name + "?\n\nCached answers for external names are dropped and looked up again. Zone data is not touched.",
                "DNS cache cleared on " + s.Name + ".", delegate (AdConnection c) { DnsService.ClearCache(c, s.Name); });
        }

        // ============================================================ zones

        void Zones(StackPanel sp)
        {
            if (d.ZoneServer == null) { sp.Children.Add(U.Dim("No zone list could be read. See Not collected.", 12.5)); return; }
            List<GridRow> rows = new List<GridRow>();
            foreach (DnsZoneInfo z in d.Zones)
            {
                if (z.IsSystem || z.ZoneType == 4) continue;
                GridRow r = new GridRow(z.Name, z.TypeText + (z.Reverse ? ", reverse" : ""), z.DsIntegrated ? "Active Directory" : "File",
                    z.UpdateText, z.TransferText, z.ZoneType != 1 ? "-" : z.Aging ? "On (" + Hours(z.NoRefreshHours) + " + " + Hours(z.RefreshHours) + ")" : "Off",
                    z.StaleCount < 0 ? "-" : N(z.StaleCount), z.Paused || z.Shutdown ? "Paused / down" : "Running").WithTag(z);
                if (z.AllowUpdate == 1 && z.ZoneType == 1 || z.SecureSecondaries == 0 && z.ZoneType == 1 || z.Paused || z.Shutdown) r.Sev(Severity.Critical);
                rows.Add(r);
            }
            sp.Children.Add(U.M(U.Dim("Zones on " + d.ZoneServer + ". Double-click a zone to see its records.", 12.5), 0, 0, 0, 10));
            sp.Children.Add(SectionPage.TableOrNone(rows, delegate (GridRow r)
            {
                DnsZoneInfo z = r.Tag as DnsZoneInfo;
                if (z == null) return;
                recZone = z.Name; recFilter = null;
                page.Show("Records");
            }, "No zones.", "Zone|*", "Type|150", "Stored in|120", "Dynamic updates|150", "Zone transfers|140", "Aging|150", "Stale A|80", "State|100"));
        }

        // ============================================================ records

        FrameworkElement Records(StackPanel sp)
        {
            List<DnsZoneInfo> zones = d.Zones.Where(z => !z.IsSystem && (z.ZoneType == 1 || z.ZoneType == 2)).ToList();
            if (zones.Count == 0 || recServer == null) { sp.Children.Add(U.Dim("No zones could be read. See Not collected.", 12.5)); return null; }
            if (recZone == null || !zones.Any(z => z.Name == recZone))
            {
                DnsZoneInfo main = zones.FirstOrDefault(z => z.Name.Equals(d.Domain, StringComparison.OrdinalIgnoreCase)) ?? zones[0];
                recZone = main.Name;
            }
            DnsZoneInfo zone = zones.First(z => z.Name == recZone);

            Button pick = U.Btn(recZone, ADDoctor.Glyph.Dns, delegate
            {
                List<string> labels = zones.Select(z => z.Name + (z.Reverse ? "   (reverse)" : "") + (z.ZoneType == 2 ? "   (secondary)" : "")).ToList();
                ChooseDialog dlg = new ChooseDialog(h.Win, "Open a zone", "Zones on " + recServer + ":", labels, zones.FindIndex(z => z.Name == recZone));
                if (dlg.ShowDialog() != true || dlg.SelectedIndex < 0) return;
                recZone = zones[dlg.SelectedIndex].Name; recFilter = null;
                page.Show("Records");
            }, "Btn");
            pick.ToolTip = "Choose another zone";
            TextBox filter = SectionPage.Filter("Filter by name, type or data...");
            filter.Text = recFilter ?? "";
            Button reloadBtn = U.Btn("Reload", ADDoctor.Glyph.Refresh, delegate { recordsKey = null; page.Show("Records"); }, "Btn");
            Button add = null, del = null;
            DataGrid grid = U.Table("Name|1.2*", "Type|80", "Data|1.6*", "TTL|80", "Timestamp|150");
            grid.SelectionMode = DataGridSelectionMode.Single;
            if (!h.ReadOnly && zone.ZoneType == 1)
            {
                add = U.Btn("Add record", ADDoctor.Glyph.Add, delegate { AddRecord(zone); }, "AccentBtn");
                del = U.Btn("Delete", ADDoctor.Glyph.Delete, delegate { DeleteRecord(grid, zone); }, "Btn");
            }
            sp.Children.Add(SectionPage.Toolbar(pick, filter, reloadBtn, add, del));
            TextBlock info = U.Dim("", 12);
            info.Margin = new Thickness(0, 0, 0, 8);
            sp.Children.Add(info);
            if (zone.ZoneType == 2) sp.Children.Add(U.Banner("This is a secondary zone, a read-only copy. Change records on its primary server.", ADDoctor.Glyph.Info, "Surface2", "TextDim"));

            Action apply = delegate
            {
                if (records == null) return;
                string f = filter.Text.Trim();
                recFilter = f;
                List<GridRow> rows = new List<GridRow>();
                foreach (DnsRecord r in records)
                {
                    GridRow row = new GridRow(r.ShortName, r.Type, r.Data, r.Ttl.ToString(CultureInfo.CurrentCulture),
                        r.Timestamp.HasValue ? r.Timestamp.Value.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture) : "Static").WithTag(r);
                    if (row.Matches(f)) rows.Add(row);
                }
                grid.ItemsSource = rows;
                info.Text = N(rows.Count) + " of " + N(records.Count) + " record(s) in " + recZone + " on " + recServer +
                    (records.Count >= RecordMax ? ". Only the first " + N(RecordMax) + " are read; filter to narrow down." : ".");
            };
            filter.TextChanged += delegate { apply(); };

            string key = recServer + "|" + recZone;
            if (records != null && recordsKey == key) { apply(); return grid; }

            records = null;
            info.Text = "Reading records of " + recZone + "...";
            int token = ++loadToken;
            AdConnection c = h.Conn;
            string server = recServer, zn = recZone;
            h.SetBusy(true, "Reading DNS records of " + zn + "...");
            Task<List<DnsRecord>> t = Task.Run(() => DnsService.Records(c, server, zn, RecordMax));
            t.ContinueWith(delegate (Task<List<DnsRecord>> done)
            {
                h.SetBusy(false, null);
                if (token != loadToken || c != h.Conn) return;
                if (done.IsFaulted)
                {
                    info.Text = "Could not read the records: " + DnsService.Msg(done.Exception.GetBaseException());
                    return;
                }
                records = done.Result;
                recordsKey = key;
                apply();
                h.SetStatus(N(records.Count) + " DNS record(s) read from " + zn + ".");
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return grid;
        }

        const int RecordMax = 10000;

        async void AddRecord(DnsZoneInfo zone)
        {
            AddRecordDialog dlg = new AddRecordDialog(h.Win, zone.Name, zone.Reverse);
            if (dlg.ShowDialog() != true) return;
            string text = dlg.RecordText;
            string ptrText = null, ptrZone = null;
            if (dlg.AlsoPtr)
            {
                string owner;
                DnsZoneInfo rz = DnsService.ReverseZoneFor(d.Zones, dlg.RecordData, out owner);
                if (rz != null)
                {
                    string host = dlg.RecordName.Length == 0 || dlg.RecordName == "@" ? zone.Name : dlg.RecordName.TrimEnd('.') + "." + zone.Name;
                    if (dlg.RecordName.EndsWith("." + zone.Name, StringComparison.OrdinalIgnoreCase)) host = dlg.RecordName.TrimEnd('.');
                    ptrZone = rz.Name;
                    ptrText = owner + " IN PTR " + host + ".";
                }
            }
            string server = recServer, zn = zone.Name;
            string confirm = "Add this record on " + server + "?\n\n" + text +
                (ptrText != null ? "\n\nand in " + ptrZone + ":\n" + ptrText : dlg.AlsoPtr ? "\n\nNo reverse zone holds this address, so no PTR record is created." : "");
            bool ok = await h.RunNetChange(confirm, "Record added to " + zn + ".", delegate (AdConnection c)
            {
                DnsService.AddRecord(c, server, zn, text);
                if (ptrText != null) DnsService.AddRecord(c, server, ptrZone, ptrText);
            });
            if (ok) { recordsKey = null; page.Show("Records"); }
        }

        async void DeleteRecord(DataGrid grid, DnsZoneInfo zone)
        {
            GridRow row = grid.SelectedItem as GridRow;
            DnsRecord r = row == null ? null : row.Tag as DnsRecord;
            if (r == null) { ModernDialog.Alert(h.Win, "Pick a record", "Select the record to delete first.", false); return; }
            bool apex = r.ShortName == "(same as zone)";
            if (r.Type == "SOA" || (r.Type == "NS" && apex))
            {
                ModernDialog.Alert(h.Win, "Not allowed here", "The zone's " + r.Type + " record is part of the zone itself and cannot be deleted from AD Doctor.", true);
                return;
            }
            string owner = (r.Owner ?? "").TrimEnd('.');
            bool dcName = h.Conn != null && h.Conn.Dcs.Any(x => string.Equals((x.Name ?? "").TrimEnd('.'), owner, StringComparison.OrdinalIgnoreCase));
            string warn = owner.StartsWith("_", StringComparison.Ordinal) || owner.IndexOf("._msdcs.", StringComparison.OrdinalIgnoreCase) >= 0 || owner.StartsWith("_msdcs.", StringComparison.OrdinalIgnoreCase)
                ? "\n\nWarning: this is a service locator record. Clients use these to find domain controllers and other services."
                : dcName ? "\n\nWarning: this is the host record of a domain controller." : "";
            string what = r.Owner + "   " + r.Type + "   " + r.Data;
            bool ok = await h.RunNetChange("Delete this record from " + zone.Name + " on " + r.Server + "?\n\n" + what + warn +
                "\n\nIn an AD-integrated zone the deletion replicates to every DNS server.", "Record deleted: " + what,
                delegate (AdConnection c) { DnsService.DeleteRecord(c, r); });
            if (ok) { recordsKey = null; page.Show("Records"); }
        }

        // ============================================================ scavenging

        void Scavenging(StackPanel sp)
        {
            sp.Children.Add(U.M(U.Wrap(U.Dim("Scavenging removes dynamic records that were not refreshed for longer than the zone's no-refresh plus refresh interval. " +
                "It needs aging on the zone and scavenging on at least one server. Static records are never scavenged.", 12.5)), 0, 0, 0, 12));
            List<GridRow> srv = new List<GridRow>();
            foreach (DnsServerInfo s in d.Servers)
                srv.Add(new GridRow(s.Name, !s.Reachable ? "Not read" : s.ScavengingHours > 0 ? "On, every " + Hours(s.ScavengingHours) : "Off",
                    !s.Reachable ? "-" : s.DefaultAging ? "On" : "Off"));
            sp.Children.Add(SectionPage.Block("Servers", ADDoctor.Glyph.Server, SectionPage.TableOrNone(srv, null, "No servers.", "DNS server|*", "Scavenging|200", "Aging for new zones|170")));

            List<GridRow> zr = new List<GridRow>();
            foreach (DnsZoneInfo z in d.Zones)
            {
                if (z.ZoneType != 1 || z.IsSystem) continue;
                GridRow r = new GridRow(z.Name, z.AllowUpdate == 0 ? "Static only" : z.Aging ? "On" : "Off", Hours(z.NoRefreshHours), Hours(z.RefreshHours),
                    z.StaleCount < 0 ? "-" : N(z.StaleCount));
                if (z.AllowUpdate != 0 && !z.Aging) r.Sev(Severity.Warning);
                zr.Add(r);
            }
            sp.Children.Add(SectionPage.Block("Zone aging", ADDoctor.Glyph.Dns, SectionPage.TableOrNone(zr, null, "No primary zones.", "Zone|*", "Aging|110", "No-refresh|110", "Refresh|110", "Stale A records|130")));

            List<GridRow> st = new List<GridRow>();
            foreach (DnsZoneInfo z in d.Zones)
                foreach (DnsRecord r in z.StaleSample)
                    st.Add(new GridRow(r.ShortName, z.Name, r.Data, r.Timestamp.HasValue ? r.Timestamp.Value.ToLocalTime().ToString("dd MMM yyyy", CultureInfo.CurrentCulture) : "").WithTag(r));
            FrameworkElement stTable = SectionPage.TableOrNone(st, delegate (GridRow row)
            {
                DnsRecord r = row.Tag as DnsRecord;
                if (r == null) return;
                recZone = r.Zone; recFilter = r.ShortName;
                page.Show("Records");
            }, "No stale A records were found.", "Name|*", "Zone|*", "Address|140", "Last refreshed|130");
            StackPanel box = new StackPanel();
            box.Children.Add(stTable);
            if (st.Count > 0)
                box.Children.Add(U.M(U.Dim("Up to " + DnsService.StaleSampleMax + " per zone. Double-click a record to open it in Records, where it can be deleted.", 12), 0, 6, 0, 0));
            sp.Children.Add(SectionPage.Block("Stale A records", ADDoctor.Glyph.Clock, box));
        }

        // ============================================================ forwarders

        void Forwarders(StackPanel sp)
        {
            List<GridRow> rows = new List<GridRow>();
            foreach (DnsServerInfo s in d.Servers)
                rows.Add(new GridRow(s.Name, !s.Reachable ? "Not read" : s.Forwarders.Count == 0 ? "None, uses root hints" : string.Join(", ", s.Forwarders.ToArray()),
                    !s.Reachable || s.Forwarders.Count == 0 ? "-" : s.ForwardingTimeout + " s",
                    !s.Reachable || s.Forwarders.Count == 0 ? "-" : s.NoRootHintsFallback ? "No" : "Yes"));
            sp.Children.Add(SectionPage.Block("Forwarders", ADDoctor.Glyph.Server, SectionPage.TableOrNone(rows, null, "No servers.",
                "DNS server|*", "Forwarders|1.5*", "Timeout|90", "Falls back to root hints|180")));

            List<GridRow> cf = new List<GridRow>();
            foreach (DnsZoneInfo z in d.Zones)
                if (z.ZoneType == 4) cf.Add(new GridRow(z.Name, string.Join(", ", z.MasterServers.ToArray()), z.DsIntegrated ? "Active Directory" : "This server only"));
            sp.Children.Add(SectionPage.Block("Conditional forwarders", ADDoctor.Glyph.ChevronRight, SectionPage.TableOrNone(cf, null, "None.",
                "Domain|*", "Forwards to|1.5*", "Stored in|150")));
        }
    }
}
