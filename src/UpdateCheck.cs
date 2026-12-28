using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ADDoctor
{
    /// <summary>Result of asking GitHub for the latest release.</summary>
    public class UpdateInfo
    {
        public bool Checked;          // GitHub answered
        public bool Available;        // the latest release is newer than this EXE
        public string Latest;         // e.g. "2.6.0"
        public string Url;            // release page
        public string Error;
    }

    /// <summary>
    /// Asks GitHub's public API for the latest release once at start-up. No server of our own, nothing is sent
    /// but the request itself. Off in the Microsoft Store version (the Store updates it), and with /noupdatecheck or "updatecheck=0" in settings.ini (for offline networks).
    /// </summary>
    public static class UpdateCheck
    {
        public const string Repo = "vasireddysaisandeep/AD-Doctor";
        public const string ReleasesUrl = "https://github.com/" + Repo + "/releases/latest";
        const string Api = "https://api.github.com/repos/" + Repo + "/releases/latest";

        public static bool Enabled
        {
            get
            {
                if (AppPackage.IsStore) return false;
                foreach (string a in Environment.GetCommandLineArgs())
                    if (a.Equals("/noupdatecheck", StringComparison.OrdinalIgnoreCase) || a.Equals("-noupdatecheck", StringComparison.OrdinalIgnoreCase)) return false;
                return Settings.Get("updatecheck", "1") != "0";
            }
        }

        public static Task<UpdateInfo> RunAsync()
        {
            return Task.Run(() => Run());
        }

        static UpdateInfo Run()
        {
            UpdateInfo u = new UpdateInfo();
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Api);
                req.UserAgent = "ADDoctor/" + Brand.Version;
                req.Accept = "application/vnd.github+json";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                string json;
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                    json = sr.ReadToEnd();

                Match tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([0-9]+(?:\\.[0-9]+){1,3})\"");
                if (!tag.Success) { u.Error = "no version in the GitHub answer"; return u; }
                u.Latest = tag.Groups[1].Value;
                Match url = Regex.Match(json, "\"html_url\"\\s*:\\s*\"(https://github\\.com/" + Regex.Escape(Repo) + "/releases/tag/[^\"]+)\"", RegexOptions.IgnoreCase);
                u.Url = url.Success ? url.Groups[1].Value : ReleasesUrl;
                u.Checked = true;
                u.Available = Normalize(new Version(u.Latest)) > Normalize(typeof(UpdateCheck).Assembly.GetName().Version);
            }
            catch (Exception ex) { u.Error = ex.GetBaseException().Message; }
            return u;
        }

        /// <summary>2.6 == 2.6.0 == 2.6.0.0 (missing parts count as 0).</summary>
        static Version Normalize(Version v)
        {
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }
    }
}
