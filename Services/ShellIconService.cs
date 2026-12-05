using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    /// <summary>
    /// Resolves the genuine Windows icon for an applet or category, so the UI shows the same artwork
    /// as the Windows Control Panel of the OS it runs on (Windows 7 artwork on Windows 7).
    ///
    /// Lookup order for an item:
    ///   1. User override file:   &lt;app&gt;\Themes\Icons\&lt;itemId&gt;.png | .ico
    ///   2. Each catalog "icon_sources" entry, in order:
    ///        clsid:{GUID}         → HKCR\CLSID\{GUID}\DefaultIcon (read only; the item is never launched)
    ///        res:module,index     → module relative to System32 unless rooted; index &lt; 0 = resource id
    ///      For every module, a same-named file in &lt;app&gt;\Themes\IconModules\ is tried first. This lets
    ///      users supply resource modules from their own Windows 7 installation; nothing is bundled.
    ///   3. null → the caller draws its vector glyph.
    ///
    /// Modules with the Control Panel applet extension are never loaded, keeping the app free of any
    /// dependency on legacy applet files (CLAUDE.md §1); the catalog provides a fallback for them.
    /// </summary>
    public static class ShellIconService
    {
        private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Gate = new object();
        private const string LegacyAppletExtension = ".cpl";

        public static string OverrideIconsFolder => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Themes", "Icons");
        public static string OverrideModulesFolder => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Themes", "IconModules");

        /// <summary>Returns a frozen image for the item at <paramref name="pixelSize"/> device pixels, or null.</summary>
        public static ImageSource Get(string itemId, IEnumerable<string> sources, int pixelSize)
        {
            var list = sources?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? new List<string>();
            if (string.IsNullOrEmpty(itemId) && list.Count == 0) return null;
            pixelSize = Math.Max(16, Math.Min(256, pixelSize));

            string key = (itemId ?? "") + "|" + string.Join(";", list) + "|" + pixelSize.ToString(CultureInfo.InvariantCulture);
            lock (Gate)
            {
                if (Cache.TryGetValue(key, out var cached)) return cached;
            }

            ImageSource image = null;
            try
            {
                image = LoadOverride(itemId, pixelSize);
                foreach (var source in list)
                {
                    if (image != null) break;
                    image = LoadSource(source, pixelSize);
                }
            }
            catch (Exception)
            {
                image = null; // icons are cosmetic: never let a bad resource break a page
            }

            lock (Gate) Cache[key] = image;
            return image;
        }

        /// <summary>
        /// A bitmap resource of an OS module (e.g. the theme thumbnail parts in themeui.dll), read at runtime like the
        /// icons: nothing is bundled. Returns a frozen image or null. .cpl modules are never loaded.
        /// </summary>
        public static BitmapSource GetBitmap(string module, int id)
        {
            string path = Path.IsPathRooted(module) ? module : Path.Combine(Environment.SystemDirectory, module);
            string key = "bmp|" + path + "|" + id.ToString(CultureInfo.InvariantCulture);
            lock (Gate)
            {
                if (Cache.TryGetValue(key, out var cached)) return cached as BitmapSource;
            }

            BitmapSource image = null;
            try
            {
                if (!path.EndsWith(LegacyAppletExtension, StringComparison.OrdinalIgnoreCase) &&
                    Win32Interop.TryLoadBitmapResource(path, id, out int w, out int h, out byte[] bgra))
                {
                    // Bitmaps meant for AlphaBlend are premultiplied: no color channel exceeds its alpha.
                    bool premultiplied = true;
                    for (int i = 0; i < bgra.Length && premultiplied; i += 4)
                        premultiplied = bgra[i] <= bgra[i + 3] && bgra[i + 1] <= bgra[i + 3] && bgra[i + 2] <= bgra[i + 3];
                    image = BitmapSource.Create(w, h, 96, 96, premultiplied ? PixelFormats.Pbgra32 : PixelFormats.Bgra32, null, bgra, w * 4);
                    image.Freeze();
                }
            }
            catch (Exception)
            {
                image = null;
            }
            lock (Gate) Cache[key] = image;
            return image;
        }

        /// <summary>Splits "a;b;c" (as used in XAML attributes) into sources.</summary>
        public static IEnumerable<string> Split(string text) =>
            (text ?? string.Empty).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim());

        // ---------------------------------------------------------------------------------------

        private static ImageSource LoadOverride(string itemId, int pixelSize)
        {
            if (string.IsNullOrEmpty(itemId) || itemId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            string folder = OverrideIconsFolder;
            if (!Directory.Exists(folder)) return null;

            string png = Path.Combine(folder, itemId + ".png");
            if (File.Exists(png)) return LoadBitmapFile(png, pixelSize);
            string ico = Path.Combine(folder, itemId + ".ico");
            if (File.Exists(ico)) return LoadBitmapFile(ico, pixelSize);
            return null;
        }

        private static ImageSource LoadBitmapFile(string path, int pixelSize)
        {
            using (var stream = File.OpenRead(path))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                // .ico files carry several sizes: take the smallest frame that is at least the requested size.
                var frame = decoder.Frames
                    .OrderBy(f => f.PixelWidth >= pixelSize ? f.PixelWidth : int.MaxValue - (pixelSize - f.PixelWidth))
                    .ThenByDescending(f => f.Format.BitsPerPixel)
                    .First();
                frame.Freeze();
                return frame;
            }
        }

        private static ImageSource LoadSource(string source, int pixelSize)
        {
            if (source.StartsWith("clsid:", StringComparison.OrdinalIgnoreCase))
            {
                string location = ReadClsidDefaultIcon(source.Substring(6).Trim());
                return location == null ? null : LoadModuleIcon(location, pixelSize);
            }
            if (source.StartsWith("res:", StringComparison.OrdinalIgnoreCase))
                return LoadModuleIcon(source.Substring(4).Trim(), pixelSize);
            return null;
        }

        private static string ReadClsidDefaultIcon(string clsid)
        {
            if (!Guid.TryParse(clsid, out var guid)) return null;
            string path = @"CLSID\" + guid.ToString("B") + @"\DefaultIcon";
            return RegistryService.ReadString(RegistryHive.ClassesRoot, path, "", RegistryService.NativeView);
        }

        /// <summary>Loads "module,index" (DefaultIcon syntax).</summary>
        private static ImageSource LoadModuleIcon(string location, int pixelSize)
        {
            if (!TryParseLocation(location, out string module, out int index)) return null;
            if (module.EndsWith(LegacyAppletExtension, StringComparison.OrdinalIgnoreCase)) return null;

            foreach (var candidate in CandidateModules(module))
            {
                var image = Extract(candidate, index, pixelSize);
                if (image != null) return image;
            }
            return null;
        }

        private static IEnumerable<string> CandidateModules(string module)
        {
            string name = Path.GetFileName(module);
            string userCopy = Path.Combine(OverrideModulesFolder, name);
            if (File.Exists(userCopy)) yield return userCopy;
            yield return module;
        }

        private static bool TryParseLocation(string location, out string module, out int index)
        {
            module = null;
            index = 0;
            if (string.IsNullOrWhiteSpace(location)) return false;
            string s = location.Trim().TrimStart('@');

            int comma = s.LastIndexOf(',');
            if (comma > 0 && int.TryParse(s.Substring(comma + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                index = parsed;
                s = s.Substring(0, comma);
            }
            s = Environment.ExpandEnvironmentVariables(s.Trim().Trim('"'));
            if (s.Length == 0) return false;
            module = Path.IsPathRooted(s) ? s : Path.Combine(Environment.SystemDirectory, s);
            return true;
        }

        private static bool IsBlank(BitmapSource source)
        {
            var bgra = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = bgra.PixelWidth * 4;
            var pixels = new byte[stride * bgra.PixelHeight];
            bgra.CopyPixels(pixels, stride, 0);
            for (int i = 3; i < pixels.Length; i += 4)
                if (pixels[i] != 0) return false;
            return true;
        }

        private static ImageSource Extract(string module, int index, int pixelSize)
        {
            if (!File.Exists(module) && !File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemResources", Path.GetFileName(module) + ".mun")))
                return null;

            IntPtr hIcon = Win32Interop.ExtractIconHandle(module, index, pixelSize);
            if (hIcon == IntPtr.Zero) return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                // Stale registrations (e.g. HomeGroup on Windows 10 1803+) can yield a fully transparent
                // icon; treat that as "not found" so the next source is tried.
                if (IsBlank(source)) return null;
                source.Freeze();
                return source;
            }
            finally
            {
                Win32Interop.DestroyIconHandle(hIcon);
            }
        }
    }
}
