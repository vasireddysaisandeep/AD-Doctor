using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Security.Principal;
using System.Threading.Tasks;

namespace ADDoctor
{
    /// <summary>Reads what happened in the whole domain from the Security logs of its domain controllers. Read-only.</summary>
    public static class ActivityService
    {
        public const int MaxEvents = 20000;       // per question and domain controller
        public const int MaxSignIns = 100000;     // read per domain controller, computers included
        const int Seconds = 60;                   // per question and domain controller

        // ------------------------------------------------------------ questions, answered on the domain controller

        static string Since(int hours) { return "TimeCreated[timediff(@SystemTime) <= " + (hours * 3600L * 1000L).ToString(CultureInfo.InvariantCulture) + "]"; }

        internal static string FailureQuery(int hours)
        {
            return "*[System[(EventID=4771 or EventID=4625 or EventID=4768 or EventID=4776) and " + Since(hours) + "] and (System[(EventID=4771 or EventID=4625)] or EventData[Data[@Name='Status']!='0x0'])]";
        }

        // ranges, because an event query takes only about twenty conditions
        internal static string AccountQuery(int hours)
        {
            return "*[System[(EventID=1102 or EventID=4706 or EventID=4707 or EventID=4713 or EventID=4716 or EventID=4719 or (EventID >= 4720 and EventID <= 4767) or EventID=4780 or EventID=4781 or EventID=4794) and " + Since(hours) + "]]";
        }

        internal static string DirectoryQuery(int hours, bool dns)
        {
            return "*[System[(EventID >= 5136 and EventID <= 5141) and " + Since(hours) + "] and EventData[Data[@Name='ObjectClass']" + (dns ? "=" : "!=") + "'dnsNode']]";
        }

        internal static string SignInQuery(int hours, int id) { return "*[System[EventID=" + id + " and " + Since(hours) + "] and EventData[Data[@Name='Status']='0x0']]"; }

        internal static string OldTicketQuery(int hours)
        {
            return "*[System[EventID=4769 and " + Since(hours) + "] and EventData[Data[@Name='Status']='0x0' and (Data[@Name='TicketEncryptionType']='0x17' or Data[@Name='TicketEncryptionType']='0x18' or Data[@Name='TicketEncryptionType']='0x1' or Data[@Name='TicketEncryptionType']='0x3')]]";
        }

        // ------------------------------------------------------------ reading

        class DcAnswer
        {
            public string Dc;
            public bool Read;
            public ActivityLog Log;
            public List<RawEvent> Failures = new List<RawEvent>(), Changes = new List<RawEvent>(), Probe = new List<RawEvent>();
            public List<string> Notes = new List<string>();
            public List<DomainAudit.CollectError> Errors = new List<DomainAudit.CollectError>();
        }

        static string Short(string dc) { return dc.Split('.')[0]; }

        /// <summary>Hands the newest matching events to take, until there are no more, max is reached or the time is up. Returns the time of the oldest one read when it stopped early, else null.</summary>
        static DateTime? Read(EventLogSession s, string dc, string query, int max, Action<RawEvent> take)
        {
            EventLogQuery q = new EventLogQuery("Security", PathType.LogName, query);
            q.Session = s;
            q.ReverseDirection = true;
            DateTime stop = DateTime.UtcNow.AddSeconds(Seconds), reached = DateTime.Now;
            using (EventLogReader reader = new EventLogReader(q))
            {
                reader.BatchSize = 256;
                for (int n = 0; ; n++)
                {
                    TimeSpan left = stop - DateTime.UtcNow;
                    if (n >= max || left <= TimeSpan.Zero) return reached;
                    EventRecord rec;
                    try { rec = reader.ReadEvent(left); }
                    catch (EventLogException) { if (DateTime.UtcNow >= stop.AddSeconds(-1)) return reached; throw; }
                    if (rec == null) return DateTime.UtcNow >= stop ? reached : (DateTime?)null;
                    using (rec)
                    {
                        if (rec.TimeCreated.HasValue) reached = rec.TimeCreated.Value;
                        RawEvent e;
                        try { e = RawEvent.FromXml(rec.ToXml(), rec.Id, reached, dc); }
                        catch (System.Xml.XmlException) { continue; }   // a name with characters XML can't hold
                        take(e);
                    }
                }
            }
        }

        static string TooMany(string dc, string what, DateTime reached)
        {
            return dc + " logged more " + what + " than AD Doctor reads at once. They are complete from " + reached.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " on; older ones are missing. Choose a shorter period to see a complete picture.";
        }

