using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ADDoctor.Cloud
{
    using ADDoctor.DomainAudit;   // in here, so Finding is the check result and not ADDoctor.Finding

    /// <summary>Everything one read of a Microsoft 365 tenant returned. A null list or value means it could not be read (see Errors).</summary>
    public partial class CloudData
    {
        public DateTime Collected;              // UTC
        public bool Sample;
        public string SignedInAs;
        public string TenantName, TenantId;
        public bool Synced;                     // directory synchronization from on-premises AD
        public DateTime? LastSync;

        public List<CloudUser> Users;
        public bool UsersComplete;              // false when the tenant has more users than are read
        public bool SignInsRead;                // last sign-in dates need Entra ID P1
        public List<CloudRole> Roles;
        public bool? SecurityDefaults;
        public List<CaPolicy> Policies;
        public JNode Authorization;             // authorizationPolicy
        public List<CloudApp> Apps;
        public List<AppGrant> Grants;
        public List<CloudSku> Skus;
        public List<MailDomain> Domains;

        public List<Mailbox> Mailboxes;
        public List<CloudDrive> Drives;
        public List<CloudSite> Sites;
        public JNode SharePoint;                // sharepointSettings
        public List<CloudTeam> Teams;

        public List<CloudDevice> Devices;
        public List<CompliancePolicy> CompliancePolicies;
        public bool? NoPolicyMeansNoncompliant; // deviceManagementSettings.secureByDefault
        public bool ApnsRead;
        public string ApnsAppleId;
        public DateTime? ApnsExpires;
        public List<VppToken> VppTokens;

        public List<ServiceState> Services;
        public List<ServiceIssue> Issues;
        public double Score, MaxScore;
        public List<ScoreControl> Controls;

        public bool NamesHidden;                // usage reports hide user, group and site names
        public List<string> ExtraPermissions = new List<string>();
        public List<CollectError> Errors = new List<CollectError>();
        public List<Finding> Findings = new List<Finding>();

        public void Error(string what, string why) { lock (Errors) Errors.Add(new CollectError { Check = what, Error = why }); }

        /// <summary>True when any subscription includes Entra ID P1 (P2 includes it). Unknown reads as false.</summary>
        public bool HasP1
        {
            get
            {
                if (Skus != null)
                    foreach (CloudSku s in Skus)
                        if (s.Enabled > 0 && (s.Plans.Contains("AAD_PREMIUM") || s.Plans.Contains("AAD_PREMIUM_P2"))) return true;
                return false;
            }
        }
    }

    public partial class CloudUser
    {
        public string Id, Upn, Name, UsageLocation, RiskLevel, RiskState;
        public bool Guest, Enabled, Synced;
        public DateTime? Created, LastSignIn;
        public List<string> SkuIds = new List<string>(), LicenseErrors = new List<string>(), SyncErrors = new List<string>(), Roles = new List<string>();
        public bool? MfaCapable;                // null: not in the registration report, or the report could not be read
        public List<string> Methods = new List<string>();
        public Mailbox Mailbox;
        /// <summary>The account behind a shared mailbox, not a person.</summary>
        public bool Shared { get { return MailboxKind != null ? MailboxKind != "User" : Mailbox != null && Mailbox.Shared; } }
        /// <summary>"User", "Shared", "Room", ... as Exchange says; null until Mailbox access was read.</summary>
        public string MailboxKind;
        public string Kind { get { return Guest ? "Guest" : Shared ? (MailboxKind ?? "Shared") + " mailbox" : "Member"; } }
        /// <summary>The last use of mail, OneDrive, SharePoint or Teams. It needs no Entra ID license, unlike the last sign-in.</summary>
        public DateTime? LastUse { get { return new DateTime?[] { Activity == null ? null : Activity.Last, Mailbox == null ? null : Mailbox.LastActivity, Drive == null ? null : Drive.LastActivity }.Max(); } }
        public CloudDrive Drive;
        public List<CloudDevice> Devices = new List<CloudDevice>();
        public UserActivity Activity;           // null: not in the usage reports
    }

    public class CloudRole
    {
        public string Name;
        public bool GlobalAdmin, Privileged;
        public List<string> UserIds = new List<string>();   // people, groups resolved
        public int Apps;                                    // service principals
    }

    public class CaPolicy
    {
        public string Name, State;
        public bool AllUsers, AllApps, RequiresMfa, Blocks, Conditional, LegacyOnly;
        public int ExcludedUsers, ExcludedGroups;
        public bool On { get { return State == "enabled"; } }
        public string StateText { get { return State == "enabled" ? "On" : State == "disabled" ? "Off" : "Report-only"; } }
    }

    public class CloudApp { public string Name, AppId, Audience; public DateTime? Created; public bool Implicit; public List<string> OwnerIds = new List<string>(), Redirects = new List<string>(); public int Credentials; public DateTime? LastExpiry; }
    public class AppGrant { public string App, Scope; public bool Everyone; public int Users; }

    public class CloudSku
    {
        public string Id, Part, Status;
        public int Enabled, Used, Warning, Suspended;
        public List<string> Plans = new List<string>();
        public string Name { get { return SkuNames.Of(Part); } }
        /// <summary>Costs nothing and comes in thousands, so it would hide how many of the bought licenses are in use.</summary>
        public bool Free
        {
            get
            {
                string p = (Part ?? "").ToUpperInvariant();
                return p.Contains("FREE") || p.Contains("VIRAL") || p.Contains("ADHOC") || p.Contains("EXPLORATORY") || p == "POWER_BI_STANDARD" || p == "WINDOWS_STORE" || p == "POWERAPPS_DEV" || p == "PHONESYSTEM_VIRTUALUSER";
            }
        }
    }

    public class MailDomain
    {
        public string Name, Spf, Dmarc;
        public bool Default, Checked, UsesMicrosoft, Dkim;
        public int SpfCount;
    }

    public class Mailbox
    {
        public string Owner, Name; public long Used, WarnAt, StopSendAt, StopAllAt; public DateTime? LastActivity; public bool Archive;
        public string Type;                     // "Shared" or "User"; null when Microsoft leaves the column out
        public bool Shared;                     // several people open it with their own accounts, so nobody signs in to it
    }
    public class CloudDrive { public string Owner, Name, Url; public long Used, Quota, Files; public DateTime? LastActivity; }
    public class CloudSite
    {
        public string Id, Name, Url, Owner, OwnerMail, Template; public long Used, Quota, Files, Views, Visited; public DateTime? LastActivity;
        /// <summary>The name or address. Microsoft leaves the address out of its report for many sites; the type and the ID then tell which site it is.</summary>
        public string Label { get { return CloudText.IsConcealed(Id) && string.IsNullOrEmpty(Url) ? CloudText.Shown(Id) : Name ?? (string.IsNullOrEmpty(Url) ? (string.IsNullOrEmpty(Template) ? "Site" : Template) + ", ID " + Id : Url); } }
    }
    public class CloudTeam
    {
        public string Id, Name; public bool Public; public DateTime? Created, LastActivity;
        public List<string> OwnerIds = new List<string>();
        public int ActiveOwners;                // owners whose account is enabled
        public int Guests, ActiveUsers, Channels; public bool InReport;
        public CloudGroup Group;
    }
    public class CloudDevice
    {
        public string Name, Owner, Os, Version, Compliance;
        public string Maker, Model, Serial, Ownership;
        public long Disk, Free;
        public DateTime? LastSync, Enrolled; public bool? Encrypted; public bool Jailbroken;
        public bool IsWindows { get { return (Os ?? "").StartsWith("Windows", StringComparison.OrdinalIgnoreCase); } }
        public bool IsMac { get { return (Os ?? "").StartsWith("mac", StringComparison.OrdinalIgnoreCase); } }
        /// <summary>Windows 10 or older: the build number in "10.0.19045.4529" is below 22000.</summary>
        public bool IsOldWindows
        {
            get
            {
                Version v;
                return IsWindows && System.Version.TryParse(Version, out v) && v.Build > 0 && v.Build < 22000;
            }
        }
        public string ComplianceText
        {
            get
            {
                switch (Compliance)
                {
                    case "compliant": return "Compliant";
                    case "noncompliant": return "Not compliant";
                    case "inGracePeriod": return "In grace period";
                    case "conflict": return "Policy conflict";
                    case "error": return "Error";
                    case "configManager": return "Managed by Configuration Manager";
                    default: return "Not evaluated";
                }
            }
        }
    }
    public class CompliancePolicy { public string Name, Platform; public int Assignments; }
    public class VppToken { public string Name, AppleId, State; public DateTime? Expires; }
    public class ServiceState { public string Name, Status; public bool Healthy { get { return CloudText.ServiceOk(Status); } } }
    public class ServiceIssue { public string Id, Service, Title, Impact, Status, Kind; public DateTime? Started, Updated; }
    public class ScoreControl
    {
        public string Title, Area, Service, Fix, UserImpact, Url;
        public double Score, Max;
        public double Gap { get { return Max - Score; } }
    }

    public static class CloudText
    {
        public static string Date(DateTime? utc) { return utc.HasValue ? utc.Value.ToLocalTime().ToString("dd MMM yyyy", CultureInfo.CurrentCulture) : "-"; }

        public static string Time(DateTime utc) { return utc.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.CurrentCulture); }

        /// <summary>"US" to "United States". An unknown code is shown as it is.</summary>
        public static string CountryName(string code)
        {
            try { return code != null && code.Length == 2 ? new RegionInfo(code).EnglishName : code; }
            catch (ArgumentException) { return code; }
        }

        /// <summary>How to turn off the privacy setting that replaces names with codes in Microsoft's usage reports. It is on by default.</summary>
        public const string ShowNames = "Microsoft 365 admin center > Settings > Org settings > Services > Reports: clear the box that conceals user, group and site names, and save. This needs a Global Administrator. Then refresh here.";

        /// <summary>Shown when there is no date of last use. The usage reports also give dates from years ago, so an empty one doesn't say how long ago it was.</summary>
        public const string NoActivity = "None recorded";

        /// <summary>True for what a usage report has in place of a name while names are concealed: 32 hexadecimal digits, or an ID of zeros.</summary>
        public static bool IsConcealed(string s)
        {
            if (s == Guid.Empty.ToString()) return true;
            if (s == null || s.Length != 32) return false;
            foreach (char c in s) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        /// <summary>A name from a usage report. A concealed one keeps a few digits, so the same person can be recognized in several tables.</summary>
        public static string Shown(string s)
        {
            return !IsConcealed(s) ? s : s == Guid.Empty.ToString() ? "Name hidden" : "Name hidden (" + s.Substring(0, 6) + ")";
        }

        public static string Size(long bytes)
        {
            double g = bytes / 1073741824.0;
            return g >= 1024 ? (g / 1024).ToString("0.0", CultureInfo.CurrentCulture) + " TB" : g >= 1 ? g.ToString("0.0", CultureInfo.CurrentCulture) + " GB"
                : (bytes / 1048576.0).ToString("0", CultureInfo.CurrentCulture) + " MB";
        }

        public static int Percent(long used, long quota) { return quota <= 0 ? 0 : (int)Math.Min(999, 100.0 * used / quota); }

        public static bool ServiceOk(string status)
        {
            return status == "serviceOperational" || status == "serviceRestored" || status == "falsePositive" || status == "postIncidentReviewPublished" || status == "resolved";
        }

        /// <summary>"serviceDegradation" to "Service degradation".</summary>
        public static string Words(string camel)
        {
            if (string.IsNullOrEmpty(camel)) return "-";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (char c in camel) { if (char.IsUpper(c) && sb.Length > 0) sb.Append(' ').Append(char.ToLowerInvariant(c)); else sb.Append(c); }
            return char.ToUpperInvariant(sb[0]) + sb.ToString(1, sb.Length - 1);
        }

        /// <summary>Microsoft's fix steps come as HTML; this keeps the text and the line breaks.</summary>
        public static string FromHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            string s = System.Text.RegularExpressions.Regex.Replace(html, @"\s+", " ");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"<\s*li[^>]*>", "\n- ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"<\s*(br|/p|/div|/ol|/ul|/h\d)[^>]*>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]+>", "");
            s = System.Net.WebUtility.HtmlDecode(s).Replace('\u00A0', ' ');
            s = System.Text.RegularExpressions.Regex.Replace(s, @" *\n *", "\n");
            return System.Text.RegularExpressions.Regex.Replace(s, @"\n{2,}", "\n").Trim();
        }
    }

    /// <summary>Product names for the license codes Graph returns. A code that isn't listed is shown as it is.</summary>
    public static class SkuNames
    {
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "SPE_E3", "Microsoft 365 E3" }, { "SPE_E5", "Microsoft 365 E5" }, { "SPE_F1", "Microsoft 365 F3" },
            { "SPB", "Microsoft 365 Business Premium" }, { "O365_BUSINESS_PREMIUM", "Microsoft 365 Business Standard" },
            { "O365_BUSINESS_ESSENTIALS", "Microsoft 365 Business Basic" }, { "O365_BUSINESS", "Microsoft 365 Apps for business" },
            { "OFFICESUBSCRIPTION", "Microsoft 365 Apps for enterprise" }, { "STANDARDPACK", "Office 365 E1" },
            { "ENTERPRISEPACK", "Office 365 E3" }, { "ENTERPRISEPREMIUM", "Office 365 E5" }, { "DESKLESSPACK", "Office 365 F3" },
            { "DEVELOPERPACK_E5", "Microsoft 365 E5 Developer" }, { "EXCHANGESTANDARD", "Exchange Online (Plan 1)" },
            { "EXCHANGEENTERPRISE", "Exchange Online (Plan 2)" }, { "AAD_PREMIUM", "Microsoft Entra ID P1" }, { "AAD_PREMIUM_P2", "Microsoft Entra ID P2" },
            { "EMS", "Enterprise Mobility + Security E3" }, { "EMSPREMIUM", "Enterprise Mobility + Security E5" }, { "INTUNE_A", "Microsoft Intune Plan 1" },
            { "FLOW_FREE", "Power Automate Free" }, { "POWER_BI_STANDARD", "Power BI (free)" }, { "POWER_BI_PRO", "Power BI Pro" },
            { "VISIOCLIENT", "Visio Plan 2" }, { "PROJECTPROFESSIONAL", "Project Plan 3" }, { "MCOEV", "Teams Phone Standard" },
            { "Microsoft_365_Copilot", "Microsoft 365 Copilot" }
        };
        public static string Of(string part) { string n; return part != null && Names.TryGetValue(part, out n) ? n : part; }
    }
}
