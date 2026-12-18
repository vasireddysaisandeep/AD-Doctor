using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.Management;

namespace ADDoctor
{
    /// <summary>
    /// BitLocker: recovery keys escrowed in AD (msFVE-RecoveryInformation under the computer object)
    /// and live volume status read from the device over WMI.
    /// Reading msFVE-RecoveryPassword needs delegated rights (Domain Admins by default).
    /// </summary>
    public static class BitLockerService
    {
        public static List<BitLockerKey> LoadKeys(AdConnection c, string computerDn, out string error)
        {
            error = null;
            List<BitLockerKey> keys = new List<BitLockerKey>();
            try
            {
                foreach (AdRow r in c.Search(computerDn, "(objectClass=msFVE-RecoveryInformation)",
                    new string[] { "name", "msFVE-RecoveryPassword", "msFVE-RecoveryGuid", "whenCreated" },
                    SearchScope.OneLevel, 0))
                {
                    BitLockerKey k = new BitLockerKey();
                    k.RecoveryPassword = r.Str("msFVE-RecoveryPassword");
                    k.Created = r.Date("whenCreated");
                    byte[] id = r.Bytes("msFVE-RecoveryGuid");
                    if (id != null && id.Length == 16) k.PasswordId = new Guid(id).ToString("B").ToUpperInvariant();
                    else
                    {
                        // object name looks like 2024-05-01T10:22:33-08:00{GUID}
                        string n = r.Str("name");
                        int b = n.IndexOf('{');
                        if (b >= 0) k.PasswordId = n.Substring(b).ToUpperInvariant();
                    }
                    keys.Add(k);
                }
            }
            catch (Exception ex) { error = ex.Message.Trim(); }
            keys.Sort(delegate (BitLockerKey a, BitLockerKey b)
            {
                DateTime da = a.Created ?? DateTime.MinValue, db = b.Created ?? DateTime.MinValue;
                return db.CompareTo(da);
            });
            return keys;
        }

        /// <summary>Parent DNs of every recovery object the caller can see (one search for the whole domain).</summary>
        public static HashSet<string> ComputersWithKeys(AdConnection c, out int keyCount)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<AdRow> rows = c.Search(c.DomainDn, "(objectClass=msFVE-RecoveryInformation)", new string[] { "distinguishedName" }, SearchScope.Subtree, 0);
            keyCount = rows.Count;
            foreach (AdRow r in rows)
            {
                string p = AdDecode.ParentDn(r.Str("distinguishedName"));
                if (p != null) set.Add(p);
            }
            return set;
        }

        // ------------------------------------------------------------------ live status (WMI)

        static readonly string[] Conversions = { "Fully decrypted", "Fully encrypted", "Encrypting", "Decrypting", "Encryption paused", "Decryption paused" };
        static readonly string[] Methods = { "None", "AES-128 + diffuser", "AES-256 + diffuser", "AES-128", "AES-256", "Hardware", "XTS-AES-128", "XTS-AES-256" };

        static uint U32(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToUInt32(o, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        static uint Call(ManagementObject v, string method, string outParam)
        {
            try
            {
                ManagementBaseObject r = v.InvokeMethod(method, null, null);
                return r != null ? U32(r[outParam]) : 0;
            }
            catch { return uint.MaxValue; }
        }

        static bool PortOpen(string host, int port, int timeoutMs)
        {
            try
            {
                using (System.Net.Sockets.TcpClient tc = new System.Net.Sockets.TcpClient())
                {
                    IAsyncResult ar = tc.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                    tc.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>Requires the device to be online, WMI/RPC reachable and local admin rights on it.</summary>
        public static List<BitLockerVolume> LiveStatus(AdConnection c, string host)
        {
            ConnectionOptions o = new ConnectionOptions();
            o.Impersonation = ImpersonationLevel.Impersonate;
            o.Authentication = AuthenticationLevel.PacketPrivacy;   // required by the MicrosoftVolumeEncryption namespace
            o.Timeout = TimeSpan.FromSeconds(20);
            string shortName = host.Split('.')[0];
            bool local = string.Equals(shortName, Environment.MachineName, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(shortName, System.Net.Dns.GetHostName(), StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(c.User) && !local) { o.Username = c.User; o.SecurePassword = c.SecurePassword; }

            // fail fast for offline devices instead of waiting for the long DCOM timeout
            if (!local && !PortOpen(host, 135, 3000))
                throw new InvalidOperationException(host + " is not reachable on RPC port 135 (offline, or blocked by a firewall).");

            ManagementScope scope = new ManagementScope(@"\\" + host + @"\root\CIMV2\Security\MicrosoftVolumeEncryption", o);
            scope.Connect();
            List<BitLockerVolume> list = new List<BitLockerVolume>();
            using (ManagementObjectSearcher q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_EncryptableVolume")))
            using (ManagementObjectCollection res = q.Get())
            {
                foreach (ManagementObject v in res)
                using (v)
                {
                    BitLockerVolume b = new BitLockerVolume();
                    b.Drive = Convert.ToString(v["DriveLetter"], CultureInfo.InvariantCulture);
                    if (string.IsNullOrEmpty(b.Drive)) b.Drive = "(no letter)";
                    uint prot = U32(v["ProtectionStatus"]);
                    b.Protected = prot == 1;
                    b.Protection = prot == 1 ? "On" : prot == 0 ? "Off" : "Unknown";

                    uint conv = uint.MaxValue, pct = 0;
                    try
                    {
                        ManagementBaseObject r = v.InvokeMethod("GetConversionStatus", null, null);
                        if (r != null) { conv = U32(r["ConversionStatus"]); pct = U32(r["EncryptionPercentage"]); }
                    }
                    catch { }
                    b.Conversion = conv < Conversions.Length ? Conversions[conv] : "Unknown";
                    b.Percent = (int)Math.Min(100, pct);

                    uint m = Call(v, "GetEncryptionMethod", "EncryptionMethod");
                    b.Method = m < Methods.Length ? Methods[m] : "Unknown";
                    uint l = Call(v, "GetLockStatus", "LockStatus");
                    b.Lock = l == 0 ? "Unlocked" : l == 1 ? "Locked" : "Unknown";
                    list.Add(b);
                }
            }
            return list;
        }
    }
}
