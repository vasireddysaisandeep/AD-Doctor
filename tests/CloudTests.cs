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
    static Finding Find(CloudData d, string id) { return d.Findings.FirstOrDefault(f => f.Id == "M365-" + id); }
    static CloudUser User(CloudData d, string start) { return d.Users.First(u => u.Upn.StartsWith(start)); }

    static int Main()
    {
        if (Environment.GetCommandLineArgs().Contains("/list"))
            foreach (Finding f in Read(new SampleTenant()).Findings) Console.WriteLine(f.Severity + " / " + f.Category + " / " + f.Title + " / " + string.Join("; ", f.Affected));
        if (Environment.GetCommandLineArgs().Contains("/live")) Live();
        Permissions(); Parsing(); Sample(); Gaps(); Rules(); Healthy(); OneUser(); Callback();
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
            Check(m.Name == "Get" || m.Name == "All" || m.Name == "Text", "IGraph only reads, but has " + m.Name);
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
            "INT-UNASSIGNED", "INT-DEFAULT-COMPLIANT", "APNS-EXPIRING" };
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
        Check(ids("adm-megan") == "", "an admin account without a license is fine: " + ids("adm-megan"));
        Check(ids("lee.gu") == "RISK", "risky user: " + ids("lee.gu"));
        Check(ids("megan") == "MAILBOX-FULL", "full mailbox: " + ids("megan"));
        Check(ids("johanna") == "ODB-FULL", "full OneDrive: " + ids("johanna"));
        Check(ids("alex") == "DEV", "device: " + ids("alex"));
        Check(ids("nestor") == "LICENSE-ERROR", "license: " + ids("nestor"));
        Check(ids("patti") == "SYNC", "sync: " + ids("patti"));
        Check(ids("miriam") == "NO-MFA,STALE", "never signed in: " + ids("miriam"));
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
