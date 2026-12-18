using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Principal;
using System.Text;

namespace ADDoctor
{
    /// <summary>Helpers that turn raw AD attribute values into something an admin can read.</summary>
    public static class AdDecode
    {
        public const string DateFormat = "yyyy-MM-dd HH:mm:ss";

        static readonly HashSet<string> FileTimeAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pwdLastSet", "lastLogon", "lastLogonTimestamp", "badPasswordTime", "lockoutTime",
            "accountExpires", "msDS-UserPasswordExpiryTimeComputed", "lastLogoff", "creationTime",
            "ms-Mcs-AdmPwdExpirationTime", "msLAPS-PasswordExpirationTime", "msDS-LastSuccessfulInteractiveLogonTime",
            "msDS-LastFailedInteractiveLogonTime"
        };

        static readonly HashSet<string> IntervalAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "maxPwdAge", "minPwdAge", "lockoutDuration", "lockOutObservationWindow", "forceLogoff",
            "msDS-MaximumPasswordAge", "msDS-MinimumPasswordAge", "msDS-LockoutDuration", "msDS-LockoutObservationWindow"
        };

        static readonly HashSet<string> SidAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "objectSid", "sIDHistory", "securityIdentifier", "tokenGroups", "tokenGroupsGlobalAndUniversal"
        };

        static readonly HashSet<string> GuidAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "objectGUID", "msExchMailboxGuid", "mS-DS-ConsistencyGuid", "msDS-ConsistencyGuid", "invocationId", "schemaIDGUID"
        };

        public static readonly KeyValuePair<int, string>[] UacFlags = new KeyValuePair<int, string>[]
        {
            new KeyValuePair<int,string>(0x0001, "SCRIPT"),
            new KeyValuePair<int,string>(0x0002, "ACCOUNTDISABLE"),
            new KeyValuePair<int,string>(0x0008, "HOMEDIR_REQUIRED"),
            new KeyValuePair<int,string>(0x0010, "LOCKOUT"),
            new KeyValuePair<int,string>(0x0020, "PASSWD_NOTREQD"),
            new KeyValuePair<int,string>(0x0040, "PASSWD_CANT_CHANGE"),
            new KeyValuePair<int,string>(0x0080, "ENCRYPTED_TEXT_PWD_ALLOWED"),
            new KeyValuePair<int,string>(0x0100, "TEMP_DUPLICATE_ACCOUNT"),
            new KeyValuePair<int,string>(0x0200, "NORMAL_ACCOUNT"),
            new KeyValuePair<int,string>(0x0800, "INTERDOMAIN_TRUST_ACCOUNT"),
            new KeyValuePair<int,string>(0x1000, "WORKSTATION_TRUST_ACCOUNT"),
            new KeyValuePair<int,string>(0x2000, "SERVER_TRUST_ACCOUNT"),
            new KeyValuePair<int,string>(0x10000, "DONT_EXPIRE_PASSWORD"),
            new KeyValuePair<int,string>(0x20000, "MNS_LOGON_ACCOUNT"),
            new KeyValuePair<int,string>(0x40000, "SMARTCARD_REQUIRED"),
            new KeyValuePair<int,string>(0x80000, "TRUSTED_FOR_DELEGATION"),
            new KeyValuePair<int,string>(0x100000, "NOT_DELEGATED"),
            new KeyValuePair<int,string>(0x200000, "USE_DES_KEY_ONLY"),
            new KeyValuePair<int,string>(0x400000, "DONT_REQ_PREAUTH"),
            new KeyValuePair<int,string>(0x800000, "PASSWORD_EXPIRED"),
            new KeyValuePair<int,string>(0x1000000, "TRUSTED_TO_AUTH_FOR_DELEGATION"),
            new KeyValuePair<int,string>(0x2000000, "NO_AUTH_DATA_REQUIRED"),
            new KeyValuePair<int,string>(0x4000000, "PARTIAL_SECRETS_ACCOUNT")
        };

        /// <summary>Client-side extension GUIDs found in gPCMachineExtensionNames / gPCUserExtensionNames.</summary>
        public static readonly Dictionary<string, string> CseNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "{35378EAC-683F-11D2-A89A-00C04FBBCFA2}", "Registry (Administrative Templates)" },
            { "{827D319E-6EAC-11D2-A4EA-00C04F79F83A}", "Security Settings" },
            { "{42B5FAAE-6536-11D2-AE5A-0000F87571E3}", "Scripts (Startup/Shutdown/Logon/Logoff)" },
            { "{25537BA6-77A8-11D2-9B6C-0000F8080861}", "Folder Redirection" },
            { "{C6DC5466-785A-11D2-84D0-00C04FB169F7}", "Software Installation" },
            { "{B1BE8D72-6EAC-11D2-A4EA-00C04F79F83A}", "EFS Recovery" },
            { "{E437BC1C-AA7D-11D2-A382-00C04F991E27}", "IP Security" },
            { "{3610EDA5-77EF-11D2-8DC5-00C04FA31A66}", "Disk Quotas" },
            { "{0ACDD40C-75AC-47AB-BAA0-BF6DE7E7FE63}", "Wireless Network Policies" },
            { "{B587E2B1-4D59-4E7E-AED9-22B9DF11D053}", "Wired Network Policies" },
            { "{F3CCC681-B74C-4060-9F26-CD84525DCA2A}", "Advanced Audit Policy" },
            { "{5794DAFD-BE60-433F-88A2-1A31939AC01F}", "Preferences: Drive Maps" },
            { "{BC75B1ED-5833-4858-9BB8-CBF0B166DF9D}", "Preferences: Printers" },
            { "{7150F9BF-48AD-4DA4-A49C-29EF4A8369BA}", "Preferences: Files" },
            { "{6232C319-91AC-4931-9385-E70C2B099F0E}", "Preferences: Folders" },
            { "{B087BE9D-ED37-454F-AF9C-04291E351182}", "Preferences: Registry" },
            { "{AADCED64-746C-4633-A97C-D61349046527}", "Preferences: Scheduled Tasks" },
            { "{17D89FEC-5C44-4972-B12D-241CAEF74509}", "Preferences: Local Users and Groups" },
            { "{C418DD9D-0D14-4EFB-8FBF-CFE535C8FAC7}", "Preferences: Shortcuts" },
            { "{0E28E245-9368-4853-AD84-6DA3BA35BB75}", "Preferences: Environment" },
            { "{74EE6C03-5363-4554-B161-627540339CAB}", "Preferences: Ini Files" },
            { "{91FBB303-0CD5-4055-BF42-E512A681B325}", "Preferences: Services" },
            { "{E62688F0-25FD-4C90-BFF5-F508B9D2E31F}", "Preferences: Power Options" },
            { "{E47248BA-94CC-49C4-BBB5-9EB7F05183D0}", "Preferences: Internet Settings" },
            { "{728EE579-943C-4519-9EF7-AB56765798ED}", "Preferences: Data Sources" },
            { "{6A4C88C6-C502-4F74-8F60-2CB23EDC24E2}", "Preferences: Network Shares" },
            { "{1A6364EB-776B-4120-ADE1-B63A406A76B5}", "Preferences: Devices" },
            { "{A3F3E39B-5D83-4940-B954-28315B82F0A8}", "Preferences: Folder Options" },
            { "{E5094040-C46C-4115-B030-04FB2E545B00}", "Preferences: Regional Options" },
            { "{3A0DBA37-F8B2-4356-83DE-3E90BD5C261F}", "Preferences: Network Options" },
            { "{8A28E2C5-8D06-49A4-A08C-632DAA493E17}", "Deployed Printer Connections" },
            { "{426031C0-0B47-4852-B0CA-AC3D37BFCB39}", "QoS Packet Scheduler" },
            { "{3060E8CE-7020-11D2-842D-00C04FA372D4}", "Remote Installation Services" }
        };

        // ---------------- time helpers ----------------

        public static DateTime? FromFileTime(object v)
        {
            if (v == null) return null;
            long l;
            try { l = Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch { return null; }
            if (l <= 0 || l == long.MaxValue) return null;
            try { return DateTime.FromFileTimeUtc(l).ToLocalTime(); }
            catch { return null; }
        }

        public static string Fmt(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString(DateFormat, CultureInfo.InvariantCulture) : "";
        }

        public static string FmtOrNever(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString(DateFormat, CultureInfo.InvariantCulture) : "Never";
        }

        public static string Ago(DateTime? d)
        {
            if (!d.HasValue) return "";
            TimeSpan t = DateTime.Now - d.Value;
            bool future = t.Ticks < 0;
            if (future) t = t.Negate();
            string s;
            if (t.TotalMinutes < 1) s = "just now";
            else if (t.TotalHours < 1) s = (int)t.TotalMinutes + " min";
            else if (t.TotalDays < 1) s = (int)t.TotalHours + " h";
            else s = (int)t.TotalDays + " days";
            if (s == "just now") return s;
            return future ? "in " + s : s + " ago";
        }

        public static TimeSpan? FromInterval(object v)
        {
            if (v == null) return null;
            long l;
            try { l = Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch { return null; }
            if (l == long.MinValue) return TimeSpan.MaxValue; // "never"
            if (l < 0) l = -l;
            return TimeSpan.FromTicks(l);
        }

        public static string FmtSpan(TimeSpan? t)
        {
            if (!t.HasValue) return "";
            if (t.Value == TimeSpan.MaxValue || t.Value.TotalDays > 36500) return "Never";
            if (t.Value == TimeSpan.Zero) return "0 (not set)";
            if (t.Value.TotalDays >= 1) return t.Value.TotalDays.ToString("0.##", CultureInfo.InvariantCulture) + " days";
            if (t.Value.TotalHours >= 1) return t.Value.TotalHours.ToString("0.##", CultureInfo.InvariantCulture) + " hours";
            return t.Value.TotalMinutes.ToString("0.##", CultureInfo.InvariantCulture) + " minutes";
        }

        public static DateTime AsLocal(DateTime d)
        {
            if (d.Kind == DateTimeKind.Local) return d;
            return DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime();
        }

        // ---------------- flags ----------------

        public static string UacText(int uac)
        {
            List<string> parts = new List<string>();
            foreach (KeyValuePair<int, string> kv in UacFlags)
                if ((uac & kv.Key) != 0) parts.Add(kv.Value);
            return uac.ToString(CultureInfo.InvariantCulture) + " (" + string.Join(", ", parts.ToArray()) + ")";
        }

        public static string GroupScope(int groupType)
        {
            if ((groupType & 0x1) != 0) return "Builtin Local";
            if ((groupType & 0x2) != 0) return "Global";
            if ((groupType & 0x4) != 0) return "Domain Local";
            if ((groupType & 0x8) != 0) return "Universal";
            return "Unknown";
        }

        public static bool IsSecurityGroup(int groupType)
        {
            return (groupType & unchecked((int)0x80000000)) != 0;
        }

        public static string GroupTypeText(int groupType)
        {
            return GroupScope(groupType) + " " + (IsSecurityGroup(groupType) ? "Security" : "Distribution");
        }

        public static string CseList(string extensionNames)
        {
            List<string> names = new List<string>();
            foreach (string g in ParseCseGuids(extensionNames))
            {
                string n;
                names.Add(CseNames.TryGetValue(g, out n) ? n : g);
            }
            return string.Join("; ", names.ToArray());
        }

        /// <summary>Format is [{CSE}{Tool}...][{CSE}{Tool}...]; we take the first GUID of each bracket.</summary>
        public static List<string> ParseCseGuids(string s)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(s)) return list;
            int i = 0;
            while ((i = s.IndexOf('[', i)) >= 0)
            {
                int open = s.IndexOf('{', i);
                int close = open >= 0 ? s.IndexOf('}', open) : -1;
                if (open < 0 || close < 0) break;
                string g = s.Substring(open, close - open + 1).ToUpperInvariant();
                if (!list.Contains(g)) list.Add(g);
                int end = s.IndexOf(']', close);
                if (end < 0) break;
                i = end + 1;
            }
            return list;
        }

        // ---------------- binary helpers ----------------

        public static string SidToString(byte[] b)
        {
            try { return new SecurityIdentifier(b, 0).Value; } catch { return Hex(b, 64); }
        }

        public static string Hex(byte[] b, int max)
        {
            if (b == null) return "";
            StringBuilder sb = new StringBuilder();
            int n = Math.Min(b.Length, max);
            for (int i = 0; i < n; i++) sb.Append(b[i].ToString("X2"));
            if (b.Length > max) sb.Append("... (" + b.Length + " bytes)");
            return sb.ToString();
        }

        public static string SidToLdapFilterValue(SecurityIdentifier sid)
        {
            byte[] b = new byte[sid.BinaryLength];
            sid.GetBinaryForm(b, 0);
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append('\\').Append(x.ToString("X2"));
            return sb.ToString();
        }

        public static string LdapEscape(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\5c"); break;
                    case '*': sb.Append("\\2a"); break;
                    case '(': sb.Append("\\28"); break;
                    case ')': sb.Append("\\29"); break;
                    case '\0': sb.Append("\\00"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>Logon hours: 21 bytes, one bit per hour, starting Sunday 00:00 UTC.</summary>
        public static bool? LogonAllowedNow(byte[] hours)
        {
            if (hours == null || hours.Length < 21) return null;
            DateTime utc = DateTime.UtcNow;
            int hourOfWeek = (int)utc.DayOfWeek * 24 + utc.Hour;
            int b = hourOfWeek / 8, bit = hourOfWeek % 8;
            return (hours[b] & (1 << bit)) != 0;
        }

        public static bool LogonHoursRestricted(byte[] hours)
        {
            if (hours == null || hours.Length < 21) return false;
            for (int i = 0; i < 21; i++) if (hours[i] != 0xFF) return true;
            return false;
        }

        // ---------------- DN helpers ----------------

        /// <summary>Splits a DN into RDN components, honouring escaped commas.</summary>
        public static List<string> SplitDn(string dn)
        {
            List<string> parts = new List<string>();
            if (string.IsNullOrEmpty(dn)) return parts;
            StringBuilder cur = new StringBuilder();
            for (int i = 0; i < dn.Length; i++)
            {
                char c = dn[i];
                if (c == '\\' && i + 1 < dn.Length) { cur.Append(c).Append(dn[i + 1]); i++; continue; }
                if (c == ',') { parts.Add(cur.ToString().Trim()); cur.Length = 0; continue; }
                cur.Append(c);
            }
            if (cur.Length > 0) parts.Add(cur.ToString().Trim());
            return parts;
        }

        public static string ParentDn(string dn)
        {
            List<string> p = SplitDn(dn);
            if (p.Count <= 1) return null;
            return string.Join(",", p.GetRange(1, p.Count - 1).ToArray());
        }

        public static string RdnValue(string dn)
        {
            List<string> p = SplitDn(dn);
            if (p.Count == 0) return dn ?? "";
            string first = p[0];
            int eq = first.IndexOf('=');
            string v = eq >= 0 ? first.Substring(eq + 1) : first;
            return v.Replace("\\,", ",").Replace("\\#", "#").Replace("\\\\", "\\");
        }

        public static string DnToDns(string dn)
        {
            List<string> labels = new List<string>();
            foreach (string p in SplitDn(dn))
                if (p.StartsWith("DC=", StringComparison.OrdinalIgnoreCase)) labels.Add(p.Substring(3));
            return string.Join(".", labels.ToArray());
        }

        /// <summary>CN=NTDS Settings,CN=DC01,CN=Servers,... -> DC01</summary>
        public static string ServerFromNtdsDn(string dn)
        {
            List<string> p = SplitDn(dn);
            if (p.Count >= 2 && p[0].StartsWith("CN=NTDS Settings", StringComparison.OrdinalIgnoreCase))
                return RdnValue(p[1]);
            if (p.Count > 0 && p[0].IndexOf("DEL:", StringComparison.OrdinalIgnoreCase) >= 0) return "(deleted DC)";
            return dn ?? "";
        }

        /// <summary>Short readable path like corp.local/Sales/Users</summary>
        public static string ContainerPath(string dn)
        {
            List<string> p = SplitDn(dn);
            List<string> ous = new List<string>();
            List<string> dcs = new List<string>();
            foreach (string s in p)
            {
                if (s.StartsWith("DC=", StringComparison.OrdinalIgnoreCase)) dcs.Add(s.Substring(3));
                else ous.Insert(0, RdnValue(s));
            }
            string path = string.Join(".", dcs.ToArray());
            if (ous.Count > 0) path += "/" + string.Join("/", ous.ToArray());
            return path;
        }

        // ---------------- generic formatting ----------------

        public static string FormatValue(string attr, object v)
        {
            if (v == null) return "";
            byte[] bytes = v as byte[];
            if (bytes != null)
            {
                if (SidAttrs.Contains(attr)) return SidToString(bytes);
                if (GuidAttrs.Contains(attr) && bytes.Length == 16) return new Guid(bytes).ToString("B");
                if (string.Equals(attr, "logonHours", StringComparison.OrdinalIgnoreCase))
                    return LogonHoursRestricted(bytes) ? "Restricted (allowed now: " + (LogonAllowedNow(bytes) == true ? "yes" : "NO") + ")" : "All hours allowed";
                if (string.Equals(attr, "nTSecurityDescriptor", StringComparison.OrdinalIgnoreCase))
                    return "(security descriptor, " + bytes.Length + " bytes - see Permissions)";
                return Hex(bytes, 48);
            }
            if (v is DateTime) return AsLocal((DateTime)v).ToString(DateFormat, CultureInfo.InvariantCulture);
            if (FileTimeAttrs.Contains(attr) && (v is long || v is int))
            {
                long l = Convert.ToInt64(v, CultureInfo.InvariantCulture);
                if (l == 0) return string.Equals(attr, "pwdLastSet", StringComparison.OrdinalIgnoreCase) ? "0 (must change at next logon)" : "0 (never)";
                if (l == long.MaxValue) return "Never";
                DateTime? d = FromFileTime(l);
                return d.HasValue ? Fmt(d) + "  (" + Ago(d) + ")" : l.ToString(CultureInfo.InvariantCulture);
            }
            if (IntervalAttrs.Contains(attr) && (v is long || v is int)) return FmtSpan(FromInterval(v));
            if (v is int)
            {
                int i = (int)v;
                if (string.Equals(attr, "userAccountControl", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(attr, "msDS-User-Account-Control-Computed", StringComparison.OrdinalIgnoreCase))
                    return UacText(i);
                if (string.Equals(attr, "groupType", StringComparison.OrdinalIgnoreCase))
                    return i.ToString(CultureInfo.InvariantCulture) + " (" + GroupTypeText(i) + ")";
                if (string.Equals(attr, "msDS-SupportedEncryptionTypes", StringComparison.OrdinalIgnoreCase))
                    return i.ToString(CultureInfo.InvariantCulture) + " (" + EncTypes(i) + ")";
            }
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static string EncTypes(int v)
        {
            List<string> l = new List<string>();
            if ((v & 1) != 0) l.Add("DES-CBC-CRC");
            if ((v & 2) != 0) l.Add("DES-CBC-MD5");
            if ((v & 4) != 0) l.Add("RC4");
            if ((v & 8) != 0) l.Add("AES128");
            if ((v & 16) != 0) l.Add("AES256");
            return l.Count == 0 ? "default" : string.Join(", ", l.ToArray());
        }

        public static string SeverityText(Severity s)
        {
            switch (s)
            {
                case Severity.Critical: return "CRITICAL";
                case Severity.Warning: return "Warning";
                case Severity.Info: return "Info";
                default: return "OK";
            }
        }
    }
}
