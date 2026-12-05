using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using ClassicControlPanel.Models;
using ClassicControlPanel.Services;

namespace ClassicControlPanel.ViewModels
{
    public sealed class TaskLinkViewModel
    {
        public TaskLinkViewModel(string text, ICommand command, object parameter, bool showShield = false)
        {
            Text = text; Command = command; Parameter = parameter; ShowShield = showShield;
        }
        public string Text { get; }
        public ICommand Command { get; }
        public object Parameter { get; }
        public bool ShowShield { get; }
        /// <summary>Category pages draw a thin bar after every link of an applet except its last.</summary>
        public bool HasSeparator { get; set; }
    }

    public sealed class AppletTileViewModel
    {
        public AppletTileViewModel(MainViewModel main, AppletDefinition def)
        {
            Definition = def;
            OpenCommand = main.OpenAppletCommand;
        }
        public AppletDefinition Definition { get; }
        public string Id => Definition.Id;
        public string Name => Definition.Name;
        public string IconKey => Definition.Icon;
        public string Accent => Definition.Accent;
        public string IconId => Definition.Id;
        public IList<string> IconSources => Definition.IconSources;
        public string Description => Definition.Description;
        public ICommand OpenCommand { get; }
    }

    public sealed class CategoryTileViewModel
    {
        public CategoryTileViewModel(MainViewModel main, CategoryDefinition def)
        {
            Definition = def;
            OpenCommand = main.OpenCategoryCommand;
            Links = def.Links.Where(l => CapabilityProbe.Check(l.When))
                .Select(l => new TaskLinkViewModel(l.Text, main.OpenTaskCommand, l, l.Admin)).ToList();
        }
        public CategoryDefinition Definition { get; }
        public string Id => Definition.Id;
        public string Title => Definition.Title;
        public string IconKey => Definition.Icon;
        public string Accent => Definition.Accent;
        /// <summary>Override-file name; prefixed so it cannot collide with an applet of the same id.</summary>
        public string IconId => "category." + Definition.Id;
        public IList<string> IconSources => Definition.IconSources;
        public List<TaskLinkViewModel> Links { get; }
        public ICommand OpenCommand { get; }
    }

    /// <summary>One applet on a category or search-results page: icon, green title, blue task links.</summary>
    public sealed class AppletEntryViewModel
    {
        public AppletEntryViewModel(AppletTileViewModel tile, List<TaskLinkViewModel> tasks)
        {
            Tile = tile; Tasks = tasks;
            for (int i = 0; i < tasks.Count; i++) tasks[i].HasSeparator = i < tasks.Count - 1;
        }
        public AppletTileViewModel Tile { get; }
        public List<TaskLinkViewModel> Tasks { get; }
    }

    public sealed class CategoryNavItem
    {
        public string Title { get; set; }
        public bool IsCurrent { get; set; }
        public ICommand Command { get; set; }
        public object Parameter { get; set; }
    }

    /// <summary>"Adjust your computer's settings" — the eight Windows 7 categories in two columns.</summary>
    public sealed class HomePageViewModel
    {
        public HomePageViewModel(MainViewModel main)
        {
            var tiles = main.Catalog.Categories.Select(c => new CategoryTileViewModel(main, c)).ToList();
            int half = (tiles.Count + 1) / 2;
            LeftColumn = tiles.Take(half).ToList();
            RightColumn = tiles.Skip(half).ToList();
        }
        public List<CategoryTileViewModel> LeftColumn { get; }
        public List<CategoryTileViewModel> RightColumn { get; }
    }

