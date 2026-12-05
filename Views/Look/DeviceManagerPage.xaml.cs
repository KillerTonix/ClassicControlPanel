using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ClassicControlPanel.Models;
using ClassicControlPanel.ViewModels;

namespace ClassicControlPanel.Views.Look
{
    /// <summary>Device Manager: builds the Windows 7 device tree (computer ▸ class ▸ device) from the catalog's dm.devices rows.</summary>
    public partial class DeviceManagerPage : UserControl
    {
        public sealed class Node
        {
            public string Name { get; set; }
            public string Icon { get; set; }
            public bool IsWarning { get; set; }
            public bool IsExpanded { get; set; }
            public List<Node> Children { get; set; } = new List<Node>();
            public override string ToString() => Name;
        }

        // Device setup class (Win32_PnPEntity.PNPClass, or the class key's "Class" value on Windows 7) → the name Device
        // Manager shows and the class icon in setupapi.dll (ids identified from the DLL's icon sheet).
        private static readonly Dictionary<string, Tuple<string, string>> Classes = new Dictionary<string, Tuple<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            { "AudioEndpoint", Tuple.Create("Audio inputs and outputs", "res:setupapi.dll,-24|res:imageres.dll,-1004") },
            { "Battery", Tuple.Create("Batteries", "res:batmeter.dll,-6200|res:setupapi.dll,-27") },
            { "Biometric", Tuple.Create("Biometric devices", "res:setupapi.dll,-30") },
            { "Bluetooth", Tuple.Create("Bluetooth", "res:setupapi.dll,-6") },
            { "Camera", Tuple.Create("Cameras", "res:setupapi.dll,-22") },
            { "CDROM", Tuple.Create("DVD/CD-ROM drives", "res:setupapi.dll,-51") },
            { "Computer", Tuple.Create("Computer", "res:setupapi.dll,-27") },
            { "DiskDrive", Tuple.Create("Disk drives", "res:setupapi.dll,-53") },
            { "Display", Tuple.Create("Display adapters", "res:setupapi.dll,-1") },
            { "Firmware", Tuple.Create("Firmware", "res:setupapi.dll,-54") },
            { "FloppyDisk", Tuple.Create("Floppy disk drives", "res:setupapi.dll,-50") },
            { "hdc", Tuple.Create("IDE ATA/ATAPI controllers", "res:setupapi.dll,-52") },
            { "HIDClass", Tuple.Create("Human Interface Devices", "res:setupapi.dll,-24") },
            { "Image", Tuple.Create("Imaging devices", "res:setupapi.dll,-22") },
            { "Other devices", Tuple.Create("Other devices", "res:setupapi.dll,-18") },
            { "Keyboard", Tuple.Create("Keyboards", "res:setupapi.dll,-3") },
            { "MEDIA", Tuple.Create("Sound, video and game controllers", "res:setupapi.dll,-14|res:imageres.dll,-1004") },
            { "Modem", Tuple.Create("Modems", "res:setupapi.dll,-8") },
            { "Monitor", Tuple.Create("Monitors", "res:setupapi.dll,-35") },
            { "Mouse", Tuple.Create("Mice and other pointing devices", "res:setupapi.dll,-2") },
            { "MTD", Tuple.Create("Memory technology devices", "res:setupapi.dll,-32") },
            { "Net", Tuple.Create("Network adapters", "res:setupapi.dll,-5") },
            { "Ports", Tuple.Create("Ports (COM & LPT)", "res:setupapi.dll,-23") },
            { "Printer", Tuple.Create("Printers", "res:setupapi.dll,-4") },
            { "PrintQueue", Tuple.Create("Print queues", "res:setupapi.dll,-4") },
            { "Processor", Tuple.Create("Processors", "res:setupapi.dll,-28") },
            { "SCSIAdapter", Tuple.Create("Storage controllers", "res:setupapi.dll,-9") },
            { "SecurityDevices", Tuple.Create("Security devices", "res:setupapi.dll,-37") },
            { "Sensor", Tuple.Create("Sensors", "res:setupapi.dll,-29") },
            { "SmartCardReader", Tuple.Create("Smart card readers", "res:setupapi.dll,-44") },
            { "SoftwareComponent", Tuple.Create("Software components", "res:setupapi.dll,-70") },
            { "SoftwareDevice", Tuple.Create("Software devices", "res:setupapi.dll,-29") },
            { "System", Tuple.Create("System devices", "res:setupapi.dll,-27") },
            { "USB", Tuple.Create("Universal Serial Bus controllers", "res:setupapi.dll,-20") },
            { "USBDevice", Tuple.Create("Universal Serial Bus devices", "res:setupapi.dll,-20") },
            { "WPD", Tuple.Create("Portable Devices", "res:setupapi.dll,-22") },
        };

        // Classes Device Manager hides until View ▸ Show hidden devices.
        private static readonly HashSet<string> Hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LegacyDriver", "Volume", "VolumeSnapshot"
        };

        private SettingViewModel _list;

        public DeviceManagerPage()
        {
            InitializeComponent();
            DataContextChanged += (s, e) => Attach();
            Unloaded += (s, e) => Detach();
            Loaded += (s, e) => Attach();
        }

        private void Attach()
        {
            Detach();
            _list = (DataContext as LookViewModel)?.Settings?["dm.devices"];
            if (_list == null) { Fill(null); return; }
            _list.PropertyChanged += OnListChanged;
            Fill(_list.Table);
        }

        private void Detach()
        {
            if (_list != null) _list.PropertyChanged -= OnListChanged;
            _list = null;
        }

        private void OnListChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SettingViewModel.Table)) Fill(_list?.Table);
        }

        private void Fill(ProviderTable table)
        {
            Loading.Visibility = table == null ? Visibility.Visible : Visibility.Collapsed;
            var root = new Node { Name = Environment.MachineName, Icon = "res:setupapi.dll,-27|res:imageres.dll,-109", IsExpanded = true };
            if (table != null)
            {
                foreach (var g in table.Rows.Where(r => r.Cells.Length > 0 && !string.IsNullOrEmpty(r.Cells[0]))
                                            .GroupBy(r => r.Group ?? "", StringComparer.OrdinalIgnoreCase))
                {
                    if (Hidden.Contains(g.Key)) continue;
                    Classes.TryGetValue(g.Key, out var cls);
                    string icon = cls?.Item2 ?? "res:setupapi.dll,-18";
                    var node = new Node
                    {
                        Name = cls?.Item1 ?? g.Key,
                        Icon = icon,
                        // Windows 7 opens the class of a device with a problem.
                        IsExpanded = g.Any(r => r.IsWarning),
                        Children = g.Select(r => new Node { Name = r.Cells[0], Icon = icon, IsWarning = r.IsWarning })
                                    .OrderBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
                    };
                    root.Children.Add(node);
                }
                root.Children = root.Children.OrderBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            Tree.ItemsSource = new[] { root };
        }
    }
}
