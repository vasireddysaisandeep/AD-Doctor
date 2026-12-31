using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.Security.Principal;

namespace ADDoctor
{
    /// <summary>One LDAP result copied into a plain dictionary so it outlives the searcher.</summary>
    public class AdRow
    {
        public string Path;
        public readonly Dictionary<string, List<object>> Props =
            new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);

        public static AdRow From(SearchResult r)
        {
            AdRow row = new AdRow();
            row.Path = r.Path;
            foreach (string name in r.Properties.PropertyNames)
            {
                List<object> vals = new List<object>();
                foreach (object o in r.Properties[name]) vals.Add(o);
                row.Props[name] = vals;
            }
            return row;
        }

        public bool Has(string n) { List<object> l; return Props.TryGetValue(n, out l) && l.Count > 0; }

        public object Get(string n)
        {
            List<object> l;
            return Props.TryGetValue(n, out l) && l.Count > 0 ? l[0] : null;
        }

        public List<object> GetAll(string n)
        {
            List<object> l;
            return Props.TryGetValue(n, out l) ? l : new List<object>();
        }

        public List<string> GetStrings(string n)
        {
            List<string> res = new List<string>();
            foreach (object o in GetAll(n)) res.Add(Convert.ToString(o, CultureInfo.InvariantCulture));
            return res;
        }

        public string Str(string n)
        {
            object o = Get(n);
            return o == null ? "" : Convert.ToString(o, CultureInfo.InvariantCulture);
        }

