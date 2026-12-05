using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ClassicControlPanel.Models;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    /// <summary>State of one registry value captured before a write, used for rollback.</summary>
    public sealed class RegistrySnapshot
    {
        public RegistryHive Hive { get; set; }
        public RegistryView View { get; set; }
        public string Path { get; set; }
        public string Name { get; set; }
        public bool Existed { get; set; }
        public object Value { get; set; }
        public RegistryValueKind Kind { get; set; }
    }

    /// <summary>
    /// Registry access with explicit 32/64-bit routing via RegistryKey.OpenBaseKey.
    /// WOW6432Node paths are never hard-coded: use registry_view "32" instead.
    /// </summary>
    public static class RegistryService
    {
        public const string DeleteSentinel = "<delete>";

        /// <summary>The OS-native view: 64-bit on x64 Windows (even from a 32-bit process), Default on x86.</summary>
        public static RegistryView NativeView =>
            Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;

        public static RegistryView ResolveView(string view)
        {
            switch ((view ?? "auto").Trim())
            {
                case "32": return Environment.Is64BitOperatingSystem ? RegistryView.Registry32 : RegistryView.Default;
                default: return NativeView;
            }
        }

        public static RegistryHive ParseHive(string hive)
        {
            switch ((hive ?? string.Empty).Trim().ToUpperInvariant())
            {
                case "HKCU": case "HKEY_CURRENT_USER": return RegistryHive.CurrentUser;
                case "HKLM": case "HKEY_LOCAL_MACHINE": return RegistryHive.LocalMachine;
                case "HKCR": case "HKEY_CLASSES_ROOT": return RegistryHive.ClassesRoot;
                case "HKU": case "HKEY_USERS": return RegistryHive.Users;
                case "HKCC": case "HKEY_CURRENT_CONFIG": return RegistryHive.CurrentConfig;
                default: throw new ArgumentException("Unknown registry hive: " + hive);
            }
        }

        public static string HiveName(RegistryHive hive)
        {
            switch (hive)
            {
                case RegistryHive.CurrentUser: return "HKCU";
                case RegistryHive.LocalMachine: return "HKLM";
                case RegistryHive.ClassesRoot: return "HKCR";
                case RegistryHive.Users: return "HKU";
                case RegistryHive.CurrentConfig: return "HKCC";
                default: return hive.ToString();
            }
        }

        public static RegistryValueKind ParseKind(string kind)
        {
            switch ((kind ?? "DWord").Trim().ToLowerInvariant())
            {
                case "string": case "sz": return RegistryValueKind.String;
                case "expandstring": case "expand_sz": return RegistryValueKind.ExpandString;
                case "multistring": case "multi_sz": return RegistryValueKind.MultiString;
                case "qword": return RegistryValueKind.QWord;
                case "binary": return RegistryValueKind.Binary;
                default: return RegistryValueKind.DWord;
            }
        }

        // ---- Reading ------------------------------------------------------------------------------

        public static object ReadValue(RegistryHive hive, string path, string name, RegistryView view)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var key = root.OpenSubKey(path, false))
                {
                    return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                }
            }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.IO.IOException) { return null; }
        }

        public static string ReadString(RegistryHive hive, string path, string name, RegistryView view) =>
            ValueToString(ReadValue(hive, path, name, view));

        public static string ReadString(string hive, string path, string name, string view = null) =>
            ReadString(ParseHive(hive), path, name, ResolveView(view));

        public static string ValueToString(object value)
        {
            switch (value)
            {
                case null: return null;
                case int i: return i.ToString(CultureInfo.InvariantCulture);
                case long l: return l.ToString(CultureInfo.InvariantCulture);
                case string s: return s;
                case string[] arr: return string.Join("\n", arr);
                case byte[] bytes: return BitConverter.ToString(bytes).Replace("-", string.Empty);
                default: return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }

        public static string[] GetSubKeyNames(RegistryHive hive, string path, RegistryView view)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var key = root.OpenSubKey(path, false))
                    return key?.GetSubKeyNames() ?? new string[0];
            }
            catch { return new string[0]; }
        }

        public static string[] GetValueNames(RegistryHive hive, string path, RegistryView view)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var key = root.OpenSubKey(path, false))
                    return key?.GetValueNames() ?? new string[0];
            }
            catch { return new string[0]; }
        }

        public static bool KeyExists(RegistryHive hive, string path, RegistryView view)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(hive, view))
                using (var key = root.OpenSubKey(path, false))
                    return key != null;
            }
            catch { return false; }
        }

        // ---- Writing (with snapshots) -------------------------------------------------------------

        public static RegistrySnapshot TakeSnapshot(RegistryHive hive, string path, string name, RegistryView view)
        {
            var snap = new RegistrySnapshot { Hive = hive, Path = path, Name = name, View = view };
            using (var root = RegistryKey.OpenBaseKey(hive, view))
            using (var key = root.OpenSubKey(path, false))
            {
                if (key != null && key.GetValueNames().Contains(name ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                {
                    snap.Existed = true;
                    snap.Kind = key.GetValueKind(name);
                    snap.Value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                }
            }
            return snap;
        }

        /// <summary>Writes (or deletes, for "&lt;delete&gt;") a value and returns the pre-write snapshot.</summary>
        public static RegistrySnapshot Write(RegistryHive hive, string path, string name, string value,
            RegistryValueKind kind, RegistryView view)
        {
            var snapshot = TakeSnapshot(hive, path, name, view);
            if (value == DeleteSentinel)
            {
                DeleteValue(hive, path, name, view);
                return snapshot;
            }

            using (var root = RegistryKey.OpenBaseKey(hive, view))
            using (var key = root.CreateSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree))
            {
                if (key == null) throw new UnauthorizedAccessException("Unable to open " + HiveName(hive) + "\\" + path);
                key.SetValue(name ?? string.Empty, ConvertValue(value, kind), kind);
            }
            return snapshot;
        }

        public static void DeleteValue(RegistryHive hive, string path, string name, RegistryView view)
        {
            using (var root = RegistryKey.OpenBaseKey(hive, view))
            using (var key = root.OpenSubKey(path, true))
            {
                key?.DeleteValue(name ?? string.Empty, false);
            }
        }

        public static void Restore(RegistrySnapshot snapshot)
        {
            if (snapshot == null) return;
            if (!snapshot.Existed)
            {
                DeleteValue(snapshot.Hive, snapshot.Path, snapshot.Name, snapshot.View);
                return;
            }
            using (var root = RegistryKey.OpenBaseKey(snapshot.Hive, snapshot.View))
            using (var key = root.CreateSubKey(snapshot.Path, RegistryKeyPermissionCheck.ReadWriteSubTree))
            {
                key?.SetValue(snapshot.Name ?? string.Empty, snapshot.Value, snapshot.Kind);
            }
        }

        public static void Rollback(IEnumerable<RegistrySnapshot> journal)
        {
            foreach (var snap in journal.Reverse())
            {
                try { Restore(snap); } catch { /* best effort */ }
            }
        }

        public static object ConvertValue(string value, RegistryValueKind kind)
        {
            value = value ?? string.Empty;
            switch (kind)
            {
                case RegistryValueKind.DWord:
                    if (!ValueComparer.TryParseNumber(value, out long d)) d = 0;
                    return unchecked((int)d);
                case RegistryValueKind.QWord:
                    if (!ValueComparer.TryParseNumber(value, out long q)) q = 0;
                    return q;
                case RegistryValueKind.MultiString:
                    return value.Split('\n');
                case RegistryValueKind.Binary:
                    var hex = value.Replace("-", string.Empty).Replace(" ", string.Empty);
                    var bytes = new byte[hex.Length / 2];
                    for (int i = 0; i < bytes.Length; i++)
                        bytes[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return bytes;
                default:
                    return value;
            }
        }
    }
}
