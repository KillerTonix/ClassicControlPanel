using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Interop;
using ClassicControlPanel.Services;
using ClassicControlPanel.ViewModels;

namespace ClassicControlPanel.Views.CustomDialogs
{
/// <summary>Classic Windows 7 dialog frame (no caption icon, no min/max) via the Services layer.</summary>
    internal static class DialogChrome
    {
        public static void Attach(Window window) =>
            window.SourceInitialized += (s, e) => Win32Interop.ApplyDialogFrame(new WindowInteropHelper(window).Handle);
    }

    public partial class DisplayView : UserControl
    {
        public DisplayView() => InitializeComponent();
    }

    public partial class PersonalizationView : UserControl
    {
        public PersonalizationView() => InitializeComponent();
    }

    /// <summary>System in the Windows 7 layout; "Change settings" and the pane links open System Properties on a tab (Tag).</summary>
    public partial class SystemView : UserControl
    {
        public SystemView() => InitializeComponent();

        private void Properties_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataContext is SystemViewModel vm) || !(sender is FrameworkElement fe)) return;
            vm.SelectedTab = int.Parse((string)fe.Tag, System.Globalization.CultureInfo.InvariantCulture);
            var dlg = new SystemPropertiesDialog { Owner = Window.GetWindow(this), DataContext = vm };
            dlg.ShowDialog();
            // Whatever was not applied (Cancel, the close box, or leaving through a button) is dropped, so the page stays clean.
            vm.DiscardChanges();
            if (dlg.OpenTarget != null) vm.Open(dlg.OpenTarget);
        }
    }

    /// <summary>
    /// System Properties (Windows 7 layout) over the System page's view model. OK applies and closes, Cancel closes;
    /// buttons that lead to another applet (Device Manager, Performance settings) close it first.
    /// </summary>
    public partial class SystemPropertiesDialog : Look.LookDialog
    {
        public SystemPropertiesDialog() => InitializeComponent();

        /// <summary>"id" or "id/section" to open once the dialog has closed.</summary>
        public string OpenTarget { get; private set; }

        private async void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is SystemViewModel vm && vm.HasChanges && !await vm.ApplyAsync()) return;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            OpenTarget = (sender as FrameworkElement)?.Tag as string;
            DialogResult = false;
        }
    }

    /// <summary>Mouse Properties in the measured Windows 7 layout (<see cref="Look.LookDialog"/> applies the dialog frame and font).</summary>
    public partial class MouseDialog : Look.LookDialog
    {
        public MouseDialog() => InitializeComponent();

        private void TestFolder_MouseDown(object sender, MouseButtonEventArgs e)
        {
            // Our own timing uses the pending slider value, so the test reflects the unapplied speed.
            (DataContext as MouseViewModel)?.RegisterTestClick();
            e.Handled = true;
        }

        // Spinner arrows beside the Wheel tab's number boxes: Tag = "lines:+1" style target and step.
        private void Spin_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataContext is MouseViewModel vm) || !(sender is FrameworkElement fe) || !(fe.Tag is string tag)) return;
            string[] parts = tag.Split(':');
            int step = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            if (parts[0] == "lines") vm.WheelLines += step;
            else vm.WheelChars += step;
        }
    }

    /// <summary>Sound in the measured Windows 7 layout; Properties opens a device's Levels (<see cref="DeviceLevelsDialog"/>).</summary>
    public partial class SoundDialog : Look.LookDialog
    {
        public SoundDialog() => InitializeComponent();

        private void PlaybackProperties_Click(object sender, RoutedEventArgs e) => ShowLevels((DataContext as SoundViewModel)?.SelectedPlayback);
        private void RecordingProperties_Click(object sender, RoutedEventArgs e) => ShowLevels((DataContext as SoundViewModel)?.SelectedRecording);

        private void ShowLevels(AudioDeviceViewModel device)
        {
            if (device == null) return;
            int volume = device.Volume;
            bool muted = device.Muted;
            var dlg = new DeviceLevelsDialog { Owner = this, DataContext = device };
            if (dlg.ShowDialog() != true)
            {
                device.Volume = volume;
                device.Muted = muted;
            }
        }
    }

    /// <summary>A sound device's Levels page: OK closes with true (the level stays pending in Sound); Cancel with false.</summary>
    public partial class DeviceLevelsDialog : Look.LookDialog
    {
        public DeviceLevelsDialog() => InitializeComponent();
        private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }

    /// <summary>Date and Time in the measured Windows 7 layout; its three "Change..." buttons open the sub-dialogs below.</summary>
    public partial class DateTimeDialog : Look.LookDialog
    {
        public DateTimeDialog() => InitializeComponent();

        private DateTimeViewModel Vm => DataContext as DateTimeViewModel;

        private bool? ShowSub(Window sub)
        {
            sub.Owner = this;
            sub.DataContext = DataContext;
            return sub.ShowDialog();
        }

        private void ChangeDateTime_Click(object sender, RoutedEventArgs e)
        {
            var vm = Vm;
            if (vm == null) return;
            bool wasEditing = vm.IsEditingDateTime;
            if (!wasEditing) vm.ChangeDateTimeCommand.Execute(null);
            if (ShowSub(new DateTimeSettingsDialog()) != true && !wasEditing) vm.CancelEditCommand.Execute(null);
        }

        private void ChangeTimeZone_Click(object sender, RoutedEventArgs e)
        {
            var vm = Vm;
            if (vm == null) return;
            var zone = vm.SelectedZone;
            bool autoDst = vm.AutoDst;
            if (ShowSub(new TimeZoneSettingsDialog()) != true)
            {
                vm.SelectedZone = zone;
                vm.AutoDst = autoDst;
            }
        }

        private void InternetTime_Click(object sender, RoutedEventArgs e)
        {
            var vm = Vm;
            if (vm == null) return;
            bool enabled = vm.NtpEnabled;
            string server = vm.NtpServer;
            if (ShowSub(new InternetTimeSettingsDialog()) != true)
            {
                vm.NtpEnabled = enabled;
                vm.NtpServer = server;
            }
        }
    }

    /// <summary>Sub-dialogs of Date and Time: OK closes with true (the change stays pending in the parent); Cancel with false.</summary>
    public partial class DateTimeSettingsDialog : Look.LookDialog
    {
        public DateTimeSettingsDialog() => InitializeComponent();
        private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }

    public partial class TimeZoneSettingsDialog : Look.LookDialog
    {
        public TimeZoneSettingsDialog() => InitializeComponent();
        private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }

    public partial class InternetTimeSettingsDialog : Look.LookDialog
    {
        public InternetTimeSettingsDialog() => InitializeComponent();
        private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }

    /// <summary>"Keep these display settings?" — reverts automatically after 15 seconds.</summary>
    public partial class KeepDisplayDialog : Window
    {
        private const int TimeoutSeconds = 15;
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private int _remaining = TimeoutSeconds;

        public KeepDisplayDialog()
        {
            InitializeComponent();
            DialogChrome.Attach(this);
            UpdateText();
            _timer.Tick += (s, e) =>
            {
                _remaining--;
                UpdateText();
                if (_remaining <= 0)
                {
                    _timer.Stop();
                    DialogResult = false;
                }
            };
            Loaded += (s, e) => { _timer.Start(); KeepButton.Focus(); };
            Closed += (s, e) => _timer.Stop();
        }

        private void UpdateText() =>
            CountdownText.Text = "Reverting to previous display settings in " + _remaining + " second" + (_remaining == 1 ? "" : "s") + ".";

        private void Keep_Click(object sender, RoutedEventArgs e)
        {
            _timer.Stop();
            DialogResult = true;
        }

        private void Revert_Click(object sender, RoutedEventArgs e)
        {
            _timer.Stop();
            DialogResult = false;
        }
    }
}
