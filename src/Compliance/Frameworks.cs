// The frameworks and regulations on the Compliance page, and which Health checks give evidence for each control.
// Control IDs follow the published texts named in each Edition. Only controls that Active Directory, DNS or DHCP
// can say something about are listed, plus a few closely related ones that AD Doctor cannot read, shown as
// "Not assessed" so the gap is visible instead of hidden.
using System.Collections.Generic;
using System.Linq;

namespace ADDoctor.Compliance
{
    public static class Frameworks
    {
        // ------------------------------------------------------------------ groups of checks used by many controls

        static readonly string[] AccountLifecycle = { "USR-STALE", "CMP-STALE" };
        static readonly string[] PasswordPolicy = { "SEC-PWD-LENGTH", "SEC-PWD-COMPLEXITY", "SEC-LOCKOUT", "SEC-FGPP" };
        static readonly string[] StoredSecrets = { "USR-REVERSIBLE", "SEC-POLICY-REVERSIBLE", "GPO-CPASSWORD" };
        static readonly string[] Kerberos = { "USR-ASREP", "USR-SPN", "PRIV-KERBEROAST", "PRIV-KRBTGT" };
        static readonly string[] Privileged = { "PRIV-DA-SIZE", "PRIV-SCHEMA-ADMINS", "PRIV-KERBEROAST", "PRIV-PWD-NEVER-EXPIRES", "PRIV-KRBTGT", "CMP-UNCONSTRAINED", "SEC-LAPS" };
        static readonly string[] LeastPrivilege = { "PRIV-DA-SIZE", "PRIV-SCHEMA-ADMINS", "CMP-UNCONSTRAINED", "USR-SIDHISTORY", "CMP-MAQ" };
        static readonly string[] InTransit = { "SEC-LDAP-SIGNING", "SEC-LDAP-CBT", "SEC-SMB1" };
        static readonly string[] Unsupported = { "DC-OS", "CMP-UNSUPPORTED-OS" };
        static readonly string[] AttackSurface = { "DC-SPOOLER", "SEC-SMB1", "GPO-FRS" };
        static readonly string[] Backup = { "DC-BACKUP-NONE", "DC-BACKUP-OLD", "SEC-RECYCLE-BIN" };
        static readonly string[] Resilience = { "DC-SINGLE", "DC-UNREACHABLE", "DC-SERVICES", "REPL-FAIL", "REPL-LAG", "GPO-SYSVOL",
            "DNS-DC-LOCATOR", "DNS-DC-HOST", "DNS-ZONE-DOWN", "DNS-SINGLE-FORWARDER",
            "DHCP-UNREACHABLE", "DHCP-SINGLE-SERVER", "DHCP-NO-FAILOVER", "DHCP-FAILOVER-STATE" };
        static readonly string[] Capacity = { "DHCP-SCOPE-FULL", "DHCP-SCOPE-HIGH" };
        static readonly string[] NetworkServices = { "DNS-NONSECURE-UPDATES", "DNS-ZONE-TRANSFER", "DHCP-ON-DC" };
        static readonly string[] Trusts = { "TRUST-SID-FILTER", "TRUST-SELECTIVE-AUTH" };
        static readonly string[] Hardening = { "SEC-LDAP-SIGNING", "SEC-LDAP-CBT", "SEC-SMB1", "DC-SPOOLER", "CMP-MAQ", "SEC-FUNCTIONAL-LEVEL",
            "DNS-NONSECURE-UPDATES", "DNS-ZONE-TRANSFER", "DHCP-ON-DC" };
        static readonly string[] Hygiene = { "GPO-SYSVOL", "GPO-UNLINKED", "GPO-EMPTY", "SITE-NO-SUBNETS", "SITE-NO-DC",
            "DNS-FILE-ZONES", "DNS-SCAVENGING", "DNS-AGING", "DNS-STALE-RECORDS", "DNS-FORWARDERS-DIFFER", "DNS-NO-REVERSE",
            "DHCP-NO-ROUTER", "DHCP-NO-DNS", "DHCP-DNS-NOT-DC", "DHCP-INACTIVE-SCOPES" };
        static readonly string[] Inventory = { "CMP-STALE", "CMP-UNSUPPORTED-OS", "DNS-STALE-RECORDS", "DHCP-INACTIVE-SCOPES" };

