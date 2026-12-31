using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ADDoctor.Cloud
{
    /// <summary>What a click opens: a report, or only a part of its rows.</summary>
    public class DashPick
    {
        public string Report, Label;                        // Label: which part, null for the whole report
        public Func<CloudData, object, bool> Only;          // tested against the item behind a row; null for the whole report
    }

    public enum Tone { None, Good, Warn, Bad, Off, One, Two, Three, Four, Rest }

    /// <summary>A number with a name and a line under it.</summary>
    public class DashNumber { public string Label, Value, Sub, Icon; public Tone Tone; public DashPick Pick; }

    /// <summary>One part of a chart. Text replaces the number on the screen, for sizes.</summary>
    public class DashSlice { public string Label, Text; public int Count; public Tone Tone; public DashPick Pick; }

    public class DashChart { public string Title, Icon, Unit; public bool Bars; public List<DashSlice> Slices = new List<DashSlice>(); }

    /// <summary>One section of the Microsoft 365 page as numbers and charts. Everything on it is counted from a report, so a number and the list behind it can't differ.</summary>
    public class Dashboard
    {
        public string Section;
        /// <summary>One line on what the page covers; null when the name says it.</summary>
        public string Intro;
        public List<DashNumber> Readings = new List<DashNumber>(), Tiles = new List<DashNumber>(), Lists = new List<DashNumber>();
        public List<DashChart> Charts = new List<DashChart>();
        public List<KeyValuePair<string, string>> Settings = new List<KeyValuePair<string, string>>();
        /// <summary>False when nothing the section shows could be read.</summary>
        public bool Any { get { return Tiles.Any(t => t.Value != "-") || Charts.Count > 0 || Settings.Count > 0; } }
    }

    /// <summary>Decides what is on each dashboard. The drawing is in Ui/CloudDash.cs.</summary>
    public class CloudDashboards
    {
        public const string SignIns = "Sign-ins", Audit = "Audit log", Usage = "Usage", Mail = "Email traffic", Sharing = "External sharing", Alerts = "Security alerts",
            MailAccess = "Mailbox access", Health = "Service health", Score = "Secure Score";
        public static readonly string[] Sections = { CloudChecks.Entra, CloudChecks.Exchange, CloudChecks.SharePoint, CloudChecks.OneDrive, CloudChecks.Teams, CloudChecks.Intune, CloudChecks.Licenses,
            SignIns, Audit, Usage, Mail, Sharing, Alerts, MailAccess, Health, Score };

        readonly CloudData d;
        readonly Dashboard b;
        readonly Dictionary<string, List<object>> read = new Dictionary<string, List<object>>();

        CloudDashboards(CloudData data, string section) { d = data; b = new Dashboard { Section = section }; }

        public static Dashboard Make(CloudData d, string section)
        {
            CloudDashboards x = new CloudDashboards(d, section);
            switch (section)
            {
                case CloudChecks.Entra: x.EntraPage(); break;
                case CloudChecks.Exchange: x.ExchangePage(); break;
                case CloudChecks.SharePoint: x.SharePointPage(); break;
                case CloudChecks.OneDrive: x.OneDrivePage(); break;
                case CloudChecks.Teams: x.TeamsPage(); break;
                case CloudChecks.Intune: x.IntunePage(); break;
                case CloudChecks.Licenses: x.LicensePage(); break;
                case SignIns: x.SignInPage(); break;
                case Audit: x.AuditPage(); break;
                case Usage: x.UsagePage(); break;
                case Mail: x.MailPage(); break;
                case Sharing: x.SharingPage(); break;
                case Alerts: x.AlertPage(); break;
                case MailAccess: x.MailAccessPage(); break;
                case Health: x.HealthPage(); break;
                case Score: x.ScorePage(); break;
                default: return null;
            }
            return x.b;
        }

        // ------------------------------------------------------------ building blocks

        static string N(long n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static string N(int n) { return N((long)n); }
        static string N(int? n) { return n == null ? "-" : N((long)n.Value); }
        static string Pct(long part, long all) { return all <= 0 ? "-" : (part > 0 && part * 100 < all ? "<1" : part < all ? N(Math.Min(99, (long)Math.Round(100.0 * part / all))) : "100") + "%"; }
        static string YesNo(bool? v) { return v == null ? "-" : v.Value ? "Yes" : "No"; }
        static string P1(double v) { return v.ToString("0.#", CultureInfo.CurrentCulture); }

        /// <summary>The things a report is about; null when they could not be read. Kept, because several charts use the same report.</summary>
        List<object> Items(string id)
        {
            List<object> l;
            if (!read.TryGetValue(id, out l))
            {
                IEnumerable<object> x = CloudReports.Find(id).Items(d);
                read[id] = l = x == null ? null : x.ToList();
            }
            return l;
        }

        int? Count(string id) { List<object> l = Items(id); return l == null ? (int?)null : l.Count; }
        static DashPick All(string id) { return new DashPick { Report = id }; }

        /// <summary>Puts counts into a text: "{users-new} new" becomes "3 new".</summary>
        string Fill(string text)
        {
            int i;
            while ((i = text.IndexOf('{')) >= 0)
            {
                int j = text.IndexOf('}', i);
                text = text.Substring(0, i) + N(Count(text.Substring(i + 1, j - i - 1))) + text.Substring(j + 1);
            }
            return text;
        }

        void Tile(string icon, string label, string report, string sub, Tone tone = Tone.None) { Tile(icon, label, N(Count(report)), sub, tone, All(report)); }
        void Tile(string icon, string label, string value, string sub, Tone tone, DashPick pick) { b.Tiles.Add(new DashNumber { Icon = icon, Label = label, Value = value, Sub = Fill(sub), Tone = tone, Pick = pick }); }

        void Reading(string label, string value, string sub, Tone tone, DashPick pick) { b.Readings.Add(new DashNumber { Label = label, Value = value, Sub = value == "-" ? "not collected" : Fill(sub), Tone = value == "-" ? Tone.Off : tone, Pick = pick }); }

        /// <summary>A number that should be zero.</summary>
        void Zero(string label, string report, string some, string none, Tone bad)
        {
            int? n = Count(report);
            Reading(label, N(n), n > 0 ? some : none, n > 0 ? bad : Tone.Good, All(report));
        }

        void Lists(params string[] list)
        {
            foreach (string s in list)
            {
                string[] p = s.Split(':');
                int? n = Count(p[0]);
                if (n == null) continue;
                b.Lists.Add(new DashNumber { Label = p[1].TrimStart('!'), Value = N(n), Tone = p[1][0] == '!' && n > 0 ? Tone.Warn : n > 0 ? Tone.None : Tone.Off, Pick = All(p[0]) });
            }
        }

        void Setting(string name, string value) { if (!string.IsNullOrEmpty(value) && value != "-") b.Settings.Add(new KeyValuePair<string, string>(name, value)); }

        static readonly Tone[] Kinds = { Tone.One, Tone.Two, Tone.Three, Tone.Four };

        /// <summary>A donut of the values in one column. Every row belongs to one part. More than five values become four and "Other".</summary>
        /// <param name="known">what the values mean: "Allowed=Good;Filtered as spam>Junk mail=Warn"; others get a neutral colour</param>
        void Donut(string title, string icon, string unit, string report, string column, string known = "")
        {
            List<object> l = Items(report);
            if (l == null || l.Count == 0) return;
            CloudReport r = CloudReports.Find(report);
            int c = r.Column(column);
            Func<CloudData, object, string> key = (data, x) => string.Join("; ", r.KeysOf(data, x, c).ToArray());
            List<IGrouping<string, object>> groups = l.GroupBy(x => key(d, x)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (groups.Count == 1 && groups[0].Key == "-") return;   // nothing is known about any of them
            Dictionary<string, string[]> means = known.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('=')).ToDictionary(p => p[0].Split('>')[0], p => new[] { p[0].Split('>').Last(), p[1] });
            DashChart chart = new DashChart { Title = title, Icon = icon, Unit = unit };
            int next = 0, show = groups.Count > 5 ? 4 : 5;
            List<Tone> free = Kinds.Where(t => !groups.Take(show).Any(g => means.ContainsKey(g.Key) && means[g.Key][1] == t.ToString())).ToList();   // no colour twice
            foreach (IGrouping<string, object> g in groups.Take(show))
            {
                string k = g.Key; string[] m;
                means.TryGetValue(k, out m);
                string label = m != null ? m[0] : k == "-" ? "Not known" : k;
                chart.Slices.Add(new DashSlice { Label = label, Count = g.Count(), Tone = m != null ? (Tone)Enum.Parse(typeof(Tone), m[1]) : k == "-" ? Tone.Off : next < free.Count ? free[next++] : Tone.Rest,
                    Pick = new DashPick { Report = report, Label = label, Only = (data, x) => key(data, x) == k } });
            }
            if (groups.Count > show)
            {
                HashSet<string> named = new HashSet<string>(groups.Take(show).Select(g => g.Key));
                chart.Slices.Add(new DashSlice { Label = "Other", Count = groups.Skip(show).Sum(g => g.Count()), Tone = Tone.Rest, Pick = new DashPick { Report = report, Label = "Other", Only = (data, x) => !named.Contains(key(data, x)) } });
            }
            b.Charts.Add(chart);
        }

        /// <summary>A donut of parts that are worked out from each thing, in the order given.</summary>
        /// <param name="parts">"Active=Good;Blocked=Off"</param>
        void Parts<T>(string title, string icon, string unit, string report, Func<CloudData, T, string> of, string parts)
        {
            List<object> l = Items(report);
            if (l == null || l.Count == 0) return;
            DashChart chart = new DashChart { Title = title, Icon = icon, Unit = unit };
            Dictionary<string, int> n = l.GroupBy(x => of(d, (T)x)).ToDictionary(g => g.Key, g => g.Count());
            foreach (string s in parts.Split(';'))
            {
                string[] p = s.Split('='); string k = p[0];
                int count; n.TryGetValue(k, out count);
                chart.Slices.Add(new DashSlice { Label = k, Count = count, Tone = (Tone)Enum.Parse(typeof(Tone), p[1]), Pick = new DashPick { Report = report, Label = k, Only = (data, x) => of(data, (T)x) == k } });
            }
            b.Charts.Add(chart);
        }

        /// <summary>Bars of the values that most rows have in a column. A row with several values counts for each.</summary>
        void Bars(string title, string icon, string report, string column, int top = 6)
        {
            List<object> l = Items(report);
            if (l == null) return;
            CloudReport r = CloudReports.Find(report);
            int c = r.Column(column);
            Dictionary<string, int> n = new Dictionary<string, int>();
            foreach (object x in l) foreach (string k in r.KeysOf(d, x, c)) { int i; n.TryGetValue(k, out i); n[k] = i + 1; }
            n.Remove("-");
            if (n.Count == 0) return;
            b.Charts.Add(new DashChart { Title = title, Icon = icon, Bars = true, Slices = n.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.CurrentCultureIgnoreCase).Take(top).Select(x =>
                new DashSlice { Label = x.Key, Count = x.Value, Tone = Tone.One, Pick = new DashPick { Report = report, Label = x.Key, Only = (data, o) => r.KeysOf(data, o, c).Contains(x.Key) } }).ToList() });
        }

        /// <summary>Bars of the biggest things in a report. A click shows that one.</summary>
        void Top<T>(string title, string icon, string report, Func<T, string> name, Func<T, long> size, bool bytes, int top = 6)
        {
            List<object> l = Items(report);
            if (l == null) return;
            List<T> big = l.Cast<T>().Where(x => size(x) > 0).OrderByDescending(size).Take(top).ToList();
            if (big.Count == 0) return;
            b.Charts.Add(new DashChart { Title = title, Icon = icon, Bars = true, Slices = big.Select(x =>
            {
                string k = name(x);
                return new DashSlice { Label = k, Count = (int)Math.Min(int.MaxValue, Math.Max(1, bytes ? size(x) >> 20 : size(x))), Text = bytes ? CloudText.Size(size(x)) : null, Tone = Tone.One, Pick = new DashPick { Report = report, Label = k, Only = (data, o) => name((T)o) == k } };
            }).ToList() });
        }

        const string FullParts = "Over 90% full=Bad;80 to 90%=Warn;50 to 80%=One;Under 50%=Good", UseParts = "Last 30 days=Good;31 to 90 days=One;Over 90 days ago=Warn;None recorded=Off";
        static string Fullness(long used, long quota) { int p = CloudText.Percent(used, quota); return p >= 90 ? "Over 90% full" : p >= 80 ? "80 to 90%" : p >= 50 ? "50 to 80%" : "Under 50%"; }
        static string LastUse(CloudData d, DateTime? t) { return !t.HasValue ? "None recorded" : CloudReports.Older(d, t, 90) ? "Over 90 days ago" : CloudReports.Older(d, t, 30) ? "31 to 90 days" : "Last 30 days"; }
        static string Box(Mailbox m) { return string.IsNullOrEmpty(m.Name) ? m.Owner : m.Name; }

        // ------------------------------------------------------------ the services

        void EntraPage()
        {
            int? mfa = Count("mfa"), ready = Count("mfa-ready"), without = Count("mfa-none");
            Reading("Users with MFA", mfa == null || mfa == 0 ? "-" : Pct(ready.Value, mfa.Value), "{mfa-none} can sign in without", without == 0 ? Tone.Good : ready * 10 >= mfa * 9 ? Tone.Warn : Tone.Bad, without > 0 ? All("mfa-none") : All("mfa"));
            Zero("Admins without MFA", "admins-nomfa", "password only", "all protected", Tone.Bad);
            Zero("Risky users", "users-risky", "maybe taken over", "none marked", Tone.Bad);
            int on = d.Policies == null ? 0 : d.Policies.Count(p => p.On);
            Reading("Sign-in policies on", d.Policies == null ? "-" : N(on), "of {ca-policies}, defaults " + (d.SecurityDefaults == true ? "on" : "off"), on > 0 || d.SecurityDefaults == true ? Tone.Good : Tone.Bad, All("ca-policies"));

            Tile("user", "Users", "users", "{users-enabled} can sign in");
            Tile("group", "Groups", "groups", "{groups-noowner} without an owner");
            Tile("shield", "Admins", "admins", "{admins-global} Global Administrators");
            Tile("computer", "Devices", "devices", "{devices-stale} unused 90 days");
            Tile("link", "Enterprise apps", "ent", "{apps} own registrations");

            Parts<CloudUser>("User accounts", "user", "accounts", "users", (x, u) => u.Shared ? "Shared mailbox" : !u.Enabled ? "Blocked" : !x.SignInsRead ? "Can sign in" : CloudReports.NotUsed(x, u) ? "Unused 90 days" : "Active",
                (d.SignInsRead ? "Active=Good;Unused 90 days=Warn" : "Can sign in=Good") + ";Blocked=Off;Shared mailbox=Two");
            Parts<CloudUser>("Protection by MFA", "shield", "accounts", "mfa", (x, u) => u.MfaCapable != true ? "No MFA" : CloudReports.PhoneOnly(u) ? "Phone only" : "App or key", "App or key=Good;Phone only=Warn;No MFA=Bad");
            Donut("Kinds of accounts", "user", "accounts", "users", "Type", "Member=One;Guest=Three;Shared mailbox=Two");
            Donut("Groups", "group", "groups", "groups", "Type");
            Donut("Devices", "computer", "devices", "devices", "Join type");
            Parts<AppCredential>("Secrets and certificates", "key", "of apps", "keys", (x, c) => CloudReports.Older(x, c.End, 0) ? "Expired" : CloudReports.Soon(x, c.End, CloudReports.SoonDays) ? "Expire in 30 days" : "Valid longer", "Valid longer=Good;Expire in 30 days=Warn;Expired=Bad");
            Bars("Admins by role", "shield", "admins-roles", "Role");
            Bars("Users by department", "user", "users", "Department");
            Bars("Users by country", "globe", "users", "Usage location");

            Setting("Security defaults", d.SecurityDefaults == null ? null : d.SecurityDefaults.Value ? "On" : "Off");
            Setting("Directory sync", d.Users == null ? null : !d.Synced ? "Not used" : d.LastSync.HasValue ? "Last run " + CloudText.Time(d.LastSync.Value) : "On");
            if (d.Authorization != null)
            {
                string who = d.Authorization["allowInvitesFrom"].Str;
                Setting("Who can invite guests", who == "everyone" ? "Everybody, also guests" : who == "adminsGuestInvitersAndAllMembers" ? "Admins and members" : who == "adminsAndGuestInviters" ? "Admins and guest inviters" : who == "none" ? "Nobody" : who);
                Setting("Users can register apps", YesNo(d.Authorization["defaultUserRolePermissions"]["allowedToCreateApps"].Bool));
            }
            if (d.Synced && d.Users != null && d.Groups != null) Setting("Synced from Active Directory", Fill("{users-synced} users, {groups-synced} groups"));
            Lists("guests:Guests", "guests-pending:Invitations not accepted", "guests-inactive:!Inactive guests", "users-new:New users", "users-deleted:Deleted users", "users-never:Never signed in", "pw-never:!Password never expires", "sspr-missing:Password reset not set up",
                "mfa-passwordless:Passwordless", "admins-unused:!Unused admins", "admins-synced:!Synced admins", "groups-empty:!Empty groups", "groups-guests:Groups with guests", "groups-expire:!Groups that expire soon", "users-syncerrors:!Sync errors", "users-nomanager:No manager",
                "ca-policies:Conditional Access", "roles-app:Permissions apps have", "grants:Permissions users gave", "apps-noowner:Apps without an owner");
        }

        void ExchangePage()
        {
            Zero("Nearly full mailboxes", "mailboxes-full", "over 80% used", "all have room", Tone.Warn);
            Reading("Not delivered", N(Count("mail-stopped")), Count("mail-all") > 0 ? Pct(Count("mail-stopped").Value, Count("mail-all").Value) + " of 7 days' mail" : "last 7 days", Count("mail-stopped") > 0 ? Tone.Warn : Tone.Good, All("mail-stopped"));
            int? all = Count("domains");
            int good = d.Domains == null ? 0 : d.Domains.Count(m => Protection(m) == "Protected");
            Reading("Protected domains", all == null ? "-" : N(good) + " / " + N(all), good == all ? "SPF, DKIM and DMARC" : "mail can be forged", good == all ? Tone.Good : Tone.Bad, All("domains"));
            if (d.Exchange != null)
            {
                int n = d.Exchange.Boxes.Count(x => x.ForwardOutside);
                Reading("Forward to outside", N(n), n > 0 ? "all mail leaves" : "no mailbox does", n > 0 ? Tone.Bad : Tone.Good, All("box-forward"));
            }
            else Zero("Old mail protocols", "mail-old", "POP3, IMAP4 or SMTP", "nobody uses them", Tone.Warn);

            Tile("mail", "Mailboxes", "mailboxes", "{mailboxes-unused} unused 90 days");
            Tile("group", "Shared mailboxes", "mailboxes-shared", "opened by several people");
            Tile("list", "Messages", "mail-all", "last " + CloudData.MailDays + " days");
            long used = d.Mailboxes == null ? 0 : d.Mailboxes.Sum(m => m.Used);
            Tile("folder", "Storage used", d.Mailboxes == null ? "-" : CloudText.Size(used), "by all mailboxes", Tone.None, All("mailboxes"));
            Tile("server", "Mail domains", "domains", "of this tenant");

            Parts<Mailbox>("How full mailboxes are", "mail", "mailboxes", "mailboxes", (x, m) => Fullness(m.Used, m.StopAllAt), FullParts);
            Parts<Mailbox>("Last use", "clock", "mailboxes", "mailboxes", (x, m) => LastUse(x, m.LastActivity), UseParts);
            Donut("What happened to mail", "list", "messages", "mail-all", "Result", MailResults);
            Donut("Kinds of mailboxes", "group", "mailboxes", "mailboxes", "Type", "User=One;Shared=Two");
            Donut("Online archive", "folder", "mailboxes", "mailboxes", "Archive", "On=Good;Off=Off");
            Parts<MailDomain>("Protection of domains", "shield", "domains", "domains", (x, m) => Protection(m), "Protected=Good;Partly=Warn;Not protected=Bad;Not checked=Off");
            Top<Mailbox>("Largest mailboxes", "mail", "mailboxes", Box, m => m.Used, true);
            Bars("Mail programs in use", "computer", "mail-apps", "Used");
            Top<UserActivity>("Most mail sent, 30 days", "user", "mail-use", a => a.Upn, a => a.Sent, false);
            Lists("mailboxes-noarchive:!Large without an archive", "mail-old:!Old mail protocols", "mail-use:Mail by person", "mail-forged:!Mail that claims to be from you", "contacts:Mail contacts", "groups-dist:Distribution lists",
                "access:Mailbox permissions", "box-settings:Mailbox settings", "box-forward:Forward all mail", "rules-forward:Rules that forward", "rules-flow:Mail flow rules", "connectors:Connectors", "box-rooms:Rooms and equipment", "box-hidden:Hidden from address lists");
        }

        const string MailResults = "Delivered=Good;Expanded>Sent on to a group=One;Failed>Not delivered=Bad;Quarantined=Warn;Filtered as spam>Put in junk mail=Three;Pending>Waiting=Off;Getting status>Not known yet=Off";

        static string Protection(MailDomain m)
        {
            if (!m.Checked) return "Not checked";
            int n = (m.Spf != null && m.SpfCount < 2 ? 1 : 0) + (m.Dkim ? 1 : 0) + (m.Dmarc != null ? 1 : 0);
            return n == 3 ? "Protected" : n > 0 ? "Partly" : "Not protected";
        }

        void SharePointPage()
        {
            string s = d.SharePoint == null ? null : d.SharePoint["sharingCapability"].Str;
            Reading("Sharing to outside", s == null ? "-" : s == "disabled" ? "Off" : s == "externalUserAndGuestSharing" ? "Anyone" : "Guests", s == "externalUserAndGuestSharing" ? "links without sign-in" : s == "disabled" ? "only inside" : "must sign in",
                s == "externalUserAndGuestSharing" ? Tone.Bad : Tone.Good, All("files-outside"));
            Zero("Nearly full sites", "sites-full", "over 80% used", "all have room", Tone.Warn);
            Zero("Unused sites", "sites-unused", "nothing for 90 days", "all are in use", Tone.Warn);
            Zero("Nobody looks after", "sites-noowner", "no owner, or blocked", "all have an owner", Tone.Warn);

            Tile("globe", "Sites", "sites", "{sites-visited} with visitors");
            Tile("folder", "Storage used", d.Sites == null ? "-" : CloudText.Size(d.Sites.Sum(x => x.Used)), "by all sites", Tone.None, All("sites"));
            Tile("list", "Files", d.Sites == null ? "-" : N(d.Sites.Sum(x => x.Files)), "in all sites", Tone.None, All("sites"));
            Tile("dashboard", "Page views", d.Sites == null ? "-" : N(d.Sites.Sum(x => x.Views)), "last 180 days", Tone.None, All("sites-visited"));
            Tile("user", "People who use files", "files-use", "{files-outside} share outside");

            Parts<CloudSite>("How full sites are", "folder", "sites", "sites", (x, i) => Fullness(i.Used, i.Quota), FullParts);
            Parts<CloudSite>("Last use", "clock", "sites", "sites", (x, i) => LastUse(x, i.LastActivity), UseParts);
            Donut("Kinds of sites", "globe", "sites", "sites", "Type", "Group>Microsoft 365 group=One");
            Top<CloudSite>("Largest sites", "folder", "sites", x => x.Label, x => x.Used, true);
            Top<CloudSite>("Most visited sites", "globe", "sites-visited", x => x.Label, x => x.Views, false);
            Top<UserActivity>("Share outside the most, 30 days", "link", "files-outside", a => a.Upn, a => a.SharedOutside, false);

            Setting("External sharing", SharingText(s));
            if (d.SharePoint != null)
            {
                Setting("Guests may reshare", YesNo(d.SharePoint["isResharingByExternalUsersEnabled"].Bool));
                Setting("Legacy authentication", YesNo(d.SharePoint["isLegacyAuthProtocolsEnabled"].Bool));
                Setting("Sign out idle sessions", YesNo(d.SharePoint["idleSessionSignOut"]["isEnabled"].Bool));
            }
            Lists("files-use:File activity by person", "links:Sharing links", "links-anyone:!Links for anyone", "access-outside:!Shared with outsiders", "access-files:Shared files and folders", "access-sites:Site permissions");
        }

        public static string SharingText(string s)
        {
            switch (s)
            {
                case "disabled": return "Off: only people in the organization";
                case "existingExternalUserSharingOnly": return "Existing guests only";
                case "externalUserSharingOnly": return "New and existing guests, who must sign in";
                case "externalUserAndGuestSharing": return "Anyone with the link, without signing in";
                default: return s;
            }
        }

        void OneDrivePage()
        {
            Reading("Storage used", d.Drives == null ? "-" : CloudText.Size(d.Drives.Sum(x => x.Used)), "in {drives} OneDrives", Tone.Good, All("drives"));
            Zero("Nearly full", "drives-full", "over 80% used", "all have room", Tone.Warn);
            Zero("Unused OneDrives", "drives-unused", "nothing for 90 days", "all are in use", Tone.Warn);
            Reading("People sharing outside", N(Count("files-outside")), "last 30 days", Count("files-outside") > 0 ? Tone.Warn : Tone.Good, All("files-outside"));

            Tile("cloud", "OneDrives", "drives", "{drives-unused} unused 90 days");
            Tile("list", "Files", d.Drives == null ? "-" : N(d.Drives.Sum(x => x.Files)), "in all OneDrives", Tone.None, All("drives"));
            Tile("user", "People who use files", "files-use", "last 30 days");
            Tile("link", "Shared outside", d.Activity == null ? "-" : N(d.Activity.Sum(a => a.SharedOutside)), "files, last 30 days", Tone.None, All("files-outside"));

            Parts<CloudDrive>("How full OneDrives are", "cloud", "OneDrives", "drives", (x, i) => Fullness(i.Used, i.Quota), FullParts);
            Parts<CloudDrive>("Last use", "clock", "OneDrives", "drives", (x, i) => LastUse(x, i.LastActivity), UseParts);
            Parts<CloudDrive>("Size", "folder", "OneDrives", "drives", (x, i) => i.Used >= 100L << 30 ? "Over 100 GB" : i.Used >= 10L << 30 ? "10 to 100 GB" : i.Used >= 1L << 30 ? "1 to 10 GB" : "Under 1 GB", "Under 1 GB=Off;1 to 10 GB=One;10 to 100 GB=Two;Over 100 GB=Three");
            Top<CloudDrive>("Largest OneDrives", "cloud", "drives", x => string.IsNullOrEmpty(x.Name) ? x.Owner : x.Name, x => x.Used, true);
            Top<CloudDrive>("Most files", "list", "drives", x => string.IsNullOrEmpty(x.Name) ? x.Owner : x.Name, x => x.Files, false);
            Top<UserActivity>("Most active with files, 30 days", "user", "files-use", a => a.Upn, a => a.Files, false);
            if (d.SharePoint != null && !d.SharePoint["deletedUserPersonalSiteRetentionPeriodInDays"].IsNull) Setting("Files of deleted users", "Kept for " + N(d.SharePoint["deletedUserPersonalSiteRetentionPeriodInDays"].Int) + " days");
            if (d.SharePoint != null) Setting("External sharing", SharingText(d.SharePoint["sharingCapability"].Str));
        }

        void TeamsPage()
        {
            Zero("No active owner", "teams-noowner", "nobody manages them", "all have an owner", Tone.Bad);
            Zero("One owner only", "teams-oneowner", "add a second one", "none", Tone.Warn);
            Zero("Unused teams", "teams-inactive", "nothing for 90 days", "all are in use", Tone.Warn);
            Reading("Teams with guests", N(Count("teams-guests")), "of {teams}", Count("teams-guests") > 0 ? Tone.Warn : Tone.Good, All("teams-guests"));

            Tile("group", "Teams", "teams", "{teams-new} new in 30 days");
            Tile("user", "Members", d.Groups == null || !d.MembersRead ? "-" : N(d.Groups.Where(g => g.IsTeam).SelectMany(g => g.Members).Distinct().Count()), "different people", Tone.None, All("teams-members"));
            Tile("list", "Chats", d.Activity == null ? "-" : N(d.Activity.Sum(a => a.Chats)), "last 30 days", Tone.None, All("teams-use"));
            Tile("clock", "Meetings", d.Activity == null ? "-" : N(d.Activity.Sum(a => a.Meetings)), "attended in 30 days", Tone.None, All("teams-use"));
            Tile("computer", "People using Teams", "teams-use", "last 30 days");

            Donut("Privacy", "lock", "teams", "teams", "Privacy", "Private=One;Public=Three");
            Parts<CloudTeam>("Active owners", "user", "teams", "teams", (x, t) => t.ActiveOwners == 0 ? "None" : t.ActiveOwners == 1 ? "One" : "Two or more", "Two or more=Good;One=Warn;None=Bad");
            Parts<CloudTeam>("Guests", "globe", "teams", "teams", (x, t) => t.Guests > 0 || t.Group != null && t.Group.Guests > 0 ? "With guests" : "Only own people", "Only own people=One;With guests=Three");
            Parts<CloudTeam>("Last use", "clock", "teams", "teams", (x, t) => LastUse(x, t.LastActivity), UseParts);
            Bars("Devices used for Teams", "computer", "teams-devices", "Used");
            Bars("Largest teams, by members", "group", "teams-members", "Team");
            Top<UserActivity>("Most active in Teams, 30 days", "user", "teams-use", a => a.Upn, a => a.Chats + a.ChannelMessages + a.Meetings + a.Calls, false);
            Lists("teams-public:Public teams", "teams-private:Private teams", "teams-members:Members of all teams", "groups-expire:!Expire soon", "groups-deleted:Deleted groups", "groups-m365:Microsoft 365 groups");
        }

        void IntunePage()
        {
            int? all = Count("intune");
            int good = d.Devices == null ? 0 : d.Devices.Count(x => x.Compliance == "compliant");
            Reading("Compliant devices", all == null || all == 0 ? "-" : Pct(good, all.Value), N(good) + " of {intune}", good == all ? Tone.Good : Tone.Warn, good == all ? All("intune") : All("intune-bad"));
            Zero("Not encrypted", "intune-plain", "files can be read", "all protected", Tone.Bad);
            Zero("Stopped syncing", "intune-silent", "no contact for 30 days", "all in contact", Tone.Warn);
            int left = d.ApnsExpires.HasValue ? (int)Math.Ceiling((d.ApnsExpires.Value - d.Collected).TotalDays) : 0;
            Reading("Apple certificate", !d.ApnsRead ? "-" : d.ApnsExpires == null ? "None" : left < 0 ? "Expired" : N(left) + (left == 1 ? " day" : " days"), d.ApnsExpires == null ? "Apple can't be managed" : "until " + CloudText.Date(d.ApnsExpires),
                d.ApnsExpires == null ? Tone.Off : left < 0 ? Tone.Bad : left <= 30 ? Tone.Warn : Tone.Good, null);

            Tile("computer", "Managed devices", "intune", "{intune-new} enrolled in 30 days");
            Tile("shield", "Not compliant", "intune-bad", "break a policy", Count("intune-bad") > 0 ? Tone.Warn : Tone.None);
            Tile("list", "Compliance policies", "intune-policies", d.CompliancePolicies == null ? "not collected" : N(d.CompliancePolicies.Count(p => p.Assignments > 0)) + " assigned");
            Tile("folder", "Short of disk space", "intune-disk", "less than 10% free", Count("intune-disk") > 0 ? Tone.Warn : Tone.None);
            Tile("globe", "Entra devices", "devices", "{devices-unmanaged} without management");

            Donut("Compliance", "shield", "devices", "intune", "Compliance", "Compliant=Good;Not compliant=Bad;In grace period=Warn;Not evaluated=Off;Policy conflict=Warn;Error=Warn;Managed by Configuration Manager=One");
            Donut("Encryption", "lock", "devices", "intune", "Encrypted", "Yes>Encrypted=Good;No>Not encrypted=Bad;->Not known=Off");
            Donut("Systems", "computer", "devices", "intune", "System");
            Parts<CloudDevice>("Last contact", "clock", "devices", "intune", (x, v) => !v.LastSync.HasValue || CloudReports.Older(x, v.LastSync, 30) ? "Over 30 days ago" : CloudReports.Older(x, v.LastSync, 7) ? "8 to 30 days" : "Last 7 days", "Last 7 days=Good;8 to 30 days=One;Over 30 days ago=Warn");
            Donut("Who owns them", "user", "devices", "intune", "Belongs to", "Company=One;Personal=Three");
            Parts<CloudDevice>("Windows", "computer", "PCs", "intune-windows", (x, v) => { Version n; return !Version.TryParse(v.Version, out n) || n.Build <= 0 ? "Not known" : v.IsOldWindows ? "Windows 10 or older" : "Windows 11"; }, "Windows 11=Good;Windows 10 or older=Warn;Not known=Off");
            Bars("Models", "computer", "intune", "Model");
            Bars("Makers", "computer", "intune", "Maker");
            Bars("Versions", "list", "intune", "Version");
            if (d.ApnsRead) { Setting("Apple push certificate", d.ApnsExpires.HasValue ? "Expires " + CloudText.Date(d.ApnsExpires) : "Not set up"); Setting("Apple Account", d.ApnsAppleId); }
            if (d.VppTokens != null) Setting("Apple app tokens", N(d.VppTokens.Count));
            if (d.NoPolicyMeansNoncompliant != null) Setting("Devices without a policy", d.NoPolicyMeansNoncompliant.Value ? "Count as not compliant" : "Count as compliant");
            Lists("intune-inventory:Hardware inventory", "intune-new:Recently enrolled", "devices-joined:Entra joined", "devices-hybrid:Hybrid joined", "devices-personal:Registered", "devices-stale:!Unused devices", "devices-disabled:Disabled devices", "devices-noowner:Without an owner");
        }

        void LicensePage()
        {
            List<CloudSku> paid = d.Skus == null ? new List<CloudSku>() : d.Skus.Where(k => !k.Free).ToList();
            int bought = paid.Sum(k => k.Enabled + k.Warning), used = paid.Sum(k => k.Used), free = paid.Sum(k => Math.Max(0, k.Enabled + k.Warning - k.Used));
            Reading("Licenses in use", d.Skus == null || bought == 0 ? "-" : Pct(used, bought), N(used) + " of " + N(bought), Tone.Good, All("skus"));
            Zero("Paid but not used", "services-none", "no service for 90 days", "everybody uses theirs", Tone.Warn);
            Zero("On blocked accounts", "lic-disabled", "can be taken back", "none", Tone.Warn);
            Zero("Expired subscriptions", "subs-ended", "people can lose access", "all are active", Tone.Bad);

            Tile("user", "Licensed users", "lic-users", "{lic-none} members without");
            Tile("key", "Products", "skus", N(free) + " licenses free");
            Tile("clock", "Renew or end soon", "subs-soon", "in the next " + CloudReports.SoonDays + " days", Count("subs-soon") > 0 ? Tone.Warn : Tone.None);
            Tile("warning", "License errors", "lic-errors", "not completed", Count("lic-errors") > 0 ? Tone.Warn : Tone.None);
            Tile("list", "Office installations", d.Installs == null ? "-" : N(d.Installs.Sum(x => x.Windows + x.Mac + x.Ios + x.Android)), "{office-none} never installed", Tone.None, All("office"));

            Donut("Assigned licenses by product", "key", "assigned", "lic-assigned", "Product");
            Donut("How they were assigned", "group", "assigned", "lic-assigned", "Assigned", "Directly=One;By group=Two;Directly and by group=Three");
            Parts<CloudUser>("Who has them", "user", "people", "lic-users", (x, u) => !u.Enabled && !u.Shared ? "Blocked" : u.Shared ? "Shared mailbox" : x.SignInsRead && CloudReports.NotUsed(x, u) ? "Unused 90 days" : "In use", "In use=Good;Unused 90 days=Warn;Blocked=Bad;Shared mailbox=Two");
            Donut("Subscriptions", "list", "subscriptions", "subs", "State", "Enabled>Active=Good;Warning>Expired, still works=Warn;Suspended=Bad;Deleted=Off;Locked out=Bad");
            Top<CloudSku>("Most used products", "key", "skus", x => x.Name, x => x.Used, false);
            Top<CloudSku>("Free licenses", "key", "skus", x => x.Name, x => x.Free ? 0 : x.Enabled + x.Warning - x.Used, false);
            Bars("Licensed users by department", "user", "lic-users", "Department");
            Lists("subs:Subscriptions", "subs-trial:Trials", "lic-none:Users without a license", "lic-inactive:!On inactive users", "lic-groups:Groups that give licenses", "guests-licensed:!On guests", "admins-licensed:Admins with a license", "services:Last use of each service");
        }

        // ------------------------------------------------------------ activity

        void SignInPage()
        {
            int? all = Count("signins"), bad = Count("signins-failed");
            Reading("Failed sign-ins", N(bad), Pct(bad ?? 0, all ?? 0) + " of all", bad * 4 > all ? Tone.Bad : bad > 0 ? Tone.Warn : Tone.Good, All("signins-failed"));
            Zero("Risky sign-ins", "signins-risky", "marked by Microsoft", "none marked", Tone.Bad);
            Zero("Unusual places", "signins-unusual", "check with the person", "none", Tone.Warn);
            Zero("Old protocols", "signins-old", "can't do MFA", "nobody uses them", Tone.Bad);
            List<SignIn> l = d.SignIns ?? new List<SignIn>();
            Tile("key", "Sign-ins", "signins", "last " + CloudData.SignInDays + " days");
            Tile("user", "People", d.SignIns == null ? "-" : N(l.Select(s => s.Upn).Distinct(StringComparer.OrdinalIgnoreCase).Count()), "who signed in", Tone.None, All("signins"));
            Tile("globe", "Countries", d.SignIns == null ? "-" : N(l.Where(s => s.Result == SignInResult.Success && !string.IsNullOrEmpty(s.Country)).Select(s => s.Country).Distinct().Count()), "with a sign-in that worked", Tone.None, All("signins"));
            Tile("link", "Apps", d.SignIns == null ? "-" : N(l.Select(s => s.App).Distinct().Count()), "people signed in to", Tone.None, All("signins"));
            Donut("Results", "key", "sign-ins", "signins", "Result", "Success>Worked=Good;Failed=Bad;Interrupted=Warn");
            Donut("Why sign-ins fail", "warning", "failed", "signins-failed", "Reason");
            Donut("Programs", "computer", "sign-ins", "signins", "Client");
            Bars("People with the most failures", "user", "signins-failed", "User");
            Bars("Apps people sign in to", "link", "signins", "App");
            Bars("Places", "globe", "signins", "Place");
            Bars("People with the most sign-ins", "user", "signins", "User");
        }

        void AuditPage()
        {
            Reading("Changes", N(Count("audit")), "last " + CloudData.AuditDays + " days", Tone.Good, All("audit"));
            Reading("Admin roles", N(Count("audit-admin-roles")), "given or taken away", Count("audit-admin-roles") > 0 ? Tone.Warn : Tone.Good, All("audit-admin-roles"));
            Reading("Security settings", N(Count("audit-security-settings")), "changed", Count("audit-security-settings") > 0 ? Tone.Warn : Tone.Good, All("audit-security-settings"));
            int failed = d.Audits == null ? 0 : d.Audits.Count(e => !e.Success);
            Reading("Failed changes", d.Audits == null ? "-" : N(failed), failed == 0 ? "all worked" : "did not work", failed == 0 ? Tone.Good : Tone.Warn, new DashPick { Report = "audit", Label = "Failed", Only = (x, e) => !((AuditEvent)e).Success });
            Tile("user", "Users", "audit-users", "created, changed, deleted");
            Tile("group", "Groups", "audit-groups", "members and owners");
            Tile("key", "Passwords and MFA", "audit-passwords-and-mfa", "resets and new methods");
            Tile("link", "Apps", "audit-apps", "added or approved");
            Tile("computer", "Devices", "audit-devices", "added or removed");
            Donut("Kinds of changes", "list", "changes", "audit", "Kind");
            Donut("Results", "shield", "changes", "audit", "Worked", "Yes>Done=Good;No>Failed=Bad");
            Bars("Who makes the most changes", "user", "audit", "Who");
            Bars("Most frequent changes", "list", "audit", "Change");
            Bars("What is changed the most", "folder", "audit", "What");
        }

        void UsagePage()
        {
            foreach (ServiceUse s in d.Services365 ?? new List<ServiceUse>())
                Reading(s.Name, Pct(s.Active, s.Licensed), N(s.Active) + " of " + N(s.Licensed) + " people", s.Active * 2 >= s.Licensed ? Tone.Good : Tone.Warn, All("services"));
            Tile("user", "People with activity", "services", "or a license");
            Tile("key", "Licensed, uses nothing", "services-none", "for " + CloudData.UnusedDays + " days", Count("services-none") > 0 ? Tone.Warn : Tone.None);
            Tile("mail", "Mails sent", d.Activity == null ? "-" : N(d.Activity.Sum(a => a.Sent)), "last 30 days", Tone.None, All("mail-use"));
            Tile("group", "Teams chats", d.Activity == null ? "-" : N(d.Activity.Sum(a => a.Chats)), "last 30 days", Tone.None, All("teams-use"));
            Tile("folder", "Files opened", d.Activity == null ? "-" : N(d.Activity.Sum(a => a.Files)), "last 30 days", Tone.None, All("files-use"));
            Parts<UserActivity>("Last use of any service", "clock", "people", "services", (x, a) => LastUse(x, a.Last), UseParts);
            Top<UserActivity>("Mail", "mail", "mail-use", a => a.Upn, a => a.Sent, false);
            Top<UserActivity>("Teams", "group", "teams-use", a => a.Upn, a => a.Chats + a.ChannelMessages + a.Meetings + a.Calls, false);
            Top<UserActivity>("Files", "folder", "files-use", a => a.Upn, a => a.Files, false);
            Bars("Mail programs", "mail", "mail-apps", "Used");
            Bars("Devices used for Teams", "computer", "teams-devices", "Used");
        }

        void MailPage()
        {
            List<MailTrace> l = d.Traces;
            int failed = l == null ? 0 : l.Count(t => t.Status == "failed"), held = l == null ? 0 : l.Count(t => t.Status == "quarantined"), junk = l == null ? 0 : l.Count(t => t.Status == "filteredAsSpam");
            Reading("Not delivered", l == null ? "-" : N(failed), Pct(failed, l == null ? 0 : l.Count) + " of all", failed == 0 ? Tone.Good : failed * 20 >= l.Count ? Tone.Bad : Tone.Warn, Status("Not delivered", "failed"));
            Reading("Quarantined", l == null ? "-" : N(held), "held by Microsoft", held > 0 ? Tone.Warn : Tone.Good, Status("Quarantined", "quarantined"));
            Reading("Put in junk mail", l == null ? "-" : N(junk), "looked like spam", junk > 0 ? Tone.Warn : Tone.Good, Status("Put in junk mail", "filteredAsSpam"));
            Zero("Claim to be from you", "mail-forged", "forged or misconfigured", "none stopped", Tone.Bad);
            Tile("mail", "Messages", "mail-all", "last " + CloudData.MailDays + " days");
            bool own = l != null && d.OwnDomains != null;
            Tile("globe", "From outside", !own ? "-" : N(l.Count(t => !d.IsOwn(t.From))), "received", Tone.None, new DashPick { Report = "mail-all", Label = "From outside", Only = (x, t) => !x.IsOwn(((MailTrace)t).From) });
            Tile("link", "Sent to outside", !own ? "-" : N(l.Count(t => d.IsOwn(t.From) && !d.IsOwn(t.To))), "by your people", Tone.None, new DashPick { Report = "mail-all", Label = "Sent to outside", Only = (x, t) => x.IsOwn(((MailTrace)t).From) && !x.IsOwn(((MailTrace)t).To) });
            Tile("user", "People using mail", "mail-use", "last 30 days");
            Donut("What happened to mail", "list", "messages", "mail-all", "Result", MailResults);
            if (own) Parts<MailTrace>("Direction", "globe", "messages", "mail-all", (x, t) => !x.IsOwn(t.From) ? "From outside" : x.IsOwn(t.To) ? "Inside" : "To outside", "Inside=One;From outside=Two;To outside=Three");
            if (l != null) By("Most spam and phishing goes to", "user", "mail-stopped", (x, t) => t.Status == "failed" ? null : t.To);
            if (l != null) By("It comes from", "globe", "mail-stopped", (x, t) => t.Status == "failed" ? null : MailTrace.DomainOf(t.From));
            Top<UserActivity>("Most mail sent, 30 days", "user", "mail-use", a => a.Upn, a => a.Sent, false);
            Top<UserActivity>("Most mail received, 30 days", "user", "mail-use", a => a.Upn, a => a.Received, false);
            Lists("mail-stopped:Not delivered or junk", "mail-apps:Mail programs", "mail-old:!Old mail protocols", "domains:Mail domains", "rules-flow:Mail flow rules", "connectors:Connectors");
        }

        static DashPick Status(string label, string status) { return new DashPick { Report = "mail-all", Label = label, Only = (x, t) => ((MailTrace)t).Status == status }; }

        /// <summary>Bars of messages, counted by something the report has no column for.</summary>
        void By(string title, string icon, string report, Func<CloudData, MailTrace, string> of)
        {
            List<IGrouping<string, MailTrace>> g = (Items(report) ?? new List<object>()).Cast<MailTrace>().GroupBy(t => (of(d, t) ?? "").ToLowerInvariant()).Where(x => x.Key.Length > 0).OrderByDescending(x => x.Count()).Take(6).ToList();
            if (g.Count > 0)
                b.Charts.Add(new DashChart { Title = title, Icon = icon, Bars = true, Slices = g.Select(x => new DashSlice { Label = x.Key, Count = x.Count(), Tone = Tone.One,
                    Pick = new DashPick { Report = report, Label = x.Key, Only = (data, t) => (of(data, (MailTrace)t) ?? "").ToLowerInvariant() == x.Key } }).ToList() });
        }

        void SharingPage()
        {
            string s = d.SharePoint == null ? null : d.SharePoint["sharingCapability"].Str;
            Reading("Files shared outside", d.Activity == null ? "-" : N(d.Activity.Sum(a => a.SharedOutside)), "last 30 days", d.Activity != null && d.Activity.Any(a => a.SharedOutside > 0) ? Tone.Warn : Tone.Good, All("files-outside"));
            Reading("Sharing allowed to", s == null ? "-" : s == "disabled" ? "Nobody" : s == "externalUserAndGuestSharing" ? "Anyone" : "Guests", s == "externalUserAndGuestSharing" ? "without signing in" : "SharePoint and OneDrive", s == "externalUserAndGuestSharing" ? Tone.Bad : Tone.Good, null);
            Zero("Inactive guests", "guests-inactive", "no sign-in for 90 days", "all are in use", Tone.Warn);
            Zero("Links for anyone", "links-anyone", "work without sign-in", "none found", Tone.Bad);
            Tile("user", "People sharing outside", "files-outside", "last 30 days");
            Tile("globe", "Guests", "guests", "{guests-blocked} blocked");
            Tile("group", "Teams with guests", "teams-guests", "of {teams}");
            Tile("group", "Groups with guests", "groups-guests", "of {groups}");
            Tile("list", "Invitations", "guests-invites", "last " + CloudData.AuditDays + " days");
            Parts<CloudUser>("Guests", "globe", "guests", "guests", (x, u) => !u.Enabled ? "Blocked" : u.Invitation == "PendingAcceptance" ? "Not accepted yet" : x.SignInsRead && CloudReports.NotUsed(x, u) ? "Unused 90 days" : "Active", "Active=Good;Not accepted yet=One;Unused 90 days=Warn;Blocked=Off");
            Donut("Sharing links", "link", "links", "links", "Given to", "Link: anyone>Anyone=Bad;Link: organization>Everybody inside=Warn;Link: chosen people>Chosen people=Good");
            Top<UserActivity>("Who shares outside the most", "user", "files-outside", a => a.Upn, a => a.SharedOutside, false);
            Bars("Where guests come from", "globe", "guests", "Company");
            Bars("Who invites guests", "user", "guests-invites", "Invited by");
            Top<CloudTeam>("Teams with the most guests", "group", "teams-guests", t => t.Name, t => Math.Max(t.Guests, t.Group == null ? 0 : t.Group.Guests), false);
            Lists("access-outside:!Files shared with outsiders", "guests-groups:Groups of guests", "guests-pending:Invitations not accepted", "guests-licensed:Guests with a license", "admins-guest:!Guests with an admin role", "access-guests:!Guests with access to mailboxes");
        }

        void AlertPage()
        {
            List<SecurityAlert> l = d.Alerts ?? new List<SecurityAlert>();
            foreach (string s in new[] { "high", "medium", "low" })
            {
                string k = s; int n = l.Count(a => a.Open && a.Severity == k);
                Reading("Open, " + k, d.Alerts == null ? "-" : N(n), n == 0 ? "none" : "look into it", n == 0 ? Tone.Good : k == "high" ? Tone.Bad : Tone.Warn, new DashPick { Report = "alerts-open", Label = CloudText.Words(k), Only = (x, a) => ((SecurityAlert)a).Severity == k });
            }
            Reading("Resolved", d.Alerts == null ? "-" : N(l.Count(a => !a.Open)), "last " + CloudData.AuditDays + " days", Tone.Good, new DashPick { Report = "alerts", Label = "Resolved", Only = (x, a) => !((SecurityAlert)a).Open });
            Tile("shield", "All alerts", "alerts", "last " + CloudData.AuditDays + " days");
            Tile("warning", "Open alerts", "alerts-open", "not resolved yet", Count("alerts-open") > 0 ? Tone.Bad : Tone.None);
            Tile("user", "People involved", d.Alerts == null ? "-" : N(l.SelectMany(a => a.Users).Distinct(StringComparer.OrdinalIgnoreCase).Count()), "named in alerts", Tone.None, All("alerts"));
            Donut("Severity", "warning", "alerts", "alerts", "Severity", "High=Bad;Medium=Warn;Low=One;Informational=Off");
            Donut("Status", "shield", "alerts", "alerts", "Status", "Resolved=Good;New=Bad;In progress=Warn");
            Donut("Source", "server", "alerts", "alerts", "Source");
            Bars("People named most", "user", "alerts", "People");
        }

        void MailAccessPage()
        {
            ExchangeData x = d.Exchange;
            if (x == null) return;
            int outside = x.Boxes.Count(i => i.ForwardOutside), rules = x.Forwards.Count(r => r.Outside && r.Enabled);
            Reading("Forward to outside", N(outside), outside > 0 ? "all mail leaves" : "no mailbox does", outside > 0 ? Tone.Bad : Tone.Good, new DashPick { Report = "box-forward", Label = "To outside", Only = (z, i) => ((ExchangeBox)i).ForwardOutside });
            Reading("Rules to outside", !x.RulesRead ? "-" : N(rules), rules > 0 ? "set in Outlook" : "none", rules > 0 ? Tone.Bad : Tone.Good, new DashPick { Report = "rules-forward", Label = "To outside, switched on", Only = (z, r) => ((ForwardRule)r).Outside && ((ForwardRule)r).Enabled });
            Zero("Left behind", "access-left", "blocked or deleted people", "none", Tone.Warn);
            Zero("POP3 or IMAP4 allowed", "box-old", "old protocols", "off everywhere", Tone.Warn);
            int open = x.Boxes.Count(i => i.Access.Count > 0);
            Tile("mail", "Mailboxes others can use", N(open), "of " + N(x.Boxes.Count), Tone.None, new DashPick { Report = "box-settings", Label = "Others can use", Only = (z, i) => ((ExchangeBox)i).Access.Count > 0 });
            Tile("user", "People and groups", N(x.Access.Select(a => a.Address ?? a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()), "{access} rights in total", Tone.None, All("access"));
            Tile("group", "Shared mailboxes", N(x.Boxes.Count(i => i.Shared)), "{access-shared} rights", Tone.None, new DashPick { Report = "box-settings", Label = "Shared mailboxes", Only = (z, i) => ((ExchangeBox)i).Shared });
            Tile("link", "Forward all mail", "box-forward", "{rules-forward} rules forward");
            Tile("clock", "Permission changes", "access-changes", "last " + ExchangeReader.ChangeDays + " days");
            Donut("Rights", "key", "rights", "access", "Right", "Full Access=One;Send As=Two;Send on Behalf=Three");
            Donut("Rights by type of mailbox", "mail", "rights", "access", "Mailbox type");
            Donut("Who has the rights", "user", "rights", "access", "State", "Active=Good;Blocked=Warn;Deleted=Bad;Group=One;Not known=Off");
            Bars("Mailboxes with the most rights", "mail", "access", "Mailbox");
            Bars("People with the most rights", "user", "access", "Person or group");
            Donut("Kinds of mailboxes", "mail", "mailboxes", "box-settings", "Type");
            Setting("Automatic forwarding to outside", string.IsNullOrEmpty(x.AutoForward) ? null : x.AutoForward == "On" ? "Allowed for everybody" : x.AutoForward == "Off" ? "Blocked for everybody" : "Decided by Microsoft, which blocks it by default");
            Lists("access-full:Full Access", "access-sendas:Send As", "access-behalf:Send on Behalf", "access-guests:!Guests with access", "box-protocols:Ways to open each mailbox", "box-hidden:Hidden from address lists", "box-rooms:Rooms and equipment", "box-noaudit:!Without auditing", "rules-forward:Inbox rules that forward", "rules-flow:Mail flow rules", "connectors:Connectors");
        }

        // ------------------------------------------------------------ status

        void HealthPage()
        {
            int? all = Count("health");
            int good = d.Services == null ? 0 : d.Services.Count(s => s.Healthy);
            Reading("Services healthy", all == null ? "-" : N(good) + " / " + N(all), good == all ? "no outages" : N(all.GetValueOrDefault() - good) + " with a problem", good == all ? Tone.Good : Tone.Bad, All("health"));
            int inc = d.Issues == null ? 0 : d.Issues.Count(i => i.Kind == "incident");
            Reading("Incidents", d.Issues == null ? "-" : N(inc), inc == 0 ? "none" : "something is down", inc == 0 ? Tone.Good : Tone.Bad, new DashPick { Report = "health-issues", Label = "Incidents", Only = (x, i) => ((ServiceIssue)i).Kind == "incident" });
            Reading("Advisories", d.Issues == null ? "-" : N(d.Issues.Count - inc), d.Issues != null && d.Issues.Count > inc ? "works with limits" : "none", d.Issues != null && d.Issues.Count > inc ? Tone.Warn : Tone.Good, new DashPick { Report = "health-issues", Label = "Advisories", Only = (x, i) => ((ServiceIssue)i).Kind != "incident" });
            Reading("Services affected", d.Issues == null ? "-" : N(d.Issues.Select(i => i.Service).Distinct().Count()), "by known problems", d.Issues != null && d.Issues.Count > 0 ? Tone.Warn : Tone.Good, All("health-issues"));
            Tile("server", "Services", "health", "watched by Microsoft");
            Tile("warning", "Known problems", "health-issues", "at Microsoft", Count("health-issues") > 0 ? Tone.Warn : Tone.None);
            Donut("Services", "server", "services", "health", "State", "Healthy=Good;Service degradation=Warn;Service interruption=Bad;Restoring service=One;Extended recovery=One;Investigating=Warn");
            Bars("Problems by service", "warning", "health-issues", "Service");
        }

        void ScorePage()
        {
            List<ScoreControl> l = d.Controls ?? new List<ScoreControl>();
            bool any = d.Controls != null && d.MaxScore > 0;
            Reading("Secure Score", !any ? "-" : Pct((long)Math.Round(d.Score * 10), (long)Math.Round(d.MaxScore * 10)), P1(d.Score) + " of " + P1(d.MaxScore) + " points", !any ? Tone.Off : d.Score * 10 >= d.MaxScore * 7 ? Tone.Good : d.Score * 10 >= d.MaxScore * 4 ? Tone.Warn : Tone.Bad, All("score"));
            Reading("Points to gain", !any ? "-" : P1(CloudReports.Points(l.Sum(c => Math.Max(0, c.Gap)))), "in {score-open} settings", Tone.Warn, All("score-open"));
            Reading("Worth the most", !any || l.Count == 0 ? "-" : "+" + P1(CloudReports.Points(l.Max(c => c.Gap))), "points for one setting", Tone.Warn, All("score-open"));
            Reading("Settings done", !any ? "-" : N(l.Count(c => c.Gap <= 0)), "of {score}", Tone.Good, new DashPick { Report = "score", Label = "Done", Only = (x, c) => ((ScoreControl)c).Gap <= 0 });
            Tile("list", "Settings rated", "score", "by Microsoft, once a day");
            Tile("shield", "Can be improved", "score-open", "with more points");
            Donut("Settings", "shield", "settings", "score", "State", "Done=Good;Partly done=Warn;Not done=Bad");
            Donut("Improvements by area", "list", "settings", "score-open", "Area");
            // points, not settings: this shows where the work pays off
            CloudReport r = CloudReports.Find("score-open");
            int area = r.Column("Area");
            var sums = l.Where(c => c.Gap > 0).GroupBy(c => r.KeysOf(d, c, area).First()).Select(g => new { g.Key, Sum = g.Sum(c => c.Gap) }).OrderByDescending(g => g.Sum).Take(6).ToList();
            if (sums.Count > 0)
                b.Charts.Add(new DashChart { Title = "Points to gain by area", Icon = "dashboard", Bars = true, Slices = sums.Select(g => new DashSlice { Label = g.Key, Count = Math.Max(1, (int)Math.Round(g.Sum * 10)), Text = "+" + P1(CloudReports.Points(g.Sum)), Tone = Tone.One,
                    Pick = new DashPick { Report = "score-open", Label = g.Key, Only = (x, c) => r.KeysOf(x, c, area).First() == g.Key } }).ToList() });
        }
    }
}
