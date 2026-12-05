using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClassicControlPanel.Models;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    /// <summary>
    /// Notification area icon behaviours ("Show icon and notifications" / "Hide icon and notifications" /
    /// "Only show notifications"), read and written through Explorer's own tray COM server, as the
    /// Windows 7 page does. Windows 7 and Windows 8–10 expose different ITrayNotify interfaces. Windows 11
    /// keeps the per-icon choice in HKCU\Control Panel\NotifyIconSettings (shown / hidden only), which is
    /// used when present. If neither works the page shows a message instead of a list.
    /// </summary>
    public static class TrayNotifyService
    {
        public const string ShowAlways = "2", HideAlways = "1", NotificationsOnly = "0";
        private const string Win11Key = @"Control Panel\NotifyIconSettings";

        private static readonly Guid ClsidTrayNotify = new Guid("25DEAD04-1EAC-4911-9E3A-AD0A4AB560FD");

        // Explorer's own icons (Windows 8–10 report them with explorer.exe and these GUIDs).
        private static readonly Dictionary<Guid, string> SystemIconNames = new Dictionary<Guid, string>
        {
            { new Guid("7820AE73-23E3-4229-82C1-E41CB67D5B9C"), "Volume" },
            { new Guid("7820AE74-23E3-4229-82C1-E41CB67D5B9C"), "Network" },
            { new Guid("7820AE75-23E3-4229-82C1-E41CB67D5B9C"), "Power" },
            { new Guid("7820AE76-23E3-4229-82C1-E41CB67D5B9C"), "Action Center" },
            { new Guid("7820AE77-23E3-4229-82C1-E41CB67D5B9C"), "Windows Explorer" },
            { new Guid("7820AE78-23E3-4229-82C1-E41CB67D5B9C"), "Location" }
        };

        private static List<OptionDefinition> ComChoices => new List<OptionDefinition>
        {
            new OptionDefinition { Label = "Show icon and notifications", Value = ShowAlways },
            new OptionDefinition { Label = "Hide icon and notifications", Value = HideAlways },
            new OptionDefinition { Label = "Only show notifications", Value = NotificationsOnly }
        };

        private static List<OptionDefinition> Win11Choices => new List<OptionDefinition>
        {
            new OptionDefinition { Label = "Show icon and notifications", Value = "1" },
            new OptionDefinition { Label = "Hide icon (show notifications)", Value = "0" }
        };

        /// <summary>
        /// Whether per-icon behaviours can be changed from here. Windows 10's tray server reports the icons but rejects
        /// SetPreference from other programs (ERROR_NOT_FOUND, verified on 22H2 build 19045), and Windows 11 before
        /// NotifyIconSettings has no supported store, so on those the list is shown read-only.
        /// </summary>
        public static bool CanChangeBehaviors =>
            UseWin11Registry || (!CapabilityProbe.IsWindows10OrLater && (CapabilityProbe.IsWindows7 || CapabilityProbe.IsWindows8OrLater));

        private static bool UseWin11Registry
        {
            get
            {
                if (!CapabilityProbe.IsWindows11) return false;
                using (var key = Registry.CurrentUser.OpenSubKey(Win11Key)) return key != null && key.SubKeyCount > 0;
            }
        }

        // =====================================================================================
        //  Read
        // =====================================================================================

        public static ProviderTable GetIcons()
        {
            if (UseWin11Registry) return ReadWin11();

            List<TrayItem> items;
            try { items = Enumerate(); }
            catch (Exception ex)
            {
                return new ProviderTable { Message = "Windows did not report the notification area icons (" + ex.Message + ")." };
            }

            var table = new ProviderTable { Columns = { new ProviderColumn("Icons"), new ProviderColumn("Behaviors") } };
            if (!CanChangeBehaviors)
            {
                table.IsReadOnly = true;
                table.Message = "This version of Windows doesn't let other programs change the behavior of individual icons. " +
                                "To show an icon on the taskbar, drag it from the hidden icons onto the taskbar, or turn on " +
                                "\"Always show all icons and notifications on the taskbar\" below.";
            }
            foreach (var item in items)
            {
                table.Rows.Add(new ProviderRow
                {
                    Key = item.Key,
                    Cells = new[] { item.DisplayName },
                    Detail = item.Tip,
                    Image = item.Image,
                    Value = item.Preference.ToString(CultureInfo.InvariantCulture),
                    // Windows 7 "Restore default icon behaviors": system icons shown, everything else notifications only.
                    DefaultValue = item.IsSystem ? ShowAlways : NotificationsOnly,
                    Choices = ComChoices
                });
            }
            if (table.Rows.Count == 0) table.Message = "No programs have placed icons in the notification area yet.";
            return table;
        }

        /// <summary>Applies new behaviours (row key → value). Returns the previous values for undo.</summary>
        public static Dictionary<string, string> SetBehaviors(IDictionary<string, string> values)
        {
            if (values == null || values.Count == 0) return new Dictionary<string, string>();
            if (UseWin11Registry) return WriteWin11(values);
            if (!CanChangeBehaviors) throw new NotSupportedException("This version of Windows doesn't let other programs change notification icon behaviors.");

            var old = new Dictionary<string, string>();
            RunSta(() =>
            {
                var session = TraySession.Open();
                try
                {
                    var items = session.Enumerate(false);
                    foreach (var pair in values)
                    {
                        foreach (var item in items.Where(i => i.Key == pair.Key))
                        {
                            if (!old.ContainsKey(pair.Key)) old[pair.Key] = item.Preference.ToString(CultureInfo.InvariantCulture);
                            session.SetPreference(item, uint.Parse(pair.Value, CultureInfo.InvariantCulture));
                        }
                    }
                }
                finally { session.Dispose(); }
                return 0;
            });
            return old;
        }

        private static List<TrayItem> Enumerate() => RunSta(() =>
        {
            var session = TraySession.Open();
            try { return session.Enumerate(true); }
            finally { session.Dispose(); }
        });

        /// <summary>Runs on a dedicated STA thread: Explorer calls the INotificationCB callback back during RegisterCallback.</summary>
        private static T RunSta<T>(Func<T> work)
        {
            T result = default(T);
            Exception error = null;
            var thread = new Thread(() =>
            {
                try { result = work(); }
                catch (Exception ex) { error = ex; }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(TimeSpan.FromSeconds(20))) throw new TimeoutException("Explorer did not respond.");
            if (error != null) throw error;
            return result;
        }

        // =====================================================================================
        //  Windows 11 registry (NotifyIconSettings\<id>: ExecutablePath, InitialTooltip, IsPromoted, IconSnapshot)
        // =====================================================================================

        private static ProviderTable ReadWin11()
        {
            var table = new ProviderTable { Columns = { new ProviderColumn("Icons"), new ProviderColumn("Behaviors") } };
            using (var root = Registry.CurrentUser.OpenSubKey(Win11Key))
            {
                foreach (var name in root?.GetSubKeyNames() ?? new string[0])
                {
                    using (var key = root.OpenSubKey(name))
                    {
                        if (key == null) continue;
                        string exe = ResolvePath(key.GetValue("ExecutablePath") as string);
                        if (string.IsNullOrEmpty(exe)) continue;
                        bool promoted = Convert.ToInt32(key.GetValue("IsPromoted") ?? 0, CultureInfo.InvariantCulture) != 0;
                        table.Rows.Add(new ProviderRow
                        {
                            Key = name,
                            Cells = new[] { FriendlyName(exe) },
                            Detail = key.GetValue("InitialTooltip") as string,
                            Image = Png(key.GetValue("IconSnapshot") as byte[]),
                            Value = promoted ? "1" : "0",
                            DefaultValue = "0",
                            Choices = Win11Choices
                        });
                    }
                }
            }
            table.Rows = table.Rows.OrderBy(r => r.Cells[0], StringComparer.CurrentCultureIgnoreCase).ToList();
            if (table.Rows.Count == 0) table.Message = "No programs have placed icons in the notification area yet.";
            return table;
        }

        private static Dictionary<string, string> WriteWin11(IDictionary<string, string> values)
        {
            var old = new Dictionary<string, string>();
            foreach (var pair in values)
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Win11Key + "\\" + pair.Key, true))
                {
                    if (key == null) continue;
                    old[pair.Key] = Convert.ToInt32(key.GetValue("IsPromoted") ?? 0, CultureInfo.InvariantCulture) != 0 ? "1" : "0";
                    key.SetValue("IsPromoted", pair.Value == "1" ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            return old;
        }

        private static ImageSource Png(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = new MemoryStream(bytes);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch { return null; }
        }

        // =====================================================================================
        //  Names and paths
        // =====================================================================================

        /// <summary>Explorer stores paths as "{KNOWNFOLDERID}\rest"; expand them to real paths.</summary>
        internal static string ResolvePath(string path)
        {
            if (string.IsNullOrEmpty(path) || path[0] != '{') return path;
            int end = path.IndexOf('}');
            if (end < 0 || !Guid.TryParse(path.Substring(0, end + 1), out Guid id)) return path;
            string folder = Win32Interop.GetKnownFolderPath(id);
            return folder == null ? path : folder + path.Substring(end + 1);
        }

        internal static string FriendlyName(string exe)
        {
            try
            {
                if (File.Exists(exe))
                {
                    string description = FileVersionInfo.GetVersionInfo(exe).FileDescription;
                    if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
                }
            }
            catch { /* inaccessible package folders: fall back to the file name */ }
            return Path.GetFileNameWithoutExtension(exe ?? string.Empty);
        }

        // =====================================================================================
        //  COM (undocumented; layout as used by Chromium's StatusTrayStateChangerWin)
        // =====================================================================================

        [StructLayout(LayoutKind.Sequential)]
        internal struct NOTIFYITEM
        {
            public IntPtr exe_name;
            public IntPtr tip;
            public IntPtr icon;
            public IntPtr hwnd;
            public uint preference;
            public uint id;
            public Guid guid;
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D782CCBA-AFB0-43F1-94DB-FDA3779EACCB")]
        internal interface INotificationCB
        {
            [PreserveSig] int Notify(uint eventId, IntPtr item);
        }

        /// <summary>Windows 8, 8.1, 10 (and 11 before the new tray). SetPreference takes a NOTIFYITEM* (passed as a raw
        /// unmanaged copy: a by-ref managed struct crashed inside the proxy during testing on Windows 10).</summary>
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D133CE13-3537-48BA-93A7-AFCD5D2053B4")]
        internal interface ITrayNotify
        {
            [PreserveSig] int RegisterCallback(INotificationCB callback, out uint handle);
            [PreserveSig] int UnregisterCallback(ref uint handle);
            [PreserveSig] int SetPreference(IntPtr item);
            [PreserveSig] int EnableAutoTray(int enabled);
            [PreserveSig] int DoAction(int action);
        }

        /// <summary>Windows 7.</summary>
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("FB852B2C-6BAD-4605-9551-F15F87830935")]
        internal interface ITrayNotifyWin7
        {
            [PreserveSig] int RegisterCallback(INotificationCB callback);
            [PreserveSig] int SetPreference(IntPtr item);
            [PreserveSig] int EnableAutoTray(int enabled);
        }

        private sealed class TrayItem
        {
            public string Exe, RawTip, Tip, DisplayName, Key;
            public uint Preference, Id;
            public Guid Guid;
            public bool IsSystem;
            public ImageSource Image;
            public NOTIFYITEM Native;
        }

        [ComVisible(true)]
        private sealed class Collector : INotificationCB
        {
            public readonly List<TrayItem> Items = new List<TrayItem>();
            public bool WithImages;

            public int Notify(uint eventId, IntPtr pItem)
            {
                try
                {
                    if (pItem == IntPtr.Zero) return 0;
                    var n = (NOTIFYITEM)Marshal.PtrToStructure(pItem, typeof(NOTIFYITEM));
                    string exe = Marshal.PtrToStringUni(n.exe_name) ?? string.Empty;
                    string tip = Marshal.PtrToStringUni(n.tip) ?? string.Empty;
                    string full = ResolvePath(exe);
                    bool system = SystemIconNames.TryGetValue(n.guid, out string systemName);
                    var item = new TrayItem
                    {
                        Exe = exe,
                        RawTip = tip,
                        Tip = tip.Replace("\r", string.Empty).Replace("\n", "  "),
                        Preference = n.preference,
                        Id = n.id,
                        Guid = n.guid,
                        IsSystem = system,
                        DisplayName = system ? systemName : FriendlyName(full),
                        Key = exe + "|" + n.id.ToString(CultureInfo.InvariantCulture) + "|" + n.guid.ToString("D"),
                        // Keep only what SetPreference needs; the strings are re-marshalled on write.
                        Native = new NOTIFYITEM { icon = n.icon, hwnd = n.hwnd, id = n.id, guid = n.guid, preference = n.preference }
                    };
                    // A running icon (hwnd set) carries its live HICON. For past icons Explorer reports a cached handle that
                    // may already belong to another icon, so those use the program file's own icon instead.
                    if (WithImages)
                        item.Image = (n.hwnd != IntPtr.Zero && n.icon != IntPtr.Zero ? IconImage(n.icon, false) : null) ?? FileIcon(full);
                    Items.Add(item);
                }
                catch { /* skip an item we cannot read */ }
                return 0;
            }
        }

        private static ImageSource IconImage(IntPtr hIcon, bool destroy)
        {
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
                source.Freeze();
                return source;
            }
            catch { return null; }   // the owning program may have destroyed the icon meanwhile
            finally { if (destroy) Win32Interop.DestroyIconHandle(hIcon); }
        }

        private static ImageSource FileIcon(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            IntPtr hIcon = Win32Interop.ExtractIconHandle(path, 0, 16);
            return hIcon == IntPtr.Zero ? null : IconImage(hIcon, true);
        }

        private sealed class TraySession : IDisposable
        {
            private object _com;
            private ITrayNotify _win8;
            private ITrayNotifyWin7 _win7;

            public static TraySession Open()
            {
                var type = Type.GetTypeFromCLSID(ClsidTrayNotify, true);
                var session = new TraySession { _com = Activator.CreateInstance(type) };
                session._win8 = session._com as ITrayNotify;
                if (session._win8 == null) session._win7 = session._com as ITrayNotifyWin7;
                if (session._win8 == null && session._win7 == null)
                {
                    session.Dispose();
                    throw new NotSupportedException("this version of Windows uses a different notification area interface");
                }
                return session;
            }

            public List<TrayItem> Enumerate(bool withImages)
            {
                var collector = new Collector { WithImages = withImages };
                int hr;
                if (_win8 != null)
                {
                    hr = _win8.RegisterCallback(collector, out uint handle);
                    if (hr >= 0) _win8.UnregisterCallback(ref handle);
                }
                else
                {
                    // Windows 7 reports every item synchronously during registration; null unregisters.
                    hr = _win7.RegisterCallback(collector);
                    if (hr >= 0) _win7.RegisterCallback(null);
                }
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                return collector.Items;
            }

            public void SetPreference(TrayItem item, uint preference)
            {
                var native = item.Native;
                IntPtr exe = Marshal.StringToCoTaskMemUni(item.Exe);
                IntPtr tip = Marshal.StringToCoTaskMemUni(item.RawTip);
                IntPtr buffer = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(NOTIFYITEM)));
                try
                {
                    native.exe_name = exe;
                    native.tip = tip;
                    native.preference = preference;
                    Marshal.StructureToPtr(native, buffer, false);
                    int hr = _win8 != null ? _win8.SetPreference(buffer) : _win7.SetPreference(buffer);
                    if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(buffer);
                    Marshal.FreeCoTaskMem(exe);
                    Marshal.FreeCoTaskMem(tip);
                }
            }

            public void Dispose()
            {
                if (_com != null) Marshal.ReleaseComObject(_com);
                _com = null;
            }
        }
    }
}
