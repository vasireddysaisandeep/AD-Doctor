// DHCP: finds the DHCP servers authorized in Active Directory and reads their scopes, usage,
// options, reservations and failover through the DHCP Server Management API.
using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.Net;

namespace ADDoctor
{
    public class DhcpScope
    {
        public string Server;
        public uint Subnet, Mask;
        public string Name, Comment;
        public int State;                                   // 0 active, 1 inactive, 2/3 the same inside a superscope
        public List<uint[]> Ranges = new List<uint[]>(), Exclusions = new List<uint[]>();
        public uint InUse, Free, Pending;
        public bool HasStats;
        public string Failover;                             // relationship name, or null
        public List<string> Routers, DnsServers, DnsDomain, LeaseSeconds;   // effective values; null = not set anywhere
        public bool DnsFromServer, RouterFromServer;        // inherited from the server-level options

        public bool Active { get { return State == 0 || State == 2; } }
        public string Id { get { return DhcpApi.Ip(Subnet); } }
        public int Percent { get { long t = (long)InUse + Free; return t == 0 ? 0 : (int)Math.Round(100.0 * InUse / t); } }
        public string RangeText
        {
            get
            {
                List<string> p = new List<string>();
                foreach (uint[] r in Ranges) p.Add(DhcpApi.Ip(r[0]) + " - " + DhcpApi.Ip(r[1]));
                return string.Join(", ", p.ToArray());
            }
        }
        public bool Contains(uint ip) { return (ip & Mask) == Subnet; }
    }

    public class DhcpLease
    {
        public string Server, Mac, Name, Comment;
        public uint Subnet, Ip;
        public DateTime? Expires;                           // null = reservation not in use; MaxValue = never
        public int State, ClientType;
        public bool Reserved;

        public string StateText
        {
            get
            {
                if (Reserved) return Expires.HasValue ? "Reservation (active)" : "Reservation (inactive)";
                switch (State) { case 0: return "Offered"; case 1: return "Active"; case 2: return "Declined"; default: return "Expired"; }
            }
        }

