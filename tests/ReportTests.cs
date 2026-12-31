using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.AccessControl;
using ADDoctor;

/// <summary>Checks the rules behind the Reports page and the CSV export against made-up directory rows. Needs no domain.</summary>
static class ReportTests
{
    static int count, failed;
    static readonly DateTime Now = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Local);
    static readonly ReportContext X = new ReportContext { Now = Now, MaxPwdAge = TimeSpan.FromDays(90) };

    static void Is(string what, object expected, object actual)
    {
        count++;
        if (Equals(expected, actual)) return;
        failed++;
        Console.WriteLine("FAILED  " + what + ": expected <" + expected + ">, got <" + actual + ">");
    }

    static AdRow Row(params object[] pairs)
    {
        AdRow r = new AdRow();
        for (int i = 0; i < pairs.Length; i += 2) r.Props[(string)pairs[i]] = new List<object>(pairs[i + 1] is string[] ? (object[])pairs[i + 1] : new object[] { pairs[i + 1] });
        return r;
    }

    static long Ago(double days) { return Now.AddDays(-days).ToFileTimeUtc(); }

    static string Pwd(int uac, long set, params object[] more)
    {
        List<object> p = new List<object> { "userAccountControl", uac, "pwdLastSet", set };
        p.AddRange(more);
        return ReportService.Password(Row(p.ToArray()), X);
    }

    static RawSecurityDescriptor Sd(string dacl) { return new RawSecurityDescriptor("O:BAG:BAD:" + dacl); }

    static void Cells(string id, ReportResult res)
    {
        Is(id + " has rows", true, res.Rows.Count > 0);
        foreach (ReportRow r in res.Rows) Is(id + " cells", ReportService.All.Find(x => x.Id == id).Columns.Length, r.Cells.Length);
    }

    static GpoLink Link(string gpo, string at, int order, bool on, bool enforced)
    {
        return new GpoLink { GpoGuid = gpo, GpoName = "GPO " + gpo, TargetDn = at, TargetName = AdDecode.RdnValue(at), LinkOrder = order, LinkEnabled = on, Enforced = enforced };
    }

    static GpoAnalyzer.LinkHolder Holder(string dn, bool blocks, params GpoLink[] links)
    {
        GpoAnalyzer.LinkHolder h = new GpoAnalyzer.LinkHolder { Dn = dn, Name = AdDecode.RdnValue(dn), BlockInheritance = blocks };
        h.Links.AddRange(links);
        return h;
    }

    static readonly GpoInfo Baseline = new GpoInfo { Guid = "A", DisplayName = "Baseline", DistinguishedName = "CN=A,DC=x", Links = new List<GpoLink> { Link("A", "DC=x", 1, true, true) } };

    /// <summary>The reports on deleted objects, links, trusts, LAPS and so on.</summary>
    static void More()
    {
        AdRow ann = Row("name", "Ann", "sAMAccountName", "ann", "distinguishedName", "CN=Ann,OU=Sales,DC=x", "userAccountControl", 512, "objectClass", new[] { "top", "user" }, "lastLogonTimestamp", Ago(9), "userWorkstations", "PC1,PC2", "logonHours", new byte[21]);
        List<AdRow> one = new List<AdRow> { ann };
        AdRow team = Row("name", "Team", "distinguishedName", "CN=Team,DC=x", "groupType", -2147483646, "objectClass", new[] { "top", "group" });
        Dictionary<string, AdRow> objects = new Dictionary<string, AdRow>(StringComparer.OrdinalIgnoreCase) { { "CN=Ann,OU=Sales,DC=x", ann }, { "CN=Team,DC=x", team } };

        // exact last sign-in: the newest of all domain controllers and the replicated date
        Dictionary<string, KeyValuePair<DateTime, string>> last = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);
        ReportService.Newest(last, new List<AdRow> { Row("distinguishedName", "CN=Ann,OU=Sales,DC=x", "lastLogon", Ago(2)) }, "dc1.x");
        ReportService.Newest(last, new List<AdRow> { Row("distinguishedName", "CN=Ann,OU=Sales,DC=x", "lastLogon", Ago(5)), Row("distinguishedName", "CN=Bob,DC=x", "lastLogon", 0L) }, "dc2.x");
        ReportResult exact = new ReportResult();
        ReportService.PutExact(exact, ann, last, X);
        last.Clear();
        ReportService.PutExact(exact, ann, last, X);
        ReportService.PutExact(exact, Row("name", "Bob", "distinguishedName", "CN=Bob,DC=x"), last, X);
        Cells("users-exact", exact);
        Is("newest DC", "2026-06-13 12:00 dc1", exact.Rows[0].Cells[3] + " " + exact.Rows[0].Cells[5]);
        Is("replicated date when no DC knows", "2026-06-06 12:00", exact.Rows[1].Cells[3]);
        Is("never", "Never", exact.Rows[2].Cells[3]);

        // sign-in hours, workstations
        byte[] all = new byte[21];
        for (int i = 0; i < 21; i++) all[i] = 255;
        Is("no limit", -1, ReportService.HoursAllowed(all));
        Is("not set", -1, ReportService.HoursAllowed(null));
        all[0] = 0;
        Is("some hours", 160, ReportService.HoursAllowed(all));
        Cells("users-hours", ReportService.HourList(one));
        Is("no hours", "0 (never allowed)", ReportService.HourList(one).Rows[0].Cells[3]);
        Cells("users-workstations", ReportService.WorkstationList(one));

        // "user cannot change password"
        const string right = ";;CR;ab721a53-1e2f-11d0-9819-00aa0040529b;;";
        Is("denied for everyone", true, ReportService.CannotChangePassword(Sd("(OD" + right + "WD)")));
        Is("denied for the user itself", true, ReportService.CannotChangePassword(Sd("(OD" + right + "PS)")));
        Is("allowed", false, ReportService.CannotChangePassword(Sd("(OA" + right + "WD)")));
        Is("denied for another group", false, ReportService.CannotChangePassword(Sd("(OD" + right + "BA)")));

        // group members
        ReportResult members = new ReportResult(), nested = new ReportResult();
        ReportService.AddMembers(members, team, new List<string> { "CN=Ann,OU=Sales,DC=x", "CN=Team,DC=x", "CN=Lee\\, Kim,DC=other" }, objects, false);
        ReportService.AddMembers(nested, team, new List<string> { "CN=Ann,OU=Sales,DC=x", "CN=Team,DC=x" }, objects, true);
        Cells("groups-members", members);
        Cells("groups-nested", nested);
        Is("types", "User Group Other domain", members.Rows[0].Cells[2] + " " + members.Rows[1].Cells[2] + " " + members.Rows[2].Cells[2]);
        Is("only groups", 1, nested.Rows.Count);

        // who joined and left
        List<ReplValueMeta> meta = new List<ReplValueMeta> {
            new ReplValueMeta { Attribute = "member", ObjectDn = "CN=Ann,DC=x", Created = Now.AddDays(-400), LastChange = Now.AddDays(-3) },
            new ReplValueMeta { Attribute = "member", ObjectDn = "CN=Gone\\0ADEL:1234,CN=Deleted Objects,DC=x", Created = Now.AddDays(-400), LastChange = Now.AddDays(-2), Deleted = Now.AddDays(-2) },
            new ReplValueMeta { Attribute = "member", ObjectDn = "CN=Old,DC=x", Created = Now.AddDays(-400), LastChange = Now.AddDays(-400) }, new ReplValueMeta { Attribute = "managedBy", ObjectDn = "CN=Ann,DC=x", LastChange = Now } };
        List<ReportService.MemberChange> ch = ReportService.Changes("Domain Admins", meta, Now.AddDays(-90));
        Is("recent member changes", 2, ch.Count);
        Is("added", true, ch[0].Added);
        Is("removed", false, ch[1].Added);
        Is("name of a deleted member", "Gone", ch[1].Member);

        // BitLocker, LAPS
        AdRow p1 = Row("name", "PC1", "distinguishedName", "CN=PC1,DC=x", "operatingSystem", "Windows 11 Pro", "userAccountControl", 4096, "msLAPS-PasswordExpirationTime", Ago(-5));
        AdRow p2 = Row("name", "PC2", "distinguishedName", "CN=PC2,DC=x", "operatingSystem", "Windows 11 Pro", "userAccountControl", 4096, "ms-Mcs-AdmPwdExpirationTime", Ago(30).ToString());
        AdRow p3 = Row("name", "SRV", "distinguishedName", "CN=SRV,DC=x", "operatingSystem", "Windows Server 2022", "userAccountControl", 4096);
        List<AdRow> pcs = new List<AdRow> { p1, p2, p3 };
        ReportResult bit = ReportService.BitLockerRows(pcs, new List<AdRow> { Row("distinguishedName", "CN=2026{1},CN=PC1,DC=x", "whenCreated", Now.AddDays(-9)), Row("distinguishedName", "CN=2025{2},cn=pc1,DC=x", "whenCreated", Now.AddDays(-90)) });
        Cells("comp-bitlocker", bit);
        Is("keys", "Stored 2", bit.Rows[0].Cells[2] + " " + bit.Rows[0].Cells[3]);
        Is("client without key", (Severity?)Severity.Warning, bit.Rows[1].Mark);
        Is("server without key", (Severity?)null, bit.Rows[2].Mark);
        ReportResult laps = ReportService.LapsList(pcs, X);
        Cells("comp-laps", laps);
        Is("LAPS kinds", "Windows LAPS, Legacy LAPS, Not managed", laps.Rows[0].Cells[2] + ", " + laps.Rows[1].Cells[2] + ", " + laps.Rows[2].Cells[2]);
        Is("current", (Severity?)null, laps.Rows[0].Mark);
        Is("long overdue", (Severity?)Severity.Warning, laps.Rows[1].Mark);

        // Group Policy
        Cells("gpo-all", ReportService.GpoList(new List<GpoInfo> { Baseline }, X, null));
        ReportResult links = ReportService.LinkList(new List<GpoInfo> { Baseline }, new List<GpoLink> { Link("Z", "OU=S,DC=x", 1, true, false) });
        Cells("gpo-links", links);
        Is("link to a deleted policy", (Severity?)Severity.Critical, links.Rows[1].Mark);

        // trusts
        ReportResult tr = ReportService.TrustList(new List<AdRow> { Row("trustPartner", "a.local", "trustDirection", 3, "trustType", 2, "trustAttributes", 0x20), Row("trustPartner", "b.local", "trustDirection", 3, "trustType", 2, "trustAttributes", 0x8),
            Row("trustPartner", "c.local", "trustDirection", 2, "trustType", 2, "trustAttributes", 0), Row("trustPartner", "d.local", "trustDirection", 1, "trustType", 2, "trustAttributes", 0), Row("trustPartner", "e.local", "trustDirection", 2, "trustType", 2, "trustAttributes", 0x4) });
        Cells("sec-trusts", tr);
        Is("parent and child", "Same forest", tr.Rows[0].Cells[2]);
        Is("forest trust filters", "On", tr.Rows[1].Cells[3]);
        Is("external without a filter", (Severity?)Severity.Warning, tr.Rows[2].Mark);
        Is("they only trust us", (Severity?)null, tr.Rows[3].Mark);
        Is("quarantined", "On, strict", tr.Rows[4].Cells[3]);

        // spans, fine-grained policies, deleted objects
        Is("42 days", "42 days", ReportService.Span(-42 * TimeSpan.TicksPerDay));
        Is("one day", "1 day", ReportService.Span(-TimeSpan.TicksPerDay));
        Is("half an hour", "30 minutes", ReportService.Span(-30 * TimeSpan.TicksPerMinute));
        Is("no age", "None", ReportService.Span(long.MinValue));
        ReportResult pso = ReportService.PsoList(new List<AdRow> { Row("name", "Admins", "msDS-MaximumPasswordAge", long.MinValue, "msDS-PasswordComplexityEnabled", true, "msDS-PSOAppliesTo", "CN=Team,DC=x") });
        Cells("sec-fgpp", pso);
        Is("never expires", "Never expires", pso.Rows[0].Cells[4]);
        ReportResult dead = ReportService.DeletedRows(new List<AdRow> { Row("name", "Gone\nDEL:1234", "objectClass", new[] { "top", "user" }, "lastKnownParent", "OU=Sales,DC=corp,DC=local", "distinguishedName", "CN=Gone\\0ADEL:1234,CN=Deleted Objects,DC=corp,DC=local") });
        Cells("del-all", dead);
        Is("deleted name", "Gone", dead.Rows[0].Cells[0]);
        Is("where it was", "corp.local/Sales", dead.Rows[0].Cells[4]);
    }

    /// <summary>The dashboards for passwords, admins and the domain policy, and the map of OUs and Group Policies.</summary>
    static void Insights()
    {
        // ---- passwords
        Func<string, int, long, AdRow> user = (n, uac, set) => Row("name", n, "sAMAccountName", n, "distinguishedName", "CN=" + n + ",DC=x", "userAccountControl", uac, "pwdLastSet", set);
        PasswordInsight p = InsightService.Passwords(new List<AdRow> { user("fine", 512, Ago(10)), user("today", 512, Ago(89.8)), user("week", 512, Ago(85)), user("gone", 512, Ago(200)), user("never", 512 | 0x10000, Ago(500)), user("must", 512, 0), user("off", 514, Ago(500)), user("weak", 512 | 0x20, Ago(40)) }, X);
        Is("enabled accounts", 7, p.Users.Count);
        Is("disabled accounts", 1, p.Disabled);
        Is("within a day", 1, p.EndingIn(1));
        Is("within a week", 2, p.EndingIn(7));
        Is("today", 1, p.PerDay(30)[0]);
        Is("in five days", 1, p.PerDay(30)[5]);
        Is("weak", true, p.Users.Find(u => u.Sam == "weak").Weak);
        Is("age of a password that was never set", 5, PasswordInsight.AgeSlot(p.Users.Find(u => u.Sam == "must").AgeDays));
        Is("age slots", "0 1 2 3 4", string.Join(" ", new[] { 30, 31, 180, 365, 366 }.Select(n => PasswordInsight.AgeSlot(n).ToString()).ToArray()));

        // ---- admins
        AdminInsight a = new AdminInsight();
        AdRow svc = user("svc", 512 | 0x10000 | 0x400000, Ago(700));
        svc.Props["servicePrincipalName"] = new List<object> { "MSSQL/x" };
        svc.Props["lastLogonTimestamp"] = new List<object> { Ago(1) };
        InsightService.Fill(a, new List<AdRow> { Row("name", "Domain Admins", "distinguishedName", "CN=Domain Admins,DC=x") },
            new Dictionary<string, AdRow> { { "CN=svc,DC=x", svc }, { "CN=off,DC=x", user("off", 514, Ago(5)) } },
            new Dictionary<string, List<string>> { { "CN=svc,DC=x", new List<string> { "Domain Admins" } }, { "CN=off,DC=x", new List<string> { "Domain Admins" } } }, X);
        Is("most to look at comes first", "svc", a.Admins[0].Sam);
        Is("issues", AdminInsight.NoPreAuth + ", " + AdminInsight.Spn + ", " + AdminInsight.OldPwd + ", " + AdminInsight.NoExpiry, string.Join(", ", a.Admins[0].Issues.ToArray()));
        Is("disabled admin", 1, a.With(AdminInsight.Off));
        Is("group", "2 1", a.Groups[0].Users + " " + a.Groups[0].Active);

        // ---- domain policy
        AdRow d = Row("minPwdLength", 7, "pwdHistoryLength", 24, "maxPwdAge", -42 * TimeSpan.TicksPerDay, "minPwdAge", -TimeSpan.TicksPerDay, "pwdProperties", 1, "lockoutThreshold", 0, "ms-DS-MachineAccountQuota", 10);
        List<ReplAttrMeta> meta = new List<ReplAttrMeta> { new ReplAttrMeta { Attribute = "minPwdLength", LastChange = Now.AddDays(-4), Version = 6, OriginatingDc = "DC01" } };
        PolicyInsight pol = new PolicyInsight { Read = Now, Settings = InsightService.Settings(d, meta) };
        Is("below the suggested value", "Minimum password length, Lock the account after, Computers any user may join", string.Join(", ", pol.Settings.Where(s => s.Weak).Select(s => s.Name).ToArray()));
        Is("changed on", "DC01 " + Now.AddDays(-4), pol.Settings[0].Dc + " " + pol.Settings[0].Changed);
        string now = "", log = "";
        InsightService.Track(pol, ref now, ref log);
        Is("first time", null, pol.Before);
        Is("nothing to compare", 0, pol.Changes.Count);
        d.Props["minPwdLength"][0] = 14;
        d.Props["lockoutThreshold"][0] = 5;
        PolicyInsight next = new PolicyInsight { Read = Now.AddDays(1), Settings = InsightService.Settings(d, meta) };
        InsightService.Track(next, ref now, ref log);
        Is("time before", Now, next.Before);
        Is("changes", "Lock the account after: Never > 5 wrong passwords; Minimum password length: 7 characters > 14 characters", string.Join("; ", next.Changes.Select(c => c.Name + ": " + c.Old + " > " + c.New).ToArray()));
        PolicyInsight third = new PolicyInsight { Read = Now.AddDays(2), Settings = InsightService.Settings(d, meta) };
        InsightService.Track(third, ref now, ref log);
        Is("remembered", 2, third.Changes.Count);
        Is("nothing new", 0, third.Changes.Count(c => c.Seen == third.Read));

        // ---- map: Sales blocks inheritance, so only the enforced policy of the domain comes through
        Dictionary<string, GpoAnalyzer.LinkHolder> h = new Dictionary<string, GpoAnalyzer.LinkHolder>(StringComparer.OrdinalIgnoreCase);
        foreach (GpoAnalyzer.LinkHolder x in new[] { Holder("DC=x", false, Link("A", "DC=x", 1, true, true), Link("B", "DC=x", 2, true, false)), Holder("OU=Sales,DC=x", true, Link("C", "OU=Sales,DC=x", 2, true, false), Link("Z", "OU=Sales,DC=x", 1, true, false)),
            Holder("CN=Pune,CN=Sites,DC=x", false, Link("B", "CN=Pune,CN=Sites,DC=x", 1, false, false)) }) h[x.Dn] = x;
        GpoMap m = InsightService.Map("DC=x", "x", new List<GpoInfo> { Baseline, new GpoInfo { Guid = "B" }, new GpoInfo { Guid = "C", Flags = 3 } }, new[] { "OU=West,OU=Sales,DC=x", "OU=Sales,DC=x", "OU=IT,DC=x" },
            new List<AdRow> { Row("distinguishedName", "CN=Ann,OU=Sales,DC=x", "objectClass", new[] { "user" }), Row("distinguishedName", "CN=PC,OU=West,OU=Sales,DC=x", "objectClass", new[] { "user", "computer" }) }, h);
        Is("order", "x IT Sales West Pune", string.Join(" ", m.Nodes.Select(n => n.Name).ToArray()));
        Is("depth", "0 1 1 2 0", string.Join(" ", m.Nodes.Select(n => n.Depth.ToString()).ToArray()));
        Is("domain and IT", "A B", string.Join(" ", m.Nodes[1].Reach.Select(l => l.GpoGuid).ToArray()));
        Is("below a blocked OU, winner first", "A Z C", string.Join(" ", m.Nodes[3].Reach.Select(l => l.GpoGuid).ToArray()));
        Is("counts", "1 0 0 1", m.Nodes[2].Users + " " + m.Nodes[2].Computers + " " + m.Nodes[3].Users + " " + m.Nodes[3].Computers);
        Is("deleted", "Policy was deleted", m.StatusOf(m.Nodes[2].Links[0]));
        Is("link off", "Link is off", m.StatusOf(m.Nodes[4].Links[0]));

        // ---- the chart and the OU menu of a report
        Report users = ReportService.All.Find(r => r.Id == "users-all");
        List<ReportRow> rows = new List<ReportRow>();
        for (int i = 0; i < 30; i++)
        {
            string[] c = new string[users.Columns.Length];
            for (int k = 0; k < c.Length; k++) c[k] = users.Headers[k] == "Status" ? (i % 2 == 0 ? "Enabled" : "Disabled") : users.Headers[k] == "Department" ? "D" + i % 4 : users.Headers[k] == "Last sign-in" ? "2026-01-" + (i % 3 + 10) + " 10:00" : k == 0 ? "U" + i : "same";
            rows.Add(new ReportRow { Cells = c, Dn = "CN=U" + i + (i % 2 == 0 ? ",OU=West,OU=Sales" : ",OU=IT") + ",DC=corp,DC=local" });
        }
        Is("ways to count", "Department, Status", string.Join(", ", ReportsView.Ways(users, rows).Select(i => users.Headers[i]).ToArray()));
        Is("places", "DC=corp,DC=local | OU=IT,DC=corp,DC=local | OU=Sales,DC=corp,DC=local | OU=West,OU=Sales,DC=corp,DC=local", string.Join(" | ", ReportsView.Places(rows).ToArray()));
    }

    static int Main()
    {
        // ---- every report is complete
        HashSet<string> ids = new HashSet<string>();
        foreach (Report r in ReportService.All)
        {
            Is(r.Id + " is unique", true, ids.Add(r.Id));
            Is(r.Id + " category", true, Array.IndexOf(ReportService.Categories, r.Category) >= 0);
            string[] v = r.VisibleColumns;
            Is(r.Id + " fits the table", true, v.Length > 1 && v.Length <= 10);
            for (int i = 0; i < v.Length; i++) Is(r.Id + " file-only columns come last", r.Columns[i], v[i]);
        }

        // ---- rows have one cell per column
        AdRow full = Row("name", "Ann", "sAMAccountName", "ann", "distinguishedName", "CN=Ann,OU=Sales,DC=corp,DC=local", "userAccountControl", 512, "pwdLastSet", Ago(1),
            "manager", "CN=Lee\\, Kim,DC=corp,DC=local", "accountExpires", long.MaxValue, "objectClass", new[] { "top", "user" });
        List<AdRow> one = new List<AdRow> { full };
        Dictionary<string, ReportResult> byId = new Dictionary<string, ReportResult> {
            { "users-all", ReportService.UserList(one, X, null) }, { "pwd-all", ReportService.PasswordList(one, X, null) }, { "users-service", ReportService.ServiceAccounts(one) },
            { "groups-all", ReportService.GroupList(one, X, null) }, { "comp-all", ReportService.ComputerList(one, X, null) }, { "comp-delegation", ReportService.DelegationList(one) },
            { "contact-all", ReportService.ContactList(one, X, null) }, { "printer-all", ReportService.PrinterList(one, X, null) }, { "sec-aes", ReportService.AesList(one) } };
        foreach (KeyValuePair<string, ReportResult> kv in byId)
            Is(kv.Key + " cells", ReportService.All.Find(r => r.Id == kv.Key).Columns.Length, kv.Value.Rows[0].Cells.Length);
        More();
        Insights();
        string[] u = byId["users-all"].Rows[0].Cells;
        Is("never signed in", "Never", u[3]);
        Is("no expiry date", "Never", u[5]);
        Is("manager name", "Lee, Kim", u[7]);
        Is("location", "corp.local/Sales", u[11]);

        // ---- password state
        Is("valid", "Valid", Pwd(512, Ago(10)));
        Is("expires soon", "Expires soon", Pwd(512, Ago(80)));
        Is("expired", "Expired", Pwd(512, Ago(100)));
        Is("must change", "Must change", Pwd(512, 0));
        Is("flag wins", "Never expires", Pwd(512 | 0x10000, Ago(100)));
        Is("DC says never", "Never expires", Pwd(512, Ago(100), "msDS-UserPasswordExpiryTimeComputed", long.MaxValue));
        Is("fine-grained policy", "Valid", Pwd(512, Ago(100), "msDS-UserPasswordExpiryTimeComputed", Ago(-60)));

        // ---- delegation, AES, printers
        AdRow pc = Row("name", "PC", "distinguishedName", "CN=PC,DC=x", "userAccountControl", 0x1000 | 0x80000);
        AdRow dc = Row("name", "DC", "distinguishedName", "CN=DC,DC=x", "userAccountControl", 0x2000 | 0x80000);
        ReportResult del = ReportService.DelegationList(new List<AdRow> { pc, dc });
        Is("unconstrained computer", (Severity?)Severity.Critical, del.Rows[0].Mark);
        Is("domain controller", (Severity?)null, del.Rows[1].Mark);
        Is("RC4 only", "Not allowed", ReportService.AesList(new List<AdRow> { Row("msDS-SupportedEncryptionTypes", 4) }).Rows[0].Cells[4]);
        Is("not set", "Not set, domain default", ReportService.AesList(new List<AdRow> { Row("name", "svc") }).Rows[0].Cells[4]);
        Is("color unknown", "", ReportService.PrinterList(new List<AdRow> { Row("name", "p") }, X, null).Rows[0].Cells[5]);
        Is("color", "Yes", ReportService.PrinterList(new List<AdRow> { Row("printColor", true) }, X, null).Rows[0].Cells[5]);

        // ---- OUs
        Is("GPO links", 2, ReportService.LinkCount("[LDAP://cn={A},DC=x;0][LDAP://cn={B},DC=x;2]"));
        Is("no links", 0, ReportService.LinkCount(" "));
        Is("protected", true, ReportService.IsProtected(Sd("(D;;DTSD;;;WD)")));
        Is("inherit-only entry", false, ReportService.IsProtected(Sd("(D;CIIO;DTSD;;;WD)")));
        Is("not protected", false, ReportService.IsProtected(Sd("(A;;GA;;;WD)")));

        // ---- DCSync
        const string dom = "S-1-5-21-1-2-3";
        Dictionary<string, string> s = ReportService.SecretReaders(Sd(
            "(OA;;CR;1131f6ad-9c07-11d1-f79f-00c04fc2dcd2;;" + dom + "-1105)(OA;;CR;1131f6aa-9c07-11d1-f79f-00c04fc2dcd2;;" + dom + "-1106)" +
            "(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;" + dom + "-519)(A;CIIO;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;" + dom + "-1107)(A;;LCRPLORC;;;AU)(A;;CR;;;" + dom + "-1108)"));
        Is("all changes", "Replicate all directory changes", s.ContainsKey(dom + "-1105") ? s[dom + "-1105"] : null);
        Is("changes without secrets", false, s.ContainsKey(dom + "-1106"));
        Is("full control", "Full control of the domain", s.ContainsKey(dom + "-519") ? s[dom + "-519"] : null);
        Is("inherit-only", false, s.ContainsKey(dom + "-1107"));
        Is("extended rights", "All extended rights", s.ContainsKey(dom + "-1108") ? s[dom + "-1108"] : null);
        Is("trustees", 3, s.Count);
        Is("Domain Controllers expected", true, ReportService.ExpectedSecretReader(dom + "-516", dom));
        Is("other domain's admins not expected", false, ReportService.ExpectedSecretReader("S-1-5-21-9-9-9-512", dom));
        Is("user not expected", false, ReportService.ExpectedSecretReader(dom + "-1105", dom));

        // ---- CSV
        Is("quotes", "\"a \"\"b\"\", c\"", CsvText.Cell("a \"b\", c"));
        Is("formula", "\"'=HYPERLINK(1)\"", CsvText.Cell("=HYPERLINK(1)"));
        Is("formula after a space", "\"' @SUM(1)\"", CsvText.Cell(" @SUM(1)"));
        Is("plus formula", "\"'+cmd|x\"", CsvText.Cell("+cmd|x"));
        Is("phone", "\"+91 (40) 1234-567\"", CsvText.Cell("+91 (40) 1234-567"));
        Is("dash", "\"-\"", CsvText.Cell("-"));
        Is("empty", "\"\"", CsvText.Cell(null));
        Is("table", "\"A\",\"B\"\r\n\"1\",\"\"\r\n", CsvText.Build(new[] { "A", "B" }, new[] { new[] { "1" } }));

        Console.WriteLine(count - failed + " of " + count + " checks passed, " + ReportService.All.Count + " reports");
        return failed == 0 ? 0 : 1;
    }
}
