// DNS: read the Microsoft DNS servers on the domain controllers over WMI (root\MicrosoftDNS)
// and make a small set of confirmed changes (add / delete a record, scavenge now, clear the cache).
// No RSAT or PowerShell needed. Reading needs DnsAdmins or administrator rights on the DNS server.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Net;

namespace ADDoctor
{
    public class DnsServerInfo
    {
        public string Name;                      // DNS host name of the DC
        public bool Reachable;                   // WMI answered
        public string Error;                     // why it could not be read
        public List<string> Forwarders = new List<string>();
        public int ForwardingTimeout;
        public bool NoRecursion, NoRootHintsFallback;
        public int ScavengingHours;              // 0 = this server never scavenges
        public bool DefaultAging;
        public string Version;
        public int ZoneCount;
    }

    public class DnsZoneInfo
    {
        public string Name, Server;
        public int ZoneType;                     // 0 cache, 1 primary, 2 secondary, 3 stub, 4 conditional forwarder
        public bool DsIntegrated, Reverse, AutoCreated, Paused, Shutdown;
        public int AllowUpdate;                  // 0 none, 1 nonsecure and secure, 2 secure only
        public int SecureSecondaries;            // 0 any server, 1 name servers, 2 listed servers, 3 no transfers
        public bool Aging;
        public int NoRefreshHours, RefreshHours;
        public List<string> MasterServers = new List<string>();
        public int StaleCount = -1;              // A records past the aging window; -1 = not checked
        public List<DnsRecord> StaleSample = new List<DnsRecord>();

        public string TypeText
        {
            get
            {
                switch (ZoneType)
                {
                    case 0: return "Cache";
                    case 1: return "Primary";
                    case 2: return "Secondary";
                    case 3: return "Stub";
                    case 4: return "Conditional forwarder";
                    default: return "Type " + ZoneType;
                }
            }
        }

        public string UpdateText { get { return ZoneType != 1 ? "-" : AllowUpdate == 2 ? "Secure only" : AllowUpdate == 1 ? "Nonsecure and secure" : "None"; } }

        public string TransferText
        {
            get
            {
                if (ZoneType != 1 && ZoneType != 2) return "-";
                switch (SecureSecondaries)
                {
                    case 0: return "To any server";
                    case 1: return "To name servers";
                    case 2: return "To listed servers";
                    default: return "Not allowed";
                }
            }
        }

        public bool IsSystem { get { return Name == "." || Name.StartsWith("..", StringComparison.Ordinal) || Name == "TrustAnchors" || AutoCreated || ZoneType == 0; } }
    }

    public class DnsRecord
    {
        public string Zone, Owner, Type, Data, Server;
        public int Ttl;
        public DateTime? Timestamp;               // null = static record
        public string WmiPath;                    // used to delete the record

        public string ShortName
        {
            get
            {
                string o = (Owner ?? "").TrimEnd('.');
                string z = (Zone ?? "").TrimEnd('.');
                if (o.Equals(z, StringComparison.OrdinalIgnoreCase)) return "(same as zone)";
                if (o.EndsWith("." + z, StringComparison.OrdinalIgnoreCase)) return o.Substring(0, o.Length - z.Length - 1);
                return o;
            }
        }
    }

    /// <summary>One DC locator check: are this DC's SRV and host records in DNS?</summary>
    public class DnsDcCheck
    {
        public string Dc;
        public bool? LdapSrv, KerberosSrv, HostRecord;
    }

    public class DnsData
    {
        public string Domain;
        public DateTime Collected;
        public List<DnsServerInfo> Servers = new List<DnsServerInfo>();
        public List<DnsZoneInfo> Zones = new List<DnsZoneInfo>();   // zones of ZoneServer
        public string ZoneServer;                                    // the server the zone list was read from
        public List<DnsDcCheck> DcChecks = new List<DnsDcCheck>();
        public List<DomainAudit.CollectError> Errors = new List<DomainAudit.CollectError>();
        public List<DomainAudit.Finding> Findings = new List<DomainAudit.Finding>();
    }

    public static class DnsService
    {
        public const string Ns = @"root\MicrosoftDNS";
        static readonly DateTime Epoch = new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public const int StaleSampleMax = 200;

