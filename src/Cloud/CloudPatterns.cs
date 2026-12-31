using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ADDoctor.Cloud
{
    /// <summary>A sign-in that worked but doesn't fit what this person normally does.</summary>
    public class UnusualSignIn { public SignIn SignIn; public string Why; public bool Travel; }

    public class SiteDay { public DateTime Date; public long Views, Active; }

    public partial class CloudData
    {
        public List<SiteDay> SiteDays;          // SharePoint pages opened, and sites with activity, per day
        /// <summary>The number of rows of each report on earlier days, by report ID. Kept on this PC only.</summary>
        public Dictionary<string, SortedDictionary<DateTime, int>> History = new Dictionary<string, SortedDictionary<DateTime, int>>();
    }

    public partial class CloudCollector
    {
        void ReadSiteDays()
        {
            Dictionary<DateTime, SiteDay> days = new Dictionary<DateTime, SiteDay>();
            Action<string, Action<SiteDay, Dictionary<string, string>>> read = delegate (string report, Action<SiteDay, Dictionary<string, string>> fill)
            {
                foreach (Dictionary<string, string> r in Usage(report, CloudData.UsageDays))
                {
                    DateTime? t = JNode.ParseDate(Col(r, "Report Date"));
                    if (!t.HasValue || Col(r, "Site Type").Length > 0 && Col(r, "Site Type") != "All") continue;
                    SiteDay x;
                    if (!days.TryGetValue(t.Value.Date, out x)) days[t.Value.Date] = x = new SiteDay { Date = t.Value.Date };
                    fill(x, r);
                }
            };
            read("getSharePointSiteUsagePages", (x, r) => x.Views = Num(r, "Page View Count"));
            read("getSharePointSiteUsageSiteCounts", (x, r) => x.Active = Num(r, "Active"));
            d.SiteDays = days.Values.OrderBy(x => x.Date).ToList();
        }
    }

    public static partial class CloudChecks
    {
        public const int TravelHours = 3, SpoofCount = 5;

        /// <summary>Two countries within a few hours, or a country where the person hardly ever signs in. A VPN or phone network can look the same.</summary>
        public static List<UnusualSignIn> Unusual(CloudData d)
        {
            List<UnusualSignIn> l = new List<UnusualSignIn>();
            if (d.SignIns == null) return l;
            foreach (IGrouping<string, SignIn> u in d.SignIns.Where(x => x.Code == 0 && !string.IsNullOrEmpty(x.Country)).GroupBy(x => x.Upn, StringComparer.OrdinalIgnoreCase))
            {
                List<SignIn> s = u.OrderBy(x => x.When).ToList();
                List<IGrouping<string, SignIn>> by = s.GroupBy(x => x.Country).OrderByDescending(g => g.Count()).ToList();
                if (by.Count < 2) continue;
                HashSet<string> rare = new HashSet<string>(by.Skip(1).Where(g => g.Count() <= 2 && g.Count() * 10 <= s.Count).Select(g => g.Key));
                for (int i = 0; i < s.Count; i++)
                {
                    SignIn before = i == 0 ? null : s[i - 1];
                    if (before != null && before.Country != s[i].Country && (s[i].When - before.When).TotalHours < TravelHours)
                        l.Add(new UnusualSignIn { SignIn = s[i], Travel = true, Why = "From " + CloudText.CountryName(before.Country) + " to " + CloudText.CountryName(s[i].Country) + " in " + Span(s[i].When - before.When) });
                    else if (rare.Contains(s[i].Country))
                        l.Add(new UnusualSignIn { SignIn = s[i], Why = "Rarely from " + CloudText.CountryName(s[i].Country) + ", mostly from " + CloudText.CountryName(by[0].Key) });
                }
            }
            return l.OrderByDescending(x => x.SignIn.When).ToList();
        }

        static string Span(TimeSpan t) { return t.TotalMinutes < 90 ? N((int)Math.Max(1, t.TotalMinutes)) + " min" : t.TotalHours.ToString("0.#", CultureInfo.CurrentCulture) + " hours"; }

        /// <summary>Mail with a sender of the tenant's own domains that Microsoft stopped: forged, or from a service that SPF and DKIM don't cover.</summary>
        public static bool Forged(CloudData d, MailTrace t) { return (t.Status == "quarantined" || t.Status == "filteredAsSpam") && d.IsOwn(t.From); }

        static void PatternChecks(CloudData d, Sink s)
        {
            List<UnusualSignIn> odd = Unusual(d);
            if (odd.Count > 0)
                s.Add("SIGNIN-UNUSUAL", "Medium", Entra, Count(odd.Count, "sign-in came", "sign-ins came") + " from an unusual place", "Two countries within " + TravelHours + " hours, or a country the person hardly ever signs in from. Travel, a VPN or a phone network abroad can explain it.",
                    Steps("Ask the person whether they were there or use a VPN.", "If not: reset the password, revoke sessions, and check mailbox rules and MFA methods.", "Conditional Access can block countries where nobody works."),
                    odd.Select(x => x.SignIn.Upn + " (" + x.Why + ", " + CloudText.Time(x.SignIn.When) + ")"));
            if (d.Traces != null)
            {
                List<MailTrace> forged = d.Traces.Where(t => Forged(d, t)).ToList();
                if (forged.Count >= SpoofCount)
                    s.Add("MAIL-SPOOF", "Medium", Exchange, N(forged.Count) + " stopped messages had a sender from your own domains", "They were either forged to look like a colleague, or came from one of your own services that SPF and DKIM don't cover. Microsoft put them in quarantine or junk mail.",
                        Steps("Look at the senders below. If it is one of your services, such as a scanner or newsletter tool, add it to SPF and DKIM.", "If they are forged: set DMARC of the domain to p=quarantine or p=reject, so other companies refuse them too.", "Microsoft Defender portal > Email & collaboration > Explorer or Spoof intelligence shows who sent them."),
                        forged.GroupBy(t => t.From, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key + " (" + N(g.Count()) + ")"));
            }
            if (d.Groups != null)
            {
                List<CloudGroup> ending = d.Groups.Where(g => g.Expires.HasValue && g.Expires.Value >= d.Collected && g.Expires.Value <= d.Collected.AddDays(ExpiryWarnDays)).OrderBy(g => g.Expires).ToList();
                if (ending.Count > 0)
                    s.Add("GROUP-EXPIRING", "Medium", Teams, Count(ending.Count, "group or team expires", "groups or teams expire") + " within " + ExpiryWarnDays + " days", "An expired group is deleted with its mailbox, files and team. It can be restored for 30 days.",
                        "Groups that are used are renewed by themselves. For the others, an owner renews the group in Teams or with the link in Microsoft's mail, or an administrator does it in the Entra admin center > Groups.",
                        ending.Select(g => g.Name + " (" + CloudText.Date(g.Expires) + (g.Owners.Count == 0 ? ", no owner to ask" : "") + ")"));
            }
        }
    }

    public static partial class CloudReports
    {
        /// <summary>Why nobody looks after a site, null when somebody does.</summary>
        static string Unowned(CloudData d, Dictionary<string, CloudUser> users, Dictionary<string, CloudGroup> groups, CloudSite s)
        {
            CloudUser u; CloudGroup g;
            string mail = s.OwnerMail ?? "";
            if (mail.Length > 0 && groups.TryGetValue(mail, out g)) return g.OwnerIds.Count == 0 ? "The group has no owner" : g.Owners.Count == g.OwnerIds.Count && g.Owners.All(o => !o.Enabled) ? "All owners of the group are blocked" : null;
            if (mail.Length > 0 && users.TryGetValue(mail, out u)) return u.Enabled ? null : "The owner is blocked";
            if (mail.Length > 0) return d.UsersComplete && d.Groups != null && mail.IndexOf('@') > 0 ? "The owner was deleted" : null;
            return string.IsNullOrEmpty(s.Owner) ? "No owner" : null;
        }

        class Orphan { public CloudSite Site; public string Why; }

        static List<Orphan> Orphans(CloudData d)
        {
            if (d.Sites == null || d.Users == null || d.NamesHidden) return null;
            Dictionary<string, CloudUser> users = new Dictionary<string, CloudUser>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, CloudGroup> groups = new Dictionary<string, CloudGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (CloudUser u in d.Users) users[u.Upn] = u;
            if (d.Groups != null) foreach (CloudGroup g in d.Groups) if (!string.IsNullOrEmpty(g.Mail)) groups[g.Mail] = g;
            return d.Sites.Select(s => new Orphan { Site = s, Why = Unowned(d, users, groups, s) }).Where(o => o.Why != null).OrderByDescending(o => o.Site.Used).ToList();
        }

        static void AddPatterns()
        {
            Add(Activity, "signins-unusual", "Unusual sign-ins", "Two countries within hours, or a country the person hardly ever signs in from, in the last " + CloudData.SignInDays + " days", new Col<UnusualSignIn>[] {
                new Col<UnusualSignIn>("Time", 140, false, (d, x) => new Moment(x.SignIn.When)), new Col<UnusualSignIn>("User", 230, true, (d, x) => x.SignIn.Upn), new Col<UnusualSignIn>("Why", 330, false, (d, x) => x.Why), new Col<UnusualSignIn>("Country", 130, true, (d, x) => CloudText.CountryName(x.SignIn.Country)),
                new Col<UnusualSignIn>("App", 200, true, (d, x) => x.SignIn.App), new Col<UnusualSignIn>("IP address", 130, true, (d, x) => x.SignIn.Ip) }, null, x => x.SignIn.Upn, d => d.SignIns == null ? null : CloudChecks.Unusual(d));
            Add(Mail, "mail-forged", "Mail that claims to be from you", "Stopped messages with a sender from your own domains in the last " + CloudData.MailDays + " days: forged, or sent by a service that SPF and DKIM don't cover", new Col<MailTrace>[] {
                new Col<MailTrace>("Time", 140, false, (d, m) => new Moment(m.When)), new Col<MailTrace>("From", 240, true, (d, m) => m.From), new Col<MailTrace>("To", 240, true, (d, m) => m.To), new Col<MailTrace>("Subject", 320, false, (d, m) => m.Subject),
                new Col<MailTrace>("Result", 120, true, (d, m) => m.Status == "quarantined" ? "Quarantined" : "Put in junk mail") }, null, null, d => d.Traces == null || d.OwnDomains == null ? null : d.Traces.Where(t => CloudChecks.Forged(d, t)));
            Add(Guests, "guests-invites", "Invitations to outsiders", "Who invited whom, and who accepted, in the last " + CloudData.AuditDays + " days", new Col<AuditEvent>[] {
                new Col<AuditEvent>("Time", 140, false, (d, x) => new Moment(x.When)), new Col<AuditEvent>("What", 220, true, (d, x) => x.Activity), new Col<AuditEvent>("Invited by", 230, true, (d, x) => x.Who), new Col<AuditEvent>("Guest", 260, false, (d, x) => x.Target),
                new Col<AuditEvent>("Worked", 80, true, (d, x) => x.Success) }, null, x => Mails(x.Who), d => d.Audits == null ? null : d.Audits.Where(x => (x.Activity ?? "").IndexOf("invite", StringComparison.OrdinalIgnoreCase) >= 0));
            Add(Files, "sites-noowner", "SharePoint sites that nobody looks after", "No owner, or the owner is blocked or deleted", new Col<Orphan>[] {
                new Col<Orphan>("Site", 260, false, (d, x) => x.Site.Label), new Col<Orphan>("Why", 220, true, (d, x) => x.Why), new Col<Orphan>("Owner", 220, false, (d, x) => string.IsNullOrEmpty(x.Site.OwnerMail) ? x.Site.Owner : x.Site.OwnerMail), new Col<Orphan>("Size", 90, false, (d, x) => new ByteSize(x.Site.Used)),
                new Col<Orphan>("Files", 80, false, (d, x) => x.Site.Files), new Col<Orphan>("Last activity", 110, false, (d, x) => D(x.Site.LastActivity)), new Col<Orphan>("Address", 300, false, (d, x) => x.Site.Url) }, null, null, d => Orphans(d));
            Add(Files, "sites-visited", "Most visited SharePoint sites", "Pages opened in the time of Microsoft's report (180 days)", new Col<CloudSite>[] {
                new Col<CloudSite>("Site", 280, false, (d, s) => s.Label), new Col<CloudSite>("Page views", 100, false, (d, s) => s.Views), new Col<CloudSite>("Different pages", 120, false, (d, s) => s.Visited), new Col<CloudSite>("Files", 80, false, (d, s) => s.Files), new Col<CloudSite>("Type", 130, true, (d, s) => s.Template),
                new Col<CloudSite>("Last activity", 110, false, (d, s) => D(s.LastActivity)), new Col<CloudSite>("Address", 320, false, (d, s) => s.Url) }, null, null, d => d.Sites == null ? null : d.Sites.Where(s => s.Views > 0).OrderByDescending(s => s.Views));
        }
    }

    /// <summary>
    /// Remembers how many rows each report had on earlier days, so a report can show a trend. Only these numbers are saved, no names,
    /// in one small file per tenant on this PC.
    /// </summary>
    public static class CloudHistory
    {
        public const int KeepDays = 180;

        public static string FileFor(string folder, string tenantId)
        {
            Guid id;
            return Guid.TryParse(tenantId, out id) ? Path.Combine(folder, "m365-trend-" + id.ToString("N") + ".txt") : null;
        }

        /// <summary>Adds today's numbers to the ones in the file, and gives them all to the data. A later read on the same day replaces the earlier one.</summary>
        public static void Update(CloudData d, string file)
        {
            Dictionary<string, SortedDictionary<DateTime, int>> h = new Dictionary<string, SortedDictionary<DateTime, int>>();
            DateTime oldest = d.Collected.ToLocalTime().Date.AddDays(-KeepDays);
            try
            {
                if (file != null && File.Exists(file))
                    foreach (string line in File.ReadAllLines(file))
                    {
                        string[] p = line.Split('|');
                        DateTime t; int n;
                        if (p.Length == 3 && DateTime.TryParseExact(p[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t) && int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && t >= oldest) Put(h, p[1], t, n);
                    }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            foreach (CloudReport r in CloudReports.All.Where(r => r.Tracked))
            {
                int? n = r.Count(d);
                if (n != null) Put(h, r.Id, d.Collected.ToLocalTime().Date, n.Value);
            }
            d.History = h;
            if (file == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(file, h.SelectMany(r => r.Value.Select(v => v.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + r.Key + "|" + v.Value.ToString(CultureInfo.InvariantCulture))).ToArray());
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }   // without the file there is just no trend next time
        }

        static void Put(Dictionary<string, SortedDictionary<DateTime, int>> h, string id, DateTime day, int n)
        {
            SortedDictionary<DateTime, int> l;
            if (!h.TryGetValue(id, out l)) h[id] = l = new SortedDictionary<DateTime, int>();
            l[day] = n;
        }

        /// <summary>Invented numbers that lead up to today's, for the sample tenant.</summary>
        public static void Invent(CloudData d)
        {
            Update(d, null);
            foreach (KeyValuePair<string, SortedDictionary<DateTime, int>> r in d.History)
            {
                DateTime today = r.Value.Keys.Last();
                int now = r.Value[today], seed = r.Key.Sum(c => (int)c);
                for (int i = 1; i <= 8; i++) r.Value[today.AddDays(-7 * i)] = Math.Max(0, now + (seed % 3 - 1) * i / 2 + (seed * i) % 3 - 1);
            }
        }
    }
}
