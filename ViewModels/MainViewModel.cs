using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ClassicControlPanel.Models;
using ClassicControlPanel.Services;
using Microsoft.Win32;

namespace ClassicControlPanel.ViewModels
{
    public enum ViewMode { Category, LargeIcons, SmallIcons }

    public enum NavKind { Home, AllItems, Category, Applet, Search }

    /// <summary>The icon at the left of the address bar: like Explorer, the current location's own icon.</summary>
    public sealed class LocationIcon
    {
        public static readonly LocationIcon ControlPanel = new LocationIcon("controlpanel",
            new[] { "clsid:{21EC2020-3AEA-1069-A2DD-08002B30309D}", "res:imageres.dll,-27" }, "computer", "#3A72C0");

        public LocationIcon(string iconId, IList<string> iconSources, string iconKey, string accent)
        {
            IconId = iconId; IconSources = iconSources; IconKey = iconKey; Accent = accent;
        }
        public string IconId { get; }
        public IList<string> IconSources { get; }
        public string IconKey { get; }
        public string Accent { get; }
    }

    public sealed class NavEntry
    {
        public NavEntry(NavKind kind, string key, string title, string section = null)
        {
            Kind = kind; Key = key; Title = title; Section = section;
        }
        public NavKind Kind { get; }
        public string Key { get; }
        public string Title { get; }
        /// <summary>An applet's sub-page (see AppletDefinition.SubPages), or null for its own page.</summary>
        public string Section { get; }

        public bool SameAs(NavEntry other) =>
            other != null && other.Kind == Kind && string.Equals(other.Key, Key, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(other.Section, Section, StringComparison.OrdinalIgnoreCase);

        public override string ToString() => Title;
    }

    public sealed class BreadcrumbSegment
    {
        public BreadcrumbSegment(string title, NavEntry target, List<NavEntry> children)
        {
            Title = title; Target = target; Children = children ?? new List<NavEntry>();
        }
        public string Title { get; }
        public NavEntry Target { get; }
        public List<NavEntry> Children { get; }
        public bool HasChildren => Children.Count > 0;
    }

    public sealed class RecentPageItem
    {
        public string Title { get; set; }
        public NavEntry Entry { get; set; }
        public bool IsCurrent { get; set; }
    }

    /// <summary>
    /// Shell state: Category / Large icons / Small icons switcher, back/forward history, breadcrumb, search.
    /// </summary>
    public sealed class MainViewModel : ObservableObject
    {
        private const string SettingsKey = @"Software\ClassicControlPanel";

        private readonly Stack<NavEntry> _back = new Stack<NavEntry>();
        private readonly Stack<NavEntry> _forward = new Stack<NavEntry>();
        private readonly DispatcherTimer _searchTimer;
        private NavEntry _current;
        private object _currentPage;
        private ViewMode _viewMode;
        private string _searchText = string.Empty;
        private bool _suppressSearch;

        public MainViewModel(CatalogDocument catalog)
        {
            Catalog = catalog;
            _viewMode = LoadViewMode();

            BackCommand = new RelayCommand(GoBackInternal, () => _back.Count > 0);
            ForwardCommand = new RelayCommand(GoForwardInternal, () => _forward.Count > 0);
            RefreshCommand = new RelayCommand(Refresh);
            HomeCommand = new RelayCommand(GoHome);
            OpenAppletCommand = new RelayCommand(p => OpenApplet(p as string));
            OpenCategoryCommand = new RelayCommand(p => OpenCategory(p as string));
            OpenTaskCommand = new RelayCommand(p => { if (p is TaskLink t) OpenApplet(t.Applet, t.Section); });
            NavigateCommand = new RelayCommand(p => Navigate(p as NavEntry));
            SetViewModeCommand = new RelayCommand(p => SetViewMode(p as string));
            ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);
            RestartElevatedCommand = new RelayCommand(RestartElevated, () => !UacHelper.IsElevated);

            _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _searchTimer.Tick += (s, e) => { _searchTimer.Stop(); RunSearch(); };

            ShowEntry(HomeEntry);
        }

        public CatalogDocument Catalog { get; }

        public ObservableCollection<BreadcrumbSegment> Breadcrumbs { get; } = new ObservableCollection<BreadcrumbSegment>();

        public object CurrentPage
        {
            get => _currentPage;
            private set => Set(ref _currentPage, value);
        }

        public NavEntry Current => _current;
        public string WindowTitle => _current?.Kind == NavKind.Applet ? _current.Title : "Control Panel";
        public bool ShowViewByStrip => _current != null && (_current.Kind == NavKind.Home || _current.Kind == NavKind.AllItems);
        public bool IsElevated => UacHelper.IsElevated;

