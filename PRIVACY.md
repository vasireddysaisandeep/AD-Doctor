# AD Doctor privacy policy

AD Doctor is published by Parityfox Services LLP.

**AD Doctor does not collect, send or share any personal data.** It has no telemetry, no analytics and no AD Doctor account, and it does not contact Parityfox.

**Update check.** The portable `ADDoctor.exe` asks GitHub for the number of the latest release when it starts. The request carries only the AD Doctor version; like any web request, GitHub also sees your IP address. Start it with `/noupdatecheck` to turn this off. The Microsoft Store version does not do this check: the Store updates it.

**Microsoft 365.** Only if you sign in on the Microsoft 365 page, AD Doctor reads your tenant directly from Microsoft (Microsoft Graph) with read-only permissions. You sign in on Microsoft's own page in your browser, so AD Doctor never sees the password. This includes profile details of accounts (such as department, manager, phone number and when the password was last changed, never the password), group members, devices, app registrations, who signed in from where, changes in the audit log, how much each person uses a service, and the sender, recipient and subject of recent messages. It also reads the names and addresses of SharePoint sites; the permission for that would allow reading files too, but AD Doctor never does. If you open *Site access* and read a site, it also reads the names of files and folders and who they are shared with. If you choose *Read from Exchange* under *Mailbox access*, it runs Microsoft's Exchange Online PowerShell module on your computer, where you sign in again, and reads who has access to which mailbox, forwarding, rules that forward, mail flow rules and connectors. It never reads the content of mail, chats or files. What it reads and the sign-in are kept in memory and are gone when you sign out, switch to another tenant or close the app. To check mail domains it looks up their public DNS records through the DNS servers of your computer.

What it does on your computer:

- **Reads your directory.** It reads Active Directory, DNS and DHCP on the domain you connect to, with the Windows account you run it as (or the account you type in). That data is shown in the app and stays inside your network.
- **Stores settings locally.** Your theme, your choice of on-premises, cloud or hybrid, read-only choice, last server, the Microsoft 365 tenants you saved (the name you gave them, domain name, tenant ID and the ID of the app registration; never a password or sign-in), the Health check history (finding counts per run) and how many rows each Microsoft 365 report had per day (numbers only, no names) are saved in `%LOCALAPPDATA%\ADDoctor` on your computer.
- **Logs your changes locally.** Every change you make in Full access mode is written to an action log on your computer, so you have a record of what was changed.
- **Saves files only when you ask.** PDF, HTML and CSV exports are written where you choose.

You can delete the settings by removing the `%LOCALAPPDATA%\ADDoctor` folder. The portable version keeps its action log in a `logs` folder next to the program, or in the same folder as the settings if it can't write there. The Microsoft Store version keeps both in its own app data, which Windows removes when you uninstall it.

Questions: open an issue at https://github.com/vasireddysaisandeep/AD-Doctor/issues.
