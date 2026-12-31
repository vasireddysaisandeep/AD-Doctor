using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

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

    /// <summary>A file or folder with permissions of its own, still to be asked for them.</summary>
    class SharedItem { public string Id, Name, Url; public bool Folder; }

    /// <summary>How far a library was read, so a read that stopped can go on from there.</summary>
    class SiteLibrary
    {
        public const int Ranks = 4;
        public string Id, Name, Url, Next;          // Next: address of the next page of files, null for the first
        public bool Rights, Listed;                 // its own permissions were read; every file was looked at
        public int Files;
        public readonly HashSet<string> Seen = new HashSet<string>();      // the shared ones, by ID
        public readonly Queue<SharedItem>[] Waiting = Enumerable.Range(0, Ranks).Select(i => new Queue<SharedItem>()).ToArray();   // the most important first
        public int Left { get { return Waiting.Sum(q => q.Count); } }
    }

    public class SiteAccess
    {
        public CloudSite Site;
        public DateTime Read;                       // when this read began; a read that goes on keeps it
        public string Error;                        // why the site could not be read
        public int Items, Shared, Skipped;          // files and folders looked at, how many of them are shared, and how many of those refused to say with whom
        public List<SitePermission> Permissions = new List<SitePermission>();
        public bool Unlisted;                       // not every file was looked at
        public int Left;                            // shared files and folders that were found but not asked yet
        public bool Ended;                          // not cancelled or cut off on the way
        internal List<SiteLibrary> Libraries;
        public int Count(string kind) { return Permissions.Count(p => p.Link && p.Kind == kind); }

        /// <summary>There is something left to read.</summary>
        public bool More { get { return Unlisted || Left > 0; } }

        /// <summary>What is missing from the list, null when it is complete.</summary>
        public string Missing
        {
            get
            {
                Func<int, string> n = x => x.ToString("N0", CultureInfo.CurrentCulture);
                List<string> l = new List<string>();
                if (Unlisted) l.Add(n(Items) + " files and folders were looked at so far, and there are more.");
                if (Left > 0) l.Add(n(Left) + (Left == 1 ? " shared file or folder was" : " shared files and folders were") + " found but not read yet.");
                if (Skipped > 0) l.Add(n(Skipped) + (Skipped == 1 ? " shared file or folder" : " shared files and folders") + " can't be read with this account.");
                return l.Count == 0 ? null : string.Join(" ", l.ToArray());
            }
        }

        /// <summary>The state now, for the page: the read goes on with its own lists.</summary>
        internal SiteAccess Copy()
        {
            SiteAccess c = (SiteAccess)MemberwiseClone();
            c.Permissions = new List<SitePermission>(Permissions);
            if (Libraries != null)
            {
                c.Items = Libraries.Sum(l => l.Files); c.Shared = Libraries.Sum(l => l.Seen.Count);
                c.Unlisted = Libraries.Any(l => !l.Listed); c.Left = Libraries.Sum(l => l.Left);
            }
            return c;
        }
    }

    public partial class CloudData
    {
        public readonly Dictionary<string, SiteAccess> SiteAccess = new Dictionary<string, SiteAccess>(StringComparer.OrdinalIgnoreCase);   // by site ID; filled when the user asks for it

        /// <summary>Takes over what was read of a site so far. A new read that isn't finished doesn't replace the results of an earlier one. False when it wasn't taken.</summary>
        public bool Put(SiteAccess a)
        {
            SiteAccess old;
            if (SiteAccess.TryGetValue(a.Site.Id, out old) && old.Read != a.Read && old.Permissions.Count > 0 && !a.Ended) { if (a.Error != null) old.Error = a.Error; return false; }
            SiteAccess[a.Site.Id] = a;
            return true;
        }
    }

    /// <summary>
    /// Reads who has access to SharePoint sites. It looks at the names of files and folders and their sharing, never at what is in them.
    /// A site can hold hundreds of thousands of files: the files are read page by page and only the shared ones are kept, links for anyone and folders come first,
    /// what was found is handed over on the way, and a read that stopped can go on later.
    /// </summary>
    public static class SiteReader
    {
        /// <summary>How much one read does per site. One site is looked at completely; with several, a huge one must not hold up the others.</summary>
        public const int SharedOfOne = 5000, SharedOfMany = 500, FilesOfMany = 100000;
        const int AtOnce = 4, Batch = 40;
        static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

        public static bool CanRead(CloudSite s) { return s.Id.Length > 0 && !CloudText.IsConcealed(s.Id); }

        /// <summary>Reads into the tenant's data, and works the findings out again.</summary>
        public static void Read(IGraph g, CloudData d, List<CloudSite> sites, Action<string> progress, CancellationToken cancel)
        {
            try { Read(g, d, sites, null, a => d.Put(a), progress, cancel); }
            finally { d.Findings = CloudChecks.Run(d); }   // also after a cancel: the sites read so far stay
        }

        /// <param name="before">earlier reads to go on with, by site ID; null to start over</param>
        /// <param name="got">gets what is known of a site so far, every few seconds and at the end</param>
        public static void Read(IGraph g, CloudData d, List<CloudSite> sites, Dictionary<string, SiteAccess> before, Action<SiteAccess> got, Action<string> progress, CancellationToken cancel)
        {
            List<CloudSite> all = sites.Where(CanRead).ToList();
            for (int n = 0; n < all.Count; n++)
            {
                cancel.ThrowIfCancellationRequested();
                SiteAccess old = null;
                if (before != null) before.TryGetValue(all[n].Id, out old);
                new Reader(g, d, all[n], old, all.Count == 1, got, (all.Count == 1 ? "" : "Site " + N(n + 1) + " of " + N(all.Count) + ": ") + all[n].Label, progress, cancel).Run();
            }
        }

        static string N(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        class Reader
        {
            readonly IGraph g;
            readonly CloudData d;
            readonly SiteAccess a;
            readonly Action<SiteAccess> got;
            readonly Action<string> say;
            readonly CancellationToken cancel;
            readonly int maxFiles;
            int before;                             // files that an earlier read looked at
            int budget;                             // shared files and folders this read may still ask about
            DateTime told = DateTime.UtcNow;

            public Reader(IGraph graph, CloudData data, CloudSite site, SiteAccess before, bool only, Action<SiteAccess> got, string head, Action<string> progress, CancellationToken ct)
            {
                g = graph; d = data; this.got = got; cancel = ct;
                say = t => progress(head + ", " + t);
                a = before != null && before.Libraries != null ? before.Copy() : new SiteAccess { Site = site, Read = DateTime.UtcNow };
                a.Site = site; a.Error = null; a.Ended = false;
                maxFiles = only ? int.MaxValue : FilesOfMany;
                budget = only ? SharedOfOne : SharedOfMany;
                progress(head);
            }

            public void Run()
            {
                try
                {
                    Libraries();
                    before = a.Libraries.Sum(l => l.Files);
                    foreach (SiteLibrary l in a.Libraries) Files(l);
                    for (int rank = 0; rank < SiteLibrary.Ranks; rank++)
                        foreach (SiteLibrary l in a.Libraries) Ask(l, rank);
                    a.Ended = true;
                }
                catch (GraphException ex)
                {
                    a.Ended = ex.Status == 403 || ex.Status == 404;
                    a.Error = a.Ended ? "The signed-in account can't open this site." : GraphClient.Explain(ex, "The signed-in account can't open this site.");
                }
                finally { if (a.Error != null || a.Ended || a.Permissions.Count > 0) got(a.Copy()); }
            }

            void Tell(bool now)
            {
                if (!now && DateTime.UtcNow - told < Every) return;
                told = DateTime.UtcNow;
                got(a.Copy());
            }

            /// <summary>Who can open each library: a few requests that answer the most important question, so they come before the files.</summary>
            void Libraries()
            {
                bool more;
                if (a.Libraries == null)
                    a.Libraries = g.All("/sites/" + a.Site.Id + "/drives?$select=id,name,webUrl", 500, out more).Select(x => new SiteLibrary { Id = Uri.EscapeDataString(x["id"].Str ?? ""), Name = x["name"].Str ?? "", Url = x["webUrl"].Str }).ToList();
                foreach (SiteLibrary l in a.Libraries.Where(l => !l.Rights))
                {
                    foreach (JNode p in g.All("/drives/" + l.Id + "/root/permissions", 1000, out more)) Add(d, a.Site, a.Permissions, p, l.Name, null, l.Url, true);
                    l.Rights = true;
                }
                if (a.Permissions.Count > 0) Tell(true);
            }

            /// <summary>Goes through all files of a library. The shared ones that matter most are asked about on the way.</summary>
            void Files(SiteLibrary l)
            {
                bool again = false;
                while (!l.Listed)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (a.Libraries.Sum(x => x.Files) - before >= maxFiles) return;
                    JNode page;
                    try { page = g.Page(l.Next ?? "/drives/" + l.Id + "/root/delta?$select=id,name,webUrl,shared,folder,root,deleted,parentReference&$top=1000"); }
                    catch (GraphException ex)
                    {
                        if (ex.Status != 410 || l.Next == null || again) throw;
                        again = true; l.Next = null; l.Files = 0;   // Microsoft forgot the place: from the start, without the shared ones that are known
                        continue;
                    }
                    List<JNode> items = page["value"].Items;
                    l.Files += items.Count;
                    foreach (JNode x in items)
                    {
                        JNode shared = x["shared"];
                        string id = x["id"].Str;
                        if (id == null || shared.IsNull || !x["root"].IsNull || !x["deleted"].IsNull || !l.Seen.Add(id)) continue;
                        string scope = shared["scope"].Str, parent = x["parentReference"]["id"].Str;
                        // inside a shared folder most files only have what the folder has, so they come last
                        int rank = scope == "anonymous" ? 0 : parent != null && l.Seen.Contains(parent) ? 3 : !x["folder"].IsNull || scope == "organization" ? 1 : 2;
                        l.Waiting[rank].Enqueue(new SharedItem { Id = Uri.EscapeDataString(id), Name = x["name"].Str ?? "", Url = x["webUrl"].Str, Folder = !x["folder"].IsNull });
                    }
                    l.Next = page["@odata.nextLink"].Str;
                    l.Listed = l.Next == null;
                    say(N(l.Files) + " files and folders of " + l.Name + " looked at, " + N(l.Seen.Count) + " shared");
                    Tell(false);
                    Ask(l, 0); Ask(l, 1);
                }
            }

            /// <summary>Reads who the waiting files and folders are shared with, a few at the same time.</summary>
            void Ask(SiteLibrary l, int rank)
            {
                Queue<SharedItem> q = l.Waiting[rank];
                while (q.Count > 0 && budget > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    SharedItem[] some = q.Take(Math.Min(Batch, budget)).ToArray();
                    List<SitePermission>[] found = new List<SitePermission>[some.Length];
                    Exception failed = null;
                    Parallel.For(0, some.Length, new ParallelOptions { MaxDegreeOfParallelism = AtOnce }, delegate (int i, ParallelLoopState loop)
                    {
                        try { found[i] = Of(l, some[i]); }
                        catch (GraphException ex) { if (ex.Status != 403 && ex.Status != 404) { failed = ex; loop.Stop(); } }   // deleted meanwhile, or not for this account
                        catch (Exception ex) { failed = ex; loop.Stop(); }
                    });
                    cancel.ThrowIfCancellationRequested();
                    if (failed != null) ExceptionDispatchInfo.Capture(failed).Throw();
                    // only now: a batch that was cut off is asked again, so nothing is listed twice
                    foreach (List<SitePermission> f in found) { q.Dequeue(); if (f == null) a.Skipped++; else a.Permissions.AddRange(f); }
                    budget -= some.Length;
                    int left = a.Libraries.Sum(x => x.Left);
                    say(N(a.Libraries.Sum(x => x.Files)) + " files and folders looked at, " + N(a.Libraries.Sum(x => x.Seen.Count)) + " shared" + (left > 0 ? ", " + N(left) + " of them still to read" : ""));
                    Tell(false);
                }
            }

            List<SitePermission> Of(SiteLibrary l, SharedItem x)
            {
                List<SitePermission> f = new List<SitePermission>();
                bool more;
                // what a file has from its folder or library is listed there already
                foreach (JNode p in g.All("/drives/" + l.Id + "/items/" + x.Id + "/permissions", 1000, out more))
                    if (p["inheritedFrom"].IsNull || p["inheritedFrom"]["id"].IsNull && p["inheritedFrom"]["path"].IsNull) Add(d, a.Site, f, p, l.Name, x.Name, x.Url, x.Folder);
                return f;
            }
        }

        static void Add(CloudData d, CloudSite site, List<SitePermission> to, JNode p, string library, string item, string url, bool folder)
        {
            JNode link = p["link"];
            SitePermission x = new SitePermission { Site = site, Library = library, Item = item, Url = url, Folder = folder, Link = !link.IsNull, Expires = p["expirationDateTime"].Date, Password = p["hasPassword"].Bool == true };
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
            to.Add(x);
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