        public string ExpiresText
        {
            get
            {
                if (!Expires.HasValue) return "-";
                if (Expires.Value == DateTime.MaxValue) return "Never";
                return Expires.Value.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture);
            }
        }
    }

    public class DhcpReservation
    {
        public string Server, Mac, Name, Comment;
        public uint Subnet, Ip;
        public byte[] ClientUid;
    }

    public class DhcpFailover
    {
        public string Server, Name, Primary, Secondary;
        public uint PrimaryIp, SecondaryIp;
        public int Mode, ServerType, State;
        public uint MaxClientLeadSeconds;
        public byte Percentage;
        public List<uint> Scopes = new List<uint>();

        public string ModeText { get { return Mode == 0 ? "Load balance " + Percentage + "%" : "Hot standby, " + Percentage + "% reserved"; } }
        public bool Normal { get { return State == 3; } }
        public string StateText
        {
            get
            {
                string[] s = { "No state", "Init", "Startup", "Normal", "Communication interrupted", "Partner down", "Potential conflict",
                               "Conflict done", "Resolution interrupted", "Recover", "Recover wait", "Recover done", "Paused", "Shutdown" };
                return State >= 0 && State < s.Length ? s[State] : "State " + State;
            }
        }
    }

    public class DhcpServerInfo
    {
        public string Name, Address;
        public bool Reachable, OnDc;
        public string Error;
        public List<DhcpScope> Scopes = new List<DhcpScope>();
        public List<DhcpFailover> Failover = new List<DhcpFailover>();
        public List<string> DnsServers, Routers, DnsDomain;     // server-level options

        /// <summary>The name to call the API with: host name if known, else the IP.</summary>
        public string Target { get { return string.IsNullOrEmpty(Name) ? Address : Name; } }
    }

    public class DhcpData
    {
        public string Domain;
        public DateTime Collected;
        public List<DhcpServerInfo> Servers = new List<DhcpServerInfo>();
        public List<string> DcAddresses = new List<string>();      // IPv4 addresses of the DCs, used for the DNS option check
        public List<DomainAudit.CollectError> Errors = new List<DomainAudit.CollectError>();
        public List<DomainAudit.Finding> Findings = new List<DomainAudit.Finding>();

        public IEnumerable<DhcpScope> AllScopes
        {
            get { foreach (DhcpServerInfo s in Servers) foreach (DhcpScope x in s.Scopes) yield return x; }
        }
    }

    public static class DhcpService
    {
        public const int LeaseMax = 20000;

        /// <summary>The DHCP servers authorized in the forest (CN=NetServices in the configuration partition).</summary>
        public static List<DhcpServerInfo> Authorized(AdConnection c)
        {
            Dictionary<string, DhcpServerInfo> map = new Dictionary<string, DhcpServerInfo>(StringComparer.OrdinalIgnoreCase);
            string baseDn = "CN=NetServices,CN=Services," + c.ConfigDn;
            List<AdRow> rows = c.Search(baseDn, "(objectClass=dHCPClass)", new string[] { "cn", "dhcpServers" }, SearchScope.OneLevel, 0);
            foreach (AdRow r in rows)
            {
                string cn = r.Str("cn");
                if (string.Equals(cn, "DhcpRoot", StringComparison.OrdinalIgnoreCase))
                {
                    // "i10.0.0.5$rcn=dhcp01.contoso.com$f0x00000000$sdhcp01.contoso.com$..." per authorized server
                    foreach (object o in r.GetAll("dhcpServers"))
                    {
                        string v = Convert.ToString(o, CultureInfo.InvariantCulture) ?? "";
                        string ip = null, name = null;
                        foreach (string part in v.Split('$'))
                        {
                            if (part.StartsWith("i", StringComparison.Ordinal) && ip == null) ip = part.Substring(1);
                            else if (part.StartsWith("rcn=", StringComparison.OrdinalIgnoreCase)) name = part.Substring(4);
                        }
                        string key = name ?? ip;
                        if (string.IsNullOrEmpty(key)) continue;
                        DhcpServerInfo s;
                        if (!map.TryGetValue(key, out s)) { s = new DhcpServerInfo { Name = name }; map[key] = s; }
                        if (string.IsNullOrEmpty(s.Address)) s.Address = ip;
                    }
                }
                else if (!string.IsNullOrEmpty(cn) && cn.Contains(".") && !map.ContainsKey(cn))
                    map[cn] = new DhcpServerInfo { Name = cn };
            }
            List<DhcpServerInfo> list = new List<DhcpServerInfo>(map.Values);
            list.Sort(delegate (DhcpServerInfo a, DhcpServerInfo b) { return string.Compare(a.Target, b.Target, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        static string Msg(Exception ex) { return ex is DhcpException ? ex.Message : AdActions.Friendly(ex); }

        public static DhcpData Collect(AdConnection c, Action<string, int> progress, int from, int to)
        {
            if (progress == null) progress = delegate { };
            DhcpData d = new DhcpData();
            d.Domain = c.DomainDns;
            d.Collected = DateTime.Now;
            progress("Authorized DHCP servers", from);
            try { d.Servers = Authorized(c); }
            catch (Exception ex) { d.Errors.Add(new DomainAudit.CollectError { Check = "Authorized DHCP servers", Error = Msg(ex) }); }

            HashSet<string> dcNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DcInfo dc in c.Dcs)
            {
                if (string.IsNullOrEmpty(dc.Name)) continue;
                dcNames.Add(dc.Name); dcNames.Add(dc.Name.Split('.')[0]);
                try
                {
                    foreach (IPAddress a in Dns.GetHostAddresses(dc.Name))
                        if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) { d.DcAddresses.Add(a.ToString()); dcNames.Add(a.ToString()); }
                }
                catch { }
            }

            int i = 0;
            foreach (DhcpServerInfo s in d.Servers)
            {
                progress("DHCP server " + s.Target, from + (to - from) * i++ / Math.Max(1, d.Servers.Count));
                s.OnDc = (s.Name != null && (dcNames.Contains(s.Name) || dcNames.Contains(s.Name.Split('.')[0]))) || (s.Address != null && dcNames.Contains(s.Address));
                ReadServer(s, d.Errors);
            }
            progress("DHCP checks", to);
            d.Findings = NetChecks.Dhcp(d);
            return d;
        }

        /// <summary>Reads one server's scopes, statistics, options and failover. Re-used by Refresh on the DHCP page.</summary>
        public static void ReadServer(DhcpServerInfo s, List<DomainAudit.CollectError> errors)
        {
            string t = s.Target;
            s.Scopes = new List<DhcpScope>();
            s.Failover = new List<DhcpFailover>();
            List<uint> subnets;
            try { subnets = DhcpApi.Subnets(t); s.Reachable = true; s.Error = null; }
            catch (DllNotFoundException) { s.Error = "dhcpsapi.dll is not available on this PC."; errors.Add(new DomainAudit.CollectError { Check = "DHCP server " + t, Error = s.Error }); return; }
            catch (Exception ex) { s.Reachable = false; s.Error = Msg(ex); errors.Add(new DomainAudit.CollectError { Check = "DHCP server " + t, Error = s.Error }); return; }

            Dictionary<uint, uint[]> stats = null;
            try { stats = DhcpApi.ScopeStats(t); }
            catch (Exception ex) { errors.Add(new DomainAudit.CollectError { Check = "Scope statistics on " + t, Error = Msg(ex) }); }

            try { s.Failover = DhcpApi.Failover(t); }
            catch (Exception ex) { errors.Add(new DomainAudit.CollectError { Check = "Failover on " + t, Error = Msg(ex) }); }

            try
            {
                s.Routers = DhcpApi.Option(t, 0, 3);
                s.DnsServers = DhcpApi.Option(t, 0, 6);
                s.DnsDomain = DhcpApi.Option(t, 0, 15);
            }
            catch (Exception ex) { errors.Add(new DomainAudit.CollectError { Check = "Server options on " + t, Error = Msg(ex) }); }

            foreach (uint sub in subnets)
            {
                DhcpScope x = new DhcpScope();
                x.Server = t;
                x.Subnet = sub;
                try
                {
                    DhcpApi.SubnetInfo(t, x);
                    DhcpApi.Ranges(t, x);
                }
                catch (Exception ex) { errors.Add(new DomainAudit.CollectError { Check = "Scope " + DhcpApi.Ip(sub) + " on " + t, Error = Msg(ex) }); }
                uint[] st;
                if (stats != null && stats.TryGetValue(sub, out st)) { x.InUse = st[0]; x.Free = st[1]; x.Pending = st[2]; x.HasStats = true; }
                foreach (DhcpFailover f in s.Failover) if (f.Scopes.Contains(sub)) { x.Failover = f.Name; break; }
                try
                {
                    x.Routers = DhcpApi.Option(t, sub, 3);
                    x.DnsServers = DhcpApi.Option(t, sub, 6);
                    x.DnsDomain = DhcpApi.Option(t, sub, 15);
                    x.LeaseSeconds = DhcpApi.Option(t, sub, 51);
                    if (x.Routers == null && s.Routers != null) { x.Routers = s.Routers; x.RouterFromServer = true; }
                    if (x.DnsServers == null && s.DnsServers != null) { x.DnsServers = s.DnsServers; x.DnsFromServer = true; }
                    if (x.DnsDomain == null) x.DnsDomain = s.DnsDomain;
                }
                catch (Exception ex) { errors.Add(new DomainAudit.CollectError { Check = "Options of scope " + DhcpApi.Ip(sub) + " on " + t, Error = Msg(ex) }); }
                s.Scopes.Add(x);
            }
            s.Scopes.Sort(delegate (DhcpScope a, DhcpScope b) { return a.Subnet.CompareTo(b.Subnet); });
        }

        /// <summary>Leases and reservations of one scope, merged: reservations are flagged, and inactive ones are listed too.</summary>
        public static List<DhcpLease> Leases(string server, uint subnet, out List<DhcpReservation> reservations)
        {
            List<DhcpLease> leases = DhcpApi.Leases(server, subnet, LeaseMax);
            reservations = DhcpApi.Reservations(server, subnet);
            Dictionary<uint, DhcpLease> byIp = new Dictionary<uint, DhcpLease>();
            foreach (DhcpLease l in leases) byIp[l.Ip] = l;
            foreach (DhcpReservation r in reservations)
            {
                DhcpLease l;
                if (byIp.TryGetValue(r.Ip, out l))
                {
                    l.Reserved = true;
                    r.Name = l.Name; r.Comment = l.Comment;
                }
                else
                {
                    l = new DhcpLease { Server = server, Subnet = subnet, Ip = r.Ip, Mac = r.Mac, Reserved = true };
                    leases.Add(l);
                }
            }
            leases.Sort(delegate (DhcpLease a, DhcpLease b) { return a.Ip.CompareTo(b.Ip); });
            return leases;
        }

        // ------------------------------------------------------------------ changes (each one is logged)

        public static void SetScopeEnabled(AdConnection c, DhcpScope s, bool enabled)
        {
            NetLog.Run(c, enabled ? "DHCP activate scope" : "DHCP deactivate scope", s.Server + " " + s.Id + " " + (s.Name ?? ""),
                delegate { DhcpApi.SetScopeEnabled(s.Server, s.Subnet, enabled); });
        }

        public static void AddReservation(AdConnection c, DhcpScope s, string ip, string mac, string name, string comment)
        {
            uint a = DhcpApi.ParseIp(ip);
            byte[] m = DhcpApi.ParseMac(mac);
            if (!s.Contains(a)) throw new ArgumentException(ip + " is not inside scope " + s.Id + ".");
            NetLog.Run(c, "DHCP add reservation", s.Server + " " + s.Id + ": " + DhcpApi.Ip(a) + " " + DhcpApi.Mac(m) + " " + (name ?? ""),
                delegate { DhcpApi.AddReservation(s.Server, s.Subnet, a, m, name, comment); });
        }

        public static void RemoveReservation(AdConnection c, DhcpReservation r)
        {
            NetLog.Run(c, "DHCP remove reservation", r.Server + " " + DhcpApi.Ip(r.Subnet) + ": " + DhcpApi.Ip(r.Ip) + " " + r.Mac,
                delegate { DhcpApi.RemoveReservation(r.Server, r.Subnet, r.Ip, r.ClientUid); });
        }

        public static void DeleteLease(AdConnection c, DhcpLease l)
        {
            NetLog.Run(c, "DHCP delete lease", l.Server + " " + DhcpApi.Ip(l.Subnet) + ": " + DhcpApi.Ip(l.Ip) + " " + l.Mac + " " + (l.Name ?? ""),
                delegate { DhcpApi.DeleteLease(l.Server, l.Ip); });
        }
    }
}
