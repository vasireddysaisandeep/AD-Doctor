// Compliance: maps the Health checks to the controls of common security frameworks and regulations,
// and works out a pass / fail / not assessed status for each control from one Health run.
//
// This is an evidence view for the Active Directory, DNS and DHCP part of each control. It is not a
// certification or an audit opinion: most controls also need policies, processes and evidence from
// systems AD Doctor never reads, and the page says so.
using System;
using System.Collections.Generic;
using System.Linq;
using ADDoctor.DomainAudit;

namespace ADDoctor.Compliance
{
    public enum ControlStatus { Fail, Pass, NotAssessed }

    /// <summary>One Health check, by the Id its findings carry.</summary>
    public class CheckDef
    {
        public string Id, Name, Area;
        public CheckDef(string id, string area, string name) { Id = id; Area = area; Name = name; }
    }

    /// <summary>One control, requirement or clause of a framework, and the checks that give evidence for it.</summary>
    public class Control
    {
        public string Id, Title, Summary;
        public string Note;              // shown with the control: limits of the mapping, or why nothing here can be checked
        public string[] Checks;
    }

    public class Framework
    {
        public string Key, Name, Edition, Basis, Caveat;
        public List<Control> Controls = new List<Control>();
    }

    public class CheckOutcome
    {
        public CheckDef Check;
        public ControlStatus Status;
        public List<DomainAudit.Finding> Findings = new List<DomainAudit.Finding>();
        public string Reason;            // why it was not assessed
    }

    public class ControlResult
    {
        public Control Control;
        public ControlStatus Status;
        public List<CheckOutcome> Checks = new List<CheckOutcome>();
        /// <summary>Passed, but some of its checks could not run.</summary>
        public bool Partial;
        public List<DomainAudit.Finding> Findings
        {
            get
            {
                List<DomainAudit.Finding> all = new List<DomainAudit.Finding>();
                foreach (CheckOutcome c in Checks) foreach (DomainAudit.Finding f in c.Findings) if (!all.Contains(f)) all.Add(f);
                return all;
            }
        }
    }

    public class FrameworkResult
    {
        public Framework Framework;
        public List<ControlResult> Controls = new List<ControlResult>();
        public int Count(ControlStatus s) { return Controls.Count(c => c.Status == s); }
    }

    public static class ComplianceEngine
    {
        // ================================================================== checks

