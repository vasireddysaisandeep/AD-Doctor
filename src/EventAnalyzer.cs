using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Security;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace ADDoctor
{
    /// <summary>Reads the Security log on domain controllers to answer "who / what / from where".</summary>
    public static class EventAnalyzer
    {
        public const int MaxPerDc = 300;

        static readonly Dictionary<int, string> Names = new Dictionary<int, string>
        {
            { 4720, "User account created" }, { 4722, "Account enabled" }, { 4723, "Password change attempt (by user)" },
            { 4724, "Password reset (by admin)" }, { 4725, "Account disabled" }, { 4726, "Account deleted" },
            { 4738, "User account changed" }, { 4740, "ACCOUNT LOCKED OUT" }, { 4767, "Account unlocked" },
            { 4781, "Account renamed" }, { 4771, "Kerberos pre-auth failed" },
            { 4776, "NTLM credential validation failed" }, { 4768, "Kerberos ticket (TGT) requested" }, { 4625, "Logon failed" },
            { 4727, "Global group created" }, { 4728, "Member added (global group)" }, { 4729, "Member removed (global group)" },
            { 4730, "Global group deleted" }, { 4731, "Local group created" }, { 4732, "Member added (domain local group)" },
            { 4733, "Member removed (domain local group)" }, { 4734, "Local group deleted" }, { 4735, "Local group changed" },
            { 4737, "Global group changed" }, { 4754, "Universal group created" }, { 4755, "Universal group changed" },
            { 4756, "Member added (universal group)" }, { 4757, "Member removed (universal group)" }, { 4758, "Universal group deleted" }
        };

        internal static readonly Dictionary<string, string> Codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "0x6", "unknown user name" }, { "0x12", "account disabled, expired, locked or outside logon hours" },
            { "0x17", "password expired" }, { "0x18", "BAD PASSWORD" }, { "0x25", "clock skew too great" },
            { "0xc000006a", "BAD PASSWORD" }, { "0xc0000234", "account locked out" }, { "0xc0000072", "account disabled" },
            { "0xc0000071", "password expired" }, { "0xc0000064", "user name does not exist" },
            { "0xc000006f", "outside allowed logon hours" }, { "0xc0000070", "workstation not allowed" },
            { "0xc0000193", "account expired" }, { "0xc0000224", "must change password at next logon" },
            { "0xc000015b", "logon type not granted on this computer" }, { "0xc000006d", "bad user name or password" },
            { "0xc0000133", "clock out of sync with DC" }, { "0xc0000413", "authentication firewall (selective auth)" }
        };

        public static readonly int[] AccountIds = { 4720, 4722, 4723, 4724, 4725, 4726, 4738, 4740, 4767, 4781 };
        public static readonly int[] LockoutIds = { 4740, 4771, 4625 };
        public static readonly int[] GroupIds = { 4727, 4728, 4729, 4730, 4731, 4732, 4733, 4734, 4735, 4737, 4754, 4755, 4756, 4757, 4758 };

        /// <summary>XPath string literal; names like o'brien are wrapped in double quotes instead of being mangled.</summary>
        static string Lit(string s)
        {
            s = s ?? "";
            if (s.IndexOf('\'') < 0) return "'" + s + "'";
            if (s.IndexOf('"') < 0) return "\"" + s + "\"";
            // XPath 1.0 has no escape for quotes, so such a name cannot be queried; say so instead of silently searching for a different name
            // (AD does not allow '"' in sAMAccountName, so this only happens with malformed input)
            throw new InvalidOperationException("The account name " + s + " contains both ' and \" and cannot be used in an event log query.");
        }

        static string BuildXPath(int[] ids, string targetName, int hours, string extra)
        {
            List<string> idParts = new List<string>();
            foreach (int i in ids) idParts.Add("EventID=" + i.ToString(CultureInfo.InvariantCulture));
            long ms = (long)hours * 3600L * 1000L;
            return "*[System[(" + string.Join(" or ", idParts.ToArray()) + ") and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]" +
                   " and *[EventData[Data[@Name='TargetUserName']=" + Lit(targetName) + (extra ?? "") + "]]";
        }

        /// <summary>Lockout troubleshooting: 4740 (caller computer) + Kerberos/NTLM failures with source address.</summary>
        public static List<EventItem> LockoutSource(AdConnection c, string sam, int hours, bool allDcs, List<string> errors)
        {
            List<EventItem> all = new List<EventItem>();
            all.AddRange(Query(c, Targets(c, allDcs), BuildXPath(LockoutIds, sam, hours, null), errors));
            // 4776 is also logged for successes; filter those out on the DC so they don't use up the per-DC event budget
            all.AddRange(Query(c, Targets(c, allDcs), BuildXPath(new int[] { 4776 }, sam, hours, " and Data[@Name='Status']!='0x0'"), errors));
            all.RemoveAll(delegate (EventItem e) { return e.EventId == 4776 && e.Detail.StartsWith("0x0", StringComparison.Ordinal); });
            Sort(all);
            return all;
        }

        public static List<EventItem> AccountChanges(AdConnection c, string sam, int hours, bool allDcs, List<string> errors)
        {
            List<EventItem> all = Query(c, Targets(c, allDcs), BuildXPath(AccountIds, sam, hours, null), errors);
            Sort(all);
            return all;
        }

        public static List<EventItem> GroupChanges(AdConnection c, string groupSam, int hours, bool allDcs, List<string> errors)
        {
            List<EventItem> all = Query(c, Targets(c, allDcs), BuildXPath(GroupIds, groupSam, hours, null), errors);
            Sort(all);
            return all;
        }

        /// <summary>All lockouts (4740) in the domain, read from the PDC.</summary>
        public static List<EventItem> RecentLockouts(AdConnection c, int hours, List<string> errors)
        {
            long ms = (long)hours * 3600L * 1000L;
            string xpath = "*[System[(EventID=4740) and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]";
            List<EventItem> all = Query(c, Targets(c, false), xpath, errors);
            Sort(all);
            return all;
        }

        /// <summary>
        /// Newest user (not a computer account) that got a Kerberos TGT from one of these IP addresses, on any DC.
        /// That is the user who signed in on the device; it needs "Audit Kerberos Authentication Service" (success) on the DCs.
        /// </summary>
        public static EventItem LastUserFromIps(AdConnection c, List<string> ips, int hours, List<string> errors)
        {
            List<string> parts = new List<string>();
            foreach (string ip in ips)
            {
                if (ip.IndexOf(':') >= 0) parts.Add("Data[@Name='IpAddress']=" + Lit(ip));
                else { parts.Add("Data[@Name='IpAddress']=" + Lit("::ffff:" + ip)); parts.Add("Data[@Name='IpAddress']=" + Lit(ip)); }
            }
            if (parts.Count == 0) return null;
            long ms = (long)hours * 3600L * 1000L;
            string xpath = "*[System[(EventID=4768) and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]" +
                           " and *[EventData[Data[@Name='Status']='0x0' and (" + string.Join(" or ", parts.ToArray()) + ")]]";
            List<EventItem> all = Query(c, Targets(c, true), xpath, errors);
            all.RemoveAll(delegate (EventItem e) { return string.IsNullOrEmpty(e.Target) || e.Target.EndsWith("$", StringComparison.Ordinal); });
            Sort(all);
            return all.Count > 0 ? all[0] : null;
        }

        static void Sort(List<EventItem> l) { l.Sort(delegate (EventItem a, EventItem b) { return b.Time.CompareTo(a.Time); }); }

        static List<string> Targets(AdConnection c, bool allDcs)
        {
            List<string> t = new List<string>();
            if (allDcs) foreach (DcInfo d in c.Dcs) t.Add(d.Name);
            else t.Add(!string.IsNullOrEmpty(c.PdcName) ? c.PdcName : c.ConnectedDc);
            return t;
        }

        static List<EventItem> Query(AdConnection c, List<string> dcs, string xpath, List<string> errors)
        {
            List<EventItem> result = new List<EventItem>();
            List<Task<List<EventItem>>> tasks = new List<Task<List<EventItem>>>();
            foreach (string dc in dcs)
            {
                string local = dc;
                tasks.Add(Task.Run(() => QueryDc(c, local, xpath)));
            }
            try { Task.WaitAll(tasks.ToArray(), TimeSpan.FromSeconds(90)); } catch { }
            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i].Status == TaskStatus.RanToCompletion) result.AddRange(tasks[i].Result);
                else if (tasks[i].IsFaulted)
                {
                    Exception ex = tasks[i].Exception.GetBaseException();
                    lock (errors) errors.Add(dcs[i] + ": " + ex.Message);
                }
                else lock (errors) errors.Add(dcs[i] + ": timed out");
            }
            return result;
        }

        internal static EventLogSession OpenSession(AdConnection c, string dc)
        {
            if (string.IsNullOrEmpty(c.User)) return new EventLogSession(dc);
            string domain = "", user = c.User;
            int bs = user.IndexOf('\\');
            if (bs > 0) { domain = user.Substring(0, bs); user = user.Substring(bs + 1); }
            SecureString pw = c.SecurePassword != null ? c.SecurePassword.Copy() : new SecureString();
            pw.MakeReadOnly();
            return new EventLogSession(dc, domain, user, pw, SessionAuthentication.Default);
        }

        static List<EventItem> QueryDc(AdConnection c, string dc, string xpath)
        {
            List<EventItem> list = new List<EventItem>();
            using (EventLogSession session = OpenSession(c, dc))
            {
                EventLogQuery q = new EventLogQuery("Security", PathType.LogName, xpath);
                q.Session = session;
                q.ReverseDirection = true;
                using (EventLogReader reader = new EventLogReader(q))
                {
                    EventRecord rec;
                    while (list.Count < MaxPerDc && (rec = reader.ReadEvent()) != null)
                    {
                        using (rec)
                        {
                            EventItem e = Parse(rec);
                            e.Dc = dc.Split('.')[0];
                            list.Add(e);
                        }
                    }
                }
            }
            return list;
        }

        static EventItem Parse(EventRecord rec)
        {
            Dictionary<string, string> data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                XDocument x = XDocument.Parse(rec.ToXml());
                foreach (XElement el in x.Descendants())
                {
                    if (el.Name.LocalName != "Data") continue;
                    XAttribute n = el.Attribute("Name");
                    if (n != null) data[n.Value] = el.Value;
                }
            }
            catch { }

            EventItem e = new EventItem();
            e.EventId = rec.Id;
            e.Time = rec.TimeCreated.HasValue ? rec.TimeCreated.Value : DateTime.MinValue;
            string name;
            e.Description = Names.TryGetValue(rec.Id, out name) ? name : "Event " + rec.Id;
            e.Target = Get(data, "TargetUserName");
            string subj = Get(data, "SubjectUserName");
            e.By = subj.Length > 0 && subj != "-" ? Get(data, "SubjectDomainName") + "\\" + subj : "";
            string status = Get(data, "Status");
            string sub = Get(data, "SubStatus");
            string fc = Get(data, "FailureCode");

            switch (rec.Id)
            {
                case 4740:
                    e.Source = Get(data, "TargetDomainName");
                    e.Detail = "Caller computer: " + e.Source;
                    break;
                case 4771:
                    e.Source = Ip(Get(data, "IpAddress"));
                    e.Detail = status + " " + Decode(status);
                    break;
                case 4776:
                    e.Source = Get(data, "Workstation");
                    e.Detail = status + " " + Decode(status);
                    break;
                case 4625:
                    e.Source = (Get(data, "WorkstationName") + " " + Ip(Get(data, "IpAddress"))).Trim();
                    string code = sub.Length > 0 && sub != "0x0" ? sub : (status.Length > 0 ? status : fc);
                    e.Detail = code + " " + Decode(code) + "  (logon type " + Get(data, "LogonType") + ", process " + Get(data, "ProcessName") + ")";
                    break;
                default:
                    string member = Get(data, "MemberName");
                    if (member.Length > 0 && member != "-")
                    {
                        e.Detail = "Member: " + AdDecode.RdnValue(member);
                        e.Source = member;
                    }
                    else
                    {
                        e.Source = "";
                        List<string> changes = new List<string>();
                        foreach (KeyValuePair<string, string> kv in data)
                        {
                            if (kv.Value == "-" || kv.Value == "%%1793" || kv.Value.Length == 0) continue;
                            if (kv.Key.StartsWith("Subject") || kv.Key.StartsWith("Target") || kv.Key == "PrivilegeList") continue;
                            changes.Add(kv.Key + "=" + kv.Value);
                        }
                        e.Detail = string.Join("; ", changes.ToArray());
                    }
                    break;
            }
            return e;
        }

        internal static string Get(Dictionary<string, string> d, string k)
        {
            string v;
            return d.TryGetValue(k, out v) && v != null ? v.Trim() : "";
        }

        internal static string Ip(string s)
        {
            if (s.StartsWith("::ffff:", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7);
            return s == "-" ? "" : s;
        }

        static string Decode(string code)
        {
            string v;
            if (string.IsNullOrEmpty(code)) return "";
            return Codes.TryGetValue(code.Trim(), out v) ? "(" + v + ")" : "";
        }
    }
}
