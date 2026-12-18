# AD Doctor: Active Directory, DNS and DHCP troubleshooting

Built by **Parityfox Services LLP**. The branding text lives in one place: the `Brand` class in `src\Program.cs`.

AD Doctor is a portable, single-EXE Windows app. It shows the health of the whole domain on a dashboard, then gives full detail on any user, computer, group or GPO: what is wrong, how to fix it, and a one-click fix. The **Health** page runs a read-only security and configuration check of the domain and links every finding to the objects it affects.

- **No install, no RSAT, no third-party libraries.** It runs on Windows 10/11 or Server 2016+ with .NET Framework 4.8, which those systems already have.
- **Modern UI.** Built with WPF, with Fluent icons, and sharp on high-DPI screens. There are two themes: **Daylight** (cool white with an indigo accent) and **Midnight** (deep navy). Choose **Light / Dark / System** in the menu under your domain name at the bottom of the sidebar. *System* follows Windows and switches live, and your choice is remembered.
- **Live data.** It queries AD directly, and queries every DC where values are not replicated.
- **Audited.** Every fix action is logged.

![AD Doctor dashboard, Daylight theme (mockup)](docs/images/dashboard-v4.svg)

![Health page, Overview section (mockup)](docs/images/health-v5.svg)

<sub>Illustrations drawn from the app's own theme colours and layout, with made-up sample data. They are not screenshots of a real domain.</sub>

## Download

