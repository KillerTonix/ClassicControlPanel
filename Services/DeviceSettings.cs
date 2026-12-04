using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ClassicControlPanel.Models;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    // =========================================================================================
    //  Mouse
    // =========================================================================================

    public sealed class MouseState
    {
        public bool SwapButtons;
        public int DoubleClickTime;
        public bool ClickLock;
        public int PointerSpeed;
        public bool EnhancePrecision;
        public bool SnapToDefault;
        public int Trails;
        public bool HideWhileTyping;
        public bool ShowLocationOnCtrl;
        public bool PointerShadow;
        public int WheelLines;
        public int WheelChars;

        public MouseState Clone() => (MouseState)MemberwiseClone();
    }

    public static class MouseSettings
    {
        private const int SPI_GETMOUSESPEED = 0x70, SPI_SETMOUSESPEED = 0x71;
        private const int SPI_GETMOUSECLICKLOCK = 0x101E, SPI_SETMOUSECLICKLOCK = 0x101F;
        private const int SPI_GETSNAPTODEFBUTTON = 0x5F, SPI_SETSNAPTODEFBUTTON = 0x60;
        private const int SPI_GETMOUSETRAILS = 0x5E, SPI_SETMOUSETRAILS = 0x5D;
        private const int SPI_GETMOUSEVANISH = 0x1020, SPI_SETMOUSEVANISH = 0x1021;
        private const int SPI_GETMOUSESONAR = 0x101C, SPI_SETMOUSESONAR = 0x101D;
        private const int SPI_GETCURSORSHADOW = 0x101A, SPI_SETCURSORSHADOW = 0x101B;
        private const int SPI_GETWHEELSCROLLLINES = 0x68, SPI_SETWHEELSCROLLLINES = 0x69;
        private const int SPI_GETWHEELSCROLLCHARS = 0x6C, SPI_SETWHEELSCROLLCHARS = 0x6D;

        public static MouseState Read() => new MouseState
        {
            SwapButtons = Win32Interop.GetMouseButtonsSwapped(),
            DoubleClickTime = Win32Interop.GetDoubleClickTime(),
            ClickLock = Safe(() => Win32Interop.SpiGetInt(SPI_GETMOUSECLICKLOCK)) != 0,
            PointerSpeed = Safe(() => Win32Interop.SpiGetInt(SPI_GETMOUSESPEED), 10),
            EnhancePrecision = Win32Interop.GetEnhancePointerPrecision(),
            SnapToDefault = Safe(() => Win32Interop.SpiGetInt(SPI_GETSNAPTODEFBUTTON)) != 0,
            Trails = Safe(() => Win32Interop.SpiGetInt(SPI_GETMOUSETRAILS)),
            HideWhileTyping = Safe(() => Win32Interop.SpiGetInt(SPI_GETMOUSEVANISH)) != 0,
            ShowLocationOnCtrl = Safe(() => Win32Interop.SpiGetInt(SPI_GETMOUSESONAR)) != 0,
            PointerShadow = Safe(() => Win32Interop.SpiGetInt(SPI_GETCURSORSHADOW)) != 0,
            WheelLines = Safe(() => Win32Interop.SpiGetInt(SPI_GETWHEELSCROLLLINES), 3),
            WheelChars = Safe(() => Win32Interop.SpiGetInt(SPI_GETWHEELSCROLLCHARS), 3)
        };

        /// <summary>Writes only the values that differ from <paramref name="original"/>; rolls back on failure.</summary>
        public static void Write(MouseState original, MouseState target)
        {
            var undo = new List<Action>();
            try
            {
                void Step(bool changed, Action apply, Action revert)
                {
                    if (!changed) return;
                    apply();
                    undo.Add(revert);
                }

                Step(original.SwapButtons != target.SwapButtons,
                    () => Win32Interop.SetMouseButtonsSwapped(target.SwapButtons), () => Win32Interop.SetMouseButtonsSwapped(original.SwapButtons));
                Step(original.DoubleClickTime != target.DoubleClickTime,
                    () => Win32Interop.SetDoubleClickTime(target.DoubleClickTime), () => Win32Interop.SetDoubleClickTime(original.DoubleClickTime));
                Step(original.ClickLock != target.ClickLock,
                    () => Win32Interop.SpiSetInt(SPI_SETMOUSECLICKLOCK, target.ClickLock ? 1 : 0, "pv"), () => Win32Interop.SpiSetInt(SPI_SETMOUSECLICKLOCK, original.ClickLock ? 1 : 0, "pv"));
                Step(original.PointerSpeed != target.PointerSpeed,
                    () => Win32Interop.SpiSetInt(SPI_SETMOUSESPEED, target.PointerSpeed, "pv"), () => Win32Interop.SpiSetInt(SPI_SETMOUSESPEED, original.PointerSpeed, "pv"));
                Step(original.EnhancePrecision != target.EnhancePrecision,
                    () => Win32Interop.SetEnhancePointerPrecision(target.EnhancePrecision), () => Win32Interop.SetEnhancePointerPrecision(original.EnhancePrecision));
                Step(original.SnapToDefault != target.SnapToDefault,
                    () => Win32Interop.SpiSetInt(SPI_SETSNAPTODEFBUTTON, target.SnapToDefault ? 1 : 0, "ui"), () => Win32Interop.SpiSetInt(SPI_SETSNAPTODEFBUTTON, original.SnapToDefault ? 1 : 0, "ui"));
                Step(original.Trails != target.Trails,
                    () => Win32Interop.SpiSetInt(SPI_SETMOUSETRAILS, target.Trails, "ui"), () => Win32Interop.SpiSetInt(SPI_SETMOUSETRAILS, original.Trails, "ui"));
                Step(original.HideWhileTyping != target.HideWhileTyping,
                    () => Win32Interop.SpiSetInt(SPI_SETMOUSEVANISH, target.HideWhileTyping ? 1 : 0, "pv"), () => Win32Interop.SpiSetInt(SPI_SETMOUSEVANISH, original.HideWhileTyping ? 1 : 0, "pv"));
                Step(original.ShowLocationOnCtrl != target.ShowLocationOnCtrl,
                    () => Win32Interop.SpiSetInt(SPI_SETMOUSESONAR, target.ShowLocationOnCtrl ? 1 : 0, "pv"), () => Win32Interop.SpiSetInt(SPI_SETMOUSESONAR, original.ShowLocationOnCtrl ? 1 : 0, "pv"));
                Step(original.PointerShadow != target.PointerShadow,
                    () => Win32Interop.SpiSetInt(SPI_SETCURSORSHADOW, target.PointerShadow ? 1 : 0, "pv"), () => Win32Interop.SpiSetInt(SPI_SETCURSORSHADOW, original.PointerShadow ? 1 : 0, "pv"));
                Step(original.WheelLines != target.WheelLines,
                    () => Win32Interop.SpiSetInt(SPI_SETWHEELSCROLLLINES, target.WheelLines, "ui"), () => Win32Interop.SpiSetInt(SPI_SETWHEELSCROLLLINES, original.WheelLines, "ui"));
                Step(original.WheelChars != target.WheelChars,
                    () => Win32Interop.SpiSetInt(SPI_SETWHEELSCROLLCHARS, target.WheelChars, "ui"), () => Win32Interop.SpiSetInt(SPI_SETWHEELSCROLLCHARS, original.WheelChars, "ui"));
            }
            catch
            {
                for (int i = undo.Count - 1; i >= 0; i--) { try { undo[i](); } catch { } }
                throw;
            }
        }

        private static int Safe(Func<int> f, int fallback = 0)
        {
            try { return f(); } catch { return fallback; }
        }
    }

    // =========================================================================================
    //  Sound schemes
    // =========================================================================================

    public sealed class SoundScheme
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public override string ToString() => Name;
    }

    public sealed class SoundEvent
    {
        public string App { get; set; }
        public string AppLabel { get; set; }
        public string Event { get; set; }
        public string Label { get; set; }
        public string Path { get; set; }
    }

    public static class SoundSchemeService
    {
        private const string SchemesKey = @"AppEvents\Schemes";
        private const string AppsKey = @"AppEvents\Schemes\Apps";
        private const string LabelsKey = @"AppEvents\EventLabels";

        public static string GetCurrentScheme() =>
            RegistryService.ReadString(RegistryHive.CurrentUser, SchemesKey, "", RegistryService.NativeView) ?? ".Default";

        public static List<SoundScheme> GetSchemes()
        {
            var list = new List<SoundScheme>();
            foreach (var key in RegistryService.GetSubKeyNames(RegistryHive.CurrentUser, SchemesKey + @"\Names", RegistryService.NativeView))
            {
                string raw = RegistryService.ReadString(RegistryHive.CurrentUser, SchemesKey + @"\Names\" + key, "", RegistryService.NativeView);
                string name = Win32Interop.LoadIndirectString(raw);
                if (string.IsNullOrEmpty(name)) name = key == ".None" ? "No Sounds" : key == ".Default" ? "Windows Default" : key;
                list.Add(new SoundScheme { Key = key, Name = name });
            }
            if (list.All(s => s.Key != ".Default")) list.Insert(0, new SoundScheme { Key = ".Default", Name = "Windows Default" });
            return list.OrderBy(s => s.Key == ".None" ? 0 : 1).ThenBy(s => s.Name).ToList();
        }

        /// <summary>Lists program events with their sound file for the given scheme (".Current" = active values).</summary>
        public static List<SoundEvent> GetEvents(string scheme)
        {
            var list = new List<SoundEvent>();
            foreach (var app in RegistryService.GetSubKeyNames(RegistryHive.CurrentUser, AppsKey, RegistryService.NativeView))
            {
                string appLabel = Label(AppsKey + "\\" + app) ?? app;
                if (app == ".Default") appLabel = "Windows";
                foreach (var ev in RegistryService.GetSubKeyNames(RegistryHive.CurrentUser, AppsKey + "\\" + app, RegistryService.NativeView))
                {
                    string label = Label(LabelsKey + "\\" + ev);
                    if (string.IsNullOrEmpty(label)) continue;
                    string path = RegistryService.ReadString(RegistryHive.CurrentUser, AppsKey + "\\" + app + "\\" + ev + "\\" + scheme, "", RegistryService.NativeView) ?? string.Empty;
                    list.Add(new SoundEvent { App = app, AppLabel = appLabel, Event = ev, Label = label, Path = path });
                }
            }
            return list.OrderBy(e => e.App == ".Default" ? 0 : 1).ThenBy(e => e.AppLabel).ThenBy(e => e.Label).ToList();
        }

        private static string Label(string key)
        {
            string disp = RegistryService.ReadString(RegistryHive.CurrentUser, key, "DispFileName", RegistryService.NativeView);
            if (!string.IsNullOrEmpty(disp))
            {
                string resolved = Win32Interop.LoadIndirectString(disp);
                if (!string.IsNullOrEmpty(resolved) && resolved != disp) return resolved;
            }
            return RegistryService.ReadString(RegistryHive.CurrentUser, key, "", RegistryService.NativeView);
        }

        /// <summary>Writes .Current for every event and selects the scheme; rolls back on failure.</summary>
        public static void Apply(string schemeKey, IEnumerable<SoundEvent> events)
        {
            var journal = new List<RegistrySnapshot>();
            try
            {
                foreach (var e in events)
                {
                    journal.Add(RegistryService.Write(RegistryHive.CurrentUser, AppsKey + "\\" + e.App + "\\" + e.Event + @"\.Current", "",
                        e.Path ?? string.Empty, RegistryValueKind.ExpandString, RegistryService.NativeView));
                }
                journal.Add(RegistryService.Write(RegistryHive.CurrentUser, SchemesKey, "", schemeKey, RegistryValueKind.String, RegistryService.NativeView));
            }
            catch
            {
                RegistryService.Rollback(journal);
                throw;
            }
        }

        public static int GetDuckingPreference()
        {
            string v = RegistryService.ReadString(RegistryHive.CurrentUser, @"Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", RegistryService.NativeView);
            return ValueComparer.TryParseNumber(v, out long n) ? (int)n : 1;
        }

        public static void SetDuckingPreference(int value) =>
            RegistryService.Write(RegistryHive.CurrentUser, @"Software\Microsoft\Multimedia\Audio", "UserDuckingPreference",
                value.ToString(CultureInfo.InvariantCulture), RegistryValueKind.DWord, RegistryService.NativeView);
    }

    // =========================================================================================
    //  Date and time
    // =========================================================================================

    public sealed class AdditionalClock
    {
        public bool Enabled { get; set; }
        public string DisplayName { get; set; }
        public string TimeZoneId { get; set; }
    }

    public static class TimeService
    {
        private const string W32TimeParameters = @"SYSTEM\CurrentControlSet\Services\W32Time\Parameters";
        private const string TimeZoneInformation = @"SYSTEM\CurrentControlSet\Control\TimeZoneInformation";

        public static bool IsAutomaticDstDisabled()
        {
            string v = RegistryService.ReadString(RegistryHive.LocalMachine, TimeZoneInformation, "DynamicDaylightTimeDisabled", RegistryService.NativeView);
            return v == "1";
        }

        /// <summary>Changes the time zone with tzutil.exe (SeTimeZonePrivilege is held by standard users).</summary>
        public static void SetTimeZone(string id, bool disableDst)
        {
            if (string.IsNullOrEmpty(id) || id.IndexOf('"') >= 0) throw new ArgumentException("Invalid time zone.");
            int code = SystemTools.Run("tzutil.exe", "/s \"" + id + (disableDst ? "_dstoff" : string.Empty) + "\"", false);
            if (code != 0) throw new InvalidOperationException("tzutil.exe could not change the time zone (code " + code + ").");
            TimeZoneInfo.ClearCachedData();
        }

        public static string GetNtpServer()
        {
            string raw = RegistryService.ReadString(RegistryHive.LocalMachine, W32TimeParameters, "NtpServer", RegistryService.NativeView) ?? "time.windows.com,0x9";
            string first = raw.Split(' ').FirstOrDefault() ?? raw;
            int comma = first.IndexOf(',');
            return comma > 0 ? first.Substring(0, comma) : first;
        }

        public static bool IsNtpEnabled()
        {
            string type = RegistryService.ReadString(RegistryHive.LocalMachine, W32TimeParameters, "Type", RegistryService.NativeView) ?? "NTP";
            return !type.Equals("NoSync", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsValidServer(string server) =>
            !string.IsNullOrWhiteSpace(server) && Regex.IsMatch(server, @"^[A-Za-z0-9][A-Za-z0-9.\-:]{0,252}$");

        public static List<ElevatedOperation> BuildNtpOperations(string server, bool enabled)
        {
            if (enabled && !IsValidServer(server)) throw new ArgumentException("The server name is not valid.");
            var ops = new List<ElevatedOperation>
            {
                new ElevatedOperation { Kind = "reg_set", Hive = "HKLM", Path = W32TimeParameters, Name = "Type", ValueKind = "String", Value = enabled ? "NTP" : "NoSync" }
            };
            if (enabled)
            {
                ops.Add(new ElevatedOperation { Kind = "reg_set", Hive = "HKLM", Path = W32TimeParameters, Name = "NtpServer", ValueKind = "String", Value = server + ",0x9" });
                ops.Add(new ElevatedOperation { Kind = "run", Exe = "w32tm.exe", Args = "/config /manualpeerlist:\"" + server + ",0x9\" /syncfromflags:manual /update", IgnoreExitCode = true });
            }
            else
            {
                ops.Add(new ElevatedOperation { Kind = "run", Exe = "w32tm.exe", Args = "/config /syncfromflags:NO /update", IgnoreExitCode = true });
            }
            return ops;
        }

        public static ElevatedOperation BuildSetTimeOperation(DateTime local) =>
            new ElevatedOperation { Kind = "set_time", Value = DateTime.SpecifyKind(local, DateTimeKind.Unspecified).ToString("o", CultureInfo.InvariantCulture) };

        public static AdditionalClock ReadClock(int index)
        {
            string key = @"Control Panel\TimeDate\AdditionalClocks\" + index;
            return new AdditionalClock
            {
                Enabled = RegistryService.ReadString(RegistryHive.CurrentUser, key, "Enable", RegistryService.NativeView) == "1",
                DisplayName = RegistryService.ReadString(RegistryHive.CurrentUser, key, "DisplayName", RegistryService.NativeView) ?? "Clock " + index,
                TimeZoneId = RegistryService.ReadString(RegistryHive.CurrentUser, key, "TzRegKeyName", RegistryService.NativeView) ?? TimeZoneInfo.Local.Id
            };
        }

        public static void WriteClock(int index, AdditionalClock clock)
        {
            string key = @"Control Panel\TimeDate\AdditionalClocks\" + index;
            var view = RegistryService.NativeView;
            RegistryService.Write(RegistryHive.CurrentUser, key, "Enable", clock.Enabled ? "1" : "0", RegistryValueKind.DWord, view);
            RegistryService.Write(RegistryHive.CurrentUser, key, "DisplayName", clock.DisplayName ?? string.Empty, RegistryValueKind.String, view);
            RegistryService.Write(RegistryHive.CurrentUser, key, "TzRegKeyName", clock.TimeZoneId ?? string.Empty, RegistryValueKind.String, view);
        }

        /// <summary>Win7-style sentence describing the next daylight saving transition.</summary>
        public static string DescribeDst(TimeZoneInfo zone, DateTime now, bool dstEnabled)
        {
            if (!zone.SupportsDaylightSavingTime) return "This time zone does not observe Daylight Saving Time.";
            if (!dstEnabled) return "Automatic adjustment for Daylight Saving Time is turned off.";

            DateTime? best = null;
            bool begins = false;
            foreach (int year in new[] { now.Year, now.Year + 1 })
            {
                foreach (var rule in zone.GetAdjustmentRules())
                {
                    if (rule.DateStart.Year > year || rule.DateEnd.Year < year) continue;
                    var start = TransitionDate(rule.DaylightTransitionStart, year);
                    var end = TransitionDate(rule.DaylightTransitionEnd, year);
                    if (start > now && (best == null || start < best)) { best = start; begins = true; }
                    if (end > now && (best == null || end < best)) { best = end; begins = false; }
                }
                if (best != null) break;
            }
            if (best == null) return "No upcoming Daylight Saving Time change was found.";
            var b = best.Value;
            return string.Format(CultureInfo.CurrentCulture,
                "Daylight Saving Time {0} on {1:D} at {1:t}. The clock is set to go {2} 1 hour at that time.",
                begins ? "begins" : "ends", b, begins ? "forward" : "back");
        }

        private static DateTime TransitionDate(TimeZoneInfo.TransitionTime t, int year)
        {
            DateTime date;
            if (t.IsFixedDateRule)
            {
                date = new DateTime(year, t.Month, Math.Min(t.Day, DateTime.DaysInMonth(year, t.Month)));
            }
            else
            {
                var first = new DateTime(year, t.Month, 1);
                int delta = ((int)t.DayOfWeek - (int)first.DayOfWeek + 7) % 7;
                date = first.AddDays(delta + (t.Week - 1) * 7);
                while (date.Month != t.Month) date = date.AddDays(-7);
            }
            return date + t.TimeOfDay.TimeOfDay;
        }
    }
}
