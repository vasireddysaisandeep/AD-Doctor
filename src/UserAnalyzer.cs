using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Principal;
using System.Threading.Tasks;

namespace ADDoctor
{
    /// <summary>Loads users and computers and runs the health checks.</summary>
    public static class UserAnalyzer
    {
        static readonly string[] DcProps = { "lastLogon", "badPwdCount", "badPasswordTime", "lockoutTime", "pwdLastSet", "logonCount" };

        public static ObjectDetails Load(AdConnection c, string dn, AdObjectKind kind)
        {
            ObjectDetails d = new ObjectDetails();
            d.Kind = kind;
            d.Dn = dn;
            d.Row = c.FindBase(dn, new string[] {
                "*", "serverReferenceBL", "msDS-User-Account-Control-Computed", "msDS-UserPasswordExpiryTimeComputed",
                "msDS-ResultantPSO", "msDS-ReplAttributeMetaData", "canonicalName" });
            if (d.Row == null) throw new InvalidOperationException("Object not found: " + dn);

            AdRow r = d.Row;
            d.Name = r.Str("name");
            d.Sam = r.Str("sAMAccountName");
            d.FillAttributes("msDS-ReplAttributeMetaData");

            // tokenGroups is computed by the DC (needs a GC); fetch it separately so a failure doesn't sink the whole load
            try
            {
                AdRow tg = c.FindBase(dn, new string[] { "tokenGroups" });
                if (tg != null && tg.Has("tokenGroups")) r.Props["tokenGroups"] = tg.GetAll("tokenGroups");
            }
            catch (Exception ex) { d.Errors.Add("Effective groups (tokenGroups): " + ex.Message.Trim()); }
            d.FillReplication();

            int uac = r.Int("userAccountControl");
            int cuac = r.Int("msDS-User-Account-Control-Computed");
            d.Disabled = (uac & 2) != 0;
            d.LockedOut = (cuac & 0x10) != 0;

            d.DcLogons = QueryAllDcs(c, dn);

            List<SecurityIdentifier> sids = new List<SecurityIdentifier>();
            try { LoadGroups(c, d, sids); }
            catch (Exception ex) { d.Errors.Add("Group membership: " + ex.Message); }

            if (kind == AdObjectKind.Computer) ComputerFindings(c, d, uac);
            else UserFindings(c, d, uac, cuac);

            CommonFindings(c, d);

            try { GpoAnalyzer.ComputeApplied(c, d, sids, kind == AdObjectKind.Computer); }
            catch (Exception ex) { d.AppliedGpoNote = "Could not evaluate GPOs: " + ex.Message; }

            foreach (string e in d.Errors) d.Add(Severity.Info, "Partial data", e, "Check your permissions or connectivity to the DC.");

            if (d.WorstSeverity <= Severity.Info)
                d.Add(Severity.OK, "No blocking issues found", "All checks passed. See Info items for context.", "");
            d.SortFindings();
            return d;
        }

        // ---------------------------------------------------------------- per-DC