        public int Int(string n)
        {
            object o = Get(n);
            if (o == null) return 0;
            try { return Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        public long Long(string n)
        {
            object o = Get(n);
            if (o == null) return 0;
            try { return Convert.ToInt64(o, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        public byte[] Bytes(string n) { return Get(n) as byte[]; }

        public DateTime? Date(string n)
        {
            object o = Get(n);
            if (o is DateTime) return AdDecode.AsLocal((DateTime)o);
            return null;
        }

        public DateTime? FileTime(string n) { return AdDecode.FromFileTime(Get(n)); }
    }

    public class DcInfo
    {
        public string Name;     // DNS host name
        public string Site;
        public bool IsPdc;
        public string ComputerDn;   // the DC's computer account (serverReference)
        public override string ToString() { return Name + (IsPdc ? " (PDC)" : "") + "  [" + Site + "]"; }
    }

    public class DomainPolicy
    {
        public TimeSpan? MaxPwdAge;
        public int MinPwdLength;
        public int PwdHistory;
        public int LockoutThreshold;
        public TimeSpan? LockoutDuration;
        public TimeSpan? ObservationWindow;
    }

    /// <summary>Holds the binding information for the domain and offers LDAP helpers.</summary>
    public class AdConnection
    {
        public string Server;       // user supplied DC or domain; null = current domain
        public string User;

        // Alternate credentials are kept encrypted in memory (SecureString) for the session.
        // System.DirectoryServices only accepts a plain string, so one is materialised per bind and left to the GC.
        System.Security.SecureString securePassword;

        public System.Security.SecureString SecurePassword { get { return securePassword; } }

        public string Password
        {
            get
            {
                if (securePassword == null) return null;
                IntPtr p = System.Runtime.InteropServices.Marshal.SecureStringToGlobalAllocUnicode(securePassword);
                try { return System.Runtime.InteropServices.Marshal.PtrToStringUni(p); }
                finally { System.Runtime.InteropServices.Marshal.ZeroFreeGlobalAllocUnicode(p); }
            }
            set
            {
                if (value == null) { securePassword = null; return; }
                System.Security.SecureString s = new System.Security.SecureString();
                foreach (char ch in value) s.AppendChar(ch);
                s.MakeReadOnly();
                securePassword = s;
            }
        }

        public string DomainDn;
        public string DomainDns;
        public string NetbiosName;
        public string ConfigDn;
        public string ConnectedDc;
        public string PdcName;
        public SecurityIdentifier DomainSid;
        public DomainPolicy Policy = new DomainPolicy();
        public List<DcInfo> Dcs = new List<DcInfo>();

        const AuthenticationTypes Auth = AuthenticationTypes.Secure | AuthenticationTypes.Signing | AuthenticationTypes.Sealing;

        public string BuildPath(string server, string dn)
        {
            string safeDn = dn == null ? "" : dn.Replace("/", "\\/");
            return "LDAP://" + (string.IsNullOrEmpty(server) ? "" : server + "/") + safeDn;
        }

        public DirectoryEntry Entry(string dn) { return EntryOn(ConnectedDc ?? Server, dn); }

        public DirectoryEntry EntryOn(string server, string dn)
        {
            return new DirectoryEntry(BuildPath(server, dn),
                string.IsNullOrEmpty(User) ? null : User,
                string.IsNullOrEmpty(User) ? null : Password, Auth);
        }

        public void Connect()
        {
            using (DirectoryEntry root = EntryOn(Server, "RootDSE"))
            {
                DomainDn = Convert.ToString(root.Properties["defaultNamingContext"].Value, CultureInfo.InvariantCulture);
                ConfigDn = Convert.ToString(root.Properties["configurationNamingContext"].Value, CultureInfo.InvariantCulture);
                ConnectedDc = Convert.ToString(root.Properties["dnsHostName"].Value, CultureInfo.InvariantCulture);
            }
            if (string.IsNullOrEmpty(DomainDn)) throw new InvalidOperationException("Could not read defaultNamingContext from RootDSE.");
            DomainDns = AdDecode.DnToDns(DomainDn);

            AdRow dom = FindBase(DomainDn, new string[] {
                "objectSid", "maxPwdAge", "minPwdLength", "pwdHistoryLength",
                "lockoutThreshold", "lockoutDuration", "lockOutObservationWindow", "fSMORoleOwner" });
            if (dom != null)
            {
                byte[] sid = dom.Bytes("objectSid");
                if (sid != null) DomainSid = new SecurityIdentifier(sid, 0);
                Policy.MaxPwdAge = AdDecode.FromInterval(dom.Get("maxPwdAge"));
                Policy.MinPwdLength = dom.Int("minPwdLength");
                Policy.PwdHistory = dom.Int("pwdHistoryLength");
                Policy.LockoutThreshold = dom.Int("lockoutThreshold");
                Policy.LockoutDuration = AdDecode.FromInterval(dom.Get("lockoutDuration"));
                Policy.ObservationWindow = AdDecode.FromInterval(dom.Get("lockOutObservationWindow"));

                string fsmo = dom.Str("fSMORoleOwner");
                if (fsmo.Length > 0)
                {
                    AdRow srv = FindBase(AdDecode.ParentDn(fsmo), new string[] { "dNSHostName" });
                    if (srv != null) PdcName = srv.Str("dNSHostName");
                }
            }

            try
            {
                foreach (AdRow p in Search("CN=Partitions," + ConfigDn,
                    "(&(objectClass=crossRef)(nCName=" + AdDecode.LdapEscape(DomainDn) + "))",
                    new string[] { "nETBIOSName" }, SearchScope.OneLevel, 1))
                    NetbiosName = p.Str("nETBIOSName");
            }
            catch { }

            LoadDcs();
        }

        void LoadDcs()
        {
            Dcs.Clear();
            try
            {
                List<AdRow> servers = Search("CN=Sites," + ConfigDn, "(&(objectClass=server)(serverReference=*))",
                    new string[] { "dNSHostName", "serverReference", "distinguishedName" }, SearchScope.Subtree, 0);
                foreach (AdRow s in servers)
                {
                    string sref = s.Str("serverReference");
                    if (!string.Equals(AdDecode.DnToDns(sref), DomainDns, StringComparison.OrdinalIgnoreCase)) continue; // skip child-domain DCs
                    string host = s.Str("dNSHostName");
                    if (host.Length == 0) continue;
                    List<string> parts = AdDecode.SplitDn(s.Str("distinguishedName"));
                    DcInfo dc = new DcInfo();
                    dc.Name = host;
                    dc.Site = parts.Count > 2 ? AdDecode.RdnValue(parts[2]) : "";
                    dc.IsPdc = string.Equals(host, PdcName, StringComparison.OrdinalIgnoreCase);
                    dc.ComputerDn = sref;
                    Dcs.Add(dc);
                }
            }
            catch { }

            if (Dcs.Count == 0 && !string.IsNullOrEmpty(ConnectedDc))
            {
                DcInfo dc = new DcInfo();
                dc.Name = ConnectedDc; dc.Site = "?";
                dc.IsPdc = string.Equals(ConnectedDc, PdcName, StringComparison.OrdinalIgnoreCase);
                Dcs.Add(dc);
            }
            Dcs.Sort(delegate (DcInfo a, DcInfo b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
        }

        // ---------------- search helpers ----------------

        public List<AdRow> Search(string baseDn, string filter, string[] props, SearchScope scope, int sizeLimit)
        {
            return SearchOn(ConnectedDc ?? Server, baseDn, filter, props, scope, sizeLimit);
        }

        public List<AdRow> SearchOn(string server, string baseDn, string filter, string[] props, SearchScope scope, int sizeLimit)
        {
            List<AdRow> rows = new List<AdRow>();
            using (DirectoryEntry e = EntryOn(server, baseDn))
            using (DirectorySearcher s = new DirectorySearcher(e))
            {
                s.Filter = filter;
                s.SearchScope = scope;
                if (scope != SearchScope.Base) s.PageSize = 500;
                if (sizeLimit > 0) s.SizeLimit = sizeLimit;
                s.ServerTimeLimit = TimeSpan.FromSeconds(60);
                s.ClientTimeout = TimeSpan.FromSeconds(120);   // don't hang forever if a DC stops answering
                if (props != null) foreach (string p in props) s.PropertiesToLoad.Add(p);
                using (SearchResultCollection res = s.FindAll())
                    foreach (SearchResult r in res) rows.Add(AdRow.From(r));
            }
            return rows;
        }

        /// <summary>Deleted objects that the directory still holds. Only administrators may see them by default.</summary>
        public List<AdRow> SearchDeleted(string filter, string[] props)
        {
            List<AdRow> rows = new List<AdRow>();
            using (DirectoryEntry e = Entry(DomainDn))
            using (DirectorySearcher s = new DirectorySearcher(e))
            {
                s.Filter = "(&(isDeleted=TRUE)" + filter + ")";
                s.SearchScope = SearchScope.Subtree;
                s.PageSize = 500;
                s.Tombstone = true;
                s.ServerTimeLimit = TimeSpan.FromSeconds(60);
                s.ClientTimeout = TimeSpan.FromSeconds(120);
                foreach (string p in props) s.PropertiesToLoad.Add(p);
                using (SearchResultCollection res = s.FindAll())
                    foreach (SearchResult r in res) rows.Add(AdRow.From(r));
            }
            return rows;
        }

        /// <summary>
        /// Like Search, but each row also carries nTSecurityDescriptor. Only the DACL is requested, so ordinary read access is enough
        /// (asking for the full descriptor would need the right to read the audit list and return nothing for most accounts).
        /// </summary>
        public List<AdRow> SearchWithDacl(string baseDn, string filter, string[] props, SearchScope scope)
        {
            List<AdRow> rows = new List<AdRow>();
            using (DirectoryEntry e = EntryOn(ConnectedDc ?? Server, baseDn))
            using (DirectorySearcher s = new DirectorySearcher(e))
            {
                s.Filter = filter;
                s.SearchScope = scope;
                if (scope != SearchScope.Base) s.PageSize = 500;
                s.SecurityMasks = SecurityMasks.Dacl;
                s.ServerTimeLimit = TimeSpan.FromSeconds(60);
                s.ClientTimeout = TimeSpan.FromSeconds(120);
                if (props != null) foreach (string p in props) s.PropertiesToLoad.Add(p);
                s.PropertiesToLoad.Add("nTSecurityDescriptor");
                using (SearchResultCollection res = s.FindAll())
                    foreach (SearchResult r in res) rows.Add(AdRow.From(r));
            }
            return rows;
        }

        public AdRow FindBase(string dn, string[] props) { return FindBaseOn(ConnectedDc ?? Server, dn, props); }

        public AdRow FindBaseOn(string server, string dn, string[] props)
        {
            if (string.IsNullOrEmpty(dn)) return null;
            List<AdRow> r = SearchOn(server, dn, "(objectClass=*)", props, SearchScope.Base, 0);
            return r.Count > 0 ? r[0] : null;
        }

        /// <summary>Reads a multi-valued attribute with ranged retrieval (needed for groups over 1500 members).</summary>
        public List<string> GetRangedValues(string dn, string attr)
        {
            List<string> values = new List<string>();
            int low = 0;
            const int step = 1500;
            while (true)
            {
                string req = attr + ";range=" + low + "-*";
                AdRow row = FindBase(dn, new string[] { req });
                if (row == null) break;
                string key = null;
                foreach (string k in row.Props.Keys)
                    if (k.StartsWith(attr + ";range=", StringComparison.OrdinalIgnoreCase)) { key = k; break; }
                if (key == null)
                {
                    // small attribute: server returned it without range
                    if (low == 0) values.AddRange(row.GetStrings(attr));
                    break;
                }
                values.AddRange(row.GetStrings(key));
                if (key.EndsWith("-*")) break;
                low += step;
                int dash = key.LastIndexOf('-');
                int high;
                if (dash > 0 && int.TryParse(key.Substring(dash + 1), out high)) low = high + 1;
            }
            return values;
        }

        /// <summary>Resolves SIDs to directory objects in batches.</summary>
        public Dictionary<string, AdRow> ResolveSids(IEnumerable<SecurityIdentifier> sids, string[] props)
        {
            Dictionary<string, AdRow> map = new Dictionary<string, AdRow>(StringComparer.OrdinalIgnoreCase);
            List<SecurityIdentifier> batch = new List<SecurityIdentifier>();
            foreach (SecurityIdentifier s in sids)
            {
                batch.Add(s);
                if (batch.Count == 40) { ResolveBatch(batch, props, map); batch.Clear(); }
            }
            if (batch.Count > 0) ResolveBatch(batch, props, map);
            return map;
        }

        void ResolveBatch(List<SecurityIdentifier> batch, string[] props, Dictionary<string, AdRow> map)
        {
            string filter = "(|";
            foreach (SecurityIdentifier s in batch) filter += "(objectSid=" + AdDecode.SidToLdapFilterValue(s) + ")";
            filter += ")";
            List<string> p = new List<string>(props);
            if (!p.Contains("objectSid")) p.Add("objectSid");
            try
            {
                foreach (AdRow r in Search(DomainDn, filter, p.ToArray(), SearchScope.Subtree, 0))
                {
                    byte[] b = r.Bytes("objectSid");
                    if (b != null) map[new SecurityIdentifier(b, 0).Value] = r;
                }
            }
            catch { }
        }

        /// <summary>Best effort friendly name for any SID (domain objects, builtin and well-known).</summary>
        public string SidToName(SecurityIdentifier sid, Dictionary<string, AdRow> cache)
        {
            AdRow r;
            // Foreign security principals (CN=S-1-5-11,CN=ForeignSecurityPrincipals...) match by objectSid too, but their
            // name is the SID itself: let Windows translate those, so S-1-5-11 shows as NT AUTHORITY\Authenticated Users.
            if (cache != null && cache.TryGetValue(sid.Value, out r) &&
                !(r.Str("sAMAccountName").Length == 0 && string.Equals(r.Str("name"), sid.Value, StringComparison.OrdinalIgnoreCase)))
            {
                string n = r.Str("sAMAccountName");
                if (n.Length == 0) n = r.Str("name");
                return (sid.Value.StartsWith("S-1-5-32-", StringComparison.Ordinal) ? "BUILTIN" : (NetbiosName ?? "")) + "\\" + n;
            }
            try { return ((NTAccount)sid.Translate(typeof(NTAccount))).Value; }
            catch { return sid.Value; }
        }

        public SecurityIdentifier DomainRidSid(int rid)
        {
            if (DomainSid == null) return null;
            return new SecurityIdentifier(DomainSid.Value + "-" + rid.ToString(CultureInfo.InvariantCulture));
        }
    }
}
