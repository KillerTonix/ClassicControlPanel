using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ClassicControlPanel.Models;
using ClassicControlPanel.Services;
using ClassicControlPanel.ViewModels;

namespace ClassicControlPanel.Views
{
    /// <summary>
    /// Applet / category icon. Shows the genuine Windows icon resolved by ShellIconService
    /// (IconId + IconSources) at the monitor's DPI; when none resolves it falls back to a glossy
    /// Windows 7-style tile with a white vector glyph (IconKey + Accent). Sizes: 16, 32, 48.
    /// </summary>
    public class AppletIcon : Control
    {
        // Template comes from the implicit style in Themes/Win7Classic.xaml.

        public static readonly DependencyProperty IconIdProperty = DependencyProperty.Register(
            nameof(IconId), typeof(string), typeof(AppletIcon), new PropertyMetadata(null, OnVisualChanged));

        /// <summary>IEnumerable&lt;string&gt; or a ';'-separated string of ShellIconService sources.</summary>
        public static readonly DependencyProperty IconSourcesProperty = DependencyProperty.Register(
            nameof(IconSources), typeof(object), typeof(AppletIcon), new PropertyMetadata(null, OnVisualChanged));

        private static readonly DependencyPropertyKey ShellImageKey = DependencyProperty.RegisterReadOnly(
            nameof(ShellImage), typeof(ImageSource), typeof(AppletIcon), new PropertyMetadata(null));
        public static readonly DependencyProperty ShellImageProperty = ShellImageKey.DependencyProperty;

        private static readonly DependencyPropertyKey HasShellImageKey = DependencyProperty.RegisterReadOnly(
            nameof(HasShellImage), typeof(bool), typeof(AppletIcon), new PropertyMetadata(false));
        public static readonly DependencyProperty HasShellImageProperty = HasShellImageKey.DependencyProperty;

        public string IconId { get => (string)GetValue(IconIdProperty); set => SetValue(IconIdProperty, value); }
        public object IconSources { get => GetValue(IconSourcesProperty); set => SetValue(IconSourcesProperty, value); }
        public ImageSource ShellImage => (ImageSource)GetValue(ShellImageProperty);
        public bool HasShellImage => (bool)GetValue(HasShellImageProperty);

        private double _dpiScale = 1.0;

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            _dpiScale = newDpi.DpiScaleX;
            UpdateVisual();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (Math.Abs(scale - _dpiScale) > 0.01)
            {
                _dpiScale = scale;
                UpdateVisual();
            }
        }

        private void UpdateShellImage()
        {
            IEnumerable<string> sources = IconSources as IEnumerable<string>;
            if (sources == null && IconSources is string text) sources = ShellIconService.Split(text);

            ImageSource image = null;
            if (!string.IsNullOrEmpty(IconId) || sources != null)
                image = ShellIconService.Get(IconId, sources, (int)Math.Ceiling(IconSize * _dpiScale));

            SetValue(ShellImageKey, image);
            SetValue(HasShellImageKey, image != null);
        }

        public static readonly DependencyProperty IconKeyProperty = DependencyProperty.Register(
            nameof(IconKey), typeof(string), typeof(AppletIcon), new PropertyMetadata(null, OnVisualChanged));

