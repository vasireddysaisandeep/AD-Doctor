using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.Security.AccessControl;
using System.Threading.Tasks;

namespace ADDoctor
{
    /// <summary>More reports: sign-in limits, memberships, BitLocker and LAPS, Group Policy, trusts, password policies and deleted objects.</summary>
    public static partial class ReportService
    {
        public const int OldComputerPasswordDays = 90;

        static readonly string[] MemberCols = { "Group|1.2*", "Member|1.2*", "Member type|120", "Logon name|150", "Status|80", "Group type|170", "Group location|csv", "Member location|csv", "Member distinguished name|csv" };
        static readonly string[] GpoCols = { "Name|1.4*", "Status|170", "Links|60", "Linked to|2*", "WMI filter|*", "Changed|135", "Created|csv", "GUID|csv", "Distinguished name|csv" };
        static readonly string[] LinkCols = { "Group Policy|1.3*", "Linked to|1.6*", "Order|60", "Link|80", "Enforced|80", "Blocks inheritance|130", "Policy status|170", "GUID|csv", "Distinguished name|csv" };
        static readonly string[] DeletedCols = { "Name|1.3*", "Type|130", "Logon name|150", "Deleted|135", "Was in|1.6*", "Created|135", "Recycled|80", "Distinguished name|csv" };

