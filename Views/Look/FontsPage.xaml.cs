using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClassicControlPanel.Views.Look
{
    /// <summary>The Fonts folder: one tile per installed font family, listed off the UI thread.</summary>
    public partial class FontsPage : UserControl
    {
        public sealed class FontTile
        {
            public string Name { get; set; }
            public FontFamily Family { get; set; }
            public bool Stacked { get; set; }
            public override string ToString() => Name;
        }

        public FontsPage()
        {
            InitializeComponent();
            Loaded += async (s, e) =>
            {
                if (FontList.ItemsSource != null) return;
                List<FontTile> tiles = await Task.Run(() => Fonts.SystemFontFamilies
                    .Select(f => new FontTile { Name = f.Source, Family = f, Stacked = SafeFaceCount(f) > 1 })
                    .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList());
                FontList.ItemsSource = tiles;
                CountText.Text = tiles.Count + " items";
            };
        }

        private static int SafeFaceCount(FontFamily family)
        {
            try { return family.FamilyTypefaces.Count; }
            catch (Exception) { return 1; }
        }
    }
}
