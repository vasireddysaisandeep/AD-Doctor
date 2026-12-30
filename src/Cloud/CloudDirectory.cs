using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ADDoctor.Cloud
{
    // The directory in detail, for the reports: profile fields, groups with their members, devices, apps, subscriptions and deleted objects.
    // The data, the reading and the join are kept together here; the rest of each class is in its own file.

    public partial class CloudUser
    {
        public string Department, JobTitle, Office, City, State, Country, Company, EmployeeId, EmployeeType, Mail, Mobile, Invitation, PasswordPolicies, DefaultMethod;
        public DateTime? PasswordChanged, Hired, InvitationChanged;
        public bool? MfaRegistered, Passwordless, SsprEnabled, SsprRegistered;
        public List<string> DirectSkus = new List<string>(), GroupSkus = new List<string>();   // how a license was given: to the person or through a group
        public CloudUser Manager;
        public List<CloudUser> Team = new List<CloudUser>();                                    // direct reports
        public List<CloudGroup> Groups = new List<CloudGroup>(), Owned = new List<CloudGroup>();
        public List<EntraDevice> Registered = new List<EntraDevice>();
        public bool NeverExpires { get { return Has("DisablePasswordExpiration"); } }
        public bool WeakAllowed { get { return Has("DisableStrongPassword"); } }
        bool Has(string policy) { return (PasswordPolicies ?? "").IndexOf(policy, StringComparison.OrdinalIgnoreCase) >= 0; }
    }

    public class CloudGroup
    {
        public string Id, Name, Description, Mail, Visibility, Rule;
        public DateTime? Created, Expires, Renewed;
        public bool Unified, Dynamic, RulePaused, IsTeam, MailEnabled, Security, Synced, RoleAssignable;
        public List<string> OwnerIds = new List<string>(), SkuIds = new List<string>();
        public List<string> MemberIds;          // null: could not be read
        public bool MembersCut;                 // only the first members were read
        public int NestedGroups, OtherMembers;  // OtherMembers: devices, apps and contacts
        public List<CloudUser> Owners = new List<CloudUser>(), Members = new List<CloudUser>();
        public string Kind { get { return Unified ? "Microsoft 365" : !MailEnabled ? "Security" : Security ? "Mail-enabled security" : "Distribution"; } }
        public int Guests { get { return Members.Count(m => m.Guest); } }
    }

    /// <summary>A device known to Entra ID. Intune's own list is CloudDevice.</summary>
    public class EntraDevice
    {
        public string Name, Os, Version, Trust, Ownership, Maker, Model;
        public bool Enabled; public bool? Compliant, Managed;
        public DateTime? Registered, LastSignIn;
        public List<string> OwnerIds = new List<string>();
        public List<CloudUser> Owners = new List<CloudUser>();
        public string Join
        {
            get
            {
                switch (Trust)
                {
                    case "AzureAd": return "Entra joined";
                    case "ServerAd": return "Hybrid joined";
                    case "Workplace": return "Registered (personal)";
                    default: return "Unknown";
                }
            }
        }
    }

    public class AppCredential { public CloudApp App; public string Kind, Name; public DateTime? Start, End; }
    public class EnterpriseApp { public string Name, AppId, Type, Sso; public bool Enabled, Microsoft, AssignmentRequired; public DateTime? CredentialEnds; }
    /// <summary>A permission an app has by itself, without anybody signed in.</summary>
    public class AppRole { public string App, Api, Permission; public DateTime? Granted; }
    public class CloudSubscription { public string Part, Status; public bool Trial; public int Total; public DateTime? Created, Renews; public string Name { get { return SkuNames.Of(Part); } } }
    public class DeletedObject { public string Name, Address, Kind; public DateTime? Deleted; }
    public class CloudContact { public string Name, Mail, Company, JobTitle, Department, Phone; public bool Synced; }
    public class OfficeInstall { public string Owner, Name, Product; public long Windows, Mac, Ios, Android; public DateTime? Last; }
    /// <summary>Which programs or devices a person used with a service.</summary>
    public class ClientUse { public string Owner, Name; public DateTime? Last; public List<string> Clients = new List<string>(); }

    public partial class CloudData
    {
        public bool ManagersRead, MembersRead;
        public List<CloudGroup> Groups;
        public List<EntraDevice> EntraDevices;
        public List<AppCredential> Credentials;
        public List<EnterpriseApp> EnterpriseApps;
        public List<AppRole> AppRoles;
        public List<CloudSubscription> Subscriptions;
        public List<DeletedObject> DeletedUsers, DeletedGroups;
        public List<CloudContact> Contacts;
        public List<OfficeInstall> Installs;
        public List<ClientUse> MailApps, TeamsDevices;
        public Dictionary<string, CloudUser> ById = new Dictionary<string, CloudUser>(StringComparer.OrdinalIgnoreCase);

        public string SkuName(string id)
        {
            CloudSku s = Skus == null ? null : Skus.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            return s == null ? id : s.Name;
        }

        /// <summary>The person behind an ID; apps can be owners too, and have no user.</summary>
        public string NameOf(string id) { CloudUser u; return id != null && ById.TryGetValue(id, out u) ? u.Name : "Not a user"; }
    }

    public partial class CloudCollector
    {
        const int ExpandLimit = 20, MaxLargeGroups = 1000;   // Graph lists at most 20 members with a group; larger groups are read one by one
        const string ProfileFields = ",mail,department,jobTitle,officeLocation,city,state,country,companyName,employeeId,employeeType,employeeHireDate,mobilePhone," +
            "externalUserState,externalUserStateChangeDateTime,passwordPolicies,lastPasswordChangeDateTime";
        Dictionary<string, string> managers;
        Dictionary<string, List<JNode>> groupMembers;
        HashSet<string> cutGroups;

        KeyValuePair<string, Action>[] DirectoryParts()
        {
            return new KeyValuePair<string, Action>[]
            {
                Part("Managers", ReadManagers), Part("Group members", ReadMembers), Part("Entra devices", ReadEntraDevices), Part("Subscription renewals", ReadSubscriptions),
                Part("Deleted users", delegate { d.DeletedUsers = Deleted("user", "userPrincipalName"); }), Part("Deleted groups", delegate { d.DeletedGroups = Deleted("group", "mail"); }),
                Part("Mail contacts", ReadContacts), Part("Office activations", ReadInstalls),
                Part("Mail programs", delegate { d.MailApps = Clients(Usage("getEmailAppUsageUserDetail", CloudData.UsageDays), MailPrograms); }),
                Part("Teams devices", delegate { d.TeamsDevices = Clients(Usage("getTeamsDeviceUsageUserDetail", CloudData.UsageDays), TeamsPrograms); })
            };
        }

        static void ReadProfile(CloudUser u, JNode n)
        {
            u.Mail = n["mail"].Str; u.Department = n["department"].Str; u.JobTitle = n["jobTitle"].Str; u.Office = n["officeLocation"].Str;
            u.City = n["city"].Str; u.State = n["state"].Str; u.Country = n["country"].Str; u.Company = n["companyName"].Str;
            u.EmployeeId = n["employeeId"].Str; u.EmployeeType = n["employeeType"].Str; u.Hired = n["employeeHireDate"].Date; u.Mobile = n["mobilePhone"].Str;
            u.Invitation = n["externalUserState"].Str; u.InvitationChanged = n["externalUserStateChangeDateTime"].Date;
            u.PasswordPolicies = n["passwordPolicies"].Str; u.PasswordChanged = n["lastPasswordChangeDateTime"].Date;
            foreach (JNode a in n["licenseAssignmentStates"].Items)
            {
                string sku = a["skuId"].Str, group = a["assignedByGroup"].Str;
                if (sku == null || !u.SkuIds.Contains(sku)) continue;
                List<string> l = string.IsNullOrEmpty(group) ? u.DirectSkus : u.GroupSkus;
                if (!l.Contains(sku)) l.Add(sku);
            }
        }

        void ReadManagers()
        {
            Dictionary<string, string> m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (JNode n in All("/users?$select=id&$expand=manager($select=id)&$top=999", "Managers"))
                if (n["manager"]["id"].Str != null) m[n["id"].Str ?? ""] = n["manager"]["id"].Str;
            managers = m;
        }

        void ReadGroups()
        {
            List<CloudGroup> l = new List<CloudGroup>();
            foreach (JNode n in All("/groups?$select=id,displayName,description,mail,visibility,createdDateTime,expirationDateTime,renewedDateTime,groupTypes,mailEnabled,securityEnabled," +
                "isAssignableToRole,membershipRule,membershipRuleProcessingState,onPremisesSyncEnabled,resourceProvisioningOptions,assignedLicenses&$expand=owners($select=id)", "Groups"))
            {
                List<string> types = n["groupTypes"].Strings;
                CloudGroup x = new CloudGroup
                {
                    Id = n["id"].Str ?? "", Description = n["description"].Str, Mail = n["mail"].Str, Visibility = n["visibility"].Str, Created = n["createdDateTime"].Date,
                    Expires = n["expirationDateTime"].Date, Renewed = n["renewedDateTime"].Date, Unified = types.Contains("Unified"), Dynamic = types.Contains("DynamicMembership"),
                    MailEnabled = n["mailEnabled"].Bool == true, Security = n["securityEnabled"].Bool == true, RoleAssignable = n["isAssignableToRole"].Bool == true, Rule = n["membershipRule"].Str,
                    RulePaused = n["membershipRuleProcessingState"].Str == "Paused", Synced = n["onPremisesSyncEnabled"].Bool == true,
                    IsTeam = n["resourceProvisioningOptions"].Strings.Contains("Team")
                };
                x.Name = n["displayName"].Str ?? x.Id;
                foreach (JNode o in n["owners"].Items) x.OwnerIds.Add(o["id"].Str);
                foreach (JNode o in n["assignedLicenses"].Items) x.SkuIds.Add(o["skuId"].Str);
                l.Add(x);
            }
            d.Groups = l.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        void ReadMembers()
        {
            Dictionary<string, List<JNode>> all = new Dictionary<string, List<JNode>>(StringComparer.OrdinalIgnoreCase);
            foreach (JNode n in All("/groups?$select=id&$expand=members($select=id)", "Group members")) all[n["id"].Str ?? ""] = n["members"].Items;
            string[] large = all.Where(x => x.Value.Count >= ExpandLimit).Select(x => x.Key).ToArray();
            HashSet<string> cut = new HashSet<string>(large.Skip(MaxLargeGroups), StringComparer.OrdinalIgnoreCase);
            Parallel.ForEach(large.Take(MaxLargeGroups), new ParallelOptions { MaxDegreeOfParallelism = 3 }, delegate (string id)
            {
                if (cancel.IsCancellationRequested) return;
                bool more = false;
                List<JNode> m = null;
                try { m = g.All("/groups/" + id + "/members?$select=id&$top=999", MaxItems, out more); }
                catch (GraphException) { }   // deleted meanwhile, or hidden membership: the first 20 stay
                lock (all) { if (m != null) all[id] = m; if (m == null || more) cut.Add(id); }
            });
            cancel.ThrowIfCancellationRequested();
            if (cut.Count > 0) d.Error("Members of large groups", "For " + cut.Count + " large groups only some members were read, so their member counts are too low.");
            groupMembers = all; cutGroups = cut;
        }

        void ReadEntraDevices()
        {
            d.EntraDevices = All("/devices?$select=id,displayName,accountEnabled,operatingSystem,operatingSystemVersion,trustType,isCompliant,isManaged,deviceOwnership,manufacturer,model,registrationDateTime,approximateLastSignInDateTime&$expand=registeredOwners($select=id)", "Entra devices")
                .Select(n => new EntraDevice
                {
                    Name = n["displayName"].Str ?? "(no name)", Enabled = n["accountEnabled"].Bool == true, Os = n["operatingSystem"].Str, Version = n["operatingSystemVersion"].Str, Trust = n["trustType"].Str,
                    Compliant = n["isCompliant"].Bool, Managed = n["isManaged"].Bool, Ownership = n["deviceOwnership"].Str, Maker = n["manufacturer"].Str, Model = n["model"].Str,
                    Registered = n["registrationDateTime"].Date, LastSignIn = n["approximateLastSignInDateTime"].Date, OwnerIds = n["registeredOwners"].Items.Select(o => o["id"].Str).ToList()
                }).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        void ReadSubscriptions()
        {
            d.Subscriptions = All("/directory/subscriptions", "Subscription renewals").Select(n => new CloudSubscription
            {
                Part = n["skuPartNumber"].Str, Status = n["status"].Str, Trial = n["isTrial"].Bool == true, Total = n["totalLicenses"].Int, Created = n["createdDateTime"].Date, Renews = n["nextLifecycleDateTime"].Date
            }).OrderBy(s => s.Renews ?? DateTime.MaxValue).ToList();
        }

        List<DeletedObject> Deleted(string type, string address)
        {
            return All("/directory/deletedItems/microsoft.graph." + type + "?$select=id,displayName," + address + ",deletedDateTime" + (type == "group" ? ",groupTypes" : ",userType") + "&$top=999", "Deleted " + type + "s").Select(n => new DeletedObject
            {
                Name = n["displayName"].Str, Address = Undeleted(n[address].Str, n["id"].Str), Deleted = n["deletedDateTime"].Date,
                Kind = type == "group" ? (n["groupTypes"].Strings.Contains("Unified") ? "Microsoft 365" : "Security") : n["userType"].Str ?? "Member"
            }).OrderByDescending(x => x.Deleted).ToList();
        }

        /// <summary>Entra ID puts the object ID, without dashes, in front of the name of a deleted user. The name before that is more useful.</summary>
        static string Undeleted(string upn, string id)
        {
            string prefix = (id ?? "").Replace("-", "");
            return upn != null && prefix.Length == 32 && upn.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? upn.Substring(32) : upn;
        }

        void ReadContacts()
        {
            d.Contacts = All("/contacts?$select=id,displayName,mail,companyName,jobTitle,department,phones,onPremisesSyncEnabled&$top=999", "Mail contacts").Select(n => new CloudContact
            {
                Name = n["displayName"].Str, Mail = n["mail"].Str, Company = n["companyName"].Str, JobTitle = n["jobTitle"].Str, Department = n["department"].Str,
                Phone = n["phones"].Items.Select(p => p["number"].Str).FirstOrDefault(p => !string.IsNullOrEmpty(p)), Synced = n["onPremisesSyncEnabled"].Bool == true
            }).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        void ReadInstalls()
        {
            d.Installs = Csv.Read(g.Text("/reports/getOffice365ActivationsUserDetail")).Where(r => Col(r, "Product Type").Length > 0).Select(r => new OfficeInstall
            {
                Owner = CloudText.Shown(Col(r, "User Principal Name")), Name = CloudText.Shown(Col(r, "Display Name")), Product = SkuNames.Of(Col(r, "Product Type")), Last = JNode.ParseDate(Col(r, "Last Activated Date")),
                Windows = Num(r, "Windows"), Mac = Num(r, "Mac"), Ios = Num(r, "iOS"), Android = Num(r, "Android")
            }).ToList();
        }

        // column of the report > name on the screen
        static readonly string[] MailPrograms = { "Outlook For Windows|Outlook for Windows", "Outlook For Mac|Outlook for Mac", "Outlook For Mobile|Outlook mobile", "Outlook For Web|Outlook on the web",
            "Mail For Mac|Apple Mail", "Other For Mobile|Other mobile app", "POP3 App|POP3", "IMAP4 App|IMAP4", "SMTP App|SMTP" };
        static readonly string[] TeamsPrograms = { "Used Windows|Windows", "Used Mac|Mac", "Used Web|Web", "Used iOS|iPhone or iPad", "Used Android Phone|Android", "Used Linux|Linux", "Used Chrome OS|ChromeOS" };

        static List<ClientUse> Clients(List<Dictionary<string, string>> rows, string[] columns)
        {
            List<ClientUse> l = new List<ClientUse>();
            foreach (Dictionary<string, string> r in rows)
            {
                ClientUse c = new ClientUse { Owner = CloudText.Shown(Col(r, "User Principal Name")), Name = CloudText.Shown(Col(r, "Display Name")), Last = JNode.ParseDate(Col(r, "Last Activity Date")) };
                foreach (string column in columns)
                {
                    string[] p = column.Split('|');
                    string v = Col(r, p[0]);
                    if (v.Length > 0 && v != "0" && !v.Equals("No", StringComparison.OrdinalIgnoreCase) && !v.Equals("False", StringComparison.OrdinalIgnoreCase)) c.Clients.Add(p[1]);
                }
                l.Add(c);
            }
            return l;
        }

        // ------------------------------------------------------------ apps

        void ReadApps()
        {
            List<CloudApp> apps = new List<CloudApp>();
            List<AppCredential> credentials = new List<AppCredential>();
            foreach (JNode n in All("/applications?$select=id,appId,displayName,createdDateTime,signInAudience,web,spa,publicClient,passwordCredentials,keyCredentials&$expand=owners($select=id)", "App registrations"))
            {
                CloudApp a = new CloudApp { Name = n["displayName"].Str ?? "(no name)", AppId = n["appId"].Str, Created = n["createdDateTime"].Date, Audience = n["signInAudience"].Str };
                a.OwnerIds = n["owners"].Items.Select(o => o["id"].Str).ToList();
                a.Redirects = n["web"]["redirectUris"].Strings.Concat(n["spa"]["redirectUris"].Strings).Concat(n["publicClient"]["redirectUris"].Strings).ToList();
                JNode grant = n["web"]["implicitGrantSettings"];
                a.Implicit = grant["enableAccessTokenIssuance"].Bool == true || grant["enableIdTokenIssuance"].Bool == true;
                foreach (string kind in new string[] { "passwordCredentials", "keyCredentials" })
                    foreach (JNode c in n[kind].Items)
                    {
                        AppCredential x = new AppCredential { App = a, Kind = kind[0] == 'p' ? "Secret" : "Certificate", Name = c["displayName"].Str, Start = c["startDateTime"].Date, End = c["endDateTime"].Date };
                        credentials.Add(x);
                        a.Credentials++;
                        a.LastExpiry = Latest(a.LastExpiry, x.End);
                    }
                apps.Add(a);
            }
            d.Apps = apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            d.Credentials = credentials.OrderBy(c => c.End ?? DateTime.MaxValue).ToList();
        }

        // the services whose app permissions matter most: Microsoft Graph, Exchange Online and SharePoint Online
        static readonly string[] Apis = { "00000003-0000-0000-c000-000000000000", "00000002-0000-0ff1-ce00-000000000000", "00000003-0000-0ff1-ce00-000000000000" };

        void ReadAppRoles(ICollection<JNode> principals)
        {
            List<AppRole> l = new List<AppRole>();
            Dictionary<string, JNode> byId = new Dictionary<string, JNode>(StringComparer.OrdinalIgnoreCase);
            foreach (JNode n in principals) byId[n["id"].Str ?? ""] = n;
            foreach (JNode api in principals.Where(p => Apis.Contains(p["appId"].Str)))
            {
                string id = api["id"].Str;
                Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (JNode r in g.Get("/servicePrincipals/" + id + "?$select=id,appRoles")["appRoles"].Items) names[r["id"].Str ?? ""] = r["value"].Str;
                foreach (JNode n in All("/servicePrincipals/" + id + "/appRoleAssignedTo?$top=999", "Permissions of apps"))
                {
                    JNode app;
                    string role;
                    if (n["principalType"].Str != "ServicePrincipal" || !names.TryGetValue(n["appRoleId"].Str ?? "", out role)) continue;
                    if (byId.TryGetValue(n["principalId"].Str ?? "", out app) && app["appOwnerOrganizationId"].Str == MicrosoftTenant) continue;
                    l.Add(new AppRole { App = n["principalDisplayName"].Str, Api = api["displayName"].Str, Permission = role, Granted = n["createdDateTime"].Date });
                }
            }
            d.AppRoles = l.OrderBy(r => r.App, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Permission).ToList();
        }

        static EnterpriseApp Enterprise(JNode n)
        {
            EnterpriseApp a = new EnterpriseApp
            {
                Name = n["displayName"].Str ?? "(no name)", AppId = n["appId"].Str, Type = n["servicePrincipalType"].Str, Sso = n["preferredSingleSignOnMode"].Str, Enabled = n["accountEnabled"].Bool != false,
                Microsoft = n["appOwnerOrganizationId"].Str == MicrosoftTenant, AssignmentRequired = n["appRoleAssignmentRequired"].Bool == true
            };
            foreach (JNode c in n["passwordCredentials"].Items.Concat(n["keyCredentials"].Items)) a.CredentialEnds = Latest(a.CredentialEnds, c["endDateTime"].Date);
            return a;
        }

        // ------------------------------------------------------------ join

        List<CloudUser> People(IEnumerable<string> ids)
        {
            List<CloudUser> l = new List<CloudUser>();
            CloudUser u;
            foreach (string id in ids) if (d.ById.TryGetValue(id ?? "", out u)) l.Add(u);
            return l.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        void JoinDirectory()
        {
            if (d.Users != null) foreach (CloudUser u in d.Users) d.ById[u.Id ?? ""] = u;
            CloudUser a, b;
            if (managers != null && d.Users != null)
            {
                d.ManagersRead = true;
                foreach (KeyValuePair<string, string> m in managers)
                    if (d.ById.TryGetValue(m.Key, out a) && d.ById.TryGetValue(m.Value, out b)) { a.Manager = b; b.Team.Add(a); }
            }
            if (registration != null)
                foreach (JNode n in registration)
                    if (d.ById.TryGetValue(n["id"].Str ?? "", out a))
                    {
                        a.MfaRegistered = n["isMfaRegistered"].Bool; a.Passwordless = n["isPasswordlessCapable"].Bool;
                        a.SsprEnabled = n["isSsprEnabled"].Bool; a.SsprRegistered = n["isSsprRegistered"].Bool; a.DefaultMethod = n["userPreferredMethodForSecondaryAuthentication"].Str;
                    }
            if (d.Groups != null)
            {
                d.MembersRead = groupMembers != null && d.Users != null;
                foreach (CloudGroup x in d.Groups)
                {
                    x.Owners = People(x.OwnerIds);
                    foreach (CloudUser u in x.Owners) u.Owned.Add(x);
                    List<JNode> m;
                    if (groupMembers == null || !groupMembers.TryGetValue(x.Id, out m)) continue;
                    x.MemberIds = m.Select(n => n["id"].Str).ToList();
                    x.MembersCut = cutGroups.Contains(x.Id);
                    x.Members = People(x.MemberIds);
                    x.NestedGroups = m.Count(n => (n["@odata.type"].Str ?? "").EndsWith("group", StringComparison.OrdinalIgnoreCase));
                    x.OtherMembers = Math.Max(0, m.Count - x.Members.Count - x.NestedGroups);
                    foreach (CloudUser u in x.Members) u.Groups.Add(x);
                }
            }
            if (d.EntraDevices != null)
                foreach (EntraDevice x in d.EntraDevices)
                {
                    x.Owners = People(x.OwnerIds);
                    foreach (CloudUser u in x.Owners) u.Registered.Add(x);
                }
        }
    }
}
