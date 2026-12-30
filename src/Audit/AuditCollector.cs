// Audit collector. Read-only: LDAP (System.DirectoryServices), WMI (System.Management)
// and SYSVOL file reads. No PowerShell, RSAT or WinRM required. Every check is isolated: a failure is
// recorded in AuditData.Errors and the audit continues.
using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.DirectoryServices.ActiveDirectory;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Xml;

namespace ADDoctor.DomainAudit
{
    // One LDAP result, copied out so it survives disposal of the searcher.
    class Rec
    {
        readonly Dictionary<string, object[]> p = new Dictionary<string, object[]>(StringComparer.OrdinalIgnoreCase);
        public string Path;
        public Rec(SearchResult r)
        {
            Path = r.Path;
            foreach (string name in r.Properties.PropertyNames)
            {
                var c = r.Properties[name]; var a = new object[c.Count]; c.CopyTo(a, 0); p[name] = a;
            }
        }
        public object One(string n) { object[] a; return p.TryGetValue(n, out a) && a.Length > 0 ? a[0] : null; }
        public int Count(string n) { object[] a; return p.TryGetValue(n, out a) ? a.Length : 0; }
        public string Str(string n) { var o = One(n); return o == null ? null : Convert.ToString(o); }
        public string[] Strs(string n) { object[] a; return p.TryGetValue(n, out a) ? a.Select(x => Convert.ToString(x)).ToArray() : new string[0]; }
        public long Long(string n) { var o = One(n); if (o == null) return 0; try { return Convert.ToInt64(o); } catch { return 0; } }
        public int Int(string n) { return (int)Long(n); }
        public bool Has(string n) { return One(n) != null; }
        public DateTime? Time(string n)
        {
            var o = One(n);
            if (o is DateTime) { var dt = (DateTime)o; return dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime(); }
            if (o is long) { long v = (long)o; if (v <= 0 || v == long.MaxValue) return null; try { return DateTime.FromFileTimeUtc(v); } catch { return null; } }
            return null;
        }
    }

