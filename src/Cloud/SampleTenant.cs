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
    public class SampleTenant : IGraph, IDnsLookup
    {
        readonly DateTime now = DateTime.UtcNow;
        /// <summary>Answers by path (without the query). A test can replace one, or remove it to make the read fail with "access denied".</summary>
        public readonly Dictionary<string, string> Answers = new Dictionary<string, string>();
        public readonly Dictionary<string, List<string>> Dns = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public SampleTenant() { Fill(); }

        public JNode Get(string path) { return JNode.Parse(Text(path)); }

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

        class P { public string Id, Name, Upn, Extra; public bool On = true, Guest, Synced = true; public double Seen = 1; public string Sku = E3; }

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
                new P { Id = "g01", Name = "Sam Rivera", Upn = "sam.rivera_fabrikam.com#EXT#@contoso.onmicrosoft.com", Guest = true, Synced = false, Sku = null, Seen = 200 }
            };
            Answers["/organization"] = List(J("{'id':'00000000-0000-0000-0000-000000000000','displayName':'Contoso (sample data)','onPremisesSyncEnabled':true,'onPremisesLastSyncDateTime':'" + Ago(0.4) + "'}"));
            Answers["/users"] = List(people.Select(p => J("{'id':'" + p.Id + "','displayName':'" + p.Name + "','userPrincipalName':'" + p.Upn + "','accountEnabled':" + (p.On ? "true" : "false") +
                ",'userType':'" + (p.Guest ? "Guest" : "Member") + "','createdDateTime':'" + Ago(700) + "','usageLocation':'US','onPremisesSyncEnabled':" + (p.Synced ? "true" : "null") +
                ",'assignedLicenses':[" + (p.Sku == null ? "" : "{'skuId':'" + p.Sku + "'}") + "]" +
                (p.Seen < 0 ? "" : ",'signInActivity':{'lastSuccessfulSignInDateTime':'" + Ago(p.Seen) + "'}")) + (p.Extra ?? "") + "}"));

            HashSet<string> noMfa = new HashSet<string> { "a02", "u04", "u09" };
            Answers["/reports/authenticationMethods/userRegistrationDetails"] = List(people.Select(p => J("{'id':'" + p.Id + "','isMfaCapable':" + (noMfa.Contains(p.Id) ? "false" : "true") +
                ",'methodsRegistered':[" + (noMfa.Contains(p.Id) ? "" : "'microsoftAuthenticatorPush','softwareOneTimePasscode'") + "]}")));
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
            Answers["/applications"] = List(J("{'displayName':'Payroll connector','passwordCredentials':[{'endDateTime':'" + Ago(-12) + "'}],'keyCredentials':[]}"),
                J("{'displayName':'Old intranet','passwordCredentials':[{'endDateTime':'" + Ago(300) + "'}],'keyCredentials':[]}"), J("{'displayName':'Backup','passwordCredentials':[],'keyCredentials':[{'endDateTime':'" + Ago(-400) + "'}]}"));
            Answers["/servicePrincipals"] = List(J("{'id':'sp1','displayName':'MailMerge Pro','appOwnerOrganizationId':'11111111-1111-1111-1111-111111111111'}"),
                J("{'id':'sp2','displayName':'Microsoft Graph Command Line Tools','appOwnerOrganizationId':'f8cdef31-a31e-4b4a-93e4-5f571e91255a'}"));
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
            foreach (P p in people.Where(x => x.Sku != null))
            {
                double used = p.Id == "u08" ? 99.2 : p.Id == "u01" ? 98.3 : 6 + 3.7 * i;
                box.Append(Day(2) + "," + p.Upn + "," + p.Name + ",False,," + Day(700) + "," + Day(Math.Max(1, p.Seen)) + "," + (4000 + 911 * i) + "," + (long)(used * GB) + "," + 98 * GB + "," + 99 * GB + "," + 100 * GB + ",12,1048576," + (i % 3 == 0 ? "True" : "False") + ",180\r\n");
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
            Answers["/admin/sharepoint/settings"] = J("{'sharingCapability':'externalUserAndGuestSharing','isResharingByExternalUsersEnabled':true,'isLegacyAuthProtocolsEnabled':true,'deletedUserPersonalSiteRetentionPeriodInDays':30,'idleSessionSignOut':{'isEnabled':false}}");
            Answers["/groups"] = List(J("{'id':'t1','displayName':'Sales','visibility':'Private','createdDateTime':'" + Ago(500) + "','owners':[{'id':'u01'},{'id':'u08'}]}"),
                J("{'id':'t2','displayName':'Project Orion','visibility':'Private','createdDateTime':'" + Ago(500) + "','owners':[{'id':'u05'}]}"),
                J("{'id':'t3','displayName':'All Company','visibility':'Public','createdDateTime':'" + Ago(900) + "','owners':[{'id':'u08'}]}"));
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
            Answers["/security/secureScores"] = List(J("{'currentScore':118.5,'maxScore':243,'controlScores':[{'controlName':'mdo_safeattachments','score':0},{'controlName':'exo_mailboxaudit','score':3},{'controlName':'meeting_restrictanonymousjoin','score':0},{'controlName':'spo_idle','score':0}]}"));
            Answers["/security/secureScoreControlProfiles"] = List(
                J("{'id':'mdo_safeattachments','title':'Ensure Safe Attachments policy is enabled','service':'MDO','maxScore':8,'remediation':'<p>In the Microsoft Defender portal:</p><ol><li>Open <b>Safe Attachments</b> under Threat policies.</li><li>Create a policy for all domains and choose Block.</li></ol>','remediationImpact':'Mail with attachments can arrive a few minutes later.','actionUrl':'https://security.microsoft.com/safeattachmentv2'}"),
                J("{'id':'exo_mailboxaudit','title':'Ensure mailbox auditing is on','service':'EXO','maxScore':3,'remediation':'Turn on auditing.'}"),
                J("{'id':'meeting_restrictanonymousjoin','title':'Restrict anonymous users from joining meetings','service':'MS Teams','maxScore':1,'remediation':'<p>Teams admin center &gt; Meetings &gt; Meeting policies: turn off anonymous join.</p>'}"),
                J("{'id':'spo_idle','title':'Sign out inactive users in SharePoint','service':'SPO','maxScore':1,'remediation':'Turn it on.','controlStateUpdates':[{'state':'Ignored','updatedDateTime':'" + Ago(30) + "'}]}"));
        }

        string Device(string name, string user, string os, string version, string state, double seen, bool encrypted)
        {
            return J("{'deviceName':'" + name + "','userPrincipalName':'" + user + "@contoso.com','operatingSystem':'" + os + "','osVersion':'" + version + "','complianceState':'" + state +
                "','lastSyncDateTime':'" + Ago(seen) + "','isEncrypted':" + (encrypted ? "true" : "false") + ",'jailBroken':'False'}");
        }
    }
}
