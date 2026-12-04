using System.Windows.Controls;

namespace ClassicControlPanel.Views
{
    // Code-behind for the pure-XAML views: they only need InitializeComponent.

    public partial class CategoryHomeView : UserControl
    {
        public CategoryHomeView() => InitializeComponent();
    }

    public partial class IconGridView : UserControl
    {
        public IconGridView() => InitializeComponent();
    }

    public partial class CategoryPageView : UserControl
    {
        public CategoryPageView() => InitializeComponent();
    }

    public partial class GenericSettingsView : UserControl
    {
        public GenericSettingsView() => InitializeComponent();
    }

    public partial class SettingsPanel : UserControl
    {
        public SettingsPanel() => InitializeComponent();
    }

    public partial class ViewByHeader : UserControl
    {
        public ViewByHeader() => InitializeComponent();

        private void Arrow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => ViewBy_Click(sender, e);

        private void ViewBy_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            if (!(DataContext is ClassicControlPanel.ViewModels.MainViewModel vm)) return;
            var menu = new ContextMenu { PlacementTarget = ViewByButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Add(string header, string mode, bool isChecked) =>
                menu.Items.Add(new MenuItem { Header = header, IsCheckable = true, IsChecked = isChecked, Command = vm.SetViewModeCommand, CommandParameter = mode });
            Add("Category", "Category", vm.IsCategoryView);
            Add("Large icons", "LargeIcons", vm.IsLargeIconsView);
            Add("Small icons", "SmallIcons", vm.IsSmallIconsView);
            menu.IsOpen = true;
        }
    }
}