        const string NoLogs = "AD Doctor does not read audit policy, event log size or log retention, so this is not assessed here. The Activity page shows which events the domain controllers record and how far back their logs go.";
        const string NoTime = "AD Doctor checks that the Windows Time service runs on each DC, but not which time source the PDC emulator uses. Check it with w32tm /query /status on the PDC emulator.";
        const string NoMfa = "Multi-factor authentication is outside Active Directory, so it is not assessed here.";

        static string[] Ids(params object[] parts)
        {
            List<string> ids = new List<string>();
            foreach (object p in parts)
            {
                string s = p as string;
                if (s != null) { if (!ids.Contains(s)) ids.Add(s); continue; }
                foreach (string x in (string[])p) if (!ids.Contains(x)) ids.Add(x);
            }
            return ids.ToArray();
        }

        static Control C(string id, string title, string summary, params object[] checks)
        {
            return new Control { Id = id, Title = title, Summary = summary, Checks = Ids(checks) };
        }

        static Control N(string id, string title, string summary, string note, params object[] checks)
        {
            Control c = C(id, title, summary, checks);
            c.Note = note;
            return c;
        }

        // ------------------------------------------------------------------ frameworks

        static List<Framework> all;

        public static List<Framework> All
        {
            get
            {
                if (all == null) all = new List<Framework> { Iso27001(), Nist80053(), NistCsf(), Soc2(), PciDss(), Hipaa(), CertIn(), Gdpr(), Dpdp() };
                return all;
            }
        }

        static Framework Iso27001()
        {
            Framework f = new Framework
            {
                Key = "iso27001", Name = "ISO/IEC 27001",
                Edition = "ISO/IEC 27001:2022, Annex A controls (same numbering as ISO/IEC 27002:2022)",
                Basis = "Annex A controls whose Active Directory, DNS and DHCP part AD Doctor can check.",
                Caveat = "Certification is against the whole ISMS (clauses 4 to 10 and the Statement of Applicability). These results are supporting evidence for the listed controls only."
            };
            f.Controls.Add(C("A.5.9", "Inventory of information and other associated assets", "Computer accounts, DNS records and DHCP scopes reflect what really exists.", Inventory, "GPO-UNLINKED", "GPO-EMPTY"));
            f.Controls.Add(C("A.5.15", "Access control", "Access across trusts and the right to add computers are limited.", Trusts, "CMP-MAQ", "USR-SIDHISTORY"));
            f.Controls.Add(C("A.5.16", "Identity management", "Identities are removed or disabled when no longer used, and every account has a credential.", AccountLifecycle, "USR-PWD-NOTREQD"));
            f.Controls.Add(C("A.5.17", "Authentication information", "Password rules and how secrets are stored.", PasswordPolicy, StoredSecrets, "USR-PWD-NEVER-EXPIRES", "PRIV-PWD-NEVER-EXPIRES", "SEC-LAPS"));
            f.Controls.Add(C("A.5.18", "Access rights", "Access is reviewed and removed when no longer needed.", "USR-STALE", "PRIV-DA-SIZE", "PRIV-SCHEMA-ADMINS", "USR-SIDHISTORY"));
            f.Controls.Add(C("A.5.30", "ICT readiness for business continuity", "Directory, DNS and DHCP keep working when one server fails.", Resilience));
            f.Controls.Add(C("A.8.2", "Privileged access rights", "Admin groups are small and admin accounts are protected.", Privileged));
            f.Controls.Add(C("A.8.5", "Secure authentication", "Authentication protocols resist offline cracking, relay and guessing.", "SEC-LOCKOUT", "USR-PWD-NOTREQD", Kerberos, "SEC-LDAP-SIGNING", "SEC-LDAP-CBT"));
            f.Controls.Add(C("A.8.6", "Capacity management", "DHCP scopes have room for the devices that need addresses.", Capacity));
            f.Controls.Add(C("A.8.8", "Management of technical vulnerabilities", "No unsupported systems or known-vulnerable features.", Unsupported, AttackSurface));
            f.Controls.Add(C("A.8.9", "Configuration management", "Secure, consistent configuration of DCs, Group Policy, DNS and DHCP.", Hardening, Hygiene, "SEC-RECYCLE-BIN"));
            f.Controls.Add(C("A.8.13", "Information backup", "The directory is backed up and deleted objects can be restored.", Backup));
            f.Controls.Add(C("A.8.14", "Redundancy of information processing facilities", "More than one DC, DNS path and DHCP server.", "DC-SINGLE", "DC-UNREACHABLE", "REPL-FAIL", "DNS-SINGLE-FORWARDER", "DHCP-SINGLE-SERVER", "DHCP-NO-FAILOVER", "DHCP-FAILOVER-STATE"));
            f.Controls.Add(N("A.8.15", "Logging", "Security events are logged and kept.", NoLogs));
            f.Controls.Add(N("A.8.17", "Clock synchronization", "Clocks follow an approved time source.", NoTime));
            f.Controls.Add(C("A.8.20", "Networks security", "Name resolution and address assignment cannot be abused to redirect traffic.", NetworkServices, "TRUST-SID-FILTER"));
            f.Controls.Add(C("A.8.21", "Security of network services", "DNS and DHCP are available and securely configured.", NetworkServices, "DNS-DC-LOCATOR", "DNS-DC-HOST", "DNS-ZONE-DOWN", "DHCP-FAILOVER-STATE"));
            f.Controls.Add(C("A.8.22", "Segregation of networks", "Trust boundaries between domains are enforced.", Trusts));
            f.Controls.Add(C("A.8.24", "Use of cryptography", "Secrets are not stored reversibly and LDAP sessions are protected.", StoredSecrets, "SEC-LDAP-SIGNING", "SEC-LDAP-CBT"));
            return f;
        }

