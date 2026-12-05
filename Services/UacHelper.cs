using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.ServiceProcess;
using System.Text;
using ClassicControlPanel.Models;

namespace ClassicControlPanel.Services
{
    public sealed class ElevationResult
    {
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public int ExitCode { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// Self-elevation for HKLM / service / system-tool mutations. The current process stays at
    /// medium integrity; a "runas" child of this same executable performs a validated, whitelisted
    /// list of operations passed on its command line (never through a writable file) and exits.
    /// </summary>
    public static class UacHelper
    {
        public const string ElevatedSwitch = "--elevated-apply";
        private const int ERROR_CANCELLED = 1223;

        /// <summary>System32 tools this app may run. wmic.exe and msdt.exe are deliberately absent.</summary>
        public static readonly string[] AllowedTools =
        {
            "netsh.exe", "powercfg.exe", "w32tm.exe", "reagentc.exe", "sfc.exe", "dism.exe", "tzutil.exe", "winsat.exe"
        };

        private static readonly string[] AllowedServices = { "w32time" };

        public static bool IsElevated => CapabilityProbe.IsElevated;

        public static string ExecutablePath => Assembly.GetExecutingAssembly().Location;

        // ---- Parent side ----------------------------------------------------------------------------

        /// <summary>Runs the operations elevated (prompting for UAC unless already elevated). Blocking: call off the UI thread.</summary>
        public static ElevationResult RunElevated(IList<ElevatedOperation> operations)
        {
            if (operations == null || operations.Count == 0) return new ElevationResult { Success = true };

            if (IsElevated)
            {
                int code = ExecuteOperations(operations, out string error);
                return new ElevationResult { Success = code == 0, ExitCode = code, Message = error };
            }

            string payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(Serialize(operations)));
            var psi = new ProcessStartInfo(ExecutablePath, ElevatedSwitch + " " + payload)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            try
            {
                using (var process = Process.Start(psi))
                {
                    if (process == null) return new ElevationResult { Message = "The elevated helper did not start." };
                    process.WaitForExit();
                    int code = process.ExitCode;
                    return new ElevationResult { Success = code == 0, ExitCode = code, Message = DescribeExitCode(code, operations) };
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
            {
                return new ElevationResult { Cancelled = true, Message = "Administrator permission was not granted. No changes were made." };
            }
            catch (Win32Exception ex)
            {
                return new ElevationResult { Message = ex.Message };
            }
        }

        /// <summary>Restarts the whole application elevated. Returns false if the user declined.</summary>
        public static bool RestartElevated(string arguments = null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(ExecutablePath, arguments ?? string.Empty) { UseShellExecute = true, Verb = "runas" });
                return true;
            }
            catch (Win32Exception) { return false; }
        }

        private static string DescribeExitCode(int code, IList<ElevatedOperation> ops)
        {
            if (code == 0) return null;
            if (code >= 100 && code - 100 < ops.Count) return "Failed: " + ops[code - 100].Describe() + ".";
            if (code == 2) return "The elevated helper rejected the request.";
            return "The elevated helper failed (exit code " + code + ").";
        }

        // ---- Child side -------------------------------------------------------------------------------

        /// <summary>Entry point for the elevated child process. Returns the process exit code.</summary>
        public static int RunFromCommandLine(string payload)
        {
            if (!IsElevated) return 2;
            List<ElevatedOperation> ops;
            try
            {
                var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
                ops = Deserialize(json);
            }
            catch { return 2; }
            return ExecuteOperations(ops, out _);
        }

        /// <summary>Executes operations in-process. Returns 0, or 100 + index of the first failure.</summary>
        public static int ExecuteOperations(IList<ElevatedOperation> ops, out string error)
        {
            error = null;
            var journal = new List<RegistrySnapshot>();
            for (int i = 0; i < ops.Count; i++)
            {
                try
                {
                    Execute(ops[i], journal);
                }
                catch (Exception ex)
                {
                    error = ops[i].Describe() + ": " + ex.Message;
                    RegistryService.Rollback(journal);
                    return 100 + i;
                }
            }
            return 0;
        }

        private static void Execute(ElevatedOperation op, List<RegistrySnapshot> journal)
        {
            switch (op.Kind)
            {
                case "reg_set":
                case "reg_delete":
                {
                    var hive = RegistryService.ParseHive(op.Hive);
                    if (hive != Microsoft.Win32.RegistryHive.LocalMachine && hive != Microsoft.Win32.RegistryHive.CurrentUser)
                        throw new InvalidOperationException("Hive not allowed.");
                    var value = op.Kind == "reg_delete" ? RegistryService.DeleteSentinel : op.Value;
                    journal.Add(RegistryService.Write(hive, op.Path, op.Name, value,
                        RegistryService.ParseKind(op.ValueKind), RegistryService.ResolveView(op.View)));
                    break;
                }
                case "run":
                {
                    int code = SystemTools.Run(op.Exe, op.Args, op.ShowWindow);
                    if (code != 0 && !op.IgnoreExitCode)
                        throw new InvalidOperationException(op.Exe + " exited with code " + code + ".");
                    break;
                }
                case "set_time":
                {
                    var when = DateTime.ParseExact(op.Value, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                    Win32Interop.SetSystemLocalTime(when);
                    break;
                }
                case "restore_point":
                    CreateRestorePoint(string.IsNullOrEmpty(op.Value) ? "Classic Control Panel" : op.Value);
                    break;
                case "service_start":
                {
                    if (!AllowedServices.Contains(op.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Service not allowed.");
                    using (var sc = new ServiceController(op.Name))
                    {
                        if (sc.Status != ServiceControllerStatus.Running)
                        {
                            sc.Start();
                            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                        }
                    }
                    break;
                }
                case "user_create":
                    UserAccountService.CreateAccount(op.Name, op.Value == "admin");
                    break;
                case "user_delete":
                    UserAccountService.DeleteAccount(op.Name);
                    break;
                case "user_fullname":
                    UserAccountService.SetFullName(op.Name, op.Value ?? string.Empty);
                    break;
                case "user_admin":
                    UserAccountService.SetAdministrator(op.Name, op.Value == "1");
                    break;
                default:
                    throw new InvalidOperationException("Unknown operation " + op.Kind);
            }
        }

        private static void CreateRestorePoint(string description)
        {
            using (var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null))
            {
                var input = cls.GetMethodParameters("CreateRestorePoint");
                input["Description"] = description;
                input["RestorePointType"] = 12;   // MODIFY_SETTINGS
                input["EventType"] = 100;         // BEGIN_SYSTEM_CHANGE
                var output = cls.InvokeMethod("CreateRestorePoint", input, null);
                uint rv = Convert.ToUInt32(output?["ReturnValue"] ?? 0u);
                if (rv != 0) throw new Win32Exception((int)rv);
            }
        }

        // ---- Serialization ------------------------------------------------------------------------------

        private static string Serialize(IList<ElevatedOperation> ops)
        {
            var serializer = new DataContractJsonSerializer(typeof(List<ElevatedOperation>));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, ops.ToList());
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static List<ElevatedOperation> Deserialize(string json)
        {
            var serializer = new DataContractJsonSerializer(typeof(List<ElevatedOperation>));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return (List<ElevatedOperation>)serializer.ReadObject(ms);
        }
    }

    /// <summary>Runs whitelisted System32 binaries (netsh, powercfg, w32tm, reagentc, sfc, dism, tzutil, winsat).</summary>
    public static class SystemTools
    {
        public static string Resolve(string exe)
        {
            string name = Path.GetFileName(exe ?? string.Empty);
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
            if (!UacHelper.AllowedTools.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(name + " is not an allowed system tool.");

            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            // A 32-bit process on 64-bit Windows must use Sysnative to reach the real System32.
            string system = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
                ? Path.Combine(windows, "Sysnative")
                : Environment.SystemDirectory;
            return Path.Combine(system, name);
        }

        public static int Run(string exe, string args, bool showWindow)
        {
            var psi = new ProcessStartInfo(Resolve(exe), args ?? string.Empty)
            {
                UseShellExecute = false,
                CreateNoWindow = !showWindow,
                WindowStyle = showWindow ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden
            };
            using (var p = Process.Start(psi))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        public static string RunCapture(string exe, string args, out int exitCode)
        {
            var psi = new ProcessStartInfo(Resolve(exe), args ?? string.Empty)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            };
            using (var p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                exitCode = p.ExitCode;
                return output;
            }
        }
    }
}
