using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace ADDoctor
{
    /// <summary>
    /// Light / dark theme. Colours are named brushes in Application.Resources, consumed through
    /// DynamicResource / SetResourceReference so switching theme updates the whole UI live.
    /// </summary>
    public static class Theme
    {
        public const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";
        public const string UiFont = "Segoe UI Variable Text, Segoe UI";

        public static bool Dark { get; private set; }
        public static string StyleError;
        public static event Action Changed;

        static ResourceDictionary current;

        static readonly string[] Keys = {
            "Bg", "Sidebar", "Surface", "Surface2", "Hover", "Selected", "Border", "Text", "TextDim",
            "Accent", "AccentHover", "AccentText", "CritBg", "CritFg", "WarnBg", "WarnFg", "InfoBg", "InfoFg", "OkBg", "OkFg" };

        // "Daylight": cool off-white canvas, crisp white cards, slate text, indigo accent.
        static readonly string[] Light = {
            /* Bg       */ "#F4F6FB", /* Sidebar  */ "#ECEFF6", /* Surface */ "#FFFFFF", /* Surface2 */ "#F6F8FC",
            /* Hover    */ "#EAEEF7", /* Selected */ "#E4E8FF", /* Border  */ "#E1E6EF", /* Text     */ "#111827",
            /* TextDim  */ "#5B6477", /* Accent   */ "#4F5BD5", /* AccentHover */ "#3F4AC4", /* AccentText */ "#FFFFFF",
            /* CritBg   */ "#FDECEC", /* CritFg   */ "#C8312B", /* WarnBg  */ "#FFF4D9", /* WarnFg   */ "#9A5B00",
            /* InfoBg   */ "#EBEFFF", /* InfoFg   */ "#3B48C9", /* OkBg    */ "#E5F6EC", /* OkFg     */ "#17784A" };

        // "Midnight": deep navy-slate layers instead of flat grey, soft indigo accent, luminous status colours.
        static readonly string[] DarkC = {
            /* Bg       */ "#0F1420", /* Sidebar  */ "#0B0F19", /* Surface */ "#161C2B", /* Surface2 */ "#1C2334",
            /* Hover    */ "#232B3F", /* Selected */ "#272F5C", /* Border  */ "#262F44", /* Text     */ "#E7EBF3",
            /* TextDim  */ "#94A0B8", /* Accent   */ "#8C94FF", /* AccentHover */ "#A6ACFF", /* AccentText */ "#0B0F19",
            /* CritBg   */ "#3B1D25", /* CritFg   */ "#FF8E8E", /* WarnBg  */ "#3A2E16", /* WarnFg   */ "#FFC964",
            /* InfoBg   */ "#1E2750", /* InfoFg   */ "#A3AEFF", /* OkBg    */ "#143127", /* OkFg     */ "#5FDC9C" };

        /// <summary>"light", "dark" or "system" (follow Windows).</summary>
        public static string Mode { get; private set; }

        public static void Init(Application app, string pref)
        {
            Mode = pref == "light" || pref == "dark" ? pref : "system";
            Dark = Mode == "dark" || (Mode == "system" && SystemPrefersDark());
            Apply(app);
            // follow Windows when it switches between light and dark
            SystemEvents.UserPreferenceChanged += delegate (object s, UserPreferenceChangedEventArgs e)
            {
                if (Mode != "system" || e.Category != UserPreferenceCategory.General) return;
                Application a = Application.Current;
                if (a == null) return;
                a.Dispatcher.BeginInvoke(new Action(delegate
                {
                    bool d = SystemPrefersDark();
                    if (d != Dark) Switch(d);
                }));
            };
            try
            {
                ResourceDictionary styles = (ResourceDictionary)XamlReader.Parse(Styles.Xaml);
                app.Resources.MergedDictionaries.Add(styles);
            }
            catch (Exception ex) { StyleError = ex.Message; }
        }

        static void Apply(Application app)
        {
            ResourceDictionary d = new ResourceDictionary();
            string[] colors = Dark ? DarkC : Light;
            for (int i = 0; i < Keys.Length; i++)
            {
                SolidColorBrush b = new SolidColorBrush(ParseColor(colors[i]));
                b.Freeze();
                d[Keys[i]] = b;
            }
            if (current != null) app.Resources.MergedDictionaries.Remove(current);
            app.Resources.MergedDictionaries.Insert(0, d);
            current = d;
        }

        /// <summary>Switch theme mode ("light" / "dark" / "system") and remember it.</summary>
        public static void SetMode(string mode)
        {
            Mode = mode == "light" || mode == "dark" ? mode : "system";
            Settings.Set("theme", Mode);
            Switch(Mode == "dark" || (Mode == "system" && SystemPrefersDark()));
        }

        static void Switch(bool dark)
        {
            Dark = dark;
            Apply(Application.Current);
            foreach (Window w in Application.Current.Windows) ApplyTitleBar(w);
            if (Changed != null) Changed();
        }

        static Color ParseColor(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        public static Brush B(string key)
        {
            object o = Application.Current != null ? Application.Current.TryFindResource(key) : null;
            return o as Brush ?? Brushes.Gray;
        }

        public static Brush Solid(string hex)
        {
            SolidColorBrush b = new SolidColorBrush(ParseColor(hex));
            b.Freeze();
            return b;
        }

        public static string SevBg(Severity s)
        {
            switch (s) { case Severity.Critical: return "CritBg"; case Severity.Warning: return "WarnBg"; case Severity.Info: return "InfoBg"; default: return "OkBg"; }
        }

        public static string SevFg(Severity s)
        {
            switch (s) { case Severity.Critical: return "CritFg"; case Severity.Warning: return "WarnFg"; case Severity.Info: return "InfoFg"; default: return "OkFg"; }
        }

        public static string SevGlyph(Severity s)
        {
            switch (s) { case Severity.Critical: return Glyph.Error; case Severity.Warning: return Glyph.Warning; case Severity.Info: return Glyph.Info; default: return Glyph.Check; }
        }

        static bool SystemPrefersDark()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k != null ? k.GetValue("AppsUseLightTheme") : null;
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Dark or light title bar to match the theme (Windows 10 20H1+ / 11; ignored elsewhere).</summary>
        public static void ApplyTitleBar(Window w)
        {
            try
            {
                IntPtr h = new WindowInteropHelper(w).Handle;
                if (h == IntPtr.Zero) return;
                int v = Dark ? 1 : 0;
                if (DwmSetWindowAttribute(h, 20, ref v, 4) != 0) DwmSetWindowAttribute(h, 19, ref v, 4);
            }
            catch { }
        }
    }

    /// <summary>Segoe Fluent Icons / MDL2 code points.</summary>
    public static class Glyph
    {
        public const string Search = "", User = "", Group = "", Computer = "", Gpo = "",
            Lock = "", Unlock = "", Refresh = "", Back = "", Copy = "", Save = "",
            Add = "", Remove = "", Warning = "", Error = "", Info = "", Check = "",
            Globe = "", History = "", Theme = "", Key = "", Shield = "", List = "",
            Filter = "", Folder = "", Link = "", Power = "", Home = "", Server = "",
            Report = "", Org = "", Clock = "", ChevronRight = "", Dashboard = "",
            Dns = "\uE774", Dhcp = "\uE839", Delete = "\uE74D";

        /// <summary>
        /// Icons that Segoe Fluent Icons / MDL2 do not have. They are drawn as vector paths by U.IconEl, in the
        /// same size and colour as the font icons. Where only a TextBlock fits (U.Icon), the Fluent "Health" glyph stands in.
        /// </summary>
        public const string Health = "vector:health";

        /// <summary>Path data on a 24 x 24 grid, drawn as a 1/16-of-the-size stroke like the Fluent outline icons.</summary>
        internal static string VectorData(string glyph)
        {
            switch (glyph)
            {
                // the Health icon: a heart with a cross in it, and a stethoscope beside it whose tube runs
                // under the heart to the chest piece at the lower left
                case Health: return "M8,17 C8,17 1.5,13 1.5,8.8 C1.5,6.5 3.2,5 5,5 C6.4,5 7.4,5.8 8,7 " +
                    "C8.6,5.8 9.6,5 11,5 C12.8,5 14.5,6.5 14.5,8.8 C14.5,13 8,17 8,17 Z M8,9 V13 M6,11 H10 " +
                    "M16.5,2.5 H18.5 M21,2.5 H23 M17.5,2.5 V9 A2.25,2.25 0 0 0 22,9 V2.5 " +
                    "M19.75,11.25 V16 A4.5,4.5 0 0 1 15.25,20.5 H7.5 A2.25,2.25 0 1 1 3,20.5 A2.25,2.25 0 1 1 7.5,20.5";
                default: return null;
            }
        }

        /// <summary>The font glyph used where a vector icon can't be shown.</summary>
        internal static string FontFallback(string glyph)
        {
            return glyph == Health ? "\uE95E" : glyph;
        }
    }

    /// <summary>Tiny key=value settings file in %LOCALAPPDATA%\ADDoctor.</summary>
    /// <summary>
    /// Small key=value store in %LOCALAPPDATA%\ADDoctor\settings.ini. Thread-safe: the Health check saves its history
    /// from a background thread while the UI thread may save the theme or the server at the same time.
    /// </summary>
    public static class Settings
    {
        static readonly object Sync = new object();
        static readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static bool loaded;

        static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ADDoctor", "settings.ini"); }
        }

        static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            catch { }
        }

        public static string Get(string key, string def)
        {
            lock (Sync)
            {
                Load();
                string v;
                return values.TryGetValue(key, out v) ? v : def;
            }
        }

        public static void Set(string key, string value)
        {
            // one line per setting: a line break in a value would corrupt the file
            string clean = (value ?? "").Replace("\r", " ").Replace("\n", " ");
            lock (Sync)
            {
                Load();
                values[key] = clean;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    List<string> lines = new List<string>();
                    foreach (KeyValuePair<string, string> kv in values) lines.Add(kv.Key + "=" + kv.Value);
                    // write a temporary file and swap it in, so a crash never leaves a half-written settings file
                    string tmp = FilePath + ".tmp";
                    File.WriteAllLines(tmp, lines.ToArray());
                    if (!File.Exists(FilePath)) File.Move(tmp, FilePath);
                    else
                    {
                        try { File.Replace(tmp, FilePath, null); }
                        catch (IOException) { File.Copy(tmp, FilePath, true); File.Delete(tmp); }   // e.g. a redirected profile folder
                    }
                }
                catch { }
            }
        }
    }
}
