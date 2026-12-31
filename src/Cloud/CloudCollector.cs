using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ADDoctor.Cloud
{
    /// <summary>
    /// Reads a tenant through Microsoft Graph. Every part is read on its own: one that fails (a missing license, role or service)
    /// is listed under "Not collected" and the rest still runs.
    /// </summary>
    public partial class CloudCollector
    {
        const int MaxItems = 100000;
        const string Roles = "Sign in with an account that has the Global Reader and Reports Reader roles";

        readonly IGraph g;
        readonly IDnsLookup dns;
        readonly CloudData d = new CloudData();
        readonly CancellationToken cancel;
        readonly Dictionary<string, List<string>> members = new Dictionary<string, List<string>>();

        // report rows are kept apart until every part is read, then joined to the users
        List<JNode> registration, risky;

        CloudCollector(IGraph graph, IDnsLookup lookup, CancellationToken ct) { g = graph; dns = lookup; cancel = ct; }

        public static CloudData Collect(IGraph graph, IDnsLookup lookup, Action<string> progress, CancellationToken ct)
        {
            CloudCollector c = new CloudCollector(graph, lookup, ct);
            c.Run(progress ?? delegate { });
            return c.d;
        }

        void Run(Action<string> progress)
        {
            d.Collected = DateTime.UtcNow;
            KeyValuePair<string, Action>[] parts =
            {
                Part("Tenant", ReadTenant), Part("Users", ReadUsers), Part("MFA registration", ReadRegistration), Part("Admin roles", ReadRoles),
                Part("Security defaults", delegate { d.SecurityDefaults = g.Get("/policies/identitySecurityDefaultsEnforcementPolicy")["isEnabled"].Bool; }),
                Part("Conditional Access policies", ReadPolicies),
                Part("User and guest settings", delegate { d.Authorization = g.Get("/policies/authorizationPolicy"); }),
                Part("Risky users", delegate { risky = All("/identityProtection/riskyUsers", "Risky users"); }),
                Part("App registrations", ReadApps), Part("App permissions", ReadGrants), Part("Licenses", ReadSkus), Part("Mail domains", ReadDomains),
                Part("Mailbox usage", ReadMailboxes), Part("OneDrive usage", ReadDrives), Part("SharePoint site usage", ReadSites),
                Part("SharePoint and OneDrive settings", delegate { d.SharePoint = g.Get("/admin/sharepoint/settings"); }),
                Part("Groups and Teams", ReadTeams), Part("Intune devices", ReadDevices), Part("Intune compliance policies", ReadCompliance),
                Part("Intune compliance settings", delegate { d.NoPolicyMeansNoncompliant = g.Get("/deviceManagement?$select=settings")["settings"]["secureByDefault"].Bool; }),
                Part("Apple push certificate", ReadApns), Part("Apple app tokens", ReadVpp),
                Part("Service health", ReadHealth), Part("Microsoft Secure Score", ReadScore)
            };
            parts = parts.Concat(DirectoryParts()).Concat(ActivityParts()).ToArray();
            int done = 0;
            // Graph throttles per app and tenant: a few reads at a time is faster than many
            Parallel.ForEach(parts, new ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate (KeyValuePair<string, Action> p)
            {
                if (cancel.IsCancellationRequested) return;
                try { p.Value(); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (!cancel.IsCancellationRequested) d.Error(p.Key, GraphClient.Explain(ex, Roles)); }
                progress(Interlocked.Increment(ref done) + " of " + parts.Length + " parts read");
            });
            cancel.ThrowIfCancellationRequested();
            Join();
            d.Findings = CloudChecks.Run(d);
        }

        static KeyValuePair<string, Action> Part(string name, Action read) { return new KeyValuePair<string, Action>(name, read); }

        List<JNode> All(string path, string what)
        {
            bool more;
            List<JNode> l = g.All(path, MaxItems, out more);
            if (more) d.Error(what, "Only the first " + l.Count.ToString("N0", CultureInfo.CurrentCulture) + " were read, so counts are too low.");
            return l;
        }

        // ------------------------------------------------------------ Entra ID

        void ReadTenant()
        {
            bool more;
            JNode o = g.All("/organization", 1, out more).FirstOrDefault() ?? new JNode(null);
            d.TenantName = o["displayName"].Str;
            d.TenantId = o["id"].Str;
            d.Synced = o["onPremisesSyncEnabled"].Bool == true;
            d.LastSync = o["onPremisesLastSyncDateTime"].Date;
        }

        void ReadUsers()
        {
            const string fields = "/users?$select=id,displayName,userPrincipalName,accountEnabled,userType,createdDateTime,usageLocation," +
                "onPremisesSyncEnabled,onPremisesProvisioningErrors,assignedLicenses,licenseAssignmentStates" + ProfileFields;
            List<JNode> l;
            try
            {
                l = All(fields + ",signInActivity&$top=500", "Users");
                d.SignInsRead = true;
            }
            catch (GraphException ex)
            {
                if (ex.Status != 403 && ex.Status != 400) throw;
                d.Error("Last sign-in dates", GraphClient.Explain(ex, Roles));
                l = All(fields + "&$top=999", "Users");
            }
            List<CloudUser> users = new List<CloudUser>();
            foreach (JNode n in l)
            {
                CloudUser u = new CloudUser();
                u.Id = n["id"].Str; u.Upn = n["userPrincipalName"].Str ?? ""; u.Name = n["displayName"].Str ?? u.Upn;
                u.Enabled = n["accountEnabled"].Bool == true;
                u.Guest = n["userType"].Str == "Guest";
                u.Synced = n["onPremisesSyncEnabled"].Bool == true;
                u.Created = n["createdDateTime"].Date;
                u.UsageLocation = n["usageLocation"].Str;
                JNode s = n["signInActivity"];
                u.LastSignIn = s["lastSuccessfulSignInDateTime"].Date ?? Latest(s["lastSignInDateTime"].Date, s["lastNonInteractiveSignInDateTime"].Date);
                foreach (JNode a in n["assignedLicenses"].Items) u.SkuIds.Add(a["skuId"].Str);
                foreach (JNode a in n["licenseAssignmentStates"].Items)
                {
                    string st = a["state"].Str, e = a["error"].Str;
                    if (st == "Error" || st == "ActiveWithError") u.LicenseErrors.Add(string.IsNullOrEmpty(e) || e == "None" ? "Other" : e);
                }
                foreach (JNode a in n["onPremisesProvisioningErrors"].Items)
                    u.SyncErrors.Add((a["category"].Str ?? "Error") + " on " + (a["propertyCausingError"].Str ?? "an attribute") + (a["value"].Str == null ? "" : ": " + a["value"].Str));
                ReadProfile(u, n);
                users.Add(u);
            }
            d.Users = users;
            d.UsersComplete = users.Count < MaxItems;
        }

        static DateTime? Latest(DateTime? a, DateTime? b) { return !a.HasValue ? b : !b.HasValue ? a : a > b ? a : b; }

        void ReadRegistration() { registration = All("/reports/authenticationMethods/userRegistrationDetails", "MFA registration"); }

        // roles that can take over the tenant or a whole service
        static readonly HashSet<string> PrivilegedRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Global Administrator", "Privileged Role Administrator", "Privileged Authentication Administrator", "Security Administrator",
            "Conditional Access Administrator", "Application Administrator", "Cloud Application Administrator", "Hybrid Identity Administrator",
            "Exchange Administrator", "SharePoint Administrator", "Teams Administrator", "Intune Administrator", "User Administrator",
            "Authentication Administrator", "Helpdesk Administrator"
        };
        const string GlobalAdminTemplate = "62e90394-69f5-4237-9190-012177145e10";

        void ReadRoles()
        {
            List<CloudRole> roles = new List<CloudRole>();
            foreach (JNode n in All("/directoryRoles", "Admin roles"))
            {
                CloudRole r = new CloudRole();
                r.Name = n["displayName"].Str ?? "";
                r.GlobalAdmin = n["roleTemplateId"].Str == GlobalAdminTemplate;
                r.Privileged = r.GlobalAdmin || PrivilegedRoles.Contains(r.Name);
                foreach (JNode m in All("/directoryRoles/" + n["id"].Str + "/members?$select=id", "Members of " + r.Name))
                {
                    string type = m["@odata.type"].Str ?? "", id = m["id"].Str;
                    if (type.EndsWith("servicePrincipal", StringComparison.OrdinalIgnoreCase)) r.Apps++;
                    else if (type.EndsWith("group", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (string u in GroupUsers(id)) if (!r.UserIds.Contains(u)) r.UserIds.Add(u);
                    }
                    else if (!r.UserIds.Contains(id)) r.UserIds.Add(id);
                }
                if (r.UserIds.Count > 0 || r.Apps > 0) roles.Add(r);
            }
            d.Roles = roles;
        }

        List<string> GroupUsers(string groupId)
        {
            List<string> l;
            if (members.TryGetValue(groupId, out l)) return l;
            l = new List<string>();
            foreach (JNode m in All("/groups/" + groupId + "/transitiveMembers?$select=id", "Members of an admin group"))
                if ((m["@odata.type"].Str ?? "").EndsWith("user", StringComparison.OrdinalIgnoreCase)) l.Add(m["id"].Str);
            members[groupId] = l;
            return l;
        }

        void ReadPolicies()
        {
            List<CaPolicy> list = new List<CaPolicy>();
            foreach (JNode n in All("/identity/conditionalAccess/policies", "Conditional Access policies"))
            {
                CaPolicy p = new CaPolicy();
                JNode c = n["conditions"], u = c["users"], grant = n["grantControls"];
                p.Name = n["displayName"].Str; p.State = n["state"].Str;
                p.AllUsers = u["includeUsers"].Strings.Contains("All");
                p.AllApps = c["applications"]["includeApplications"].Strings.Contains("All");
                p.ExcludedUsers = u["excludeUsers"].Strings.Count(x => x != "GuestsOrExternalUsers");
                p.ExcludedGroups = u["excludeGroups"].Strings.Count + u["excludeRoles"].Strings.Count;
                List<string> controls = grant["builtInControls"].Strings, clients = c["clientAppTypes"].Strings;
                p.RequiresMfa = controls.Contains("mfa") || !grant["authenticationStrength"].IsNull;
                p.Blocks = controls.Contains("block");
                p.LegacyOnly = clients.Contains("other") && !clients.Contains("all") && !clients.Contains("browser");
                // applies only to risky sign-ins, some platforms or some places, so it doesn't cover every sign-in
                List<string> locations = c["locations"]["includeLocations"].Strings, platforms = c["platforms"]["includePlatforms"].Strings;
                p.Conditional = c["signInRiskLevels"].Items.Count > 0 || c["userRiskLevels"].Items.Count > 0
                    || platforms.Count > 0 && !platforms.Contains("all") || locations.Count > 0 && !locations.Contains("All")
                    || !(clients.Count == 0 || clients.Contains("all") || clients.Contains("browser") && clients.Contains("mobileAppsAndDesktopClients"));
                list.Add(p);
            }
            d.Policies = list;
        }

        const string MicrosoftTenant = "f8cdef31-a31e-4b4a-93e4-5f571e91255a";

        void ReadGrants()
        {
            Dictionary<string, JNode> apps = new Dictionary<string, JNode>();
            foreach (JNode n in All("/servicePrincipals?$select=id,appId,displayName,appOwnerOrganizationId,accountEnabled,servicePrincipalType,preferredSingleSignOnMode,appRoleAssignmentRequired,passwordCredentials,keyCredentials&$top=999", "Enterprise apps")) apps[n["id"].Str ?? ""] = n;
            d.EnterpriseApps = apps.Values.Select(Enterprise).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            try { ReadAppRoles(apps.Values); }
            catch (GraphException ex) { d.Error("Permissions of apps", GraphClient.Explain(ex, Roles)); }
            Dictionary<string, AppGrant> grants = new Dictionary<string, AppGrant>();
            foreach (JNode n in All("/oauth2PermissionGrants?$top=999", "App permissions"))
            {
                JNode app;
                string client = n["clientId"].Str ?? "";
                if (!apps.TryGetValue(client, out app) || app["appOwnerOrganizationId"].Str == MicrosoftTenant) continue;
                bool all = n["consentType"].Str == "AllPrincipals";
                foreach (string scope in (n["scope"].Str ?? "").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    AppGrant a;
                    string key = client + "|" + scope;
                    if (!grants.TryGetValue(key, out a)) grants[key] = a = new AppGrant { App = app["displayName"].Str, Scope = scope };
                    if (all) a.Everyone = true; else a.Users++;
                }
            }
            d.Grants = grants.Values.OrderBy(a => a.App, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Scope).ToList();
        }

        void ReadSkus()
        {
            List<CloudSku> l = new List<CloudSku>();
            foreach (JNode n in All("/subscribedSkus", "Licenses"))
            {
                CloudSku s = new CloudSku();
                s.Id = n["skuId"].Str; s.Part = n["skuPartNumber"].Str; s.Status = n["capabilityStatus"].Str; s.Used = n["consumedUnits"].Int;
                s.Enabled = n["prepaidUnits"]["enabled"].Int; s.Warning = n["prepaidUnits"]["warning"].Int; s.Suspended = n["prepaidUnits"]["suspended"].Int;
                foreach (JNode p in n["servicePlans"].Items) s.Plans.Add(p["servicePlanName"].Str);
                l.Add(s);
            }
            d.Skus = l;
        }

        // ------------------------------------------------------------ Exchange

        void ReadDomains()
        {
            List<MailDomain> l = new List<MailDomain>();
            HashSet<string> own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JNode n in All("/domains", "Mail domains"))
            {
                string name = n["id"].Str ?? "";
                if (n["isVerified"].Bool == true) own.Add(name);
                // Microsoft manages the records of onmicrosoft.com itself
                if (n["isVerified"].Bool != true || !n["supportedServices"].Strings.Contains("Email") ||
                    name.EndsWith(".onmicrosoft.com", StringComparison.OrdinalIgnoreCase)) continue;
                MailDomain m = new MailDomain { Name = name, Default = n["isDefault"].Bool == true };
                l.Add(m);
                cancel.ThrowIfCancellationRequested();
                try
                {
                    // Without a visible MX record this PC may be asking an internal zone of the same name, which would make every
                    // public record look missing. That is reported as not checked, never as a problem.
                    List<string> mx = dns.Query(name, "MX");
                    if (mx.Count == 0)
                    {
                        d.Error("Mail records of " + name, "No MX record is visible from this PC. The domain doesn't receive mail, or an internal DNS zone hides its public records. Check SPF, DKIM and DMARC from outside the network.");
                        continue;
                    }
                    List<string> spf = dns.Query(name, "TXT").Where(t => t.StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase)).ToList();
                    m.SpfCount = spf.Count;
                    m.Spf = spf.FirstOrDefault();
                    m.Dmarc = dns.Query("_dmarc." + name, "TXT").FirstOrDefault(t => t.StartsWith("v=DMARC1", StringComparison.OrdinalIgnoreCase));
                    m.UsesMicrosoft = mx.Any(x => x.TrimEnd('.').EndsWith(".protection.outlook.com", StringComparison.OrdinalIgnoreCase) || x.TrimEnd('.').EndsWith(".mx.microsoft", StringComparison.OrdinalIgnoreCase))
                        || (m.Spf ?? "").IndexOf("spf.protection.outlook.com", StringComparison.OrdinalIgnoreCase) >= 0;
                    m.Dkim = dns.Query("selector1._domainkey." + name, "CNAME").Count > 0 || dns.Query("selector2._domainkey." + name, "CNAME").Count > 0;
                    m.Checked = true;
                }
                catch (System.ComponentModel.Win32Exception ex) { d.Error("Mail records of " + name, "DNS lookup failed: " + ex.Message); }
            }
            d.Domains = l;
            d.OwnDomains = own;
        }

        List<Dictionary<string, string>> Report(string name)
        {
            return Csv.Read(g.Text("/reports/" + name + "(period='D180')")).Where(r => !Col(r, "Is Deleted").Equals("True", StringComparison.OrdinalIgnoreCase)).ToList();
        }

        static string Col(Dictionary<string, string> r, string name) { string v; return r.TryGetValue(name, out v) ? v : ""; }

        static long Num(Dictionary<string, string> r, string name)
        {
            long v;
            return long.TryParse(Col(r, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        static string MailboxType(Dictionary<string, string> r) { string t = Col(r, "Recipient Type").Trim(); return t.Length == 0 ? null : t; }

        /// <summary>Microsoft's report says which mailboxes are shared. When it doesn't, a blocked account without a license that still has a mailbox is one: a personal mailbox needs a license.</summary>
        static bool IsShared(CloudUser u, Mailbox m)
        {
            return m.Type != null ? m.Type.StartsWith("Shared", StringComparison.OrdinalIgnoreCase) : u != null && !u.Enabled && !u.Guest && u.SkuIds.Count == 0;
        }

        void ReadMailboxes()
        {
            d.Mailboxes = Report("getMailboxUsageDetail").Select(r => new Mailbox
            {
                Type = MailboxType(r), Owner = CloudText.Shown(Col(r, "User Principal Name")), Name = CloudText.Shown(Col(r, "Display Name")), Used = Num(r, "Storage Used (Byte)"), WarnAt = Num(r, "Issue Warning Quota (Byte)"),
                StopSendAt = Num(r, "Prohibit Send Quota (Byte)"), StopAllAt = Num(r, "Prohibit Send/Receive Quota (Byte)"),
                LastActivity = JNode.ParseDate(Col(r, "Last Activity Date")), Archive = Col(r, "Has Archive").Equals("True", StringComparison.OrdinalIgnoreCase)
            }).ToList();
        }

        void ReadDrives()
        {
            d.Drives = Report("getOneDriveUsageAccountDetail").Select(r => new CloudDrive
            {
                Owner = CloudText.Shown(Col(r, "Owner Principal Name")), Name = CloudText.Shown(Col(r, "Owner Display Name")), Url = Col(r, "Site URL"), Used = Num(r, "Storage Used (Byte)"),
                Quota = Num(r, "Storage Allocated (Byte)"), Files = Num(r, "File Count"), LastActivity = JNode.ParseDate(Col(r, "Last Activity Date"))
            }).ToList();
        }

        void ReadSites()
        {
            d.Sites = Report("getSharePointSiteUsageDetail").Select(r => new CloudSite
            {
                Id = Col(r, "Site Id"), Url = CloudText.Shown(Col(r, "Site URL")), Owner = CloudText.Shown(Col(r, "Owner Display Name")), OwnerMail = Col(r, "Owner Principal Name"), Template = Col(r, "Root Web Template"),
                Used = Num(r, "Storage Used (Byte)"), Quota = Num(r, "Storage Allocated (Byte)"), Files = Num(r, "File Count"), Views = Num(r, "Page View Count"), Visited = Num(r, "Visited Page Count"), LastActivity = JNode.ParseDate(Col(r, "Last Activity Date"))
            }).ToList();
            ReadSiteNames();
        }

        /// <summary>
        /// Names and addresses of the sites that the signed-in account can open: first all of them in one list, then the missing ones by ID.
        /// Nothing else about a site is read.
        /// </summary>
        void ReadSiteNames()
        {
            const int maxSingle = 500;
            Dictionary<string, CloudSite> byId = new Dictionary<string, CloudSite>(StringComparer.OrdinalIgnoreCase);
            foreach (CloudSite s in d.Sites) if (s.Id.Length > 0 && !CloudText.IsConcealed(s.Id)) byId[s.Id] = s;
            if (byId.Count == 0) return;
            try
            {
                // an ID is "host,site,web". Subsites share the site part, so the shortest address is the site itself
                foreach (JNode n in All("/sites?search=*&$select=id,displayName,webUrl", "SharePoint site names").OrderBy(x => (x["webUrl"].Str ?? "").Length))
                {
                    string[] id = (n["id"].Str ?? "").Split(',');
                    CloudSite s;
                    if (id.Length == 3 && byId.TryGetValue(id[1], out s) && s.Name == null) NameSite(s, n);
                }
            }
            catch (GraphException ex) { d.Error("SharePoint site names", GraphClient.Explain(ex, "Sign in with an account that can open the sites.")); }
            foreach (CloudSite s in byId.Values.Where(x => x.Name == null).Take(maxSingle))
            {
                cancel.ThrowIfCancellationRequested();
                try { NameSite(s, g.Get("/sites/" + s.Id + "?$select=displayName,webUrl")); }
                catch (GraphException) { }   // the account can't open this site; the page says how many there are
            }
        }

        static void NameSite(CloudSite s, JNode n)
        {
            string url = n["webUrl"].Str, name = n["displayName"].Str;
            if (string.IsNullOrEmpty(s.Url)) s.Url = url ?? "";
            s.Name = string.IsNullOrEmpty(name) ? null : name;
        }

        // ------------------------------------------------------------ Teams

        void ReadTeams()
        {
            Dictionary<string, CloudTeam> byId = new Dictionary<string, CloudTeam>(StringComparer.OrdinalIgnoreCase);
            ReadGroups();
            foreach (CloudGroup x in d.Groups.Where(x => x.IsTeam))
                byId[x.Id] = new CloudTeam { Id = x.Id, Name = x.Name, Public = (x.Visibility ?? "").Equals("Public", StringComparison.OrdinalIgnoreCase), Created = x.Created, OwnerIds = x.OwnerIds, Group = x };
            d.Teams = byId.Values.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            try
            {
                foreach (Dictionary<string, string> r in Csv.Read(g.Text("/reports/getTeamsTeamActivityDetail(period='D90')")))
                {
                    CloudTeam t;
                    if (!byId.TryGetValue(Col(r, "Team Id"), out t)) continue;
                    t.InReport = true;
                    t.Guests = (int)Num(r, "Guests");
                    t.ActiveUsers = (int)Num(r, "Active Users"); t.Channels = (int)Num(r, "Active Channels");
                    t.LastActivity = JNode.ParseDate(Col(r, "Last Activity Date"));
                }
            }
            catch (GraphException ex) { d.Error("Teams activity", GraphClient.Explain(ex, Roles)); }
        }

        // ------------------------------------------------------------ Intune

        void ReadDevices()
        {
            d.Devices = All("/deviceManagement/managedDevices?$select=id,deviceName,userPrincipalName,operatingSystem,osVersion,complianceState,lastSyncDateTime,isEncrypted,jailBroken,manufacturer,model,serialNumber,enrolledDateTime,managedDeviceOwnerType,totalStorageSpaceInBytes,freeStorageSpaceInBytes", "Intune devices")
                .Select(n => new CloudDevice
                {
                    Name = n["deviceName"].Str ?? "(no name)", Owner = n["userPrincipalName"].Str ?? "", Os = n["operatingSystem"].Str, Version = n["osVersion"].Str,
                    Compliance = n["complianceState"].Str, LastSync = n["lastSyncDateTime"].Date, Encrypted = n["isEncrypted"].Bool,
                    Maker = n["manufacturer"].Str, Model = n["model"].Str, Serial = n["serialNumber"].Str, Enrolled = n["enrolledDateTime"].Date, Ownership = n["managedDeviceOwnerType"].Str,
                    Disk = (long)n["totalStorageSpaceInBytes"].Num, Free = (long)n["freeStorageSpaceInBytes"].Num, Jailbroken = (n["jailBroken"].Str ?? "").Equals("True", StringComparison.OrdinalIgnoreCase)
                }).ToList();
        }

        void ReadCompliance()
        {
            d.CompliancePolicies = All("/deviceManagement/deviceCompliancePolicies?$expand=assignments", "Intune compliance policies").Select(n => new CompliancePolicy
            {
                Name = n["displayName"].Str, Assignments = n["assignments"].Items.Count,
                Platform = CloudText.Words((n["@odata.type"].Str ?? "").Replace("#microsoft.graph.", "").Replace("CompliancePolicy", ""))
            }).ToList();
        }

        void ReadApns()
        {
            try
            {
                JNode n = g.Get("/deviceManagement/applePushNotificationCertificate");
                d.ApnsAppleId = n["appleIdentifier"].Str;
                d.ApnsExpires = n["expirationDateTime"].Date;
            }
            catch (GraphException ex) { if (ex.Status != 404) throw; }   // no certificate set up
            d.ApnsRead = true;
        }

        void ReadVpp()
        {
            d.VppTokens = All("/deviceAppManagement/vppTokens", "Apple app tokens").Select(n => new VppToken
            { Name = n["organizationName"].Str, AppleId = n["appleId"].Str, State = n["state"].Str, Expires = n["expirationDateTime"].Date }).ToList();
        }

        // ------------------------------------------------------------ service health and Secure Score

        void ReadHealth()
        {
            d.Services = All("/admin/serviceAnnouncement/healthOverviews", "Service health")
                .Select(n => new ServiceState { Name = n["service"].Str, Status = n["status"].Str }).OrderBy(s => s.Name).ToList();
            d.Issues = All("/admin/serviceAnnouncement/issues?$filter=isResolved%20eq%20false", "Service issues").Select(n => new ServiceIssue
            {
                Id = n["id"].Str, Service = n["service"].Str, Title = n["title"].Str, Impact = n["impactDescription"].Str, Status = n["status"].Str,
                Kind = n["classification"].Str, Started = n["startDateTime"].Date, Updated = n["lastModifiedDateTime"].Date
            }).OrderByDescending(i => i.Updated).ToList();
        }

        void ReadScore()
        {
            bool more;
            JNode latest = g.All("/security/secureScores?$top=1", 1, out more).FirstOrDefault();
            if (latest == null) { d.Error("Microsoft Secure Score", "The tenant has no Secure Score yet. Microsoft calculates it once a day."); return; }
            Dictionary<string, JNode> profiles = new Dictionary<string, JNode>(StringComparer.OrdinalIgnoreCase);
            foreach (JNode p in All("/security/secureScoreControlProfiles", "Secure Score controls")) profiles[p["id"].Str ?? ""] = p;
            List<ScoreControl> l = new List<ScoreControl>();
            foreach (JNode c in latest["controlScores"].Items)
            {
                JNode p;
                if (!profiles.TryGetValue(c["controlName"].Str ?? "", out p) || p["deprecated"].Bool == true) continue;
                // an admin has marked it as not needed, or as covered by another product
                JNode mark = p["controlStateUpdates"].Items.OrderBy(x => x["updatedDateTime"].Date ?? DateTime.MinValue).LastOrDefault();
                string state = mark == null ? "" : mark["state"].Str ?? "";
                if (state.Equals("Ignored", StringComparison.OrdinalIgnoreCase) || state.Equals("ThirdParty", StringComparison.OrdinalIgnoreCase)) continue;
                string url = p["actionUrl"].Str;
                l.Add(new ScoreControl
                {
                    Title = p["title"].Str ?? c["controlName"].Str, Service = p["service"].Str, Area = CloudChecks.AreaOf(p["service"].Str),
                    Score = c["score"].Num, Max = p["maxScore"].Num, Fix = CloudText.FromHtml(p["remediation"].Str), UserImpact = CloudText.FromHtml(p["remediationImpact"].Str),
                    Url = url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null
                });
            }
            d.Score = latest["currentScore"].Num;
            d.MaxScore = latest["maxScore"].Num;
            d.Controls = l.OrderByDescending(c => c.Gap).ThenBy(c => c.Title).ToList();
        }

        // ------------------------------------------------------------ join

        /// <summary>The site of a team or Microsoft 365 group belongs to the group, so the group's name is the name of the site.</summary>
        void NameGroupSites()
        {
            if (d.Sites == null || d.Groups == null) return;
            foreach (CloudSite s in d.Sites.Where(x => x.Name == null && string.IsNullOrEmpty(x.Url) && x.Template == "Group"))
            {
                List<CloudGroup> l = d.Groups.Where(x => x.Unified && !string.IsNullOrEmpty(s.OwnerMail) && s.OwnerMail.Equals(x.Mail, StringComparison.OrdinalIgnoreCase)).ToList();
                if (l.Count == 0) l = d.Groups.Where(x => x.Unified && s.Owner == x.Name + " Owners").ToList();
                if (l.Count == 1) s.Name = l[0].Name;
            }
        }

        void Join()
        {
            NameGroupSites();
            // when the tenant hides names in reports, the name columns hold hashes, which can't be matched to users
            d.NamesHidden = d.Sites != null && d.Sites.Any(x => CloudText.IsConcealed(x.Id)) || d.Mailboxes != null && d.Mailboxes.Count > 0 && d.Mailboxes.All(m => m.Owner.IndexOf('@') < 0)
                || d.Drives != null && d.Drives.Count > 0 && d.Drives.All(x => x.Owner.IndexOf('@') < 0);
            if (d.NamesHidden)
                d.Error("Names in usage reports", "The tenant hides user, group and site names in reports, so mailbox, OneDrive and site problems can't be tied to a name. To show them: " + CloudText.ShowNames);
            if (d.Teams != null) foreach (CloudTeam t in d.Teams) t.ActiveOwners = t.OwnerIds.Count;
            if (d.Mailboxes != null) foreach (Mailbox m in d.Mailboxes) m.Shared = IsShared(null, m);
            JoinDirectory();
            if (d.Users == null) { JoinActivity(null); return; }

            Dictionary<string, CloudUser> byId = new Dictionary<string, CloudUser>(StringComparer.OrdinalIgnoreCase), byUpn = new Dictionary<string, CloudUser>(StringComparer.OrdinalIgnoreCase);
            foreach (CloudUser u in d.Users) { byId[u.Id ?? ""] = u; byUpn[u.Upn] = u; }
            CloudUser x1;
            JoinActivity(byUpn);
            if (registration != null)
                foreach (JNode n in registration)
                    if (byId.TryGetValue(n["id"].Str ?? "", out x1)) { x1.MfaCapable = n["isMfaCapable"].Bool; x1.Methods = n["methodsRegistered"].Strings; }
            if (risky != null)
                foreach (JNode n in risky)
                    if (byId.TryGetValue(n["id"].Str ?? "", out x1)) { x1.RiskState = n["riskState"].Str; x1.RiskLevel = n["riskLevel"].Str; }
            if (d.Roles != null)
                foreach (CloudRole r in d.Roles)
                    foreach (string id in r.UserIds)
                        if (byId.TryGetValue(id ?? "", out x1)) x1.Roles.Add(r.Name);
            if (d.Mailboxes != null) foreach (Mailbox m in d.Mailboxes) if (byUpn.TryGetValue(m.Owner, out x1)) { x1.Mailbox = m; m.Shared = IsShared(x1, m); }
            if (d.Drives != null) foreach (CloudDrive m in d.Drives) if (byUpn.TryGetValue(m.Owner, out x1)) x1.Drive = m;
            if (d.Devices != null) foreach (CloudDevice m in d.Devices) if (byUpn.TryGetValue(m.Owner, out x1)) x1.Devices.Add(m);
            if (d.Teams != null)
                foreach (CloudTeam t in d.Teams)
                    t.ActiveOwners = t.OwnerIds.Count(o => !byId.TryGetValue(o ?? "", out x1) || x1.Enabled);
        }
    }
}
