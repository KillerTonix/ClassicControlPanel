using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace ClassicControlPanel.Views.Look
{
    /// <summary>Gadget Gallery: the gadgets installed on this PC (Windows Sidebar, Windows 7 and Vista only), read-only.</summary>
    public partial class DesktopGadgetsPage : UserControl
    {
        public sealed class Gadget
        {
            public string Name { get; set; }
            public ImageSource Icon { get; set; }
            public override string ToString() => Name;
        }

        public DesktopGadgetsPage()
        {
            InitializeComponent();
            Loaded += async (s, e) =>
            {
                var gadgets = await Task.Run(() => Find());
                Tiles.ItemsSource = gadgets;
                None.Visibility = gadgets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            };
        }

        private static List<Gadget> Find()
        {
            var dirs = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Sidebar", "Gadgets"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows Sidebar", "Gadgets")
            };
            var list = new List<Gadget>();
            foreach (var root in dirs.Where(Directory.Exists))
            {
                string[] folders;
                try { folders = Directory.GetDirectories(root, "*.gadget"); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { continue; }
                foreach (var folder in folders)
                {
                    try { list.Add(Read(folder)); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException || ex is NotSupportedException) { }
                }
            }
            return list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // gadget.xml sits in a culture folder (en-US\) or the gadget's root; <name> and <icons><icon src=".."/>.
        private static Gadget Read(string folder)
        {
            string name = Path.GetFileNameWithoutExtension(folder);
            string baseDir = new[] { CultureInfo.CurrentUICulture.Name, "en-US", "" }
                .Select(c => Path.Combine(folder, c))
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "gadget.xml"))) ?? folder;
            string iconFile = null;
            string manifest = Path.Combine(baseDir, "gadget.xml");
            if (File.Exists(manifest))
            {
                var doc = XDocument.Load(manifest);
                string n = doc.Root?.Element("name")?.Value;
                if (!string.IsNullOrWhiteSpace(n)) name = n.Trim();
                string src = doc.Descendants("icon").Select(i => (string)i.Attribute("src")).FirstOrDefault(v => !string.IsNullOrEmpty(v));
                if (src != null) iconFile = new[] { Path.Combine(baseDir, src), Path.Combine(folder, src) }.FirstOrDefault(File.Exists);
            }
            iconFile = iconFile ?? new[] { Path.Combine(baseDir, "icon.png"), Path.Combine(folder, "icon.png") }.FirstOrDefault(File.Exists);
            ImageSource icon = null;
            if (iconFile != null)
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(iconFile);
                bmp.EndInit();
                bmp.Freeze();
                icon = bmp;
            }
            return new Gadget { Name = name, Icon = icon };
        }
    }
}