        public static List<DcLogonInfo> QueryAllDcs(AdConnection c, string dn)
        {
            List<DcLogonInfo> result = new List<DcLogonInfo>();
            List<Task<DcLogonInfo>> tasks = new List<Task<DcLogonInfo>>();
            foreach (DcInfo dc in c.Dcs)
            {
                DcInfo local = dc;
                tasks.Add(Task.Run(() => QueryDc(c, local, dn)));
            }
            try { Task.WaitAll(tasks.ToArray(), TimeSpan.FromSeconds(25)); } catch { }
            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i].Status == TaskStatus.RanToCompletion) result.Add(tasks[i].Result);
                else
                {
                    DcLogonInfo x = new DcLogonInfo();
                    x.DcName = c.Dcs[i].Name; x.Site = c.Dcs[i].Site; x.IsPdc = c.Dcs[i].IsPdc;
                    x.Error = "Timed out";
                    result.Add(x);
                }
            }
            return result;
        }

        static DcLogonInfo QueryDc(AdConnection c, DcInfo dc, string dn)
        {
            DcLogonInfo i = new DcLogonInfo();
            i.DcName = dc.Name; i.Site = dc.Site; i.IsPdc = dc.IsPdc;
            try
            {
                AdRow r = c.FindBaseOn(dc.Name, dn, DcProps);
                if (r == null) { i.Error = "Object not found on this DC (not replicated yet?)"; return i; }
                i.Reachable = true;
                i.LastLogon = r.FileTime("lastLogon");
                i.BadPwdCount = r.Int("badPwdCount");
                i.BadPasswordTime = r.FileTime("badPasswordTime");
                i.LockoutTime = r.FileTime("lockoutTime");
                i.PwdLastSet = r.FileTime("pwdLastSet");
                i.LogonCount = r.Int("logonCount");
            }
            catch (Exception ex) { i.Error = ex.Message.Trim(); }
            return i;
        }

        // ---------------------------------------------------------------- groups

        static readonly Dictionary<string, string> PrivilegedBuiltin = new Dictionary<string, string>
        {
            { "S-1-5-32-544", "Administrators" }, { "S-1-5-32-548", "Account Operators" },
            { "S-1-5-32-549", "Server Operators" }, { "S-1-5-32-550", "Print Operators" },
            { "S-1-5-32-551", "Backup Operators" }
        };

        static readonly Dictionary<int, string> PrivilegedRids = new Dictionary<int, string>
        {
            { 512, "Domain Admins" }, { 518, "Schema Admins" }, { 519, "Enterprise Admins" }
        };

        static void LoadGroups(AdConnection c, ObjectDetails d, List<SecurityIdentifier> sids)
        {
            AdRow r = d.Row;
            byte[] own = r.Bytes("objectSid");
            if (own != null) sids.Add(new SecurityIdentifier(own, 0));

            List<SecurityIdentifier> token = new List<SecurityIdentifier>();
            foreach (object o in r.GetAll("tokenGroups"))
            {
                byte[] b = o as byte[];
                if (b != null) token.Add(new SecurityIdentifier(b, 0));
            }
            sids.AddRange(token);

            Dictionary<string, AdRow> resolved = c.ResolveSids(token, new string[] { "name", "sAMAccountName", "groupType", "distinguishedName" });
            HashSet<string> direct = new HashSet<string>(r.GetStrings("memberOf"), StringComparer.OrdinalIgnoreCase);
            SecurityIdentifier primary = c.DomainRidSid(r.Int("primaryGroupID"));

            foreach (SecurityIdentifier s in token)
            {
                MemberRow m = new MemberRow();
                AdRow g;
                if (resolved.TryGetValue(s.Value, out g))
                {
                    m.Name = g.Str("name");
                    m.Sam = g.Str("sAMAccountName");
                    m.Kind = AdDecode.GroupTypeText(g.Int("groupType"));
                    m.DistinguishedName = g.Str("distinguishedName");
                    m.Direct = direct.Contains(m.DistinguishedName) || (primary != null && primary.Value == s.Value);
                }
                else
                {
                    m.Name = c.SidToName(s, null);
                    m.Sam = s.Value;
                    m.Kind = "(foreign / unresolved)";
                    m.DistinguishedName = s.Value;
                }
                if (primary != null && primary.Value == s.Value) m.Kind += "  [primary group]";
                d.EffectiveGroups.Add(m);
            }
            d.EffectiveGroups.Sort(delegate (MemberRow a, MemberRow b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });

            // structural tree (includes distribution groups, which tokenGroups does not)
            if (primary != null)
            {
                AdRow pg;
                GroupNode pn = new GroupNode();
                pn.IsPrimary = true;
                if (resolved.TryGetValue(primary.Value, out pg)) { pn.Name = pg.Str("name"); pn.DistinguishedName = pg.Str("distinguishedName"); pn.Scope = AdDecode.GroupTypeText(pg.Int("groupType")); }
                else { pn.Name = c.SidToName(primary, null); pn.DistinguishedName = primary.Value; }
                d.MemberOfTree.Add(pn);
            }
            Dictionary<string, AdRow> cache = new Dictionary<string, AdRow>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> path = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            path.Add(d.Dn);
            GroupAnalyzer.BuildMemberOfTree(c, r.GetStrings("memberOf"), d.MemberOfTree, path, cache, 0);

            // privileged membership
            List<string> priv = new List<string>();
            bool protectedUsers = false;
            foreach (SecurityIdentifier s in token)
            {
                string n;
                if (PrivilegedBuiltin.TryGetValue(s.Value, out n)) priv.Add(n);
                if (c.DomainSid != null && s.AccountDomainSid != null && s.AccountDomainSid.Equals(c.DomainSid))
                {
                    int rid;
                    int.TryParse(s.Value.Substring(s.Value.LastIndexOf('-') + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out rid);
                    if (PrivilegedRids.TryGetValue(rid, out n)) priv.Add(n);
                    if (rid == 525) protectedUsers = true;
                }
            }
            if (priv.Count > 0)
                d.Add(Severity.Warning, "Member of privileged groups", string.Join(", ", priv.ToArray()) + " (direct or nested).",
                    "Confirm this access is intended. Privileged accounts are protected by AdminSDHolder, so delegated helpdesk permissions do not apply to them.");
            if (protectedUsers)
                d.Add(Severity.Info, "Member of Protected Users", "NTLM, DES/RC4 Kerberos, delegation and cached logons are blocked for this account.",
                    "If sign-in to legacy apps, NTLM-only services or offline laptops fails, this group is a likely cause.");

            // Kerberos token size estimate (KB327825): 1200 + 40*d + 8*s
            int dl = 0, other = 0;
            foreach (SecurityIdentifier s in token)
            {
                AdRow g;
                if (resolved.TryGetValue(s.Value, out g) && (g.Int("groupType") & 0x5) != 0) dl++;
                else other++;
            }
            int sidHistory = r.GetAll("sIDHistory").Count;
            int tokenSize = 1200 + 40 * (dl + sidHistory) + 8 * other;
            string tdetail = token.Count + " security groups (" + dl + " domain-local), " + sidHistory + " SID history entries. Estimated Kerberos token: ~" + tokenSize + " bytes.";
            if (tokenSize > 48000)
                d.Add(Severity.Critical, "Kerberos token too large", tdetail, "Reduce group membership. Logons and Kerberos authentication will fail above MaxTokenSize (48000 by default).");
            else if (tokenSize > 12000)
                d.Add(Severity.Warning, "Large Kerberos token", tdetail, "Web apps (IIS, HTTP.sys) may return 'HTTP 400 - Request header too long'. Consider cleaning up nested groups.");
            else
                d.Add(Severity.Info, "Group membership", tdetail, "");
        }

        // ---------------------------------------------------------------- user checks

        static string MetaNote(ObjectDetails d, string attr)
        {
            foreach (ReplAttrMeta m in d.AttrMeta)
                if (string.Equals(m.Attribute, attr, StringComparison.OrdinalIgnoreCase))
                    return " Last changed " + AdDecode.Fmt(m.LastChange) + " on " + m.OriginatingDc + " (version " + m.Version + ").";
            return "";
        }

        static void UserFindings(AdConnection c, ObjectDetails d, int uac, int cuac)
        {
            AdRow r = d.Row;
            DateTime now = DateTime.Now;

            // effective password / lockout policy
            int threshold = c.Policy.LockoutThreshold;
            TimeSpan? lockDur = c.Policy.LockoutDuration;
            string policySrc = "Default domain policy";
            string pso = r.Str("msDS-ResultantPSO");
            if (pso.Length > 0)
            {
                AdRow p = null;
                try { p = c.FindBase(pso, new string[] { "name", "msDS-LockoutThreshold", "msDS-LockoutDuration", "msDS-MaximumPasswordAge", "msDS-MinimumPasswordLength" }); }
                catch { }
                if (p != null)
                {
                    threshold = p.Int("msDS-LockoutThreshold");
                    lockDur = AdDecode.FromInterval(p.Get("msDS-LockoutDuration"));
                    policySrc = "Fine-grained PSO '" + p.Str("name") + "'";
                    d.Add(Severity.Info, "Fine-grained password policy applies", policySrc + ": max age " + AdDecode.FmtSpan(AdDecode.FromInterval(p.Get("msDS-MaximumPasswordAge"))) +
                        ", min length " + p.Int("msDS-MinimumPasswordLength") + ", lockout after " + threshold + " bad attempts.", "This overrides the Default Domain Policy for this user.");
                }
                else
                {
                    policySrc = "Fine-grained PSO " + AdDecode.RdnValue(pso);
                    d.Add(Severity.Info, "Fine-grained password policy applies", AdDecode.RdnValue(pso) + " (no permission to read its settings).", "");
                }
            }

            // ---- disabled
            if ((uac & 2) != 0)
                d.Add(Severity.Critical, "Account is disabled", "The account cannot sign in." + MetaNote(d, "userAccountControl"),
                    "Enable the account (Actions > Enable) if this is unexpected. Use the Security Events tab (event 4725) to see who disabled it.").FixAction = "enable";

            // ---- lockout
            DateTime? lockoutTime = r.FileTime("lockoutTime");
            bool adminUnlock = !lockDur.HasValue || lockDur.Value == TimeSpan.Zero || lockDur.Value == TimeSpan.MaxValue;
            if (d.LockedOut)
            {
                string when = lockoutTime.HasValue ? "Locked at " + AdDecode.Fmt(lockoutTime) + " (" + AdDecode.Ago(lockoutTime) + "). " : "";
                string auto = adminUnlock ? "Requires an administrator to unlock." :
                    (lockoutTime.HasValue ? "Unlocks automatically at " + AdDecode.Fmt(lockoutTime.Value + lockDur.Value) + "." : "");
                d.Add(Severity.Critical, "Account is locked out", when + auto + " Policy: lock after " + threshold + " bad attempts (" + policySrc + ").",
                    "Unlock (Actions > Unlock). Then open Security Events > 'Find lockout source' - event 4740 on the PDC names the caller computer sending bad passwords.").FixAction = "unlock";
            }
            else if (lockoutTime.HasValue)
                d.Add(Severity.Info, "Was locked out earlier", "Last lockout at " + AdDecode.Fmt(lockoutTime) + "; the lockout has expired.", "");

            // ---- bad password attempts
            DcLogonInfo pdc = null;
            foreach (DcLogonInfo i in d.DcLogons) if (i.IsPdc && i.Reachable) pdc = i;
            int maxBad = 0; DateTime? lastBad = null; string badDc = "";
            foreach (DcLogonInfo i in d.DcLogons)
            {
                if (!i.Reachable) continue;
                if (i.BadPwdCount > maxBad) { maxBad = i.BadPwdCount; badDc = i.DcName; }
                if (i.BadPasswordTime.HasValue && (!lastBad.HasValue || i.BadPasswordTime > lastBad)) lastBad = i.BadPasswordTime;
            }
            int pdcBad = pdc != null ? pdc.BadPwdCount : maxBad;
            if (!d.LockedOut && pdcBad > 0)
            {
                string det = pdcBad + " bad password attempt(s)" + (pdc != null ? " on the PDC" : " on " + badDc) +
                    (lastBad.HasValue ? ", last at " + AdDecode.Fmt(lastBad) + " (" + AdDecode.Ago(lastBad) + ")" : "") + ".";
                string fix = "Look for devices or services using an old password: phone mail apps, mapped drives, scheduled tasks, services, RDP sessions, Credential Manager. Use Security Events > 'Find lockout source'.";
                if (threshold > 0 && pdcBad >= threshold - 1)
                    d.Add(Severity.Warning, "About to be locked out", det + " Threshold is " + threshold + ".", fix).FixAction = "lockoutsource";
                else
                    d.Add(Severity.Info, "Recent bad password attempts", det, fix).FixAction = "lockoutsource";
            }

            // ---- password state
            long pwdRaw = r.Long("pwdLastSet");
            DateTime? pwdLastSet = r.FileTime("pwdLastSet");
            DateTime? expiry = r.FileTime("msDS-UserPasswordExpiryTimeComputed");
            if ((uac & 0x10000) != 0)
                d.Add(Severity.Warning, "Password never expires", "Password last set " + AdDecode.FmtOrNever(pwdLastSet) + " (" + AdDecode.Ago(pwdLastSet) + ").",
                    "Fine for some service accounts; for people, clear 'Password never expires'.");
            else if (pwdRaw == 0)
                d.Add(Severity.Warning, "Must change password at next logon", "The user is forced to change the password at the next interactive sign-in." + MetaNote(d, "pwdLastSet"),
                    "VPN, web apps, Outlook and RDP with NLA usually cannot show the change prompt and just fail. Reset the password without 'must change' if the user is remote.").FixAction = "resetpwd";
            else if ((cuac & 0x800000) != 0)
                d.Add(Severity.Critical, "Password has expired", "Expired " + AdDecode.Fmt(expiry) + " (" + AdDecode.Ago(expiry) + "). Last set " + AdDecode.Fmt(pwdLastSet) + ".",
                    "Let the user change it at Ctrl+Alt+Del, or reset it (Actions > Reset password). Remote users often cannot change an expired password themselves.").FixAction = "resetpwd";
            else if (expiry.HasValue && expiry.Value < now.AddDays(7))
                d.Add(Severity.Warning, "Password expires soon", "Expires " + AdDecode.Fmt(expiry) + " (" + AdDecode.Ago(expiry) + ").", "Remind the user to change the password.");
            else
                d.Add(Severity.OK, "Password is valid", "Last set " + AdDecode.Fmt(pwdLastSet) + "; expires " + (expiry.HasValue ? AdDecode.Fmt(expiry) : "never") + ".", "");

            // ---- account expiry
            DateTime? acctExp = r.FileTime("accountExpires");
            if (acctExp.HasValue)
            {
                if (acctExp.Value < now)
                    d.Add(Severity.Critical, "Account has expired", "Account expired on " + AdDecode.Fmt(acctExp) + ".", "Extend or clear the account expiry date (Account tab in ADUC).");
                else if (acctExp.Value < now.AddDays(14))
                    d.Add(Severity.Warning, "Account expires soon", "Account expires on " + AdDecode.Fmt(acctExp) + " (" + AdDecode.Ago(acctExp) + ").", "Extend the expiry date if needed.");
                else
                    d.Add(Severity.Info, "Account has an expiry date", AdDecode.Fmt(acctExp), "");
            }

            // ---- logon restrictions
            byte[] hours = r.Bytes("logonHours");
            if (AdDecode.LogonHoursRestricted(hours))
            {
                if (AdDecode.LogonAllowedNow(hours) == false)
                    d.Add(Severity.Critical, "Sign-in not allowed right now (logon hours)", "Logon hours exclude the current time.", "Adjust Logon Hours on the Account tab if the user needs access now.");
                else
                    d.Add(Severity.Info, "Logon hours are restricted", "Sign-in is currently allowed.", "");
            }
            string ws = r.Str("userWorkstations");
            if (ws.Length > 0)
                d.Add(Severity.Warning, "Sign-in restricted to specific computers", ws,
                    "If the user cannot sign in on a computer, add its NetBIOS name to 'Log On To'. Also affects RDP and some web apps.");

            if ((uac & 0x20) != 0) d.Add(Severity.Warning, "Password not required flag set", "PASSWD_NOTREQD allows an empty password.", "Clear the flag: Set-ADUser <user> -PasswordNotRequired $false");
            if ((uac & 0x80) != 0) d.Add(Severity.Warning, "Reversible password encryption", "Password is stored with reversible encryption.", "Clear the option unless an app (e.g. CHAP/Digest) really needs it.");
            if ((uac & 0x400000) != 0) d.Add(Severity.Warning, "Kerberos pre-authentication disabled", "DONT_REQ_PREAUTH makes the account AS-REP roastable.", "Enable 'Require Kerberos preauthentication' unless required.");
            if ((uac & 0x200000) != 0) d.Add(Severity.Warning, "Use DES key only", "DES is disabled on modern DCs; Kerberos sign-in may fail.", "Clear 'Use Kerberos DES encryption types'.");
            if ((uac & 0x80000) != 0) d.Add(Severity.Warning, "Trusted for unconstrained delegation", "This account can impersonate users to any service.", "Use constrained delegation instead.");
            if ((uac & 0x40000) != 0) d.Add(Severity.Info, "Smart card required", "Password-based sign-in is not possible.", "");

            if (r.Str("userPrincipalName").Length == 0)
                d.Add(Severity.Warning, "No UPN set", "Sign-in as user@domain and Entra ID / Microsoft 365 sync need a UPN.", "Set the user logon name (UPN).");
            if (r.GetAll("servicePrincipalName").Count > 0)
                d.Add(Severity.Info, "Service account (has SPNs)", string.Join(", ", r.GetStrings("servicePrincipalName").ToArray()),
                    "Use a long random password or a gMSA; SPN accounts are Kerberoastable.");
            if (r.Int("adminCount") == 1)
                d.Add(Severity.Info, "adminCount = 1 (AdminSDHolder protected)", "Permission inheritance is turned off on this object.",
                    "If helpdesk cannot reset the password or edit this user, this is why. If the user is no longer privileged, clear adminCount and re-enable inheritance.");
            if (r.Str("homeDirectory").Length > 0)
                d.Add(Severity.Info, "Home folder", r.Str("homeDrive") + " " + r.Str("homeDirectory"), "If the drive fails to map, check the share exists and NTFS/share permissions.");
            if (r.Str("profilePath").Length > 0)
                d.Add(Severity.Info, "Roaming profile", r.Str("profilePath"), "Temporary profile at sign-in usually means this path is unreachable or permissions are wrong.");
            if (r.Str("scriptPath").Length > 0)
                d.Add(Severity.Info, "Logon script", r.Str("scriptPath"), "Located in \\\\" + c.DomainDns + "\\NETLOGON.");

            // ---- summary
            d.AddSummary("Display name", r.Str("displayName"));
            d.AddSummary("Logon name", (c.NetbiosName ?? "") + "\\" + d.Sam);
            d.AddSummary("UPN", r.Str("userPrincipalName"));
            d.AddSummary("Email", r.Str("mail"));
            d.AddSummary("Title / Dept", (r.Str("title") + " / " + r.Str("department")).Trim(' ', '/'));
            d.AddSummary("Manager", AdDecode.RdnValue(r.Str("manager")));
            d.AddSummary("Location", AdDecode.ContainerPath(AdDecode.ParentDn(d.Dn)));
            d.AddSummary("Status", ((uac & 2) != 0 ? "DISABLED" : "Enabled") + (d.LockedOut ? ", LOCKED OUT" : ""));
            d.AddSummary("Password last set", AdDecode.FmtOrNever(pwdLastSet) + (pwdRaw == 0 ? " (must change)" : ""));
            d.AddSummary("Password expires", (uac & 0x10000) != 0 ? "Never" : AdDecode.Fmt(expiry));
            d.AddSummary("Policy", policySrc);
            d.AddSummary("Account expires", acctExp.HasValue ? AdDecode.Fmt(acctExp) : "Never");
        }

        // ---------------------------------------------------------------- computer checks

        static void ComputerFindings(AdConnection c, ObjectDetails d, int uac)
        {
            AdRow r = d.Row;
            DateTime now = DateTime.Now;
            bool isDc = (uac & 0x2000) != 0;

            if ((uac & 2) != 0)
                d.Add(Severity.Critical, "Computer account is disabled", "Users cannot sign in to this computer with domain accounts." + MetaNote(d, "userAccountControl"),
                    "Enable the account (Actions > Enable) if the device is still in use.").FixAction = "enable";
            if (isDc) d.Add(Severity.Info, "Domain controller", "This is a DC computer account.", "");

            DateTime? pwd = r.FileTime("pwdLastSet");
            if (pwd.HasValue && (uac & 2) == 0 && (now - pwd.Value).TotalDays > 60)
                d.Add(Severity.Warning, "Machine password is old", "Computer account password last changed " + AdDecode.Fmt(pwd) + " (" + AdDecode.Ago(pwd) + "). Windows normally changes it every 30 days.",
                    "Device may be offline for a long time or its secure channel is broken. If users see 'trust relationship failed', run Test-ComputerSecureChannel -Repair on the device or reset the account.");

            if (r.Str("dNSHostName").Length == 0)
                d.Add(Severity.Warning, "No DNS host name", "dNSHostName is empty; Kerberos and SPN registration may be broken.", "Rejoin the computer or let it register by restarting the Netlogon service.");

            string os = r.Str("operatingSystem");
            // Windows 10 reached end of support on 14 Oct 2025 - except the LTSC editions (2019 / 2021), which have their own longer lifecycle.
            // (The older "LTSB" releases are out of support and are still flagged.)
            bool win10Ltsc = os.IndexOf("Windows 10", StringComparison.OrdinalIgnoreCase) >= 0 && os.IndexOf("LTSC", StringComparison.OrdinalIgnoreCase) >= 0;
            string[] old = { "Windows XP", "Windows Vista", "Windows 7", "Windows 8 ", "Windows 8.1", "Windows 10", "Server 2003", "Server 2008", "Server 2012" };
            if (!win10Ltsc)
                foreach (string o in old)
                    if ((os + " ").IndexOf(o, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        bool win10 = o == "Windows 10";
                        d.Add(Severity.Warning, "Out-of-support operating system",
                            (os + " " + r.Str("operatingSystemVersion")).Trim() +
                            (win10 ? ". Windows 10 support ended on 14 Oct 2025; the device only gets security updates if it is enrolled in Extended Security Updates (ESU), which AD cannot show." : ""),
                            win10 ? "Upgrade to Windows 11, or confirm the device is enrolled in ESU." : "Plan an upgrade; unsupported OSes miss security updates.");
                        break;
                    }

            if (r.Has("msLAPS-PasswordExpirationTime") || r.Has("ms-Mcs-AdmPwdExpirationTime"))
            {
                DateTime? lx = r.FileTime(r.Has("msLAPS-PasswordExpirationTime") ? "msLAPS-PasswordExpirationTime" : "ms-Mcs-AdmPwdExpirationTime");
                d.Add(Severity.Info, "LAPS managed", "Local admin password rotates; next expiry " + AdDecode.Fmt(lx) + ".", "");
            }
            else if (!isDc)
                d.Add(Severity.Info, "No LAPS data visible", "No LAPS expiry attribute found (or you lack permission to see it).", "Consider Windows LAPS for local admin passwords.");

            // ---- BitLocker recovery keys escrowed in AD
            string blErr;
            d.BitLockerKeys = BitLockerService.LoadKeys(c, d.Dn, out blErr);
            d.BitLockerError = blErr;
            bool isServer = os.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0;
            if (blErr != null)
                d.Add(Severity.Info, "BitLocker keys could not be read", blErr, "You may lack permission to list msFVE-RecoveryInformation objects.");
            else if (d.BitLockerKeys.Count == 0)
                d.Add(isServer || isDc ? Severity.Info : Severity.Warning, "No BitLocker recovery key in AD",
                    "No msFVE-RecoveryInformation object under this computer (or you are not allowed to see it).",
                    "If the drive is encrypted, back the key up from the device: manage-bde -protectors -adbackup C: -id {KeyID}. " +
                    "Enable the GPO 'Store BitLocker recovery information in Active Directory Domain Services' so new keys escrow automatically.");
            else
            {
                int readable = 0;
                foreach (BitLockerKey k in d.BitLockerKeys) if (k.Readable) readable++;
                d.Add(Severity.Info, d.BitLockerKeys.Count + " BitLocker recovery key(s) in AD",
                    "Latest stored " + AdDecode.Fmt(d.BitLockerKeys[0].Created) + (readable == 0 ? ". You do not have permission to read the recovery passwords." : "."),
                    readable == 0 ? "Recovery passwords are confidential; ask for delegated read access (Domain Admins can read them by default)." : "See the BitLocker tab. Match the Key ID shown on the recovery screen.");
            }
            d.AddSummary("BitLocker keys", blErr != null ? "not readable" : d.BitLockerKeys.Count.ToString(CultureInfo.InvariantCulture));

            if ((uac & 0x80000) != 0 && !isDc)
                d.Add(Severity.Warning, "Unconstrained delegation", "This computer is trusted for delegation to any service.", "Switch to constrained or resource-based constrained delegation.");

            d.AddSummary("DNS name", r.Str("dNSHostName"));
            string dnsErr;
            List<string> ips = DeviceInfo.Resolve(r.Str("dNSHostName"), 3000, out dnsErr);
            d.AddSummary("IP address", ips.Count > 0 ? string.Join(", ", ips.ToArray()) : "unknown (" + dnsErr + ")");
            if (isDc) DcSummary(c, d);
            d.AddSummary("OS", (os + " " + r.Str("operatingSystemVersion")).Trim());
            d.AddSummary("Location", AdDecode.ContainerPath(AdDecode.ParentDn(d.Dn)));
            d.AddSummary("Status", (uac & 2) != 0 ? "DISABLED" : "Enabled");
            d.AddSummary("Machine pwd set", AdDecode.FmtOrNever(pwd));
            d.AddSummary("Managed by", AdDecode.RdnValue(r.Str("managedBy")));
        }

        /// <summary>Site, roles and global catalog for a DC's computer account.</summary>
        static void DcSummary(AdConnection c, ObjectDetails d)
        {
            AdRow r = d.Row;
            string host = r.Str("dNSHostName");
            DcInfo info = null;
            foreach (DcInfo i in c.Dcs) if (string.Equals(i.Name, host, StringComparison.OrdinalIgnoreCase)) info = i;
            List<string> roles = new List<string>();
            bool gc = false;
            try
            {
                // serverReferenceBL -> CN=<dc>,CN=Servers,CN=<site>,CN=Sites,CN=Configuration,...; its NTDS Settings child has the GC bit
                foreach (string server in r.GetStrings("serverReferenceBL"))
                {
                    if (server.IndexOf(",CN=Sites,", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    AdRow ntds = c.FindBase("CN=NTDS Settings," + server, new string[] { "options", "distinguishedName" });
                    if (ntds == null) continue;
                    gc = (ntds.Int("options") & 1) != 0;
                    string ntdsDn = ntds.Str("distinguishedName");
                    // FSMO role owners point at this NTDS Settings object
                    string[][] fsmo = {
                        new string[] { c.DomainDn, "PDC emulator" },
                        new string[] { "CN=RID Manager$,CN=System," + c.DomainDn, "RID master" },
                        new string[] { "CN=Infrastructure," + c.DomainDn, "Infrastructure master" },
                        new string[] { "CN=Partitions," + c.ConfigDn, "Domain naming master" },
                        new string[] { "CN=Schema," + c.ConfigDn, "Schema master" } };
                    foreach (string[] f in fsmo)
                    {
                        try
                        {
                            AdRow o = c.FindBase(f[0], new string[] { "fSMORoleOwner" });
                            if (o != null && string.Equals(o.Str("fSMORoleOwner"), ntdsDn, StringComparison.OrdinalIgnoreCase)) roles.Add(f[1]);
                        }
                        catch { }
                    }
                    break;
                }
            }
            catch (Exception ex) { d.Errors.Add("DC roles: " + ex.Message.Trim()); }
            if (roles.Count == 0 && info != null && info.IsPdc) roles.Add("PDC emulator");
            d.AddSummary("DC site", info != null ? info.Site : "");
            d.AddSummary("Global catalog", gc ? "Yes" : "No");
            d.AddSummary("FSMO roles", roles.Count > 0 ? string.Join(", ", roles.ToArray()) : "None");
        }

        // ---------------------------------------------------------------- shared

        static void CommonFindings(AdConnection c, ObjectDetails d)
        {
            AdRow r = d.Row;
            DateTime? best = r.FileTime("lastLogonTimestamp");
            string bestDc = "lastLogonTimestamp (replicated)";
            List<string> unreachable = new List<string>();
            HashSet<string> pwdSets = new HashSet<string>();
            foreach (DcLogonInfo i in d.DcLogons)
            {
                if (!i.Reachable) { unreachable.Add(i.DcName + ": " + i.Error); continue; }
                if (i.LastLogon.HasValue && (!best.HasValue || i.LastLogon.Value > best.Value)) { best = i.LastLogon; bestDc = i.DcName; }
                if (i.PwdLastSet.HasValue) pwdSets.Add(AdDecode.Fmt(i.PwdLastSet));
            }
            if (!best.HasValue)
                d.Add(Severity.Info, "Never signed in", "No logon recorded on any reachable DC.", "");
            else if ((DateTime.Now - best.Value).TotalDays > 90)
                d.Add(Severity.Warning, "Inactive for " + (int)(DateTime.Now - best.Value).TotalDays + " days", "Last logon " + AdDecode.Fmt(best) + " on " + bestDc + ".",
                    "Confirm the account is still needed; disable stale accounts.");
            d.AddSummary("Last logon", best.HasValue ? AdDecode.Fmt(best) + " (" + AdDecode.Ago(best) + ") on " + bestDc : "Never");

            if (pwdSets.Count > 1)
                d.Add(Severity.Warning, "DCs disagree on password last set", "Different pwdLastSet values across DCs: " + string.Join(" | ", new List<string>(pwdSets).ToArray()),
                    "A recent password change has not replicated everywhere yet. Wait a few minutes, or check replication with 'repadmin /replsummary'.");
            if (unreachable.Count > 0)
                d.Add(Severity.Info, unreachable.Count + " DC(s) not queried", string.Join("\n", unreachable.ToArray()),
                    "Per-DC logon data is incomplete. Check firewall (LDAP 389) or DC health.");

            d.AddSummary("Created", AdDecode.Fmt(r.Date("whenCreated")));
            d.AddSummary("Changed", AdDecode.Fmt(r.Date("whenChanged")));
            d.AddSummary("Description", r.Str("description"));
            d.AddSummary("DN", d.Dn);
        }
    }
}
