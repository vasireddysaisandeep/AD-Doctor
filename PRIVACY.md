# AD Doctor privacy policy

AD Doctor is published by Parityfox Services LLP.

**AD Doctor does not collect, send or share any personal data.** It has no telemetry, no analytics and no account, and it does not contact Parityfox or any other internet service.

What it does on your computer:

- **Reads your directory.** It reads Active Directory, DNS and DHCP on the domain you connect to, with the Windows account you run it as (or the account you type in). That data is shown in the app and stays inside your network.
- **Stores settings locally.** Your theme, read-only choice, last server and the Health check history (finding counts per run) are saved in `%LOCALAPPDATA%\ADDoctor` on your computer.
- **Logs your changes locally.** Every change you make in Full access mode is written to an action log on your computer, so you have a record of what was changed.
- **Saves files only when you ask.** CSV and HTML exports are written where you choose.

You can delete all of it by removing the `%LOCALAPPDATA%\ADDoctor` folder.

Questions: open an issue at https://github.com/vasireddysaisandeep/AD-Doctor/issues.
