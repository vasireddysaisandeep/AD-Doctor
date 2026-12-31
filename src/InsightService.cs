using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.Linq;

namespace ADDoctor
{
    // Data of the Insights page: passwords, admins, the domain policy, and which Group Policy is linked where. Read-only.

    /// <summary>One enabled account on the password dashboard.</summary>
    public class PasswordInfo
    {
        public string Name, Sam, Dn, State;      // state as in the reports: Valid, Expires soon, Expired, Never expires, Must change
        public DateTime? Set, Expires;
        public int AgeDays = -1;                 // -1: never set
        public bool Weak;                        // no password needed, or stored so that it can be read back
    }

    public class PasswordInsight
    {
        public DateTime Read = DateTime.Now;
        public List<PasswordInfo> Users = new List<PasswordInfo>();
        public int Disabled;                     // left out of everything else

        public static readonly string[] AgeNames = { "Up to 30 days", "31 to 90 days", "91 to 180 days", "181 days to 1 year", "Over 1 year", "Never set" };
        public static int AgeSlot(int days) { return days < 0 ? 5 : days <= 30 ? 0 : days <= 90 ? 1 : days <= 180 ? 2 : days <= 365 ? 3 : 4; }

        /// <summary>Passwords that end within the given number of days from now (not the ones that have expired already).</summary>
        public int EndingIn(int days) { return Users.Count(u => u.Expires > Read && u.Expires <= Read.AddDays(days)); }

        /// <summary>How many passwords end on each of the next days; the first entry is today.</summary>
        public int[] PerDay(int days)
        {
            int[] n = new int[days];
            foreach (PasswordInfo u in Users)
            {
                if (!(u.Expires > Read)) continue;
                int i = (int)(u.Expires.Value.Date - Read.Date).TotalDays;
                if (i < days) n[i]++;
            }
            return n;
        }
    }

    public class AdminInfo
    {
        public string Name, Sam, Dn, Status;
        public List<string> Groups = new List<string>(), Issues = new List<string>();
        public DateTime? PasswordSet, LastSignIn;
    }

    public class AdminGroupInfo { public string Name, Dn; public int Users, Active; }

    public class AdminInsight
    {
        public const string Off = "Disabled, but still an admin", Idle = "No sign-in for 90 days", OldPwd = "Old password", NoExpiry = "Password never expires", Spn = "Service account", NoPreAuth = "No Kerberos pre-authentication",
            Weak = "Weak password setting", Locked = "Locked out";
        public static readonly string[] Kinds = { NoPreAuth, Weak, Spn, OldPwd, NoExpiry, Idle, Off, Locked };

        public DateTime Read = DateTime.Now;
        public List<AdminInfo> Admins = new List<AdminInfo>();
        public List<AdminGroupInfo> Groups = new List<AdminGroupInfo>();
        public List<ReportService.MemberChange> Changes = new List<ReportService.MemberChange>();
        public List<string> Notes = new List<string>();
        public int With(string issue) { return Admins.Count(a => a.Issues.Contains(issue)); }
    }

    /// <summary>One setting of the domain's password, lockout and join policy.</summary>
    public class PolicySetting
    {
        public string Attribute, Name, Value, Advice;
        public bool Weak;
        public DateTime? Changed;       // from the replication data; needs no auditing
        public int Version;             // how often it was written
        public string Dc = "";
    }

    /// <summary>A setting that had another value when AD Doctor read it last time.</summary>
    public class PolicyChange { public DateTime Seen; public string Name, Old, New; }

    public class PolicyInsight
    {
        public DateTime Read = DateTime.Now;
        public DateTime? Before;                                       // when AD Doctor read the policy the time before
        public List<PolicySetting> Settings = new List<PolicySetting>();
        public List<PolicyChange> Changes = new List<PolicyChange>();  // newest first
        public ReportResult Fine;                                      // null: not readable
        public List<GpoInfo> Gpos = new List<GpoInfo>();               // changed lately
        public List<string> Notes = new List<string>();
    }

    /// <summary>The domain, an OU or a site with the policies linked to it.</summary>
    public class MapNode
    {
        public string Dn, Name;
        public int Depth, Users, Computers;
        public bool Blocks, Site;
        public List<GpoLink> Links = new List<GpoLink>();      // link order 1 first
        public List<GpoLink> Reach = new List<GpoLink>();      // everything that reaches it, the winning one first
    }

