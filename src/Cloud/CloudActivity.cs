using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ADDoctor.Cloud
{
    // What people and admins do in the tenant: sign-ins, audit log, usage, mail flow and Defender alerts.
    // The collector, the data and the checks for it are kept together here; the rest of each class is in its own file.

    public enum SignInResult { Success, Interrupted, Failed }

    public class SignIn
    {
        public DateTime When;                   // UTC
        public string UserId, Upn, App, Ip, Client, Country, City, Risk, RiskState, Reason;
        public int Code;
        public SignInResult Result { get { return Code == 0 ? SignInResult.Success : SignInErrors.Interrupts.Contains(Code) ? SignInResult.Interrupted : SignInResult.Failed; } }
        /// <summary>A protocol that can't do MFA (IMAP, POP, SMTP, old Office).</summary>
        public bool Legacy
        {
            get
            {
                return !string.IsNullOrEmpty(Client) && !Client.Equals("Browser", StringComparison.OrdinalIgnoreCase)
                    && Client.IndexOf("Mobile Apps and Desktop clients", StringComparison.OrdinalIgnoreCase) < 0 && Client.IndexOf("modern", StringComparison.OrdinalIgnoreCase) < 0;
            }
        }
        public string Place { get { return string.IsNullOrEmpty(Country) ? "Unknown" : string.IsNullOrEmpty(City) ? CloudText.CountryName(Country) : City + ", " + CloudText.CountryName(Country); } }
    }

    public class AuditEvent
    {
        public DateTime When;
        public string Activity, Category, Who, Target, Detail, Reason;
        public bool Success;

        /// <summary>The kind of change, for the filter tiles.</summary>
        public string Kind
        {
            get
            {
                string a = (Activity ?? "").ToLowerInvariant();
                if (a.Contains("password") || a.Contains("security info") || a.Contains("strong authentication")) return "Passwords and MFA";
                switch (Category)
                {
                    case "RoleManagement": return "Admin roles";
                    case "Policy": case "Authorization": case "DirectoryManagement": return "Security settings";
                    case "ApplicationManagement": return "Apps";
                    case "GroupManagement": return "Groups";
                    case "UserManagement": return "Users";
                    case "Device": case "DeviceManagement": return "Devices";
                    default: return "Other";
                }
            }
        }
    }

    /// <summary>What one person did in the last 30 days, and when each service was last used.</summary>
    public class UserActivity
    {
        public string Upn;
        public long Sent, Received, Read, Chats, ChannelMessages, Meetings, Calls, Files, SharedInside, SharedOutside;
        public bool HasLicense;
        public DateTime? Exchange, OneDrive, SharePoint, Teams;      // last activity
        public DateTime? Last { get { return new DateTime?[] { Exchange, OneDrive, SharePoint, Teams }.Max(); } }
    }

    public class ServiceUse { public string Name; public int Licensed, Active; }
    public class UsageDay { public DateTime Date; public long Exchange, OneDrive, SharePoint, Teams; }
    public class MailDay { public DateTime Date; public long Sent, Received; }

    public class MailTrace
    {
        public DateTime When; public string From, To, Subject, Status;
        public static string DomainOf(string address) { int i = (address ?? "").LastIndexOf('@'); return i < 0 ? "" : address.Substring(i + 1).ToLowerInvariant(); }
    }

    public class SecurityAlert
    {
        public string Title, Severity, Status, Source, Detail, Fix, Url; public DateTime? Created, Last;
        public List<string> Users = new List<string>();
        public bool Open { get { return Status != "resolved"; } }
    }

    public partial class CloudData
    {
        public const int SignInDays = 7, AuditDays = 30, MailDays = 7, UsageDays = 30, UnusedDays = 90;

        public List<SignIn> SignIns;            // interactive ones, newest first
        public List<AuditEvent> Audits;         // newest first
        public List<UserActivity> Activity;
        public List<ServiceUse> Services365;    // licensed and active people per service
        public List<UsageDay> UsageByDay;
        public List<MailDay> MailByDay;
        public List<MailTrace> Traces;          // one per recipient
        public List<SecurityAlert> Alerts;      // newest first
        public HashSet<string> OwnDomains;      // every verified domain of the tenant

        public bool IsOwn(string address) { return OwnDomains != null && OwnDomains.Contains(MailTrace.DomainOf(address)); }
    }

    // ================================================================ reading

    public partial class CloudCollector
    {
        const int MaxSignIns = 20000, MaxAudits = 20000, MaxTraces = 50000, MaxAlerts = 5000;
        readonly Dictionary<string, UserActivity> activity = new Dictionary<string, UserActivity>(StringComparer.OrdinalIgnoreCase);

        KeyValuePair<string, Action>[] ActivityParts()
        {
            return new KeyValuePair<string, Action>[]
            {
                Part("Sign-ins", ReadSignIns), Part("Audit log", ReadAudits), Part("Service usage", ReadServiceUse), Part("Usage by day", ReadUsageDays),
                Part("Mail activity by person", ReadMailUse), Part("Teams activity by person", ReadTeamsUse),
                Part("SharePoint activity by person", delegate { ReadFileUse("getSharePointActivityUserDetail"); }), Part("OneDrive activity by person", delegate { ReadFileUse("getOneDriveActivityUserDetail"); }),
                Part("Mail by day", ReadMailDays), Part("SharePoint visits by day", ReadSiteDays), Part("Message trace", ReadTraces), Part("Security alerts", ReadAlerts)
            };
        }

        string Since(int days) { return d.Collected.AddDays(-days).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture); }

        static string Or(string a, string b) { return string.IsNullOrEmpty(a) ? b : a; }

        void ReadSignIns()
        {
            bool more;
            List<SignIn> l = g.All("/auditLogs/signIns?$filter=createdDateTime%20ge%20" + Since(CloudData.SignInDays) + "&$top=1000", MaxSignIns, out more).Select(n => new SignIn
            {
                When = n["createdDateTime"].Date ?? d.Collected, UserId = n["userId"].Str, Upn = n["userPrincipalName"].Str ?? "", App = Or(n["appDisplayName"].Str, "(unknown app)"), Ip = n["ipAddress"].Str ?? "",
                Client = n["clientAppUsed"].Str ?? "", Country = n["location"]["countryOrRegion"].Str, City = n["location"]["city"].Str, Risk = n["riskLevelDuringSignIn"].Str, RiskState = n["riskState"].Str,
                Code = n["status"]["errorCode"].Int, Reason = n["status"]["failureReason"].Str
            }).OrderByDescending(s => s.When).ToList();
            if (more && l.Count > 0) d.Error("Older sign-ins", "Only the newest " + l.Count.ToString("N0", CultureInfo.CurrentCulture) + " sign-ins were read, back to " + CloudText.Time(l[l.Count - 1].When) + ".");
            d.SignIns = l;
        }

        void ReadAudits()
        {
            bool more;
            List<AuditEvent> l = new List<AuditEvent>();
            foreach (JNode n in g.All("/auditLogs/directoryAudits?$filter=activityDateTime%20ge%20" + Since(CloudData.AuditDays), MaxAudits, out more))
            {
                AuditEvent e = new AuditEvent();
                e.When = n["activityDateTime"].Date ?? d.Collected; e.Activity = n["activityDisplayName"].Str ?? ""; e.Category = n["category"].Str ?? "";
                e.Success = (n["result"].Str ?? "success") == "success"; e.Reason = n["resultReason"].Str;
                JNode by = n["initiatedBy"];
                e.Who = Or(by["user"]["userPrincipalName"].Str, Or(by["user"]["displayName"].Str, Or(by["app"]["displayName"].Str, "Microsoft 365")));
                List<string> targets = new List<string>(), changes = new List<string>();
                foreach (JNode t in n["targetResources"].Items)
                {
                    string name = Or(t["userPrincipalName"].Str, t["displayName"].Str);
                    if (!string.IsNullOrEmpty(name) && !targets.Contains(name)) targets.Add(name);
                    foreach (JNode p in t["modifiedProperties"].Items)
                    {
                        string prop = p["displayName"].Str ?? "", now = Plain(p["newValue"].Str), old = Plain(p["oldValue"].Str);
                        if (prop.Length == 0 || prop.EndsWith("ID", StringComparison.Ordinal) || prop == "Role.TemplateId" || prop == "Role.WellKnownObjectName" || now.Length + old.Length == 0) continue;
                        changes.Add(prop == "Role.DisplayName" ? now + old : prop + ": " + (old.Length > 0 ? old + " > " : "") + (now.Length > 0 ? now : "(empty)"));
                    }
                }
                e.Target = string.Join(", ", targets.ToArray());
                e.Detail = string.Join("; ", changes.ToArray());
                l.Add(e);
            }
            l = l.OrderByDescending(e => e.When).ToList();
            if (more && l.Count > 0) d.Error("Older audit events", "Only the newest " + l.Count.ToString("N0", CultureInfo.CurrentCulture) + " events were read, back to " + CloudText.Time(l[l.Count - 1].When) + ".");
            d.Audits = l;
        }

        /// <summary>Audit values are JSON in a string ("\"Global Administrator\"" or "[true]"). Long ones, such as whole policies, are cut.</summary>
        static string Plain(string s)
        {
            s = (s ?? "").Replace("\\\"", "\"").Trim('[', ']', '"', ' ');
            return s.Length > 120 ? s.Substring(0, 120) + "..." : s;
        }

        List<Dictionary<string, string>> Usage(string name, int days)
        {
            return Csv.Read(g.Text("/reports/" + name + "(period='D" + days + "')")).Where(r => !Col(r, "Is Deleted").Equals("True", StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Adds what one report says about a person. The reports are read at the same time, so the shared list is locked.</summary>
        void Person(Dictionary<string, string> r, Action<UserActivity> fill)
        {
            string upn = CloudText.Shown(Col(r, "User Principal Name"));
            if (upn.Length == 0) return;
            lock (activity)
            {
                UserActivity a;
                if (!activity.TryGetValue(upn, out a)) activity[upn] = a = new UserActivity { Upn = upn };
                fill(a);
            }
        }

        static DateTime? Later(DateTime? a, DateTime? b) { return Latest(a, b); }

        void ReadServiceUse()
        {
            List<Dictionary<string, string>> rows = Usage("getOffice365ActiveUserDetail", CloudData.UnusedDays);
            string[] names = { "Exchange", "OneDrive", "SharePoint", "Teams" };
            Dictionary<string, ServiceUse> use = names.ToDictionary(n => n, n => new ServiceUse { Name = n });
            foreach (Dictionary<string, string> row in rows)
            {
                Dictionary<string, string> r = row;
                DateTime? end = JNode.ParseDate(Col(r, "Report Refresh Date"));
                foreach (string n in names)
                {
                    if (!Col(r, "Has " + n + " License").Equals("True", StringComparison.OrdinalIgnoreCase)) continue;
                    use[n].Licensed++;
                    DateTime? last = JNode.ParseDate(Col(r, n + " Last Activity Date"));
                    if (last.HasValue && last.Value > (end ?? d.Collected).AddDays(-CloudData.UsageDays)) use[n].Active++;
                }
                Person(r, delegate (UserActivity a)
                {
                    a.HasLicense = names.Any(n => Col(r, "Has " + n + " License").Equals("True", StringComparison.OrdinalIgnoreCase));
                    a.Exchange = Later(a.Exchange, JNode.ParseDate(Col(r, "Exchange Last Activity Date")));
                    a.OneDrive = Later(a.OneDrive, JNode.ParseDate(Col(r, "OneDrive Last Activity Date")));
                    a.SharePoint = Later(a.SharePoint, JNode.ParseDate(Col(r, "SharePoint Last Activity Date")));
                    a.Teams = Later(a.Teams, JNode.ParseDate(Col(r, "Teams Last Activity Date")));
                });
            }
            d.Services365 = names.Select(n => use[n]).ToList();
        }

        void ReadUsageDays()
        {
            d.UsageByDay = Usage("getOffice365ActiveUserCounts", CloudData.UsageDays).Where(r => JNode.ParseDate(Col(r, "Report Date")).HasValue).Select(r => new UsageDay
            {
                Date = JNode.ParseDate(Col(r, "Report Date")).Value, Exchange = Num(r, "Exchange"), OneDrive = Num(r, "OneDrive"), SharePoint = Num(r, "SharePoint"), Teams = Num(r, "Teams")
            }).OrderBy(x => x.Date).ToList();
        }

        void ReadMailUse()
        {
            foreach (Dictionary<string, string> row in Usage("getEmailActivityUserDetail", CloudData.UsageDays))
            {
                Dictionary<string, string> r = row;
                Person(r, delegate (UserActivity a) { a.Sent = Num(r, "Send Count"); a.Received = Num(r, "Receive Count"); a.Read = Num(r, "Read Count"); });
            }
        }

        void ReadTeamsUse()
        {
            foreach (Dictionary<string, string> row in Usage("getTeamsUserActivityUserDetail", CloudData.UsageDays))
            {
                Dictionary<string, string> r = row;
                Person(r, delegate (UserActivity a)
                {
                    a.Chats = Num(r, "Private Chat Message Count"); a.ChannelMessages = Num(r, "Team Chat Message Count"); a.Meetings = Num(r, "Meeting Count"); a.Calls = Num(r, "Call Count");
                });
            }
        }

        /// <summary>SharePoint and OneDrive reports have the same columns; the counts are added up.</summary>
        void ReadFileUse(string report)
        {
            foreach (Dictionary<string, string> row in Usage(report, CloudData.UsageDays))
            {
                Dictionary<string, string> r = row;
                Person(r, delegate (UserActivity a)
                {
                    a.Files += Num(r, "Viewed Or Edited File Count"); a.SharedInside += Num(r, "Shared Internally File Count"); a.SharedOutside += Num(r, "Shared Externally File Count");
                });
            }
        }

        void ReadMailDays()
        {
            d.MailByDay = Usage("getEmailActivityCounts", CloudData.UsageDays).Where(r => JNode.ParseDate(Col(r, "Report Date")).HasValue)
                .Select(r => new MailDay { Date = JNode.ParseDate(Col(r, "Report Date")).Value, Sent = Num(r, "Send"), Received = Num(r, "Receive") }).OrderBy(x => x.Date).ToList();
        }

        const string TraceApp = "8bd644d1-64a1-4d4b-ae52-2e0cbf64e373";

        void ReadTraces()
        {
            bool more;
            List<JNode> l;
            try
            {
                l = g.All("/admin/exchange/tracing/messageTraces?$filter=receivedDateTime%20ge%20" + Since(CloudData.MailDays) + "%20and%20receivedDateTime%20le%20" + Since(0) + "&$top=5000", MaxTraces, out more);
            }
            catch (GraphException ex)
            {
                if (ex.Status != 401 && ex.Message.IndexOf(TraceApp, StringComparison.OrdinalIgnoreCase) < 0) throw;
                d.Error("Message trace", "Microsoft's message trace app isn't switched on in this tenant. An administrator does this once in PowerShell: Connect-MgGraph -Scopes \"Application.ReadWrite.All\", then New-MgServicePrincipal -AppId " + TraceApp + ". It can take a few hours to work.");
                return;
            }
            if (more) d.Error("More messages", "Only " + l.Count.ToString("N0", CultureInfo.CurrentCulture) + " messages were read, so the counts under Email traffic are too low.");
            d.Traces = l.Select(n => new MailTrace { When = n["receivedDateTime"].Date ?? d.Collected, From = n["senderAddress"].Str ?? "", To = n["recipientAddress"].Str ?? "", Subject = n["subject"].Str ?? "", Status = n["status"].Str ?? "" })
                .OrderByDescending(t => t.When).ToList();
        }

        void ReadAlerts()
        {
            bool more;
            List<SecurityAlert> l = new List<SecurityAlert>();
            foreach (JNode n in g.All("/security/alerts_v2?$filter=createdDateTime%20ge%20" + Since(CloudData.AuditDays), MaxAlerts, out more))
            {
                string url = n["alertWebUrl"].Str;
                SecurityAlert a = new SecurityAlert
                {
                    Title = n["title"].Str ?? "", Severity = n["severity"].Str ?? "", Status = n["status"].Str ?? "", Source = n["serviceSource"].Str ?? "", Detail = n["description"].Str ?? "", Fix = CloudText.FromHtml(n["recommendedActions"].Str),
                    Created = n["createdDateTime"].Date, Last = n["lastActivityDateTime"].Date, Url = url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null
                };
                foreach (JNode e in n["evidence"].Items)
                {
                    string who = Or(e["userAccount"]["userPrincipalName"].Str, e["primaryAddress"].Str);
                    if (!string.IsNullOrEmpty(who) && !a.Users.Contains(who)) a.Users.Add(who);
                }
                l.Add(a);
            }
            if (more) d.Error("More security alerts", "Only " + l.Count.ToString("N0", CultureInfo.CurrentCulture) + " alerts were read.");
            d.Alerts = l.OrderByDescending(a => a.Created).ToList();
        }

        void JoinActivity(Dictionary<string, CloudUser> byUpn)
        {
            if (activity.Count > 0 || d.Services365 != null) d.Activity = activity.Values.OrderBy(a => a.Upn, StringComparer.OrdinalIgnoreCase).ToList();
            CloudUser u;
            if (byUpn != null && d.Activity != null) foreach (UserActivity a in d.Activity) if (byUpn.TryGetValue(a.Upn, out u)) u.Activity = a;
        }
    }

    // ================================================================ sign-in errors

    /// <summary>What the common Entra ID error codes mean and what an admin does about them.</summary>
    public static class SignInErrors
    {
        /// <summary>Not failures: the user was asked for something more (MFA, a new password, a choice) and that sign-in ended there.</summary>
        public static readonly HashSet<int> Interrupts = new HashSet<int> { 16000, 50055, 50058, 50072, 50074, 50076, 50078, 50079, 50097, 50125, 50129, 50140, 50158, 50199, 50203, 50207, 65001 };
        /// <summary>Codes that mean somebody typed or tried a wrong password.</summary>
        public static readonly HashSet<int> Password = new HashSet<int> { 50126, 50053 };

        static readonly Dictionary<int, string[]> Known = new Dictionary<int, string[]>
        {
            { 50126, new string[] { "Wrong user name or password", "Reset the password if the user forgot it. After a password change, update saved passwords in mail apps and phones." } },
            { 50053, new string[] { "Locked after too many wrong passwords, or a blocked IP address", "The lock ends by itself after a minute or more. Find the device with the old password, or the attacker, in the IP addresses below. Reset the password if it may be known." } },
            { 50057, new string[] { "The account is disabled", "Unblock the account in Entra ID, or enable it in Active Directory if it is synced." } },
            { 50055, new string[] { "The password has expired", "The user has to set a new password. Turn on password writeback if they can't do that from outside." } },
            { 50144, new string[] { "The Active Directory password has expired", "The user has to change the domain password, or reset it in Active Directory." } },
            { 50034, new string[] { "The user doesn't exist in this tenant", "Check the spelling of the sign-in name. Many different names from one address point to an attacker guessing." } },
            { 50020, new string[] { "An account from another organization isn't a guest here", "Invite the person as a guest, or let them sign in with an account of this tenant." } },
            { 50105, new string[] { "The user isn't assigned to the app", "Entra admin center > Enterprise apps > the app > Users and groups: add the user or a group." } },
            { 50072, new string[] { "MFA must be set up first", "The user has to register at https://aka.ms/mfasetup. Give a Temporary Access Pass if they can't." } },
            { 50079, new string[] { "MFA must be set up first", "The user has to register at https://aka.ms/mfasetup. Give a Temporary Access Pass if they can't." } },
            { 50074, new string[] { "MFA was asked for and not finished", "Ask the user whether the prompt arrived. Check their methods under Authentication methods." } },
            { 50076, new string[] { "MFA was asked for and not finished", "Ask the user whether the prompt arrived. Check their methods under Authentication methods." } },
            { 50078, new string[] { "MFA has to be repeated", "The earlier MFA is too old for the policy. The user signs in again." } },
            { 500121, new string[] { "MFA failed or was denied", "If the user didn't start the sign-in, somebody else knows the password: reset it now. Otherwise re-register the Authenticator app." } },
            { 53000, new string[] { "Blocked: the device isn't compliant", "Intune admin center > the device > Device compliance shows the setting that fails." } },
            { 53001, new string[] { "Blocked: the device isn't joined", "Conditional Access asks for a hybrid joined device. Check the join state with dsregcmd /status." } },
            { 53002, new string[] { "Blocked: the app isn't approved", "The user has to use an approved app, such as Outlook instead of the phone's own mail app." } },
            { 53003, new string[] { "Blocked by a Conditional Access policy", "Open the sign-in in Entra admin center > Sign-in logs > Conditional Access tab to see which policy, then change the policy or the user's device or location." } },
            { 53004, new string[] { "MFA registration was blocked as risky", "The user registers from a trusted place, or an admin creates a Temporary Access Pass." } },
            { 65001, new string[] { "The app has no consent", "An admin approves the app under Enterprise apps > the app > Permissions, or the user accepts the prompt." } },
            { 90094, new string[] { "The app needs an admin's approval", "Check the app, then approve it under Enterprise apps > the app > Permissions." } },
            { 700016, new string[] { "The app isn't known in this tenant", "The app uses a wrong application or tenant ID. Check its configuration." } },
            { 7000215, new string[] { "The app uses a wrong secret", "Put a valid client secret into the app's configuration." } },
            { 7000222, new string[] { "The app's secret has expired", "Create a new secret under App registrations > the app > Certificates & secrets." } },
            { 50173, new string[] { "The session was ended", "Usually after a password change. The user signs in again." } },
            { 50133, new string[] { "The session was ended", "Usually after a password change. The user signs in again." } },
            { 70043, new string[] { "The session has expired", "The sign-in frequency policy asks for a new sign-in. This is expected." } },
            { 80012, new string[] { "Outside the allowed logon hours", "Change the logon hours of the user in Active Directory." } },
            { 80014, new string[] { "Pass-through authentication took too long", "Check the authentication agents under Entra Connect, and their connection to a domain controller." } }
        };

        public static string Reason(SignIn s)
        {
            string[] k;
            if (s.Code == 0) return "Success";
            if (Known.TryGetValue(s.Code, out k)) return k[0];
            string r = (s.Reason ?? "").Trim();
            return r.Length == 0 || r == "Other." ? "Error " + s.Code : r.Length > 140 ? r.Substring(0, 140) + "..." : r;
        }

        public static string Fix(int code)
        {
            string[] k;
            return Known.TryGetValue(code, out k) ? k[1] : "Look up the code at https://login.microsoftonline.com/error?code=" + code;
        }
    }

    // ================================================================ checks

    public static partial class CloudChecks
    {
        /// <summary>An address that fails for this many people is trying passwords, unless many of them also get in from there (an office).</summary>
        public const int SprayUsers = 10;
        public const int GuessCount = 30, BulkRecipients = 1000, HeavySharing = 50;

        static readonly string[] SecurityActivities =
        {
            "Update conditional access policy", "Delete conditional access policy", "Disable Strong Authentication", "Update authorization policy", "Authentication Methods Policy Update",
            "Set domain authentication", "Set federation settings on domain"
        };

        public static bool GivesRole(AuditEvent e)
        {
            string a = e.Activity ?? "";
            // an activation in Privileged Identity Management is normal use of a role, not a new assignment
            if (!e.Success || e.Who == "MS-PIM") return false;
            return a == "Add member to role" || a == "Add eligible member to role" || a.StartsWith("Add member to role in PIM completed", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("Add eligible member to role in PIM completed", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ChangesSecurity(AuditEvent e) { return e.Success && SecurityActivities.Contains(e.Activity, StringComparer.OrdinalIgnoreCase); }
        public static bool GivesConsent(AuditEvent e) { return e.Success && (e.Activity ?? "").Equals("Consent to application", StringComparison.OrdinalIgnoreCase); }

        /// <summary>Addresses that tried passwords of many people, with the people they tried.</summary>
        public static List<KeyValuePair<string, List<string>>> Sprays(CloudData d)
        {
            List<KeyValuePair<string, List<string>>> l = new List<KeyValuePair<string, List<string>>>();
            if (d.SignIns == null) return l;
            foreach (IGrouping<string, SignIn> ip in d.SignIns.Where(x => x.Ip.Length > 0).GroupBy(x => x.Ip))
            {
                List<string> tried = ip.Where(x => SignInErrors.Password.Contains(x.Code) || x.Code == 50034).Select(x => x.Upn.ToLowerInvariant()).Distinct().ToList();
                int inside = ip.Where(x => x.Code == 0).Select(x => x.Upn.ToLowerInvariant()).Distinct().Count();
                if (tried.Count >= SprayUsers && inside * 5 <= tried.Count) l.Add(new KeyValuePair<string, List<string>>(ip.Key, tried));
            }
            return l.OrderByDescending(x => x.Value.Count).ToList();
        }

        static void ActivityChecks(CloudData d, Sink s)
        {
            if (d.SignIns != null) SignInChecks(d, s);
            if (d.Audits != null) AuditChecks(d, s);
            if (d.Traces != null) TraceChecks(d, s);
            if (d.Alerts != null)
            {
                List<SecurityAlert> open = d.Alerts.Where(a => a.Open && (a.Severity == "high" || a.Severity == "medium")).ToList();
                if (open.Count > 0)
                    s.Add("SEC-ALERTS", open.Any(a => a.Severity == "high") ? "Critical" : "High", Other, Count(open.Count, "Defender alert is", "Defender alerts are") + " still open", "Microsoft Defender raised them in the last " + CloudData.AuditDays + " days and nobody has closed them.",
                        Steps("Open Security alerts in AD Doctor and start with the high ones.", "In the Defender portal, follow the recommended actions of the alert.", "Set the alert to Resolved with a classification, so the list stays useful."),
                        open.OrderBy(a => a.Severity == "high" ? 0 : 1).Select(a => a.Title + " (" + a.Severity + ", " + CloudText.Date(a.Created) + ")"));
            }
            if (d.Activity == null) return;
            List<UserActivity> sharers = d.Activity.Where(a => a.SharedOutside >= HeavySharing).OrderByDescending(a => a.SharedOutside).ToList();
            if (sharers.Count > 0)
                s.Add("EXTERNAL-SHARING", "Low", SharePoint, Count(sharers.Count, "person", "people") + " shared " + HeavySharing + " or more files outside the organization", "That was within the last " + CloudData.UsageDays + " days. It can be normal for the job, or a sign that data is leaving.",
                    ToFix(d, Steps("Ask the person or the manager whether the sharing is expected.", "SharePoint admin center > Reports > Data access governance shows the sharing links per site.", "Limit sharing for sites that hold confidential files (Active sites > the site > Settings).")),
                    Who(d, sharers.Select(a => a.Upn + " (" + N((int)a.SharedOutside) + " files)")));
            if (d.Services365 == null || d.NamesHidden) return;
            List<CloudUser> unused = Unused(d);
            if (unused.Count > 0)
                s.Add("LICENSE-UNUSED", "Medium", Licenses, Count(unused.Count, "licensed user hasn't", "licensed users haven't") + " used any service for " + CloudData.UnusedDays + " days", "No mail, Teams, OneDrive or SharePoint activity. The licenses cost money and could go to somebody else.",
                    Steps("Confirm with the manager that the account isn't needed.", "If the mailbox must stay, convert it to a shared mailbox.", "Remove the licenses, then lower the number you buy at the next renewal."),
                    unused.Select(u => u.Upn + " (" + string.Join(", ", SkuList(d, u).ToArray()) + ")"));
        }

        /// <summary>Active accounts with a license and no activity in any service. New accounts get time to start.</summary>
        public static List<CloudUser> Unused(CloudData d)
        {
            if (d.Users == null || d.Services365 == null) return new List<CloudUser>();
            return d.Users.Where(u => u.Enabled && u.SkuIds.Count > 0 && u.Activity != null && u.Activity.HasLicense && u.Created < d.Collected.AddDays(-CloudData.UnusedDays)
                && Inactive(d, u.Activity.Last, CloudData.UnusedDays)).ToList();
        }

        static void SignInChecks(CloudData d, Sink s)
        {
            List<KeyValuePair<string, List<string>>> sprays = Sprays(d);
            if (sprays.Count > 0)
            {
                HashSet<string> from = new HashSet<string>(sprays.Select(x => x.Key));
                List<string> inside = d.SignIns.Where(x => x.Code == 0 && from.Contains(x.Ip)).Select(x => x.Upn).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                s.Add("SIGNIN-SPRAY", inside.Count > 0 ? "Critical" : "High", Entra, "Somebody is trying passwords on many accounts",
                    Count(sprays.Count, "address", "addresses") + " failed for " + SprayUsers + " or more people within " + CloudData.SignInDays + " days." + (inside.Count > 0 ? " It worked for: " + string.Join(", ", inside.Take(10).ToArray()) + "." : " Nobody got in from there."),
                    Steps(inside.Count > 0 ? "For each account that was signed in to: reset the password, revoke sessions, and check mailbox rules and MFA methods." : "Make sure MFA is required for everyone, so a guessed password isn't enough.",
                        "Conditional Access > Named locations: add the addresses, and block them with a policy.", "Entra admin center > Authentication methods > Password protection: ban the company name and other easy passwords."),
                    sprays.Select(x => x.Key + " (" + N(x.Value.Count) + " accounts tried)"));
            }
            HashSet<string> sprayed = new HashSet<string>(sprays.Select(x => x.Key));
            List<string> guessed = new List<string>();
            foreach (IGrouping<string, SignIn> u in d.SignIns.GroupBy(x => x.Upn, StringComparer.OrdinalIgnoreCase))
            {
                HashSet<string> own = new HashSet<string>(u.Where(x => x.Code == 0).Select(x => x.Ip));   // where the user does get in, a wrong password is a typo
                int n = u.Count(x => SignInErrors.Password.Contains(x.Code) && !own.Contains(x.Ip) && !sprayed.Contains(x.Ip));
                if (n >= GuessCount) guessed.Add(u.Key + " (" + N(n) + " times)");
            }
            if (guessed.Count > 0)
                s.Add("SIGNIN-GUESSED", "Medium", Entra, Count(guessed.Count, "account has", "accounts have") + " many wrong passwords from unknown addresses", "An attacker may be guessing, or an old device still uses an old password.",
                    Steps("Open the user in AD Doctor to see the addresses and countries.", "If they aren't the user's: check that MFA is set up, and change the password if it is weak or used elsewhere.", "If it is an old phone or mail app, remove the account from it."), guessed);

            List<string> legacy = d.SignIns.Where(x => x.Code == 0 && x.Legacy).GroupBy(x => x.Upn, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Key + " (" + string.Join(", ", x.Select(y => y.Client).Distinct().ToArray()) + ")").ToList();
            if (legacy.Count > 0)
                s.Add("SIGNIN-LEGACY", "High", Entra, Count(legacy.Count, "account signs", "accounts sign") + " in with a protocol that can't do MFA", "These sign-ins worked with a password only, whatever the MFA policies say.",
                    Steps("Find the device or program: often a printer, a script or an old mail app.", "Move it to modern authentication. Printers and apps can use SMTP relay or High Volume Email.", "Then block legacy authentication with Conditional Access."), legacy);

            List<SignIn> risky = d.SignIns.Where(x => x.Code == 0 && (x.Risk == "high" || x.Risk == "medium") && (x.RiskState == "atRisk" || x.RiskState == "confirmedCompromised")).ToList();
            if (risky.Count > 0)
                s.Add("SIGNIN-RISKY", risky.Any(x => x.Risk == "high") ? "Critical" : "High", Entra, Count(risky.Count, "risky sign-in", "risky sign-ins") + " got through", "Microsoft rated them as risky, and the sign-in still worked.",
                    Steps("Ask the user whether the place and time are right.", "If not: reset the password, revoke sessions, and check mailbox rules and MFA methods.", "With Entra ID P2, add a Conditional Access policy that asks for MFA on medium and high sign-in risk."),
                    risky.Select(x => x.Upn + " (" + x.Place + ", " + CloudText.Time(x.When) + ")"));
        }

        static void AuditChecks(CloudData d, Sink s)
        {
            Func<AuditEvent, string> text = e => (e.Target.Length > 0 ? e.Target : e.Activity) + " (by " + e.Who + ", " + CloudText.Date(e.When) + ")";
            List<AuditEvent> roles = d.Audits.Where(GivesRole).ToList();
            if (roles.Count > 0)
                s.Add("ROLE-GRANTED", "Medium", Entra, Count(roles.Count, "admin role was", "admin roles were") + " given out in the last " + CloudData.AuditDays + " days", "An attacker who gets in gives themselves a role to stay. Each of these should have a known reason.",
                    "Check each one with the person who gave it. Remove what isn't needed under Entra admin center > Roles and admins. If nobody knows about it, block both accounts and treat it as an incident.",
                    roles.Select(e => e.Target + (e.Detail.Length > 0 ? ": " + e.Detail : "") + " (by " + e.Who + ", " + CloudText.Date(e.When) + ")"));
            List<AuditEvent> sec = d.Audits.Where(ChangesSecurity).ToList();
            if (sec.Count > 0)
                s.Add("SECURITY-CHANGED", sec.Any(e => e.Activity.IndexOf("federation", StringComparison.OrdinalIgnoreCase) >= 0 || e.Activity.StartsWith("Set domain", StringComparison.OrdinalIgnoreCase)) ? "High" : "Medium", Entra,
                    Count(sec.Count, "sign-in or security setting was", "sign-in or security settings were") + " changed in the last " + CloudData.AuditDays + " days", "This covers Conditional Access, MFA, authentication methods, consent rules and domain federation. A wrong or hostile change here weakens the whole tenant.",
                    "Open Audit log in AD Doctor and filter for Security settings to see the old and new values. Undo what wasn't planned.", sec.Select(e => e.Activity + ": " + text(e)));
            List<AuditEvent> consent = d.Audits.Where(GivesConsent).ToList();
            if (consent.Count > 0)
                s.Add("CONSENT-GIVEN", "Low", Entra, Count(consent.Count, "app was", "apps were") + " given access in the last " + CloudData.AuditDays + " days", "Consent phishing tricks users into approving a hostile app.",
                    "Check that each app is known. If not: Entra admin center > Enterprise apps > the app > Properties > set \"Enabled for users to sign in\" to No, then revoke its permissions.", consent.Select(text));
        }

        static void TraceChecks(CloudData d, Sink s)
        {
            int failed = d.Traces.Count(t => t.Status == "failed");
            if (failed >= 20 && failed * 20 >= d.Traces.Count)
                s.Add("MAIL-FAILED", "Medium", Exchange, Math.Round(100.0 * failed / d.Traces.Count).ToString("0", CultureInfo.CurrentCulture) + "% of the mail couldn't be delivered", N(failed) + " messages failed within " + CloudData.MailDays + " days.",
                    Steps("Open Email traffic in AD Doctor to see the senders and recipients.", "Exchange admin center > Mail flow > Message trace: open one failed message to read the error.", "Usual causes: misspelled or old addresses, a full mailbox, a block at the other side, or missing SPF, DKIM or DMARC."),
                    d.Traces.Where(t => t.Status == "failed").GroupBy(t => t.From, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).Select(x => x.Key + " (" + N(x.Count()) + ")"));
            if (d.OwnDomains == null) return;
            List<string> bulk = d.Traces.Where(t => d.IsOwn(t.From) && !d.IsOwn(t.To)).GroupBy(t => t.From.ToLowerInvariant() + "|" + t.When.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Where(x => x.Count() >= BulkRecipients).OrderByDescending(x => x.Count()).Select(x => x.First().From + " (" + N(x.Count()) + " on " + CloudText.Date(x.First().When) + ")").ToList();
            if (bulk.Count > 0)
                s.Add("MAIL-BULK", "High", Exchange, "Mailboxes sent mail to over " + N(BulkRecipients) + " outside recipients in a day", "This is either a newsletter from a normal mailbox, or a taken-over account that sends spam. Microsoft blocks such senders, and the domain can end up on block lists.",
                    Steps("Ask the owner. If it wasn't them: reset the password, revoke sessions and delete unknown inbox rules.", "Microsoft Defender portal > Restricted entities: unblock the sender afterwards.", "Send newsletters through a mailing service or Azure Communication Services."), bulk);
        }

        /// <summary>The user keeps failing with the same error since the last sign-in that worked.</summary>
        static void UserSignIns(CloudData d, CloudUser u, Sink s)
        {
            if (d.SignIns == null || !u.Enabled) return;
            List<SignIn> since = SignInsOf(d, u).TakeWhile(x => x.Code != 0).ToList();
            IGrouping<int, SignIn> worst = since.Where(x => x.Code != 50058 && x.Code != 50140).GroupBy(x => x.Code).OrderByDescending(x => x.Count()).FirstOrDefault();
            if (worst == null || worst.Count() < 3) return;
            SignIn last = worst.First();
            s.Add("U-SIGNIN", "High", Entra, "Sign-in keeps failing: " + SignInErrors.Reason(last), N(worst.Count()) + " times since the last sign-in that worked, most recently on " + CloudText.Time(last.When) + " in " + last.App + ", from " + last.Place + " (" + last.Ip + "). Error " + last.Code + "." +
                (SignInErrors.Password.Contains(last.Code) ? " If that isn't the user, somebody is guessing the password." : ""), SignInErrors.Fix(last.Code), null);
        }

        public static List<SignIn> SignInsOf(CloudData d, CloudUser u)
        {
            return d.SignIns == null ? new List<SignIn>() : d.SignIns.Where(x => x.UserId == u.Id || x.Upn.Equals(u.Upn, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }
}
