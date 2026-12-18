// Findings for DNS and DHCP, in the same shape and severities as the rest of the Health check.
using System;
using System.Collections.Generic;
using System.Linq;

namespace ADDoctor
{
    public static class NetChecks
    {
        public const string DnsCategory = "DNS", DhcpCategory = "DHCP";

        static void Add(List<DomainAudit.Finding> f, string id, string sev, string cat, string title, string detail, string rec, IEnumerable<string> affected)
        {
            f.Add(new DomainAudit.Finding
            {
                Id = id, Severity = sev, Category = cat, Title = title, Detail = detail, Recommendation = rec,
                Affected = (affected ?? new string[0]).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList()
            });
        }

        static readonly Dictionary<string, int> Order = new Dictionary<string, int> { { "Critical", 0 }, { "High", 1 }, { "Medium", 2 }, { "Low", 3 } };
        static List<DomainAudit.Finding> Sorted(List<DomainAudit.Finding> f) { return f.OrderBy(x => Order[x.Severity]).ToList(); }

        // ================================================================== DNS

        public static List<DomainAudit.Finding> Dns(DnsData d, AdConnection c)
        {
            List<DomainAudit.Finding> F = new List<DomainAudit.Finding>();
            string C = DnsCategory;
            List<DnsServerInfo> up = d.Servers.Where(s => s.Reachable).ToList();
            List<DnsZoneInfo> zones = d.Zones.Where(z => !z.IsSystem).ToList();
            List<DnsZoneInfo> primary = zones.Where(z => z.ZoneType == 1).ToList();

            // DC locator records
            List<string> noSrv = d.DcChecks.Where(k => k.LdapSrv == false || k.KerberosSrv == false).Select(k => k.Dc).ToList();
            if (noSrv.Count > 0)
                Add(F, "DNS-DC-LOCATOR", "High", C, "Domain controller locator records missing", "Clients find domain controllers through the _ldap and _kerberos SRV records in _msdcs. " +
                    noSrv.Count + " DC(s) are missing from them, so clients may not find them.",
                    "On each affected DC, restart the Netlogon service (or run nltest /dsregdns) and check the System log for Netlogon event 5774 or 5781.", noSrv);
            List<string> noHost = d.DcChecks.Where(k => k.HostRecord == false).Select(k => k.Dc).ToList();
            if (noHost.Count > 0)
                Add(F, "DNS-DC-HOST", "High", C, "Domain controllers without a host (A) record", "These DCs have no A record in their DNS zone, so other DCs and clients cannot reach them by name.",
                    "Run ipconfig /registerdns on each DC and make sure its network adapter registers in DNS.", noHost);

            // dynamic updates
            List<string> nonsecure = primary.Where(z => z.AllowUpdate == 1).Select(z => z.Name).ToList();
            if (nonsecure.Count > 0)
                Add(F, "DNS-NONSECURE-UPDATES", "High", C, "Zones accept nonsecure dynamic updates", "Any device on the network can create or overwrite records in these zones, for example to redirect traffic to itself.",
                    "Set dynamic updates to Secure only on each zone (zones must be AD-integrated).", nonsecure);

            // zone transfers
            List<string> anyXfer = zones.Where(z => z.ZoneType == 1 && z.SecureSecondaries == 0).Select(z => z.Name).ToList();
            if (anyXfer.Count > 0)
                Add(F, "DNS-ZONE-TRANSFER", "High", C, "Zone transfers allowed to any server", "Anyone can download the whole zone, which maps every host on the network.",
                    "In the zone's Zone Transfers tab, allow transfers only to listed servers or turn them off (AD-integrated zones replicate through AD and do not need them).", anyXfer);

            // file-backed zones on DCs
            List<string> fileZones = primary.Where(z => !z.DsIntegrated && !z.Reverse).Select(z => z.Name).ToList();
            if (fileZones.Count > 0)
                Add(F, "DNS-FILE-ZONES", "Low", C, "Primary zones not stored in Active Directory", "File-backed zones live on one server only and cannot use secure dynamic updates.",
                    "Convert the zones to AD-integrated (Store the zone in Active Directory) unless they are deliberately file-based.", fileZones);

            // scavenging
            List<DnsZoneInfo> dynamicZones = primary.Where(z => z.DsIntegrated && z.AllowUpdate != 0).ToList();
            List<string> scavengers = up.Where(s => s.ScavengingHours > 0).Select(s => s.Name).ToList();
            int stale = primary.Where(z => z.StaleCount > 0).Sum(z => z.StaleCount);
            if (up.Count > 0 && scavengers.Count == 0 && dynamicZones.Count > 0)
                Add(F, "DNS-SCAVENGING", "Medium", C, "No DNS server scavenges stale records", "Scavenging is off on every DNS server, so records left by retired or re-addressed machines are never removed." +
                    (stale > 0 ? " " + stale + " A record(s) are already past the aging window." : ""),
                    "Turn on scavenging on one DNS server (Server Properties, Advanced, Enable automatic scavenging) with aging on the dynamic zones; 7 + 7 days is the usual setting.", up.Select(s => s.Name));
            List<string> noAging = dynamicZones.Where(z => !z.Aging).Select(z => z.Name).ToList();
            if (noAging.Count > 0)
                Add(F, "DNS-AGING", "Low", C, "Dynamic zones without aging", "Records in these zones never age, so even with scavenging on they are never cleaned up.",
                    "Enable aging on the zone (Zone Properties, General, Aging) with no-refresh and refresh intervals of 7 days.", noAging);
            if (stale > 0 && scavengers.Count > 0)
                Add(F, "DNS-STALE-RECORDS", "Low", C, stale + " stale A record(s)", "These dynamic records have not been refreshed for longer than the zone's aging window. Old records can send users to the wrong machine.",
                    "Check that scavenging runs (DNS event 2501), or delete records that are no longer needed from the Records section.",
                    primary.Where(z => z.StaleCount > 0).Select(z => z.Name + " (" + z.StaleCount + ")"));

            // forwarders
            List<DnsServerInfo> withFwd = up.Where(s => s.Forwarders.Count > 0).ToList();
            if (withFwd.Count > 0)
            {
                Func<DnsServerInfo, string> key = s => string.Join(",", s.Forwarders.Select(x => x.Trim()).OrderBy(x => x).ToArray());
                if (up.Select(key).Distinct().Count() > 1)
                    Add(F, "DNS-FORWARDERS-DIFFER", "Low", C, "DNS servers use different forwarders", "Name resolution for the internet may behave differently depending on which DC a client uses.",
                        "Use the same forwarders on every DNS server, or document why they differ.", up.Select(s => s.Name + ": " + (s.Forwarders.Count == 0 ? "root hints" : string.Join(", ", s.Forwarders.ToArray()))));
            }
            List<string> singleFwd = withFwd.Where(s => s.Forwarders.Count == 1 && s.NoRootHintsFallback).Select(s => s.Name).ToList();
            if (singleFwd.Count > 0)
                Add(F, "DNS-SINGLE-FORWARDER", "Medium", C, "One forwarder and no fallback to root hints", "If that forwarder stops answering, these servers cannot resolve internet names at all.",
                    "Add a second forwarder, or allow the server to use root hints when forwarders are unavailable.", singleFwd);

            // reverse lookup
            if (primary.Count > 0 && !zones.Any(z => z.Reverse && (z.ZoneType == 1 || z.ZoneType == 2)))
                Add(F, "DNS-NO-REVERSE", "Low", C, "No reverse lookup zones", "Without reverse zones, IP addresses cannot be resolved back to names, which some applications and logs rely on.",
                    "Create AD-integrated reverse lookup zones for the subnets in use.", new string[0]);

            // zones that are paused or shut down
            List<string> down = zones.Where(z => z.Paused || z.Shutdown).Select(z => z.Name).ToList();
            if (down.Count > 0)
                Add(F, "DNS-ZONE-DOWN", "High", C, "Zones paused or shut down", "These zones do not answer queries.", "Resume or reload the zones, and check the DNS Server event log for load errors.", down);

            return Sorted(F);
        }