        static void AddMore(List<Report> l, Func<string, string, string, Func<AdRow, ReportContext, bool>, Report> user, Func<string, string, string, Func<AdRow, ReportContext, bool>, Report> pwd,
            Func<string, string, string, string, Func<AdRow, ReportContext, bool>, Report> group, Func<string, string, string, Func<AdRow, ReportContext, bool>, Report> comp)
        {
            // ---- users
            user("users-changed", "Recently changed users", "Accounts with any change in the last " + RecentDays + " days. The stored last sign-in also counts as a change, about every two weeks.",
                (r, x) => Within(r.Date("whenChanged"), x.Now.AddDays(-RecentDays), x.Now));
            user("users-smartcard", "Smart card required", "Accounts that can sign in only with a smart card.", (r, x) => (r.Int("userAccountControl") & 0x40000) != 0);
            user("users-nopreauth", "No Kerberos pre-authentication", "Accounts whose password can be guessed offline by anyone on the network (AS-REP roasting).", (r, x) => (r.Int("userAccountControl") & 0x400000) != 0);
            user("users-sidhistory", "Users with SID history", "Accounts that also hold the rights of an older account, usually left over from a migration.", (r, x) => r.Has("sIDHistory"));
            Add(l, "users-exact", Users, "Exact last sign-in", "The newest sign-in that any domain controller has seen. Other lists use the replicated date, which can be up to 14 days behind.",
                new[] { "Name|1.3*", "Logon name|150", "Status|80", "Last sign-in|135", "Days ago|80", "Domain controller|1.2*", "Replicated date|135", "Location|csv", "Distinguished name|csv" }, ExactSignIns);
            Add(l, "users-hours", Users, "Users with sign-in hours", "Accounts that may sign in only at certain hours.",
                new[] { "Name|1.3*", "Logon name|150", "Status|80", "Hours allowed per week|170", "Last sign-in|135", "Location|1.4*", "Distinguished name|csv" },
                (c, x) => HourList(c.Search(c.DomainDn, "(&(objectCategory=person)(objectClass=user)(logonHours=*))", With(UserProps, "logonHours"), SearchScope.Subtree, 0)));
            Add(l, "users-workstations", Users, "Users limited to certain computers", "Accounts that may sign in only on the computers listed.",
                new[] { "Name|1.2*", "Logon name|150", "Status|80", "Allowed computers|2*", "Last sign-in|135", "Location|csv", "Distinguished name|csv" },
                (c, x) => WorkstationList(c.Search(c.DomainDn, "(&(objectCategory=person)(objectClass=user)(userWorkstations=*))", With(UserProps, "userWorkstations"), SearchScope.Subtree, 0)));

            // ---- passwords
            pwd("pwd-mustchange", "Must change password", "Enabled accounts that have to choose a new password at the next sign-in.", (r, x) => !Disabled(r) && Password(r, x) == "Must change");
            Add(l, "pwd-cantchange", Passwords, "Can't change password", "Accounts that are not allowed to change their own password.", PwdCols, (c, x) =>
            {
                List<AdRow> rows = c.SearchWithDacl(c.DomainDn, UserFilter, UserProps, SearchScope.Subtree);
                ReportResult res = PasswordList(rows, x, (r, y) => { byte[] sd = r.Bytes("nTSecurityDescriptor"); return sd != null && CannotChangePassword(new RawSecurityDescriptor(sd, 0)); });
                Unreadable(res, rows, "account(s)");
                return res;
            });

            // ---- admins
            Add(l, "admin-changes", Admins, "Recent admin group changes", "Accounts added to or removed from the built-in admin groups in the last " + AdminChangeDays + " days. Read from the directory itself, so it works without auditing. Activity shows who did it.",
                new[] { "Account|1.2*", "Change|90", "Admin group|1.2*", "When|135", "Domain controller|*", "Distinguished name|csv" },
                (c, x) => AdminChangeList(c, x));

            // ---- groups
            group("groups-changed", "Recently changed groups", "Groups with any change in the last " + RecentDays + " days, new members included.", "", (r, x) => Within(r.Date("whenChanged"), x.Now.AddDays(-RecentDays), x.Now));
            Add(l, "groups-members", Groups, "All group memberships", "One line for every direct member of every group. Members through the primary group, such as Domain Users, are not listed.", MemberCols, (c, x) => Memberships(c, false));
            Add(l, "groups-nested", Groups, "Nested groups", "Groups that are members of another group.", MemberCols, (c, x) => Memberships(c, true));
            Add(l, "groups-manager-disabled", Groups, "Groups with a disabled manager", "Groups whose manager can no longer sign in.", GroupCols, (c, x) =>
            {
                HashSet<string> off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (AdRow r in c.Search(c.DomainDn, "(&(objectCategory=person)(objectClass=user)(userAccountControl" + Bit + "2))", new[] { "distinguishedName" }, SearchScope.Subtree, 0)) off.Add(Dn(r));
                return GroupList(c.Search(c.DomainDn, "(&(objectCategory=group)(managedBy=*))", GroupProps, SearchScope.Subtree, 0), x, (r, y) => off.Contains(r.Str("managedBy")));
            });

            // ---- computers
            comp("comp-never", "Computers that never signed in", "Enabled computer accounts without any recorded sign-in.", (r, x) => !Disabled(r) && !r.FileTime("lastLogonTimestamp").HasValue);
            comp("comp-oldpwd", "Old computer passwords", "Enabled computers whose own password is older than " + OldComputerPasswordDays + " days. Windows changes it every 30 days, so these are probably no longer in use.",
                (r, x) => !Disabled(r) && r.FileTime("pwdLastSet") < x.Now.AddDays(-OldComputerPasswordDays));
            Add(l, "comp-bitlocker", Computers, "BitLocker recovery keys", "Which Windows computers have a recovery key stored in Active Directory. The keys themselves are not shown.",
                new[] { "Name|*", "Operating system|1.4*", "Recovery key|110", "Keys|60", "Newest key|135", "Status|80", "Last sign-in|135", "Location|1.3*", "Distinguished name|csv" }, BitLockerList);
            Add(l, "comp-laps", Computers, "LAPS coverage", "Which Windows computers have their local administrator password managed by LAPS. The passwords themselves are not read.",
                new[] { "Name|*", "Operating system|1.4*", "LAPS|130", "Password changes|135", "Status|80", "Last sign-in|135", "Location|1.3*", "Distinguished name|csv" },
                (c, x) => LapsList(c.Search(c.DomainDn, "(&(objectCategory=computer)(operatingSystem=Windows*)(!(userAccountControl" + Bit + "8192)))", With(CompProps, "msLAPS-PasswordExpirationTime", "ms-Mcs-AdmPwdExpirationTime"), SearchScope.Subtree, 0), x));

            // ---- group policy
            Func<string, string, string, Func<GpoInfo, ReportContext, bool>, Report> gpo = delegate (string id, string title, string text, Func<GpoInfo, ReportContext, bool> keep)
            { return Add(l, id, Gpos, title, text, GpoCols, (c, x) => GpoList(GpoAnalyzer.LoadAll(c, true), x, keep)); };
            gpo("gpo-all", "All GPOs", "Every Group Policy object with its status and where it is linked.", null);
            Add(l, "gpo-links", Gpos, "All GPO links", "One line for every link on the domain, an OU or a site.", LinkCols, (c, x) => LinkList(GpoAnalyzer.LoadAll(c, true), GpoAnalyzer.BrokenLinks(c)));
            gpo("gpo-unlinked", "GPOs that are not linked", "Policies that apply to nobody.", (g, x) => g.Links.Count == 0);
            gpo("gpo-disabled", "GPOs that are switched off", "Policies with the user settings, the computer settings or both disabled.", (g, x) => (g.Flags & 3) != 0);
            gpo("gpo-changed", "Recently changed GPOs", "Policies created or edited in the last " + RecentDays + " days.", (g, x) => Within(g.Changed, x.Now.AddDays(-RecentDays), x.Now));
            gpo("gpo-wmi", "GPOs with a WMI filter", "Policies that apply only where a WMI query is true.", (g, x) => !string.IsNullOrEmpty(g.WmiFilterRaw));

            // ---- security
            Add(l, "sec-trusts", Security, "Trusts", "Other domains that this domain trusts or is trusted by, with their protection.",
                new[] { "Domain|1.2*", "Direction|210", "Type|140", "SID filtering|1.2*", "Selective authentication|160", "Created|135", "Changed|csv", "Distinguished name|csv" },
                (c, x) => TrustList(c.Search("CN=System," + c.DomainDn, "(objectClass=trustedDomain)", new[] { "trustPartner", "name", "distinguishedName", "trustDirection", "trustType", "trustAttributes", "whenCreated", "whenChanged" }, SearchScope.OneLevel, 0)));
            Add(l, "sec-fgpp", Security, "Fine-grained password policies", "Password policies that replace the domain policy for some users or groups. Reading them needs delegated rights; without them the list is empty.",
                new[] { "Name|1.2*", "Priority|70", "Minimum length|120", "Remembered|110", "Maximum age|110", "Complexity|90", "Locks after|90", "Applies to|1.8*", "Reversible encryption|csv", "Distinguished name|csv" },
                (c, x) => PsoList(ReadPsos(c)));

            // ---- deleted
            Func<string, string, string, string, Report> gone = delegate (string id, string title, string text, string filter)
            { return Add(l, id, Deleted, title, text, DeletedCols, (c, x) => DeletedList(c, filter)); };
            const string Only = " Active Directory keeps deleted objects for about 180 days, and only administrators can see them.";
            gone("del-all", "All deleted objects", "Users, groups, computers, contacts, OUs and Group Policies." + Only, "(|(objectClass=user)(objectClass=group)(objectClass=contact)(objectClass=organizationalUnit)(objectClass=groupPolicyContainer))");
            gone("del-users", "Deleted users", "User accounts that were deleted." + Only, "(&(objectClass=user)(!(objectClass=computer)))");
            gone("del-groups", "Deleted groups", "Groups that were deleted." + Only, "(objectClass=group)");
            gone("del-computers", "Deleted computers", "Computer accounts that were deleted." + Only, "(objectClass=computer)");
            gone("del-ous", "Deleted OUs and GPOs", "Organizational units and Group Policies that were deleted." + Only, "(|(objectClass=organizationalUnit)(objectClass=groupPolicyContainer))");
        }

