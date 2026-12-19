using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace ADDoctor
{
    /// <summary>
    /// What a computer looks like right now: its IP address(es) and who signs in to it.
    /// AD itself stores neither, so this asks DNS, then the device (WMI), and if the device can't be reached,
    /// the DCs' Security logs (Kerberos ticket requests from the device's IP).
    /// </summary>
    public class DeviceLive
    {
        public string Host;
        public List<string> DnsIps = new List<string>();     // what DNS says
        public string DnsError;
        public List<string> LiveIps = new List<string>();    // what the device's network adapters say (WMI)
        public bool Reachable;                               // WMI answered
        public string DeviceError;
        public string CurrentUser;                           // signed in now: console and remote desktop sessions (owners of explorer.exe)
        public string LastUser;                              // last user shown on the sign-in screen (LogonUI registry)
        public string LastUserName;                          // display name of LastUser, when Windows stores it
        public DateTime? LastBoot;
        public string EventUser;                             // fallback: newest Kerberos TGT request from the device's IP
        public DateTime? EventUserTime;
        public string EventUserDc;
        public string EventError;

        public string IpText
        {
            get
            {
                List<string> l = LiveIps.Count > 0 ? LiveIps : DnsIps;
                return string.Join(", ", l.ToArray());
            }
        }
    }

    public static class DeviceInfo
    {
        const uint HKLM = 0x80000002;
        const string LogonUiKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI";

        /// <summary>IPv4 first, then global IPv6; link-local addresses are left out. Never throws.</summary>
        public static List<string> Resolve(string host, int timeoutMs, out string error)
        {
            error = null;
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(host)) { error = "no DNS host name"; return result; }
            try
            {
                Task<IPAddress[]> t = Dns.GetHostAddressesAsync(host);
                if (!t.Wait(timeoutMs)) { error = "DNS lookup timed out"; return result; }
                List<string> v6 = new List<string>();
                foreach (IPAddress a in t.Result)
                {
                    if (a.AddressFamily == AddressFamily.InterNetwork) { if (!result.Contains(a.ToString())) result.Add(a.ToString()); }
                    else if (a.AddressFamily == AddressFamily.InterNetworkV6 && !a.IsIPv6LinkLocal && !IPAddress.IsLoopback(a)) v6.Add(a.ToString());
                }
                result.AddRange(v6);
                if (result.Count == 0) error = "no address in DNS";
            }
            catch (Exception ex)
            {
                Exception b = ex.GetBaseException();
                SocketException se = b as SocketException;
                error = se != null && se.SocketErrorCode == SocketError.HostNotFound ? "no DNS record (not found from this PC)" : b.Message.Trim();
            }
            return result;
        }

        static bool IsLocal(string host)
        {
            string h = (host ?? "").Split('.')[0];
            return h.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase) || h == "localhost" || h == ".";
        }

        /// <summary>Quick check before WMI, whose own connect timeout is long: is the RPC endpoint mapper (TCP 135) open?</summary>
        static bool PortOpen(string host, int port, int timeoutMs)
        {
            try
            {
                using (TcpClient tc = new TcpClient())
                {
                    Task t = tc.ConnectAsync(host, port);
                    return t.Wait(timeoutMs) && tc.Connected;
                }
            }
            catch { return false; }
        }

        static ManagementScope Scope(AdConnection c, string host, string ns)
        {
            ConnectionOptions co = new ConnectionOptions();
            co.Impersonation = ImpersonationLevel.Impersonate;
            co.Authentication = AuthenticationLevel.PacketPrivacy;
            co.Timeout = TimeSpan.FromSeconds(8);
            bool local = IsLocal(host);
            if (!local && c != null && !string.IsNullOrEmpty(c.User)) { co.Username = c.User; co.Password = c.Password; }
            ManagementScope sc = local ? new ManagementScope(@"\\.\" + ns) : new ManagementScope(@"\\" + host + @"\" + ns, co);
            sc.Connect();
            return sc;
        }

        static List<ManagementBaseObject> Query(ManagementScope sc, string wql)
        {
            List<ManagementBaseObject> list = new List<ManagementBaseObject>();
            EnumerationOptions eo = new EnumerationOptions();
            eo.Timeout = TimeSpan.FromSeconds(8);
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(sc, new ObjectQuery(wql), eo))
                foreach (ManagementBaseObject o in s.Get()) list.Add(o);
            return list;
        }

        static string RegString(ManagementClass reg, string key, string value)
        {
            ManagementBaseObject inp = reg.GetMethodParameters("GetStringValue");
            inp["hDefKey"] = HKLM;
            inp["sSubKeyName"] = key;
            inp["sValueName"] = value;
            ManagementBaseObject outp = reg.InvokeMethod("GetStringValue", inp, null);
            if (outp == null || Convert.ToUInt32(outp["ReturnValue"], CultureInfo.InvariantCulture) != 0) return null;
            string s = outp["sValue"] as string;
            return string.IsNullOrEmpty(s) ? null : s.Trim();
        }

        /// <summary>Everything about the device; bounded to about 15 seconds. Never throws.</summary>
        public static DeviceLive Collect(AdConnection c, string host)
        {
            DeviceLive d = new DeviceLive();
            d.Host = host;
            string err;
            d.DnsIps = Resolve(host, 4000, out err);
            d.DnsError = err;

            Task wmi = Task.Run(() => FromDevice(c, d));
            bool done = false;
            try { done = wmi.Wait(TimeSpan.FromSeconds(15)); } catch { done = true; }
            if (!done) d.DeviceError = "the device did not answer in time";

            // the device could not tell us who signs in: ask the DCs which user last got a Kerberos ticket from its IP
            if (!d.Reachable && d.DnsIps.Count > 0)
            {
                List<string> errors = new List<string>();
                try
                {
                    Task<EventItem> ev = Task.Run(() => EventAnalyzer.LastUserFromIps(c, d.DnsIps, 7 * 24, errors));
                    if (ev.Wait(TimeSpan.FromSeconds(15)))
                    {
                        if (ev.Result != null) { d.EventUser = ev.Result.Target; d.EventUserTime = ev.Result.Time; d.EventUserDc = ev.Result.Dc; }
                    }
                    else errors.Add("timed out");
                }
                catch (Exception ex) { errors.Add(ex.GetBaseException().Message); }
                lock (errors) if (errors.Count > 0) d.EventError = string.Join(" | ", errors.ToArray());
            }
            return d;
        }

        static void FromDevice(AdConnection c, DeviceLive d)
        {
            string host = d.Host;
            try
            {
                if (!IsLocal(host) && !PortOpen(host, 135, 2500))
                {
                    d.DeviceError = d.DnsIps.Count == 0 ? "not found in DNS" : "not reachable (device off, or firewall blocks RPC port 135)";
                    return;
                }
                ManagementScope cim = Scope(c, host, @"root\cimv2");
                d.Reachable = true;
                // every interactive session (console or remote desktop) runs an explorer.exe owned by its user;
                // Win32_ComputerSystem.UserName only knows the console session
                List<string> users = new List<string>();
                try
                {
                    foreach (ManagementBaseObject o in Query(cim, "SELECT Handle FROM Win32_Process WHERE Name = 'explorer.exe'"))
                    {
                        ManagementObject mo = o as ManagementObject;
                        if (mo == null) continue;
                        object[] args = new object[2];
                        object rc = mo.InvokeMethod("GetOwner", args);
                        if (Convert.ToUInt32(rc, CultureInfo.InvariantCulture) != 0 || args[0] == null) continue;
                        string u = (args[1] != null ? args[1] + "\\" : "") + args[0];
                        if (!users.Exists(delegate (string x) { return string.Equals(x, u, StringComparison.OrdinalIgnoreCase); })) users.Add(u);
                    }
                }
                catch { }
                if (users.Count == 0)
                    foreach (ManagementBaseObject o in Query(cim, "SELECT UserName FROM Win32_ComputerSystem"))
                    {
                        string u = o["UserName"] as string;
                        if (!string.IsNullOrEmpty(u)) users.Add(u);
                    }
                if (users.Count > 0) d.CurrentUser = string.Join(", ", users.ToArray());
                try
                {
                    foreach (ManagementBaseObject o in Query(cim, "SELECT LastBootUpTime FROM Win32_OperatingSystem"))
                    {
                        string b = o["LastBootUpTime"] as string;
                        if (!string.IsNullOrEmpty(b)) d.LastBoot = ManagementDateTimeConverter.ToDateTime(b);
                    }
                }
                catch { }
                try
                {
                    List<string> v6 = new List<string>();
                    foreach (ManagementBaseObject o in Query(cim, "SELECT IPAddress FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE"))
                    {
                        string[] ips = o["IPAddress"] as string[];
                        if (ips == null) continue;
                        foreach (string ip in ips)
                        {
                            IPAddress a;
                            if (!IPAddress.TryParse(ip, out a) || IPAddress.IsLoopback(a)) continue;
                            if (a.AddressFamily == AddressFamily.InterNetwork) { if (!d.LiveIps.Contains(ip)) d.LiveIps.Add(ip); }
                            else if (!a.IsIPv6LinkLocal) v6.Add(ip);
                        }
                    }
                    d.LiveIps.AddRange(v6);
                }
                catch { }
                try
                {
                    ManagementScope def = Scope(c, host, @"root\default");
                    using (ManagementClass reg = new ManagementClass(def, new ManagementPath("StdRegProv"), null))
                    {
                        d.LastUser = RegString(reg, LogonUiKey, "LastLoggedOnSAMUser") ?? RegString(reg, LogonUiKey, "LastLoggedOnUser");
                        d.LastUserName = RegString(reg, LogonUiKey, "LastLoggedOnDisplayName");
                    }
                }
                catch { }
            }
            catch (UnauthorizedAccessException) { d.Reachable = false; d.DeviceError = "access denied (you need local admin on the device)"; }
            catch (ManagementException ex) { d.Reachable = false; d.DeviceError = ex.Message.Trim(); }
            catch (Exception ex)
            {
                d.Reachable = false;
                Exception b = ex.GetBaseException();
                d.DeviceError = b is System.Runtime.InteropServices.COMException && ((System.Runtime.InteropServices.COMException)b).ErrorCode == unchecked((int)0x800706BA)
                    ? "not reachable (RPC server unavailable)" : b.Message.Trim();
            }
        }
    }
}