    public class GpoMap
    {
        public DateTime Read = DateTime.Now;
        public List<MapNode> Nodes = new List<MapNode>();
        public Dictionary<string, GpoInfo> Gpos = new Dictionary<string, GpoInfo>(StringComparer.OrdinalIgnoreCase);
        public string StatusOf(GpoLink l)
        {
            GpoInfo g;
            if (!Gpos.TryGetValue(l.GpoGuid, out g)) return "Policy was deleted";
            return !l.LinkEnabled ? "Link is off" : g.Flags != 0 ? g.StatusText : !string.IsNullOrEmpty(g.WmiFilterName) ? "Only where the WMI filter is true" : "Applies";
        }
    }

    public static class InsightService
    {
        // ============================================================ passwords

        public static PasswordInsight Passwords(AdConnection c)
        {
            return Passwords(c.Search(c.DomainDn, ReportService.UserFilter, ReportService.UserProps, SearchScope.Subtree, 0), new ReportContext { MaxPwdAge = c.Policy.MaxPwdAge });
        }

        public static PasswordInsight Passwords(List<AdRow> rows, ReportContext x)
        {
            PasswordInsight p = new PasswordInsight { Read = x.Now };
            foreach (AdRow r in rows)
            {
                if (ReportService.Disabled(r)) { p.Disabled++; continue; }
                PasswordInfo u = new PasswordInfo { Name = ReportService.Person(r), Sam = r.Str("sAMAccountName"), Dn = ReportService.Dn(r), State = ReportService.Password(r, x), Set = r.FileTime("pwdLastSet") };
                if (u.State != "Never expires" && u.State != "Must change") u.Expires = ReportService.PasswordExpiry(r, x);
                if (u.Set.HasValue) u.AgeDays = Math.Max(0, (int)(x.Now - u.Set.Value).TotalDays);
                u.Weak = (r.Int("userAccountControl") & (0x20 | 0x80)) != 0;
                p.Users.Add(u);
            }
            return p;
        }

        // ============================================================ admins

        public static AdminInsight Admins(AdConnection c)
        {
            AdminInsight a = new AdminInsight();
            ReportService.AdminRead read = ReportService.ReadAdmins(c, a.Notes);
            Fill(a, read.Groups, read.Users, read.Via, new ReportContext { MaxPwdAge = c.Policy.MaxPwdAge });
            a.Changes = ReportService.AdminChanges(c, read.Groups, a.Read.AddDays(-ReportService.AdminChangeDays), a.Notes);
            return a;
        }

        public static void Fill(AdminInsight a, List<AdRow> groups, Dictionary<string, AdRow> users, Dictionary<string, List<string>> via, ReportContext x)
        {
            a.Read = x.Now;
            foreach (KeyValuePair<string, AdRow> kv in users)
            {
                AdRow r = kv.Value;
                AdminInfo i = new AdminInfo { Name = ReportService.Person(r), Sam = r.Str("sAMAccountName"), Dn = kv.Key, Status = ReportService.Status(r), Groups = via[kv.Key], PasswordSet = r.FileTime("pwdLastSet"), LastSignIn = r.FileTime("lastLogonTimestamp") };
                int uac = r.Int("userAccountControl");
                if (ReportService.Disabled(r)) i.Issues.Add(AdminInsight.Off);
                else
                {
                    if ((uac & 0x400000) != 0) i.Issues.Add(AdminInsight.NoPreAuth);
                    if ((uac & (0x20 | 0x80)) != 0) i.Issues.Add(AdminInsight.Weak);
                    if (r.Has("servicePrincipalName")) i.Issues.Add(AdminInsight.Spn);
                    if (ReportService.OldPassword(r, x)) i.Issues.Add(AdminInsight.OldPwd);
                    if ((uac & 0x10000) != 0) i.Issues.Add(AdminInsight.NoExpiry);
                    if (ReportService.Inactive(r, x)) i.Issues.Add(AdminInsight.Idle);
                    if (ReportService.Locked(r)) i.Issues.Add(AdminInsight.Locked);
                }
                a.Admins.Add(i);
            }
            a.Admins = a.Admins.OrderByDescending(i => i.Issues.Count).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (AdRow g in groups)
            {
                string name = g.Str("name");
                List<AdminInfo> mine = a.Admins.FindAll(i => i.Groups.Contains(name));
                a.Groups.Add(new AdminGroupInfo { Name = name, Dn = ReportService.Dn(g), Users = mine.Count, Active = mine.Count(i => i.Status != "Disabled") });
            }
        }

        // ============================================================ domain policy

        static readonly string[] PolicyProps = { "minPwdLength", "pwdHistoryLength", "maxPwdAge", "minPwdAge", "pwdProperties", "lockoutThreshold", "lockoutDuration", "lockOutObservationWindow", "ms-DS-MachineAccountQuota" };