        static ActivityLog LogInfo(EventLogSession s, string dc)
        {
            ActivityLog l = new ActivityLog { Dc = dc };
            EventLogInformation i = s.GetLogInformation("Security", PathType.LogName);
            l.Records = i.RecordCount ?? 0;
            l.Bytes = i.FileSize ?? 0;
            try
            {
                using (EventLogConfiguration c = new EventLogConfiguration("Security", s))
                {
                    l.MaxBytes = c.MaximumSizeInBytes;
                    l.Mode = c.LogMode == EventLogMode.Circular ? "Overwrites the oldest" : c.LogMode == EventLogMode.AutoBackup ? "Archives when full" : "Stops when full";
                }
            }
            catch (EventLogException) { }              // needs more rights than reading the log
            catch (UnauthorizedAccessException) { }
            using (EventLogReader r = new EventLogReader(new EventLogQuery("Security", PathType.LogName) { Session = s }))
            using (EventRecord first = r.ReadEvent(TimeSpan.FromSeconds(20)))
                if (first != null) l.Oldest = first.TimeCreated;
            return l;
        }

        static string Why(Exception ex)
        {
            if (ex is UnauthorizedAccessException) return "Access denied. The account needs to be in Event Log Readers (or be an administrator) on this domain controller.";
            EventLogException e = ex as EventLogException;
            if (e != null && (e.HResult & 0xFFFF) == 1722) return "The event log service can't be reached. Allow \"Remote Event Log Management\" through the firewall of this domain controller.";
            return ex.Message.Trim();
        }

        /// <summary>Runs one step; a failure is written down and the rest goes on.</summary>
        static bool Try(List<DomainAudit.CollectError> errors, string dc, string what, Action step)
        {
            try { step(); return true; }
            catch (Exception ex) { errors.Add(new DomainAudit.CollectError { Check = dc + ": " + what, Error = Why(ex) }); return false; }
        }

        static DcAnswer Ask(AdConnection c, string server, int hours)
        {
            DcAnswer a = new DcAnswer { Dc = Short(server) };
            Try(a.Errors, a.Dc, "Security log", delegate { Ask(c, server, hours, a); });
            return a;
        }

        static void Ask(AdConnection c, string server, int hours, DcAnswer a)
        {
            using (EventLogSession s = EventAnalyzer.OpenSession(c, server))
            {
                DateTime? early = null;
                // the first question also tells whether the log can be read at all; one line is enough if it can't
                if (!Try(a.Errors, a.Dc, "Security log", delegate { early = Read(s, a.Dc, AccountQuery(hours), MaxEvents, a.Changes.Add); })) return;
                a.Read = true;
                if (early.HasValue) a.Notes.Add(TooMany(a.Dc, "account changes", early.Value));
                Try(a.Errors, a.Dc, "log size and age", delegate { a.Log = LogInfo(s, a.Dc); });
                Try(a.Errors, a.Dc, "failed sign-ins", delegate
                {
                    early = Read(s, a.Dc, FailureQuery(hours), MaxEvents, a.Failures.Add);
                    if (early.HasValue) a.Notes.Add(TooMany(a.Dc, "failed sign-ins", early.Value));
                });
                Try(a.Errors, a.Dc, "directory changes", delegate
                {
                    early = Read(s, a.Dc, DirectoryQuery(hours, false), MaxEvents, a.Changes.Add);
                    if (early.HasValue) a.Notes.Add(TooMany(a.Dc, "directory changes", early.Value));
                });
                Try(a.Errors, a.Dc, "DNS record changes", delegate
                {
                    early = Read(s, a.Dc, DirectoryQuery(hours, true), MaxEvents, a.Changes.Add);
                    if (early.HasValue) a.Notes.Add(TooMany(a.Dc, "DNS record changes", early.Value));
                });
                Try(a.Errors, a.Dc, "successful sign-ins", delegate { Read(s, a.Dc, SignInQuery(hours, 4768), 1, a.Probe.Add); });
            }
        }

        /// <summary>Asks every domain controller at the same time.</summary>
        static List<T> AskAll<T>(List<string> dcs, Func<string, T> ask)
        {
            List<Task<T>> tasks = new List<Task<T>>();
            foreach (string dc in dcs)
            {
                string server = dc;
                tasks.Add(Task.Factory.StartNew(() => ask(server), TaskCreationOptions.LongRunning));
            }
            Task.WaitAll(tasks.ToArray());
            List<T> l = new List<T>();
            foreach (Task<T> t in tasks) l.Add(t.Result);
            return l;
        }

        static List<string> Dcs(AdConnection c)
        {
            List<string> l = new List<string>();
            foreach (DcInfo d in c.Dcs) l.Add(d.Name);
            return l;
        }

        public static ActivityData Collect(AdConnection c, int hours) { return Collect(c, Dcs(c), hours); }