        // ------------------------------------------------------------------ connection

        static bool IsLocal(string host)
        {
            string h = (host ?? "").Split('.')[0];
            return h.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) || h == "localhost" || h == ".";
        }

        public static ManagementScope Scope(AdConnection c, string host)
        {
            ConnectionOptions co = new ConnectionOptions();
            co.Impersonation = ImpersonationLevel.Impersonate;
            co.Authentication = AuthenticationLevel.PacketPrivacy;
            co.EnablePrivileges = true;
            co.Timeout = TimeSpan.FromSeconds(20);
            bool local = IsLocal(host);
            if (!local && c != null && !string.IsNullOrEmpty(c.User)) { co.Username = c.User; co.Password = c.Password; }
            ManagementScope sc = local ? new ManagementScope(@"\\.\" + Ns) : new ManagementScope(@"\\" + host + @"\" + Ns, co);
            sc.Connect();
            return sc;
        }

        static List<ManagementObject> Query(ManagementScope sc, string wql, int max)
        {
            List<ManagementObject> list = new List<ManagementObject>();
            EnumerationOptions eo = new EnumerationOptions();
            eo.Timeout = TimeSpan.FromSeconds(60);
            eo.ReturnImmediately = true;
            eo.Rewindable = false;
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(sc, new ObjectQuery(wql), eo))
                foreach (ManagementObject m in s.Get())
                {
                    list.Add(m);
                    if (max > 0 && list.Count >= max) break;
                }
            return list;
        }

        public static string Wql(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("'", "\\'"); }

