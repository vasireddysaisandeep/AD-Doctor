using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ADDoctor
{
    /// <summary>One line of a report. Cells follow the report's columns, the CSV-only ones included.</summary>
    public class ReportRow
    {
        public string Dn;           // object to open on double-click
        public string[] Cells;
        public Severity? Mark;      // row colour
    }

    public class ReportResult
    {
        public List<ReportRow> Rows = new List<ReportRow>();
        public List<string> Notes = new List<string>();   // anything that makes the list incomplete
        public DateTime Read = DateTime.Now;
    }

    /// <summary>What the reports need to judge a row: the domain password policy and the time of the run.</summary>
    public class ReportContext
    {
        public DateTime Now = DateTime.Now;
        public TimeSpan? MaxPwdAge;
    }

    /// <summary>A list over the whole domain. Read-only.</summary>
    public class Report
    {
        public string Id, Category, Title, Description;
        /// <summary>"Header|width" as in U.Table. Columns with the width "csv" come last and are only written to the file.</summary>
        public string[] Columns;
        public Func<AdConnection, ReportContext, ReportResult> Run;

        public string[] Headers
        {
            get
            {
                string[] h = new string[Columns.Length];
                for (int i = 0; i < h.Length; i++) h[i] = Columns[i].Split('|')[0];
                return h;
            }
        }

        public string[] VisibleColumns { get { return Array.FindAll(Columns, delegate (string c) { return !c.EndsWith("|csv", StringComparison.Ordinal); }); } }
    }

    public static partial class ReportService
    {
        public const int RecentDays = 30, SoonDays = 14, ExpirySoonDays = 30, InactiveDays = 90, OldPasswordDays = 180;

        public const string Users = "Users", Passwords = "Passwords", Admins = "Admin accounts", Groups = "Groups", Computers = "Computers",
            Ous = "Organizational units", Contacts = "Contacts", Printers = "Printers", Security = "Security", Gpos = "Group Policy", Deleted = "Deleted objects";
        public static readonly string[] Categories = { Users, Passwords, Admins, Groups, Computers, Ous, Gpos, Contacts, Printers, Security, Deleted };

        internal const string UserFilter = "(&(objectCategory=person)(objectClass=user))";
        internal const string Bit = ":1.2.840.113556.1.4.803:=";
        const string InChain = ":1.2.840.113556.1.4.1941:=";

        internal static readonly string[] UserProps = { "name", "displayName", "sAMAccountName", "distinguishedName", "userAccountControl", "lockoutTime",
            "pwdLastSet", "lastLogonTimestamp", "whenCreated", "whenChanged", "sIDHistory", "accountExpires", "adminCount", "mail", "title", "department", "manager", "servicePrincipalName",
            "msDS-UserPasswordExpiryTimeComputed", "msDS-User-Account-Control-Computed" };
        static readonly string[] UserCols = { "Name|1.3*", "Logon name|140", "Status|80", "Last sign-in|135", "Password set|135", "Account expires|135",
            "Department|*", "Manager|*", "Title|csv", "E-mail|csv", "Created|csv", "Location|csv", "Distinguished name|csv" };
        static readonly string[] PwdCols = { "Name|1.3*", "Logon name|150", "Status|80", "Password|120", "Password set|135", "Age (days)|80", "Password expires|135",
            "Last sign-in|135", "E-mail|csv", "Location|csv", "Distinguished name|csv" };
        static readonly string[] AdminCols = { "Name|1.2*", "Logon name|150", "Status|80", "Admin groups|1.6*", "Password set|135", "Age (days)|80", "Last sign-in|135",
            "Password|csv", "Location|csv", "Distinguished name|csv" };
        static readonly string[] GroupProps = { "name", "sAMAccountName", "distinguishedName", "groupType", "managedBy", "mail", "description", "whenCreated", "whenChanged", "objectSid", "adminCount" };
        static readonly string[] GroupCols = { "Name|1.2*", "Type|170", "Managed by|*", "E-mail|*", "Description|1.4*", "Created|135", "Logon name|csv", "Changed|csv", "Location|csv", "Distinguished name|csv" };
        static readonly string[] CompProps = { "name", "dNSHostName", "sAMAccountName", "distinguishedName", "userAccountControl", "operatingSystem", "operatingSystemVersion",
            "lastLogonTimestamp", "pwdLastSet", "whenCreated", "description", "managedBy", "msDS-AllowedToDelegateTo", "msDS-AllowedToActOnBehalfOfOtherIdentity" };
        static readonly string[] CompCols = { "Name|*", "Operating system|1.4*", "Version|120", "Status|80", "Last sign-in|135", "Created|135", "Location|1.4*",
            "DNS name|csv", "Password set|csv", "Managed by|csv", "Description|csv", "Distinguished name|csv" };
        static readonly string[] ContactCols = { "Name|1.2*", "E-mail|1.3*", "Phone|140", "Mobile|140", "Company|*", "Department|*", "Changed|135", "Title|csv", "Manager|csv", "Created|csv", "Location|csv", "Distinguished name|csv" };
        static readonly string[] OuCols = { "Name|*", "Path|2*", "Users|70", "Computers|85", "Groups|70", "Linked GPOs|95", "Blocks inheritance|130", "Protected from deletion|160",
            "Managed by|csv", "Description|csv", "Created|csv", "Distinguished name|csv" };

        // ============================================================ the reports

        public static readonly List<Report> All;
        static ReportService() { All = BuildList(); }   // after the fields of both files are set

        static List<Report> BuildList()
        {
            List<Report> l = new List<Report>();

            Func<string, string, string, Func<AdRow, ReportContext, bool>, Report> user = delegate (string id, string title, string text, Func<AdRow, ReportContext, bool> keep)
            { return Add(l, id, Users, title, text, UserCols, (c, x) => UserList(c.Search(c.DomainDn, UserFilter, UserProps, SearchScope.Subtree, 0), x, keep)); };
            user("users-all", "All users", "Every user account with its status, last sign-in, department and manager.", null);
            user("users-created", "Recently created users", "Accounts created in the last " + RecentDays + " days.", (r, x) => Within(r.Date("whenCreated"), x.Now.AddDays(-RecentDays), x.Now));
            user("users-expiring", "Accounts about to expire", "Accounts with an expiry date in the next " + ExpirySoonDays + " days.", (r, x) => Within(r.FileTime("accountExpires"), x.Now, x.Now.AddDays(ExpirySoonDays)));
            user("users-expired", "Expired accounts", "Accounts whose expiry date has passed. Nobody can sign in with them.", (r, x) => r.FileTime("accountExpires") <= x.Now);
            user("users-inactive", "Inactive users", "Enabled accounts with no sign-in for " + InactiveDays + " days.", (r, x) => !Disabled(r) && Inactive(r, x));
            user("users-never", "Users who never signed in", "Enabled accounts without any recorded sign-in.", (r, x) => !Disabled(r) && !r.FileTime("lastLogonTimestamp").HasValue);
            user("users-disabled", "Disabled users", "Accounts that are switched off.", (r, x) => Disabled(r));
            user("users-locked", "Locked-out users", "Accounts that are locked out right now.", (r, x) => Locked(r));
            user("users-no-manager", "Users without a manager", "Enabled accounts with an empty Manager field.", (r, x) => !Disabled(r) && r.Str("manager").Length == 0);
            user("users-no-mail", "Users without an e-mail address", "Enabled accounts with an empty E-mail field.", (r, x) => !Disabled(r) && r.Str("mail").Length == 0);
            Add(l, "users-service", Users, "Service accounts", "User accounts with a service principal name, and managed service accounts.",
                new[] { "Name|1.2*", "Logon name|150", "Type|150", "Status|80", "Password set|135", "Last sign-in|135", "Service principal names|2*", "Location|csv", "Distinguished name|csv" },
                (c, x) => ServiceAccounts(c.Search(c.DomainDn, "(|(&(objectCategory=person)(objectClass=user)(servicePrincipalName=*))(objectClass=msDS-GroupManagedServiceAccount)(objectClass=msDS-ManagedServiceAccount))",
                    With(UserProps, "objectClass"), SearchScope.Subtree, 0)));

            Func<string, string, string, Func<AdRow, ReportContext, bool>, Report> pwd = delegate (string id, string title, string text, Func<AdRow, ReportContext, bool> keep)
            { return Add(l, id, Passwords, title, text, PwdCols, (c, x) => PasswordList(c.Search(c.DomainDn, UserFilter, UserProps, SearchScope.Subtree, 0), x, keep)); };
            pwd("pwd-all", "Password details of all users", "When every password was set and when it expires.", null);
            pwd("pwd-expiring", "Passwords about to expire", "Enabled accounts whose password expires in the next " + SoonDays + " days.", (r, x) => !Disabled(r) && Password(r, x) == "Expires soon");
            pwd("pwd-expired", "Expired passwords", "Enabled accounts whose password has expired.", (r, x) => !Disabled(r) && Password(r, x) == "Expired");
            pwd("pwd-changed", "Recently changed passwords", "Passwords changed or reset in the last " + RecentDays + " days.", (r, x) => Within(r.FileTime("pwdLastSet"), x.Now.AddDays(-RecentDays), x.Now));
            pwd("pwd-old", "Old passwords", "Enabled accounts whose password is older than " + OldPasswordDays + " days.", (r, x) => !Disabled(r) && OldPassword(r, x));
            pwd("pwd-never", "Passwords that never expire", "Enabled accounts that are exempt from password expiry.", (r, x) => !Disabled(r) && Password(r, x) == "Never expires");
            pwd("pwd-notrequired", "Password not required", "Accounts that may have an empty password (PASSWD_NOTREQD).", (r, x) => (r.Int("userAccountControl") & 0x20) != 0);
            pwd("pwd-reversible", "Reversible encryption", "Accounts whose password is stored so that it can be read back.", (r, x) => (r.Int("userAccountControl") & 0x80) != 0);

            Add(l, "admin-all", Admins, "All admin accounts", "Users in the built-in admin groups, through nested groups too.", AdminCols, (c, x) => AdminList(c, x, null));
            Add(l, "admin-old", Admins, "Admins with old passwords", "Enabled admin accounts whose password is older than " + OldPasswordDays + " days.", AdminCols, (c, x) => AdminList(c, x, r => !Disabled(r) && OldPassword(r, x)));
            Add(l, "admin-inactive", Admins, "Inactive admins", "Enabled admin accounts with no sign-in for " + InactiveDays + " days.", AdminCols, (c, x) => AdminList(c, x, r => !Disabled(r) && Inactive(r, x)));

            Func<string, string, string, string, Func<AdRow, ReportContext, bool>, Report> group = delegate (string id, string title, string text, string filter, Func<AdRow, ReportContext, bool> keep)
            { return Add(l, id, Groups, title, text, GroupCols, (c, x) => GroupList(c.Search(c.DomainDn, "(&(objectCategory=group)" + filter + ")", GroupProps, SearchScope.Subtree, 0), x, keep)); };
            group("groups-all", "All groups", "Every group with its type, manager and description.", "", null);
            group("groups-no-manager", "Groups without a manager", "Groups with an empty Managed by field. Built-in groups are left out.", "(!(managedBy=*))(!(isCriticalSystemObject=TRUE))", null);
            group("groups-empty", "Empty groups", "Groups without direct members. Built-in groups are left out.", "(!(member=*))(!(isCriticalSystemObject=TRUE))", null);
            group("groups-security", "Security groups", "Groups that can be given access to something.", "(groupType" + Bit + "2147483648)", null);
            group("groups-distribution", "Distribution groups", "Groups used for e-mail only.", "(!(groupType" + Bit + "2147483648))", null);
            group("groups-created", "Recently created groups", "Groups created in the last " + RecentDays + " days.", "", (r, x) => Within(r.Date("whenCreated"), x.Now.AddDays(-RecentDays), x.Now));

            Func<string, string, string, Func<AdRow, ReportContext, bool>, Report> comp = delegate (string id, string title, string text, Func<AdRow, ReportContext, bool> keep)
            { return Add(l, id, Computers, title, text, CompCols, (c, x) => ComputerList(c.Search(c.DomainDn, "(objectCategory=computer)", CompProps, SearchScope.Subtree, 0), x, keep)); };
            comp("comp-all", "All computers", "Every computer account with its operating system and last sign-in.", null);
            comp("comp-servers", "Servers", "Computers that run Windows Server.", (r, x) => r.Str("operatingSystem").IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0);
            comp("comp-inactive", "Inactive computers", "Enabled computers with no sign-in for " + InactiveDays + " days.", (r, x) => !Disabled(r) && Inactive(r, x));
            comp("comp-disabled", "Disabled computers", "Computer accounts that are switched off.", (r, x) => Disabled(r));
            comp("comp-unsupported", "Unsupported operating systems", "Computers whose Windows version no longer gets security updates. Extended updates you paid for are not known to AD.",
                (r, x) => DomainAudit.Collector.Unsupported.IsMatch(r.Str("operatingSystem")));
            comp("comp-created", "Recently joined computers", "Computer accounts created in the last " + RecentDays + " days.", (r, x) => Within(r.Date("whenCreated"), x.Now.AddDays(-RecentDays), x.Now));
            Add(l, "comp-delegation", Computers, "Computers trusted for delegation", "Computers that may act for the users who connect to them. Unconstrained is the dangerous kind; it is normal on domain controllers only.",
                new[] { "Name|*", "Delegation|180", "To|2*", "Operating system|1.3*", "Status|80", "Location|csv", "Distinguished name|csv" },
                (c, x) => DelegationList(c.Search(c.DomainDn, "(&(objectCategory=computer)(|(userAccountControl" + Bit + "524288)(msDS-AllowedToDelegateTo=*)(msDS-AllowedToActOnBehalfOfOtherIdentity=*)))", CompProps, SearchScope.Subtree, 0)));

            Add(l, "ou-all", Ous, "All organizational units", "Every OU with what is directly in it, its linked GPOs and its deletion protection.", OuCols, (c, x) => OuList(c, null));
            Add(l, "ou-empty", Ous, "Empty OUs", "OUs that contain nothing at all.", OuCols, (c, x) => OuList(c, o => o.Empty));
            Add(l, "ou-unprotected", Ous, "OUs not protected from deletion", "OUs that can be deleted by accident. Turn on the protection on the Object tab in Active Directory Users and Computers.", OuCols,
                (c, x) => OuList(c, o => o.Protected == false));
            Add(l, "ou-block", Ous, "OUs that block inheritance", "GPOs linked above these OUs don't apply in them, unless they are enforced.", OuCols, (c, x) => OuList(c, o => o.Blocks));
            Add(l, "ou-gpo", Ous, "OUs with linked GPOs", "OUs that have at least one Group Policy link of their own.", OuCols, (c, x) => OuList(c, o => o.Links > 0));

            Func<string, string, string, string, Func<AdRow, ReportContext, bool>, Report> contact = delegate (string id, string title, string text, string filter, Func<AdRow, ReportContext, bool> keep)
            { return Add(l, id, Contacts, title, text, ContactCols, (c, x) => ContactList(c.Search(c.DomainDn, "(&(objectCategory=person)(objectClass=contact)" + filter + ")",
                new[] { "name", "displayName", "distinguishedName", "mail", "telephoneNumber", "mobile", "company", "department", "title", "manager", "whenCreated", "whenChanged" }, SearchScope.Subtree, 0), x, keep)); };
            contact("contact-all", "All contacts", "Every contact with its address and phone numbers.", "", null);
            contact("contact-missing", "Contacts without e-mail or phone", "Contacts that lack an e-mail address, or have neither a phone nor a mobile number.", "(|(!(mail=*))(&(!(telephoneNumber=*))(!(mobile=*))))", null);
            contact("contact-changed", "Recently changed contacts", "Contacts created or changed in the last " + RecentDays + " days.", "", (r, x) => Within(r.Date("whenChanged"), x.Now.AddDays(-RecentDays), x.Now));
            contact("contact-managers", "Contacts who are managers", "Contacts named as the manager of someone.", "(directReports=*)", null);

            Func<string, string, string, Func<AdRow, ReportContext, bool>, Report> printer = delegate (string id, string title, string text, Func<AdRow, ReportContext, bool> keep)
            { return Add(l, id, Printers, title, text,
                new[] { "Name|1.2*", "Server|*", "Share|1.4*", "Location|*", "Driver|1.3*", "Color|60", "Duplex|65", "Changed|135", "Port|csv", "Comment|csv", "Created|csv", "Distinguished name|csv" },
                (c, x) => PrinterList(c.Search(c.DomainDn, "(objectCategory=printQueue)", new[] { "name", "printerName", "distinguishedName", "serverName", "uNCName", "location", "driverName",
                    "printColor", "printDuplexSupported", "portName", "description", "whenCreated", "whenChanged" }, SearchScope.Subtree, 0), x, keep)); };
            printer("printer-all", "All printers", "Every printer that is published in Active Directory.", null);
            printer("printer-color", "Color printers", "Published printers that can print in color.", (r, x) => YesNo(r, "printColor") == "Yes");
            printer("printer-mono", "Black-and-white printers", "Published printers without color.", (r, x) => YesNo(r, "printColor") == "No");
            printer("printer-changed", "Recently changed printers", "Printers published or changed in the last " + RecentDays + " days.", (r, x) => Within(r.Date("whenChanged"), x.Now.AddDays(-RecentDays), x.Now));

            Add(l, "sec-aes", Security, "Accounts without AES encryption", "Accounts whose Kerberos settings leave out AES, and service accounts without a setting, which follow the domain default. Without AES, tickets use RC4 or DES, which are easy to crack.",
                new[] { "Name|1.2*", "Logon name|160", "Type|90", "Status|80", "AES|210", "Allowed encryption|1.2*", "Password set|135", "Location|csv", "Distinguished name|csv" },
                (c, x) => AesList(c.Search(c.DomainDn, "(&(|(&(objectCategory=person)(objectClass=user))(objectCategory=computer)(objectClass=msDS-GroupManagedServiceAccount))(!(sAMAccountName=krbtgt))" +
                    "(|(userAccountControl" + Bit + "2097152)(&(msDS-SupportedEncryptionTypes=*)(!(msDS-SupportedEncryptionTypes=0))(!(msDS-SupportedEncryptionTypes" + Bit + "8))(!(msDS-SupportedEncryptionTypes" + Bit + "16)))" +
                    "(&(objectCategory=person)(servicePrincipalName=*)(|(!(msDS-SupportedEncryptionTypes=*))(msDS-SupportedEncryptionTypes=0)))))",
                    new[] { "name", "displayName", "sAMAccountName", "distinguishedName", "objectClass", "userAccountControl", "pwdLastSet", "msDS-SupportedEncryptionTypes", "msDS-User-Account-Control-Computed" }, SearchScope.Subtree, 0)));
            Add(l, "sec-dcsync", Security, "Who can copy all passwords (DCSync)", "Accounts and groups that may replicate the domain's secrets, and so read every password hash. Microsoft Entra Connect needs this right for password hash sync.",
                new[] { "Account|1.2*", "Type|160", "Right|1.2*", "Verdict|1.6*", "SID|csv", "Distinguished name|csv" }, DcSyncList);
            AddMore(l, user, pwd, group, comp);
            // the page shows them by category
            List<Report> sorted = new List<Report>();
            foreach (string cat in Categories) sorted.AddRange(l.FindAll(r => r.Category == cat));
            return sorted;
        }

        static Report Add(List<Report> l, string id, string category, string title, string text, string[] cols, Func<AdConnection, ReportContext, ReportResult> run)
        {
            Report r = new Report { Id = id, Category = category, Title = title, Description = text, Columns = cols, Run = run };
            l.Add(r);
            return r;
        }

        internal static string[] With(string[] a, params string[] more)
        {
            List<string> l = new List<string>(a);
            l.AddRange(more);
            return l.ToArray();
        }

        public static ReportResult Run(Report r, AdConnection c)
        {
            ReportResult res = r.Run(c, new ReportContext { MaxPwdAge = c.Policy.MaxPwdAge });
            res.Rows.Sort(delegate (ReportRow a, ReportRow b) { return string.Compare(a.Cells[0], b.Cells[0], StringComparison.CurrentCultureIgnoreCase); });
            return res;
        }

        // ============================================================ judging one account

        internal static bool Disabled(AdRow r) { return (r.Int("userAccountControl") & 2) != 0; }
        internal static bool Locked(AdRow r) { return (r.Int("msDS-User-Account-Control-Computed") & 0x10) != 0; }   // the DC works this out, fine-grained policies included

        internal static bool Within(DateTime? d, DateTime from, DateTime to) { return d.HasValue && d.Value >= from && d.Value <= to; }

        /// <summary>No sign-in since the limit. An account that never signed in counts once it is that old itself (same rule as the dashboard).</summary>
        internal static bool Inactive(AdRow r, ReportContext x)
        {
            DateTime? last = r.FileTime("lastLogonTimestamp") ?? r.Date("whenCreated");
            return !last.HasValue || last.Value < x.Now.AddDays(-InactiveDays);
        }

        internal static bool OldPassword(AdRow r, ReportContext x) { return r.FileTime("pwdLastSet") < x.Now.AddDays(-OldPasswordDays); }

        internal static DateTime? PasswordExpiry(AdRow r, ReportContext x)
        {
            // the DC computes this with fine-grained policies in mind; only estimate when it is missing altogether
            if (r.Has("msDS-UserPasswordExpiryTimeComputed")) return r.FileTime("msDS-UserPasswordExpiryTimeComputed");
            DateTime? set = r.FileTime("pwdLastSet");
            if (!set.HasValue || !x.MaxPwdAge.HasValue || x.MaxPwdAge.Value == TimeSpan.MaxValue || x.MaxPwdAge.Value <= TimeSpan.Zero) return null;
            return set.Value + x.MaxPwdAge.Value;
        }

        public static string Password(AdRow r, ReportContext x)
        {
            if ((r.Int("userAccountControl") & 0x10000) != 0) return "Never expires";
            if (r.Long("pwdLastSet") == 0) return "Must change";
            DateTime? e = PasswordExpiry(r, x);
            if (!e.HasValue) return "Never expires";
            return e.Value < x.Now ? "Expired" : e.Value < x.Now.AddDays(SoonDays) ? "Expires soon" : "Valid";
        }

        internal static string Status(AdRow r) { return Disabled(r) ? "Disabled" : Locked(r) ? "Locked" : "Enabled"; }
        static Severity? StatusMark(AdRow r) { return !Disabled(r) && Locked(r) ? Severity.Critical : (Severity?)null; }

        internal static string When(DateTime? d) { return d.HasValue ? d.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : ""; }
        internal static string SignIn(AdRow r) { DateTime? d = r.FileTime("lastLogonTimestamp"); return d.HasValue ? When(d) : "Never"; }
        internal static string Age(DateTime? d, ReportContext x) { return d.HasValue ? ((int)(x.Now - d.Value).TotalDays).ToString(CultureInfo.InvariantCulture) : ""; }
        internal static string Person(AdRow r) { return r.Str("displayName").Length > 0 ? r.Str("displayName") : r.Str("name"); }
        static string Ref(AdRow r, string attr) { return r.Str(attr).Length > 0 ? AdDecode.RdnValue(r.Str(attr)) : ""; }
        internal static string Dn(AdRow r) { return r.Str("distinguishedName"); }
        internal static string Place(AdRow r) { return AdDecode.ContainerPath(AdDecode.ParentDn(Dn(r)) ?? ""); }

        static string YesNo(AdRow r, string attr)
        {
            object o = r.Get(attr);
            return o is bool ? ((bool)o ? "Yes" : "No") : "";
        }

        static void Put(ReportResult res, AdRow r, Severity? mark, params string[] cells) { res.Rows.Add(new ReportRow { Dn = Dn(r), Mark = mark, Cells = cells }); }

        // ============================================================ rows

        public static ReportResult UserList(List<AdRow> rows, ReportContext x, Func<AdRow, ReportContext, bool> keep)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
                if (keep == null || keep(r, x))
                {
                    DateTime? ends = r.FileTime("accountExpires");
                    Put(res, r, StatusMark(r) ?? (!Disabled(r) && ends <= x.Now ? Severity.Warning : (Severity?)null),
                        Person(r), r.Str("sAMAccountName"), Status(r), SignIn(r), When(r.FileTime("pwdLastSet")), ends.HasValue ? When(ends) : "Never",
                        r.Str("department"), Ref(r, "manager"), r.Str("title"), r.Str("mail"), When(r.Date("whenCreated")), Place(r), Dn(r));
                }
            return res;
        }

        public static ReportResult PasswordList(List<AdRow> rows, ReportContext x, Func<AdRow, ReportContext, bool> keep)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
                if (keep == null || keep(r, x))
                {
                    string p = Password(r, x);
                    DateTime? set = r.FileTime("pwdLastSet");
                    Put(res, r, Disabled(r) ? (Severity?)null : p == "Expired" ? Severity.Critical : p == "Expires soon" ? Severity.Warning : (Severity?)null,
                        Person(r), r.Str("sAMAccountName"), Status(r), p, When(set), Age(set, x), p == "Never expires" ? "Never" : p == "Must change" ? "" : When(PasswordExpiry(r, x)),
                        SignIn(r), r.Str("mail"), Place(r), Dn(r));
                }
            return res;
        }

        public static ReportResult ServiceAccounts(List<AdRow> rows)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
            {
                if (r.Str("sAMAccountName").Equals("krbtgt", StringComparison.OrdinalIgnoreCase)) continue;
                List<string> cls = r.GetStrings("objectClass");
                string type = cls.Contains("msDS-GroupManagedServiceAccount") ? "Group managed" : cls.Contains("msDS-ManagedServiceAccount") ? "Managed" : "User account";
                Put(res, r, StatusMark(r), Person(r), r.Str("sAMAccountName"), type, Status(r), When(r.FileTime("pwdLastSet")), SignIn(r),
                    string.Join("; ", r.GetStrings("servicePrincipalName").ToArray()), Place(r), Dn(r));
            }
            return res;
        }

        static ReportResult AdminList(AdConnection c, ReportContext x, Func<AdRow, bool> keep)
        {
            ReportResult res = new ReportResult();
            AdminRead a = ReadAdmins(c, res.Notes);
            foreach (KeyValuePair<string, AdRow> u in a.Users)
                if (keep == null || keep(u.Value)) AddAdmin(res, u.Value, a.Via[u.Key], x);
            return res;
        }

        /// <summary>The built-in admin groups and every user in them, through nested groups too.</summary>
        internal class AdminRead
        {
            public List<AdRow> Groups = new List<AdRow>();
            public Dictionary<string, AdRow> Users;
            public Dictionary<string, List<string>> Via;    // user -> names of the admin groups
        }

        internal static AdminRead ReadAdmins(AdConnection c, List<string> notes)
        {
            AdminRead res = new AdminRead();
            List<SecurityIdentifier> sids = new List<SecurityIdentifier>();
            foreach (int rid in new[] { 512, 519, 518 }) { SecurityIdentifier s = c.DomainRidSid(rid); if (s != null) sids.Add(s); }
            foreach (int rid in new[] { 544, 548, 549, 550, 551 }) sids.Add(new SecurityIdentifier("S-1-5-32-" + rid.ToString(CultureInfo.InvariantCulture)));

            Dictionary<string, AdRow> users = new Dictionary<string, AdRow>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<string>> via = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, AdRow> groups = c.ResolveSids(sids, new[] { "name", "distinguishedName" });
            if (groups.Count == 0) throw new InvalidOperationException("The built-in admin groups could not be read.");
            foreach (SecurityIdentifier sid in sids)
            {
                AdRow g;
                if (!groups.TryGetValue(sid.Value, out g)) continue;   // Enterprise and Schema Admins exist only in the forest root domain
                res.Groups.Add(g);
                string rid = sid.Value.Substring(sid.Value.LastIndexOf('-') + 1);
                string primary = sid.Value.StartsWith("S-1-5-32-", StringComparison.Ordinal) ? "" : "(primaryGroupID=" + rid + ")";
                try
                {
                    foreach (AdRow u in c.Search(c.DomainDn, "(&(objectCategory=person)(objectClass=user)(|(memberOf" + InChain + AdDecode.LdapEscape(Dn(g)) + ")" + primary + "))", With(UserProps, "memberOf"), SearchScope.Subtree, 0))
                    {
                        users[Dn(u)] = u;
                        List<string> names;
                        if (!via.TryGetValue(Dn(u), out names)) via[Dn(u)] = names = new List<string>();
                        names.Add(g.Str("name"));
                    }
                }
                catch (Exception ex) { notes.Add("The members of " + g.Str("name") + " could not be read: " + ex.Message.Trim()); }
            }
            res.Users = users; res.Via = via;
            return res;
        }

        static void AddAdmin(ReportResult res, AdRow r, List<string> groups, ReportContext x)
        {
            DateTime? set = r.FileTime("pwdLastSet");
            Put(res, r, StatusMark(r) ?? (!Disabled(r) && OldPassword(r, x) ? Severity.Warning : (Severity?)null),
                Person(r), r.Str("sAMAccountName"), Status(r), string.Join(", ", groups.ToArray()), When(set), Age(set, x), SignIn(r), Password(r, x), Place(r), Dn(r));
        }

        public static ReportResult GroupList(List<AdRow> rows, ReportContext x, Func<AdRow, ReportContext, bool> keep)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
                if (keep == null || keep(r, x))
                    Put(res, r, null, r.Str("name"), AdDecode.GroupTypeText(r.Int("groupType")), Ref(r, "managedBy"), r.Str("mail"), r.Str("description"), When(r.Date("whenCreated")),
                        r.Str("sAMAccountName"), When(r.Date("whenChanged")), Place(r), Dn(r));
            return res;
        }

        public static ReportResult ComputerList(List<AdRow> rows, ReportContext x, Func<AdRow, ReportContext, bool> keep)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
                if (keep == null || keep(r, x))
                    Put(res, r, null, r.Str("name"), r.Str("operatingSystem"), r.Str("operatingSystemVersion"), Disabled(r) ? "Disabled" : "Enabled", SignIn(r), When(r.Date("whenCreated")), Place(r),
                        r.Str("dNSHostName"), When(r.FileTime("pwdLastSet")), Ref(r, "managedBy"), r.Str("description"), Dn(r));
            return res;
        }

        public static ReportResult DelegationList(List<AdRow> rows)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
            {
                int uac = r.Int("userAccountControl");
                bool open = (uac & 0x80000) != 0, dc = (uac & 0x2000) != 0;
                List<string> kinds = new List<string>();
                if (open) kinds.Add(dc ? "Unconstrained (DC)" : "Unconstrained");
                if (r.Has("msDS-AllowedToDelegateTo")) kinds.Add((uac & 0x1000000) != 0 ? "Constrained, any protocol" : "Constrained");
                if (r.Has("msDS-AllowedToActOnBehalfOfOtherIdentity")) kinds.Add("Resource-based");
                Put(res, r, open && !dc ? Severity.Critical : (Severity?)null, r.Str("name"), string.Join(", ", kinds.ToArray()),
                    open ? "Any service" : string.Join("; ", r.GetStrings("msDS-AllowedToDelegateTo").ToArray()), r.Str("operatingSystem"), Disabled(r) ? "Disabled" : "Enabled", Place(r), Dn(r));
            }
            return res;
        }

        public static ReportResult ContactList(List<AdRow> rows, ReportContext x, Func<AdRow, ReportContext, bool> keep)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
                if (keep == null || keep(r, x))
                    Put(res, r, null, Person(r), r.Str("mail"), r.Str("telephoneNumber"), r.Str("mobile"), r.Str("company"), r.Str("department"), When(r.Date("whenChanged")),
                        r.Str("title"), Ref(r, "manager"), When(r.Date("whenCreated")), Place(r), Dn(r));
            return res;
        }

        public static ReportResult PrinterList(List<AdRow> rows, ReportContext x, Func<AdRow, ReportContext, bool> keep)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
                if (keep == null || keep(r, x))
                    Put(res, r, null, r.Str("printerName").Length > 0 ? r.Str("printerName") : r.Str("name"), r.Str("serverName"), r.Str("uNCName"), r.Str("location"), r.Str("driverName"),
                        YesNo(r, "printColor"), YesNo(r, "printDuplexSupported"), When(r.Date("whenChanged")), string.Join(", ", r.GetStrings("portName").ToArray()), r.Str("description"), When(r.Date("whenCreated")), Dn(r));
            return res;
        }

        public static ReportResult AesList(List<AdRow> rows)
        {
            ReportResult res = new ReportResult();
            foreach (AdRow r in rows)
            {
                int enc = r.Int("msDS-SupportedEncryptionTypes");
                bool des = (r.Int("userAccountControl") & 0x200000) != 0;
                string type = r.GetStrings("objectClass").Contains("computer") ? "Computer" : "User";
                Put(res, r, des || enc != 0 ? Severity.Warning : (Severity?)null, Person(r), r.Str("sAMAccountName"), type, Status(r),
                    des || enc != 0 ? "Not allowed" : "Not set, domain default", des ? "DES only" : enc == 0 ? "" : AdDecode.EncTypes(enc), When(r.FileTime("pwdLastSet")), Place(r), Dn(r));
            }
            return res;
        }

        // ============================================================ organizational units

        class Ou
        {
            public AdRow Row;
            public int Users, Computers, Groups, Others, Links;
            public bool Blocks, Empty;
            public bool? Protected;   // null: the permissions could not be read
        }

        static ReportResult OuList(AdConnection c, Func<Ou, bool> keep)
        {
            ReportResult res = new ReportResult();
            Dictionary<string, Ou> ous = new Dictionary<string, Ou>(StringComparer.OrdinalIgnoreCase);
            foreach (AdRow r in c.SearchWithDacl(c.DomainDn, "(objectCategory=organizationalUnit)",
                new[] { "name", "distinguishedName", "gPLink", "gPOptions", "managedBy", "description", "whenCreated" }, SearchScope.Subtree))
            {
                Ou o = new Ou { Row = r, Links = LinkCount(r.Str("gPLink")), Blocks = r.Int("gPOptions") == 1 };
                byte[] sd = r.Bytes("nTSecurityDescriptor");
                if (sd != null) o.Protected = IsProtected(new RawSecurityDescriptor(sd, 0));
                ous[Dn(r)] = o;
            }
            foreach (AdRow r in c.Search(c.DomainDn, "(|(objectClass=user)(objectClass=group)(objectClass=contact)(objectClass=organizationalUnit))", new[] { "distinguishedName", "objectClass" }, SearchScope.Subtree, 0))
            {
                Ou o;
                if (!ous.TryGetValue(AdDecode.ParentDn(Dn(r)) ?? "", out o)) continue;
                List<string> cls = r.GetStrings("objectClass");
                if (cls.Contains("computer")) o.Computers++;
                else if (cls.Contains("user")) o.Users++;
                else if (cls.Contains("group")) o.Groups++;
                else o.Others++;
            }
            int unknown = 0;
            foreach (KeyValuePair<string, Ou> kv in ous)
            {
                Ou o = kv.Value;
                // an OU without the usual objects may still hold printers, shares and the like: ask before calling it empty
                if (o.Users + o.Computers + o.Groups + o.Others == 0)
                    o.Empty = c.Search(kv.Key, "(objectClass=*)", new[] { "distinguishedName" }, SearchScope.OneLevel, 1).Count == 0;
                if (!o.Protected.HasValue) unknown++;
                if (keep == null || keep(o))
                    Put(res, o.Row, null, o.Row.Str("name"), AdDecode.ContainerPath(kv.Key), Num(o.Users), Num(o.Computers), Num(o.Groups), Num(o.Links), o.Blocks ? "Yes" : "No",
                        !o.Protected.HasValue ? "Unknown" : o.Protected.Value ? "Yes" : "No", Ref(o.Row, "managedBy"), o.Row.Str("description"), When(o.Row.Date("whenCreated")), kv.Key);
            }
            if (unknown > 0) res.Notes.Add("The permissions of " + unknown + " OU(s) could not be read, so their deletion protection is unknown.");
            return res;
        }

        static string Num(int n) { return n.ToString(CultureInfo.InvariantCulture); }

        public static int LinkCount(string gpLink)
        {
            int n = 0;
            for (int i = 0; (i = gpLink.IndexOf("[LDAP://", i, StringComparison.OrdinalIgnoreCase)) >= 0; i++) n++;
            return n;
        }

        /// <summary>"Protect object from accidental deletion" is an explicit entry that denies Everyone the right to delete.</summary>
        public static bool IsProtected(RawSecurityDescriptor sd)
        {
            if (sd.DiscretionaryAcl == null) return false;
            foreach (GenericAce g in sd.DiscretionaryAcl)
            {
                CommonAce a = g as CommonAce;
                if (a != null && a.AceQualifier == AceQualifier.AccessDenied && a.SecurityIdentifier.Value == "S-1-1-0" &&
                    (a.AceFlags & AceFlags.InheritOnly) == 0 && (a.AccessMask & 0x10000) != 0) return true;
            }
            return false;
        }

        // ============================================================ DCSync

        static readonly Guid GetChangesAll = new Guid("1131f6ad-9c07-11d1-f79f-00c04fc2dcd2");

        /// <summary>Trustees that may read the domain's secrets through replication, with the right that lets them.</summary>
        public static Dictionary<string, string> SecretReaders(RawSecurityDescriptor sd)
        {
            Dictionary<string, string> found = new Dictionary<string, string>();
            if (sd.DiscretionaryAcl == null) return found;
            foreach (GenericAce g in sd.DiscretionaryAcl)
            {
                QualifiedAce a = g as QualifiedAce;
                if (a == null || a.AceQualifier != AceQualifier.AccessAllowed || (a.AceFlags & AceFlags.InheritOnly) != 0) continue;
                const int ExtendedRight = 0x100, FullControl = 0xF01FF, GenericAll = 0x10000000;
                bool full = (a.AccessMask & FullControl) == FullControl || (a.AccessMask & GenericAll) != 0;
                if (!full && (a.AccessMask & ExtendedRight) == 0) continue;
                ObjectAce oa = a as ObjectAce;
                bool one = oa != null && (oa.ObjectAceFlags & ObjectAceFlags.ObjectAceTypePresent) != 0;
                if (one && oa.ObjectAceType != GetChangesAll) continue;
                string right = one ? "Replicate all directory changes" : full ? "Full control of the domain" : "All extended rights";
                string sid = a.SecurityIdentifier.Value, had;
                if (!found.TryGetValue(sid, out had)) found[sid] = right;
                else if (had != right) found[sid] = had + ", " + right;
            }
            return found;
        }

        /// <summary>Trustees that hold the right in every domain.</summary>
        public static bool ExpectedSecretReader(string sid, string domainSid)
        {
            if (sid == "S-1-5-18" || sid == "S-1-5-9" || sid == "S-1-5-32-544") return true;   // SYSTEM, Enterprise DCs, Administrators
            // Enterprise Admins may come from the forest root domain, so only the end of the SID is compared
            if (sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && sid.EndsWith("-519", StringComparison.Ordinal)) return true;
            return domainSid != null && (sid == domainSid + "-512" || sid == domainSid + "-516");
        }

        static ReportResult DcSyncList(AdConnection c, ReportContext x)
        {
            List<AdRow> root = c.SearchWithDacl(c.DomainDn, "(objectClass=*)", new[] { "distinguishedName" }, SearchScope.Base);
            byte[] sd = root.Count > 0 ? root[0].Bytes("nTSecurityDescriptor") : null;
            if (sd == null) throw new InvalidOperationException("The permissions of the domain could not be read.");
            Dictionary<string, string> found = SecretReaders(new RawSecurityDescriptor(sd, 0));
            List<SecurityIdentifier> sids = new List<SecurityIdentifier>();
            foreach (string s in found.Keys) sids.Add(new SecurityIdentifier(s));
            Dictionary<string, AdRow> names = c.ResolveSids(sids, new[] { "name", "sAMAccountName", "distinguishedName", "objectClass" });

            ReportResult res = new ReportResult();
            foreach (SecurityIdentifier sid in sids)
            {
                AdRow r;
                names.TryGetValue(sid.Value, out r);
                List<string> cls = r == null ? new List<string>() : r.GetStrings("objectClass");
                bool known = ExpectedSecretReader(sid.Value, c.DomainSid == null ? null : c.DomainSid.Value);
                res.Rows.Add(new ReportRow
                {
                    Dn = r == null ? null : Dn(r),
                    Mark = known ? (Severity?)null : Severity.Critical,
                    Cells = new[] { c.SidToName(sid, names), cls.Contains("computer") ? "Computer" : cls.Contains("group") ? "Group" : cls.Contains("user") ? "User" : "Built-in or unknown",
                        found[sid.Value], known ? "Expected in every domain" : "Check that it really needs this right", sid.Value, r == null ? "" : Dn(r) }
                });
            }
            return res;
        }
    }
}