        // ================================================================== DHCP

        public static List<DomainAudit.Finding> Dhcp(DhcpData d)
        {
            List<DomainAudit.Finding> F = new List<DomainAudit.Finding>();
            string C = DhcpCategory;
            List<DhcpServerInfo> up = d.Servers.Where(s => s.Reachable).ToList();
            List<DhcpScope> active = up.SelectMany(s => s.Scopes).Where(x => x.Active).ToList();

            List<string> unreachable = d.Servers.Where(s => !s.Reachable && s.Error != null && !s.Error.Contains("access denied")).Select(s => s.Target).ToList();
            if (unreachable.Count > 0)
                Add(F, "DHCP-UNREACHABLE", "Medium", C, "Authorized DHCP servers not answering", "These servers are authorized in Active Directory but did not answer. They may be retired, or the DHCP service may be down.",
                    "Start the DHCP Server service, or unauthorize servers that were retired (DHCP console, Manage authorized servers).", unreachable);

            List<DhcpScope> full = active.Where(x => x.HasStats && x.Percent >= 95).ToList();
            if (full.Count > 0)
                Add(F, "DHCP-SCOPE-FULL", "High", C, "Scopes almost out of addresses", full.Count + " active scope(s) are at least 95% used. New devices will not get an address.",
                    "Extend the range, shorten the lease duration, or delete stale leases.", full.Select(x => x.Id + " " + (x.Name ?? "") + " (" + x.Percent + "%)"));
            List<DhcpScope> high = active.Where(x => x.HasStats && x.Percent >= 80 && x.Percent < 95).ToList();
            if (high.Count > 0)
                Add(F, "DHCP-SCOPE-HIGH", "Medium", C, "Scopes over 80% used", "These scopes are filling up.", "Plan more addresses or a shorter lease duration before they run out.",
                    high.Select(x => x.Id + " " + (x.Name ?? "") + " (" + x.Percent + "%)"));

            List<DhcpFailover> badFo = up.SelectMany(s => s.Failover).Where(f => !f.Normal).GroupBy(f => f.Name).Select(g => g.First()).ToList();
            if (badFo.Count > 0)
                Add(F, "DHCP-FAILOVER-STATE", "High", C, "DHCP failover not in normal state", "A failover relationship that is not Normal means the partners are not keeping each other in sync.",
                    "Check the network between the partners and the DHCP Server event log; once fixed, replicate the relationship.", badFo.Select(f => f.Name + " (" + f.StateText + ")"));

            if (active.Count > 0)
            {
                List<DhcpScope> noFo = active.Where(x => x.Failover == null).ToList();
                if (up.Count == 1)
                    Add(F, "DHCP-SINGLE-SERVER", "Medium", C, "Only one DHCP server", "If " + up[0].Target + " fails, devices stop getting addresses when their leases run out.",
                        "Add a second DHCP server and configure DHCP failover (hot standby or load balance) for the scopes.", new[] { up[0].Target });
                else if (noFo.Count > 0)
                    Add(F, "DHCP-NO-FAILOVER", "Medium", C, "Scopes without failover", "These scopes are served by one server only.", "Add the scopes to a DHCP failover relationship.",
                        noFo.Select(x => x.Id + " " + (x.Name ?? "") + " on " + x.Server));
            }

            List<DhcpScope> noRouter = active.Where(x => x.Routers == null || x.Routers.Count == 0).ToList();
            if (noRouter.Count > 0)
                Add(F, "DHCP-NO-ROUTER", "Medium", C, "Scopes without a default gateway", "Clients in these scopes get no router (option 003), so they cannot leave their subnet.",
                    "Set option 003 Router on each scope.", noRouter.Select(x => x.Id + " " + (x.Name ?? "")));

            if (d.DcAddresses.Count > 0)
            {
                List<DhcpScope> oddDns = active.Where(x => x.DnsServers != null && x.DnsServers.Count > 0 && x.DnsServers.Any(ip => !d.DcAddresses.Contains(ip))).ToList();
                if (oddDns.Count > 0)
                    Add(F, "DHCP-DNS-NOT-DC", "Low", C, "Scopes hand out DNS servers that are not domain controllers", "Domain-joined clients need DNS servers that hold the AD zones. Public or other resolvers break logon and Group Policy.",
                        "Set option 006 to your AD DNS servers, unless the scope is for guests or devices that never join the domain.",
                        oddDns.Select(x => x.Id + " " + (x.Name ?? "") + ": " + string.Join(", ", x.DnsServers.ToArray())));
                List<DhcpScope> noDns = active.Where(x => x.DnsServers == null || x.DnsServers.Count == 0).ToList();
                if (noDns.Count > 0)
                    Add(F, "DHCP-NO-DNS", "Medium", C, "Scopes without DNS servers", "Clients in these scopes get no DNS server (option 006).",
                        "Set option 006 DNS Servers on the scope or the server.", noDns.Select(x => x.Id + " " + (x.Name ?? "")));
            }

            List<string> onDc = up.Where(s => s.OnDc).Select(s => s.Target).ToList();
            if (onDc.Count > 0)
                Add(F, "DHCP-ON-DC", "Low", C, "DHCP runs on a domain controller", "On a DC, DHCP registers client records with the DC's own computer account unless DNS update credentials are set, which lets clients hijack each other's records.",
                    "Set DNS dynamic update credentials (IPv4 Properties, Advanced, Credentials) to a dedicated low-privilege account, or move DHCP off the DC.", onDc);

            List<DhcpScope> inactive = up.SelectMany(s => s.Scopes).Where(x => !x.Active).ToList();
            if (inactive.Count > 0)
                Add(F, "DHCP-INACTIVE-SCOPES", "Low", C, inactive.Count + " inactive scope(s)", "Inactive scopes hand out no addresses. They are often left over from old networks.",
                    "Delete scopes that are no longer needed, or activate them if they should be serving clients.", inactive.Select(x => x.Id + " " + (x.Name ?? "") + " on " + x.Server));

            return Sorted(F);
        }
    }
}
