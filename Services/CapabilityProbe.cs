using System;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    /// <summary>
    /// Detects OS version/edition and hardware/power capabilities once per process.
    /// Settings use capability expressions such as "Win10", "!Win11", "Battery", "Pro", "Build17134".
    /// </summary>
    public static class CapabilityProbe
    {
        private static readonly Lazy<Snapshot> _snapshot = new Lazy<Snapshot>(Probe);

        private sealed class Snapshot
        {
            public int Major, Minor, Build;
            public string CsdVersion, ProductName, EditionId, DisplayVersion;
            public bool S3, S4, S0ix, Lid, Battery, Mobile, Ucpd, IsServer, Elevated;
        }

        public static int Major => _snapshot.Value.Major;
        public static int Minor => _snapshot.Value.Minor;
        public static int Build => _snapshot.Value.Build;

        public static bool IsWindows7 => Major == 6 && Minor == 1;
        public static bool IsWindows8OrLater => Major > 6 || (Major == 6 && Minor >= 2);
        public static bool IsWindows10OrLater => Major >= 10;
        public static bool IsWindows11 => Major >= 10 && Build >= 22000;

        public static bool Is64BitOperatingSystem => Environment.Is64BitOperatingSystem;
        public static bool SupportsS3 => _snapshot.Value.S3;
        public static bool SupportsHibernate => _snapshot.Value.S4;
        /// <summary>Modern Standby (S0 low-power idle / AoAc).</summary>
        public static bool SupportsModernStandby => _snapshot.Value.S0ix;
        public static bool HasLid => _snapshot.Value.Lid;
        public static bool HasBattery => _snapshot.Value.Battery;
        /// <summary>Laptop or tablet: power platform role Mobile/Slate (a desktop on a UPS also has a "battery").</summary>
        public static bool IsMobilePC => _snapshot.Value.Mobile;

        /// <summary>
        /// The edition can switch the display language. Windows 7: Ultimate and Enterprise only (Windows 7
        /// shows "Change display language" only there). Windows 8 and later: every edition except
        /// "Single Language" and "Country Specific".
        /// </summary>
        public static bool SupportsMultipleDisplayLanguages =>
            IsWindows7
                ? EditionId.StartsWith("Ultimate", StringComparison.OrdinalIgnoreCase) ||
                  EditionId.StartsWith("Enterprise", StringComparison.OrdinalIgnoreCase)
                : EditionId.IndexOf("SingleLanguage", StringComparison.OrdinalIgnoreCase) < 0 &&
                  EditionId.IndexOf("CountrySpecific", StringComparison.OrdinalIgnoreCase) < 0;
        /// <summary>User Choice Protection Driver present and enabled (Windows 10/11, 2024+).</summary>
        public static bool IsUcpdActive => _snapshot.Value.Ucpd;
        public static bool IsServer => _snapshot.Value.IsServer;
        public static bool IsElevated => _snapshot.Value.Elevated;

        public static string EditionId => _snapshot.Value.EditionId ?? string.Empty;
        public static bool IsHomeEdition =>
            EditionId.StartsWith("Core", StringComparison.OrdinalIgnoreCase) ||
            EditionId.StartsWith("Home", StringComparison.OrdinalIgnoreCase) ||
            EditionId.StartsWith("Starter", StringComparison.OrdinalIgnoreCase);

        public static string ProductName
        {
            get
            {
                var name = _snapshot.Value.ProductName ?? "Windows";
                // Windows 11 still reports "Windows 10" in ProductName.
                if (IsWindows11 && name.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
                    name = "Windows 11" + name.Substring("Windows 10".Length);
                return name;
            }
        }

        public static string VersionLabel
        {
            get
            {
                var s = _snapshot.Value;
                if (!string.IsNullOrEmpty(s.CsdVersion)) return s.CsdVersion;
                if (!string.IsNullOrEmpty(s.DisplayVersion)) return "Version " + s.DisplayVersion;
                return string.Empty;
            }
        }

        public static string VersionString => $"{Major}.{Minor}.{Build}";

        /// <summary>
        /// Evaluates a comma separated capability expression; every token must hold.
        /// Prefix a token with '!' to negate it. Returns the first failing token in <paramref name="failed"/>.
        /// </summary>
        public static bool Check(string expression, out string failed)
        {
            failed = null;
            if (string.IsNullOrWhiteSpace(expression)) return true;
            foreach (var raw in expression.Split(','))
            {
                var token = raw.Trim();
                if (token.Length == 0) continue;
                bool negate = token.StartsWith("!");
                if (negate) token = token.Substring(1);
                bool value = Evaluate(token);
                if (negate) value = !value;
                if (!value) { failed = raw.Trim(); return false; }
            }
            return true;
        }

        public static bool Check(string expression) => Check(expression, out _);

        public static string DescribeRequirement(string token)
        {
            if (string.IsNullOrEmpty(token)) return string.Empty;
            bool negate = token.StartsWith("!");
            string t = negate ? token.Substring(1) : token;
            string d;
            switch (t)
            {
                case "Win7": d = "Windows 7"; break;
                case "Win8": d = "Windows 8 or later"; break;
                case "Win10": d = "Windows 10 or later"; break;
                case "Win11": d = "Windows 11"; break;
                case "Battery": d = "a battery"; break;
                case "MobilePC": d = "a laptop or tablet"; break;
                case "MultiLanguage": d = "an edition that can change the display language"; break;
                case "Lid": d = "a lid switch"; break;
                case "S3": d = "S3 sleep"; break;
                case "S4": d = "hibernation"; break;
                case "S0ix": d = "Modern Standby"; break;
                case "Pro": d = "a Pro, Enterprise, Education or Ultimate edition"; break;
                case "SecurityCenter": d = "Windows Security Center (client editions)"; break;
                case "Elevated": d = "administrator rights"; break;
                case "TrayIconPrefs": d = "a version of Windows that lets programs change notification icon behaviors"; break;
                default:
                    d = t.StartsWith("Build", StringComparison.Ordinal) ? "Windows build " + t.Substring(5) + " or later" : t;
                    break;
            }
            return negate ? "not " + d : d;
        }

        private static bool Evaluate(string token)
        {
            switch (token)
            {
                case "Win7": return IsWindows7;
                case "Win8": return IsWindows8OrLater;
                case "Win10": return IsWindows10OrLater;
                case "Win11": return IsWindows11;
                case "Battery": return HasBattery;
                case "MobilePC": return IsMobilePC;
                case "MultiLanguage": return SupportsMultipleDisplayLanguages;
                case "Lid": return HasLid;
                case "S3": return SupportsS3;
                case "S4": return SupportsHibernate;
                case "S0ix": return SupportsModernStandby;
                case "Pro": return !IsHomeEdition;
                case "SecurityCenter": return !IsServer;
                case "Elevated": return IsElevated;
                case "UCPD": return IsUcpdActive;
                case "x64": return Is64BitOperatingSystem;
                case "TrayIconPrefs": return TrayNotifyService.CanChangeBehaviors;
            }
            if (token.StartsWith("Build", StringComparison.Ordinal) && int.TryParse(token.Substring(5), out int build))
                return Build >= build;
            return true;
        }

        /// <summary>Returns an informational note for a catalog win11_status value, or null.</summary>
        public static string Win11StatusNote(string status, out bool blocksWrites)
        {
            blocksWrites = false;
            switch (status)
            {
                case "Removed":
                    return IsWindows11 ? "Windows 11 ignores this setting; it is kept for older versions." : null;
                case "Deprecated":
                    return IsWindows10OrLater ? "Deprecated in this version of Windows; it may have no visible effect." : null;
                case "UCPD":
                    if (IsUcpdActive)
                    {
                        blocksWrites = true;
                        return "Protected by Windows (UCPD.sys). This setting can be viewed but not changed here.";
                    }
                    return null;
                case "PolicyHome":
                    return IsHomeEdition ? "Home editions may ignore this policy setting." : null;
                default:
                    return null;
            }
        }

        private static Snapshot Probe()
        {
            var s = new Snapshot();
            try
            {
                var v = Win32Interop.GetVersionInfo();
                s.Major = (int)v.dwMajorVersion;
                s.Minor = (int)v.dwMinorVersion;
                s.Build = (int)v.dwBuildNumber;
                s.CsdVersion = v.szCSDVersion;
                s.IsServer = v.wProductType != 1; // VER_NT_WORKSTATION
            }
            catch
            {
                var ov = Environment.OSVersion.Version;
                s.Major = ov.Major; s.Minor = ov.Minor; s.Build = ov.Build;
            }

            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryService.NativeView))
                using (var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    s.ProductName = key?.GetValue("ProductName") as string;
                    s.EditionId = key?.GetValue("EditionID") as string;
                    s.DisplayVersion = (key?.GetValue("DisplayVersion") ?? key?.GetValue("ReleaseId")) as string;
                }
            }
            catch { /* read-only probe; ignore */ }

            try
            {
                var caps = Win32Interop.GetPowerCapabilities();
                s.Lid = caps[2] != 0;
                s.S3 = caps[5] != 0;
                s.S4 = caps[6] != 0 && caps[8] != 0;
                s.S0ix = caps[20] != 0;
            }
            catch { }

            try { s.Battery = Win32Interop.HasBattery(); } catch { }
            try { s.Mobile = Win32Interop.IsMobilePlatform(); } catch { }
            s.Ucpd = ProbeUcpd();

            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                    s.Elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { }

            return s;
        }

        private static bool ProbeUcpd()
        {
            try
            {
                string driver = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "UCPD.sys");
                if (!File.Exists(driver)) return false;
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryService.NativeView))
                using (var key = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\UCPD"))
                {
                    if (key == null) return false;
                    var start = key.GetValue("Start");
                    return !(start is int i && i == 4); // 4 = SERVICE_DISABLED
                }
            }
            catch { return false; }
        }
    }
}
