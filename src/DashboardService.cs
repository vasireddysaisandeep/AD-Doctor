using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Threading.Tasks;

namespace ADDoctor
{
    /// <summary>One slice / bar / tile on the dashboard. ListKey points into DashboardData.Lists for drill-down.</summary>
    public class DashItem
    {
        public string Label;
        public int Count;
        public string Text;      // shown instead of the number, e.g. a size
        public string Color;     // hex, e.g. #2EA043
        public string ListKey;
        public Severity Severity;
        public DashItem(string label, int count, string color, string listKey)
        {
            Label = label; Count = count; Color = color; ListKey = listKey;
        }
    }

    public class DcStatus
    {
        public string Name;
        public string Site;
        public bool IsPdc;
        public bool Online;
        public string Error;
        public int LatencyMs;
        public string ComputerDn;
        public string Ip;
    }

    public class DashboardData
    {
        public DateTime Generated = DateTime.Now;
        public TimeSpan Duration;

        public int Users, Computers, Groups, Gpos;
        public List<DashItem> UserStatus = new List<DashItem>();
        public List<DashItem> PasswordHealth = new List<DashItem>();
        public List<DashItem> ComputerStatus = new List<DashItem>();
        public List<DashItem> OsBreakdown = new List<DashItem>();
        public List<DashItem> GroupTypes = new List<DashItem>();
        public List<DashItem> GpoHealth = new List<DashItem>();
        public List<DashItem> Privileged = new List<DashItem>();
        public List<DashItem> BitLocker = new List<DashItem>();
        public List<DashItem> Attention = new List<DashItem>();
        public List<DcStatus> Dcs = new List<DcStatus>();
        public List<EventItem> Lockouts = new List<EventItem>();
        public string LockoutError;

        public int LockedNow, PwdExpired, DcOnline;

        public readonly Dictionary<string, List<SearchHit>> Lists = new Dictionary<string, List<SearchHit>>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> ListTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Errors = new List<string>();

        /// <summary>Detached copy, used when some workers are still running after the timeout.</summary>
        public DashboardData Snapshot()
        {
            DashboardData s = new DashboardData();
            s.Generated = Generated;
            s.Users = Users; s.Computers = Computers; s.Groups = Groups; s.Gpos = Gpos;
            s.LockedNow = LockedNow; s.PwdExpired = PwdExpired; s.DcOnline = DcOnline;
            s.UserStatus = Copy(UserStatus); s.PasswordHealth = Copy(PasswordHealth); s.ComputerStatus = Copy(ComputerStatus);
            s.OsBreakdown = Copy(OsBreakdown); s.GroupTypes = Copy(GroupTypes); s.GpoHealth = Copy(GpoHealth);
            lock (Privileged) s.Privileged = Copy(Privileged);
            s.BitLocker = Copy(BitLocker); s.Dcs = Copy(Dcs); s.Lockouts = Copy(Lockouts);
            s.LockoutError = LockoutError;
            lock (Errors) s.Errors = new List<string>(Errors);
            lock (Lists)
            {
                foreach (KeyValuePair<string, List<SearchHit>> kv in Lists) s.Lists[kv.Key] = Copy(kv.Value);
                foreach (KeyValuePair<string, string> kv in ListTitles) s.ListTitles[kv.Key] = kv.Value;
            }
            return s;
        }

