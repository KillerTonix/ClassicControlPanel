using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ClassicControlPanel.Services;
using ClassicControlPanel.ViewModels;

namespace ClassicControlPanel.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            PreviewMouseDown += OnPreviewMouseDown;
            PreviewKeyDown += OnPreviewKeyDown;
        }

        private MainViewModel ViewModel => DataContext as MainViewModel;

        // ---- Explorer-style frame ---------------------------------------------------------------

        private HwndSource _source;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _source?.AddHook(WndProc);
            NavBar.SizeChanged += (s, a) => UpdateFrame();
            UpdateFrame();
            Breadcrumb.ItemContainerGenerator.StatusChanged += (s, a) =>
            {
                if (Breadcrumb.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated)
                    Dispatcher.BeginInvoke(new Action(FitBreadcrumb), System.Windows.Threading.DispatcherPriority.Loaded);
            };
        }

        private void Breadcrumb_SizeChanged(object sender, SizeChangedEventArgs e) => FitBreadcrumb();

        /// <summary>
        /// Shows as many crumbs as fit, dropping the leftmost ones first (the current location always stays),
        /// with a « in front when any are hidden, like the Windows 7 Explorer address bar.
        /// </summary>
        private void FitBreadcrumb()
        {
            var gen = Breadcrumb.ItemContainerGenerator;
            var crumbs = new System.Collections.Generic.List<UIElement>();
            for (int i = 0; i < Breadcrumb.Items.Count; i++)
                if (gen.ContainerFromIndex(i) is UIElement c) crumbs.Add(c);
            if (crumbs.Count == 0) return;

            var widths = new double[crumbs.Count];
            double total = 0;
            for (int i = 0; i < crumbs.Count; i++)
            {
                // Measure the crumb's content: a collapsed container would report 0.
                var content = VisualTreeHelper.GetChildrenCount(crumbs[i]) > 0
                    ? VisualTreeHelper.GetChild(crumbs[i], 0) as UIElement : null;
                var target = content ?? crumbs[i];
                target.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widths[i] = target.DesiredSize.Width;
                total += widths[i];
            }

            // Width the crumbs may use: the ItemsControl fills the rest of the bar, plus the « if it is shown now.
            double available = Breadcrumb.ActualWidth + (BreadcrumbOverflow.IsVisible ? BreadcrumbOverflow.ActualWidth + 4 : 0);
            int firstShown = 0;
            if (total > available + 0.5)
            {
                BreadcrumbOverflow.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double room = available - BreadcrumbOverflow.DesiredSize.Width - 4;
                while (firstShown < crumbs.Count - 1 && total > room + 0.5) total -= widths[firstShown++];
            }
            for (int i = 0; i < crumbs.Count; i++)
                crumbs[i].Visibility = i < firstShown ? Visibility.Collapsed : Visibility.Visible;
            BreadcrumbOverflow.Visibility = firstShown > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// Windows 7 Explorer draws no caption text or icon, and its navigation bar is part of the frame:
        /// Aero extends the glass behind it, Basic paints it in the caption gradient's end color.
        /// Windows 8 and later keep the styled Aero-like bar.
        /// </summary>
        private void UpdateFrame()
        {
            if (_source == null) return;
            IntPtr hwnd = _source.Handle;
            Win32Interop.HideCaptionTextAndIcon(hwnd);

            string mode = CapabilityProbe.IsWindows8OrLater ? "Styled"
                : Win32Interop.IsCompositionEnabled() ? "Glass" : "Basic";
            NavBar.Tag = mode;

            bool glass = mode == "Glass";
            if (_source.CompositionTarget != null)
                _source.CompositionTarget.BackgroundColor = glass ? Colors.Transparent : Colors.White;
            Background = glass ? Brushes.Transparent : Brushes.White;

            double scale = _source.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            if (!CapabilityProbe.IsWindows8OrLater)
                Win32Interop.ExtendFrameIntoClientArea(hwnd, glass ? (int)Math.Round(NavBar.ActualHeight * scale) : 0);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32Interop.WM_DWMCOMPOSITIONCHANGED || msg == Win32Interop.WM_THEMECHANGED)
                Dispatcher.BeginInvoke(new Action(UpdateFrame));
            return IntPtr.Zero;
        }

        /// <summary>Like Explorer: the empty part of the navigation bar moves the window; double-click maximizes.</summary>
        private void NavBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!(e.OriginalSource is Border || e.OriginalSource is Grid || e.OriginalSource is StackPanel)) return;
            if (e.ClickCount == 2)
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                DragMove();
            e.Handled = true;
        }

        private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            // Mouse back/forward thumb buttons.
            if (e.ChangedButton == MouseButton.XButton1 && ViewModel?.BackCommand.CanExecute(null) == true)
            {
                ViewModel.BackCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.ChangedButton == MouseButton.XButton2 && ViewModel?.ForwardCommand.CanExecute(null) == true)
            {
                ViewModel.ForwardCommand.Execute(null);
                e.Handled = true;
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if ((ctrl && (e.Key == Key.E || e.Key == Key.F)) || e.Key == Key.F3)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
        }

        private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && ViewModel != null)
            {
                ViewModel.SearchText = string.Empty;
                e.Handled = true;
            }
        }

        private void BreadcrumbArrow_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null || !(sender is Button button) || !(button.Tag is BreadcrumbSegment segment)) return;
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var child in segment.Children)
            {
                var item = new MenuItem { Header = child.Title, Command = vm.NavigateCommand, CommandParameter = child };
                if (vm.Current != null && vm.Current.SameAs(child)) item.FontWeight = FontWeights.Bold;
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        /// <summary>
        /// The chevron after the address-bar icon: like Explorer, it lists the crumbs hidden behind the «,
        /// then the top-level location.
        /// </summary>
        private void RootChevron_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null) return;
            var menu = new ContextMenu { PlacementTarget = RootChevron, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var gen = Breadcrumb.ItemContainerGenerator;
            for (int i = 0; i < Breadcrumb.Items.Count; i++)
            {
                if (!(gen.ContainerFromIndex(i) is UIElement c) || c.Visibility == Visibility.Visible) continue;
                if (Breadcrumb.Items[i] is BreadcrumbSegment hidden)
                    menu.Items.Add(new MenuItem { Header = hidden.Title, Command = vm.NavigateCommand, CommandParameter = hidden.Target });
            }
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            if (Breadcrumb.Items.Count > 0 && Breadcrumb.Items[0] is BreadcrumbSegment root)
                menu.Items.Add(new MenuItem { Header = root.Title, Command = vm.NavigateCommand, CommandParameter = root.Target });
            menu.IsOpen = true;
        }

        private void RecentPages_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null) return;
            var menu = new ContextMenu { PlacementTarget = sender as UIElement ?? RecentPagesButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var page in vm.RecentPages)
            {
                menu.Items.Add(new MenuItem
                {
                    Header = page.Title,
                    IsCheckable = false,
                    IsChecked = page.IsCurrent,
                    FontWeight = page.IsCurrent ? FontWeights.Bold : FontWeights.Normal,
                    Command = vm.NavigateCommand,
                    CommandParameter = page.Entry
                });
            }
            menu.IsOpen = true;
        }
    }
}