        public static PolicyInsight Policy(AdConnection c)
        {
            PolicyInsight p = new PolicyInsight();
            List<string> props = new List<string>(PolicyProps);
            props.Add("msDS-ReplAttributeMetaData");
            AdRow d = c.FindBase(c.DomainDn, props.ToArray());
            if (d == null) throw new InvalidOperationException("The domain object could not be read.");
            List<ReplAttrMeta> meta = ReplParser.ParseAttr(d.GetAll("msDS-ReplAttributeMetaData"));
            p.Settings = Settings(d, meta);
            if (meta.Count == 0) p.Notes.Add("This account may not read when the settings were changed.");
            try { p.Fine = ReportService.PsoList(ReportService.ReadPsos(c)); }
            catch (Exception ex) { p.Notes.Add("The fine-grained password policies could not be read: " + ex.Message.Trim()); }
            try { p.Gpos = GpoAnalyzer.LoadAll(c, true).FindAll(g => g.Changed >= p.Read.AddDays(-ReportService.RecentDays)).OrderByDescending(g => g.Changed).ToList(); }
            catch (Exception ex) { p.Notes.Add("The Group Policies could not be read: " + ex.Message.Trim()); }
            return p;
        }

        public static List<PolicySetting> Settings(AdRow d, List<ReplAttrMeta> meta)
        {
            List<PolicySetting> l = new List<PolicySetting>();
            Action<string, string, string, bool, string> add = delegate (string attr, string name, string value, bool weak, string advice)
            {
                PolicySetting s = new PolicySetting { Attribute = attr, Name = name, Value = value, Weak = weak, Advice = advice };
                ReplAttrMeta m = meta.Find(x => x.Attribute.Equals(attr, StringComparison.OrdinalIgnoreCase));
                if (m != null) { s.Changed = m.LastChange; s.Version = m.Version; s.Dc = m.OriginatingDc ?? ""; }
                l.Add(s);
            };
            int length = d.Int("minPwdLength"), history = d.Int("pwdHistoryLength"), rules = d.Int("pwdProperties"), locks = d.Int("lockoutThreshold"), join = d.Int("ms-DS-MachineAccountQuota");
            string max = ReportService.Span(d.Long("maxPwdAge")), forced = ReportService.Span(d.Long("lockoutDuration"));
            add("minPwdLength", "Minimum password length", length + (length == 1 ? " character" : " characters"), length < 12, "12 or more");
            add("pwdProperties", "Complex passwords", (rules & 1) != 0 ? "Required" : "Not required", (rules & 1) == 0, "Required");
            add("pwdProperties", "Reversible encryption", (rules & 16) != 0 ? "On" : "Off", (rules & 16) != 0, "Off");
            add("pwdHistoryLength", "Passwords remembered", history.ToString(CultureInfo.InvariantCulture), history < 24, "24");
            add("maxPwdAge", "Maximum password age", max == "None" ? "Never expires" : max, false, "Your choice");
            add("minPwdAge", "Minimum password age", ReportService.Span(d.Long("minPwdAge")), d.Long("minPwdAge") == 0, "1 day");
            add("lockoutThreshold", "Lock the account after", locks == 0 ? "Never" : locks + (locks == 1 ? " wrong password" : " wrong passwords"), locks == 0 || locks > 10, "10 or fewer");
            if (locks > 0)
            {
                add("lockoutDuration", "Locked for", forced == "None" || d.Long("lockoutDuration") == long.MinValue ? "Until an admin unlocks it" : forced, false, "10 minutes or more");
                add("lockOutObservationWindow", "Failed tries reset after", ReportService.Span(d.Long("lockOutObservationWindow")), false, "10 minutes or more");
            }
            add("ms-DS-MachineAccountQuota", "Computers any user may join", join.ToString(CultureInfo.InvariantCulture), join > 0, "0");
            return l;
        }

