// Thin P/Invoke layer over the DHCP Server Management API (dhcpsapi.dll, part of Windows).
// Works against Windows DHCP servers with the signed-in Windows account; needs DHCP Users to read
// and DHCP Administrators to change. All structures are read field by field from native memory.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ADDoctor
{
    public class DhcpException : Exception
    {
        public readonly int Code;
        public DhcpException(int code, string what) : base(what + ": " + Describe(code)) { Code = code; }

        public static string Describe(int code)
        {
            switch (code)
            {
                case 5: return "access denied. Reading DHCP needs DHCP Users membership; changes need DHCP Administrators.";
                case 1722:
                case 1753: return "the DHCP server did not answer (offline, the DHCP Server service is stopped, or RPC is blocked by a firewall).";
                case 1726: return "the remote procedure call failed.";
                case 20000: return "the DHCP server returned an internal error.";
                case 20012: return "the scope does not exist on this server.";
                case 20014: return "that address is already in use or reserved.";
                case 20018: return "the address is not inside the scope's range.";
                case 20019: return "that address is already reserved.";
                case 20021: return "that address or MAC is already reserved in this scope.";
                case 20022: return "the reservation was not found.";
                case 20013: return "the lease was not found.";
                case 20010: return "the option is not set.";
                case 20114: return "the scope is part of a failover relationship; change it on the primary server.";
            }
            string w = new System.ComponentModel.Win32Exception(code).Message;
            return string.IsNullOrEmpty(w) || w.StartsWith("Unknown error", StringComparison.OrdinalIgnoreCase) ? "DHCP error " + code + "." : w;
        }
    }

    public static class DhcpApi
    {
        const string Dll = "dhcpsapi.dll";
        const uint PrefMax = 0x10000;
        const int ERROR_MORE_DATA = 234, ERROR_NO_MORE_ITEMS = 259;

        // ----------------------------------------------------------------- native structures

        [StructLayout(LayoutKind.Sequential)] struct DHCP_IP_ARRAY { public uint NumElements; public IntPtr Elements; }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_BINARY_DATA { public uint DataLength; public IntPtr Data; }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_HOST_INFO { public uint IpAddress; public IntPtr NetBiosName; public IntPtr HostName; }
        [StructLayout(LayoutKind.Sequential)] struct DATE_TIME { public uint Low; public uint High; }
        [StructLayout(LayoutKind.Sequential)]
        struct DHCP_SUBNET_INFO { public uint SubnetAddress; public uint SubnetMask; public IntPtr SubnetName; public IntPtr SubnetComment; public DHCP_HOST_INFO PrimaryHost; public int SubnetState; }
        [StructLayout(LayoutKind.Sequential)]
        struct DHCP_CLIENT_INFO_V5
        {
            public uint ClientIpAddress; public uint SubnetMask; public DHCP_BINARY_DATA ClientHardwareAddress;
            public IntPtr ClientName; public IntPtr ClientComment; public DATE_TIME ClientLeaseExpires; public DHCP_HOST_INFO OwnerHost;
            public byte bClientType; public byte AddressState;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct DHCP_CLIENT_INFO
        {
            public uint ClientIpAddress; public uint SubnetMask; public DHCP_BINARY_DATA ClientHardwareAddress;
            public IntPtr ClientName; public IntPtr ClientComment; public DATE_TIME ClientLeaseExpires; public DHCP_HOST_INFO OwnerHost;
        }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_ARRAY { public uint NumElements; public IntPtr Elements; }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_SUBNET_ELEMENT_DATA { public int ElementType; public IntPtr Element; }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_IP_RANGE { public uint StartAddress; public uint EndAddress; }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_IP_RESERVATION { public uint ReservedIpAddress; public IntPtr ReservedForClient; }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_IP_RESERVATION_V4 { public uint ReservedIpAddress; public IntPtr ReservedForClient; public byte bAllowedClientTypes; }
        [StructLayout(LayoutKind.Sequential)]
        struct DHCP_MIB_INFO
        {
            public uint Discovers, Offers, Requests, Acks, Naks, Declines, Releases;
            public DATE_TIME ServerStartTime; public uint Scopes; public IntPtr ScopeInfo;
        }
        [StructLayout(LayoutKind.Sequential)] struct SCOPE_MIB_INFO { public uint Subnet, NumAddressesInuse, NumAddressesFree, NumPendingOffers; }
        [StructLayout(LayoutKind.Sequential)]
        struct DHCP_FAILOVER_RELATIONSHIP
        {
            public uint primaryServer, secondaryServer;
            public int mode, serverType, state, prevState;
            public uint mclt, safePeriod;
            public IntPtr relationshipName, primaryServerName, secondaryServerName, pScopes;
            public byte percentage;
            public IntPtr pSharedSecret;
        }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_OPTION_DATA { public uint NumElements; public IntPtr Elements; }
        [StructLayout(LayoutKind.Sequential)] struct DHCP_OPTION_VALUE { public uint OptionID; public DHCP_OPTION_DATA Value; }

        // ----------------------------------------------------------------- functions

        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpEnumSubnets(string server, ref uint resume, uint pref, out IntPtr ips, out uint read, out uint total);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpGetSubnetInfo(string server, uint subnet, out IntPtr info);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpSetSubnetInfo(string server, uint subnet, IntPtr info);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpGetMibInfo(string server, out IntPtr mib);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpEnumSubnetClientsV5(string server, uint subnet, ref uint resume, uint pref, out IntPtr clients, out uint read, out uint total);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpEnumSubnetElements(string server, uint subnet, int type, ref uint resume, uint pref, out IntPtr elements, out uint read, out uint total);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpAddSubnetElementV5(string server, uint subnet, IntPtr element);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpRemoveSubnetElement(string server, uint subnet, IntPtr element, int force);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpSetClientInfo(string server, IntPtr info);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpDeleteClientInfo(string server, IntPtr search);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpGetOptionValue(string server, uint optionId, IntPtr scope, out IntPtr value);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int DhcpV4FailoverEnumRelationship(string server, ref uint resume, uint pref, out IntPtr rel, out uint read, out uint total);
        [DllImport(Dll)] static extern void DhcpRpcFreeMemory(IntPtr p);

        const int DhcpIpRanges = 0, DhcpReservedIps = 2, DhcpExcludedIpRanges = 3;
        const int DhcpGlobalOptions = 1, DhcpSubnetOptions = 2;
        const int DhcpFullForce = 0;

        static void Free(IntPtr p) { if (p != IntPtr.Zero) try { DhcpRpcFreeMemory(p); } catch { } }
        static T At<T>(IntPtr p) { return (T)Marshal.PtrToStructure(p, typeof(T)); }
        static string Str(IntPtr p) { return p == IntPtr.Zero ? null : Marshal.PtrToStringUni(p); }
        static void Check(int rc, string what) { if (rc != 0) throw new DhcpException(rc, what); }

        static DateTime? Date(DATE_TIME d)
        {
            long ft = ((long)d.High << 32) | d.Low;
            if (ft == 0) return null;
            if (ft == long.MaxValue || d.High == 0x7FFFFFFF || ft < 0) return DateTime.MaxValue;
            try { return DateTime.FromFileTimeUtc(ft); } catch { return DateTime.MaxValue; }
        }

        static byte[] Bytes(DHCP_BINARY_DATA b)
        {
            if (b.Data == IntPtr.Zero || b.DataLength == 0 || b.DataLength > 1024) return new byte[0];
            byte[] a = new byte[b.DataLength];
            Marshal.Copy(b.Data, a, 0, a.Length);
            return a;
        }

        public static string Ip(uint ip) { return ((ip >> 24) & 255) + "." + ((ip >> 16) & 255) + "." + ((ip >> 8) & 255) + "." + (ip & 255); }

        public static uint ParseIp(string s)
        {
            System.Net.IPAddress a;
            if (!System.Net.IPAddress.TryParse((s ?? "").Trim(), out a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                throw new ArgumentException("Enter an IPv4 address, e.g. 10.0.0.50.");
            byte[] b = a.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        public static string Mac(byte[] b)
        {
            if (b == null || b.Length == 0) return "";
            List<string> p = new List<string>();
            foreach (byte x in b) p.Add(x.ToString("X2"));
            return string.Join("-", p.ToArray());
        }

        public static byte[] ParseMac(string s)
        {
            string h = (s ?? "").Replace("-", "").Replace(":", "").Replace(".", "").Replace(" ", "");
            if (h.Length != 12) throw new ArgumentException("Enter a MAC address with 12 hex digits, e.g. 00-15-5D-01-02-03.");
            byte[] b = new byte[6];
            for (int i = 0; i < 6; i++)
            {
                if (!byte.TryParse(h.Substring(i * 2, 2), System.Globalization.NumberStyles.HexNumber, null, out b[i]))
                    throw new ArgumentException("The MAC address has characters that are not hex digits.");
            }
            return b;
        }

        /// <summary>Reservation client ids are stored as subnet (4 bytes) + hardware type (1) + MAC; returns the MAC part.</summary>
        static byte[] ReservationMac(byte[] uid)
        {
            if (uid.Length == 11 && uid[4] == 1) { byte[] m = new byte[6]; Array.Copy(uid, 5, m, 0, 6); return m; }
            return uid;
        }

        // ----------------------------------------------------------------- reads

        public static List<uint> Subnets(string server)
        {
            List<uint> list = new List<uint>();
            uint resume = 0;
            while (true)
            {
                IntPtr p; uint read, total;
                int rc = DhcpEnumSubnets(server, ref resume, PrefMax, out p, out read, out total);
                if (rc == ERROR_NO_MORE_ITEMS) break;
                if (rc != 0 && rc != ERROR_MORE_DATA) throw new DhcpException(rc, "Listing scopes on " + server);
                try
                {
                    if (p != IntPtr.Zero)
                    {
                        DHCP_IP_ARRAY a = At<DHCP_IP_ARRAY>(p);
                        for (int i = 0; i < a.NumElements; i++) list.Add((uint)Marshal.ReadInt32(a.Elements, i * 4));
                    }
                }
                finally { Free(p); }
                if (rc != ERROR_MORE_DATA) break;
            }
            return list;
        }

        public static void SubnetInfo(string server, DhcpScope s)
        {
            IntPtr p;
            Check(DhcpGetSubnetInfo(server, s.Subnet, out p), "Reading scope " + Ip(s.Subnet));
            try
            {
                DHCP_SUBNET_INFO i = At<DHCP_SUBNET_INFO>(p);
                s.Mask = i.SubnetMask;
                s.Name = Str(i.SubnetName);
                s.Comment = Str(i.SubnetComment);
                s.State = i.SubnetState;
            }
            finally { Free(p); }
        }

        /// <summary>Address counts per scope, keyed by subnet.</summary>
        public static Dictionary<uint, uint[]> ScopeStats(string server)
        {
            Dictionary<uint, uint[]> r = new Dictionary<uint, uint[]>();
            IntPtr p;
            Check(DhcpGetMibInfo(server, out p), "Reading scope statistics on " + server);
            try
            {
                DHCP_MIB_INFO m = At<DHCP_MIB_INFO>(p);
                int size = Marshal.SizeOf(typeof(SCOPE_MIB_INFO));
                for (int i = 0; i < m.Scopes; i++)
                {
                    SCOPE_MIB_INFO s = At<SCOPE_MIB_INFO>(new IntPtr(m.ScopeInfo.ToInt64() + i * size));
                    r[s.Subnet] = new uint[] { s.NumAddressesInuse, s.NumAddressesFree, s.NumPendingOffers };
                }
            }
            finally { Free(p); }
            return r;
        }

        delegate void ElementReader(IntPtr element);

        static void EnumElements(string server, uint subnet, int type, ElementReader read)
        {
            uint resume = 0;
            int stride = Marshal.SizeOf(typeof(DHCP_SUBNET_ELEMENT_DATA));
            while (true)
            {
                IntPtr p; uint n, total;
                int rc = DhcpEnumSubnetElements(server, subnet, type, ref resume, PrefMax, out p, out n, out total);
                if (rc == ERROR_NO_MORE_ITEMS) break;
                if (rc != 0 && rc != ERROR_MORE_DATA) throw new DhcpException(rc, "Reading scope " + Ip(subnet));
                try
                {
                    if (p != IntPtr.Zero)
                    {
                        DHCP_ARRAY a = At<DHCP_ARRAY>(p);
                        for (int i = 0; i < a.NumElements; i++)
                        {
                            DHCP_SUBNET_ELEMENT_DATA e = At<DHCP_SUBNET_ELEMENT_DATA>(new IntPtr(a.Elements.ToInt64() + i * stride));
                            if (e.Element != IntPtr.Zero) read(e.Element);
                        }
                    }
                }
                finally { Free(p); }
                if (rc != ERROR_MORE_DATA) break;
            }
        }

        public static void Ranges(string server, DhcpScope s)
        {
            s.Ranges.Clear(); s.Exclusions.Clear();
            EnumElements(server, s.Subnet, DhcpIpRanges, delegate (IntPtr e)
            {
                DHCP_IP_RANGE r = At<DHCP_IP_RANGE>(e);
                s.Ranges.Add(new uint[] { r.StartAddress, r.EndAddress });
            });
            EnumElements(server, s.Subnet, DhcpExcludedIpRanges, delegate (IntPtr e)
            {
                DHCP_IP_RANGE r = At<DHCP_IP_RANGE>(e);
                s.Exclusions.Add(new uint[] { r.StartAddress, r.EndAddress });
            });
        }

        public static List<DhcpReservation> Reservations(string server, uint subnet)
        {
            List<DhcpReservation> list = new List<DhcpReservation>();
            EnumElements(server, subnet, DhcpReservedIps, delegate (IntPtr e)
            {
                DHCP_IP_RESERVATION r = At<DHCP_IP_RESERVATION>(e);
                DhcpReservation x = new DhcpReservation();
                x.Server = server; x.Subnet = subnet;
                x.Ip = r.ReservedIpAddress;
                x.ClientUid = r.ReservedForClient == IntPtr.Zero ? new byte[0] : Bytes(At<DHCP_BINARY_DATA>(r.ReservedForClient));
                x.Mac = Mac(ReservationMac(x.ClientUid));
                list.Add(x);
            });
            return list;
        }

        public static List<DhcpLease> Leases(string server, uint subnet, int max)
        {
            List<DhcpLease> list = new List<DhcpLease>();
            uint resume = 0;
            while (true)
            {
                IntPtr p; uint n, total;
                int rc = DhcpEnumSubnetClientsV5(server, subnet, ref resume, PrefMax, out p, out n, out total);
                if (rc == ERROR_NO_MORE_ITEMS) break;
                if (rc != 0 && rc != ERROR_MORE_DATA) throw new DhcpException(rc, "Reading leases of " + Ip(subnet));
                try
                {
                    if (p != IntPtr.Zero)
                    {
                        DHCP_ARRAY a = At<DHCP_ARRAY>(p);
                        for (int i = 0; i < a.NumElements; i++)
                        {
                            IntPtr cp = Marshal.ReadIntPtr(a.Elements, i * IntPtr.Size);
                            if (cp == IntPtr.Zero) continue;
                            DHCP_CLIENT_INFO_V5 c = At<DHCP_CLIENT_INFO_V5>(cp);
                            DhcpLease l = new DhcpLease();
                            l.Server = server; l.Subnet = subnet;
                            l.Ip = c.ClientIpAddress;
                            l.Mac = Mac(Bytes(c.ClientHardwareAddress));
                            l.Name = Str(c.ClientName);
                            l.Comment = Str(c.ClientComment);
                            l.Expires = Date(c.ClientLeaseExpires);
                            l.State = c.AddressState & 3;
                            l.ClientType = c.bClientType;
                            list.Add(l);
                        }
                    }
                }
                finally { Free(p); }
                if (rc != ERROR_MORE_DATA || (max > 0 && list.Count >= max)) break;
            }
            return list;
        }

        public static List<DhcpFailover> Failover(string server)
        {
            List<DhcpFailover> list = new List<DhcpFailover>();
            uint resume = 0;
            int stride = Marshal.SizeOf(typeof(DHCP_FAILOVER_RELATIONSHIP));
            while (true)
            {
                IntPtr p; uint n, total;
                int rc;
                try { rc = DhcpV4FailoverEnumRelationship(server, ref resume, PrefMax, out p, out n, out total); }
                catch (EntryPointNotFoundException) { return list; }   // Windows older than 2012 / 8 has no failover
                if (rc == ERROR_NO_MORE_ITEMS) break;
                if (rc != 0 && rc != ERROR_MORE_DATA) throw new DhcpException(rc, "Reading failover on " + server);
                try
                {
                    if (p != IntPtr.Zero)
                    {
                        DHCP_ARRAY a = At<DHCP_ARRAY>(p);
                        for (int i = 0; i < a.NumElements; i++)
                        {
                            DHCP_FAILOVER_RELATIONSHIP r = At<DHCP_FAILOVER_RELATIONSHIP>(new IntPtr(a.Elements.ToInt64() + i * stride));
                            DhcpFailover f = new DhcpFailover();
                            f.Server = server;
                            f.Name = Str(r.relationshipName);
                            f.Primary = Str(r.primaryServerName) ?? Ip(r.primaryServer);
                            f.Secondary = Str(r.secondaryServerName) ?? Ip(r.secondaryServer);
                            f.PrimaryIp = r.primaryServer; f.SecondaryIp = r.secondaryServer;
                            f.Mode = r.mode; f.ServerType = r.serverType; f.State = r.state;
                            f.MaxClientLeadSeconds = r.mclt; f.Percentage = r.percentage;
                            if (r.pScopes != IntPtr.Zero)
                            {
                                DHCP_IP_ARRAY sa = At<DHCP_IP_ARRAY>(r.pScopes);
                                for (int k = 0; k < sa.NumElements; k++) f.Scopes.Add((uint)Marshal.ReadInt32(sa.Elements, k * 4));
                            }
                            list.Add(f);
                        }
                    }
                }
                finally { Free(p); }
                if (rc != ERROR_MORE_DATA) break;
            }
            return list;
        }

        /// <summary>
        /// Reads one option at scope level (subnet != 0) or server level (subnet == 0).
        /// Returns null if it is not set there. Values are IPs, text or numbers as strings.
        /// </summary>
        public static List<string> Option(string server, uint subnet, uint optionId)
        {
            // DHCP_OPTION_SCOPE_INFO: enum type, then a union aligned to pointer size
            IntPtr scope = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                for (int i = 0; i < IntPtr.Size * 3; i += 4) Marshal.WriteInt32(scope, i, 0);
                Marshal.WriteInt32(scope, 0, subnet == 0 ? DhcpGlobalOptions : DhcpSubnetOptions);
                if (subnet != 0) Marshal.WriteInt32(scope, IntPtr.Size, (int)subnet);
                IntPtr p;
                int rc = DhcpGetOptionValue(server, optionId, scope, out p);
                if (rc != 0) { Free(p); return null; }
                try
                {
                    List<string> vals = new List<string>();
                    DHCP_OPTION_VALUE v = At<DHCP_OPTION_VALUE>(p);
                    // DHCP_OPTION_DATA_ELEMENT: enum type, then a union of up to (DWORD + pointer)
                    int stride = IntPtr.Size == 8 ? 24 : 12;
                    for (int i = 0; i < v.Value.NumElements; i++)
                    {
                        IntPtr e = new IntPtr(v.Value.Elements.ToInt64() + i * stride);
                        int type = Marshal.ReadInt32(e, 0);
                        IntPtr u = new IntPtr(e.ToInt64() + IntPtr.Size);
                        switch (type)
                        {
                            case 0: vals.Add(Marshal.ReadByte(u).ToString()); break;
                            case 1: vals.Add(((ushort)Marshal.ReadInt16(u)).ToString()); break;
                            case 2: vals.Add(((uint)Marshal.ReadInt32(u)).ToString()); break;
                            case 4: vals.Add(Ip((uint)Marshal.ReadInt32(u))); break;
                            case 5:
                            case 8: vals.Add(Str(Marshal.ReadIntPtr(u)) ?? ""); break;
                            default: vals.Add("(binary)"); break;
                        }
                    }
                    return vals;
                }
                finally { Free(p); }
            }
            finally { Marshal.FreeHGlobal(scope); }
        }

        // ----------------------------------------------------------------- changes

        /// <summary>Turns a scope on or off.</summary>
        public static void SetScopeEnabled(string server, uint subnet, bool enabled)
        {
            IntPtr p;
            Check(DhcpGetSubnetInfo(server, subnet, out p), "Reading scope " + Ip(subnet));
            try
            {
                int off = Marshal.OffsetOf(typeof(DHCP_SUBNET_INFO), "SubnetState").ToInt32();
                int state = Marshal.ReadInt32(p, off);
                int switched = state == 2 || state == 3 ? 2 : 0;   // keep the "switched" (superscope) flavour
                Marshal.WriteInt32(p, off, (enabled ? 0 : 1) + switched);
                Check(DhcpSetSubnetInfo(server, subnet, p), (enabled ? "Activating" : "Deactivating") + " scope " + Ip(subnet));
            }
            finally { Free(p); }
        }

        public static void AddReservation(string server, uint subnet, uint ip, byte[] mac, string name, string comment)
        {
            IntPtr macBuf = Marshal.AllocHGlobal(mac.Length);
            IntPtr bin = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DHCP_BINARY_DATA)));
            IntPtr res = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DHCP_IP_RESERVATION_V4)));
            IntPtr el = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DHCP_SUBNET_ELEMENT_DATA)));
            try
            {
                Marshal.Copy(mac, 0, macBuf, mac.Length);
                Marshal.StructureToPtr(new DHCP_BINARY_DATA { DataLength = (uint)mac.Length, Data = macBuf }, bin, false);
                Marshal.StructureToPtr(new DHCP_IP_RESERVATION_V4 { ReservedIpAddress = ip, ReservedForClient = bin, bAllowedClientTypes = 3 }, res, false);
                Marshal.StructureToPtr(new DHCP_SUBNET_ELEMENT_DATA { ElementType = DhcpReservedIps, Element = res }, el, false);
                Check(DhcpAddSubnetElementV5(server, subnet, el), "Adding reservation " + Ip(ip));
            }
            finally { Marshal.FreeHGlobal(el); Marshal.FreeHGlobal(res); Marshal.FreeHGlobal(bin); Marshal.FreeHGlobal(macBuf); }
            if (!string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(comment)) SetClientName(server, subnet, ip, mac, name, comment);
        }

        /// <summary>Sets the name and description shown for a reservation.</summary>
        static void SetClientName(string server, uint subnet, uint ip, byte[] mac, string name, string comment)
        {
            IntPtr macBuf = Marshal.AllocHGlobal(mac.Length);
            IntPtr n = Marshal.StringToHGlobalUni(name ?? "");
            IntPtr cm = Marshal.StringToHGlobalUni(comment ?? "");
            IntPtr info = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DHCP_CLIENT_INFO)));
            try
            {
                Marshal.Copy(mac, 0, macBuf, mac.Length);
                uint mask = 0;
                IntPtr sp;
                if (DhcpGetSubnetInfo(server, subnet, out sp) == 0) { try { mask = At<DHCP_SUBNET_INFO>(sp).SubnetMask; } finally { Free(sp); } }
                DHCP_CLIENT_INFO ci = new DHCP_CLIENT_INFO();
                ci.ClientIpAddress = ip;
                ci.SubnetMask = mask;
                ci.ClientHardwareAddress = new DHCP_BINARY_DATA { DataLength = (uint)mac.Length, Data = macBuf };
                ci.ClientName = n;
                ci.ClientComment = cm;
                Marshal.StructureToPtr(ci, info, false);
                Check(DhcpSetClientInfo(server, info), "The reservation was added, but setting its name failed");
            }
            finally { Marshal.FreeHGlobal(info); Marshal.FreeHGlobal(cm); Marshal.FreeHGlobal(n); Marshal.FreeHGlobal(macBuf); }
        }

        public static void RemoveReservation(string server, uint subnet, uint ip, byte[] clientUid)
        {
            byte[] uid = clientUid ?? new byte[0];
            IntPtr uidBuf = Marshal.AllocHGlobal(Math.Max(uid.Length, 1));
            IntPtr bin = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DHCP_BINARY_DATA)));
            IntPtr res = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DHCP_IP_RESERVATION)));
            IntPtr el = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DHCP_SUBNET_ELEMENT_DATA)));
            try
            {
                if (uid.Length > 0) Marshal.Copy(uid, 0, uidBuf, uid.Length);
                Marshal.StructureToPtr(new DHCP_BINARY_DATA { DataLength = (uint)uid.Length, Data = uidBuf }, bin, false);
                Marshal.StructureToPtr(new DHCP_IP_RESERVATION { ReservedIpAddress = ip, ReservedForClient = bin }, res, false);
                Marshal.StructureToPtr(new DHCP_SUBNET_ELEMENT_DATA { ElementType = DhcpReservedIps, Element = res }, el, false);
                Check(DhcpRemoveSubnetElement(server, subnet, el, DhcpFullForce), "Removing reservation " + Ip(ip));
            }
            finally { Marshal.FreeHGlobal(el); Marshal.FreeHGlobal(res); Marshal.FreeHGlobal(bin); Marshal.FreeHGlobal(uidBuf); }
        }

        public static void DeleteLease(string server, uint ip)
        {
            // DHCP_SEARCH_INFO: enum search type (0 = by IP address), then a union aligned to pointer size
            IntPtr s = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                for (int i = 0; i < IntPtr.Size * 3; i += 4) Marshal.WriteInt32(s, i, 0);
                Marshal.WriteInt32(s, IntPtr.Size, (int)ip);
                Check(DhcpDeleteClientInfo(server, s), "Deleting the lease of " + Ip(ip));
            }
            finally { Marshal.FreeHGlobal(s); }
        }
    }
}
