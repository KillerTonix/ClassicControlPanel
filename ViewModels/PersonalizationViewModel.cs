using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClassicControlPanel.Models;
using ClassicControlPanel.Services;

namespace ClassicControlPanel.ViewModels
{
    /// <summary>A theme tile: the theme's wallpapers (up to three, fanned) with its window swatch over them.</summary>
    public sealed class ThemeTileViewModel : ObservableObject
    {
        private bool _isCurrent;
        private ImageSource _wallpaper0, _wallpaper1, _wallpaper2;
        private Brush _tint;

        public ThemeTileViewModel(ThemeFile theme, ICommand apply)
        {
            Theme = theme;
            ApplyCommand = apply;
            Swatch = ShellIconService.GetBitmap(ThemeService.ThemeUiModule, theme.SwatchBitmap);
            uint bg = theme.BackgroundColor;
            Background = Frozen(new SolidColorBrush(Color.FromRgb((byte)(bg >> 16), (byte)(bg >> 8), (byte)bg)));
            if (theme.SwatchBitmap == 602 && theme.ColorizationColor.HasValue) _tint = GlassTint(theme.ColorizationColor.Value);
        }

        public ThemeFile Theme { get; }
        public string Name => Theme.DisplayName;
        public ICommand ApplyCommand { get; }
        public bool IsCurrent { get => _isCurrent; set => Set(ref _isCurrent, value); }
        public ImageSource Swatch { get; }
        /// <summary>The colorization color laid over the glass swatch (Aero themes), or null.</summary>
        public Brush Tint { get => _tint; private set => Set(ref _tint, value); }
        /// <summary>The desktop color, for themes without a wallpaper (Classic, High Contrast).</summary>
        public Brush Background { get; }
        public bool HasWallpaper => Theme.Wallpapers.Count > 0;
        public bool IsSlideShow => Theme.Wallpapers.Count > 1;
        public ImageSource Wallpaper0 { get => _wallpaper0; private set => Set(ref _wallpaper0, value); }
        public ImageSource Wallpaper1 { get => _wallpaper1; private set => Set(ref _wallpaper1, value); }
        public ImageSource Wallpaper2 { get => _wallpaper2; private set => Set(ref _wallpaper2, value); }
        public override string ToString() => Name;

        /// <summary>Decodes the wallpapers off the UI thread.</summary>
        public async Task LoadImagesAsync()
        {
            var paths = Theme.Wallpapers.ToList();
            bool autoColor = Theme.SwatchBitmap == 602 && !Theme.ColorizationColor.HasValue;
            var result = await Task.Run(() =>
            {
                var images = paths.Select(p => PersonalizationViewModel.Decode(p, 200)).ToList();
                Brush tint = autoColor && images.Count > 0 && images[0] != null ? GlassTint(AverageColor(images[0])) : null;
                return Tuple.Create(images, tint);
            });
            var list = result.Item1;
            Wallpaper0 = list.Count > 0 ? list[0] : null;
            Wallpaper1 = list.Count > 1 ? list[1] : null;
            Wallpaper2 = list.Count > 2 ? list[2] : null;
            if (result.Item2 != null) Tint = result.Item2;
        }

        /// <summary>The glass picks up the colorization color at its own intensity (alpha).</summary>
        public static Brush GlassTint(uint argb)
        {
            byte a = (byte)Math.Min(255, (argb >> 24) * 0.75);
            return Frozen(new SolidColorBrush(Color.FromArgb(a, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)));
        }

        /// <summary>Windows 8 "automatic" color: the wallpaper's average color.</summary>
        private static uint AverageColor(BitmapSource image)
        {
            var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int stride = bgra.PixelWidth * 4;
            var px = new byte[stride * bgra.PixelHeight];
            bgra.CopyPixels(px, stride, 0);
            long r = 0, g = 0, b = 0, n = px.Length / 4;
            for (int i = 0; i < px.Length; i += 4) { b += px[i]; g += px[i + 1]; r += px[i + 2]; }
            if (n == 0) return 0x8074B8FC;
            return 0xB0000000u | (uint)(r / n) << 16 | (uint)(g / n) << 8 | (uint)(b / n);
        }

        private static Brush Frozen(SolidColorBrush brush) { brush.Freeze(); return brush; }
    }

    public sealed class ThemeGroupViewModel
    {
        public ThemeGroupViewModel(string title, List<ThemeTileViewModel> themes, bool showGetMore)
        {
            Title = title; Themes = themes; ShowGetMore = showGetMore;
        }
        public string Title { get; }
        public List<ThemeTileViewModel> Themes { get; }
        /// <summary>"Aero Themes (7)".</summary>
        public string Header => Title + " (" + Themes.Count + ")";
        public bool ShowGetMore { get; }
        public override string ToString() => Header;
    }

