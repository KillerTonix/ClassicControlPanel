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
    /// <summary>Devices and Printers: splits the catalog's dv.list rows into the two Windows 7 groups.</summary>
    public partial class DevicesPrintersPage : UserControl
    {
        public sealed class DeviceTile
        {
            public string Name { get; set; }
            public string Icon { get; set; }
            public override string ToString() => Name;
        }

        private SettingViewModel _list;

        public DevicesPrintersPage()
        {
            InitializeComponent();
            DataContextChanged += (s, e) => Attach();
            Unloaded += (s, e) => Detach();
            Loaded += (s, e) => Attach();
        }

        private void Attach()
        {
            Detach();
            _list = (DataContext as LookViewModel)?.Settings?["dv.list"];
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
            var rows = table?.Rows ?? new List<ProviderRow>();
            var devices = new List<DeviceTile> { new DeviceTile { Name = Environment.MachineName, Icon = "res:imageres.dll,-109" } };
            devices.AddRange(rows.Where(r => r.Group != "Printers and Faxes" && r.Cells.Length > 0 && !string.IsNullOrEmpty(r.Cells[0]))
                                 .Select(r => new DeviceTile { Name = r.Cells[0], Icon = IconFor(r.Group) }));
            var printers = rows.Where(r => r.Group == "Printers and Faxes")
                               .Select(r => new DeviceTile { Name = r.Cells[0], Icon = r.Cells[0].IndexOf("Fax", StringComparison.OrdinalIgnoreCase) >= 0 ? "res:imageres.dll,-76" : "res:imageres.dll,-51" })
                               .ToList();
            DevicesList.ItemsSource = devices;
            PrintersList.ItemsSource = printers;
            DevicesHeader.Tag = devices.Count;
            PrintersHeader.Tag = printers.Count;
            CountText.Text = (devices.Count + printers.Count) + " items";
        }

        private static string IconFor(string group)
        {
            switch (group)
            {
                case "Displays": return "res:imageres.dll,-101|res:imageres.dll,-109";
                case "Keyboards": return "res:imageres.dll,-182|res:accessibilitycpl.dll,-324";
                case "Mice and other pointing devices": return "res:imageres.dll,-58|res:accessibilitycpl.dll,-323";
                case "Sound devices": return "res:imageres.dll,-1004|applet:sound";
                default: return "applet:device_manager";
            }
        }
    }
}