        static Framework Nist80053()
        {
            Framework f = new Framework
            {
                Key = "nist80053", Name = "NIST SP 800-53",
                Edition = "NIST SP 800-53 Rev. 5 (with release 5.1.1 updates), security controls",
                Basis = "Controls and enhancements whose Active Directory, DNS and DHCP part AD Doctor can check.",
                Caveat = "Baselines (SP 800-53B) and an assessment (SP 800-53A) decide what applies and how it is tested. These results are evidence for the AD part of the listed controls only."
            };
            f.Controls.Add(C("AC-2", "Account Management", "Accounts are reviewed, and unused or unsafe accounts are removed.", AccountLifecycle, "USR-PWD-NOTREQD", "USR-SIDHISTORY"));
            f.Controls.Add(C("AC-2(3)", "Account Management | Disable Accounts", "Accounts unused for a set period are disabled.", AccountLifecycle));
            f.Controls.Add(C("AC-3", "Access Enforcement", "Access across trusts and to domain join is enforced.", Trusts, "CMP-MAQ"));
            f.Controls.Add(C("AC-6", "Least Privilege", "Only the access needed is granted.", LeastPrivilege));
            f.Controls.Add(C("AC-6(5)", "Least Privilege | Privileged Accounts", "Privileged accounts are limited and protected.", "PRIV-DA-SIZE", "PRIV-SCHEMA-ADMINS", "PRIV-KERBEROAST", "PRIV-PWD-NEVER-EXPIRES"));
            f.Controls.Add(C("AC-7", "Unsuccessful Logon Attempts", "Accounts lock after repeated failed logons.", "SEC-LOCKOUT"));
            f.Controls.Add(N("AU-2", "Event Logging", "Security events are logged.", NoLogs));
            f.Controls.Add(N("AU-8", "Time Stamps", "Clocks follow an authoritative time source.", NoTime));
            f.Controls.Add(C("CM-6", "Configuration Settings", "Secure configuration of DCs, Group Policy, DNS and DHCP.", Hardening, Hygiene));
            f.Controls.Add(C("CM-7", "Least Functionality", "Unneeded services and protocols are turned off.", AttackSurface));
            f.Controls.Add(C("CM-8", "System Component Inventory", "Computer accounts, DNS records and scopes match what exists.", Inventory));
            f.Controls.Add(C("CP-9", "System Backup", "The directory is backed up regularly.", "DC-BACKUP-NONE", "DC-BACKUP-OLD"));
            f.Controls.Add(C("CP-10", "System Recovery and Reconstitution", "The directory can be recovered.", "SEC-RECYCLE-BIN", "DC-SINGLE", "REPL-FAIL", "REPL-LAG"));
            f.Controls.Add(C("IA-2", "Identification and Authentication (Organizational Users)", "Every user authenticates properly.", "USR-PWD-NOTREQD", "USR-ASREP"));
            f.Controls.Add(N("IA-2(1)", "Multi-Factor Authentication to Privileged Accounts", "Admins use MFA.", NoMfa));
            f.Controls.Add(C("IA-5", "Authenticator Management", "Passwords and keys are managed, rotated and protected.", "PRIV-KRBTGT", "USR-SPN", "PRIV-KERBEROAST", "USR-PWD-NEVER-EXPIRES", "PRIV-PWD-NEVER-EXPIRES", "SEC-LAPS", "GPO-CPASSWORD"));
            f.Controls.Add(C("IA-5(1)", "Authenticator Management | Password-based Authentication", "Password length, complexity and storage.", "SEC-PWD-LENGTH", "SEC-PWD-COMPLEXITY", "SEC-FGPP", "USR-REVERSIBLE", "SEC-POLICY-REVERSIBLE"));
            f.Controls.Add(C("SC-6", "Resource Availability", "DHCP scopes do not run out.", Capacity));
            f.Controls.Add(C("SC-7", "Boundary Protection", "Trust boundaries filter SIDs and limit who can authenticate.", Trusts));
            f.Controls.Add(C("SC-8", "Transmission Confidentiality and Integrity", "LDAP and SMB traffic to DCs is protected.", InTransit));
            f.Controls.Add(C("SC-22", "Architecture and Provisioning for Name/Address Resolution Service", "DNS is fault-tolerant and consistent.", "DNS-DC-LOCATOR", "DNS-DC-HOST", "DNS-ZONE-DOWN", "DNS-SINGLE-FORWARDER", "DNS-FORWARDERS-DIFFER", "DNS-ZONE-TRANSFER"));
            f.Controls.Add(C("SC-23", "Session Authenticity", "LDAP sessions are signed and bound to TLS.", "SEC-LDAP-SIGNING", "SEC-LDAP-CBT"));
            f.Controls.Add(C("SC-28", "Protection of Information at Rest", "Secrets are not stored in a recoverable form.", StoredSecrets));
            f.Controls.Add(C("SC-36", "Distributed Processing and Storage", "Directory and DHCP services are spread across servers.", "DC-SINGLE", "DC-UNREACHABLE", "DC-SERVICES", "DHCP-SINGLE-SERVER", "DHCP-NO-FAILOVER", "DHCP-FAILOVER-STATE"));
            f.Controls.Add(C("SI-2", "Flaw Remediation", "Systems can still be patched and known-vulnerable features are off.", Unsupported, "SEC-SMB1", "DC-SPOOLER"));
            return f;
        }

