// A made-up SharePoint site with hundreds of thousands of files, served page by page like Microsoft Graph does.
// Used by CloudTests (what is read, how fast, going on after a stop) and UiPreview (the page while it is being read).
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace ADDoctor.Cloud
{
    public class BigSite : IGraph
    {
        public const string Id = "big";
        public int Files = 300000, PageSize = 1000;
        public int Delay;                    // milliseconds for every answer
        public int FailAt = -1;              // the page that Microsoft refuses once
        public int FailWith = 429;
        public int Pages, Asked, Most;       // pages of files sent, shared files asked about, and requests at the same time
        public CancellationTokenSource StopAfterPage;
        public int StopAt = int.MaxValue;
        public readonly List<string> Order = new List<string>();
        int now;

        // every 100th file is shared, and every 10th of those with a link for anyone
        public int SharedFiles { get { return (Files - 1) / 100 + 1; } }

        public JNode Get(string path) { throw new NotSupportedException(path); }
        public string Text(string path) { throw new NotSupportedException(path); }

        public List<JNode> All(string path, int max, out bool more)
        {
            more = false;
            string key = path.Split('?')[0];
            int n = Interlocked.Increment(ref now);
            lock (Order) Most = Math.Max(Most, n);
            try
            {
                if (Delay > 0) Thread.Sleep(Delay);
                if (key.EndsWith("/drives")) return Json("{\"value\":[{\"id\":\"d1\",\"name\":\"Documents\",\"webUrl\":\"https://contoso.sharepoint.com/sites/big/Documents\"}]}")["value"].Items;
                if (key.EndsWith("/root/permissions")) return Json("{\"value\":[{\"roles\":[\"owner\"],\"grantedToV2\":{\"siteGroup\":{\"displayName\":\"Archive Owners\"}}},{\"roles\":[\"write\"],\"grantedToV2\":{\"siteGroup\":{\"displayName\":\"Archive Members\"}}}]}")["value"].Items;
                string id = key.Split('/')[4];
                lock (Order) { Asked++; Order.Add(id); }
                return Json("{\"value\":[{\"roles\":[\"read\"],\"link\":{\"scope\":\"" + (int.Parse(id.Substring(1)) % 1000 == 0 ? "anonymous" : "organization") + "\",\"type\":\"view\"}}]}")["value"].Items;
            }
            finally { Interlocked.Decrement(ref now); }
        }

        public JNode Page(string path)
        {
            if (Delay > 0) Thread.Sleep(Delay);
            int from = path.Contains("skip=") ? int.Parse(path.Substring(path.IndexOf("skip=") + 5)) : 0;
            if (from / PageSize == FailAt) { FailAt = -1; throw new GraphException(FailWith, "x", "Try again"); }
            Pages++;
            StringBuilder s = new StringBuilder("{\"value\":[");
            int to = Math.Min(Files, from + PageSize);
            for (int i = from; i < to; i++)
                s.Append(i == from ? "" : ",").Append("{\"id\":\"f").Append(i).Append("\",\"name\":\"Scan ").Append(i).Append(".pdf\",\"webUrl\":\"https://contoso.sharepoint.com/f").Append(i).Append("\",\"parentReference\":{\"id\":\"p\"}")
                    .Append(i % 100 == 0 ? ",\"shared\":{\"scope\":\"" + (i % 1000 == 0 ? "anonymous" : "users") + "\"}" : "").Append("}");
            s.Append("]");
            if (to < Files) s.Append(",\"@odata.nextLink\":\"https://graph.microsoft.com/v1.0/next?skip=").Append(to).Append("\"");
            if (Pages >= StopAt && StopAfterPage != null) StopAfterPage.Cancel();
            return Json(s.Append("}").ToString());
        }

        static JNode Json(string s) { return JNode.Parse(s); }
    }
}
