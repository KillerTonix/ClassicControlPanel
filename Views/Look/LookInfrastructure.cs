using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using ClassicControlPanel.Services;
using ClassicControlPanel.ViewModels;

namespace ClassicControlPanel.Views.Look
{
    /// <summary>
    /// Finds the Windows 7 look-alike screen of an applet by convention: applet id "folder_options" →
    /// <c>FolderOptionsPage</c> (a UserControl shown in the main window) or <c>FolderOptionsDialog</c> (a modal
    /// <see cref="LookDialog"/>), both in this namespace.
    /// </summary>
    public static class LookViews
    {
        /// <summary>The loaded catalog (set at startup), for applet icons in the screens.</summary>
        public static Models.CatalogDocument Catalog { get; set; }

        private static string TypeName(string id, string suffix) =>
            typeof(LookViews).Namespace + "." +
            string.Concat((id ?? string.Empty).Split(new[] { '_', '-' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(p => char.ToUpper(p[0], CultureInfo.InvariantCulture) + p.Substring(1))) + suffix;

        private static Type Find(string id, string suffix) => typeof(LookViews).Assembly.GetType(TypeName(id, suffix), false, true);

        public static string KindOf(string id) =>
            Find(id, "Page") != null ? "page" : Find(id, "Dialog") != null ? "dialog" : null;

        public static FrameworkElement CreatePage(string id)
        {
            var type = Find(id, "Page");
            return type == null ? null : (FrameworkElement)Activator.CreateInstance(type);
        }

        public static Window CreateDialog(string id)
        {
            var type = Find(id, "Dialog");
            return type == null ? null : (Window)Activator.CreateInstance(type);
        }
    }

    /// <summary>
    /// <c>l:LookIcon.Applet="troubleshooting"</c> on an Image: that applet's genuine icon (its catalog icon_sources) at
    /// <c>l:LookIcon.Size</c> pixels (default 48). <c>l:LookIcon.Source="res:imageres.dll,-81"</c> loads one resource.
    /// </summary>
    /// <summary>The line under a power plan on the Power Options page, as Windows 7 words it for the built-in plans.</summary>
    public sealed class PowerPlanDescription : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string plan = value as string ?? "";
            if (plan.IndexOf("Balanced", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Automatically balances performance with energy consumption on capable hardware.";
            if (plan.IndexOf("saver", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Saves energy by reducing your computer’s performance where possible.";
            if (plan.IndexOf("performance", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Favors performance, but may use more energy.";
            return "";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    public static class LookIcon
    {
        public static readonly DependencyProperty AppletProperty = DependencyProperty.RegisterAttached(
            "Applet", typeof(string), typeof(LookIcon), new PropertyMetadata(null, (d, e) => Update(d)));
        public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
            "Source", typeof(string), typeof(LookIcon), new PropertyMetadata(null, (d, e) => Update(d)));
        public static readonly DependencyProperty SizeProperty = DependencyProperty.RegisterAttached(
            "Size", typeof(int), typeof(LookIcon), new PropertyMetadata(48, (d, e) => Update(d)));

        public static string GetApplet(DependencyObject d) => (string)d.GetValue(AppletProperty);
        public static void SetApplet(DependencyObject d, string v) => d.SetValue(AppletProperty, v);
        public static string GetSource(DependencyObject d) => (string)d.GetValue(SourceProperty);
        public static void SetSource(DependencyObject d, string v) => d.SetValue(SourceProperty, v);
        public static int GetSize(DependencyObject d) => (int)d.GetValue(SizeProperty);
        public static void SetSize(DependencyObject d, int v) => d.SetValue(SizeProperty, v);

        private static void Update(DependencyObject d)
        {
            if (!(d is Image image)) return;
            int size = GetSize(d);
            image.Width = image.Height = size;
            // Source: "res:..|clsid:..|applet:<id>" tried in order; "applet:<id>" stands for that applet's catalog icon sources.
            string source = GetSource(d);
            string appletId = GetApplet(d);
            if (string.IsNullOrEmpty(source))
            {
                var applet = LookViews.Catalog?.FindApplet(appletId);
                image.Source = applet == null ? null : ShellIconService.Get(applet.Id, applet.IconSources, size);
                return;
            }
            var sources = new System.Collections.Generic.List<string>();
            foreach (string part in source.Split('|'))
            {
                if (!part.StartsWith("applet:", StringComparison.OrdinalIgnoreCase)) { sources.Add(part); continue; }
                var applet = LookViews.Catalog?.FindApplet(part.Substring(7));
                if (applet?.IconSources != null) sources.AddRange(applet.IconSources);
            }
            image.Source = ShellIconService.Get(null, sources, size);
        }
    }

    /// <summary>Hosts a look-alike page for the <see cref="LookViewModel"/> it is given as DataContext.</summary>
    public sealed class LookHost : ContentControl
    {
        public LookHost()
        {
            Focusable = false;
            DataContextChanged += (s, e) =>
                Content = (e.NewValue as LookViewModel) is LookViewModel vm ? LookViews.CreatePage(vm.Definition.Id) : null;
        }
    }

    /// <summary>
    /// A Windows 7 Control Panel page: the 200px task pane (Control Panel Home, the page's own links in
    /// <see cref="Pane"/>, "See also" links in <see cref="SeeAlso"/> at the bottom) and the content 23px right of it.
    /// Without pane content the page has no pane (e.g. Screen Resolution).
    /// </summary>
    public class Win7Page : ContentControl
    {
        public static readonly DependencyProperty PaneProperty =
            DependencyProperty.Register(nameof(Pane), typeof(object), typeof(Win7Page), new PropertyMetadata(null));
        public static readonly DependencyProperty SeeAlsoProperty =
            DependencyProperty.Register(nameof(SeeAlso), typeof(object), typeof(Win7Page), new PropertyMetadata(null));
        public static readonly DependencyProperty FooterProperty =
            DependencyProperty.Register(nameof(Footer), typeof(object), typeof(Win7Page), new PropertyMetadata(null));
        public static readonly DependencyProperty FluidProperty =
            DependencyProperty.Register(nameof(Fluid), typeof(bool), typeof(Win7Page), new PropertyMetadata(false));
        public static readonly DependencyProperty ScrollsProperty =
            DependencyProperty.Register(nameof(Scrolls), typeof(bool), typeof(Win7Page), new PropertyMetadata(true));
        public static readonly DependencyProperty ShowPaneProperty =
            DependencyProperty.Register(nameof(ShowPane), typeof(bool), typeof(Win7Page), new PropertyMetadata(true));
        public static readonly DependencyProperty FluidMinWidthProperty =
            DependencyProperty.Register(nameof(FluidMinWidth), typeof(double), typeof(Win7Page), new PropertyMetadata(480.0));
        public static readonly DependencyProperty ShowHomeProperty =
            DependencyProperty.Register(nameof(ShowHome), typeof(bool), typeof(Win7Page), new PropertyMetadata(true));

        public object Pane { get => GetValue(PaneProperty); set => SetValue(PaneProperty, value); }
        public object SeeAlso { get => GetValue(SeeAlsoProperty); set => SetValue(SeeAlsoProperty, value); }
        /// <summary>A command bar under the page (e.g. Save / Cancel), outside the scrolling area.</summary>
        public object Footer { get => GetValue(FooterProperty); set => SetValue(FooterProperty, value); }
        /// <summary>True: the content takes the window's width and wraps, down to <see cref="FluidMinWidth"/>.</summary>
        public bool Fluid { get => (bool)GetValue(FluidProperty); set => SetValue(FluidProperty, value); }
        /// <summary>False: the content fills the area right of the pane with no margin and scrolls itself (Explorer folder views).</summary>
        public bool Scrolls { get => (bool)GetValue(ScrollsProperty); set => SetValue(ScrollsProperty, value); }
        public bool ShowPane { get => (bool)GetValue(ShowPaneProperty); set => SetValue(ShowPaneProperty, value); }
        public bool ShowHome { get => (bool)GetValue(ShowHomeProperty); set => SetValue(ShowHomeProperty, value); }
        /// <summary>Narrowest width a <see cref="Fluid"/> page wraps to; below it the page scrolls sideways.</summary>
        public double FluidMinWidth { get => (double)GetValue(FluidMinWidthProperty); set => SetValue(FluidMinWidthProperty, value); }
    }

    /// <summary>Width of a fluid page's content: the viewport less the page margins (23 + 20), but at least FluidMinWidth.</summary>
    public sealed class FluidWidthConverter : System.Windows.Data.IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            double viewport = values[0] is double v ? v : 0, min = values[1] is double m ? m : 0;
            return Math.Max(viewport - 43, min);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>OK / Cancel / Apply of a property sheet, right-aligned, bound to the dialog view model's commands.</summary>
    public sealed class DialogButtons : StackPanel
    {
        public static readonly DependencyProperty ShowApplyProperty =
            DependencyProperty.Register(nameof(ShowApply), typeof(bool), typeof(DialogButtons),
                new PropertyMetadata(true, (d, e) => ((DialogButtons)d)._apply.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed));

        private readonly Button _apply;

        public DialogButtons()
        {
            Orientation = Orientation.Horizontal;
            HorizontalAlignment = HorizontalAlignment.Right;
            Margin = new Thickness(0, 6, 0, 0);
            Children.Add(Make("OK", "OkCommand", b => b.IsDefault = true));
            Children.Add(Make("Cancel", "CancelCommand", b => b.IsCancel = true));
            Children.Add(_apply = Make("_Apply", "ApplyCommand", null));
            Loaded += (s, e) =>
            {
                foreach (Button b in Children) b.SetResourceReference(StyleProperty, "L.DialogButton");
            };
        }

        public bool ShowApply { get => (bool)GetValue(ShowApplyProperty); set => SetValue(ShowApplyProperty, value); }

        private static Button Make(string text, string command, Action<Button> setup)
        {
            var b = new Button { Content = text };
            b.SetBinding(Button.CommandProperty, new System.Windows.Data.Binding(command));
            System.Windows.Automation.AutomationProperties.SetName(b, text.Replace("_", ""));
            setup?.Invoke(b);
            return b;
        }
    }

    /// <summary>A classic property-sheet dialog: Segoe UI 9pt, #F0F0F0, no caption icon or min/max, centered.</summary>
    /// <summary>
    /// A button that opens one catalog section as a sub-dialog of a look-alike dialog (Windows 7's "LAN settings",
    /// "Additional settings..."): <c>l:LookSub.Section="LAN settings" l:LookSub.Title="Local Area Network (LAN) Settings"</c>.
    /// The section's settings are the dialog's own, so they stay pending until the main dialog's OK / Apply.
    /// </summary>
    public static class LookSub
    {
        public static readonly DependencyProperty SectionProperty = DependencyProperty.RegisterAttached(
            "Section", typeof(string), typeof(LookSub), new PropertyMetadata(null, OnSectionChanged));
        public static readonly DependencyProperty TitleProperty = DependencyProperty.RegisterAttached(
            "Title", typeof(string), typeof(LookSub), new PropertyMetadata(null));

        public static string GetSection(DependencyObject d) => (string)d.GetValue(SectionProperty);
        public static void SetSection(DependencyObject d, string v) => d.SetValue(SectionProperty, v);
        public static string GetTitle(DependencyObject d) => (string)d.GetValue(TitleProperty);
        public static void SetTitle(DependencyObject d, string v) => d.SetValue(TitleProperty, v);

        private sealed class SectionHost
        {
            public SectionHost(SettingSectionViewModel section) { Sections = new[] { section }; }
            public SettingSectionViewModel[] Sections { get; }
            public bool IsLoading => false;
        }

        private static void OnSectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is System.Windows.Controls.Primitives.ButtonBase button)) return;
            button.Click -= OnClick;
            if (e.NewValue != null) button.Click += OnClick;
        }

        private static void OnClick(object sender, RoutedEventArgs e)
        {
            var button = (FrameworkElement)sender;
            string name = GetSection(button);
            var section = (button.DataContext as DialogViewModelBase)?.Settings?.Sections
                .FirstOrDefault(s => string.Equals(s.Title, name, StringComparison.OrdinalIgnoreCase));
            if (section == null) return;
            var dialog = new LookDialog { Title = GetTitle(button) ?? name, Owner = Window.GetWindow(button) };
            var ok = new Button { Content = "OK", IsDefault = true };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            ok.Click += (s, a) => dialog.DialogResult = true;
            foreach (var b in new[] { ok, cancel }) b.SetResourceReference(FrameworkElement.StyleProperty, "L.DialogButton");
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            var panel = new DockPanel { Margin = new Thickness(11), Width = 400 };
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            panel.Children.Add(new SettingsPanel { DataContext = new SectionHost(section) });
            dialog.Content = panel;
            dialog.ShowDialog();
        }
    }

    public class LookDialog : Window
    {
        public LookDialog()
        {
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.WidthAndHeight;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
            DialogFont = "8";
            SourceInitialized += (s, e) => Win32Interop.ApplyDialogFrame(new WindowInteropHelper(this).Handle);
        }

        private string _dialogFont;

        /// <summary>
        /// The original dialog's font: "8" = MS Shell Dlg 2 8pt (Segoe UI 11px, most property sheets), "9" = Segoe UI 9pt
        /// (newer dialogs such as Region and Language), "tahoma" = classic unthemed dialogs (Tahoma 8pt).
        /// </summary>
        public string DialogFont
        {
            get => _dialogFont;
            set
            {
                _dialogFont = value;
                if (string.Equals(value, "tahoma", StringComparison.OrdinalIgnoreCase))
                {
                    FontFamily = new FontFamily("Tahoma");
                    FontSize = 11;
                    return;
                }
                FontFamily = new FontFamily("Segoe UI");
                var font = ReferenceSize() ?? (value == "9" ? SegoeSize9.Value : SegoeSize8.Value);
                FontSize = font.Size;
                TextOptions.SetTextFormattingMode(this, font.Mode);
                SheetTabs = value == "9";
            }
        }

        private string _fontReference;

        /// <summary>
        /// "text|width": a line of this dialog's own Windows 7 capture and its drawn width in pixels (the dark-pixel extent),
        /// to calibrate the font against when the dialog doesn't match the shared reference line (Windows 7 dialogs differ:
        /// System Properties draws its text about 6% narrower than Folder Options).
        /// </summary>
        public string FontReference
        {
            get => _fontReference;
            set { _fontReference = value; DialogFont = _dialogFont; }
        }

        private static readonly Dictionary<string, DialogTextSize> ReferenceSizes = new Dictionary<string, DialogTextSize>();

        private DialogTextSize? ReferenceSize()
        {
            if (string.IsNullOrEmpty(_fontReference)) return null;
            int bar = _fontReference.LastIndexOf('|');
            if (bar <= 0 || !double.TryParse(_fontReference.Substring(bar + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double px)) return null;
            string key = _dialogFont + "/" + _fontReference;
            if (!ReferenceSizes.TryGetValue(key, out var size))
                ReferenceSizes[key] = size = Calibrate(_fontReference.Substring(0, bar), px + 1, _dialogFont == "9" ? 12 : 11);
            return size;
        }

        private bool _sheetTabs;

        /// <summary>
        /// Tabs in the property sheet's 8pt font while the pages use 9pt (Date and Time, Region and Language: measured,
        /// their tabs are as wide as 8pt text). On by default with <see cref="DialogFont"/> "9".
        /// </summary>
        public bool SheetTabs
        {
            get => _sheetTabs;
            set
            {
                _sheetTabs = value;
                if (!value) { Resources.Remove(typeof(TabItem)); return; }
                // Only the header text: the page content inherits the TabItem's own font size.
                var text = new FrameworkElementFactory(typeof(TextBlock));
                text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
                text.SetValue(TextBlock.FontSizeProperty, SegoeSize8.Value.Size);
                text.SetValue(TextOptions.TextFormattingModeProperty, SegoeSize8.Value.Mode);
                var tab = new Style(typeof(TabItem), TryFindResource(typeof(TabItem)) as Style);
                tab.Setters.Add(new Setter(HeaderedContentControl.HeaderTemplateProperty, new DataTemplate { VisualTree = text }));
                Resources[typeof(TabItem)] = tab;
            }
        }

        // Windows 7 draws these with GDI hinting; WPF's Display-mode widths for the same pixel size differ by OS (Windows
        // 10's Segoe UI is wider than Windows 7's, and WPF on Windows 7 is wider than GDI). So the size is chosen at run
        // time from a measured Windows 7 line, so wrapping matches the original.
        private static readonly Lazy<DialogTextSize> SegoeSize8 = new Lazy<DialogTextSize>(() =>
            Calibrate("You can apply the view (such as Details or Icons) that", 254, 11));      // Folder Options ▸ View
        private static readonly Lazy<DialogTextSize> SegoeSize9 = new Lazy<DialogTextSize>(() =>
            Calibrate("Go online to learn about changing languages and regional formats", 351, 12)); // Region ▸ Formats

        /// <summary>
        /// Display mode (crisp, hinted) snaps glyphs to whole pixels, so its widths come in steps: at 96 DPI the 8pt line
        /// is 234 or 269 px against Windows 7's 254. Display mode is kept when a step lands within 2% (no wider than
        /// Windows 7: wider breaks lines); otherwise Ideal mode at the exact size, whose widths scale smoothly.
        /// </summary>
        private static DialogTextSize Calibrate(string text, double win7Width, double nominal)
        {
            // Measure at the screen's pixels per DIP: Display-mode hinting depends on the device pixel size.
            double pixelsPerDip = VisualTreeHelper.GetDpi(new DrawingVisual()).PixelsPerDip;
            var typeface = new Typeface("Segoe UI");
            Func<double, TextFormattingMode, double> width = (size, mode) =>
                new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size,
                                  Brushes.Black, null, mode, pixelsPerDip).WidthIncludingTrailingWhitespace;

            double best = nominal - 2, bestWidth = 0;
            for (double size = nominal - 2; size <= nominal + 0.51; size += 0.25)
            {
                double w = width(size, TextFormattingMode.Display);
                if (w <= win7Width + 1) { best = size; bestWidth = w; }
            }
            if (bestWidth >= win7Width * 0.98) return new DialogTextSize(best, TextFormattingMode.Display);
            double exact = nominal * win7Width / width(nominal, TextFormattingMode.Ideal);
            return new DialogTextSize(exact, TextFormattingMode.Ideal);
        }
    }

    /// <summary>A look dialog's font size and the text formatting mode it was calibrated for.</summary>
    internal struct DialogTextSize
    {
        public DialogTextSize(double size, TextFormattingMode mode) { Size = size; Mode = mode; }
        public double Size { get; }
        public TextFormattingMode Mode { get; }
    }
}