        static string S(ManagementBaseObject m, string p) { try { object o = m[p]; return o == null ? null : Convert.ToString(o, CultureInfo.InvariantCulture); } catch { return null; } }
        static int I(ManagementBaseObject m, string p) { try { object o = m[p]; return o == null ? 0 : Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { return 0; } }
        static bool B(ManagementBaseObject m, string p) { try { object o = m[p]; return o != null && Convert.ToBoolean(o, CultureInfo.InvariantCulture); } catch { return false; } }
        static List<string> L(ManagementBaseObject m, string p)
        {
            List<string> r = new List<string>();
            try { string[] a = m[p] as string[]; if (a != null) foreach (string x in a) if (!string.IsNullOrEmpty(x)) r.Add(x); } catch { }
            return r;
        }

        public static DateTime? FromHours(long hours)
        {
            if (hours <= 0) return null;
            try { return Epoch.AddHours(hours); } catch { return null; }
        }

        static long ToHours(DateTime utc) { return (long)(utc - Epoch).TotalHours; }

        // ------------------------------------------------------------------ collection

        /// <summary>Reads every DNS server on the domain controllers. Each step is isolated; failures are listed in Errors.</summary>
        public static DnsData Collect(AdConnection c, Action<string, int> progress, int from, int to)
        {
            if (progress == null) progress = delegate { };
            DnsData d = new DnsData();
            d.Domain = c.DomainDns;
            d.Collected = DateTime.Now;
            List<string> hosts = new List<string>();
            foreach (DcInfo dc in c.Dcs) if (!string.IsNullOrEmpty(dc.Name)) hosts.Add(dc.Name);
            if (hosts.Count == 0 && !string.IsNullOrEmpty(c.ConnectedDc)) hosts.Add(c.ConnectedDc);
            // read the zones from the DC we are connected to, if it runs DNS
            hosts.Sort(delegate (string a, string b)
            {
                bool ca = a.Equals(c.ConnectedDc, StringComparison.OrdinalIgnoreCase), cb = b.Equals(c.ConnectedDc, StringComparison.OrdinalIgnoreCase);
                return ca == cb ? string.Compare(a, b, StringComparison.OrdinalIgnoreCase) : ca ? -1 : 1;
            });

            int step = 0, steps = hosts.Count + 2;
            Dictionary<string, ManagementScope> scopes = new Dictionary<string, ManagementScope>(StringComparer.OrdinalIgnoreCase);
            foreach (string h in hosts)
            {
                progress("DNS server on " + h, from + (to - from) * step++ / steps);
                DnsServerInfo s = new DnsServerInfo();
                s.Name = h;
                d.Servers.Add(s);
                try
                {
                    ManagementScope sc = Scope(c, h);
                    foreach (ManagementObject m in Query(sc, "SELECT * FROM MicrosoftDNS_Server", 1))
                    {
                        s.Forwarders = L(m, "Forwarders");
                        s.ForwardingTimeout = I(m, "ForwardingTimeout");
                        s.NoRecursion = B(m, "NoRecursion");
                        s.NoRootHintsFallback = B(m, "IsSlave");
                        s.ScavengingHours = I(m, "ScavengingInterval");
                        s.DefaultAging = B(m, "DefaultAgingState");
                        long v = 0;
                        try { v = Convert.ToInt64(m["Version"], CultureInfo.InvariantCulture); } catch { }
                        if (v > 0) s.Version = (v & 0xFF) + "." + ((v >> 8) & 0xFF) + " build " + ((v >> 16) & 0xFFFF);
                    }
                    s.Reachable = true;
                    scopes[h] = sc;
                }
                catch (Exception ex)
                {
                    s.Error = Msg(ex);
                    d.Errors.Add(new DomainAudit.CollectError { Check = "DNS server on " + h, Error = s.Error });
                }
            }

            // zones, from the first server that answers
            progress("DNS zones", from + (to - from) * step++ / steps);
            foreach (DnsServerInfo s in d.Servers)
            {
                if (!s.Reachable) continue;
                try
                {
                    ManagementScope sc = scopes[s.Name];
                    List<DnsZoneInfo> zones = ReadZones(sc, s.Name);
                    s.ZoneCount = zones.Count;
                    if (d.ZoneServer == null) { d.Zones = zones; d.ZoneServer = s.Name; }
                }
                catch (Exception ex) { d.Errors.Add(new DomainAudit.CollectError { Check = "DNS zones on " + s.Name, Error = Msg(ex) }); }
            }

            if (d.ZoneServer != null)
            {
                ManagementScope zsc = scopes[d.ZoneServer];

                // stale A records (past the zone's no-refresh + refresh window) in the AD forward zones
                progress("Stale DNS records", from + (to - from) * step++ / steps);
                foreach (DnsZoneInfo z in d.Zones)
                {
                    if (z.ZoneType != 1 || z.Reverse || z.IsSystem) continue;
                    try { ReadStale(zsc, z); }
                    catch (Exception ex) { d.Errors.Add(new DomainAudit.CollectError { Check = "Stale records in " + z.Name, Error = Msg(ex) }); }
                }

                // DC locator records
                string msdcs = "_msdcs." + c.DomainDns;
                DnsZoneInfo msZone = FindZoneFor(d.Zones, "_ldap._tcp.dc." + msdcs);
                List<string> ldap = null, kerb = null;
                if (msZone != null)
                {
                    try
                    {
                        ldap = SrvTargets(zsc, msZone.Name, "_ldap._tcp.dc." + msdcs);
                        kerb = SrvTargets(zsc, msZone.Name, "_kerberos._tcp.dc." + msdcs);
                    }
                    catch (Exception ex) { d.Errors.Add(new DomainAudit.CollectError { Check = "DC locator (SRV) records", Error = Msg(ex) }); }
                }
                else d.Errors.Add(new DomainAudit.CollectError { Check = "DC locator (SRV) records", Error = "No zone for " + msdcs + " was found on " + d.ZoneServer + "." });

                foreach (DcInfo dc in c.Dcs)
                {
                    if (string.IsNullOrEmpty(dc.Name)) continue;
                    DnsDcCheck k = new DnsDcCheck();
                    k.Dc = dc.Name;
                    if (ldap != null) k.LdapSrv = ldap.Contains(dc.Name.ToLowerInvariant().TrimEnd('.'));
                    if (kerb != null) k.KerberosSrv = kerb.Contains(dc.Name.ToLowerInvariant().TrimEnd('.'));
                    DnsZoneInfo hz = FindZoneFor(d.Zones, dc.Name);
                    if (hz != null)
                    {
                        try
                        {
                            k.HostRecord = Query(zsc, "SELECT OwnerName FROM MicrosoftDNS_AType WHERE ContainerName='" + Wql(hz.Name) +
                                "' AND OwnerName='" + Wql(dc.Name.TrimEnd('.')) + "'", 1).Count > 0;
                        }
                        catch (Exception ex) { d.Errors.Add(new DomainAudit.CollectError { Check = "Host record of " + dc.Name, Error = Msg(ex) }); }
                    }
                    d.DcChecks.Add(k);
                }
            }
            progress("DNS checks", to);
            d.Findings = NetChecks.Dns(d, c);
            return d;
        }

        static List<DnsZoneInfo> ReadZones(ManagementScope sc, string server)
        {
            List<DnsZoneInfo> zones = new List<DnsZoneInfo>();
            foreach (ManagementObject m in Query(sc, "SELECT * FROM MicrosoftDNS_Zone", 0))
            {
                DnsZoneInfo z = new DnsZoneInfo();
                z.Server = server;
                z.Name = S(m, "Name");
                z.ZoneType = I(m, "ZoneType");
                z.DsIntegrated = B(m, "DsIntegrated");
                z.Reverse = B(m, "Reverse");
                z.AutoCreated = B(m, "AutoCreated");
                z.Paused = B(m, "Paused");
                z.Shutdown = B(m, "Shutdown");
                z.AllowUpdate = I(m, "AllowUpdate");
                z.SecureSecondaries = I(m, "SecureSecondaries");
                z.Aging = B(m, "Aging");
                z.NoRefreshHours = I(m, "NoRefreshInterval");
                z.RefreshHours = I(m, "RefreshInterval");
                z.MasterServers = L(m, "MasterServers");
                if (!string.IsNullOrEmpty(z.Name)) zones.Add(z);
            }
            zones.Sort(delegate (DnsZoneInfo a, DnsZoneInfo b)
            {
                int r = a.Reverse.CompareTo(b.Reverse);
                return r != 0 ? r : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return zones;
        }

        /// <summary>Hours after which a dynamic record is old enough to be scavenged in this zone (at least 14 days).</summary>
        public static int StaleWindowHours(DnsZoneInfo z)
        {
            int w = z.NoRefreshHours + z.RefreshHours;
            return Math.Max(w, 14 * 24);
        }

        static void ReadStale(ManagementScope sc, DnsZoneInfo z)
        {
            long cutoff = ToHours(DateTime.UtcNow) - StaleWindowHours(z);
            List<ManagementObject> l = Query(sc, "SELECT * FROM MicrosoftDNS_AType WHERE ContainerName='" + Wql(z.Name) +
                "' AND Timestamp > 0 AND Timestamp < " + cutoff.ToString(CultureInfo.InvariantCulture), 5000);
            z.StaleCount = l.Count;
            z.StaleSample.Clear();
            foreach (ManagementObject m in l)
            {
                if (z.StaleSample.Count >= StaleSampleMax) break;
                z.StaleSample.Add(ToRecord(m, z.Name, z.Server));
            }
        }

        static List<string> SrvTargets(ManagementScope sc, string zone, string owner)
        {
            List<string> r = new List<string>();
            foreach (ManagementObject m in Query(sc, "SELECT * FROM MicrosoftDNS_SRVType WHERE ContainerName='" + Wql(zone) + "' AND OwnerName='" + Wql(owner) + "'", 0))
            {
                // RecordData: "priority weight port target."
                string[] p = (S(m, "RecordData") ?? "").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length > 0) r.Add(p[p.Length - 1].TrimEnd('.').ToLowerInvariant());
            }
            return r;
        }

        /// <summary>The zone that holds a name: the longest zone name that is a suffix of it.</summary>
        public static DnsZoneInfo FindZoneFor(List<DnsZoneInfo> zones, string fqdn)
        {
            string n = (fqdn ?? "").TrimEnd('.').ToLowerInvariant();
            DnsZoneInfo best = null;
            foreach (DnsZoneInfo z in zones)
            {
                if (z.ZoneType != 1 && z.ZoneType != 2) continue;
                string zn = z.Name.TrimEnd('.').ToLowerInvariant();
                if ((n == zn || n.EndsWith("." + zn, StringComparison.Ordinal)) && (best == null || zn.Length > best.Name.Length)) best = z;
            }
            return best;
        }

        static DnsRecord ToRecord(ManagementObject m, string zone, string server)
        {
            DnsRecord r = new DnsRecord();
            r.Zone = zone;
            r.Server = server;
            r.Owner = S(m, "OwnerName");
            string cls = m.ClassPath.ClassName ?? "";
            r.Type = cls.StartsWith("MicrosoftDNS_", StringComparison.Ordinal) ? cls.Substring(13) : cls;
            if (r.Type.EndsWith("Type", StringComparison.Ordinal)) r.Type = r.Type.Substring(0, r.Type.Length - 4);
            r.Data = S(m, "RecordData");
            r.Ttl = I(m, "TTL");
            long ts = 0;
            try { ts = Convert.ToInt64(m["Timestamp"], CultureInfo.InvariantCulture); } catch { }
            r.Timestamp = FromHours(ts);
            try { r.WmiPath = m.Path.Path; } catch { }
            return r;
        }

        /// <summary>All records of one zone, up to max.</summary>
        public static List<DnsRecord> Records(AdConnection c, string server, string zone, int max)
        {
            ManagementScope sc = Scope(c, server);
            List<DnsRecord> list = new List<DnsRecord>();
            foreach (ManagementObject m in Query(sc, "SELECT * FROM MicrosoftDNS_ResourceRecord WHERE ContainerName='" + Wql(zone) + "'", max))
                list.Add(ToRecord(m, zone, server));
            list.Sort(delegate (DnsRecord a, DnsRecord b)
            {
                int x = string.Compare(a.ShortName, b.ShortName, StringComparison.OrdinalIgnoreCase);
                return x != 0 ? x : string.Compare(a.Type, b.Type, StringComparison.Ordinal);
            });
            return list;
        }

        // ------------------------------------------------------------------ changes (each one is logged)

        public static readonly string[] AddableTypes = { "A", "AAAA", "CNAME", "PTR", "MX", "TXT" };

        /// <summary>Builds the record text the DNS server parses, e.g. "web.contoso.com IN A 10.0.0.5". Throws on bad input.</summary>
        public static string TextFor(string zone, string name, string type, string data, int ttl)
        {
            zone = (zone ?? "").Trim().TrimEnd('.');
            name = (name ?? "").Trim().TrimEnd('.');
            data = (data ?? "").Trim();
            if (data.Length == 0) throw new ArgumentException("Enter the record data.");
            if (name.IndexOf(' ') >= 0) throw new ArgumentException("A record name cannot contain spaces.");
            string owner = name.Length == 0 || name == "@" ? zone : name.EndsWith("." + zone, StringComparison.OrdinalIgnoreCase) ? name : name + "." + zone;
            IPAddress ip;
            switch (type)
            {
                case "A":
                    if (!IPAddress.TryParse(data, out ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) throw new ArgumentException("Enter an IPv4 address, e.g. 10.0.0.5.");
                    data = ip.ToString();
                    break;
                case "AAAA":
                    if (!IPAddress.TryParse(data, out ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) throw new ArgumentException("Enter an IPv6 address.");
                    data = ip.ToString();
                    break;
                case "CNAME":
                case "PTR":
                    if (data.IndexOf(' ') >= 0) throw new ArgumentException("Enter a single host name, e.g. server01.contoso.com.");
                    data = data.TrimEnd('.') + ".";
                    break;
                case "MX":
                    {
                        string[] p = data.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        int pref;
                        if (p.Length != 2 || !int.TryParse(p[0], out pref)) throw new ArgumentException("Enter the preference and the mail server, e.g. 10 mail.contoso.com.");
                        data = pref + " " + p[1].TrimEnd('.') + ".";
                        break;
                    }
                case "TXT":
                    data = "\"" + data.Replace("\"", "\\\"") + "\"";
                    break;
                default:
                    throw new ArgumentException("Record type " + type + " is not supported here.");
            }
            return owner + (ttl > 0 ? " " + ttl.ToString(CultureInfo.InvariantCulture) : "") + " IN " + type + " " + data;
        }

        public static void AddRecord(AdConnection c, string server, string zone, string text)
        {
            NetLog.Run(c, "DNS add record", server + " " + zone + ": " + text, delegate
            {
                ManagementScope sc = Scope(c, server);
                using (ManagementClass cls = new ManagementClass(sc, new ManagementPath("MicrosoftDNS_ResourceRecord"), null))
                {
                    ManagementBaseObject inp = cls.GetMethodParameters("CreateInstanceFromTextRepresentation");
                    inp["DnsServerName"] = server;
                    inp["ContainerName"] = zone;
                    inp["TextRepresentation"] = text;
                    cls.InvokeMethod("CreateInstanceFromTextRepresentation", inp, null);
                }
            });
        }

        /// <summary>The reverse zone for an IPv4 address, or null.</summary>
        public static DnsZoneInfo ReverseZoneFor(List<DnsZoneInfo> zones, string ipv4, out string ptrOwner)
        {
            ptrOwner = null;
            IPAddress ip;
            if (!IPAddress.TryParse(ipv4 ?? "", out ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
            byte[] b = ip.GetAddressBytes();
            string arpa = b[3] + "." + b[2] + "." + b[1] + "." + b[0] + ".in-addr.arpa";
            DnsZoneInfo z = FindZoneFor(zones, arpa);
            if (z != null && z.ZoneType == 1) { ptrOwner = arpa; return z; }
            return null;
        }

        public static void DeleteRecord(AdConnection c, DnsRecord r)
        {
            NetLog.Run(c, "DNS delete record", r.Server + " " + r.Zone + ": " + r.Owner + " " + r.Type + " " + r.Data, delegate
            {
                if (string.IsNullOrEmpty(r.WmiPath)) throw new InvalidOperationException("The record path is unknown. Reload the zone and try again.");
                ManagementScope sc = Scope(c, r.Server);
                using (ManagementObject m = new ManagementObject(sc, new ManagementPath(r.WmiPath), null))
                    m.Delete();
            });
        }

        public static void StartScavenging(AdConnection c, string server)
        {
            NetLog.Run(c, "DNS scavenge now", server, delegate
            {
                ManagementScope sc = Scope(c, server);
                foreach (ManagementObject m in Query(sc, "SELECT * FROM MicrosoftDNS_Server", 1))
                    m.InvokeMethod("StartScavenging", null);
            });
        }

        public static void ClearCache(AdConnection c, string server)
        {
            NetLog.Run(c, "DNS clear cache", server, delegate
            {
                ManagementScope sc = Scope(c, server);
                foreach (ManagementObject m in Query(sc, "SELECT * FROM MicrosoftDNS_Cache", 1))
                    m.InvokeMethod("ClearCache", null);
            });
        }

        public static string Msg(Exception ex)
        {
            ManagementException me = ex as ManagementException;
            if (me != null)
            {
                if (me.ErrorCode == ManagementStatus.InvalidNamespace) return "The DNS Server role is not installed (no root\\MicrosoftDNS namespace).";
                if (me.ErrorCode == ManagementStatus.AccessDenied) return "Access denied. Reading DNS needs DnsAdmins or administrator rights on the server.";
            }
            UnauthorizedAccessException ua = ex as UnauthorizedAccessException;
            if (ua != null) return "Access denied. Reading DNS needs DnsAdmins or administrator rights on the server.";
            System.Runtime.InteropServices.COMException ce = ex as System.Runtime.InteropServices.COMException;
            if (ce != null && (uint)ce.ErrorCode == 0x800706BA) return "The server did not answer over RPC/WMI (offline, or blocked by a firewall).";
            return AdActions.Friendly(ex);
        }
    }

    /// <summary>Writes DNS and DHCP changes to the same action log as the directory changes.</summary>
    public static class NetLog
    {
        public static void Run(AdConnection c, string action, string target, Action body)
        {
            try
            {
                body();
                AdActions.LogLine(c, action, target, "OK");
            }
            catch (Exception ex)
            {
                string msg = ex is DhcpException ? ex.Message : DnsService.Msg(ex);
                AdActions.LogLine(c, action, target, "FAILED: " + msg);
                throw new InvalidOperationException(msg, ex);
            }
        }
    }
}
