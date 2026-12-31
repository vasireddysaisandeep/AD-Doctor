# AD Doctor

**Active Directory, DNS, DHCP and Microsoft 365 troubleshooting in one portable Windows app.**

AD Doctor shows the state of a whole domain on one dashboard, runs a read-only health check with a score and a list of findings, maps those findings to compliance frameworks, and opens any user, computer, group or GPO with everything you need to find a problem and fix it. For Microsoft 365, it reads the whole tenant, shows what is wrong and explains how to fix it, without ever changing anything. It is a single EXE: no install, no RSAT and no third-party libraries. Only the optional [mailbox access](#mailbox-access) check needs a PowerShell module, which comes from Microsoft.

Built by **Parityfox Services LLP**.

<p>
<a href="https://get.microsoft.com/installer/download/9n4qhq8ltt7w?referrer=appbadge">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://get.microsoft.com/images/en-us%20light.svg">
    <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200" alt="Download AD Doctor from the Microsoft Store">
  </picture>
</a>
</p>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/dashboard-dark.jpg">
  <img src="docs/images/dashboard.jpg" alt="AD Doctor dashboard: urgent problems, health score, tiles and charts for the whole domain">
</picture>

<sub>Pictures show AD Doctor 2.8.0 and 2.9.0 with invented sample data.</sub>

**Contents:** [Download](#download) · [First start](#first-start) · [Dashboard](#dashboard) · [Health](#health) · [Compliance](#compliance) · [Activity](#activity) · [Insights](#insights) · [Reports](#reports) · [Object view](#object-view) · [Delegation](#delegation) · [DNS](#dns) · [DHCP](#dhcp) · [Microsoft 365](#microsoft-365) · [Fix actions](#fix-actions) · [Permissions](#permissions) · [Build from source](#build-from-source)

## Features at a glance

- **Dashboard.** Counts, donut and bar charts and live lists for the whole domain. Every tile, slice, bar and row opens the objects behind it.
- **Health.** A read-only security and configuration check of the domain, its DCs, replication, privileged access, accounts, Group Policy, security settings, sites and trusts, DNS and DHCP. You get a 0-100 score with a grade, a trend over the last 10 runs, and a card for every finding with the fix and the affected objects.
- **Compliance.** The Health results mapped to ISO 27001, NIST SP 800-53, NIST CSF 2.0, SOC 2, PCI DSS v4, HIPAA, CERT-In, GDPR and DPDP, control by control, with a PDF, HTML or CSV export.
- **Activity.** Sign-ins, failed sign-ins, lockouts and every change in the whole domain for the last 24 hours, 7 days or 30 days, with who did it and from where.
- **Insights.** One dashboard each for passwords, admin accounts and the domain policy (current values, what changed and when), and a map of which Group Policy is linked to which OU.
- **Reports.** 81 ready-made lists over the whole domain: users, passwords, admin accounts, groups, computers, OUs, Group Policy, contacts, printers, security and deleted objects. Each has a chart and an OU filter. Export them as a PDF report, a web page or a CSV file.
- **Object view.** Full detail for any user, computer, group or GPO: issue cards with one-click fixes, logon data from every DC, nested membership, applied GPOs, lockout sources, change history, BitLocker keys and every attribute decoded.
- **Delegation.** Who can do what in the domain, decoded into readable permissions, with sensitive rights highlighted and groups expandable to the people in them.
- **DNS and DHCP.** Servers, zones, records, scavenging and forwarders; DHCP servers, scopes, leases, reservations, failover and options. Read and manage them without RSAT.
- **Microsoft 365.** A read-only check of Entra ID, Exchange, SharePoint, OneDrive, Teams and Intune. Every finding has the steps to fix it, and *Find a user* shows everything that is wrong with one account. Each service has its own dashboard, and a click on a number or a chart opens the list behind it. It also shows what happens in the tenant: sign-ins, admin changes, usage, mail flow, external sharing and Defender alerts. Save several tenants, for example one per customer, and [switch between them](#more-than-one-tenant); pages stay usable while a tenant is read again.
- **Safe changes.** Every change asks first and is written to an action log. Switch to **Read-only** with the mode button at the bottom of the sidebar for a view with no fix actions at all, or start it with `/readonly` to lock that in for helpdesk use.
- **Modern UI.** WPF with Fluent icons, sharp on high-DPI screens, Light and Dark themes that can follow Windows.

## Download

The current version is **2.9.0**. There are two ways to get it:

- **Microsoft Store** (Windows 10 and 11): install it from the [AD Doctor Store page](https://apps.microsoft.com/detail/9N4QHQ8LTT7W). This version is signed by Microsoft, and the Store keeps it up to date. Microsoft checks every update first, so a new version can appear there a few days after the EXE.
- **Portable EXE** (also for Windows Server): download **ADDoctor.exe** from the [latest release](https://github.com/vasireddysaisandeep/AD-Doctor/releases/latest) and run it. The EXE isn't code-signed, so Windows may say it is from an unknown publisher. Choose *More info → Run anyway*.

## Requirements

- Windows 10 or 11, or Windows Server 2016 or later, with .NET Framework 4.8 (already part of those systems).
- A domain-joined PC, or a PC that can reach a domain controller, plus domain credentials.
- For Microsoft 365: an app registration in the tenant ([set up once](#set-up-once-per-tenant)) and internet access. A domain is not needed for this page.
- RSAT is not needed. Only the GPO *Settings report* uses it.

## First start

AD Doctor asks once what you manage, and shows the menu that fits:

![First start: On-premises, Cloud or Hybrid](docs/images/first-start.jpg)

| Choice | Menu |
|---|---|
| **On-premises** | Everything for Active Directory, DNS and DHCP. Microsoft 365 is hidden |
| **Cloud** | Only Microsoft 365, with each of its sections in the sidebar. AD Doctor doesn't look for a domain, and everything is read-only |
| **Hybrid** | Both. A switch at the top of the sidebar changes between **Active Directory** and **Microsoft 365**, and the sidebar shows only the pages of the one you pick |

With *Hybrid*, AD Doctor remembers which side was open, returns to the page you left when you switch back, and only connects to a domain once the Active Directory side is opened.

The choice is remembered. Change it under *Menu* in the account menu at the bottom of the sidebar.

## Run

| Command | Effect |
|---|---|
| `ADDoctor.exe` | Full mode: everything, including fix actions |
| `ADDoctor.exe /readonly` | Helpdesk mode: read-only, and it can't be switched off in the app until AD Doctor is restarted without the switch |
| `ADDoctor.exe /light` or `/dark` | Start with a theme |
| `ADDoctor.exe /noupdatecheck` | Don't ask GitHub for a newer version (for offline networks; `updatecheck=0` in `%LOCALAPPDATA%\ADDoctor\settings.ini` does the same for good) |

The title bar shows the version you are running and, after a quick check of the latest GitHub release at start-up, **Up to date** or **Update available: vX.Y.Z**. When an update is out, a *Download* link appears at the bottom right and opens the release page.

With *On-premises* or *Hybrid*, AD Doctor connects to the domain of the PC it runs on, as the signed-in user. The menu under the domain name at the bottom of the sidebar has:

- *Connect to another domain...*: a specific domain or DC, optionally with other credentials
- *Domain information*
- *Refresh dashboard*
- *Open action log*
- the **Full access / Read-only** mode switch. *Read-only* hides every change action, DNS and DHCP changes included, and your choice is remembered.
- the **On-premises / Cloud / Hybrid** menu switch
- the **Light / Dark / System** theme switch. *System* follows Windows and switches live, and your choice is remembered.

For Active Directory, the sidebar holds **Dashboard, Health, Activity, Insights, Reports, Users, Computers, Groups, Group Policy, DHCP, DNS** and **Delegation**, followed by the quick lists. For Microsoft 365, it holds the [Microsoft 365 sections](#microsoft-365). It can collapse to a narrow rail of icons.

Just above the domain name, the mode button always shows whether AD Doctor is in **Read-only** (amber, with a lock) or **Full access**. Click it to switch. Started with `/readonly`, it stays on Read-only.

| Key | Action |
|---|---|
| Ctrl+K or Ctrl+F | Search (in Microsoft 365: find a user) |
| Esc | Clear the search |
| F5 | Refresh |
| Alt+Left | Back |

Double-click a row in any table to open that object. **Export** saves a list the way you see it, filtered and sorted. It is above or beside the bigger lists, and in the right-click menu of every table. Pick a format:

- **PDF report:** ready to print or send, with a title, totals, page numbers and the table header on every page. Names in any script are kept.
- **Web page (HTML):** one file that opens in any browser, where the list can be searched and sorted.
- **CSV for Excel:** the plain data.

## Dashboard

The home page summarises the domain. Every number, chart and row is clickable and lists the matching objects.

- **At the top:** how many problems are urgent and which one to start with, the score of the last Health check, DCs online, accounts locked out now and expired passwords.
- **Tiles:** users, computers, groups, GPOs and Domain Admins.
- **Donuts:**
  - User accounts: active, inactive 90+ days, locked, disabled
  - Password health: valid, expiring in 14 days, expired, must change, never expires
  - Computers: active, stale, disabled
  - GPO health: healthy, AD/SYSVOL version mismatch, MS16-072 no-read, unlinked, disabled, empty
  - Groups: security, distribution, empty
  - BitLocker on workstations: recovery key in AD or not. It is shown when your account can read the keys, and a Domain or Enterprise Admin always sees the real coverage.
- **Bars:** issues that need attention ranked by severity, computers by operating system, and privileged access (Domain, Enterprise and Schema Admins, Administrators, operator groups, adminCount).
- **Lists:** lockouts in the last 24 hours with the computers that caused them (from event 4740 on the PDC), every DC with its IP address, status and response time (click a DC to open it), and the domain password and lockout policy.

### Quick lists

The sidebar quick lists show a live count next to each list:

Locked out · Disabled users · Password never expires · Must change password · Inactive users · Admin-protected users · Stale computers · Disabled computers · No BitLocker key · Empty groups · Privileged groups

## Health

![Health page, Overview section](docs/images/health.jpg)

**Health** runs a read-only check of the connected domain with the credentials AD Doctor is connected with. It runs in the background, so you can keep working, and it never changes anything in the directory.

![Health page, Findings section](docs/images/findings.jpg)

- **Score** from 0 to 100 with a grade from A to F. It starts at 100 and drops with each finding (Critical weighs 10, High 5, Medium 2, Low 0.5, on a curve that flattens so large domains still see progress). Any Critical finding keeps the score under 75. Checks that could not run don't count.
- **Overview:** a score gauge, findings by severity, the trend of the last 10 runs of this domain on this PC, a tile per area, findings by area, DC status, a compliance summary and the critical and high findings to fix first. Every chart opens the findings or section behind it.
- **Finding cards** explain the problem, give the recommended fix and list the affected objects. Click an affected user, computer, DC or GPO to open it in the object view, where the fix actions are. **Back** returns to the same Health section.
- **Honest about gaps.** A check that cannot run, for example because WMI to one DC is blocked, is listed under *Not collected* with the reason. It is never reported as a pass or a fail.

Each area has its own section with its findings and the data behind them:

| Section | What it checks and shows |
|---|---|
| Domain controllers | Reachability, core services, Print Spooler, OS support, AD backup age, a single DC. Every DC with site, OS, services, LDAP signing, SMBv1, last backup and roles; FSMO role holders |
| Replication | Failing links and links not replicated in 24 hours, with last success, failure count and last result |
| Privileged access | Domain, Enterprise and Schema Admins and the built-in admin groups with nesting resolved, Kerberoastable admins, krbtgt password age, built-in Administrator status |
| User accounts | Stale users, password never expires or not required, reversible encryption, AS-REP roastable accounts, SPNs (Kerberoastable), SID history |
| Computer accounts | Stale computers, unsupported operating systems, unconstrained delegation, MachineAccountQuota |
| Group Policy | Unlinked, empty and disabled GPOs, GPP `cpassword` in SYSVOL, SYSVOL reachability, FRS vs DFSR |
| Security settings | Password and lockout policy, fine-grained password policies, LDAP signing, LDAPS channel binding, SMBv1, LAPS deployment and coverage, AD Recycle Bin, functional levels |
| Sites and trusts | Sites without subnets or DCs; SID filtering and selective authentication on outbound and two-way trusts |
| DNS | DC locator (SRV) and host records for every DC, nonsecure dynamic updates, zone transfers to any server, file-backed zones, scavenging and aging, stale A records, forwarders that differ between DCs or have no fallback, missing reverse zones, paused zones |
| DHCP | Authorized servers not answering, scopes over 80% and 95% used, failover not in Normal state or missing, scopes without a gateway or DNS servers, DNS servers that are not DCs, DHCP on a DC, inactive scopes |
| Not collected | Every check that could not run, with the reason |

### Compliance

![Health page, Compliance section with ISO/IEC 27001](docs/images/compliance.jpg)

**Health > Compliance** shows the same results through the controls of a framework. Pick a framework at the top. Each control shows **Pass**, **Fail** or **Not assessed**, the checks that give evidence for it and the findings behind a failure. **Export** writes the result control by control: PDF or HTML for an auditor, CSV for a GRC tool.

| Framework | Edition mapped |
|---|---|
| ISO/IEC 27001 | 2022, Annex A (for example A.5.16, A.5.17, A.8.2, A.8.5, A.8.9, A.8.13) |
| NIST SP 800-53 | Rev. 5 (for example AC-2, AC-6(5), AC-7, CM-6, CP-9, IA-5(1), SC-8, SC-22) |
| NIST CSF | 2.0 (for example PR.AA-01, PR.AA-05, PR.DS-11, PR.PS-01, PR.IR-03) |
| SOC 2 | 2017 Trust Services Criteria, 2022 points of focus (CC6.1 to CC6.7, CC7.1, A1.1, A1.2) |
| PCI DSS | v4.0.1 (2.2.x, 6.3.3, 7.2.x, 8.2.6, 8.3.x, 8.6.3) |
| HIPAA Security Rule | 45 CFR 164.308 and 164.312 |
| CERT-In | Elemental Cyber Defense Controls (September 2025) and the April 2022 Directions |
| GDPR | Articles 5(1)(f), 25(2) and 32(1)(b) to (d) |
| DPDP (India) | DPDP Act 2023 Section 8(5) and DPDP Rules 2025 Rule 6(1) |

- **Thresholds.** Where a framework sets a number, the default domain password policy is compared with it: PCI DSS 8.3.6 (12 characters), 8.3.4 (lockout within 10 attempts), 8.3.7 (history of 4), 8.3.9 (90-day change where passwords are the only factor), 8.2.6 (90-day inactive accounts), and CERT-In RPP.1 and RPP.2 (lockout within 3 to 5 attempts).
- **Not assessed** is always shown, never hidden: when a check could not run, or when a control is outside what AD Doctor reads (logging, time source, MFA). A control that passed while some of its checks could not run is marked *partly assessed*.
- **Not a certification.** The results are evidence for the Active Directory, DNS and DHCP part of each control, not an audit opinion. GDPR and DPDP name no technical settings, so the checks are mapped to their security-safeguard obligations.

## Activity

![Activity page: failed sign-ins and changes per day](docs/images/activity.jpg)

**Activity** shows what happened in the whole domain, read from the Security logs of all domain controllers. Choose the last 24 hours, 7 days or 30 days at the top. It is read-only. Double-click a row to open the object.

| Section | What's on it |
|---|---|
| Overview | Totals, failed sign-ins and changes per hour or day, the latest sensitive changes, the accounts and computers with most failures, and who changes most |
| Sign-ins | Every account that signed in: how often, when last and from which devices |
| Failed sign-ins | Each refused attempt with the reason (wrong password, unknown user, locked, disabled or expired, password expired), where it came from and the DC. An attempt that two DCs logged counts once |
| Old protocols | Who still uses NTLM, or Kerberos with RC4 or DES, and for which service |
| Lockouts | Each lockout, the computer that caused it, how often it happened, and who unlocked the account |
| Sensitive changes | Admin group membership, accounts that became easier to attack, permissions on the domain and AdminSDHolder, security policies, trusts and cleared logs |
| All changes, and one section per area | Users, groups and members, computers, OUs and GPOs, permissions, policies, DNS records and other objects: what changed, by whom and when |
| Log coverage | How far back each DC's log goes, and which kinds of events were recorded, with the audit setting for each |

Good to know:

- AD Doctor keeps no history of its own. It shows what the domain controllers still have, and says so when a log doesn't reach back far enough. A larger Security log keeps more.
- Changes to OUs, GPOs, permissions and DNS records, and moved objects, are logged only when *Directory Service Changes* is audited and the domain has an auditing entry. *Log coverage* shows what is missing.
- Up to 20,000 events of each kind (100,000 successful sign-ins) are read per DC, newest first. A note says from when on the list is complete.
- Values of changed attributes are not shown, except for names and descriptions, because an attribute can hold a password.

## Insights

![Insights page, Passwords section](docs/images/insights-passwords.jpg)

**Insights** reads the directory, not the event logs, so it works without auditing. It is read-only. Click a number to open the matching report, or a row to open the object.

| Section | What's on it |
|---|---|
| Passwords | Expired, about to end, never expiring and old passwords of all enabled accounts, how many end on each of the next 30 days, and the ones that end next |
| Admins | Everyone in the built-in admin groups, what to look at for each (old password, no sign-in, service account, no pre-authentication), and who was added or removed in the last 90 days |
| Domain policy | Each password, lockout and join setting with a suggested value and the date it last changed, fine-grained policies, and Group Policies changed in the last 30 days |
| OU and GPO map | The OU tree with the policies linked to each OU. Choose an OU to see every policy that reaches it, in winning order, with enforced links and blocked inheritance taken into account |

![Insights page, OU and GPO map](docs/images/insights-gpo-map.jpg)

Good to know:

- The directory stores when a policy setting changed, but not its old value. AD Doctor remembers the values in its own settings file and shows the difference the next time you open the page.
- *See who did it* opens **Activity**, because only the event logs know who made a change.
- The map does not evaluate security filtering or site links for an OU. The *Applied GPOs* view of a user or computer does.

## Reports

![A report of all users with a chart beside it](docs/images/report.jpg)

**Reports** lists objects from the whole domain, without the 1,000-row limit of the search. Pick a report, filter it by text or by OU, double-click a row to open the object, or choose **Export** for a PDF, HTML or CSV file. The chart beside the list counts the rows by a column of your choice; click a bar to see only those rows. The CSV file, and *Show all columns* in the HTML file, also have what doesn't fit on the screen, such as e-mail, location and distinguished name. Reports are read-only.

| Category | Reports |
|---|---|
| Users | All, recently created, about to expire, expired, inactive for 90 days, never signed in, disabled, locked out, without a manager, without an e-mail address, service accounts, recently changed, smart card required, no Kerberos pre-authentication, SID history, exact last sign-in, limited to certain hours or computers |
| Passwords | Details of all users, about to expire, expired, recently changed, older than 180 days, never expires, not required, reversible encryption, must change, can't change |
| Admin accounts | All (nested groups included), with old passwords, inactive, recently added or removed |
| Groups | All, without a manager, empty, security, distribution, recently created or changed, all memberships, nested groups, with a disabled manager |
| Computers | All, servers, inactive, disabled, unsupported operating systems, recently joined, trusted for delegation, never signed in, old computer passwords, BitLocker keys stored or missing, LAPS coverage |
| Organizational units | All with their contents, empty, not protected from deletion, blocking inheritance, with linked GPOs |
| Group Policy | All, all links, not linked, switched off, recently changed, with a WMI filter |
| Contacts | All, without e-mail or phone, recently changed, who are managers |
| Printers | All published printers, color, black-and-white, recently changed |
| Security | Accounts without AES encryption, who can copy all passwords (DCSync), trusts, fine-grained password policies |
| Deleted objects | All, users, groups, computers, OUs and GPOs |

Good to know:

- *Last sign-in* comes from an attribute that domain controllers share only every 9 to 14 days, so it can be two weeks behind. The object view and the report *Exact last sign-in* ask every DC for the exact time.
- The BitLocker and LAPS reports show only whether a key or password is stored and its date, never the secret itself.
- By default only administrators can see deleted objects.
- Text that Excel would run as a formula gets an apostrophe in front in the CSV file.
- In a PDF, a text longer than 12 lines is shortened. The report says so when it happens.

## Object view

![Object view of a locked-out user](docs/images/object-view.jpg)

Open any user, computer, group or GPO from search, a list, a chart or a finding.

- **Header:** status chips (enabled or disabled, locked out, critical and warning counts), number tiles and the fix actions, with the most urgent one highlighted. Every object has *Refresh*, *Copy DN* and *Export* (an HTML report of the object). A GPO also has *Settings report* (needs RSAT) and *Open SYSVOL folder*.
- **Issue cards:** every critical or warning finding explains the problem and, where a fix exists, has the button for it, such as *Unlock now*, *Enable account*, *Reset password* or *Find lockout source*.

![Object view of a computer, with the Device card](docs/images/computer-view.jpg)

| Tab | Shown for | What's on it |
|---|---|---|
| Overview | all | Detail sheet and every check with how to fix it. Computers also get a *Device* card: IP address, who is signed in now, the last signed-in user and last boot. DCs also show their site, global catalog and FSMO roles |
| BitLocker | computers | Recovery keys in AD, search by the Key ID from the recovery screen, reveal a password (logged), live encryption status per volume from the device |
| Logons & lockout | users, computers | lastLogon, badPwdCount, lockout and pwdLastSet from every DC, PDC in bold |
| Member of | users, computers, groups | Nesting tree with circular nesting flagged, and effective Kerberos token groups |
| Members | groups | Direct, nested and primary-group members, and the nested group tree |
| Delegated rights | users, computers, groups | Everything the object may do, directly or through its groups |
| Delegation | domain root, OUs, containers | Who can manage that container, including inherited rights |
| Group Policy | users, computers | Simulated GPO precedence: links, enforced, block inheritance, security filtering, MS16-072, WMI filters, broken links |
| Links / Delegation & filtering / Replication | GPOs | Where it's linked; Read, Apply, Edit and Deny; AD vs SYSVOL version on every DC |
| Security events | users, computers, groups | Lockout source (events 4740, 4771, 4776, 4625, top sources ranked); who changed, reset, disabled or unlocked the account; group membership changes |
| Change history | all | Replication metadata: what changed, when and on which DC; when members were added or removed |
| All attributes | all | Every attribute decoded, with a filter |

## Delegation

![Delegation page with sensitive rights highlighted](docs/images/delegation.jpg)

**Delegation** lists every permission granted on the domain root, OUs, containers and AdminSDHolder: the trustee, the permission, what it applies to and where it was granted.

- **Readable permissions** decoded from the schema, for example *Reset Password*, *Create/delete user objects*, *Write member* or *Full control* on descendant user objects.
- **Sensitive rights highlighted:** full control, reset password, write all properties, change group members, modify permissions or owner, and directory replication.
- **By user:** expand groups, nested ones included, into their user members, so each row names a person, the group the right comes through and the permission.
- **Orphaned SIDs** are labelled so they can be cleaned up.
- **Filters** for trustee, permission and location. Built-in principals and read-only rights stay hidden until you tick the boxes.
- **Deep scan** also reads permissions set directly on every user, group and computer. It is slower in large domains.
- **Export** follows the current view.

Only explicit entries are listed; an inherited entry is shown once, where it was granted. The same data appears on the *Delegated rights* and *Delegation* tabs of the object view.

## DNS

![DNS page, Overview section](docs/images/dns.jpg)

**DNS** reads the Microsoft DNS servers on the domain controllers over WMI.

| Section | What's on it |
|---|---|
| Overview | Servers read, zones, findings and stale records, the findings to fix first, and every DC's host, LDAP SRV and Kerberos SRV record |
| Findings | Every DNS finding with the recommended fix |
| Servers | Forwarders, recursion, scavenging, zone count and version. *Scavenge now* and *Clear cache* |
| Zones | Type, storage (AD or file), dynamic updates, zone transfers, aging and stale A records |
| Records | Every record of a zone with type, data, TTL and timestamp. *Add record* (A, AAAA, CNAME, PTR, MX, TXT, optionally with the matching PTR) and *Delete* |
| Scavenging | Scavenging per server, aging per zone, and the stale A records scavenging would remove |
| Forwarders | Forwarders per server, timeout, root-hint fallback, conditional forwarders |
| Not collected | What could not be read, with the reason |

## DHCP

**DHCP** finds the DHCP servers authorized in Active Directory and reads them through the DHCP Server Management API built into Windows.

| Section | What's on it |
|---|---|
| Overview | Servers read, active scopes, addresses in use, the fullest scope, the findings to fix first and the busiest scopes |
| Findings | Every DHCP finding with the recommended fix |
| Servers | Address, scopes, addresses in use, failover, and whether it is a DC |
| Scopes | Range, state, addresses in use and free, percentage used, failover. *Activate* and *Deactivate* |
| Leases | Name, MAC, state and expiry. *Reserve this address* and *Delete lease* |
| Reservations | MAC, name, description and whether it is in use. *Add reservation* and *Remove* |
| Failover | Each relationship as each partner sees it: mode, state, MCLT and scopes |
| Options | Router, DNS servers, DNS domain and lease time per scope, marked when inherited from the server |
| Not collected | What could not be read, with the reason |

## Microsoft 365

![Microsoft 365: the tenant at a glance](docs/images/m365-overview.jpg)

**Microsoft 365** reads a tenant through Microsoft Graph, points out problems and explains how to fix each one. It is always read-only, also in *Full access* mode: AD Doctor asks only for read permissions, so Microsoft refuses any change made with them. Choose **View sample data** to look around before you set anything up.

Every service opens as a dashboard: how many problems are urgent and which one to start with, the main numbers, charts, and what needs attention. Click a tile or a part of a chart to see exactly the people, mailboxes, sites or devices it counts, and click a finding to see how to fix it. *Back* returns to the dashboard.

![Microsoft 365, Exchange dashboard](docs/images/m365-exchange.jpg)

![Microsoft 365, detailed report of all users](docs/images/m365-report.jpg)

| Section | What it checks and shows |
|---|---|
| Overview | The whole tenant at a glance: a card per service with its numbers, findings and what needs attention. Every number opens the list behind it. Also Microsoft outages, Secure Score and what to fix first |
| Findings | Every finding, grouped by service and filtered by severity, with why it matters, the steps to fix it, who or what is affected, and a button to the right admin center |
| Find a user | Search any account and see its problems across all services: blocked or failing sign-in, risk, MFA, licenses, sync errors, full mailbox or OneDrive, non-compliant devices. Also the profile, manager, groups, licenses, sign-ins, activity, changes and undelivered mail of the person |
| Detailed reports | About 190 lists: users, passwords, MFA, admins, guests, licenses and renewals, groups and members, Teams, mailboxes, sites, devices, apps and their permissions, sign-ins and changes. Each list can be filtered, counted by department, license, country and more, shown with other columns and exported as PDF, HTML or CSV. *Trend* shows how a number changed over the days on which AD Doctor read the tenant |
| Entra ID | MFA and legacy authentication policies, admins without MFA, number of Global Administrators, synced or unused admins, inactive users and guests, risky users, consent and guest settings, directory sync, expiring app secrets, app permissions |
| Exchange | Full mailboxes; SPF, DKIM and DMARC of every mail domain |
| Mailbox access | Who can open or send from which mailbox (Full Access, Send As, Send on Behalf), shared mailboxes and their members, forwarding, inbox rules that forward, mail flow rules, connectors, POP3 and IMAP4, and who changed permissions. Read on request, see [Mailbox access](#mailbox-access) |
| SharePoint | Anyone links, resharing, legacy authentication, idle sessions, full and unused sites |
| Site access | Who can open each SharePoint site, shared files and folders, links that work for anyone, outsiders with access. Read on request, for one site or many. The other pages stay usable meanwhile. Sites with hundreds of thousands of files are read in steps: the libraries first, then shared files as they are found, links for anyone before the rest. *Continue* goes on where a read stopped, and the page says when a list is not complete |
| OneDrive | Full OneDrives, files of disabled or deleted users, retention time |
| Teams | Teams without an active owner, with one owner, public or unused |
| Intune | Non-compliant, unencrypted, jailbroken, outdated and silent devices, compliance policies, Apple push certificate and app tokens |
| Licenses | Expired and used-up subscriptions, assignment errors, licenses on disabled users |
| Sign-ins | The last 7 days: per day, by country and app, why sign-ins fail and what to do, people with the most failures, password spraying, risky and legacy sign-ins, sign-ins from unusual places |
| Audit log | Who changed what in Entra ID over 30 days: admin roles, security settings, app consent, passwords and MFA, users, groups, devices |
| Usage | Active people per service and day, activity per person (mail, Teams, files), SharePoint page views, licensed people who use nothing |
| Email traffic | Mail per day, top senders and receivers, failed, quarantined and junk mail, who gets the most spam and where it comes from |
| External sharing | Who shares files outside, guests with their last sign-in, teams with guests |
| Security alerts | Alerts from Microsoft Defender and Entra ID Protection with the recommended actions |
| Service health | Current incidents and advisories from Microsoft |
| Secure Score | Microsoft's own recommendations with their steps, including Exchange and Teams policies that no read-only permission covers |
| Not collected | What could not be read, with the reason |

### Set up once per tenant

1. In the [Entra admin center](https://entra.microsoft.com), open *App registrations > New registration*. Name it AD Doctor and keep *Single tenant*.
2. Under *Redirect URI*, choose *Public client/native (mobile & desktop)* and enter `http://localhost`. No client secret is needed.
3. Copy the *Application (client) ID* into AD Doctor and enter the tenant's domain name.
4. Sign in the first time as a Global Administrator and tick *Consent on behalf of your organization*. After that, use an account with only the **Global Reader** and **Reports Reader** roles.

Permissions asked for (delegated): `Directory.Read.All`, `Policy.Read.All`, `AuditLog.Read.All`, `IdentityRiskyUser.Read.All`, `Reports.Read.All`, `SecurityEvents.Read.All`, `ServiceHealth.Read.All`, `SharePointTenantSettings.Read.All`, `DeviceManagementManagedDevices.Read.All`, `DeviceManagementConfiguration.Read.All`, `DeviceManagementServiceConfig.Read.All`, `SecurityAlert.Read.All`, `ExchangeMessageTrace.Read.All`, `Sites.Read.All`.

`Sites.Read.All` gives the names and addresses of SharePoint sites, which Microsoft leaves out of its usage report. It would also allow reading the files in sites that the account can open; AD Doctor never does: *Site access* looks at the names of files and folders and who they are shared with, not at what is in them. Sites that the account can't open show their type and ID.

If you set the app up with an older version, sign in once more as a Global Administrator to approve the last three.

Optional, for failed and quarantined mail under *Email traffic*: Microsoft's message trace has to be switched on once per tenant. An administrator runs this in PowerShell, and it can take a few hours to work:

```powershell
Connect-MgGraph -Scopes "Application.ReadWrite.All"
New-MgServicePrincipal -AppId 8bd644d1-64a1-4d4b-ae52-2e0cbf64e373
```

### More than one tenant

AD Doctor keeps a list of tenants, for example one per customer. Each tenant needs its own app registration, set up once as described above.

![Microsoft 365, the list of saved tenants](docs/images/m365-tenants.jpg)

- **Add tenant** on the Microsoft 365 page saves a name, the tenant and its application ID. *Edit* changes them, and *Remove* forgets the tenant and the numbers behind its trends on this computer.
- **Switch** with the button that shows the tenant's name, at the top of the results. AD Doctor asks you to sign in to the other tenant, then closes the first one and reads the new one.
- One tenant is open at a time. The sign-in and everything that was read belong to that tenant only and are dropped when you switch, so data of two customers never mixes. Trends are kept per tenant.

### Mailbox access

Microsoft Graph has no read-only access to mailbox permissions, so this part uses Microsoft's own Exchange Online PowerShell module. AD Doctor runs a script with `Get-` and `Search-` commands only. The app registration needs no further permission.

1. Install the module once, in Windows PowerShell: `Install-Module -Name ExchangeOnlineManagement -Scope CurrentUser`
2. Open *Mailbox access* and choose *Read from Exchange*. A PowerShell window opens, and Microsoft asks you to sign in once more.

Global Reader covers most of it. Send As and inbox rules can need the Exchange Administrator role, and changes of permissions the right to search the audit log. What the account may not read is listed under *Not collected*. Every mailbox is asked on its own, so hundreds of mailboxes take several minutes.

### Good to know

- Sign-ins, last sign-in dates and MFA registration need Entra ID P1, and risky users need P2. Without the license they are listed under *Not collected*, and *Find a user* shows the last use of mail, Teams, OneDrive or SharePoint instead of the last sign-in.
- Shared mailboxes are not reported for blocked sign-in, because that is normal for them. When Microsoft's mailbox report doesn't say which mailboxes are shared, a blocked account that has a mailbox but no license counts as one.
- Mailbox, OneDrive, SharePoint and Teams usage comes from Microsoft's reports, which are about two days behind.
- Large tenants: the newest 20,000 sign-ins, 20,000 audit events and 50,000 messages are read. *Not collected* says when there were more.
- *Site access* covers the sites that the signed-in account can open. Microsoft shows every permission only to owners of a site; others see their own.
- *Unusual sign-ins* compares the countries of the last 7 days. Travel, a VPN or a phone network abroad looks the same as an attacker.
- Group members are read for every group. A tenant with thousands of large groups takes longer the first time; if some could not be read completely, *Not collected* says so.
- Microsoft hides the names of people and sites in usage reports by default. AD Doctor then says so instead of listing codes. To show them: Microsoft 365 admin center > Settings > Org settings > Services > Reports, and clear the box that conceals names.
- Admin roles that are only *eligible* in Privileged Identity Management are not counted.
- The national clouds (US Government, China) are not supported.

## Fix actions

Available in *Full access* mode:

| Object | Actions |
|---|---|
| User | Unlock, Reset password (strong-password generator, must change at next logon, unlock), Enable/Disable, Add to group, Remove from group |
| Computer | Enable/Disable, Add to group, Remove from group |
| Group | Add member, Remove member (works on groups of any size) |
| DNS | Add record (with optional PTR), Delete record, Scavenge now, Clear server cache |
| DHCP | Activate or deactivate a scope, Add reservation (also from a lease), Remove reservation, Delete lease |

- Every change asks for confirmation or opens its own dialog before anything is written. The one exception is **Unlock** on an account that is locked out right now.
- Records a zone depends on (SOA, and NS at the zone root) cannot be deleted. Deleting a service locator record or a DC's host record shows an extra warning. Reservations in a failover scope come with a reminder to replicate the scope to the partner.
- Each change is logged to `logs\actions_YYYY-MM.log` next to the EXE, or to `%LOCALAPPDATA%\ADDoctor\logs` if that folder is read-only. The Microsoft Store version logs to its own app data folder. Viewing a BitLocker recovery password is logged too.

## Permissions

| Feature | What's needed |
|---|---|
| Dashboard, Insights, Reports, object view, Delegation | Any domain user (read access) |
| LAPS and fine-grained policy details, also in Insights and Reports | Delegated read rights |
| Deleted objects | Domain Admins by default |
| BitLocker recovery keys | Read access to `msFVE-RecoveryInformation` (Domain Admins by default) |
| BitLocker live status | Device online, WMI/RPC (port 135) reachable, local admin on the device |
| Device card (signed-in and last user) | Same as BitLocker live status. If the device can't be reached, the last user comes from Kerberos events (4768) on the DCs, which needs Event Log Readers and "Audit Kerberos Authentication Service" |
| Activity, lockout list, Security events | Event Log Readers (or admin) on the DCs, Remote Event Log Management allowed through the firewall, auditing turned on |
| Fix actions | The matching delegated rights in AD |
| GPO settings report | RSAT Group Policy Management |
| DNS page and checks | DnsAdmins or administrator on the DNS servers. Changes need the same |
| DHCP page and checks | DHCP Users on each server to read, DHCP Administrators to change. DHCP is always read as the Windows account AD Doctor runs as, even when you connect with other credentials; use `runas /netonly` to use another account |
| Microsoft 365 | Global Reader and Reports Reader in the tenant, and the app registration above |
| Health | Read access for most checks. Administrator rights on the DCs for the service, LDAP signing, SMBv1 and backup checks. On a DC itself, start AD Doctor with *Run as administrator* |

Network ports: LDAP 389 and SMB 445 (SYSVOL) to the DCs, plus RPC for event logs, DNS (WMI) and DHCP. Microsoft 365 uses HTTPS to `login.microsoftonline.com`, `graph.microsoft.com` and `*.office.com` (report downloads).

## Build from source

Double-click **`build.bat`**. It uses the C# compiler that comes with Windows and writes **`bin\ADDoctor.exe`**, a single file you can copy anywhere.

You can also open `ADDoctor.csproj` in Visual Studio 2019 or later, or run `dotnet build -c Release`.

### Releases

Releases are built by GitHub Actions. Set `AssemblyVersion` and `AssemblyFileVersion` in `src\Program.cs` to the new number (for example `2.8.0.0`), then run **Build and release** from the Actions tab with that version, or push a tag such as `v2.8.0`. The workflow stops if the numbers don't match, so the EXE always reports the version it was released as. It compiles the app on Windows and attaches `ADDoctor.exe` to the release.

The branding text (company name, copyright) lives in the `Brand` class in `src\Program.cs`. The company name appears at the bottom right of the window; the title bar shows the version and the update status.

## Reporting a problem

Open an issue with what you clicked, what you expected and what happened. For Health, DNS or DHCP, include the *Not collected* list if there is one.

## Extending

- Each object view tab is a class that implements `IDetailPage` (`src\Ui\Pages.cs`). Write the class and add it to `PageRegistry.Pages`.
- Dashboard data comes from `DashboardService` and is drawn by `DashboardView`. The charts in `Charts.cs` take any list of `DashItem`.
- Reports are defined in `src\ReportService.cs` and `src\ReportsMore.cs`: a title, the columns, an LDAP filter and a rule. `tests\run-report-tests.bat` checks them without a domain.
- Activity: the event log queries are in `src\ActivityService.cs`, and the rules that turn events into lines are in `src\ActivityModel.cs`. `tests\run-activity-tests.bat` checks the rules without a domain.
- Health checks are collected in `src\Audit` and `src\Network\NetChecks.cs`. Each finding has a stable ID that `src\Compliance\Frameworks.cs` maps to framework controls.
- Microsoft 365 checks are in `src\Cloud\CloudChecks.cs`. Add the data to `CloudCollector.cs`, an example to `SampleTenant.cs`, and the finding's ID to `tests\CloudTests.cs`; `tests\run-tests.bat` runs the tests.
- Pictures: `tests\ui-preview.bat` draws the main pages from sample data into `bin\preview`, light and dark, without a domain. The pictures in `docs\images` come from there.
- Colours are named theme brushes in `Theme.cs`.

## Project layout

```
build.bat / ADDoctor.csproj
src/
  Program.cs            entry point, command-line switches, branding
  AdConnection.cs       binding, DCs, PDC, policy, LDAP helpers
  AdSearch.cs           search and quick lists
  UserAnalyzer.cs       user and computer checks
  GroupAnalyzer.cs      membership, nesting, group checks
  GpoAnalyzer.cs        GPO inventory, precedence, filtering, SYSVOL
  DelegationAnalyzer.cs delegated permissions decoded from the schema
  BitLockerService.cs   BitLocker recovery keys in AD and live volume status
  EventAnalyzer.cs      DC Security log queries
  DeviceInfo.cs         a computer's IP address and signed-in users (DNS, WMI, DC Kerberos events)
  UpdateCheck.cs        start-up check of the latest GitHub release (portable EXE only)
  AppPackage.cs         Microsoft Store install or portable EXE, and where settings and logs go
  DashboardService.cs   domain-wide statistics
  ReportService.cs      the reports: filters, rules and rows
  ExportTable.cs        a list on its way to a file
  TablePdf.cs           PDF report, written with PdfWriter.cs
  TableHtml.cs          HTML report
  CsvText.cs            CSV text
  AdActions.cs          fix actions and the action log
  AdDecode.cs, ObjectDetails.cs, Models.cs
  Network/
    DnsService.cs       DNS over WMI: servers, zones, records, changes
    DhcpApi.cs          DHCP Server Management API (dhcpsapi.dll)
    DhcpService.cs      DHCP servers, scopes, leases, reservations, failover, changes
    NetChecks.cs        DNS and DHCP findings
  ActivityService.cs    reads the Security logs of all DCs for the Activity page
  ReportsMore.cs        more reports: links, trusts, deleted objects, BitLocker, LAPS
  InsightService.cs     passwords, admins, domain policy and GPO map for the Insights page
  ActivityModel.cs      turns events into sign-ins, lockouts and changes
  Audit/
    AuditCollector.cs   read-only health check over LDAP, WMI and SYSVOL
    AuditModel.cs       data model and finding rules
    AuditService.cs     runs the health check on the current connection
  Compliance/
    ComplianceEngine.cs pass / fail / not assessed per control, thresholds
    Frameworks.cs       frameworks, controls and the checks mapped to each
  Cloud/
    CloudSession.cs     Microsoft 365 sign-in in the browser, the list of read permissions
    SavedTenants.cs     the list of saved tenants
    GraphClient.cs      Microsoft Graph, GET requests only
    CloudCollector.cs   reads the tenant part by part
    CloudChecks.cs      Microsoft 365 findings, and the checks for one user
    CloudActivity.cs    sign-ins, audit log, usage, mail flow and alerts: data, reading and checks
    CloudDashboards.cs  the numbers and charts of each dashboard
    CloudSecurity.cs    lists of alerts, Secure Score and service health
    CloudModel.cs       data model
    CloudReports.cs     the detailed reports and the cards of the Overview
    CloudDirectory.cs   groups, devices, apps and their permissions
    CloudPatterns.cs    unusual sign-ins and the daily counts behind the trends
    CloudExchange.cs    mailbox access: findings and rules
    ExchangeReader.cs   reads mailbox access with Microsoft's Exchange Online PowerShell module
    SiteAccess.cs       who can open SharePoint sites, files and folders
    PublicDns.cs        SPF, DKIM and DMARC lookups
    SampleTenant.cs     invented tenant for the sample view and the tests
    SampleAccess.cs     mailbox access, site access and trends of the sample
  Ui/
    MainWindow.cs       shell: sidebar, results, object view, actions
    ModelPage.cs        first-start question: on-premises, cloud or hybrid
    DashboardView.cs    dashboard
    AuditView.cs        Health page
    ComplianceView.cs   Health > Compliance
    DnsView.cs          DNS page
    DhcpView.cs         DHCP page
    CloudPage.cs        Microsoft 365 setup, sign-in and progress
    CloudView.cs        Microsoft 365 results
    CloudDash.cs        draws a Microsoft 365 dashboard
    CloudBirdsEye.cs    the tenant at a glance
    CloudReportsView.cs Microsoft 365 detailed reports
    CloudAccessView.cs  mailbox access and site access
    CloudInsights.cs    trends, alerts and one user's activity in Microsoft 365
    TrendChart.cs       line chart over days
    SectionPage.cs      page with a section menu, shared by DNS, DHCP, Activity, Insights, Reports and Microsoft 365
    ActivityView.cs     Activity page
    InsightsView.cs     Insights page
    ReportsView.cs      Reports page
    ExportFile.cs       Export button and menu for any table
    NetDialogs.cs       zone/scope picker, new record, new reservation
    Pages.cs            object view tabs (IDetailPage)
    ObjectKpis.cs       number tiles in the object view
    DelegationView.cs   Delegation page and tabs
    Charts.cs           donut, legend and bar charts
    Controls.cs         UI helpers, data grid rows
    FillPanel.cs, MasonryPanel.cs, WindowFit.cs  layout of cards, window size on small screens
    Dialogs.cs          themed dialogs: confirm, connect, password, pickers
    Theme.cs, Styles.cs themes, control templates, settings
    HtmlReport.cs       object HTML export
tests/                  tests of the reports, their export, Activity and the Microsoft 365 checks, and the page pictures
```