        /// <summary>
        /// Compares the settings with the ones of the last time and keeps what is different in a short log. The directory knows when a setting
        /// was changed but not what it was before. Now and log are lines of the settings file: "time|name|value|name|value" and "time|name|old|new|...".
        /// </summary>
        public static void Track(PolicyInsight p, ref string now, ref string log)
        {
            const string F = "yyyy-MM-ddTHH:mm";
            string[] was = (now ?? "").Split('|');
            DateTime t;
            if (was.Length > 2 && DateTime.TryParseExact(was[0], F, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) p.Before = t;
            string[] old = (log ?? "").Split('|');
            for (int i = 0; i + 3 < old.Length; i += 4)
                if (DateTime.TryParseExact(old[i], F, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) p.Changes.Add(new PolicyChange { Seen = t, Name = old[i + 1], Old = old[i + 2], New = old[i + 3] });
            if (p.Before.HasValue)
                foreach (PolicySetting s in p.Settings)
                {
                    int i = 1;
                    while (i + 1 < was.Length && was[i] != s.Name) i += 2;
                    if (i + 1 < was.Length && was[i + 1] != s.Value) p.Changes.Insert(0, new PolicyChange { Seen = p.Read, Name = s.Name, Old = was[i + 1], New = s.Value });
                }
            if (p.Changes.Count > 30) p.Changes.RemoveRange(30, p.Changes.Count - 30);
            now = p.Read.ToString(F, CultureInfo.InvariantCulture) + string.Concat(p.Settings.Select(s => "|" + s.Name + "|" + s.Value).ToArray());
            log = string.Join("|", p.Changes.Select(x => x.Seen.ToString(F, CultureInfo.InvariantCulture) + "|" + x.Name + "|" + x.Old + "|" + x.New).ToArray());
        }

        // ============================================================ which policy is linked where

        public static GpoMap Map(AdConnection c)
        {
            List<GpoInfo> gpos = GpoAnalyzer.LoadAll(c, true);
            List<AdRow> ous = c.Search(c.DomainDn, "(objectCategory=organizationalUnit)", new[] { "distinguishedName" }, SearchScope.Subtree, 0);
            List<AdRow> objects = c.Search(c.DomainDn, "(|(&(objectCategory=person)(objectClass=user))(objectCategory=computer))", new[] { "distinguishedName", "objectClass" }, SearchScope.Subtree, 0);
            return Map(c.DomainDn, c.DomainDns, gpos, ous.Select(r => ReportService.Dn(r)), objects, GpoAnalyzer.Holders(c));
        }

        public static GpoMap Map(string domainDn, string domainDns, List<GpoInfo> gpos, IEnumerable<string> ous, List<AdRow> objects, Dictionary<string, GpoAnalyzer.LinkHolder> holders)
        {
            GpoMap m = new GpoMap();
            foreach (GpoInfo g in gpos) m.Gpos[g.Guid] = g;
            Dictionary<string, MapNode> by = new Dictionary<string, MapNode>(StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<string, MapNode>> order = new List<KeyValuePair<string, MapNode>>();
            foreach (string dn in new[] { domainDn }.Concat(ous))
            {
                List<string> chain = Chain(dn, domainDn);
                MapNode n = new MapNode { Dn = dn, Depth = chain.Count - 1, Name = chain.Count == 1 ? domainDns : AdDecode.RdnValue(dn) };
                Attach(n, holders);
                n.Reach = GpoAnalyzer.Precedence(chain, holders, new List<string>());
                by[dn] = n;
                // sorted by the whole path, so every OU stands below its parent
                order.Add(new KeyValuePair<string, MapNode>(string.Join("\u0001", chain.Skip(1).Select(x => AdDecode.RdnValue(x).ToUpperInvariant()).ToArray()), n));
            }
            foreach (AdRow r in objects)
            {
                MapNode n;
                if (!by.TryGetValue(AdDecode.ParentDn(ReportService.Dn(r)) ?? "", out n)) continue;
                if (r.GetStrings("objectClass").Contains("computer")) n.Computers++; else n.Users++;
            }
            m.Nodes = order.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Value).ToList();
            foreach (GpoAnalyzer.LinkHolder h in holders.Values.OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                if (by.ContainsKey(h.Dn)) continue;
                MapNode n = new MapNode { Dn = h.Dn, Name = h.Name, Site = true };
                Attach(n, holders);
                n.Reach = n.Links;
                m.Nodes.Add(n);
            }
            return m;
        }

        static void Attach(MapNode n, Dictionary<string, GpoAnalyzer.LinkHolder> holders)
        {
            GpoAnalyzer.LinkHolder h;
            if (!holders.TryGetValue(n.Dn, out h)) return;
            n.Blocks = h.BlockInheritance;
            n.Links = h.Links.OrderBy(l => l.LinkOrder).ToList();
        }

        /// <summary>The domain, then every OU down to this one.</summary>
        static List<string> Chain(string dn, string domainDn)
        {
            List<string> l = new List<string>();
            for (string cur = dn; cur != null; cur = AdDecode.ParentDn(cur))
            {
                l.Insert(0, cur);
                if (cur.Equals(domainDn, StringComparison.OrdinalIgnoreCase)) break;
            }
            return l;
        }
    }
}