        static readonly List<CheckDef> catalog = new List<CheckDef>
        {
            new CheckDef("DC-SINGLE", "Domain controllers", "At least two domain controllers"),
            new CheckDef("DC-UNREACHABLE", "Domain controllers", "Every domain controller answers"),
            new CheckDef("DC-SERVICES", "Domain controllers", "Core DC services running (NTDS, DNS, Netlogon, KDC, W32Time, DFSR)"),
            new CheckDef("DC-OS", "Domain controllers", "Domain controllers on a supported OS"),
            new CheckDef("DC-BACKUP-NONE", "Domain controllers", "System-state backup recorded"),
            new CheckDef("DC-BACKUP-OLD", "Domain controllers", "Recent system-state backup"),
            new CheckDef("DC-SPOOLER", "Domain controllers", "Print Spooler off on domain controllers"),
            new CheckDef("REPL-FAIL", "Replication", "No failing replication links"),
            new CheckDef("REPL-LAG", "Replication", "Every link replicated in the last 24 hours"),
            new CheckDef("PRIV-DA-SIZE", "Privileged access", "Small Domain Admins group"),
            new CheckDef("PRIV-KERBEROAST", "Privileged access", "No Kerberoastable privileged accounts"),
            new CheckDef("PRIV-PWD-NEVER-EXPIRES", "Privileged access", "Admin passwords expire"),
            new CheckDef("PRIV-SCHEMA-ADMINS", "Privileged access", "Schema Admins empty"),
            new CheckDef("PRIV-KRBTGT", "Privileged access", "krbtgt password rotated"),
            new CheckDef("USR-STALE", "User accounts", "No stale enabled user accounts"),
            new CheckDef("USR-PWD-NOTREQD", "User accounts", "Every account requires a password"),
            new CheckDef("USR-REVERSIBLE", "User accounts", "No passwords stored with reversible encryption"),
            new CheckDef("USR-ASREP", "User accounts", "Kerberos pre-authentication required"),
            new CheckDef("USR-SPN", "User accounts", "User accounts with SPNs reviewed"),
            new CheckDef("USR-PWD-NEVER-EXPIRES", "User accounts", "User passwords expire"),
            new CheckDef("USR-SIDHISTORY", "User accounts", "No leftover SID history"),
            new CheckDef("CMP-UNSUPPORTED-OS", "Computer accounts", "Computers on a supported OS"),
            new CheckDef("CMP-UNCONSTRAINED", "Computer accounts", "No unconstrained delegation outside DCs"),
            new CheckDef("CMP-STALE", "Computer accounts", "No stale computer accounts"),
            new CheckDef("CMP-MAQ", "Computer accounts", "Users cannot join computers (machine account quota 0)"),
            new CheckDef("GPO-CPASSWORD", "Group Policy", "No GPP passwords in SYSVOL"),
            new CheckDef("GPO-SYSVOL", "Group Policy", "SYSVOL reachable on every DC"),
            new CheckDef("GPO-FRS", "Group Policy", "SYSVOL replicated with DFSR, not FRS"),
            new CheckDef("GPO-UNLINKED", "Group Policy", "No unlinked GPOs"),
            new CheckDef("GPO-EMPTY", "Group Policy", "No empty GPOs"),
            new CheckDef("SEC-LDAP-SIGNING", "Security settings", "LDAP signing required"),
            new CheckDef("SEC-LDAP-CBT", "Security settings", "LDAPS channel binding enforced"),
            new CheckDef("SEC-SMB1", "Security settings", "SMBv1 off on domain controllers"),
            new CheckDef("SEC-PWD-LENGTH", "Security settings", "Minimum password length 12 or more"),
            new CheckDef("SEC-PWD-COMPLEXITY", "Security settings", "Password complexity on"),
            new CheckDef("SEC-LOCKOUT", "Security settings", "Account lockout policy set"),
            new CheckDef("SEC-POLICY-REVERSIBLE", "Security settings", "Domain policy does not store passwords reversibly"),
            new CheckDef("SEC-LAPS", "Security settings", "LAPS manages local admin passwords"),
            new CheckDef("SEC-FGPP", "Security settings", "Stronger password policy for privileged accounts (FGPP)"),
            new CheckDef("SEC-RECYCLE-BIN", "Security settings", "AD Recycle Bin on"),
            new CheckDef("SEC-FUNCTIONAL-LEVEL", "Security settings", "Current forest functional level"),
            new CheckDef("SITE-NO-SUBNETS", "Sites", "Every site has subnets"),
            new CheckDef("SITE-NO-DC", "Sites", "Sites with clients have a DC"),
            new CheckDef("TRUST-SID-FILTER", "Trusts", "SID filtering on external trusts"),
            new CheckDef("TRUST-SELECTIVE-AUTH", "Trusts", "Selective authentication on two-way external trusts"),
            new CheckDef("DNS-DC-LOCATOR", "DNS", "DC locator (SRV) records present"),
            new CheckDef("DNS-DC-HOST", "DNS", "DCs have host (A) records"),
            new CheckDef("DNS-NONSECURE-UPDATES", "DNS", "Zones accept secure dynamic updates only"),
            new CheckDef("DNS-ZONE-TRANSFER", "DNS", "Zone transfers restricted"),
            new CheckDef("DNS-FILE-ZONES", "DNS", "Primary zones stored in AD"),
            new CheckDef("DNS-SCAVENGING", "DNS", "Stale record scavenging on"),
            new CheckDef("DNS-AGING", "DNS", "Aging on dynamic zones"),
            new CheckDef("DNS-STALE-RECORDS", "DNS", "No stale A records"),
            new CheckDef("DNS-FORWARDERS-DIFFER", "DNS", "Same forwarders on every DNS server"),
            new CheckDef("DNS-SINGLE-FORWARDER", "DNS", "Forwarder fallback available"),
            new CheckDef("DNS-NO-REVERSE", "DNS", "Reverse lookup zones exist"),
            new CheckDef("DNS-ZONE-DOWN", "DNS", "No paused or shut-down zones"),
            new CheckDef("DHCP-UNREACHABLE", "DHCP", "Authorized DHCP servers answer"),
            new CheckDef("DHCP-SCOPE-FULL", "DHCP", "No scope at 95% or more"),
            new CheckDef("DHCP-SCOPE-HIGH", "DHCP", "No scope over 80%"),
            new CheckDef("DHCP-FAILOVER-STATE", "DHCP", "Failover relationships in Normal state"),
            new CheckDef("DHCP-SINGLE-SERVER", "DHCP", "More than one DHCP server"),
            new CheckDef("DHCP-NO-FAILOVER", "DHCP", "Scopes covered by failover"),
            new CheckDef("DHCP-NO-ROUTER", "DHCP", "Scopes hand out a default gateway"),
            new CheckDef("DHCP-DNS-NOT-DC", "DHCP", "Scopes hand out AD DNS servers"),
            new CheckDef("DHCP-NO-DNS", "DHCP", "Scopes hand out DNS servers"),
            new CheckDef("DHCP-ON-DC", "DHCP", "DHCP on a DC uses dedicated DNS update credentials"),
            new CheckDef("DHCP-INACTIVE-SCOPES", "DHCP", "No leftover inactive scopes"),

            // Framework thresholds, measured against the same collected data
            new CheckDef("PCI-PWD-12", "Framework threshold", "Default policy: 12+ characters with letters and numbers (PCI DSS 8.3.6)"),
            new CheckDef("PCI-LOCKOUT-10", "Framework threshold", "Lockout after no more than 10 attempts (PCI DSS 8.3.4)"),
            new CheckDef("PCI-HISTORY-4", "Framework threshold", "Last 4 passwords cannot be reused (PCI DSS 8.3.7)"),
            new CheckDef("PCI-MAXAGE-90", "Framework threshold", "Passwords changed at least every 90 days (PCI DSS 8.3.9)"),
            new CheckDef("PCI-STALE-90", "Framework threshold", "Accounts idle for 90 days disabled (PCI DSS 8.2.6)"),
            new CheckDef("CERTIN-PWD", "Framework threshold", "Default policy: 8+ characters, complexity, expiry and history (CERT-In RPP.1)"),
            new CheckDef("CERTIN-LOCKOUT-5", "Framework threshold", "Lockout after 3 to 5 attempts (CERT-In RPP.2)")
        };

