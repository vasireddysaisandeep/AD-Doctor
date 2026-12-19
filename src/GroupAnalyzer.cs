using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.Security.Principal;

namespace ADDoctor
{
    public static class GroupAnalyzer
    {
        const int MaxNested = 5000;
        const int MaxTreeNodes = 2000;

        static AdRow GetGroup(AdConnection c, string dn, Dictionary<string, AdRow> cache)
        {
            AdRow r;
            if (cache.TryGetValue(dn, out r)) return r;
            try { r = c.FindBase(dn, new string[] { "name", "groupType", "memberOf", "distinguishedName" }); }
            catch { r = null; }
            cache[dn] = r;
            return r;
        }

        /// <summary>Walks memberOf upwards, flagging circular nesting.</summary>
        public static void BuildMemberOfTree(AdConnection c, List<string> memberOf, List<GroupNode> into,
            HashSet<string> path, Dictionary<string, AdRow> cache, int depth)
        {
            memberOf.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string g in memberOf)
            {
                GroupNode n = new GroupNode();
                n.DistinguishedName = g;
                n.Name = AdDecode.RdnValue(g);
                into.Add(n);
                if (path.Contains(g)) { n.IsCircular = true; continue; }
                if (depth > 30 || cache.Count > MaxTreeNodes) continue;
                AdRow gr = GetGroup(c, g, cache);
                if (gr == null) continue;
                n.Scope = AdDecode.GroupTypeText(gr.Int("groupType"));
                path.Add(g);
                BuildMemberOfTree(c, gr.GetStrings("memberOf"), n.Children, path, cache, depth + 1);
                path.Remove(g);
            }
        }

        /// <summary>Walks nested member groups downwards.</summary>
        static void BuildMembersTree(AdConnection c, string groupDn, List<GroupNode> into, HashSet<string> path, int[] counter, int depth)
        {
            List<AdRow> kids;
            try
            {
                kids = c.Search(c.DomainDn, "(&(objectCategory=group)(memberOf=" + AdDecode.LdapEscape(groupDn) + "))",
                    new string[] { "name", "distinguishedName", "groupType" }, SearchScope.Subtree, 500);
            }
            catch { return; }
            kids.Sort(delegate (AdRow a, AdRow b) { return string.Compare(a.Str("name"), b.Str("name"), StringComparison.OrdinalIgnoreCase); });
            foreach (AdRow k in kids)
            {
                if (++counter[0] > MaxTreeNodes) return;
                GroupNode n = new GroupNode();
                n.Name = k.Str("name");
                n.DistinguishedName = k.Str("distinguishedName");
                n.Scope = AdDecode.GroupTypeText(k.Int("groupType"));
                into.Add(n);
                if (path.Contains(n.DistinguishedName)) { n.IsCircular = true; continue; }
                if (depth > 30) continue;
                path.Add(n.DistinguishedName);
                BuildMembersTree(c, n.DistinguishedName, n.Children, path, counter, depth + 1);
                path.Remove(n.DistinguishedName);
            }
        }

        /// <summary>Groups Windows creates itself: BUILTIN (S-1-5-32-...), the system group type bit, or a domain RID below 1000
        /// (Domain Admins, DnsUpdateProxy, Cloneable Domain Controllers and so on). They cannot or should not be deleted.</summary>
        internal static bool IsDefaultGroup(SecurityIdentifier sid, int groupType)
        {
            if ((groupType & 0x1) != 0) return true;
            if (sid == null) return false;
            if (sid.Value.StartsWith("S-1-5-32-", StringComparison.Ordinal)) return true;
            int dash = sid.Value.LastIndexOf('-');
            int rid;
            return dash > 0 && int.TryParse(sid.Value.Substring(dash + 1), out rid) && rid < 1000;
        }

        static bool HasCircular(List<GroupNode> nodes)
        {
            foreach (GroupNode n in nodes) if (n.IsCircular || HasCircular(n.Children)) return true;
            return false;
        }

        static int Depth(List<GroupNode> nodes)
        {
            int max = 0;
            foreach (GroupNode n in nodes) max = Math.Max(max, 1 + Depth(n.Children));
            return max;
        }

        static string KindOf(AdRow r)
        {
            List<string> cls = r.GetStrings("objectClass");
            if (cls.Contains("computer")) return "Computer";
            if (cls.Contains("group")) return "Group";
            if (cls.Contains("foreignSecurityPrincipal")) return "Foreign principal";
            if (cls.Contains("contact")) return "Contact";
            if (cls.Contains("user")) return "User";
            return cls.Count > 0 ? cls[cls.Count - 1] : "";
        }

