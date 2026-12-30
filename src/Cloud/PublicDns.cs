using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ADDoctor.Cloud
{
    public interface IDnsLookup
    {
        /// <summary>TXT, MX or CNAME values of a name. Empty when the name or record doesn't exist; throws when DNS didn't answer.</summary>
        List<string> Query(string name, string type);
    }

    /// <summary>Looks records up through the DNS servers this PC uses (dnsapi.dll).</summary>
    public class PublicDns : IDnsLookup
    {
        [DllImport("dnsapi.dll", EntryPoint = "DnsQuery_W", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int DnsQuery(string name, ushort type, uint options, IntPtr extra, out IntPtr results, IntPtr reserved);
        [DllImport("dnsapi.dll", ExactSpelling = true)]
        static extern void DnsRecordListFree(IntPtr list, int freeType);

        const ushort Cname = 5, Mx = 15, Txt = 16;
        const int NameNotFound = 9003, NoRecords = 9501;

        public List<string> Query(string name, string type)
        {
            ushort t = type == "TXT" ? Txt : type == "MX" ? Mx : Cname;
            List<string> found = new List<string>();
            IntPtr list;
            int rc = DnsQuery(name, t, 0, IntPtr.Zero, out list, IntPtr.Zero);
            if (rc == NameNotFound || rc == NoRecords) return found;
            if (rc != 0) throw new System.ComponentModel.Win32Exception(rc);
            try
            {
                // DNS_RECORDW: two pointers, WORD type, WORD length, three DWORDs, then the record data
                int p = IntPtr.Size, data = 2 * p + 16;
                for (IntPtr r = list; r != IntPtr.Zero; r = Marshal.ReadIntPtr(r))
                {
                    if ((ushort)Marshal.ReadInt16(r, 2 * p) != t) continue;
                    if (t == Txt)
                    {
                        // a long value is split into several strings that belong together
                        int n = Marshal.ReadInt32(r, data);
                        string s = "";
                        for (int i = 0; i < n; i++) s += Marshal.PtrToStringUni(Marshal.ReadIntPtr(r, data + p + i * p));
                        found.Add(s);
                    }
                    else found.Add(Marshal.PtrToStringUni(Marshal.ReadIntPtr(r, data)));
                }
            }
            finally { DnsRecordListFree(list, 1); }
            return found;
        }
    }
}
