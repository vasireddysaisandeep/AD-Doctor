using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace ADDoctor
{
    /// <summary>One event as a domain controller logged it: the number, the time and the named values.</summary>
    public class RawEvent
    {
        public int Id;
        public DateTime Time;
        public string Dc = "";
        public Dictionary<string, string> Data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string this[string name] { get { return EventAnalyzer.Get(Data, name); } }
        public string By { get { string u = this["SubjectUserName"]; return u.Length == 0 || u == "-" ? "" : (this["SubjectDomainName"].Length > 0 ? this["SubjectDomainName"] + "\\" : "") + u; } }
        public bool ByMachine { get { return this["SubjectUserName"].EndsWith("$", StringComparison.Ordinal); } }

        public static RawEvent FromXml(string xml, int id, DateTime time, string dc)
        {
            RawEvent e = new RawEvent { Id = id, Time = time, Dc = dc };
            foreach (XElement el in XDocument.Parse(xml).Descendants())
            {
                if (el.HasElements) continue;
                XAttribute n = el.Attribute("Name");
                // most events use <Data Name="x">; "log cleared" has its own elements under UserData
                if (el.Name.LocalName == "Data") { if (n != null) e.Data[n.Value] = el.Value; }
                else if (el.Name.LocalName.StartsWith("Subject", StringComparison.Ordinal)) e.Data[el.Name.LocalName] = el.Value;
            }
            return e;
        }
    }

    /// <summary>One line on the Activity page.</summary>
    public class ActivityItem
    {
        public DateTime Time;
        public int Id;
        public string Dc = "", Area = "", What = "", Target = "", TargetDn = "", By = "", Source = "", Detail = "", Reason = "";
        public bool Admin;       // sensitive: an admin group, a weaker account, a security policy or the log itself
        public bool Gone;        // the object was deleted, so it can't be opened
    }

    /// <summary>How far one domain controller's Security log goes back.</summary>
    public class ActivityLog
    {
        public string Dc = "", Mode = "";
        public DateTime? Oldest;
        public long Records, Bytes, MaxBytes;
    }

    /// <summary>A kind of event the page needs, the audit setting that turns it on, and which DCs logged it.</summary>
    public class AuditTopic
    {
        public string Name, Setting, Note;
        public bool EveryDc;                 // busy enough that every DC should have some
        public List<string> SeenOn = new List<string>();
        public Predicate<RawEvent> Match;
    }

    public class ActivityData
    {
        public DateTime From, To;
        public int Hours;
        public List<string> Dcs = new List<string>();        // asked, whether they answered or not
        public List<string> Read = new List<string>();       // answered
        public List<ActivityItem> Failures = new List<ActivityItem>(), Lockouts = new List<ActivityItem>(), Changes = new List<ActivityItem>();
        public List<ActivityLog> Logs = new List<ActivityLog>();
        public List<AuditTopic> Topics = new List<AuditTopic>();
        public List<string> Notes = new List<string>();      // what makes the picture incomplete
        public List<DomainAudit.CollectError> Errors = new List<DomainAudit.CollectError>();
    }

    public class SignInUser
    {
        public string Name;
        public int Count, Ntlm, Rc4;
        public DateTime Last;
        public Dictionary<string, int> From = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>An account that still signs in, or gets a ticket, with an old protocol.</summary>
    public class OldProtocolUse
    {
        public string Protocol, Account, Service, From;
        public int Count;
        public DateTime Last;
    }

    public class SignInData
    {
        public DateTime From, To;
        public int Hours;
        public Dictionary<string, SignInUser> Users = new Dictionary<string, SignInUser>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, OldProtocolUse> Old = new Dictionary<string, OldProtocolUse>(StringComparer.OrdinalIgnoreCase);
        public List<DateTime> Times = new List<DateTime>();
        public List<string> Notes = new List<string>();
        public List<DomainAudit.CollectError> Errors = new List<DomainAudit.CollectError>();
    }

    /// <summary>Turns raw Security events into the lines of the Activity page. No network here, so the rules can be tested.</summary>
    public static class ActivityRules
    {
        public const string Users = "Users", Groups = "Groups", Computers = "Computers", OusGpos = "OUs and GPOs", Permissions = "Permissions", Policy = "Policy and security", Dns = "DNS", Other = "Other objects";
        public static readonly string[] Areas = { Users, Groups, Computers, OusGpos, Permissions, Policy, Dns, Other };

        public const string WrongPassword = "Wrong password", UnknownUser = "Unknown user name", Blocked = "Locked, disabled or expired", PasswordExpired = "Password expired", OtherReason = "Other";
        public static readonly string[] Reasons = { WrongPassword, UnknownUser, Blocked, PasswordExpired, OtherReason };

        // id -> area, text
        static readonly Dictionary<int, string[]> Known = new Dictionary<int, string[]>
        {
            { 4720, new[] { Users, "User created" } }, { 4722, new[] { Users, "Account enabled" } }, { 4723, new[] { Users, "Password changed by the user" } },
            { 4724, new[] { Users, "Password reset" } }, { 4725, new[] { Users, "Account disabled" } }, { 4726, new[] { Users, "User deleted" } },
            { 4738, new[] { Users, "User changed" } }, { 4767, new[] { Users, "Account unlocked" } }, { 4781, new[] { Users, "Account renamed" } },
            { 4765, new[] { Users, "SID history added" } }, { 4766, new[] { Users, "SID history could not be added" } }, { 4780, new[] { Permissions, "Admin protection applied" } },
            { 4727, new[] { Groups, "Group created" } }, { 4731, new[] { Groups, "Group created" } }, { 4754, new[] { Groups, "Group created" } },
            { 4744, new[] { Groups, "Group created" } }, { 4749, new[] { Groups, "Group created" } }, { 4759, new[] { Groups, "Group created" } },
            { 4730, new[] { Groups, "Group deleted" } }, { 4734, new[] { Groups, "Group deleted" } }, { 4758, new[] { Groups, "Group deleted" } },
            { 4748, new[] { Groups, "Group deleted" } }, { 4753, new[] { Groups, "Group deleted" } }, { 4763, new[] { Groups, "Group deleted" } },
            { 4735, new[] { Groups, "Group changed" } }, { 4737, new[] { Groups, "Group changed" } }, { 4755, new[] { Groups, "Group changed" } },
            { 4745, new[] { Groups, "Group changed" } }, { 4750, new[] { Groups, "Group changed" } }, { 4760, new[] { Groups, "Group changed" } }, { 4764, new[] { Groups, "Group type changed" } },
            { 4728, new[] { Groups, Added } }, { 4732, new[] { Groups, Added } }, { 4756, new[] { Groups, Added } },
            { 4746, new[] { Groups, Added } }, { 4751, new[] { Groups, Added } }, { 4761, new[] { Groups, Added } },
            { 4729, new[] { Groups, Removed } }, { 4733, new[] { Groups, Removed } }, { 4757, new[] { Groups, Removed } },
            { 4747, new[] { Groups, Removed } }, { 4752, new[] { Groups, Removed } }, { 4762, new[] { Groups, Removed } },
            { 4741, new[] { Computers, "Computer created" } }, { 4742, new[] { Computers, "Computer changed" } }, { 4743, new[] { Computers, "Computer deleted" } },
            { 4739, new[] { Policy, "Password policy changed" } }, { 4713, new[] { Policy, "Kerberos policy changed" } }, { 4719, new[] { Policy, "Audit policy changed" } },
            { 4706, new[] { Policy, "Trust created" } }, { 4707, new[] { Policy, "Trust removed" } }, { 4716, new[] { Policy, "Trust changed" } },
            { 4794, new[] { Policy, "DSRM password set" } }, { 1102, new[] { Policy, "Security log cleared" } }
        };
        public const string Added = "Member added", Removed = "Member removed";

        static readonly HashSet<int> Generic = new HashSet<int> { 4738, 4742, 4735, 4737, 4755, 4745, 4750, 4760 };   // "something changed", logged next to the event that says what
        static readonly HashSet<int> Deletions = new HashSet<int> { 4726, 4730, 4734, 4758, 4748, 4753, 4763, 4743 };

        // the account flags as events 4738, 4742 and 4741 write them (SAM flags, not the ones of userAccountControl); true = weakens the account
        static readonly KeyValuePair<int, string>[] Flags =
        {
            F(0x1, "account disabled"), F(0x4, "password not required"), F(0x200, "password never expires"), F(0x800, "reversible password encryption"),
            F(0x1000, "smart card required"), F(0x2000, "trusted for any delegation"), F(0x4000, "sensitive, can't be delegated"), F(0x8000, "DES encryption only"),
            F(0x10000, "no Kerberos pre-authentication"), F(0x40000, "trusted to delegate with any protocol")
        };
        const int Weak = 0x4 | 0x800 | 0x2000 | 0x8000 | 0x10000 | 0x40000;
        static KeyValuePair<int, string> F(int bit, string text) { return new KeyValuePair<int, string>(bit, text); }

        // ------------------------------------------------------------ sign-in failures

        public static string ReasonOf(string code)
        {
            switch ((code ?? "").ToLowerInvariant())
            {
                case "0x18": case "0xc000006a": return WrongPassword;
                case "0x6": case "0xc0000064": return UnknownUser;
                case "0x12": case "0xc0000234": case "0xc0000072": case "0xc0000193": case "0xc000006f": return Blocked;
                case "0x17": case "0xc0000071": case "0xc0000224": return PasswordExpired;
                default: return OtherReason;
            }
        }

        /// <summary>A failed sign-in, or null when the event isn't one (or belongs to a computer account).</summary>
        public static ActivityItem Failure(RawEvent r)
        {
            string target = r["TargetUserName"], code = r["Status"];
            if (r.Id == 4625 && r["SubStatus"].Length > 0 && r["SubStatus"] != "0x0") code = r["SubStatus"];
            if (target.Length == 0 || target == "-" || target.EndsWith("$", StringComparison.Ordinal)) return null;
            if (code == "0x0" || code == "0x19") return null;   // 0x19: the server only asked for pre-authentication
            int at = target.IndexOf('@');
            string text;
            if (!EventAnalyzer.Codes.TryGetValue(code, out text)) text = "code " + code;
            else if (code == "0x12") text = "locked, disabled, expired or outside logon hours";
            string from = r.Id == 4776 ? r["Workstation"] : EventAnalyzer.Ip(r["IpAddress"]);
            string station = r["WorkstationName"];
            if (r.Id == 4625 && station.Length > 0 && station != "-") from = from.Length > 0 ? station + " (" + from + ")" : station;
            return new ActivityItem
            {
                Id = r.Id, Time = r.Time, Dc = r.Dc, What = r.Id == 4776 ? "NTLM" : r.Id == 4625 ? "On the DC" : "Kerberos",
                Target = r.Id == 4625 || at < 0 ? target : target.Substring(0, at), Source = from.TrimStart('\\'), Reason = ReasonOf(code), Detail = char.ToUpperInvariant(text[0]) + text.Substring(1).ToLowerInvariant()
            };
        }

        /// <summary>
        /// One failed attempt is often logged twice: by the DC that was asked and by the PDC it checks with, or as a ticket and as a logon.
        /// Drops such an echo when it comes within two seconds from another DC or as another event; repeats of the same event all count.
        /// </summary>
        public static List<ActivityItem> WithoutEchoes(List<ActivityItem> items)
        {
            items.Sort((a, b) => a.Time.CompareTo(b.Time));
            List<ActivityItem> kept = new List<ActivityItem>();
            Dictionary<string, List<KeyValuePair<ActivityItem, HashSet<string>>>> open = new Dictionary<string, List<KeyValuePair<ActivityItem, HashSet<string>>>>(StringComparer.OrdinalIgnoreCase);
            foreach (ActivityItem i in items)
            {
                string key = i.Target + "|" + i.Reason, origin = i.Dc + "|" + i.Id;
                List<KeyValuePair<ActivityItem, HashSet<string>>> near;
                if (!open.TryGetValue(key, out near)) open[key] = near = new List<KeyValuePair<ActivityItem, HashSet<string>>>();
                near.RemoveAll(k => (i.Time - k.Key.Time).TotalSeconds > 2);
                bool echo = false;
                foreach (KeyValuePair<ActivityItem, HashSet<string>> k in near)
                {
                    if (!k.Value.Add(origin)) continue;
                    if (k.Key.Source.Length == 0) k.Key.Source = i.Source;
                    echo = true;
                    break;
                }
                if (echo) continue;
                near.Add(new KeyValuePair<ActivityItem, HashSet<string>>(i, new HashSet<string> { origin }));
                kept.Add(i);
            }
            kept.Reverse();   // newest first
            return kept;
        }

        // ------------------------------------------------------------ lockouts

        /// <summary>Lockouts (4740, logged by the DC and by the PDC) with who unlocked the account afterwards.</summary>
        public static List<ActivityItem> Lockouts(IEnumerable<RawEvent> events)
        {
            List<RawEvent> all = new List<RawEvent>(events);
            all.Sort((a, b) => a.Time.CompareTo(b.Time));
            List<ActivityItem> list = new List<ActivityItem>();
            foreach (RawEvent r in all)
            {
                string who = r["TargetUserName"];
                if (r.Id == 4740)
                {
                    string from = r["TargetDomainName"].TrimStart('\\');
                    ActivityItem same = list.FindLast(x => x.Target.Equals(who, StringComparison.OrdinalIgnoreCase) && (r.Time - x.Time).TotalSeconds < 30);
                    if (same != null) { if (same.Source.Length == 0) same.Source = from; continue; }
                    list.Add(new ActivityItem { Id = 4740, Time = r.Time, Dc = r.Dc, Area = Users, What = "Account locked out", Target = who, Source = from });
                }
                else if (r.Id == 4767)
                {
                    ActivityItem last = list.FindLast(x => x.Target.Equals(who, StringComparison.OrdinalIgnoreCase));
                    if (last != null && last.By.Length == 0) { last.By = r.By; last.Detail = "Unlocked " + r.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }
                }
            }
            list.Reverse();
            return list;
        }

        // ------------------------------------------------------------ changes

        /// <summary>Groups that lead to control over the domain: found by their fixed SID, so it works in every language.</summary>
        public static bool IsAdminGroup(string sid, string name)
        {
            if (string.Equals(name, "DnsAdmins", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(sid)) return false;
            string rid = sid.Substring(sid.LastIndexOf('-') + 1);
            if (sid.StartsWith("S-1-5-32-", StringComparison.Ordinal)) return Array.IndexOf(new[] { "544", "548", "549", "550", "551" }, rid) >= 0;
            return sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && Array.IndexOf(new[] { "512", "518", "519", "520", "526", "527" }, rid) >= 0;
        }

        /// <summary>All changes, newest first. gpoNames: GUID with braces -> display name; sidNames: names of members that were logged by SID only.</summary>
        public static List<ActivityItem> Changes(IEnumerable<RawEvent> events, IDictionary<string, string> gpoNames, IDictionary<string, string> sidNames)
        {
            List<RawEvent> accounts = new List<RawEvent>(), directory = new List<RawEvent>();
            foreach (RawEvent r in events)
            {
                if (r.Id >= 5136 && r.Id <= 5141) directory.Add(r);
                else if (Known.ContainsKey(r.Id)) accounts.Add(r);
            }
            List<ActivityItem> all = new List<ActivityItem>();
            Dictionary<string, List<DateTime>> specific = new Dictionary<string, List<DateTime>>(StringComparer.OrdinalIgnoreCase);
            foreach (RawEvent r in accounts) if (!Generic.Contains(r.Id)) Note(specific, r["TargetUserName"], r.Time);
            List<ActivityItem> fromDirectory = Directory(directory, gpoNames, accounts.Count > 0);
            Dictionary<string, List<DateTime>> named = new Dictionary<string, List<DateTime>>(StringComparer.OrdinalIgnoreCase);
            foreach (ActivityItem x in fromDirectory) Note(named, x.Area + "|" + x.By, x.Time);
            foreach (RawEvent r in accounts)
            {
                ActivityItem i = Account(r, sidNames);
                if (i == null) continue;
                if (Generic.Contains(r.Id) && !i.Admin)
                {
                    if (Near(specific, i.Target, i.Time)) continue;
                    // the directory event names the attributes; the account event only says that something changed
                    if (i.Detail.Length == 0 && Near(named, i.Area + "|" + i.By, i.Time)) continue;
                }
                all.Add(i);
            }
            all.AddRange(fromDirectory);
            all.Sort((a, b) => b.Time.CompareTo(a.Time));
            return all;
        }

        static void Note(Dictionary<string, List<DateTime>> d, string key, DateTime t)
        {
            List<DateTime> l;
            if (!d.TryGetValue(key, out l)) d[key] = l = new List<DateTime>();
            l.Add(t);
        }

        static bool Near(Dictionary<string, List<DateTime>> d, string key, DateTime t)
        {
            List<DateTime> l;
            return d.TryGetValue(key, out l) && l.Exists(x => Math.Abs((x - t).TotalSeconds) <= 2);
        }

        static ActivityItem Account(RawEvent r, IDictionary<string, string> sidNames)
        {
            string[] k = Known[r.Id];
            string by = r["SubjectUserName"];
            bool computer = r["TargetUserName"].EndsWith("$", StringComparison.Ordinal);
            // computers renew their own password and names all the time
            if (Generic.Contains(r.Id) && (r.ByMachine || by == "ANONYMOUS LOGON")) return null;
            ActivityItem i = new ActivityItem { Id = r.Id, Time = r.Time, Dc = r.Dc, Area = k[0], What = k[1], Target = r["TargetUserName"], By = r.By, Gone = Deletions.Contains(r.Id) };
            if (computer && i.Area == Users) i.Area = Computers;
            if (k[1] == Added || k[1] == Removed)
            {
                string dn = r["MemberName"], sid = r["MemberSid"], name;
                if (dn.Length > 1) name = AdDecode.RdnValue(dn);
                else if (sidNames == null || !sidNames.TryGetValue(sid, out name)) name = sid;
                i.Detail = name;
                i.Admin = IsAdminGroup(r["TargetSid"], i.Target);
                return i;
            }
            switch (r.Id)
            {
                case 4781: i.Target = r["NewTargetUserName"]; i.Detail = "Was " + r["OldTargetUserName"]; if (i.Target.EndsWith("$", StringComparison.Ordinal)) i.Area = Computers; break;
                case 4738: case 4742: AccountDetail(i, r); break;
                case 4739: i.Target = r["DomainName"]; i.Admin = true; i.Detail = PolicyDetail(r); break;
                case 4719: i.Target = r.Dc; i.Admin = true; i.Detail = "Changed on this domain controller only, or by Group Policy"; break;
                case 1102: i.Target = r.Dc; i.Admin = true; i.Detail = "Older events of this domain controller are gone"; break;
                case 4794: i.Target = r.Dc; i.Admin = true; break;
                case 4713: i.Target = r.Dc; i.Admin = true; break;
                case 4706: case 4707: case 4716: i.Target = r["DomainName"]; i.Admin = true; break;
                case 4765: i.Admin = true; i.Detail = "From " + r["SourceUserName"]; break;
            }
            if (r.Id == 4719 && r.ByMachine) return null;   // Group Policy refresh writes the same settings again
            return i;
        }

        static bool Set(string v) { return v.Length > 0 && v != "-" && v != "%%1793" && v != "<value not set>"; }

        static void AccountDetail(ActivityItem i, RawEvent r)
        {
            List<string> d = new List<string>();
            int was = Hex(r["OldUacValue"]), now = Hex(r["NewUacValue"]);
            if (was >= 0 && now >= 0)
                foreach (KeyValuePair<int, string> f in Flags)
                {
                    if ((was & f.Key) == (now & f.Key)) continue;
                    d.Add(f.Value + ((now & f.Key) != 0 ? ": on" : ": off"));
                    if ((now & f.Key & Weak) != 0) i.Admin = true;
                }
            foreach (string[] n in new[] { new[] { "DisplayName", "display name" }, new[] { "UserPrincipalName", "UPN" }, new[] { "HomeDirectory", "home folder" }, new[] { "ScriptPath", "logon script" },
                new[] { "ProfilePath", "profile path" }, new[] { "UserWorkstations", "allowed computers" }, new[] { "AccountExpires", "account expiry" }, new[] { "PrimaryGroupId", "primary group" }, new[] { "LogonHours", "logon hours" },
                new[] { "AllowedToDelegateTo", "delegation to" }, new[] { "SidHistory", "SID history" }, new[] { "DnsHostName", "DNS name" }, new[] { "ServicePrincipalNames", "service names" } })
            {
                string v = r[n[0]];
                if (!Set(v)) continue;
                d.Add(n[0] == "LogonHours" ? n[1] : n[1] + " " + (v == "%%1794" ? "never" : Short(v)));
                if (n[0] == "AllowedToDelegateTo" || n[0] == "SidHistory") i.Admin = true;
            }
            i.Detail = Cap(string.Join(", ", d.ToArray()));
        }

        static string PolicyDetail(RawEvent r)
        {
            List<string> d = new List<string>();
            foreach (string[] n in new[] { new[] { "MinPasswordLength", "minimum length" }, new[] { "PasswordHistoryLength", "history" }, new[] { "MaxPasswordAge", "maximum age" }, new[] { "MinPasswordAge", "minimum age" },
                new[] { "PasswordProperties", "password rules" }, new[] { "LockoutThreshold", "lockout after" }, new[] { "LockoutDuration", "lockout time" }, new[] { "LockoutObservationWindow", "lockout counter reset" }, new[] { "MachineAccountQuota", "computers a user may join" } })
                if (Set(r[n[0]])) d.Add(n[1] + " " + Short(r[n[0]]));
            return Cap(string.Join(", ", d.ToArray()));
        }

        static int Hex(string s)
        {
            int v;
            return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) ? v : -1;
        }

        static string Short(string s) { s = s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim(); return s.Length > 80 ? s.Substring(0, 77) + "..." : s; }
        static string Cap(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        // ------------------------------------------------------------ directory objects (5136 changed, 5137 created, 5138 restored, 5139 moved, 5141 deleted)

        // the account events already report these
        static readonly HashSet<string> Covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "member", "userAccountControl", "pwdLastSet", "lockoutTime", "unicodePwd", "sAMAccountName", "accountExpires", "logonHours", "userPrincipalName", "primaryGroupID", "groupType", "cn", "name" };
        const string Rbcd = "msDS-AllowedToActOnBehalfOfOtherIdentity", Acl = "nTSecurityDescriptor";

        static string AreaOf(string cls, string dn)
        {
            if (GpoGuid(dn) != null) return OusGpos;
            switch (cls.ToLowerInvariant())
            {
                case "user": case "inetorgperson": case "msds-managedserviceaccount": case "msds-groupmanagedserviceaccount": return Users;
                case "group": return Groups;
                case "computer": return Computers;
                case "organizationalunit": case "domaindns": case "grouppolicycontainer": return OusGpos;
                case "dnsnode": case "dnszone": return Dns;
                case "msds-passwordsettings": case "trusteddomain": return Policy;
                default: return Other;
            }
        }

        static string Noun(string cls, string dn)
        {
            if (GpoGuid(dn) != null) return "GPO";
            switch (cls.ToLowerInvariant())
            {
                case "user": case "inetorgperson": return "User";
                case "msds-managedserviceaccount": case "msds-groupmanagedserviceaccount": return "Service account";
                case "group": return "Group";
                case "computer": return "Computer";
                case "organizationalunit": return "OU";
                case "domaindns": return "Domain";
                case "dnsnode": return "DNS record";
                case "dnszone": return "DNS zone";
                case "contact": return "Contact";
                case "printqueue": return "Printer";
                case "msds-passwordsettings": return "Password policy";
                case "trusteddomain": return "Trust";
                default: return "Object";
            }
        }

        static string GpoGuid(string dn)
        {
            int p = dn.IndexOf(",CN=Policies,CN=System,", StringComparison.OrdinalIgnoreCase);
            if (p < 0) return null;
            int a = dn.LastIndexOf('{', p), b = a < 0 ? -1 : dn.IndexOf('}', a);
            return b < 0 ? null : dn.Substring(a, b - a + 1);
        }

        static string NameOf(string dn, string cls, IDictionary<string, string> gpoNames)
        {
            string guid = GpoGuid(dn), name;
            if (guid != null) return gpoNames != null && gpoNames.TryGetValue(guid, out name) ? name : guid;
            if (cls.Equals("dnsNode", StringComparison.OrdinalIgnoreCase))
            {
                List<string> p = AdDecode.SplitDn(dn);
                if (p.Count > 1) return AdDecode.RdnValue(p[0]) + "." + AdDecode.RdnValue(p[1]);
            }
            string n = AdDecode.RdnValue(dn);
            int del = n.IndexOf("\nDEL:", StringComparison.OrdinalIgnoreCase);
            if (del < 0) del = n.IndexOf("\\0ADEL:", StringComparison.OrdinalIgnoreCase);
            return del > 0 ? n.Substring(0, del) : n;
        }

        static List<ActivityItem> Directory(List<RawEvent> events, IDictionary<string, string> gpoNames, bool accountEvents)
        {
            List<ActivityItem> list = new List<ActivityItem>();
            Dictionary<string, List<DateTime>> created = new Dictionary<string, List<DateTime>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, KeyValuePair<ActivityItem, List<string>>> edits = new Dictionary<string, KeyValuePair<ActivityItem, List<string>>>(StringComparer.OrdinalIgnoreCase);
            events.Sort((a, b) => a.Time.CompareTo(b.Time));
            foreach (RawEvent r in events) if (r.Id == 5137) Note(created, NameOf(r["ObjectDN"], r["ObjectClass"], gpoNames), r.Time);
            foreach (RawEvent r in events)
            {
                string attr = r["AttributeLDAPDisplayName"], cls = r["ObjectClass"];
                // computers register DNS records and domain controllers refresh permissions; a computer that gives itself delegation rights is worth a look
                if (r.ByMachine && !attr.Equals(Rbcd, StringComparison.OrdinalIgnoreCase)) continue;
                string dn = r.Id == 5138 || r.Id == 5139 ? r["NewObjectDN"] : r["ObjectDN"];
                string area = AreaOf(cls, dn), noun = Noun(cls, dn), name = NameOf(dn, cls, gpoNames);
                bool account = area == Users || area == Groups || area == Computers;
                ActivityItem i = new ActivityItem { Id = r.Id, Time = r.Time, Dc = r.Dc, Area = area, Target = name, TargetDn = dn, By = r.By };
                if (r.Id == 5137 || r.Id == 5141)
                {
                    if (account && accountEvents) continue;                       // 4720, 4726 and so on say the same
                    if (noun == "GPO" && !cls.Equals("groupPolicyContainer", StringComparison.OrdinalIgnoreCase)) continue;   // its Machine and User folders
                    i.What = noun + (r.Id == 5137 ? " created" : " deleted");
                    i.Gone = r.Id == 5141;
                    list.Add(i);
                    continue;
                }
                if (r.Id == 5138) { i.What = noun + " restored"; i.Detail = "Back in " + Parent(dn); list.Add(i); continue; }
                if (r.Id == 5139)
                {
                    string old = r["OldObjectDN"];
                    bool renamed = Parent(old).Equals(Parent(dn), StringComparison.OrdinalIgnoreCase);
                    i.What = noun + (renamed ? " renamed" : " moved");
                    i.Detail = renamed ? "Was " + AdDecode.RdnValue(old) : "From " + Parent(old) + " to " + Parent(dn);
                    list.Add(i);
                    continue;
                }
                if (r.Id != 5136 || attr.Length == 0) continue;
                if (Near(created, name, r.Time)) continue;                        // filling in a new object
                if (account && accountEvents && Covered.Contains(attr)) continue;
                bool acl = attr.Equals(Acl, StringComparison.OrdinalIgnoreCase);
                string op = r["OpCorrelationID"];
                string key = (op.Length > 0 ? op : r.Time.ToString("s", CultureInfo.InvariantCulture)) + "|" + dn + "|" + acl;
                KeyValuePair<ActivityItem, List<string>> e;
                if (!edits.TryGetValue(key, out e))
                {
                    i.What = acl ? "Permissions changed" : noun + " changed";
                    if (acl) { i.Area = Permissions; i.Detail = noun; i.Admin = dn.StartsWith("CN=AdminSDHolder,", StringComparison.OrdinalIgnoreCase) || cls.Equals("domainDNS", StringComparison.OrdinalIgnoreCase); }
                    edits[key] = e = new KeyValuePair<ActivityItem, List<string>>(i, new List<string>());
                    list.Add(i);
                }
                if (acl) continue;
                string text = AttrText(attr, r);
                if (attr.Equals(Rbcd, StringComparison.OrdinalIgnoreCase)) e.Key.Admin = true;
                if (!e.Value.Contains(text)) e.Value.Add(text);
            }
            foreach (KeyValuePair<ActivityItem, List<string>> e in edits.Values) if (e.Value.Count > 0) e.Key.Detail = Cap(string.Join(", ", e.Value.ToArray()));
            // saving one GPO writes the same line several times
            Dictionary<string, DateTime> last = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            return list.FindAll(delegate (ActivityItem i)
            {
                if (i.Id != 5136) return true;
                string key = i.TargetDn + "|" + i.What + "|" + i.Detail + "|" + i.By;
                DateTime before;
                bool again = last.TryGetValue(key, out before) && (i.Time - before).TotalSeconds <= 60;
                if (!again) last[key] = i.Time;
                return !again;
            });
        }

        static string Parent(string dn)
        {
            List<string> p = AdDecode.SplitDn(dn);
            if (p.Count < 2) return dn;
            p.RemoveAt(0);
            if (p[0].StartsWith("DC=", StringComparison.OrdinalIgnoreCase)) return "the domain root";
            return AdDecode.RdnValue(p[0]);
        }

        /// <summary>What changed, in words. Values are shown only for harmless attributes, because an attribute can hold a password.</summary>
        static string AttrText(string attr, RawEvent r)
        {
            switch (attr.ToLowerInvariant())
            {
                case "gplink": return "GPO links";
                case "gpoptions": return "GPO inheritance";
                case "versionnumber": case "gpcmachineextensionnames": case "gpcuserextensionnames": return "settings edited";
                case "flags": return "status";
                case "dnsrecord": return "record data";
                case "dnstombstoned": return "record removed or restored";
                case "serviceprincipalname": return "service names (SPN)";
                case "msds-allowedtoactonbehalfofotheridentity": return "who may act for its users (delegation)";
                case "msds-allowedtodelegateto": return "delegation targets";
                case "msds-keycredentiallink": return "sign-in keys";
                case "managedby": case "description": case "displayname":
                    string v = r["AttributeValue"];
                    if (r["OperationType"] == "%%14675" || v.Length == 0) return attr;
                    return attr + " \u201C" + Short(attr.Equals("managedBy", StringComparison.OrdinalIgnoreCase) ? AdDecode.RdnValue(v) : v) + "\u201D";
                default: return attr;
            }
        }

        // ------------------------------------------------------------ audit settings

        static AuditTopic T(string name, string setting, bool everyDc, string note, Predicate<RawEvent> match) { return new AuditTopic { Name = name, Setting = setting, EveryDc = everyDc, Note = note, Match = match }; }
        static bool In(int id, params int[] ids) { return Array.IndexOf(ids, id) >= 0; }

        public static List<AuditTopic> NewTopics()
        {
            return new List<AuditTopic>
            {
                T("Failed Kerberos sign-ins", "Account Logon > Kerberos Authentication Service: Failure", true, null, r => r.Id == 4771 || (r.Id == 4768 && r["Status"] != "0x0")),
                T("Failed NTLM sign-ins", "Account Logon > Credential Validation: Failure", false, null, r => r.Id == 4776 && r["Status"] != "0x0"),
                T("Successful sign-ins", "Account Logon > Kerberos Authentication Service: Success", true, null, r => r.Id == 4768 && r["Status"] == "0x0"),
                T("Users, passwords and lockouts", "Account Management > User Account Management: Success", false, null, r => In(r.Id, 4720, 4722, 4723, 4724, 4725, 4726, 4738, 4740, 4767, 4781)),
                T("Security groups and members", "Account Management > Security Group Management: Success", false, null, r => In(r.Id, 4727, 4728, 4729, 4730, 4731, 4732, 4733, 4734, 4735, 4737, 4754, 4755, 4756, 4757, 4758)),
                T("Distribution groups", "Account Management > Distribution Group Management: Success", false, null, r => r.Id >= 4744 && r.Id <= 4763 && !In(r.Id, 4754, 4755, 4756, 4757, 4758)),
                T("Computer accounts", "Account Management > Computer Account Management: Success", false, null, r => In(r.Id, 4741, 4742, 4743)),
                T("OUs, GPOs, moves, permissions and DNS", "DS Access > Directory Service Changes: Success", false, "It also needs an auditing entry on the domain: in Active Directory Users and Computers, open the domain's Properties > Security > Advanced > Auditing.", r => r.Id >= 5136 && r.Id <= 5141),
                T("Password, lockout and audit policy", "Policy Change > Authentication Policy Change and Audit Policy Change: Success", false, null, r => In(r.Id, 4739, 4713, 4719, 4706, 4707, 4716))
            };
        }

        // ------------------------------------------------------------ time slots for the charts

        /// <summary>The start of every column: 24 hours, or one per day.</summary>
        public static List<DateTime> Slots(DateTime to, int hours)
        {
            List<DateTime> l = new List<DateTime>();
            if (hours <= 24) { DateTime h = to.Date.AddHours(to.Hour); for (int i = 23; i >= 0; i--) l.Add(h.AddHours(-i)); }
            else for (int i = hours / 24 - 1; i >= 0; i--) l.Add(to.Date.AddDays(-i));
            return l;
        }

        /// <summary>Index of the column a time belongs to; the few hours before the first full day count for the first column.</summary>
        public static int SlotOf(List<DateTime> slots, DateTime t)
        {
            for (int i = slots.Count - 1; i > 0; i--) if (t >= slots[i]) return i;
            return 0;
        }

        // ------------------------------------------------------------ successful sign-ins

        public static void AddSignIn(SignInData d, RawEvent r)
        {
            string user = r["TargetUserName"];
            int at = user.IndexOf('@');
            if (at > 0) user = user.Substring(0, at);
            if (user.Length == 0 || user == "-") return;
            bool computer = user.EndsWith("$", StringComparison.Ordinal);
            string enc = r["TicketEncryptionType"].ToLowerInvariant();
            bool rc4 = enc == "0x17" || enc == "0x18", des = enc == "0x1" || enc == "0x3";
            if (r.Id == 4769)
            {
                if (rc4 || des) Old(d, rc4 ? "RC4" : "DES", user, r["ServiceName"], EventAnalyzer.Ip(r["IpAddress"]), r.Time);
                return;
            }
            if (computer) return;
            string from = r.Id == 4776 ? r["Workstation"].TrimStart('\\') : EventAnalyzer.Ip(r["IpAddress"]);
            if (from == "::1" || from == "127.0.0.1") from = r.Dc;
            SignInUser u;
            if (!d.Users.TryGetValue(user, out u)) d.Users[user] = u = new SignInUser { Name = user };
            u.Count++;
            if (r.Time > u.Last) u.Last = r.Time;
            if (from.Length > 0) { int n; u.From.TryGetValue(from, out n); u.From[from] = n + 1; }
            d.Times.Add(r.Time);
            if (r.Id == 4776) { u.Ntlm++; Old(d, "NTLM", user, "", from, r.Time); }
            else if (rc4 || des) { u.Rc4++; Old(d, rc4 ? "RC4" : "DES", user, "sign-in", from, r.Time); }
        }

        static void Old(SignInData d, string protocol, string account, string service, string from, DateTime t)
        {
            string key = protocol + "|" + account + "|" + service + "|" + from;
            OldProtocolUse o;
            if (!d.Old.TryGetValue(key, out o)) d.Old[key] = o = new OldProtocolUse { Protocol = protocol, Account = account, Service = service, From = from };
            o.Count++;
            if (t > o.Last) o.Last = t;
        }
    }
}