        static Framework NistCsf()
        {
            Framework f = new Framework
            {
                Key = "nistcsf", Name = "NIST CSF 2.0",
                Edition = "NIST Cybersecurity Framework 2.0 (February 2024), subcategories",
                Basis = "Subcategories whose Active Directory, DNS and DHCP part AD Doctor can check.",
                Caveat = "CSF is outcome-based and organisations set their own target profile. These results show the AD part of the listed outcomes only."
            };
            f.Controls.Add(C("ID.AM-01", "Inventories of hardware managed by the organization are maintained", "Computer accounts and DNS records reflect real devices.", Inventory));
            f.Controls.Add(C("PR.AA-01", "Identities and credentials for authorized users, services, and hardware are managed", "Accounts, service accounts and local admin passwords are managed.", AccountLifecycle, "USR-PWD-NOTREQD", "USR-PWD-NEVER-EXPIRES", "USR-SPN", "PRIV-KRBTGT", "SEC-LAPS", "GPO-CPASSWORD"));
            f.Controls.Add(C("PR.AA-03", "Users, services, and hardware are authenticated", "Password rules and authentication protocols.", PasswordPolicy, "USR-ASREP", "SEC-LDAP-SIGNING", "SEC-LDAP-CBT"));
            f.Controls.Add(C("PR.AA-05", "Access permissions, entitlements, and authorizations are managed with least privilege", "Admin groups, delegation, SID history and trusts.", Privileged, LeastPrivilege, Trusts));
            f.Controls.Add(C("PR.DS-01", "The confidentiality, integrity, and availability of data-at-rest are protected", "Secrets are not stored reversibly.", StoredSecrets));
            f.Controls.Add(C("PR.DS-02", "The confidentiality, integrity, and availability of data-in-transit are protected", "LDAP and SMB to DCs are protected.", InTransit));
            f.Controls.Add(C("PR.DS-11", "Backups of data are created, protected, maintained, and tested", "The directory is backed up.", Backup));
            f.Controls.Add(C("PR.PS-01", "Configuration management practices are established and applied", "Secure, consistent configuration.", Hardening, Hygiene));
            f.Controls.Add(C("PR.PS-02", "Software is maintained, replaced, and removed commensurate with risk", "No unsupported OS or legacy protocols.", Unsupported, "SEC-SMB1", "GPO-FRS", "SEC-FUNCTIONAL-LEVEL"));
            f.Controls.Add(N("PR.PS-04", "Log records are generated and made available for continuous monitoring", "Security events are logged.", NoLogs));
            f.Controls.Add(C("PR.IR-01", "Networks and environments are protected from unauthorized logical access and usage", "DNS, DHCP and trusts cannot be abused.", NetworkServices, Trusts));
            f.Controls.Add(C("PR.IR-03", "Mechanisms are implemented to achieve resilience requirements", "Directory, DNS and DHCP survive a server failure.", Resilience));
            f.Controls.Add(C("PR.IR-04", "Adequate resource capacity to ensure availability is maintained", "DHCP scopes have room.", Capacity));
            return f;
        }

