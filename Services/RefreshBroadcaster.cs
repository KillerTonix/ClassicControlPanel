using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    /// <summary>
    /// Pairs registry writes with the live OS notification they need so changes apply without
    /// restarting explorer.exe. Mechanisms come from catalog "refresh_mechanism" (semicolon separated):
    ///   WM_SETTINGCHANGE[:area]  WM_FONTCHANGE  SHChangeNotify  WinINet  Wallpaper  SPIF_SENDCHANGE
    ///   LogoffRequired  RebootRequired  None
    /// Must be called off the UI thread: broadcasts can wait on hung top-level windows.
    /// </summary>
    public static class RefreshBroadcaster
    {
        public static IEnumerable<string> Split(string mechanisms) =>
            (mechanisms ?? string.Empty)
                .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(m => m.Trim())
                .Where(m => m.Length > 0);

        public static void Apply(IEnumerable<string> mechanisms, ICollection<string> notices)
        {
            foreach (var mechanism in mechanisms.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try { ApplyOne(mechanism, notices); }
                catch (Exception ex) { notices?.Add("Could not notify Windows (" + mechanism + "): " + ex.Message); }
            }
        }

        private static void ApplyOne(string mechanism, ICollection<string> notices)
        {
            if (mechanism.StartsWith("WM_SETTINGCHANGE", StringComparison.OrdinalIgnoreCase))
            {
                int colon = mechanism.IndexOf(':');
                Win32Interop.BroadcastSettingChange(colon > 0 ? mechanism.Substring(colon + 1) : null);
                return;
            }

            switch (mechanism)
            {
                case "WM_FONTCHANGE":
                    Win32Interop.BroadcastFontChange();
                    break;
                case "SHChangeNotify":
                    Win32Interop.NotifyAssociationsChanged();
                    break;
                case "WinINet":
                    Win32Interop.NotifyWinInetSettingsChanged();
                    Win32Interop.BroadcastSettingChange("Internet Settings");
                    break;
                case "Wallpaper":
                    // Re-applying the current wallpaper picks up WallpaperStyle / TileWallpaper changes live.
                    var path = RegistryService.ReadString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "Wallpaper",
                        RegistryService.NativeView);
                    Win32Interop.SetWallpaper(Environment.ExpandEnvironmentVariables(path ?? string.Empty));
                    break;
                case "LogoffRequired":
                    notices?.Add("You must sign out of Windows and sign in again for some changes to take effect.");
                    break;
                case "RebootRequired":
                    notices?.Add("You must restart your computer for some changes to take effect.");
                    break;
                case "SPIF_SENDCHANGE":
                case "None":
                default:
                    // SystemParametersInfo already broadcast with SPIF_SENDCHANGE.
                    break;
            }
        }
    }
}
