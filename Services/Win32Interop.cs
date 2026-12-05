using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    /// <summary>
    /// Raw P/Invoke declarations. Every pointer/handle field is IntPtr and every struct size is
    /// computed with Marshal.SizeOf so the same binary works as a 32-bit (Windows 7 x86) or 64-bit process.
    /// Nothing outside Services/ may reference this class.
    /// </summary>
    internal static class NativeMethods
    {
        public const uint SPIF_UPDATEINIFILE = 0x01;
        public const uint SPIF_SENDCHANGE = 0x02;

        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
        public const uint WM_SETTINGCHANGE = 0x001A;
        public const uint WM_FONTCHANGE = 0x001D;
        public const uint SMTO_ABORTIFHUNG = 0x0002;

        // ---- icons & window frame (ShellIconService / dialog chrome) ---------------------------
        /// <summary>nIconSize: LOWORD = large icon size, HIWORD = small icon size. Negative index = resource id.</summary>
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHDefExtractIconW(string pszIconFile, int iIndex, uint uFlags,
            out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIconSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        public const int GWL_STYLE = -16;
        public const int GWL_EXSTYLE = -20;
        public const long WS_EX_DLGMODALFRAME = 0x00000001;
        public const long WS_MINIMIZEBOX = 0x00020000;
        public const long WS_MAXIMIZEBOX = 0x00010000;
        public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_FRAMECHANGED = 0x0020;
        public const uint WM_SETICON = 0x0080;

        // GetWindowLongPtr/SetWindowLongPtr only exist in 64-bit user32; 32-bit Windows 7 needs the Long variants.
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong32(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLong64(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong32(IntPtr hWnd, int index, int value);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLong64(IntPtr hWnd, int index, IntPtr value);

        public static long GetWindowLongValue(IntPtr hWnd, int index) =>
            IntPtr.Size == 8 ? GetWindowLong64(hWnd, index).ToInt64() : GetWindowLong32(hWnd, index);

        public static void SetWindowLongValue(IntPtr hWnd, int index, long value)
        {
            if (IntPtr.Size == 8) SetWindowLong64(hWnd, index, new IntPtr(value));
            else SetWindowLong32(hWnd, index, unchecked((int)value));
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        // ---- Explorer-style frame (uxtheme / dwmapi, Vista+) ------------------------------------
        public const int WTA_NONCLIENT = 1;
        public const uint WTNCA_NODRAWCAPTION = 0x1, WTNCA_NODRAWICON = 0x2;

        [StructLayout(LayoutKind.Sequential)]
        public struct WTA_OPTIONS { public uint dwFlags; public uint dwMask; }

        [DllImport("uxtheme.dll")]
        public static extern int SetWindowThemeAttribute(IntPtr hwnd, int eAttribute, ref WTA_OPTIONS pvAttribute, uint cbAttribute);

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS { public int cxLeftWidth, cxRightWidth, cyTopHeight, cyBottomHeight; }

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        [DllImport("dwmapi.dll")]
        public static extern int DwmIsCompositionEnabled(out bool enabled);

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        // ---- user32 -------------------------------------------------------------------------
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, [In, Out] int[] pvParam, uint fWinIni);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

        [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
        [DllImport("user32.dll")] public static extern uint GetCaretBlinkTime();
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetCaretBlinkTime(uint uMSeconds);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam,
            uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam,
            uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplaySettingsEx(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int ChangeDisplaySettingsEx(string lpszDeviceName, IntPtr lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

        // ---- shell32 / shlwapi / wininet / winmm / winspool / dnsapi ----------------------------
        [DllImport("shell32.dll")]
        public static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        [DllImport("shell32.dll")]
        public static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        public static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

        [DllImport("wininet.dll", SetLastError = true)]
        public static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);

        [DllImport("winspool.drv", EntryPoint = "SetDefaultPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetDefaultPrinter(string pszPrinter);

        [DllImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetDefaultPrinter(StringBuilder pszBuffer, ref int pcchBuffer);

        [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
        public static extern int DnsFlushResolverCache();

        // ---- ntdll / kernel32 ---------------------------------------------------------------------
        [DllImport("ntdll.dll")]
        public static extern int RtlGetVersion(ref OSVERSIONINFOEX versionInfo);

        [DllImport("kernel32.dll")]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

        [DllImport("kernel32.dll")]
        public static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetLocaleInfo(int locale, int lcType, StringBuilder lpLCData, int cchData);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetLocaleInfo(int locale, int lcType, string lpLCData);

        [DllImport("kernel32.dll")]
        public static extern int GetUserGeoID(int geoClass);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetGeoInfo(int location, int geoType, StringBuilder lpGeoData, int cchData, int langId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetLocalTime(ref SYSTEMTIME lpSystemTime);

        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] public static extern IntPtr LocalFree(IntPtr hMem);

        // ---- advapi32 -----------------------------------------------------------------------------
        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool LookupPrivilegeValue(string lpSystemName, string lpName, out LUID lpLuid);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges,
            ref TOKEN_PRIVILEGES newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);

        [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredEnumerate(string filter, uint flags, out int count, out IntPtr credentials);

        [DllImport("advapi32.dll")]
        public static extern void CredFree(IntPtr buffer);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredDelete(string target, uint type, uint flags);

        // ---- netapi32 -----------------------------------------------------------------------------
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetGetJoinInformation(string server, out IntPtr nameBuffer, out int bufferType);

        [DllImport("netapi32.dll")]
        public static extern int NetApiBufferFree(IntPtr buffer);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserEnum(string server, int level, int filter, out IntPtr buffer, int prefMaxLen,
            out int entriesRead, out int totalEntries, ref int resumeHandle);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserGetInfo(string server, string userName, int level, out IntPtr buffer);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserSetInfo(string server, string userName, int level, ref USER_INFO_1011 buffer, out int parmErr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "NetUserSetInfo")]
        public static extern int NetUserSetPassword(string server, string userName, int level, ref USER_INFO_1003 buffer, out int parmErr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserAdd(string server, int level, ref USER_INFO_1 buffer, out int parmErr);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserDel(string server, string userName);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserChangePassword(string domain, string userName, string oldPassword, string newPassword);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserGetLocalGroups(string server, string userName, int level, int flags, out IntPtr buffer,
            int prefMaxLen, out int entriesRead, out int totalEntries);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupAddMembers(string server, string groupName, int level, ref LOCALGROUP_MEMBERS_INFO_3 buffer, int totalEntries);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupDelMembers(string server, string groupName, int level, ref LOCALGROUP_MEMBERS_INFO_3 buffer, int totalEntries);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupGetMembers(string server, string groupName, int level, out IntPtr buffer, int prefMaxLen,
            out int entriesRead, out int totalEntries, IntPtr resumeHandle);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct USER_INFO_1
        {
            public string usri1_name;
            public string usri1_password;
            public uint usri1_password_age;
            public uint usri1_priv;
            public string usri1_home_dir;
            public string usri1_comment;
            public uint usri1_flags;
            public string usri1_script_path;
        }

        /// <summary>Read-only view of USER_INFO_20 (pointers kept as IntPtr so the buffer can be walked).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct USER_INFO_20
        {
            public IntPtr usri20_name;
            public IntPtr usri20_full_name;
            public IntPtr usri20_comment;
            public uint usri20_flags;
            public uint usri20_user_id;
        }

        /// <summary>Windows 8+: tells whether a local account is connected to a Microsoft account.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct USER_INFO_24
        {
            public int usri24_internet_identity;
            public uint usri24_flags;
            public IntPtr usri24_internet_provider_name;
            public IntPtr usri24_internet_principal_name;
            public IntPtr usri24_user_sid;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct USER_INFO_1003 { public string usri1003_password; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct USER_INFO_1011 { public string usri1011_full_name; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct LOCALGROUP_MEMBERS_INFO_3 { public string lgrmi3_domainandname; }

        [StructLayout(LayoutKind.Sequential)]
        public struct LOCALGROUP_MEMBERS_INFO_2
        {
            public IntPtr lgrmi2_sid;
            public int lgrmi2_sidusage;
            public IntPtr lgrmi2_domainandname;
        }

        // ---- shell32 (known folders, account picture) ----------------------------------------------
        [DllImport("shell32.dll")]
        public static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);

        /// <summary>SHGetUserPicturePath (ordinal 261, Vista through 11): copies the user's tile to %TEMP%\user.bmp.</summary>
        [DllImport("shell32.dll", EntryPoint = "#261", CharSet = CharSet.Unicode)]
        public static extern int SHGetUserPicturePath(string userName, uint flags, StringBuilder path, int cchPath);

        // ---- powrprof -----------------------------------------------------------------------------
        [DllImport("powrprof.dll")]
        public static extern uint CallNtPowerInformation(int informationLevel, IntPtr inputBuffer, uint inputBufferLength,
            IntPtr outputBuffer, uint outputBufferLength);

        /// <summary>POWER_PLATFORM_ROLE: 1 Desktop, 2 Mobile, 3 Workstation, ... 8 Slate (Vista+).</summary>
        [DllImport("powrprof.dll")]
        public static extern int PowerDeterminePlatformRole();

        [DllImport("powrprof.dll")]
        public static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

        [DllImport("powrprof.dll")]
        public static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

        [DllImport("powrprof.dll")]
        public static extern uint PowerEnumerate(IntPtr rootPowerKey, IntPtr schemeGuid, IntPtr subGroupOfPowerSettingsGuid,
            uint accessFlags, uint index, IntPtr buffer, ref uint bufferSize);

        [DllImport("powrprof.dll")]
        public static extern uint PowerReadFriendlyName(IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroupOfPowerSettingsGuid,
            IntPtr powerSettingGuid, IntPtr buffer, ref uint bufferSize);

        [DllImport("powrprof.dll")]
        public static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroup, ref Guid setting, out uint value);

        [DllImport("powrprof.dll")]
        public static extern uint PowerReadDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroup, ref Guid setting, out uint value);

        [DllImport("powrprof.dll")]
        public static extern uint PowerWriteACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroup, ref Guid setting, uint value);

        [DllImport("powrprof.dll")]
        public static extern uint PowerWriteDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroup, ref Guid setting, uint value);

        // ---- structs ------------------------------------------------------------------------------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct OSVERSIONINFOEX
        {
            public uint dwOSVersionInfoSize;
            public uint dwMajorVersion;
            public uint dwMinorVersion;
            public uint dwBuildNumber;
            public uint dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szCSDVersion;
            public ushort wServicePackMajor;
            public ushort wServicePackMinor;
            public ushort wSuiteMask;
            public byte wProductType;
            public byte wReserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEMTIME
        {
            public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        public struct TOKEN_PRIVILEGES
        {
            public uint PrivilegeCount;
            public LUID Luid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct APPBARDATA
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public IntPtr TargetName;
            public IntPtr Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public IntPtr TargetAlias;
            public IntPtr UserName;
        }
    }

    // =================================================================================================
    //  Typed wrappers consumed by ViewModels / SettingsBackend
    // =================================================================================================

    public sealed class DisplayMode
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public int BitsPerPixel { get; set; }
        public int Frequency { get; set; }
        /// <summary>0 = landscape, 1 = portrait, 2 = landscape (flipped), 3 = portrait (flipped).</summary>
        public int Orientation { get; set; }
        public int PositionX { get; set; }
        public int PositionY { get; set; }
    }

    public sealed class DisplayDeviceInfo
    {
        public string DeviceName { get; set; }
        public string AdapterName { get; set; }
        public string MonitorName { get; set; }
        public bool IsPrimary { get; set; }
        /// <summary>The driver accepts a rotated mode (Windows 7 shows "Orientation" only then).</summary>
        public bool SupportsRotation { get; set; }
        public DisplayMode Current { get; set; }
        public List<DisplayMode> Modes { get; set; } = new List<DisplayMode>();
    }

    public sealed class PowerSchemeInfo
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
    }

    public sealed class CredentialInfo
    {
        public string Target { get; set; }
        public uint Type { get; set; }
        public string UserName { get; set; }
        public DateTime LastWritten { get; set; }
    }

    public static class Win32Interop
    {
        // ---- Window chrome --------------------------------------------------------------------

        /// <summary>
        /// Gives a top-level window the classic Windows 7 property-sheet frame: no caption icon,
        /// no minimize/maximize boxes (like the Mouse, Sound and Date and Time dialogs).
        /// </summary>
        public static void ApplyDialogFrame(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            long ex = NativeMethods.GetWindowLongValue(hwnd, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLongValue(hwnd, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_DLGMODALFRAME);
            long style = NativeMethods.GetWindowLongValue(hwnd, NativeMethods.GWL_STYLE);
            NativeMethods.SetWindowLongValue(hwnd, NativeMethods.GWL_STYLE,
                style & ~(NativeMethods.WS_MINIMIZEBOX | NativeMethods.WS_MAXIMIZEBOX));
            NativeMethods.SendMessage(hwnd, NativeMethods.WM_SETICON, IntPtr.Zero, IntPtr.Zero);
            NativeMethods.SendMessage(hwnd, NativeMethods.WM_SETICON, new IntPtr(1), IntPtr.Zero);
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_FRAMECHANGED);
        }

        public const int WM_DWMCOMPOSITIONCHANGED = 0x031E;
        public const int WM_THEMECHANGED = 0x031A;

        /// <summary>
        /// Like Windows 7 Explorer windows: the title bar draws neither caption text nor icon. The title
        /// still shows in the taskbar and Alt+Tab. No effect without visual styles (Classic theme).
        /// </summary>
        public static void HideCaptionTextAndIcon(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            var options = new NativeMethods.WTA_OPTIONS
            {
                dwFlags = NativeMethods.WTNCA_NODRAWCAPTION | NativeMethods.WTNCA_NODRAWICON,
                dwMask = NativeMethods.WTNCA_NODRAWCAPTION | NativeMethods.WTNCA_NODRAWICON
            };
            try
            {
                NativeMethods.SetWindowThemeAttribute(hwnd, NativeMethods.WTA_NONCLIENT, ref options,
                    (uint)Marshal.SizeOf(typeof(NativeMethods.WTA_OPTIONS)));
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
        }

        /// <summary>True when DWM desktop composition is on (Aero glass on Windows 7; always on Windows 8+).</summary>
        public static bool IsCompositionEnabled()
        {
            try { return NativeMethods.DwmIsCompositionEnabled(out bool on) == 0 && on; }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }

        /// <summary>Extends the glass frame into the top of the client area (device pixels); 0 removes it.</summary>
        public static bool ExtendFrameIntoClientArea(IntPtr hwnd, int topPixels)
        {
            if (hwnd == IntPtr.Zero) return false;
            var margins = new NativeMethods.MARGINS { cyTopHeight = Math.Max(0, topPixels) };
            try { return NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins) == 0; }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }

        /// <summary>Extracts an icon at the given pixel size. index &lt; 0 is a resource id, &gt;= 0 an ordinal.</summary>
        internal static IntPtr ExtractIconHandle(string module, int index, int pixelSize)
        {
            uint size = (uint)Math.Max(16, Math.Min(256, pixelSize));
            int hr = NativeMethods.SHDefExtractIconW(module, index, 0, out IntPtr large, out IntPtr small, size | (size << 16));
            if (small != IntPtr.Zero) NativeMethods.DestroyIcon(small);
            if (hr != 0) // S_FALSE (1) = no icon at that index; anything else is an error
            {
                if (large != IntPtr.Zero) NativeMethods.DestroyIcon(large);
                return IntPtr.Zero;
            }
            return large;
        }

        internal static void DestroyIconHandle(IntPtr icon)
        {
            if (icon != IntPtr.Zero) NativeMethods.DestroyIcon(icon);
        }

        // ---- Resource-only module reads (bitmaps, strings) ------------------------------------------
        // Modules are mapped as data files (no code runs); callers must never pass a .cpl module.

        private const uint LOAD_LIBRARY_AS_DATAFILE = 0x2, LOAD_LIBRARY_AS_IMAGE_RESOURCE = 0x20;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAP
        {
            public int bmType, bmWidth, bmHeight, bmWidthBytes;
            public short bmPlanes, bmBitsPixel;
            public IntPtr bmBits;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hFile, uint dwFlags);
        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr hModule);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadImage(IntPtr hinst, IntPtr name, uint type, int cx, int cy, uint fuLoad);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int LoadString(IntPtr hInstance, uint uID, StringBuilder lpBuffer, int nBufferMax);
        [DllImport("gdi32.dll")]
        private static extern int GetObject(IntPtr h, int c, ref BITMAP pv);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr ho);

        private static IntPtr LoadDataModule(string module)
        {
            if (string.IsNullOrEmpty(module) || module.EndsWith(".cpl", StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
            return LoadLibraryEx(module, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE);
        }

        /// <summary>
        /// Reads a 24/32-bit bitmap resource as top-down BGRA pixels (alpha 255 for 24-bit). Returns false when the
        /// module or resource is missing.
        /// </summary>
        public static bool TryLoadBitmapResource(string module, int id, out int width, out int height, out byte[] bgra)
        {
            width = height = 0;
            bgra = null;
            IntPtr h = LoadDataModule(module);
            if (h == IntPtr.Zero) return false;
            try
            {
                const uint IMAGE_BITMAP = 0, LR_CREATEDIBSECTION = 0x2000;
                IntPtr hb = LoadImage(h, (IntPtr)id, IMAGE_BITMAP, 0, 0, LR_CREATEDIBSECTION);
                if (hb == IntPtr.Zero) return false;
                try
                {
                    var bm = new BITMAP();
                    if (GetObject(hb, Marshal.SizeOf(typeof(BITMAP)), ref bm) == 0 || bm.bmBits == IntPtr.Zero) return false;
                    if (bm.bmBitsPixel != 32 && bm.bmBitsPixel != 24) return false;
                    width = bm.bmWidth;
                    height = Math.Abs(bm.bmHeight);
                    var raw = new byte[bm.bmWidthBytes * height];
                    Marshal.Copy(bm.bmBits, raw, 0, raw.Length);
                    bgra = new byte[width * height * 4];
                    int bytes = bm.bmBitsPixel / 8;
                    for (int y = 0; y < height; y++)
                    {
                        int src = (height - 1 - y) * bm.bmWidthBytes;   // DIB sections are bottom-up
                        int dst = y * width * 4;
                        for (int x = 0; x < width; x++, src += bytes, dst += 4)
                        {
                            bgra[dst] = raw[src];
                            bgra[dst + 1] = raw[src + 1];
                            bgra[dst + 2] = raw[src + 2];
                            bgra[dst + 3] = bytes == 4 ? raw[src + 3] : (byte)255;
                        }
                    }
                    return true;
                }
                finally { DeleteObject(hb); }
            }
            finally { FreeLibrary(h); }
        }

        /// <summary>A string-table entry of a module (e.g. a screen saver's name, id 1), or null.</summary>
        public static string LoadModuleString(string module, uint id)
        {
            IntPtr h = LoadDataModule(module);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(512);
                return LoadString(h, id, sb, sb.Capacity) > 0 ? sb.ToString() : null;
            }
            finally { FreeLibrary(h); }
        }

        // ---- Shell properties (read-only) ---------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p; public int p2; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            [PreserveSig] int Commit();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr pbc, int flags, ref Guid riid, out IPropertyStore store);
        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pv);

        /// <summary>A file's System.Title as Explorer shows it (e.g. a wallpaper's "Harmony"), or null.</summary>
        public static string GetFileTitle(string path)
        {
            var iid = typeof(IPropertyStore).GUID;
            IPropertyStore store = null;
            try
            {
                if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out store) != 0 || store == null) return null;
                var key = new PROPERTYKEY { fmtid = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), pid = 2 };   // PKEY_Title
                if (store.GetValue(ref key, out PROPVARIANT pv) != 0) return null;
                try
                {
                    const ushort VT_LPWSTR = 31;
                    return pv.vt == VT_LPWSTR && pv.p != IntPtr.Zero ? Marshal.PtrToStringUni(pv.p) : null;
                }
                finally { PropVariantClear(ref pv); }
            }
            catch (COMException) { return null; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

        /// <summary>
        /// The name Explorer shows for a file, localized through the folder's desktop.ini (Windows 7's img0.jpg is
        /// "Harmony"), without the extension; or null.
        /// </summary>
        public static string GetFileDisplayName(string path)
        {
            const uint SHGFI_DISPLAYNAME = 0x200;
            var info = new SHFILEINFO();
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_DISPLAYNAME) == IntPtr.Zero) return null;
            string name = info.szDisplayName;
            if (string.IsNullOrWhiteSpace(name)) return null;
            string ext = System.IO.Path.GetExtension(path);
            if (!string.IsNullOrEmpty(ext) && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - ext.Length);
            return name;
        }

        /// <summary>The two-letter code of the user's location (e.g. "US"), or "".</summary>
        public static string GetUserCountryCode()
        {
            const int GEOCLASS_NATION = 16, GEO_ISO2 = 4;
            int geo = NativeMethods.GetUserGeoID(GEOCLASS_NATION);
            var sb = new StringBuilder(16);
            return NativeMethods.GetGeoInfo(geo, GEO_ISO2, sb, sb.Capacity, 0) > 0 ? sb.ToString() : string.Empty;
        }

        // ---- SystemParametersInfo ------------------------------------------------------------------

        public const int SPI_SETDESKWALLPAPER = 0x0014;
        public const int SPI_SETDOUBLECLICKTIME = 0x0020;
        public const int SPI_SETMOUSEBUTTONSWAP = 0x0021;
        public const int SPI_GETMOUSE = 0x0003;
        public const int SPI_SETMOUSE = 0x0004;
        public const int SM_SWAPBUTTON = 23;
        public const int SM_MAXIMUMTOUCHES = 95;

        public static int SpiGetInt(int action)
        {
            int value = 0;
            if (!NativeMethods.SystemParametersInfo((uint)action, 0, ref value, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return value;
        }

        /// <summary>Sets an SPI value. mode "pv" passes the value as pvParam, otherwise as uiParam.</summary>
        public static void SpiSetInt(int action, int value, string mode)
        {
            const uint flags = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;
            bool ok = string.Equals(mode, "pv", StringComparison.OrdinalIgnoreCase)
                ? NativeMethods.SystemParametersInfo((uint)action, 0, new IntPtr(value), flags)
                : NativeMethods.SystemParametersInfo((uint)action, unchecked((uint)value), IntPtr.Zero, flags);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static void SetWallpaper(string path)
        {
            const uint flags = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;
            if (!NativeMethods.SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path ?? string.Empty, flags))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        // ---- Mouse -------------------------------------------------------------------------------

        public static int GetDoubleClickTime() => (int)NativeMethods.GetDoubleClickTime();
        public static void SetDoubleClickTime(int ms) => SpiSetInt(SPI_SETDOUBLECLICKTIME, ms, "ui");

        public static bool GetMouseButtonsSwapped() => NativeMethods.GetSystemMetrics(SM_SWAPBUTTON) != 0;
        public static void SetMouseButtonsSwapped(bool swapped) => SpiSetInt(SPI_SETMOUSEBUTTONSWAP, swapped ? 1 : 0, "ui");

        public static bool GetEnhancePointerPrecision()
        {
            var values = new int[3];
            NativeMethods.SystemParametersInfo(SPI_GETMOUSE, 0, values, 0);
            return values[2] != 0;
        }

        public static void SetEnhancePointerPrecision(bool enabled)
        {
            var values = enabled ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 };
            const uint flags = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;
            if (!NativeMethods.SystemParametersInfo(SPI_SETMOUSE, 0, values, flags))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        // ---- Keyboard caret ------------------------------------------------------------------------

        /// <summary>Returns the caret blink time in ms, or -1 when blinking is disabled.</summary>
        public static int GetCaretBlinkTime()
        {
            uint t = NativeMethods.GetCaretBlinkTime();
            return t == uint.MaxValue ? -1 : (int)t;
        }

        public static void SetCaretBlinkTime(int ms)
        {
            uint value = ms < 0 ? uint.MaxValue : (uint)ms;
            NativeMethods.SetCaretBlinkTime(value);
            // SetCaretBlinkTime is session-only; persist like the classic Keyboard applet does.
            using (var key = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop"))
                key?.SetValue("CursorBlinkRate", ms < 0 ? "-1" : ms.ToString(CultureInfo.InvariantCulture), RegistryValueKind.String);
        }

        // ---- Taskbar --------------------------------------------------------------------------------

        private const uint ABM_GETSTATE = 0x04, ABM_SETSTATE = 0x0A;
        private const int ABS_AUTOHIDE = 0x01, ABS_ALWAYSONTOP = 0x02;

        public static bool GetTaskbarAutoHide()
        {
            var data = NewAppBarData();
            uint state = NativeMethods.SHAppBarMessage(ABM_GETSTATE, ref data).ToUInt32();
            return (state & ABS_AUTOHIDE) != 0;
        }

        public static void SetTaskbarAutoHide(bool autoHide)
        {
            var data = NewAppBarData();
            data.lParam = new IntPtr(autoHide ? ABS_AUTOHIDE : ABS_ALWAYSONTOP);
            NativeMethods.SHAppBarMessage(ABM_SETSTATE, ref data);
        }

        private static NativeMethods.APPBARDATA NewAppBarData()
        {
            var data = new NativeMethods.APPBARDATA();
            data.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.APPBARDATA));
            data.hWnd = NativeMethods.FindWindow("Shell_TrayWnd", null);
            return data;
        }

        // ---- Shell / broadcast helpers ---------------------------------------------------------------

        public static bool BroadcastSettingChange(string area, uint timeoutMs = 3000)
        {
            IntPtr r = area == null
                ? NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE, UIntPtr.Zero,
                    IntPtr.Zero, NativeMethods.SMTO_ABORTIFHUNG, timeoutMs, out _)
                : NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE, UIntPtr.Zero,
                    area, NativeMethods.SMTO_ABORTIFHUNG, timeoutMs, out _);
            return r != IntPtr.Zero;
        }

        public static void BroadcastFontChange()
        {
            NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_FONTCHANGE, UIntPtr.Zero,
                IntPtr.Zero, NativeMethods.SMTO_ABORTIFHUNG, 3000, out _);
        }

        public static void NotifyAssociationsChanged()
        {
            const int SHCNE_ASSOCCHANGED = 0x08000000;
            NativeMethods.SHChangeNotify(SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
        }

        public static void NotifyWinInetSettingsChanged()
        {
            const int INTERNET_OPTION_SETTINGS_CHANGED = 39, INTERNET_OPTION_REFRESH = 37;
            NativeMethods.InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
            NativeMethods.InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
        }

        /// <summary>Path of a known folder (FOLDERID_*), or null.</summary>
        public static string GetKnownFolderPath(Guid id)
        {
            if (NativeMethods.SHGetKnownFolderPath(id, 0, IntPtr.Zero, out IntPtr p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }

        /// <summary>Path of a bitmap with the user's account picture, or null.</summary>
        public static string GetUserPicturePath(string userName)
        {
            const uint SGUPP_CREATEPICTURESDIR = 0x80000000;
            var sb = new StringBuilder(520);
            try
            {
                return NativeMethods.SHGetUserPicturePath(userName, SGUPP_CREATEPICTURESDIR, sb, sb.Capacity) == 0 && System.IO.File.Exists(sb.ToString())
                    ? sb.ToString() : null;
            }
            catch (EntryPointNotFoundException) { return null; }
        }

        public static string LoadIndirectString(string source)
        {
            if (string.IsNullOrEmpty(source) || source[0] != '@') return source;
            var sb = new StringBuilder(1024);
            return NativeMethods.SHLoadIndirectString(source, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : source;
        }

        public static void PlaySoundFile(string path)
        {
            const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_FILENAME = 0x00020000;
            NativeMethods.PlaySound(Environment.ExpandEnvironmentVariables(path ?? string.Empty), IntPtr.Zero,
                SND_ASYNC | SND_NODEFAULT | SND_FILENAME);
        }

        public static bool FlushDnsCache() => NativeMethods.DnsFlushResolverCache() != 0;

        public static bool IsTouchAvailable() => NativeMethods.GetSystemMetrics(SM_MAXIMUMTOUCHES) > 0;

        public static ulong GetInstalledMemoryKb()
        {
            try { return NativeMethods.GetPhysicallyInstalledSystemMemory(out ulong kb) ? kb : 0; }
            catch (EntryPointNotFoundException) { return 0; }
        }

        // ---- Printers ----------------------------------------------------------------------------------

        public static string GetDefaultPrinter()
        {
            int size = 0;
            NativeMethods.GetDefaultPrinter(null, ref size);
            if (size <= 0) return string.Empty;
            var sb = new StringBuilder(size);
            return NativeMethods.GetDefaultPrinter(sb, ref size) ? sb.ToString() : string.Empty;
        }

        public static void SetDefaultPrinter(string name)
        {
            if (!NativeMethods.SetDefaultPrinter(name)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        // ---- Version / power capabilities ----------------------------------------------------------------

        internal static NativeMethods.OSVERSIONINFOEX GetVersionInfo()
        {
            var info = new NativeMethods.OSVERSIONINFOEX();
            info.dwOSVersionInfoSize = (uint)Marshal.SizeOf(typeof(NativeMethods.OSVERSIONINFOEX));
            NativeMethods.RtlGetVersion(ref info);
            return info;
        }

        /// <summary>Raw SYSTEM_POWER_CAPABILITIES bytes (layout is stable for the fields we read).</summary>
        public static byte[] GetPowerCapabilities()
        {
            const int SystemPowerCapabilities = 4;
            const int size = 256;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i++) Marshal.WriteByte(buffer, i, 0);
                uint status = NativeMethods.CallNtPowerInformation(SystemPowerCapabilities, IntPtr.Zero, 0, buffer, size);
                var bytes = new byte[size];
                if (status == 0) Marshal.Copy(buffer, bytes, 0, size);
                return bytes;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public static bool HasBattery()
        {
            if (!NativeMethods.GetSystemPowerStatus(out var status)) return false;
            return status.BatteryFlag != 128 && status.BatteryFlag != 255;
        }

        /// <summary>
        /// True on laptops and tablets: the power platform role is Mobile (2) or Slate (8), which is what
        /// Windows 7 uses to offer its mobility tasks (e.g. "Connect to a projector").
        /// </summary>
        public static bool IsMobilePlatform()
        {
            int role = NativeMethods.PowerDeterminePlatformRole();
            return role == 2 || role == 8;
        }

        // ---- Power schemes -------------------------------------------------------------------------------

        public static Guid GetActivePowerScheme()
        {
            if (NativeMethods.PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr) != 0) return Guid.Empty;
            try { return (Guid)Marshal.PtrToStructure(ptr, typeof(Guid)); }
            finally { NativeMethods.LocalFree(ptr); }
        }

        public static void SetActivePowerScheme(Guid scheme)
        {
            uint r = NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref scheme);
            if (r != 0) throw new Win32Exception((int)r);
        }

        public static List<PowerSchemeInfo> EnumeratePowerSchemes()
        {
            const uint ACCESS_SCHEME = 16;
            var list = new List<PowerSchemeInfo>();
            int guidSize = Marshal.SizeOf(typeof(Guid));
            IntPtr buffer = Marshal.AllocHGlobal(guidSize);
            try
            {
                for (uint index = 0; ; index++)
                {
                    uint size = (uint)guidSize;
                    if (NativeMethods.PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, index, buffer, ref size) != 0)
                        break;
                    var id = (Guid)Marshal.PtrToStructure(buffer, typeof(Guid));
                    list.Add(new PowerSchemeInfo { Id = id, Name = ReadSchemeName(id) });
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
            return list;
        }

        private static string ReadSchemeName(Guid id)
        {
            uint size = 0;
            NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
            if (size == 0) return id.ToString();
            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, buffer, ref size) != 0)
                    return id.ToString();
                return Marshal.PtrToStringUni(buffer);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public static uint ReadPowerValue(Guid subGroup, Guid setting, bool ac)
        {
            Guid scheme = GetActivePowerScheme();
            uint value;
            uint r = ac
                ? NativeMethods.PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, out value)
                : NativeMethods.PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, out value);
            if (r != 0) throw new Win32Exception((int)r);
            return value;
        }

        public static void WritePowerValue(Guid subGroup, Guid setting, bool ac, uint value)
        {
            Guid scheme = GetActivePowerScheme();
            uint r = ac
                ? NativeMethods.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, value)
                : NativeMethods.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, value);
            if (r != 0) throw new Win32Exception((int)r);
            // Re-activating the scheme makes the new index take effect immediately.
            NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref scheme);
        }

        // ---- Locale (NLS) ----------------------------------------------------------------------------------

        private const int LOCALE_USER_DEFAULT = 0x0400;

        public static string GetLocaleValue(int lcType)
        {
            var sb = new StringBuilder(256);
            return NativeMethods.GetLocaleInfo(LOCALE_USER_DEFAULT, lcType, sb, sb.Capacity) > 0 ? sb.ToString() : string.Empty;
        }

        public static void SetLocaleValue(int lcType, string value)
        {
            if (!NativeMethods.SetLocaleInfo(LOCALE_USER_DEFAULT, lcType, value ?? string.Empty))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public static string GetUserLocationName()
        {
            const int GEOCLASS_NATION = 16, GEO_FRIENDLYNAME = 8;
            int geo = NativeMethods.GetUserGeoID(GEOCLASS_NATION);
            var sb = new StringBuilder(256);
            return NativeMethods.GetGeoInfo(geo, GEO_FRIENDLYNAME, sb, sb.Capacity, 0) > 0 ? sb.ToString() : string.Empty;
        }

        // ---- Time --------------------------------------------------------------------------------------------

        public static void SetSystemLocalTime(DateTime local)
        {
            EnablePrivilege("SeSystemtimePrivilege");
            var st = new NativeMethods.SYSTEMTIME
            {
                wYear = (ushort)local.Year, wMonth = (ushort)local.Month, wDay = (ushort)local.Day,
                wHour = (ushort)local.Hour, wMinute = (ushort)local.Minute, wSecond = (ushort)local.Second,
                wDayOfWeek = (ushort)local.DayOfWeek
            };
            // Called twice per the SetLocalTime documentation so the DST state is applied correctly.
            if (!NativeMethods.SetLocalTime(ref st) || !NativeMethods.SetLocalTime(ref st))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        private static void EnablePrivilege(string name)
        {
            const uint TOKEN_ADJUST_PRIVILEGES = 0x0020, TOKEN_QUERY = 0x0008, SE_PRIVILEGE_ENABLED = 0x0002;
            if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out IntPtr token))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (!NativeMethods.LookupPrivilegeValue(null, name, out var luid))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                var tp = new NativeMethods.TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = SE_PRIVILEGE_ENABLED };
                if (!NativeMethods.AdjustTokenPrivileges(token, false, ref tp,
                        (uint)Marshal.SizeOf(typeof(NativeMethods.TOKEN_PRIVILEGES)), IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { NativeMethods.CloseHandle(token); }
        }

        // ---- Network join information ------------------------------------------------------------------------

        /// <summary>Returns (name, isDomain). Name is the workgroup or domain.</summary>
        public static Tuple<string, bool> GetJoinInformation()
        {
            if (NativeMethods.NetGetJoinInformation(null, out IntPtr buffer, out int type) != 0)
                return Tuple.Create(string.Empty, false);
            try { return Tuple.Create(Marshal.PtrToStringUni(buffer), type == 3); }
            finally { NativeMethods.NetApiBufferFree(buffer); }
        }

        // ---- Credentials ----------------------------------------------------------------------------------------

        public static List<CredentialInfo> EnumerateCredentials()
        {
            const uint CRED_ENUMERATE_ALL_CREDENTIALS = 0x1;
            var list = new List<CredentialInfo>();
            if (!NativeMethods.CredEnumerate(null, CRED_ENUMERATE_ALL_CREDENTIALS, out int count, out IntPtr creds))
                return list;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    IntPtr p = Marshal.ReadIntPtr(creds, i * IntPtr.Size);
                    var c = (NativeMethods.CREDENTIAL)Marshal.PtrToStructure(p, typeof(NativeMethods.CREDENTIAL));
                    long ft = ((long)(uint)c.LastWritten.dwHighDateTime << 32) | (uint)c.LastWritten.dwLowDateTime;
                    list.Add(new CredentialInfo
                    {
                        Target = Marshal.PtrToStringUni(c.TargetName),
                        Type = c.Type,
                        UserName = c.UserName == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(c.UserName),
                        LastWritten = ft > 0 ? DateTime.FromFileTime(ft) : DateTime.MinValue
                    });
                }
            }
            finally { NativeMethods.CredFree(creds); }
            return list;
        }

        public static void DeleteCredential(string target, uint type)
        {
            if (!NativeMethods.CredDelete(target, type, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        // ---- Display ----------------------------------------------------------------------------------------------

        private const int ENUM_CURRENT_SETTINGS = -1;
        private const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1;
        private const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;
        private const uint DM_BITSPERPEL = 0x40000, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000,
                           DM_DISPLAYFREQUENCY = 0x400000, DM_DISPLAYORIENTATION = 0x80;
        private const uint CDS_UPDATEREGISTRY = 0x01, CDS_TEST = 0x02, CDS_NORESET = 0x10000000;

        public static List<DisplayDeviceInfo> GetDisplays()
        {
            var result = new List<DisplayDeviceInfo>();
            for (uint i = 0; ; i++)
            {
                var dd = NewDisplayDevice();
                if (!NativeMethods.EnumDisplayDevices(null, i, ref dd, 0)) break;
                if ((dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

                var info = new DisplayDeviceInfo
                {
                    DeviceName = dd.DeviceName,
                    AdapterName = dd.DeviceString,
                    IsPrimary = (dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0
                };

                var monitor = NewDisplayDevice();
                info.MonitorName = NativeMethods.EnumDisplayDevices(dd.DeviceName, 0, ref monitor, 0)
                    ? monitor.DeviceString : "Display";

                var dm = NewDevMode();
                if (NativeMethods.EnumDisplaySettingsEx(dd.DeviceName, ENUM_CURRENT_SETTINGS, ref dm, 0))
                    info.Current = ToMode(dm);

                for (int m = 0; ; m++)
                {
                    var mode = NewDevMode();
                    if (!NativeMethods.EnumDisplaySettingsEx(dd.DeviceName, m, ref mode, 0)) break;
                    info.Modes.Add(ToMode(mode));
                }
                if (info.Current != null)
                {
                    var rotated = new DisplayMode
                    {
                        Width = info.Current.Height, Height = info.Current.Width, BitsPerPixel = info.Current.BitsPerPixel,
                        Frequency = info.Current.Frequency, Orientation = info.Current.Orientation == 0 ? 1 : 0
                    };
                    try { info.SupportsRotation = TestDisplayMode(dd.DeviceName, rotated) == 0; } catch { info.SupportsRotation = false; }
                    result.Add(info);
                }
            }
            return result;
        }

        /// <summary>Returns DISP_CHANGE_* (0 = success).</summary>
        public static int TestDisplayMode(string deviceName, DisplayMode mode)
        {
            var dm = BuildDevMode(deviceName, mode);
            return NativeMethods.ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
        }

        /// <summary>Applies dynamically (not persisted) so the 15-second safety timer can revert.</summary>
        public static int ApplyDisplayModeTemporary(string deviceName, DisplayMode mode)
        {
            var dm = BuildDevMode(deviceName, mode);
            return NativeMethods.ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, 0, IntPtr.Zero);
        }

        /// <summary>Writes the already-active mode to the registry without another mode switch.</summary>
        public static int PersistDisplayMode(string deviceName, DisplayMode mode)
        {
            var dm = BuildDevMode(deviceName, mode);
            return NativeMethods.ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY | CDS_NORESET, IntPtr.Zero);
        }

        /// <summary>Restores the mode stored in the registry (the pre-change mode).</summary>
        public static int RevertDisplayMode(string deviceName) =>
            NativeMethods.ChangeDisplaySettingsEx(deviceName, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);

        public static string DescribeDisplayChangeResult(int code)
        {
            switch (code)
            {
                case 0: return "The display settings were changed.";
                case 1: return "The computer must be restarted for the display settings to take effect.";
                case -1: return "The display driver failed the specified graphics mode.";
                case -2: return "The graphics mode is not supported by this display.";
                case -3: return "Unable to write settings to the registry.";
                case -4: return "Invalid display settings flags.";
                case -5: return "Invalid display settings parameter.";
                case -6: return "Display settings cannot be changed while the display is in use by another configuration.";
                default: return "Display settings could not be changed (code " + code + ").";
            }
        }

        private static NativeMethods.DISPLAY_DEVICE NewDisplayDevice()
        {
            var dd = new NativeMethods.DISPLAY_DEVICE();
            dd.cb = Marshal.SizeOf(typeof(NativeMethods.DISPLAY_DEVICE));
            return dd;
        }

        private static NativeMethods.DEVMODE NewDevMode()
        {
            var dm = new NativeMethods.DEVMODE();
            dm.dmDeviceName = string.Empty;
            dm.dmFormName = string.Empty;
            dm.dmSize = (ushort)Marshal.SizeOf(typeof(NativeMethods.DEVMODE));
            return dm;
        }

        private static DisplayMode ToMode(NativeMethods.DEVMODE dm) => new DisplayMode
        {
            Width = (int)dm.dmPelsWidth,
            Height = (int)dm.dmPelsHeight,
            BitsPerPixel = (int)dm.dmBitsPerPel,
            Frequency = (int)dm.dmDisplayFrequency,
            Orientation = (int)dm.dmDisplayOrientation,
            PositionX = dm.dmPositionX,
            PositionY = dm.dmPositionY
        };

        private static NativeMethods.DEVMODE BuildDevMode(string deviceName, DisplayMode mode)
        {
            var dm = NewDevMode();
            NativeMethods.EnumDisplaySettingsEx(deviceName, ENUM_CURRENT_SETTINGS, ref dm, 0);
            dm.dmSize = (ushort)Marshal.SizeOf(typeof(NativeMethods.DEVMODE));
            dm.dmPelsWidth = (uint)mode.Width;
            dm.dmPelsHeight = (uint)mode.Height;
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYORIENTATION;
            dm.dmDisplayOrientation = (uint)mode.Orientation;
            if (mode.BitsPerPixel > 0) { dm.dmBitsPerPel = (uint)mode.BitsPerPixel; dm.dmFields |= DM_BITSPERPEL; }
            if (mode.Frequency > 1) { dm.dmDisplayFrequency = (uint)mode.Frequency; dm.dmFields |= DM_DISPLAYFREQUENCY; }
            return dm;
        }
    }
}