        static MemberRow ToMember(AdRow r, bool direct)
        {
            MemberRow m = new MemberRow();
            m.Name = r.Str("name");
            m.Sam = r.Str("sAMAccountName");
            m.Kind = KindOf(r);
            m.DistinguishedName = r.Str("distinguishedName");
            m.Direct = direct;
            m.Disabled = (r.Int("userAccountControl") & 2) != 0;
            return m;
        }

        public static ObjectDetails Load(AdConnection c, string dn)
        {
            ObjectDetails d = new ObjectDetails();
            d.Kind = AdObjectKind.Group;
            d.Dn = dn;
            d.Row = c.FindBase(dn, new string[] { "*", "msDS-ReplAttributeMetaData", "msDS-ReplValueMetaData", "canonicalName" });
            if (d.Row == null) throw new InvalidOperationException("Group not found: " + dn);
            AdRow r = d.Row;
            d.Name = r.Str("name");
            d.Sam = r.Str("sAMAccountName");
            d.FillAttributes("msDS-ReplAttributeMetaData", "msDS-ReplValueMetaData");
            d.FillReplication();

            int gt = r.Int("groupType");
            bool security = AdDecode.IsSecurityGroup(gt);
            byte[] sidBytes = r.Bytes("objectSid");
            SecurityIdentifier sid = sidBytes != null ? new SecurityIdentifier(sidBytes, 0) : null;
            string[] memberProps = { "name", "sAMAccountName", "objectClass", "userAccountControl", "distinguishedName" };

            // ---- members
            List<string> directDns = new List<string>();
            bool memberReadFailed = false;
            try { directDns = c.GetRangedValues(dn, "member"); }
            catch (Exception ex) { d.Errors.Add("member attribute: " + ex.Message); memberReadFailed = true; }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (AdRow m in c.Search(c.DomainDn, "(memberOf=" + AdDecode.LdapEscape(dn) + ")", memberProps, SearchScope.Subtree, 0))
                {
                    MemberRow mr = ToMember(m, true);
                    if (seen.Add(mr.DistinguishedName)) d.Members.Add(mr);
                }
            }
            catch (Exception ex) { d.Errors.Add("Direct members: " + ex.Message); }
            // members we could not read by search (other domains etc.)
            foreach (string m in directDns)
            {
                if (seen.Contains(m)) continue;
                MemberRow mr = new MemberRow();
                mr.Name = AdDecode.RdnValue(m); mr.DistinguishedName = m; mr.Direct = true; mr.Kind = "(not readable)";
                seen.Add(m);
                d.Members.Add(mr);
            }

            int primaryCount = 0;
            if (sid != null && c.DomainSid != null && sid.AccountDomainSid != null && sid.AccountDomainSid.Equals(c.DomainSid))
            {
                string rid = sid.Value.Substring(sid.Value.LastIndexOf('-') + 1);
                try
                {
                    List<AdRow> prim = c.Search(c.DomainDn, "(primaryGroupID=" + rid + ")", memberProps, SearchScope.Subtree, MaxNested);
                    primaryCount = prim.Count;
                    if (prim.Count >= MaxNested)
                        d.Add(Severity.Info, "Primary-group member list truncated", "More than " + MaxNested + " accounts use this as their primary group; only the first " + MaxNested + " are listed.", "");
                    foreach (AdRow p in prim)
                    {
                        MemberRow mr = ToMember(p, true);
                        mr.Kind += " (primary group)";
                        if (seen.Add(mr.DistinguishedName)) d.Members.Add(mr);
                    }
                }
                catch { }
            }

            int nestedOnly = 0;
            bool nestedTruncated = false;
            try
            {
                List<AdRow> all = c.Search(c.DomainDn, "(memberOf:1.2.840.113556.1.4.1941:=" + AdDecode.LdapEscape(dn) + ")", memberProps, SearchScope.Subtree, MaxNested);
                nestedTruncated = all.Count >= MaxNested;
                foreach (AdRow m in all)
                {
                    MemberRow mr = ToMember(m, false);
                    if (seen.Add(mr.DistinguishedName)) { d.Members.Add(mr); nestedOnly++; }
                }
            }
            catch (Exception ex) { d.Errors.Add("Nested members: " + ex.Message); }