        static void Unreadable(ReportResult res, List<AdRow> rows, string what)
        {
            int n = rows.FindAll(r => r.Bytes("nTSecurityDescriptor") == null).Count;
            if (n > 0) res.Notes.Add("The permissions of " + n + " " + what + " could not be read, so they are left out.");
        }

        // ============================================================ users

        static ReportResult ExactSignIns(AdConnection c, ReportContext x)
        {
            ReportResult res = new ReportResult();
            Dictionary<string, KeyValuePair<DateTime, string>> last = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);
            List<string> dcs = new List<string>();
            foreach (DcInfo d in c.Dcs) dcs.Add(d.Name);
            if (dcs.Count == 0) dcs.Add(c.ConnectedDc ?? c.Server);
            Parallel.ForEach(dcs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, delegate (string dc)
            {
                try
                {
                    List<AdRow> rows = c.SearchOn(dc, c.DomainDn, "(&(objectCategory=person)(objectClass=user)(lastLogon>=1))", new[] { "distinguishedName", "lastLogon" }, SearchScope.Subtree, 0);
                    lock (last) Newest(last, rows, dc);
                }
                catch (Exception ex) { lock (last) res.Notes.Add(dc + " could not be asked, so newer sign-ins there are missing: " + ex.Message.Trim()); }
            });
            foreach (AdRow r in c.Search(c.DomainDn, UserFilter, UserProps, SearchScope.Subtree, 0)) PutExact(res, r, last, x);
            return res;
        }