        static Framework Soc2()
        {
            Framework f = new Framework
            {
                Key = "soc2", Name = "SOC 2",
                Edition = "AICPA 2017 Trust Services Criteria (revised points of focus, 2022): Common Criteria and Availability",
                Basis = "Criteria whose Active Directory, DNS and DHCP part AD Doctor can check.",
                Caveat = "A SOC 2 report is an auditor's opinion on your own controls over a period. These results can support those controls; they are not a SOC 2 report or attestation."
            };
            f.Controls.Add(C("CC6.1", "Logical access security software, infrastructure and architectures", "Password rules, authentication protocols, stored secrets and LAPS.", PasswordPolicy, Kerberos, StoredSecrets, "USR-PWD-NOTREQD", "SEC-LDAP-SIGNING", "SEC-LAPS"));
            f.Controls.Add(C("CC6.2", "User registration, authorization and removal", "Unused accounts are removed.", AccountLifecycle, "USR-PWD-NOTREQD"));
            f.Controls.Add(C("CC6.3", "Role-based access, least privilege and segregation of duties", "Admin groups, delegation and SID history.", Privileged, LeastPrivilege));
            f.Controls.Add(C("CC6.6", "Logical access from outside system boundaries", "Trusts and DNS zone exposure.", Trusts, "DNS-ZONE-TRANSFER", "DNS-NONSECURE-UPDATES"));
            f.Controls.Add(C("CC6.7", "Restriction of transmission and movement of information", "LDAP and SMB to DCs are protected.", InTransit));
            f.Controls.Add(C("CC7.1", "Detection of configuration changes and new vulnerabilities", "Unsupported systems, vulnerable features and configuration drift.", Unsupported, AttackSurface, Hardening, Hygiene));
            f.Controls.Add(N("CC7.2", "Monitoring of system components for anomalies", "Security events are monitored.", NoLogs));
            f.Controls.Add(C("A1.1", "Capacity is maintained, monitored and evaluated", "DHCP scopes have room.", Capacity));
            f.Controls.Add(C("A1.2", "Environmental protections, backup and recovery infrastructure", "Backups and redundant DCs, DNS and DHCP.", Backup, Resilience));
            return f;
        }

