using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    public enum ThemeGroup { My, Default, Basic }

    /// <summary>One .theme file as the Personalization page shows it.</summary>
    public sealed class ThemeFile
    {
        public string Path { get; set; }
        public string DisplayName { get; set; }
        public ThemeGroup Group { get; set; }
        /// <summary>Existing wallpaper files, at most three (the slide show's first pictures).</summary>
        public List<string> Wallpapers { get; } = new List<string>();
        /// <summary>themeui.dll bitmap drawn over the wallpaper: 602 glass, 603 basic, 604 classic, 605-608 high contrast.</summary>
        public int SwatchBitmap { get; set; }
        /// <summary>ARGB colorization color of a glass theme, or null (Windows 8 "automatic" or none).</summary>
        public uint? ColorizationColor { get; set; }
        /// <summary>Desktop color (RGB) shown when the theme has no wallpaper.</summary>
        public uint BackgroundColor { get; set; }
    }

    /// <summary>
    /// Themes for the Personalization page: reads the .theme files the shell ships and the user saved, composes
    /// nothing itself (the view draws the wallpaper and the themeui.dll swatch), and applies a theme through the
    /// shell's own theme manager (themeui.dll, IThemeManager) like the real Control Panel does.
    /// </summary>
    public static class ThemeService
    {
        public const string ThemeUiModule = "themeui.dll";
        private const string ThemesKey = @"Software\Microsoft\Windows\CurrentVersion\Themes";
        private static readonly Guid ThemeManagerClsid = new Guid("C04B329E-5823-4415-9C93-BA44688947B0");

        private static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        public static string UserThemesFolder =>
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Themes");

        public static List<ThemeFile> LoadThemes()
        {
            var result = new List<ThemeFile>();

            // My Themes: saved themes, and the last unsaved changes ("Custom.theme") as "Unsaved Theme", first.
            if (Directory.Exists(UserThemesFolder))
                foreach (var file in Directory.GetFiles(UserThemesFolder, "*.theme")
                             .OrderBy(f => string.Equals(System.IO.Path.GetFileName(f), "Custom.theme", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                             .ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    bool custom = string.Equals(System.IO.Path.GetFileName(file), "Custom.theme", StringComparison.OrdinalIgnoreCase);
                    var t = Read(file, ThemeGroup.My);
                    if (t == null) continue;
                    if (custom) t.DisplayName = "Unsaved Theme";
                    result.Add(t);
                }

            // Windows 7 "Aero Themes" / Windows 8+ "Windows Default Themes": Windows first, then by name; plus the
            // regional theme of the user's location (Windows 7: Globalization\MCT\MCT-US\Theme\US.theme).
            var defaults = new List<ThemeFile>();
            string themesDir = System.IO.Path.Combine(Windows, @"Resources\Themes");
            if (Directory.Exists(themesDir))
                foreach (var file in Directory.GetFiles(themesDir, "*.theme"))
                {
                    var t = Read(file, ThemeGroup.Default);
                    if (t != null) defaults.Add(t);
                }
            string country = Win32Interop.GetUserCountryCode();
            if (!string.IsNullOrEmpty(country))
            {
                string regional = System.IO.Path.Combine(Windows, @"Globalization\MCT\MCT-" + country + @"\Theme\" + country + ".theme");
                if (File.Exists(regional))
                {
                    var t = Read(regional, ThemeGroup.Default);
                    if (t != null) defaults.Add(t);
                }
            }
            result.AddRange(defaults
                .OrderBy(t => string.Equals(System.IO.Path.GetFileName(t.Path), "aero.theme", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(t => t.DisplayName, StringComparer.CurrentCultureIgnoreCase));

            // "Basic and High Contrast Themes" (Windows 8+: "High Contrast Themes"), in file order.
            string easeDir = System.IO.Path.Combine(Windows, @"Resources\Ease of Access Themes");
            if (Directory.Exists(easeDir))
                foreach (var file in Directory.GetFiles(easeDir, "*.theme").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var t = Read(file, ThemeGroup.Basic);
                    if (t != null) result.Add(t);
                }
            return result;
        }

        public static string CurrentThemePath() =>
            Environment.ExpandEnvironmentVariables(
                RegistryService.ReadString(RegistryHive.CurrentUser, ThemesKey, "CurrentTheme", RegistryService.NativeView) ?? string.Empty);

        public static bool SamePath(string a, string b) =>
            !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
            string.Equals(System.IO.Path.GetFullPath(a).TrimEnd('\\'), System.IO.Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Applies a theme with the shell's theme manager (wallpaper, colors, sounds, screen saver, cursors at once)
        /// on an STA thread. Returns null on success, or an error message.
        /// </summary>
        public static string Apply(string themePath)
        {
            string error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var type = Type.GetTypeFromCLSID(ThemeManagerClsid, true);
                    object manager = Activator.CreateInstance(type);
                    try
                    {
                        int hr = ((IThemeManager)manager).ApplyTheme(themePath);
                        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                        PumpUntil(() => SamePath(CurrentThemePath(), themePath), TimeSpan.FromSeconds(20));
                    }
                    finally { Marshal.FinalReleaseComObject(manager); }
                }
                catch (Exception ex) { error = ex.Message; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            thread.Join();
            return error == null ? null : "The theme could not be applied: " + error;
        }

        /// <summary>
        /// The theme manager finishes applying through window messages on the calling thread: keep its message loop
        /// running until the change is recorded (or the timeout passes).
        /// </summary>
        private static void PumpUntil(Func<bool> done, TimeSpan timeout)
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var frame = new System.Windows.Threading.DispatcherFrame();
            var started = DateTime.UtcNow;
            var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            timer.Tick += (s, e) =>
            {
                if (done() || DateTime.UtcNow - started > timeout) frame.Continue = false;
            };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            timer.Stop();
            // Let the shell finish the messages that follow the change (sounds, cursors, broadcast).
            var settle = new System.Windows.Threading.DispatcherFrame();
            var after = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(500),
                System.Windows.Threading.DispatcherPriority.Background, (s, e) => settle.Continue = false, dispatcher);
            after.Start();
            System.Windows.Threading.Dispatcher.PushFrame(settle);
            after.Stop();
            dispatcher.InvokeShutdown();
        }

        /// <summary>
        /// themeui.dll's theme manager (Windows 7 and later). Its vtable starts right after IUnknown (verified on
        /// Windows 7 SP1: the dual layout calls the wrong slots, and the object does not answer IDispatch).
        /// </summary>
        [ComImport, Guid("0646EBBE-C1B7-4045-8FD0-FFD65D3FC792"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IThemeManager
        {
            [PreserveSig] int get_CurrentTheme(out IntPtr theme);
            [PreserveSig] int ApplyTheme([MarshalAs(UnmanagedType.BStr)] string themePath);
        }

        // ---- Current values for the four links under the themes ----------------------------------------------

        /// <summary>The picture the desktop shows (its source, not the transcoded copy), or null.</summary>
        public static string CurrentWallpaperSource()
        {
            string source = RegistryService.ReadString(RegistryHive.CurrentUser, @"Software\Microsoft\Internet Explorer\Desktop\General",
                "WallpaperSource", RegistryService.NativeView);
            if (string.IsNullOrEmpty(source) || !File.Exists(source))
                source = RegistryService.ReadString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "Wallpaper", RegistryService.NativeView);
            source = Environment.ExpandEnvironmentVariables(source ?? string.Empty);
            return File.Exists(source) ? source : null;
        }

        /// <summary>Windows 7 names the picture by its title ("Harmony"), else by its file name; "Solid Color" if none.</summary>
        public static string WallpaperDisplayName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "Solid Color";
            // Windows 7 names its default picture (Web\Wallpaper\Windows\img0.jpg) "Harmony": themecpl.dll string 633.
            if (CapabilityProbe.IsWindows7 &&
                SamePath(path, System.IO.Path.Combine(Windows, @"Web\Wallpaper\Windows\img0.jpg")))
            {
                string harmony = Win32Interop.LoadModuleString(System.IO.Path.Combine(Environment.SystemDirectory, "themecpl.dll"), 633);
                if (!string.IsNullOrWhiteSpace(harmony)) return harmony;
            }
            // A localized name (desktop.ini) first, then the picture's title, then the file name.
            string shown = Win32Interop.GetFileDisplayName(path);
            if (!string.IsNullOrWhiteSpace(shown) &&
                !string.Equals(shown, System.IO.Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase))
                return shown.Trim();
            string title = Win32Interop.GetFileTitle(path);
            if (!string.IsNullOrWhiteSpace(title)) return title.Trim();
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    if (frame.Metadata is BitmapMetadata meta && !string.IsNullOrWhiteSpace(meta.Title)) return meta.Title.Trim();
                }
            }
            catch (Exception) { }
            return System.IO.Path.GetFileNameWithoutExtension(path);
        }

        /// <summary>The sound scheme's name ("Windows Default"), or "No Sounds".</summary>
        public static string SoundSchemeName()
        {
            string scheme = RegistryService.ReadString(RegistryHive.CurrentUser, @"AppEvents\Schemes", "", RegistryService.NativeView);
            if (string.IsNullOrEmpty(scheme)) return "Windows Default";
            if (scheme == ".None") return "No Sounds";
            string name = RegistryService.ReadString(RegistryHive.CurrentUser, @"AppEvents\Schemes\Names\" + scheme, "", RegistryService.NativeView);
            return (string.IsNullOrEmpty(name) ? null : LoadIndirect(name)) ?? scheme.TrimStart('.');
        }

        /// <summary>The screen saver file, or null when none is set.</summary>
        public static string ScreenSaverPath()
        {
            string scr = RegistryService.ReadString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "SCRNSAVE.EXE", RegistryService.NativeView);
            scr = Environment.ExpandEnvironmentVariables(scr ?? string.Empty);
            return string.IsNullOrWhiteSpace(scr) || !File.Exists(scr) ? null : scr;
        }

        /// <summary>A screen saver's name: its string 1 (as the screen saver list shows it), else the file name.</summary>
        public static string ScreenSaverName(string path)
        {
            if (path == null) return "None";
            string name = Win32Interop.LoadModuleString(path, 1);
            return string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileNameWithoutExtension(path) : name.Trim();
        }

        // ---- .theme files -----------------------------------------------------------------------------------

        private static ThemeFile Read(string path, ThemeGroup group)
        {
            Dictionary<string, Dictionary<string, string>> ini;
            try { ini = ParseIni(File.ReadAllLines(path)); }
            catch (Exception) { return null; }

            var theme = new ThemeFile { Path = path, Group = group };
            string name = Get(ini, "Theme", "DisplayName");
            theme.DisplayName = (string.IsNullOrWhiteSpace(name) ? null : LoadIndirect(name)) ?? System.IO.Path.GetFileNameWithoutExtension(path);

            // Wallpapers: the slide show's first three pictures, else the single wallpaper.
            for (int i = 0; i < 64 && theme.Wallpapers.Count < 3; i++)
            {
                string item = Get(ini, "Slideshow", "Item" + i + "Path");
                if (item == null) break;
                AddIfExists(theme.Wallpapers, item);
            }
            if (theme.Wallpapers.Count == 0) AddIfExists(theme.Wallpapers, Get(ini, "Control Panel\\Desktop", "Wallpaper"));

            // The swatch: classic / high contrast schemes have their own picture, Basic its window, Aero the glass.
            string file = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            string style = Get(ini, "VisualStyles", "Path");
            bool highContrast = !string.IsNullOrEmpty(Get(ini, "VisualStyles", "HighContrast"));
            if (string.IsNullOrWhiteSpace(style) || highContrast)
            {
                switch (file)
                {
                    case "hc1": theme.SwatchBitmap = 605; theme.BackgroundColor = 0x000000; break;
                    case "hc2": theme.SwatchBitmap = 606; theme.BackgroundColor = 0x000000; break;
                    case "hcwhite": theme.SwatchBitmap = 608; theme.BackgroundColor = 0xFFFFFF; break;
                    case "hcblack": theme.SwatchBitmap = 607; theme.BackgroundColor = 0x000000; break;
                    default: theme.SwatchBitmap = highContrast ? 607 : 604; theme.BackgroundColor = highContrast ? 0x000000u : 0x3A6EA5u; break;
                }
                if (TryParseRgb(Get(ini, "Control Panel\\Colors", "Background"), out uint rgb)) theme.BackgroundColor = rgb;
            }
            else
            {
                theme.SwatchBitmap = Get(ini, "VisualStyles", "Composition") == "0" ? 603 : 602;
                theme.BackgroundColor = 0x3A6EA5;
                string color = Get(ini, "VisualStyles", "ColorizationColor");
                if (!string.IsNullOrEmpty(color) && color.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                    uint.TryParse(color.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
                    theme.ColorizationColor = argb;
            }
            return theme;
        }

        private static void AddIfExists(List<string> list, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string full = ExpandThemePath(path);
            if (File.Exists(full) && !list.Contains(full, StringComparer.OrdinalIgnoreCase)) list.Add(full);
        }

        private static string ExpandThemePath(string path) =>
            Environment.ExpandEnvironmentVariables(path.Replace("%ResourceDir%", System.IO.Path.Combine(Windows, "Resources")).Trim().Trim('"'));

        /// <summary>"@module,-id" strings, never from a .cpl module.</summary>
        private static string LoadIndirect(string value)
        {
            if (string.IsNullOrEmpty(value) || value[0] != '@') return value;
            int comma = value.LastIndexOf(',');
            string module = comma > 0 ? value.Substring(1, comma - 1) : value.Substring(1);
            if (module.Trim().EndsWith(".cpl", StringComparison.OrdinalIgnoreCase)) return null;
            string text = Win32Interop.LoadIndirectString(value);
            return text == value ? null : text;
        }

        private static bool TryParseRgb(string value, out uint rgb)
        {
            rgb = 0;
            var parts = (value ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3) return false;
            if (!byte.TryParse(parts[0], out byte r) || !byte.TryParse(parts[1], out byte g) || !byte.TryParse(parts[2], out byte b)) return false;
            rgb = (uint)(r << 16 | g << 8 | b);
            return true;
        }

        private static string Get(Dictionary<string, Dictionary<string, string>> ini, string section, string key) =>
            ini.TryGetValue(section, out var s) && s.TryGetValue(key, out var v) ? v : null;

        private static Dictionary<string, Dictionary<string, string>> ParseIni(IEnumerable<string> lines)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> current = null;
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';') continue;
                if (line[0] == '[' && line.EndsWith("]"))
                {
                    string name = line.Substring(1, line.Length - 2).Trim();
                    if (!result.TryGetValue(name, out current))
                        result[name] = current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    continue;
                }
                int eq = line.IndexOf('=');
                if (current == null || eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                if (!current.ContainsKey(key)) current[key] = line.Substring(eq + 1).Trim();
            }
            return result;
        }
    }
}