    /// <summary>All Control Panel Items in Large or Small icons, alphabetical, column-major.</summary>
    public sealed class AllItemsPageViewModel
    {
        public AllItemsPageViewModel(MainViewModel main, bool large)
        {
            IsLarge = large;
            Items = main.Catalog.Applets
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new AppletTileViewModel(main, a))
                .ToList();
        }
        public bool IsLarge { get; }
        public List<AppletTileViewModel> Items { get; }
    }

    /// <summary>A category page ("System and Security") or the search results page.</summary>
    public sealed class CategoryPageViewModel
    {
        public CategoryPageViewModel(MainViewModel main, CategoryDefinition category)
        {
            Title = category.Title;
            Nav = BuildNav(main, category.Id);
            // Windows 7's own selection and order of applets and links for this page (see catalog "page").
            Entries = category.Page
                .Where(e => CapabilityProbe.Check(e.When))
                .Select(e => new AppletEntryViewModel(new AppletTileViewModel(main, main.Catalog.FindApplet(e.Applet)),
                    Links(main, e.Links)))
                .ToList();
            HomeCommand = main.HomeCommand;
        }

        public CategoryPageViewModel(MainViewModel main, string query)
        {
            IsSearch = true;
            Title = "Search Results";
            Nav = BuildNav(main, null);
            HomeCommand = main.HomeCommand;

            var words = query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.ToLowerInvariant()).ToArray();
            var results = new List<Tuple<int, AppletEntryViewModel>>();
            foreach (var applet in main.Catalog.Applets)
            {
                var settings = main.Catalog.SettingsFor(applet.Id).ToList();
                string haystack = string.Join(" ", new[] { applet.Name, applet.Description, applet.Heading }
                    .Concat(applet.Keywords)
                    .Concat(applet.Tasks.Select(t => t.Text))
                    .Concat(settings.Select(s => s.Label + " " + s.Section))).ToLowerInvariant();
                if (!words.All(haystack.Contains)) continue;

                int score = words.All(w => applet.Name.ToLowerInvariant().Contains(w)) ? 0 : 1;
                var tasks = Tasks(main, applet);
                var matchingSettings = settings
                    .Where(s => !s.HasTable && words.All(w => ((s.Label ?? "") + " " + s.Section).ToLowerInvariant().Contains(w)))
                    .Take(5)
                    .Select(s => new TaskLinkViewModel(s.Label, main.OpenAppletCommand, applet.Id, s.RequiresAdmin));
                tasks.AddRange(matchingSettings);
                results.Add(Tuple.Create(score, new AppletEntryViewModel(new AppletTileViewModel(main, applet), tasks)));
            }
            Entries = results.OrderBy(r => r.Item1).ThenBy(r => r.Item2.Tile.Name).Select(r => r.Item2).ToList();
            EmptyText = Entries.Count == 0 ? "No items match your search." : null;
            ResultSummary = Entries.Count == 0 ? null : $"Search results for \"{query}\"";
        }

        private static List<CategoryNavItem> BuildNav(MainViewModel main, string currentId) =>
            main.Catalog.Categories.Select(c => new CategoryNavItem
            {
                Title = c.Title,
                IsCurrent = string.Equals(c.Id, currentId, StringComparison.OrdinalIgnoreCase),
                Command = main.OpenCategoryCommand,
                Parameter = c.Id
            }).ToList();

        private static List<TaskLinkViewModel> Links(MainViewModel main, IEnumerable<TaskLink> links) =>
            links.Where(l => CapabilityProbe.Check(l.When))
                .Select(l => new TaskLinkViewModel(l.Text, main.OpenTaskCommand, l, l.Admin)).ToList();

        private static List<TaskLinkViewModel> Tasks(MainViewModel main, AppletDefinition applet) =>
            applet.Tasks.Where(t => CapabilityProbe.Check(t.When)).Select(t => new TaskLinkViewModel(t.Text, main.OpenTaskCommand,
                new TaskLink { Text = t.Text, Applet = t.Applet ?? applet.Id, Section = t.Section, Admin = t.Admin }, t.Admin)).ToList();

        public string Title { get; }
        public bool IsSearch { get; }
        public string ResultSummary { get; }
        public string EmptyText { get; }
        public bool HasEmptyText => !string.IsNullOrEmpty(EmptyText);
        public List<CategoryNavItem> Nav { get; }
        public List<AppletEntryViewModel> Entries { get; }
        public ICommand HomeCommand { get; }
    }
}