    /// <summary>
    /// Personalization, as on Windows 7: the theme gallery ("Click a theme to change the desktop background, window
    /// color, sounds, and screen saver all at once.") and the four links under it with their current values.
    /// A theme is applied when it is clicked, like the original page; the parts open their own pages.
    /// </summary>
    public sealed class PersonalizationViewModel : DialogViewModelBase
    {
        public const string BackgroundSection = "Desktop Background", ColorSection = "Window Color", ScreenSaverSection = "Screen Saver",
                            DesktopIconsSection = "Desktop Icons";

        private ImageSource _backgroundImage, _windowColorSwatch, _screenSaverIcon;
        private Brush _windowColorTint;
        private string _backgroundName, _windowColorName, _soundsName, _screenSaverName;

        public PersonalizationViewModel(MainViewModel main, AppletDefinition def) : base(main, def, modal: false)
        {
            ApplyThemeCommand = new RelayCommand(async p => { if (p is ThemeTileViewModel t) await ApplyThemeAsync(t); },
                p => p is ThemeTileViewModel && !IsBusy);
            DesktopBackgroundCommand = new RelayCommand(() => Main.OpenApplet(def.Id, BackgroundSection));
            WindowColorCommand = new RelayCommand(() => Main.OpenApplet(def.Id, ColorSection));
            SoundsCommand = new RelayCommand(() => Main.OpenApplet("sound", "sounds"));
            ScreenSaverCommand = new RelayCommand(() => Main.OpenApplet(def.Id, ScreenSaverSection));
            GetMoreThemesCommand = new RelayCommand(() =>
            {
                try { Process.Start(new ProcessStartInfo("https://www.microsoft.com/store/collections/windowsthemes") { UseShellExecute = true }); }
                catch (Exception ex) { UiServices.Error(ex.Message); }
            });
            TroubleshootCommand = new RelayCommand(() => Main.OpenApplet("troubleshooting"));

            Tasks = new List<TaskLinkViewModel>
            {
                new TaskLinkViewModel("Change desktop icons", new RelayCommand(() => Main.OpenApplet(def.Id, DesktopIconsSection)), null),
                new TaskLinkViewModel("Change mouse pointers", new RelayCommand(() => Main.OpenApplet("mouse", "pointers")), null),
                new TaskLinkViewModel("Change your account picture", new RelayCommand(() => Main.OpenApplet("user_accounts")), null)
            };
            SeeAlso = (def.SeeAlso ?? new List<string>())
                .Select(id => main.Catalog.FindApplet(id)).Where(a => a != null)
                .Select(a => new TaskLinkViewModel(a.Name, main.OpenAppletCommand, a.Id)).ToList();
        }

        public ObservableCollection<ThemeGroupViewModel> Groups { get; } = new ObservableCollection<ThemeGroupViewModel>();
        public List<TaskLinkViewModel> Tasks { get; }
        public List<TaskLinkViewModel> SeeAlso { get; }
        public ICommand ApplyThemeCommand { get; }
        public ICommand DesktopBackgroundCommand { get; }
        public ICommand WindowColorCommand { get; }
        public ICommand SoundsCommand { get; }
        public ICommand ScreenSaverCommand { get; }
        public ICommand GetMoreThemesCommand { get; }
        public ICommand TroubleshootCommand { get; }
        /// <summary>Windows 7 offers to troubleshoot Aero effects; there is no Aero glass on Windows 8 and later.</summary>
        public bool ShowTroubleshoot => CapabilityProbe.IsWindows7;

        public ImageSource BackgroundImage { get => _backgroundImage; private set => Set(ref _backgroundImage, value); }
        public string BackgroundName { get => _backgroundName; private set => Set(ref _backgroundName, value); }
        public ImageSource WindowColorSwatch { get => _windowColorSwatch; private set => Set(ref _windowColorSwatch, value); }
        public Brush WindowColorTint { get => _windowColorTint; private set => Set(ref _windowColorTint, value); }
        public string WindowColorName { get => _windowColorName; private set => Set(ref _windowColorName, value); }
        public string SoundsName { get => _soundsName; private set => Set(ref _soundsName, value); }
        public string ScreenSaverName { get => _screenSaverName; private set => Set(ref _screenSaverName, value); }
        /// <summary>The screen saver's own icon; null shows the "None" picture.</summary>
        public ImageSource ScreenSaverIcon { get => _screenSaverIcon; private set => Set(ref _screenSaverIcon, value); }
        public bool HasScreenSaverIcon => _screenSaverIcon != null;
        /// <summary>
        /// Windows 7 takes the Sounds and "no screen saver" pictures from .cpl modules, which this app never loads; the
        /// Sound and Display applets' own icons stand in for them.
        /// </summary>
        public ImageSource SoundsIcon => AppletIcon("sound");
        public ImageSource NoScreenSaverIcon => AppletIcon("display");

