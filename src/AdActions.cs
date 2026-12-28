using System;
using System.DirectoryServices;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ADDoctor
{
    /// <summary>Fix actions. Every call is written to the audit log, successful or not.</summary>
    public static class AdActions
    {
        static string logDir;

        public static string LogDirectory
        {
            get
            {
                if (logDir != null) return logDir;
                string dataLogs = Path.Combine(AppPackage.DataDirectory, "logs");
                // a Store app's program folder is read-only and replaced on every update
                string[] candidates = AppPackage.IsStore ? new[] { dataLogs }
                    : new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs"), dataLogs };
                foreach (string d in candidates)
                {
                    try
                    {
                        Directory.CreateDirectory(d);
                        string probe = Path.Combine(d, ".write-test");
                        File.WriteAllText(probe, "x");
                        File.Delete(probe);
                        logDir = d;
                        return d;
                    }
                    catch { }
                }
                logDir = Path.GetTempPath();
                return logDir;
            }
        }

        public static string LogFile
        {
            get { return Path.Combine(LogDirectory, "actions_" + DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".log"); }
        }

        static void Log(AdConnection c, string action, string target, string result)
        {
            try
            {
                string who = string.IsNullOrEmpty(c.User) ? Environment.UserDomainName + "\\" + Environment.UserName : c.User;
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\t" + who + "\t" +
                              Environment.MachineName + "\t" + c.ConnectedDc + "\t" + action + "\t" + target + "\t" + result + Environment.NewLine;
                File.AppendAllText(LogFile, line, Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>Writes one line to the action log (used by the DNS and DHCP changes).</summary>
        public static void LogLine(AdConnection c, string action, string target, string result)
        {
            Log(c, action, target, result);
        }

        /// <summary>Records a sensitive read (e.g. viewing a BitLocker recovery password) in the audit log.</summary>
        public static void Audit(AdConnection c, string action, string target)
        {
            Log(c, action, target, "VIEWED");
        }

        static void Run(AdConnection c, string action, string target, Action body)
        {
            try
            {
                body();
                Log(c, action, target, "OK");
            }
            catch (Exception ex)
            {
                string msg = Friendly(ex);
                Log(c, action, target, "FAILED: " + msg);
                throw new InvalidOperationException(msg, ex);
            }
        }

        public static string Friendly(Exception ex)
        {
            Exception e = ex is System.Reflection.TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            COMException ce = e as COMException;
            if (ce != null)
            {
                switch ((uint)ce.ErrorCode)
                {
                    case 0x80070005: return "Access denied. Your account does not have permission for this change (check delegation, or adminCount=1 / AdminSDHolder protection).";
                    case 0x80072035: return "The server is unwilling to process the request. The password probably does not meet complexity, length or history requirements.";
                    case 0x800708C5: return "The password does not meet the password policy (length, complexity or history).";
                    case 0x80071392: return "The object is already a member of the group.";
                    case 0x80072030: return "The object no longer exists on this DC.";
                    case 0x8007203A: return "The domain controller is not reachable.";
                }
            }
            DirectoryServicesCOMException de = e as DirectoryServicesCOMException;
            if (de != null && !string.IsNullOrEmpty(de.ExtendedErrorMessage)) return e.Message.Trim() + " (" + de.ExtendedErrorMessage.Trim() + ")";
            return e.Message.Trim();
        }

        public static void Unlock(AdConnection c, string dn)
        {
            Run(c, "Unlock", dn, delegate
            {
                using (DirectoryEntry e = c.Entry(dn))
                {
                    e.Properties["lockoutTime"].Value = 0;
                    e.CommitChanges();
                }
            });
        }

        public static void SetEnabled(AdConnection c, string dn, bool enable)
        {
            Run(c, enable ? "Enable" : "Disable", dn, delegate
            {
                using (DirectoryEntry e = c.Entry(dn))
                {
                    int uac = Convert.ToInt32(e.Properties["userAccountControl"].Value, CultureInfo.InvariantCulture);
                    uac = enable ? (uac & ~2) : (uac | 2);
                    e.Properties["userAccountControl"].Value = uac;
                    e.CommitChanges();
                }
            });
        }

        public static void ResetPassword(AdConnection c, string dn, string password, bool mustChange, bool unlock)
        {
            Run(c, "Reset password" + (mustChange ? " (must change)" : "") + (unlock ? " + unlock" : ""), dn, delegate
            {
                using (DirectoryEntry e = c.Entry(dn))
                {
                    e.Invoke("SetPassword", new object[] { password });
                    e.Properties["pwdLastSet"].Value = mustChange ? 0 : -1;
                    if (unlock) e.Properties["lockoutTime"].Value = 0;
                    e.CommitChanges();
                }
            });
        }

        public static void AddMember(AdConnection c, string groupDn, string memberDn)
        {
            Run(c, "Add member " + memberDn, groupDn, delegate
            {
                using (DirectoryEntry g = c.Entry(groupDn))
                {
                    g.Properties["member"].Add(memberDn);
                    g.CommitChanges();
                }
            });
        }

        public static void RemoveMember(AdConnection c, string groupDn, string memberDn)
        {
            Run(c, "Remove member " + memberDn, groupDn, delegate
            {
                using (DirectoryEntry g = c.Entry(groupDn))
                {
                    // Properties["member"].Remove only sees the first 1500 values ADSI loads for a large group and throws
                    // "not found in the collection" for the rest; PutEx(ADS_PROPERTY_DELETE) removes the value on the server.
                    const int ADS_PROPERTY_DELETE = 4;
                    g.Invoke("PutEx", new object[] { ADS_PROPERTY_DELETE, "member", new object[] { memberDn } });
                    g.CommitChanges();
                }
            });
        }

        /// <summary>Random password with upper, lower, digit and symbol, avoiding look-alike characters.</summary>
        public static string GeneratePassword(int length)
        {
            const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnopqrstuvwxyz", digits = "23456789", sym = "!#$%*+-=?@";
            string all = upper + lower + digits + sym;
            char[] pw = new char[length];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                byte[] b = new byte[length * 4];
                rng.GetBytes(b);
                for (int i = 0; i < length; i++)
                {
                    uint r = BitConverter.ToUInt32(b, i * 4);
                    string set = i == 0 ? upper : i == 1 ? lower : i == 2 ? digits : i == 3 ? sym : all;
                    pw[i] = set[(int)(r % (uint)set.Length)];
                }
                // shuffle so the fixed classes are not always first
                byte[] s = new byte[length * 4];
                rng.GetBytes(s);
                for (int i = length - 1; i > 0; i--)
                {
                    int j = (int)(BitConverter.ToUInt32(s, i * 4) % (uint)(i + 1));
                    char t = pw[i]; pw[i] = pw[j]; pw[j] = t;
                }
            }
            return new string(pw);
        }
    }
}
