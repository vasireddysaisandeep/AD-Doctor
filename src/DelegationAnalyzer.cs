using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ADDoctor
{
    /// <summary>One delegated permission: who (trustee) may do what (permission) to which objects (applies to), granted where (target).</summary>
    public class DelegationEntry
    {
        public string Trustee, TrusteeSid, TrusteeKind, TrusteeDn;
        public bool Allow, DefaultTrustee, ReadOnly, Sensitive, Inherits;
        public string Permission, AppliesTo, TargetDn, TargetName, TargetKind;
        public int Mask;
    }

    /// <summary>One delegated permission as it reaches one user: held directly, or through the group named in Via.</summary>
    public class UserGrant
    {
        public string User, Sam, UserDn, Via;
        public bool Disabled;
        public DelegationEntry Entry;
    }

    public class DelegationScan
    {
        public List<DelegationEntry> Entries = new List<DelegationEntry>();
        public int ObjectsScanned, Unreadable;
        public bool Deep;
        public DateTime Generated = DateTime.Now;
        public List<string> Errors = new List<string>();
    }

    /// <summary>
    /// Reads the access control lists on the domain root, OUs and containers (optionally on every user, group and computer)
    /// and turns the explicitly granted entries into readable delegations. Inherited entries are skipped: each one is
    /// reported once, where it was granted, together with what it applies to.
    /// </summary>
    public static class DelegationAnalyzer
    {
        class RawAce
        {
            public string TargetDn, TargetName, TargetKind;
            public SecurityIdentifier Sid;
            public bool Allow;
            public int Mask;
            public Guid ObjType, InhType;
            public AceFlags Flags;
        }

        class GuidName
        {
            public string Schema;     // lDAPDisplayName of an attribute or class
            public bool IsClass;
            public string Right;      // display name of an extended right / property set / validated write
            public string RightCn;
        }

        const int Full = 0xF01FF;
        const int ReadBits = 0x10 | 0x4 | 0x80 | 0x20000;   // read property, list contents, list object, read permissions

        // default principals that hold rights in every domain (hidden unless asked for)
        static readonly int[] DefaultRids = { 498, 500, 512, 516, 517, 518, 519, 520, 521, 522, 526, 527, 553 };

        static readonly HashSet<string> SensitiveAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "member", "servicePrincipalName", "userAccountControl", "msDS-AllowedToActOnBehalfOfOtherIdentity", "msDS-AllowedToDelegateTo",
            "msDS-KeyCredentialLink", "gPLink", "scriptPath", "nTSecurityDescriptor", "sIDHistory", "primaryGroupID"
        };

        static readonly HashSet<string> SensitiveRights = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "User-Force-Change-Password", "DS-Replication-Get-Changes", "DS-Replication-Get-Changes-All", "DS-Replication-Get-Changes-In-Filtered-Set"
        };

        static readonly object CacheLock = new object();
        static AdConnection cacheConn;
        static DelegationScan cacheStd, cacheDeep;

        public static void Invalidate()
        {
            lock (CacheLock) { cacheStd = null; cacheDeep = null; }
            lock (MemberCache) MemberCache.Clear();
        }

        // ------------------------------------------------------------ per-user view

        const int MaxMembers = 5000, MaxGrants = 100000;
        static readonly Dictionary<string, List<string[]>> MemberCache = new Dictionary<string, List<string[]>>(StringComparer.OrdinalIgnoreCase);   // group DN -> { display, sam, dn, disabled }
        static AdConnection memberConn;

        /// <summary>User members of a group: nested groups included, plus accounts that use it as their primary group.</summary>
        static List<string[]> Members(AdConnection c, DelegationEntry e)
        {
            lock (MemberCache)
            {
                if (memberConn != c) { MemberCache.Clear(); memberConn = c; }
                List<string[]> hit;
                if (MemberCache.TryGetValue(e.TrusteeDn, out hit)) return hit;
            }
            List<string[]> res = new List<string[]>();
            bool inDomain = c.DomainSid != null && e.TrusteeSid.StartsWith(c.DomainSid.Value + "-", StringComparison.OrdinalIgnoreCase);
            string rid = e.TrusteeSid.Substring(e.TrusteeSid.LastIndexOf('-') + 1);
            string filter = "(&(objectCategory=person)(objectClass=user)(|(memberOf:1.2.840.113556.1.4.1941:=" + AdDecode.LdapEscape(e.TrusteeDn) + ")" +
                            (inDomain ? "(primaryGroupID=" + rid + ")" : "") + "))";
            try
            {
                foreach (AdRow r in c.Search(c.DomainDn, filter, new string[] { "name", "displayName", "sAMAccountName", "distinguishedName", "userAccountControl" },
                    SearchScope.Subtree, MaxMembers))
                    res.Add(new string[] { r.Str("displayName").Length > 0 ? r.Str("displayName") : r.Str("name"), r.Str("sAMAccountName"), r.Str("distinguishedName"),
                        (r.Int("userAccountControl") & 2) != 0 ? "1" : "" });
            }
            catch { }
            lock (MemberCache) MemberCache[e.TrusteeDn] = res;
            return res;
        }

        /// <summary>
        /// Turns "group X may do Y" into one row per user who ends up with the right. Entries whose trustee is a computer,
        /// service account or well-known principal have no user to show and are counted in the notes.
        /// </summary>
        public static List<UserGrant> ExpandToUsers(AdConnection c, List<DelegationEntry> entries, List<string> notes)
        {
            List<UserGrant> list = new List<UserGrant>();
            int skipped = 0;
            bool truncatedGroup = false, truncatedList = false;
            foreach (DelegationEntry e in entries)
            {
                if (list.Count >= MaxGrants) { truncatedList = true; break; }
                if (e.TrusteeKind == "User")
                {
                    UserGrant g = new UserGrant();
                    int bs = e.Trustee.IndexOf('\\');
                    g.User = e.Trustee; g.Sam = bs >= 0 ? e.Trustee.Substring(bs + 1) : e.Trustee;
                    g.UserDn = e.TrusteeDn; g.Via = "Direct"; g.Entry = e;
                    list.Add(g);
                }
                else if (e.TrusteeKind == "Group" && !string.IsNullOrEmpty(e.TrusteeDn))
                {
                    List<string[]> members = Members(c, e);
                    if (members.Count >= MaxMembers) truncatedGroup = true;
                    foreach (string[] m in members)
                    {
                        UserGrant g = new UserGrant();
                        g.User = m[0] + "   (" + m[1] + ")"; g.Sam = m[1]; g.UserDn = m[2]; g.Disabled = m[3] == "1";
                        g.Via = e.Trustee; g.Entry = e;
                        list.Add(g);
                    }
                }
                else skipped++;
            }
            list.Sort(delegate (UserGrant x, UserGrant y)
            {
                int n = string.Compare(x.User, y.User, StringComparison.OrdinalIgnoreCase);
                return n != 0 ? n : string.Compare(x.Entry.TargetName, y.Entry.TargetName, StringComparison.OrdinalIgnoreCase);
            });
            if (skipped > 0) notes.Add(skipped + " entr" + (skipped == 1 ? "y is" : "ies are") + " held by computers, service accounts or well-known principals and not listed per user.");
            if (truncatedGroup) notes.Add("At least one group has more than " + MaxMembers + " users; only the first " + MaxMembers + " are listed for it.");
            if (truncatedList) notes.Add("The list was cut off at " + MaxGrants.ToString("N0", CultureInfo.CurrentCulture) + " rows; use the filters to narrow it down.");
            return list;
        }

        public static DelegationScan Load(AdConnection c, bool deep, bool force)
        {
            lock (CacheLock)
            {
                if (cacheConn != c) { cacheConn = c; cacheStd = null; cacheDeep = null; }
                DelegationScan cached = deep ? cacheDeep : cacheStd;
                if (!force && cached != null && (DateTime.Now - cached.Generated).TotalMinutes < 10) return cached;
                DelegationScan s = Scan(c, deep);
                if (deep) cacheDeep = s; else cacheStd = s;
                return s;
            }
        }

        // ------------------------------------------------------------ scan

        static void Collect(AdConnection c, DelegationScan scan, string what, string baseDn, string filter, SearchScope scope, bool leaf, List<RawAce> aces)
        {
            try
            {
                foreach (AdRow r in c.SearchWithDacl(baseDn, filter, new string[] { "distinguishedName", "name", "objectClass" }, scope))
                {
                    scan.ObjectsScanned++;
                    Parse(r, c, leaf, aces, scan);
                }
            }
            catch (Exception ex) { scan.Errors.Add(what + ": " + ex.Message.Trim()); }
        }

        static DelegationScan Scan(AdConnection c, bool deep)
        {
            DelegationScan scan = new DelegationScan();
            scan.Deep = deep;
            List<RawAce> aces = new List<RawAce>();

            Collect(c, scan, "Domain root", c.DomainDn, "(objectClass=*)", SearchScope.Base, false, aces);
            Collect(c, scan, "Organizational units", c.DomainDn, "(objectCategory=organizationalUnit)", SearchScope.Subtree, false, aces);
            Collect(c, scan, "Containers", c.DomainDn, "(|(objectClass=container)(objectClass=builtinDomain))", SearchScope.OneLevel, false, aces);
            Collect(c, scan, "AdminSDHolder", "CN=AdminSDHolder,CN=System," + c.DomainDn, "(objectClass=*)", SearchScope.Base, false, aces);
            if (deep)
                Collect(c, scan, "Users, groups and computers", c.DomainDn,
                    "(|(&(objectCategory=person)(objectClass=user))(objectCategory=computer)(objectCategory=group))", SearchScope.Subtree, true, aces);

            // names for the object-type GUIDs and the trustees
            HashSet<Guid> guids = new HashSet<Guid>();
            Dictionary<string, SecurityIdentifier> sids = new Dictionary<string, SecurityIdentifier>(StringComparer.OrdinalIgnoreCase);
            foreach (RawAce a in aces)
            {
                if (a.ObjType != Guid.Empty) guids.Add(a.ObjType);
                if (a.InhType != Guid.Empty) guids.Add(a.InhType);
                sids[a.Sid.Value] = a.Sid;
            }
            Dictionary<Guid, GuidName> names = ResolveGuids(c, guids, scan);
            Dictionary<string, AdRow> resolved = c.ResolveSids(sids.Values, new string[] { "sAMAccountName", "name", "objectClass", "distinguishedName" });
            Dictionary<string, string[]> trustees = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);   // sid -> name, kind, dn

            foreach (RawAce a in aces)
            {
                string[] t;
                if (!trustees.TryGetValue(a.Sid.Value, out t))
                {
                    t = TrusteeInfo(c, a.Sid, resolved);
                    trustees[a.Sid.Value] = t;
                }
                DelegationEntry e = new DelegationEntry();
                e.TrusteeSid = a.Sid.Value;
                e.Trustee = t[0]; e.TrusteeKind = t[1]; e.TrusteeDn = t[2];
                e.DefaultTrustee = IsDefaultTrustee(a.Sid);
                e.Allow = a.Allow;
                e.Mask = a.Mask;
                bool sensitive;
                e.Permission = Describe(a, names, out sensitive);
                e.Sensitive = sensitive && a.Allow;
                e.ReadOnly = (Normalize(a.Mask) & ~ReadBits) == 0;
                e.Inherits = (a.Flags & AceFlags.ContainerInherit) != 0;
                e.AppliesTo = AppliesTo(a, names);
                e.TargetDn = a.TargetDn; e.TargetName = a.TargetName; e.TargetKind = a.TargetKind;
                scan.Entries.Add(e);
            }
            scan.Entries.Sort(delegate (DelegationEntry x, DelegationEntry y)
            {
                int n = string.Compare(x.Trustee, y.Trustee, StringComparison.OrdinalIgnoreCase);
                if (n != 0) return n;
                n = string.Compare(x.TargetName, y.TargetName, StringComparison.OrdinalIgnoreCase);
                return n != 0 ? n : string.Compare(x.Permission, y.Permission, StringComparison.OrdinalIgnoreCase);
            });
            scan.Generated = DateTime.Now;
            return scan;
        }

        static void Parse(AdRow r, AdConnection c, bool leaf, List<RawAce> into, DelegationScan scan)
        {
            byte[] sd = r.Bytes("nTSecurityDescriptor");
            if (sd == null) { scan.Unreadable++; return; }
            RawSecurityDescriptor raw;
            try { raw = new RawSecurityDescriptor(sd, 0); }
            catch { scan.Unreadable++; return; }
            if (raw.DiscretionaryAcl == null) return;

            string dn = r.Str("distinguishedName");
            List<string> cls = r.GetStrings("objectClass");
            string kind, name;
            if (cls.Contains("domainDNS")) { kind = "Domain"; name = c.DomainDns + "  (domain root)"; }
            else if (cls.Contains("organizationalUnit")) { kind = "OU"; name = AdDecode.ContainerPath(dn); }
            else if (cls.Contains("computer")) { kind = "Computer"; name = r.Str("name") + "   (" + AdDecode.ContainerPath(AdDecode.ParentDn(dn)) + ")"; }
            else if (cls.Contains("group")) { kind = "Group"; name = r.Str("name") + "   (" + AdDecode.ContainerPath(AdDecode.ParentDn(dn)) + ")"; }
            else if (cls.Contains("user")) { kind = "User"; name = r.Str("name") + "   (" + AdDecode.ContainerPath(AdDecode.ParentDn(dn)) + ")"; }
            else { kind = "Container"; name = AdDecode.ContainerPath(dn); }
            if (dn.StartsWith("CN=AdminSDHolder,", StringComparison.OrdinalIgnoreCase)) name = "AdminSDHolder  (template for protected admin accounts)";

            foreach (GenericAce g in raw.DiscretionaryAcl)
            {
                if ((g.AceFlags & AceFlags.Inherited) != 0) continue;
                QualifiedAce q = g as QualifiedAce;
                if (q == null) continue;
                if (q.AceQualifier != AceQualifier.AccessAllowed && q.AceQualifier != AceQualifier.AccessDenied) continue;
                // every user/group/computer carries the same schema-default entries; on leaf objects keep only real delegations
                if (leaf && (IsDefaultTrustee(q.SecurityIdentifier) || (Normalize(q.AccessMask) & ~ReadBits) == 0)) continue;

                RawAce a = new RawAce();
                a.TargetDn = dn; a.TargetName = name; a.TargetKind = kind;
                a.Sid = q.SecurityIdentifier;
                a.Allow = q.AceQualifier == AceQualifier.AccessAllowed;
                a.Mask = q.AccessMask;
                a.Flags = g.AceFlags;
                ObjectAce o = g as ObjectAce;
                if (o != null)
                {
                    if ((o.ObjectAceFlags & ObjectAceFlags.ObjectAceTypePresent) != 0) a.ObjType = o.ObjectAceType;
                    if ((o.ObjectAceFlags & ObjectAceFlags.InheritedObjectAceTypePresent) != 0) a.InhType = o.InheritedObjectAceType;
                }
                into.Add(a);
            }
        }

        // ------------------------------------------------------------ decoding

        /// <summary>Maps generic rights onto the directory-specific bits and drops everything else.</summary>
        static int Normalize(int mask)
        {
            int m = mask;
            if ((mask & 0x10000000) != 0) m |= Full;                      // GENERIC_ALL
            if ((mask & 0x40000000) != 0) m |= 0x20028;                   // GENERIC_WRITE
            if ((mask & unchecked((int)0x80000000)) != 0) m |= 0x20094;   // GENERIC_READ
            if ((mask & 0x20000000) != 0) m |= 0x20004;                   // GENERIC_EXECUTE
            return m & Full;
        }

        static string Describe(RawAce a, Dictionary<Guid, GuidName> names, out bool sensitive)
        {
            sensitive = false;
            int m = Normalize(a.Mask);
            bool hasType = a.ObjType != Guid.Empty;
            GuidName n = null;
            if (hasType) names.TryGetValue(a.ObjType, out n);
            string schema = n != null ? n.Schema : null;
            string right = n != null ? n.Right : null;
            string fallback = hasType ? a.ObjType.ToString("B") : "";
            List<string> parts = new List<string>();

            if (!hasType && m == Full)
            {
                sensitive = true;
                return "Full control";
            }

            bool cc = (m & 0x1) != 0, dc = (m & 0x2) != 0;
            if (cc || dc)
                parts.Add((cc && dc ? "Create/delete " : cc ? "Create " : "Delete ") + (hasType ? (schema ?? fallback) + " objects" : "all child objects"));

            bool rp = (m & 0x10) != 0, wp = (m & 0x20) != 0;
            if (rp || wp)
            {
                string verb = wp ? (rp ? "Read/write " : "Write ") : "Read ";
                string prop;
                if (!hasType) prop = "all properties";
                else if (schema != null) prop = schema;
                else if (right != null) prop = "property set '" + right + "'";
                else prop = fallback;
                parts.Add(verb + prop);
                if (wp && (!hasType || (schema != null && SensitiveAttrs.Contains(schema)))) sensitive = true;
            }

            if ((m & 0x8) != 0)
                parts.Add(hasType ? "Validated write: " + (right ?? schema ?? fallback) : "All validated writes");

            if ((m & 0x100) != 0)
            {
                if (!hasType) { parts.Add("All extended rights (reset password, replication, ...)"); sensitive = true; }
                else
                {
                    parts.Add(right ?? schema ?? fallback);
                    if (n != null && n.RightCn != null && SensitiveRights.Contains(n.RightCn)) sensitive = true;
                }
            }

            if ((m & 0x10000) != 0) parts.Add("Delete");
            if ((m & 0x40) != 0) parts.Add("Delete subtree");
            if ((m & 0x40000) != 0) { parts.Add("Modify permissions"); sensitive = true; }
            if ((m & 0x80000) != 0) { parts.Add("Modify owner"); sensitive = true; }
            if ((m & 0x4) != 0) parts.Add("List contents");
            if ((m & 0x80) != 0) parts.Add("List object");
            if ((m & 0x20000) != 0) parts.Add("Read permissions");

            return parts.Count > 0 ? string.Join("; ", parts.ToArray()) : "(no directory rights, mask 0x" + a.Mask.ToString("X", CultureInfo.InvariantCulture) + ")";
        }

        static string AppliesTo(RawAce a, Dictionary<Guid, GuidName> names)
        {
            bool inherit = (a.Flags & AceFlags.ContainerInherit) != 0;
            if (!inherit) return "This object only";
            string cls = null;
            if (a.InhType != Guid.Empty)
            {
                GuidName n;
                cls = names.TryGetValue(a.InhType, out n) && n.Schema != null ? n.Schema : a.InhType.ToString("B");
            }
            string s = cls != null ? "Descendant " + cls + " objects"
                     : (a.Flags & AceFlags.InheritOnly) != 0 ? "All descendant objects" : "This object and all descendants";
            if ((a.Flags & AceFlags.NoPropagateInherit) != 0) s += " (direct children only)";
            return s;
        }

        // ------------------------------------------------------------ names

        static string GuidFilter(Guid g)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (byte b in g.ToByteArray()) sb.Append('\\').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>Looks the GUIDs up in the schema (attributes, classes) and in Extended-Rights (rights, property sets, validated writes).</summary>
        static Dictionary<Guid, GuidName> ResolveGuids(AdConnection c, HashSet<Guid> guids, DelegationScan scan)
        {
            Dictionary<Guid, GuidName> map = new Dictionary<Guid, GuidName>();
            foreach (Guid g in guids) map[g] = new GuidName();
            List<Guid> all = new List<Guid>(guids);
            string schemaDn = "CN=Schema," + c.ConfigDn, rightsDn = "CN=Extended-Rights," + c.ConfigDn;
            bool failed = false;
            for (int i = 0; i < all.Count; i += 25)
            {
                System.Text.StringBuilder fs = new System.Text.StringBuilder("(|"), fr = new System.Text.StringBuilder("(|");
                for (int j = i; j < Math.Min(i + 25, all.Count); j++)
                {
                    fs.Append("(schemaIDGUID=").Append(GuidFilter(all[j])).Append(')');
                    fr.Append("(rightsGuid=").Append(all[j].ToString("D")).Append(')');
                }
                fs.Append(')'); fr.Append(')');
                try
                {
                    foreach (AdRow r in c.Search(schemaDn, fs.ToString(), new string[] { "lDAPDisplayName", "schemaIDGUID", "objectClass" }, SearchScope.OneLevel, 0))
                    {
                        byte[] b = r.Bytes("schemaIDGUID");
                        GuidName n;
                        if (b == null || b.Length != 16 || !map.TryGetValue(new Guid(b), out n)) continue;
                        n.Schema = r.Str("lDAPDisplayName");
                        n.IsClass = r.GetStrings("objectClass").Contains("classSchema");
                    }
                }
                catch { failed = true; }
                try
                {
                    foreach (AdRow r in c.Search(rightsDn, fr.ToString(), new string[] { "rightsGuid", "displayName", "name" }, SearchScope.OneLevel, 0))
                    {
                        Guid g;
                        GuidName n;
                        if (!Guid.TryParse(r.Str("rightsGuid"), out g) || !map.TryGetValue(g, out n)) continue;
                        n.RightCn = r.Str("name");
                        n.Right = r.Str("displayName").Length > 0 ? r.Str("displayName") : n.RightCn;
                    }
                }
                catch { failed = true; }
            }
            if (failed) scan.Errors.Add("Some permission names could not be looked up in the schema; they are shown as GUIDs");
            return map;
        }

        static bool IsDefaultTrustee(SecurityIdentifier sid)
        {
            string s = sid.Value;
            if (!s.StartsWith("S-1-5-21-", StringComparison.Ordinal)) return true;   // well-known, NT AUTHORITY and BUILTIN principals
            int rid;
            int.TryParse(s.Substring(s.LastIndexOf('-') + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out rid);
            return Array.IndexOf(DefaultRids, rid) >= 0;
        }

        static string[] TrusteeInfo(AdConnection c, SecurityIdentifier sid, Dictionary<string, AdRow> resolved)
        {
            string name = c.SidToName(sid, resolved);
            AdRow r;
            if (resolved.TryGetValue(sid.Value, out r))
            {
                List<string> cls = r.GetStrings("objectClass");
                string kind = cls.Contains("msDS-GroupManagedServiceAccount") ? "gMSA" : cls.Contains("computer") ? "Computer" : cls.Contains("group") ? "Group"
                            : cls.Contains("user") ? "User" : cls.Contains("foreignSecurityPrincipal") ? "Foreign" : "Other";
                return new string[] { name, kind, r.Str("distinguishedName") };
            }
            // a SID that resolves to nothing usually belongs to a deleted account: the permission is left over
            return new string[] { name, name == sid.Value ? "Orphaned SID" : "Well-known", "" };
        }

        /// <summary>The SIDs a principal acts with: its own, every group it is in (nested included) and, for accounts, Everyone / Authenticated Users.</summary>
        public static HashSet<string> PrincipalSids(AdConnection c, ObjectDetails d)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            byte[] own = d.Row.Bytes("objectSid");
            if (own != null) set.Add(new SecurityIdentifier(own, 0).Value);
            foreach (object o in d.Row.GetAll("tokenGroups"))
            {
                byte[] t = o as byte[];
                if (t != null) set.Add(new SecurityIdentifier(t, 0).Value);
            }
            if (d.Kind == AdObjectKind.Group)
            {
                try
                {
                    foreach (AdRow g in c.Search(c.DomainDn, "(member:1.2.840.113556.1.4.1941:=" + AdDecode.LdapEscape(d.Dn) + ")",
                        new string[] { "objectSid" }, SearchScope.Subtree, 0))
                    {
                        byte[] b = g.Bytes("objectSid");
                        if (b != null) set.Add(new SecurityIdentifier(b, 0).Value);
                    }
                }
                catch { }
            }
            else
            {
                set.Add("S-1-1-0");
                set.Add("S-1-5-11");
            }
            return set;
        }
    }
}