The current version is **2.3.1**. Download **ADDoctor.exe** from the [latest release](https://github.com/vasireddysaisandeep/AD-Doctor/releases/latest) and run it. There is nothing to install and no build tools are needed.

Windows may warn that the program is from an unknown publisher, because it isn't code-signed. Choose *More info → Run anyway*.

## Requirements

- Windows 10/11 or Windows Server 2016 or later, with .NET Framework 4.8 (already part of those systems).
- A domain-joined PC, or a PC that can reach a domain controller with domain credentials.
- No RSAT. The GPMC settings report is the only feature that uses it.

## Build

Double-click **`build.bat`**. It uses the C# compiler built into Windows, and the output is **`bin\ADDoctor.exe`**. Copy that one file anywhere and run it.

Alternative: open `ADDoctor.csproj` in Visual Studio 2019+, or run `dotnet build -c Release`.

Releases are built by GitHub Actions: run **Build and release** from the Actions tab with a version number, or push a tag such as `v2.3.1`. First set `AssemblyVersion` and `AssemblyFileVersion` in `src\Program.cs` to the same number (for example `2.3.1.0`): the workflow stops if they differ, so the EXE always reports the version it is released as. The workflow compiles the app on Windows and attaches `ADDoctor.exe` to a new release.

## Run

| Command | Effect |
|---|---|
| `ADDoctor.exe` | Full mode: dashboard, diagnostics, fix actions |
| `ADDoctor.exe /readonly` | Helpdesk mode: every fix action is hidden, DNS and DHCP changes included |
| `ADDoctor.exe /light` or `/dark` | Force a theme |

## The interface

```
+--------------+----------------+-------------------------------------------------+
| AD Doctor    | [ Search... ]  |  John Smith   User . jsmith . corp/Sales        |
|              |                |  [Enabled] [Locked out] [2 critical]            |
| Dashboard    |  Results       |  [Unlock] [Reset password] [Disable] ...        |
| Health       |  o John Smith  |  +-----------+ +-----------+                    |
| Users        |  o Jane Doe    |  | ! Locked  | | ! Expired |   issue cards with |
| Computers    |  ...           |  | [Unlock]  | | [Reset]   |   one-click fixes  |
| Groups       |                |  +-----------+ +-----------+                    |
| Group Policy |                |  Overview | Logons | Member of | Group Policy   |
| DHCP         |                |  Security events | Change history | Attributes  |
| DNS          |                |                                                 |
| Delegation   |                |                                                 |
| Quick lists  |                |                                                 |
| [domain]     |                |                                                 |
+--------------+----------------+-------------------------------------------------+
```

### Dashboard (home)
The dashboard is a single page for the whole domain. **Every tile, donut slice, bar and row is clickable**, and opens the matching objects in the list.

- **Number tiles:**
  - Users, locked out now, expired passwords
  - Computers, groups, GPOs
  - DCs online, Domain Admins
- **Donut charts:**
  - User accounts: active, inactive 90d+, locked, disabled
  - Password health: valid, expiring in 14 days, expired, must change, never expires
  - Computers: active, stale, disabled
  - GPO health: healthy, AD/SYSVOL version mismatch, MS16-072 no-read, unlinked, disabled, empty
  - Groups: security, distribution, empty
  - BitLocker (workstations): recovery key in AD or not. Shown when your account can read the keys
- **Bar charts:**
  - Needs attention: issues ranked by severity
  - Computers by operating system
  - Privileged access: Domain/Enterprise/Schema Admins, Administrators, operators, adminCount
- **Live lists:**
  - Lockouts in the last 24 hours, with the top caller computers (from PDC event 4740)
  - DC status and response time
  - The domain password and lockout policy

### Object view

![Object view for a locked-out user, Midnight theme (mockup)](docs/images/object-view-v4.svg)

- **Header.** Shows status chips (Enabled/Disabled, Locked out, critical/warning counts) and action buttons. The most urgent fix is highlighted. Every object also has *Refresh*, *Copy DN* and *Export* (an HTML report of the object). A GPO has *Settings report* (needs RSAT) and *Open SYSVOL folder*.
- **Issue cards.** Every critical or warning finding gets a card that explains the problem. Where a fix exists, the card has a button: *Unlock now*, *Enable account*, *Reset password* or *Find lockout source*.
- **Tabs:**

| Tab | Shown for | What's on it |
|---|---|---|
| Overview | all | Detail sheet, plus every check with "how to fix" |
| BitLocker | computers | Recovery keys escrowed in AD; search by the Key ID from the recovery screen; reveal a password (audited); live per-volume encryption status from the device |
| Logons & lockout | users, computers | lastLogon, badPwdCount, lockout and pwdLastSet from every DC (PDC in bold) |
| Member of | users, computers, groups | Nesting tree (circular nesting flagged) and effective Kerberos token groups |
| Members | groups | Direct, nested and primary-group members, plus the nested group tree |
| Delegated rights | users, computers, groups | Everything the object may do, directly or through its groups (see Delegation) |
| Delegation | domain root, OUs, containers | Who can manage that container, including inherited rights |
| Group Policy | users, computers | Simulated GPO precedence: links, enforced, block inheritance, security filtering, MS16-072, WMI, broken links |
| Links / Delegation & filtering / Replication | GPOs | Where it's linked, Read/Apply/Edit/Deny, AD vs SYSVOL version on every DC |
| Security events | users, computers, groups | Lockout source (4740/4771/4776/4625, top sources ranked); who changed, reset, disabled or unlocked the account; group membership changes |
| Change history | all | Replication metadata: what changed, when, on which DC; member added/removed times |
| All attributes | all | Every attribute decoded, with a filter |

Double-click a row in any table to jump to that object. Shortcuts:

| Key | Action |
|---|---|
| Ctrl+K | Search |
| F5 | Refresh |
| Alt+Left | Back |

### Connection and menu

AD Doctor connects to the domain of the PC it runs on, as the signed-in user. The menu under your domain name at the bottom of the sidebar has *Connect to another domain...* (a specific domain or DC, optionally with other credentials), *Domain information*, *Refresh dashboard*, *Open action log* and the theme switch.

### Delegation

![Delegation page with "By user" ticked (mockup)](docs/images/delegation-v4.svg)

Shows who has been delegated rights in the domain, entry by entry: the trustee, the exact permission, what it applies to and where it was granted.

- **Delegation (sidebar):** every permission granted on the domain root, OUs, containers and AdminSDHolder. Filter by trustee, permission or location, and export to CSV.
- **By user:** tick "By user" on the Delegation page (or on an OU's Delegation tab) to expand groups into their user members, so each row names a person, the group the right comes through, and the permission. Nested groups are included, and the CSV export follows the same view.
- **Delegated rights tab (users, computers, groups):** everything that principal may do, directly or through any group it is in.
- **Delegation tab (domain root, OUs, containers):** who can manage that container, including rights inherited from above.
- **Readable permissions:** rights are decoded from the schema, for example *Reset Password*, *Create/delete user objects*, *Write member*, *Full control*, and "applies to descendant user objects".
- **Sensitive rights are highlighted:** full control, reset password, write all properties, change group members, modify permissions or owner, and directory replication.
- **Orphaned SIDs:** entries whose trustee no longer exists are labelled so they can be cleaned up.
- **Filters:** built-in principals (Domain Admins, SYSTEM, Authenticated Users and so on) and read-only rights are hidden until you tick the boxes.
- **Deep scan:** also reads the permissions set directly on every user, group and computer. It is slower in large domains.

Only explicitly granted entries are listed; an inherited entry is reported once, at the place it was granted. Reading permissions needs ordinary read access to the directory.

### Health

![Health page, Overview section (mockup with sample data)](docs/images/health-v5.svg)

<sub>Mockup with made-up sample data, not a screenshot.</sub>

**Health** in the sidebar runs a read-only security and configuration check of the connected domain, using the same credentials AD Doctor is connected with. The results appear right in the app, organised in their own menu:

| Section | What's on it |
|---|---|
| Overview | A graphical summary like the main Dashboard: a 0-100 health score gauge with a grade, findings by severity (donut), the trend over the last 10 runs, a tile per area, findings by area as stacked bars, domain controller status, a compliance summary per framework, the domain summary, and the critical and high findings to fix first. Every chart opens the findings or section behind it |
| Findings | Every finding, filtered by severity and area |
| Compliance | The results mapped to ISO 27001, NIST SP 800-53, NIST CSF 2.0, SOC 2, PCI DSS v4, HIPAA, CERT-In, GDPR and DPDP controls (see below) |
| Domain controllers | Findings, plus every DC with site, OS, reachability, services, LDAP signing, SMBv1, last backup and roles; FSMO role holders |
| Replication | Findings, plus every replication link with last success, failure count and last result |
| Privileged access | Findings, privileged group sizes, krbtgt and built-in Administrator status, and every member with nesting resolved |
| User accounts | Findings, counts, account issues, Kerberoastable accounts and stale users |
| Computer accounts | Findings, counts, operating systems, unsupported OS, unconstrained delegation and stale computers |
| Group Policy | Findings, GPO counts, unlinked, empty and disabled GPOs, GPP passwords in SYSVOL, SYSVOL state and FRS vs DFSR |
| Security settings | Findings, the default password and lockout policy, LAPS coverage, Recycle Bin, functional levels, and LDAP signing, channel binding and SMBv1 on each DC |
| Sites and trusts | Findings, sites with their subnet and DC counts, and every trust with SID filtering and selective authentication |
| DNS | Findings, and a summary of the DNS servers, zones and scavenging, with a link to the DNS page |
| DHCP | Findings, and a summary of the authorized DHCP servers, scopes and failover, with a link to the DHCP page |
| Not collected | Checks that could not run, with the reason |

- **Health score** from 0 to 100, with a grade from A to F. It is 100 with no findings and drops with each one (Critical 10 points of weight, High 5, Medium 2, Low 0.5, on a curve that flattens so big domains still see progress). Any Critical finding keeps it under 75. Checks that could not run do not count.
- **Severity donut and area tiles.** Click a slice to open those findings, or a tile to open that section.
- **Finding cards** explain each problem, give the recommended fix, and list the affected objects. Click an affected user, computer, DC or GPO, or double-click a row in any table, to open it in the object view, where the fix actions are. **Back** returns to the same Health section.
- **Trend:** the score and the findings by severity of the last 10 health checks of the same domain on this PC, as a column chart, plus the change since the previous run.
- **Honest about gaps:** a check that cannot run, for example because WMI is blocked to one DC, is listed under *Not collected* with the reason. It is never reported as a pass or a failure.

| Area | Checks |
|---|---|
| Domain controllers | Reachability, core services, Print Spooler, OS support, AD backup age, a single DC |
| Replication | Failing links, links not replicated in 24 hours |
| Privileged access | Domain/Enterprise/Schema Admins and built-in admin groups (nested), Kerberoastable admins, krbtgt password age |
| User accounts | Stale, password never expires / not required, reversible encryption, AS-REP roastable, SPNs, SID history |
| Computer accounts | Stale, unsupported OS, unconstrained delegation, MachineAccountQuota |
| Group Policy | Unlinked / empty GPOs, GPP `cpassword` in SYSVOL, SYSVOL reachability, FRS vs DFSR |
| Security settings | Password and lockout policy, FGPP, LDAP signing, LDAPS channel binding, SMBv1, LAPS deployment and coverage, AD Recycle Bin, functional levels |
| Sites and trusts | Sites without subnets or DCs, SID filtering on trusts this domain trusts (outbound or two-way), selective authentication |
| DNS | DC locator (SRV) and host records for every DC, nonsecure dynamic updates, zone transfers to any server, file-backed zones, scavenging off everywhere, zones without aging, stale A records, forwarders that differ between DCs, a single forwarder with no root-hint fallback, no reverse zones, paused zones |
| DHCP | Authorized servers not answering, scopes over 80% and 95% used, failover not in Normal state, a single DHCP server or scopes without failover, scopes without a gateway or DNS servers, DNS servers that are not DCs, DHCP on a DC, inactive scopes |

Nothing in the directory is changed. The health check runs in the background, so you can keep using AD Doctor while it runs.

#### Compliance

**Health > Compliance** shows the same results through the controls of a framework or regulation. Pick one at the top; each control shows **Pass**, **Fail** or **Not assessed**, the Health checks that give evidence for it, and the findings behind a failure. **Export CSV** writes the control-by-control result for an auditor or a GRC tool.

| Framework | Edition mapped |
|---|---|
| ISO/IEC 27001 | 2022, Annex A (for example A.5.16, A.5.17, A.8.2, A.8.5, A.8.9, A.8.13) |
| NIST SP 800-53 | Rev. 5 (for example AC-2, AC-6(5), AC-7, CM-6, CP-9, IA-5(1), SC-8, SC-22) |
| NIST CSF | 2.0 subcategories (for example PR.AA-01, PR.AA-05, PR.DS-11, PR.PS-01, PR.IR-03) |
| SOC 2 | 2017 Trust Services Criteria, revised points of focus 2022 (CC6.1 to CC6.7, CC7.1, A1.1, A1.2) |
| PCI DSS | v4.0.1 (2.2.x, 6.3.3, 7.2.x, 8.2.6, 8.3.x, 8.6.3) |
| HIPAA Security Rule | 45 CFR 164.308 and 164.312, as in force |
| CERT-In | Elemental Cyber Defense Controls (September 2025) and the April 2022 Directions |
| GDPR | Articles 5(1)(f), 25(2) and 32(1)(b) to (d) |
| DPDP (India) | DPDP Act 2023 Section 8(5) and DPDP Rules 2025 Rule 6(1) |

- **Framework thresholds:** where a framework sets a number, the collected password policy is compared with it: PCI DSS 8.3.6 (12 characters), 8.3.4 (lockout within 10 attempts), 8.3.7 (history of 4), 8.3.9 (90-day change where passwords are the only factor), 8.2.6 (90-day inactive accounts) and CERT-In RPP.1 and RPP.2 (lockout within 3 to 5 attempts). Only the default domain policy is compared.
- **Not assessed** is shown, never hidden, when a check could not run in this run or when a control is outside what AD Doctor reads (logging, time source, MFA). A control that passed while some of its checks could not run is marked *partly assessed*.
- **Not a certification.** GDPR and DPDP are principle-based and name no technical settings, so the checks are mapped to their security-safeguard obligations. For every framework this is evidence for the Active Directory, DNS and DHCP part of the listed controls, not an audit opinion; most controls also need policies, processes and evidence from other systems.

### DNS

**DNS** in the sidebar reads the Microsoft DNS servers on the domain controllers over WMI. No RSAT or PowerShell is needed.

| Section | What's on it |
|---|---|
| Overview | Servers read, zones, findings and stale records; the DNS findings to fix first; every DC's host, LDAP SRV and Kerberos SRV record |
| Findings | Every DNS finding with the recommended fix |
| Servers | Each DNS server with forwarders, recursion, scavenging, zone count and version. *Scavenge now* and *Clear cache* |
| Zones | Type, storage (AD or file), dynamic updates, zone transfers, aging and stale A records. Double-click a zone to see its records |
| Records | Every record of a zone with type, data, TTL and timestamp, with a filter. *Add record* (A, AAAA, CNAME, PTR, MX, TXT, optionally with the matching PTR) and *Delete* |
| Scavenging | Scavenging per server, aging per zone, and the stale A records that scavenging would remove |
| Forwarders | Forwarders per server, timeout and root-hint fallback, and conditional forwarders |
| Not collected | What could not be read, with the reason |

### DHCP

**DHCP** in the sidebar finds the DHCP servers authorized in Active Directory and reads them with the DHCP Server Management API that is part of Windows.

| Section | What's on it |
|---|---|
| Overview | Servers read, active scopes, addresses in use, the fullest scope, the DHCP findings to fix first and the busiest scopes |
| Findings | Every DHCP finding with the recommended fix |
| Servers | Each authorized server with address, scopes, addresses in use, failover and whether it is a DC |
| Scopes | Range, state, addresses in use and free, percentage used and failover. *Activate* and *Deactivate* |
| Leases | Every lease of a scope with name, MAC, state and expiry, with a filter. *Reserve this address* and *Delete lease* |
| Reservations | Every reservation with MAC, name, description and whether it is in use. *Add reservation* and *Remove* |
| Failover | Each failover relationship as each partner sees it: mode, state, MCLT and scopes |
| Options | Router, DNS servers, DNS domain and lease time per scope, marked when inherited from the server |
| Not collected | What could not be read, with the reason |

### Quick lists
The sidebar quick lists cover:

- Locked-out users
- Disabled users
- Passwords that never expire
- Users who must change their password
- Users and computers inactive 90+ days
- adminCount users and groups
- Disabled computers
- Computers with no BitLocker key in AD
- Empty groups

GPOs are listed from **Group Policy** in the sidebar.

## Fix actions (full mode)

| Object | Actions |
|---|---|
| User | Unlock, Reset password (strong-password generator, must-change, unlock), Enable/Disable, Add to group, Remove from group |
| Computer | Enable/Disable, Add to group, Remove from group |
| Group | Add member, Remove member |
| DNS | Add record (with optional PTR), Delete record, Scavenge now, Clear server cache |
| DHCP | Activate or deactivate a scope, Add reservation (also from a lease), Remove reservation, Delete lease |

DNS records that the zone depends on (SOA, and NS at the zone root) cannot be deleted, and deleting a service locator record or a DC's host record shows an extra warning. Reservations in a failover scope come with a reminder to replicate the scope to the partner.

Every change asks for confirmation, or opens its own dialog (Reset password, Add record, Add reservation), before anything is written. The one exception is **Unlock** on an account that is locked out right now, which is a one-click fix. Each change is logged to `logs\actions_YYYY-MM.log` next to the EXE, or to `%LOCALAPPDATA%\ADDoctor\logs` if that folder is read-only.

## Permissions

| Feature | What's needed |
|---|---|
| Dashboard, viewing objects | Any domain user (read access) |
| LAPS info, PSO settings | Delegated read rights |
| BitLocker recovery keys | Read access to `msFVE-RecoveryInformation` / `msFVE-RecoveryPassword` (Domain Admins by default). Every password view is written to the action log. |
| BitLocker live status | Device online, WMI/RPC (port 135) reachable, local admin on the device |
| Lockout list, Security events | Event Log Readers (or admin) on the DCs; Remote Event Log Management allowed through the firewall; auditing enabled |
| Fix actions | The matching delegated rights in AD |
| GPMC settings report | RSAT Group Policy Management |
| DNS page and DNS checks | DnsAdmins or administrator rights on the DNS servers (WMI/RPC to each DC). Changes need the same. |
| DHCP page and DHCP checks | DHCP Users on each DHCP server to read, DHCP Administrators to change (RPC to each server). DHCP is always read with the Windows account AD Doctor runs as, even when you connect with other credentials; use `runas /netonly` to use another account. |
| Health | Read access for most checks. Administrator rights on the DCs for the service, LDAP signing, SMBv1 and backup checks (WMI/RPC and SMB 445 to each DC). On a DC itself, start AD Doctor with *Run as administrator*. |

Network ports used: LDAP 389 and SMB 445 (SYSVOL) to the DCs, plus RPC for event logs, DNS (WMI) and DHCP.

## Reporting a problem

Open an issue on this repository with what you clicked, what you expected and what happened. For the Health page, include the *Not collected* list if it is shown.

## Extending

Each tab in the object view is a class that implements `IDetailPage` (in `src\Ui\Pages.cs`). To add a view, write one class and add it to `PageRegistry.Pages`. Dashboard metrics come from `DashboardService` (data) and `DashboardView` (visuals), and the charts in `Charts.cs` take any list of `DashItem`. Colours are named theme brushes in `Theme.cs`.

## Project layout

```
build.bat / ADDoctor.csproj
src/
  Program.cs            entry point, /readonly /light /dark
  AdConnection.cs       binding, DCs, PDC, policy, LDAP helpers
  AdSearch.cs           search + quick lists
  UserAnalyzer.cs       user/computer checks
  GroupAnalyzer.cs      membership, nesting, group checks
  GpoAnalyzer.cs        GPO inventory, precedence, filtering, SYSVOL
  DelegationAnalyzer.cs delegated permissions (ACLs) decoded from the schema
  BitLockerService.cs   BitLocker recovery keys in AD and live volume status (WMI)
  EventAnalyzer.cs      DC Security log queries
  DashboardService.cs   domain-wide statistics
  AdActions.cs          fix actions + audit log
  AdDecode.cs, ObjectDetails.cs, Models.cs
  Network/
    DnsService.cs       DNS over WMI: servers, zones, records, changes
    DhcpApi.cs          DHCP Server Management API (dhcpsapi.dll) calls
    DhcpService.cs      DHCP servers, scopes, leases, reservations, failover, changes
    NetChecks.cs        DNS and DHCP findings
  Audit/
    AuditCollector.cs   read-only health check over LDAP, WMI and SYSVOL
    AuditModel.cs       data model and findings rules
    AuditService.cs     runs the health check with the current connection
  Compliance/
    ComplianceEngine.cs  pass / fail / not assessed per control, framework thresholds
    Frameworks.cs        frameworks, control IDs and the checks mapped to each
  Ui/
    MainWindow.cs       shell: sidebar, results, object view, actions
    DashboardView.cs    home dashboard
    AuditView.cs        Health page
    ComplianceView.cs   Health > Compliance section
    DnsView.cs          DNS page
    DhcpView.cs         DHCP page
    SectionPage.cs      page with a section menu, shared by DNS and DHCP
    NetDialogs.cs       zone/scope picker, new record, new reservation
    Pages.cs            pluggable object tabs (IDetailPage)
    ObjectKpis.cs       number tiles at the top of the object view
    DelegationView.cs   Delegation page and tabs
    Charts.cs           donut, legend, bar charts
    Controls.cs         UI helpers, data grid rows
    Dialogs.cs          themed dialogs: confirm, connect, password, pickers
    Theme.cs, Styles.cs light/dark theme, control templates, settings
    HtmlReport.cs       object view HTML export
```
