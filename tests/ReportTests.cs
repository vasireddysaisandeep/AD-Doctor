using System;
using System.Collections.Generic;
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
