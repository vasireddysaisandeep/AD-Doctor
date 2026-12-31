using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ADDoctor.Cloud
{
    /// <summary>Null-tolerant view of a JSON value: a missing property reads as null, an empty list or false instead of throwing.</summary>
    public class JNode
    {
        readonly object v;
        public JNode(object value) { v = value; }

        public static JNode Parse(string json)
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            return new JNode(s.DeserializeObject(json));
        }

        public bool IsNull { get { return v == null; } }

        public JNode this[string name]
        {
            get
            {
                IDictionary<string, object> d = v as IDictionary<string, object>;
                object o;
                return new JNode(d != null && d.TryGetValue(name, out o) ? o : null);
            }
        }

        public string Str { get { return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture); } }
        public bool? Bool { get { return v is bool ? (bool?)v : null; } }

        public double Num
        {
            get
            {
                double d;
                return v != null && double.TryParse(Str, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
            }
        }

        public int Int { get { return (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, Num)); } }
        public DateTime? Date { get { return ParseDate(Str); } }

        /// <summary>UTC. Graph writes 0001-01-01 for "never", which reads as null here.</summary>
        public static DateTime? ParseDate(string s)
        {
            DateTime d;
            if (string.IsNullOrEmpty(s) || !DateTime.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out d) || d.Year < 1900) return null;
            return d;
        }

        public List<JNode> Items
        {
            get
            {
                List<JNode> l = new List<JNode>();
                object[] a = v as object[];
                if (a != null) foreach (object o in a) l.Add(new JNode(o));
                return l;
            }
        }

        public List<string> Strings
        {
            get
            {
                List<string> l = new List<string>();
                foreach (JNode n in Items) if (!string.IsNullOrEmpty(n.Str)) l.Add(n.Str);
                return l;
            }
        }
    }

    public class GraphException : Exception
    {
        public readonly int Status;
        public readonly string Code;
        public GraphException(int status, string code, string message) : base(message) { Status = status; Code = code ?? ""; }
    }

    /// <summary>What the checks need from Microsoft Graph. Reads only: there is no way to send a change through it.</summary>
    public interface IGraph
    {
        JNode Get(string path);
        /// <summary>Every page of a list, up to max items. Truncated is set when there were more.</summary>
        List<JNode> All(string path, int max, out bool truncated);
        /// <summary>One page of the files of a library, with the address of the next page. Files that only have the sharing of their folder come without it.</summary>
        JNode Page(string path);
        /// <summary>A usage report as CSV text.</summary>
        string Text(string path);
    }

    /// <summary>Microsoft Graph over HTTPS. Sends GET requests only, and sends the access token only to graph.microsoft.com.</summary>
    public class GraphClient : IGraph
    {
        public const string Host = "graph.microsoft.com";
        const string Root = "https://" + Host + "/v1.0";
        const int MaxTries = 5;

        readonly Func<string> token;
        readonly CancellationToken cancel;
        readonly object sync = new object();
        DateTime resume = DateTime.MinValue;

        public GraphClient(Func<string> tokenSource, CancellationToken ct) { token = tokenSource; cancel = ct; }

        public JNode Get(string path) { return JNode.Parse(Fetch(Absolute(path))); }
        public string Text(string path) { return Fetch(Absolute(path)); }
        public JNode Page(string path) { return JNode.Parse(Fetch(Absolute(path), "hierarchicalsharing")); }

        public List<JNode> All(string path, int max, out bool truncated)
        {
            List<JNode> all = new List<JNode>();
            string url = Absolute(path);
            truncated = false;
            while (url != null)
            {
                JNode page = JNode.Parse(Fetch(url));
                all.AddRange(page["value"].Items);
                url = page["@odata.nextLink"].Str;
                if (url != null && all.Count >= max) { truncated = true; break; }
            }
            return all;
        }

        /// <summary>Full address of a Graph path. A next-page link is accepted only on the Graph host, so the token can't be sent elsewhere.</summary>
        public static string Absolute(string path)
        {
            if (path.StartsWith("/", StringComparison.Ordinal)) return Root + path;
            Uri u = new Uri(path);
            if (u.Scheme != Uri.UriSchemeHttps || !u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected address from Microsoft Graph: " + u.Host);
            return path;
        }

        string Fetch(string url, string prefer = null)
        {
            for (int attempt = 1; ; attempt++)
            {
                Pause();
                int wait;
                try { return Once(url, true, prefer); }
                catch (WebException ex)
                {
                    HttpWebResponse r = ex.Response as HttpWebResponse;
                    if (r == null)
                    {
                        if (attempt >= 3) throw;
                        wait = attempt * 2;
                    }
                    else
                    {
                        using (r)
                        {
                            int status = (int)r.StatusCode;
                            bool busy = status == 429 || status == 503 || status == 504;
                            if (!busy || attempt >= MaxTries) throw ToGraph(status, Body(r));
                            if (!int.TryParse(r.Headers["Retry-After"], out wait)) wait = attempt * 3;
                            wait = Math.Max(1, Math.Min(300, wait));
                            lock (sync) if (DateTime.UtcNow.AddSeconds(wait) > resume) resume = DateTime.UtcNow.AddSeconds(wait);   // Microsoft asks to hold every request, also the ones on other threads
                            continue;
                        }
                    }
                }
                if (cancel.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Max(1, Math.Min(60, wait))))) cancel.ThrowIfCancellationRequested();
            }
        }

        /// <summary>Waits as long as Microsoft asked for after too many requests.</summary>
        void Pause()
        {
            for (; ; )
            {
                cancel.ThrowIfCancellationRequested();
                TimeSpan t;
                lock (sync) t = resume - DateTime.UtcNow;
                if (t <= TimeSpan.Zero) return;
                cancel.WaitHandle.WaitOne(t);
            }
        }

        string Once(string url, bool authorize, string prefer = null)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.ServicePoint.ConnectionLimit = Math.Max(req.ServicePoint.ConnectionLimit, 8);   // .NET allows only two at a time
            if (prefer != null) req.Headers["Prefer"] = prefer;
            req.UserAgent = "ADDoctor/" + Brand.Version;
            req.Timeout = 100000;
            req.ReadWriteTimeout = 100000;
            req.AllowAutoRedirect = false;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (authorize)
            {
                req.Accept = "application/json";
                req.Headers["Authorization"] = "Bearer " + token();
            }
            using (cancel.Register(req.Abort))
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            {
                int status = (int)resp.StatusCode;
                if (status >= 300 && status < 400)
                {
                    // reports answer with a pre-signed download address on another host: fetched without the token
                    string to = resp.Headers["Location"];
                    if (!authorize || to == null || !to.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        throw new GraphException(status, "redirect", "Microsoft Graph sent an unexpected redirect.");
                    return Once(to, false);
                }
                return Body(resp);
            }
        }

        static string Body(HttpWebResponse r)
        {
            using (Stream s = r.GetResponseStream())
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8)) return sr.ReadToEnd();
        }

        static GraphException ToGraph(int status, string body)
        {
            string code = null, message = null;
            try
            {
                JNode e = JNode.Parse(body)["error"];
                code = e["code"].Str; message = e["message"].Str;
            }
            catch (ArgumentException) { }          // not JSON
            catch (InvalidOperationException) { }
            return new GraphException(status, code, string.IsNullOrEmpty(message) ? "Microsoft Graph answered HTTP " + status + "." : message);
        }

        /// <summary>Why a read failed, in words an admin can act on.</summary>
        public static string Explain(Exception ex, string needs)
        {
            GraphException g = ex as GraphException;
            if (g == null) return ex.GetBaseException().Message;
            string m = g.Message ?? "";
            if (m.IndexOf("premium", StringComparison.OrdinalIgnoreCase) >= 0 || g.Code.IndexOf("Premium", StringComparison.OrdinalIgnoreCase) >= 0)
                return "The tenant doesn't have the Microsoft Entra ID P1 or P2 license this needs.";
            if (g.Status == 401 || g.Status == 403)
                return "Access denied. " + needs + " (" + Short(m) + ")";
            return "HTTP " + g.Status + ": " + Short(m);
        }

        static string Short(string s)
        {
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 300 ? s.Substring(0, 300) + "..." : s;
        }
    }

    /// <summary>The usage reports come as CSV with a header row; columns are read by name.</summary>
    public static class Csv
    {
        public static List<Dictionary<string, string>> Read(string text)
        {
            List<Dictionary<string, string>> rows = new List<Dictionary<string, string>>();
            List<string> head = null;
            foreach (List<string> line in Lines((text ?? "").TrimStart('\uFEFF')))
            {
                if (line.Count == 1 && line[0].Length == 0) continue;
                if (head == null) { head = line; continue; }
                Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < head.Count; i++) d[head[i].Trim()] = i < line.Count ? line[i] : "";
                rows.Add(d);
            }
            return rows;
        }

        static IEnumerable<List<string>> Lines(string s)
        {
            List<string> row = new List<string>();
            StringBuilder f = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (quoted)
                {
                    if (c != '"') f.Append(c);
                    else if (i + 1 < s.Length && s[i + 1] == '"') { f.Append('"'); i++; }
                    else quoted = false;
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { row.Add(f.ToString()); f.Clear(); }
                else if (c == '\n')
                {
                    row.Add(f.ToString()); f.Clear();
                    yield return row;
                    row = new List<string>();
                }
                else if (c != '\r') f.Append(c);
            }
            if (f.Length > 0 || row.Count > 0) { row.Add(f.ToString()); yield return row; }
        }
    }
}
