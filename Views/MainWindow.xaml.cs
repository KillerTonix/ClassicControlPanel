using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

        private void ViewBy_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null) return;
            var menu = new ContextMenu { PlacementTarget = ViewByButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string header, string mode, bool isChecked) =>
                menu.Items.Add(new MenuItem { Header = header, IsCheckable = true, IsChecked = isChecked, Command = vm.SetViewModeCommand, CommandParameter = mode });
            Add("Category", "Category", vm.IsCategoryView);
            Add("Large icons", "LargeIcons", vm.IsLargeIconsView);
            Add("Small icons", "SmallIcons", vm.IsSmallIconsView);
            menu.IsOpen = true;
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

        private void RecentPages_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null) return;
            var menu = new ContextMenu { PlacementTarget = RecentPagesButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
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
