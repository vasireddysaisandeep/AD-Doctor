// Audit engine: data model and findings rules.
// Severity names are Critical, High, Medium and Low.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ADDoctor.DomainAudit
{
    // ------------------------------------------------------------------ model
    // Field names match the report template (and the PowerShell edition's JSON).
    public class AuditData
    {
        public MetaInfo Meta = new MetaInfo();
        public DomainInfo Domain = new DomainInfo();
        public List<DcInfo> DCs = new List<DcInfo>();
        public List<ReplLink> Replication = new List<ReplLink>();
        public PrivInfo Privileged = new PrivInfo();
        public UserInfo Users = new UserInfo();
        public ComputerInfo Computers = new ComputerInfo();
        public GpoInfo GPO;
        public SecurityInfo Security = new SecurityInfo();
        public List<SiteInfo> Sites = new List<SiteInfo>();
        public List<TrustInfo> Trusts = new List<TrustInfo>();
        public List<CollectError> Errors = new List<CollectError>();
    }
    public class MetaInfo { public string Domain, NetBIOS, Forest, Environment; public DateTime GeneratedOn; public string Collector; }
    public class FsmoInfo { public string PDC, RID, Infrastructure, Schema, Naming; }
    public class DomainInfo
    {
        public string Name, NetBIOS, ForestMode, DomainMode;
        public int DCCount, Users, EnabledUsers, Computers, EnabledComputers, MachineAccountQuota;
        public bool? RecycleBin;
        public FsmoInfo FSMO = new FsmoInfo();
    }
    public class DcInfo
    {
        public string Name, HostName, IP, Site, OS;
        public bool IsGC, ReadOnly, Reachable, RemoteCollected;
        // False when the lookup itself failed, so "no value" is not mistaken for "not configured" / "never backed up".
        public bool LdapCollected, BackupCollected;
        public Dictionary<string, string> Services = new Dictionary<string, string>();
        public int? LdapSigning, ChannelBinding;
        public bool? SMB1;
        public DateTime? LastBackup;
        public List<string> Roles = new List<string>();
    }
    public class ReplLink { public string Server, Partner, Partition; public DateTime? LastSuccess; public int ConsecutiveFailures, LastResult; }
    public class PrivMember { public string Sam; public bool Enabled; public DateTime? PwdLastSet; public bool PwdNeverExpires, HasSPN; public DateTime? LastLogon; }
    public class PrivGroup { public string Name; public int Count; public List<PrivMember> Members = new List<PrivMember>(); }
    public class AdminAccount { public string Sam; public bool Enabled; public DateTime? PwdLastSet, LastLogon; }
    public class PrivInfo { public List<PrivGroup> Groups = new List<PrivGroup>(); public DateTime? KrbtgtPwdLastSet; public AdminAccount Administrator = new AdminAccount(); }
    public class StaleUser { public string Sam; public DateTime? LastLogon; }
    public class SpnUser { public string Sam, SPN; public bool Privileged; }
    public class UserInfo
    {
        public int Total, Enabled;
        public List<StaleUser> Stale = new List<StaleUser>();
        public List<string> PwdNeverExpires = new List<string>(), PwdNotRequired = new List<string>(),
            ReversibleEncryption = new List<string>(), AsRepRoastable = new List<string>();
        public List<SpnUser> Kerberoastable = new List<SpnUser>();
        public List<string> SIDHistory = new List<string>();
    }
    public class StaleComputer { public string Name; public DateTime? LastLogon; public string OS; }
    public class NamedOS { public string Name, OS; }
    public class OsCount { public string OS; public int Count; }
    public class ComputerInfo
    {
        public int Total, Enabled;
        public List<StaleComputer> Stale = new List<StaleComputer>();
        public List<NamedOS> Unsupported = new List<NamedOS>();
        public List<string> UnconstrainedDelegation = new List<string>();
        public List<OsCount> OSBreakdown = new List<OsCount>();
    }
    public class GpoRef { public string Name; public DateTime? Modified; }
    public class PathRef { public string Path; }
    public class GpoInfo
    {
        public int Total, Linked;
        public List<GpoRef> Unlinked = new List<GpoRef>(), Empty = new List<GpoRef>(), Disabled = new List<GpoRef>();
        public List<PathRef> CPassword = new List<PathRef>();
        public bool SysvolOk;
        public bool? SysvolDFSR;
    }
    public class PasswordPolicyInfo { public int MinLength, MaxAgeDays, History; public bool Complexity; public int LockoutThreshold; public bool ReversibleEncryption; }
    public class SecurityInfo
    {
        public PasswordPolicyInfo PasswordPolicy = new PasswordPolicyInfo();
        public int FGPPCount; public bool LapsWindows, LapsLegacy; public int LapsCovered, LapsEligible;
    }
    public class SiteInfo { public string Name; public int Subnets, DCs; }
    public class TrustInfo { public string Name, Direction, Type; public bool ForestTransitive, IntraForest, SIDFiltering, SelectiveAuth; }
    public class CollectError { public string Check, Error; }

    public class Finding
    {
        public string Severity, Category, Title, Detail, Recommendation;
        public List<string> Affected = new List<string>();
    }
    public class PreviousRun { public int Total; public DateTime? GeneratedOn; }

    public class AuditOptions
    {
        public string Server;
        // Optional. When set, every connection (LDAP, WMI, SYSVOL) uses these instead of the logged-on user,
        // so the audit can run from a PC that is not joined to the domain. Never written to the report or snapshot.
        public string Username, Password;
        public int StaleUserDays = 180, StaleComputerDays = 90, KrbtgtMaxAgeDays = 180, BackupMaxAgeDays = 7;
    }

    // ------------------------------------------------------------------ findings
    public static class Analyzer
    {
        static readonly Dictionary<string, int> Order = new Dictionary<string, int> { { "Critical", 0 }, { "High", 1 }, { "Medium", 2 }, { "Low", 3 } };

        public static List<Finding> Analyze(AuditData R, AuditOptions o)
        {
            var F = new List<Finding>();
            DateTime now = R.Meta.GeneratedOn;
            Func<DateTime?, int?> daysSince = d => d.HasValue ? (int?)(int)(now - d.Value).TotalDays : null;
            Action<string, string, string, string, string, IEnumerable<string>> add = (sev, cat, title, detail, rec, aff) =>
                F.Add(new Finding { Severity = sev, Category = cat, Title = title, Detail = detail, Recommendation = rec,
                    Affected = (aff ?? new string[0]).Where(x => !string.IsNullOrEmpty(x)).Take(50).ToList() });
            var none = new string[0];

            // --- Domain controllers
            if (R.Domain.DCCount < 2)
                add("High", "Domain Controllers", "Only one domain controller", "The domain has a single DC, so any failure stops authentication and risks losing the directory.", "Promote at least one additional writable DC, ideally in a separate failure domain.", none);
            foreach (var dc in R.DCs)
            {
                if (!dc.Reachable)
                {
                    add("Critical", "Domain Controllers", dc.Name + " is unreachable", "The domain controller did not answer on ICMP or LDAP (389) from the PC running the check.", "Confirm the DC is online and responding; if it was decommissioned, perform metadata cleanup.", new[] { dc.Name });
                    continue;
                }
                if (dc.RemoteCollected)
                {
                    var down = dc.Services.Where(kv => kv.Key != "Spooler" && kv.Value != "Running" && kv.Value != "NotInstalled").Select(kv => kv.Key).ToList();
                    if (down.Count > 0)
                        add("High", "Domain Controllers", "Core services not running on " + dc.Name, "Not running: " + string.Join(", ", down), "Start the services and review the System / Directory Service event logs for the cause.", new[] { dc.Name });
                }
                if (dc.OS != null && Regex.IsMatch(dc.OS, "2003|2008|2012"))
                    add("High", "Domain Controllers", dc.Name + " runs an unsupported OS", dc.OS + " no longer receives security updates.", "Build a new DC on a supported Windows Server version and demote this one.", new[] { dc.Name });
                // A failed lookup is listed under "Checks not collected", not reported as a missing backup.
                if (dc.BackupCollected && !dc.LastBackup.HasValue)
                    add("Critical", "Domain Controllers", "No AD backup recorded on " + dc.Name, "No system-state backup timestamp was found for the domain partition.", "Configure daily system-state backups of at least two DCs and test restores.", new[] { dc.Name });
                else if (daysSince(dc.LastBackup) > o.BackupMaxAgeDays)
                    add("High", "Domain Controllers", "AD backup older than " + o.BackupMaxAgeDays + " days on " + dc.Name, "Last backup was " + daysSince(dc.LastBackup) + " days ago.", "Fix the backup job so system state is captured at least daily.", new[] { dc.Name });
            }
            var spool = R.DCs.Where(d => d.RemoteCollected && Get(d.Services, "Spooler") == "Running").Select(d => d.Name).ToList();
            if (spool.Count > 0)
                add("High", "Domain Controllers", "Print Spooler running on domain controllers", "The spooler on DCs enables coercion attacks (PrinterBug) and PrintNightmare-style exploits.", "Disable the Print Spooler service on all DCs via GPO.", spool);

            // --- Replication
            var fail = R.Replication.Where(r => r.ConsecutiveFailures > 0).ToList();
            if (fail.Count > 0)
                add("Critical", "Replication", "Replication failures detected", fail.Count + " replication link(s) are failing.", "Run repadmin /showrepl and dcdiag /test:replications to find the cause (DNS, firewall, tombstone).", fail.Select(r => r.Server + " <- " + r.Partner));
            var lag = R.Replication.Where(r => r.LastSuccess.HasValue && (now - r.LastSuccess.Value).TotalHours > 24).ToList();
            if (lag.Count > 0)
                add("High", "Replication", "Replication not successful in over 24 hours", lag.Count + " link(s) have not replicated in the last day.", "Investigate the affected partners and site link schedules.", lag.Select(r => r.Server + " <- " + r.Partner));

            // --- Privileged access
            var da = R.Privileged.Groups.FirstOrDefault(g => g.Name == "Domain Admins");
            if (da != null && da.Count > 5)
                add("Medium", "Privileged Access", "Domain Admins has " + da.Count + " members", "A large Domain Admins group widens the attack surface.", "Reduce to a small set of named admin accounts; delegate everything else.", da.Members.Select(m => m.Sam));
            var privKerb = R.Users.Kerberoastable.Where(k => k.Privileged).ToList();
            if (privKerb.Count > 0)
                add("High", "Privileged Access", privKerb.Count + " Kerberoastable privileged account(s)", "Privileged accounts with an SPN can have their password cracked offline by any domain user.", "Remove the account from privileged groups, use a gMSA, or set a 25+ character password with AES-only encryption.", privKerb.Select(k => k.Sam));
            var privNever = R.Privileged.Groups.SelectMany(g => g.Members).Where(m => m.Enabled && m.PwdNeverExpires).Select(m => m.Sam).Distinct().ToList();
            if (privNever.Count > 0)
                add("Medium", "Privileged Access", "Privileged accounts with non-expiring passwords", privNever.Count + " admin account(s) never have to change password.", "Remove PasswordNeverExpires from admin accounts or move service accounts to gMSA.", privNever);
            var sa = R.Privileged.Groups.FirstOrDefault(g => g.Name == "Schema Admins");
            if (sa != null && sa.Count > 0)
                add("Low", "Privileged Access", "Schema Admins is not empty", "Schema Admins should only be populated during a planned schema change.", "Remove all members and add them back only when needed.", sa.Members.Select(m => m.Sam));
            var kAge = daysSince(R.Privileged.KrbtgtPwdLastSet);
            if (kAge.HasValue && kAge > o.KrbtgtMaxAgeDays)
                add("High", "Privileged Access", "krbtgt password is " + kAge + " days old", "An old krbtgt key lets a past compromise keep forging Golden Tickets.", "Reset the krbtgt password twice (allowing replication between resets) and schedule it yearly.", new[] { "krbtgt" });

            // --- Users
            var U = R.Users;
            if (U.Stale.Count > 0)
                add("High", "User Accounts", U.Stale.Count + " stale user account(s) (inactive > " + o.StaleUserDays + " days)", "Enabled accounts nobody uses are easy targets for password spraying.", "Disable after confirming with owners, then delete after a retention period.", U.Stale.Select(s => s.Sam));
            if (U.PwdNotRequired.Count > 0)
                add("High", "User Accounts", "Accounts that do not require a password", "PASSWD_NOTREQD lets these accounts have an empty password.", "Clear the flag (Set-ADUser -PasswordNotRequired $false) and set strong passwords.", U.PwdNotRequired);
            if (U.ReversibleEncryption.Count > 0)
                add("High", "User Accounts", "Accounts storing passwords with reversible encryption", "These passwords can be recovered in clear text from the directory.", "Disable reversible encryption and force a password change.", U.ReversibleEncryption);
            if (U.AsRepRoastable.Count > 0)
                add("High", "User Accounts", "AS-REP roastable accounts", "Kerberos pre-authentication is disabled, so the password hash can be requested and cracked offline.", "Enable Kerberos pre-authentication on these accounts.", U.AsRepRoastable);
            var npk = U.Kerberoastable.Where(k => !k.Privileged).ToList();
            if (npk.Count > 0)
                add("Low", "User Accounts", npk.Count + " user account(s) with SPNs", "Service accounts with SPNs are Kerberoastable.", "Migrate to gMSA where possible or ensure long random passwords.", npk.Select(k => k.Sam));
            if (U.PwdNeverExpires.Count > 0)
                add("Low", "User Accounts", U.PwdNeverExpires.Count + " account(s) with password never expires", "Long-lived passwords increase exposure if leaked.", "Review each account; use gMSA for services.", U.PwdNeverExpires);
            if (U.SIDHistory.Count > 0)
                add("Medium", "User Accounts", "Accounts with SID History", "Leftover SID History from migrations can grant hidden privileges.", "Clean up SID History once migration is complete.", U.SIDHistory);

            // --- Computers
            var C = R.Computers;
            if (C.Unsupported.Count > 0)
                add("Medium", "Computer Accounts", C.Unsupported.Count + " computer(s) running unsupported OS", "These systems no longer receive security patches.", "Upgrade or isolate them; disable accounts for retired machines.", C.Unsupported.Select(u => u.Name + " (" + u.OS + ")"));
            if (C.UnconstrainedDelegation.Count > 0)
                add("High", "Computer Accounts", "Non-DC computers with unconstrained delegation", "Compromise of these hosts exposes TGTs of any user that connects.", "Switch to constrained or resource-based delegation.", C.UnconstrainedDelegation);
            if (C.Stale.Count > 0)
                add("Low", "Computer Accounts", C.Stale.Count + " stale computer account(s) (inactive > " + o.StaleComputerDays + " days)", "Old computer accounts clutter the directory and can be abused.", "Disable and move to a quarantine OU, then delete.", C.Stale.Select(s => s.Name));
            if (R.Domain.MachineAccountQuota > 0)
                add("Medium", "Computer Accounts", "ms-DS-MachineAccountQuota is " + R.Domain.MachineAccountQuota, "Any authenticated user can join computers to the domain, enabling RBCD-style attacks.", "Set the quota to 0 and delegate domain-join rights to a specific group.", none);

            // --- Group Policy
            var G = R.GPO;
            if (G != null)
            {
                if (G.CPassword.Count > 0)
                    add("Critical", "Group Policy", "GPP passwords (cpassword) found in SYSVOL", "Group Policy Preferences passwords can be decrypted by any domain user.", "Delete the preference items, then change every password that was stored.", G.CPassword.Select(x => x.Path));
                if (!G.SysvolOk)
                    add("High", "Group Policy", "SYSVOL not reachable on all DCs", "Clients may fail to apply Group Policy.", "Check DFSR replication state (dfsrdiag) and SYSVOL shares on each DC.", none);
                if (G.SysvolDFSR == false)
                    add("High", "Group Policy", "SYSVOL still replicated with FRS", "FRS is deprecated and unsupported on newer Windows Server.", "Migrate SYSVOL replication to DFSR (dfsrmig).", none);
                if (G.Unlinked.Count > 0)
                    add("Low", "Group Policy", G.Unlinked.Count + " unlinked GPO(s)", "Unlinked GPOs add clutter and can be linked by mistake.", "Back up and delete GPOs that are no longer needed.", G.Unlinked.Select(g => g.Name));
                if (G.Empty.Count > 0)
                    add("Low", "Group Policy", G.Empty.Count + " empty GPO(s)", "GPOs with no settings slow logon processing for nothing.", "Delete empty GPOs.", G.Empty.Select(g => g.Name));
            }

            // --- Security settings
            var noSign = R.DCs.Where(d => d.RemoteCollected && d.LdapCollected && (!d.LdapSigning.HasValue || d.LdapSigning < 2)).Select(d => d.Name).ToList();
            if (noSign.Count > 0)
                add("Critical", "Security Settings", "LDAP signing is not enforced", "Unsigned LDAP binds allow relay and man-in-the-middle attacks against DCs.", "Set \"Domain controller: LDAP server signing requirements\" to Require signing after checking event 2889 for clients still using unsigned binds.", noSign);
            var noCbt = R.DCs.Where(d => d.RemoteCollected && d.LdapCollected && (!d.ChannelBinding.HasValue || d.ChannelBinding < 2)).Select(d => d.Name).ToList();
            if (noCbt.Count > 0)
                add("Medium", "Security Settings", "LDAPS channel binding not enforced", "Without channel binding, LDAPS is still open to relay attacks.", "Set LdapEnforceChannelBinding to 2 (Always) once clients are compatible.", noCbt);
            var smb1 = R.DCs.Where(d => d.SMB1 == true).Select(d => d.Name).ToList();
            if (smb1.Count > 0)
                add("Critical", "Security Settings", "SMBv1 enabled on domain controllers", "SMBv1 is vulnerable to EternalBlue-class exploits.", "Disable SMBv1 (Set-SmbServerConfiguration -EnableSMB1Protocol $false).", smb1);
            var p = R.Security.PasswordPolicy;
            if (p.MinLength < 8)
                add("High", "Security Settings", "Minimum password length is " + p.MinLength, "Short passwords are easily guessed or cracked.", "Set a minimum of 12-14 characters; use FGPP for admins.", none);
            else if (p.MinLength < 12)
                add("Medium", "Security Settings", "Minimum password length is " + p.MinLength, "Current guidance recommends at least 12 characters.", "Raise the default policy to 12+ and use FGPP with 15+ for admins.", none);
            if (!p.Complexity)
                add("Medium", "Security Settings", "Password complexity disabled", "Simple passwords are allowed.", "Enable complexity or enforce long passphrases with a banned-password list.", none);
            if (p.LockoutThreshold == 0)
                add("Medium", "Security Settings", "No account lockout policy", "Unlimited guesses make password spraying easy.", "Set a lockout threshold (e.g. 10) with a 15-minute duration.", none);
            if (p.ReversibleEncryption)
                add("High", "Security Settings", "Domain policy stores passwords reversibly", "All passwords become recoverable.", "Disable reversible encryption in the Default Domain Policy.", none);
            var S = R.Security;
            if (!S.LapsWindows && !S.LapsLegacy)
                add("High", "Security Settings", "LAPS not deployed", "Shared local admin passwords allow lateral movement.", "Deploy Windows LAPS and back up passwords to AD.", none);
            else if (S.LapsEligible > 0)
            {
                int pct = (int)Math.Round(100.0 * S.LapsCovered / S.LapsEligible);
                if (pct < 90)
                    add("Medium", "Security Settings", "LAPS covers only " + pct + "% of computers", (S.LapsEligible - S.LapsCovered) + " computer(s) have no managed local admin password.", "Apply the LAPS GPO/Intune policy to all OUs with workstations and member servers.", none);
            }
            if (S.FGPPCount == 0)
                add("Low", "Security Settings", "No fine-grained password policies", "Admins and service accounts use the same policy as everyone else.", "Create an FGPP with stronger requirements for privileged accounts.", none);
            if (R.Domain.RecycleBin == false)
                add("Medium", "Security Settings", "AD Recycle Bin not enabled", "Deleted objects cannot be restored with attributes intact.", "Enable the AD Recycle Bin (Enable-ADOptionalFeature).", none);
            if (R.Domain.ForestMode != null && Regex.IsMatch(R.Domain.ForestMode, "2000|2003|2008|2012"))
                add("Low", "Security Settings", "Forest functional level is " + R.Domain.ForestMode, "Older functional levels block newer security features.", "Raise the functional level once all DCs run a supported OS.", none);

            // --- Sites
            var noSub = R.Sites.Where(s => s.Subnets == 0).Select(s => s.Name).ToList();
            if (noSub.Count > 0)
                add("Medium", "DNS & Sites", noSub.Count + " AD site(s) without subnets", "Clients cannot be mapped to these sites and may authenticate against distant DCs.", "Define the IP subnets for each site in AD Sites and Services.", noSub);
            var noDc = R.Sites.Where(s => s.DCs == 0 && s.Subnets > 0).Select(s => s.Name).ToList();
            if (noDc.Count > 0)
                add("Low", "DNS & Sites", "Site(s) without a domain controller", "Clients authenticate over the WAN.", "Confirm site coverage settings, or place a DC/RODC if latency matters.", noDc);

            // --- Trusts
            var noSid = R.Trusts.Where(t => !t.IntraForest && !t.SIDFiltering).Select(t => t.Name).ToList();
            if (noSid.Count > 0)
                add("High", "Trusts", "External trust without SID filtering", "A compromised trusted domain could inject privileged SIDs.", "Enable SID filtering (netdom trust /quarantine:yes).", noSid);
            var bi = R.Trusts.Where(t => !t.IntraForest && t.Direction == "BiDirectional" && !t.SelectiveAuth).Select(t => t.Name).ToList();
            if (bi.Count > 0)
                add("Low", "Trusts", "Two-way external trust without selective authentication", "All users in the trusted domain can authenticate here.", "Use selective authentication where full access is not required.", bi);

            return F.Select((f, i) => new { f, i }).OrderBy(x => Order[x.f.Severity]).ThenBy(x => x.f.Category, StringComparer.Ordinal).ThenBy(x => x.i).Select(x => x.f).ToList();
        }
        static string Get(Dictionary<string, string> d, string k) { string v; return d != null && d.TryGetValue(k, out v) ? v : null; }
    }
}
