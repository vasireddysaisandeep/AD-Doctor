using System;
using System.Collections.Generic;
using ADDoctor;

/// <summary>Checks how Security events become lines on the Activity page. With "live" it also reads the log of this PC (see activity-log-test.ps1).</summary>
static class ActivityTests
{
    static int count, failed;
    static readonly DateTime T0 = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Local);

    static void Is(string what, object expected, object actual)
    {
        count++;
        if (Equals(expected, actual)) return;
        failed++;
        Console.WriteLine("FAILED  " + what + ": expected <" + expected + ">, got <" + actual + ">");
    }

    /// <summary>An event as Windows writes it, "seconds" after noon.</summary>
    static RawEvent E(int id, double seconds, string dc, params string[] pairs)
    {
        string xml = "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><EventID>" + id + "</EventID></System><EventData>";
        for (int i = 0; i < pairs.Length; i += 2) xml += "<Data Name='" + pairs[i] + "'>" + System.Security.SecurityElement.Escape(pairs[i + 1]) + "</Data>";
        return RawEvent.FromXml(xml + "</EventData></Event>", id, T0.AddSeconds(seconds), dc);
    }

    static RawEvent By(string who, RawEvent e) { e.Data["SubjectUserName"] = who; e.Data["SubjectDomainName"] = "CORP"; return e; }

    static List<ActivityItem> Changes(params RawEvent[] e)
    {
        return ActivityRules.Changes(e, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "{31B2F340-016D-11D2-945F-00C04FB984F9}", "Default Domain Policy" } }, new Dictionary<string, string> { { "S-1-5-21-1-2-3-1105", "ben" } });
    }

    static int Main(string[] args)
    {
        // ---- failed sign-ins
        ActivityItem f = ActivityRules.Failure(E(4771, 0, "DC01", "TargetUserName", "ann", "Status", "0x18", "IpAddress", "::ffff:10.0.0.5"));
        Is("wrong password", ActivityRules.WrongPassword, f.Reason);
        Is("address without prefix", "10.0.0.5", f.Source);
        Is("computer accounts are left out", null, ActivityRules.Failure(E(4771, 0, "DC01", "TargetUserName", "PC1$", "Status", "0x18")));
        Is("pre-authentication required is no failure", null, ActivityRules.Failure(E(4768, 0, "DC01", "TargetUserName", "ann", "Status", "0x19")));
        Is("sub status counts", ActivityRules.Blocked, ActivityRules.Failure(E(4625, 0, "DC01", "TargetUserName", "ann", "Status", "0xC000006D", "SubStatus", "0xC0000072")).Reason);
        Is("unknown code", "Code 0x3c", ActivityRules.Failure(E(4771, 0, "DC01", "TargetUserName", "ann", "Status", "0x3C")).Detail);
        Is("NTLM workstation", "PC7", ActivityRules.Failure(E(4776, 0, "DC01", "TargetUserName", "ann", "Status", "0xC0000064", "Workstation", "\\\\PC7")).Source);

        List<ActivityItem> many = new List<ActivityItem>();
        for (int i = 0; i < 5; i++)
        {
            many.Add(ActivityRules.Failure(E(4771, i * 0.1, "DC02", "TargetUserName", "ann", "Status", "0x18", "IpAddress", "10.0.0.5")));
            many.Add(ActivityRules.Failure(E(4771, i * 0.1 + 0.05, "DC01", "TargetUserName", "ann", "Status", "0x18", "IpAddress", "10.0.0.5")));
        }
        Is("five attempts, each also logged by the PDC", 5, ActivityRules.WithoutEchoes(many).Count);
        List<ActivityItem> far = new List<ActivityItem> { ActivityRules.Failure(E(4771, 0, "DC02", "TargetUserName", "ann", "Status", "0x18")), ActivityRules.Failure(E(4771, 5, "DC01", "TargetUserName", "ann", "Status", "0x18")) };
        Is("two attempts five seconds apart", 2, ActivityRules.WithoutEchoes(far).Count);

        // ---- lockouts
        List<ActivityItem> l = ActivityRules.Lockouts(new[] {
            E(4740, 0, "DC02", "TargetUserName", "ann", "TargetDomainName", ""), E(4740, 0.4, "DC01", "TargetUserName", "ann", "TargetDomainName", "PC7"),
            By("helpdesk", E(4767, 300, "DC01", "TargetUserName", "ann")), E(4740, 900, "DC01", "TargetUserName", "ann", "TargetDomainName", "PC8") });
        Is("one lockout logged by two DCs", 2, l.Count);
        Is("newest first", "PC8", l[0].Source);
        Is("still locked", "", l[0].By);
        Is("source from the other DC", "PC7", l[1].Source);
        Is("who unlocked", "CORP\\helpdesk", l[1].By);

        // ---- group members
        List<ActivityItem> c = Changes(By("karan", E(4728, 0, "DC01", "TargetUserName", "Domänen-Admins", "TargetSid", "S-1-5-21-1-2-3-512", "MemberName", "CN=Lee\\, Kim,OU=IT,DC=corp,DC=local", "MemberSid", "S-1-5-21-1-2-3-1104")),
            By("karan", E(4732, 1, "DC01", "TargetUserName", "Administrators", "TargetSid", "S-1-5-32-544", "MemberName", "-", "MemberSid", "S-1-5-21-1-2-3-1105")),
            By("karan", E(4733, 2, "DC01", "TargetUserName", "Print Users", "TargetSid", "S-1-5-21-1-2-3-2201", "MemberName", "-", "MemberSid", "S-1-5-21-9-9-9-1")));
        Is("member changes", 3, c.Count);
        Is("admin group in any language", true, c[2].Admin);
        Is("member by name", "Lee, Kim", c[2].Detail);
        Is("member by SID", "ben", c[1].Detail);
        Is("built-in admin group", true, c[1].Admin);
        Is("ordinary group", false, c[0].Admin);
        Is("unknown SID is shown", "S-1-5-21-9-9-9-1", c[0].Detail);

        // ---- account changes
        c = Changes(By("karan", E(4720, 0, "DC01", "TargetUserName", "new")), By("karan", E(4738, 0.2, "DC01", "TargetUserName", "new", "OldUacValue", "0x15", "NewUacValue", "0x10")),
            E(4742, 3, "DC01", "TargetUserName", "PC1$", "SubjectUserName", "ANONYMOUS LOGON"), By("PC1$", E(4742, 4, "DC01", "TargetUserName", "PC1$")));
        Is("noise next to a new user and from computers", 1, c.Count);
        Is("user created", "User created", c[0].What);
        c = Changes(By("karan", E(4738, 0, "DC01", "TargetUserName", "svc", "OldUacValue", "0x10", "NewUacValue", "0x10010", "DisplayName", "-", "HomeDirectory", "%%1793")));
        Is("weaker account is sensitive", true, c[0].Admin);
        Is("flag in words", "No Kerberos pre-authentication: on", c[0].Detail);
        Is("log cleared", "Security log cleared", Changes(RawEvent.FromXml("<Event><UserData><LogFileCleared xmlns='x'><SubjectUserName>eve</SubjectUserName><SubjectDomainName>CORP</SubjectDomainName></LogFileCleared></UserData></Event>", 1102, T0, "DC01"))[0].What);
        Is("who cleared it", "CORP\\eve", Changes(RawEvent.FromXml("<Event><UserData><LogFileCleared xmlns='x'><SubjectUserName>eve</SubjectUserName><SubjectDomainName>CORP</SubjectDomainName></LogFileCleared></UserData></Event>", 1102, T0, "DC01"))[0].By);
        Is("deleted objects can't be opened", true, Changes(E(4726, 0, "DC01", "TargetUserName", "old"))[0].Gone);

        // ---- directory objects
        const string Gpo = "CN={31B2F340-016D-11D2-945F-00C04FB984F9},CN=Policies,CN=System,DC=corp,DC=local";
        c = Changes(By("karan", E(5136, 0, "DC01", "ObjectDN", Gpo, "ObjectClass", "groupPolicyContainer", "AttributeLDAPDisplayName", "versionNumber", "OpCorrelationID", "{1}", "OperationType", "%%14675")),
            By("karan", E(5136, 0, "DC01", "ObjectDN", Gpo, "ObjectClass", "groupPolicyContainer", "AttributeLDAPDisplayName", "versionNumber", "OpCorrelationID", "{1}", "OperationType", "%%14674")),
            By("karan", E(5136, 9, "DC01", "ObjectDN", Gpo, "ObjectClass", "groupPolicyContainer", "AttributeLDAPDisplayName", "gPCMachineExtensionNames", "OpCorrelationID", "{2}")));
        Is("saving a GPO is one line", 1, c.Count);
        Is("GPO by name", "Default Domain Policy", c[0].Target);
        Is("GPO area", ActivityRules.OusGpos, c[0].Area);
        c = Changes(By("karan", E(5139, 0, "DC01", "OldObjectDN", "CN=Ann,OU=Sales,DC=corp,DC=local", "NewObjectDN", "CN=Ann,OU=IT,DC=corp,DC=local", "ObjectClass", "user")),
            By("karan", E(5139, 1, "DC01", "OldObjectDN", "OU=IT,DC=corp,DC=local", "NewObjectDN", "OU=Tech,DC=corp,DC=local", "ObjectClass", "organizationalUnit")));
        Is("moved", "User moved: From Sales to IT", c[1].What + ": " + c[1].Detail);
        Is("renamed", "OU renamed: Was IT", c[0].What + ": " + c[0].Detail);
        c = Changes(By("karan", E(5136, 0, "DC01", "ObjectDN", "CN=AdminSDHolder,CN=System,DC=corp,DC=local", "ObjectClass", "container", "AttributeLDAPDisplayName", "nTSecurityDescriptor", "AttributeValue", "D:(secret)")),
            By("karan", E(5136, 5, "DC01", "ObjectDN", "CN=PC1,DC=corp,DC=local", "ObjectClass", "computer", "AttributeLDAPDisplayName", "ms-Mcs-AdmPwd", "AttributeValue", "S3cret!")),
            By("PC2$", E(5136, 8, "DC01", "ObjectDN", "DC=pc2,DC=corp.local,CN=MicrosoftDNS,DC=DomainDnsZones,DC=corp,DC=local", "ObjectClass", "dnsNode", "AttributeLDAPDisplayName", "dnsRecord")),
            By("PC3$", E(5136, 9, "DC01", "ObjectDN", "CN=PC3,DC=corp,DC=local", "ObjectClass", "computer", "AttributeLDAPDisplayName", "msDS-AllowedToActOnBehalfOfOtherIdentity")));
        Is("computers' own DNS updates are left out", 3, c.Count);
        Is("AdminSDHolder permissions", true, c[2].Admin && c[2].Area == ActivityRules.Permissions);
        Is("a value that may be a password is never shown", false, c.Exists(x => x.Detail.Contains("S3cret") || x.Detail.Contains("secret")));
        Is("a computer that gets delegation rights", true, c[0].Admin);
        c = Changes(By("karan", E(5137, 0, "DC01", "ObjectDN", "OU=New,DC=corp,DC=local", "ObjectClass", "organizationalUnit")), By("karan", E(5136, 0.1, "DC01", "ObjectDN", "OU=New,DC=corp,DC=local", "ObjectClass", "organizationalUnit", "AttributeLDAPDisplayName", "description")));
        Is("a new OU is one line", "OU created", c.Count == 1 ? c[0].What : c.Count + " lines");
        c = Changes(By("karan", E(5141, 0, "DC01", "ObjectDN", "DC=www,DC=corp.local,CN=MicrosoftDNS,DC=DomainDnsZones,DC=corp,DC=local", "ObjectClass", "dnsNode")));
        Is("DNS record name", "www.corp.local", c[0].Target);

        // ---- sign-ins and old protocols
        SignInData s = new SignInData();
        ActivityRules.AddSignIn(s, E(4768, 0, "DC01", "TargetUserName", "ann", "TicketEncryptionType", "0x12", "IpAddress", "::ffff:10.0.0.5"));
        ActivityRules.AddSignIn(s, E(4768, 1, "DC01", "TargetUserName", "PC1$", "TicketEncryptionType", "0x17"));
        ActivityRules.AddSignIn(s, E(4776, 2, "DC01", "TargetUserName", "Ann", "Workstation", "PC7"));
        ActivityRules.AddSignIn(s, E(4769, 3, "DC01", "TargetUserName", "ann@CORP.LOCAL", "ServiceName", "svc-sql", "TicketEncryptionType", "0x17", "IpAddress", "::ffff:10.0.0.5"));
        Is("one person", 1, s.Users.Count);
        Is("two sign-ins, a service ticket is none", 2, s.Users["ann"].Count);
        Is("NTLM and RC4", 2, s.Old.Count);

        // ---- time slots
        List<DateTime> day = ActivityRules.Slots(T0.AddMinutes(20), 24), week = ActivityRules.Slots(T0, 24 * 7);
        Is("24 columns", 24, day.Count);
        Is("this hour is the last column", 23, ActivityRules.SlotOf(day, T0.AddMinutes(5)));
        Is("7 columns", 7, week.Count);
        Is("older than the first day", 0, ActivityRules.SlotOf(week, T0.AddDays(-6.9)));

        if (args.Length > 1 && args[0] == "live") Live(args[1]);
        Console.WriteLine(failed == 0 ? "OK: " + count + " activity checks passed." : failed + " of " + count + " checks failed.");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Reads this PC's own Security log through the same code. The script made the events with the account "user" just before.</summary>
    static void Live(string user)
    {
        AdConnection c = new AdConnection();
        List<string> here = new List<string> { Environment.MachineName };
        ActivityData d = ActivityService.Collect(c, here, 24);
        foreach (var e in d.Errors) Console.WriteLine("        " + e.Check + ": " + e.Error);
        Console.WriteLine("        " + d.Failures.Count + " failures, " + d.Lockouts.Count + " lockouts, " + d.Changes.Count + " changes");
        foreach (ActivityItem i in d.Changes) if (i.Target == user || i.Detail.Contains(user) || i.Admin) Console.WriteLine("        " + i.Time.ToString("HH:mm:ss") + "  " + i.Id + "  " + i.What + " | " + i.Target + " | " + i.Detail + " | " + i.By);
        Is("live: every question is understood", 0, d.Errors.Count);
        Is("live: log age", true, d.Logs.Count == 1 && d.Logs[0].Oldest.HasValue && d.Logs[0].MaxBytes > 0);
        Is("live: user created", true, d.Changes.Exists(x => x.Id == 4720 && x.Target == user && x.By.Length > 0));
        Is("live: password reset", true, d.Changes.Exists(x => x.Id == 4724 && x.Target == user));
        Is("live: disabled", true, d.Changes.Exists(x => x.Id == 4725 && x.Target == user));
        Is("live: reversible encryption is sensitive", true, d.Changes.Exists(x => x.Id == 4738 && x.Target == user && x.Admin && x.Detail.Contains("Reversible password encryption: on")));
        Is("live: added to Administrators", true, d.Changes.Exists(x => x.Id == 4732 && x.Admin));
        Is("live: failed sign-in", true, d.Failures.Exists(x => x.Target.Equals(user, StringComparison.OrdinalIgnoreCase) && x.Reason == ActivityRules.WrongPassword));
        Is("live: user auditing is seen", 1, d.Topics.Find(t => t.Name.StartsWith("Users")).SeenOn.Count);
        SignInData s = ActivityService.CollectSignIns(c, here, 24);
        foreach (var e in s.Errors) Console.WriteLine("        " + e.Check + ": " + e.Error);
        Is("live: sign-in questions are understood", 0, s.Errors.Count);
        ActivityData none = ActivityService.Collect(c, new List<string> { "no-such-server.invalid" }, 24);
        Is("live: a server that doesn't answer is reported once", 1, none.Errors.Count);
        Is("live: and not counted as read", 0, none.Read.Count);
        if (none.Errors.Count > 0) Console.WriteLine("        " + none.Errors[0].Check + ": " + none.Errors[0].Error);
    }
}