        static List<T> Copy<T>(List<T> l)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { return new List<T>(l); }
                catch (InvalidOperationException) { }   // being modified right now - try again
                catch (ArgumentException) { }
            }
            return new List<T>();
        }

        public List<SearchHit> List(string key, string title)
        {
            lock (Lists)
            {
                List<SearchHit> l;
                if (!Lists.TryGetValue(key, out l)) { l = new List<SearchHit>(); Lists[key] = l; }
                if (title != null) ListTitles[key] = title;
                return l;
            }
        }
    }

    /// <summary>Collects domain-wide statistics for the home dashboard (runs all queries in parallel).</summary>
    public static class DashboardService
    {
        // palette that reads well on light and dark backgrounds
        // harmonised with the indigo accent; mid-tones so they read on both the light and the navy theme
        public const string Green = "#22A06B", Amber = "#F0A53A", Red = "#E5484D", Gray = "#8D96A8", Blue = "#5B6CF0",
                            Purple = "#A06CF4", Teal = "#17B0A2", Orange = "#F07B3F", Pink = "#E15C9C", Slate = "#64748B";
        static readonly string[] OsPalette = { Blue, Teal, Purple, Orange, Pink, Green, Amber, Slate };

        public const int InactiveDays = 90;
        public const int ExpiringDays = 14;

        public static DashboardData Collect(AdConnection c)
        {
            DateTime start = DateTime.Now;
            DashboardData d = new DashboardData();
            Task[] tasks = {
                Task.Run(() => Safe(d, "Users", delegate { Users(c, d); })),
                Task.Run(() => Safe(d, "Computers", delegate { Computers(c, d); })),
                Task.Run(() => Safe(d, "Groups", delegate { Groups(c, d); })),
                Task.Run(() => Safe(d, "GPOs", delegate { Gpos(c, d); })),
                Task.Run(() => Safe(d, "Domain controllers", delegate { Dcs(c, d); })),
                Task.Run(() => Safe(d, "Privileged groups", delegate { Privileged(c, d); })),
                Task.Run(() => Safe(d, "Lockout events", delegate { Lockouts(c, d); }))
            };
            bool done;
            try { done = Task.WaitAll(tasks, TimeSpan.FromMinutes(4)); } catch { done = true; }
            if (!done)
            {
                // late workers keep writing into the original object; hand the UI a detached copy that never changes
                lock (d.Errors) d.Errors.Add("Some queries did not finish within 4 minutes - numbers may be incomplete");
            }
            // (a separate variable: 'd' is captured by the worker lambdas and must keep pointing at the original)
            DashboardData result = done ? d : d.Snapshot();
            BuildAttention(result);
            result.Duration = DateTime.Now - start;
            return result;
        }

        static void Safe(DashboardData d, string what, Action a)
        {
            try { a(); }
            catch (Exception ex) { lock (d.Errors) d.Errors.Add(what + ": " + ex.Message.Trim()); }
        }

        static SearchHit Hit(AdRow r, AdObjectKind kind, string extra)
        {
            SearchHit h = new SearchHit();
            h.Kind = kind;
            string dn = r.Str("displayName");
            h.Name = kind == AdObjectKind.User && dn.Length > 0 ? dn : r.Str("name");
            h.SamAccountName = r.Str("sAMAccountName");
            h.DistinguishedName = r.Str("distinguishedName");
            h.Disabled = (r.Int("userAccountControl") & 2) != 0;
            h.Extra = extra ?? (h.Disabled ? "Disabled" : "");
            return h;
        }

        /// <summary>True when the app runs under the signed-in account (no other credentials) and that account is in
        /// Domain Admins or Enterprise Admins of the connected domain's forest.</summary>
        static bool RunningAsDomainAdmin(AdConnection c)
        {
            try
            {
                if (!string.IsNullOrEmpty(c.User)) return false;
                System.Security.Principal.SecurityIdentifier da = c.DomainRidSid(512), ea = c.DomainRidSid(519);
                foreach (System.Security.Principal.IdentityReference g in System.Security.Principal.WindowsIdentity.GetCurrent().Groups)
                    if (g.Equals(da) || g.Equals(ea)) return true;
            }
            catch { }
            return false;
        }

        static void Sort(List<SearchHit> l)
        {
            l.Sort(delegate (SearchHit a, SearchHit b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
        }

        // ------------------------------------------------------------------ users

        static void Users(AdConnection c, DashboardData d)
        {
            List<AdRow> rows = c.Search(c.DomainDn, "(&(objectCategory=person)(objectClass=user))",
                new string[] { "name", "displayName", "sAMAccountName", "distinguishedName", "userAccountControl",
                               "lockoutTime", "pwdLastSet", "lastLogonTimestamp", "whenCreated", "adminCount", "msDS-UserPasswordExpiryTimeComputed", "msDS-User-Account-Control-Computed" },
                SearchScope.Subtree, 0);

            DateTime now = DateTime.Now;
            DateTime inactiveBefore = now.AddDays(-InactiveDays);
            TimeSpan? dur = c.Policy.LockoutDuration;
            bool adminUnlock = !dur.HasValue || dur.Value == TimeSpan.Zero || dur.Value == TimeSpan.MaxValue;
            TimeSpan? maxAge = c.Policy.MaxPwdAge;

            List<SearchHit> active = d.List("users.active", "Active users"), inactive = d.List("users.inactive", "Inactive users (" + InactiveDays + "+ days or never signed in)"),
                locked = d.List("users.locked", "Locked-out users"), disabled = d.List("users.disabled", "Disabled users");
            List<SearchHit> pOk = d.List("pwd.ok", "Users with a valid password"), pSoon = d.List("pwd.expiring", "Passwords expiring within " + ExpiringDays + " days"),
                pExp = d.List("pwd.expired", "Users with an expired password"), pMust = d.List("pwd.mustchange", "Users who must change password at next logon"),
                pNever = d.List("pwd.never", "Users whose password never expires");
            List<SearchHit> admins = d.List("users.admincount", "Users with adminCount = 1 (privileged / AdminSDHolder)");

            foreach (AdRow r in rows)
            {
                int uac = r.Int("userAccountControl");
                bool isDisabled = (uac & 2) != 0;
                DateTime? lt = r.FileTime("lockoutTime");
                // the DC-computed LOCKOUT bit honours fine-grained password policies; the domain-policy estimate is only a fallback
                bool isLocked = r.Has("msDS-User-Account-Control-Computed")
                    ? (r.Int("msDS-User-Account-Control-Computed") & 0x10) != 0
                    : lt.HasValue && (adminUnlock || lt.Value + dur.Value > now);
                DateTime? last = r.FileTime("lastLogonTimestamp");
                DateTime? created = r.Date("whenCreated");
                bool isInactive = last.HasValue ? last.Value < inactiveBefore : (!created.HasValue || created.Value < inactiveBefore);

                SearchHit h = Hit(r, AdObjectKind.User, isLocked ? "LOCKED" : null);
                if (isDisabled) disabled.Add(h);
                else if (isLocked) locked.Add(h);
                else if (isInactive) inactive.Add(h);
                else active.Add(h);

                if (r.Int("adminCount") == 1) admins.Add(h);

                if (isDisabled) continue; // password health only for enabled accounts
                if ((uac & 0x10000) != 0) { pNever.Add(h); continue; }
                long pls = r.Long("pwdLastSet");
                if (pls == 0) { pMust.Add(h); continue; }
                // msDS-UserPasswordExpiryTimeComputed = MaxValue (-> null) means "never expires" (smart card, PSO without max age...);
                // only estimate from pwdLastSet + maxPwdAge when the attribute is missing altogether
                DateTime? exp = null;
                if (r.Has("msDS-UserPasswordExpiryTimeComputed")) exp = r.FileTime("msDS-UserPasswordExpiryTimeComputed");
                else if (maxAge.HasValue && maxAge.Value != TimeSpan.MaxValue && maxAge.Value > TimeSpan.Zero)
                {
                    DateTime? set = r.FileTime("pwdLastSet");
                    if (set.HasValue) exp = set.Value + maxAge.Value;
                }
                if (!exp.HasValue) pOk.Add(h);
                else if (exp.Value < now) pExp.Add(h);
                else if (exp.Value < now.AddDays(ExpiringDays)) pSoon.Add(h);
                else pOk.Add(h);
            }
            foreach (List<SearchHit> l in new List<SearchHit>[] { active, inactive, locked, disabled, pOk, pSoon, pExp, pMust, pNever, admins }) Sort(l);
            List<SearchHit> allUsers = d.List("users.all", "All users");
            allUsers.AddRange(locked); allUsers.AddRange(active); allUsers.AddRange(inactive); allUsers.AddRange(disabled);
            Sort(allUsers);

            d.Users = rows.Count;
            d.LockedNow = locked.Count;
            d.PwdExpired = pExp.Count;
            d.UserStatus.Add(new DashItem("Active", active.Count, Green, "users.active"));
            d.UserStatus.Add(new DashItem("Inactive " + InactiveDays + "d+", inactive.Count, Amber, "users.inactive"));
            d.UserStatus.Add(new DashItem("Locked out", locked.Count, Red, "users.locked"));
            d.UserStatus.Add(new DashItem("Disabled", disabled.Count, Gray, "users.disabled"));

            d.PasswordHealth.Add(new DashItem("Valid", pOk.Count, Green, "pwd.ok"));
            d.PasswordHealth.Add(new DashItem("Expiring " + ExpiringDays + "d", pSoon.Count, Amber, "pwd.expiring"));
            d.PasswordHealth.Add(new DashItem("Expired", pExp.Count, Red, "pwd.expired"));
            d.PasswordHealth.Add(new DashItem("Must change", pMust.Count, Purple, "pwd.mustchange"));
            d.PasswordHealth.Add(new DashItem("Never expires", pNever.Count, Slate, "pwd.never"));

            lock (d.Privileged) d.Privileged.Add(new DashItem("adminCount = 1 users", admins.Count, Orange, "users.admincount"));
        }

        // ------------------------------------------------------------------ computers

        static void Computers(AdConnection c, DashboardData d)
        {
            List<AdRow> rows = c.Search(c.DomainDn, "(objectCategory=computer)",
                new string[] { "name", "sAMAccountName", "distinguishedName", "userAccountControl", "operatingSystem", "lastLogonTimestamp", "whenCreated" },
                SearchScope.Subtree, 0);
            DateTime inactiveBefore = DateTime.Now.AddDays(-InactiveDays);
            List<SearchHit> active = d.List("comp.active", "Active computers"), stale = d.List("comp.stale", "Stale computers (" + InactiveDays + "+ days)"),
                disabled = d.List("comp.disabled", "Disabled computers");
            Dictionary<string, List<SearchHit>> os = new Dictionary<string, List<SearchHit>>(StringComparer.OrdinalIgnoreCase);

            foreach (AdRow r in rows)
            {
                int uac = r.Int("userAccountControl");
                string osName = r.Str("operatingSystem");
                if (osName.Length == 0) osName = "(unknown)";
                SearchHit h = Hit(r, AdObjectKind.Computer, osName);
                DateTime? last = r.FileTime("lastLogonTimestamp");
                DateTime? created = r.Date("whenCreated");
                bool isStale = last.HasValue ? last.Value < inactiveBefore : (!created.HasValue || created.Value < inactiveBefore);
                if ((uac & 2) != 0) disabled.Add(h);
                else if (isStale) stale.Add(h);
                else active.Add(h);

                if ((uac & 2) == 0)
                {
                    List<SearchHit> l;
                    if (!os.TryGetValue(osName, out l)) { l = new List<SearchHit>(); os[osName] = l; }
                    l.Add(h);
                }
            }
            Sort(active); Sort(stale); Sort(disabled);
            List<SearchHit> allComp = d.List("comp.all", "All computers");
            allComp.AddRange(active); allComp.AddRange(stale); allComp.AddRange(disabled);
            Sort(allComp);

            // BitLocker coverage of enabled workstations (servers are often protected differently)
            try
            {
                int keyCount;
                HashSet<string> withKeys = BitLockerService.ComputersWithKeys(c, out keyCount);
                // zero visible keys usually means "no permission" (normal for helpdesk) - don't raise false alarms.
                // A Domain or Enterprise Admin can read every key, so for them zero means none are stored: show the real coverage.
                if (keyCount == 0 && !RunningAsDomainAdmin(c))
                    throw new InvalidOperationException("no recovery keys are visible to your account (none are stored, or reading them needs delegated access); BitLocker coverage not shown");
                List<SearchHit> has = d.List("bl.has", "Workstations with a BitLocker recovery key in AD");
                List<SearchHit> none = d.List("bl.none", "Workstations without a BitLocker recovery key in AD");
                List<SearchHit> enabled = new List<SearchHit>(active);
                enabled.AddRange(stale);
                foreach (SearchHit h in enabled)
                {
                    if ((h.Extra ?? "").IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (withKeys.Contains(h.DistinguishedName)) has.Add(h); else none.Add(h);
                }
                Sort(has); Sort(none);
                d.BitLocker.Add(new DashItem("Key in AD", has.Count, Green, "bl.has"));
                d.BitLocker.Add(new DashItem("No key in AD", none.Count, Red, "bl.none"));
            }
            catch (Exception ex) { lock (d.Errors) d.Errors.Add("BitLocker: " + ex.Message.Trim()); }

            d.Computers = rows.Count;
            d.ComputerStatus.Add(new DashItem("Active", active.Count, Green, "comp.active"));
            d.ComputerStatus.Add(new DashItem("Stale " + InactiveDays + "d+", stale.Count, Amber, "comp.stale"));
            d.ComputerStatus.Add(new DashItem("Disabled", disabled.Count, Gray, "comp.disabled"));

            List<KeyValuePair<string, List<SearchHit>>> sorted = new List<KeyValuePair<string, List<SearchHit>>>(os);
            sorted.Sort(delegate (KeyValuePair<string, List<SearchHit>> a, KeyValuePair<string, List<SearchHit>> b) { return b.Value.Count.CompareTo(a.Value.Count); });
            List<SearchHit> other = new List<SearchHit>();
            for (int i = 0; i < sorted.Count; i++)
            {
                if (i < 7)
                {
                    string key = "os." + i;
                    List<SearchHit> l = d.List(key, "Enabled computers running " + sorted[i].Key);
                    l.AddRange(sorted[i].Value); Sort(l);
                    d.OsBreakdown.Add(new DashItem(sorted[i].Key, l.Count, OsPalette[i % OsPalette.Length], key));
                }
                else other.AddRange(sorted[i].Value);
            }
            if (other.Count > 0)
            {
                List<SearchHit> l = d.List("os.other", "Enabled computers - other operating systems");
                l.AddRange(other); Sort(l);
                d.OsBreakdown.Add(new DashItem("Other", other.Count, Gray, "os.other"));
            }
        }

        // ------------------------------------------------------------------ groups

        static void Groups(AdConnection c, DashboardData d)
        {
            string[] props = { "name", "sAMAccountName", "distinguishedName", "groupType", "adminCount", "objectSid" };
            List<AdRow> rows = c.Search(c.DomainDn, "(objectCategory=group)", props, SearchScope.Subtree, 0);
            List<SearchHit> sec = d.List("grp.security", "Security groups (with members)"), dist = d.List("grp.distribution", "Distribution groups (with members)"),
                priv = d.List("grp.privileged", "Privileged groups (adminCount = 1)");
            foreach (AdRow r in rows)
            {
                int gt = r.Int("groupType");
                SearchHit h = Hit(r, AdObjectKind.Group, AdDecode.GroupTypeText(gt));
                if (AdDecode.IsSecurityGroup(gt)) sec.Add(h); else dist.Add(h);
                if (r.Int("adminCount") == 1) priv.Add(h);
            }
            List<SearchHit> empty = d.List("grp.empty", "Empty groups (no direct members)");
            foreach (AdRow r in c.Search(c.DomainDn, "(&(objectCategory=group)(!(member=*)))", props, SearchScope.Subtree, 0))
            {
                // groups populated through primaryGroupID (Domain Users/Guests/Computers/Controllers, RODCs) are not really empty;
                // matched by RID so it also works on non-English domains
                byte[] sid = r.Bytes("objectSid");
                if (sid != null)
                {
                    string s = new System.Security.Principal.SecurityIdentifier(sid, 0).Value;
                    string rid = s.Substring(s.LastIndexOf('-') + 1);
                    if (rid == "513" || rid == "514" || rid == "515" || rid == "516" || rid == "521") continue;
                }
                empty.Add(Hit(r, AdObjectKind.Group, AdDecode.GroupTypeText(r.Int("groupType"))));
            }
            List<SearchHit> allGroups = d.List("grp.all", "All groups");
            allGroups.AddRange(sec); allGroups.AddRange(dist);
            Sort(allGroups);
            // the donut is a partition (security / distribution / empty), so the drill-down lists must match it
            HashSet<string> emptySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SearchHit h in empty) emptySet.Add(h.DistinguishedName);
            sec.RemoveAll(delegate (SearchHit h) { return emptySet.Contains(h.DistinguishedName); });
            dist.RemoveAll(delegate (SearchHit h) { return emptySet.Contains(h.DistinguishedName); });
            Sort(sec); Sort(dist); Sort(priv); Sort(empty);
            d.Groups = rows.Count;
            d.GroupTypes.Add(new DashItem("Security", sec.Count, Blue, "grp.security"));
            d.GroupTypes.Add(new DashItem("Distribution", dist.Count, Teal, "grp.distribution"));
            d.GroupTypes.Add(new DashItem("Empty", empty.Count, Amber, "grp.empty"));
            lock (d.Privileged) d.Privileged.Add(new DashItem("Privileged groups", priv.Count, Purple, "grp.privileged"));
        }

        // ------------------------------------------------------------------ GPOs

        static SearchHit GpoHit(GpoInfo g, string extra)
        {
            SearchHit h = new SearchHit();
            h.Kind = AdObjectKind.Gpo;
            h.Name = g.DisplayName;
            h.SamAccountName = g.Guid;
            h.DistinguishedName = g.DistinguishedName;
            h.Extra = extra;
            return h;
        }

        static void Gpos(AdConnection c, DashboardData d)
        {
            List<GpoInfo> all = GpoAnalyzer.LoadAll(c, true);
            d.Gpos = all.Count;

            // SYSVOL version check (one small file per GPO), bounded parallelism so the thread pool isn't flooded
            Dictionary<string, int> sysvol = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Task reads = Task.Run(() => Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 16 }, delegate (GpoInfo g)
            {
                int v;
                try { v = GpoAnalyzer.ReadGptVersion(Path.Combine(g.FileSysPath, "GPT.INI")); } catch { v = -2; }
                lock (sysvol) sysvol[g.Guid] = v;
            }));
            try { reads.Wait(TimeSpan.FromSeconds(90)); } catch { }
            int notChecked;
            lock (sysvol) notChecked = all.Count - sysvol.Count;
            if (notChecked > 0)
                lock (d.Errors) d.Errors.Add("GPOs: SYSVOL version of " + notChecked + " GPO(s) could not be checked in time");

            string domainComputers = c.DomainRidSid(515) != null ? c.DomainRidSid(515).Value : "";
            List<SearchHit> healthy = d.List("gpo.healthy", "Healthy GPOs"), mismatch = d.List("gpo.mismatch", "GPOs with AD / SYSVOL version mismatch or missing SYSVOL folder"),
                noRead = d.List("gpo.noread", "GPOs computers cannot read (MS16-072)"), unlinked = d.List("gpo.unlinked", "Unlinked GPOs"),
                disabled = d.List("gpo.disabled", "GPOs with all settings disabled"), empty = d.List("gpo.empty", "GPOs with no settings");

            foreach (GpoInfo g in all)
            {
                int sv;
                bool haveSv;
                lock (sysvol) haveSv = sysvol.TryGetValue(g.Guid, out sv);
                int ad = (g.AdUserVersion << 16) | g.AdComputerVersion;
                bool userHas = g.AdUserVersion > 0 || !string.IsNullOrEmpty(g.UserExtensions);
                bool compHas = g.AdComputerVersion > 0 || !string.IsNullOrEmpty(g.MachineExtensions);
                bool computersRead = false;
                foreach (GpoPermission p in g.Permissions)
                    if (p.Allow && p.Read && (p.Sid == "S-1-5-11" || p.Sid == domainComputers || p.Sid == "S-1-1-0")) computersRead = true;

                if (haveSv && sv != ad) mismatch.Add(GpoHit(g, sv == -2 ? "SYSVOL missing" : "AD " + ad + " / SYSVOL " + sv));
                else if (userHas && !computersRead) noRead.Add(GpoHit(g, "MS16-072"));
                else if (g.Links.Count == 0) unlinked.Add(GpoHit(g, "Not linked"));
                else if (g.Flags == 3) disabled.Add(GpoHit(g, "All settings disabled"));
                else if (!userHas && !compHas) empty.Add(GpoHit(g, "No settings"));
                else healthy.Add(GpoHit(g, ""));
            }
            List<SearchHit> allGpo = d.List("gpo.all", "All GPOs");
            foreach (List<SearchHit> l in new List<SearchHit>[] { mismatch, noRead, unlinked, disabled, empty, healthy }) allGpo.AddRange(l);
            Sort(allGpo);
            d.GpoHealth.Add(new DashItem("Healthy", healthy.Count, Green, "gpo.healthy"));
            d.GpoHealth.Add(new DashItem("Version mismatch", mismatch.Count, Red, "gpo.mismatch"));
            d.GpoHealth.Add(new DashItem("No computer read", noRead.Count, Orange, "gpo.noread"));
            d.GpoHealth.Add(new DashItem("Unlinked", unlinked.Count, Amber, "gpo.unlinked"));
            d.GpoHealth.Add(new DashItem("All disabled", disabled.Count, Gray, "gpo.disabled"));
            d.GpoHealth.Add(new DashItem("Empty", empty.Count, Slate, "gpo.empty"));

            List<GpoLink> broken = GpoAnalyzer.BrokenLinks(c);
            List<SearchHit> bl = d.List("gpo.brokenlinks", "Containers with links to deleted GPOs");
            foreach (GpoLink l in broken)
            {
                SearchHit h = new SearchHit();
                h.Kind = AdObjectKind.OrganizationalUnit;
                h.Name = l.TargetName;
                h.DistinguishedName = l.TargetDn;
                h.SamAccountName = l.GpoGuid;
                h.Extra = "Broken link";
                bl.Add(h);
            }
        }

        // ------------------------------------------------------------------ DCs

        static void Dcs(AdConnection c, DashboardData d)
        {
            List<Task<DcStatus>> tasks = new List<Task<DcStatus>>();
            foreach (DcInfo dc in c.Dcs)
            {
                DcInfo local = dc;
                tasks.Add(Task.Run(() =>
                {
                    DcStatus s = new DcStatus();
                    s.Name = local.Name; s.Site = local.Site; s.IsPdc = local.IsPdc; s.ComputerDn = local.ComputerDn;
                    string dnsErr;
                    List<string> ips = DeviceInfo.Resolve(local.Name, 3000, out dnsErr);
                    s.Ip = ips.Count > 0 ? ips[0] : "";
                    DateTime t0 = DateTime.Now;
                    try
                    {
                        AdRow r = c.FindBaseOn(local.Name, c.DomainDn, new string[] { "name" });
                        s.Online = r != null;
                        s.LatencyMs = (int)(DateTime.Now - t0).TotalMilliseconds;
                        if (string.IsNullOrEmpty(s.ComputerDn))   // DC list came from the fallback (no Sites container access)
                        {
                            List<AdRow> m = c.Search(c.DomainDn, "(&(objectCategory=computer)(dNSHostName=" + AdDecode.LdapEscape(local.Name) + "))",
                                new string[] { "distinguishedName" }, System.DirectoryServices.SearchScope.Subtree, 1);
                            if (m.Count > 0) s.ComputerDn = m[0].Str("distinguishedName");
                        }
                    }
                    catch (Exception ex) { s.Error = ex.Message.Trim(); }
                    return s;
                }));
            }
            try { Task.WaitAll(tasks.ToArray(), TimeSpan.FromSeconds(20)); } catch { }
            for (int i = 0; i < tasks.Count; i++)
            {
                DcStatus s;
                if (tasks[i].Status == TaskStatus.RanToCompletion) s = tasks[i].Result;
                else { s = new DcStatus(); s.Name = c.Dcs[i].Name; s.Site = c.Dcs[i].Site; s.IsPdc = c.Dcs[i].IsPdc; s.ComputerDn = c.Dcs[i].ComputerDn; s.Error = "Timed out"; }
                d.Dcs.Add(s);
                if (s.Online) d.DcOnline++;
                SearchHit h = new SearchHit();
                h.Kind = AdObjectKind.Computer; h.Name = s.Name.Split('.')[0]; h.DistinguishedName = s.ComputerDn ?? "";
                h.Extra = (s.Site + (string.IsNullOrEmpty(s.Ip) ? "" : "  ·  " + s.Ip) + (s.Online ? "" : "  ·  unreachable")).Trim();
                d.List("dc.all", "Domain controllers").Add(h);
            }
        }

        // ------------------------------------------------------------------ privileged groups

        static void Privileged(AdConnection c, DashboardData d)
        {
            List<KeyValuePair<string, SecurityIdentifier>> groups = new List<KeyValuePair<string, SecurityIdentifier>>();
            if (c.DomainSid != null)
            {
                groups.Add(new KeyValuePair<string, SecurityIdentifier>("Domain Admins", c.DomainRidSid(512)));
                groups.Add(new KeyValuePair<string, SecurityIdentifier>("Enterprise Admins", c.DomainRidSid(519)));
                groups.Add(new KeyValuePair<string, SecurityIdentifier>("Schema Admins", c.DomainRidSid(518)));
            }
            groups.Add(new KeyValuePair<string, SecurityIdentifier>("Administrators", new SecurityIdentifier("S-1-5-32-544")));
            groups.Add(new KeyValuePair<string, SecurityIdentifier>("Account Operators", new SecurityIdentifier("S-1-5-32-548")));
            groups.Add(new KeyValuePair<string, SecurityIdentifier>("Backup Operators", new SecurityIdentifier("S-1-5-32-551")));

            List<SecurityIdentifier> sids = new List<SecurityIdentifier>();
            foreach (KeyValuePair<string, SecurityIdentifier> g in groups) sids.Add(g.Value);
            Dictionary<string, AdRow> resolved = c.ResolveSids(sids, new string[] { "distinguishedName", "name" });

            string[] props = { "name", "displayName", "sAMAccountName", "distinguishedName", "userAccountControl" };
            List<DashItem> items = new List<DashItem>();
            string[] colors = { Red, Orange, Pink, Purple, Amber, Teal };
            int ci = 0;
            foreach (KeyValuePair<string, SecurityIdentifier> g in groups)
            {
                AdRow gr;
                if (!resolved.TryGetValue(g.Value.Value, out gr)) continue; // e.g. Enterprise Admins in a child domain
                string key = "priv." + g.Key.Replace(" ", "").ToLowerInvariant();
                List<SearchHit> l = d.List(key, "Members of " + g.Key + " (direct + nested users)");
                foreach (AdRow r in c.Search(c.DomainDn, "(&(objectCategory=person)(objectClass=user)(memberOf:1.2.840.113556.1.4.1941:=" +
                    AdDecode.LdapEscape(gr.Str("distinguishedName")) + "))", props, SearchScope.Subtree, 0))
                    l.Add(Hit(r, AdObjectKind.User, null));
                Sort(l);
                items.Add(new DashItem(g.Key, l.Count, colors[ci++ % colors.Length], key));
            }
            lock (d.Privileged) d.Privileged.InsertRange(0, items);
        }

        // ------------------------------------------------------------------ lockouts

        static void Lockouts(AdConnection c, DashboardData d)
        {
            List<string> errors = new List<string>();
            List<EventItem> ev = EventAnalyzer.RecentLockouts(c, 24, errors);
            d.Lockouts = ev;
            if (errors.Count > 0) d.LockoutError = string.Join("; ", errors.ToArray());
        }

        // ------------------------------------------------------------------ attention list

        static int Count(DashboardData d, string key)
        {
            lock (d.Lists)
            {
                List<SearchHit> l;
                return d.Lists.TryGetValue(key, out l) ? l.Count : 0;
            }
        }

        static void BuildAttention(DashboardData d)
        {
            List<DashItem> a = new List<DashItem>();
            Action<string, string, string, Severity> add = delegate (string label, string key, string color, Severity s)
            {
                int n = Count(d, key);
                if (n <= 0) return;
                DashItem i = new DashItem(label, n, color, key);
                i.Severity = s;
                a.Add(i);
            };
            add("Locked-out users", "users.locked", Red, Severity.Critical);
            add("Expired passwords", "pwd.expired", Red, Severity.Critical);
            add("GPO version mismatch / SYSVOL", "gpo.mismatch", Red, Severity.Critical);
            add("GPOs computers can't read", "gpo.noread", Orange, Severity.Critical);
            add("Workstations without BitLocker key", "bl.none", Orange, Severity.Warning);
            add("Passwords expiring in " + ExpiringDays + " days", "pwd.expiring", Amber, Severity.Warning);
            add("Must change password", "pwd.mustchange", Amber, Severity.Warning);
            add("Broken GPO links", "gpo.brokenlinks", Amber, Severity.Warning);
            add("Stale computers", "comp.stale", Amber, Severity.Warning);
            add("Inactive users", "users.inactive", Amber, Severity.Warning);
            add("Passwords never expire", "pwd.never", Slate, Severity.Info);
            add("Unlinked GPOs", "gpo.unlinked", Slate, Severity.Info);
            add("Empty groups", "grp.empty", Slate, Severity.Info);
            int down = d.Dcs.Count - d.DcOnline;
            if (down > 0)
            {
                List<SearchHit> l = d.List("dc.down", "Unreachable domain controllers");
                foreach (DcStatus s in d.Dcs)
                    if (!s.Online)
                    {
                        SearchHit h = new SearchHit(); h.Kind = string.IsNullOrEmpty(s.ComputerDn) ? AdObjectKind.Other : AdObjectKind.Computer;
                        h.Name = s.Name; h.Extra = s.Error; h.DistinguishedName = s.ComputerDn ?? "";
                        l.Add(h);
                    }
                DashItem i = new DashItem("Domain controllers unreachable", down, Red, "dc.down");
                i.Severity = Severity.Critical;
                a.Insert(0, i);
            }
            d.Attention = a;
        }
    }
}