    // Opens an SMB session with explicit credentials, so UNC paths on that share work for this process.
    static class NetShare
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        class NETRESOURCE { public int dwScope = 0, dwType = 1, dwDisplayType = 0, dwUsage = 0; public string lpLocalName = null, lpRemoteName = null, lpComment = null, lpProvider = null; }
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetAddConnection2([In] NETRESOURCE resource, string password, string user, int flags);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetCancelConnection2(string name, int flags, bool force);
        public static void Connect(string unc, string user, string password)
        {
            int rc = WNetAddConnection2(new NETRESOURCE { lpRemoteName = unc }, password, user, 0);
            if (rc != 0) throw new System.ComponentModel.Win32Exception(rc);
        }
        public static void Disconnect(string unc) { try { WNetCancelConnection2(unc, 0, false); } catch { } }
    }

    public class Collector
    {
        const int UF_ACCOUNTDISABLE = 0x2, UF_PASSWD_NOTREQD = 0x20, UF_ENCRYPTED_TEXT_PWD_ALLOWED = 0x80,
            UF_DONT_EXPIRE_PASSWD = 0x10000, UF_TRUSTED_FOR_DELEGATION = 0x80000, UF_DONT_REQ_PREAUTH = 0x400000;
        public static readonly Regex Unsupported = new Regex(@"Windows (XP|Vista|7|8|8\.1)( |$)|Windows 10( |$)(?!.*LTSC)|Windows Server (2000|2003|2008|2012)", RegexOptions.IgnoreCase);

        readonly AuditOptions o;
        readonly Action<string, int> progress;   // message, percent
        readonly AuditData R = new AuditData();
        string server, domainDN, configDN, schemaDN, rootDomainDN, domainDns, rootDns;
        SecurityIdentifier domainSid, rootSid;
        Domain domain; Forest forest;
        Dictionary<string, int> siteDcCounts;   // DCs per site across the whole forest; null if that lookup failed
        readonly DateTime now = DateTime.UtcNow;

        public Collector(AuditOptions options, Action<string, int> progress) { o = options; this.progress = progress ?? ((m, p) => { }); }

        public static bool IsElevated()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
        }

        bool HasCreds { get { return !string.IsNullOrEmpty(o.Username); } }

        static DirectoryContext Context(DirectoryContextType type, string server, string user, string password)
        {
            return string.IsNullOrEmpty(user) ? new DirectoryContext(type, server) : new DirectoryContext(type, server, user, password);
        }

        // server: empty = this computer's domain; otherwise a domain name or one domain controller (name or IP).
        // user/password: empty = the logged-on user.
        static Domain OpenDomain(string server, string user, string password)
        {
            if (string.IsNullOrEmpty(server))
            {
                if (!string.IsNullOrEmpty(user)) throw new ArgumentException("Enter the domain or a domain controller to use with these credentials.");
                return Domain.GetComputerDomain();
            }
            try { return Domain.GetDomain(Context(DirectoryContextType.Domain, server, user, password)); }
            catch (ActiveDirectoryObjectNotFoundException) { }   // not a domain name: try it as a domain controller
            return Domain.GetDomain(Context(DirectoryContextType.DirectoryServer, server, user, password));
        }

        void Step(string msg, int pct) { progress(msg, pct); }
        void Err(string check, Exception ex)
        {
            var m = ex.InnerException != null ? ex.Message + " (" + ex.InnerException.Message + ")" : ex.Message;
            R.Errors.Add(new CollectError { Check = check, Error = m.Trim() });
            progress("  ! " + check + ": " + m.Trim(), -1);
        }
        T Try<T>(string check, Func<T> f, T def) { try { return f(); } catch (Exception ex) { Err(check, ex); return def; } }
        void Do(string check, Action a) { try { a(); } catch (Exception ex) { Err(check, ex); } }

        DirectoryEntry Entry(string dn, string srv = null)
        {
            string path = "LDAP://" + (srv ?? server) + "/" + dn;
            return HasCreds ? new DirectoryEntry(path, o.Username, o.Password, AuthenticationTypes.Secure | AuthenticationTypes.Signing | AuthenticationTypes.Sealing)
                            : new DirectoryEntry(path);
        }
        static bool Resolves(string host) { try { return Dns.GetHostAddresses(host).Length > 0; } catch { return false; } }
        List<Rec> Search(string baseDn, string filter, string[] props, SearchScope scope = SearchScope.Subtree, string srv = null)
        {
            var list = new List<Rec>();
            using (var root = Entry(baseDn, srv))
            using (var s = new DirectorySearcher(root, filter, props, scope))
            {
                s.PageSize = 1000; s.ServerTimeLimit = TimeSpan.FromMinutes(5); s.ClientTimeout = TimeSpan.FromMinutes(10);
                using (var res = s.FindAll()) foreach (SearchResult r in res) list.Add(new Rec(r));
            }
            return list;
        }
        Rec Base(string dn, params string[] props) { return Search(dn, "(objectClass=*)", props, SearchScope.Base).FirstOrDefault(); }
        static string DnsFromDn(string dn) { return string.Join(".", Regex.Matches(dn, @"DC=([^,]+)", RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Groups[1].Value)); }
        static string Short(string host) { return host == null ? null : host.Split('.')[0]; }
        static readonly Dictionary<int, string> Levels = new Dictionary<int, string> { { 0, "Windows2000" }, { 1, "Windows2003Interim" }, { 2, "Windows2003" }, { 3, "Windows2008" }, { 4, "Windows2008R2" }, { 5, "Windows2012" }, { 6, "Windows2012R2" }, { 7, "Windows2016" }, { 10, "Windows2025" } };
        static string Level(int v, string suffix) { string s; return (Levels.TryGetValue(v, out s) ? s : "Level" + v) + suffix; }

        // ================================================================== main
        public AuditData Run()
        {
            Step("Connecting to the domain", 2);
            domain = OpenDomain(o.Server, o.Username, o.Password);
            forest = domain.Forest;
            server = Try("PDC lookup", () => domain.PdcRoleOwner.Name, domain.Name);
            // From a PC outside the domain the PDC's name may not resolve; keep talking to the server we were given.
            if (!string.IsNullOrEmpty(o.Server) && !Resolves(server)) server = o.Server;
            using (var rootDse = Entry("RootDSE"))
            {
                domainDN = Convert.ToString(rootDse.Properties["defaultNamingContext"].Value);
                configDN = Convert.ToString(rootDse.Properties["configurationNamingContext"].Value);
                schemaDN = Convert.ToString(rootDse.Properties["schemaNamingContext"].Value);
                rootDomainDN = Convert.ToString(rootDse.Properties["rootDomainNamingContext"].Value);
            }
            domainDns = domain.Name; rootDns = forest.Name;

            Step("Reading domain and forest", 6);
            CollectDomain();
            Step("Checking domain controllers", 12);
            var dcObjs = CollectDCs();
            Step("Checking replication", 30);
            CollectReplication(dcObjs);
            Step("Checking privileged groups", 38);
            var privSams = CollectPrivileged();
            Step("Checking user accounts", 50);
            CollectUsers(privSams);
            Step("Checking computer accounts", 60);
            CollectComputers();
            Step("Checking Group Policy and SYSVOL", 70);
            R.GPO = Try<GpoInfo>("Group Policy", CollectGpo, null);
            Step("Checking security settings", 82);
            CollectSecurity();
            Step("Checking sites and subnets", 88);
            Do("Sites", CollectSites);
            Step("Checking trusts", 93);
            Do("Trusts", CollectTrusts);
            Step("Collection complete", 96);
            return R;
        }

        // ================================================================== domain
        void CollectDomain()
        {
            var d = Base(domainDN, "objectSid", "ms-DS-MachineAccountQuota", "msDS-Behavior-Version", "minPwdLength", "maxPwdAge", "pwdHistoryLength", "pwdProperties", "lockoutThreshold");
            domainSid = new SecurityIdentifier((byte[])d.One("objectSid"), 0);
            rootSid = rootDomainDN.Equals(domainDN, StringComparison.OrdinalIgnoreCase) ? domainSid
                : Try("Forest root SID", () => new SecurityIdentifier((byte[])Base(rootDomainDN, "objectSid").One("objectSid"), 0), domainSid);
            var parts = Search("CN=Partitions," + configDN, "(objectClass=crossRef)", new[] { "nCName", "nETBIOSName", "msDS-Behavior-Version" }, SearchScope.Subtree);
            var me = parts.FirstOrDefault(p => domainDN.Equals(p.Str("nCName"), StringComparison.OrdinalIgnoreCase));
            var partsRoot = Try("Forest functional level", () => Base("CN=Partitions," + configDN, "msDS-Behavior-Version"), null);
            int domainCount = parts.Count(p => p.Has("nETBIOSName"));

            R.Meta = new MetaInfo
            {
                Domain = domainDns, NetBIOS = me != null ? me.Str("nETBIOSName") : null, Forest = rootDns, GeneratedOn = now,
                Environment = domainCount > 1 ? "Multi-Domain Forest (" + domainCount + " domains)" : "Single Domain Forest",
                Collector = (HasCreds ? o.Username + " (supplied credentials)" : Environment.UserDomainName + "\\" + Environment.UserName) + " on " + Environment.MachineName
            };
            R.Domain.Name = domainDns; R.Domain.NetBIOS = R.Meta.NetBIOS;
            R.Domain.DomainMode = Level(d.Int("msDS-Behavior-Version"), "Domain");
            R.Domain.ForestMode = partsRoot != null ? Level(partsRoot.Int("msDS-Behavior-Version"), "Forest") : null;
            R.Domain.MachineAccountQuota = d.Int("ms-DS-MachineAccountQuota");
            R.Domain.FSMO = new FsmoInfo
            {
                PDC = Try("FSMO PDC", () => domain.PdcRoleOwner.Name, null),
                RID = Try("FSMO RID", () => domain.RidRoleOwner.Name, null),
                Infrastructure = Try("FSMO Infrastructure", () => domain.InfrastructureRoleOwner.Name, null),
                Schema = Try("FSMO Schema", () => forest.SchemaRoleOwner.Name, null),
                Naming = Try("FSMO Naming", () => forest.NamingRoleOwner.Name, null)
            };
            R.Domain.RecycleBin = Try<bool?>("Recycle Bin", () =>
            {
                var rb = Base("CN=Recycle Bin Feature,CN=Optional Features,CN=Directory Service,CN=Windows NT,CN=Services," + configDN, "msDS-EnabledFeatureBL");
                return rb != null && rb.Count("msDS-EnabledFeatureBL") > 0;
            }, null);

            var pp = R.Security.PasswordPolicy;
            pp.MinLength = d.Int("minPwdLength");
            long maxAge = d.Long("maxPwdAge");
            pp.MaxAgeDays = maxAge == long.MinValue || maxAge == 0 ? 0 : (int)(-maxAge / 864000000000L);
            pp.History = d.Int("pwdHistoryLength");
            int props = d.Int("pwdProperties");
            pp.Complexity = (props & 1) != 0; pp.ReversibleEncryption = (props & 16) != 0;
            pp.LockoutThreshold = d.Int("lockoutThreshold");
        }

        // ================================================================== domain controllers
        Dictionary<string, DomainController> CollectDCs()
        {
            var objs = new Dictionary<string, DomainController>(StringComparer.OrdinalIgnoreCase);
            Do("Domain controller list (DS API)", () => { foreach (DomainController dc in domain.DomainControllers) objs[Short(dc.Name)] = dc; });
            var comps = Search(domainDN, "(&(objectCategory=computer)(|(primaryGroupID=516)(primaryGroupID=521)))", new[] { "name", "dNSHostName", "operatingSystem", "primaryGroupID" });
            var serverSites = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var gcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Do("DC site mapping", () =>
            {
                foreach (var s in Search("CN=Sites," + configDN, "(objectClass=server)", new[] { "dNSHostName", "name" }))
                {
                    var m = Regex.Match(s.Path, @"CN=Servers,CN=([^,]+),CN=Sites", RegexOptions.IgnoreCase);
                    if (m.Success) serverSites[s.Str("name")] = m.Groups[1].Value;
                }
                var perSite = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var n in Search("CN=Sites," + configDN, "(objectClass=nTDSDSA)", new[] { "options" }))
                {
                    if ((n.Int("options") & 1) != 0) { var m = Regex.Match(n.Path, @"CN=NTDS Settings,CN=([^,]+),", RegexOptions.IgnoreCase); if (m.Success) gcs.Add(m.Groups[1].Value); }
                    var sm = Regex.Match(n.Path, @"CN=NTDS Settings,CN=[^,]+,CN=Servers,CN=([^,]+),CN=Sites", RegexOptions.IgnoreCase);
                    if (sm.Success) { int cnt; perSite[sm.Groups[1].Value] = perSite.TryGetValue(sm.Groups[1].Value, out cnt) ? cnt + 1 : 1; }
                }
                siteDcCounts = perSite;
            });

            int i = 0;
            foreach (var c in comps.OrderBy(c => c.Str("name")))
            {
                i++;
                string name = c.Str("name"), host = c.Str("dNSHostName") ?? name;
                Step("  " + name + " (" + i + "/" + comps.Count + ")", 12 + 16 * i / Math.Max(1, comps.Count));
                var dc = new DcInfo { Name = name, HostName = host, OS = c.Str("operatingSystem"), ReadOnly = c.Int("primaryGroupID") == 521 };
                string site; dc.Site = serverSites.TryGetValue(name, out site) ? site : null;
                dc.IsGC = gcs.Contains(name);
                dc.IP = Try("IP of " + name, () => Dns.GetHostAddresses(host).Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).FirstOrDefault(), null);
                dc.Reachable = Reachable(host);
                if (R.Domain.FSMO.PDC != null && Short(R.Domain.FSMO.PDC).Equals(name, StringComparison.OrdinalIgnoreCase)) dc.Roles.Add("PDCEmulator");
                if (R.Domain.FSMO.RID != null && Short(R.Domain.FSMO.RID).Equals(name, StringComparison.OrdinalIgnoreCase)) dc.Roles.Add("RIDMaster");
                if (R.Domain.FSMO.Infrastructure != null && Short(R.Domain.FSMO.Infrastructure).Equals(name, StringComparison.OrdinalIgnoreCase)) dc.Roles.Add("InfrastructureMaster");
                if (R.Domain.FSMO.Schema != null && Short(R.Domain.FSMO.Schema).Equals(name, StringComparison.OrdinalIgnoreCase)) dc.Roles.Add("SchemaMaster");
                if (R.Domain.FSMO.Naming != null && Short(R.Domain.FSMO.Naming).Equals(name, StringComparison.OrdinalIgnoreCase)) dc.Roles.Add("DomainNamingMaster");
                if (dc.Reachable)
                {
                    bool local = name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
                    Do("WMI checks on " + name, () => { RemoteChecks(dc, local); dc.RemoteCollected = true; });
                    Do("Backup date on " + name, () => { dc.LastBackup = BackupTime(host); dc.BackupCollected = true; });
                }
                R.DCs.Add(dc);
            }
            R.Domain.DCCount = R.DCs.Count;
            return objs;
        }

        static bool Reachable(string host)
        {
            try { using (var p = new Ping()) if (p.Send(host, 1500).Status == IPStatus.Success) return true; } catch { }
            try
            {
                using (var t = new TcpClient())
                {
                    var ar = t.BeginConnect(host, 389, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(2000) && t.Connected) { t.EndConnect(ar); return true; }
                }
            }
            catch { }
            return false;
        }

        ManagementScope Scope(string host, bool local, string ns)
        {
            var co = new ConnectionOptions { Impersonation = ImpersonationLevel.Impersonate, EnablePrivileges = true, Timeout = TimeSpan.FromSeconds(20) };
            if (HasCreds) { co.Username = o.Username; co.Password = o.Password; }   // WMI rejects credentials for local connections; "local" skips co below
            var sc = local ? new ManagementScope(@"\\.\" + ns) : new ManagementScope(@"\\" + host + @"\" + ns, co);
            sc.Connect(); return sc;
        }

        void RemoteChecks(DcInfo dc, bool local)
        {
            var cim = Scope(dc.HostName, local, @"root\cimv2");
            var wanted = new[] { "NTDS", "DNS", "Netlogon", "KDC", "W32Time", "DFSR", "Spooler" };
            foreach (var w in wanted) dc.Services[w] = "NotInstalled";
            var q = new ObjectQuery("SELECT Name, State FROM Win32_Service WHERE Name='NTDS' OR Name='DNS' OR Name='Netlogon' OR Name='Kdc' OR Name='W32Time' OR Name='DFSR' OR Name='Spooler'");
            using (var s = new ManagementObjectSearcher(cim, q, new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(30) }))
                foreach (ManagementObject m in s.Get())
                {
                    string n = Convert.ToString(m["Name"]); string key = wanted.FirstOrDefault(w => w.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? n;
                    dc.Services[key] = Convert.ToString(m["State"]);
                }
            Do("LDAP signing settings on " + dc.Name, () =>
            {
                var reg = Scope(dc.HostName, local, @"root\default");
                dc.LdapSigning = RegDword(reg, @"SYSTEM\CurrentControlSet\Services\NTDS\Parameters", "LDAPServerIntegrity");
                dc.ChannelBinding = RegDword(reg, @"SYSTEM\CurrentControlSet\Services\NTDS\Parameters", "LdapEnforceChannelBinding");
                dc.LdapCollected = true;
            });
            dc.SMB1 = Try<bool?>("SMB configuration on " + dc.Name, () => Smb1Enabled(dc.HostName, local, cim), null);
        }

        // MSFT_SmbServerConfiguration is a CIM (MI) class: classic WMI, which System.Management uses, often returns
        // no instance at all (seen on Server 2025). Fall back to the SMB1 registry value, then to the SMB1Protocol
        // optional feature. If none of them answers, throw so the check is listed as not collected.
        bool? Smb1Enabled(string host, bool local, ManagementScope cim)
        {
            try
            {
                var smb = Scope(host, local, @"root\Microsoft\Windows\SMB");
                using (var s = new ManagementObjectSearcher(smb, new ObjectQuery("SELECT EnableSMB1Protocol FROM MSFT_SmbServerConfiguration")))
                    foreach (ManagementObject m in s.Get()) return Convert.ToBoolean(m["EnableSMB1Protocol"]);
            }
            catch (ManagementException) { }   // namespace missing on older systems: use the fallbacks
            var reg = Scope(host, local, @"root\default");
            int? v = RegDword(reg, @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1");
            if (v.HasValue) return v.Value != 0;
            int? state = null;
            using (var s = new ManagementObjectSearcher(cim, new ObjectQuery("SELECT Name, InstallState FROM Win32_OptionalFeature WHERE Name='SMB1Protocol-Server' OR Name='SMB1Protocol'")))
                foreach (ManagementObject m in s.Get())
                {
                    int st = Convert.ToInt32(m["InstallState"]);
                    if (Convert.ToString(m["Name"]) == "SMB1Protocol-Server") { state = st; break; }
                    state = st;
                }
            if (state.HasValue) return state.Value == 1;   // 1 = enabled, 2 = disabled, 3 = absent
            throw new InvalidOperationException("SMB server configuration could not be read (no MSFT_SmbServerConfiguration instance, no SMB1 registry value, no SMB1Protocol feature).");
        }

        // null = the value is not set. Any other failure (e.g. access denied) throws, so the caller
        // records "not collected" instead of treating it as "not configured".
        static int? RegDword(ManagementScope scope, string key, string value)
        {
            using (var reg = new ManagementClass(scope, new ManagementPath("StdRegProv"), null))
            {
                var inp = reg.GetMethodParameters("GetDWORDValue");
                inp["hDefKey"] = 0x80000002u; inp["sSubKeyName"] = key; inp["sValueName"] = value;
                var outp = reg.InvokeMethod("GetDWORDValue", inp, null);
                uint rc = Convert.ToUInt32(outp["ReturnValue"]);
                if (rc == 1 || rc == 2) return null;   // value / key not found
                if (rc != 0) throw new InvalidOperationException("Registry read of " + value + " failed (code " + rc + ")");
                if (outp["uValue"] == null) return null;
                return (int)Convert.ToUInt32(outp["uValue"]);
            }
        }

        // Last originating write of dSASignature on the domain NC = last system-state backup.
        // Promotion writes it once (version 1); each backup writes it again, so version 1 means the
        // DC has never been backed up and the timestamp is only the promotion date.
        DateTime? BackupTime(string host)
        {
            using (var e = Entry(domainDN, host))
            {
                e.RefreshCache(new[] { "msDS-ReplAttributeMetaData" });
                foreach (var v in e.Properties["msDS-ReplAttributeMetaData"])
                {
                    var x = new XmlDocument(); x.LoadXml(Convert.ToString(v).Replace("\0", ""));
                    var name = x.SelectSingleNode("//pszAttributeName");
                    if (name != null && name.InnerText.Trim() == "dSASignature")
                    {
                        var ver = x.SelectSingleNode("//dwVersion");
                        int version;
                        if (ver != null && int.TryParse(ver.InnerText.Trim(), out version) && version <= 1) return null;
                        var t = x.SelectSingleNode("//ftimeLastOriginatingChange");
                        DateTime d;
                        if (t != null && DateTime.TryParse(t.InnerText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out d) && d.Year > 1700) return d;
                    }
                }
            }
            return null;
        }

        // ================================================================== replication
        void CollectReplication(Dictionary<string, DomainController> objs)
        {
            foreach (var dc in R.DCs.Where(d => d.Reachable))
            {
                DomainController obj;
                if (!objs.TryGetValue(dc.Name, out obj)) continue;
                Do("Replication on " + dc.Name, () =>
                {
                    foreach (ReplicationNeighbor n in obj.GetAllReplicationNeighbors())
                    {
                        var last = n.LastSuccessfulSync;
                        R.Replication.Add(new ReplLink
                        {
                            Server = dc.Name, Partner = Short(n.SourceServer), Partition = n.PartitionName,
                            LastSuccess = last.Year > 1700 ? (DateTime?)last.ToUniversalTime() : null,
                            ConsecutiveFailures = n.ConsecutiveFailureCount, LastResult = n.LastSyncResult
                        });
                    }
                });
            }
        }

        // ================================================================== privileged
        HashSet<string> CollectPrivileged()
        {
            var privSams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var groups = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string,string>("Domain Admins", domainSid.Value + "-512"),
                new KeyValuePair<string,string>("Enterprise Admins", rootSid.Value + "-519"),
                new KeyValuePair<string,string>("Schema Admins", rootSid.Value + "-518"),
                new KeyValuePair<string,string>("Administrators", "S-1-5-32-544"),
                new KeyValuePair<string,string>("Account Operators", "S-1-5-32-548"),
                new KeyValuePair<string,string>("Backup Operators", "S-1-5-32-551"),
                new KeyValuePair<string,string>("Server Operators", "S-1-5-32-549"),
                new KeyValuePair<string,string>("Print Operators", "S-1-5-32-550"),
            };
            var userProps = new[] { "sAMAccountName", "userAccountControl", "pwdLastSet", "servicePrincipalName", "lastLogonTimestamp" };
            foreach (var g in groups)
            {
                Do("Group " + g.Key, () =>
                {
                    bool rootGroup = g.Value.StartsWith(rootSid.Value + "-") && !rootSid.Equals(domainSid);
                    string srv = rootGroup ? rootDns : server;
                    string groupDn;
                    using (var e = Entry("<SID=" + g.Value + ">", srv)) groupDn = Convert.ToString(e.Properties["distinguishedName"].Value);
                    if (string.IsNullOrEmpty(groupDn)) return;
                    string baseDn = rootGroup ? rootDomainDN : domainDN;
                    var members = Search(baseDn, "(&(objectCategory=person)(objectClass=user)(memberOf:1.2.840.113556.1.4.1941:=" + Escape(groupDn) + "))", userProps, SearchScope.Subtree, srv);
                    var pg = new PrivGroup { Name = g.Key };
                    foreach (var m in members)
                    {
                        int uac = m.Int("userAccountControl");
                        pg.Members.Add(new PrivMember
                        {
                            Sam = m.Str("sAMAccountName"), Enabled = (uac & UF_ACCOUNTDISABLE) == 0, PwdLastSet = m.Time("pwdLastSet"),
                            PwdNeverExpires = (uac & UF_DONT_EXPIRE_PASSWD) != 0, HasSPN = m.Count("servicePrincipalName") > 0, LastLogon = m.Time("lastLogonTimestamp")
                        });
                        privSams.Add(m.Str("sAMAccountName"));
                    }
                    pg.Count = pg.Members.Count;
                    R.Privileged.Groups.Add(pg);
                });
            }
            Do("krbtgt account", () =>
            {
                var k = Search(domainDN, "(&(objectCategory=person)(sAMAccountName=krbtgt))", new[] { "pwdLastSet" }).FirstOrDefault();
                if (k != null) R.Privileged.KrbtgtPwdLastSet = k.Time("pwdLastSet");
            });
            Do("Built-in Administrator", () =>
            {
                var a = Base("<SID=" + domainSid.Value + "-500>", "sAMAccountName", "userAccountControl", "pwdLastSet", "lastLogonTimestamp");
                if (a != null) R.Privileged.Administrator = new AdminAccount { Sam = a.Str("sAMAccountName"), Enabled = (a.Int("userAccountControl") & UF_ACCOUNTDISABLE) == 0, PwdLastSet = a.Time("pwdLastSet"), LastLogon = a.Time("lastLogonTimestamp") };
            });
            return privSams;
        }

        static string Escape(string v)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in v)
            {
                switch (c)
                {
                    case '\\': sb.Append(@"\5c"); break;
                    case '*': sb.Append(@"\2a"); break;
                    case '(': sb.Append(@"\28"); break;
                    case ')': sb.Append(@"\29"); break;
                    case '\0': sb.Append(@"\00"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        // ================================================================== users
        void CollectUsers(HashSet<string> privSams)
        {
            Do("User accounts", () =>
            {
                var users = Search(domainDN, "(&(objectCategory=person)(objectClass=user))",
                    new[] { "sAMAccountName", "userAccountControl", "lastLogonTimestamp", "whenCreated", "servicePrincipalName", "sIDHistory", "adminCount" });
                var cut = now.AddDays(-o.StaleUserDays);
                var U = R.Users;
                U.Total = users.Count;
                foreach (var u in users)
                {
                    string sam = u.Str("sAMAccountName"); int uac = u.Int("userAccountControl");
                    if (u.Count("sIDHistory") > 0) U.SIDHistory.Add(sam);
                    if ((uac & UF_ACCOUNTDISABLE) != 0) continue;
                    U.Enabled++;
                    var last = u.Time("lastLogonTimestamp"); var created = u.Time("whenCreated");
                    if ((last.HasValue && last < cut) || (!last.HasValue && created.HasValue && created < cut)) U.Stale.Add(new StaleUser { Sam = sam, LastLogon = last });
                    if ((uac & UF_DONT_EXPIRE_PASSWD) != 0) U.PwdNeverExpires.Add(sam);
                    if ((uac & UF_PASSWD_NOTREQD) != 0) U.PwdNotRequired.Add(sam);
                    if ((uac & UF_ENCRYPTED_TEXT_PWD_ALLOWED) != 0) U.ReversibleEncryption.Add(sam);
                    if ((uac & UF_DONT_REQ_PREAUTH) != 0) U.AsRepRoastable.Add(sam);
                    if (u.Count("servicePrincipalName") > 0 && !sam.Equals("krbtgt", StringComparison.OrdinalIgnoreCase))
                        U.Kerberoastable.Add(new SpnUser { Sam = sam, SPN = u.Strs("servicePrincipalName").FirstOrDefault(), Privileged = privSams.Contains(sam) || u.Int("adminCount") == 1 });
                }
                R.Domain.Users = U.Total; R.Domain.EnabledUsers = U.Enabled;
            });
        }

        // ================================================================== computers
        void CollectComputers()
        {
            Do("Computer accounts", () =>
            {
                var comps = Search(domainDN, "(objectCategory=computer)",
                    new[] { "name", "operatingSystem", "lastLogonTimestamp", "whenCreated", "userAccountControl", "primaryGroupID", "ms-Mcs-AdmPwdExpirationTime", "msLAPS-PasswordExpirationTime" });
                var cut = now.AddDays(-o.StaleComputerDays);
                var C = R.Computers; C.Total = comps.Count;
                var os = new Dictionary<string, int>();
                int covered = 0, eligible = 0;
                foreach (var c in comps)
                {
                    int uac = c.Int("userAccountControl");
                    if ((uac & UF_ACCOUNTDISABLE) != 0) continue;
                    C.Enabled++;
                    string name = c.Str("name"), osName = c.Str("operatingSystem");
                    int pg = c.Int("primaryGroupID"); bool isDc = pg == 516 || pg == 521;
                    string key = string.IsNullOrEmpty(osName) ? "Unknown" : osName;
                    int n; os[key] = os.TryGetValue(key, out n) ? n + 1 : 1;
                    var last = c.Time("lastLogonTimestamp"); var created = c.Time("whenCreated");
                    if ((last.HasValue && last < cut) || (!last.HasValue && created.HasValue && created < cut)) C.Stale.Add(new StaleComputer { Name = name, LastLogon = last, OS = osName });
                    if (osName != null && Unsupported.IsMatch(osName)) C.Unsupported.Add(new NamedOS { Name = name, OS = osName });
                    if ((uac & UF_TRUSTED_FOR_DELEGATION) != 0 && !isDc) C.UnconstrainedDelegation.Add(name);
                    if (pg != 516)
                    {
                        eligible++;
                        if (c.Has("ms-Mcs-AdmPwdExpirationTime") || c.Has("msLAPS-PasswordExpirationTime")) covered++;
                    }
                }
                C.OSBreakdown = os.OrderByDescending(kv => kv.Value).Select(kv => new OsCount { OS = kv.Key, Count = kv.Value }).ToList();
                R.Domain.Computers = C.Total; R.Domain.EnabledComputers = C.Enabled;
                R.Security.LapsCovered = covered; R.Security.LapsEligible = eligible;
            });
            Do("LAPS schema", () =>
            {
                R.Security.LapsLegacy = Search(schemaDN, "(lDAPDisplayName=ms-Mcs-AdmPwd)", new[] { "cn" }, SearchScope.OneLevel).Count > 0;
                R.Security.LapsWindows = Search(schemaDN, "(lDAPDisplayName=msLAPS-Password)", new[] { "cn" }, SearchScope.OneLevel).Count > 0;
            });
        }

        // ================================================================== group policy
        GpoInfo CollectGpo()
        {
            var G = new GpoInfo();
            var gpos = Search("CN=Policies,CN=System," + domainDN, "(objectClass=groupPolicyContainer)", new[] { "displayName", "name", "versionNumber", "flags", "whenChanged" }, SearchScope.OneLevel);
            var linked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var holders = new List<Rec>();
            holders.AddRange(Search(domainDN, "(objectClass=*)", new[] { "gPLink" }, SearchScope.Base));
            holders.AddRange(Search(domainDN, "(&(objectClass=organizationalUnit)(gPLink=*))", new[] { "gPLink" }));
            holders.AddRange(Try("Site GPO links", () => Search("CN=Sites," + configDN, "(&(objectClass=site)(gPLink=*))", new[] { "gPLink" }), new List<Rec>()));
            foreach (var h in holders)
                foreach (Match m in Regex.Matches(h.Str("gPLink") ?? "", @"\{([0-9A-Fa-f\-]{36})\}")) linked.Add(m.Groups[1].Value);
            G.Total = gpos.Count;
            foreach (var g in gpos)
            {
                string guid = (g.Str("name") ?? "").Trim('{', '}'); string dn = g.Str("displayName") ?? guid;
                if (!linked.Contains(guid)) G.Unlinked.Add(new GpoRef { Name = dn, Modified = g.Time("whenChanged") });
                if (g.Int("versionNumber") == 0) G.Empty.Add(new GpoRef { Name = dn, Modified = g.Time("whenChanged") });
                if (g.Int("flags") == 3) G.Disabled.Add(new GpoRef { Name = dn, Modified = g.Time("whenChanged") });
            }
            G.Linked = G.Total - G.Unlinked.Count;

            // With supplied credentials each SYSVOL share needs its own SMB session, and the domain's DFS name
            // may not resolve from outside the domain, so the policies are read from the server we are bound to.
            var shares = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Func<string, bool> shareExists = host =>
            {
                string unc = @"\\" + host + @"\SYSVOL";
                if (HasCreds && shares.Add(unc)) { try { NetShare.Connect(unc, o.Username, o.Password); } catch { shares.Remove(unc); throw; } }
                return Directory.Exists(unc);
            };
            try
            {
                string sysvolHost = HasCreds ? server : domainDns;
                string policies = @"\\" + sysvolHost + @"\SYSVOL\" + domainDns + @"\Policies";
                // null = the share could not be tested (access denied, error 1219...): Not collected, not a failure
                Action<string, string> test = (label, host) =>
                {
                    bool? ok = Try<bool?>("SYSVOL share on " + label, () => shareExists(host), null);
                    if (ok == null) G.SysvolNotTested++;
                    else if (ok == false && !G.SysvolMissing.Contains(label)) G.SysvolMissing.Add(label);
                };
                test(sysvolHost, sysvolHost);
                foreach (var dc in R.DCs) test(dc.Name, dc.HostName);
                bool policiesFound = Try<bool?>("SYSVOL Policies folder", () => Directory.Exists(policies), null) == true;
                if (!policiesFound && !G.SysvolMissing.Contains(sysvolHost) && G.SysvolNotTested == 0) G.SysvolMissing.Add(sysvolHost + @" (\Policies folder)");
                G.SysvolOk = G.SysvolMissing.Count == 0 && G.SysvolNotTested == 0;
                if (policiesFound)
                {
                    Step("  Scanning SYSVOL for GPP passwords", 76);
                    foreach (var f in SafeFiles(policies, "*.xml"))
                    {
                        try
                        {
                            string t = File.ReadAllText(f);
                            if (Regex.IsMatch(t, "cpassword=\"[^\"]+\"")) G.CPassword.Add(new PathRef { Path = f.Replace(policies, @"...\Policies") });
                        }
                        catch { }
                    }
                }
            }
            finally { foreach (var unc in shares) NetShare.Disconnect(unc); }
            G.SysvolDFSR = Try<bool?>("SYSVOL replication type", () =>
            {
                var gs = Base("CN=DFSR-GlobalSettings,CN=System," + domainDN, "msDFSR-Flags");
                if (gs != null && gs.Int("msDFSR-Flags") == 48) return true;
                if (Exists("CN=Domain System Volume,CN=DFSR-GlobalSettings,CN=System," + domainDN)) return true;
                if (Exists("CN=Domain System Volume (SYSVOL share),CN=File Replication Service,CN=System," + domainDN)) return false;
                return null;
            }, null);
            return G;
        }

        bool Exists(string dn) { try { return Base(dn, "cn") != null; } catch { return false; } }

        static IEnumerable<string> SafeFiles(string root, string pattern)
        {
            var stack = new Stack<string>(); stack.Push(root);
            while (stack.Count > 0)
            {
                string dir = stack.Pop(); string[] files = new string[0], dirs = new string[0];
                try { files = Directory.GetFiles(dir, pattern); } catch { }
                try { dirs = Directory.GetDirectories(dir); } catch { }
                foreach (var f in files) yield return f;
                foreach (var d in dirs) stack.Push(d);
            }
        }

        // ================================================================== security / sites / trusts
        void CollectSecurity()
        {
            R.Security.FGPPCount = Try("Fine-grained password policies", () =>
                Search("CN=Password Settings Container,CN=System," + domainDN, "(objectClass=msDS-PasswordSettings)", new[] { "cn" }, SearchScope.OneLevel).Count, 0);
        }

        void CollectSites()
        {
            var sites = Search("CN=Sites," + configDN, "(objectClass=site)", new[] { "name", "distinguishedName" }, SearchScope.OneLevel);
            var subnets = Search("CN=Subnets,CN=Sites," + configDN, "(objectClass=subnet)", new[] { "siteObject" }, SearchScope.OneLevel);
            foreach (var s in sites)
            {
                string dn = s.Str("distinguishedName"), name = s.Str("name");
                // Count DCs of every domain in the forest, so a site served by another domain's DC is not reported as empty.
                int dcCount;
                if (siteDcCounts == null) dcCount = R.DCs.Count(d => name.Equals(d.Site, StringComparison.OrdinalIgnoreCase));
                else if (!siteDcCounts.TryGetValue(name, out dcCount)) dcCount = 0;
                R.Sites.Add(new SiteInfo
                {
                    Name = name,
                    Subnets = subnets.Count(n => dn.Equals(n.Str("siteObject"), StringComparison.OrdinalIgnoreCase)),
                    DCs = dcCount
                });
            }
        }

        void CollectTrusts()
        {
            foreach (var t in Search("CN=System," + domainDN, "(objectClass=trustedDomain)", new[] { "trustPartner", "name", "trustDirection", "trustType", "trustAttributes" }, SearchScope.OneLevel))
            {
                int attr = t.Int("trustAttributes"), dir = t.Int("trustDirection"), type = t.Int("trustType");
                bool forestTrans = (attr & 0x8) != 0, within = (attr & 0x20) != 0, quarantined = (attr & 0x4) != 0, treatExternal = (attr & 0x40) != 0;
                R.Trusts.Add(new TrustInfo
                {
                    Name = t.Str("trustPartner") ?? t.Str("name"),
                    Direction = dir == 3 ? "BiDirectional" : dir == 2 ? "Outbound" : dir == 1 ? "Inbound" : "Disabled",
                    Type = type == 1 ? "Downlevel" : type == 2 ? "Uplevel" : type == 3 ? "MIT" : "Other",
                    ForestTransitive = forestTrans, IntraForest = within,
                    SIDFiltering = quarantined || (forestTrans && !treatExternal),
                    SelectiveAuth = (attr & 0x10) != 0
                });
            }
        }
    }
}
