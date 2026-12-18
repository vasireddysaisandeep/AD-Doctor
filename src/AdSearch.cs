using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;

namespace ADDoctor
{
    public static class AdSearch
    {
        public const int MaxResults = 1000;

        static readonly string[] Props = new string[] {
            "name", "displayName", "sAMAccountName", "distinguishedName",
            "userAccountControl", "objectClass", "lockoutTime", "groupType", "msDS-User-Account-Control-Computed" };

        public static readonly string[] QuickFilters = new string[] {
            "Locked-out users",
            "Disabled users",
            "Users - password never expires",
            "Users - must change password at next logon",
            "Users - inactive 90+ days",
            "Users - admin protected (adminCount=1)",
            "Computers - inactive 90+ days",
            "Computers - disabled",
            "Computers - no BitLocker key in AD",
            "Groups - empty",
            "Groups - privileged (adminCount=1)",
            "GPOs - all",
        };

        static string Wild(string text)
        {
            // keep user typed '*' as wildcard, escape everything else
            string[] parts = text.Split('*');
            for (int i = 0; i < parts.Length; i++) parts[i] = AdDecode.LdapEscape(parts[i]);
            return string.Join("*", parts);
        }

        public static List<SearchHit> Find(AdConnection c, string text, string kind)
        {
            text = (text ?? "").Trim();
            if (kind == "GPOs") return FindGpos(c, text);

            string match;
            if (text.Length == 0) match = "";
            else if (text.IndexOf('*') >= 0)
                match = "(|(sAMAccountName=" + Wild(text) + ")(name=" + Wild(text) + ")(displayName=" + Wild(text) + "))";
            else
            {
                string w = "*" + AdDecode.LdapEscape(text) + "*";
                match = "(|(anr=" + AdDecode.LdapEscape(text) + ")(sAMAccountName=" + w + ")(name=" + w + ")(displayName=" + w +
                        ")(userPrincipalName=" + w + ")(mail=" + w + "))";
            }

            string cls;
            switch (kind)
            {
                case "Users": cls = "(&(objectCategory=person)(objectClass=user))"; break;
                case "Computers": cls = "(objectCategory=computer)"; break;
                case "Groups": cls = "(objectCategory=group)"; break;
                default: cls = "(|(&(objectCategory=person)(objectClass=user))(objectCategory=computer)(objectCategory=group))"; break;
            }
            string filter = "(&" + cls + match + ")";
            List<SearchHit> hits = Run(c, c.DomainDn, filter);
            if (kind == "All" && text.Length > 0)
                hits.AddRange(FindGpos(c, text));
            return hits;
        }

        public static List<SearchHit> Quick(AdConnection c, string name)
        {
            string u = "(&(objectCategory=person)(objectClass=user)";
            long ninetyDays = DateTime.UtcNow.AddDays(-90).ToFileTimeUtc();
            // "never signed in" only counts as inactive once the account is older than 90 days (same rule as the dashboard)
            string neverOld = "(&(!(lastLogonTimestamp=*))(whenCreated<=" +
                DateTime.UtcNow.AddDays(-90).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".0Z))";
            string filter;
            switch (name)
            {
                case "Locked-out users": filter = u + "(lockoutTime>=1))"; break;
                case "Disabled users": filter = u + "(userAccountControl:1.2.840.113556.1.4.803:=2))"; break;
                case "Users - password never expires": filter = u + "(userAccountControl:1.2.840.113556.1.4.803:=65536))"; break;
                case "Users - must change password at next logon": filter = u + "(pwdLastSet=0))"; break;
                case "Users - inactive 90+ days":
                    filter = u + "(!(userAccountControl:1.2.840.113556.1.4.803:=2))(|(lastLogonTimestamp<=" + ninetyDays + ")" + neverOld + "))"; break;
                case "Users - admin protected (adminCount=1)": filter = u + "(adminCount=1))"; break;
                case "Computers - inactive 90+ days":
                    filter = "(&(objectCategory=computer)(!(userAccountControl:1.2.840.113556.1.4.803:=2))(|(lastLogonTimestamp<=" + ninetyDays + ")" + neverOld + "))"; break;
                case "Computers - disabled": filter = "(&(objectCategory=computer)(userAccountControl:1.2.840.113556.1.4.803:=2))"; break;
                case "Groups - empty": filter = "(&(objectCategory=group)(!(member=*)))"; break;
                case "Groups - privileged (adminCount=1)": filter = "(&(objectCategory=group)(adminCount=1))"; break;
                case "GPOs - all": return FindGpos(c, "");
                case "Computers - no BitLocker key in AD":
                {
                    int keyCount;
                    HashSet<string> withKeys = BitLockerService.ComputersWithKeys(c, out keyCount);
                    if (keyCount == 0)
                        throw new InvalidOperationException("No BitLocker recovery keys are visible to your account, so this list cannot be built. " +
                            "Reading msFVE-RecoveryInformation needs delegated rights (Domain Admins by default).");
                    List<SearchHit> ws = Run(c, c.DomainDn, "(&(objectCategory=computer)(!(userAccountControl:1.2.840.113556.1.4.803:=2))(!(operatingSystem=*Server*)))", 0);
                    ws.RemoveAll(delegate (SearchHit h) { return withKeys.Contains(h.DistinguishedName); });
                    return ws;
                }
                default: return new List<SearchHit>();
            }
            List<SearchHit> hits = Run(c, c.DomainDn, filter);
            // lockoutTime stays set after the lockout duration expires; drop accounts that already auto-unlocked
            if (name == "Locked-out users") hits.RemoveAll(delegate (SearchHit h) { return h.Extra == "lock expired"; });
            return hits;
        }