        static Framework PciDss()
        {
            Framework f = new Framework
            {
                Key = "pcidss", Name = "PCI DSS v4",
                Edition = "PCI DSS v4.0.1 (June 2024)",
                Basis = "Requirements that apply to Active Directory when it authenticates users or systems in, or connected to, the cardholder data environment.",
                Caveat = "Only a QSA or an approved self-assessment can establish compliance. Requirements marked with thresholds compare the default domain policy with the PCI DSS numbers; fine-grained policies are not compared."
            };
            f.Controls.Add(C("2.2.1", "Configuration standards are developed, implemented and maintained", "DCs, Group Policy, DNS and DHCP follow a secure baseline.", Hardening, Hygiene));
            f.Controls.Add(C("2.2.4", "Only necessary services, protocols, daemons and functions are enabled", "Print Spooler and SMBv1 are off on DCs.", "DC-SPOOLER", "SEC-SMB1"));
            f.Controls.Add(C("2.2.5", "Insecure services, protocols or daemons are justified and secured", "Legacy protocols are not in use.", "SEC-SMB1", "GPO-FRS"));
            f.Controls.Add(C("2.2.6", "System security parameters are configured to prevent misuse", "LDAP signing, channel binding, machine account quota and DNS update settings.", "SEC-LDAP-SIGNING", "SEC-LDAP-CBT", "CMP-MAQ", "DNS-NONSECURE-UPDATES", "DNS-ZONE-TRANSFER"));
            f.Controls.Add(C("6.3.3", "Security patches and updates are installed", "Systems on an unsupported OS cannot receive patches.", Unsupported));
            f.Controls.Add(C("7.2.1", "An access control model is defined", "Access is limited by role.", LeastPrivilege, Trusts));
            f.Controls.Add(C("7.2.2", "Access is assigned based on job classification and least privilege", "Admin groups are small.", "PRIV-DA-SIZE", "PRIV-SCHEMA-ADMINS", "CMP-UNCONSTRAINED", "USR-SIDHISTORY"));
            f.Controls.Add(C("7.2.5", "System and application accounts have least privilege", "Service accounts are not admins.", "PRIV-KERBEROAST"));
            f.Controls.Add(C("8.2.6", "Inactive user accounts are removed or disabled within 90 days", "Measured against the stale-account threshold of this run.", "PCI-STALE-90"));
            f.Controls.Add(C("8.3.1", "All user access is authenticated", "Every account needs a password and pre-authentication.", "USR-PWD-NOTREQD", "USR-ASREP"));
            f.Controls.Add(C("8.3.2", "Strong cryptography renders authentication factors unreadable in transmission and storage", "No reversible passwords or GPP passwords; LDAP signing.", StoredSecrets, "SEC-LDAP-SIGNING"));
            f.Controls.Add(C("8.3.4", "Invalid authentication attempts are limited", "Lockout after no more than 10 attempts.", "PCI-LOCKOUT-10"));
            f.Controls.Add(C("8.3.6", "Passwords meet minimum complexity", "12+ characters with letters and numbers.", "PCI-PWD-12"));
            f.Controls.Add(C("8.3.7", "New passwords differ from the last four", "Password history of 4 or more.", "PCI-HISTORY-4"));
            f.Controls.Add(C("8.3.9", "Passwords as the only factor are changed every 90 days", "Applies only without MFA or dynamic analysis.", "PCI-MAXAGE-90"));
            f.Controls.Add(C("8.6.3", "System and application account passwords are protected against misuse", "Service accounts with SPNs and non-expiring passwords.", "USR-SPN", "PRIV-KERBEROAST", "USR-PWD-NEVER-EXPIRES"));
            f.Controls.Add(N("8.4.2", "MFA for all access into the CDE", "Every user entering the CDE uses MFA.", NoMfa));
            f.Controls.Add(N("10.2.1", "Audit logs are enabled and active", "Security events are logged.", NoLogs));
            f.Controls.Add(N("10.6.1", "System clocks are synchronized", "Clocks follow an approved time source.", NoTime));
            return f;
        }

        static Framework Hipaa()
        {
            Framework f = new Framework
            {
                Key = "hipaa", Name = "HIPAA Security Rule",
                Edition = "45 CFR Part 164, Subpart C, as in force (the 2025 proposed update is not final; HHS lists it for 2027)",
                Basis = "Administrative and technical safeguards whose Active Directory part AD Doctor can check. Specifications marked addressable may be met by a documented alternative.",
                Caveat = "HIPAA has no certification. Compliance rests on your risk analysis (164.308(a)(1)) and policies; these results are evidence for the AD part of the listed safeguards only."
            };
            f.Controls.Add(C("164.308(a)(3)(ii)(C)", "Termination procedures (addressable)", "Access ends when someone leaves.", "USR-STALE"));
            f.Controls.Add(C("164.308(a)(4)(ii)(B)", "Access authorization (addressable)", "Admin rights, delegation and trusts are limited.", LeastPrivilege, Trusts));
            f.Controls.Add(C("164.308(a)(4)(ii)(C)", "Access establishment and modification (addressable)", "Admin groups are reviewed.", "PRIV-DA-SIZE", "PRIV-SCHEMA-ADMINS", "USR-SIDHISTORY"));
            f.Controls.Add(C("164.308(a)(5)(ii)(B)", "Protection from malicious software (addressable)", "Unsupported systems and exploitable features.", Unsupported, AttackSurface));
            f.Controls.Add(N("164.308(a)(5)(ii)(C)", "Log-in monitoring (addressable)", "Logon attempts are monitored.", NoLogs));
            f.Controls.Add(C("164.308(a)(5)(ii)(D)", "Password management (addressable)", "Password rules, expiry and LAPS.", PasswordPolicy, "USR-PWD-NEVER-EXPIRES", "PRIV-PWD-NEVER-EXPIRES", "SEC-LAPS"));
            f.Controls.Add(C("164.308(a)(7)(ii)(A)", "Data backup plan (required)", "The directory is backed up.", "DC-BACKUP-NONE", "DC-BACKUP-OLD"));
            f.Controls.Add(C("164.308(a)(7)(ii)(B)", "Disaster recovery plan (required)", "The directory can be restored.", "SEC-RECYCLE-BIN", "DC-SINGLE", "REPL-FAIL"));
            f.Controls.Add(C("164.308(a)(7)(ii)(C)", "Emergency mode operation plan (required)", "Directory, DNS and DHCP keep running when a server fails.", Resilience));
            f.Controls.Add(C("164.312(a)(1)", "Access control (required)", "Only authorised people and software get access.", "USR-PWD-NOTREQD", "USR-ASREP", "PRIV-KERBEROAST", "CMP-UNCONSTRAINED", "CMP-MAQ"));
            f.Controls.Add(N("164.312(b)", "Audit controls (required)", "Activity is recorded and examined.", NoLogs));
            f.Controls.Add(C("164.312(c)(1)", "Integrity (required)", "Directory and DNS data cannot be altered improperly.", "DNS-NONSECURE-UPDATES", "REPL-FAIL", "SEC-LDAP-SIGNING", "USR-SIDHISTORY"));
            f.Controls.Add(C("164.312(d)", "Person or entity authentication (required)", "Users and systems prove who they are.", "USR-PWD-NOTREQD", Kerberos, "SEC-LDAP-SIGNING", "SEC-LDAP-CBT"));
            f.Controls.Add(C("164.312(e)(1)", "Transmission security (required)", "Traffic to DCs is protected.", InTransit));
            return f;
        }

