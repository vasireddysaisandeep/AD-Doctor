using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ADDoctor.Cloud
{
    /// <summary>A size in a report cell: sorted as a number, shown as "1.2 GB".</summary>
    public struct ByteSize : IComparable
    {
        public readonly long Bytes;
        public ByteSize(long b) { Bytes = b; }
        public int CompareTo(object o) { return Bytes.CompareTo(((ByteSize)o).Bytes); }
        public override string ToString() { return CloudText.Size(Bytes); }
    }

    public class CloudColumn
    {
        public string Name;
        public int Width;
        public bool By;         // the rows can be counted by this column
        public bool Shown;      // visible until the user picks other columns
    }

    /// <summary>Cells hold values, not text, so dates, numbers and sizes sort correctly. A list holds several values, such as licenses.</summary>
    public class CloudReportRow
    {
        public object[] Values;
        public object Item;     // the CloudUser, CloudGroup, ... behind the row
        public string User;     // sign-in name to open, null when the row isn't about a person
        public string Text(int column) { return CloudReports.Text(Values[column]); }
    }

    /// <summary>A list over the whole tenant, made from data that was already read.</summary>
    public class CloudReport
    {
        public string Id, Category, Title, Description;
        public CloudColumn[] Columns;
        internal Func<CloudData, List<CloudReportRow>> Make;
        internal Func<CloudData, int?> Size;
        internal Func<CloudData, IEnumerable<object>> Things;
        internal Func<CloudData, object, int, object> Cell;
        internal Func<CloudData, string> Needs;
        /// <summary>False when the number depends on what the user chose to read, so a trend would mislead.</summary>
        public bool Tracked = true;

        /// <summary>What to do first when the data of this report is read on request; null when nothing is missing.</summary>
        public string Missing(CloudData d) { return Needs == null ? null : Needs(d); }

        /// <summary>Null when the data could not be read.</summary>
        public List<CloudReportRow> Run(CloudData d) { return Make(d); }
        /// <summary>The number of rows, without making them. Null when the data could not be read.</summary>
        public int? Count(CloudData d) { return Size(d); }
        /// <summary>What the rows are about (CloudUser, Mailbox, ...), without making the rows. Null when the data could not be read.</summary>
        public IEnumerable<object> Items(CloudData d) { return Things(d); }
        /// <summary>The values one item has in a column, as the breakdown counts them; "-" when it is empty.</summary>
        public IEnumerable<string> KeysOf(CloudData d, object item, int column) { return CloudReports.Keys(Cell(d, item, column)); }
        public int Column(string name) { return Array.FindIndex(Columns, c => c.Name == name); }
    }

    /// <summary>The Microsoft 365 reports. All of them come from the data of one read; opening a report sends nothing to Microsoft.</summary>
    public static partial class CloudReports
    {
        public const int RecentDays = 30, InactiveDays = 90, SoonDays = 30;
        public const string Users = "Users", Passwords = "Passwords", Mfa = "MFA and password reset", Admins = "Admins", Guests = "Guests", Licenses = "Licenses", Groups = "Groups", Teams = "Teams",
            Mail = "Exchange", Files = "SharePoint and OneDrive", Devices = "Devices", Apps = "Apps", Activity = "Sign-ins and changes", Security = "Security and service health";
        public static readonly string[] Categories = { Users, Passwords, Mfa, Admins, Guests, Licenses, Groups, Teams, Mail, Files, Devices, Apps, Activity, Security };

        public static readonly List<CloudReport> All = new List<CloudReport>();
        public static CloudReport Find(string id) { return All.FirstOrDefault(r => r.Id == id); }

        // ------------------------------------------------------------ cells

        public static string Text(object v)
        {
            if (v == null) return "-";
            if (v is string) return ((string)v).Length == 0 ? "-" : (string)v;
            if (v is bool) return (bool)v ? "Yes" : "No";
            if (v is DateTime) return ((DateTime)v).TimeOfDay.Ticks == 0 ? ((DateTime)v).ToString("dd MMM yyyy", CultureInfo.CurrentCulture) : CloudText.Date((DateTime)v);
            if (v is Moment) return v.ToString();
            if (v is int) return ((int)v).ToString("N0", CultureInfo.CurrentCulture);
            if (v is long) return ((long)v).ToString("N0", CultureInfo.CurrentCulture);
            IEnumerable<string> l = v as IEnumerable<string>;
            if (l != null) { string s = string.Join("; ", l.ToArray()); return s.Length == 0 ? "-" : s; }
            return v.ToString();
        }

        /// <summary>Empty first, then text such as "Never", then values in their own order.</summary>
        public static int Compare(object a, object b)
        {
            if (a is IEnumerable<string> && !(a is string)) a = Text(a);
            if (b is IEnumerable<string> && !(b is string)) b = Text(b);
            if (a == null || b == null) return a == null ? b == null ? 0 : -1 : 1;
            if (a.GetType() == b.GetType()) return a is string ? StringComparer.CurrentCultureIgnoreCase.Compare(a, b) : ((IComparable)a).CompareTo(b);
            if (a is string || b is string) return a is string ? -1 : 1;
            return StringComparer.CurrentCultureIgnoreCase.Compare(Text(a), Text(b));
        }

        /// <summary>How many rows have each value of a column, most first. A list counts once for each of its values.</summary>
        public static List<KeyValuePair<string, int>> Count(IEnumerable<CloudReportRow> rows, int column)
        {
            Dictionary<string, int> n = new Dictionary<string, int>();
            foreach (CloudReportRow r in rows)
                foreach (string k in Keys(r, column)) { int c; n.TryGetValue(k, out c); n[k] = c + 1; }
            return n.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static IEnumerable<string> Keys(CloudReportRow r, int column)
        {
            return Keys(r.Values[column]);
        }

        internal static IEnumerable<string> Keys(object value)
        {
            IEnumerable<string> l = value is string ? null : value as IEnumerable<string>;
            string[] keys = l == null ? new string[] { Text(value) } : l.Distinct().ToArray();
            return keys.Length == 0 ? new string[] { "-" } : keys;
        }

        /// <summary>A time of day matters here, not only the date.</summary>
        class Moment : IComparable
        {
            readonly DateTime t;
            public Moment(DateTime utc) { t = utc; }
            public int CompareTo(object o) { return t.CompareTo(((Moment)o).t); }
            public override string ToString() { return CloudText.Time(t); }
        }

        // ------------------------------------------------------------ building blocks

        class Col<T>
        {
            public string Name; public int Width; public bool By; public Func<CloudData, T, object> Get;
            public Col(string name, int width, bool by, Func<CloudData, T, object> get) { Name = name; Width = width; By = by; Get = get; }
        }

        /// <param name="shown">names of the columns that show first, split by commas; null = all of them</param>
        static CloudReport Build<T>(string category, string id, string title, string description, Col<T>[] cols, string shown, Func<T, string> user, Func<CloudData, IEnumerable<T>> rows)
        {
            string[] names = shown == null ? cols.Select(c => c.Name).ToArray() : shown.Split(',');
            // the shown columns come first and in the order given; the others can be switched on
            List<Col<T>> order = names.Select(n => cols.First(c => c.Name == n)).ToList();
            order.AddRange(cols.Where(c => !names.Contains(c.Name)));
            CloudReport r = new CloudReport { Id = id, Category = category, Title = title, Description = description };
            r.Columns = order.Select((c, i) => new CloudColumn { Name = c.Name, Width = c.Width, By = c.By, Shown = i < names.Length }).ToArray();
            r.Make = delegate (CloudData d)
            {
                IEnumerable<T> items = rows(d);
                return items == null ? null : items.Select(x => new CloudReportRow { Item = x, User = user == null ? null : user(x), Values = order.Select(c => c.Get(d, x)).ToArray() }).ToList();
            };
            r.Things = delegate (CloudData d) { IEnumerable<T> items = rows(d); return items == null ? null : items.Select(x => (object)x); };
            r.Cell = delegate (CloudData d, object x, int c) { return order[c].Get(d, (T)x); };
            r.Size = delegate (CloudData d) { IEnumerable<T> items = rows(d); return items == null ? null : (int?)items.Count(); };
            return r;
        }

        static void Add<T>(string category, string id, string title, string description, Col<T>[] cols, string shown, Func<T, string> user, Func<CloudData, IEnumerable<T>> rows)
        {
            All.Add(Build(category, id, title, description, cols, shown, user, rows));
        }

        static object D(DateTime? t) { return t.HasValue ? (object)t.Value : null; }
        static object B(bool? b) { return b.HasValue ? (object)b.Value : null; }
        static object DaysAgo(CloudData d, DateTime? t) { return t.HasValue ? (object)Math.Max(0, (int)(d.Collected - t.Value).TotalDays) : null; }
        static object DaysLeft(CloudData d, DateTime? t) { return t.HasValue ? (object)(int)Math.Ceiling((t.Value - d.Collected).TotalDays) : null; }
        internal static bool Within(CloudData d, DateTime? t, int days) { return t.HasValue && t.Value >= d.Collected.AddDays(-days); }
        internal static bool Soon(CloudData d, DateTime? t, int days) { return t.HasValue && t.Value >= d.Collected && t.Value <= d.Collected.AddDays(days); }
        internal static bool Older(CloudData d, DateTime? t, int days) { return t.HasValue && t.Value < d.Collected.AddDays(-days); }
        static string Mails(string s) { return s != null && s.IndexOf('@') > 0 ? s : null; }

        // ------------------------------------------------------------ users

        static readonly string[] WeakMethods = { "mobilePhone", "alternateMobilePhone", "officePhone", "email", "securityQuestion" };
        /// <summary>MFA, but only by text message or call, which can be taken over or phished.</summary>
        internal static bool PhoneOnly(CloudUser u) { return u.Methods.Count > 0 && u.Methods.All(WeakMethods.Contains) && u.Methods.Any(m => m.EndsWith("Phone", StringComparison.Ordinal)); }
        static bool Global(CloudData d, CloudUser u) { return d.Roles != null && d.Roles.Any(r => r.GlobalAdmin && r.UserIds.Contains(u.Id)); }
        internal static bool NotUsed(CloudData d, CloudUser u) { return u.LastSignIn.HasValue ? Older(d, u.LastSignIn, InactiveDays) : Older(d, u.Created, InactiveDays); }
        static string Mfa1(CloudUser u) { return u.MfaCapable == null ? null : u.MfaCapable.Value ? "Set up" : "Not set up"; }

        static string Method(string m)
        {
            switch (m)
            {
                case null: case "none": return null;
                case "push": return "Authenticator app";
                case "oath": return "One-time code";
                case "sms": return "Text message";
                case "microsoftAuthenticatorPush": return "Authenticator app";
                case "microsoftAuthenticatorPasswordless": return "Authenticator app, passwordless";
                case "softwareOneTimePasscode": return "One-time code from an app";
                case "hardwareOneTimePasscode": return "One-time code from a token";
                case "windowsHelloForBusiness": return "Windows Hello for Business";
                case "fido2SecurityKey": return "Security key (FIDO2)";
                case "mobilePhone": return "Mobile phone";
                default: return CloudText.Words(m);
            }
        }

        static readonly Col<CloudUser>[] U =
        {
            new Col<CloudUser>("Name", 180, false, (d, u) => u.Name),
            new Col<CloudUser>("Sign-in name", 220, false, (d, u) => u.Upn),
            new Col<CloudUser>("Sign-in", 80, true, (d, u) => u.Enabled ? "Allowed" : "Blocked"),
            new Col<CloudUser>("Last sign-in", 110, false, (d, u) => u.LastSignIn.HasValue ? (object)u.LastSignIn.Value : d.SignInsRead ? "Never" : null),
            new Col<CloudUser>("Days since sign-in", 120, false, (d, u) => DaysAgo(d, u.LastSignIn)),
            new Col<CloudUser>("Licenses", 200, true, (d, u) => u.SkuIds.Select(d.SkuName).ToList()),
            new Col<CloudUser>("Department", 130, true, (d, u) => u.Department),
            new Col<CloudUser>("Job title", 140, true, (d, u) => u.JobTitle),
            new Col<CloudUser>("Manager", 140, true, (d, u) => u.Manager == null ? null : u.Manager.Name),
            new Col<CloudUser>("Office", 110, true, (d, u) => u.Office),
            new Col<CloudUser>("City", 110, true, (d, u) => u.City),
            new Col<CloudUser>("State", 90, true, (d, u) => u.State),
            new Col<CloudUser>("Country", 110, true, (d, u) => u.Country),
            new Col<CloudUser>("Usage location", 120, true, (d, u) => CloudText.CountryName(u.UsageLocation)),
            new Col<CloudUser>("Company", 130, true, (d, u) => u.Company),
            new Col<CloudUser>("Employee ID", 100, false, (d, u) => u.EmployeeId),
            new Col<CloudUser>("Employee type", 110, true, (d, u) => u.EmployeeType),
            new Col<CloudUser>("Hired", 100, false, (d, u) => D(u.Hired)),
            new Col<CloudUser>("Mobile", 130, false, (d, u) => u.Mobile),
            new Col<CloudUser>("Mail address", 200, false, (d, u) => u.Mail),
            new Col<CloudUser>("Type", 110, true, (d, u) => u.Kind),
            new Col<CloudUser>("Last use of a service", 140, false, (d, u) => D(u.LastUse)),
            new Col<CloudUser>("Source", 120, true, (d, u) => u.Synced ? "Active Directory" : "Cloud"),
            new Col<CloudUser>("Created", 100, false, (d, u) => D(u.Created)),
            new Col<CloudUser>("Admin roles", 200, true, (d, u) => u.Roles),
            new Col<CloudUser>("MFA", 90, true, (d, u) => Mfa1(u)),
            new Col<CloudUser>("MFA methods", 240, true, (d, u) => u.Methods.Select(Method).ToList()),
            new Col<CloudUser>("Default MFA method", 150, true, (d, u) => Method(u.DefaultMethod)),
            new Col<CloudUser>("Passwordless", 100, true, (d, u) => B(u.Passwordless)),
            new Col<CloudUser>("Password reset allowed", 150, true, (d, u) => B(u.SsprEnabled)),
            new Col<CloudUser>("Password reset set up", 150, true, (d, u) => B(u.SsprRegistered)),
            new Col<CloudUser>("Password changed", 130, false, (d, u) => D(u.PasswordChanged)),
            new Col<CloudUser>("Password age (days)", 130, false, (d, u) => DaysAgo(d, u.PasswordChanged)),
            new Col<CloudUser>("Password never expires", 150, true, (d, u) => u.NeverExpires),
            new Col<CloudUser>("Weak password allowed", 150, true, (d, u) => u.WeakAllowed),
            new Col<CloudUser>("Risk", 80, true, (d, u) => u.RiskState == "atRisk" || u.RiskState == "confirmedCompromised" ? CloudText.Words(u.RiskLevel) : null),
            new Col<CloudUser>("Groups", 70, false, (d, u) => d.MembersRead ? (object)u.Groups.Count : null),
            new Col<CloudUser>("Member of", 240, true, (d, u) => u.Groups.Select(g => g.Name).ToList()),
            new Col<CloudUser>("Owner of", 200, true, (d, u) => u.Owned.Select(g => g.Name).ToList()),
            new Col<CloudUser>("Direct reports", 100, false, (d, u) => d.ManagersRead ? (object)u.Team.Count : null),
            new Col<CloudUser>("Names of direct reports", 240, false, (d, u) => u.Team.Select(t => t.Name).ToList()),
            new Col<CloudUser>("Devices", 70, false, (d, u) => u.Registered.Count),
            new Col<CloudUser>("Mailbox", 90, false, (d, u) => u.Mailbox == null ? null : (object)new ByteSize(u.Mailbox.Used)),
            new Col<CloudUser>("OneDrive", 90, false, (d, u) => u.Drive == null ? null : (object)new ByteSize(u.Drive.Used)),
            new Col<CloudUser>("Invitation", 120, true, (d, u) => u.Invitation == "PendingAcceptance" ? "Not accepted yet" : u.Invitation),
            new Col<CloudUser>("Invitation changed", 130, false, (d, u) => D(u.InvitationChanged)),
            new Col<CloudUser>("License errors", 200, true, (d, u) => u.LicenseErrors.Select(e => CloudText.Words(e)).ToList()),
            new Col<CloudUser>("Sync errors", 300, false, (d, u) => u.SyncErrors),
            new Col<CloudUser>("Object ID", 260, false, (d, u) => u.Id)
        };

        const string Who = "Name,Sign-in name,", Profile = Who + "Sign-in,Last sign-in,Licenses,Department,Job title,Manager,Country";

        /// <param name="ready">what else has to be read before the list can be trusted; null = only the users</param>
        static void People(string category, string id, string title, string description, string shown, Func<CloudData, bool> ready, Func<CloudData, CloudUser, bool> keep)
        {
            Add(category, id, title, description, U, shown, u => u.Upn, d => d.Users == null || ready != null && !ready(d) ? null :
                d.Users.Where(u => keep(d, u)).OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase));
        }

        static void AddUsers()
        {
            Func<CloudData, bool> signIns = d => d.SignInsRead, members = d => d.MembersRead, managers = d => d.ManagersRead;
            People(Users, "users", "All users", "Every account with its profile, licenses and last sign-in", Profile, null, (d, u) => true);
            People(Users, "users-enabled", "Users who can sign in", "Accounts that are not blocked", Profile, null, (d, u) => u.Enabled);
            People(Users, "users-disabled", "Blocked users", "Accounts whose sign-in is blocked, with the licenses they still hold. Shared mailboxes are left out, because blocked is normal for them", Who + "Last sign-in,Licenses,Department,Manager,Mailbox,OneDrive", null, (d, u) => !u.Enabled && !u.Shared);
            People(Users, "users-new", "New users", "Accounts created in the last " + RecentDays + " days", Who + "Created,Type,Sign-in,Last sign-in,Licenses,Department,Manager", null, (d, u) => Within(d, u.Created, RecentDays));
            Add(Users, "users-deleted", "Deleted users", "Accounts deleted in the last 30 days. They can still be restored in the Entra admin center", Del, "Name,Address,Type,Deleted,Days left to restore", null, d => d.DeletedUsers);
            People(Users, "users-inactive", "Inactive users", "No sign-in for " + InactiveDays + " days, or never since the account was created", Who + "Last sign-in,Days since sign-in,Sign-in,Licenses,Department,Manager", signIns, (d, u) => !u.Shared && NotUsed(d, u));
            People(Users, "users-never", "Users who never signed in", "Accounts without any sign-in that Microsoft has on record", Who + "Created,Sign-in,Type,Licenses,Department,Manager", signIns, (d, u) => !u.Shared && !u.LastSignIn.HasValue);
            People(Users, "users-cloud", "Cloud users", "Accounts that exist only in Microsoft 365", Profile, null, (d, u) => !u.Synced);
            People(Users, "users-synced", "Synced users", "Accounts that come from the on-premises Active Directory", Profile, null, (d, u) => u.Synced);
            People(Users, "users-syncerrors", "Users with sync errors", "Accounts where directory sync could not write everything", Who + "Sync errors,Source,Department", null, (d, u) => u.SyncErrors.Count > 0);
            People(Users, "users-risky", "Risky users", "Accounts that Microsoft marks as possibly taken over", Who + "Risk,Sign-in,Last sign-in,MFA,Admin roles,Password changed", null, (d, u) => u.RiskState == "atRisk" || u.RiskState == "confirmedCompromised");
            People(Users, "users-nogroup", "Users in no group", "Accounts that are not a direct member of any group", Who + "Sign-in,Type,Last sign-in,Licenses,Department", members, (d, u) => u.Groups.Count == 0);
            People(Users, "users-groups", "Group membership of users", "The groups each person is a direct member of", Who + "Groups,Member of,Owner of,Department", members, (d, u) => u.Groups.Count > 0);
            People(Users, "users-managers", "Managers and their direct reports", "Everyone who is set as the manager of somebody", Who + "Direct reports,Names of direct reports,Department,Job title,Sign-in", managers, (d, u) => u.Team.Count > 0);
            People(Users, "users-nomanager", "Users without a manager", "Members with no manager in their profile", Who + "Department,Job title,Sign-in,Created", managers, (d, u) => u.Manager == null && !u.Guest && !u.Shared);
            People(Users, "users-badmanager", "Users whose manager is blocked", "The manager's account can't sign in any more", Who + "Manager,Department,Job title,Sign-in", managers, (d, u) => u.Manager != null && !u.Manager.Enabled);
            People(Users, "users-profile", "Users with an incomplete profile", "Members without a department, job title or usage location. A license can't be assigned without a usage location", Who + "Department,Job title,Usage location,Office,Country,Source", null, (d, u) => !u.Guest && !u.Shared && (string.IsNullOrEmpty(u.Department) || string.IsNullOrEmpty(u.JobTitle) || string.IsNullOrEmpty(u.UsageLocation)));
            People(Users, "users-employee", "Employee details", "Employee ID, type, hire date, office and phone", Who + "Employee ID,Employee type,Hired,Company,Office,City,Mobile", null, (d, u) => !u.Guest && !u.Shared);
            Add(Users, "contacts", "Mail contacts", "People outside the organization in the address book", new Col<CloudContact>[] {
                new Col<CloudContact>("Name", 200, false, (d, c) => c.Name), new Col<CloudContact>("Mail address", 240, false, (d, c) => c.Mail), new Col<CloudContact>("Company", 160, true, (d, c) => c.Company),
                new Col<CloudContact>("Job title", 140, true, (d, c) => c.JobTitle), new Col<CloudContact>("Department", 140, true, (d, c) => c.Department), new Col<CloudContact>("Phone", 140, false, (d, c) => c.Phone),
                new Col<CloudContact>("Source", 120, true, (d, c) => c.Synced ? "Active Directory" : "Cloud") }, null, null, d => d.Contacts);

            const string pw = Who + "Password changed,Password age (days),Password never expires,Sign-in,Last sign-in,Source";
            People(Passwords, "pw", "Password status", "When each password was last changed and whether it expires", pw, null, (d, u) => !u.Guest);
            People(Passwords, "pw-never", "Passwords that never expire", "Set per account. Accounts from Active Directory follow the on-premises policy. Microsoft advises against forced changes when MFA is on", Who + "MFA,Password changed,Password age (days),Admin roles,Sign-in,Source", null, (d, u) => u.NeverExpires);
            People(Passwords, "pw-old", "Passwords older than " + InactiveDays + " days", "Not changed for " + InactiveDays + " days or longer", pw, null, (d, u) => !u.Guest && Older(d, u.PasswordChanged, InactiveDays));
            People(Passwords, "pw-same", "Passwords never changed", "Still the password the account was created with", Who + "Created,Password changed,Sign-in,Last sign-in,Admin roles,Source", null, (d, u) => !u.Guest && u.Created.HasValue && u.PasswordChanged.HasValue && Math.Abs((u.PasswordChanged.Value - u.Created.Value).TotalMinutes) < 5);
            People(Passwords, "pw-new", "Recently changed passwords", "Changed in the last " + RecentDays + " days", pw, null, (d, u) => !u.Guest && Within(d, u.PasswordChanged, RecentDays));
            People(Passwords, "pw-weak", "Weak passwords allowed", "Accounts that are exempt from the strong password rule", Who + "Password changed,Sign-in,MFA,Admin roles,Source", null, (d, u) => u.WeakAllowed);

            Func<CloudData, bool> reg = d => d.Users.Any(u => u.MfaCapable != null) || d.Users.Count == 0;
            const string mfa = Who + "MFA,MFA methods,Default MFA method,Sign-in,Last sign-in,Department";
            People(Mfa, "mfa", "MFA status of all users", "Who has set up MFA, and with which methods", mfa, reg, (d, u) => u.MfaCapable != null && (u.Enabled || !u.Shared));
            People(Mfa, "mfa-none", "Users without MFA", "Can sign in, but have no MFA method", Who + "MFA methods,Last sign-in,Licenses,Admin roles,Department,Manager", reg, (d, u) => u.MfaCapable == false && u.Enabled);
            People(Mfa, "mfa-weak", "Phone is the only MFA method", "Text messages and calls can be taken over. The Authenticator app or a passkey is safer", mfa, reg, (d, u) => PhoneOnly(u));
            People(Mfa, "mfa-passwordless", "Passwordless users", "Can sign in without a password: security key, Windows Hello or the Authenticator app", mfa, reg, (d, u) => u.Passwordless == true);
            People(Mfa, "mfa-ready", "Users with MFA", "Have at least one method that Microsoft accepts for MFA", mfa, reg, (d, u) => u.MfaCapable == true && (u.Enabled || !u.Shared));
            const string sspr = Who + "Password reset allowed,Password reset set up,MFA methods,Sign-in,Department,Source";
            People(Mfa, "sspr", "Self-service password reset", "Who may reset a forgotten password, and who is ready to", sspr, reg, (d, u) => u.SsprEnabled != null && !u.Guest);
            People(Mfa, "sspr-missing", "Password reset not set up", "Allowed to reset their own password, but not registered, so they call the help desk", sspr, reg, (d, u) => u.SsprEnabled == true && u.SsprRegistered == false && u.Enabled);

            Add(Mfa, "ca-policies", "Conditional Access policies", "The rules a sign-in has to meet. A policy in report-only mode blocks nothing", new Col<CaPolicy>[] {
                new Col<CaPolicy>("Policy", 280, false, (d, p) => p.Name), new Col<CaPolicy>("State", 100, true, (d, p) => p.StateText), new Col<CaPolicy>("Users", 120, true, (d, p) => p.AllUsers ? "All users" : "Selected users"),
                new Col<CaPolicy>("Apps", 120, true, (d, p) => p.AllApps ? "All apps" : "Selected apps"), new Col<CaPolicy>("Action", 120, true, (d, p) => p.Blocks ? "Block" : p.RequiresMfa ? "Require MFA" : "Other"),
                new Col<CaPolicy>("Excluded users", 110, false, (d, p) => p.ExcludedUsers), new Col<CaPolicy>("Excluded groups or roles", 170, false, (d, p) => p.ExcludedGroups) }, null, null, d => d.Policies);

            Func<CloudData, bool> roles = d => d.Roles != null;
            const string adm = Who + "Admin roles,MFA,Sign-in,Last sign-in,Source,Licenses";
            People(Admins, "admins", "All admins", "Everyone with an admin role, also through a group. Roles that are only eligible in Privileged Identity Management are not included", adm, roles, (d, u) => u.Roles.Count > 0);
            People(Admins, "admins-global", "Global Administrators", "Full control over the tenant. Two to four are enough", adm, roles, (d, u) => Global(d, u));
            Add(Admins, "admins-roles", "Admins by role", "One line for each person and role", new Col<KeyValuePair<CloudRole, CloudUser>>[] {
                new Col<KeyValuePair<CloudRole, CloudUser>>("Role", 220, true, (d, x) => x.Key.Name), new Col<KeyValuePair<CloudRole, CloudUser>>("Privileged", 90, true, (d, x) => x.Key.Privileged),
                new Col<KeyValuePair<CloudRole, CloudUser>>("Name", 180, true, (d, x) => x.Value.Name), new Col<KeyValuePair<CloudRole, CloudUser>>("Sign-in name", 240, false, (d, x) => x.Value.Upn),
                new Col<KeyValuePair<CloudRole, CloudUser>>("MFA", 90, true, (d, x) => Mfa1(x.Value)), new Col<KeyValuePair<CloudRole, CloudUser>>("Last sign-in", 110, false, (d, x) => D(x.Value.LastSignIn)),
                new Col<KeyValuePair<CloudRole, CloudUser>>("Source", 120, true, (d, x) => x.Value.Synced ? "Active Directory" : "Cloud") }, null, x => x.Value.Upn,
                d => d.Roles == null || d.Users == null ? null : d.Roles.OrderByDescending(r => r.GlobalAdmin).ThenBy(r => r.Name).SelectMany(r => d.Users.Where(u => r.UserIds.Contains(u.Id)).Select(u => new KeyValuePair<CloudRole, CloudUser>(r, u))));
            Add(Admins, "roles", "Admin roles in use", "Each role with the number of people and apps that have it", new Col<CloudRole>[] {
                new Col<CloudRole>("Role", 260, false, (d, r) => r.Name), new Col<CloudRole>("Privileged", 90, true, (d, r) => r.Privileged), new Col<CloudRole>("People", 80, false, (d, r) => r.UserIds.Count), new Col<CloudRole>("Apps", 80, false, (d, r) => r.Apps),
                new Col<CloudRole>("Members", 420, false, (d, r) => r.UserIds.Select(d.NameOf).ToList()) }, null, null, d => d.Roles);
            People(Admins, "admins-nomfa", "Admins without MFA", "The accounts attackers want most, protected by a password only", adm, d => roles(d) && reg(d), (d, u) => u.Roles.Count > 0 && u.MfaCapable == false);
            People(Admins, "admins-unused", "Unused admin accounts", "Admins without a sign-in for " + InactiveDays + " days", adm, d => roles(d) && d.SignInsRead, (d, u) => u.Roles.Count > 0 && NotUsed(d, u));
            People(Admins, "admins-disabled", "Blocked admins", "Can't sign in, but still hold a role", adm, roles, (d, u) => u.Roles.Count > 0 && !u.Enabled);
            People(Admins, "admins-synced", "Synced admins", "Come from Active Directory: whoever controls the domain controls these roles", adm, roles, (d, u) => u.Roles.Count > 0 && u.Synced);
            People(Admins, "admins-licensed", "Admins with a license", "Admin accounts used for daily work, with mail and files", adm, roles, (d, u) => u.Roles.Count > 0 && u.SkuIds.Count > 0);
            People(Admins, "admins-pw", "Admins whose password never expires", "Set per account", Who + "Admin roles,MFA,Password changed,Password age (days),Last sign-in,Source", roles, (d, u) => u.Roles.Count > 0 && u.NeverExpires);
            People(Admins, "admins-guest", "Guests with an admin role", "People from another organization who can change this tenant", adm, roles, (d, u) => u.Roles.Count > 0 && u.Guest);

            const string gst = Who + "Mail address,Invitation,Created,Last sign-in,Company,Groups";
            People(Guests, "guests", "All guests", "People from outside with an account in this tenant", gst, null, (d, u) => u.Guest);
            People(Guests, "guests-new", "New guests", "Invited in the last " + RecentDays + " days", gst, null, (d, u) => u.Guest && Within(d, u.Created, RecentDays));
            People(Guests, "guests-pending", "Invitations not accepted", "Invited, but never answered", gst, null, (d, u) => u.Guest && u.Invitation == "PendingAcceptance");
            People(Guests, "guests-inactive", "Inactive guests", "No sign-in for " + InactiveDays + " days, or never", gst, signIns, (d, u) => u.Guest && NotUsed(d, u));
            People(Guests, "guests-groups", "Groups of guests", "What each guest can reach through groups and teams", Who + "Groups,Member of,Last sign-in,Created", members, (d, u) => u.Guest && u.Groups.Count > 0);
            People(Guests, "guests-licensed", "Guests with a license", "Guests seldom need one", Who + "Licenses,Last sign-in,Created,Company", null, (d, u) => u.Guest && u.SkuIds.Count > 0);
            People(Guests, "guests-blocked", "Blocked guests", "Can't sign in and can probably be deleted", gst, null, (d, u) => u.Guest && !u.Enabled);
        }

        static readonly Col<DeletedObject>[] Del =
        {
            new Col<DeletedObject>("Name", 200, false, (d, x) => x.Name), new Col<DeletedObject>("Address", 260, false, (d, x) => x.Address), new Col<DeletedObject>("Type", 130, true, (d, x) => x.Kind),
            new Col<DeletedObject>("Deleted", 110, false, (d, x) => D(x.Deleted)), new Col<DeletedObject>("Days left to restore", 140, false, (d, x) => x.Deleted.HasValue ? DaysLeft(d, x.Deleted.Value.AddDays(30)) : null)
        };

        // ------------------------------------------------------------ licenses

        class Assigned { public CloudUser User; public string Sku; }

        static void AddLicenses()
        {
            Add(Licenses, "skus", "License usage", "Bought, assigned and free licenses of every product", new Col<CloudSku>[] {
                new Col<CloudSku>("Product", 260, false, (d, s) => s.Name), new Col<CloudSku>("Bought", 80, false, (d, s) => s.Enabled + s.Warning), new Col<CloudSku>("Assigned", 80, false, (d, s) => s.Used),
                new Col<CloudSku>("Free", 80, false, (d, s) => s.Enabled + s.Warning - s.Used), new Col<CloudSku>("Used %", 80, false, (d, s) => CloudText.Percent(s.Used, s.Enabled + s.Warning)),
                new Col<CloudSku>("State", 120, true, (d, s) => CloudText.Words(s.Status)), new Col<CloudSku>("Product code", 200, false, (d, s) => s.Part) }, null, null, d => d.Skus);
            Col<CloudSubscription>[] sub = {
                new Col<CloudSubscription>("Product", 260, true, (d, s) => s.Name), new Col<CloudSubscription>("Licenses", 80, false, (d, s) => s.Total), new Col<CloudSubscription>("State", 120, true, (d, s) => CloudText.Words(s.Status)),
                new Col<CloudSubscription>("Trial", 70, true, (d, s) => s.Trial), new Col<CloudSubscription>("Renews or ends", 130, false, (d, s) => D(s.Renews)), new Col<CloudSubscription>("Days left", 90, false, (d, s) => DaysLeft(d, s.Renews)),
                new Col<CloudSubscription>("Started", 110, false, (d, s) => D(s.Created)) };
            Add(Licenses, "subs", "Subscriptions", "Every purchase with the date it renews or ends", sub, null, null, d => d.Subscriptions);
            Add(Licenses, "subs-soon", "Subscriptions that renew or end soon", "In the next " + SoonDays + " days", sub, null, null, d => d.Subscriptions == null ? null : d.Subscriptions.Where(s => Soon(d, s.Renews, SoonDays)));
            Add(Licenses, "subs-ended", "Expired subscriptions", "No longer active: users can lose access and data", sub, null, null, d => d.Subscriptions == null ? null : d.Subscriptions.Where(s => s.Status != "Enabled"));
            Add(Licenses, "subs-trial", "Trials", "Test subscriptions, which end by themselves", sub, null, null, d => d.Subscriptions == null ? null : d.Subscriptions.Where(s => s.Trial));
            People(Licenses, "lic-users", "Licensed users", "Everyone with at least one license", Who + "Licenses,Sign-in,Last sign-in,Department,Usage location", null, (d, u) => u.SkuIds.Count > 0);
            Add(Licenses, "lic-assigned", "License assignments", "One line for each person and product, and whether it comes from a group", new Col<Assigned>[] {
                new Col<Assigned>("Product", 240, true, (d, x) => d.SkuName(x.Sku)), new Col<Assigned>("Name", 180, false, (d, x) => x.User.Name), new Col<Assigned>("Sign-in name", 240, false, (d, x) => x.User.Upn),
                new Col<Assigned>("Assigned", 140, true, (d, x) => x.User.GroupSkus.Contains(x.Sku) ? x.User.DirectSkus.Contains(x.Sku) ? "Directly and by group" : "By group" : "Directly"),
                new Col<Assigned>("Sign-in", 80, true, (d, x) => x.User.Enabled ? "Allowed" : "Blocked"), new Col<Assigned>("Last sign-in", 110, false, (d, x) => D(x.User.LastSignIn)), new Col<Assigned>("Department", 140, true, (d, x) => x.User.Department) },
                null, x => x.User.Upn, d => d.Users == null ? null : d.Users.SelectMany(u => u.SkuIds.Select(s => new Assigned { User = u, Sku = s })).OrderBy(x => d.SkuName(x.Sku)).ThenBy(x => x.User.Name));
            People(Licenses, "lic-none", "Users without a license", "Members who can sign in but have no license", Who + "Last sign-in,Admin roles,Department,Created,Source", null, (d, u) => u.SkuIds.Count == 0 && !u.Guest && !u.Shared && u.Enabled);
            People(Licenses, "lic-disabled", "Licenses on blocked users", "Paid for, but nobody can use them", Who + "Licenses,Last sign-in,Mailbox,OneDrive,Department", null, (d, u) => u.SkuIds.Count > 0 && !u.Enabled && !u.Shared);
            People(Licenses, "lic-inactive", "Licenses on inactive users", "No sign-in for " + InactiveDays + " days", Who + "Licenses,Last sign-in,Days since sign-in,Department,Manager", d => d.SignInsRead, (d, u) => u.SkuIds.Count > 0 && u.Enabled && !u.Shared && NotUsed(d, u));
            People(Licenses, "lic-errors", "License errors", "Assignments that Microsoft could not complete", Who + "License errors,Licenses,Usage location", null, (d, u) => u.LicenseErrors.Count > 0);
            GroupList(Licenses, "lic-groups", "Groups that give licenses", "Members of these groups get the listed products", "Name,Licenses,Members,Type,Owners", null, (d, g) => g.SkuIds.Count > 0);
            Col<OfficeInstall>[] inst = {
                new Col<OfficeInstall>("Name", 180, false, (d, x) => x.Name), new Col<OfficeInstall>("Sign-in name", 240, false, (d, x) => x.Owner), new Col<OfficeInstall>("Product", 260, true, (d, x) => x.Product), new Col<OfficeInstall>("Windows", 80, false, (d, x) => x.Windows),
                new Col<OfficeInstall>("Mac", 70, false, (d, x) => x.Mac), new Col<OfficeInstall>("iPhone, iPad", 100, false, (d, x) => x.Ios), new Col<OfficeInstall>("Android", 80, false, (d, x) => x.Android), new Col<OfficeInstall>("Last activated", 120, false, (d, x) => D(x.Last)) };
            Add(Licenses, "office", "Office installations", "On how many devices each person has activated the Office apps", inst, null, x => Mails(x.Owner), d => d.Installs);
            Add(Licenses, "office-none", "Office never installed", "Have the license for the Office apps, but no activation", inst, null, x => Mails(x.Owner), d => d.Installs == null ? null : d.Installs.Where(x => x.Windows + x.Mac + x.Ios + x.Android == 0));
        }

        // ------------------------------------------------------------ groups and Teams

        static object MemberCount(CloudGroup g) { return g.MemberIds == null ? null : g.MembersCut ? (object)(g.MemberIds.Count + " or more") : g.MemberIds.Count; }

        static readonly Col<CloudGroup>[] G =
        {
            new Col<CloudGroup>("Name", 220, false, (d, g) => g.Name),
            new Col<CloudGroup>("Type", 140, true, (d, g) => g.Kind),
            new Col<CloudGroup>("Mail address", 220, false, (d, g) => g.Mail),
            new Col<CloudGroup>("Members", 80, false, (d, g) => MemberCount(g)),
            new Col<CloudGroup>("Guests", 70, false, (d, g) => d.MembersRead ? (object)g.Guests : null),
            new Col<CloudGroup>("Blocked members", 120, false, (d, g) => d.MembersRead ? (object)g.Members.Count(m => !m.Enabled && !m.Shared) : null),
            new Col<CloudGroup>("Nested groups", 110, false, (d, g) => g.MemberIds == null ? null : (object)g.NestedGroups),
            new Col<CloudGroup>("Owners", 200, true, (d, g) => g.OwnerIds.Select(d.NameOf).ToList()),
            new Col<CloudGroup>("Team", 70, true, (d, g) => g.IsTeam),
            new Col<CloudGroup>("Privacy", 90, true, (d, g) => g.Visibility),
            new Col<CloudGroup>("Membership", 100, true, (d, g) => g.Dynamic ? "By rule" : "Assigned"),
            new Col<CloudGroup>("Rule", 360, false, (d, g) => g.Rule),
            new Col<CloudGroup>("Rule paused", 100, true, (d, g) => g.Dynamic ? (object)g.RulePaused : null),
            new Col<CloudGroup>("Source", 120, true, (d, g) => g.Synced ? "Active Directory" : "Cloud"),
            new Col<CloudGroup>("Admin roles allowed", 140, true, (d, g) => g.RoleAssignable),
            new Col<CloudGroup>("Licenses", 200, true, (d, g) => g.SkuIds.Select(d.SkuName).ToList()),
            new Col<CloudGroup>("Created", 100, false, (d, g) => D(g.Created)),
            new Col<CloudGroup>("Renewed", 100, false, (d, g) => D(g.Renewed)),
            new Col<CloudGroup>("Expires", 100, false, (d, g) => D(g.Expires)),
            new Col<CloudGroup>("Description", 300, false, (d, g) => g.Description),
            new Col<CloudGroup>("Object ID", 260, false, (d, g) => g.Id)
        };

        static void GroupList(string category, string id, string title, string description, string shown, Func<CloudData, bool> ready, Func<CloudData, CloudGroup, bool> keep)
        {
            Add(category, id, title, description, G, shown, null, d => d.Groups == null || ready != null && !ready(d) ? null : d.Groups.Where(g => keep(d, g)));
        }

        class Member { public CloudGroup Group; public CloudUser User; public bool Owner; }

        static Col<Member>[] Members(string group)
        {
            return new Col<Member>[] {
                new Col<Member>(group, 220, true, (d, x) => x.Group.Name), new Col<Member>("Name", 180, true, (d, x) => x.User.Name), new Col<Member>("Sign-in name", 240, false, (d, x) => x.User.Upn),
                new Col<Member>("Role", 90, true, (d, x) => x.Owner ? "Owner" : "Member"), new Col<Member>("Type", 110, true, (d, x) => x.User.Kind), new Col<Member>("Sign-in", 80, true, (d, x) => x.User.Enabled ? "Allowed" : "Blocked"),
                new Col<Member>("Department", 140, true, (d, x) => x.User.Department), new Col<Member>("Last sign-in", 110, false, (d, x) => D(x.User.LastSignIn)), new Col<Member>("Group type", 140, true, (d, x) => x.Group.Kind) };
        }

        static IEnumerable<Member> Pairs(IEnumerable<CloudGroup> groups, bool owners)
        {
            return groups.SelectMany(g => (owners ? g.Owners : g.Members).Select(u => new Member { Group = g, User = u, Owner = owners || g.Owners.Contains(u) }));
        }

        /// <summary>The people in one group, opened from any list of groups.</summary>
        public static CloudReport MembersOf(CloudGroup g)
        {
            string more = (g.NestedGroups > 0 ? " Also contains " + g.NestedGroups + " group(s)." : "") + (g.OtherMembers > 0 ? " Also contains " + g.OtherMembers + " device(s), app(s), contact(s) or accounts that were not read." : "");
            return Build(Groups, "members-of", g.Name, g.Kind + " group" + (g.IsTeam ? " with a team" : "") + (string.IsNullOrEmpty(g.Description) ? "" : ": " + g.Description) + "." + more + (g.MembersCut ? " Only the first members were read." : ""),
                Members("Group"), "Name,Sign-in name,Role,Type,Sign-in,Department,Last sign-in", x => x.User.Upn,
                d => !d.MembersRead ? null : Pairs(new CloudGroup[] { g }, false).Concat(g.Owners.Where(o => !g.Members.Contains(o)).Select(o => new Member { Group = g, User = o, Owner = true })));
        }

        static readonly Col<CloudTeam>[] T =
        {
            new Col<CloudTeam>("Team", 220, false, (d, t) => t.Name),
            new Col<CloudTeam>("Privacy", 80, true, (d, t) => t.Public ? "Public" : "Private"),
            new Col<CloudTeam>("Members", 80, false, (d, t) => t.Group == null ? null : MemberCount(t.Group)),
            new Col<CloudTeam>("Guests", 70, false, (d, t) => d.MembersRead && t.Group != null ? t.Group.Guests : t.Guests),
            new Col<CloudTeam>("Owners", 220, true, (d, t) => t.OwnerIds.Select(d.NameOf).ToList()),
            new Col<CloudTeam>("Active owners", 100, false, (d, t) => t.ActiveOwners),
            new Col<CloudTeam>("Active people (90 days)", 150, false, (d, t) => t.InReport ? (object)t.ActiveUsers : null),
            new Col<CloudTeam>("Active channels", 110, false, (d, t) => t.InReport ? (object)t.Channels : null),
            new Col<CloudTeam>("Last activity", 110, false, (d, t) => t.LastActivity.HasValue ? (object)t.LastActivity.Value : t.InReport ? CloudText.NoActivity : null),
            new Col<CloudTeam>("Created", 100, false, (d, t) => D(t.Created)),
            new Col<CloudTeam>("Expires", 100, false, (d, t) => t.Group == null ? null : D(t.Group.Expires)),
            new Col<CloudTeam>("Mail address", 220, false, (d, t) => t.Group == null ? null : t.Group.Mail),
            new Col<CloudTeam>("Description", 300, false, (d, t) => t.Group == null ? null : t.Group.Description)
        };

        static void TeamList(string id, string title, string description, Func<CloudData, bool> ready, Func<CloudData, CloudTeam, bool> keep)
        {
            Add(Teams, id, title, description, T, "Team,Privacy,Members,Guests,Owners,Active people (90 days),Last activity,Created", null, d => d.Teams == null || ready != null && !ready(d) ? null : d.Teams.Where(t => keep(d, t)));
        }

        static readonly Col<ClientUse>[] C =
        {
            new Col<ClientUse>("Name", 180, false, (d, x) => x.Name), new Col<ClientUse>("Sign-in name", 240, false, (d, x) => x.Owner), new Col<ClientUse>("Used", 340, true, (d, x) => x.Clients),
            new Col<ClientUse>("Number", 80, false, (d, x) => x.Clients.Count), new Col<ClientUse>("Last activity", 110, false, (d, x) => D(x.Last))
        };

        static readonly Col<UserActivity>[] A =
        {
            new Col<UserActivity>("Sign-in name", 240, false, (d, a) => a.Upn),
            new Col<UserActivity>("Mails sent", 90, false, (d, a) => a.Sent), new Col<UserActivity>("Mails received", 110, false, (d, a) => a.Received), new Col<UserActivity>("Mails read", 90, false, (d, a) => a.Read),
            new Col<UserActivity>("Chats", 80, false, (d, a) => a.Chats), new Col<UserActivity>("Channel messages", 130, false, (d, a) => a.ChannelMessages), new Col<UserActivity>("Meetings", 80, false, (d, a) => a.Meetings), new Col<UserActivity>("Calls", 70, false, (d, a) => a.Calls),
            new Col<UserActivity>("Files opened", 100, false, (d, a) => a.Files), new Col<UserActivity>("Shared inside", 100, false, (d, a) => a.SharedInside), new Col<UserActivity>("Shared outside", 110, false, (d, a) => a.SharedOutside),
            new Col<UserActivity>("Exchange", 100, false, (d, a) => D(a.Exchange)), new Col<UserActivity>("OneDrive", 100, false, (d, a) => D(a.OneDrive)), new Col<UserActivity>("SharePoint", 100, false, (d, a) => D(a.SharePoint)), new Col<UserActivity>("Teams", 100, false, (d, a) => D(a.Teams)),
            new Col<UserActivity>("Last activity", 110, false, (d, a) => D(a.Last))
        };

        static void Use(string category, string id, string title, string description, string shown, Func<CloudData, UserActivity, bool> keep, Func<UserActivity, long> most)
        {
            Add(category, id, title, description, A, shown, a => Mails(a.Upn), d => d.Activity == null ? null : d.Activity.Where(a => keep(d, a)).OrderByDescending(most).ThenBy(a => a.Upn));
        }

        static void AddGroups()
        {
            Func<CloudData, bool> members = d => d.MembersRead, people = d => d.Users != null;
            const string std = "Name,Type,Members,Guests,Owners,Team,Privacy,Source,Created";
            GroupList(Groups, "groups", "All groups", "Every group with its type, members and owners", std, null, (d, g) => true);
            GroupList(Groups, "groups-m365", "Microsoft 365 groups", "Groups with a shared mailbox and SharePoint site", std, null, (d, g) => g.Unified);
            GroupList(Groups, "groups-security", "Security groups", "Give access to apps, sites and devices", std, null, (d, g) => g.Kind == "Security");
            GroupList(Groups, "groups-mailsec", "Mail-enabled security groups", "Give access and can receive mail", "Name,Mail address,Members,Owners,Source,Created", null, (d, g) => g.Kind == "Mail-enabled security");
            GroupList(Groups, "groups-dist", "Distribution lists", "For mail only", "Name,Mail address,Members,Owners,Source,Created", null, (d, g) => g.Kind == "Distribution");
            GroupList(Groups, "groups-new", "New groups", "Created in the last " + RecentDays + " days", std, null, (d, g) => Within(d, g.Created, RecentDays));
            Add(Groups, "groups-deleted", "Deleted groups", "Deleted in the last 30 days. They can still be restored in the Entra admin center", Del, null, null, d => d.DeletedGroups);
            GroupList(Groups, "groups-noowner", "Groups without an owner", "Nobody keeps the members up to date. Synced groups are left out: they are managed in Active Directory", std, null, (d, g) => g.OwnerIds.Count == 0 && !g.Synced);
            GroupList(Groups, "groups-badowner", "Groups whose owners are all blocked", "Every owner's account is blocked", std, people, (d, g) => g.Owners.Count > 0 && g.Owners.Count == g.OwnerIds.Count && g.Owners.All(o => !o.Enabled));
            GroupList(Groups, "groups-empty", "Empty groups", "No members at all", std, d => d.MembersRead, (d, g) => g.MemberIds != null && g.MemberIds.Count == 0);
            GroupList(Groups, "groups-guests", "Groups with guests", "People from outside get what these groups give", std, members, (d, g) => g.Guests > 0);
            GroupList(Groups, "groups-blocked", "Groups with blocked users", "Members who can't sign in any more", "Name,Type,Blocked members,Members,Owners,Source", members, (d, g) => g.Members.Any(m => !m.Enabled && !m.Shared));
            GroupList(Groups, "groups-nested", "Groups that contain groups", "Members of the inner group get the access too", "Name,Type,Nested groups,Members,Owners,Source", members, (d, g) => g.NestedGroups > 0);
            GroupList(Groups, "groups-rule", "Groups filled by a rule", "Dynamic membership with the rule", "Name,Type,Rule,Rule paused,Members,Owners", null, (d, g) => g.Dynamic);
            GroupList(Groups, "groups-role", "Groups that can hold admin roles", "Their members can become admins", "Name,Members,Owners,Blocked members,Created", null, (d, g) => g.RoleAssignable);
            GroupList(Groups, "groups-public", "Public groups", "Anyone in the organization can join and read the files", std, null, (d, g) => g.Unified && string.Equals(g.Visibility, "Public", StringComparison.OrdinalIgnoreCase));
            GroupList(Groups, "groups-expire", "Groups that expire soon", "In the next " + SoonDays + " days, unless an owner renews them", "Name,Expires,Renewed,Members,Owners,Team", null, (d, g) => Soon(d, g.Expires, SoonDays));
            GroupList(Groups, "groups-synced", "Synced groups", "Managed in the on-premises Active Directory", std, null, (d, g) => g.Synced);
            GroupList(Groups, "groups-cloud", "Cloud groups", "Managed in Microsoft 365", std, null, (d, g) => !g.Synced);
            Add(Groups, "groups-members", "Members of all groups", "One line for each group and direct member", Members("Group"), null, x => x.User.Upn, d => d.Groups == null || !d.MembersRead ? null : Pairs(d.Groups, false));
            Add(Groups, "groups-owners", "Owners of all groups", "One line for each group and owner", Members("Group"), "Group,Name,Sign-in name,Sign-in,Last sign-in,Group type", x => x.User.Upn, d => d.Groups == null || d.Users == null ? null : Pairs(d.Groups, true));

            TeamList("teams", "All teams", "Every team with its members, owners and last activity", null, (d, t) => true);
            TeamList("teams-public", "Public teams", "Anyone in the organization can join and read the files", null, (d, t) => t.Public);
            TeamList("teams-private", "Private teams", "An owner decides who joins", null, (d, t) => !t.Public);
            TeamList("teams-new", "New teams", "Created in the last " + RecentDays + " days", null, (d, t) => Within(d, t.Created, RecentDays));
            TeamList("teams-noowner", "Teams without an active owner", "No owner, or every owner is blocked", people, (d, t) => t.ActiveOwners == 0);
            TeamList("teams-oneowner", "Teams with one owner", "Left without anybody when that person leaves", people, (d, t) => t.ActiveOwners == 1);
            TeamList("teams-guests", "Teams with guests", "People from outside can read the files and chats of these teams", null, (d, t) => t.Guests > 0 || t.Group != null && t.Group.Guests > 0);
            TeamList("teams-inactive", "Unused teams", "Nothing happened for 90 days", null, (d, t) => t.InReport && !t.LastActivity.HasValue);
            Add(Teams, "teams-members", "Members of all teams", "One line for each team and member", Members("Team"), "Team,Name,Sign-in name,Role,Type,Sign-in,Department,Last sign-in", x => x.User.Upn, d => d.Groups == null || !d.MembersRead ? null : Pairs(d.Groups.Where(g => g.IsTeam), false));
            Use(Teams, "teams-use", "Teams activity by person", "Chats, channel messages, meetings and calls in the last 30 days", "Sign-in name,Chats,Channel messages,Meetings,Calls,Teams", (d, a) => a.Teams.HasValue || a.Chats + a.ChannelMessages + a.Meetings + a.Calls > 0, a => a.Chats + a.ChannelMessages + a.Meetings + a.Calls);
            Add(Teams, "teams-devices", "Devices used for Teams", "Which devices each person used in the last 30 days", C, null, x => Mails(x.Owner), d => d.TeamsDevices);
        }

        // ------------------------------------------------------------ Exchange, SharePoint and OneDrive

        static void AddServices()
        {
            Col<Mailbox>[] box = {
                new Col<Mailbox>("Name", 200, false, (d, m) => m.Name), new Col<Mailbox>("Address", 240, false, (d, m) => m.Owner), new Col<Mailbox>("Type", 80, true, (d, m) => m.Shared ? "Shared" : "User"), new Col<Mailbox>("Size", 90, false, (d, m) => new ByteSize(m.Used)), new Col<Mailbox>("Limit", 90, false, (d, m) => new ByteSize(m.StopAllAt)),
                new Col<Mailbox>("Used %", 80, false, (d, m) => CloudText.Percent(m.Used, m.StopAllAt)), new Col<Mailbox>("Archive", 80, true, (d, m) => m.Archive ? "On" : "Off"), new Col<Mailbox>("Last activity", 110, false, (d, m) => m.LastActivity.HasValue ? (object)m.LastActivity.Value : "Never"),
                new Col<Mailbox>("Warning at", 90, false, (d, m) => new ByteSize(m.WarnAt)), new Col<Mailbox>("Sending stops at", 120, false, (d, m) => new ByteSize(m.StopSendAt)) };
            Action<string, string, string, Func<CloudData, Mailbox, bool>> mail = (id, title, text, keep) =>
                Add(Mail, id, title, text, box, "Name,Address,Type,Size,Limit,Used %,Archive,Last activity", m => Mails(m.Owner), d => d.Mailboxes == null ? null : d.Mailboxes.Where(m => keep(d, m)).OrderByDescending(m => m.Used));
            mail("mailboxes", "All mailboxes", "Size, limit, archive and last activity", (d, m) => true);
            People(Mail, "mailboxes-shared", "Shared mailboxes", "People open them with their own accounts, so blocked sign-in is normal here. Up to 50 GB they need no license", Who + "Sign-in,Licenses,Mailbox,Groups,Created", d => d.Mailboxes != null && !d.NamesHidden, (d, u) => u.Shared);
            mail("mailboxes-full", "Nearly full mailboxes", "More than 80% used", (d, m) => CloudText.Percent(m.Used, m.StopAllAt) >= 80);
            mail("mailboxes-unused", "Unused mailboxes", "Nothing sent, read or received by the owner for " + InactiveDays + " days", (d, m) => !m.Shared && (!m.LastActivity.HasValue || Older(d, m.LastActivity, InactiveDays)));
            mail("mailboxes-noarchive", "Large mailboxes without an archive", "Larger than 50 GB with the archive off", (d, m) => !m.Archive && m.Used > 50L << 30);
            Use(Mail, "mail-use", "Mail activity by person", "Sent, received and read in the last 30 days", "Sign-in name,Mails sent,Mails received,Mails read,Exchange", (d, a) => a.Exchange.HasValue || a.Sent + a.Received > 0, a => a.Sent + a.Received);
            Add(Mail, "mail-apps", "Mail programs", "Which programs each person used in the last 30 days", C, null, x => Mails(x.Owner), d => d.MailApps);
            Add(Mail, "mail-old", "Old mail protocols", "Used POP3, IMAP4 or SMTP in the last 30 days", C, null, x => Mails(x.Owner), d => d.MailApps == null ? null : d.MailApps.Where(x => x.Clients.Any(c => c == "POP3" || c == "IMAP4" || c == "SMTP")));
            Add(Mail, "domains", "Mail domains", "SPF, DKIM and DMARC of each domain", new Col<MailDomain>[] {
                new Col<MailDomain>("Domain", 200, false, (d, m) => m.Name), new Col<MailDomain>("Default", 80, true, (d, m) => m.Default), new Col<MailDomain>("SPF", 300, false, (d, m) => !m.Checked ? "Not checked" : m.Spf ?? "Missing"),
                new Col<MailDomain>("DKIM", 100, true, (d, m) => !m.Checked ? "Not checked" : m.Dkim ? "Set up" : "Missing"), new Col<MailDomain>("DMARC", 300, false, (d, m) => !m.Checked ? "Not checked" : m.Dmarc ?? "Missing") }, null, null, d => d.Domains);
            Col<MailTrace>[] trace = {
                new Col<MailTrace>("Time", 140, false, (d, m) => new Moment(m.When)), new Col<MailTrace>("From", 230, true, (d, m) => m.From), new Col<MailTrace>("To", 230, true, (d, m) => m.To), new Col<MailTrace>("Subject", 280, true, (d, m) => m.Subject), new Col<MailTrace>("Result", 130, true, (d, m) => CloudText.Words(m.Status)) };
            Add(Mail, "mail-all", "All messages", "Every message of the last " + CloudData.MailDays + " days with sender, recipient and result", trace, null, null, d => d.Traces);
            Add(Mail, "mail-stopped", "Messages not delivered", "Failed, quarantined or sent to junk in the last " + CloudData.MailDays + " days", trace, null, null, d => d.Traces == null ? null : d.Traces.Where(m => m.Status == "failed" || m.Status == "quarantined" || m.Status == "filteredAsSpam"));

            Col<CloudSite>[] site = {
                new Col<CloudSite>("Site", 260, false, (d, s) => s.Label), new Col<CloudSite>("Address", 300, false, (d, s) => s.Url), new Col<CloudSite>("Type", 130, true, (d, s) => s.Template), new Col<CloudSite>("Owner", 160, true, (d, s) => s.Owner), new Col<CloudSite>("Size", 90, false, (d, s) => new ByteSize(s.Used)),
                new Col<CloudSite>("Limit", 90, false, (d, s) => new ByteSize(s.Quota)), new Col<CloudSite>("Used %", 80, false, (d, s) => CloudText.Percent(s.Used, s.Quota)), new Col<CloudSite>("Files", 80, false, (d, s) => s.Files), new Col<CloudSite>("Last activity", 110, false, (d, s) => s.LastActivity.HasValue ? (object)s.LastActivity.Value : CloudText.NoActivity) };
            Add(Files, "sites", "All SharePoint sites", "Size, files, owner and last activity", site, null, null, d => d.Sites == null ? null : d.Sites.OrderByDescending(s => s.Used));
            Add(Files, "sites-unused", "Unused SharePoint sites", "Nothing opened or changed for " + InactiveDays + " days", site, null, null, d => d.Sites == null ? null : d.Sites.Where(s => !s.LastActivity.HasValue || Older(d, s.LastActivity, InactiveDays)).OrderByDescending(s => s.Used));
            Add(Files, "sites-full", "Nearly full SharePoint sites", "More than 80% used", site, null, null, d => d.Sites == null ? null : d.Sites.Where(s => CloudText.Percent(s.Used, s.Quota) >= 80));
            Col<CloudDrive>[] drive = {
                new Col<CloudDrive>("Name", 180, false, (d, x) => x.Name), new Col<CloudDrive>("Owner", 240, false, (d, x) => x.Owner), new Col<CloudDrive>("Size", 90, false, (d, x) => new ByteSize(x.Used)), new Col<CloudDrive>("Limit", 90, false, (d, x) => new ByteSize(x.Quota)),
                new Col<CloudDrive>("Used %", 80, false, (d, x) => CloudText.Percent(x.Used, x.Quota)), new Col<CloudDrive>("Files", 80, false, (d, x) => x.Files), new Col<CloudDrive>("Last activity", 110, false, (d, x) => x.LastActivity.HasValue ? (object)x.LastActivity.Value : CloudText.NoActivity), new Col<CloudDrive>("Address", 380, false, (d, x) => x.Url) };
            Action<string, string, string, Func<CloudData, CloudDrive, bool>> one = (id, title, text, keep) => Add(Files, id, title, text, drive, null, x => Mails(x.Owner), d => d.Drives == null ? null : d.Drives.Where(x => keep(d, x)).OrderByDescending(x => x.Used));
            one("drives", "All OneDrives", "Size, files and last activity", (d, x) => true);
            one("drives-unused", "Unused OneDrives", "Nothing opened or changed for " + InactiveDays + " days", (d, x) => !x.LastActivity.HasValue || Older(d, x.LastActivity, InactiveDays));
            one("drives-full", "Nearly full OneDrives", "More than 80% used", (d, x) => CloudText.Percent(x.Used, x.Quota) >= 80);
            Use(Files, "files-use", "File activity by person", "Files opened and shared in the last 30 days", "Sign-in name,Files opened,Shared inside,Shared outside,OneDrive,SharePoint", (d, a) => a.Files + a.SharedInside + a.SharedOutside > 0, a => a.Files);
            Use(Files, "files-outside", "People who share outside", "Shared files with people outside the organization in the last 30 days", "Sign-in name,Shared outside,Shared inside,Files opened", (d, a) => a.SharedOutside > 0, a => a.SharedOutside);
        }

        // ------------------------------------------------------------ devices

        static void AddDevices()
        {
            Col<EntraDevice>[] dev = {
                new Col<EntraDevice>("Device", 180, false, (d, x) => x.Name), new Col<EntraDevice>("System", 100, true, (d, x) => x.Os), new Col<EntraDevice>("Version", 130, true, (d, x) => x.Version), new Col<EntraDevice>("Join type", 150, true, (d, x) => x.Join),
                new Col<EntraDevice>("Owner", 180, true, (d, x) => x.Owners.Select(o => o.Name).ToList()), new Col<EntraDevice>("Enabled", 80, true, (d, x) => x.Enabled), new Col<EntraDevice>("Compliant", 90, true, (d, x) => B(x.Compliant)), new Col<EntraDevice>("Managed", 90, true, (d, x) => B(x.Managed)),
                new Col<EntraDevice>("Last sign-in", 110, false, (d, x) => D(x.LastSignIn)), new Col<EntraDevice>("Registered", 110, false, (d, x) => D(x.Registered)), new Col<EntraDevice>("Belongs to", 100, true, (d, x) => x.Ownership == null ? null : CloudText.Words(x.Ownership)),
                new Col<EntraDevice>("Maker", 120, true, (d, x) => x.Maker), new Col<EntraDevice>("Model", 160, true, (d, x) => x.Model) };
            Action<string, string, string, Func<CloudData, EntraDevice, bool>> e = (id, title, text, keep) =>
                Add(Devices, id, title, text, dev, "Device,System,Version,Join type,Owner,Enabled,Compliant,Last sign-in", x => x.Owners.Count > 0 ? x.Owners[0].Upn : null, d => d.EntraDevices == null ? null : d.EntraDevices.Where(x => keep(d, x)));
            e("devices", "All Entra devices", "Every device that is joined or registered", (d, x) => true);
            e("devices-new", "New devices", "Registered in the last " + RecentDays + " days", (d, x) => Within(d, x.Registered, RecentDays));
            e("devices-stale", "Unused devices", "No sign-in for " + InactiveDays + " days", (d, x) => Older(d, x.LastSignIn, InactiveDays) || !x.LastSignIn.HasValue && Older(d, x.Registered, InactiveDays));
            e("devices-disabled", "Disabled devices", "Can't sign in to Microsoft 365", (d, x) => !x.Enabled);
            e("devices-unmanaged", "Devices without management", "Not managed by Intune or another service, so no policy applies", (d, x) => x.Managed != true);
            e("devices-joined", "Entra joined devices", "Company devices joined to the cloud only", (d, x) => x.Trust == "AzureAd");
            e("devices-hybrid", "Hybrid joined devices", "Joined to Active Directory and Entra ID", (d, x) => x.Trust == "ServerAd");
            e("devices-personal", "Registered devices", "Mostly personal phones and PCs with a work account", (d, x) => x.Trust == "Workplace");
            e("devices-noowner", "Devices without an owner", "No user is registered as the owner", (d, x) => x.OwnerIds.Count == 0);
            Col<CloudDevice>[] mdm = {
                new Col<CloudDevice>("Device", 170, false, (d, x) => x.Name), new Col<CloudDevice>("User", 230, false, (d, x) => x.Owner), new Col<CloudDevice>("System", 90, true, (d, x) => x.Os), new Col<CloudDevice>("Version", 130, true, (d, x) => x.Version),
                new Col<CloudDevice>("Compliance", 130, true, (d, x) => x.ComplianceText), new Col<CloudDevice>("Encrypted", 90, true, (d, x) => B(x.Encrypted)), new Col<CloudDevice>("Last sync", 100, false, (d, x) => D(x.LastSync)), new Col<CloudDevice>("Enrolled", 100, false, (d, x) => D(x.Enrolled)),
                new Col<CloudDevice>("Belongs to", 100, true, (d, x) => x.Ownership == null ? null : CloudText.Words(x.Ownership)), new Col<CloudDevice>("Maker", 120, true, (d, x) => x.Maker), new Col<CloudDevice>("Model", 160, true, (d, x) => x.Model), new Col<CloudDevice>("Serial number", 130, false, (d, x) => x.Serial),
                new Col<CloudDevice>("Disk", 90, false, (d, x) => x.Disk == 0 ? null : (object)new ByteSize(x.Disk)), new Col<CloudDevice>("Free", 90, false, (d, x) => x.Disk == 0 ? null : (object)new ByteSize(x.Free)) };
            Action<string, string, string, string, Func<CloudData, CloudDevice, bool>> m = (id, title, text, shown, keep) =>
                Add(Devices, id, title, text, mdm, shown ?? "Device,User,System,Version,Compliance,Encrypted,Last sync,Model", x => Mails(x.Owner), d => d.Devices == null ? null : d.Devices.Where(x => keep(d, x)).OrderBy(x => x.Name));
            m("intune", "All Intune devices", "Every managed device with compliance, encryption and last sync", null, (d, x) => true);
            m("intune-windows", "Windows PCs", "With their version. Windows 10 no longer gets security updates", "Device,User,Version,Compliance,Encrypted,Last sync,Model", (d, x) => x.IsWindows);
            m("intune-bad", "Devices that are not compliant", "Break at least one compliance policy", null, (d, x) => x.Compliance == "noncompliant" || x.Compliance == "inGracePeriod");
            m("intune-plain", "Devices that are not encrypted", "A lost device gives its files away", null, (d, x) => x.Encrypted == false);
            m("intune-silent", "Devices that stopped syncing", "No contact with Intune for " + RecentDays + " days", null, (d, x) => Older(d, x.LastSync, RecentDays));
            m("intune-new", "Recently enrolled devices", "In the last " + RecentDays + " days", "Device,User,System,Enrolled,Compliance,Maker,Model,Serial number", (d, x) => Within(d, x.Enrolled, RecentDays));
            m("intune-disk", "Devices short of disk space", "Less than 10% free", "Device,User,System,Disk,Free,Model,Last sync", (d, x) => x.Disk > 0 && x.Free * 10 < x.Disk);
            Add(Devices, "intune-policies", "Compliance policies", "What a device must meet to count as compliant. A policy that isn't assigned does nothing", new Col<CompliancePolicy>[] {
                new Col<CompliancePolicy>("Policy", 280, false, (d, x) => x.Name), new Col<CompliancePolicy>("Platform", 160, true, (d, x) => x.Platform), new Col<CompliancePolicy>("Assignments", 110, false, (d, x) => x.Assignments),
                new Col<CompliancePolicy>("Assigned", 90, true, (d, x) => x.Assignments > 0) }, null, null, d => d.CompliancePolicies);
            m("intune-inventory", "Hardware inventory", "Maker, model, serial number and disk of each device", "Device,User,Maker,Model,Serial number,System,Version,Disk,Free", (d, x) => true);
        }

        // ------------------------------------------------------------ apps

        static string Audience(string a)
        {
            switch (a)
            {
                case "AzureADMyOrg": return "This organization";
                case "AzureADMultipleOrgs": return "Any organization";
                case "AzureADandPersonalMicrosoftAccount": return "Anyone, also personal accounts";
                case "PersonalMicrosoftAccount": return "Personal accounts";
                default: return a;
            }
        }

        static bool Unsafe(string uri) { return uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !uri.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase) && !uri.StartsWith("http://127.0.0.1", StringComparison.Ordinal) || uri.Contains("*"); }

        static void AddApps()
        {
            Col<CloudApp>[] app = {
                new Col<CloudApp>("App", 220, false, (d, a) => a.Name), new Col<CloudApp>("Created", 100, false, (d, a) => D(a.Created)), new Col<CloudApp>("Owners", 180, true, (d, a) => a.OwnerIds.Select(d.NameOf).ToList()), new Col<CloudApp>("Who can sign in", 190, true, (d, a) => Audience(a.Audience)),
                new Col<CloudApp>("Secrets and certificates", 170, false, (d, a) => a.Credentials), new Col<CloudApp>("Last one expires", 130, false, (d, a) => D(a.LastExpiry)), new Col<CloudApp>("Implicit flow", 100, true, (d, a) => a.Implicit),
                new Col<CloudApp>("Redirect addresses", 380, false, (d, a) => a.Redirects), new Col<CloudApp>("App ID", 260, false, (d, a) => a.AppId) };
            Action<string, string, string, string, Func<CloudData, CloudApp, bool>> r = (id, title, text, shown, keep) =>
                Add(Apps, id, title, text, app, shown ?? "App,Created,Owners,Who can sign in,Secrets and certificates,Last one expires", null, d => d.Apps == null ? null : d.Apps.Where(a => keep(d, a)));
            r("apps", "App registrations", "Apps that were made in this tenant", null, (d, a) => true);
            r("apps-new", "New app registrations", "Created in the last " + RecentDays + " days", null, (d, a) => Within(d, a.Created, RecentDays));
            r("apps-noowner", "App registrations without an owner", "Nobody is responsible when a secret expires", null, (d, a) => a.OwnerIds.Count == 0);
            r("apps-open", "App registrations open to other organizations", "Accounts from outside can sign in to these apps", null, (d, a) => a.Audience != null && a.Audience != "AzureADMyOrg");
            r("apps-implicit", "Apps that use the implicit flow", "An outdated way to sign in that puts tokens in the address bar", "App,Implicit flow,Owners,Redirect addresses,Created", (d, a) => a.Implicit);
            r("apps-redirect", "Apps with unsafe redirect addresses", "Without HTTPS or with a wildcard, so a sign-in could be intercepted", "App,Redirect addresses,Owners,Created", (d, a) => a.Redirects.Any(Unsafe));
            Col<AppCredential>[] key = {
                new Col<AppCredential>("App", 220, true, (d, c) => c.App.Name), new Col<AppCredential>("Kind", 100, true, (d, c) => c.Kind), new Col<AppCredential>("Name", 200, false, (d, c) => c.Name), new Col<AppCredential>("Starts", 110, false, (d, c) => D(c.Start)),
                new Col<AppCredential>("Expires", 110, false, (d, c) => D(c.End)), new Col<AppCredential>("Days left", 90, false, (d, c) => DaysLeft(d, c.End)), new Col<AppCredential>("Owners", 200, true, (d, c) => c.App.OwnerIds.Select(d.NameOf).ToList()) };
            Add(Apps, "keys", "Secrets and certificates", "Every secret and certificate of the app registrations, first to expire on top", key, null, null, d => d.Credentials);
            Add(Apps, "keys-soon", "Secrets and certificates that expire soon", "In the next " + SoonDays + " days", key, null, null, d => d.Credentials == null ? null : d.Credentials.Where(c => Soon(d, c.End, SoonDays)));
            Add(Apps, "keys-old", "Expired secrets and certificates", "Can be deleted", key, null, null, d => d.Credentials == null ? null : d.Credentials.Where(c => Older(d, c.End, 0)));
            Add(Apps, "keys-long", "Secrets valid for more than two years", "A stolen secret works until it expires", key, null, null, d => d.Credentials == null ? null : d.Credentials.Where(c => c.Kind == "Secret" && c.Start.HasValue && c.End.HasValue && (c.End.Value - c.Start.Value).TotalDays > 732));
            Col<EnterpriseApp>[] ent = {
                new Col<EnterpriseApp>("App", 260, false, (d, a) => a.Name), new Col<EnterpriseApp>("Made by", 110, true, (d, a) => a.Microsoft ? "Microsoft" : "Others"), new Col<EnterpriseApp>("Sign-in", 90, true, (d, a) => a.Enabled ? "Allowed" : "Blocked"), new Col<EnterpriseApp>("Kind", 130, true, (d, a) => a.Type == null ? null : CloudText.Words(a.Type)),
                new Col<EnterpriseApp>("Single sign-on", 120, true, (d, a) => string.IsNullOrEmpty(a.Sso) || a.Sso == "notSupported" ? null : a.Sso == "saml" ? "SAML" : CloudText.Words(a.Sso)), new Col<EnterpriseApp>("Only assigned users", 140, true, (d, a) => a.AssignmentRequired),
                new Col<EnterpriseApp>("Certificate expires", 140, false, (d, a) => D(a.CredentialEnds)), new Col<EnterpriseApp>("App ID", 260, false, (d, a) => a.AppId) };
            Action<string, string, string, Func<CloudData, EnterpriseApp, bool>> s = (id, title, text, keep) => Add(Apps, id, title, text, ent, null, null, d => d.EnterpriseApps == null ? null : d.EnterpriseApps.Where(a => keep(d, a)));
            s("ent", "Enterprise apps", "Apps from others that people in this tenant can use", (d, a) => !a.Microsoft);
            s("ent-all", "Enterprise apps with Microsoft's own", "The complete list", (d, a) => true);
            s("ent-off", "Blocked enterprise apps", "Nobody can sign in to these", (d, a) => !a.Enabled);
            s("ent-saml", "Apps with SAML single sign-on", "With the date the signing certificate expires", (d, a) => a.Sso == "saml");
            s("ent-open", "Enterprise apps open to everyone", "Any user can sign in, not only assigned ones", (d, a) => !a.Microsoft && a.Enabled && !a.AssignmentRequired);
            Add(Apps, "roles-app", "Permissions apps have by themselves", "Works without anybody signed in, for the whole tenant: Microsoft Graph, Exchange Online and SharePoint Online", new Col<AppRole>[] {
                new Col<AppRole>("App", 240, true, (d, x) => x.App), new Col<AppRole>("Permission", 280, true, (d, x) => x.Permission), new Col<AppRole>("Can change data", 120, true, (d, x) => CanWrite(x.Permission)), new Col<AppRole>("Service", 240, true, (d, x) => x.Api), new Col<AppRole>("Granted", 110, false, (d, x) => D(x.Granted)) }, null, null, d => d.AppRoles);
            Add(Apps, "grants", "Permissions apps have for signed-in users", "Approved by users or admins. Microsoft's own apps are left out", new Col<AppGrant>[] {
                new Col<AppGrant>("App", 240, true, (d, x) => x.App), new Col<AppGrant>("Permission", 280, true, (d, x) => x.Scope), new Col<AppGrant>("Can change data", 120, true, (d, x) => CanWrite(x.Scope)), new Col<AppGrant>("Approved for", 130, true, (d, x) => x.Everyone ? "Everyone" : "Some users"), new Col<AppGrant>("Users", 80, false, (d, x) => x.Everyone ? null : (object)x.Users) }, null, null, d => d.Grants);
        }

        static bool CanWrite(string permission)
        {
            string p = (permission ?? "").ToLowerInvariant();
            return p.Contains("write") || p.Contains("send") || p.Contains("fullcontrol") || p.Contains("full_access") || p.Contains("manage") || p.Contains("accessasuser") || p.Contains("user_impersonation");
        }

        // ------------------------------------------------------------ sign-ins and changes

        static void AddActivity()
        {
            Col<SignIn>[] sign = {
                new Col<SignIn>("Time", 140, false, (d, s) => new Moment(s.When)), new Col<SignIn>("User", 230, true, (d, s) => s.Upn), new Col<SignIn>("Result", 100, true, (d, s) => s.Result.ToString()), new Col<SignIn>("Reason", 260, true, (d, s) => s.Code == 0 ? null : SignInErrors.Reason(s)),
                new Col<SignIn>("What to do", 330, false, (d, s) => s.Code == 0 ? null : SignInErrors.Fix(s.Code)), new Col<SignIn>("App", 200, true, (d, s) => s.App), new Col<SignIn>("Place", 180, true, (d, s) => s.Place), new Col<SignIn>("IP address", 130, true, (d, s) => s.Ip), new Col<SignIn>("Client", 160, true, (d, s) => s.Client), new Col<SignIn>("Risk", 80, true, (d, s) => s.Risk == null || s.Risk == "none" || s.Risk == "hidden" ? null : CloudText.Words(s.Risk)),
                new Col<SignIn>("Error code", 90, true, (d, s) => s.Code == 0 ? null : s.Code.ToString(CultureInfo.InvariantCulture)) };
            Action<string, string, string, Func<SignIn, bool>> a = (id, title, text, keep) => Add(Activity, id, title, text + " in the last " + CloudData.SignInDays + " days", sign, id == "signins-failed" ? "Time,User,Reason,What to do,App,Place,IP address" : "Time,User,Result,Reason,App,Place,IP address,Client", s => Mails(s.Upn), d => d.SignIns == null ? null : d.SignIns.Where(keep));
            a("signins", "All sign-ins", "Every sign-in by a person", s => true);
            a("signins-failed", "Failed sign-ins", "Sign-ins that Microsoft refused, with the reason", s => s.Result == SignInResult.Failed);
            a("signins-risky", "Risky sign-ins", "Marked as risky by Microsoft", s => s.Risk != null && s.Risk != "none" && s.Risk != "hidden");
            a("signins-old", "Sign-ins with old protocols", "IMAP, POP, SMTP and old Office, which can't do MFA,", s => s.Legacy);
            Col<AuditEvent>[] audit = {
                new Col<AuditEvent>("Time", 140, false, (d, x) => new Moment(x.When)), new Col<AuditEvent>("Change", 230, true, (d, x) => x.Activity), new Col<AuditEvent>("Kind", 130, true, (d, x) => x.Kind), new Col<AuditEvent>("Who", 230, true, (d, x) => x.Who),
                new Col<AuditEvent>("What", 230, true, (d, x) => x.Target), new Col<AuditEvent>("Details", 340, false, (d, x) => x.Detail), new Col<AuditEvent>("Worked", 80, true, (d, x) => x.Success) };
            Action<string, string, string, Func<AuditEvent, bool>> c = (id, title, text, keep) => Add(Activity, id, title, text + " in the last " + CloudData.AuditDays + " days", audit, null, x => Mails(x.Who), d => d.Audits == null ? null : d.Audits.Where(keep));
            c("audit", "All changes", "Everything in the Entra audit log", x => true);
            string[] kinds = { "Admin roles", "Security settings", "Passwords and MFA", "Users", "Groups", "Apps", "Devices" };
            foreach (string kind in kinds) { string k = kind; c("audit-" + k.ToLowerInvariant().Replace(' ', '-'), "Changes: " + k.ToLowerInvariant().Replace("mfa", "MFA"), "Audit events about " + k.ToLowerInvariant().Replace("mfa", "MFA"), x => x.Kind == k); }
            Use(Activity, "services", "Last use of each service", "When each person last used Exchange, OneDrive, SharePoint and Teams", "Sign-in name,Exchange,OneDrive,SharePoint,Teams,Last activity", (d, x) => x.HasLicense || x.Last.HasValue, x => x.Last.HasValue ? x.Last.Value.Ticks : 0);
            Use(Activity, "services-none", "Licensed but uses nothing", "No activity in any service for " + CloudData.UnusedDays + " days", "Sign-in name,Exchange,OneDrive,SharePoint,Teams", (d, x) => x.HasLicense && (!x.Last.HasValue || Older(d, x.Last, CloudData.UnusedDays)), x => 0);
        }

        static CloudReports()
        {
            AddUsers(); AddLicenses(); AddGroups(); AddServices(); AddExchange(); AddSiteAccess(); AddDevices(); AddApps(); AddActivity(); AddPatterns(); AddSecurity();
            List<CloudReport> l = Categories.SelectMany(c => All.Where(r => r.Category == c)).ToList();
            All.Clear();
            All.AddRange(l);
        }

        // ------------------------------------------------------------ bird's-eye view

        /// <summary>A number with the report behind it.</summary>
        public class Fact { public string Name, Report; public int? Count; public bool Bad; }
        /// <summary>A headline number with the numbers that belong to it.</summary>
        public class Block { public Fact Head; public int? Percent; public string Of; public List<Fact> Facts = new List<Fact>(); }
        public class Service { public string Name; public string[] Areas; public List<Block> Blocks = new List<Block>(); }

        // service = areas of its findings / headline report : label > report : label ...   ("!" marks a number that should be 0)
        static readonly string[] Plan =
        {
            "Entra ID=Entra ID" +
                "/users:Users>users-enabled:Can sign in>lic-users:Licensed>guests:Guests>users-new:New in 30 days>users-inactive:!Inactive 90 days" +
                "/groups:Groups>groups-m365:Microsoft 365>groups-security:Security>groups-dist:Distribution lists>groups-noowner:!Without an owner>groups-empty:!Empty>groups-expire:!Expire soon" +
                "/admins:Admins>admins-global:Global Administrators>admins-unused:!Unused 90 days>admins-synced:!Synced from AD" +
                "/guests:Guests>guests-pending:Invitation open>guests-invites:Invitations in 30 days>guests-inactive:!Inactive 90 days>groups-guests:Groups with guests",
            "Security=" +
                "/mfa-ready:Users with MFA>mfa-none:!Without MFA>admins-nomfa:!Admins without MFA>mfa-weak:!Phone only>mfa-passwordless:Passwordless" +
                "/sspr:May reset their password>sspr-missing:Not set up yet" +
                "/signins:Sign-ins in 7 days>signins-failed:Failed>signins-risky:!Risky>signins-unusual:!Unusual place>signins-old:!Old protocols" +
                "/pw-never:Passwords never expire>admins-pw:!Of admins>pw-old:Older than 90 days" +
                "/audit:Changes in 30 days>audit-admin-roles:Admin roles>audit-security-settings:Security settings>audit-passwords-and-mfa:Passwords and MFA",
            "Exchange=Exchange" +
                "/mailboxes:Mailboxes>mailboxes-shared:Shared>mailboxes-full:!Nearly full>mailboxes-unused:Unused 90 days>mailboxes-noarchive:Large, no archive" +
                "/access:Mailbox permissions>access-full:Full Access>access-sendas:Send As>access-behalf:Send on Behalf>box-forward:Forward all mail>rules-forward:Rules that forward" +
                "/mail-all:Messages in 7 days>mail-stopped:Not delivered or junk>mail-forged:!Claim to be from you" +
                "/mail-apps:People using mail>mail-old:!Old protocols",
            "Teams=Teams" +
                "/teams:Teams>teams-public:Public>teams-private:Private>teams-guests:With guests>teams-new:New in 30 days>teams-noowner:!No active owner>teams-oneowner:One owner>teams-inactive:!Unused 90 days",
            "SharePoint=SharePoint" +
                "/sites:SharePoint sites>sites-unused:Unused 90 days>sites-full:!Nearly full>sites-noowner:!Nobody looks after",
            "OneDrive=OneDrive" +
                "/drives:OneDrives>drives-unused:Unused 90 days>drives-full:!Nearly full" +
                "/files-use:People using files>files-outside:Share outside",
            "Devices=Intune" +
                "/intune:Managed by Intune>intune-bad:!Not compliant>intune-plain:!Not encrypted>intune-silent:!No sync for 30 days>intune-disk:!Short of disk space" +
                "/devices:Entra devices>devices-joined:Entra joined>devices-hybrid:Hybrid joined>devices-personal:Registered>devices-stale:!Unused 90 days",
            "Licenses=Licenses" +
                "/lic-users:Licensed users>lic-none:Without a license>lic-disabled:!Blocked, still licensed>lic-inactive:!Inactive, still licensed>lic-errors:!Errors" +
                "/subs:Subscriptions>subs-soon:Renew or end soon>subs-trial:Trials>subs-ended:!Expired",
            "Apps=" +
                "/apps:App registrations>ent:Enterprise apps>keys-soon:!Secrets expire soon>keys-old:!Expired secrets>apps-noowner:Without an owner"
        };

        /// <summary>The whole tenant in numbers. Each one is the length of a report, so the number and the list can't differ.</summary>
        public static List<Service> BirdsEye(CloudData d)
        {
            Dictionary<string, int?> known = new Dictionary<string, int?>();
            Func<string, Fact> fact = delegate (string text)
            {
                string[] p = text.Split(':');
                int? n;
                if (!known.TryGetValue(p[0], out n)) known[p[0]] = n = Find(p[0]).Count(d);
                return new Fact { Report = p[0], Name = p[1].TrimStart('!'), Bad = p[1][0] == '!', Count = n };
            };
            List<Service> l = new List<Service>();
            foreach (string line in Plan)
            {
                string[] p = line.Split('/'), name = p[0].Split('=');
                Service s = new Service { Name = name[0], Areas = name[1].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries) };
                foreach (string b in p.Skip(1))
                {
                    string[] f = b.Split('>');
                    Block x = new Block { Head = fact(f[0]) };
                    x.Facts.AddRange(f.Skip(1).Select(fact));
                    if (x.Head.Report == "mfa-ready") Share(x, x.Head.Count, fact("mfa:x").Count, "of all accounts");
                    if (x.Head.Report == "lic-users" && d.Skus != null) Share(x, d.Skus.Where(k => !k.Free).Sum(k => k.Used), d.Skus.Where(k => !k.Free).Sum(k => k.Enabled + k.Warning), "of all paid licenses assigned");
                    if (x.Head.Report == "intune" && d.Devices != null) Share(x, d.Devices.Count(k => k.Compliance == "compliant"), d.Devices.Count, "compliant");
                    s.Blocks.Add(x);
                }
                l.Add(s);
            }
            return l;
        }

        static void Share(Block b, int? part, int? all, string of)
        {
            if (part == null || all == null || all.Value == 0) return;
            b.Percent = (int)Math.Round(100.0 * part.Value / all.Value); b.Of = of;
        }
    }
}
