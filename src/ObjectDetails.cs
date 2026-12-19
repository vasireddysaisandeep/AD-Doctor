using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace ADDoctor
{
    /// <summary>Everything the UI shows for one selected object.</summary>
    public class ObjectDetails
    {
        public AdObjectKind Kind;
        public string Dn;
        public string Name;
        public string Sam;
        public AdRow Row;
        public bool Disabled;
        public bool LockedOut;

        public List<KeyValuePair<string, string>> Summary = new List<KeyValuePair<string, string>>();
        public List<Finding> Findings = new List<Finding>();
        public List<AttributeRow> Attributes = new List<AttributeRow>();
        public List<DcLogonInfo> DcLogons = new List<DcLogonInfo>();
        public List<GroupNode> MemberOfTree = new List<GroupNode>();
        public List<MemberRow> EffectiveGroups = new List<MemberRow>();
        public List<MemberRow> Members = new List<MemberRow>();
        public List<GroupNode> MembersTree = new List<GroupNode>();
        public List<ReplAttrMeta> AttrMeta = new List<ReplAttrMeta>();
        public List<ReplValueMeta> ValueMeta = new List<ReplValueMeta>();
        public List<AppliedGpo> AppliedGpos = new List<AppliedGpo>();
        public string AppliedGpoNote = "";
        public GpoInfo Gpo;
        public List<BitLockerKey> BitLockerKeys = new List<BitLockerKey>();
        public string BitLockerError;
        public DeviceLive Device;          // computers: live IP / signed-in user, filled in by the Overview page on first view
        public List<string> Errors = new List<string>();

        public void AddSummary(string k, string v) { Summary.Add(new KeyValuePair<string, string>(k, v ?? "")); }

        public Finding Add(Severity s, string title, string detail, string fix)
        {
            Finding f = new Finding(s, title, detail, fix);
            Findings.Add(f);
            return f;
        }

        public Severity WorstSeverity
        {
            get
            {
                Severity w = Severity.OK;
                foreach (Finding f in Findings) if (f.Severity > w) w = f.Severity;
                return w;
            }
        }

        public void SortFindings()
        {
            // stable sort: most severe first
            List<Finding> sorted = new List<Finding>();
            for (int s = 3; s >= 0; s--)
                foreach (Finding f in Findings) if ((int)f.Severity == s) sorted.Add(f);
            Findings = sorted;
        }

        /// <summary>Builds the "All attributes" list from the raw row.</summary>
        public void FillAttributes(params string[] skip)
        {
            HashSet<string> skipSet = new HashSet<string>(skip, StringComparer.OrdinalIgnoreCase);
            skipSet.Add("adspath");
            // never show (or export) confidential secrets that "*" may return to privileged readers
            foreach (string secret in new string[] { "ms-Mcs-AdmPwd", "msLAPS-Password", "msLAPS-EncryptedPassword", "msLAPS-EncryptedPasswordHistory",
                                                     "msLAPS-EncryptedDSRMPassword", "msLAPS-EncryptedDSRMPasswordHistory", "msFVE-RecoveryPassword", "unicodePwd", "userPassword" })
                skipSet.Add(secret);
            List<string> names = new List<string>(Row.Props.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string n in names)
            {
                if (skipSet.Contains(n)) continue;
                foreach (object v in Row.GetAll(n))
                {
                    AttributeRow a = new AttributeRow();
                    a.Name = n;
                    a.Value = AdDecode.FormatValue(n, v);
                    a.Raw = v is byte[] ? AdDecode.Hex((byte[])v, 32) : Convert.ToString(v, CultureInfo.InvariantCulture);
                    Attributes.Add(a);
                }
            }
        }

        public void FillReplication()
        {
            AttrMeta = ReplParser.ParseAttr(Row.GetAll("msDS-ReplAttributeMetaData"));
            ValueMeta = ReplParser.ParseValue(Row.GetAll("msDS-ReplValueMetaData"));
        }
    }

    /// <summary>Parses the XML returned by msDS-ReplAttributeMetaData / msDS-ReplValueMetaData.</summary>
    public static class ReplParser
    {
        static XElement Load(object o)
        {
            string s = o as string;
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim('\0', ' ', '\r', '\n');
            try { return XElement.Parse(s); } catch { return null; }
        }

        static string V(XElement e, string name)
        {
            XElement c = e.Element(name);
            return c == null ? "" : c.Value;
        }

        static DateTime? T(XElement e, string name)
        {
            string s = V(e, name);
            DateTime d;
            if (s.Length == 0) return null;
            if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d)) return null;
            if (d.Year <= 1601) return null;
            return DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime();
        }

        static int I(XElement e, string name)
        {
            int i; int.TryParse(V(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out i); return i;
        }

        public static List<ReplAttrMeta> ParseAttr(List<object> values)
        {
            List<ReplAttrMeta> list = new List<ReplAttrMeta>();
            foreach (object o in values)
            {
                XElement e = Load(o);
                if (e == null) continue;
                ReplAttrMeta m = new ReplAttrMeta();
                m.Attribute = V(e, "pszAttributeName");
                m.Version = I(e, "dwVersion");
                m.LastChange = T(e, "ftimeLastOriginatingChange");
                m.OriginatingDc = AdDecode.ServerFromNtdsDn(V(e, "pszLastOriginatingDsaDN"));
                list.Add(m);
            }
            list.Sort(delegate (ReplAttrMeta a, ReplAttrMeta b)
            {
                DateTime da = a.LastChange ?? DateTime.MinValue, db = b.LastChange ?? DateTime.MinValue;
                return db.CompareTo(da);
            });
            return list;
        }

        public static List<ReplValueMeta> ParseValue(List<object> values)
        {
            List<ReplValueMeta> list = new List<ReplValueMeta>();
            foreach (object o in values)
            {
                XElement e = Load(o);
                if (e == null) continue;
                ReplValueMeta m = new ReplValueMeta();
                m.Attribute = V(e, "pszAttributeName");
                m.ObjectDn = V(e, "pszObjectDn");
                m.Created = T(e, "ftimeCreated");
                m.Deleted = T(e, "ftimeDeleted");
                m.LastChange = T(e, "ftimeLastOriginatingChange");
                m.Version = I(e, "dwVersion");
                m.OriginatingDc = AdDecode.ServerFromNtdsDn(V(e, "pszLastOriginatingDsaDN"));
                list.Add(m);
            }
            list.Sort(delegate (ReplValueMeta a, ReplValueMeta b)
            {
                DateTime da = a.LastChange ?? DateTime.MinValue, db = b.LastChange ?? DateTime.MinValue;
                return db.CompareTo(da);
            });
            return list;
        }
    }
}
