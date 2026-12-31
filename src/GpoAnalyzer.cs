using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ADDoctor
{
    /// <summary>GPO inventory, link/precedence simulation, filtering checks and SYSVOL consistency.</summary>
    public static class GpoAnalyzer
    {
        public class LinkHolder
        {
            public string Dn;
            public string Name;
            public bool BlockInheritance;
            public List<GpoLink> Links = new List<GpoLink>();
        }

        static readonly Guid ApplyGroupPolicy = new Guid("edacfd8f-ffb3-11d1-b41d-00a0c968f939");
        static readonly Regex LinkRx = new Regex(@"\[LDAP://(?<dn>[^;\]]+);(?<opt>\d+)\]", RegexOptions.IgnoreCase);
        static readonly Regex GuidRx = new Regex(@"\{[0-9a-fA-F\-]{36}\}");

        static readonly object CacheLock = new object();
        static AdConnection cacheConn;
        static DateTime cacheTime;
        static List<GpoInfo> cacheGpos;
        static Dictionary<string, LinkHolder> cacheHolders;
        static Dictionary<string, GpoInfo> cacheByGuid;

        public static void Invalidate() { lock (CacheLock) { cacheGpos = null; } }

        public static List<GpoInfo> LoadAll(AdConnection c, bool force)
        {
            lock (CacheLock)
            {
                if (!force && cacheGpos != null && cacheConn == c && (DateTime.Now - cacheTime).TotalSeconds < 120)
                    return cacheGpos;
                Build(c);
                return cacheGpos;
            }
        }

        static void Build(AdConnection c)
        {
            string policiesDn = "CN=Policies,CN=System," + c.DomainDn;
            List<GpoInfo> gpos = new List<GpoInfo>();
            Dictionary<string, GpoInfo> byGuid = new Dictionary<string, GpoInfo>(StringComparer.OrdinalIgnoreCase);

            // WMI filters
            Dictionary<string, AdRow> wmi = new Dictionary<string, AdRow>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (AdRow w in c.Search("CN=SOM,CN=WMIPolicy,CN=System," + c.DomainDn, "(objectClass=msWMI-Som)",
                    new string[] { "msWMI-ID", "msWMI-Name", "msWMI-Parm2" }, SearchScope.OneLevel, 0))
                    wmi[w.Str("msWMI-ID")] = w;
            }
            catch { }

            // GPO objects incl. DACL
            HashSet<string> allSids = new HashSet<string>();
            using (DirectoryEntry e = c.Entry(policiesDn))
            using (DirectorySearcher s = new DirectorySearcher(e))
            {
                s.Filter = "(objectClass=groupPolicyContainer)";
                s.SearchScope = SearchScope.OneLevel;
                s.PageSize = 500;
                s.SecurityMasks = SecurityMasks.Dacl;
                foreach (string p in new string[] { "displayName", "name", "distinguishedName", "flags", "versionNumber", "gPCFileSysPath",
                    "gPCWQLFilter", "gPCMachineExtensionNames", "gPCUserExtensionNames", "whenCreated", "whenChanged", "nTSecurityDescriptor" })
                    s.PropertiesToLoad.Add(p);
                using (SearchResultCollection res = s.FindAll())
                {
                    foreach (SearchResult sr in res)
                    {
                        AdRow r = AdRow.From(sr);
                        GpoInfo g = new GpoInfo();
                        g.Guid = r.Str("name").ToUpperInvariant();
                        g.DisplayName = r.Str("displayName");
                        g.DistinguishedName = r.Str("distinguishedName");
                        g.Flags = r.Int("flags");
                        int v = r.Int("versionNumber");
                        g.AdUserVersion = (v >> 16) & 0xFFFF;
                        g.AdComputerVersion = v & 0xFFFF;
                        g.FileSysPath = r.Str("gPCFileSysPath");
                        g.WmiFilterRaw = r.Str("gPCWQLFilter");
                        g.MachineExtensions = r.Str("gPCMachineExtensionNames");
                        g.UserExtensions = r.Str("gPCUserExtensionNames");
                        g.Created = r.Date("whenCreated");
                        g.Changed = r.Date("whenChanged");
                        if (g.WmiFilterRaw.Length > 0)
                        {
                            Match m = GuidRx.Match(g.WmiFilterRaw);
                            AdRow w;
                            if (m.Success && wmi.TryGetValue(m.Value, out w))
                            {
                                g.WmiFilterName = w.Str("msWMI-Name");
                                g.WmiFilterQuery = ParseWql(w.Str("msWMI-Parm2"));
                            }
                            else g.WmiFilterName = "(missing filter " + (m.Success ? m.Value : g.WmiFilterRaw) + ")";
                        }
                        byte[] sd = r.Bytes("nTSecurityDescriptor");
                        if (sd != null) ParsePermissions(g, sd, allSids);
                        gpos.Add(g);
                        byGuid[g.Guid] = g;
                    }
                }
            }

            // trustee names
            List<SecurityIdentifier> sidList = new List<SecurityIdentifier>();
            foreach (string s in allSids) sidList.Add(new SecurityIdentifier(s));
            Dictionary<string, AdRow> names = c.ResolveSids(sidList, new string[] { "sAMAccountName", "name" });
            foreach (GpoInfo g in gpos)
                foreach (GpoPermission p in g.Permissions)
                    p.Trustee = c.SidToName(new SecurityIdentifier(p.Sid), names);

            // link holders (domain, OUs, sites)
            Dictionary<string, LinkHolder> holders = new Dictionary<string, LinkHolder>(StringComparer.OrdinalIgnoreCase);
            List<AdRow> holderRows = new List<AdRow>();
            string[] hp = { "distinguishedName", "name", "gPLink", "gPOptions" };
            holderRows.AddRange(c.Search(c.DomainDn, "(|(gPLink=*)(gPOptions=*))", hp, SearchScope.Subtree, 0));
            try { holderRows.AddRange(c.Search("CN=Sites," + c.ConfigDn, "(&(objectClass=site)(gPLink=*))", hp, SearchScope.OneLevel, 0)); }
            catch { }
            foreach (AdRow r in holderRows)
            {
                LinkHolder h = new LinkHolder();
                h.Dn = r.Str("distinguishedName");
                h.Name = h.Dn.Equals(c.DomainDn, StringComparison.OrdinalIgnoreCase) ? c.DomainDns : AdDecode.ContainerPath(h.Dn);
                if (h.Dn.IndexOf("CN=Sites,", StringComparison.OrdinalIgnoreCase) >= 0) h.Name = "Site: " + r.Str("name");
                h.BlockInheritance = r.Int("gPOptions") == 1;
                MatchCollection mc = LinkRx.Matches(r.Str("gPLink"));
                for (int i = 0; i < mc.Count; i++)
                {
                    Match gm = GuidRx.Match(mc[i].Groups["dn"].Value);
                    if (!gm.Success) continue;
                    int opt = int.Parse(mc[i].Groups["opt"].Value, CultureInfo.InvariantCulture);
                    GpoLink l = new GpoLink();
                    l.GpoGuid = gm.Value.ToUpperInvariant();
                    l.TargetDn = h.Dn;
                    l.TargetName = h.Name;
                    l.LinkEnabled = (opt & 1) == 0;
                    l.Enforced = (opt & 2) != 0;
                    l.LinkOrder = mc.Count - i;    // last entry in gPLink = link order 1
                    l.TargetBlocksInheritance = h.BlockInheritance;
                    GpoInfo g;
                    l.GpoName = byGuid.TryGetValue(l.GpoGuid, out g) ? g.DisplayName : "(missing GPO " + l.GpoGuid + ")";
                    if (g != null) g.Links.Add(l);
                    h.Links.Add(l);
                }
                holders[h.Dn] = h;
            }

            gpos.Sort(delegate (GpoInfo a, GpoInfo b) { return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase); });
            cacheGpos = gpos;
            cacheByGuid = byGuid;
            cacheHolders = holders;
            cacheConn = c;
            cacheTime = DateTime.Now;
        }

        static string ParseWql(string parm2)
        {
            // format: count;3;len;namespace-len;namespace;query-len;query;...  -> pull out anything that looks like a query
            if (string.IsNullOrEmpty(parm2)) return "";
            List<string> q = new List<string>();
            string[] parts = parm2.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].TrimStart().StartsWith("select", StringComparison.OrdinalIgnoreCase))
                {
                    string ns = i >= 1 ? parts[i - 1] : "";
                    q.Add(parts[i].Trim() + (ns.IndexOf('\\') >= 0 || ns.IndexOf("root", StringComparison.OrdinalIgnoreCase) >= 0 ? "   [" + ns + "]" : ""));
                }
            }
            return q.Count > 0 ? string.Join("  AND  ", q.ToArray()) : parm2;
        }

        static void ParsePermissions(GpoInfo g, byte[] sd, HashSet<string> allSids)
        {
            ActiveDirectorySecurity sec = new ActiveDirectorySecurity();
            sec.SetSecurityDescriptorBinaryForm(sd, AccessControlSections.Access);
            Dictionary<string, GpoPermission> map = new Dictionary<string, GpoPermission>();
            foreach (ActiveDirectoryAccessRule rule in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if ((rule.PropagationFlags & PropagationFlags.InheritOnly) != 0) continue;
                SecurityIdentifier sid = rule.IdentityReference as SecurityIdentifier;
                if (sid == null) continue;
                bool allow = rule.AccessControlType == AccessControlType.Allow;
                string key = sid.Value + (allow ? "|A" : "|D");
                GpoPermission p;
                if (!map.TryGetValue(key, out p))
                {
                    p = new GpoPermission();
                    p.Sid = sid.Value; p.Allow = allow; p.Trustee = sid.Value; p.Inherited = rule.IsInherited;
                    map[key] = p;
                    g.Permissions.Add(p);
                    allSids.Add(sid.Value);
                }
                ActiveDirectoryRights rights = rule.ActiveDirectoryRights;
                bool anyObject = rule.ObjectType == Guid.Empty;
                if ((rights & ActiveDirectoryRights.GenericAll) == ActiveDirectoryRights.GenericAll) { p.Read = true; p.Edit = true; if (anyObject) p.Apply = true; }
                if ((rights & ActiveDirectoryRights.ExtendedRight) != 0 && (anyObject || rule.ObjectType == ApplyGroupPolicy)) p.Apply = true;
                if ((rights & ActiveDirectoryRights.ReadProperty) != 0 && anyObject) p.Read = true;
                if ((rights & (ActiveDirectoryRights.WriteProperty | ActiveDirectoryRights.WriteDacl | ActiveDirectoryRights.WriteOwner)) != 0) p.Edit = true;
            }
        }

        public static GpoInfo FindByGuid(AdConnection c, string guid)
        {
            LoadAll(c, false);
            GpoInfo g;
            lock (CacheLock) { return cacheByGuid != null && cacheByGuid.TryGetValue(guid, out g) ? g : null; }
        }

        // ------------------------------------------------------------ applied GPO simulation

        public static void ComputeApplied(AdConnection c, ObjectDetails d, List<SecurityIdentifier> targetSids, bool isComputer)
        {
            LoadAll(c, false);
            Dictionary<string, LinkHolder> holders;
            Dictionary<string, GpoInfo> byGuid;
            lock (CacheLock) { holders = cacheHolders; byGuid = cacheByGuid; }

            // container chain: domain first, then OUs down to the object's parent
            List<string> chain = new List<string>();
            string cur = AdDecode.ParentDn(d.Dn);
            while (cur != null)
            {
                chain.Insert(0, cur);
                if (cur.Equals(c.DomainDn, StringComparison.OrdinalIgnoreCase)) break;
                cur = AdDecode.ParentDn(cur);
            }

            List<string> blockedAt = new List<string>();
            List<GpoLink> precedence = Precedence(chain, holders, blockedAt);

            HashSet<string> sidSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SecurityIdentifier s in targetSids) sidSet.Add(s.Value);
            sidSet.Add("S-1-1-0");   // Everyone
            sidSet.Add("S-1-5-11");  // Authenticated Users
            string domainComputers = c.DomainRidSid(515) != null ? c.DomainRidSid(515).Value : "";

            int prec = 1;
            int orphaned = 0, denied = 0;
            foreach (GpoLink l in precedence)
            {
                AppliedGpo a = new AppliedGpo();
                a.Precedence = prec++;
                a.GpoGuid = l.GpoGuid;
                a.GpoName = l.GpoName;
                a.LinkedAt = l.TargetName + "  (link order " + l.LinkOrder + ")";
                a.Enforced = l.Enforced;
                GpoInfo g;
                byGuid.TryGetValue(l.GpoGuid, out g);

                if (!l.LinkEnabled) a.Status = "Not applied: link disabled";
                else if (g == null) { a.Status = "Not applied: GPO no longer exists (broken link)"; orphaned++; }
                else if (isComputer ? !g.ComputerSideEnabled : !g.UserSideEnabled)
                    a.Status = "Not applied: " + (isComputer ? "computer" : "user") + " settings disabled in GPO";
                else
                {
                    bool applyAllow = false, applyDeny = false, read = false, readDeny = false, computersRead = false;
                    foreach (GpoPermission p in g.Permissions)
                    {
                        bool mine = sidSet.Contains(p.Sid);
                        if (mine && p.Apply) { if (p.Allow) applyAllow = true; else applyDeny = true; }
                        if (mine && p.Read) { if (p.Allow) read = true; else readDeny = true; }
                        if (p.Allow && p.Read && (p.Sid == "S-1-5-11" || p.Sid == domainComputers || p.Sid == "S-1-1-0")) computersRead = true;
                    }
                    if (applyDeny || readDeny) { a.Status = "Denied: security filtering (Deny " + (applyDeny ? "Apply" : "Read") + ")"; denied++; }
                    else if (!applyAllow) { a.Status = "Not applied: security filtering (no Apply permission)"; denied++; }
                    else if (!read) { a.Status = "Not applied: missing Read permission"; denied++; }
                    else if (!isComputer && !computersRead) { a.Status = "Not applied: computers cannot read GPO (MS16-072)"; denied++; }
                    else
                    {
                        a.Applies = true;
                        int ver = isComputer ? g.AdComputerVersion : g.AdUserVersion;
                        string ext = isComputer ? g.MachineExtensions : g.UserExtensions;
                        if (!string.IsNullOrEmpty(g.WmiFilterName))
                            a.Status = "Applies only if WMI filter is true";
                        else if (ver == 0 && string.IsNullOrEmpty(ext))
                            a.Status = "Applied (no " + (isComputer ? "computer" : "user") + " settings in this GPO)";
                        else a.Status = "Applied";
                    }
                }
                if (g != null)
                {
                    a.WmiFilter = g.WmiFilterName ?? "";
                }
                d.AppliedGpos.Add(a);
            }

            StringBuilder note = new StringBuilder();
            note.Append("Simulated from AD: domain + OU links for ").Append(AdDecode.ContainerPath(AdDecode.ParentDn(d.Dn))).Append(". ");
            if (blockedAt.Count > 0) note.Append("Inheritance blocked at: ").Append(string.Join(", ", blockedAt.ToArray())).Append(". ");
            note.Append("Site-linked GPOs, loopback processing, WMI filter results and the local GPO depend on the device - confirm with 'gpresult /h report.html' on the client.");
            d.AppliedGpoNote = note.ToString();

            if (orphaned > 0)
                d.Add(Severity.Warning, orphaned + " broken GPO link(s) in this object's OU path",
                    "A link points to a GPO that no longer exists.", "Remove the stale link in GPMC; broken links slow down Group Policy processing.");
            if (denied > 0)
                d.Add(Severity.Info, denied + " linked GPO(s) filtered out by security", "See the Group Policy tab for which ones and why.",
                    "If one of them should apply, add the account (or one of its groups) with Read + Apply group policy on the GPO's Delegation tab.");
            if (blockedAt.Count > 0)
                d.Add(Severity.Info, "Block inheritance in OU path", string.Join(", ", blockedAt.ToArray()),
                    "Only enforced GPOs from above these OUs apply.");
        }

        // ------------------------------------------------------------ single GPO details

        public static ObjectDetails Load(AdConnection c, string dn)
        {
            // use the cache (rebuilding it is slow and blocks every other GPO lookup); reload only if this GPO is new
            GpoInfo shared = null;
            foreach (GpoInfo x in LoadAll(c, false)) if (x.DistinguishedName.Equals(dn, StringComparison.OrdinalIgnoreCase)) shared = x;
            if (shared == null)
                foreach (GpoInfo x in LoadAll(c, true)) if (x.DistinguishedName.Equals(dn, StringComparison.OrdinalIgnoreCase)) shared = x;
            if (shared == null) throw new InvalidOperationException("GPO not found: " + dn);
            // work on a private copy: SYSVOL / per-DC checks below must not modify the object other threads read from the cache
            GpoInfo g = shared.Copy();

            ObjectDetails d = new ObjectDetails();
            d.Kind = AdObjectKind.Gpo;
            d.Dn = dn;
            d.Gpo = g;
            d.Name = g.DisplayName;
            d.Sam = g.Guid;
            d.Row = c.FindBase(dn, new string[] { "*", "msDS-ReplAttributeMetaData", "canonicalName" }) ?? new AdRow();
            d.FillAttributes("msDS-ReplAttributeMetaData");
            d.FillReplication();

            ReadSysvol(g);
            CheckPerDc(c, g);

            // ---------------- findings
            if (g.Flags == 3)
                d.Add(Severity.Warning, "All settings disabled", "GPO status is 'All settings disabled'; it does nothing.", "Enable it in GPMC (GPO Status) or delete if obsolete.");
            else if (g.Flags != 0)
                d.Add(Severity.Info, g.StatusText, "", "");

            bool userHas = g.AdUserVersion > 0 || !string.IsNullOrEmpty(g.UserExtensions);
            bool compHas = g.AdComputerVersion > 0 || !string.IsNullOrEmpty(g.MachineExtensions);
            if (userHas && !g.UserSideEnabled)
                d.Add(Severity.Warning, "User settings exist but user side is disabled", "User Configuration settings in this GPO will never apply.", "Enable user configuration settings, or remove them.");
            if (compHas && !g.ComputerSideEnabled)
                d.Add(Severity.Warning, "Computer settings exist but computer side is disabled", "Computer Configuration settings will never apply.", "Enable computer configuration settings, or remove them.");
            if (!userHas && g.UserSideEnabled && compHas)
                d.Add(Severity.Info, "User side is empty", "Disable 'User configuration settings' to speed up processing slightly.", "");
            if (!compHas && g.ComputerSideEnabled && userHas)
                d.Add(Severity.Info, "Computer side is empty", "Disable 'Computer configuration settings' to speed up processing slightly.", "");
            if (!userHas && !compHas)
                d.Add(Severity.Warning, "GPO has no settings", "Both sides are empty (version 0).", "Delete it if unused.");

            // links
            if (g.Links.Count == 0)
                d.Add(Severity.Warning, "GPO is not linked", "Not linked to any site, domain or OU, so it applies to nobody.", "Link it where needed or delete it.");
            else
            {
                int enabled = 0;
                List<string> enf = new List<string>();
                List<string> blocked = new List<string>();
                foreach (GpoLink l in g.Links)
                {
                    if (l.LinkEnabled) enabled++;
                    if (l.Enforced) enf.Add(l.TargetName);
                    if (l.TargetBlocksInheritance) blocked.Add(l.TargetName);
                }
                if (enabled == 0)
                    d.Add(Severity.Warning, "All links are disabled", "The GPO is linked but every link is disabled.", "Enable the link in GPMC if it should apply.");
                if (enf.Count > 0)
                    d.Add(Severity.Info, "Enforced link(s)", string.Join(", ", enf.ToArray()), "Enforced GPOs override lower GPOs and ignore Block Inheritance.");
                if (blocked.Count > 0)
                    d.Add(Severity.Info, "Linked to OU(s) that block inheritance", string.Join(", ", blocked.ToArray()), "");
            }

            // SYSVOL / replication
            if (g.SysvolError != null)
                d.Add(Severity.Critical, "SYSVOL part of the GPO is not readable", g.SysvolError,
                    "The GPT folder is missing or inaccessible. Check \\\\" + c.DomainDns + "\\SYSVOL, DFSR replication and folder permissions.");
            else if (g.SysvolUserVersion != g.AdUserVersion || g.SysvolComputerVersion != g.AdComputerVersion)
                d.Add(Severity.Critical, "AD and SYSVOL versions differ", "AD: user " + g.AdUserVersion + " / computer " + g.AdComputerVersion +
                    ";  SYSVOL: user " + g.SysvolUserVersion + " / computer " + g.SysvolComputerVersion + ".",
                    "SYSVOL (DFSR) or AD replication has not finished, or is broken. Check 'dcdiag /test:dfsrevent', 'repadmin /replsummary' and the per-DC table on the Replication tab.");
            int bad = 0;
            foreach (GpoDcVersion v in g.DcVersions) if (!v.Match) bad++;
            if (bad > 0)
                d.Add(Severity.Warning, bad + " DC(s) have a different GPO version", "Clients using those DCs get old or incomplete settings.",
                    "See the per-DC version table. Usually replication latency; if it persists, troubleshoot DFSR/AD replication to those DCs.");

            // security filtering
            List<string> apply = new List<string>();
            List<string> deny = new List<string>();
            bool computersRead = false, authApply = false;
            string domainComputers = c.DomainRidSid(515) != null ? c.DomainRidSid(515).Value : "";
            foreach (GpoPermission p in g.Permissions)
            {
                if (p.Apply && p.Allow) apply.Add(p.Trustee);
                if (!p.Allow && (p.Apply || p.Read)) deny.Add(p.Trustee);
                if (p.Allow && p.Read && (p.Sid == "S-1-5-11" || p.Sid == domainComputers || p.Sid == "S-1-1-0")) computersRead = true;
                if (p.Allow && p.Apply && p.Sid == "S-1-5-11") authApply = true;
            }
            if (apply.Count == 0)
                d.Add(Severity.Warning, "Nobody has 'Apply group policy'", "Security filtering is empty, so the GPO applies to nobody.", "Add the target users/computers/groups to Security Filtering.");
            else if (!authApply)
                d.Add(Severity.Info, "Security filtering is restricted", "Applies only to: " + string.Join(", ", apply.ToArray()), "Users/computers must be members of these to receive the GPO.");
            if (!computersRead && userHas)
                d.Add(Severity.Critical, "Computers cannot read this GPO (MS16-072)", "Neither Authenticated Users nor Domain Computers have Read.",
                    "On the Delegation tab add 'Authenticated Users' (or 'Domain Computers') with Read only. Without it user settings silently do not apply.");
            if (deny.Count > 0)
                d.Add(Severity.Info, "Deny permissions present", string.Join(", ", deny.ToArray()), "Deny overrides Allow; these principals never receive the GPO.");

            // WMI
            if (!string.IsNullOrEmpty(g.WmiFilterName))
            {
                if (g.WmiFilterName.StartsWith("(missing", StringComparison.Ordinal))
                    d.Add(Severity.Warning, "WMI filter is missing", g.WmiFilterRaw, "The linked WMI filter was deleted; clients may not apply this GPO. Pick a new filter or set it to <none>.");
                else
                    d.Add(Severity.Info, "WMI filter: " + g.WmiFilterName, g.WmiFilterQuery,
                        "GPO applies only where this query returns results. Test on a client: Get-CimInstance -Query \"<query>\".");
            }
            if (g.HasLoopback)
                d.Add(Severity.Info, "Configures loopback processing", "Registry.pol sets UserPolicyMode (Merge/Replace).", "User settings then depend on the computer's OU, not the user's OU.");

            string ce = AdDecode.CseList(g.MachineExtensions);
            string ue = AdDecode.CseList(g.UserExtensions);
            if (ce.Length > 0) d.Add(Severity.Info, "Computer settings areas", ce, "");
            if (ue.Length > 0) d.Add(Severity.Info, "User settings areas", ue, "");

            if (d.WorstSeverity <= Severity.Info) d.Add(Severity.OK, "No problems found", "", "");
            d.SortFindings();

            d.AddSummary("Name", g.DisplayName);
            d.AddSummary("GUID", g.Guid);
            d.AddSummary("Status", g.StatusText);
            d.AddSummary("AD version", "User " + g.AdUserVersion + " / Computer " + g.AdComputerVersion);
            d.AddSummary("SYSVOL version", g.SysvolError != null ? "unreadable" : "User " + g.SysvolUserVersion + " / Computer " + g.SysvolComputerVersion);
            d.AddSummary("WMI filter", string.IsNullOrEmpty(g.WmiFilterName) ? "<none>" : g.WmiFilterName);
            d.AddSummary("Links", g.Links.Count.ToString(CultureInfo.InvariantCulture));
            d.AddSummary("Created", AdDecode.Fmt(g.Created));
            d.AddSummary("Modified", AdDecode.Fmt(g.Changed));
            d.AddSummary("SYSVOL path", g.FileSysPath);
            d.AddSummary("DN", dn);
            return d;
        }

        /// <summary>The links that reach the last container of the chain (domain first), the winning one first.</summary>
        public static List<GpoLink> Precedence(List<string> chain, Dictionary<string, LinkHolder> holders, List<string> blockedAt)
        {
            List<GpoLink> normal = new List<GpoLink>();          // in processing order (lowest precedence first)
            List<GpoLink> precedence = new List<GpoLink>();      // highest precedence first; enforced links win
            foreach (string dn in chain)
            {
                LinkHolder h;
                if (!holders.TryGetValue(dn, out h)) continue;
                if (h.BlockInheritance) { normal.Clear(); blockedAt.Add(h.Name); }
                List<GpoLink> enf = new List<GpoLink>();
                foreach (GpoLink l in h.Links)
                {
                    if (l.Enforced) enf.Add(l); else normal.Add(l);
                }
                enf.Sort(delegate (GpoLink a, GpoLink b) { return a.LinkOrder.CompareTo(b.LinkOrder); });
                precedence.AddRange(enf);
            }
            for (int i = normal.Count - 1; i >= 0; i--) precedence.Add(normal[i]);
            return precedence;
        }

        /// <summary>Every container with a link or blocked inheritance: the domain, OUs and sites.</summary>
        internal static Dictionary<string, LinkHolder> Holders(AdConnection c)
        {
            LoadAll(c, false);
            lock (CacheLock) return cacheHolders;
        }

        /// <summary>Links (on domain, OUs or sites) that point at GPOs which no longer exist.</summary>
        public static List<GpoLink> BrokenLinks(AdConnection c)
        {
            LoadAll(c, false);
            List<GpoLink> list = new List<GpoLink>();
            lock (CacheLock)
            {
                foreach (LinkHolder h in cacheHolders.Values)
                    foreach (GpoLink l in h.Links)
                        if (!cacheByGuid.ContainsKey(l.GpoGuid)) list.Add(l);
            }
            return list;
        }

        public static int ReadGptVersion(string gptIni)
        {
            foreach (string line in File.ReadAllLines(gptIni))
            {
                string t = line.Trim();
                if (t.StartsWith("Version=", StringComparison.OrdinalIgnoreCase))
                    return unchecked((int)uint.Parse(t.Substring(8).Trim(), CultureInfo.InvariantCulture)); // DWORD: user version can use the top bit
            }
            return 0;
        }

        static void ReadSysvol(GpoInfo g)
        {
            try
            {
                int v = ReadGptVersion(Path.Combine(g.FileSysPath, "GPT.INI"));
                g.SysvolUserVersion = (v >> 16) & 0xFFFF;
                g.SysvolComputerVersion = v & 0xFFFF;
            }
            catch (Exception ex) { g.SysvolError = ex.Message; }

            try
            {
                string pol = Path.Combine(g.FileSysPath, "Machine\\Registry.pol");
                if (File.Exists(pol))
                {
                    string text = Encoding.Unicode.GetString(File.ReadAllBytes(pol));
                    g.HasLoopback = text.IndexOf("UserPolicyMode", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { }
        }

        static void CheckPerDc(AdConnection c, GpoInfo g)
        {
            g.DcVersions.Clear();
            List<Task<GpoDcVersion>> tasks = new List<Task<GpoDcVersion>>();
            foreach (DcInfo dc in c.Dcs)
            {
                DcInfo local = dc;
                tasks.Add(Task.Run(() =>
                {
                    GpoDcVersion v = new GpoDcVersion();
                    v.Dc = local.Name;
                    int ad = -1, sys = -1;
                    try
                    {
                        AdRow r = c.FindBaseOn(local.Name, g.DistinguishedName, new string[] { "versionNumber" });
                        if (r != null) { ad = r.Int("versionNumber"); v.AdVersion = "U" + ((ad >> 16) & 0xFFFF) + " / C" + (ad & 0xFFFF); }
                        else v.AdVersion = "missing";
                    }
                    catch (Exception ex) { v.Error = "LDAP: " + ex.Message.Trim(); }
                    try
                    {
                        sys = ReadGptVersion("\\\\" + local.Name + "\\SYSVOL\\" + c.DomainDns + "\\Policies\\" + g.Guid + "\\GPT.INI");
                        v.SysvolVersion = "U" + ((sys >> 16) & 0xFFFF) + " / C" + (sys & 0xFFFF);
                    }
                    catch (Exception ex) { v.Error = (v.Error == null ? "" : v.Error + "; ") + "SYSVOL: " + ex.Message.Trim(); }
                    int expected = (g.AdUserVersion << 16) | g.AdComputerVersion;
                    v.Match = v.Error == null && ad == expected && sys == expected;
                    return v;
                }));
            }
            try { Task.WaitAll(tasks.ToArray(), TimeSpan.FromSeconds(30)); } catch { }
            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i].Status == TaskStatus.RanToCompletion) g.DcVersions.Add(tasks[i].Result);
                else { GpoDcVersion v = new GpoDcVersion(); v.Dc = c.Dcs[i].Name; v.Error = "Timed out"; g.DcVersions.Add(v); }
            }
        }

        // ------------------------------------------------------------ GPMC settings report

        /// <summary>Uses the GPMC COM API (RSAT) to render the full settings report. Returns the HTML file path.</summary>
        public static string GenerateHtmlReport(AdConnection c, string guid)
        {
            Type t = Type.GetTypeFromProgID("GPMgmt.GPM");
            if (t == null) throw new InvalidOperationException("GPMC is not installed. Install RSAT: Group Policy Management Tools to see full settings reports.");
            dynamic gpm = Activator.CreateInstance(t);
            dynamic k = gpm.GetConstants();
            dynamic dom = gpm.GetDomain(c.DomainDns, "", k.UsePDC);
            dynamic gpo = dom.GetGPO(guid);
            dynamic report = gpo.GenerateReport(k.ReportHTML);
            string html = (string)report.Result;
            string file = Path.Combine(Path.GetTempPath(), "ADDoctor_GPO_" + guid.Trim('{', '}') + ".html");
            File.WriteAllText(file, html, Encoding.Unicode);
            return file;
        }
    }
}
