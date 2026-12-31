// Tests for the Microsoft 365 checks, without a network or a tenant. Compiled with src\Cloud and src\Audit\AuditModel.cs
// by tests\run-tests.bat. Exit code 0 = all passed.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ADDoctor.Cloud;
using ADDoctor.DomainAudit;

namespace ADDoctor { static class Brand { public const string Version = "test"; } }   // the real one is in Program.cs, with the app's Main

static class CloudTests
{
    static int failed, passed;

    static void Check(bool ok, string what)
    {
        if (ok) { passed++; return; }
        failed++;
        Console.WriteLine("FAILED  " + what);
    }

    static void Throws(Action a, string contains, string what)
    {
        try { a(); }
        catch (Exception ex) { Check(ex.Message.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0, what + ": " + ex.Message); return; }
        Check(false, what + ": nothing was thrown");
    }

    static CloudData Read(SampleTenant t) { return CloudCollector.Collect(t, t, null, CancellationToken.None); }
    static string Code(string name)
    {
        using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
            return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(name))).Replace("-", "");
    }
    static Finding Find(CloudData d, string id) { return d.Findings.FirstOrDefault(f => f.Id == "M365-" + id); }
    static CloudUser User(CloudData d, string start) { return d.Users.First(u => u.Upn.StartsWith(start)); }

    /// <summary>The report's own type wins. Without it, only a blocked account with a mailbox and no license counts as shared.</summary>
    static void SharedMailboxes()
    {
        const string report = "/reports/getMailboxUsageDetail(period='D180')";
        SampleTenant t = new SampleTenant();
        string[] lines = t.Answers[report].Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        t.Answers[report] = lines[0] + ",Recipient Type\r\n" + string.Join("\r\n", lines.Skip(1).Select(l => l + (l.Contains("isaiah") || l.Contains("grady") ? ",Shared" : ",User")).ToArray()) + "\r\n";
        CloudData d = Read(t);
        Check(User(d, "isaiah").Shared && CloudChecks.ForUser(d, User(d, "isaiah")).Count == 0, "licensed shared mailbox");
        Check(User(d, "grady").Shared && User(d, "grady").Enabled && CloudChecks.ForUser(d, User(d, "grady")).Any(f => f.Id.EndsWith("NO-MFA")), "a shared mailbox that can sign in still needs MFA");
        List<Finding> info = CloudChecks.ForUser(d, User(d, "info@"));
        Check(!User(d, "info@").Shared && info.Count(f => f.Id.EndsWith("DISABLED") && f.Severity == "Low") == 1, "the report says it is a person");
        Check(Find(d, "LICENSE-DISABLED") == null, "a shared mailbox may keep its license");

        t = new SampleTenant(); t.Answers.Remove(report);
        d = Read(t);
        Check(!User(d, "info@").Shared && CloudChecks.ForUser(d, User(d, "info@")).First().Severity == "Low", "blocked without a license is not urgent when mailboxes can't be read");
        Check(User(d, "adele").LastUse.HasValue, "last use comes from the usage reports");
    }

    /// <summary>Mailbox access: what the PowerShell script gives back, joined to the tenant.</summary>
    static void Access()
    {
        // the names in quotes are events that are looked up in the audit log
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(ExchangeReader.Script, @"(?<!['\w])(Set|Add|Remove|New|Enable|Disable|Update|Start|Stop|Grant|Revoke|Send|Move|Clear|Invoke)-\w+"))
            Check(m.Value == "New-Object", "the script only reads, but has " + m.Value);
        SampleTenant t = new SampleTenant();
        CloudData d = Read(t);
        Check(Find(d, "FORWARD-OUTSIDE") == null && CloudReports.Find("access").Run(d) == null && CloudReports.Find("access").Missing(d).Contains("Read from Exchange"), "before the read, reports say what to do");
        t.ReadMore(d);
        ExchangeData x = d.Exchange;
        Check(x.Boxes.Count == 17 && x.Boxes.Count(b => b.Shared) == 3 && x.Boxes.Count(b => b.Kind == "Room" || b.Kind == "Equipment") == 2, "mailboxes by type: " + x.Boxes.Count);
        ExchangeBox info = x.Boxes.First(b => b.Upn == "info@contoso.com");
        Check(info.User == User(d, "info@") && info.Access.Count == 6 && info.User.Kind == "Shared mailbox", "a shared mailbox and its members: " + info.Access.Count);
        Check(x.Access.Any(a => a.Box.Upn.StartsWith("patti") && a.Right == MailAccess.Behalf && a.User == User(d, "megan")), "Send on Behalf is found by its ID");
        Check(x.Access.Count(a => a.Gone) == 1 && x.Access.First(a => a.Gone).State == "Deleted" && x.Access.First(a => a.Name == "Sales team").Group, "deleted accounts and groups");
        Check(x.Boxes.First(b => b.Upn.StartsWith("alex")).ForwardOutside && !x.Boxes.First(b => b.Upn.StartsWith("diego")).ForwardOutside && x.Boxes.First(b => b.Upn.StartsWith("diego")).ForwardTo == "pradeep.gupta@contoso.com", "forwarding inside and outside");
        Check(x.Forwards.Count() == 2 && x.Forwards.Count(r => r.Outside) == 1 && x.Forwards.First(r => r.Outside).To[0] == "j.lorenz@mail.example", "inbox rules");
        Check(Find(d, "FORWARD-OUTSIDE").Affected.Count == 2 && Find(d, "ACCESS-LEFT").Affected.Count == 1 && Find(d, "SHARED-SIGNIN") == null && Find(d, "ACCESS-MANY") == null, "findings of mailbox access");
        Check(x.Changes.Count == 7 && x.Changes[0].Added && x.Changes[0].Who.StartsWith("adm-megan") && x.Changes.Count(c => !c.Added) == 2 && x.Changes.All(c => !c.System && c.Person.EndsWith("@contoso.com")), "changes of permissions: " + x.Changes.Count);
        Check(x.Rules.Count == 2 && x.Connectors.Count == 1 && x.RulesRead && x.AutoForward == "Automatic", "mail flow");
        foreach (string id in new string[] { "access", "access-full", "access-sendas", "access-behalf", "access-shared", "access-left", "box-settings", "box-protocols", "box-old", "box-forward", "box-hidden", "box-rooms", "box-noaudit", "rules-forward", "rules-flow", "connectors", "access-changes" })
            Check(CloudReports.Find(id).Run(d).Count > 0 && CloudReports.Find(id).Missing(d) == null, "report " + id);
        int findings = d.Findings.Count, errors = d.Errors.Count;
        ExchangeReader.Apply(d, x.Lines, x.Read);
        Check(d.Findings.Count == findings && d.Errors.Count == errors && d.Exchange.Access.Count() == x.Access.Count(), "joining twice changes nothing");

        List<string> part = new List<string> { "{\"k\":\"error\",\"what\":\"Send As\",\"why\":\"not allowed\"}", "{\"k\":\"mailbox\",\"upn\":\"grady.archie@contoso.com\",\"id\":\"u04\",\"mail\":\"grady.archie@contoso.com\",\"name\":\"Grady\",\"type\":\"SharedMailbox\",\"smtp\":\"\",\"forward\":\"\"}" };
        ExchangeReader.Apply(d, part.ToArray(), d.Collected);
        Check(d.Errors.Count == errors + 1 && d.Exchange.Rules == null && !d.Exchange.RulesRead && CloudReports.Find("rules-flow").Run(d) == null, "what could not be read is not shown as empty");
        Check(Find(d, "SHARED-SIGNIN") != null && User(d, "grady").Shared, "a shared mailbox that can sign in");
        Throws(delegate { ExchangeReader.Check(new string[] { "{\"k\":\"nomodule\"}" }, "a"); }, "Install-Module", "missing module is explained");
        Throws(delegate { ExchangeReader.Check(new string[] { "{\"k\":\"tenant\",\"id\":\"b\",\"user\":\"x@y.z\"}" }, "a"); }, "another tenant", "another tenant is refused");
        Throws(delegate { ExchangeReader.Check(new string[0], "a"); }, "closed", "a closed window is not a result");
        Check(ExchangeReader.AddressIn("\"Ann B\" [SMTP:ann@b.c]") == "ann@b.c" && ExchangeReader.AddressIn("smtp:ann@b.c") == "ann@b.c" && ExchangeReader.AddressIn("\"Ann\" [EX:/o=x/cn=ann]") == null, "addresses in rules");
    }

    static void Sites()
    {
        SampleTenant t = new SampleTenant();
        CloudData d = Read(t);
        Check(CloudReports.Find("links").Run(d) == null && CloudReports.Find("links").Missing(d).Contains("Site access"), "site reports say what to do first");
        t.AddSites();
        t.Answers.Remove("/sites/s3/drives");
        SiteReader.Read(t, d, d.Sites, delegate { }, CancellationToken.None);
        SiteAccess a = d.SiteAccess["s1"];
        Check(a.Permissions.Count == 6 && a.Shared == 2 && a.Items == 4 && a.Error == null, "site permissions, without the inherited ones: " + a.Permissions.Count);
        Check(a.Count("Anyone") == 1 && a.Permissions.Count(p => p.Guests) == 1 && a.Permissions.First(p => p.Guests).People[0] == "Sam Rivera (sam.rivera@fabrikam.com)", "links and outsiders");
        Check(a.Permissions.First(p => p.Kind == "Chosen people").People.Count == 2 && a.Permissions.First(p => p.Kind == "Chosen people").Expires.HasValue && a.Permissions[0].Right == "Full control", "link for chosen people");
        Check(d.SiteAccess["s3"].Error != null && d.SiteAccess["s3"].Permissions.Count == 0, "a site that can't be opened says so");
        Check(Find(d, "LINK-ANYONE").Severity == "High" && Find(d, "SITE-EVERYONE").Affected.Count == 1, "findings of site access");
    }

    /// <summary>A site with lakhs of files: complete, in a fair time, and able to stop and go on.</summary>
    static void LargeSite()
    {
        CloudSite site = new CloudSite { Id = BigSite.Id, Name = "Archive" };
        List<CloudSite> one = new List<CloudSite> { site };
        Func<CloudData> tenant = () => new CloudData { Collected = DateTime.UtcNow, Sites = one };

        BigSite g = new BigSite();
        CloudData d = tenant();
        List<SiteAccess> told = new List<SiteAccess>();
        System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
        SiteReader.Read(g, d, one, null, delegate (SiteAccess x) { told.Add(x); d.Put(x); }, delegate { }, CancellationToken.None);
        SiteAccess a = d.SiteAccess[BigSite.Id];
        Console.WriteLine("3 lakh files: " + w.Elapsed.TotalSeconds.ToString("0.0") + " s, " + GC.GetTotalMemory(true) / 1048576 + " MB afterwards");
        Check(a.Items == g.Files && a.Shared == g.SharedFiles && a.Permissions.Count == g.SharedFiles + 2 && !a.More && a.Missing == null && a.Ended, "a very large site is read completely: " + a.Permissions.Count);
        Check(told[0].Permissions.Count == 2 && told[0].Unlisted && told[0].Items == 0, "who can open the libraries comes before the files");
        Check(g.Order.Take(300).All(x => int.Parse(x.Substring(1)) % 1000 == 0), "links for anyone are asked about first");
        Check(g.Most > 1 && g.Most <= 4, "a few requests at the same time: " + g.Most);

        // cancelled on the way: what was read stays, and the next read goes on from there
        g = new BigSite { StopAt = 100, StopAfterPage = new CancellationTokenSource() };
        d = tenant();
        try { SiteReader.Read(g, d, one, delegate { }, g.StopAfterPage.Token); Check(false, "a cancelled read ends"); } catch (OperationCanceledException) { }
        a = d.SiteAccess[BigSite.Id];
        Check(a.Items == 100000 && a.Permissions.Count > 90 && a.More && !a.Ended && a.Missing.Contains("there are more"), "a cancelled read keeps what it has: " + a.Items + ", " + a.Permissions.Count);
        g.StopAfterPage = null;
        SiteReader.Read(g, d, one, d.SiteAccess, delegate (SiteAccess x) { d.Put(x); }, delegate { }, CancellationToken.None);
        a = d.SiteAccess[BigSite.Id];
        Check(g.Pages == 300 && a.Items == g.Files && !a.More && a.Permissions.Count(p => p.Item != null) == g.SharedFiles && a.Permissions.Select(p => p.Item).Where(x => x != null).Distinct().Count() == g.SharedFiles, "going on reads the rest once: " + g.Pages + " pages, " + a.Permissions.Count);

        // a cancelled second read doesn't replace a complete one
        g = new BigSite { StopAt = 1, StopAfterPage = new CancellationTokenSource() };
        try { SiteReader.Read(g, d, one, delegate { }, g.StopAfterPage.Token); } catch (OperationCanceledException) { }
        Check(d.SiteAccess[BigSite.Id] == a, "a cancelled second read leaves the complete one");

        // more shared files than one read asks about
        g = new BigSite { Files = 600000, PageSize = 5000 };
        d = tenant();
        SiteReader.Read(g, d, one, delegate { }, CancellationToken.None);
        a = d.SiteAccess[BigSite.Id];
        Check(a.Permissions.Count == SiteReader.SharedOfOne + 2 && a.Left == 1000 && a.More && !a.Unlisted && a.Missing.Contains("not read yet") && a.Count("Anyone") == 600, "the page says how many shared files are left: " + a.Missing);
        SiteReader.Read(g, d, one, d.SiteAccess, delegate (SiteAccess x) { d.Put(x); }, delegate { }, CancellationToken.None);
        Check(!d.SiteAccess[BigSite.Id].More && g.Asked == g.SharedFiles, "going on asks about the others: " + g.Asked);

        // Microsoft forgets the place, or refuses for a while
        g = new BigSite { Files = 20000, FailAt = 10, FailWith = 410 };
        d = tenant();
        SiteReader.Read(g, d, one, delegate { }, CancellationToken.None);
        a = d.SiteAccess[BigSite.Id];
        Check(a.Items == 20000 && a.Permissions.Count == g.SharedFiles + 2 && !a.More, "a lost place starts over without doubles: " + a.Permissions.Count);
        g = new BigSite { Files = 20000, FailAt = 10 };
        d = tenant();
        SiteReader.Read(g, d, one, delegate { }, CancellationToken.None);
        a = d.SiteAccess[BigSite.Id];
        Check(a.Error != null && a.Items == 10000 && a.More, "a refused page keeps the rest and says why");
        SiteReader.Read(g, d, one, d.SiteAccess, delegate (SiteAccess x) { d.Put(x); }, delegate { }, CancellationToken.None);
        Check(d.SiteAccess[BigSite.Id].Error == null && d.SiteAccess[BigSite.Id].Permissions.Count == g.SharedFiles + 2, "and going on completes it");

        // with several sites, a huge one stops after its share
        g = new BigSite();
        d = tenant();
        SiteReader.Read(g, d, new List<CloudSite> { site, new CloudSite { Id = "big2", Name = "Second" } }, delegate { }, CancellationToken.None);
        Check(d.SiteAccess.Count == 2 && d.SiteAccess.Values.All(x => x.Items == SiteReader.FilesOfMany && x.More && x.Permissions.Count > 100), "a huge site doesn't hold up the others");
    }

    static void Patterns()
    {
        CloudData d = new CloudData { Collected = DateTime.UtcNow, SignIns = new List<SignIn>() };
        Action<double, string, string> sign = (hours, who, country) => d.SignIns.Add(new SignIn { When = d.Collected.AddHours(-hours), Upn = who, Country = country, App = "x", Ip = "1" });
        for (int i = 0; i < 20; i++) sign(10 + 5 * i, "ann", "US");
        sign(9, "ann", "BR");                                                                // an hour after US
        for (int i = 0; i < 20; i++) sign(30 + 5 * i, "bob", "DE");
        sign(3, "bob", "FR");                                                                // a day later, but new
        for (int i = 0; i < 10; i++) { sign(20 + 12 * i, "cy", "IN"); sign(26 + 12 * i, "cy", "GB"); }  // lives in both
        List<UnusualSignIn> odd = CloudChecks.Unusual(d);
        Check(odd.Count == 2 && odd.Any(x => x.Travel && x.SignIn.Upn == "ann") && odd.Any(x => !x.Travel && x.SignIn.Upn == "bob"), "unusual sign-ins: " + string.Join("; ", odd.Select(x => x.SignIn.Upn + " " + x.Why).ToArray()));

        CloudData s = Read(new SampleTenant());
        Check(s.SiteDays.Count == 30 && s.SiteDays.All(x => x.Views > 0 && x.Active > 0), "SharePoint visits by day");
        Check(CloudReports.Find("guests-invites").Run(s).Count == 1 && CloudReports.Find("signins-unusual").Run(s).Count > 0, "invitations and unusual sign-ins");

        string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "addoctor-trend-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            s.Collected = s.Collected.AddDays(-3); CloudHistory.Update(s, file);
            s.Collected = s.Collected.AddDays(3); CloudHistory.Update(s, file); CloudHistory.Update(s, file);
            Check(s.History["users"].Count == 2 && s.History["users"].Values.All(n => n == s.Users.Count) && !s.History.ContainsKey("links") && !s.History.ContainsKey("access"), "trend has one number per day");
            Check(!System.IO.File.ReadAllText(file).Contains("@"), "no names in the trend file");
        }
        finally { System.IO.File.Delete(file); }
        Check(CloudHistory.FileFor("x", "../../evil") == null, "the tenant ID can't change the folder");
    }

    static int Main()
    {
        if (Environment.GetCommandLineArgs().Contains("/list"))
            foreach (Finding f in Read(new SampleTenant()).Findings) Console.WriteLine(f.Severity + " / " + f.Category + " / " + f.Title + " / " + string.Join("; ", f.Affected));
        if (Environment.GetCommandLineArgs().Contains("/live")) Live();
        Permissions(); Parsing(); Sample(); Gaps(); Rules(); Healthy(); OneUser(); Activity(); Reports(); Access(); Sites(); LargeSite(); Patterns(); Tenants(); Callback();
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Only with /live, on Windows with internet access: real DNS answers, and how a refused Graph request is reported.</summary>
    static void Live()
    {
        PublicDns dns = new PublicDns();
        Check(dns.Query("microsoft.com", "TXT").Any(t => t.StartsWith("v=spf1")), "live TXT");
        Check(dns.Query("microsoft.com", "MX").Any(t => t.EndsWith(".outlook.com") || t.EndsWith(".microsoft")), "live MX: " + string.Join(", ", dns.Query("microsoft.com", "MX")));
        Check(dns.Query("www.microsoft.com", "CNAME").Count > 0, "live CNAME");
        Check(dns.Query("_dmarc.does-not-exist-7f3a.microsoft.com", "TXT").Count == 0, "live missing name");
        try { new GraphClient(() => "not-a-token", CancellationToken.None).Get("/organization"); Check(false, "Graph accepted a wrong token"); }
        catch (GraphException ex) { Check(ex.Status == 401 && ex.Code.Length > 0, "live Graph error: " + ex.Status + " " + ex.Code); }
    }

    static void Permissions()
    {
        foreach (string s in CloudSession.Scopes) Check(!CloudSession.CanWrite(s), "asks for a read permission only: " + s);
        foreach (string s in new string[] { "User.ReadWrite.All", "Mail.Send", "https://graph.microsoft.com/Directory.AccessAsUser.All", "Sites.FullControl.All" })
            Check(CloudSession.CanWrite(s), "recognised as more than reading: " + s);
        foreach (MethodInfo m in typeof(IGraph).GetMethods())
            Check(m.Name == "Get" || m.Name == "All" || m.Name == "Page" || m.Name == "Text", "IGraph only reads, but has " + m.Name);
        Check(GraphClient.Absolute("/users") == "https://graph.microsoft.com/v1.0/users", "path");
        Throws(delegate { GraphClient.Absolute("https://evil.example/v1.0/users"); }, "Unexpected address", "token stays on graph.microsoft.com");
        Throws(delegate { GraphClient.Absolute("http://graph.microsoft.com/v1.0/users"); }, "Unexpected address", "token is never sent without TLS");
        Throws(delegate { CloudSession.CheckTenant("contoso.com/../x"); }, "tenant", "tenant with other characters");
        Check(CloudSession.CheckTenant(" ") == "organizations", "empty tenant");
        Check(CloudSession.Friendly("AADSTS50011: The redirect URI").StartsWith("The app registration has no matching"), "sign-in error is explained");
    }

    static void Parsing()
    {
        List<Dictionary<string, string>> r = Csv.Read("\uFEFFName,Note\r\n\"Gu, Lee\",\"says \"\"hi\"\"\"\r\nx\r\n");
        Check(r.Count == 2 && r[0]["name"] == "Gu, Lee" && r[0]["Note"] == "says \"hi\"" && r[1]["Note"] == "", "CSV");
        Check(!JNode.ParseDate("0001-01-01T00:00:00Z").HasValue, "year 1 means never");
        Check(JNode.Parse("{\"a\":{\"b\":[1,2]}}")["a"]["b"].Items.Count == 2 && JNode.Parse("{}")["a"]["b"].IsNull, "JSON");
        Check(CloudText.FromHtml("<p>A &gt; B</p><ol><li>One</li><li>Two</li></ol>") == "A > B\n- One\n- Two", "HTML: " + CloudText.FromHtml("<p>A &gt; B</p><ol><li>One</li><li>Two</li></ol>"));
        Check(new CloudDevice { Os = "Windows", Version = "10.0.19045.1" }.IsOldWindows && !new CloudDevice { Os = "Windows", Version = "10.0.22000.1" }.IsOldWindows && !new CloudDevice { Os = "iOS", Version = "10.0.1" }.IsOldWindows, "Windows 10");
        Check(CloudText.Percent(5, 0) == 0, "no quota");
        Check(GraphClient.Explain(new GraphException(403, "Authentication_RequestFromNonPremiumTenantOrB2CTenant", "x"), "").Contains("license"), "missing license is explained");
    }

    static void Sample()
    {
        CloudData d = Read(new SampleTenant());
        Check(d.Errors.Count == 0, "sample reads completely: " + string.Join("; ", d.Errors.Select(e => e.Check + ": " + e.Error)));
        string[] expected = { "MFA-POLICY", "LEGACY-AUTH", "CA-REPORT-ONLY", "USER-CONSENT", "GUEST-INVITES", "USER-APPS", "SYNC-STALE", "RISKY-USERS", "ADMIN-SYNCED", "ADMIN-STALE", "ADMIN-NO-MFA",
            "USER-NO-MFA", "USER-STALE", "GUEST-STALE", "SYNC-ERRORS", "APP-EXPIRING", "APP-EXPIRED", "APP-GRANTS", "SKU-ENDING", "SKU-FULL", "LICENSE-ERRORS", "LICENSE-DISABLED",
            "MAILBOX-FULL", "MAILBOX-NEAR", "SPF-NONE", "DKIM-NONE", "DMARC-NONE", "DMARC-NOTENFORCED", "SPO-ANYONE", "SPO-RESHARE", "SPO-LEGACY", "SPO-IDLE", "SITE-FULL", "SITE-INACTIVE",
            "ODB-RETENTION", "ODB-FULL", "ODB-ORPHAN", "TEAM-NO-OWNER", "TEAM-ONE-OWNER", "TEAM-PUBLIC", "TEAM-INACTIVE", "DEV-NONCOMPLIANT", "DEV-UNENCRYPTED", "DEV-WIN10", "DEV-STALE",
            "INT-UNASSIGNED", "INT-DEFAULT-COMPLIANT", "APNS-EXPIRING",
            "SIGNIN-SPRAY", "SIGNIN-LEGACY", "SIGNIN-RISKY", "SIGNIN-UNUSUAL", "GROUP-EXPIRING", "ROLE-GRANTED", "SECURITY-CHANGED", "CONSENT-GIVEN", "MAIL-FAILED", "LICENSE-UNUSED", "EXTERNAL-SHARING", "SEC-ALERTS" };
        string[] got = d.Findings.Select(f => f.Id.Substring(5)).ToArray();
        Check(!expected.Except(got).Any(), "sample misses " + string.Join(", ", expected.Except(got)));
        Check(!got.Except(expected).Any(), "sample has unexpected " + string.Join(", ", got.Except(expected)));
        Check(got.Distinct().Count() == got.Length, "each check reports once");
        foreach (Finding f in d.Findings)
            Check(f.Title.Length > 0 && f.Detail.Length > 0 && f.Recommendation.Length > 0 && f.Link.StartsWith("https://") && new string[] { "Critical", "High", "Medium", "Low" }.Contains(f.Severity), f.Id + " is complete");
        Check(d.Findings[0].Severity == "Critical", "worst first");
        Check(Find(d, "MFA-POLICY").Severity == "High", "MFA for admins only is partial");
        Check(Find(d, "ADMIN-SYNCED").Affected[0].StartsWith("pradeep.gupta"), "role through a group is resolved");
        Check(Find(d, "SPF-NONE").Affected.SequenceEqual(new string[] { "contoso-mail.com" }), "SPF per domain");
        Check(Find(d, "TEAM-NO-OWNER").Affected.SequenceEqual(new string[] { "Project Orion" }), "a disabled owner doesn't count");
        Check(Find(d, "APP-GRANTS").Affected.Count == 1 && Find(d, "APP-GRANTS").Affected[0].StartsWith("MailMerge"), "Microsoft's own apps are left out");
        Check(d.Controls.Count == 3 && d.Controls[0].Title.Contains("Safe Attachments") && d.Controls[0].Area == "Exchange", "Secure Score: largest gap first, ignored controls left out");
    }

    /// <summary>A part that can't be read is listed as not collected, and raises neither findings nor an exception.</summary>
    static void Gaps()
    {
        SampleTenant full = new SampleTenant();
        foreach (string key in full.Answers.Keys.ToArray())
        {
            SampleTenant t = new SampleTenant();
            t.Answers.Remove(key);
            CloudData d = Read(t);
            Check(d.Errors.Count > 0, "missing " + key + " is reported");
            if (key == "/users") Check(Find(d, "TEAM-NO-OWNER") == null && Find(d, "ODB-ORPHAN") == null, "no owner checks without users");
        }
        SampleTenant none = new SampleTenant();
        none.Answers.Clear();
        Check(Read(none).Findings.Count == 0, "nothing read, nothing claimed");

        SampleTenant hidden = new SampleTenant();
        foreach (string key in new string[] { "/reports/getMailboxUsageDetail(period='D180')", "/reports/getOneDriveUsageAccountDetail(period='D180')" })
            hidden.Answers[key] = hidden.Answers[key].Replace("@", "");
        CloudData h = Read(hidden);
        Check(h.NamesHidden && Find(h, "ODB-ORPHAN") == null, "hidden report names aren't mistaken for deleted users");

        // what a tenant with the privacy setting on really sends: 32 hexadecimal digits for people, an ID of zeros and no address for sites
        SampleTenant codes = new SampleTenant();
        foreach (string key in codes.Answers.Keys.Where(k => k.StartsWith("/reports/get")).ToArray())
            codes.Answers[key] = System.Text.RegularExpressions.Regex.Replace(codes.Answers[key], @"[a-z.\-]+@contoso\.com", m => Code(m.Value));
        const string siteReport = "/reports/getSharePointSiteUsageDetail(period='D180')";
        codes.Answers[siteReport] = System.Text.RegularExpressions.Regex.Replace(codes.Answers[siteReport], @",s\d,https://[^,]+", "," + Guid.Empty + ",");
        CloudData c = Read(codes);
        Check(c.NamesHidden, "codes in the reports are recognized");
        Check(c.Mailboxes.All(m => m.Owner.StartsWith("Name hidden (")) && c.Sites.All(x => x.Label == "Name hidden"), "codes and zeros aren't shown as names");
        Check(c.Mailboxes.Select(m => m.Owner).Intersect(c.Drives.Select(x => x.Owner)).Any(), "the same person can be recognized in two reports");
        Finding quiet = Find(c, "SITE-INACTIVE");
        Check(quiet != null && (quiet.Affected == null || quiet.Affected.Count == 0) && quiet.Recommendation.Contains("Org settings"), "a finding explains the setting instead of listing codes");
        Check(!c.Findings.Any(f => (f.Affected ?? new List<string>()).Any(t => t.Contains("Name hidden") || t.Contains("00000000-"))), "no finding lists hidden names");
        SampleTenant noUrl = new SampleTenant();
        noUrl.Answers["/sites"] = "{\"value\":[]}";
        noUrl.Answers[siteReport] = noUrl.Answers[siteReport].Replace("https://contoso.sharepoint.com/sites/Merger2023", "");
        CloudData n = Read(noUrl);
        Check(!n.NamesHidden && n.Sites.Any(x => x.Label == "Team Site, ID s2"), "a site without an address shows its type and ID");
        noUrl.Answers[siteReport] = System.Text.RegularExpressions.Regex.Replace(noUrl.Answers[siteReport], "https://contoso[^,]+", "").Replace("patti.fernandez@contoso.com", "@FIN@").Replace("\"Fernandez, Patti\"", "Finance reports Owners");
        n = Read(noUrl);
        Check(n.Sites[0].Label == "Finance reports", "the site of a group has the name of the group: " + n.Sites[0].Label);

        noUrl.Answers["/sites"] = "{\"value\":[{\"id\":\"contoso.sharepoint.com,s2,w9\",\"displayName\":\"Subsite\",\"webUrl\":\"https://contoso.sharepoint.com/sites/M/sub\"},{\"id\":\"contoso.sharepoint.com,s2,w1\",\"displayName\":\"Merger 2023\",\"webUrl\":\"https://contoso.sharepoint.com/sites/M\"}]}";
        noUrl.Answers["/sites/s3"] = "{\"displayName\":\"HR\",\"webUrl\":\"https://contoso.sharepoint.com/sites/HR\"}";
        n = Read(noUrl);
        Check(n.Sites[1].Label == "Merger 2023" && n.Sites[1].Url.EndsWith("/M") && n.Sites[2].Label == "HR", "site names come from the list, then one by one");
        Check(n.Sites[0].Label == "Finance reports", "a site that can't be opened keeps the name of its group");

        SampleTenant split = new SampleTenant();
        split.Dns.Clear();
        CloudData s = Read(split);
        Check(Find(s, "SPF-NONE") == null && s.Errors.Any(e => e.Check.StartsWith("Mail records")), "an internal DNS zone doesn't raise mail findings");
    }

    static string Policy(string users, string extra)
    {
        return ("{'value':[{'displayName':'x','state':'enabled','conditions':{'clientAppTypes':['all'],'applications':{'includeApplications':['All']},'users':{'includeUsers':['" + users + "']}" + extra + "},'grantControls':{'builtInControls':['mfa']}}]}").Replace('\'', '"');
    }

    static void Rules()
    {
        const string ca = "/identity/conditionalAccess/policies", sd = "/policies/identitySecurityDefaultsEnforcementPolicy";
        SampleTenant t = new SampleTenant();
        t.Answers[ca] = Policy("All", "");
        Check(Find(Read(t), "MFA-POLICY") == null, "MFA for all users in all apps passes");
        t.Answers[ca] = Policy("All", ",'signInRiskLevels':['high']");
        Check(Find(Read(t), "MFA-POLICY").Severity == "High", "MFA only for risky sign-ins is partial");
        t.Answers[ca] = "{\"value\":[]}";
        Check(Find(Read(t), "MFA-POLICY").Severity == "Critical", "no policy at all");
        t.Answers[sd] = "{\"isEnabled\":true}";
        Check(Find(Read(t), "MFA-POLICY") == null && Find(Read(t), "LEGACY-AUTH") == null, "security defaults cover both");

        t = new SampleTenant();
        t.Answers["/deviceManagement/applePushNotificationCertificate"] = "{\"expirationDateTime\":\"2020-01-01T00:00:00Z\"}";
        Check(Find(Read(t), "APNS-EXPIRED").Severity == "Critical", "expired push certificate");
        t.Dns["TXT contoso.com"] = new List<string> { "v=spf1 mx -all", "v=spf1 a +all" };
        Check(Find(Read(t), "SPF-MULTIPLE") != null, "two SPF records");
        t.Dns["TXT contoso.com"] = new List<string> { "v=spf1 a +all" };
        Check(Find(Read(t), "SPF-WEAK") != null, "SPF +all");
        t.Dns["TXT _dmarc.contoso.com"] = new List<string> { "v=DMARC1; p=reject; sp=none" };
        Check(Find(Read(t), "DMARC-NOTENFORCED") == null, "sp=none isn't p=none");
    }

    /// <summary>A tenant without problems gives no findings: no check fires on good or missing values.</summary>
    static void Healthy()
    {
        SampleTenant t = new SampleTenant();
        foreach (string key in t.Answers.Keys.ToArray()) t.Answers[key] = key.StartsWith("/reports/get") ? "" : "{\"value\":[]}";
        t.Answers["/policies/identitySecurityDefaultsEnforcementPolicy"] = "{\"isEnabled\":true}";
        CloudData d = Read(t);
        Check(d.Findings.Count == 0, "empty tenant: " + string.Join(", ", d.Findings.Select(f => f.Id)));
    }

    static void OneUser()
    {
        CloudData d = Read(new SampleTenant());
        Func<string, string> ids = who => string.Join(",", CloudChecks.ForUser(d, User(d, who)).Select(f => f.Id.Substring(7)));
        Check(ids("isaiah") == "DISABLED", "disabled user: " + ids("isaiah"));
        Check(User(d, "info@").Shared && ids("info@") == "", "a shared mailbox with blocked sign-in is fine: " + ids("info@"));
        Check(Names(d, "users-disabled") == "Isaiah Langer" && Names(d, "mailboxes-shared") == "Info", "blocked users and shared mailboxes: " + Names(d, "users-disabled") + " / " + Names(d, "mailboxes-shared"));
        Check(!d.Users.Any(u => u.Shared && u.Upn != "info@contoso.com"), "nobody else is a shared mailbox");
        SharedMailboxes();
        Check(ids("adm-megan") == "", "an admin account without a license is fine: " + ids("adm-megan"));
        Check(ids("lee.gu") == "RISK", "risky user: " + ids("lee.gu"));
        Check(ids("megan") == "MAILBOX-FULL", "full mailbox: " + ids("megan"));
        Check(ids("johanna") == "ODB-FULL", "full OneDrive: " + ids("johanna"));
        Check(ids("alex") == "DEV", "device: " + ids("alex"));
        Check(ids("nestor") == "LICENSE-ERROR", "license: " + ids("nestor"));
        Check(ids("patti") == "SYNC", "sync: " + ids("patti"));
        Check(ids("grady") == "SIGNIN,NO-MFA", "can't sign in: " + ids("grady"));
        Check(ids("miriam") == "NO-MFA,STALE", "never signed in: " + ids("miriam"));
    }

    static string SignInRow(string user, int code, string ip, string client, double daysAgo)
    {
        return ("{'createdDateTime':'" + DateTime.UtcNow.AddDays(-daysAgo).ToString("yyyy-MM-ddTHH:mm:ssZ") + "','userPrincipalName':'" + user + "','ipAddress':'" + ip + "','clientAppUsed':'" + client + "','status':{'errorCode':" + code + "}}").Replace('\'', '"');
    }

    static CloudData With(string key, IEnumerable<string> rows)
    {
        SampleTenant t = new SampleTenant();
        t.Answers[key] = "{\"value\":[" + string.Join(",", rows.ToArray()) + "]}";
        return Read(t);
    }

    static void Activity()
    {
        const string log = "/auditLogs/signIns", audits = "/auditLogs/directoryAudits", traces = "/admin/exchange/tracing/messageTraces";
        CloudData d = Read(new SampleTenant());
        Check(d.SignIns[0].When >= d.SignIns[1].When && d.Traces.Count == 482 && d.Alerts.Count == 2, "sample activity");
        Check(Find(d, "SIGNIN-SPRAY").Severity == "High" && Find(d, "SIGNIN-SPRAY").Affected[0].StartsWith("203.0.113.77"), "password spray without success");
        Check(Find(d, "SIGNIN-LEGACY").Affected.SequenceEqual(new string[] { "adele.vance@contoso.com (IMAP4)" }), "legacy sign-in");
        Check(Find(d, "ROLE-GRANTED").Affected[0].StartsWith("pradeep.gupta@contoso.com: Exchange Administrator (by adm-megan"), "role change: " + Find(d, "ROLE-GRANTED").Affected[0]);
        Check(Find(d, "LICENSE-UNUSED").Affected.Count == 2 && Find(d, "LICENSE-UNUSED").Affected.All(a => a.StartsWith("diego") || a.StartsWith("miriam")), "unused licenses: " + string.Join(", ", Find(d, "LICENSE-UNUSED").Affected));
        Check(d.Services365.Count == 4 && d.Services365[0].Licensed == 12 && d.Services365[0].Active == 9, "service use: " + d.Services365[0].Active);
        UserActivity j = User(d, "johanna").Activity;
        Check(j.SharedOutside == 84 && j.Sent > 0 && j.Chats > 0 && j.Last.HasValue, "reports are joined per person");
        Check(CloudText.CountryName("US") == "United States" && CloudText.CountryName("??") == "??", "country names");

        // an office behind one address: many typos, but most people get in
        List<string> rows = new List<string>();
        for (int i = 0; i < 40; i++) { rows.Add(SignInRow("p" + i + "@contoso.com", 0, "10.1.1.1", "Browser", 1)); if (i < 12) rows.Add(SignInRow("p" + i + "@contoso.com", 50126, "10.1.1.1", "Browser", 1)); }
        Check(Find(With(log, rows), "SIGNIN-SPRAY") == null, "an office isn't an attack");
        rows.Clear();
        for (int i = 0; i < 12; i++) rows.Add(SignInRow("p" + i + "@contoso.com", 50126, "10.1.1.1", "Browser", 1));
        rows.Add(SignInRow("p3@contoso.com", 0, "10.1.1.1", "Browser", 0.5));
        Check(Find(With(log, rows), "SIGNIN-SPRAY").Severity == "Critical", "password spray that got in");
        rows.Clear();
        for (int i = 0; i < 35; i++) rows.Add(SignInRow("lee.gu@contoso.com", 50126, "10.9.9." + i, "Browser", 1));
        Check(Find(With(log, rows), "SIGNIN-GUESSED") != null, "guessing one account");
        rows.Add(SignInRow("lee.gu@contoso.com", 0, "10.1.1.1", "Mobile Apps and Desktop clients", 0.1));
        d = With(log, rows);
        Check(!CloudChecks.ForUser(d, User(d, "lee.gu")).Any(f => f.Id == "M365-U-SIGNIN") && Find(d, "SIGNIN-LEGACY") == null, "a sign-in that worked ends the problem; modern clients aren't legacy");
        Check(new SignIn { Code = 50074 }.Result == SignInResult.Interrupted && new SignIn { Code = 53003 }.Result == SignInResult.Failed, "interrupted isn't failed");
        Check(SignInErrors.Reason(new SignIn { Code = 99999, Reason = "Other." }) == "Error 99999" && SignInErrors.Fix(99999).Contains("99999"), "unknown code");

        string pim = "{\"activityDateTime\":\"2026-01-01T00:00:00Z\",\"activityDisplayName\":\"Add member to role\",\"category\":\"RoleManagement\",\"result\":\"success\",\"initiatedBy\":{\"app\":{\"displayName\":\"MS-PIM\"}}}";
        Check(Find(With(audits, new string[] { pim }), "ROLE-GRANTED") == null, "activating a role isn't a new assignment");
        Check(Find(With(audits, new string[] { pim.Replace("MS-PIM", "x").Replace("success", "failure") }), "ROLE-GRANTED") == null, "a failed change isn't a change");

        Func<int, string> bulk = i => "{\"receivedDateTime\":\"2026-01-01T10:00:00Z\",\"senderAddress\":\"lee.gu@contoso.com\",\"recipientAddress\":\"c" + i + "@example.com\",\"status\":\"delivered\"}";
        Check(Find(With(traces, Enumerable.Range(0, 1000).Select(bulk)), "MAIL-BULK") != null && Find(With(traces, Enumerable.Range(0, 999).Select(bulk)), "MAIL-BULK") == null, "bulk mail from a mailbox");

        SampleTenant hidden = new SampleTenant();
        foreach (string key in hidden.Answers.Keys.Where(k => k.StartsWith("/reports/get")).ToArray()) hidden.Answers[key] = hidden.Answers[key].Replace("@", "");
        Check(Find(Read(hidden), "LICENSE-UNUSED") == null, "hidden names don't make licenses unused");
    }

    static List<CloudReportRow> Rows(CloudData d, string id) { return CloudReports.Find(id).Run(d); }
    static string Names(CloudData d, string id) { return string.Join(",", Rows(d, id).Select(r => r.Text(0)).ToArray()); }

    /// <summary>A click on a number or a part of a chart opens exactly the rows it counted.</summary>
    static void Dashboards(CloudData d, CloudData empty)
    {
        foreach (string s in CloudDashboards.Sections)
        {
            Dashboard b = CloudDashboards.Make(d, s);
            Check(b.Any && b.Readings.Count == 4 && b.Tiles.Count >= 2 && b.Charts.Count >= 2, s + ": " + b.Readings.Count + " readings, " + b.Tiles.Count + " tiles, " + b.Charts.Count + " charts");
            Check(b.Readings.Concat(b.Tiles).All(n => n.Value != "-" && n.Sub.IndexOf('-') != 0), s + ": every number is known in the sample");
            Check(!CloudDashboards.Make(empty, s).Any, s + ": nothing read means nothing shown");
            foreach (DashNumber n in b.Readings.Concat(b.Tiles).Concat(b.Lists).Where(n => n.Pick != null)) Check(Picked(d, n.Pick) >= 0, s + ", " + n.Label);
            foreach (DashNumber n in b.Lists) Check(n.Value == Picked(d, n.Pick).ToString("N0"), s + ", " + n.Label + " counts its list");
            foreach (DashChart c in b.Charts)
            {
                Check(c.Slices.Count > 0 && c.Slices.Count <= 6 && c.Slices.Select(x => x.Label).Distinct().Count() == c.Slices.Count, s + ", " + c.Title + ": parts");
                if (!c.Bars) Check(c.Slices.Sum(x => x.Count) == CloudReports.Find(c.Slices[0].Pick.Report).Count(d), s + ", " + c.Title + ": the parts add up");
                foreach (DashSlice x in c.Slices) if (!c.Bars) Check(Picked(d, x.Pick) == x.Count, s + ", " + c.Title + ", " + x.Label + ": " + x.Count + " counted, " + Picked(d, x.Pick) + " listed");
                    else Check(Picked(d, x.Pick) > 0, s + ", " + c.Title + ", " + x.Label + ": opens something");
            }
        }
        Dashboard entra = CloudDashboards.Make(d, "Entra ID");
        Check(entra.Readings[0].Value == "80%" && entra.Tiles[0].Value == "16" && entra.Tiles[0].Sub == "14 can sign in", "Entra ID: " + entra.Readings[0].Value + ", " + entra.Tiles[0].Value + ", " + entra.Tiles[0].Sub);
    }

    static int Picked(CloudData d, DashPick p) { return CloudReports.Find(p.Report).Items(d).Count(x => p.Only == null || p.Only(d, x)); }

    /// <summary>Every report runs on full, partial and empty data, and the ones that need care list the right things.</summary>
    static void Reports()
    {
        SampleTenant all = new SampleTenant();
        CloudData d = Read(all);
        all.ReadMore(d);
        Check(CloudReports.All.Count > 100 && CloudReports.All.Select(r => r.Id).Distinct().Count() == CloudReports.All.Count, "report IDs are unique: " + CloudReports.All.Count);
        foreach (CloudReport r in CloudReports.All)
        {
            List<CloudReportRow> rows = r.Run(d);
            Check(rows != null && rows.All(x => x.Values.Length == r.Columns.Length), r.Id + " runs on the sample");
            Check(CloudReports.Categories.Contains(r.Category) && r.Title.Length > 0 && r.Description.Length > 0 && r.Columns.Any(c => c.Shown) && r.Columns.Select(c => c.Name).Distinct().Count() == r.Columns.Length, r.Id + " is complete");
            for (int i = 0; i < r.Columns.Length; i++) { int c = i; rows.OrderBy(x => x.Values[c], Comparer<object>.Create(CloudReports.Compare)).ToList(); CloudReports.Count(rows, c); }
        }
        SampleTenant none = new SampleTenant();
        none.Answers.Clear();
        CloudData empty = Read(none);
        foreach (CloudReport r in CloudReports.All) Check(r.Run(empty) == null, r.Id + " says that nothing was read instead of showing an empty list");
        foreach (string key in new SampleTenant().Answers.Keys.ToArray())
        {
            SampleTenant t = new SampleTenant();
            t.Answers.Remove(key);
            CloudData part = Read(t);
            try { foreach (CloudReport r in CloudReports.All) { List<CloudReportRow> rows = r.Run(part); if (rows != null) foreach (CloudReportRow x in rows) for (int i = 0; i < r.Columns.Length; i++) x.Text(i); } CloudReports.BirdsEye(part); }
            catch (Exception ex) { Check(false, "reports without " + key + ": " + ex.Message); }
            try { foreach (string s in CloudDashboards.Sections) CloudDashboards.Make(part, s); }
            catch (Exception ex) { Check(false, "dashboards without " + key + ": " + ex.Message); }
        }
        Dashboards(d, empty);

        Check(Names(d, "users-nogroup") == "Admin (Megan Bowen),Admin (old MSP),Info", "in no group: " + Names(d, "users-nogroup"));
        Check(Names(d, "users-badmanager") == "Nestor Wilke", "blocked manager: " + Names(d, "users-badmanager"));
        Check(Names(d, "users-new") == "Nestor Wilke", "new users: " + Names(d, "users-new"));
        Check(Names(d, "admins-nomfa") == "Admin (old MSP)" && Names(d, "mfa-weak") == "Alex Wilber" && Names(d, "mfa-passwordless") == "Lee Gu", "MFA reports");
        Check(Names(d, "pw-same") == "Miriam Graham", "password never changed: " + Names(d, "pw-same"));
        Check(Names(d, "groups-empty") == "Old project" && Names(d, "groups-nested") == "Printer access" && Names(d, "groups-badowner") == "Project Orion", "groups: " + Names(d, "groups-empty") + " / " + Names(d, "groups-nested") + " / " + Names(d, "groups-badowner"));
        Check(!Names(d, "groups-noowner").Contains("VPN"), "synced groups aren't reported as ownerless");
        Check(d.Groups.First(g => g.Id == "t8").OtherMembers == 1, "a device is counted apart from people");
        Check(Rows(d, "users-deleted")[0].Text(1) == "joni.sherman@contoso.com" && Rows(d, "users-deleted")[0].Text(4) == "24", "deleted user keeps the old name: " + Rows(d, "users-deleted")[0].Text(4));
        Check(Rows(d, "roles-app").Count == 2, "Microsoft's own apps are left out of app permissions");
        Check(Names(d, "apps-redirect") == "Old intranet" && Names(d, "keys-old") == "Old intranet" && Names(d, "keys-soon") == "Payroll connector", "apps");
        Check(Rows(d, "lic-assigned").Any(r => r.Text(1) == "Adele Vance" && r.Text(3) == "By group") && Rows(d, "lic-assigned").Any(r => r.Text(1) == "Lee Gu" && r.Text(3) == "Directly"), "license by group");
        Check(Rows(d, "mail-old").Count == 1 && Rows(d, "devices-stale").Count == 2, "old protocols and unused devices");
        Check(CloudReports.MembersOf(d.Groups.First(g => g.Id == "t1")).Run(d).Count == 5, "members of one group");
        CloudReport users = CloudReports.Find("users");
        Check(CloudReports.Count(users.Run(d), users.Column("Department")).First(k => k.Key == "IT").Value == 3, "breakdown by department");
        foreach (CloudReport r in CloudReports.All) Check(r.Count(d) == r.Run(d).Count, r.Id + " counts what it lists");
        List<CloudReports.Service> eye = CloudReports.BirdsEye(d);
        Check(eye.Count == 9 && eye.All(s => s.Blocks.Count > 0 && s.Blocks.All(b => b.Head.Count != null && b.Facts.All(f => f.Count != null))), "bird's-eye view is complete");
        Check(eye.SelectMany(s => s.Areas).All(a => d.Findings.Any(f => f.Category == a)), "bird's-eye view uses the names of the findings");
        Check(eye[1].Blocks[0].Percent == 80 && CloudReports.BirdsEye(empty).All(s => s.Blocks.All(b => b.Head.Count == null && b.Percent == null)), "share with MFA: " + eye[1].Blocks[0].Percent);

        Check(CloudReports.Compare(null, "Never") < 0 && CloudReports.Compare("Never", DateTime.UtcNow) < 0 && CloudReports.Compare(DateTime.UtcNow.AddDays(-9), DateTime.UtcNow) < 0 && CloudReports.Compare(new ByteSize(900), new ByteSize(5L << 30)) < 0, "cells sort by value");

        // more members than Graph lists with a group: they are read one group at a time
        SampleTenant big = new SampleTenant();
        big.Answers["/groups"] = "{\"value\":[{\"id\":\"big\",\"displayName\":\"Big\",\"members\":[" + string.Join(",", Enumerable.Range(0, 20).Select(i => "{\"@odata.type\":\"#microsoft.graph.user\",\"id\":\"u01\"}").ToArray()) + "]}]}";
        big.Answers["/groups/big/members"] = "{\"value\":[" + string.Join(",", Enumerable.Range(0, 45).Select(i => "{\"@odata.type\":\"#microsoft.graph.device\",\"id\":\"d" + i + "\"}").ToArray()) + "]}";
        Check(Read(big).Groups[0].MemberIds.Count == 45, "large groups are read completely");
        big.Answers.Remove("/groups/big/members");
        CloudData cut = Read(big);
        Check(cut.Groups[0].MembersCut && cut.Errors.Any(e => e.Check == "Members of large groups"), "a large group that can't be read is marked");
    }

    /// <summary>The list of saved tenants survives the settings file, and wrong or double entries are refused.</summary>
    static void Tenants()
    {
        const string app = "1b2c3d4e-0000-0000-0000-000000000000", id = "aaaaaaaa-0000-0000-0000-000000000001";
        List<SavedTenant> l = new List<SavedTenant>
        {
            new SavedTenant { Name = "Zoë; Söhne | 50% = \"A&B\"", Tenant = "contoso.com", ClientId = app, TenantId = id },
            new SavedTenant { Tenant = "fabrikam.com", ClientId = app }
        };
        string text = SavedTenants.Format(l);
        List<SavedTenant> r = SavedTenants.Parse(text);
        Check(r.Count == 2 && r[0].Title == "fabrikam.com" && r[0].TenantId == "" && r[1].Name == l[0].Name && r[1].Tenant == "contoso.com" && r[1].ClientId == app && r[1].TenantId == id, "saved tenants come back, by name: " + text);
        Check(SavedTenants.Parse("").Count == 0 && SavedTenants.Parse(null).Count == 0 && SavedTenants.Parse("x;a|b;|||;n||c|").Count == 0, "a damaged list is skipped");
        Check(typeof(SavedTenant).GetFields().Select(f => f.Name).OrderBy(n => n).SequenceEqual(new[] { "ClientId", "Name", "Tenant", "TenantId" }), "a saved tenant holds no password or token");

        Func<string, string, string, SavedTenant, string> problem = (name, tenant, client, editing) => SavedTenants.Problem(new SavedTenant { Name = name, Tenant = tenant, ClientId = client }, l, editing);
        Check(problem("", "new.com", app, null) == null, "one app ID can serve two tenants");
        Check(problem("", "", app, null) != null && problem("", "a/b", app, null) != null && problem("", "new.com", "abc", null) != null, "incomplete details are refused");
        Check(problem("", "CONTOSO.com", app, null) != null && problem("", id, app, null) != null && problem("Fabrikam.com", "new.com", app, null) != null, "a tenant or name that is in the list is refused");
        Check(problem("Fabrikam", "fabrikam.com", app, l[1]) == null, "a tenant can be renamed");

        Check(SavedTenants.FromOlderVersion(" " + app, "contoso.com ").Single().Tenant == "contoso.com", "the tenant of an older version is taken over");
        Check(SavedTenants.FromOlderVersion("", "contoso.com").Count == 0 && SavedTenants.FromOlderVersion(app, "").Count == 0, "half a tenant is not");
    }

    /// <summary>The browser's answer on localhost: unused connections and answers with another state are ignored.</summary>
    static void Callback()
    {
        MethodInfo wait = typeof(CloudSession).GetMethod("WaitForCode", BindingFlags.NonPublic | BindingFlags.Static);
        Func<string, string[], string> run = delegate (string state, string[] requests)
        {
            TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            Task<object> t = Task.Run(() => wait.Invoke(null, new object[] { l, state, CancellationToken.None }));
            TcpClient idle = new TcpClient("127.0.0.1", port);
            foreach (string r in requests)
                using (TcpClient c = new TcpClient("127.0.0.1", port))
                {
                    byte[] b = Encoding.ASCII.GetBytes("GET " + r + " HTTP/1.1\r\nHost: localhost\r\n\r\n");
                    c.GetStream().Write(b, 0, b.Length);
                    while (c.GetStream().ReadByte() >= 0) { }
                }
            try { return t.Wait(5000) ? (string)t.Result : "timeout"; }
            catch (AggregateException ex) { return "error " + ex.GetBaseException().InnerException.Message; }
            finally { idle.Close(); l.Stop(); }
        };
        Check(run("abc", new string[] { "/favicon.ico", "/?code=stolen&state=other", "/?code=good%2B1&state=abc" }) == "good+1", "code with the right state");
        Check(run("abc", new string[] { "/?error=access_denied&error_description=AADSTS65004%3a+declined&state=abc" }).StartsWith("error The permissions were declined"), "declined sign-in");
    }
}
