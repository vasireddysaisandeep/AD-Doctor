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
        public const string DisplayFont = "Segoe UI Variable Display, Segoe UI";   // titles and large numbers

        public static bool Dark { get; private set; }
        public static string StyleError;
        public static event Action Changed;

        static ResourceDictionary current;

        // key, light, dark. "a>b" is a gradient from top to bottom, "a|b" from left to right.
        static readonly string[][] Palette =
        {
            // canvas, cards and text
            new string[] { "Bg",          "#EEF2F9", "#0F1420" },
            new string[] { "Surface",     "#FFFFFF", "#171D2D" },
            new string[] { "Surface2",    "#F3F6FB", "#1F2638" },
            new string[] { "Hover",       "#EAEFF8", "#252D42" },
            new string[] { "Selected",    "#E4E8FF", "#2A3260" },
            new string[] { "Border",      "#DCE3EE", "#2A334A" },
            new string[] { "Text",        "#111827", "#E7EBF3" },
            new string[] { "TextDim",     "#566074", "#98A4BC" },
            new string[] { "Accent",      "#4F5BD5", "#8C94FF" },
            new string[] { "AccentHover", "#3F4AC4", "#A6ACFF" },
            new string[] { "AccentText",  "#FFFFFF", "#0B0F19" },
            new string[] { "TableHead",   "#E9EEFA", "#222A41" },
            new string[] { "Scroll",      "#B9C3D6", "#3D4865" },
            new string[] { "ScrollHover", "#8D99B3", "#5A6789" },

            // status
            new string[] { "CritBg", "#FDECEC", "#3B1D25" }, new string[] { "CritFg", "#C8312B", "#FF8E8E" },
            new string[] { "WarnBg", "#FFF4D9", "#3A2E16" }, new string[] { "WarnFg", "#9A5B00", "#FFC964" },
            new string[] { "InfoBg", "#EBEFFF", "#1E2750" }, new string[] { "InfoFg", "#3B48C9", "#A3AEFF" },
            new string[] { "OkBg",   "#E5F6EC", "#143127" }, new string[] { "OkFg",   "#17784A", "#5FDC9C" },

            // the sidebar is dark ink in both themes (the indigo of the logo), so it has its own text colours
            new string[] { "Sidebar",    "#20255A>#14183A", "#161B38>#0B0F1E" },
            new string[] { "SideEdge",   "#14183A", "#0B0F1E" },
            new string[] { "SideText",   "#CDD3F1", "#C3CAE6" },
            new string[] { "SideStrong", "#FFFFFF", "#FFFFFF" },
            new string[] { "SideDim",    "#9BA5D3", "#8A94BA" },
            new string[] { "SideHover",  "#14FFFFFF", "#12FFFFFF" },
            new string[] { "SideSel",    "#26FFFFFF", "#22FFFFFF" },
            new string[] { "SideLine",   "#24FFFFFF", "#1EFFFFFF" },
            new string[] { "SideMark",   "#FF6B70", "#FF6B70" },
            new string[] { "SideWarn",   "#FFCB6B", "#FFCB6B" }, new string[] { "SideWarnBg", "#30F0A53A", "#30F0A53A" },
            new string[] { "SideCrit",   "#FFC2C4", "#FFC2C4" }, new string[] { "SideCritBg", "#59E5484D", "#59E5484D" },

            // the vital signs strip on the dashboard
            new string[] { "Hero",       "#262C6E|#4F5BD5", "#1C2250|#343D8F" },
            new string[] { "HeroText",   "#FFFFFF", "#FFFFFF" },
            new string[] { "HeroDim",    "#D3D9FF", "#C3CAF5" },
            new string[] { "HeroHover",  "#1FFFFFFF", "#1AFFFFFF" },
            new string[] { "HeroLine",   "#33FFFFFF", "#26FFFFFF" }
        };

        // One colour per kind of object, used for its tiles, card titles and avatars wherever it appears.
        // name, light text / tint / solid, dark text / tint / solid
        static readonly string[][] Hues =
        {
            new string[] { "User",     "#3F4AC4", "#EDEFFF", "#5B6CF0", "#A9B3FF", "#222A52", "#5B6CF0" },
            new string[] { "Group",    "#7B35B8", "#F5ECFD", "#9A5BE0", "#CFA6FF", "#30234C", "#8E55D6" },
            new string[] { "Computer", "#0B756A", "#E0F6F3", "#17A396", "#5FD9CB", "#143836", "#128F84" },
            new string[] { "Policy",   "#1D62AE", "#E3F0FD", "#2F82DA", "#86BCFF", "#19304F", "#2A74C4" },
            new string[] { "Net",      "#0A6A8B", "#DEF3FA", "#168FB5", "#6FD0EE", "#133645", "#137E9F" },
            new string[] { "Secure",   "#47536F", "#EAEEF6", "#64749A", "#AFBAD3", "#272F45", "#5A688C" },
            new string[] { "Warn",     "#9A5B00", "#FFF3DA", "#DD9430", "#FFC964", "#3A2E16", "#B97A1E" },
            new string[] { "High",     "#B4501C", "#FEF0E8", "#F07B3F", "#FFA66E", "#3F2617", "#C8602B" },
            new string[] { "Health",   "#C0353F", "#FDECEE", "#E8525C", "#FF9AA2", "#401F29", "#D2434F" }
        };

        /// <summary>The hue of an icon's subject ("User", "Net", ...). Brush keys: "Hue" + name, + "Bg" (tint), + "Solid", + "Band" (card title band).</summary>
        public static string HueOf(string glyph)
        {
            if (glyph == Glyph.User) return "User";
            if (glyph == Glyph.Group || glyph == Glyph.Org) return "Group";
            if (glyph == Glyph.Computer) return "Computer";
            if (glyph == Glyph.Gpo || glyph == Glyph.Link || glyph == Glyph.Folder || glyph == Glyph.Report) return "Policy";
            if (glyph == Glyph.Server || glyph == Glyph.Dns || glyph == Glyph.Dhcp || glyph == Glyph.Refresh) return "Net";
            if (glyph == Glyph.Key || glyph == Glyph.Lock || glyph == Glyph.Unlock || glyph == Glyph.Shield || glyph == Glyph.Power) return "Secure";
            if (glyph == Glyph.Warning) return "Warn";
            if (glyph == Glyph.Health || glyph == Glyph.Error) return "Health";
            return "User";
        }

        public static string HueOf(AdObjectKind k)
        {
            switch (k)
            {
                case AdObjectKind.User: return "User";
                case AdObjectKind.Group: return "Group";
                case AdObjectKind.Computer: return "Computer";
                case AdObjectKind.Gpo: return "Policy";
                default: return "Secure";
            }
        }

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
            foreach (string[] p in Palette) d[p[0]] = Parse(p[Dark ? 2 : 1]);
            foreach (string[] h in Hues)
            {
                int i = Dark ? 4 : 1;
                string key = "Hue" + h[0];
                d[key] = Parse(h[i]);
                d[key + "Bg"] = Parse(h[i + 1]);
                d[key + "Solid"] = Parse(h[i + 2]);
                d[key + "Band"] = Parse(h[i + 1] + "|" + (Dark ? "#171D2D" : "#FFFFFF"));   // fades into the card (Surface)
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

        static Brush Parse(string spec)
        {
            int cut = spec.IndexOfAny(new char[] { '>', '|' });
            Brush b;
            if (cut < 0) b = new SolidColorBrush(ParseColor(spec));
            else b = new LinearGradientBrush(ParseColor(spec.Substring(0, cut)), ParseColor(spec.Substring(cut + 1)), spec[cut] == '>' ? 90.0 : 0.0);
            b.Freeze();
            return b;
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
            Dns = "\uE774", Dhcp = "\uE839", Delete = "\uE74D", Cloud = "\uE753", ChevronDown = "\uE70D", Mail = "\uE715";

        /// <summary>
        /// Icons that Segoe Fluent Icons / MDL2 do not have. They are drawn as vector paths by U.IconEl, in the
        /// same size and colour as the font icons. Where only a TextBlock fits (U.Icon), the Fluent "Health" glyph stands in.
        /// </summary>
        public const string Health = "vector:health";
        public const string Insights = "\uEA80";   // light bulb

        /// <summary>Path data on a 24 x 24 grid, drawn as a 1/16-of-the-size stroke like the Fluent outline icons.</summary>
        internal static string VectorData(string glyph)
        {
            switch (glyph)
            {
                // the Health icon: two stacked servers with a heart over the lower right corner (the heart is
                // drawn by VectorBadge, and the server lines are cut away around it)
                case Health: return "M4,3 H16 A1.5,1.5 0 0 1 17.5,4.5 V8 A1.5,1.5 0 0 1 16,9.5 H4 A1.5,1.5 0 0 1 2.5,8 V4.5 A1.5,1.5 0 0 1 4,3 Z " +
                    "M4,12 H16 A1.5,1.5 0 0 1 17.5,13.5 V17 A1.5,1.5 0 0 1 16,18.5 H4 A1.5,1.5 0 0 1 2.5,17 V13.5 A1.5,1.5 0 0 1 4,12 Z " +
                    "M6,6.25 H6.01 M6,15.25 H6.01 M10,6.25 H14";
                default: return null;
            }
        }

        /// <summary>
        /// A badge drawn over a vector icon, on the same 24 x 24 grid. The icon's own lines are cut away around it so
        /// the two don't touch. Null when the icon has no badge.
        /// </summary>
        internal static string VectorBadge(string glyph)
        {
            if (glyph == Health)
                return "M17.5,21.48 C17.5,21.48 12.3,18.36 12.3,15.5 C12.3,13.68 13.6,12.38 15.16,12.38 C16.2,12.38 17.08,13.06 17.5,13.94 " +
                    "C17.92,13.06 18.8,12.38 19.84,12.38 C21.4,12.38 22.7,13.68 22.7,15.5 C22.7,18.36 17.5,21.48 17.5,21.48 Z";
            return null;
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
            get { return Path.Combine(AppPackage.DataDirectory, "settings.ini"); }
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