        public ViewMode ViewMode => _viewMode;
        public bool IsCategoryView => _viewMode == ViewMode.Category;
        public bool IsLargeIconsView => _viewMode == ViewMode.LargeIcons;
        public bool IsSmallIconsView => _viewMode == ViewMode.SmallIcons;
        public string ViewModeLabel =>
            _viewMode == ViewMode.Category ? "Category" : _viewMode == ViewMode.LargeIcons ? "Large icons" : "Small icons";

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (!Set(ref _searchText, value ?? string.Empty)) return;
                Raise(nameof(HasSearchText));
                if (_suppressSearch) return;
                _searchTimer.Stop();
                _searchTimer.Start();
            }
        }

        public bool HasSearchText => !string.IsNullOrEmpty(_searchText);

        public List<RecentPageItem> RecentPages
        {
            get
            {
                var list = new List<RecentPageItem>();
                list.AddRange(_forward.Reverse().Select(e => new RecentPageItem { Title = e.Title, Entry = e }));
                if (_current != null) list.Add(new RecentPageItem { Title = _current.Title, Entry = _current, IsCurrent = true });
                list.AddRange(_back.Select(e => new RecentPageItem { Title = e.Title, Entry = e }));
                return list;
            }
        }

        public ICommand BackCommand { get; }
        public ICommand ForwardCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand HomeCommand { get; }
        public ICommand OpenAppletCommand { get; }
        public ICommand OpenCategoryCommand { get; }
        public ICommand OpenTaskCommand { get; }
        public ICommand NavigateCommand { get; }
        public ICommand SetViewModeCommand { get; }
        public ICommand ClearSearchCommand { get; }
        public ICommand RestartElevatedCommand { get; }

        private NavEntry HomeEntry => new NavEntry(NavKind.Home, null, "Control Panel");
        private NavEntry AllItemsEntry => new NavEntry(NavKind.AllItems, null, "All Control Panel Items");

        // ---- Navigation --------------------------------------------------------------------------

        public async void Navigate(NavEntry target)
        {
            if (target == null) return;
            if (target.Kind == NavKind.Applet)
            {
                var def = Catalog.FindApplet(target.Key);
                if (def != null && def.IsModalDialog) { OpenApplet(def.Id); return; }
            }
            if (!await ConfirmLeaveAsync()) return;
            if (_current != null && !_current.SameAs(target))
            {
                _back.Push(_current);
                _forward.Clear();
            }
            ShowEntry(target);
        }

        public void GoHome() => Navigate(HomeEntry);

        /// <summary>Used by OK / Cancel on in-frame pages.</summary>
        public void GoBack()
        {
            if (_back.Count > 0)
            {
                _forward.Push(_current);
                ShowEntry(_back.Pop());
            }
            else
            {
                ShowEntry(HomeEntry);
            }
        }

        private async void GoBackInternal()
        {
            if (_back.Count == 0 || !await ConfirmLeaveAsync()) return;
            _forward.Push(_current);
            ShowEntry(_back.Pop());
        }

        private async void GoForwardInternal()
        {
            if (_forward.Count == 0 || !await ConfirmLeaveAsync()) return;
            _back.Push(_current);
            ShowEntry(_forward.Pop());
        }

        private async Task<bool> ConfirmLeaveAsync()
        {
            if (CurrentPage is IDirtyPage page && page.HasChanges)
            {
                var answer = UiServices.ShowMessage("Do you want to apply the changes you made on this page?",
                    "Control Panel", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (answer == MessageBoxResult.Cancel) return false;
                if (answer == MessageBoxResult.Yes) return await page.ApplyAsync();
                page.DiscardChanges();
            }
            return true;
        }

        private void ShowEntry(NavEntry entry)
        {
            if (entry.Kind == NavKind.Home && _viewMode != ViewMode.Category) entry = AllItemsEntry;
            if (entry.Kind == NavKind.AllItems && _viewMode == ViewMode.Category) SetViewModeSilently(ViewMode.LargeIcons);

            _current = entry;
            if (entry.Kind != NavKind.Search && HasSearchText)
            {
                _suppressSearch = true;
                SearchText = string.Empty;
                _suppressSearch = false;
            }

            (CurrentPage as DialogViewModelBase)?.Detach();
            CurrentPage = BuildPage(entry);
            RebuildBreadcrumbs();
            RaiseAll(nameof(Current), nameof(WindowTitle), nameof(ShowViewByStrip), nameof(RecentPages), nameof(AddressIcon));
            CommandManager.InvalidateRequerySuggested();
        }

        private object BuildPage(NavEntry entry)
        {
            switch (entry.Kind)
            {
                case NavKind.AllItems:
                    return new AllItemsPageViewModel(this, _viewMode != ViewMode.SmallIcons);
                case NavKind.Category:
                {
                    var category = Catalog.FindCategory(entry.Key);
                    return category == null ? (object)new HomePageViewModel(this) : new CategoryPageViewModel(this, category);
                }
                case NavKind.Search:
                    return new CategoryPageViewModel(this, entry.Key);
                case NavKind.Applet:
                {
                    var def = Catalog.FindApplet(entry.Key);
                    if (def == null) return new HomePageViewModel(this);
                    if (entry.Section == null && UiServices.LookKind(def.Id) == "page")
                    {
                        var look = new LookViewModel(this, def, modal: false);
                        look.Reload();
                        return look;
                    }
                    if (def.IsCustom)
                    {
                        DialogViewModelBase page = null;
                        if (def.CustomView == "Display") page = new DisplayViewModel(this, def, entry.Section);
                        else if (def.CustomView == "System") page = new SystemViewModel(this, def);
                        else if (def.CustomView == "Personalization" && entry.Section == null) page = new PersonalizationViewModel(this, def);
                        if (page != null) { page.Reload(); return page; }
                    }
                    // A sub-page of a generic applet (e.g. Personalization > Screen Saver) shows that section's settings.
                    var settings = Catalog.SettingsFor(def.Id);
                    if (entry.Section != null && settings.Any(i => string.Equals(i.Section, entry.Section, StringComparison.OrdinalIgnoreCase)))
                        settings = settings.Where(i => string.Equals(i.Section, entry.Section, StringComparison.OrdinalIgnoreCase)).ToList();
                    var vm = new AppletViewModel(this, def, settings);
                    _ = vm.LoadAsync();
                    return vm;
                }
                default:
                    return new HomePageViewModel(this);
            }
        }

        public void OpenApplet(string id, string section = null)
        {
            var def = Catalog.FindApplet(id);
            if (def == null) return;

            if (!def.IsModalDialog && UiServices.LookKind(def.Id) == "dialog")
            {
                var look = new LookViewModel(this, def, modal: true);
                look.SelectSection(section);
                look.Reload();
                UiServices.ShowDialog(look);
                look.Detach();
                return;
            }
            if (def.IsModalDialog)
            {
                DialogViewModelBase dialog;
                switch (def.CustomView)
                {
                    case "Mouse": dialog = new MouseViewModel(this, def); break;
                    case "Sound": dialog = new SoundViewModel(this, def); break;
                    default: dialog = new DateTimeViewModel(this, def); break;
                }
                dialog.SelectSection(section);
                dialog.Reload();
                UiServices.ShowDialog(dialog);
                dialog.Detach();
                return;
            }
            var sub = def.SubPages?.FirstOrDefault(p => string.Equals(p.Id, section, StringComparison.OrdinalIgnoreCase));
            Navigate(sub != null ? new NavEntry(NavKind.Applet, def.Id, sub.Title, sub.Id) : new NavEntry(NavKind.Applet, def.Id, def.Name));
        }

        public void OpenCategory(string id)
        {
            var category = Catalog.FindCategory(id);
            if (category == null) return;
            if (_viewMode != ViewMode.Category) SetViewModeSilently(ViewMode.Category);
            Navigate(new NavEntry(NavKind.Category, category.Id, category.Title));
        }

        private void Refresh()
        {
            if (CurrentPage is IRefreshablePage page)
            {
                if (CurrentPage is IDirtyPage dirty && dirty.HasChanges &&
                    !UiServices.Confirm("Refreshing will discard the changes you have not applied. Continue?"))
                    return;
                (CurrentPage as IDirtyPage)?.DiscardChanges();
                page.Reload();
            }
            else
            {
                ShowEntry(_current);
            }
        }

        public void RestartElevated()
        {
            if (CurrentPage is IDirtyPage page && page.HasChanges &&
                !UiServices.Confirm("Restarting as administrator will discard the changes you have not applied. Continue?"))
                return;
            string args = _current?.Kind == NavKind.Applet ? "--applet " + _current.Key : string.Empty;
            if (UacHelper.RestartElevated(args)) Application.Current.Shutdown();
        }

        // ---- Search --------------------------------------------------------------------------------

        private void RunSearch()
        {
            string query = (SearchText ?? string.Empty).Trim();
            if (query.Length == 0)
            {
                if (_current?.Kind == NavKind.Search) ShowEntry(_back.Count > 0 ? _back.Pop() : HomeEntry);
                return;
            }
            var entry = new NavEntry(NavKind.Search, query, "Search Results");
            if (_current?.Kind == NavKind.Search) ShowEntry(entry);
            else Navigate(entry);
        }

        // ---- View mode --------------------------------------------------------------------------------

        private void SetViewMode(string mode)
        {
            if (!Enum.TryParse(mode, out ViewMode value)) return;
            SetViewModeSilently(value);
            SaveViewMode();
            if (_current.Kind == NavKind.Home || _current.Kind == NavKind.AllItems) ShowEntry(HomeEntry);
            else Navigate(HomeEntry);
        }

        private void SetViewModeSilently(ViewMode value)
        {
            _viewMode = value;
            RaiseAll(nameof(ViewMode), nameof(ViewModeLabel), nameof(IsCategoryView), nameof(IsLargeIconsView), nameof(IsSmallIconsView));
        }

        private static ViewMode LoadViewMode()
        {
            string raw = RegistryService.ReadString(RegistryHive.CurrentUser, SettingsKey, "ViewMode", RegistryService.NativeView);
            return Enum.TryParse(raw, out ViewMode mode) ? mode : ViewMode.Category;
        }

        private void SaveViewMode()
        {
            // Only written in response to the user choosing a view (never at startup).
            try
            {
                RegistryService.Write(RegistryHive.CurrentUser, SettingsKey, "ViewMode", _viewMode.ToString(),
                    RegistryValueKind.String, RegistryService.NativeView);
            }
            catch { /* preference only */ }
        }

        // ---- Breadcrumb ---------------------------------------------------------------------------------

        private void RebuildBreadcrumbs()
        {
            Breadcrumbs.Clear();
            var rootChildren = Catalog.Categories.Select(c => new NavEntry(NavKind.Category, c.Id, c.Title)).ToList();
            rootChildren.Add(AllItemsEntry);
            Breadcrumbs.Add(new BreadcrumbSegment("Control Panel", HomeEntry, rootChildren));

            switch (_current.Kind)
            {
                case NavKind.AllItems:
                    Breadcrumbs.Add(AllItemsSegment());
                    break;
                case NavKind.Category:
                    Breadcrumbs.Add(CategorySegment(_current.Key));
                    break;
                case NavKind.Search:
                    Breadcrumbs.Add(new BreadcrumbSegment("Search Results", _current, null));
                    break;
                case NavKind.Applet:
                {
                    var def = Catalog.FindApplet(_current.Key);
                    if (def != null && _viewMode == ViewMode.Category && def.PrimaryCategory != null)
                        Breadcrumbs.Add(CategorySegment(def.PrimaryCategory));
                    else
                        Breadcrumbs.Add(AllItemsSegment());
                    if (def != null && _current.Section != null)
                    {
                        // Sub-page: the applet's own page comes first (Display ▸ Screen Resolution).
                        var subs = (def.SubPages ?? new List<SubPageDefinition>())
                            .Select(p => new NavEntry(NavKind.Applet, def.Id, p.Title, p.Id)).ToList();
                        Breadcrumbs.Add(new BreadcrumbSegment(def.Name, new NavEntry(NavKind.Applet, def.Id, def.Name), subs));
                    }
                    Breadcrumbs.Add(new BreadcrumbSegment(_current.Title, _current, null));
                    break;
                }
            }
        }

        /// <summary>Category pages and applets show their own icon; Home, All Items and search show Control Panel's.</summary>
        public LocationIcon AddressIcon
        {
            get
            {
                if (_current == null) return LocationIcon.ControlPanel;
                if (_current.Kind == NavKind.Category)
                {
                    var category = Catalog.FindCategory(_current.Key);
                    if (category != null)
                        return new LocationIcon("category." + category.Id, category.IconSources, category.Icon, category.Accent);
                }
                if (_current.Kind == NavKind.Applet)
                {
                    var applet = Catalog.FindApplet(_current.Key);
                    if (applet != null) return new LocationIcon(applet.Id, applet.IconSources, applet.Icon, applet.Accent);
                }
                return LocationIcon.ControlPanel;
            }
        }

        private BreadcrumbSegment AllItemsSegment() =>
            new BreadcrumbSegment("All Control Panel Items", AllItemsEntry,
                Catalog.Applets.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(a => new NavEntry(NavKind.Applet, a.Id, a.Name)).ToList());

        private BreadcrumbSegment CategorySegment(string categoryId)
        {
            var category = Catalog.FindCategory(categoryId);
            if (category == null) return AllItemsSegment();
            return new BreadcrumbSegment(category.Title, new NavEntry(NavKind.Category, category.Id, category.Title),
                category.Page.Select(e => Catalog.FindApplet(e.Applet))
                    .Select(a => new NavEntry(NavKind.Applet, a.Id, a.Name)).ToList());
        }
    }
}