        public static void Newest(Dictionary<string, KeyValuePair<DateTime, string>> last, List<AdRow> rows, string dc)
        {
            foreach (AdRow r in rows)
            {
                DateTime? t = r.FileTime("lastLogon");
                KeyValuePair<DateTime, string> had;
                if (t.HasValue && (!last.TryGetValue(Dn(r), out had) || had.Key < t.Value)) last[Dn(r)] = new KeyValuePair<DateTime, string>(t.Value, dc.Split('.')[0]);
            }
        }

        public static void PutExact(ReportResult res, AdRow r, Dictionary<string, KeyValuePair<DateTime, string>> last, ReportContext x)
        {
            KeyValuePair<DateTime, string> hit;
            bool seen = last.TryGetValue(Dn(r), out hit);
            DateTime? copy = r.FileTime("lastLogonTimestamp"), t = seen ? hit.Key : (DateTime?)null;
            string dc = seen ? hit.Value : "";
            if (copy.HasValue && (!t.HasValue || copy.Value > t.Value)) { t = copy; dc = "not known (replicated)"; }   // the DC that saw it is gone or was not reached
            Put(res, r, StatusMark(r), Person(r), r.Str("sAMAccountName"), Status(r), t.HasValue ? When(t) : "Never", Age(t, x), dc, SignIn(r), Place(r), Dn(r));
        }

        /// <summary>Hours per week in which an account may sign in; -1 when there is no limit.</summary>
        public static int HoursAllowed(byte[] logonHours)
        {
            if (logonHours == null || logonHours.Length < 21) return -1;
            int n = 0;
            for (int i = 0; i < 21; i++) for (int b = 0; b < 8; b++) if ((logonHours[i] & (1 << b)) != 0) n++;
            return n == 168 ? -1 : n;
        }

