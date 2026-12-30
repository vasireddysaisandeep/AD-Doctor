using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ADDoctor.Cloud
{
    /// <summary>
    /// Sign-in to a Microsoft 365 tenant in the user's own browser (authorization code flow with PKCE and a localhost redirect).
    /// AD Doctor never sees the password, asks for read permissions only, and keeps the tokens in memory until it closes.
    /// </summary>
    public class CloudSession
    {
        /// <summary>Everything AD Doctor asks for. All of them are read-only; tests/CloudTests.cs checks that they stay that way.</summary>
        public static readonly string[] Scopes =
        {
            "Directory.Read.All", "Policy.Read.All", "AuditLog.Read.All", "IdentityRiskyUser.Read.All", "Reports.Read.All",
            "SecurityEvents.Read.All", "ServiceHealth.Read.All", "SharePointTenantSettings.Read.All",
            "DeviceManagementManagedDevices.Read.All", "DeviceManagementConfiguration.Read.All", "DeviceManagementServiceConfig.Read.All",
            "SecurityAlert.Read.All", "ExchangeMessageTrace.Read.All"
        };
        /// <summary>Asked for only when the user ticks the box for site names. It would also allow reading files, which AD Doctor never does.</summary>
        public const string SitesScope = "Sites.Read.All";
        static readonly string[] SignInScopes = { "openid", "profile", "offline_access" };
        const string Login = "https://login.microsoftonline.com/";

        public string ClientId { get; private set; }
        public string TenantId { get; private set; }
        public string User { get; private set; }
        /// <summary>Signed in with the extra permission for the names of SharePoint sites.</summary>
        public bool SiteNames { get; private set; }
        /// <summary>Permissions on the app registration that go beyond reading. AD Doctor doesn't use them, but they should be removed.</summary>
        public List<string> ExtraPermissions { get; private set; }

        readonly object sync = new object();
        string authority, access, refresh;
        DateTime expires;

        CloudSession() { ExtraPermissions = new List<string>(); }

        /// <summary>A current access token; renewed when it is about to run out.</summary>
        public string Token()
        {
            lock (sync)
            {
                if (DateTime.UtcNow < expires) return access;
                if (refresh == null) throw new InvalidOperationException("The Microsoft 365 sign-in has expired. Sign in again.");
                Accept(Post(authority + "/oauth2/v2.0/token", "client_id", ClientId, "grant_type", "refresh_token",
                    "refresh_token", refresh, "scope", ScopeText(SiteNames)));
                return access;
            }
        }

        public static string ScopeText(bool siteNames)
        {
            List<string> l = new List<string>(SignInScopes);
            foreach (string s in Scopes) l.Add("https://graph.microsoft.com/" + s);
            if (siteNames) l.Add("https://graph.microsoft.com/" + SitesScope);
            return string.Join(" ", l.ToArray());
        }

        /// <summary>True for a permission that can change something in the tenant.</summary>
        public static bool CanWrite(string scope)
        {
            string s = scope.Substring(scope.LastIndexOf('/') + 1);
            if (s == "openid" || s == "profile" || s == "email" || s == "offline_access") return false;
            foreach (string part in s.Split('.'))
                if (part == "Read" || part == "ReadBasic") return false;
            return true;
        }

        /// <summary>Tenant as typed: a domain name, a tenant ID, or empty for the signed-in account's own tenant.</summary>
        public static string CheckTenant(string tenant)
        {
            tenant = (tenant ?? "").Trim();
            if (tenant.Length == 0) return "organizations";
            foreach (char c in tenant)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '-'))
                    throw new ArgumentException("Enter the tenant as a domain name (contoso.com) or a tenant ID.");
            return tenant;
        }

        public static CloudSession SignIn(string clientId, string tenant, bool siteNames, Action<string> openBrowser, CancellationToken cancel)
        {
            Guid id;
            if (!Guid.TryParse((clientId ?? "").Trim(), out id))
                throw new ArgumentException("Enter the application (client) ID of the app registration. It looks like 1b2c3d4e-0000-0000-0000-000000000000.");
            CloudSession s = new CloudSession();
            s.ClientId = id.ToString();
            s.SiteNames = siteNames;
            s.authority = Login + CheckTenant(tenant);

            string verifier = Random(32), state = Random(16);
            string challenge;
            using (SHA256 sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));

            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                string redirect = "http://localhost:" + ((IPEndPoint)listener.LocalEndpoint).Port;
                openBrowser(s.authority + "/oauth2/v2.0/authorize?" + Form("client_id", s.ClientId, "response_type", "code", "redirect_uri", redirect,
                    "response_mode", "query", "scope", ScopeText(siteNames), "state", state, "code_challenge", challenge, "code_challenge_method", "S256", "prompt", "select_account"));
                string code = WaitForCode(listener, state, cancel);
                s.Accept(Post(s.authority + "/oauth2/v2.0/token", "client_id", s.ClientId, "grant_type", "authorization_code", "code", code,
                    "redirect_uri", redirect, "code_verifier", verifier, "scope", ScopeText(siteNames)));
            }
            finally { listener.Stop(); }
            // stay on the tenant that was signed in to, whatever was typed
            if (s.TenantId != null) s.authority = Login + s.TenantId;
            return s;
        }

        void Accept(JNode t)
        {
            string a = t["access_token"].Str;
            if (a == null) throw new InvalidOperationException("Microsoft did not return an access token.");
            access = a;
            refresh = t["refresh_token"].Str ?? refresh;
            expires = DateTime.UtcNow.AddSeconds(Math.Max(60, t["expires_in"].Int - 300));
            ExtraPermissions = new List<string>();
            foreach (string p in (t["scope"].Str ?? "").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (CanWrite(p)) ExtraPermissions.Add(p.Substring(p.LastIndexOf('/') + 1));
            JNode claims = Claims(t["id_token"].Str);
            TenantId = claims["tid"].Str ?? TenantId;
            User = claims["preferred_username"].Str ?? User;
        }

        static JNode Claims(string idToken)
        {
            string[] p = (idToken ?? "").Split('.');
            if (p.Length < 2) return new JNode(null);
            string b = p[1].Replace('-', '+').Replace('_', '/');
            return JNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '='))));
        }

        // ------------------------------------------------------------ the browser's answer

        /// <summary>Waits for the browser to come back to localhost. Only an answer that carries our state is accepted.</summary>
        internal static string WaitForCode(TcpListener listener, string state, CancellationToken cancel)
        {
            TaskCompletionSource<string> answer = new TaskCompletionSource<string>();
            while (!answer.Task.IsCompleted)
            {
                cancel.ThrowIfCancellationRequested();
                if (!listener.Pending()) { answer.Task.Wait0(100); continue; }
                TcpClient c = listener.AcceptTcpClient();
                // browsers also open connections they never use: each one is read on its own so it can't block the real answer
                Task.Run(delegate { Serve(c, state, answer); });
            }
            string[] r = answer.Task.Result.Split(new char[] { '\n' }, 2);
            if (r[0] == "ok") return r[1];
            throw new InvalidOperationException(Friendly(r[1]));
        }

        static void Serve(TcpClient c, string state, TaskCompletionSource<string> answer)
        {
            string result = null;
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 10000; c.SendTimeout = 10000;
                    NetworkStream ns = c.GetStream();
                    StreamReader sr = new StreamReader(ns, Encoding.ASCII);
                    string line = sr.ReadLine();
                    string h;
                    while ((h = sr.ReadLine()) != null && h.Length > 0) { }
                    string[] req = (line ?? "").Split(' ');
                    int q = req.Length > 1 ? req[1].IndexOf('?') : -1;
                    Dictionary<string, string> a = Query(q >= 0 ? req[1].Substring(q + 1) : "");
                    string st, code, err, desc;
                    a.TryGetValue("state", out st);
                    bool ours = req[0] == "GET" && st == state;
                    string page = "Nothing to see here.";
                    if (ours && a.TryGetValue("code", out code))
                    {
                        result = "ok\n" + code;
                        page = "You are signed in. You can close this tab and go back to AD Doctor.";
                    }
                    else if (ours && a.TryGetValue("error", out err))
                    {
                        a.TryGetValue("error_description", out desc);
                        result = "error\n" + err + ": " + desc;
                        page = "The sign-in did not complete. AD Doctor shows the reason. You can close this tab.";
                    }
                    byte[] body = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>AD Doctor</title>" +
                        "<body style='font:16px Segoe UI,Arial,sans-serif;margin:15vh auto;max-width:480px;text-align:center'><h2>AD Doctor</h2><p>" + page + "</p>");
                    byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (result != null ? "200 OK" : "404 Not Found") +
                        "\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n");
                    ns.Write(head, 0, head.Length);
                    ns.Write(body, 0, body.Length);
                }
            }
            catch (IOException) { }            // the browser dropped the connection
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            if (result != null) answer.TrySetResult(result);
        }

        static Dictionary<string, string> Query(string q)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string pair in q.Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0) d[pair.Substring(0, eq)] = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
            }
            return d;
        }

        // ------------------------------------------------------------ token endpoint

        /// <summary>The only POST in the Microsoft 365 code: it exchanges the sign-in for a token at login.microsoftonline.com.</summary>
        static JNode Post(string url, params string[] form)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/x-www-form-urlencoded";
            req.UserAgent = "ADDoctor/" + Brand.Version;
            req.Timeout = 30000;
            byte[] body = Encoding.ASCII.GetBytes(Form(form));
            try
            {
                using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                using (WebResponse r = req.GetResponse())
                using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) return JNode.Parse(sr.ReadToEnd());
            }
            catch (WebException ex)
            {
                if (ex.Response == null) throw new InvalidOperationException("Could not reach login.microsoftonline.com: " + ex.Message);
                string text;
                using (StreamReader sr = new StreamReader(ex.Response.GetResponseStream(), Encoding.UTF8)) text = sr.ReadToEnd();
                string why = null;
                try { why = JNode.Parse(text)["error_description"].Str; }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                throw new InvalidOperationException(Friendly(why ?? ex.Message));
            }
        }

        static string Form(params string[] kv)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i + 1 < kv.Length; i += 2)
                sb.Append(i > 0 ? "&" : "").Append(kv[i]).Append('=').Append(Uri.EscapeDataString(kv[i + 1]));
            return sb.ToString();
        }

        /// <summary>Turns the common AADSTS errors into what to do about them. The original text is kept underneath.</summary>
        public static string Friendly(string error)
        {
            error = (error ?? "").Trim();
            string[][] known =
            {
                new string[] { "AADSTS65001", "An administrator has to approve AD Doctor's read permissions first. Sign in once as a Global Administrator and tick \"Consent on behalf of your organization\"." },
                new string[] { "AADSTS90094", "An administrator has to approve AD Doctor's read permissions first. Sign in once as a Global Administrator and tick \"Consent on behalf of your organization\"." },
                new string[] { "AADSTS65004", "The permissions were declined, so AD Doctor can't read the tenant." },
                new string[] { "access_denied", "The sign-in was cancelled or the permissions were declined." },
                new string[] { "AADSTS700016", "The application (client) ID was not found in this tenant. Check the ID, and that the app registration is in the tenant you typed." },
                new string[] { "AADSTS7000218", "The app registration has the wrong platform. Under Authentication, remove the Web platform and add \"Mobile and desktop applications\" with http://localhost." },
                new string[] { "AADSTS50011", "The app registration has no matching redirect address. Under Authentication, add \"Mobile and desktop applications\" with http://localhost." },
                new string[] { "AADSTS50194", "The app registration is for one tenant only. Type your tenant's domain name or ID in the Tenant box." },
                new string[] { "AADSTS90002", "That tenant was not found. Check the domain name or tenant ID." },
                new string[] { "AADSTS50020", "That account doesn't belong to this tenant. Sign in with an account from the tenant." },
                new string[] { "AADSTS53003", "A Conditional Access policy in the tenant blocked this sign-in. Try from a compliant device or an allowed location." },
                new string[] { "AADSTS700082", "The Microsoft 365 sign-in has expired. Sign in again." }
            };
            foreach (string[] k in known)
                if (error.IndexOf(k[0], StringComparison.OrdinalIgnoreCase) >= 0) return k[1] + "\n\n" + error;
            return error.Length == 0 ? "The sign-in failed." : error;
        }

        static string Random(int bytes)
        {
            byte[] b = new byte[bytes];
            using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return Base64Url(b);
        }

        static string Base64Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    }

    static class TaskWait
    {
        /// <summary>Waits up to ms for a task without throwing its error.</summary>
        public static void Wait0(this Task t, int ms) { ((IAsyncResult)t).AsyncWaitHandle.WaitOne(ms); }
    }
}
