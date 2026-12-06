using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.ServiceProcess;
using ClassicControlPanel.Models;
using Microsoft.Win32;

namespace ClassicControlPanel.Services
{
    /// <summary>
    /// Dynamic option lists (options_provider) and read-only tables (info_list provider).
    /// All methods block; callers run them via Task.Run.
    /// </summary>
    public static class DataProviders
    {
        // =====================================================================================
        //  WMI helpers (System.Management; never wmic.exe)
        // =====================================================================================

        public static List<ManagementBaseObject> Query(string scope, string wql, int timeoutSeconds = 30)
        {
            var options = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(timeoutSeconds), ReturnImmediately = true };
            using (var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql), options))
            using (var results = searcher.Get())
            {
                return results.Cast<ManagementBaseObject>().ToList();
            }
        }

        /// <summary>"scope|WQL|property" → first value as string.</summary>
        public static string QueryWmiScalar(string spec)
        {
            var parts = (spec ?? string.Empty).Split('|');
            if (parts.Length < 3) return null;
            var first = Query(parts[0], parts[1]).FirstOrDefault();
            return first == null ? null : Prop(first, parts[2]);
        }

        public static string Prop(ManagementBaseObject o, string name)
        {
            try
            {
                var v = o[name];
                if (v == null) return string.Empty;
                if (v is string[] arr) return string.Join(", ", arr);
                return Convert.ToString(v, CultureInfo.CurrentCulture);
            }
            catch (ManagementException) { return string.Empty; }
        }

        public static string FormatDmtfDate(string dmtf)
        {
            if (string.IsNullOrEmpty(dmtf)) return string.Empty;
            try { return ManagementDateTimeConverter.ToDateTime(dmtf).ToString("g", CultureInfo.CurrentCulture); }
            catch { return dmtf; }
        }

        // =====================================================================================
        //  Option providers
        // =====================================================================================

        public static List<OptionDefinition> GetOptions(string provider)
        {
            if (provider != null && provider.StartsWith("AutoplayHandlers:", StringComparison.Ordinal))
                return AutoplayOptions(provider.Substring(17));

            switch (provider)
            {
                case "PowerSchemes":
                    return Win32Interop.EnumeratePowerSchemes()
                        .Select(s => new OptionDefinition { Label = s.Name, Value = s.Id.ToString("D") }).ToList();

                case "Printers":
                    return System.Drawing.Printing.PrinterSettings.InstalledPrinters.Cast<string>()
                        .OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase)
                        .Select(p => new OptionDefinition { Label = p, Value = p }).ToList();

                case "ScreenSavers":
                {
                    var list = new List<OptionDefinition> { new OptionDefinition { Label = "(None)", Value = "" } };
                    foreach (var file in SafeFiles(Environment.SystemDirectory, "*.scr"))
                    {
                        string label = Path.GetFileNameWithoutExtension(file);
                        try
                        {
                            var desc = FileVersionInfo.GetVersionInfo(file).FileDescription;
                            if (!string.IsNullOrWhiteSpace(desc)) label = desc.Replace(" Screen Saver", string.Empty).Replace(" screen saver", string.Empty);
                        }
                        catch { }
                        list.Add(new OptionDefinition { Label = label, Value = file });
                    }
                    return list;
                }

                case "SpeechVoices":
                {
                    var list = new List<OptionDefinition>();
                    const string tokens = @"SOFTWARE\Microsoft\Speech\Voices\Tokens";
                    foreach (var name in RegistryService.GetSubKeyNames(RegistryHive.LocalMachine, tokens, RegistryService.NativeView))
                    {
                        var label = RegistryService.ReadString(RegistryHive.LocalMachine, tokens + "\\" + name, "", RegistryService.NativeView) ?? name;
                        list.Add(new OptionDefinition { Label = label, Value = @"HKEY_LOCAL_MACHINE\" + tokens + "\\" + name });
                    }
                    return list;
                }

                case "TimeZones":
                    return TimeZoneInfo.GetSystemTimeZones()
                        .Select(z => new OptionDefinition { Label = z.DisplayName, Value = z.Id }).ToList();

                default:
                    return new List<OptionDefinition>();
            }
        }

        // ---- AutoPlay ------------------------------------------------------------------------------

        private const string AutoplayRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers";

        /// <summary>Events whose content can also just be opened in a folder (Windows 7 offers "Open folder to view files").</summary>
        private static readonly string[] OpenFolderEvents =
        {
            "ShowPicturesOnArrival", "PlayVideoFilesOnArrival", "PlayMusicFilesOnArrival", "MixedContentOnArrival", "AutorunINFLegacyArrival"
        };

        /// <summary>
        /// The handlers registered for one AutoPlay event (HKLM and HKCU EventHandlers\&lt;event&gt;), labelled like Windows 7:
        /// "&lt;Action&gt; using &lt;Provider&gt;", then "Take no action" and "Ask me every time". "" = no choice made yet.
        /// </summary>
        private static List<OptionDefinition> AutoplayOptions(string eventName)
        {
            var names = new List<string>();
            if (eventName == "AutorunINFLegacyArrival") names.Add("MSAutoRun");
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                names.AddRange(RegistryService.GetValueNames(hive, AutoplayRoot + @"\EventHandlers\" + eventName, RegistryService.NativeView));
            if (OpenFolderEvents.Contains(eventName)) names.Add("MSOpenFolder");

            var list = new List<OptionDefinition> { new OptionDefinition { Label = "Choose a default", Value = string.Empty } };
            foreach (var handler in names.Where(n => n.Length > 0 && n != "MSTakeNoAction" && n != "MSPromptEachTime").Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string label = AutoplayHandlerLabel(handler, true);
                if (label != null) list.Add(new OptionDefinition { Label = label, Value = handler });
            }
            list.Add(new OptionDefinition { Label = AutoplayHandlerLabel("MSTakeNoAction", false) ?? "Take no action", Value = "MSTakeNoAction" });
            list.Add(new OptionDefinition { Label = AutoplayHandlerLabel("MSPromptEachTime", false) ?? "Ask me every time", Value = "MSPromptEachTime" });
            return list;
        }

        private static string AutoplayHandlerLabel(string handler, bool withProvider)
        {
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                string path = AutoplayRoot + @"\Handlers\" + handler;
                string action = Indirect(RegistryService.ReadString(hive, path, "Action", RegistryService.NativeView));
                if (string.IsNullOrWhiteSpace(action) || action == "-") continue;
                string provider = Indirect(RegistryService.ReadString(hive, path, "Provider", RegistryService.NativeView));
                // Some handlers carry a placeholder provider such as "<AutoRun>"; Windows 7 shows the action alone then.
                bool realProvider = !string.IsNullOrWhiteSpace(provider) && !provider.StartsWith("<", StringComparison.Ordinal) && !action.Contains(provider);
                return withProvider && realProvider
                    ? action + " using " + provider
                    : action;
            }
            return null;
        }

        private static string Indirect(string value) =>
            value == null ? null : Win32Interop.LoadIndirectString(Environment.ExpandEnvironmentVariables(value));

        // =====================================================================================
        //  Editable tables (choice_list): write the changed rows, return the previous values
        // =====================================================================================

        public static Dictionary<string, string> WriteRows(string provider, IDictionary<string, string> values)
        {
            switch (provider)
            {
                case "NotifyIcons": return TrayNotifyService.SetBehaviors(values);
                default: throw new NotSupportedException("The list '" + provider + "' cannot be changed.");
            }
        }

        // =====================================================================================
        //  Table providers
        // =====================================================================================

        public static ProviderTable GetTable(string provider)
        {
            try
            {
                switch (provider)
                {
                    case "SecurityProducts": return SecurityProducts();
                    case "NetworkSummary": return NetworkSummary();
                    case "NetworkAdapters": return NetworkAdapters();
                    case "Devices": return Devices();
                    case "DevicesAndPrinters": return DevicesAndPrinters();
                    case "Keyboards": return SimpleWmi("Win32_Keyboard", "Keyboard", "Description", "Status");
                    case "PointingDevices": return PointingDevices();
                    case "ColorProfiles": return ColorProfiles();
                    case "Credentials": return Credentials();
                    case "InstalledPrograms": return InstalledPrograms();
                    case "InstalledUpdates": return InstalledUpdates();
                    case "WindowsFeatures": return WindowsFeatures();
                    case "DefaultAssociations": return DefaultAssociations();
                    case "Fonts": return Fonts();
                    case "LocalUsers": return LocalUsers();
                    case "AccountTile": return AccountTile();
                    case "NotifyIcons": return TrayNotifyService.GetIcons();
                    case "CurrentUser": return CurrentUser();
                    case "InputLanguages": return InputLanguages();
                    case "AdminTools": return AdminTools();
                    case "WinSAT": return WinSat();
                    case "DefenderStatus": return DefenderStatus();
                    case "BitLockerVolumes": return BitLockerVolumes();
                    case "RestorePoints": return RestorePoints();
                    case "WinRE": return WinRe();
                    default: return new ProviderTable { Message = "Unknown provider: " + provider };
                }
            }
            catch (ManagementException ex) { return new ProviderTable { Message = "Windows Management Instrumentation error: " + ex.Message }; }
            catch (UnauthorizedAccessException) { return AdminRequired(); }
            catch (Exception ex) { return new ProviderTable { Message = ex.Message }; }
        }

        private static ProviderTable AdminRequired() => new ProviderTable
        {
            NeedsElevation = true,
            Message = "Administrator permission is required to view this information."
        };

        private static ProviderTable Table(params string[] headers) =>
            new ProviderTable { Columns = headers.Select(h => new ProviderColumn(h)).ToList() };

        private static ProviderRow Row(params string[] cells) => new ProviderRow { Cells = cells };

        private static ProviderTable SecurityProducts()
        {
            if (CapabilityProbe.IsServer) return new ProviderTable { Message = "Windows Security Center is not available on server editions." };
            var t = Table("Product", "Status", "Definitions");
            foreach (var cls in new[] { "AntiVirusProduct", "AntiSpywareProduct", "FirewallProduct" })
            {
                string group = cls == "AntiVirusProduct" ? "Virus protection" : cls == "AntiSpywareProduct" ? "Spyware and unwanted software protection" : "Network firewall";
                List<ManagementBaseObject> items;
                try { items = Query(@"\\.\root\SecurityCenter2", "SELECT * FROM " + cls); }
                catch (ManagementException) { continue; }
                foreach (var o in items)
                {
                    uint state = 0;
                    uint.TryParse(Prop(o, "productState"), out state);
                    bool enabled = ((state >> 12) & 0xF) == 1 || ((state >> 12) & 0xF) == 3;
                    bool upToDate = ((state >> 4) & 0xF) == 0;
                    t.Rows.Add(new ProviderRow
                    {
                        Group = group,
                        Cells = new[] { Prop(o, "displayName"), enabled ? "On" : "Off", cls == "FirewallProduct" ? "" : upToDate ? "Up to date" : "Out of date" },
                        IsWarning = !enabled || (!upToDate && cls != "FirewallProduct")
                    });
                }
            }
            if (t.Rows.Count == 0) t.Message = "No security products are registered with Windows Security Center.";
            return t;
        }

        private static ProviderTable NetworkSummary()
        {
            var t = Table("Property", "Value");
            var join = Win32Interop.GetJoinInformation();
            var props = IPGlobalProperties.GetIPGlobalProperties();
            t.Rows.Add(Row("Computer name", Environment.MachineName));
            t.Rows.Add(Row(join.Item2 ? "Domain" : "Workgroup", join.Item1));
            if (!string.IsNullOrEmpty(props.DomainName)) t.Rows.Add(Row("DNS suffix", props.DomainName));
            bool online = NetworkInterface.GetIsNetworkAvailable();
            t.Rows.Add(Row("Network available", online ? "Yes" : "No"));
            var active = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();
            t.Rows.Add(Row("Active connections", active.Count == 0 ? "None" : string.Join(", ", active.Select(a => a.Name))));
            var gateways = active.SelectMany(a => a.GetIPProperties().GatewayAddresses).Select(g => g.Address.ToString()).Distinct().ToList();
            if (gateways.Count > 0) t.Rows.Add(Row("Default gateway", string.Join(", ", gateways)));
            var dns = active.SelectMany(a => a.GetIPProperties().DnsAddresses).Select(g => g.ToString()).Distinct().Take(4).ToList();
            if (dns.Count > 0) t.Rows.Add(Row("DNS servers", string.Join(", ", dns)));
            return t;
        }

        private static ProviderTable NetworkAdapters()
        {
            var t = new ProviderTable
            {
                Columns = { new ProviderColumn("Name", 170), new ProviderColumn("Status", 90), new ProviderColumn("Device", 230), new ProviderColumn("IPv4 address", 120), new ProviderColumn("Speed", 80) }
            };
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().OrderBy(n => n.Name))
            {
                if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                string ip = string.Join(", ", n.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString()));
                string speed = n.Speed > 0 ? (n.Speed >= 1000000000 ? (n.Speed / 1000000000.0).ToString("0.#") + " Gbps" : (n.Speed / 1000000).ToString() + " Mbps") : "";
                t.Rows.Add(new ProviderRow
                {
                    Cells = new[] { n.Name, n.OperationalStatus == OperationalStatus.Up ? "Connected" : n.OperationalStatus.ToString(), n.Description, ip, speed },
                    IsWarning = false
                });
            }
            return t;
        }

        private static ProviderTable Devices()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Device", 330), new ProviderColumn("Manufacturer", 170), new ProviderColumn("Status", 160) } };
            List<ManagementBaseObject> items;
            bool hasClass = true;
            try { items = Query(@"\\.\root\CIMV2", "SELECT Name, Manufacturer, PNPClass, ConfigManagerErrorCode, Status FROM Win32_PnPEntity"); }
            catch (ManagementException)
            {
                hasClass = false; // Windows 7 lacks PNPClass
                items = Query(@"\\.\root\CIMV2", "SELECT Name, Manufacturer, ClassGuid, ConfigManagerErrorCode, Status FROM Win32_PnPEntity");
            }
            foreach (var o in items)
            {
                string name = Prop(o, "Name");
                if (string.IsNullOrEmpty(name)) continue;
                string group = hasClass ? Prop(o, "PNPClass") : ClassFromGuid(Prop(o, "ClassGuid"));
                int.TryParse(Prop(o, "ConfigManagerErrorCode"), out int err);
                t.Rows.Add(new ProviderRow
                {
                    Group = string.IsNullOrEmpty(group) ? "Other devices" : group,
                    Cells = new[] { name, Prop(o, "Manufacturer"), err == 0 ? "This device is working properly." : "Problem (code " + err + ")" },
                    IsWarning = err != 0
                });
            }
            t.Rows = t.Rows.OrderBy(r => r.Group, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Cells[0]).ToList();
            return t;
        }

        private static string ClassFromGuid(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            return RegistryService.ReadString(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Class\" + guid, "Class", RegistryService.NativeView);
        }

        private static ProviderTable DevicesAndPrinters()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Name", 330), new ProviderColumn("Status", 200) } };
            string defaultPrinter = Win32Interop.GetDefaultPrinter();
            foreach (var o in Query(@"\\.\root\CIMV2", "SELECT Name, PrinterStatus, WorkOffline FROM Win32_Printer"))
            {
                string name = Prop(o, "Name");
                string status = string.Equals(name, defaultPrinter, StringComparison.OrdinalIgnoreCase) ? "Default printer" : "Ready";
                if (Prop(o, "WorkOffline") == "True") status = "Offline";
                t.Rows.Add(new ProviderRow { Group = "Printers and Faxes", Cells = new[] { name, status } });
            }
            void AddClass(string cls, string group, string nameProp)
            {
                try
                {
                    foreach (var o in Query(@"\\.\root\CIMV2", "SELECT * FROM " + cls))
                        t.Rows.Add(new ProviderRow { Group = group, Cells = new[] { Prop(o, nameProp), Prop(o, "Status") } });
                }
                catch (ManagementException) { }
            }
            AddClass("Win32_DesktopMonitor", "Displays", "Name");
            AddClass("Win32_Keyboard", "Keyboards", "Description");
            AddClass("Win32_PointingDevice", "Mice and other pointing devices", "Name");
            AddClass("Win32_SoundDevice", "Sound devices", "Name");
            return t;
        }

        private static ProviderTable SimpleWmi(string cls, string header, string nameProp, string secondProp)
        {
            var t = Table(header, secondProp);
            foreach (var o in Query(@"\\.\root\CIMV2", "SELECT * FROM " + cls))
                t.Rows.Add(Row(Prop(o, nameProp), Prop(o, secondProp)));
            return t;
        }

        // Mouse ▸ Hardware: name, manufacturer and the Device Manager status line of every pointing device.
        private static ProviderTable PointingDevices()
        {
            var t = Table("Device", "Manufacturer", "Status");
            foreach (var o in Query(@"\\.\root\CIMV2", "SELECT Name, Manufacturer, ConfigManagerErrorCode FROM Win32_PointingDevice"))
            {
                string code = Prop(o, "ConfigManagerErrorCode");
                string status = string.IsNullOrEmpty(code) ? "" :
                                code == "0" ? "This device is working properly." : "This device has a problem (Code " + code + ").";
                t.Rows.Add(Row(Prop(o, "Name"), Prop(o, "Manufacturer"), status));
            }
            return t;
        }
        private static ProviderTable ColorProfiles()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Profile", 300), new ProviderColumn("Size", 80), new ProviderColumn("Modified", 140) } };
            string dir = Path.Combine(Environment.SystemDirectory, @"spool\drivers\color");
            foreach (var f in SafeFiles(dir, "*.ic?").OrderBy(f => f))
            {
                var fi = new FileInfo(f);
                t.Rows.Add(Row(fi.Name, (fi.Length / 1024.0).ToString("0.#") + " KB", fi.LastWriteTime.ToString("d")));
            }
            if (t.Rows.Count == 0) t.Message = "No color profiles are installed.";
            return t;
        }

        private static ProviderTable Credentials()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Internet or network address", 330), new ProviderColumn("User name", 170), new ProviderColumn("Modified", 120) } };
            foreach (var c in Win32Interop.EnumerateCredentials().OrderBy(c => c.Target))
            {
                string group;
                switch (c.Type)
                {
                    case 1: group = "Generic Credentials"; break;
                    case 2: case 4: group = "Windows Credentials"; break;
                    case 3: case 5: group = "Certificate-Based Credentials"; break;
                    default: group = "Other Credentials"; break;
                }
                t.Rows.Add(new ProviderRow
                {
                    Group = group,
                    Cells = new[] { c.Target, c.UserName, c.LastWritten == DateTime.MinValue ? "" : c.LastWritten.ToString("d") },
                    Actions =
                    {
                        new RowAction { Label = "Remove", Kind = "cred_delete", Payload = c.Target, Payload2 = c.Type.ToString(CultureInfo.InvariantCulture),
                                        Confirm = "Are you sure you want to permanently delete this credential?\n\n" + c.Target }
                    }
                });
            }
            if (t.Rows.Count == 0) t.Message = "No credentials are stored for your account.";
            return t;
        }

        private static ProviderTable InstalledPrograms()
        {
            var t = new ProviderTable
            {
                Columns = { new ProviderColumn("Name", 300), new ProviderColumn("Publisher", 180), new ProviderColumn("Installed On", 90), new ProviderColumn("Size", 70), new ProviderColumn("Version", 110) }
            };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            var sources = new List<Tuple<RegistryHive, RegistryView>>
            {
                Tuple.Create(RegistryHive.LocalMachine, RegistryService.NativeView),
                Tuple.Create(RegistryHive.CurrentUser, RegistryService.NativeView)
            };
            if (Environment.Is64BitOperatingSystem) sources.Insert(1, Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32));

            foreach (var src in sources)
            {
                using (var root = RegistryKey.OpenBaseKey(src.Item1, src.Item2))
                using (var key = root.OpenSubKey(path))
                {
                    if (key == null) continue;
                    foreach (var sub in key.GetSubKeyNames())
                    {
                        using (var app = key.OpenSubKey(sub))
                        {
                            if (app == null) continue;
                            var name = app.GetValue("DisplayName") as string;
                            if (string.IsNullOrWhiteSpace(name)) continue;
                            if (app.GetValue("SystemComponent") is int sc && sc == 1) continue;
                            if (app.GetValue("ParentKeyName") != null) continue;
                            if (!seen.Add(name + "|" + (app.GetValue("DisplayVersion") as string))) continue;

                            string size = app.GetValue("EstimatedSize") is int kb && kb > 0
                                ? (kb >= 1024 ? (kb / 1024.0).ToString("0.#") + " MB" : kb + " KB") : "";
                            string date = app.GetValue("InstallDate") as string ?? "";
                            if (date.Length == 8 && DateTime.TryParseExact(date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                                date = d.ToString("d");

                            var row = new ProviderRow
                            {
                                Cells = new[] { name, app.GetValue("Publisher") as string ?? "", date, size, app.GetValue("DisplayVersion") as string ?? "" }
                            };
                            var uninstall = app.GetValue("UninstallString") as string;
                            if (!string.IsNullOrWhiteSpace(uninstall) && !(app.GetValue("NoRemove") is int nr && nr == 1))
                                row.Actions.Add(new RowAction { Label = "Uninstall", Kind = "uninstall", Payload = uninstall, Confirm = "Are you sure you want to uninstall " + name + "?" });
                            t.Rows.Add(row);
                        }
                    }
                }
            }
            t.Rows = t.Rows.OrderBy(r => r.Cells[0], StringComparer.CurrentCultureIgnoreCase).ToList();
            return t;
        }

        private static ProviderTable InstalledUpdates()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Update", 140), new ProviderColumn("Description", 220), new ProviderColumn("Installed On", 110) } };
            foreach (var o in Query(@"\\.\root\CIMV2", "SELECT HotFixID, Description, InstalledOn FROM Win32_QuickFixEngineering"))
                t.Rows.Add(Row(Prop(o, "HotFixID"), Prop(o, "Description"), Prop(o, "InstalledOn")));
            t.Rows = t.Rows.OrderByDescending(r => r.Cells[0]).ToList();
            return t;
        }

        private static ProviderTable WindowsFeatures()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Feature", 360), new ProviderColumn("State", 90) } };
            foreach (var o in Query(@"\\.\root\CIMV2", "SELECT Name, Caption, InstallState FROM Win32_OptionalFeature"))
            {
                string name = Prop(o, "Name");
                int.TryParse(Prop(o, "InstallState"), out int state);
                string caption = Prop(o, "Caption");
                var row = new ProviderRow { Cells = new[] { string.IsNullOrEmpty(caption) ? name : caption, state == 1 ? "On" : state == 2 ? "Off" : state == 3 ? "Absent" : "Unknown" } };
                if (state == 1)
                    row.Actions.Add(new RowAction { Label = "Turn off", Kind = "elevated_run", Payload = "dism.exe", Payload2 = "/Online /Disable-Feature /FeatureName:" + name + " /NoRestart", RequiresAdmin = true });
                else if (state == 2)
                    row.Actions.Add(new RowAction { Label = "Turn on", Kind = "elevated_run", Payload = "dism.exe", Payload2 = "/Online /Enable-Feature /FeatureName:" + name + " /All /NoRestart", RequiresAdmin = true });
                t.Rows.Add(row);
            }
            t.Rows = t.Rows.OrderBy(r => r.Cells[0], StringComparer.CurrentCultureIgnoreCase).ToList();
            return t;
        }

        private static ProviderTable DefaultAssociations()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Name", 90), new ProviderColumn("Current default", 260), new ProviderColumn("Program ID", 220) } };
            var exts = new[] { ".htm", ".html", ".pdf", ".txt", ".jpg", ".png", ".gif", ".mp3", ".mp4", ".zip", ".xml" };
            foreach (var ext in exts)
            {
                string progId = RegistryService.ReadString(RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\UserChoice", "ProgId", RegistryService.NativeView)
                    ?? RegistryService.ReadString(RegistryHive.ClassesRoot, ext, "", RegistryService.NativeView) ?? "";
                t.Rows.Add(new ProviderRow { Group = "File types", Cells = new[] { ext, ProgIdName(progId), progId } });
            }
            foreach (var proto in new[] { "http", "https", "mailto", "ftp" })
            {
                string progId = RegistryService.ReadString(RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\" + proto + @"\UserChoice", "ProgId", RegistryService.NativeView) ?? "";
                t.Rows.Add(new ProviderRow { Group = "Protocols", Cells = new[] { proto.ToUpperInvariant(), ProgIdName(progId), progId } });
            }
            return t;
        }

        private static string ProgIdName(string progId)
        {
            if (string.IsNullOrEmpty(progId)) return "(not set)";
            string app = RegistryService.ReadString(RegistryHive.ClassesRoot, progId + @"\Application", "ApplicationName", RegistryService.NativeView);
            if (!string.IsNullOrEmpty(app)) return Win32Interop.LoadIndirectString(app);
            string friendly = RegistryService.ReadString(RegistryHive.ClassesRoot, progId, "FriendlyTypeName", RegistryService.NativeView);
            if (!string.IsNullOrEmpty(friendly)) return Win32Interop.LoadIndirectString(friendly);
            return RegistryService.ReadString(RegistryHive.ClassesRoot, progId, "", RegistryService.NativeView) ?? progId;
        }

        private static ProviderTable Fonts()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Font", 220), new ProviderColumn("Preview", 360, isFontPreview: true) } };
            foreach (var family in System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(f => f))
                t.Rows.Add(new ProviderRow { Cells = new[] { family, "" }, FontFamilyName = family, Preview = "The quick brown fox jumps over the lazy dog" });
            return t;
        }

        /// <summary>
        /// "Manage another account": the accounts Windows 7 lists (enabled accounts, plus Guest), each with the tasks
        /// Windows 7 offers for it. The tasks are handled by the view model (they ask for input first).
        /// </summary>
        private static ProviderTable LocalUsers()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Account", 150), new ProviderColumn("User name", 110), new ProviderColumn("Type", 100), new ProviderColumn("Status", 60) } };
            foreach (var a in UserAccountService.GetAccounts().Where(a => !a.IsHidden && (!a.IsDisabled || a.IsGuest)))
            {
                var row = new ProviderRow
                {
                    Cells = new[] { a.DisplayName + (a.IsCurrent ? " (you)" : string.Empty), a.Name, a.IsGuest ? "Guest" : a.TypeText, a.IsDisabled ? "Off" : "Active" }
                };
                if (!a.IsGuest)
                {
                    row.Actions.Add(new RowAction { Label = "Name", Kind = "account", Payload = "rename", Payload2 = a.Name, RequiresAdmin = true });
                    row.Actions.Add(new RowAction { Label = "Type", Kind = "account", Payload = "type", Payload2 = a.Name, RequiresAdmin = true });
                    if (!a.IsCurrent && !a.IsMicrosoftAccount)
                        row.Actions.Add(new RowAction { Label = "Password", Kind = "account", Payload = "password", Payload2 = a.Name, RequiresAdmin = true });
                    if (!a.IsCurrent)
                        row.Actions.Add(new RowAction { Label = "Delete", Kind = "account", Payload = "delete", Payload2 = a.Name, RequiresAdmin = true });
                }
                t.Rows.Add(row);
            }
            return t;
        }

        /// <summary>The account tile of the Windows 7 page: picture, name, account type.</summary>
        private static ProviderTable AccountTile()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Name"), new ProviderColumn("Type") } };
            var current = UserAccountService.GetCurrent();
            if (current == null)
            {
                using (var id = WindowsIdentity.GetCurrent())
                    t.Rows.Add(new ProviderRow { Cells = new[] { id.Name, "Domain account" }, Image = UserAccountService.GetPicture(Environment.UserName) });
                return t;
            }
            t.Rows.Add(new ProviderRow
            {
                Key = current.Name,
                Cells = new[] { current.DisplayName, current.TypeText },
                Detail = current.IsMicrosoftAccount ? "Microsoft account" : null,
                Image = UserAccountService.GetPicture(current.Name)
            });
            return t;
        }

        private static ProviderTable CurrentUser()
        {
            var t = Table("Property", "Value");
            using (var id = WindowsIdentity.GetCurrent())
            {
                var principal = new WindowsPrincipal(id);
                t.Rows.Add(Row("Account", id.Name));
                bool admin = id.Groups != null && id.Groups.Any(g => g.Value == "S-1-5-32-544");
                t.Rows.Add(Row("Account type", admin ? "Administrator" : "Standard user"));
                t.Rows.Add(Row("Running elevated", principal.IsInRole(WindowsBuiltInRole.Administrator) ? "Yes" : "No"));
                t.Rows.Add(Row("Authentication", id.AuthenticationType));
            }
            return t;
        }

        private static ProviderTable InputLanguages()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Language", 200), new ProviderColumn("Keyboard layout", 220) } };
            using (var key = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Preload"))
            {
                if (key == null) return t;
                foreach (var name in key.GetValueNames().OrderBy(n => n.PadLeft(4, '0')))
                {
                    var klid = key.GetValue(name) as string;
                    if (string.IsNullOrEmpty(klid) || klid.Length < 8) continue;
                    string language = klid;
                    try { language = new CultureInfo(int.Parse(klid.Substring(4), NumberStyles.HexNumber)).DisplayName; } catch { }
                    string layoutId = klid;
                    using (var subst = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Substitutes"))
                        layoutId = subst?.GetValue(klid) as string ?? klid;
                    string layout = RegistryService.ReadString(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts\" + layoutId, "Layout Text", RegistryService.NativeView) ?? layoutId;
                    t.Rows.Add(Row(language, layout));
                }
            }
            return t;
        }

        private static ProviderTable AdminTools()
        {
            var t = new ProviderTable { Columns = { new ProviderColumn("Tool", 220), new ProviderColumn("Description", 360) } };
            var tools = new[]
            {
                new[] { "Computer Management", "compmgmt.msc", "Manage disks and use other system tools to manage local or remote computers." },
                new[] { "Disk Cleanup", "cleanmgr.exe", "Free up disk space by removing unnecessary files." },
                new[] { "Disk Management", "diskmgmt.msc", "Create and format hard disk partitions." },
                new[] { "Defragment and Optimize Drives", "dfrgui.exe", "Optimize your drives to help your computer run more efficiently." },
                new[] { "Event Viewer", "eventvwr.msc", "View monitoring and troubleshooting messages from Windows and other programs." },
                new[] { "Local Security Policy", "secpol.msc", "View and modify local security policy." },
                new[] { "Performance Monitor", "perfmon.msc", "Diagnose performance issues and collect performance data." },
                new[] { "Resource Monitor", "resmon.exe", "Monitor the usage and performance of hardware and software resources." },
                new[] { "Services", "services.msc", "Start, stop, and configure Windows services." },
                new[] { "System Configuration", "msconfig.exe", "Perform advanced troubleshooting of startup options." },
                new[] { "System Information", "msinfo32.exe", "Display detailed information about your computer." },
                new[] { "Task Scheduler", "taskschd.msc", "Schedule computer tasks to run automatically." },
                new[] { "Windows Memory Diagnostic", "MdSched.exe", "Check your computer for memory problems." },
                new[] { "Registry Editor", "regedit.exe", "View and edit the system registry." },
            };
            foreach (var tool in tools)
            {
                string path = Path.Combine(Environment.SystemDirectory, tool[1]);
                if (tool[1] == "regedit.exe") path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe");
                if (!File.Exists(path)) continue;
                t.Rows.Add(new ProviderRow
                {
                    Cells = new[] { tool[0], tool[2] },
                    Actions = { new RowAction { Label = "Open", Kind = "launch", Payload = path } }
                });
            }
            return t;
        }

        private static ProviderTable WinSat()
        {
            var t = Table("Component", "Subscore");
            var o = Query(@"\\.\root\CIMV2", "SELECT * FROM Win32_WinSAT").FirstOrDefault();
            if (o == null) return new ProviderTable { Message = "This computer has not been rated." };
            t.Rows.Add(Row("Processor", Prop(o, "CPUScore")));
            t.Rows.Add(Row("Memory (RAM)", Prop(o, "MemoryScore")));
            t.Rows.Add(Row("Graphics", Prop(o, "GraphicsScore")));
            t.Rows.Add(Row("Gaming graphics", Prop(o, "D3DScore")));
            t.Rows.Add(Row("Primary hard disk", Prop(o, "DiskScore")));
            t.Rows.Add(Row("Base score (lowest subscore)", Prop(o, "WinSPRLevel")));
            if (Prop(o, "WinSATAssessmentState") != "1") t.Message = "The assessment may be out of date. Re-run it to refresh the scores.";
            return t;
        }

        private static ProviderTable DefenderStatus()
        {
            var t = Table("Property", "Value");
            ManagementBaseObject o;
            try { o = Query(@"\\.\root\Microsoft\Windows\Defender", "SELECT * FROM MSFT_MpComputerStatus").FirstOrDefault(); }
            catch (ManagementException) { o = null; }
            if (o == null)
                return new ProviderTable { Message = CapabilityProbe.IsWindows8OrLater ? "Microsoft Defender status is not available (another antivirus may be active)." : "Windows Defender on Windows 7 provides antispyware protection only; detailed status is not exposed through WMI." };
            void Add(string label, string prop, bool flag = false)
            {
                string v = Prop(o, prop);
                if (flag) v = v == "True" ? "On" : v == "False" ? "Off" : v;
                t.Rows.Add(new ProviderRow { Cells = new[] { label, v }, IsWarning = flag && v == "Off" });
            }
            Add("Antivirus", "AntivirusEnabled", true);
            Add("Real-time protection", "RealTimeProtectionEnabled", true);
            Add("Behavior monitoring", "BehaviorMonitorEnabled", true);
            Add("Tamper protection", "IsTamperProtected", true);
            Add("Definition version", "AntivirusSignatureVersion");
            t.Rows.Add(Row("Definitions updated", FormatDmtfDate(Prop(o, "AntivirusSignatureLastUpdated"))));
            t.Rows.Add(Row("Last quick scan", FormatDmtfDate(Prop(o, "QuickScanEndTime"))));
            return t;
        }

        private static ProviderTable BitLockerVolumes()
        {
            if (!CapabilityProbe.IsElevated) return AdminRequired();
            var t = new ProviderTable { Columns = { new ProviderColumn("Drive", 80), new ProviderColumn("Protection", 120), new ProviderColumn("Encryption method", 160) } };
            foreach (var o in Query(@"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption", "SELECT * FROM Win32_EncryptableVolume"))
            {
                int.TryParse(Prop(o, "ProtectionStatus"), out int ps);
                int.TryParse(Prop(o, "EncryptionMethod"), out int em);
                string method = em == 0 ? "Not encrypted" : em == 6 ? "XTS-AES 128" : em == 7 ? "XTS-AES 256" : em == 3 || em == 1 ? "AES 128" : em == 4 || em == 2 ? "AES 256" : "Method " + em;
                t.Rows.Add(new ProviderRow { Cells = new[] { Prop(o, "DriveLetter"), ps == 1 ? "On" : ps == 0 ? "Off" : "Unknown", method }, IsWarning = ps != 1 });
            }
            if (t.Rows.Count == 0) t.Message = "No encryptable volumes were found.";
            return t;
        }

        private static ProviderTable RestorePoints()
        {
            if (!CapabilityProbe.IsElevated) return AdminRequired();
            var t = new ProviderTable { Columns = { new ProviderColumn("Date and time", 150), new ProviderColumn("Description", 330), new ProviderColumn("#", 50) } };
            foreach (var o in Query(@"\\.\root\default", "SELECT * FROM SystemRestore"))
                t.Rows.Add(Row(FormatDmtfDate(Prop(o, "CreationTime")), Prop(o, "Description"), Prop(o, "SequenceNumber")));
            t.Rows.Reverse();
            if (t.Rows.Count == 0) t.Message = "No restore points were found. System Protection may be turned off.";
            return t;
        }

        private static ProviderTable WinRe()
        {
            if (!CapabilityProbe.IsElevated) return AdminRequired();
            var t = Table("Property", "Value");
            string output = SystemTools.RunCapture("reagentc.exe", "/info", out _);
            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var key = line.Substring(0, colon).Trim();
                var value = line.Substring(colon + 1).Trim();
                if (key.Length > 0 && key.Length < 60) t.Rows.Add(Row(key, value));
            }
            return t;
        }

        private static IEnumerable<string> SafeFiles(string dir, string pattern)
        {
            try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : new string[0]; }
            catch { return new string[0]; }
        }

        // =====================================================================================
        //  Services / misc
        // =====================================================================================

        public static string ServiceStatus(string name)
        {
            try
            {
                using (var sc = new ServiceController(name))
                    return sc.Status == ServiceControllerStatus.Running ? "Running" : sc.Status.ToString();
            }
            catch (InvalidOperationException) { return "Not installed"; }
        }
    }

    /// <summary>A fixed drive as System Protection lists it: "Local Disk (C:) (System)".</summary>
    public sealed class ProtectionDrive
    {
        public string Name { get; set; }
        /// <summary>"On" / "Off"; empty until the restore configuration is read (functional pass).</summary>
        public string Protection { get; set; } = "";

        public static List<ProtectionDrive> List()
        {
            var list = new List<ProtectionDrive>();
            string systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "";
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        string label = string.IsNullOrEmpty(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel;
                        bool system = string.Equals(d.RootDirectory.FullName, systemRoot, StringComparison.OrdinalIgnoreCase);
                        list.Add(new ProtectionDrive { Name = label + " (" + d.Name.TrimEnd('\\') + ")" + (system ? " (System)" : "") });
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return list;
        }
    }

    /// <summary>Data shown on the System page.</summary>
    public sealed class SystemSummary
    {
        public string Edition { get; set; }
        public string Version { get; set; }
        public string Manufacturer { get; set; }
        public string Model { get; set; }
        public string Rating { get; set; }
        public string Processor { get; set; }
        public string Memory { get; set; }
        public string SystemType { get; set; }
        public string PenTouch { get; set; }
        public string ComputerName { get; set; }
        public string FullComputerName { get; set; }
        public string Description { get; set; }
        public string WorkgroupLabel { get; set; }
        public string Workgroup { get; set; }
        public string Activation { get; set; }
        public string ProductId { get; set; }

        public static SystemSummary Collect()
        {
            var s = new SystemSummary
            {
                Edition = CapabilityProbe.ProductName,
                Version = CapabilityProbe.VersionLabel + "  (OS build " + CapabilityProbe.Build + ")",
                ComputerName = Environment.MachineName,
                SystemType = (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") + " Operating System",
                PenTouch = Win32Interop.IsTouchAvailable() ? "Touch input is available" : "No Pen or Touch Input is available for this Display"
            };

            try
            {
                var props = IPGlobalProperties.GetIPGlobalProperties();
                s.FullComputerName = string.IsNullOrEmpty(props.DomainName) ? props.HostName : props.HostName + "." + props.DomainName;
            }
            catch { s.FullComputerName = Environment.MachineName; }

            var join = Win32Interop.GetJoinInformation();
            s.WorkgroupLabel = join.Item2 ? "Domain:" : "Workgroup:";
            s.Workgroup = join.Item1;
            s.Description = RegistryService.ReadString(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "srvcomment", RegistryService.NativeView) ?? "";
            s.ProductId = RegistryService.ReadString(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductId", RegistryService.NativeView) ?? "";

            try
            {
                var cpu = DataProviders.Query(@"\\.\root\CIMV2", "SELECT Name, Architecture FROM Win32_Processor").FirstOrDefault();
                if (cpu != null)
                {
                    s.Processor = DataProviders.Prop(cpu, "Name").Trim();
                    string arch = DataProviders.Prop(cpu, "Architecture");
                    string cpuType = arch == "9" ? "x64-based processor" : arch == "12" ? "ARM64-based processor" : arch == "0" ? "x86-based processor" : "processor";
                    s.SystemType += ", " + cpuType;
                }
                var cs = DataProviders.Query(@"\\.\root\CIMV2", "SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem").FirstOrDefault();
                if (cs != null)
                {
                    s.Manufacturer = DataProviders.Prop(cs, "Manufacturer");
                    s.Model = DataProviders.Prop(cs, "Model");
                    ulong installedKb = Win32Interop.GetInstalledMemoryKb();
                    ulong.TryParse(DataProviders.Prop(cs, "TotalPhysicalMemory"), out ulong usable);
                    double installedGb = installedKb > 0 ? installedKb / 1024.0 / 1024.0 : usable / 1024.0 / 1024.0 / 1024.0;
                    s.Memory = installedGb.ToString("0.##") + " GB" + (usable > 0 ? " (" + (usable / 1024.0 / 1024.0 / 1024.0).ToString("0.##") + " GB usable)" : "");
                }
                var sat = DataProviders.Query(@"\\.\root\CIMV2", "SELECT WinSPRLevel FROM Win32_WinSAT").FirstOrDefault();
                string level = sat == null ? "" : DataProviders.Prop(sat, "WinSPRLevel");
                s.Rating = string.IsNullOrEmpty(level) || level == "0" ? "System rating is not available" : level + " Windows Experience Index";
            }
            catch (Exception ex) { s.Processor = s.Processor ?? ex.Message; }

            try
            {
                var lic = DataProviders.Query(@"\\.\root\CIMV2",
                    "SELECT LicenseStatus FROM SoftwareLicensingProduct WHERE ApplicationID = '55c92734-d682-4d71-983e-d6ec3f16059f' AND PartialProductKey IS NOT NULL", 60);
                var status = lic.Select(o => DataProviders.Prop(o, "LicenseStatus")).ToList();
                s.Activation = status.Contains("1") ? "Windows is activated" : status.Count == 0 ? "Activation status unavailable" : "Windows is not activated";
            }
            catch { s.Activation = "Activation status unavailable"; }

            return s;
        }
    }
}
