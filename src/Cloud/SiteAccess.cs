using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace ADDoctor.Cloud
{
    /// <summary>Who may do what with a library, a folder or a file of a SharePoint site.</summary>
    public class SitePermission
    {
        public CloudSite Site;
        public string Library, Item, Url;           // Item: null for the library itself
        public bool Folder, Password;
        public string Kind, Right;                  // Kind: "Anyone", "Organization", "Chosen people" for links; "Person", "Group", "Site group" otherwise
        public bool Link;
        public List<string> People = new List<string>();
        public DateTime? Expires;
        public bool Guests;                         // somebody from outside is among them
        public string For { get { return People.Count > 0 ? string.Join("; ", People.ToArray()) : Kind == "Anyone" ? "Anyone with the link" : Kind == "Organization" ? "Everyone in the organization with the link" : "-"; } }
    }

    public class SiteAccess
    {
        public CloudSite Site;
        public DateTime Read;
        public string Error;                        // why (a part of) the site could not be read
        public int Items, Shared;                   // files and folders looked at, and how many of them are shared
        public List<SitePermission> Permissions = new List<SitePermission>();
        public int Count(string kind) { return Permissions.Count(p => p.Link && p.Kind == kind); }
    }

    public partial class CloudData
    {
        public readonly Dictionary<string, SiteAccess> SiteAccess = new Dictionary<string, SiteAccess>(StringComparer.OrdinalIgnoreCase);   // by site ID; filled when the user asks for it
    }

    /// <summary>Reads who has access to SharePoint sites. It looks at the names of files and folders and their sharing, never at what is in them.</summary>
    public static class SiteReader
    {
        public const int MaxItems = 50000, MaxShared = 500;

        public static bool CanRead(CloudSite s) { return s.Id.Length > 0 && !CloudText.IsConcealed(s.Id); }

        public static void Read(IGraph g, CloudData d, List<CloudSite> sites, Action<string> progress, CancellationToken cancel)
        {
            try { All(g, d, sites, progress, cancel); }
            finally { d.Findings = CloudChecks.Run(d); }   // also after a cancel: the sites read so far stay
        }

        static void All(IGraph g, CloudData d, List<CloudSite> sites, Action<string> progress, CancellationToken cancel)
        {
            int n = 0;
            foreach (CloudSite s in sites.Where(CanRead))
            {
                cancel.ThrowIfCancellationRequested();
                string head = "Site " + (++n).ToString(CultureInfo.CurrentCulture) + " of " + sites.Count(CanRead).ToString(CultureInfo.CurrentCulture) + ": " + s.Label;
                progress(head);
                SiteAccess a = new SiteAccess { Site = s, Read = DateTime.UtcNow };
                try { One(g, d, a, delegate (string t) { progress(head + ", " + t); }, cancel); }
                catch (GraphException ex) { a.Error = ex.Status == 403 || ex.Status == 404 ? "The signed-in account can't open this site." : GraphClient.Explain(ex, "The signed-in account can't open this site."); }
                d.SiteAccess[s.Id] = a;
            }
        }

        static void One(IGraph g, CloudData d, SiteAccess a, Action<string> progress, CancellationToken cancel)
        {
            bool more;
            foreach (JNode drive in g.All("/sites/" + a.Site.Id + "/drives?$select=id,name,webUrl", 500, out more))
            {
                string id = Uri.EscapeDataString(drive["id"].Str ?? ""), library = drive["name"].Str ?? "";
                foreach (JNode p in g.All("/drives/" + id + "/root/permissions", 1000, out more)) Add(d, a, p, library, null, drive["webUrl"].Str, true);
                progress("looking for shared files in " + library);
                List<JNode> items = g.All("/drives/" + id + "/root/delta?$select=id,name,webUrl,shared,folder,root,deleted&$top=1000", MaxItems, out more);
                if (more) a.Error = "Only the first " + MaxItems.ToString("N0", CultureInfo.CurrentCulture) + " files of " + library + " were looked at.";
                a.Items += items.Count;
                List<JNode> shared = items.Where(x => !x["shared"].IsNull && x["root"].IsNull && x["deleted"].IsNull).ToList();
                a.Shared += shared.Count;
                if (shared.Count > MaxShared) a.Error = "Only the first " + MaxShared.ToString("N0", CultureInfo.CurrentCulture) + " shared files and folders of " + library + " are listed.";
                int n = 0;
                foreach (JNode x in shared.Take(MaxShared))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (++n % 20 == 0) progress("shared file " + n + " of " + Math.Min(MaxShared, shared.Count) + " in " + library);
                    // what a file has from its folder or library is listed there already
                    foreach (JNode p in g.All("/drives/" + id + "/items/" + Uri.EscapeDataString(x["id"].Str ?? "") + "/permissions", 1000, out more))
                        if (p["inheritedFrom"].IsNull || p["inheritedFrom"]["id"].IsNull && p["inheritedFrom"]["path"].IsNull) Add(d, a, p, library, x["name"].Str ?? "", x["webUrl"].Str, !x["folder"].IsNull);
                }
            }
        }

        static void Add(CloudData d, SiteAccess a, JNode p, string library, string item, string url, bool folder)
        {
            JNode link = p["link"];
            SitePermission x = new SitePermission { Site = a.Site, Library = library, Item = item, Url = url, Folder = folder, Link = !link.IsNull, Expires = p["expirationDateTime"].Date, Password = p["hasPassword"].Bool == true };
            List<string> roles = p["roles"].Strings;
            string kind = null;
            foreach (JNode w in new JNode[] { p["grantedToV2"], p["grantedTo"] }.Where(w => !w.IsNull).Take(1).Concat(p["grantedToIdentitiesV2"].Items))
            {
                foreach (string k in new string[] { "user", "group", "siteGroup", "siteUser", "application" })
                {
                    JNode who = w[k];
                    if (who.IsNull) continue;
                    string login = who["loginName"].Str ?? "", mail = who["email"].Str, name = who["displayName"].Str ?? mail ?? login;
                    if (login.IndexOf("spo-grid-all-users", StringComparison.OrdinalIgnoreCase) >= 0) name = "Everyone except external users";
                    if (string.IsNullOrEmpty(name)) continue;
                    if (kind == null) kind = k == "group" ? "Group" : k == "siteGroup" ? "Site group" : k == "application" ? "App" : "Person";
                    string text = string.IsNullOrEmpty(mail) || mail == name ? name : name + " (" + mail + ")";
                    if (!x.People.Contains(text)) x.People.Add(text);
                    x.Guests |= login.IndexOf("#ext#", StringComparison.OrdinalIgnoreCase) >= 0 || !string.IsNullOrEmpty(mail) && d.OwnDomains != null && !d.IsOwn(mail);
                    break;   // "user" and "siteUser" are the same person
                }
            }
            string scope = link["scope"].Str;
            x.Kind = !x.Link ? kind ?? "Not known" : scope == "anonymous" ? "Anyone" : scope == "organization" ? "Organization" : "Chosen people";
            x.Right = link["type"].Str == "blocksDownload" ? "View, no download" : roles.Contains("owner") || roles.Contains("sp.full control") ? "Full control" : roles.Contains("write") || link["type"].Str == "edit" ? "Edit" : roles.Contains("read") || link["type"].Str == "view" ? "View" : CloudText.Words(roles.FirstOrDefault());
            a.Permissions.Add(x);
        }
    }

    public static partial class CloudChecks
    {
        static void SiteAccessChecks(CloudData d, Sink s)
        {
            List<SitePermission> all = d.SiteAccess.Values.SelectMany(a => a.Permissions).ToList();
            List<SitePermission> open = all.Where(p => p.Link && p.Kind == "Anyone" && !p.Expires.HasValue).ToList();
            if (open.Count > 0)
                s.Add("LINK-ANYONE", open.Any(p => p.Right == "Edit") ? "High" : "Medium", SharePoint, Count(open.Count, "link works", "links work") + " for anyone and never " + (open.Count == 1 ? "expires" : "expire"), "Whoever gets the link opens the file without signing in, and nobody can see who it was.",
                    Steps("Ask the owner of the file whether it is still needed.", "Open the file or folder in SharePoint > Manage access > Links: delete the link, or give it an end date.", "SharePoint admin center > Policies > Sharing: let Anyone links expire after a number of days, or turn them off."),
                    open.Select(p => p.Site.Label + ": " + (p.Item ?? p.Library) + " (" + p.Right.ToLowerInvariant() + ")"));
            List<SitePermission> everyone = all.Where(p => !p.Link && p.People.Any(x => x.StartsWith("Everyone", StringComparison.OrdinalIgnoreCase))).ToList();
            if (everyone.Count > 0)
                s.Add("SITE-EVERYONE", "Medium", SharePoint, Count(everyone.Count, "library or file is", "libraries or files are") + " open to everyone in the organization", "Everybody finds the content in search and in Copilot.",
                    "Open the site > Settings > Site permissions, and replace Everyone by the groups that need it.", everyone.Select(p => p.Site.Label + ": " + (p.Item ?? p.Library) + " (" + p.Right.ToLowerInvariant() + ")"));
        }
    }

    public static partial class CloudReports
    {
        const string AfterSites = "Open Site access and read one or more sites first.";

        static void AddSiteAccess()
        {
            int first = All.Count;
            Col<SitePermission>[] c =
            {
                new Col<SitePermission>("Site", 200, true, (d, p) => p.Site.Label), new Col<SitePermission>("Library", 130, true, (d, p) => p.Library), new Col<SitePermission>("File or folder", 230, false, (d, p) => p.Item ?? "(the whole library)"), new Col<SitePermission>("Given to", 130, true, (d, p) => p.Link ? "Link: " + p.Kind.ToLowerInvariant() : p.Kind),
                new Col<SitePermission>("Who", 260, false, (d, p) => p.For), new Col<SitePermission>("Right", 100, true, (d, p) => p.Right), new Col<SitePermission>("Outsiders", 80, true, (d, p) => p.Guests || p.Link && p.Kind == "Anyone"), new Col<SitePermission>("Expires", 100, false, (d, p) => D(p.Expires)),
                new Col<SitePermission>("Password", 80, true, (d, p) => p.Link ? (object)p.Password : null), new Col<SitePermission>("Address", 320, false, (d, p) => p.Url)
            };
            const string shown = "Site,Library,File or folder,Given to,Who,Right,Outsiders,Expires";
            Action<string, string, string, Func<SitePermission, bool>> add = (id, title, text, keep) =>
                Add(Files, id, title, text + ". Covers the sites read under Site access", c, shown, null, d => d.SiteAccess.Count == 0 ? null : d.SiteAccess.Values.OrderBy(a => a.Site.Label, StringComparer.CurrentCultureIgnoreCase).SelectMany(a => a.Permissions).Where(keep));
            add("access-sites", "Site permissions", "Who may open the libraries of each site", p => p.Item == null);
            add("access-files", "Shared files and folders", "Files and folders with permissions of their own", p => p.Item != null);
            add("links", "Sharing links", "Every link with who it works for", p => p.Link);
            add("links-anyone", "Links that work for anyone", "No sign-in needed", p => p.Link && p.Kind == "Anyone");
            add("access-outside", "Files shared with outsiders", "Given to guests, or open to anyone", p => p.Guests || p.Link && p.Kind == "Anyone");
            for (int i = first; i < All.Count; i++) { All[i].Needs = d => d.SiteAccess.Count == 0 ? AfterSites : null; All[i].Tracked = false; }
        }
    }
}
