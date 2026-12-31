using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ADDoctor.Cloud
{
    /// <summary>
    /// An invented tenant (contoso.com) that answers like Microsoft Graph. "View sample data" uses it to show the page before an
    /// app registration exists, and tests/CloudTests.cs runs the checks on it. No network is used.
    /// </summary>
    public partial class SampleTenant : IGraph, IDnsLookup
    {
        readonly DateTime now = DateTime.UtcNow;
        /// <summary>Answers by path (without the query). A test can replace one, or remove it to make the read fail with "access denied".</summary>
        public readonly Dictionary<string, string> Answers = new Dictionary<string, string>();
        public readonly Dictionary<string, List<string>> Dns = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public SampleTenant() { Fill(); }

        public JNode Get(string path) { return JNode.Parse(Text(path)); }
        public JNode Page(string path) { return Get(path); }

        public List<JNode> All(string path, int max, out bool truncated)
        {
            truncated = false;
            return Get(path)["value"].Items;
        }

        public string Text(string path)
        {
            string a, key = path.Split('?')[0];
            if (Answers.TryGetValue(key, out a)) return a;
            throw new GraphException(403, "Forbidden", "Insufficient privileges to complete the operation.");
        }

        public List<string> Query(string name, string type)
        {
            List<string> l;
            return Dns.TryGetValue(type + " " + name, out l) ? l : new List<string>();
        }

        // ------------------------------------------------------------ building blocks

        string Ago(double days) { return now.AddDays(-days).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture); }
        string Day(double daysAgo) { return now.AddDays(-daysAgo).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        /// <summary>JSON written with single quotes, so it stays readable here.</summary>
        static string J(string s) { return s.Replace('\'', '"'); }
        static string List(IEnumerable<string> items) { return "{\"value\":[" + string.Join(",", items.ToArray()) + "]}"; }
        static string List(params string[] items) { return List((IEnumerable<string>)items); }
        const long GB = 1073741824;

        const string E3 = "05e9a617-0261-4cee-bb44-138d3ef5d965", Bp = "cbdc14ab-d96c-4c30-b9f4-6ada7cdc1d46", Visio = "c5928f49-12ba-48f7-ada3-0d743a3601d5";

        class P { public string Id, Name, Upn, Extra; public string Dept, Job, City = "Seattle", Country = "United States", Boss; public bool On = true, Guest, Synced = true; public double Seen = 1; public string Sku = E3; }

        void Fill()
        {
            const string at = "@contoso.com";
            List<P> people = new List<P>
            {
                new P { Id = "u01", Name = "Adele Vance", Upn = "adele.vance" + at }, new P { Id = "u02", Name = "Alex Wilber", Upn = "alex.wilber" + at },
                new P { Id = "u03", Name = "Diego Siciliani", Upn = "diego.siciliani" + at, Seen = 140 }, new P { Id = "u04", Name = "Grady Archie", Upn = "grady.archie" + at },
                new P { Id = "u05", Name = "Isaiah Langer", Upn = "isaiah.langer" + at, On = false, Seen = 60 }, new P { Id = "u06", Name = "Johanna Lorenz", Upn = "johanna.lorenz" + at },
                new P { Id = "u07", Name = "Lee Gu", Upn = "lee.gu" + at }, new P { Id = "u08", Name = "Megan Bowen", Upn = "megan.bowen" + at },
                new P { Id = "u09", Name = "Miriam Graham", Upn = "miriam.graham" + at, Seen = -1 },
                new P { Id = "u10", Name = "Nestor Wilke", Upn = "nestor.wilke" + at, Extra = J(",'licenseAssignmentStates':[{'state':'Error','error':'CountViolation'}]") },
                new P { Id = "u11", Name = "Patti Fernandez", Upn = "patti.fernandez" + at, Extra = J(",'onPremisesProvisioningErrors':[{'category':'PropertyConflict','propertyCausingError':'ProxyAddresses','value':'SMTP:info@contoso.com'}]") },
                new P { Id = "u12", Name = "Pradeep Gupta", Upn = "pradeep.gupta" + at }, new P { Id = "a01", Name = "Admin (Megan Bowen)", Upn = "adm-megan@contoso.onmicrosoft.com", Synced = false, Sku = null },
                new P { Id = "a02", Name = "Admin (old MSP)", Upn = "adm-msp@contoso.onmicrosoft.com", Synced = false, Sku = null, Seen = 210 },
                new P { Id = "m01", Name = "Info", Upn = "info" + at, On = false, Synced = false, Sku = null, Seen = -1 },
                new P { Id = "g01", Name = "Sam Rivera", Upn = "sam.rivera_fabrikam.com#EXT#@contoso.onmicrosoft.com", Guest = true, Synced = false, Sku = null, Seen = 200 }
            };
            string[] profile = { "u01|Sales|Account Manager|u08", "u02|Marketing|Marketing Assistant|u08", "u03|HR|HR Manager|u12", "u04|IT|Designer|u12", "u05|Finance|Accountant|u11", "u06|Legal|Senior Counsel|u11", "u07|IT|Director|u12",
                "u08|Marketing|Marketing Manager|u11", "u09|Sales|Sales Manager|u08", "u10|Sales|Account Manager|u05", "u11|Management|President|", "u12|IT|IT Manager|u11" };
            foreach (string line in profile)
            {
                string[] f = line.Split('|');
                P p = people.First(x => x.Id == f[0]);
                p.Dept = f[1]; p.Job = f[2]; p.Boss = f[3].Length == 0 ? null : f[3];
                if (p.Id == "u04" || p.Id == "u06" || p.Id == "u10") { p.City = "London"; p.Country = "United Kingdom"; }
            }
            Answers["/organization"] = List(J("{'id':'00000000-0000-0000-0000-000000000000','displayName':'Contoso (sample data)','onPremisesSyncEnabled':true,'onPremisesLastSyncDateTime':'" + Ago(0.4) + "'}"));
            Answers["/users"] = List(people.Select(p => J("{'id':'" + p.Id + "','displayName':'" + p.Name + "','userPrincipalName':'" + p.Upn + "','accountEnabled':" + (p.On ? "true" : "false") +
                ",'userType':'" + (p.Guest ? "Guest" : "Member") + "','createdDateTime':'" + Ago(p.Id == "u10" ? 27 : 700) + "','usageLocation':'US','onPremisesSyncEnabled':" + (p.Synced ? "true" : "null") +
                ",'assignedLicenses':[" + (p.Sku == null ? "" : "{'skuId':'" + p.Sku + "'}") + "]" +
                (p.Seen < 0 ? "" : ",'signInActivity':{'lastSuccessfulSignInDateTime':'" + Ago(p.Seen) + "'}")) + (p.Extra ?? "") + J(p.Extra != null && p.Extra.Contains("licenseAssignmentStates") || p.Sku == null ? "" : ",'licenseAssignmentStates':[{'skuId':'" + p.Sku + "','assignedByGroup':" + (p.Dept == "Sales" ? "'t1'" : "null") + ",'state':'Active','error':'None'}]") +
                J((p.Dept == null ? "" : ",'department':'" + p.Dept + "','jobTitle':'" + p.Job + "','city':'" + p.City + "','country':'" + p.Country + "','companyName':'Contoso','employeeId':'10" + p.Id.Substring(1) + "','employeeType':'Employee','officeLocation':'" + p.City.Substring(0, 3).ToUpperInvariant() + " 1'") +
                (p.Guest ? ",'mail':'sam.rivera@fabrikam.com','externalUserState':'PendingAcceptance','externalUserStateChangeDateTime':'" + Ago(700) + "'" : ",'mail':'" + p.Upn + "'") + ",'lastPasswordChangeDateTime':'" + Ago(p.Id == "u09" ? 700 : 9 + 31 * people.IndexOf(p)) + "','passwordPolicies':'" + (p.Id[0] == 'a' ? "DisablePasswordExpiration" : "None") + "'") +
                (p.Boss == null ? "" : J(",'manager':{'id':'" + p.Boss + "'}")) + "}"));

            HashSet<string> noMfa = new HashSet<string> { "a02", "u04", "u09", "m01" };
            Answers["/reports/authenticationMethods/userRegistrationDetails"] = List(people.Select(p => J("{'id':'" + p.Id + "','isMfaCapable':" + (noMfa.Contains(p.Id) ? "false" : "true") +
                ",'methodsRegistered':[" + (noMfa.Contains(p.Id) ? "" : p.Id == "u02" ? "'mobilePhone'" : p.Id == "u07" ? "'microsoftAuthenticatorPush','fido2SecurityKey'" : "'microsoftAuthenticatorPush','softwareOneTimePasscode'") + "]" +
                ",'isMfaRegistered':" + (noMfa.Contains(p.Id) ? "false" : "true") + ",'isPasswordlessCapable':" + (p.Id == "u07" ? "true" : "false") + ",'isSsprEnabled':" + (p.Guest ? "false" : "true") + ",'isSsprRegistered':" + (noMfa.Contains(p.Id) || p.Id == "u12" ? "false" : "true") +
                ",'userPreferredMethodForSecondaryAuthentication':'" + (noMfa.Contains(p.Id) ? "none" : p.Id == "u02" ? "sms" : "push") + "'}")));
            Answers["/directoryRoles"] = List(J("{'id':'r1','displayName':'Global Administrator','roleTemplateId':'62e90394-69f5-4237-9190-012177145e10'}"),
                J("{'id':'r2','displayName':'Exchange Administrator','roleTemplateId':'29232cdf-9323-42fd-ade2-1d097af3e4de'}"));
            Answers["/directoryRoles/r1/members"] = List(J("{'@odata.type':'#microsoft.graph.user','id':'a01'}"), J("{'@odata.type':'#microsoft.graph.user','id':'a02'}"));
            Answers["/directoryRoles/r2/members"] = List(J("{'@odata.type':'#microsoft.graph.group','id':'grp1'}"));
            Answers["/groups/grp1/transitiveMembers"] = List(J("{'@odata.type':'#microsoft.graph.user','id':'u12'}"));
            Answers["/policies/identitySecurityDefaultsEnforcementPolicy"] = J("{'isEnabled':false}");
            Answers["/identity/conditionalAccess/policies"] = List(
                J("{'displayName':'MFA for admins','state':'enabled','conditions':{'clientAppTypes':['all'],'applications':{'includeApplications':['All']},'users':{'includeUsers':[],'includeRoles':['62e90394-69f5-4237-9190-012177145e10']}},'grantControls':{'operator':'OR','builtInControls':['mfa']}}"),
                J("{'displayName':'Block legacy authentication','state':'enabledForReportingButNotEnforced','conditions':{'clientAppTypes':['exchangeActiveSync','other'],'applications':{'includeApplications':['All']},'users':{'includeUsers':['All']}},'grantControls':{'operator':'OR','builtInControls':['block']}}"));
            Answers["/policies/authorizationPolicy"] = J("{'allowInvitesFrom':'everyone','guestUserRoleId':'10dae51f-b6af-4016-8d66-8c2a99b929b3','defaultUserRolePermissions':{'allowedToCreateApps':true,'permissionGrantPoliciesAssigned':['ManagePermissionGrantsForSelf.microsoft-user-default-legacy']}}");
            Answers["/identityProtection/riskyUsers"] = List(J("{'id':'u07','userPrincipalName':'lee.gu@contoso.com','riskState':'atRisk','riskLevel':'high'}"));
            Answers["/applications"] = List(J("{'appId':'a1','displayName':'Payroll connector','createdDateTime':'" + Ago(640) + "','signInAudience':'AzureADMyOrg','web':{'redirectUris':['https://payroll.contoso.com/signin'],'implicitGrantSettings':{'enableIdTokenIssuance':true}},'owners':[{'id':'u12'}],'passwordCredentials':[{'displayName':'prod','startDateTime':'" + Ago(353) + "','endDateTime':'" + Ago(-12) + "'}],'keyCredentials':[]}"),
                J("{'appId':'a2','displayName':'Old intranet','createdDateTime':'" + Ago(1500) + "','signInAudience':'AzureADMultipleOrgs','web':{'redirectUris':['http://intranet.contoso.com/login']},'owners':[],'passwordCredentials':[{'startDateTime':'" + Ago(1400) + "','endDateTime':'" + Ago(300) + "'}],'keyCredentials':[]}"), J("{'appId':'a3','displayName':'Backup','createdDateTime':'" + Ago(20) + "','signInAudience':'AzureADMyOrg','owners':[{'id':'u12'},{'id':'u07'}],'passwordCredentials':[],'keyCredentials':[{'displayName':'CN=backup','startDateTime':'" + Ago(20) + "','endDateTime':'" + Ago(-400) + "'}]}"));
            Answers["/servicePrincipals"] = List(J("{'id':'sp1','appId':'e1','servicePrincipalType':'Application','accountEnabled':true,'displayName':'MailMerge Pro','appOwnerOrganizationId':'11111111-1111-1111-1111-111111111111'}"),
                J("{'id':'sp2','appId':'e2','servicePrincipalType':'Application','accountEnabled':true,'displayName':'Microsoft Graph Command Line Tools','appOwnerOrganizationId':'f8cdef31-a31e-4b4a-93e4-5f571e91255a'}"),
                J("{'id':'sp3','appId':'a3','servicePrincipalType':'Application','accountEnabled':true,'displayName':'Backup','appRoleAssignmentRequired':true,'appOwnerOrganizationId':'00000000-0000-0000-0000-000000000000'}"),
                J("{'id':'sp4','appId':'e4','servicePrincipalType':'Application','accountEnabled':true,'displayName':'Expense Desk','preferredSingleSignOnMode':'saml','appRoleAssignmentRequired':true,'appOwnerOrganizationId':'22222222-2222-2222-2222-222222222222','keyCredentials':[{'endDateTime':'" + Ago(-200) + "'}]}"),
                J("{'id':'sp5','appId':'e5','servicePrincipalType':'Application','accountEnabled':false,'displayName':'Trial Survey','appOwnerOrganizationId':'33333333-3333-3333-3333-333333333333'}"),
                J("{'id':'spg','appId':'00000003-0000-0000-c000-000000000000','servicePrincipalType':'Application','accountEnabled':true,'displayName':'Microsoft Graph','appOwnerOrganizationId':'f8cdef31-a31e-4b4a-93e4-5f571e91255a'}"));
            Answers["/servicePrincipals/spg"] = J("{'id':'spg','appRoles':[{'id':'r-sites','value':'Sites.Read.All'},{'id':'r-mail','value':'Mail.ReadWrite'}]}");
            Answers["/servicePrincipals/spg/appRoleAssignedTo"] = List(J("{'principalType':'ServicePrincipal','principalId':'sp3','principalDisplayName':'Backup','appRoleId':'r-sites','createdDateTime':'" + Ago(20) + "'}"),
                J("{'principalType':'ServicePrincipal','principalId':'sp3','principalDisplayName':'Backup','appRoleId':'r-mail','createdDateTime':'" + Ago(20) + "'}"), J("{'principalType':'ServicePrincipal','principalId':'sp2','principalDisplayName':'Microsoft tool','appRoleId':'r-mail'}"));
            Answers["/oauth2PermissionGrants"] = List(J("{'clientId':'sp1','consentType':'Principal','principalId':'u02','scope':' User.Read Mail.ReadWrite Mail.Send'}"),
                J("{'clientId':'sp2','consentType':'AllPrincipals','scope':'Directory.ReadWrite.All'}"));
            Answers["/subscribedSkus"] = List(
                J("{'skuId':'" + E3 + "','skuPartNumber':'SPE_E3','capabilityStatus':'Enabled','consumedUnits':12,'prepaidUnits':{'enabled':12,'suspended':0,'warning':0},'servicePlans':[{'servicePlanName':'AAD_PREMIUM'},{'servicePlanName':'EXCHANGE_S_ENTERPRISE'}]}"),
                J("{'skuId':'" + Visio + "','skuPartNumber':'VISIOCLIENT','capabilityStatus':'Warning','consumedUnits':3,'prepaidUnits':{'enabled':0,'suspended':0,'warning':5},'servicePlans':[]}"),
                J("{'skuId':'" + Bp + "','skuPartNumber':'SPB','capabilityStatus':'Enabled','consumedUnits':4,'prepaidUnits':{'enabled':25,'suspended':0,'warning':0},'servicePlans':[{'servicePlanName':'AAD_PREMIUM'}]}"));
            Answers["/domains"] = List(J("{'id':'contoso.com','isVerified':true,'isDefault':true,'supportedServices':['Email','OfficeCommunicationsOnline']}"),
                J("{'id':'contoso-mail.com','isVerified':true,'isDefault':false,'supportedServices':['Email']}"), J("{'id':'contoso.onmicrosoft.com','isVerified':true,'isDefault':false,'supportedServices':['Email']}"));
            Dns["MX contoso.com"] = new List<string> { "contoso-com.mail.protection.outlook.com" };
            Dns["TXT contoso.com"] = new List<string> { "MS=ms12345678", "v=spf1 include:spf.protection.outlook.com -all" };
            Dns["TXT _dmarc.contoso.com"] = new List<string> { "v=DMARC1; p=none; rua=mailto:dmarc@contoso.com" };
            Dns["CNAME selector1._domainkey.contoso.com"] = new List<string> { "selector1-contoso-com._domainkey.contoso.onmicrosoft.com" };
            Dns["MX contoso-mail.com"] = new List<string> { "contosomail-com.mail.protection.outlook.com" };

            StringBuilder box = new StringBuilder("\uFEFFReport Refresh Date,User Principal Name,Display Name,Is Deleted,Deleted Date,Created Date,Last Activity Date,Item Count,Storage Used (Byte),Issue Warning Quota (Byte),Prohibit Send Quota (Byte),Prohibit Send/Receive Quota (Byte),Deleted Item Count,Deleted Item Size (Byte),Has Archive,Report Period\r\n");
            StringBuilder drive = new StringBuilder("Report Refresh Date,Site URL,Owner Display Name,Is Deleted,Last Activity Date,File Count,Active File Count,Storage Used (Byte),Storage Allocated (Byte),Owner Principal Name,Report Period\r\n");
            int i = 0;
            foreach (P p in people.Where(x => x.Sku != null || x.Id == "m01"))
            {
                double used = p.Id == "u08" ? 99.2 : p.Id == "u01" ? 98.3 : 6 + 3.7 * i;
                box.Append(Day(2) + "," + p.Upn + "," + p.Name + ",False,," + Day(700) + "," + Day(Math.Max(1, p.Seen)) + "," + (4000 + 911 * i) + "," + (long)(used * GB) + "," + 98 * GB + "," + 99 * GB + "," + 100 * GB + ",12,1048576," + (i % 3 == 0 ? "True" : "False") + ",180\r\n");
                if (p.Sku == null) continue;   // a shared mailbox has no OneDrive
                double files = p.Id == "u06" ? 1003 : 20 + 31 * i;
                drive.Append(Day(2) + ",https://contoso-my.sharepoint.com/personal/" + p.Upn.Replace('@', '_').Replace('.', '_') + "," + p.Name + ",False," + Day(Math.Max(1, p.Seen)) + "," + (800 + 77 * i) + ",20," + (long)(files * GB) + "," + 1024 * GB + "," + p.Upn + ",180\r\n");
                i++;
            }
            Answers["/reports/getMailboxUsageDetail(period='D180')"] = box.ToString();
            Answers["/reports/getOneDriveUsageAccountDetail(period='D180')"] = drive.ToString();
            Answers["/reports/getSharePointSiteUsageDetail(period='D180')"] = "Report Refresh Date,Site Id,Site URL,Owner Display Name,Is Deleted,Last Activity Date,File Count,Active File Count,Page View Count,Visited Page Count,Storage Used (Byte),Storage Allocated (Byte),Root Web Template,Owner Principal Name,Report Period\r\n" +
                Day(2) + ",s1,https://contoso.sharepoint.com/sites/Finance,\"Fernandez, Patti\",False," + Day(1) + ",18211,300,90,12," + 950 * GB + "," + 1024 * GB + ",Group,patti.fernandez@contoso.com,180\r\n" +
                Day(2) + ",s2,https://contoso.sharepoint.com/sites/Merger2023,Lee Gu,False,,4022,0,0,0," + 41 * GB + "," + 25600 * GB + ",Team Site,lee.gu@contoso.com,180\r\n" +
                Day(2) + ",s3,https://contoso.sharepoint.com/sites/HR,Megan Bowen,False," + Day(3) + ",902,40,33,9," + 12 * GB + "," + 25600 * GB + ",Group,megan.bowen@contoso.com,180\r\n";
            Answers["/sites"] = List(J("{'id':'contoso.sharepoint.com,s1,w1','displayName':'Finance','webUrl':'https://contoso.sharepoint.com/sites/Finance'}"),
                J("{'id':'contoso.sharepoint.com,s2,w2','displayName':'Merger 2023','webUrl':'https://contoso.sharepoint.com/sites/Merger2023'}"), J("{'id':'contoso.sharepoint.com,s3,w3','displayName':'Human Resources','webUrl':'https://contoso.sharepoint.com/sites/HR'}"));
            Answers["/admin/sharepoint/settings"] = J("{'sharingCapability':'externalUserAndGuestSharing','isResharingByExternalUsersEnabled':true,'isLegacyAuthProtocolsEnabled':true,'deletedUserPersonalSiteRetentionPeriodInDays':30,'idleSessionSignOut':{'isEnabled':false}}");
            FillDirectory();
            FillAccess(people);
            Answers["/reports/getTeamsTeamActivityDetail(period='D90')"] = "Report Refresh Date,Team Name,Team Id,Team Type,Last Activity Date,Report Period,Active Users,Active Channels,Guests\r\n" +
                Day(2) + ",Sales,t1,Private," + Day(2) + ",90,8,3,1\r\n" + Day(2) + ",Project Orion,t2,Private,,90,0,0,2\r\n" + Day(2) + ",All Company,t3,Public," + Day(4) + ",90,11,2,0\r\n";

            Answers["/deviceManagement/managedDevices"] = List(Device("LT-ADELE", "adele.vance", "Windows", "10.0.26100.4349", "compliant", 0.3, true), Device("LT-ALEX", "alex.wilber", "Windows", "10.0.19045.5965", "noncompliant", 1, false),
                Device("LT-GRADY", "grady.archie", "Windows", "10.0.22631.5472", "compliant", 0.6, true), Device("MBP-LEE", "lee.gu", "macOS", "15.5 (24F74)", "compliant", 2, true),
                Device("iPhone Megan", "megan.bowen", "iOS", "18.5", "compliant", 0.2, true), Device("LT-DIEGO", "diego.siciliani", "Windows", "10.0.22631.3007", "unknown", 139, true));
            Answers["/deviceManagement/deviceCompliancePolicies"] = List(J("{'@odata.type':'#microsoft.graph.windows10CompliancePolicy','displayName':'Windows baseline','assignments':[{'id':'1'}]}"),
                J("{'@odata.type':'#microsoft.graph.iosCompliancePolicy','displayName':'iPhone draft','assignments':[]}"));
            Answers["/deviceManagement"] = J("{'settings':{'secureByDefault':false}}");
            Answers["/deviceManagement/applePushNotificationCertificate"] = J("{'appleIdentifier':'it@contoso.com','expirationDateTime':'" + Ago(-19) + "'}");
            Answers["/deviceAppManagement/vppTokens"] = List();
            Answers["/admin/serviceAnnouncement/healthOverviews"] = List(J("{'service':'Exchange Online','status':'serviceDegradation'}"), J("{'service':'Microsoft Entra','status':'serviceOperational'}"),
                J("{'service':'Microsoft Intune','status':'serviceOperational'}"), J("{'service':'Microsoft Teams','status':'serviceOperational'}"), J("{'service':'SharePoint Online','status':'serviceOperational'}"));
            Answers["/admin/serviceAnnouncement/issues"] = List(J("{'id':'EX000001','service':'Exchange Online','title':'Some users may see delays when sending mail (sample)','impactDescription':'Mail to outside recipients may arrive up to 30 minutes late.','status':'serviceDegradation','classification':'incident','startDateTime':'" + Ago(0.2) + "','lastModifiedDateTime':'" + Ago(0.05) + "'}"));
            FillActivity(people.Where(p => p.Sku != null).ToList());
            Answers["/security/secureScores"] = List(J("{'currentScore':118.5,'maxScore':243,'controlScores':[{'controlName':'mdo_safeattachments','score':0},{'controlName':'exo_mailboxaudit','score':3},{'controlName':'meeting_restrictanonymousjoin','score':0},{'controlName':'spo_idle','score':0}]}"));
            Answers["/security/secureScoreControlProfiles"] = List(
                J("{'id':'mdo_safeattachments','title':'Ensure Safe Attachments policy is enabled','service':'MDO','maxScore':8,'remediation':'<p>In the Microsoft Defender portal:</p><ol><li>Open <b>Safe Attachments</b> under Threat policies.</li><li>Create a policy for all domains and choose Block.</li></ol>','remediationImpact':'Mail with attachments can arrive a few minutes later.','actionUrl':'https://security.microsoft.com/safeattachmentv2'}"),
                J("{'id':'exo_mailboxaudit','title':'Ensure mailbox auditing is on','service':'EXO','maxScore':3,'remediation':'Turn on auditing.'}"),
                J("{'id':'meeting_restrictanonymousjoin','title':'Restrict anonymous users from joining meetings','service':'MS Teams','maxScore':1,'remediation':'<p>Teams admin center &gt; Meetings &gt; Meeting policies: turn off anonymous join.</p>'}"),
                J("{'id':'spo_idle','title':'Sign out inactive users in SharePoint','service':'SPO','maxScore':1,'remediation':'Turn it on.','controlStateUpdates':[{'state':'Ignored','updatedDateTime':'" + Ago(30) + "'}]}"));
        }

        /// <summary>Groups with members, Entra devices, subscriptions, deleted objects, contacts, Office activations.</summary>
        void FillDirectory()
        {
            const string user = "#microsoft.graph.user", m365 = "'groupTypes':['Unified'],'mailEnabled':true,'securityEnabled':false", team = m365 + ",'resourceProvisioningOptions':['Team']", security = "'groupTypes':[],'mailEnabled':false,'securityEnabled':true";
            Func<string, string, string, double, string, string, string, string> group = delegate (string id, string name, string kind, double days, string owners, string members, string more)
            {
                Func<string, string> refs = l => string.Join(",", l.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => "{'@odata.type':'" + (x[0] == 't' ? "#microsoft.graph.group" : x[0] == 'd' ? "#microsoft.graph.device" : user) + "','id':'" + x + "'}").ToArray());
                return J("{'id':'" + id + "','displayName':'" + name + "'," + kind + ",'createdDateTime':'" + Ago(days) + "','owners':[" + refs(owners) + "],'members':[" + refs(members) + "]" + more + "}");
            };
            Answers["/groups"] = List(
                group("t1", "Sales", team, 500, "u01 u08", "u01 u08 u09 u10 g01", ",'visibility':'Private','mail':'sales@contoso.com','description':'Sales team, customers and offers','assignedLicenses':[{'skuId':'" + E3 + "'}],'expirationDateTime':'" + Ago(-22) + "'"),
                group("t2", "Project Orion", team, 500, "u05", "u05 u07 g01", ",'visibility':'Private','mail':'orion@contoso.com'"),
                group("t3", "All Company", team, 900, "u08", "u01 u02 u03 u04 u05 u06 u07 u08 u09 u10 u11 u12", ",'visibility':'Public','mail':'all@contoso.com','description':'News for everyone'"),
                group("t4", "Finance reports", m365, 14, "u11", "u11 u06", ",'visibility':'Public','mail':'finance-reports@contoso.com'"),
                group("t5", "VPN users", security, 1100, "", "u01 u02 u05 u12", ",'onPremisesSyncEnabled':true"),
                group("t6", "Exchange admins", security, 400, "u12", "u12", ",'isAssignableToRole':true"),
                group("t7", "All IT staff", "'groupTypes':['DynamicMembership'],'mailEnabled':false,'securityEnabled':true", 300, "u12", "u04 u07 u12", ",'membershipRule':'user.department -eq IT','membershipRuleProcessingState':'On'"),
                group("t8", "Printer access", security, 800, "", "t5 u03 d1", ""),
                group("t9", "Newsletter", "'groupTypes':[],'mailEnabled':true,'securityEnabled':false", 950, "u02", "u02 u08", ",'mail':'newsletter@contoso.com'"),
                group("t10", "Old project", security, 1300, "", "", ""));

            Func<string, string, string, string, string, double, double, string, string> device = (name, os, version, trust, owner, seen, registered, more) =>
                J("{'displayName':'" + name + "','accountEnabled':" + (name == "LT-OLD-03" ? "false" : "true") + ",'operatingSystem':'" + os + "','operatingSystemVersion':'" + version + "','trustType':'" + trust + "','registrationDateTime':'" + Ago(registered) + "','approximateLastSignInDateTime':'" + Ago(seen) + "','registeredOwners':[" + (owner == null ? "" : "{'id':'" + owner + "'}") + "]" + more + "}");
            const string good = ",'isManaged':true,'isCompliant':true,'deviceOwnership':'company'";
            Answers["/devices"] = List(device("LT-ADELE", "Windows", "10.0.26100.4349", "AzureAd", "u01", 0.3, 400, good), device("LT-ALEX", "Windows", "10.0.19045.5965", "ServerAd", "u02", 1, 900, ",'isManaged':true,'isCompliant':false,'deviceOwnership':'company'"), device("LT-GRADY", "Windows", "10.0.22631.5472", "AzureAd", "u04", 0.6, 300, good),
                device("MBP-LEE", "MacMDM", "15.5", "AzureAd", "u07", 2, 200, good), device("iPhone Megan", "iPhone", "18.5", "Workplace", "u08", 0.2, 11, good), device("Galaxy Johanna", "Android", "15", "Workplace", "u06", 3, 45, ""), device("LT-DIEGO", "Windows", "10.0.22631.3007", "ServerAd", "u03", 139, 700, ""), device("LT-OLD-03", "Windows", "10.0.18363.1", "ServerAd", null, 410, 1500, ""));

            Answers["/directory/subscriptions"] = List(J("{'skuPartNumber':'SPE_E3','status':'Enabled','isTrial':false,'totalLicenses':12,'createdDateTime':'" + Ago(720) + "','nextLifecycleDateTime':'" + Ago(-21) + "'}"), J("{'skuPartNumber':'SPB','status':'Enabled','isTrial':false,'totalLicenses':25,'createdDateTime':'" + Ago(300) + "','nextLifecycleDateTime':'" + Ago(-65) + "'}"),
                J("{'skuPartNumber':'VISIOCLIENT','status':'Warning','isTrial':false,'totalLicenses':5,'createdDateTime':'" + Ago(380) + "','nextLifecycleDateTime':'" + Ago(-15) + "'}"), J("{'skuPartNumber':'Microsoft_365_Copilot','status':'Enabled','isTrial':true,'totalLicenses':25,'createdDateTime':'" + Ago(9) + "','nextLifecycleDateTime':'" + Ago(-21) + "'}"));
            Answers["/directory/deletedItems/microsoft.graph.user"] = List(J("{'id':'11111111-2222-3333-4444-555555555555','displayName':'Joni Sherman','userPrincipalName':'11111111222233334444555555555555joni.sherman@contoso.com','userType':'Member','deletedDateTime':'" + Ago(6) + "'}"));
            Answers["/directory/deletedItems/microsoft.graph.group"] = List(J("{'id':'x','displayName':'Summer party','mail':'summer@contoso.com','groupTypes':['Unified'],'deletedDateTime':'" + Ago(17) + "'}"));
            Answers["/contacts"] = List(J("{'displayName':'Reception Northwind','mail':'reception@northwind.example','companyName':'Northwind','phones':[{'number':'+1 555 0100'}],'onPremisesSyncEnabled':true}"), J("{'displayName':'Print shop','mail':'orders@print.example','companyName':'Print shop'}"));
        }

        static string Report(string name, int days) { return "/reports/" + name + "(period='D" + days + "')"; }

        /// <summary>Sign-ins, audit events, usage, mail flow and alerts. The numbers come from fixed formulas, so every run looks the same.</summary>
        void FillActivity(List<P> staff)
        {
            List<string> signIns = new List<string>(), mail = new List<string>();
            List<P> active = staff.Where(p => p.On && p.Seen >= 0 && p.Seen < 30).ToList();
            string[] apps = { "Office 365 Exchange Online", "Microsoft Teams", "SharePoint Online", "Microsoft 365 web" };
            Func<P, double, string, int, string, string, string, string, string, string> signIn = delegate (P p, double days, string app, int code, string ip, string country, string city, string client, string risk)
            {
                return J("{'createdDateTime':'" + Ago(days) + "','userId':'" + p.Id + "','userPrincipalName':'" + p.Upn + "','appDisplayName':'" + app + "','ipAddress':'" + ip + "','clientAppUsed':'" + client + "','riskLevelDuringSignIn':'" + (risk ?? "none") +
                    "','riskState':'" + (risk == null ? "none" : "atRisk") + "','status':{'errorCode':" + code + ",'failureReason':'" + (code == 0 ? "" : "Sample error") + "'},'location':{'city':'" + city + "','countryOrRegion':'" + country + "'}}");
            };
            const string app0 = "Microsoft 365 web", modern = "Mobile Apps and Desktop clients";
            for (int day = 0; day < 7; day++)
                for (int i = 0; i < active.Count; i++)
                {
                    if (active[i].Id == "u04" && day < 3) continue;   // Grady can't get in any more, see below
                    for (int k = 0; k < 2 + (i + day) % 3; k++)
                        signIns.Add(signIn(active[i], day + 0.05 + 0.07 * k, apps[(i + k) % 4], 0, "198.51.100." + (10 + i), i % 4 == 3 ? "GB" : "US", i % 4 == 3 ? "London" : "Seattle", k % 2 == 0 ? "Browser" : modern, null));
                    if ((i + day) % 4 == 0) signIns.Add(signIn(active[i], day + 0.31, app0, 50074, "198.51.100." + (10 + i), "US", "Seattle", "Browser", null));
                    if ((i + 2 * day) % 5 == 0) signIns.Add(signIn(active[i], day + 0.32, app0, 50126, "198.51.100." + (10 + i), "US", "Seattle", "Browser", null));
                }
            P grady = staff.First(p => p.Id == "u04");
            for (int k = 0; k < 4; k++) signIns.Add(signIn(grady, 0.1 + 0.5 * k, "Microsoft Teams", 50072, "198.51.100.13", "US", "Seattle", "Browser", null));
            foreach (P p in staff) signIns.Add(signIn(p, 2.6, app0, 50126, "203.0.113.77", "NL", "Amsterdam", "Browser", null));   // one address tries everybody
            signIns.Add(signIn(staff.First(p => p.Id == "u01"), 1.2, "Office 365 Exchange Online", 0, "198.51.100.10", "US", "Seattle", "IMAP4", null));
            signIns.Add(signIn(staff.First(p => p.Id == "u07"), 1.4, app0, 0, "203.0.113.9", "BR", "Sao Paulo", "Browser", "high"));
            signIns.Add(signIn(staff.First(p => p.Id == "u12"), 1.9, "Payroll connector", 53003, "198.51.100.18", "US", "Seattle", "Browser", null));
            Answers["/auditLogs/signIns"] = List(signIns);

            Func<double, string, string, string, string, string, string, string> audit = delegate (double days, string category, string activity, string who, string target, string prop, string value)
            {
                return J("{'activityDateTime':'" + Ago(days) + "','category':'" + category + "','activityDisplayName':'" + activity + "','result':'success','initiatedBy':{'user':{'userPrincipalName':'" + who + "'}},'targetResources':[{'" +
                    (target.IndexOf('@') > 0 ? "userPrincipalName" : "displayName") + "':'" + target + "','modifiedProperties':[" + (prop == null ? "" : "{'displayName':'" + prop + "','oldValue':null,'newValue':'\\'" + value + "\\''}") + "]}]}");
            };
            const string megan = "adm-megan@contoso.onmicrosoft.com", msp = "adm-msp@contoso.onmicrosoft.com";
            Answers["/auditLogs/directoryAudits"] = List(audit(0.4, "UserManagement", "Reset user password", megan, "nestor.wilke@contoso.com", null, null), audit(1.1, "RoleManagement", "Add member to role", megan, "pradeep.gupta@contoso.com", "Role.DisplayName", "Exchange Administrator"),
                audit(2.2, "GroupManagement", "Add member to group", megan, "patti.fernandez@contoso.com", "Group.DisplayName", "Finance"), audit(3.5, "Policy", "Update conditional access policy", msp, "Block legacy authentication", "State", "Report-only"),
                audit(5.3, "ApplicationManagement", "Consent to application", "alex.wilber@contoso.com", "MailMerge Pro", "ConsentAction.Permissions", "Mail.ReadWrite Mail.Send"), audit(6.0, "UserManagement", "User registered security info", "adele.vance@contoso.com", "adele.vance@contoso.com", null, null),
                audit(8.7, "UserManagement", "Update user", megan, "lee.gu@contoso.com", "Department", "Sales"), audit(9.4, "UserManagement", "Disable account", megan, "isaiah.langer@contoso.com", "AccountEnabled", "false"),
                audit(12.1, "GroupManagement", "Add owner to group", "megan.bowen@contoso.com", "alex.wilber@contoso.com", "Group.DisplayName", "Sales"), audit(15.8, "UserManagement", "Invite external user", "johanna.lorenz@contoso.com", "sam.rivera@fabrikam.com", null, null),
                audit(21.3, "Device", "Delete device", megan, "LT-OLD-07", null, null), audit(26.9, "UserManagement", "Add user", megan, "miriam.graham@contoso.com", null, null));

            const string products = "MICROSOFT 365 E3";
            StringBuilder use = new StringBuilder("\uFEFFReport Refresh Date,User Principal Name,Display Name,Is Deleted,Deleted Date,Has Exchange License,Has OneDrive License,Has SharePoint License,Has Teams License,Exchange Last Activity Date,OneDrive Last Activity Date,SharePoint Last Activity Date,Teams Last Activity Date,Assigned Products\r\n"),
                box = new StringBuilder("Report Refresh Date,User Principal Name,Display Name,Is Deleted,Deleted Date,Last Activity Date,Send Count,Receive Count,Read Count,Meeting Created Count,Meeting Interacted Count,Assigned Products,Report Period\r\n"),
                teams = new StringBuilder("Report Refresh Date,User Id,User Principal Name,Last Activity Date,Is Deleted,Deleted Date,Assigned Products,Team Chat Message Count,Private Chat Message Count,Call Count,Meeting Count,Report Period\r\n"),
                files = new StringBuilder("Report Refresh Date,User Principal Name,Is Deleted,Deleted Date,Last Activity Date,Viewed Or Edited File Count,Synced File Count,Shared Internally File Count,Shared Externally File Count,Assigned Products,Report Period\r\n");
            string sites = files.ToString();
            StringBuilder office = new StringBuilder("Report Refresh Date,User Principal Name,Display Name,Product Type,Last Activated Date,Windows,Mac,Windows 10 Mobile,iOS,Android,Activated On Shared Computer\r\n"),
                programs = new StringBuilder("Report Refresh Date,User Principal Name,Display Name,Is Deleted,Deleted Date,Last Activity Date,Mail For Mac,Outlook For Mac,Outlook For Windows,Outlook For Mobile,Other For Mobile,Outlook For Web,POP3 App,IMAP4 App,SMTP App,Report Period\r\n"),
                screens = new StringBuilder("Report Refresh Date,User Id,User Principal Name,Last Activity Date,Is Deleted,Deleted Date,Used Web,Used Windows Phone,Used iOS,Used Mac,Used Android Phone,Used Windows,Used Chrome OS,Used Linux,Is Licensed,Report Period\r\n");
            for (int i = 0; i < staff.Count; i++)
            {
                P p = staff[i];
                bool on = active.Contains(p);
                string last = on ? Day(2 + i % 3) : "", drive = on && i % 3 != 1 ? last : "", start = Day(2) + "," + p.Upn + ",";
                bool mac = p.Id == "u07";
                office.Append(start + p.Name + ",MICROSOFT 365 APPS FOR ENTERPRISE," + (on ? Day(30 + 9 * i) : "") + "," + (on && !mac ? 1 + i % 2 : 0) + "," + (mac ? 1 : 0) + ",0," + (i % 4 == 1 ? 1 : 0) * (on ? 1 : 0) + ",0,False\r\n");
                if (on) programs.Append(start + p.Name + ",False,," + last + ",," + (mac ? "Yes" : "") + "," + (mac ? "" : "Yes") + "," + (i % 2 == 0 ? "Yes" : "") + ",," + (i % 3 == 0 ? "Yes" : "") + ",," + (p.Id == "u01" ? "Yes" : "") + ",,30\r\n");
                if (on) screens.Append(Day(2) + "," + p.Id + "," + p.Upn + "," + last + ",False,," + (i % 3 == 0 ? "Yes" : "No") + ",No," + (i % 2 == 0 ? "Yes" : "No") + "," + (mac ? "Yes" : "No") + ",No," + (mac ? "No" : "Yes") + ",No,No,Yes,30\r\n");
                use.Append(start + p.Name + ",False,,True,True,True,True," + last + "," + drive + "," + drive + "," + (on && i % 5 != 2 ? last : "") + "," + products + "\r\n");
                box.Append(start + p.Name + ",False,," + last + "," + (on ? 40 + 37 * i : 0) + "," + (on ? 310 + 83 * i : 12) + "," + (on ? 260 + 61 * i : 0) + ",4,9," + products + ",30\r\n");
                teams.Append(Day(2) + "," + p.Id + "," + p.Upn + "," + last + ",False,," + products + "," + (on ? 3 * i : 0) + "," + (on ? 90 + 23 * i : 0) + "," + (on ? 2 + i : 0) + "," + (on ? 11 + 2 * i : 0) + ",30\r\n");
                files.Append(start + "False,," + drive + "," + (on ? 55 + 19 * i : 0) + ",20," + (on ? 4 + i : 0) + "," + (p.Id == "u06" ? 84 : on && i % 3 == 0 ? 2 + i : 0) + "," + products + ",30\r\n");
            }
            Answers[Report("getOffice365ActiveUserDetail", 90)] = use.ToString();
            Answers[Report("getEmailActivityUserDetail", 30)] = box.ToString();
            Answers["/reports/getOffice365ActivationsUserDetail"] = office.ToString();
            Answers[Report("getEmailAppUsageUserDetail", 30)] = programs.ToString();
            Answers[Report("getTeamsDeviceUsageUserDetail", 30)] = screens.ToString();
            Answers[Report("getTeamsUserActivityUserDetail", 30)] = teams.ToString();
            Answers[Report("getOneDriveActivityUserDetail", 30)] = files.ToString();
            Answers[Report("getSharePointActivityUserDetail", 30)] = sites;
            StringBuilder perDay = new StringBuilder("Report Refresh Date,Office 365,Exchange,OneDrive,SharePoint,Skype For Business,Yammer,Teams,Report Date,Report Period\r\n"), sent = new StringBuilder("Report Refresh Date,Send,Receive,Read,Meeting Created,Meeting Interacted,Report Date,Report Period\r\n");
            for (int i = 31; i >= 2; i--)
            {
                DayOfWeek w = now.AddDays(-i).DayOfWeek;
                bool free = w == DayOfWeek.Saturday || w == DayOfWeek.Sunday;
                perDay.Append(Day(2) + ",9," + (free ? 3 : 8 + i % 2) + "," + (free ? 1 : 4 + i % 3) + "," + (free ? 0 : 3 + i % 2) + ",0,0," + (free ? 1 : 6 + i % 3) + "," + Day(i) + ",30\r\n");
                sent.Append(Day(2) + "," + (free ? 14 : 92 + 7 * (i % 5)) + "," + (free ? 75 : 236 + 11 * (i % 7)) + ",200,5,9," + Day(i) + ",30\r\n");
            }
            Answers[Report("getOffice365ActiveUserCounts", 30)] = perDay.ToString();
            Answers[Report("getEmailActivityCounts", 30)] = sent.ToString();

            Func<double, string, string, string, string, string> trace = (days, from, to, subject, status) =>
                J("{'receivedDateTime':'" + Ago(days) + "','senderAddress':'" + from + "','recipientAddress':'" + to + "','subject':'" + subject + "','status':'" + status + "'}");
            for (int i = 0; i < 420; i++)
            {
                string me = staff[i % staff.Count].Upn;
                bool outgoing = i % 3 == 0;
                mail.Add(trace(0.05 + i * 6.9 / 420, outgoing ? me : "contact" + i % 17 + "@fabrikam.com", outgoing ? "contact" + i % 13 + "@northwind.example" : me, outgoing ? "Offer " + (1000 + i) : "Order " + (2000 + i), "delivered"));
            }
            for (int i = 0; i < 34; i++) mail.Add(trace(0.2 + i * 0.19, "billing@invoice-update.example", staff[i * i % 5].Upn, "Your invoice is overdue", i % 3 == 0 ? "filteredAsSpam" : "quarantined"));
            for (int i = 0; i < 28; i++) mail.Add(trace(0.4 + i * 0.2, "alex.wilber@contoso.com", "customer" + i + "@old-list.example", "Spring newsletter", "failed"));
            Answers["/admin/exchange/tracing/messageTraces"] = List(mail);

            Answers["/security/alerts_v2"] = List(
                J("{'title':'Suspicious inbox forwarding rule (sample)','severity':'high','status':'new','serviceSource':'microsoftDefenderForCloudApps','description':'A rule that forwards all mail to an outside address was created.','recommendedActions':'Remove the rule in Outlook or the Exchange admin center. Reset the password and revoke the sessions of the account.','createdDateTime':'" + Ago(1.3) + "','lastActivityDateTime':'" + Ago(1.3) + "','alertWebUrl':'https://security.microsoft.com/alerts/sample','evidence':[{'userAccount':{'userPrincipalName':'lee.gu@contoso.com'}}]}"),
                J("{'title':'Email reported by user as phish (sample)','severity':'low','status':'resolved','serviceSource':'microsoftDefenderForOffice365','description':'A user reported a message.','createdDateTime':'" + Ago(6) + "','lastActivityDateTime':'" + Ago(6) + "','evidence':[{'primaryAddress':'adele.vance@contoso.com'}]}"));
        }

        string Device(string name, string user, string os, string version, string state, double seen, bool encrypted)
        {
            return J("{'enrolledDateTime':'" + Ago(name.StartsWith("iPhone") ? 11 : 300) + "','managedDeviceOwnerType':'company','manufacturer':'" + (os == "Windows" ? "Dell Inc." : "Apple") + "','model':'" + (os == "Windows" ? "Latitude 5450" : os == "iOS" ? "iPhone 16" : "MacBook Pro") + "','serialNumber':'SN" + Math.Abs(name.Length * 7919 + name[3] * 31) +
                "','totalStorageSpaceInBytes':" + 512 * GB + ",'freeStorageSpaceInBytes':" + (name == "LT-ALEX" ? 21 : 240) * GB + ",'deviceName':'" + name + "','userPrincipalName':'" + user + "@contoso.com','operatingSystem':'" + os + "','osVersion':'" + version + "','complianceState':'" + state +
                "','lastSyncDateTime':'" + Ago(seen) + "','isEncrypted':" + (encrypted ? "true" : "false") + ",'jailBroken':'False'}");
        }
    }
}
