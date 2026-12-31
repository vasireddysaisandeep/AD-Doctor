using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ADDoctor.Cloud
{
    /// <summary>One mailbox as Exchange Online describes it.</summary>
    public class ExchangeBox
    {
        public string Upn, Address, Name, Kind, ForwardTo;      // Kind: "User", "Shared", "Room", "Equipment", ...
        public bool ForwardOutside, KeepsCopy, Hidden, Hold, Archive;
        public bool? Audited, Pop, Imap, Web, Mobile;           // null: could not be read
        public DateTime? Created;
        public CloudUser User;                                  // null when the account isn't in Entra ID
        public List<MailAccess> Access = new List<MailAccess>();
        public List<ForwardRule> Rules = new List<ForwardRule>();
        public bool Shared { get { return Kind == "Shared"; } }
    }

    /// <summary>What one person or group may do with a mailbox of somebody else.</summary>
    public class MailAccess
    {
        public const string Full = "Full Access", SendAs = "Send As", Behalf = "Send on Behalf";
        public ExchangeBox Box;
        public string Right, Name, Address;                     // Address: sign-in name when it is known
        public bool Group, Gone;                                // Gone: the account was deleted, only its ID is left
        public CloudUser User;
        public string State { get { return Gone ? "Deleted" : Group ? "Group" : User == null ? "Not known" : User.Enabled ? "Active" : "Blocked"; } }
    }

    public class ForwardRule { public ExchangeBox Box; public string Name; public List<string> To = new List<string>(); public bool Enabled, Outside, Deletes; }
    public class TransportRule { public string Name, State, Mode, Description; public int Priority; public List<string> To = new List<string>(); }
    public class MailConnector { public string Name, Direction, Type, Detail; public bool Enabled; public bool? Tls; }
    public class AccessChange { public DateTime When; public string Who, Mailbox, Person, Right; public bool Added, System; }

    public class ExchangeData
    {
        public DateTime Read;                                   // UTC
        public string TenantId;
        public string[] Lines;                                  // as they came, so they can be joined to a tenant that is read again
        public List<ExchangeBox> Boxes = new List<ExchangeBox>();
        public List<TransportRule> Rules;                       // null: could not be read
        public List<MailConnector> Connectors;
        public List<AccessChange> Changes;                      // newest first
        public string AutoForward;                              // the tenant's rule for automatic forwarding to outside
        public bool RulesRead;                                  // inbox rules
        public IEnumerable<MailAccess> Access { get { return Boxes.SelectMany(b => b.Access); } }
        public IEnumerable<ForwardRule> Forwards { get { return Boxes.SelectMany(b => b.Rules); } }
    }

    public partial class CloudData { public ExchangeData Exchange; }     // null until "Mailbox access" was read

    /// <summary>
    /// Mailbox permissions, forwarding and mail rules. Microsoft Graph has no read-only access to them, so they come from Microsoft's own
    /// Exchange Online PowerShell module. The script below runs Get- and Search- commands only, and loads no others.
    /// </summary>
    public static class ExchangeReader
    {
        public const string Install = "Install-Module -Name ExchangeOnlineManagement -Scope CurrentUser";
        const string Prefix = "Mailbox access: ";
        public const int ChangeDays = 90;

        /// <summary>Each result is one line: "AD|" and JSON. "SAY|" is progress.</summary>
        public const string Script = @"
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
function Row($kind, $values) { $values['k'] = $kind; [Console]::Out.WriteLine('AD|' + (ConvertTo-Json $values -Compress -Depth 4)) }
function Say($text) { [Console]::Out.WriteLine('SAY|' + $text); [Console]::Error.WriteLine($text) }
function Part($name, $work) { try { & $work } catch { Row 'error' @{ what = $name; why = [string]$_.Exception.Message } } }
function Day($value) { if ($value) { ([datetime]$value).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture) } }
function Texts($values) { , [string[]]@($values | Where-Object { $_ } | ForEach-Object { [string]$_ }) }

if (-not (Get-Module -ListAvailable -Name ExchangeOnlineManagement)) { Row 'nomodule' @{}; exit }
[Console]::Error.WriteLine('AD Doctor reads mailbox permissions with Microsoft''s Exchange Online module. It only reads. Close this window to stop.')
Say 'Waiting for you to sign in to Exchange Online'
try {
    Import-Module ExchangeOnlineManagement
    $connect = @{ ShowBanner = $false; CommandName = @('Get-InboxRule', 'Get-TransportRule', 'Get-InboundConnector', 'Get-OutboundConnector', 'Get-HostedOutboundSpamFilterPolicy', 'Search-UnifiedAuditLog') }
    if ($env:ADDOCTOR_UPN) { $connect['UserPrincipalName'] = $env:ADDOCTOR_UPN }
    if ((Get-Command Connect-ExchangeOnline).Parameters.ContainsKey('DisableWAM')) { $connect['DisableWAM'] = $true }
    Connect-ExchangeOnline @connect
}
catch { Row 'fatal' @{ why = [string]$_.Exception.Message }; exit }
try {
    $info = Get-ConnectionInformation | Select-Object -First 1
    Row 'tenant' @{ id = [string]$info.TenantID; user = [string]$info.UserPrincipalName }
    if ($env:ADDOCTOR_TENANT -and $info.TenantID -and [string]$info.TenantID -ne $env:ADDOCTOR_TENANT) { exit }

    Say 'Reading mailboxes'
    Part 'Recipients' { Get-EXORecipient -ResultSize Unlimited -Properties Guid, DisplayName, PrimarySmtpAddress | ForEach-Object { Row 'recipient' @{ id = [string]$_.ExternalDirectoryObjectId; guid = [string]$_.Guid; name = [string]$_.Name; show = [string]$_.DisplayName; mail = [string]$_.PrimarySmtpAddress; type = [string]$_.RecipientTypeDetails } } }
    $boxes = @()
    try { $boxes = @(Get-EXOMailbox -ResultSize Unlimited -PropertySets Minimum, Delivery, Archive, Hold, Audit, AddressList -Properties WhenCreated) }
    catch { Row 'fatal' @{ why = [string]$_.Exception.Message }; exit }
    foreach ($m in $boxes) {
        Row 'mailbox' @{ upn = [string]$m.UserPrincipalName; id = [string]$m.ExternalDirectoryObjectId; mail = [string]$m.PrimarySmtpAddress; name = [string]$m.DisplayName; type = [string]$m.RecipientTypeDetails;
            forward = [string]$m.ForwardingAddress; smtp = [string]$m.ForwardingSmtpAddress; keep = [bool]$m.DeliverToMailboxAndForward; behalf = (Texts $m.GrantSendOnBehalfTo); hidden = [bool]$m.HiddenFromAddressListsEnabled;
            hold = [bool]$m.LitigationHoldEnabled; archive = [string]$m.ArchiveStatus; audit = $m.AuditEnabled; created = (Day $m.WhenCreated) }
    }
    Part 'Mail protocols' { Get-EXOCASMailbox -ResultSize Unlimited | ForEach-Object { Row 'cas' @{ mail = [string]$_.PrimarySmtpAddress; pop = $_.PopEnabled; imap = $_.ImapEnabled; owa = $_.OWAEnabled; eas = $_.ActiveSyncEnabled } } }

    Say 'Reading mail flow rules and connectors'
    Part 'Mail flow rules' { Get-TransportRule -ResultSize Unlimited | ForEach-Object { Row 'transport' @{ name = [string]$_.Name; state = [string]$_.State; mode = [string]$_.Mode; priority = [int]$_.Priority; text = [string]$_.Description; to = (Texts (@($_.RedirectMessageTo) + @($_.BlindCopyTo) + @($_.CopyTo) + @($_.AddToRecipients))) } }; Row 'read' @{ what = 'transport' } }
    Part 'Connectors' {
        Get-InboundConnector | ForEach-Object { Row 'connector' @{ name = [string]$_.Name; way = 'In'; type = [string]$_.ConnectorType; on = [bool]$_.Enabled; tls = $_.RequireTls; detail = (Texts (@($_.SenderDomains) + @($_.SenderIPAddresses))) } }
        Get-OutboundConnector | ForEach-Object { Row 'connector' @{ name = [string]$_.Name; way = 'Out'; type = [string]$_.ConnectorType; on = [bool]$_.Enabled; tls = [bool]$_.TlsSettings; detail = (Texts (@($_.RecipientDomains) + @($_.SmartHosts))) } }
        Row 'read' @{ what = 'connector' }
    }
    Part 'Rule for automatic forwarding' { $p = Get-HostedOutboundSpamFilterPolicy | Where-Object { $_.IsDefault } | Select-Object -First 1; Row 'autoforward' @{ mode = [string]$p.AutoForwardingMode } }
    Part 'Changes of mailbox permissions' {
        Say 'Reading changes of mailbox permissions'
        $session = [guid]::NewGuid().ToString()
        for ($page = 0; $page -lt 10; $page++) {
            $found = @(Search-UnifiedAuditLog -StartDate (Get-Date).ToUniversalTime().AddDays(-$$DAYS$$) -EndDate (Get-Date).ToUniversalTime() -Operations 'Add-MailboxPermission', 'Remove-MailboxPermission', 'Add-RecipientPermission', 'Remove-RecipientPermission' -SessionId $session -SessionCommand ReturnLargeSet -ResultSize 5000)
            foreach ($e in $found) { Row 'change' @{ data = [string]$e.AuditData } }
            if ($found.Count -lt 5000) { break }
        }
        Row 'read' @{ what = 'change' }
    }

    # permissions and inbox rules are asked per mailbox. A command the account may not run fails for every mailbox, so it is tried a few times only
    $bad = @{}; $good = @{}; $why = @{}
    function Try-One($name, $work) {
        if ($bad[$name] -ge 5 -and -not $good[$name]) { return }
        try { & $work; $good[$name] = 1 + $good[$name] } catch { $bad[$name] = 1 + $bad[$name]; $why[$name] = [string]$_.Exception.Message }
    }
    $n = 0
    foreach ($m in $boxes) {
        $n++
        if ($n -eq 1 -or $n % 5 -eq 0) { Say ('Reading permissions: mailbox ' + $n + ' of ' + $boxes.Count) }
        $id = [string]$m.UserPrincipalName
        Try-One 'Full Access' { Get-EXOMailboxPermission -Identity $id | Where-Object { -not $_.Deny -and -not $_.IsInherited -and $_.User -ne 'NT AUTHORITY\SELF' } | ForEach-Object { Row 'access' @{ upn = $id; who = [string]$_.User; rights = (Texts $_.AccessRights) } } }
        Try-One 'Send As' { Get-EXORecipientPermission -Identity $id | Where-Object { [string]$_.AccessControlType -ne 'Deny' -and $_.Trustee -ne 'NT AUTHORITY\SELF' } | ForEach-Object { Row 'access' @{ upn = $id; who = [string]$_.Trustee; rights = (Texts $_.AccessRights) } } }
        if (@('UserMailbox', 'SharedMailbox') -contains [string]$m.RecipientTypeDetails) {
            Try-One 'Inbox rules' { Get-InboxRule -Mailbox $id -WarningAction SilentlyContinue | Where-Object { $_.ForwardTo -or $_.RedirectTo -or $_.ForwardAsAttachmentTo } | ForEach-Object { Row 'rule' @{ upn = $id; name = [string]$_.Name; on = [bool]$_.Enabled; to = (Texts (@($_.ForwardTo) + @($_.RedirectTo) + @($_.ForwardAsAttachmentTo))); deletes = [bool]$_.DeleteMessage } } }
        }
    }
    if ($good['Inbox rules']) { Row 'read' @{ what = 'rule' } }
    foreach ($name in $bad.Keys) { Row 'error' @{ what = $name; why = ('' + $bad[$name] + ' of ' + $boxes.Count + ' mailboxes could not be read' + $(if (-not $good[$name]) { ', so the rest was skipped' }) + '. ' + $why[$name]) } }
    Row 'done' @{}
}
catch { Row 'fatal' @{ why = [string]$_.Exception.Message } }
finally { try { Disconnect-ExchangeOnline -Confirm:$false | Out-Null } catch { } }
";

        // ------------------------------------------------------------ running it

        /// <summary>Runs the script in Windows PowerShell and gives back its result lines. The window stays visible, because Microsoft's sign-in needs one.</summary>
        public static string[] Run(string upn, string tenantId, Action<string> progress, CancellationToken cancel)
        {
            string dir = Path.Combine(Path.GetTempPath(), "ADDoctor-" + Guid.NewGuid().ToString("N")), file = Path.Combine(dir, "read-exchange.ps1");
            Directory.CreateDirectory(dir);
            List<string> lines = new List<string>();
            try
            {
                File.WriteAllText(file, Script.Replace("$$DAYS$$", ChangeDays.ToString(CultureInfo.InvariantCulture)), new UTF8Encoding(true));
                ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoLogo -NoProfile -ExecutionPolicy RemoteSigned -STA -File \"" + file + "\"") { UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
                i.EnvironmentVariables["ADDOCTOR_UPN"] = upn ?? "";
                i.EnvironmentVariables["ADDOCTOR_TENANT"] = tenantId ?? "";
                using (Process p = Process.Start(i))
                using (cancel.Register(delegate { try { p.Kill(); } catch (Exception) { } }))   // it may have ended already
                {
                    string l;
                    while ((l = p.StandardOutput.ReadLine()) != null)
                        if (l.StartsWith("AD|", StringComparison.Ordinal)) lines.Add(l.Substring(3));
                        else if (l.StartsWith("SAY|", StringComparison.Ordinal)) progress(l.Substring(4));
                    p.WaitForExit();
                }
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            cancel.ThrowIfCancellationRequested();
            Check(lines, tenantId);
            return lines.ToArray();
        }

        /// <summary>Throws with an explanation when the read did not get through.</summary>
        public static void Check(IEnumerable<string> lines, string tenantId)
        {
            bool done = false;
            foreach (JNode n in lines.Select(JNode.Parse))
                switch (n["k"].Str)
                {
                    case "nomodule": throw new InvalidOperationException("Microsoft's Exchange Online module isn't installed on this PC. Open Windows PowerShell and run:\n" + Install);
                    case "fatal": throw new InvalidOperationException("Exchange Online could not be read. " + n["why"].Str);
                    case "tenant":
                        if (!string.IsNullOrEmpty(tenantId) && !string.IsNullOrEmpty(n["id"].Str) && !n["id"].Str.Equals(tenantId, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("You signed in to Exchange Online of another tenant (" + n["user"].Str + "). Use an account of the tenant that is open in AD Doctor.");
                        break;
                    case "done": done = true; break;
                }
            if (!done) throw new InvalidOperationException("The PowerShell window closed before everything was read.");
        }

        // ------------------------------------------------------------ joining it to the tenant

        static string KindOf(string type)
        {
            switch (type)
            {
                case "UserMailbox": return "User";
                case "SharedMailbox": return "Shared";
                case "RoomMailbox": return "Room";
                case "EquipmentMailbox": return "Equipment";
                default: return string.IsNullOrEmpty(type) ? "Other" : CloudText.Words(type.EndsWith("Mailbox", StringComparison.Ordinal) ? type.Substring(0, type.Length - 7) : type);
            }
        }

        /// <summary>An address out of "smtp:a@b.com", "\"Name\" [SMTP:a@b.com]" or plain "a@b.com"; null when there is none (an Exchange name).</summary>
        public static string AddressIn(string s)
        {
            s = s ?? "";
            int i = s.IndexOf("SMTP:", StringComparison.OrdinalIgnoreCase);
            if (i >= 0) s = s.Substring(i + 5).TrimEnd(']', ' ');
            s = s.Trim('"', ' ');
            return s.IndexOf('@') > 0 && s.IndexOf(' ') < 0 && s.IndexOf('/') < 0 ? s : null;
        }

        class Known { public string Name, Mail; public bool Group; }

        /// <summary>Adds what the script read to a tenant, and works the findings out again. Can be repeated.</summary>
        public static void Apply(CloudData d, string[] lines, DateTime read)
        {
            ExchangeData x = new ExchangeData { Read = read, Lines = lines, TenantId = d.TenantId };
            Dictionary<string, CloudUser> users = new Dictionary<string, CloudUser>(StringComparer.OrdinalIgnoreCase);
            if (d.Users != null) foreach (CloudUser u in d.Users) { users[u.Id ?? ""] = u; users[u.Upn] = u; }
            if (d.Users != null) foreach (CloudUser u in d.Users) if (!string.IsNullOrEmpty(u.Mail) && !users.ContainsKey(u.Mail)) users[u.Mail] = u;
            Dictionary<string, Known> known = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, ExchangeBox> boxes = new Dictionary<string, ExchangeBox>(StringComparer.OrdinalIgnoreCase);
            List<JNode> all = lines.Select(JNode.Parse).ToList();
            HashSet<string> parts = new HashSet<string>(all.Where(n => n["k"].Str == "read").Select(n => n["what"].Str));
            lock (d.Errors) d.Errors.RemoveAll(e => e.Check.StartsWith(Prefix, StringComparison.Ordinal));

            foreach (JNode n in all.Where(n => n["k"].Str == "recipient"))
            {
                Known k = new Known { Name = n["show"].Str, Mail = n["mail"].Str, Group = (n["type"].Str ?? "").IndexOf("Group", StringComparison.OrdinalIgnoreCase) >= 0 };
                if (string.IsNullOrEmpty(k.Name)) k.Name = n["name"].Str;
                // unique keys first; a display name can belong to several people, so then it identifies nobody
                foreach (string key in new string[] { n["id"].Str, n["guid"].Str, k.Mail, n["name"].Str }) if (!string.IsNullOrEmpty(key) && !known.ContainsKey(key)) known[key] = k;
            }
            foreach (IGrouping<string, Known> g in known.Values.Distinct().Where(k => !string.IsNullOrEmpty(k.Name)).GroupBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ToList())
                if (g.Count() == 1 && !known.ContainsKey(g.Key)) known[g.Key] = g.First();

            Func<string, string> address = delegate (string s) { Known k; return AddressIn(s) ?? (known.TryGetValue(s ?? "", out k) ? k.Mail : null); };
            foreach (JNode n in all.Where(n => n["k"].Str == "mailbox"))
            {
                CloudUser u;
                ExchangeBox b = new ExchangeBox { Upn = n["upn"].Str ?? "", Address = n["mail"].Str ?? "", Name = n["name"].Str ?? "", Kind = KindOf(n["type"].Str), KeepsCopy = n["keep"].Bool == true, Hidden = n["hidden"].Bool == true,
                    Hold = n["hold"].Bool == true, Archive = n["archive"].Str == "Active", Audited = n["audit"].Bool, Created = n["created"].Date };
                if (b.Kind == "Discovery" || b.Upn.Length == 0) continue;   // Microsoft's own mailbox for searches
                string to = string.IsNullOrEmpty(n["smtp"].Str) ? n["forward"].Str : n["smtp"].Str;
                if (!string.IsNullOrEmpty(to)) { b.ForwardTo = address(to) ?? to; b.ForwardOutside = Outside(d, b.ForwardTo); }
                if (users.TryGetValue(n["id"].Str ?? "", out u) || users.TryGetValue(b.Upn, out u)) { b.User = u; u.MailboxKind = b.Kind; }
                boxes[b.Upn] = b;
                if (b.Address.Length > 0 && !boxes.ContainsKey(b.Address)) boxes[b.Address] = b;
                x.Boxes.Add(b);
                foreach (string who in n["behalf"].Strings) Grant(b, MailAccess.Behalf, who, users, known);
            }
            if (d.Mailboxes != null)
                foreach (Mailbox m in d.Mailboxes) { ExchangeBox b; if (boxes.TryGetValue(m.Owner, out b)) m.Shared = b.Kind != "User"; }

            foreach (JNode n in all)
            {
                ExchangeBox b;
                boxes.TryGetValue(n["upn"].Str ?? n["mail"].Str ?? "", out b);
                switch (n["k"].Str)
                {
                    case "cas":
                        if (b != null) { b.Pop = n["pop"].Bool; b.Imap = n["imap"].Bool; b.Web = n["owa"].Bool; b.Mobile = n["eas"].Bool; }
                        break;
                    case "access":
                        if (b != null) foreach (string r in n["rights"].Strings.SelectMany(r => r.Split(',')).Select(r => r.Trim()).Distinct()) Grant(b, RightOf(r), n["who"].Str, users, known);
                        break;
                    case "rule":
                        if (b == null) break;
                        ForwardRule f = new ForwardRule { Box = b, Name = n["name"].Str ?? "", Enabled = n["on"].Bool == true, Deletes = n["deletes"].Bool == true, To = n["to"].Strings.Select(s => address(s) ?? s.Split('[')[0].Trim('"', ' ')).ToList() };
                        f.Outside = f.To.Any(s => Outside(d, s));
                        b.Rules.Add(f);
                        break;
                    case "autoforward": x.AutoForward = n["mode"].Str; break;
                    case "error": d.Error(Prefix + n["what"].Str, n["why"].Str + " Global Reader covers most of it. If Send As or rules are missing, sign in to Exchange with an account that has the Exchange Administrator role."); break;
                }
            }
            x.RulesRead = parts.Contains("rule");
            if (parts.Contains("transport"))
                x.Rules = all.Where(n => n["k"].Str == "transport").Select(n => new TransportRule { Name = n["name"].Str, State = n["state"].Str, Mode = n["mode"].Str, Priority = n["priority"].Int, Description = n["text"].Str, To = n["to"].Strings }).OrderBy(r => r.Priority).ToList();
            if (parts.Contains("connector"))
                x.Connectors = all.Where(n => n["k"].Str == "connector").Select(n => new MailConnector { Name = n["name"].Str, Direction = n["way"].Str == "In" ? "Into the tenant" : "Out of the tenant", Type = n["type"].Str == "OnPremises" ? "Own mail server" : n["type"].Str, Enabled = n["on"].Bool == true, Tls = n["tls"].Bool, Detail = string.Join(", ", n["detail"].Strings.ToArray()) }).ToList();
            if (parts.Contains("change"))
                x.Changes = all.Where(n => n["k"].Str == "change").Select(n => Change(n["data"].Str, boxes, users, known)).Where(c => c != null).OrderByDescending(c => c.When).ToList();
            d.Exchange = x;
            d.Findings = CloudChecks.Run(d);
        }

        static bool Outside(CloudData d, string address) { return address.IndexOf('@') > 0 && d.OwnDomains != null && !d.IsOwn(address); }

        static string RightOf(string r)
        {
            switch (r)
            {
                case "FullAccess": return MailAccess.Full;
                case "SendAs": return MailAccess.SendAs;
                case "ReadPermission": return "Read permissions";
                case "ChangePermission": return "Change permissions";
                case "ChangeOwner": return "Change owner";
                case "DeleteItem": return "Delete the mailbox";
                case "ExternalAccount": return "External account";
                default: return CloudText.Words(r);
            }
        }

        static void Grant(ExchangeBox b, string right, string who, Dictionary<string, CloudUser> users, Dictionary<string, Known> known)
        {
            if (string.IsNullOrEmpty(who) || who.StartsWith("NT AUTHORITY\\", StringComparison.OrdinalIgnoreCase)) return;
            MailAccess a = new MailAccess { Box = b, Right = right, Name = who, Gone = who.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) };
            Person(who, users, known, a);
            if (b.Access.Any(o => o.Right == right && o.Name == a.Name && o.Address == a.Address)) return;
            b.Access.Add(a);
        }

        static void Person(string who, Dictionary<string, CloudUser> users, Dictionary<string, Known> known, MailAccess a)
        {
            Known k; CloudUser u;
            if (known.TryGetValue(who, out k)) { a.Name = k.Name; a.Address = k.Mail; a.Group = k.Group; }
            if (users.TryGetValue(who, out u) || !string.IsNullOrEmpty(a.Address) && users.TryGetValue(a.Address, out u)) { a.User = u; a.Name = u.Name; a.Address = u.Upn; a.Group = false; }
            else if (a.Address == null) a.Address = AddressIn(who);
        }

        /// <summary>One entry of Microsoft's audit log about a permission. System is true for changes Microsoft's services make by themselves.</summary>
        static AccessChange Change(string json, Dictionary<string, ExchangeBox> boxes, Dictionary<string, CloudUser> users, Dictionary<string, Known> known)
        {
            JNode n;
            try { n = JNode.Parse(json ?? "{}"); } catch (ArgumentException) { return null; }
            Dictionary<string, string> p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (JNode v in n["Parameters"].Items) p[v["Name"].Str ?? ""] = v["Value"].Str ?? "";
            Func<string, string> get = name => { string s; return p.TryGetValue(name, out s) ? s : ""; };
            string op = n["Operation"].Str ?? "", box = get("Identity"), who = n["UserId"].Str ?? "", person = get("User").Length > 0 ? get("User") : get("Trustee");
            if (!n["CreationTime"].Date.HasValue || person.StartsWith("NT AUTHORITY\\", StringComparison.OrdinalIgnoreCase)) return null;
            if (box.Length == 0) box = n["ObjectId"].Str ?? "";
            ExchangeBox b; Known k;
            if (boxes.TryGetValue(box, out b)) box = b.Address; else if (known.TryGetValue(box, out k) && !string.IsNullOrEmpty(k.Mail)) box = k.Mail;
            MailAccess a = new MailAccess { Name = person };
            Person(person, users, known, a);
            return new AccessChange { When = n["CreationTime"].Date.Value, Who = who, Mailbox = box, Person = a.Address ?? a.Name, Right = string.Join(", ", get("AccessRights").Split(',').Select(r => RightOf(r.Trim())).Distinct().ToArray()),
                Added = op.StartsWith("Add", StringComparison.OrdinalIgnoreCase), System = who.IndexOf('@') < 0 || who.StartsWith("NT ", StringComparison.OrdinalIgnoreCase) };
        }
    }
}
