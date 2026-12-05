using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClassicControlPanel.Models;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    public sealed class PendingChange
    {
        public CatalogItem Item { get; set; }
        public string NewValue { get; set; }
        public OptionDefinition Option { get; set; }
        /// <summary>choice_list: the changed rows (row key → new value).</summary>
        public IDictionary<string, string> RowValues { get; set; }
    }

    public sealed class ApplyResult
    {
        public bool Success { get; set; } = true;
        public bool Cancelled { get; set; }
        public List<string> Errors { get; } = new List<string>();
        public List<string> Notices { get; } = new List<string>();
    }

    /// <summary>
    /// Typed Read / Write / ApplyRefresh entry points for catalog settings. Dispatches on backend_type:
    ///   registry · command (registry read, whitelisted tool write) · spi · api · nls · wmi
    /// Non-admin writes run in-process with an undo journal; admin writes are batched into one UAC prompt.
    /// </summary>
    public static class SettingsBackend
    {
        // =====================================================================================
        //  Read
        // =====================================================================================

        public static string Read(CatalogItem item)
        {
            try
            {
                switch (item.BackendKey)
                {
                    case "registry":
                    case "command":
                        return ReadRegistry(item);
                    case "spi":
                        return Win32Interop.SpiGetInt(item.SpiGet ?? 0).ToString(CultureInfo.InvariantCulture);
                    case "api":
                        return ApiBackends.Read(item.ApiOrCommand) ?? item.DefaultValue;
                    case "nls":
                        return Win32Interop.GetLocaleValue(ParseInt(item.ApiOrCommand));
                    case "wmi":
                        return DataProviders.QueryWmiScalar(item.ApiOrCommand) ?? item.DefaultValue;
                    default:
                        return item.DefaultValue;
                }
            }
            catch (Exception)
            {
                return item.DefaultValue;
            }
        }

        private static string ReadRegistry(CatalogItem item)
        {
            if (string.IsNullOrEmpty(item.RegistryPath)) return item.DefaultValue;
            string raw = RegistryService.ReadString(item.RegistryHive, item.RegistryPath, item.ValueName, item.RegistryView);
            if (item.BitMask.HasValue)
            {
                raw = raw ?? item.DefaultValue;
                return ValueComparer.TryParseNumber(raw, out long v) && (v & item.BitMask.Value) != 0 ? item.OnValue : item.OffValue;
            }
            return raw ?? item.DefaultValue ?? (item.Control == "checkbox" ? item.OffValue : string.Empty);
        }

        // =====================================================================================
        //  Apply
        // =====================================================================================

        public static ApplyResult ApplyChanges(IList<PendingChange> changes)
        {
            var result = new ApplyResult();
            if (changes == null || changes.Count == 0) return result;

            var elevated = new List<ElevatedOperation>();
            var inProcess = new List<PendingChange>();
            foreach (var change in changes)
            {
                if (change.Item.RequiresAdmin && !UacHelper.IsElevated) elevated.AddRange(BuildElevatedOperations(change));
                else inProcess.Add(change);
            }

            // Admin changes first: if the user declines UAC, nothing at all is changed.
            if (elevated.Count > 0)
            {
                var er = UacHelper.RunElevated(elevated);
                if (!er.Success)
                {
                    result.Success = false;
                    result.Cancelled = er.Cancelled;
                    result.Errors.Add(er.Message ?? "The changes could not be applied.");
                    return result;
                }
            }

            var undo = new List<Action>();
            foreach (var change in inProcess)
            {
                try
                {
                    ExecuteInProcess(change, undo);
                }
                catch (Exception ex)
                {
                    result.Success = false;
                    result.Errors.Add((change.Item.Label ?? change.Item.Id) + ": " + Describe(ex));
                    for (int i = undo.Count - 1; i >= 0; i--)
                    {
                        try { undo[i](); } catch { /* best effort */ }
                    }
                    if (undo.Count > 0) result.Notices.Add("Your other changes in this batch were rolled back.");
                    return result;
                }
            }

            RefreshBroadcaster.Apply(changes.SelectMany(c => RefreshBroadcaster.Split(c.Item.RefreshMechanism)), result.Notices);
            return result;
        }

        public static string Describe(Exception ex)
        {
            switch (ex)
            {
                case UnauthorizedAccessException _:
                case System.Security.SecurityException _:
                    return "Access is denied. Windows protects this setting (it may be locked by Group Policy or UCPD.sys).";
                case Win32Exception w:
                    return w.Message;
                default:
                    return ex.Message;
            }
        }

        private static void ExecuteInProcess(PendingChange change, List<Action> undo)
        {
            var item = change.Item;
            switch (item.BackendKey)
            {
                case "registry":
                    foreach (var w in BuildRegistryWrites(change))
                    {
                        var snapshot = RegistryService.Write(w.Hive, w.Path, w.Name, w.Value, w.Kind, w.View);
                        undo.Add(() => RegistryService.Restore(snapshot));
                    }
                    break;

                case "command":
                {
                    var cmd = BuildCommand(change);
                    int code = SystemTools.Run(cmd.Item1, cmd.Item2, false);
                    if (code != 0) throw new InvalidOperationException(cmd.Item1 + " exited with code " + code + ".");
                    break;
                }

                case "spi":
                {
                    int set = item.SpiSet ?? 0, get = item.SpiGet ?? 0;
                    int old = Win32Interop.SpiGetInt(get);
                    Win32Interop.SpiSetInt(set, ParseInt(change.NewValue), item.SpiSetMode);
                    undo.Add(() => Win32Interop.SpiSetInt(set, old, item.SpiSetMode));
                    break;
                }

                case "api":
                {
                    string old = ApiBackends.Read(item.ApiOrCommand);
                    ApiBackends.Write(item.ApiOrCommand, change.NewValue);
                    if (old != null) undo.Add(() => ApiBackends.Write(item.ApiOrCommand, old));
                    break;
                }

                case "provider":
                {
                    var old = DataProviders.WriteRows(item.Provider, change.RowValues);
                    if (old.Count > 0) undo.Add(() => DataProviders.WriteRows(item.Provider, old));
                    break;
                }

                case "nls":
                {
                    int lcType = ParseInt(item.ApiOrCommand);
                    string old = Win32Interop.GetLocaleValue(lcType);
                    Win32Interop.SetLocaleValue(lcType, change.NewValue);
                    undo.Add(() => Win32Interop.SetLocaleValue(lcType, old));
                    break;
                }

                default:
                    throw new NotSupportedException("Backend '" + item.BackendType + "' cannot be written.");
            }
        }

        private sealed class RegistryWrite
        {
            public RegistryHive Hive;
            public RegistryView View;
            public string Path, Name, Value, ViewName;
            public RegistryValueKind Kind;
        }

        private static List<RegistryWrite> BuildRegistryWrites(PendingChange change)
        {
            var item = change.Item;
            var hive = RegistryService.ParseHive(item.RegistryHive);
            var view = RegistryService.ResolveView(item.RegistryView);
            var kind = RegistryService.ParseKind(item.ValueKind);

            string value = change.NewValue ?? string.Empty;
            if (item.EmptyDeletes && value.Length == 0) value = RegistryService.DeleteSentinel;

            if (item.BitMask.HasValue)
            {
                string raw = RegistryService.ReadString(hive, item.RegistryPath, item.ValueName, view) ?? item.DefaultValue ?? "0";
                ValueComparer.TryParseNumber(raw, out long current);
                bool on = ValueComparer.Equal(value, item.OnValue);
                current = on ? current | item.BitMask.Value : current & ~item.BitMask.Value;
                value = current.ToString(CultureInfo.InvariantCulture);
            }

            var writes = new List<RegistryWrite>
            {
                new RegistryWrite { Hive = hive, View = view, ViewName = item.RegistryView, Path = item.RegistryPath, Name = item.ValueName, Value = value, Kind = kind }
            };
            foreach (var mirror in item.MirrorPaths ?? new List<string>())
                writes.Add(new RegistryWrite { Hive = hive, View = view, ViewName = item.RegistryView, Path = mirror, Name = item.ValueName, Value = value, Kind = kind });
            if (change.Option?.AlsoSet != null)
            {
                foreach (var extra in change.Option.AlsoSet)
                {
                    writes.Add(new RegistryWrite
                    {
                        Hive = hive, View = view, ViewName = item.RegistryView, Path = item.RegistryPath, Name = extra.Name,
                        Value = extra.Value, Kind = RegistryService.ParseKind(extra.Kind ?? item.ValueKind)
                    });
                }
            }
            return writes;
        }

        private static Tuple<string, string> BuildCommand(PendingChange change)
        {
            var item = change.Item;
            string arg = change.Option?.Arg;
            if (arg == null && item.Control == "checkbox")
                arg = ValueComparer.Equal(change.NewValue, item.OnValue) ? item.OnArg : item.OffArg;
            arg = arg ?? change.NewValue ?? string.Empty;
            if (!Regex.IsMatch(arg, @"^[A-Za-z0-9 ,._:\-]*$"))
                throw new InvalidOperationException("Invalid command argument.");

            string command = (item.WriteCommand ?? string.Empty).Replace("{arg}", arg);
            int space = command.IndexOf(' ');
            return space < 0 ? Tuple.Create(command, string.Empty) : Tuple.Create(command.Substring(0, space), command.Substring(space + 1));
        }

        private static IEnumerable<ElevatedOperation> BuildElevatedOperations(PendingChange change)
        {
            switch (change.Item.BackendKey)
            {
                case "registry":
                    return BuildRegistryWrites(change).Select(w => new ElevatedOperation
                    {
                        Kind = w.Value == RegistryService.DeleteSentinel ? "reg_delete" : "reg_set",
                        Hive = RegistryService.HiveName(w.Hive),
                        Path = w.Path,
                        Name = w.Name,
                        Value = w.Value,
                        ValueKind = w.Kind.ToString(),
                        View = w.ViewName
                    });
                case "command":
                {
                    var cmd = BuildCommand(change);
                    return new[] { new ElevatedOperation { Kind = "run", Exe = cmd.Item1, Args = cmd.Item2 } };
                }
                default:
                    throw new NotSupportedException("Backend '" + change.Item.BackendType + "' cannot be elevated.");
            }
        }

        // =====================================================================================
        //  Actions (control = "action")
        // =====================================================================================

        /// <summary>
        /// Executes an action spec and returns a status message. Specs:
        ///   launch:&lt;path&gt;|&lt;args&gt;    elevated:&lt;tool.exe&gt;|&lt;args&gt;    elevated:restore_point    api:&lt;Name&gt;
        /// </summary>
        public static string ExecuteAction(string spec)
        {
            spec = spec ?? string.Empty;
            int colon = spec.IndexOf(':');
            string kind = colon < 0 ? spec : spec.Substring(0, colon);
            string body = colon < 0 ? string.Empty : spec.Substring(colon + 1);
            string target = body, args = string.Empty;
            int bar = body.IndexOf('|');
            if (bar >= 0) { target = body.Substring(0, bar); args = body.Substring(bar + 1); }

            switch (kind)
            {
                case "launch":
                    return Launch(target, args);

                case "elevated":
                {
                    ElevatedOperation op = target == "restore_point"
                        ? new ElevatedOperation { Kind = "restore_point", Value = "Classic Control Panel restore point" }
                        : new ElevatedOperation { Kind = "run", Exe = target, Args = args, ShowWindow = true };
                    var r = UacHelper.RunElevated(new List<ElevatedOperation> { op });
                    if (r.Cancelled) return r.Message;
                    return r.Success ? "Completed successfully." : (r.Message ?? "The operation failed.");
                }

                case "api":
                    return ApiBackends.Invoke(target);

                default:
                    return "Unknown action.";
            }
        }

        public static string Launch(string path, string args)
        {
            string full = Environment.ExpandEnvironmentVariables(path ?? string.Empty);
            if (!File.Exists(full)) return "This tool is not installed on this computer.";
            Process.Start(new ProcessStartInfo(full, Environment.ExpandEnvironmentVariables(args ?? string.Empty)) { UseShellExecute = true });
            return null;
        }

        /// <summary>Runs a per-row action from an info_list table. Returns a status message.</summary>
        public static string ExecuteRowAction(RowAction action)
        {
            switch (action.Kind)
            {
                case "launch":
                    return Launch(action.Payload, action.Payload2);
                case "cred_delete":
                    Win32Interop.DeleteCredential(action.Payload, uint.Parse(action.Payload2, CultureInfo.InvariantCulture));
                    return "The credential was removed.";
                case "uninstall":
                    StartUninstaller(action.Payload);
                    return null;
                case "elevated_run":
                {
                    var r = UacHelper.RunElevated(new List<ElevatedOperation>
                    {
                        new ElevatedOperation { Kind = "run", Exe = action.Payload, Args = action.Payload2, ShowWindow = true }
                    });
                    return r.Success ? "Completed. A restart may be required." : r.Message;
                }
                default:
                    return "Unknown action.";
            }
        }

        private static void StartUninstaller(string commandLine)
        {
            string exe, args;
            commandLine = commandLine.Trim();
            if (commandLine.StartsWith("\""))
            {
                int end = commandLine.IndexOf('"', 1);
                exe = commandLine.Substring(1, end - 1);
                args = commandLine.Substring(end + 1).Trim();
            }
            else
            {
                int idx = commandLine.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                exe = idx > 0 ? commandLine.Substring(0, idx + 4) : commandLine;
                args = idx > 0 ? commandLine.Substring(idx + 4).Trim() : string.Empty;
            }
            // MsiExec /I{GUID} opens the maintenance UI; /X{GUID} is the uninstall verb.
            if (Path.GetFileName(exe).Equals("MsiExec.exe", StringComparison.OrdinalIgnoreCase))
                args = Regex.Replace(args, @"/I\s*\{", "/X{", RegexOptions.IgnoreCase);
            Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(exe), args) { UseShellExecute = true });
        }

        internal static int ParseInt(string s)
        {
            ValueComparer.TryParseNumber(s, out long v);
            return unchecked((int)v);
        }
    }

    /// <summary>Named API-backed settings (backend_type "api").</summary>
    public static class ApiBackends
    {
        public static string Read(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name.StartsWith("PowerAC:") || name.StartsWith("PowerDC:"))
            {
                var p = name.Split(':');
                return Win32Interop.ReadPowerValue(new Guid(p[1]), new Guid(p[2]), p[0] == "PowerAC").ToString(CultureInfo.InvariantCulture);
            }
            if (name.StartsWith("ServiceStatus:")) return DataProviders.ServiceStatus(name.Substring(14));

            switch (name)
            {
                case "CaretBlinkTime": return Win32Interop.GetCaretBlinkTime().ToString(CultureInfo.InvariantCulture);
                case "DoubleClickTime": return Win32Interop.GetDoubleClickTime().ToString(CultureInfo.InvariantCulture);
                case "MouseButtonSwap": return Win32Interop.GetMouseButtonsSwapped() ? "1" : "0";
                case "MousePrecision": return Win32Interop.GetEnhancePointerPrecision() ? "1" : "0";
                case "TaskbarAutoHide": return Win32Interop.GetTaskbarAutoHide() ? "1" : "0";
                case "ActivePowerScheme": return Win32Interop.GetActivePowerScheme().ToString("D");
                case "DefaultPrinter": return Win32Interop.GetDefaultPrinter();
                case "UserLocation": return Win32Interop.GetUserLocationName();
                case "OsVersion": return CapabilityProbe.ProductName + " " + CapabilityProbe.VersionLabel + " (" + CapabilityProbe.VersionString + ")";
                default: return null;
            }
        }

        public static void Write(string name, string value)
        {
            if (name.StartsWith("PowerAC:") || name.StartsWith("PowerDC:"))
            {
                var p = name.Split(':');
                Win32Interop.WritePowerValue(new Guid(p[1]), new Guid(p[2]), p[0] == "PowerAC", (uint)SettingsBackend.ParseInt(value));
                return;
            }
            switch (name)
            {
                case "CaretBlinkTime": Win32Interop.SetCaretBlinkTime(SettingsBackend.ParseInt(value)); break;
                case "DoubleClickTime": Win32Interop.SetDoubleClickTime(SettingsBackend.ParseInt(value)); break;
                case "MouseButtonSwap": Win32Interop.SetMouseButtonsSwapped(value == "1"); break;
                case "MousePrecision": Win32Interop.SetEnhancePointerPrecision(value == "1"); break;
                case "TaskbarAutoHide": Win32Interop.SetTaskbarAutoHide(value == "1"); break;
                case "ActivePowerScheme": Win32Interop.SetActivePowerScheme(new Guid(value)); break;
                case "DefaultPrinter": Win32Interop.SetDefaultPrinter(value); break;
                default: throw new NotSupportedException("The setting '" + name + "' is read-only.");
            }
        }

        public static string Invoke(string name)
        {
            switch (name)
            {
                case "FlushDns":
                    return Win32Interop.FlushDnsCache() ? "Successfully flushed the DNS resolver cache." : "Could not flush the DNS resolver cache.";

                case "ResyncTime":
                {
                    var r = UacHelper.RunElevated(new List<ElevatedOperation>
                    {
                        new ElevatedOperation { Kind = "service_start", Name = "w32time" },
                        new ElevatedOperation { Kind = "run", Exe = "w32tm.exe", Args = "/resync /force" }
                    });
                    return r.Success ? "The clock was successfully synchronized." : r.Message;
                }

                case "SpeakPreview":
                {
                    // SAPI through late-bound COM (no extra assemblies).
                    var type = Type.GetTypeFromProgID("SAPI.SpVoice");
                    if (type == null) return "Speech is not available on this computer.";
                    object voice = Activator.CreateInstance(type);
                    try
                    {
                        type.InvokeMember("Speak", System.Reflection.BindingFlags.InvokeMethod, null, voice,
                            new object[] { "You have selected this voice as the default voice.", 0 });
                    }
                    finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(voice); }
                    return null;
                }

                default:
                    return "Unknown action.";
            }
        }
    }
}