        public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
            nameof(Accent), typeof(string), typeof(AppletIcon), new PropertyMetadata("#2B6CC4", OnVisualChanged));

        public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
            nameof(IconSize), typeof(double), typeof(AppletIcon), new PropertyMetadata(48.0, OnVisualChanged));

        private static readonly DependencyPropertyKey TileBrushKey = DependencyProperty.RegisterReadOnly(
            nameof(TileBrush), typeof(Brush), typeof(AppletIcon), new PropertyMetadata(null));
        public static readonly DependencyProperty TileBrushProperty = TileBrushKey.DependencyProperty;

        private static readonly DependencyPropertyKey TileBorderBrushKey = DependencyProperty.RegisterReadOnly(
            nameof(TileBorderBrush), typeof(Brush), typeof(AppletIcon), new PropertyMetadata(null));
        public static readonly DependencyProperty TileBorderBrushProperty = TileBorderBrushKey.DependencyProperty;

        private static readonly DependencyPropertyKey GlyphKey = DependencyProperty.RegisterReadOnly(
            nameof(Glyph), typeof(ImageSource), typeof(AppletIcon), new PropertyMetadata(null));
        public static readonly DependencyProperty GlyphProperty = GlyphKey.DependencyProperty;

        private static readonly DependencyPropertyKey CornerKey = DependencyProperty.RegisterReadOnly(
            nameof(TileCornerRadius), typeof(CornerRadius), typeof(AppletIcon), new PropertyMetadata(new CornerRadius(6)));
        public static readonly DependencyProperty TileCornerRadiusProperty = CornerKey.DependencyProperty;

        private static readonly DependencyPropertyKey GlyphMarginKey = DependencyProperty.RegisterReadOnly(
            nameof(GlyphMargin), typeof(Thickness), typeof(AppletIcon), new PropertyMetadata(new Thickness(9)));
        public static readonly DependencyProperty GlyphMarginProperty = GlyphMarginKey.DependencyProperty;

        public string IconKey { get => (string)GetValue(IconKeyProperty); set => SetValue(IconKeyProperty, value); }
        public string Accent { get => (string)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
        public double IconSize { get => (double)GetValue(IconSizeProperty); set => SetValue(IconSizeProperty, value); }
        public Brush TileBrush => (Brush)GetValue(TileBrushProperty);
        public Brush TileBorderBrush => (Brush)GetValue(TileBorderBrushProperty);
        public ImageSource Glyph => (ImageSource)GetValue(GlyphProperty);
        public CornerRadius TileCornerRadius => (CornerRadius)GetValue(TileCornerRadiusProperty);
        public Thickness GlyphMargin => (Thickness)GetValue(GlyphMarginProperty);

        public AppletIcon()
        {
            Loaded += OnLoaded;
            UpdateVisual();
        }

        private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((AppletIcon)d).UpdateVisual();

        private void UpdateVisual()
        {
            Color accent;
            try { accent = (Color)ColorConverter.ConvertFromString(string.IsNullOrEmpty(Accent) ? "#2B6CC4" : Accent); }
            catch (FormatException) { accent = Color.FromRgb(0x2B, 0x6C, 0xC4); }

            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop(Blend(accent, Colors.White, 0.35), 0));
            brush.GradientStops.Add(new GradientStop(accent, 0.55));
            brush.GradientStops.Add(new GradientStop(Blend(accent, Colors.Black, 0.25), 1));
            brush.Freeze();
            var border = new SolidColorBrush(Blend(accent, Colors.Black, 0.4));
            border.Freeze();

            SetValue(TileBrushKey, brush);
            SetValue(TileBorderBrushKey, border);
            SetValue(GlyphKey, Application.Current?.TryFindResource("Glyph." + (IconKey ?? string.Empty)) as ImageSource
                               ?? Application.Current?.TryFindResource("Glyph.gadget") as ImageSource);

            double size = IconSize;
            SetValue(CornerKey, new CornerRadius(size <= 16 ? 3 : size <= 32 ? 5 : 7));
            SetValue(GlyphMarginKey, new Thickness(size <= 16 ? 2 : size * 0.18));

            UpdateShellImage();
        }

        private static Color Blend(Color a, Color b, double t) => Color.FromArgb(255,
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    public sealed class LookupEntry
    {
        public string Key { get; set; }
        public string Value { get; set; }
    }

    /// <summary>
    /// Angle (degrees) → frozen RotateTransform about the element's center. Avoids bindings inside a
    /// Transform, which lose their governing element when templated items are torn down.
    /// </summary>
    public sealed class AngleToRotateConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var t = new System.Windows.Media.RotateTransform(value is double d ? d : 0);
            t.Freeze();
            return t;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>Maps a string key to a string value declared in XAML (e.g. device kind → icon sources).</summary>
    [System.Windows.Markup.ContentProperty(nameof(Entries))]
    public sealed class LookupConverter : IValueConverter
    {
        public List<LookupEntry> Entries { get; } = new List<LookupEntry>();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            Entries.FirstOrDefault(e => string.Equals(e.Key, value as string, StringComparison.OrdinalIgnoreCase))?.Value;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>
    /// Vertical stack for a Windows 7 category tile (title, then links). When the tile is taller than the text
    /// (the 48px icon sets its height), the spare space goes half above the title and half between the title
    /// and the links, as measured on Windows 7 SP1 (e.g. "Programs" with its single link).
    /// </summary>
    public class CategoryTextPanel : Panel
    {
        protected override Size MeasureOverride(Size available)
        {
            double width = 0, height = 0;
            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(available.Width, double.PositiveInfinity));
                width = Math.Max(width, child.DesiredSize.Width);
                height += child.DesiredSize.Height;
            }
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double total = 0;
            foreach (UIElement child in InternalChildren) total += child.DesiredSize.Height;
            double extra = InternalChildren.Count > 1 ? Math.Max(0, finalSize.Height - total) : 0;
            double half = Math.Floor(extra / 2); // odd leftovers go below, as on Windows 7
            double y = half;
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                var child = InternalChildren[i];
                child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
                y += child.DesiredSize.Height;
                if (i == 0) y += half;
            }
            return finalSize;
        }
    }

    /// <summary>Chooses the DataTemplate "SettingTemplate.&lt;control&gt;" for a SettingViewModel.</summary>
    public class SettingTemplateSelector : DataTemplateSelector
    {
        public override DataTemplate SelectTemplate(object item, DependencyObject container)
        {
            if (item is SettingViewModel s && container is FrameworkElement fe)
                return fe.TryFindResource("SettingTemplate." + s.Control) as DataTemplate
                       ?? fe.TryFindResource("SettingTemplate.info") as DataTemplate;
            return base.SelectTemplate(item, container);
        }
    }

    /// <summary>Attached behaviour that turns a ProviderTable into a grouped GridView ListView.</summary>
    public static class ProviderTableBehavior
    {
        public static readonly DependencyProperty TableProperty = DependencyProperty.RegisterAttached(
            "Table", typeof(ProviderTable), typeof(ProviderTableBehavior), new PropertyMetadata(null, OnTableChanged));

        public static ProviderTable GetTable(DependencyObject d) => (ProviderTable)d.GetValue(TableProperty);
        public static void SetTable(DependencyObject d, ProviderTable value) => d.SetValue(TableProperty, value);

        private static void OnTableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (!(d is ListView list)) return;
            var table = e.NewValue as ProviderTable;
            list.GroupStyle.Clear();
            if (table == null || table.Rows.Count == 0)
            {
                list.ItemsSource = null;
                list.Visibility = Visibility.Collapsed;
                return;
            }

            var view = new GridView();
            for (int i = 0; i < table.Columns.Count; i++)
            {
                var col = table.Columns[i];
                var gc = new GridViewColumn { Header = col.Header };
                if (col.Width > 0) gc.Width = col.Width;
                if (col.IsFontPreview)
                {
                    gc.CellTemplate = list.TryFindResource("ProviderFontCellTemplate") as DataTemplate;
                }
                else
                {
                    gc.CellTemplate = BuildTextCell(i);
                }
                view.Columns.Add(gc);
            }
            if (table.HasActions)
                view.Columns.Add(new GridViewColumn { Header = string.Empty, Width = double.NaN, CellTemplate = list.TryFindResource("ProviderActionsCellTemplate") as DataTemplate });

            list.View = view;
            if (table.IsGrouped)
            {
                var cv = new ListCollectionView(table.Rows);
                cv.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ProviderRow.Group)));
                if (list.TryFindResource("ProviderGroupStyle") is GroupStyle gs) list.GroupStyle.Add(gs);
                list.ItemsSource = cv;
            }
            else
            {
                list.ItemsSource = table.Rows;
            }
            list.Visibility = Visibility.Visible;
        }

        private static DataTemplate BuildTextCell(int index)
        {
            var factory = new FrameworkElementFactory(typeof(TextBlock));
            factory.SetBinding(TextBlock.TextProperty, new Binding("Cells[" + index + "]"));
            factory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            if (index == 0)
            {
                var style = new Style(typeof(TextBlock));
                var trigger = new DataTrigger { Binding = new Binding(nameof(ProviderRow.IsWarning)), Value = true };
                trigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xB0, 0x30, 0x00))));
                style.Triggers.Add(trigger);
                factory.SetValue(FrameworkElement.StyleProperty, style);
            }
            return new DataTemplate { VisualTree = factory };
        }
    }

    // ---- Converters ---------------------------------------------------------------------------------

    /// <summary>Sound file box (Sound ▸ Sounds): an empty path reads "(None)", and choosing "(None)" clears it.</summary>
    public sealed class SoundFileConverter : IValueConverter
    {
        public const string None = "(None)";
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is string s && s.Length > 0 ? s : None;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is string s && s != None ? s : string.Empty;
    }
    /// <summary>True when the value is set (e.g. enable Properties only while a device is selected).</summary>
    public sealed class NullToBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value != null;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool b = value is bool v && v;
            if (Invert) b = !b;
            return b ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is Visibility v && (v == Visibility.Visible) != Invert;
    }

    public sealed class NullToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool hasValue = value != null && !(value is string s && s.Length == 0);
            if (Invert) hasValue = !hasValue;
            return hasValue ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    public sealed class InverseBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);
    }

    /// <summary>Equality → bool (for radio buttons bound to an int).</summary>
    public sealed class EqualsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            string.Equals(System.Convert.ToString(value, CultureInfo.InvariantCulture), System.Convert.ToString(parameter, CultureInfo.InvariantCulture));
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is bool b && b ? System.Convert.ChangeType(parameter, targetType, CultureInfo.InvariantCulture) : Binding.DoNothing;
    }

    public sealed class FontFamilyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            try { return new FontFamily(value as string ?? "Segoe UI"); }
            catch { return new FontFamily("Segoe UI"); }
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