        static readonly Dictionary<string, CheckDef> checks = catalog.ToDictionary(c => c.Id);

        public static CheckDef Check(string id) { CheckDef c; return checks.TryGetValue(id, out c) ? c : new CheckDef(id, "", id); }

        // ================================================================== evaluation

        public static List<FrameworkResult> Evaluate(AuditResult r)
        {
            Dictionary<string, CheckOutcome> outcomes = new Dictionary<string, CheckOutcome>();
            Func<string, CheckOutcome> outcome = id =>
            {
                CheckOutcome o;
                if (!outcomes.TryGetValue(id, out o)) { o = Outcome(id, r); outcomes[id] = o; }
                return o;
            };

            List<FrameworkResult> list = new List<FrameworkResult>();
            foreach (Framework fw in Frameworks.All)
            {
                FrameworkResult fr = new FrameworkResult { Framework = fw };
                foreach (Control c in fw.Controls)
                {
                    ControlResult cr = new ControlResult { Control = c };
                    foreach (string id in c.Checks) cr.Checks.Add(outcome(id));
                    if (cr.Checks.Any(x => x.Status == ControlStatus.Fail)) cr.Status = ControlStatus.Fail;
                    else if (cr.Checks.Any(x => x.Status == ControlStatus.Pass))
                    {
                        cr.Status = ControlStatus.Pass;
                        cr.Partial = cr.Checks.Any(x => x.Status == ControlStatus.NotAssessed);
                    }
                    else cr.Status = ControlStatus.NotAssessed;
                    fr.Controls.Add(cr);
                }
                list.Add(fr);
            }
            return list;
        }

