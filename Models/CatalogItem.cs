using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace ClassicControlPanel.Models
{
    // ------------------------------------------------------------------
    //  catalog.json schema
    // ------------------------------------------------------------------

    [DataContract]
    public sealed class CatalogDocument
    {
        [DataMember(Name = "version")] public string Version { get; set; }
        [DataMember(Name = "categories")] public List<CategoryDefinition> Categories { get; set; }
        [DataMember(Name = "applets")] public List<AppletDefinition> Applets { get; set; }
        [DataMember(Name = "settings")] public List<CatalogItem> Settings { get; set; }

        public const string ResourceName = "ClassicControlPanel.Data.catalog.json";

        /// <summary>Loads Data\catalog.json next to the executable, falling back to the embedded copy.</summary>
        public static CatalogDocument Load()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "catalog.json");
            if (File.Exists(path))
            {
                try
                {
                    using (var fs = File.OpenRead(path)) return Parse(fs);
                }
                catch (SerializationException)
                {
                    // A broken on-disk override must never prevent the app from starting.
                }
            }

            using (var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
            {
                if (rs == null) throw new InvalidOperationException("The embedded catalog.json resource is missing.");
                return Parse(rs);
            }
        }

        public static CatalogDocument Parse(Stream stream)
        {
            var serializer = new DataContractJsonSerializer(typeof(CatalogDocument));
            var doc = (CatalogDocument)serializer.ReadObject(stream);
            doc.Normalize();
            return doc;
        }

        /// <summary>Fills null collections and enforces catalog invariants (e.g. HKLM writes require admin).</summary>
        public void Normalize()
        {
            Categories = Categories ?? new List<CategoryDefinition>();
            Applets = Applets ?? new List<AppletDefinition>();
            Settings = Settings ?? new List<CatalogItem>();

            foreach (var c in Categories)
            {
                c.Links = c.Links ?? new List<TaskLink>();
                c.IconSources = c.IconSources ?? new List<string>();
            }
            foreach (var a in Applets)
            {
                a.IconSources = a.IconSources ?? new List<string>();
                a.Categories = a.Categories ?? new List<string>();
                a.Keywords = a.Keywords ?? new List<string>();
                a.Tasks = a.Tasks ?? new List<TaskLink>();
                a.SeeAlso = a.SeeAlso ?? new List<string>();
            }

            foreach (var c in Categories)
            {
                if (c.Page == null || c.Page.Count == 0)
                {
                    // No curated page: every applet tagged with the category, alphabetically, with its own tasks.
                    c.Page = Applets
                        .Where(a => a.Categories.Contains(c.Id, StringComparer.OrdinalIgnoreCase))
                        .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(a => new CategoryPageEntry { Applet = a.Id, Links = a.Tasks })
                        .ToList();
                }
                // Drop entries for applets the catalog doesn't define; resolve each link's target applet.
                c.Page = c.Page.Where(e => FindApplet(e.Applet) != null).ToList();
                foreach (var e in c.Page)
                {
                    e.Links = e.Links ?? new List<TaskLink>();
                    foreach (var l in e.Links) l.Applet = l.Applet ?? e.Applet;
                }
            }

            foreach (var s in Settings)
            {
                s.Options = s.Options ?? new List<OptionDefinition>();
                foreach (var o in s.Options) o.AlsoSet = o.AlsoSet ?? new List<ValueWrite>();
                if (string.IsNullOrEmpty(s.BackendType)) s.BackendType = "registry";
                if (string.IsNullOrEmpty(s.Control)) s.Control = "checkbox";
                if (s.Control == "checkbox")
                {
                    if (s.OnValue == null) s.OnValue = "1";
                    if (s.OffValue == null) s.OffValue = "0";
                }

                // @qa-verifier invariant: any writable HKLM setting must be tagged requires_admin.
                if (s.IsWritable && string.Equals(s.RegistryHive, "HKLM", StringComparison.OrdinalIgnoreCase) &&
                    (s.BackendType == "registry" || s.BackendType == "command"))
                {
                    s.RequiresAdmin = true;
                }
            }
        }

        public AppletDefinition FindApplet(string id) =>
            Applets.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));

        public CategoryDefinition FindCategory(string id) =>
            Categories.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

        public IEnumerable<CatalogItem> SettingsFor(string appletId) =>
            Settings.Where(s => string.Equals(s.Applet, appletId, StringComparison.OrdinalIgnoreCase));
    }

    [DataContract]
    public sealed class CategoryDefinition
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "title")] public string Title { get; set; }
        [DataMember(Name = "icon")] public string Icon { get; set; }
        [DataMember(Name = "accent")] public string Accent { get; set; }
        /// <summary>Genuine Windows icon sources, tried in order (see ShellIconService).</summary>
        [DataMember(Name = "icon_sources")] public List<string> IconSources { get; set; }
        [DataMember(Name = "links")] public List<TaskLink> Links { get; set; }
        /// <summary>The category page, in Windows 7's order: which applets it lists and their links there.
        /// An applet can list different links on different pages (Power Options, Display). When absent, the page
        /// lists every applet tagged with this category, alphabetically, with its own tasks.</summary>
        [DataMember(Name = "page")] public List<CategoryPageEntry> Page { get; set; }
    }

    /// <summary>One applet on a category page. Links without an "applet" open this entry's applet.</summary>
    [DataContract]
    public sealed class CategoryPageEntry
    {
        [DataMember(Name = "applet")] public string Applet { get; set; }
        [DataMember(Name = "links")] public List<TaskLink> Links { get; set; }
        /// <summary>Capability expression (see CapabilityProbe.Check); the entry is shown only when it holds.</summary>
        [DataMember(Name = "when")] public string When { get; set; }
    }

    [DataContract]
    public sealed class SubPageDefinition
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "title")] public string Title { get; set; }
    }

    [DataContract]
    public sealed class TaskLink
    {
        [DataMember(Name = "text")] public string Text { get; set; }
        [DataMember(Name = "applet")] public string Applet { get; set; }
        [DataMember(Name = "section")] public string Section { get; set; }
        [DataMember(Name = "admin")] public bool Admin { get; set; }
        /// <summary>Capability expression (see CapabilityProbe.Check); the link is shown only when it holds.
        /// Empty = always. E.g. "MobilePC" for links Windows 7 shows only on laptops.</summary>
        [DataMember(Name = "when")] public string When { get; set; }
    }

    [DataContract]
    public sealed class AppletDefinition
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "categories")] public List<string> Categories { get; set; }
        [DataMember(Name = "heading")] public string Heading { get; set; }
        [DataMember(Name = "description")] public string Description { get; set; }
        /// <summary>"Generic" (rendered from catalog settings) or "Custom".</summary>
        [DataMember(Name = "view")] public string View { get; set; }
        /// <summary>Display | System (in-frame pages) or Mouse | Sound | DateTime (modal dialogs).</summary>
        [DataMember(Name = "custom_view")] public string CustomView { get; set; }
        [DataMember(Name = "icon")] public string Icon { get; set; }
        [DataMember(Name = "accent")] public string Accent { get; set; }
        /// <summary>Genuine Windows icon sources, tried in order (see ShellIconService).</summary>
        [DataMember(Name = "icon_sources")] public List<string> IconSources { get; set; }
        [DataMember(Name = "keywords")] public List<string> Keywords { get; set; }
        [DataMember(Name = "tasks")] public List<TaskLink> Tasks { get; set; }
        [DataMember(Name = "see_also")] public List<string> SeeAlso { get; set; }
        /// <summary>Pages below the applet's own (e.g. Display ▸ Screen Resolution). A task's "section" naming one
        /// of these opens that page, with its own breadcrumb.</summary>
        [DataMember(Name = "subpages")] public List<SubPageDefinition> SubPages { get; set; }
        [DataMember(Name = "win11_status")] public string Win11Status { get; set; }
        [DataMember(Name = "notice")] public string Notice { get; set; }
        /// <summary>Capability expression (see CapabilityProbe.Check). Empty = always show the notice.</summary>
        [DataMember(Name = "notice_when")] public string NoticeWhen { get; set; }

        public string PrimaryCategory => Categories != null && Categories.Count > 0 ? Categories[0] : null;
        public bool IsCustom => string.Equals(View, "Custom", StringComparison.OrdinalIgnoreCase);
        public bool IsModalDialog => IsCustom &&
            (CustomView == "Mouse" || CustomView == "Sound" || CustomView == "DateTime");
    }

    [DataContract]
    public sealed class OptionDefinition
    {
        [DataMember(Name = "label")] public string Label { get; set; }
        [DataMember(Name = "value")] public string Value { get; set; }
        /// <summary>Argument substituted into write_command for backend "command".</summary>
        [DataMember(Name = "arg")] public string Arg { get; set; }
        /// <summary>Extra values written to the same key when this option is applied.</summary>
        [DataMember(Name = "also_set")] public List<ValueWrite> AlsoSet { get; set; }

        /// <summary>What UI Automation (screen readers) announces for the item.</summary>
        public override string ToString() => Label ?? Value ?? string.Empty;
    }

    [DataContract]
    public sealed class ValueWrite
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "value")] public string Value { get; set; }
        [DataMember(Name = "kind")] public string Kind { get; set; }
    }

    /// <summary>
    /// One setting row. Schema owned by @architect:
    /// id, category, applet, backend_type, registry_hive, registry_path, api_or_command,
    /// refresh_mechanism, requires_admin, win11_status (+ rendering metadata).
    /// </summary>
    [DataContract]
    public sealed class CatalogItem
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "category")] public string Category { get; set; }
        [DataMember(Name = "applet")] public string Applet { get; set; }
        [DataMember(Name = "section")] public string Section { get; set; }
        [DataMember(Name = "label")] public string Label { get; set; }
        [DataMember(Name = "description")] public string Description { get; set; }

        /// <summary>checkbox | radio | dropdown | slider | text | file | info | info_list | choice_list | account_tile | action | link</summary>
        [DataMember(Name = "control")] public string Control { get; set; }

        /// <summary>registry | command | spi | api | nls | wmi | provider</summary>
        [DataMember(Name = "backend_type")] public string BackendType { get; set; }
        [DataMember(Name = "registry_hive")] public string RegistryHive { get; set; }
        [DataMember(Name = "registry_path")] public string RegistryPath { get; set; }
        [DataMember(Name = "value_name")] public string ValueName { get; set; }
        /// <summary>DWord | QWord | String | ExpandString | MultiString</summary>
        [DataMember(Name = "value_kind")] public string ValueKind { get; set; }
        /// <summary>auto | 64 | 32</summary>
        [DataMember(Name = "registry_view")] public string RegistryView { get; set; }
        [DataMember(Name = "bit_mask")] public long? BitMask { get; set; }
        /// <summary>Further keys (same hive and view) that receive the same value, e.g. a Windows 8+ mirror of a Windows 7 key.</summary>
        [DataMember(Name = "mirror_paths")] public List<string> MirrorPaths { get; set; }

        [DataMember(Name = "api_or_command")] public string ApiOrCommand { get; set; }
        [DataMember(Name = "write_command")] public string WriteCommand { get; set; }
        [DataMember(Name = "spi_get")] public int? SpiGet { get; set; }
        [DataMember(Name = "spi_set")] public int? SpiSet { get; set; }
        /// <summary>"ui" passes the value in uiParam, "pv" passes it as pvParam.</summary>
        [DataMember(Name = "spi_set_mode")] public string SpiSetMode { get; set; }

        /// <summary>Semicolon separated list, e.g. "WM_SETTINGCHANGE:ShellState;SHChangeNotify".</summary>
        [DataMember(Name = "refresh_mechanism")] public string RefreshMechanism { get; set; }
        [DataMember(Name = "requires_admin")] public bool RequiresAdmin { get; set; }
        /// <summary>Supported | Removed | Deprecated | UCPD | PolicyHome</summary>
        [DataMember(Name = "win11_status")] public string Win11Status { get; set; }
        [DataMember(Name = "requires_capability")] public string RequiresCapability { get; set; }

        [DataMember(Name = "options")] public List<OptionDefinition> Options { get; set; }
        [DataMember(Name = "options_provider")] public string OptionsProvider { get; set; }
        [DataMember(Name = "provider")] public string Provider { get; set; }

        [DataMember(Name = "on_value")] public string OnValue { get; set; }
        [DataMember(Name = "off_value")] public string OffValue { get; set; }
        [DataMember(Name = "on_arg")] public string OnArg { get; set; }
        [DataMember(Name = "off_arg")] public string OffArg { get; set; }
        [DataMember(Name = "default_value")] public string DefaultValue { get; set; }
        [DataMember(Name = "empty_deletes")] public bool EmptyDeletes { get; set; }

        [DataMember(Name = "min")] public int? Min { get; set; }
        [DataMember(Name = "max")] public int? Max { get; set; }
        [DataMember(Name = "reverse")] public bool Reverse { get; set; }
        [DataMember(Name = "left_label")] public string LeftLabel { get; set; }
        [DataMember(Name = "right_label")] public string RightLabel { get; set; }
        [DataMember(Name = "unit")] public string Unit { get; set; }
        [DataMember(Name = "file_filter")] public string FileFilter { get; set; }

        /// <summary>"other.setting.id=value": the control is enabled only while that setting's pending value equals value.</summary>
        [DataMember(Name = "enabled_when")] public string EnabledWhen { get; set; }

        public bool IsWritable =>
            Control != "info" && Control != "info_list" && Control != "action" && Control != "link" && Control != "account_tile";

        /// <summary>Provider-backed table settings (loaded with GetTable rather than Read).</summary>
        public bool HasTable => Control == "info_list" || Control == "choice_list" || Control == "account_tile";

        public string BackendKey => (BackendType ?? "registry").ToLowerInvariant();
    }

    // ------------------------------------------------------------------
    //  Dirty-state tracking
    // ------------------------------------------------------------------

    /// <summary>Holds the committed (OS) value and the pending (UI) value of one setting.</summary>
    public sealed class TrackedValue : INotifyPropertyChanged
    {
        private string _original;
        private string _current;

        public event PropertyChangedEventHandler PropertyChanged;

        public string Original
        {
            get => _original;
            set { _original = value; Raise(); Raise(nameof(IsDirty)); }
        }

        public string Current
        {
            get => _current;
            set
            {
                if (string.Equals(_current, value, StringComparison.Ordinal)) return;
                _current = value; Raise(); Raise(nameof(IsDirty));
            }
        }

        public bool IsDirty => !ValueComparer.Equal(_original, _current);

        public void Reset(string value) { _original = value; _current = value; Raise(nameof(Original)); Raise(nameof(Current)); Raise(nameof(IsDirty)); }
        public void Accept() => Original = Current;
        public void Revert() => Current = Original;

        private void Raise([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public static class ValueComparer
    {
        /// <summary>Case-insensitive string equality that also treats "0x10" and "16" as equal.</summary>
        public static bool Equal(string a, string b)
        {
            if (string.Equals(a ?? string.Empty, b ?? string.Empty, StringComparison.OrdinalIgnoreCase)) return true;
            return TryParseNumber(a, out long x) && TryParseNumber(b, out long y) && x == y;
        }

        public static bool TryParseNumber(string s, out long value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return long.TryParse(s.Substring(2), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out value);
            return long.TryParse(s, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }
    }

    // ------------------------------------------------------------------
    //  Provider rows (tables shown by info_list settings)
    // ------------------------------------------------------------------

    public sealed class ProviderColumn
    {
        public ProviderColumn(string header, double width = 0, bool isFontPreview = false)
        {
            Header = header; Width = width; IsFontPreview = isFontPreview;
        }
        public string Header { get; }
        public double Width { get; }
        public bool IsFontPreview { get; }
    }

    public sealed class RowAction
    {
        public string Label { get; set; }
        /// <summary>launch | uninstall | cred_delete | elevated_run | account (Payload = task, Payload2 = user name)</summary>
        public string Kind { get; set; }
        public string Payload { get; set; }
        public string Payload2 { get; set; }
        public bool RequiresAdmin { get; set; }
        public string Confirm { get; set; }
    }

    public sealed class ProviderRow
    {
        public string[] Cells { get; set; } = new string[0];
        public string Group { get; set; }
        public string FontFamilyName { get; set; }
        public string Preview { get; set; }
        public bool IsWarning { get; set; }
        public List<RowAction> Actions { get; set; } = new List<RowAction>();

        // choice_list rows: a stable key, the stored value, its choices and the value "Restore defaults" picks.
        public string Key { get; set; }
        public string Value { get; set; }
        public string DefaultValue { get; set; }
        public List<OptionDefinition> Choices { get; set; }
        /// <summary>Second line under the name (a tooltip, an account type...).</summary>
        public string Detail { get; set; }
        /// <summary>A frozen ImageSource created by the provider (icon or account picture), or null.</summary>
        public object Image { get; set; }
        public bool HasActions => Actions != null && Actions.Count > 0;

        /// <summary>What UI Automation (screen readers) announces for the row.</summary>
        public override string ToString() =>
            Cells != null && Cells.Length > 0 ? string.Join(", ", Cells.Where(c => !string.IsNullOrEmpty(c))) : Key ?? string.Empty;
    }

    public sealed class ProviderTable
    {
        public List<ProviderColumn> Columns { get; set; } = new List<ProviderColumn>();
        public List<ProviderRow> Rows { get; set; } = new List<ProviderRow>();
        public string Message { get; set; }
        public bool NeedsElevation { get; set; }
        /// <summary>choice_list: the rows are shown but cannot be changed on this computer (Message says why).</summary>
        public bool IsReadOnly { get; set; }
        public bool IsGrouped => Rows.Any(r => !string.IsNullOrEmpty(r.Group));
        public bool HasActions => Rows.Any(r => r.HasActions);
    }

    // ------------------------------------------------------------------
    //  Elevated operations (serialized onto the command line for the "runas" child)
    // ------------------------------------------------------------------

    [DataContract]
    public sealed class ElevatedOperation
    {
        /// <summary>reg_set | reg_delete | run | set_time | restore_point | service_start | user_create | user_delete | user_fullname | user_admin</summary>
        [DataMember(Name = "k")] public string Kind { get; set; }
        [DataMember(Name = "h")] public string Hive { get; set; }
        [DataMember(Name = "p")] public string Path { get; set; }
        [DataMember(Name = "n")] public string Name { get; set; }
        [DataMember(Name = "vk")] public string ValueKind { get; set; }
        [DataMember(Name = "v")] public string Value { get; set; }
        [DataMember(Name = "rv")] public string View { get; set; }
        [DataMember(Name = "exe")] public string Exe { get; set; }
        [DataMember(Name = "args")] public string Args { get; set; }
        [DataMember(Name = "show")] public bool ShowWindow { get; set; }
        [DataMember(Name = "ign")] public bool IgnoreExitCode { get; set; }

        public string Describe()
        {
            switch (Kind)
            {
                case "reg_set": return $"Set {Hive}\\{Path}\\{Name}";
                case "reg_delete": return $"Delete {Hive}\\{Path}\\{Name}";
                case "run": return $"Run {Exe} {Args}";
                case "set_time": return "Set the system time";
                case "restore_point": return "Create a restore point";
                case "service_start": return $"Start service {Name}";
                case "user_create": return $"Create the account {Name}";
                case "user_delete": return $"Delete the account {Name}";
                case "user_fullname": return $"Change the name of {Name}";
                case "user_admin": return $"Change the account type of {Name}";
                default: return Kind;
            }
        }
    }
}