        private ImageSource AppletIcon(string id)
        {
            var applet = Main.Catalog.FindApplet(id);
            return applet == null ? null : ShellIconService.Get(applet.Id, applet.IconSources, 48);
        }

        public override async void Reload()
        {
            Loading = true;
            var data = await Task.Run(() => new
            {
                Themes = ThemeService.LoadThemes(),
                Current = ThemeService.CurrentThemePath(),
                Wallpaper = ThemeService.CurrentWallpaperSource(),
                Sounds = ThemeService.SoundSchemeName(),
                ScreenSaver = ThemeService.ScreenSaverPath()
            });

            bool win7 = CapabilityProbe.IsWindows7;
            var tiles = data.Themes.Select(t => new ThemeTileViewModel(t, ApplyThemeCommand)
            {
                IsCurrent = ThemeService.SamePath(t.Path, data.Current)
            }).ToList();
            Groups.Clear();
            Groups.Add(new ThemeGroupViewModel("My Themes", tiles.Where(t => t.Theme.Group == ThemeGroup.My).ToList(), true));
            Groups.Add(new ThemeGroupViewModel(win7 ? "Aero Themes" : "Windows Default Themes",
                tiles.Where(t => t.Theme.Group == ThemeGroup.Default).ToList(), false));
            Groups.Add(new ThemeGroupViewModel(win7 ? "Basic and High Contrast Themes" : "High Contrast Themes",
                tiles.Where(t => t.Theme.Group == ThemeGroup.Basic).ToList(), false));

            // The four links: the current picture, window color, sound scheme and screen saver.
            var current = tiles.FirstOrDefault(t => t.IsCurrent);
            SoundsName = data.Sounds;
            ScreenSaverName = ThemeService.ScreenSaverName(data.ScreenSaver);
            ScreenSaverIcon = data.ScreenSaver == null ? null : ShellIconService.Get(null, new[] { "res:" + data.ScreenSaver + ",0" }, 48);
            Raise(nameof(HasScreenSaverIcon));
            WindowColorSwatch = current?.Swatch ?? ShellIconService.GetBitmap(ThemeService.ThemeUiModule, 602);
            WindowColorTint = current?.Tint;
            WindowColorName = current == null ? "Custom"
                : current.Theme.SwatchBitmap != 602 ? current.Name
                : NamedColor(current.Theme.ColorizationColor);
            string wallpaper = data.Wallpaper;
            var picture = await Task.Run(() => new
            {
                Image = wallpaper == null ? null : Decode(wallpaper, 144),
                Name = ThemeService.WallpaperDisplayName(wallpaper)
            });
            BackgroundImage = picture.Image;
            BackgroundName = current != null && current.IsSlideShow ? "Slide Show" : picture.Name;
            Loading = false;

            foreach (var tile in tiles) await tile.LoadImagesAsync();
            if (current != null && current.Tint != null) WindowColorTint = current.Tint;
        }

        private async Task ApplyThemeAsync(ThemeTileViewModel tile)
        {
            if (tile.IsCurrent) return;
            IsBusy = true;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                string error = await Task.Run(() => ThemeService.Apply(tile.Theme.Path));
                if (error != null) { StatusIsError = true; StatusMessage = error; }
                else StatusMessage = null;
            }
            finally
            {
                Mouse.OverrideCursor = null;
                IsBusy = false;
            }
            Reload();
        }

        /// <summary>Windows 7 names the glass colors ("Sky"); any other color is "Custom".</summary>
        private static string NamedColor(uint? argb)
        {
            switch (argb)
            {
                case 0x6B74B8FC: return "Sky";
                default: return "Custom";
            }
        }

        /// <summary>A frozen thumbnail decoded at the given pixel width, or null.</summary>
        internal static BitmapSource Decode(string path, int width)
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path);
                image.DecodePixelWidth = width;
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception) { return null; }
        }

        protected override Task<bool> ApplyCoreAsync() => Task.FromResult(true);
    }
}