        static List<SearchHit> Run(AdConnection c, string baseDn, string filter)
        {
            return Run(c, baseDn, filter, MaxResults);
        }

        static List<SearchHit> Run(AdConnection c, string baseDn, string filter, int limit)
        {
            List<SearchHit> hits = new List<SearchHit>();
            TimeSpan? dur = c.Policy.LockoutDuration;
            foreach (AdRow r in c.Search(baseDn, filter, Props, SearchScope.Subtree, limit))
            {
                SearchHit h = new SearchHit();
                List<string> classes = r.GetStrings("objectClass");
                if (classes.Contains("computer")) h.Kind = AdObjectKind.Computer;
                else if (classes.Contains("group")) h.Kind = AdObjectKind.Group;
                else if (classes.Contains("user")) h.Kind = AdObjectKind.User;
                else h.Kind = AdObjectKind.Other;
                h.Name = r.Str("displayName").Length > 0 && h.Kind == AdObjectKind.User ? r.Str("displayName") : r.Str("name");
                h.SamAccountName = r.Str("sAMAccountName");
                h.DistinguishedName = r.Str("distinguishedName");
                int uac = r.Int("userAccountControl");
                h.Disabled = (uac & 2) != 0;
                if (h.Kind == AdObjectKind.Group) h.Extra = AdDecode.GroupTypeText(r.Int("groupType"));
                else if (h.Disabled) h.Extra = "Disabled";
                DateTime? lt = r.FileTime("lockoutTime");
                if (lt.HasValue)
                {
                    // the DC computes the real lock state (it honours fine-grained password policies);
                    // the domain-policy estimate is only a fallback when that attribute is not returned
                    bool expired = r.Has("msDS-User-Account-Control-Computed")
                        ? (r.Int("msDS-User-Account-Control-Computed") & 0x10) == 0
                        : dur.HasValue && dur.Value > TimeSpan.Zero && dur.Value != TimeSpan.MaxValue && lt.Value + dur.Value < DateTime.Now;
                    h.Extra = expired ? "lock expired" : "LOCKED";
                }
                hits.Add(h);
            }
            hits.Sort(delegate (SearchHit a, SearchHit b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return hits;
        }

        static List<SearchHit> FindGpos(AdConnection c, string text)
        {
            string match = text.Length == 0 ? "" :
                (text.IndexOf('*') >= 0 ? "(displayName=" + Wild(text) + ")"
                 : "(|(displayName=*" + AdDecode.LdapEscape(text) + "*)(name=*" + AdDecode.LdapEscape(text) + "*))");
            List<SearchHit> hits = new List<SearchHit>();
            foreach (AdRow r in c.Search("CN=Policies,CN=System," + c.DomainDn,
                "(&(objectClass=groupPolicyContainer)" + match + ")",
                new string[] { "displayName", "name", "distinguishedName", "flags" }, SearchScope.OneLevel, MaxResults))
            {
                SearchHit h = new SearchHit();
                h.Kind = AdObjectKind.Gpo;
                h.Name = r.Str("displayName");
                h.SamAccountName = r.Str("name");
                h.DistinguishedName = r.Str("distinguishedName");
                int flags = r.Int("flags");
                h.Extra = flags == 0 ? "" : (flags == 3 ? "All settings disabled" : flags == 1 ? "User side disabled" : "Computer side disabled");
                h.Disabled = flags == 3;
                hits.Add(h);
            }
            hits.Sort(delegate (SearchHit a, SearchHit b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return hits;
        }
    }
}
