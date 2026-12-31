using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace ADDoctor.Cloud
{
    // The parts of the invented tenant that are read on request in a real one: mailbox access and site access.
    public partial class SampleTenant
    {
        public List<string> ExchangeLines = new List<string>();

        /// <summary>Adds mailbox access, site access and a trend to the sample.</summary>
        public void ReadMore(CloudData d)
        {
            ExchangeReader.Apply(d, ExchangeLines.ToArray(), d.Collected);
            AddSites();
            SiteReader.Read(this, d, d.Sites, delegate { }, CancellationToken.None);
            CloudHistory.Invent(d);
        }

        void FillAccess(List<P> people)
        {
            Action<string> add = s => ExchangeLines.Add(J(s));
            Action<string, string, string> can = (box, who, right) => add("{'k':'access','upn':'" + box + "@contoso.com','who':'" + who + "','rights':['" + right + "']}");
            foreach (P p in people.Where(x => x.Sku != null || x.Id == "m01"))
            {
                bool shared = p.Id == "m01";
                add("{'k':'recipient','id':'" + p.Id + "','guid':'guid-" + p.Id + "','name':'" + p.Upn.Split('@')[0] + "','show':'" + p.Name + "','mail':'" + p.Upn + "','type':'" + (shared ? "SharedMailbox" : "UserMailbox") + "'}");
                if (p.Id == "u05") can("isaiah.langer", "patti.fernandez@contoso.com", "FullAccess");
                add("{'k':'mailbox','upn':'" + p.Upn + "','id':'" + p.Id + "','mail':'" + p.Upn + "','name':'" + p.Name + "','type':'" + (shared ? "SharedMailbox" : "UserMailbox") + "','forward':'" + (p.Id == "u03" ? "guid-u12" : "") + "','smtp':'" + (p.Id == "u02" ? "smtp:alex.w@fabrikam.com" : "") +
                    "','keep':" + (p.Id == "u02" ? "true" : "false") + ",'behalf':[" + (p.Id == "u11" ? "'guid-u08'" : "") + "],'hidden':" + (p.Id == "u05" ? "true" : "false") + ",'hold':" + (p.Id == "u06" ? "true" : "false") + ",'archive':'" + (p.Id == "u11" ? "Active" : "None") + "','audit':true,'created':'" + Ago(700) + "'}");
                add("{'k':'cas','mail':'" + p.Upn + "','pop':" + (p.Id == "u01" ? "true" : "false") + ",'imap':" + (p.Id == "u01" || p.Id == "u10" ? "true" : "false") + ",'owa':true,'eas':true}");
            }
            add("{'k':'recipient','id':'g-sales','guid':'guid-sales','name':'sales','show':'Sales team','mail':'sales-team@contoso.com','type':'MailUniversalSecurityGroup'}");
            string[] extra = { "support|Support|SharedMailbox", "invoices|Invoices|SharedMailbox", "room-london|Meeting room London|RoomMailbox", "projector|Projector|EquipmentMailbox" };
            foreach (string x in extra)
            {
                string[] f = x.Split('|');
                add("{'k':'mailbox','upn':'" + f[0] + "@contoso.com','id':'x-" + f[0] + "','mail':'" + f[0] + "@contoso.com','name':'" + f[1] + "','type':'" + f[2] + "','behalf':[],'keep':false,'hidden':false,'hold':false,'archive':'None','audit':" + (f[0] == "projector" ? "false" : "true") + ",'created':'" + Ago(420) + "'}");
            }
            foreach (string who in new string[] { "adele.vance", "nestor.wilke", "miriam.graham" }) { can("info", who + "@contoso.com", "FullAccess"); can("info", who + "@contoso.com", "SendAs"); }
            can("support", "Sales team", "FullAccess"); can("support", "alex.wilber@contoso.com", "FullAccess"); can("support", "alex.wilber@contoso.com", "SendAs");
            can("invoices", "patti.fernandez@contoso.com", "FullAccess"); can("invoices", "isaiah.langer@contoso.com", "FullAccess"); can("invoices", "S-1-5-21-1004336348-1177238915-682003330-1105", "FullAccess");
            can("room-london", "megan.bowen@contoso.com", "FullAccess"); can("patti.fernandez", "megan.bowen@contoso.com", "FullAccess"); can("pradeep.gupta", "grady.archie@contoso.com", "ReadPermission");
            add("{'k':'rule','upn':'johanna.lorenz@contoso.com','name':'Copy to private mail','on':true,'to':['J. Lorenz [SMTP:j.lorenz@mail.example]'],'deletes':false}");
            add("{'k':'rule','upn':'lee.gu@contoso.com','name':'Invoices','on':true,'to':['invoices@contoso.com'],'deletes':false}");
            add("{'k':'transport','name':'Mark mail from outside','state':'Enabled','mode':'Enforce','priority':0,'text':'If the message is received from outside the organization, prepend the subject with [EXTERNAL].','to':[]}");
            add("{'k':'transport','name':'Copy of contracts','state':'Enabled','mode':'Enforce','priority':1,'text':'If the subject includes contract, blind carbon copy the message to legal@contoso.com.','to':['legal@contoso.com']}");
            add("{'k':'connector','name':'From scanner','way':'In','type':'OnPremises','on':true,'tls':false,'detail':['198.51.100.25']}");
            add("{'k':'autoforward','mode':'Automatic'}");
            string[] changes = { "3|Add|info|miriam.graham|FullAccess", "3|Add|info|miriam.graham|SendAs", "12|Remove|support|diego.siciliani|FullAccess", "20|Add|support|alex.wilber|FullAccess", "21|Add|support|alex.wilber|SendAs", "44|Add|patti.fernandez|megan.bowen|FullAccess", "61|Remove|invoices|lee.gu|FullAccess" };
            foreach (string x in changes)
            {
                string[] f = x.Split('|');
                string data = J("{'CreationTime':'" + Ago(double.Parse(f[0])) + "','Operation':'" + f[1] + (f[4] == "SendAs" ? "-RecipientPermission" : "-MailboxPermission") + "','UserId':'adm-megan@contoso.onmicrosoft.com','Parameters':[{'Name':'Identity','Value':'" + f[2] + "@contoso.com'},{'Name':'" + (f[4] == "SendAs" ? "Trustee" : "User") + "','Value':'" + f[3] + "@contoso.com'},{'Name':'AccessRights','Value':'" + f[4] + "'}]}");
                ExchangeLines.Add("{\"k\":\"change\",\"data\":\"" + data.Replace("\"", "\\\"") + "\"}");
            }
            foreach (string part in new string[] { "transport", "connector", "change", "rule" }) add("{'k':'read','what':'" + part + "'}");
            add("{'k':'done'}");

            FillSiteDays();
        }

        /// <summary>Added on request, like in a real tenant.</summary>
        public void AddSites()
        {
            Func<string, string, string, string> person = (name, mail, right) => "{'roles':['" + right + "'],'grantedToV2':{'user':{'displayName':'" + name + "','email':'" + mail + "'}}}";
            Func<string, string, string> group = (name, right) => "{'roles':['" + right + "'],'grantedToV2':{'siteGroup':{'displayName':'" + name + "','loginName':'" + name + "'}}}";
            string[] sites = { "s1|Finance", "s2|Merger 2023", "s3|HR" };
            foreach (string x in sites)
            {
                string id = x.Split('|')[0], name = x.Split('|')[1], drive = "drive-" + id;
                Answers["/sites/" + id + "/drives"] = List(J("{'id':'" + drive + "','name':'Documents','webUrl':'https://contoso.sharepoint.com/sites/" + id + "/Documents'}"));
                Answers["/drives/" + drive + "/root/permissions"] = List(new string[] { J(group(name + " Owners", "owner")), J(group(name + " Members", "write")), J(id == "s2" ? "{'roles':['read'],'grantedToV2':{'siteUser':{'displayName':'Everyone except external users','loginName':'c:0-.f|rolemanager|spo-grid-all-users/0'}}}" : group(name + " Visitors", "read")) });
                Answers["/drives/" + drive + "/root/delta"] = List(J("{'id':'root','name':'root','root':{},'folder':{}}"), J("{'id':'" + id + "-1','name':'Budget 2027.xlsx','webUrl':'https://contoso.sharepoint.com/b','shared':{'scope':'users'}}"), J("{'id':'" + id + "-2','name':'For the auditor','folder':{'childCount':4},'shared':{'scope':'users'}}"), J("{'id':'" + id + "-3','name':'Notes.docx'}"));
                Answers["/drives/" + drive + "/items/" + id + "-1/permissions"] = List(J("{'roles':['write'],'link':{'scope':'" + (id == "s1" ? "anonymous" : "organization") + "','type':'edit'}}"), J("{'roles':['owner'],'inheritedFrom':{'id':'root','path':'/drive/root:'},'grantedToV2':{'siteGroup':{'displayName':'" + name + " Owners'}}}"));
                Answers["/drives/" + drive + "/items/" + id + "-2/permissions"] = List(J(person("Sam Rivera", "sam.rivera@fabrikam.com", "read")), J("{'roles':['read'],'expirationDateTime':'" + Ago(-14) + "','link':{'scope':'users','type':'view'},'grantedToIdentitiesV2':[{'user':{'displayName':'Lee Gu','email':'lee.gu@contoso.com'}},{'user':{'displayName':'Alex Wilber','email':'alex.wilber@contoso.com'}}]}"));
            }

        }

        void FillSiteDays()
        {
            StringBuilder pages = new StringBuilder("\uFEFFReport Refresh Date,Site Type,Page View Count,Report Date,Report Period\r\n"), count = new StringBuilder("\uFEFFReport Refresh Date,Site Type,Total,Active,Report Date,Report Period\r\n");
            for (int i = 2; i < 32; i++)
            {
                bool weekend = now.AddDays(-i).DayOfWeek == DayOfWeek.Saturday || now.AddDays(-i).DayOfWeek == DayOfWeek.Sunday;
                pages.Append(Day(2) + ",All," + (weekend ? 9 + i % 4 : 140 + i * 37 % 60) + "," + Day(i) + ",30\r\n");
                count.Append(Day(2) + ",All,3," + (weekend ? 1 : 2 + i % 2) + "," + Day(i) + ",30\r\n");
            }
            Answers["/reports/getSharePointSiteUsagePages(period='D30')"] = pages.ToString();
            Answers["/reports/getSharePointSiteUsageSiteCounts(period='D30')"] = count.ToString();
        }
    }
}