            d.Members.Sort(delegate (MemberRow a, MemberRow b)
            {
                if (a.Direct != b.Direct) return a.Direct ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            // ---- trees
            int[] counter = new int[1];
            HashSet<string> path = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            path.Add(dn);
            BuildMembersTree(c, dn, d.MembersTree, path, counter, 0);
            Dictionary<string, AdRow> cache = new Dictionary<string, AdRow>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> up = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            up.Add(dn);
            BuildMemberOfTree(c, r.GetStrings("memberOf"), d.MemberOfTree, up, cache, 0);

            // ---- findings
            int directCount = directDns.Count + primaryCount;
            int disabled = 0;
            foreach (MemberRow m in d.Members) if (m.Disabled) disabled++;

            if (directCount == 0 && !memberReadFailed)
            {
                if (IsDefaultGroup(sid, gt))
                    d.Add(Severity.Info, "Group is empty", "No direct members. This is a built-in group that Windows creates; many of them are empty by design.",
                        "Leave it in place. Built-in groups cannot be deleted; add members only when someone needs the role it grants.");
                else
                    d.Add(Severity.Warning, "Group is empty", "No direct members.", "If this group grants access or filters a GPO, nobody receives it. Add members or delete the group if unused.");
            }
            if (!security)
                d.Add(Severity.Info, "Distribution group", "Distribution groups have no SID in the user's token.",
                    "They cannot grant file/share permissions or GPO security filtering. Convert to a security group if that is the intent.");
            if (HasCircular(d.MembersTree) || HasCircular(d.MemberOfTree))
                d.Add(Severity.Warning, "Circular group nesting", "This group is (indirectly) a member of itself. Marked [CIRCULAR] in the trees.",
                    "Remove one of the memberships in the loop; circular nesting makes access hard to reason about and slows token building.");
            int depth = Math.Max(Depth(d.MembersTree), Depth(d.MemberOfTree));
            if (depth > 5)
                d.Add(Severity.Info, "Deep nesting (" + depth + " levels)", "Deep nesting makes effective access hard to troubleshoot.", "Flatten the structure where possible.");
            if (directCount > 5000)
                d.Add(Severity.Info, "Large group", directCount + " direct members.", "");
            if (disabled > 0)
                d.Add(Severity.Info, disabled + " disabled account(s) are members", "Disabled accounts still hold the membership.", "Consider removing them during cleanup.");
            if (r.Int("adminCount") == 1)
                d.Add(Severity.Info, "Protected group (adminCount = 1)", "This group is or was privileged; AdminSDHolder controls its permissions.", "");
            if (nestedTruncated)
                d.Add(Severity.Info, "Nested member list truncated", "Only the first " + MaxNested + " nested members are shown.", "");

            // ---- where it is used for GPO security filtering
            if (sid != null)
            {
                try
                {
                    List<string> used = new List<string>();
                    foreach (GpoInfo g in GpoAnalyzer.LoadAll(c, false))
                        foreach (GpoPermission p in g.Permissions)
                            if (p.Sid == sid.Value && p.Apply) used.Add(g.DisplayName + (p.Allow ? "" : " (DENY)"));
                    if (used.Count > 0)
                        d.Add(Severity.Info, "Used for GPO security filtering", string.Join(", ", used.ToArray()),
                            "Adding or removing members changes who receives these GPOs (after the user signs in again / the computer restarts).");
                }
                catch { }
            }

            foreach (string e in d.Errors) d.Add(Severity.Info, "Partial data", e, "Check your permissions.");
            if (d.WorstSeverity <= Severity.Info) d.Add(Severity.OK, "No problems found", "", "");
            d.SortFindings();

            d.AddSummary("Name", d.Name);
            d.AddSummary("Pre-2000 name", d.Sam);
            d.AddSummary("Type", AdDecode.GroupTypeText(gt));
            d.AddSummary("Email", r.Str("mail"));
            d.AddSummary("Managed by", AdDecode.RdnValue(r.Str("managedBy")));
            d.AddSummary("Location", AdDecode.ContainerPath(AdDecode.ParentDn(dn)));
            d.AddSummary("Direct members", directCount.ToString(CultureInfo.InvariantCulture) + (primaryCount > 0 ? " (incl. " + primaryCount + " via primary group)" : ""));
            d.AddSummary("Nested-only members", nestedOnly.ToString(CultureInfo.InvariantCulture) + (nestedTruncated ? "+" : ""));
            d.AddSummary("Member of", r.GetAll("memberOf").Count + " group(s) directly");
            d.AddSummary("SID", sid != null ? sid.Value : "");
            d.AddSummary("Created", AdDecode.Fmt(r.Date("whenCreated")));
            d.AddSummary("Changed", AdDecode.Fmt(r.Date("whenChanged")));
            d.AddSummary("Description", r.Str("description"));
            d.AddSummary("DN", dn);
            return d;
        }
    }
}