        public static ReportResult HourList(List<AdRow> rows)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
            {
                int h = HoursAllowed(r.Bytes("logonHours"));
                if (h >= 0) Put(res, r, StatusMark(r), Person(r), r.Str("sAMAccountName"), Status(r), h == 0 ? "0 (never allowed)" : Num(h), SignIn(r), Place(r), Dn(r));
            }
            return res;
        }

        public static ReportResult WorkstationList(List<AdRow> rows)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
                Put(res, r, StatusMark(r), Person(r), r.Str("sAMAccountName"), Status(r), r.Str("userWorkstations").Replace(",", ", "), SignIn(r), Place(r), Dn(r));
            return res;
        }

        static readonly Guid ChangePassword = new Guid("ab721a53-1e2f-11d0-9819-00aa0040529b");

        /// <summary>"User cannot change password" is a pair of entries that deny Everyone and the user itself the right.</summary>
        public static bool CannotChangePassword(RawSecurityDescriptor sd)
        {
            if (sd.DiscretionaryAcl == null) return false;
            foreach (GenericAce g in sd.DiscretionaryAcl)
            {
                ObjectAce a = g as ObjectAce;
                if (a != null && a.AceQualifier == AceQualifier.AccessDenied && (a.AceFlags & AceFlags.InheritOnly) == 0 && a.ObjectAceType == ChangePassword &&
                    (a.SecurityIdentifier.Value == "S-1-1-0" || a.SecurityIdentifier.Value == "S-1-5-10")) return true;
            }
            return false;
        }

        /// <summary>The name in a DN, without the "DEL:..." that a deleted object gets.</summary>
        public static string LiveName(string dn) { return AdDecode.RdnValue(dn).Split(new[] { "\\0A", "\n" }, StringSplitOptions.None)[0]; }

        // ============================================================ admin groups

        public const int AdminChangeDays = 90;

        /// <summary>A member that came or went, from the replication data of the group.</summary>
        public class MemberChange
        {
            public string Group, MemberDn, Dc;
            public bool Added;
            public DateTime When;
            public string Member { get { return LiveName(MemberDn); } }
        }

        internal static List<MemberChange> AdminChanges(AdConnection c, List<AdRow> groups, DateTime since, List<string> notes)
        {
            List<MemberChange> l = new List<MemberChange>();
            foreach (AdRow g in groups)
            {
                try
                {
                    AdRow r = c.FindBase(Dn(g), new[] { "msDS-ReplValueMetaData" });
                    if (r == null) continue;
                    List<object> values = new List<object>();
                    foreach (string k in r.Props.Keys)
                    {
                        if (!k.StartsWith("msDS-ReplValueMetaData", StringComparison.OrdinalIgnoreCase)) continue;
                        values.AddRange(r.GetAll(k));
                        if (k.IndexOf(";range=", StringComparison.OrdinalIgnoreCase) > 0 && !k.EndsWith("-*", StringComparison.Ordinal))
                            notes.Add(g.Str("name") + " has so many members that only a part of its changes could be read.");
                    }
                    l.AddRange(Changes(g.Str("name"), ReplParser.ParseValue(values), since));
                }
                catch (Exception ex) { notes.Add("The changes of " + g.Str("name") + " could not be read: " + ex.Message.Trim()); }
            }
            l.Sort((a, b) => b.When.CompareTo(a.When));
            return l;
        }

        public static List<MemberChange> Changes(string group, List<ReplValueMeta> values, DateTime since)
        {
            List<MemberChange> l = new List<MemberChange>();
            foreach (ReplValueMeta m in values)
            {
                if (!m.Attribute.Equals("member", StringComparison.OrdinalIgnoreCase)) continue;
                DateTime? when = m.Deleted ?? m.LastChange ?? m.Created;
                if (when >= since) l.Add(new MemberChange { Group = group, MemberDn = m.ObjectDn, Added = !m.Deleted.HasValue, When = when.Value, Dc = m.OriginatingDc ?? "" });
            }
            return l;
        }

        static ReportResult AdminChangeList(AdConnection c, ReportContext x)
        {
            ReportResult res = new ReportResult();
            foreach (MemberChange m in AdminChanges(c, ReadAdmins(c, res.Notes).Groups, x.Now.AddDays(-AdminChangeDays), res.Notes))
                res.Rows.Add(new ReportRow { Dn = m.MemberDn, Mark = m.Added ? Severity.Warning : (Severity?)null, Cells = new[] { m.Member, m.Added ? "Added" : "Removed", m.Group, When(m.When), m.Dc, m.MemberDn } });
            return res;
        }

        // ============================================================ groups

        static ReportResult Memberships(AdConnection c, bool groupsOnly)
        {
            ReportResult res = new ReportResult();
            Dictionary<string, AdRow> objects = new Dictionary<string, AdRow>(StringComparer.OrdinalIgnoreCase);
            foreach (AdRow r in c.Search(c.DomainDn, groupsOnly ? "(objectCategory=group)" : "(|(objectClass=user)(objectClass=group)(objectClass=contact)(objectClass=foreignSecurityPrincipal)(objectClass=msDS-GroupManagedServiceAccount))",
                new[] { "name", "displayName", "sAMAccountName", "distinguishedName", "objectClass", "groupType", "userAccountControl" }, SearchScope.Subtree, 0)) objects[Dn(r)] = r;
            foreach (AdRow g in c.Search(c.DomainDn, "(&(objectCategory=group)(member=*))", new[] { "name", "distinguishedName", "groupType", "member" }, SearchScope.Subtree, 0))
            {
                List<string> members = g.GetStrings("member");
                foreach (string k in g.Props.Keys) if (k.StartsWith("member;range=", StringComparison.OrdinalIgnoreCase)) { members = c.GetRangedValues(Dn(g), "member"); break; }
                AddMembers(res, g, members, objects, groupsOnly);
            }
            return res;
        }

        public static void AddMembers(ReportResult res, AdRow g, List<string> members, Dictionary<string, AdRow> objects, bool groupsOnly)
        {
            foreach (string dn in members)
            {
                AdRow m;
                bool known = objects.TryGetValue(dn, out m);
                if (groupsOnly && (!known || !m.Has("groupType"))) continue;
                string name = known && !m.Has("groupType") ? Person(m) : AdDecode.RdnValue(dn);
                res.Rows.Add(new ReportRow
                {
                    Dn = dn,
                    Cells = new[] { g.Str("name"), name, known ? TypeOf(m) : "Other domain", known ? m.Str("sAMAccountName") : "", known && m.Has("userAccountControl") ? (Disabled(m) ? "Disabled" : "Enabled") : "",
                        AdDecode.GroupTypeText(g.Int("groupType")), Place(g), AdDecode.ContainerPath(AdDecode.ParentDn(dn) ?? ""), dn }
                });
            }
        }

        public static string TypeOf(AdRow r)
        {
            List<string> c = r.GetStrings("objectClass");
            return c.Contains("msDS-GroupManagedServiceAccount") || c.Contains("msDS-ManagedServiceAccount") ? "Service account" : c.Contains("computer") ? "Computer" : c.Contains("user") ? "User" : c.Contains("group") ? "Group" :
                c.Contains("contact") ? "Contact" : c.Contains("organizationalUnit") ? "OU" : c.Contains("groupPolicyContainer") ? "Group Policy" : c.Contains("foreignSecurityPrincipal") ? "Other domain" : "Other";
        }

        // ============================================================ computers

        static ReportResult BitLockerList(AdConnection c, ReportContext x)
        {
            List<AdRow> keys = c.Search(c.DomainDn, "(objectClass=msFVE-RecoveryInformation)", new[] { "distinguishedName", "whenCreated" }, SearchScope.Subtree, 0);
            ReportResult res = BitLockerRows(c.Search(c.DomainDn, "(&(objectCategory=computer)(operatingSystem=Windows*))", CompProps, SearchScope.Subtree, 0), keys);
            if (keys.Count == 0) res.Notes.Add("No recovery key is visible at all. Either none is stored in Active Directory, or this account may not see them. By default only Domain Admins can.");
            return res;
        }

        public static ReportResult BitLockerRows(List<AdRow> computers, List<AdRow> keys)
        {
            Dictionary<string, List<AdRow>> by = new Dictionary<string, List<AdRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (AdRow k in keys)
            {
                string pc = AdDecode.ParentDn(Dn(k)) ?? "";
                List<AdRow> had;
                if (!by.TryGetValue(pc, out had)) by[pc] = had = new List<AdRow>();
                had.Add(k);
            }
            ReportResult res = new ReportResult();
            foreach (AdRow r in computers)
            {
                List<AdRow> mine;
                by.TryGetValue(Dn(r), out mine);
                DateTime? newest = null;
                if (mine != null) foreach (AdRow k in mine) { DateTime? t = k.Date("whenCreated"); if (t.HasValue && (!newest.HasValue || t > newest)) newest = t; }
                bool server = r.Str("operatingSystem").IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0;
                Put(res, r, mine == null && !server && !Disabled(r) ? Severity.Warning : (Severity?)null, r.Str("name"), r.Str("operatingSystem"), mine == null ? "Missing" : "Stored", Num(mine == null ? 0 : mine.Count),
                    When(newest), Status(r), SignIn(r), Place(r), Dn(r));
            }
            return res;
        }

        public static ReportResult LapsList(List<AdRow> rows, ReportContext x)
        {
            ReportResult res = new ReportResult();
            int none = 0;
            foreach (AdRow r in rows)
            {
                DateTime? now = r.FileTime("msLAPS-PasswordExpirationTime"), old = r.FileTime("ms-Mcs-AdmPwdExpirationTime"), t = now ?? old;
                if (!t.HasValue) none++;
                bool late = t < x.Now.AddDays(-7);   // the computer should have set a new one by now
                Put(res, r, Disabled(r) ? (Severity?)null : !t.HasValue || late ? Severity.Warning : (Severity?)null, r.Str("name"), r.Str("operatingSystem"),
                    now.HasValue ? "Windows LAPS" : old.HasValue ? "Legacy LAPS" : "Not managed", t.HasValue ? When(t) : "", Status(r), SignIn(r), Place(r), Dn(r));
            }
            if (none > 0 && none == rows.Count) res.Notes.Add("No computer shows a LAPS date. LAPS is not in use, it stores passwords in Microsoft Entra ID only, or this account may not see the date.");
            return res;
        }

        // ============================================================ group policy

        public static ReportResult GpoList(List<GpoInfo> gpos, ReportContext x, Func<GpoInfo, ReportContext, bool> keep)
        {
            ReportResult res = new ReportResult();
            foreach (GpoInfo g in gpos)
            {
                if (keep != null && !keep(g, x)) continue;
                List<string> at = new List<string>();
                foreach (GpoLink l in g.Links) at.Add(l.TargetName + (l.LinkEnabled ? "" : " (link off)"));
                res.Rows.Add(new ReportRow
                {
                    Dn = g.DistinguishedName, Mark = g.Links.Count == 0 || g.Flags == 3 ? Severity.Warning : (Severity?)null,
                    Cells = new[] { g.DisplayName, g.StatusText, Num(g.Links.Count), string.Join(", ", at.ToArray()), g.WmiFilterName ?? "", When(g.Changed), When(g.Created), g.Guid, g.DistinguishedName }
                });
            }
            return res;
        }

        public static ReportResult LinkList(List<GpoInfo> gpos, List<GpoLink> broken)
        {
            ReportResult res = new ReportResult();
            foreach (GpoInfo g in gpos) foreach (GpoLink l in g.Links) AddLink(res, l, g);
            foreach (GpoLink l in broken) AddLink(res, l, null);
            return res;
        }

        static void AddLink(ReportResult res, GpoLink l, GpoInfo g)
        {
            res.Rows.Add(new ReportRow
            {
                Dn = g == null ? l.TargetDn : g.DistinguishedName, Mark = g == null ? Severity.Critical : (Severity?)null,
                Cells = new[] { l.GpoName, l.TargetName, Num(l.LinkOrder), l.LinkEnabled ? "On" : "Off", l.Enforced ? "Yes" : "No", l.TargetBlocksInheritance ? "Yes" : "No", g == null ? "Deleted" : g.StatusText, l.GpoGuid, g == null ? "" : g.DistinguishedName }
            });
        }

        // ============================================================ trusts and password policies

        public static ReportResult TrustList(List<AdRow> rows)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
            {
                int a = r.Int("trustAttributes"), dir = r.Int("trustDirection"), type = r.Int("trustType");
                bool forest = (a & 0x8) != 0, inside = (a & 0x20) != 0, quarantine = (a & 0x4) != 0, relaxed = (a & 0x40) != 0;
                string filter = inside ? "Not used inside the forest" : quarantine ? "On, strict" : forest ? (relaxed ? "Relaxed, SID history allowed" : "On") : type == 3 ? "Not used" : "Off";
                bool open = (dir & 2) != 0 && (filter == "Off" || filter.StartsWith("Relaxed", StringComparison.Ordinal));   // matters only for domains that we trust
                res.Rows.Add(new ReportRow
                {
                    Dn = null, Mark = open ? Severity.Warning : (Severity?)null,
                    Cells = new[] { r.Str("trustPartner").Length > 0 ? r.Str("trustPartner") : r.Str("name"),
                        dir == 1 ? "They trust this domain" : dir == 2 ? "This domain trusts them" : dir == 3 ? "Both ways" : "Disabled",
                        inside ? "Same forest" : forest ? "Forest" : type == 3 ? "Kerberos realm" : "External", filter, inside ? "Not used" : (a & 0x10) != 0 ? "On" : "Off", When(r.Date("whenCreated")), When(r.Date("whenChanged")), Dn(r) }
                });
            }
            return res;
        }

        internal static List<AdRow> ReadPsos(AdConnection c)
        {
            return c.Search("CN=Password Settings Container,CN=System," + c.DomainDn, "(objectClass=msDS-PasswordSettings)", new[] { "name", "distinguishedName", "msDS-PasswordSettingsPrecedence",
                "msDS-MinimumPasswordLength", "msDS-PasswordHistoryLength", "msDS-MaximumPasswordAge", "msDS-PasswordComplexityEnabled", "msDS-LockoutThreshold", "msDS-PSOAppliesTo", "msDS-PasswordReversibleEncryptionEnabled" }, SearchScope.OneLevel, 0);
        }

        /// <summary>A stored age or duration (negative, in units of 100 ns) in days, hours or minutes.</summary>
        public static string Span(long ticks)
        {
            if (ticks == long.MinValue || ticks == 0) return "None";
            TimeSpan t = TimeSpan.FromTicks(Math.Abs(ticks));
            return t.TotalDays >= 1 ? Count(t.TotalDays, "day") : t.TotalHours >= 1 ? Count(t.TotalHours, "hour") : Count(t.TotalMinutes, "minute");
        }

        static string Count(double n, string unit) { string s = Math.Round(n, 1).ToString("0.#", CultureInfo.InvariantCulture); return s + " " + unit + (s == "1" ? "" : "s"); }

        public static ReportResult PsoList(List<AdRow> rows)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
            {
                List<string> to = new List<string>();
                foreach (string dn in r.GetStrings("msDS-PSOAppliesTo")) to.Add(AdDecode.RdnValue(dn));
                string age = Span(r.Long("msDS-MaximumPasswordAge"));
                int locks = r.Int("msDS-LockoutThreshold");
                bool reversible = YesNo(r, "msDS-PasswordReversibleEncryptionEnabled") == "Yes";
                Put(res, r, reversible || to.Count == 0 ? Severity.Warning : (Severity?)null, r.Str("name"), r.Str("msDS-PasswordSettingsPrecedence"), r.Str("msDS-MinimumPasswordLength"), r.Str("msDS-PasswordHistoryLength"),
                    age == "None" ? "Never expires" : age, YesNo(r, "msDS-PasswordComplexityEnabled"), locks == 0 ? "Never" : Num(locks), to.Count == 0 ? "Nobody" : string.Join(", ", to.ToArray()), reversible ? "Yes" : "No", Dn(r));
            }
            return res;
        }

        // ============================================================ deleted objects

        static ReportResult DeletedList(AdConnection c, string filter)
        {
            ReportResult res = DeletedRows(c.SearchDeleted(filter, new[] { "name", "displayName", "sAMAccountName", "distinguishedName", "objectClass", "lastKnownParent", "whenChanged", "whenCreated", "isRecycled" }));
            bool? bin = null;
            try
            {
                AdRow p = c.FindBase("CN=Partitions," + c.ConfigDn, new[] { "msDS-EnabledFeature" });
                bin = p != null && p.GetStrings("msDS-EnabledFeature").Exists(f => f.StartsWith("CN=Recycle Bin Feature", StringComparison.OrdinalIgnoreCase));
            }
            catch { }
            if (bin == false) res.Notes.Add("The Active Directory Recycle Bin is off. A deleted object loses its group memberships and most of its details, so it can't be fully restored.");
            if (res.Rows.Count == 0) res.Notes.Add("Nothing is visible. Either nothing was deleted lately, or this account may not see deleted objects.");
            return res;
        }

        public static ReportResult DeletedRows(List<AdRow> rows)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
            {
                string name = r.Str("displayName").Length > 0 ? r.Str("displayName") : r.Str("name").Split('\n')[0];
                string parent = r.Str("lastKnownParent");
                res.Rows.Add(new ReportRow
                {
                    Cells = new[] { name, TypeOf(r), r.Str("sAMAccountName"), When(r.Date("whenChanged")), parent.Length == 0 ? "" : AdDecode.ContainerPath(parent.Replace("\n", " ")), When(r.Date("whenCreated")),
                        YesNo(r, "isRecycled") == "Yes" ? "Yes" : "No", Dn(r) }
                });
            }
            return res;
        }
    }
}
