using System;
using System.Collections.Generic;

namespace ADDoctor
{
    public enum Severity { OK = 0, Info = 1, Warning = 2, Critical = 3 }

    public enum AdObjectKind { User, Computer, Group, Gpo, OrganizationalUnit, Other }

    /// <summary>A single troubleshooting result shown on the Health tab.</summary>
    public class Finding
    {
        public Severity Severity;
        public string Title;
        public string Detail;
        public string Fix;
        /// <summary>Optional one-click fix the UI can offer: unlock, enable, resetpwd, lockoutsource.</summary>
        public string FixAction;

        public Finding(Severity s, string title, string detail, string fix)
        {
            Severity = s; Title = title; Detail = detail ?? ""; Fix = fix ?? "";
        }
    }

    /// <summary>Lightweight search hit for the results list.</summary>
    public class SearchHit
    {
        public AdObjectKind Kind;
        public string Name;
        public string SamAccountName;
        public string DistinguishedName;
        public string Extra;   // e.g. GPO GUID or "Disabled"
        public bool Disabled;
    }

    public class AttributeRow
    {
        public string Name;
        public string Value;
        public string Raw;
    }

    public class DcLogonInfo
    {
        public string DcName;
        public string Site;
        public bool IsPdc;
        public bool Reachable;
        public string Error;
        public DateTime? LastLogon;
        public int BadPwdCount;
        public DateTime? BadPasswordTime;
        public DateTime? LockoutTime;
        public DateTime? PwdLastSet;
        public int LogonCount;
    }

    public class GroupNode
    {
        public string Name;
        public string DistinguishedName;
        public string Scope;
        public bool IsCircular;
        public bool IsPrimary;
        public List<GroupNode> Children = new List<GroupNode>();
    }

    public class MemberRow
    {
        public string Name;
        public string Sam;
        public string Kind;
        public string DistinguishedName;
        public bool Direct;
        public bool Disabled;
    }

    public class ReplAttrMeta
    {
        public string Attribute;
        public int Version;
        public DateTime? LastChange;
        public string OriginatingDc;
    }

    public class ReplValueMeta
    {
        public string Attribute;
        public string ObjectDn;
        public DateTime? Created;
        public DateTime? Deleted;
        public DateTime? LastChange;
        public int Version;
        public string OriginatingDc;
    }

    public class GpoLink
    {
        public string GpoGuid;      // {xxxxxxxx-...}
        public string GpoName;
        public string TargetDn;     // where it is linked
        public string TargetName;
        public bool LinkEnabled;
        public bool Enforced;
        public int LinkOrder;       // 1 = highest precedence inside the container
        public bool TargetBlocksInheritance;
    }

    public class GpoInfo
    {
        public string Guid;         // {xxxxxxxx-...}
        public string DisplayName;
        public string DistinguishedName;
        public int Flags;           // 0 enabled, 1 user disabled, 2 computer disabled, 3 all disabled
        public int AdUserVersion;
        public int AdComputerVersion;
        public int SysvolUserVersion = -1;
        public int SysvolComputerVersion = -1;
        public string SysvolError;
        public string FileSysPath;
        public string WmiFilterRaw;
        public string WmiFilterName;
        public string WmiFilterQuery;
        public string MachineExtensions;
        public string UserExtensions;
        public DateTime? Created;
        public DateTime? Changed;
        public bool HasLoopback;
        public List<GpoLink> Links = new List<GpoLink>();
        public List<GpoPermission> Permissions = new List<GpoPermission>();
        public List<GpoDcVersion> DcVersions = new List<GpoDcVersion>();

        /// <summary>Shallow copy with its own per-DC list (links and permissions are shared read-only).</summary>
        public GpoInfo Copy()
        {
            GpoInfo c = (GpoInfo)MemberwiseClone();
            c.DcVersions = new List<GpoDcVersion>();
            return c;
        }

        public bool UserSideEnabled { get { return (Flags & 1) == 0; } }
        public bool ComputerSideEnabled { get { return (Flags & 2) == 0; } }

        public string StatusText
        {
            get
            {
                switch (Flags)
                {
                    case 0: return "Enabled";
                    case 1: return "User settings disabled";
                    case 2: return "Computer settings disabled";
                    case 3: return "All settings disabled";
                    default: return "Unknown (" + Flags + ")";
                }
            }
        }
    }

    public class GpoDcVersion
    {
        public string Dc;
        public string AdVersion;
        public string SysvolVersion;
        public bool Match;
        public string Error;
    }

    public class GpoPermission
    {
        public string Trustee;
        public string Sid;
        public bool Allow;
        public bool Read;
        public bool Apply;
        public bool Edit;
        public bool Inherited;
    }

    public class AppliedGpo
    {
        public int Precedence;
        public string GpoName;
        public string GpoGuid;
        public string LinkedAt;
        public bool Enforced;
        public bool Applies;
        public string Status;       // "Applied" or reason it is filtered
        public string WmiFilter;
    }

    /// <summary>One msFVE-RecoveryInformation object stored under a computer account.</summary>
    public class BitLockerKey
    {
        public DateTime? Created;
        public string PasswordId;        // {GUID} shown as "Key ID" on the recovery screen (first 8 chars)
        public string RecoveryPassword;  // 48 digits; empty if the caller may not read it
        public bool Readable { get { return !string.IsNullOrEmpty(RecoveryPassword); } }
        public string ShortId { get { return string.IsNullOrEmpty(PasswordId) ? "" : PasswordId.Trim('{', '}').Split('-')[0].ToUpperInvariant(); } }
    }

    /// <summary>Live BitLocker state of one volume, read over WMI from the device.</summary>
    public class BitLockerVolume
    {
        public string Drive;
        public string Protection;
        public string Conversion;
        public int Percent;
        public string Method;
        public string Lock;
        public bool Protected;
    }

    public class EventItem
    {
        public DateTime Time;
        public string Dc;
        public int EventId;
        public string Description;
        public string Target;
        public string By;
        public string Source;
        public string Detail;
    }
}
