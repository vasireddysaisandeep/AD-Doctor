using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ADDoctor.Cloud
{
    using ADDoctor.DomainAudit;   // in here, so Finding is the check result and not ADDoctor.Finding

    /// <summary>
    /// The Microsoft 365 checks. Each one only runs on data that was read: a part that failed is listed under "Not collected",
    /// never reported as a pass or a problem. Every finding says what is wrong, why it matters and the steps to fix it.
    /// </summary>
    public static partial class CloudChecks
    {
        public const string Entra = "Entra ID", Exchange = "Exchange", SharePoint = "SharePoint", OneDrive = "OneDrive", Teams = "Teams", Intune = "Intune", Licenses = "Licenses", Other = "Other";
        public const int StaleDays = 90, InactiveSiteDays = 180, DeviceSyncDays = 30, ExpiryWarnDays = 30;

        static readonly string[] Order = { "Critical", "High", "Medium", "Low" };

        /// <summary>Adds findings of one area; the area decides which admin center the card's button opens.</summary>
        class Sink
        {
            public readonly List<Finding> List = new List<Finding>();
            public void Add(string id, string severity, string area, string title, string detail, string fix, IEnumerable<string> affected)
            {
                Finding f = new Finding { Id = "M365-" + id, Severity = severity, Category = area, Title = title, Detail = detail, Recommendation = fix };
                if (affected != null) f.Affected = affected.Where(x => !string.IsNullOrEmpty(x)).Take(50).ToList();
                f.Link = Portal(area);
                f.LinkText = f.Link == null ? null : "Open " + PortalName(area);
                List.Add(f);
            }
        }

        public static string Portal(string area)
        {
            switch (area)
            {
                case Entra: return "https://entra.microsoft.com";
                case Exchange: return "https://admin.exchange.microsoft.com";
                case SharePoint: case OneDrive: return "https://admin.microsoft.com/sharepoint";
                case Teams: return "https://admin.teams.microsoft.com";
                case Intune: return "https://intune.microsoft.com";
                case Other: return "https://security.microsoft.com";
                default: return "https://admin.microsoft.com";
            }
        }

        static string PortalName(string area)
        {
            switch (area)
            {
                case Entra: return "Entra admin center";
                case Exchange: return "Exchange admin center";
                case SharePoint: case OneDrive: return "SharePoint admin center";
                case Teams: return "Teams admin center";
                case Intune: return "Intune admin center";
                case Other: return "Defender portal";
                default: return "Microsoft 365 admin center";
            }
        }

        /// <summary>Secure Score names the service in several ways ("EXO", "MDO", "Exchange Online"); this maps it to an area.</summary>
        public static string AreaOf(string service)
        {
            string s = (service ?? "").ToUpperInvariant();
            if (s.Contains("EXO") || s.Contains("EXCHANGE") || s.Contains("MDO") || s.Contains("OFFICE 365")) return Exchange;
            if (s.Contains("TEAMS") || s.Contains("SKYPE")) return Teams;
            if (s.Contains("ONEDRIVE")) return OneDrive;
            if (s.Contains("SPO") || s.Contains("SHAREPOINT")) return SharePoint;
            if (s.Contains("INTUNE")) return Intune;
            if (s.Contains("AAD") || s.Contains("AZUREAD") || s.Contains("AZURE AD") || s.Contains("ENTRA")) return Entra;
            return Other;
        }

        static string Steps(params string[] steps)
        {
            string s = "";
            for (int i = 0; i < steps.Length; i++) s += (i > 0 ? "\n" : "") + (i + 1) + ". " + steps[i];
            return s;
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }
        static string Count(int n, string one, string many) { return N(n) + " " + (n == 1 ? one : many); }

        public static List<Finding> Run(CloudData d)
        {
            Sink s = new Sink();
            SignInRules(d, s);
            Accounts(d, s);
            Apps(d, s);
            LicenseChecks(d, s);
            Mail(d, s);
            SharePointChecks(d, s);
            OneDriveChecks(d, s);
            TeamChecks(d, s);
            IntuneChecks(d, s);
            ActivityChecks(d, s);
            PatternChecks(d, s);
            MailboxAccessChecks(d, s);
            SiteAccessChecks(d, s);
            return s.List.OrderBy(f => Array.IndexOf(Order, f.Severity)).ToList();   // stable: areas stay in order
        }

        // ------------------------------------------------------------ Entra ID: sign-in rules and tenant settings

        static void SignInRules(CloudData d, Sink s)
        {
            if (d.SecurityDefaults == false && d.Policies != null)
            {
                List<CaPolicy> on = d.Policies.Where(p => p.On).ToList();
                bool everyone = on.Any(p => p.RequiresMfa && p.AllUsers && p.AllApps && !p.Conditional);
                bool some = on.Any(p => p.RequiresMfa);
                string fix = d.HasP1
                    ? Steps("Make sure at least one emergency access account exists and is excluded, so a mistake can't lock everyone out.",
                        "Entra admin center > Conditional Access > Policies > New policy from template > \"Require multifactor authentication for all users\".",
                        "Create it as Report-only, check the sign-in logs for a few days, then switch it On.")
                    : Steps("Entra admin center > Overview > Properties > Manage security defaults.",
                        "Set it to Enabled. It is free, asks everyone to register for MFA and blocks legacy sign-in.",
                        "Tell users first: they are asked to set up Microsoft Authenticator at their next sign-in.");
                if (!everyone)
                    s.Add("MFA-POLICY", some ? "High" : "Critical", Entra, some ? "MFA isn't required for everyone" : "Nothing in the tenant requires MFA",
                        (some ? "Some Conditional Access policies ask for MFA, but none covers all users in all apps." : "Security defaults are off and no active Conditional Access policy asks for MFA.") +
                        " A stolen password is then enough to sign in. MFA switched on per user in the old portal can't be read here.", fix, null);
                if (!on.Any(p => p.Blocks && p.LegacyOnly && p.AllUsers && p.AllApps))
                    s.Add("LEGACY-AUTH", "Medium", Entra, "Legacy authentication isn't blocked",
                        "No active Conditional Access policy blocks old sign-in protocols for all users. They can't do MFA, so attackers use them to try passwords.",
                        d.HasP1 ? Steps("Entra admin center > Sign-in logs: filter Client app by the legacy clients to see who still uses them (often printers and old mail apps).",
                            "Move those to modern authentication.", "Conditional Access > Policies > New policy from template > \"Block legacy authentication\", and switch it On.")
                        : "Turn on security defaults (Entra admin center > Overview > Properties). They block legacy authentication.", null);
                List<CaPolicy> report = d.Policies.Where(p => p.State == "enabledForReportingButNotEnforced").ToList();
                if (report.Count > 0)
                    s.Add("CA-REPORT-ONLY", "Low", Entra, Count(report.Count, "Conditional Access policy is", "Conditional Access policies are") + " in report-only mode",
                        "Report-only policies log what they would do, but protect nothing.", "Check their effect under Conditional Access > Insights and reporting, then switch each one On or delete it.", report.Select(p => p.Name));
            }

            if (d.Authorization != null && !d.Authorization.IsNull)
            {
                JNode a = d.Authorization, role = a["defaultUserRolePermissions"];
                if (role["permissionGrantPoliciesAssigned"].Strings.Any(x => x.EndsWith("microsoft-user-default-legacy", StringComparison.OrdinalIgnoreCase)))
                    s.Add("USER-CONSENT", "Medium", Entra, "Users can give any app access to their data",
                        "Users can approve permissions such as reading their mailbox for any app. Consent phishing uses this to get in without a password.",
                        Steps("Entra admin center > Enterprise apps > Consent and permissions > User consent settings.",
                            "Choose \"Allow user consent for apps from verified publishers, for selected permissions\" or \"Do not allow user consent\".",
                            "Under Admin consent settings, turn on requests, so users can ask for an app they need."), null);
                if (a["guestUserRoleId"].Str == "a0b1b346-4d3e-4e8b-98f8-753987be4970")
                    s.Add("GUEST-ACCESS", "High", Entra, "Guests can see as much as employees", "Guests have the same directory access as members, so any guest can list all users and groups.",
                        "Entra admin center > External Identities > External collaboration settings > Guest user access: choose \"limited access\" or \"restricted to their own directory objects\".", null);
                if (a["allowInvitesFrom"].Str == "everyone")
                    s.Add("GUEST-INVITES", "Low", Entra, "Anyone can invite guests, including guests", "Guest invitations aren't limited, so outsiders can bring in more outsiders.",
                        "Entra admin center > External Identities > External collaboration settings > Guest invite settings: limit invitations to members, or to admins and the Guest Inviter role.", null);
                if (role["allowedToCreateApps"].Bool == true)
                    s.Add("USER-APPS", "Low", Entra, "Every user can register applications", "Apps registered by users are often forgotten, and their secrets can be used to sign in.",
                        "Entra admin center > Users > User settings: set \"Users can register applications\" to No. Give the Application Developer role to those who need it.", null);
            }

            if (d.Synced && d.LastSync.HasValue)
            {
                double h = (d.Collected - d.LastSync.Value).TotalHours;
                if (h > 3)
                    s.Add("SYNC-STALE", h > 24 ? "Critical" : "High", Entra, "Directory sync hasn't run for " + (h >= 48 ? N((int)(h / 24)) + " days" : N((int)h) + " hours"),
                        "It normally runs every 30 minutes. Until it does, new accounts, disabled accounts and group changes in Active Directory don't reach Microsoft 365.",
                        Steps("On the Microsoft Entra Connect server, check that the \"Microsoft Azure AD Sync\" service is running. With Cloud Sync, check the agent in Entra admin center > Entra Connect > Cloud Sync.",
                            "Open Synchronization Service Manager and look at the last run for errors.",
                            "In PowerShell, run Get-ADSyncScheduler and check that SyncCycleEnabled is True and StagingModeEnabled is False.",
                            "Start a run with Start-ADSyncSyncCycle -PolicyType Delta."), null);
            }
        }

        // ------------------------------------------------------------ Entra ID: accounts

        static bool Stale(CloudData d, CloudUser u)
        {
            DateTime? last = u.LastSignIn ?? u.Created;   // never signed in: counts from creation
            return last.HasValue && (d.Collected - last.Value).TotalDays > StaleDays;
        }

        static string WithSignIn(CloudUser u) { return u.Upn + " (" + (u.LastSignIn.HasValue ? "last " + CloudText.Date(u.LastSignIn) : "never signed in") + ")"; }

        static bool Risky(CloudUser u) { return u.RiskState == "atRisk" || u.RiskState == "confirmedCompromised"; }

        static void Accounts(CloudData d, Sink s)
        {
            if (d.Users == null) return;
            List<CloudUser> on = d.Users.Where(u => u.Enabled).ToList();

            List<CloudUser> risky = on.Where(Risky).ToList();
            if (risky.Count > 0)
                s.Add("RISKY-USERS", risky.Any(u => u.RiskLevel == "high" || u.RiskState == "confirmedCompromised") ? "Critical" : "High", Entra,
                    Count(risky.Count, "account is", "accounts are") + " marked as at risk", "Microsoft found signs that these accounts are compromised, such as leaked passwords or impossible travel.",
                    Steps("Entra admin center > ID Protection > Risky users: open each user and look at the detections.",
                        "If it wasn't the user: reset the password, revoke sessions, and check mailbox rules and MFA methods.", "Mark the user as compromised or dismiss the risk, so the list stays useful."),
                    risky.Select(u => u.Upn + (u.RiskLevel == null || u.RiskLevel == "hidden" ? "" : " (" + u.RiskLevel + ")")));

            HashSet<string> admins = new HashSet<string>();
            if (d.Roles != null)
            {
                foreach (CloudRole r in d.Roles.Where(x => x.Privileged)) admins.UnionWith(r.UserIds);
                List<CloudUser> ga = on.Where(u => d.Roles.Any(r => r.GlobalAdmin && r.UserIds.Contains(u.Id))).ToList();
                if (ga.Count == 1)
                    s.Add("GA-ONE", "High", Entra, "Only one Global Administrator", "If this person loses access, nobody can manage the tenant.",
                        "Create a cloud-only emergency access account with the Global Administrator role, protect it with a FIDO2 key, and store it safely. Exclude it from Conditional Access and alert on its sign-ins.", ga.Select(u => u.Upn));
                else if (ga.Count >= 5)
                    s.Add("GA-MANY", ga.Count >= 10 ? "High" : "Medium", Entra, N(ga.Count) + " Global Administrators", "Microsoft recommends fewer than five. Each one can take over the whole tenant.",
                        Steps("For each person, find what they really do, and give the matching role instead (for example Exchange, User or Helpdesk Administrator).",
                            "Entra admin center > Roles and admins > Global Administrator: remove the assignment.", "With Entra ID P2, make the rest eligible in Privileged Identity Management instead of permanent."), ga.Select(u => u.Upn));

                List<CloudUser> synced = on.Where(u => u.Synced && admins.Contains(u.Id)).ToList();
                if (synced.Count > 0)
                    s.Add("ADMIN-SYNCED", "High", Entra, Count(synced.Count, "cloud admin is", "cloud admins are") + " synced from Active Directory",
                        "Whoever takes over the on-premises domain can reset these passwords and take over Microsoft 365 too.",
                        "Give each person a separate cloud-only admin account (name@tenant.onmicrosoft.com), move the roles to it, and remove them from the synced account.", synced.Select(u => u.Upn + " (" + string.Join(", ", u.Roles.ToArray()) + ")"));
                if (d.SignInsRead)
                {
                    List<CloudUser> idle = on.Where(u => admins.Contains(u.Id) && Stale(d, u)).ToList();
                    if (idle.Count > 0)
                        s.Add("ADMIN-STALE", "Medium", Entra, Count(idle.Count, "admin hasn't", "admins haven't") + " signed in for " + StaleDays + " days", "Unused admin accounts are a target nobody watches.",
                            "Remove the admin roles and disable the account. Keep emergency access accounts, and test them on a schedule.", idle.Select(WithSignIn));
                }
            }

            List<CloudUser> noMfaAdmin = on.Where(u => u.MfaCapable == false && admins.Contains(u.Id)).ToList();
            if (noMfaAdmin.Count > 0)
                s.Add("ADMIN-NO-MFA", "Critical", Entra, Count(noMfaAdmin.Count, "admin has", "admins have") + " no MFA method", "These accounts hold admin roles and are protected by a password only.",
                    Steps("Ask each admin to register at https://aka.ms/mfasetup today, best with Microsoft Authenticator or a FIDO2 security key.", "Require MFA for admin roles with Conditional Access or security defaults.",
                        "Check Entra admin center > Authentication methods > User registration details."), noMfaAdmin.Select(u => u.Upn));
            List<CloudUser> noMfa = on.Where(u => u.MfaCapable == false && !u.Guest && !admins.Contains(u.Id)).ToList();
            if (noMfa.Count > 0)
            {
                int members = Math.Max(1, on.Count(u => !u.Guest && u.MfaCapable.HasValue));
                s.Add("USER-NO-MFA", noMfa.Count * 4 > members ? "High" : "Medium", Entra, Count(noMfa.Count, "user has", "users have") + " no MFA method", N(100 * noMfa.Count / members) + "% of the active members haven't registered a method that MFA can use.",
                    Steps("Entra admin center > Authentication methods > Registration campaign: turn it on, so users are asked to set up Microsoft Authenticator at sign-in.",
                        "For new or locked-out users, create a Temporary Access Pass so they can register.", "Service accounts: replace them with app registrations or managed identities."), noMfa.Select(u => u.Upn));
            }

            if (d.SignInsRead)
            {
                List<CloudUser> stale = on.Where(u => !u.Guest && !u.Shared && !admins.Contains(u.Id) && Stale(d, u)).ToList();
                if (stale.Count > 0)
                    s.Add("USER-STALE", "Medium", Entra, Count(stale.Count, "active user hasn't", "active users haven't") + " signed in for " + StaleDays + " days",
                        "Unused accounts are easy targets, and their licenses cost money.", Steps("Confirm with the manager or HR that the account isn't needed.", "Block sign-in (for synced users, disable the account in Active Directory).",
                            "Convert the mailbox to shared if it must be kept, then remove the licenses."), stale.OrderBy(u => u.LastSignIn ?? DateTime.MinValue).Select(WithSignIn));
                List<CloudUser> guests = on.Where(u => u.Guest && Stale(d, u)).ToList();
                if (guests.Count > 0)
                    s.Add("GUEST-STALE", "Low", Entra, Count(guests.Count, "guest hasn't", "guests haven't") + " signed in for " + StaleDays + " days", "Guests keep access to teams, sites and files until someone removes them.",
                        "Remove guests that are no longer needed (Entra admin center > Users, filter User type = Guest). With Entra ID Governance, set up a recurring access review.", guests.Select(WithSignIn));
            }

            List<CloudUser> sync = d.Users.Where(u => u.SyncErrors.Count > 0).ToList();
            if (sync.Count > 0)
                s.Add("SYNC-ERRORS", "High", Entra, Count(sync.Count, "user has", "users have") + " directory sync errors", "Part of these accounts isn't synced, usually because another object already uses the same UPN or email address.",
                    Steps("Entra admin center > Entra Connect > Connect Health > Sync errors shows the object that conflicts.", "Remove the duplicate UPN or proxyAddresses value from the wrong object in Active Directory (IdFix finds them all).",
                        "Run Start-ADSyncSyncCycle -PolicyType Delta and check again."), sync.Select(u => u.Upn + " (" + u.SyncErrors[0] + ")"));
        }

        // ------------------------------------------------------------ Entra ID: applications

        static readonly HashSet<string> PowerfulScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Mail.Read", "Mail.ReadWrite", "Mail.Send", "MailboxSettings.ReadWrite", "EWS.AccessAsUser.All", "IMAP.AccessAsUser.All", "Files.Read.All", "Files.ReadWrite.All",
            "Sites.Read.All", "Sites.ReadWrite.All", "Sites.FullControl.All", "User.ReadWrite.All", "Group.ReadWrite.All", "Directory.ReadWrite.All", "Directory.AccessAsUser.All",
            "RoleManagement.ReadWrite.Directory", "Application.ReadWrite.All"
        };

        public static bool Powerful(AppGrant g) { return PowerfulScopes.Contains(g.Scope ?? ""); }

        static void Apps(CloudData d, Sink s)
        {
            if (d.Apps != null)
            {
                List<CloudApp> soon = d.Apps.Where(a => a.LastExpiry > d.Collected && (a.LastExpiry.Value - d.Collected).TotalDays <= ExpiryWarnDays).OrderBy(a => a.LastExpiry).ToList();
                if (soon.Count > 0)
                    s.Add("APP-EXPIRING", "High", Entra, Count(soon.Count, "app loses its", "apps lose their") + " last secret or certificate within " + ExpiryWarnDays + " days", "When it expires, the app can't sign in and whatever depends on it stops.",
                        Steps("Entra admin center > App registrations > All applications > the app > Certificates & secrets.", "Add a new certificate or secret, and put it into the app's configuration.",
                            "Test the app, then delete the old one."), soon.Select(a => a.Name + " (" + CloudText.Date(a.LastExpiry) + ")"));
                List<CloudApp> gone = d.Apps.Where(a => a.LastExpiry <= d.Collected).OrderByDescending(a => a.LastExpiry).ToList();
                if (gone.Count > 0)
                    s.Add("APP-EXPIRED", "Medium", Entra, Count(gone.Count, "app has", "apps have") + " only expired secrets or certificates", "These apps can't sign in with their own credentials. Either something is broken, or the app is no longer used.",
                        "Ask the owner. If the app is in use, add a new certificate or secret under App registrations > the app > Certificates & secrets. If not, delete the registration.", gone.Select(a => a.Name + " (" + CloudText.Date(a.LastExpiry) + ")"));
            }
            if (d.Grants != null)
            {
                List<string> powerful = d.Grants.Where(Powerful).GroupBy(g => g.App).Select(g => g.Key + " (" + string.Join(", ", g.Select(x => x.Scope).ToArray()) + ")").ToList();
                if (powerful.Count > 0)
                    s.Add("APP-GRANTS", "Medium", Entra, Count(powerful.Count, "outside or custom app", "outside or custom apps") + " can reach mail, files or the directory",
                        "These apps act with the rights of the users who approved them. An app nobody recognises may come from consent phishing.",
                        Steps("Entra admin center > Enterprise apps > the app > Permissions: check who approved it and what it can do.", "If nobody knows it: Properties > set \"Enabled for users to sign in\" to No, and revoke its permissions.",
                            "Limit user consent, so new apps need an admin's approval."), powerful);
            }
        }

        // ------------------------------------------------------------ licenses

        static void LicenseChecks(CloudData d, Sink s)
        {
            if (d.Skus != null)
            {
                List<CloudSku> ending = d.Skus.Where(k => k.Used > 0 && (k.Warning > 0 || k.Suspended > 0 && k.Enabled == 0)).ToList();
                if (ending.Count > 0)
                    s.Add("SKU-ENDING", "High", Licenses, Count(ending.Count, "subscription in use has", "subscriptions in use have") + " expired", "Users keep access only during the grace period. After that they lose the service, and later their data.",
                        "Microsoft 365 admin center > Billing > Your products: renew or reactivate the subscription, or move the users to another license first.", ending.Select(k => k.Name + " (" + N(k.Used) + " assigned)"));
                List<CloudSku> full = d.Skus.Where(k => k.Enabled > 0 && k.Used >= k.Enabled).ToList();
                if (full.Count > 0)
                    s.Add("SKU-FULL", full.Any(k => k.Used > k.Enabled) ? "High" : "Low", Licenses, Count(full.Count, "license is", "licenses are") + " fully used", "A new user can't get this license, and group-based assignment fails without a message to the user.",
                        "Remove the license from disabled or inactive users, or buy more under Billing > Your products.", full.Select(k => k.Name + " (" + N(k.Used) + " of " + N(k.Enabled) + ")"));
            }
            if (d.Users == null) return;
            List<CloudUser> errors = d.Users.Where(u => u.LicenseErrors.Count > 0).ToList();
            if (errors.Count > 0)
                s.Add("LICENSE-ERRORS", "High", Licenses, Count(errors.Count, "user has", "users have") + " a license that couldn't be assigned", "Group-based licensing failed for these users, so they are missing apps or services.",
                    Steps("Microsoft 365 admin center > Billing > Licenses shows the errors per product.", LicenseFix("CountViolation") + " (CountViolation)", LicenseFix("MutuallyExclusiveViolation") + " (MutuallyExclusiveViolation)",
                        LicenseFix("ProhibitedInUsageLocationViolation") + " (ProhibitedInUsageLocationViolation)", "Then open the user's Licenses page and choose Reprocess."), errors.Select(u => u.Upn + " (" + u.LicenseErrors[0] + ")"));
            List<CloudUser> wasted = d.Users.Where(u => !u.Enabled && !u.Shared && u.SkuIds.Count > 0).ToList();
            if (wasted.Count > 0)
                s.Add("LICENSE-DISABLED", "Low", Licenses, Count(wasted.Count, "disabled user still has", "disabled users still have") + " licenses", "Paid licenses may be going to accounts nobody can use.",
                    "If the mailbox must stay, convert it to a shared mailbox first (no license needed up to 50 GB without archive or litigation hold). Then remove the licenses.",
                    wasted.Select(u => u.Upn + " (" + string.Join(", ", SkuList(d, u).ToArray()) + ")"));
        }

        static string LicenseFix(string error)
        {
            switch (error)
            {
                case "CountViolation": return "There are no free licenses: free some up or buy more.";
                case "MutuallyExclusiveViolation": return "Two assigned licenses contain the same service: remove one, or turn the duplicate service off in one of them.";
                case "DependencyViolation": return "A service in the license needs another one that is missing: turn that service on as well.";
                case "ProhibitedInUsageLocationViolation": return "A service isn't available where the user is, or no usage location is set: set the right usage location in the user's properties.";
                default: return "Open the user's Licenses page to see the reason, fix it and choose Reprocess.";
            }
        }

        public static List<string> SkuList(CloudData d, CloudUser u)
        {
            return u.SkuIds.Select(id => { CloudSku k = d.Skus == null ? null : d.Skus.FirstOrDefault(x => x.Id == id); return k == null ? id : k.Name; }).ToList();
        }

        // ------------------------------------------------------------ Exchange

        static void Mail(CloudData d, Sink s)
        {
            if (d.Mailboxes != null)
            {
                List<Mailbox> full = d.Mailboxes.Where(MailboxFull).OrderByDescending(m => m.Used).ToList();
                if (full.Count > 0)
                    s.Add("MAILBOX-FULL", "High", Exchange, Count(full.Count, "mailbox is", "mailboxes are") + " full", "These mailboxes have passed the size where sending stops, or where new mail is refused as well.",
                        ToFix(d, MailboxFix), Who(d, full.Select(BoxText)));
                List<Mailbox> near = d.Mailboxes.Where(m => !MailboxFull(m) && MailboxNear(m)).OrderByDescending(m => CloudText.Percent(m.Used, m.StopSendAt)).ToList();
                if (near.Count > 0)
                    s.Add("MAILBOX-NEAR", "Medium", Exchange, Count(near.Count, "mailbox is", "mailboxes are") + " almost full", "They have passed the warning size and will soon stop sending mail.", ToFix(d, MailboxFix), Who(d, near.Select(BoxText)));
            }
            if (d.Domains == null) return;
            List<MailDomain> read = d.Domains.Where(m => m.Checked).ToList();
            Action<string, string, string, string, string, Func<MailDomain, bool>> dom = delegate (string id, string sev, string title, string detail, string fix, Func<MailDomain, bool> test)
            {
                List<string> hit = read.Where(test).Select(m => m.Name).ToList();
                if (hit.Count > 0) s.Add(id, sev, Exchange, title, detail, fix, hit);
            };
            dom("SPF-NONE", "High", "No SPF record", "Receivers can't tell which servers may send mail for the domain, so forged mail gets through and real mail may land in junk.",
                "At the DNS provider, add a TXT record for the domain: v=spf1 include:spf.protection.outlook.com -all\nAdd an include for every other service that sends as the domain (newsletters, invoicing) before -all.", m => m.SpfCount == 0);
            dom("SPF-MULTIPLE", "High", "More than one SPF record", "Only one is allowed. With two, SPF fails for all mail from the domain.", "Merge them into one TXT record that contains every include, and delete the rest.", m => m.SpfCount > 1);
            dom("SPF-WEAK", "High", "SPF allows every server", "The record ends in +all, so anyone can send as this domain.", "Change the end of the SPF record to -all (or ~all while testing).",
                m => m.SpfCount == 1 && Regex.IsMatch(m.Spf, @"(\s|^)\+?all\s*$", RegexOptions.IgnoreCase));
            dom("DKIM-NONE", "Medium", "DKIM isn't set up", "Mail from the domain isn't signed with the domain's own key, so DMARC can fail when mail is forwarded.",
                Steps("Microsoft Defender portal (security.microsoft.com) > Email & collaboration > Policies & rules > Threat policies > Email authentication settings > DKIM.", "Select the domain and copy the two CNAME records.",
                    "Add selector1._domainkey and selector2._domainkey at the DNS provider, wait, then turn on signing."), m => m.UsesMicrosoft && !m.Dkim);
            dom("DMARC-NONE", "High", "No DMARC record", "Receivers aren't told what to do with forged mail, and nobody gets reports about it. Large mail providers also expect DMARC from bulk senders.",
                Steps("Add a TXT record _dmarc.<domain>: v=DMARC1; p=none; rua=mailto:<a mailbox you read>", "Read the reports for a few weeks and fix real senders that fail.", "Raise the policy to p=quarantine, then p=reject."), m => m.Dmarc == null);
            dom("DMARC-NOTENFORCED", "Medium", "DMARC only monitors", "The policy is p=none, so forged mail is reported but still delivered.",
                "Check in the DMARC reports that all real senders pass, then change the policy to p=quarantine, and later to p=reject.", m => m.Dmarc != null && Regex.IsMatch(m.Dmarc, @";\s*p\s*=\s*none", RegexOptions.IgnoreCase));
        }

        const string MailboxFix = "1. Ask the user to empty Deleted Items and delete large mail.\n2. Turn on the archive mailbox (Exchange admin center > Mailboxes > the user > Others > Manage mailbox archive), and a retention policy that moves old mail there. " +
            "The user's license must include archiving.\n3. If it still fills up, check whether a larger plan allows a bigger mailbox.";

        static bool MailboxFull(Mailbox m) { return m.StopSendAt > 0 && m.Used >= m.StopSendAt || m.StopAllAt > 0 && m.Used >= m.StopAllAt; }
        static bool MailboxNear(Mailbox m) { return m.WarnAt > 0 && m.Used >= m.WarnAt; }
        /// <summary>Nothing is listed while the usage reports hide the names: codes don't help anybody.</summary>
        static IEnumerable<string> Who(CloudData d, IEnumerable<string> names) { return d.NamesHidden ? null : names; }
        static string ToFix(CloudData d, string fix) { return d.NamesHidden ? "The usage reports of this tenant hide names. To see which ones: " + CloudText.ShowNames + "\n" + fix : fix; }

        static string BoxText(Mailbox m) { return m.Owner + " (" + CloudText.Size(m.Used) + " of " + CloudText.Size(m.StopAllAt > 0 ? m.StopAllAt : m.StopSendAt) + ")"; }

        // ------------------------------------------------------------ SharePoint and OneDrive

        static void SharePointChecks(CloudData d, Sink s)
        {
            JNode t = d.SharePoint;
            if (t != null && !t.IsNull)
            {
                string cap = t["sharingCapability"].Str;
                if (cap == "externalUserAndGuestSharing")
                    s.Add("SPO-ANYONE", "High", SharePoint, "Files can be shared with \"Anyone\" links", "Whoever has such a link can open the file without signing in, and nobody can see who did.",
                        Steps("SharePoint admin center > Policies > Sharing.", "Move the SharePoint and OneDrive sliders to \"New and existing guests\".",
                            "If Anyone links must stay: set them to expire (for example after 30 days) and to view only.", "Existing Anyone links stop working when this is turned off, so tell users first."), null);
                if (cap != "disabled" && t["isResharingByExternalUsersEnabled"].Bool == true)
                    s.Add("SPO-RESHARE", "Medium", SharePoint, "Guests can share what isn't theirs", "A guest can pass files and sites on to more outsiders.", "SharePoint admin center > Policies > Sharing > More external sharing settings: clear \"Allow guests to share items they don't own\".", null);
                if (t["isLegacyAuthProtocolsEnabled"].Bool == true)
                    s.Add("SPO-LEGACY", "Medium", SharePoint, "SharePoint accepts legacy authentication", "Old Office versions and scripts can sign in without MFA.",
                        "SharePoint admin center > Policies > Access control > Apps that don't use modern authentication: choose Block access. Check for old scripts and Office 2010 clients first.", null);
                if (t["idleSessionSignOut"]["isEnabled"].Bool == false)
                    s.Add("SPO-IDLE", "Low", SharePoint, "Idle browser sessions stay signed in", "On a shared or unmanaged PC, the next person can open the previous user's files.",
                        "Microsoft 365 admin center > Settings > Org settings > Security & privacy > Idle session timeout: turn it on, for example after 1 hour. It applies to all Microsoft 365 web apps.", null);
            }
            if (d.Sites == null) return;
            List<CloudSite> full = d.Sites.Where(x => CloudText.Percent(x.Used, x.Quota) >= 90).OrderByDescending(x => CloudText.Percent(x.Used, x.Quota)).ToList();
            if (full.Count > 0)
                s.Add("SITE-FULL", "Medium", SharePoint, Count(full.Count, "site uses", "sites use") + " over 90% of its storage", "At 100% the site becomes read-only.",
                    ToFix(d, "SharePoint admin center > Active sites > the site > Storage: raise the limit, or shorten version history and remove old files."), Who(d, full.Select(x => x.Label + " (" + CloudText.Percent(x.Used, x.Quota) + "%)")));
            List<CloudSite> idle = d.Sites.Where(x => x.Files > 0 && Inactive(d, x.LastActivity, InactiveSiteDays)).ToList();
            if (idle.Count > 0)
                s.Add("SITE-INACTIVE", "Low", SharePoint, Count(idle.Count, "site hasn't", "sites haven't") + " been used for " + InactiveSiteDays + " days", "Forgotten sites keep their content and sharing links open, and use storage.",
                    ToFix(d, "Ask the owner whether the site is needed. Archive it with Microsoft 365 Archive, or delete it (it can be restored for 93 days)."), Who(d, idle.OrderByDescending(x => x.Used).Select(x => x.Label + " (" + CloudText.Size(x.Used) + ")")));
        }

        /// <summary>No date means that Microsoft has no activity on record.</summary>
        static bool Inactive(CloudData d, DateTime? last, int days) { return !last.HasValue || (d.Collected - last.Value).TotalDays > days; }

        static void OneDriveChecks(CloudData d, Sink s)
        {
            if (d.SharePoint != null && !d.SharePoint["deletedUserPersonalSiteRetentionPeriodInDays"].IsNull)
            {
                int days = d.SharePoint["deletedUserPersonalSiteRetentionPeriodInDays"].Int;
                if (days <= 30)
                    s.Add("ODB-RETENTION", "Medium", OneDrive, "Files of deleted users are kept for only " + days + " days", "After that, everything in the person's OneDrive is gone for good.",
                        "SharePoint admin center > Settings > OneDrive Retention: raise it, for example to 365 days. Move files that must stay to a SharePoint site when someone leaves.", null);
            }
            if (d.Drives == null) return;
            List<CloudDrive> full = d.Drives.Where(x => CloudText.Percent(x.Used, x.Quota) >= 90).OrderByDescending(x => CloudText.Percent(x.Used, x.Quota)).ToList();
            if (full.Count > 0)
                s.Add("ODB-FULL", full.Any(x => x.Used >= x.Quota) ? "High" : "Medium", OneDrive, Count(full.Count, "OneDrive is", "OneDrives are") + " over 90% full", "At 100% files stop syncing, and changes stay on the user's PC only.", ToFix(d, DriveFix),
                    Who(d, full.Select(x => x.Owner + " (" + CloudText.Percent(x.Used, x.Quota) + "%)")));
            if (d.Users == null || !d.UsersComplete || d.NamesHidden) return;
            HashSet<string> active = new HashSet<string>(d.Users.Where(u => u.Enabled).Select(u => u.Upn), StringComparer.OrdinalIgnoreCase);
            List<CloudDrive> orphan = d.Drives.Where(x => x.Files > 0 && x.Owner.IndexOf('@') > 0 && !active.Contains(x.Owner)).ToList();
            if (orphan.Count > 0)
                s.Add("ODB-ORPHAN", "Medium", OneDrive, Count(orphan.Count, "OneDrive belongs", "OneDrives belong") + " to a disabled or deleted user", "Work files may be lost when the retention time ends.",
                    Steps("Microsoft 365 admin center > Users > the user > OneDrive > Create link to files (deleted users: SharePoint admin center > More features > User profiles).", "Give the manager access and move what is needed to a SharePoint site."),
                    orphan.OrderByDescending(x => x.Used).Select(x => x.Owner + " (" + CloudText.Size(x.Used) + ")"));
        }

        const string DriveFix = "1. Ask the user to empty the OneDrive recycle bin and remove large files.\n2. Microsoft 365 admin center > Users > the user > OneDrive > Edit storage limit: raise it (up to 5 TB, if the license allows).";

        // ------------------------------------------------------------ Teams

        static void TeamChecks(CloudData d, Sink s)
        {
            if (d.Teams == null) return;
            List<CloudTeam> none = d.Teams.Where(t => t.ActiveOwners == 0).ToList();
            if (none.Count > 0)
                s.Add("TEAM-NO-OWNER", "Medium", Teams, Count(none.Count, "team has", "teams have") + " no active owner", "Nobody can add members, approve requests or review guests. Teams whose only owners are disabled are included.",
                    "Teams admin center > Teams > Manage teams > the team > Members: make an active member the owner. To prevent it, turn on the ownerless groups policy (Microsoft 365 admin center > Settings > Org settings > Microsoft 365 Groups).", none.Select(t => t.Name));
            List<CloudTeam> one = d.Teams.Where(t => t.ActiveOwners == 1).ToList();
            if (one.Count > 0)
                s.Add("TEAM-ONE-OWNER", "Low", Teams, Count(one.Count, "team has", "teams have") + " only one owner", "The team has no owner as soon as this person leaves.", "Add a second owner in Teams admin center > Teams > Manage teams.", one.Select(t => t.Name));
            List<CloudTeam> open = d.Teams.Where(t => t.Public).ToList();
            if (open.Count > 0)
                s.Add("TEAM-PUBLIC", "Low", Teams, Count(open.Count, "team is", "teams are") + " public", "Everyone in the organization can join and open the files, and Search and Copilot can show them.",
                    "Check that nothing confidential is stored there. Change the rest to Private in Teams admin center > Teams > Manage teams > the team > Settings.", open.Select(t => t.Name));
            // a new team, or one missing from the report, isn't called inactive
            List<CloudTeam> idle = d.Teams.Where(t => t.InReport && t.Created < d.Collected.AddDays(-StaleDays) && Inactive(d, t.LastActivity, StaleDays)).ToList();
            if (idle.Count > 0)
                s.Add("TEAM-INACTIVE", "Low", Teams, Count(idle.Count, "team hasn't", "teams haven't") + " been used for " + StaleDays + " days", "Unused teams clutter search and keep guests and links alive.",
                    "Ask the owner, then archive the team (Teams admin center > Manage teams > Archive). A group expiration policy in Entra ID cleans up on its own.", idle.Select(t => t.Name));
        }

        // ------------------------------------------------------------ Intune

        static void IntuneChecks(CloudData d, Sink s)
        {
            if (d.Devices != null && d.Devices.Count > 0)
            {
                List<CloudDevice> v = d.Devices;
                Action<string, string, string, string, string, List<CloudDevice>, Func<CloudDevice, string>> dev = delegate (string id, string sev, string title, string detail, string fix, List<CloudDevice> hit, Func<CloudDevice, string> text)
                {
                    if (hit.Count > 0) s.Add(id, sev, Intune, N(hit.Count) + " " + title, detail, fix, hit.Select(text));
                };
                Func<CloudDevice, string> owner = x => x.Name + (x.Owner.Length > 0 ? " (" + x.Owner + ")" : "");
                dev("DEV-JAILBROKEN", "Critical", "jailbroken or rooted device(s)", "The protections of the phone are switched off, so company data on it isn't safe.",
                    "Intune admin center > Devices > the device: choose Retire to remove company data. Have the user reset the phone before enrolling it again. Block jailbroken devices in the compliance policy.", v.Where(x => x.Jailbroken).ToList(), owner);
                List<CloudDevice> bad = v.Where(x => x.Compliance == "noncompliant" || x.Compliance == "error" || x.Compliance == "conflict").ToList();
                dev("DEV-NONCOMPLIANT", bad.Count * 4 > v.Count ? "High" : "Medium", "device(s) not compliant", N(100 * bad.Count / v.Count) + "% of the managed devices don't meet the compliance policy. With Conditional Access, their users lose access.",
                    Steps("Intune admin center > Devices > Monitor > Noncompliant devices: see which setting fails.", "Fix the setting that fails most often first (usually encryption, OS version or a missing PIN).", "On the device, sync from Company Portal and check again."), bad, owner);
                dev("DEV-UNENCRYPTED", "High", "computer(s) not encrypted", "Anyone who finds or steals the PC can read its disk.",
                    Steps("Intune admin center > Endpoint security > Disk encryption: create a BitLocker policy (Windows) or FileVault policy (macOS) and assign it.", "Require encryption in the compliance policy.",
                        "A PC that stays unencrypted usually lacks a TPM, or has a pending restart."), v.Where(x => x.Encrypted == false && (x.IsWindows || x.IsMac)).ToList(), owner);
                dev("DEV-WIN10", "Medium", "PC(s) on Windows 10 or older", "Free security updates for Windows 10 ended on 14 October 2025. Only PCs with Extended Security Updates or an LTSC edition still get them.",
                    "Intune admin center > Reports > Endpoint analytics > Work from anywhere shows which PCs can run Windows 11. Upgrade those with a feature update policy, and replace or buy Extended Security Updates for the rest.",
                    v.Where(x => x.IsOldWindows).ToList(), x => x.Name + " (" + x.Version + ")");
                List<CloudDevice> old = v.Where(x => !x.LastSync.HasValue || (d.Collected - x.LastSync.Value).TotalDays > DeviceSyncDays).ToList();
                dev("DEV-STALE", "Low", "device(s) haven't checked in for " + DeviceSyncDays + " days", "They get no policies, updates or wipe commands. Many are lost, replaced or no longer used.",
                    "Ask the user. If the device is gone, retire or wipe it, then delete it. Devices > Device cleanup rules removes old records on its own.", old, x => x.Name + " (" + CloudText.Date(x.LastSync) + ")");

                if (d.CompliancePolicies != null)
                {
                    if (d.CompliancePolicies.Count == 0)
                        s.Add("INT-NO-POLICY", "High", Intune, "No compliance policy exists", "Intune manages devices but doesn't check whether they are safe, so Conditional Access has nothing to go by.",
                            "Intune admin center > Devices > Compliance > Create policy, one per platform: require encryption, a PIN or password, a minimum OS version and Defender. Assign it to all users.", null);
                    List<CompliancePolicy> un = d.CompliancePolicies.Where(p => p.Assignments == 0).ToList();
                    if (un.Count > 0)
                        s.Add("INT-UNASSIGNED", "Low", Intune, Count(un.Count, "compliance policy isn't", "compliance policies aren't") + " assigned to anyone", "A policy without an assignment does nothing.", "Assign the policy to a group, or delete it.", un.Select(p => p.Name));
                }
                if (d.NoPolicyMeansNoncompliant == false)
                    s.Add("INT-DEFAULT-COMPLIANT", "Medium", Intune, "Devices without a policy count as compliant", "A device that no compliance policy reaches passes Conditional Access unchecked.",
                        "First make sure every platform has an assigned policy. Then set Intune admin center > Devices > Compliance > Compliance settings > \"Mark devices with no compliance policy assigned as\" to Not compliant.", null);
            }
            if (d.ApnsRead && d.ApnsExpires.HasValue)
                Expiry(d, s, "APNS", "Apple push certificate", d.ApnsExpires.Value, "Without it, no iPhone, iPad or Mac can be managed. If it isn't renewed in time, all of them must be enrolled again.",
                    Steps("Intune admin center > Devices > Enrollment > Apple > Apple MDM Push certificate.", "Download the new request, open the Apple portal and choose Renew on the existing certificate, not Create.",
                        "Use the same Apple Account" + (string.IsNullOrEmpty(d.ApnsAppleId) ? "" : " (" + d.ApnsAppleId + ")") + ", then upload the new certificate."), d.ApnsAppleId);
            if (d.VppTokens != null)
                foreach (VppToken t in d.VppTokens.Where(x => x.Expires.HasValue))
                    Expiry(d, s, "VPP", "Apple app token", t.Expires.Value, "Apps bought through Apple Business Manager stop installing and updating.",
                        "Download a new token in Apple Business Manager (Preferences > Payments and Billing), then upload it in Intune admin center > Tenant administration > Connectors and tokens > Apple VPP Tokens.", t.Name ?? t.AppleId);
        }

        static void Expiry(CloudData d, Sink s, string id, string what, DateTime end, string detail, string fix, string affected)
        {
            double days = (end - d.Collected).TotalDays;
            if (days > ExpiryWarnDays) return;
            s.Add(id + (days <= 0 ? "-EXPIRED" : "-EXPIRING"), days <= 0 ? "Critical" : "High", Intune, what + (days <= 0 ? " expired on " : " expires on ") + CloudText.Date(end), detail, fix, new string[] { affected });
        }

        // ------------------------------------------------------------ one user

        /// <summary>What is wrong with one account, across all services. This is the first stop for "I can't sign in" or "my mail doesn't work".</summary>
        public static List<Finding> ForUser(CloudData d, CloudUser u)
        {
            Sink s = new Sink();
            if (!u.Enabled && !u.Shared && !u.Guest && u.SkuIds.Count == 0)
                s.Add("U-DISABLED", "Low", Entra, "Sign-in is blocked, no license", "This is normal for a shared mailbox, a meeting room or someone who has left.",
                    "Only if a person should use this account: " + (u.Synced ? "enable it in Active Directory, run a directory sync" : "Microsoft 365 admin center > Users > Active users > the user > Unblock sign-in") + ", then assign a license.", null);
            else if (!u.Enabled && !u.Shared)
                s.Add("U-DISABLED", "Critical", Entra, "Sign-in is blocked", "The account is disabled, so the user can't open anything in Microsoft 365.",
                    u.Synced ? "The account is synced: enable it in Active Directory, then run a directory sync." : "Microsoft 365 admin center > Users > Active users > the user > Unblock sign-in.", null);
            UserSignIns(d, u, s);
            if (Risky(u))
                s.Add("U-RISK", u.RiskLevel == "high" ? "Critical" : "High", Entra, "The account is marked as at risk", "Microsoft found signs that it is compromised" + (u.RiskLevel == null || u.RiskLevel == "hidden" ? "" : " (risk: " + u.RiskLevel + ")") + ". Risk policies can block the sign-in.",
                    "Entra admin center > ID Protection > Risky users: check the detections. If it wasn't the user, reset the password and revoke sessions. If it was, dismiss the risk.", null);
            if (u.SyncErrors.Count > 0)
                s.Add("U-SYNC", "High", Entra, "Directory sync reports an error", string.Join("\n", u.SyncErrors.ToArray()), "Find the other object in Active Directory that uses the same value, correct it, and run Start-ADSyncSyncCycle -PolicyType Delta.", null);
            foreach (string e in u.LicenseErrors.Distinct())
                s.Add("U-LICENSE-ERROR", "High", Licenses, "A license couldn't be assigned (" + e + ")", "The user is missing the services of this license.", LicenseFix(e), null);
            if (u.SkuIds.Count == 0 && !u.Guest && !u.Shared && u.Enabled && u.Roles.Count == 0)   // admin-only accounts need none
                s.Add("U-NO-LICENSE", "High", Licenses, "No license is assigned", "Without a license the user has no mailbox, OneDrive, Teams or Office apps. This is normal for service accounts.",
                    (string.IsNullOrEmpty(u.UsageLocation) ? "Set a usage location first; none is set. Then: " : "") + "Microsoft 365 admin center > Users > the user > Licenses and apps.", null);
            if (d.Skus != null)
                foreach (CloudSku k in d.Skus.Where(x => u.SkuIds.Contains(x.Id) && x.Suspended > 0 && x.Enabled == 0))
                    s.Add("U-SKU", "High", Licenses, k.Name + " is suspended", "The subscription behind this license has expired, so its services are switched off.", "Renew it under Billing > Your products, or give the user another license.", null);
            if (u.MfaCapable == false && !u.Guest && u.Enabled)
                s.Add("U-NO-MFA", u.Roles.Count > 0 ? "Critical" : "Medium", Entra, "No MFA method that can be used", "If a policy requires MFA, the user can't finish signing in" + (u.Roles.Count > 0 ? ". The account also holds admin roles." : "."),
                    "Entra admin center > Users > the user > Authentication methods > Add Temporary Access Pass. The user signs in with it and registers at https://aka.ms/mfasetup.", null);
            if (u.Mailbox != null)
            {
                if (MailboxFull(u.Mailbox)) s.Add("U-MAILBOX-FULL", "High", Exchange, "The mailbox is full", "It uses " + CloudText.Size(u.Mailbox.Used) + ", so the user can't send, and may not receive, mail.", MailboxFix, null);
                else if (MailboxNear(u.Mailbox)) s.Add("U-MAILBOX-NEAR", "Medium", Exchange, "The mailbox is almost full", "It uses " + CloudText.Size(u.Mailbox.Used) + ". Sending stops at " + CloudText.Size(u.Mailbox.StopSendAt) + ".", MailboxFix, null);
            }
            if (u.Drive != null && CloudText.Percent(u.Drive.Used, u.Drive.Quota) >= 90)
                s.Add("U-ODB-FULL", u.Drive.Used >= u.Drive.Quota ? "High" : "Medium", OneDrive, "OneDrive is " + CloudText.Percent(u.Drive.Used, u.Drive.Quota) + "% full", "At 100% files stop syncing.", DriveFix, null);
            foreach (CloudDevice v in u.Devices)
            {
                if (v.Jailbroken) s.Add("U-DEV-JAILBROKEN", "Critical", Intune, v.Name + " is jailbroken or rooted", "Company data on this phone isn't safe.", "Retire the device in Intune, and have the user reset it before enrolling again.", null);
                if (v.Compliance == "noncompliant" || v.Compliance == "error" || v.Compliance == "conflict")
                    s.Add("U-DEV", "Medium", Intune, v.Name + " isn't compliant", "Conditional Access may block the user on this device. Last check-in: " + CloudText.Date(v.LastSync) + ".",
                        "Intune admin center > Devices > " + v.Name + " > Device compliance shows the setting that fails. Fix it, then sync from Company Portal.", null);
            }
            if (d.SignInsRead && u.Enabled && !u.Shared && Stale(d, u))
                s.Add("U-STALE", "Low", Entra, u.LastSignIn.HasValue ? "No sign-in since " + CloudText.Date(u.LastSignIn) : "The user has never signed in", "The account may not be needed any more.", "Confirm with the manager, then block sign-in and remove the licenses.", null);
            return s.List.OrderBy(f => Array.IndexOf(Order, f.Severity)).ToList();
        }

        /// <summary>A Secure Score control as a card. The points it is worth set the severity.</summary>
        public static Finding FromScore(ScoreControl c)
        {
            return new Finding
            {
                Id = "M365-SCORE", Severity = c.Gap >= 8 ? "High" : c.Gap >= 3 ? "Medium" : "Low", Category = c.Area == Other ? c.Service ?? Other : c.Area, Title = c.Title,
                Detail = "Microsoft Secure Score: " + c.Score.ToString("0.#", CultureInfo.CurrentCulture) + " of " + c.Max.ToString("0.#", CultureInfo.CurrentCulture) + " points." +
                    (string.IsNullOrEmpty(c.UserImpact) ? "" : "\nEffect on users: " + c.UserImpact),
                Recommendation = string.IsNullOrEmpty(c.Fix) ? "See the steps in Microsoft Secure Score (security.microsoft.com)." : c.Fix,
                Link = c.Url ?? "https://security.microsoft.com/securescore", LinkText = c.Url != null ? "Open the setting" : "Open Secure Score"
            };
        }
    }
}