        static Framework CertIn()
        {
            Framework f = new Framework
            {
                Key = "certin", Name = "CERT-In",
                Edition = "CERT-In Elemental Cyber Defense Controls (1 September 2025) and CERT-In Directions under Section 70B(6) of the IT Act (28 April 2022)",
                Basis = "Elemental controls and Directions whose Active Directory, DNS and DHCP part AD Doctor can check.",
                Caveat = "CERT-In audits are done by CERT-In empanelled auditors. These results are evidence for the AD part of the listed controls only."
            };
            f.Controls.Add(C("EAM.1", "Asset inventory", "Computer accounts, DNS records and scopes match real assets.", Inventory));
            f.Controls.Add(C("SC.1", "Baseline security configurations", "DCs, Group Policy, DNS and DHCP follow a secure baseline.", Hardening, Hygiene));
            f.Controls.Add(C("SC.2", "Disable unnecessary features, ports, services and protocols", "Print Spooler, SMBv1, FRS and open zone transfers.", AttackSurface, "DNS-ZONE-TRANSFER"));
            f.Controls.Add(C("SC.3", "Remove unused software and functions; change default passwords", "Leftover GPOs and scopes; shared local admin passwords.", "GPO-UNLINKED", "GPO-EMPTY", "DHCP-INACTIVE-SCOPES", "SEC-LAPS", "USR-PWD-NOTREQD"));
            f.Controls.Add(C("PM.1", "Apply security patches regularly", "Unsupported systems cannot be patched.", Unsupported));
            f.Controls.Add(N("LM.1", "Enable logging and retain logs for 180 days", "Logs kept 180 days within India.", NoLogs));
            f.Controls.Add(C("DPBP.1", "Regular backups", "The directory is backed up.", "DC-BACKUP-NONE", "DC-BACKUP-OLD"));
            f.Controls.Add(C("DPBP.3", "Business continuity for critical applications", "Directory, DNS and DHCP survive a server failure.", Resilience, "SEC-RECYCLE-BIN"));
            f.Controls.Add(C("RPP.1", "Strong passwords", "Length, complexity, expiry and reuse.", "CERTIN-PWD", "USR-PWD-NEVER-EXPIRES", "PRIV-PWD-NEVER-EXPIRES", "USR-PWD-NOTREQD"));
            f.Controls.Add(C("RPP.2", "Lock accounts after 3 to 5 failed attempts", "Account lockout threshold.", "CERTIN-LOCKOUT-5"));
            f.Controls.Add(N("RPP.3", "MFA for critical systems, admin accounts and remote access", "Admins use MFA.", NoMfa));
            f.Controls.Add(C("RPP.4", "Secure storage of passwords", "No reversible or GPP passwords; Kerberos keys protected.", StoredSecrets, "PRIV-KRBTGT"));
            f.Controls.Add(C("ACIM.2", "Role-based access and least privilege", "Delegation, SID history, domain join and trusts.", LeastPrivilege, Trusts));
            f.Controls.Add(C("ACIM.3", "Access reviews, and removal on exit", "Unused accounts are removed.", AccountLifecycle));
            f.Controls.Add(C("ACIM.4", "Admin privileges only when essential", "Admin groups are small and protected.", Privileged));
            f.Controls.Add(N("Directions 2022 (clocks)", "Synchronise ICT system clocks with NIC or NPL NTP servers", "Clocks follow the NIC or NPL time servers (or one traceable to them).", NoTime));
            f.Controls.Add(N("Directions 2022 (logs)", "Enable logs and keep them for 180 days within India", "Log retention.", NoLogs));
            return f;
        }