        /// <summary>The same for a list of servers; also used by the test, which reads the PC it runs on.</summary>
        public static ActivityData Collect(AdConnection c, List<string> dcs, int hours)
        {
            ActivityData d = new ActivityData { Hours = hours, To = DateTime.Now, From = DateTime.Now.AddHours(-hours), Topics = ActivityRules.NewTopics() };
            List<ActivityItem> failures = new List<ActivityItem>();
            List<RawEvent> changes = new List<RawEvent>();
            foreach (DcAnswer a in AskAll(dcs, s => Ask(c, s, hours)))
            {
                d.Dcs.Add(a.Dc);
                d.Errors.AddRange(a.Errors);
                d.Notes.AddRange(a.Notes);
                if (!a.Read) continue;
                d.Read.Add(a.Dc);
                if (a.Log != null)
                {
                    d.Logs.Add(a.Log);
                    if (a.Log.Oldest.HasValue && a.Log.Oldest.Value > d.From)
                        d.Notes.Add("The Security log of " + a.Dc + " goes back only to " + a.Log.Oldest.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ". Anything older is gone. A larger log keeps more.");
                }
                foreach (AuditTopic t in d.Topics)
                    if (a.Failures.Exists(t.Match) || a.Changes.Exists(t.Match) || a.Probe.Exists(t.Match)) t.SeenOn.Add(a.Dc);
                foreach (RawEvent r in a.Failures) { ActivityItem i = ActivityRules.Failure(r); if (i != null) failures.Add(i); }
                changes.AddRange(a.Changes);
            }
            d.Failures = ActivityRules.WithoutEchoes(failures);
            d.Lockouts = ActivityRules.Lockouts(changes);
            d.Changes = ActivityRules.Changes(changes, GpoNames(c, changes, d.Errors), MemberNames(c, changes, d.Errors));
            return d;
        }

        /// <summary>Display names of GPOs, only looked up when one was changed.</summary>
        static Dictionary<string, string> GpoNames(AdConnection c, List<RawEvent> events, List<DomainAudit.CollectError> errors)
        {
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(c.DomainDn) || !events.Exists(r => r["ObjectDN"].IndexOf(",CN=Policies,CN=System,", StringComparison.OrdinalIgnoreCase) >= 0)) return names;
            Try(errors, "Directory", "GPO names", delegate
            {
                foreach (AdRow r in c.Search("CN=Policies,CN=System," + c.DomainDn, "(objectClass=groupPolicyContainer)", new[] { "name", "displayName" }, System.DirectoryServices.SearchScope.OneLevel, 0))
                    if (r.Str("displayName").Length > 0) names[r.Str("name")] = r.Str("displayName");
            });
            return names;
        }

        /// <summary>Names of members that a built-in group's event gives by SID only.</summary>
        static Dictionary<string, string> MemberNames(AdConnection c, List<RawEvent> events, List<DomainAudit.CollectError> errors)
        {
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, SecurityIdentifier> sids = new Dictionary<string, SecurityIdentifier>();
            foreach (RawEvent r in events)
            {
                string sid = r["MemberSid"];
                if (r["MemberName"].Length > 1 || !sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) || sids.ContainsKey(sid)) continue;
                try { sids[sid] = new SecurityIdentifier(sid); } catch (ArgumentException) { }
            }
            if (sids.Count == 0 || string.IsNullOrEmpty(c.DomainDn)) return names;
            Try(errors, "Directory", "names of group members", delegate
            {
                foreach (KeyValuePair<string, AdRow> kv in c.ResolveSids(sids.Values, new[] { "name", "sAMAccountName" }))
                    names[kv.Key] = kv.Value.Str("sAMAccountName").Length > 0 ? kv.Value.Str("sAMAccountName") : kv.Value.Str("name");
            });
            return names;
        }

        // ------------------------------------------------------------ successful sign-ins and old protocols

        public static SignInData CollectSignIns(AdConnection c, int hours) { return CollectSignIns(c, Dcs(c), hours); }

        public static SignInData CollectSignIns(AdConnection c, List<string> dcs, int hours)
        {
            SignInData d = new SignInData { Hours = hours, To = DateTime.Now, From = DateTime.Now.AddHours(-hours) };
            AskAll(dcs, delegate (string server)
            {
                string dc = Short(server);
                List<DomainAudit.CollectError> errors = new List<DomainAudit.CollectError>();
                List<string> notes = new List<string>();
                Action<RawEvent> take = delegate (RawEvent r) { lock (d) ActivityRules.AddSignIn(d, r); };
                Try(errors, dc, "Security log", delegate
                {
                    using (EventLogSession s = EventAnalyzer.OpenSession(c, server))
                    {
                        DateTime? early = null;
                        if (Try(errors, dc, "Kerberos sign-ins", delegate { early = Read(s, dc, SignInQuery(hours, 4768), MaxSignIns, take); }))
                        {
                            if (early.HasValue) notes.Add(TooMany(dc, "Kerberos sign-ins", early.Value));
                            Try(errors, dc, "NTLM sign-ins", delegate
                            {
                                early = Read(s, dc, SignInQuery(hours, 4776), MaxSignIns, take);
                                if (early.HasValue) notes.Add(TooMany(dc, "NTLM sign-ins", early.Value));
                            });
                            Try(errors, dc, "old Kerberos tickets", delegate
                            {
                                early = Read(s, dc, OldTicketQuery(hours), MaxEvents, take);
                                if (early.HasValue) notes.Add(TooMany(dc, "tickets with old encryption", early.Value));
                            });
                        }
                    }
                });
                lock (d) { d.Errors.AddRange(errors); d.Notes.AddRange(notes); }
                return true;
            });
            return d;
        }
    }
}