        static CheckOutcome Outcome(string id, AuditResult r)
        {
            CheckOutcome o = new CheckOutcome { Check = Check(id) };
            if (id.StartsWith("PCI-", StringComparison.Ordinal) || id.StartsWith("CERTIN-", StringComparison.Ordinal))
            {
                Threshold(o, id, r);
                return o;
            }
            o.Reason = NotRunReason(id, r);
            if (o.Reason != null) { o.Status = ControlStatus.NotAssessed; return o; }
            foreach (DomainAudit.Finding f in r.Findings) if (f.Id == id) o.Findings.Add(f);
            o.Status = o.Findings.Count > 0 ? ControlStatus.Fail : ControlStatus.Pass;
            return o;
        }

        /// <summary>Why a check could not run in this Health run, or null if it ran. A check that could not run is never a pass.</summary>
        static string NotRunReason(string id, AuditResult r)
        {
            AuditData d = r.Data;
            Func<string, bool> failed = prefix => d.Errors.Any(e => e.Check != null && e.Check.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            const string seeNotCollected = " See Not collected for the reason.";

            if (id.StartsWith("DNS-", StringComparison.Ordinal))
            {
                DnsData dns = r.Dns;
                if (dns == null) return "DNS was not read in this run.";
                switch (id)
                {
                    case "DNS-DC-LOCATOR":
                    case "DNS-DC-HOST":
                        return dns.DcChecks.Count > 0 ? null : "The DC records could not be read." + seeNotCollected;
                    case "DNS-SCAVENGING":
                    case "DNS-FORWARDERS-DIFFER":
                    case "DNS-SINGLE-FORWARDER":
                        return dns.Servers.Any(s => s.Reachable) ? null : "No DNS server could be read (needs DnsAdmins and WMI access)." + seeNotCollected;
                    default:
                        return dns.Zones.Count > 0 ? null : "The DNS zones could not be read (needs DnsAdmins and WMI access)." + seeNotCollected;
                }
            }
            if (id.StartsWith("DHCP-", StringComparison.Ordinal))
            {
                DhcpData dhcp = r.Dhcp;
                if (dhcp == null) return "DHCP was not read in this run.";
                if (id == "DHCP-UNREACHABLE")
                    return failed("Authorized DHCP servers") ? "The list of authorized DHCP servers could not be read." + seeNotCollected : null;
                if (dhcp.Servers.Count == 0) return "No DHCP server is authorized in Active Directory.";
                return dhcp.Servers.Any(s => s.Reachable) ? null : "No DHCP server could be read (needs DHCP Users rights)." + seeNotCollected;
            }

            switch (id)
            {
                case "DC-SINGLE":
                case "DC-UNREACHABLE":
                case "DC-OS":
                    return d.DCs.Count > 0 ? null : "The domain controller list could not be read." + seeNotCollected;
                case "DC-SERVICES":
                case "DC-SPOOLER":
                case "SEC-SMB1":
                    return d.DCs.Any(x => x.RemoteCollected) ? null :
                        "No domain controller could be read over WMI. These checks need administrator rights on the DCs." + seeNotCollected;
                case "DC-BACKUP-NONE":
                case "DC-BACKUP-OLD":
                    return d.DCs.Any(x => x.BackupCollected) ? null : "No backup date could be read from any domain controller." + seeNotCollected;
                case "SEC-LDAP-SIGNING":
                case "SEC-LDAP-CBT":
                    return d.DCs.Any(x => x.RemoteCollected && x.LdapCollected) ? null :
                        "The LDAP settings of the domain controllers could not be read. This needs administrator rights on the DCs." + seeNotCollected;
                case "REPL-FAIL":
                case "REPL-LAG":
                    return d.Replication.Count > 0 || !failed("Replication on") ? null : "Replication status could not be read." + seeNotCollected;
                case "PRIV-DA-SIZE":
                case "PRIV-PWD-NEVER-EXPIRES":
                case "PRIV-SCHEMA-ADMINS":
                    return failed("Group ") ? "Some privileged groups could not be read." + seeNotCollected : null;
                case "PRIV-KRBTGT":
                    return failed("krbtgt account") || !d.Privileged.KrbtgtPwdLastSet.HasValue ? "The krbtgt account could not be read." + seeNotCollected : null;
                case "PRIV-KERBEROAST":
                case "USR-STALE":
                case "USR-PWD-NOTREQD":
                case "USR-REVERSIBLE":
                case "USR-ASREP":
                case "USR-SPN":
                case "USR-PWD-NEVER-EXPIRES":
                case "USR-SIDHISTORY":
                    return failed("User accounts") ? "User accounts could not be read." + seeNotCollected : null;
                case "CMP-UNSUPPORTED-OS":
                case "CMP-UNCONSTRAINED":
                case "CMP-STALE":
                    return failed("Computer accounts") ? "Computer accounts could not be read." + seeNotCollected : null;
                case "GPO-SYSVOL":
                    if (d.GPO == null) return "Group Policy could not be read." + seeNotCollected;
                    return d.GPO.SysvolMissing.Count == 0 && d.GPO.SysvolNotTested > 0 ? "SYSVOL could not be checked on every DC." + seeNotCollected : null;
                case "GPO-CPASSWORD":
                case "GPO-FRS":
                case "GPO-UNLINKED":
                case "GPO-EMPTY":
                    return d.GPO == null ? "Group Policy could not be read." + seeNotCollected : null;
                case "SEC-LAPS":
                    return failed("LAPS schema") || failed("Computer accounts") ? "LAPS could not be read." + seeNotCollected : null;
                case "SEC-FGPP":
                    return failed("Fine-grained password policies") ? "Fine-grained password policies could not be read." + seeNotCollected : null;
                case "SEC-RECYCLE-BIN":
                    return d.Domain.RecycleBin.HasValue ? null : "The Recycle Bin state could not be read.";
                case "SEC-FUNCTIONAL-LEVEL":
                    return d.Domain.ForestMode != null ? null : "The forest functional level could not be read.";
                case "SITE-NO-SUBNETS":
                case "SITE-NO-DC":
                    return failed("Sites") ? "Sites could not be read." + seeNotCollected : null;
                case "TRUST-SID-FILTER":
                case "TRUST-SELECTIVE-AUTH":
                    return failed("Trusts") ? "Trusts could not be read." + seeNotCollected : null;
                default:
                    return null;   // read with the domain itself: password policy, machine account quota
            }
        }

        // ------------------------------------------------------------------ framework thresholds

        static void Threshold(CheckOutcome o, string id, AuditResult r)
        {
            PasswordPolicyInfo p = r.Data.Security.PasswordPolicy;
            const string fgpp = " Only the default domain policy is compared; fine-grained password policies can be stricter or weaker for the accounts they apply to.";
            DomainAudit.Finding f = null;
            switch (id)
            {
                case "PCI-PWD-12":
                    if (p.MinLength < 12 || !p.Complexity)
                        f = Make("Medium", "Default password policy is below PCI DSS 8.3.6",
                            "Minimum length is " + p.MinLength + " and complexity is " + (p.Complexity ? "on" : "off") +
                            ". PCI DSS v4 asks for at least 12 characters (8 only where the system cannot do 12) containing both letters and numbers." + fgpp,
                            "Raise the minimum password length to 12 or more and keep complexity on, or apply an FGPP with these settings to every in-scope account.");
                    break;
                case "PCI-LOCKOUT-10":
                    if (p.LockoutThreshold == 0 || p.LockoutThreshold > 10)
                        f = Make("Medium", "Account lockout does not meet PCI DSS 8.3.4",
                            (p.LockoutThreshold == 0 ? "There is no lockout threshold." : "Accounts lock after " + p.LockoutThreshold + " failed attempts.") +
                            " PCI DSS v4 asks for a lockout after no more than 10 attempts, for at least 30 minutes or until an administrator unlocks the account. The lockout duration is not read." + fgpp,
                            "Set the account lockout threshold to 10 or fewer and the lockout duration to 30 minutes or more.");
                    break;
                case "PCI-HISTORY-4":
                    if (p.History < 4)
                        f = Make("Low", "Password history is below PCI DSS 8.3.7",
                            "The domain remembers " + p.History + " previous password(s). PCI DSS v4 asks that a new password differs from the last four." + fgpp,
                            "Set Enforce password history to 4 or more (24 is the Windows maximum and a common baseline).");
                    break;
                case "PCI-MAXAGE-90":
                    if (p.MaxAgeDays == 0 || p.MaxAgeDays > 90)
                        f = Make("Low", "Passwords are not changed every 90 days (PCI DSS 8.3.9)",
                            (p.MaxAgeDays == 0 ? "Passwords never expire under the default policy." : "Maximum password age is " + p.MaxAgeDays + " days.") +
                            " PCI DSS 8.3.9 applies only where a password is the only authentication factor; it does not apply if MFA is used or account access is analysed dynamically. " +
                            "AD Doctor cannot see whether MFA is in place, so check this against your environment." + fgpp,
                            "If passwords are the only factor for in-scope accounts, set the maximum password age to 90 days or less; otherwise record the MFA or dynamic analysis that replaces it.");
                    break;
                case "PCI-STALE-90":
                    foreach (DomainAudit.Finding x in r.Findings) if (x.Id == "USR-STALE") o.Findings.Add(x);
                    if (o.Findings.Count > 0) { o.Status = ControlStatus.Fail; return; }
                    string why = NotRunReason("USR-STALE", r);
                    if (why == null && r.Options.StaleUserDays > 90)
                        why = "The stale-account check looked for accounts idle more than " + r.Options.StaleUserDays +
                              " days and found none. PCI DSS 8.2.6 asks for 90 days, so accounts idle between 90 and " + r.Options.StaleUserDays + " days were not looked for.";
                    o.Reason = why;
                    o.Status = why == null ? ControlStatus.Pass : ControlStatus.NotAssessed;
                    return;
                case "CERTIN-PWD":
                    {
                        List<string> gaps = new List<string>();
                        if (p.MinLength < 8) gaps.Add("minimum length is " + p.MinLength + " (8 to 12 asked)");
                        if (!p.Complexity) gaps.Add("complexity is off");
                        if (p.MaxAgeDays == 0) gaps.Add("passwords never expire");
                        if (p.History == 0) gaps.Add("old passwords can be reused");
                        if (gaps.Count > 0)
                            f = Make("Medium", "Default password policy is below CERT-In RPP.1",
                                "In the default domain policy, " + string.Join(", ", gaps.ToArray()) +
                                ". CERT-In's elemental controls ask for strong passwords of 8 to 12 characters with mixed case, numbers and special characters, an expiry interval and no reuse." + fgpp,
                                "Set the minimum length to at least 8 (12 is better), keep complexity on, set a maximum password age and enforce password history.");
                        break;
                    }
                case "CERTIN-LOCKOUT-5":
                    if (p.LockoutThreshold == 0 || p.LockoutThreshold > 5)
                        f = Make("Medium", "Account lockout does not meet CERT-In RPP.2",
                            (p.LockoutThreshold == 0 ? "There is no lockout threshold." : "Accounts lock after " + p.LockoutThreshold + " failed attempts.") +
                            " CERT-In's elemental controls ask for a temporary lockout after 3 to 5 failed attempts." + fgpp,
                            "Set the account lockout threshold to 5 or fewer, with a lockout duration that suits your helpdesk.");
                    break;
            }
            if (f != null) o.Findings.Add(f);
            o.Status = f != null ? ControlStatus.Fail : ControlStatus.Pass;
        }

        static DomainAudit.Finding Make(string sev, string title, string detail, string rec)
        {
            return new DomainAudit.Finding { Id = "THRESHOLD", Severity = sev, Category = "Security Settings", Title = title, Detail = detail, Recommendation = rec };
        }
    }
}