        static Framework Gdpr()
        {
            Framework f = new Framework
            {
                Key = "gdpr", Name = "GDPR",
                Edition = "Regulation (EU) 2016/679, Articles 5(1)(f), 25 and 32",
                Basis = "GDPR is principle-based and names no technical controls. The Health checks are mapped to its security-of-processing obligations as evidence of appropriate technical measures for the directory that controls access to personal data.",
                Caveat = "What is \"appropriate\" depends on your own risk assessment. These results do not show GDPR compliance, which covers far more than security."
            };
            f.Controls.Add(C("Art. 5(1)(f)", "Integrity and confidentiality", "Personal data is protected against unauthorised access through appropriate technical measures.", Privileged, StoredSecrets, InTransit, "USR-PWD-NOTREQD"));
            f.Controls.Add(C("Art. 25(2)", "Data protection by default", "Access is limited by default to what each purpose needs.", LeastPrivilege, Trusts, AccountLifecycle));
            f.Controls.Add(C("Art. 32(1)(b)", "Ongoing confidentiality and integrity of processing systems", "Authentication, hardening and protection of secrets.", PasswordPolicy, Kerberos, Hardening, Unsupported));
            f.Controls.Add(C("Art. 32(1)(b)", "Ongoing availability and resilience of processing systems", "Directory, DNS and DHCP keep working.", Resilience, Capacity));
            f.Controls.Add(C("Art. 32(1)(c)", "Ability to restore availability and access in a timely manner", "The directory is backed up and recoverable.", Backup));
            f.Controls.Add(N("Art. 32(1)(d)", "Regular testing and evaluation of security measures", "A process to test the measures regularly.",
                "Running Health on a schedule and keeping the exported results can be part of this evidence, but the process itself is not something AD Doctor can assess."));
            return f;
        }

        static Framework Dpdp()
        {
            Framework f = new Framework
            {
                Key = "dpdp", Name = "DPDP (India)",
                Edition = "Digital Personal Data Protection Act, 2023, Section 8(5), and Digital Personal Data Protection Rules, 2025, Rule 6(1) (in force from 13 May 2027)",
                Basis = "Section 8(5) requires reasonable security safeguards and Rule 6 lists minimum measures. Neither names specific technical settings, so the Health checks are mapped to the Rule 6 safeguards as evidence for the directory that controls access to personal data.",
                Caveat = "Compliance is judged by the Data Protection Board of India against your safeguards as a whole. These results are evidence for the AD part of the listed safeguards only."
            };
            f.Controls.Add(C("Rule 6(1)(a)", "Securing personal data (encryption, obfuscation, masking)", "Secrets are not stored reversibly and directory traffic is protected.", StoredSecrets, InTransit));
            f.Controls.Add(C("Rule 6(1)(b)", "Measures to control access to computer resources", "Accounts, passwords, admin rights and trusts.", AccountLifecycle, PasswordPolicy, Kerberos, Privileged, LeastPrivilege, Trusts, "USR-PWD-NOTREQD"));
            f.Controls.Add(N("Rule 6(1)(c)", "Visibility on access through logs, monitoring and review", "Access is logged and reviewed.", NoLogs));
            f.Controls.Add(C("Rule 6(1)(d)", "Continued processing if compromised, including backups", "Backups and redundant directory, DNS and DHCP.", Backup, Resilience));
            f.Controls.Add(N("Rule 6(1)(e)", "Retain logs for one year", "Logs kept for at least a year.", NoLogs));
            f.Controls.Add(C("Rule 6(1)(g)", "Appropriate technical and organisational measures", "Hardening and supported, patchable systems.", Hardening, Unsupported, AttackSurface));
            f.Controls.Add(C("Sec. 8(5)", "Reasonable security safeguards to prevent a personal data breach", "Overall: the most serious directory weaknesses.",
                "GPO-CPASSWORD", "USR-PWD-NOTREQD", "USR-REVERSIBLE", "PRIV-KERBEROAST", "CMP-UNCONSTRAINED", "SEC-LDAP-SIGNING", "SEC-SMB1", "DNS-NONSECURE-UPDATES", "TRUST-SID-FILTER"));
            return f;
        }
    }
}
