using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ADDoctor
{
    /// <summary>Tells the Microsoft Store (MSIX) install apart from the portable EXE, and where each keeps its files.</summary>
    public static class AppPackage
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetCurrentPackageFamilyName(ref uint length, StringBuilder familyName);

        const int ErrorInsufficientBuffer = 122;

        /// <summary>Package family name when installed from the Store, null for the portable EXE.</summary>
        public static readonly string FamilyName = ReadFamilyName();

        public static bool IsStore { get { return FamilyName != null; } }

        /// <summary>
        /// Folder for settings and logs. Windows redirects what a Store app writes to %LOCALAPPDATA% into the package's own
        /// LocalCache folder, where Explorer doesn't find it under the original path. Using that folder by its real path
        /// keeps "Open action log" and the paths shown in the app correct.
        /// </summary>
        public static string DataDirectory
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return IsStore ? Path.Combine(local, "Packages", FamilyName, "LocalCache", "Local", "ADDoctor") : Path.Combine(local, "ADDoctor");
            }
        }

        static string ReadFamilyName()
        {
            try
            {
                uint length = 0;
                if (GetCurrentPackageFamilyName(ref length, null) != ErrorInsufficientBuffer) return null;
                StringBuilder name = new StringBuilder((int)length);
                return GetCurrentPackageFamilyName(ref length, name) == 0 ? name.ToString() : null;
            }
            catch (EntryPointNotFoundException) { return null; }   // Windows 7 has no packages
        }
    }
}
