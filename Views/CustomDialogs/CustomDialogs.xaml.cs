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

    public partial class SystemView : UserControl
    {
        public SystemView() => InitializeComponent();
    }

    public partial class MouseDialog : Window
    {
        public MouseDialog()
        {
            InitializeComponent();
            DialogChrome.Attach(this);
        }

        private void TestFolder_MouseDown(object sender, MouseButtonEventArgs e)
        {
            // Our own timing uses the pending slider value, so the test reflects the unapplied speed.
            (DataContext as MouseViewModel)?.RegisterTestClick();
            e.Handled = true;
        }
    }

    public partial class SoundDialog : Window
    {
        public SoundDialog()
        {
            InitializeComponent();
            DialogChrome.Attach(this);
        }
    }

    public partial class DateTimeDialog : Window
    {
        public DateTimeDialog()
        {
            InitializeComponent();
            DialogChrome.Attach(this);
        }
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
