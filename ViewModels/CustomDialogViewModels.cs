using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using ClassicControlPanel.Models;
using ClassicControlPanel.Services;

namespace ClassicControlPanel.ViewModels
{
    /// <summary>
    /// Base for custom applets. Implements the classic OK / Cancel / Apply lifecycle with dirty tracking.
    /// Modal dialogs (Mouse, Sound, Date and Time) close their window; in-frame pages (Display, System)
    /// navigate back. Catalog settings for the applet are hosted in <see cref="Settings"/>.
    /// </summary>
    public abstract class DialogViewModelBase : ObservableObject, IDirtyPage, IRefreshablePage
    {
        private bool _dirty;
        private bool _isBusy;
        private string _status;
        private bool _statusIsError;
        private int _selectedTab;
        protected bool Loading;

        protected DialogViewModelBase(MainViewModel main, AppletDefinition definition, bool modal)
        {
            Main = main;
            Definition = definition;
            IsModal = modal;

            var items = main.Catalog.SettingsFor(definition.Id).ToList();
            if (items.Count > 0)
            {
                Settings = new AppletViewModel(main, definition, items, embedded: true);
                Settings.Changed += (s, e) => RaiseDirty();
            }

            OkCommand = new RelayCommand(async () =>
            {
                if (!HasChanges || await ApplyAsync()) Close(true);
            }, () => !IsBusy);
            CancelCommand = new RelayCommand(() => { _dirty = false; Settings?.DiscardChanges(); Close(false); }, () => !IsBusy);
            ApplyCommand = new RelayCommand(async () => await ApplyAsync(), () => HasChanges && !IsBusy);
            HomeCommand = new RelayCommand(() => Main.GoHome());
        }

        public MainViewModel Main { get; }
        public AppletDefinition Definition { get; }
        public AppletViewModel Settings { get; }
        public bool IsModal { get; }
        public string Title => Definition.Name;
        public string Heading => Definition.Heading ?? Definition.Name;

        public bool HasChanges => _dirty || (Settings?.HasChanges ?? false);
        public virtual bool ApplyNeedsShield => Settings?.ApplyNeedsShield ?? false;

        public bool IsBusy { get => _isBusy; protected set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); } }
        public string StatusMessage { get => _status; protected set { Set(ref _status, value); Raise(nameof(HasStatus)); } }
        public bool StatusIsError { get => _statusIsError; protected set => Set(ref _statusIsError, value); }
        public bool HasStatus => !string.IsNullOrEmpty(_status);
        public int SelectedTab { get => _selectedTab; set => Set(ref _selectedTab, value); }

        public ICommand OkCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand ApplyCommand { get; }
        public ICommand HomeCommand { get; }

        /// <summary>Raised by modal dialogs to close their window (true = OK).</summary>
        public event Action<bool?> CloseRequested;

        protected void MarkDirty()
        {
            if (Loading) return;
            _dirty = true;
            StatusMessage = null;
            RaiseDirty();
        }

        private void RaiseDirty()
        {
            RaiseAll(nameof(HasChanges), nameof(ApplyNeedsShield));
            CommandManager.InvalidateRequerySuggested();
        }

        public async Task<bool> ApplyAsync()
        {
            IsBusy = true;
            StatusIsError = false;
            StatusMessage = "Applying changes…";
            bool ok;
            try
            {
                ok = !_dirty || await ApplyCoreAsync();
                if (ok && Settings != null && Settings.HasChanges)
                {
                    ok = await Settings.ApplyAsync();
                    if (!ok) { StatusIsError = true; StatusMessage = Settings.StatusMessage; }
                }
            }
            catch (Exception ex)
            {
                ok = false;
                StatusIsError = true;
                StatusMessage = SettingsBackend.Describe(ex);
            }

            if (ok)
            {
                _dirty = false;
                if (!StatusIsError && StatusMessage == "Applying changes…") StatusMessage = "Your changes have been applied.";
                Reload();
            }
            IsBusy = false;
            RaiseDirty();
            return ok;
        }

        public void DiscardChanges()
        {
            _dirty = false;
            Settings?.DiscardChanges();
            RaiseDirty();
        }

        protected void SetError(string message)
        {
            StatusIsError = true;
            StatusMessage = message;
        }

        protected void ClearDirtyAfterLoad()
        {
            _dirty = false;
            RaiseDirty();
        }

        /// <summary>Apply the custom (non-catalog) part. Return false to keep the dialog open.</summary>
        protected abstract Task<bool> ApplyCoreAsync();

        /// <summary>Re-reads OS state. Must leave the page clean.</summary>
        public abstract void Reload();

        public virtual void SelectSection(string section) { }

        /// <summary>Stops timers when the page/dialog goes away.</summary>
        public virtual void Detach() { }

        protected void Close(bool? result)
        {
            if (IsModal) CloseRequested?.Invoke(result);
            else Main.GoBack();
        }
    }

    // =============================================================================================
    //  Display (in-frame page with 15-second safety revert)
    // =============================================================================================

    public sealed class MonitorViewModel : ObservableObject
    {
        private bool _isSelected;
        public DisplayDeviceInfo Info { get; set; }
        public int Number { get; set; }
        /// <summary>Windows 7: "1. Generic Non-PnP Monitor".</summary>
        public string Label => Number + ". " + Info.MonitorName;
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
        public ICommand SelectCommand { get; set; }
        public override string ToString() => Label;
    }

    public sealed class ResolutionOption
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public bool IsRecommended { get; set; }
        public string Label => Width + " × " + Height + (IsRecommended ? " (Recommended)" : string.Empty);
        public override string ToString() => Label;
    }

    public sealed class NamedValue
    {
        public NamedValue(string label, int value) { Label = label; Value = value; }
        public string Label { get; }
        public int Value { get; }
        public override string ToString() => Label;
    }

    /// <summary>A text-size radio on the Display page: the catalog option plus its label's font size.</summary>
    public sealed class TextSizeChoice
    {
        public TextSizeChoice(OptionViewModel option, double fontSize)
        {
            Option = option; FontSize = fontSize;
        }
        public OptionViewModel Option { get; }
        /// <summary>The label with its access key, as on Windows 7 ("_Smaller - 100% (default)").</summary>
        public string AccessLabel => "_" + Option.Label;
        /// <summary>Windows 7 draws each label at its own scale: 9pt, 11.25pt, 13.5pt…</summary>
        public double FontSize { get; }
        /// <summary>The circle's top below the label's top: Windows 7 puts it lower against larger labels.</summary>
        public double BulletOffset => Math.Round(3 + (FontSize - 12) * 1.17);   // measured: 3, 7, 10px
        /// <summary>The dotted focus rectangle hugs the label's ink (left, top, right, bottom inset).</summary>
        public System.Windows.Thickness FocusMargin => new System.Windows.Thickness(15, Math.Round(FontSize * 0.1), -1, Math.Round(FontSize * 0.05));
        public override string ToString() => Option.Label;
    }

    /// <summary>
    /// The Display applet, as on Windows 7: its own page is "Make it easier to read what's on your screen" (text size,
    /// applied with Apply); the "resolution" sub-page is Screen Resolution (OK / Cancel / Apply with the 15-second
    /// safety revert).
    /// </summary>
    public sealed class DisplayViewModel : DialogViewModelBase
    {
        public const string ResolutionSection = "resolution";
        private const double MonitorAreaWidth = 468;
        private const string TextSizeSettingId = "ds.textsize";

        private MonitorViewModel _selectedMonitor;
        private ResolutionOption _selectedResolution;
        private NamedValue _selectedOrientation;
        private NamedValue _selectedRefreshRate;
        private bool _modeDirty;

        public DisplayViewModel(MainViewModel main, AppletDefinition def, string section = null) : base(main, def, modal: false)
        {
            IsResolutionPage = string.Equals(section, ResolutionSection, StringComparison.OrdinalIgnoreCase);
            Orientations = new List<NamedValue>
            {
                new NamedValue("Landscape", 0), new NamedValue("Portrait", 1),
                new NamedValue("Landscape (flipped)", 2), new NamedValue("Portrait (flipped)", 3)
            };
            DetectCommand = new RelayCommand(Reload);
            IdentifyCommand = new RelayCommand(Identify);
            AdvancedSettingsCommand = new RelayCommand(ShowAdvancedSettings, () => _selectedMonitor != null);
            ShowResolutionCommand = new RelayCommand(() => Main.OpenApplet(Definition.Id, ResolutionSection));
            ShowTextSizeCommand = new RelayCommand(() => Main.OpenApplet(Definition.Id));
            MagnifierCommand = new RelayCommand(() => Launch(@"%windir%\System32\Magnify.exe"));
            CustomDpiCommand = new RelayCommand(ShowCustomDpi);
            DisplayHelpCommand = new RelayCommand(() => UiServices.Info(
                "The recommended resolution is your monitor's native resolution: text and pictures look sharpest at it. " +
                "Higher resolutions make items smaller and fit more on the screen; to make text easier to read without " +
                "losing sharpness, keep the recommended resolution and choose a larger text size instead.",
                "What display settings should I choose?"));

            Tasks = new List<TaskLinkViewModel>
            {
                new TaskLinkViewModel("Adjust resolution", ShowResolutionCommand, null),
                new TaskLinkViewModel("Calibrate color", new RelayCommand(() => Launch(@"%windir%\System32\dccw.exe")), null, !UacHelper.IsElevated),
                new TaskLinkViewModel("Change display settings", ShowResolutionCommand, null),
                new TaskLinkViewModel("Adjust ClearType text", new RelayCommand(() => Launch(@"%windir%\System32\cttune.exe")), null),
                new TaskLinkViewModel("Set custom text size (DPI)", CustomDpiCommand, null)
            };
            SeeAlso = (def.SeeAlso ?? new List<string>())
                .Select(id => main.Catalog.FindApplet(id)).Where(a => a != null)
                .Select(a => new TaskLinkViewModel(a.Name, main.OpenAppletCommand, a.Id)).ToList();
        }

        public bool IsResolutionPage { get; }
        public bool IsTextSizePage => !IsResolutionPage;

        public ObservableCollection<MonitorViewModel> Monitors { get; } = new ObservableCollection<MonitorViewModel>();
        public ObservableCollection<ResolutionOption> Resolutions { get; } = new ObservableCollection<ResolutionOption>();
        public ObservableCollection<NamedValue> RefreshRates { get; } = new ObservableCollection<NamedValue>();
        public ObservableCollection<TextSizeChoice> TextSizes { get; } = new ObservableCollection<TextSizeChoice>();
        public List<NamedValue> Orientations { get; }
        public List<TaskLinkViewModel> Tasks { get; }
        public List<TaskLinkViewModel> SeeAlso { get; }
        public ICommand DetectCommand { get; }
        public ICommand IdentifyCommand { get; }
        public ICommand AdvancedSettingsCommand { get; }
        public ICommand ShowResolutionCommand { get; }
        public ICommand ShowTextSizeCommand { get; }
        public ICommand MagnifierCommand { get; }
        public ICommand CustomDpiCommand { get; }
        public ICommand DisplayHelpCommand { get; }
        public bool HasMultipleMonitors => Monitors.Count > 1;
        /// <summary>Windows 7 shows "Orientation" only when the driver can rotate the display.</summary>
        public bool ShowOrientation => _selectedMonitor?.Info.SupportsRotation ?? false;

        private SettingViewModel TextSizeSetting => Settings?.AllSettings.FirstOrDefault(s => s.Def.Id == TextSizeSettingId);

        public MonitorViewModel SelectedMonitor
        {
            get => _selectedMonitor;
            set
            {
                if (_selectedMonitor == value || value == null) return;
                if (_modeDirty && !UiServices.Confirm("Discard the changes made to the current display?")) { Raise(); return; }
                _selectedMonitor = value;
                foreach (var m in Monitors) m.IsSelected = m == value;
                LoadMonitor(value);
                Raise();
                Raise(nameof(ShowOrientation));
            }
        }

        public ResolutionOption SelectedResolution
        {
            get => _selectedResolution;
            set
            {
                if (!Set(ref _selectedResolution, value)) return;
                FillRefreshRates();
                if (!Loading) { _modeDirty = true; MarkDirty(); }
            }
        }

        public NamedValue SelectedOrientation
        {
            get => _selectedOrientation;
            set { if (Set(ref _selectedOrientation, value) && !Loading) { _modeDirty = true; MarkDirty(); } }
        }

        public NamedValue SelectedRefreshRate
        {
            get => _selectedRefreshRate;
            set { if (Set(ref _selectedRefreshRate, value) && !Loading) { _modeDirty = true; MarkDirty(); } }
        }

        public override async void Reload()
        {
            Loading = true;
            _modeDirty = false;
            var displays = await Task.Run(() => Win32Interop.GetDisplays());
            if (Settings != null) await Settings.LoadAsync();
            FillTextSizes();

            Monitors.Clear();
            if (displays.Count > 0)
            {
                // A single monitor is a 136x102 picture centered in the 468x102 area left of Detect / Identify
                // (Windows 7); several monitors are laid out as arranged, scaled to fit and centered.
                int minX = displays.Min(d => d.Current.PositionX), minY = displays.Min(d => d.Current.PositionY);
                int maxX = displays.Max(d => d.Current.PositionX + d.Current.Width), maxY = displays.Max(d => d.Current.PositionY + d.Current.Height);
                double scale = displays.Count == 1 ? 0 : Math.Min(440.0 / Math.Max(1, maxX - minX), 102.0 / Math.Max(1, maxY - minY));
                double offsetX = displays.Count == 1 ? (MonitorAreaWidth - 136) / 2 : (MonitorAreaWidth - (maxX - minX) * scale) / 2;
                int n = 1;
                foreach (var d in displays)
                {
                    double w = displays.Count == 1 ? 136 : Math.Max(40, d.Current.Width * scale - 4);
                    double h = displays.Count == 1 ? 102 : Math.Max(30, d.Current.Height * scale - 4);
                    var vm = new MonitorViewModel
                    {
                        Info = d,
                        Number = n++,
                        Left = offsetX + (displays.Count == 1 ? 0 : (d.Current.PositionX - minX) * scale),
                        Top = displays.Count == 1 ? 0 : (d.Current.PositionY - minY) * scale,
                        Width = w,
                        Height = h
                    };
                    vm.SelectCommand = new RelayCommand(() => SelectedMonitor = vm);
                    Monitors.Add(vm);
                }
            }
            Raise(nameof(HasMultipleMonitors));

            var target = Monitors.FirstOrDefault(m => _selectedMonitor != null && m.Info.DeviceName == _selectedMonitor.Info.DeviceName)
                         ?? Monitors.FirstOrDefault(m => m.Info.IsPrimary) ?? Monitors.FirstOrDefault();
            _selectedMonitor = null;
            if (target != null)
            {
                _selectedMonitor = target;
                foreach (var m in Monitors) m.IsSelected = m == target;
                LoadMonitor(target);
            }
            RaiseAll(nameof(SelectedMonitor), nameof(ShowOrientation));
            Loading = false;
            ClearDirtyAfterLoad();
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>Windows 7 offers 100 / 125 / 150 %; any other current setting is listed too.</summary>
        private void FillTextSizes()
        {
            TextSizes.Clear();
            var setting = TextSizeSetting;
            if (setting == null) return;
            foreach (var option in setting.Options)
            {
                ValueComparer.TryParseNumber(option.Value, out long dpi);
                if (dpi > 144 && !option.IsSelected) continue;
                TextSizes.Add(new TextSizeChoice(option, 12.0 * Math.Max(96, dpi) / 96.0));
            }
        }

        private void LoadMonitor(MonitorViewModel monitor)
        {
            bool wasLoading = Loading;
            Loading = true;
            var cur = monitor.Info.Current;
            var bpp = cur.BitsPerPixel;
            var sizes = monitor.Info.Modes
                .Where(m => m.BitsPerPixel == bpp)
                .Select(m => Tuple.Create(Math.Max(m.Width, m.Height), Math.Min(m.Width, m.Height)))
                .Distinct()
                .OrderByDescending(t => t.Item1 * t.Item2).ThenByDescending(t => t.Item1)
                .ToList();

            Resolutions.Clear();
            for (int i = 0; i < sizes.Count; i++)
                // No "(Recommended)": Windows marks the monitor's native mode from its EDID, which the mode list
                // doesn't carry (a generic monitor gets no mark there either).
                Resolutions.Add(new ResolutionOption { Width = sizes[i].Item1, Height = sizes[i].Item2 });

            int cw = Math.Max(cur.Width, cur.Height), ch = Math.Min(cur.Width, cur.Height);
            _selectedResolution = Resolutions.FirstOrDefault(r => r.Width == cw && r.Height == ch) ?? Resolutions.FirstOrDefault();
            Raise(nameof(SelectedResolution));
            FillRefreshRates();
            _selectedRefreshRate = RefreshRates.FirstOrDefault(r => r.Value == cur.Frequency) ?? RefreshRates.FirstOrDefault();
            _selectedOrientation = Orientations.FirstOrDefault(o => o.Value == cur.Orientation) ?? Orientations[0];
            RaiseAll(nameof(SelectedRefreshRate), nameof(SelectedOrientation));
            _modeDirty = false;
            Loading = wasLoading;
        }

        private void FillRefreshRates()
        {
            var keep = _selectedRefreshRate?.Value;
            RefreshRates.Clear();
            if (_selectedMonitor == null || _selectedResolution == null) return;
            var rates = _selectedMonitor.Info.Modes
                .Where(m => m.BitsPerPixel == _selectedMonitor.Info.Current.BitsPerPixel &&
                            Math.Max(m.Width, m.Height) == _selectedResolution.Width &&
                            Math.Min(m.Width, m.Height) == _selectedResolution.Height)
                .Select(m => m.Frequency).Distinct().OrderByDescending(f => f);
            foreach (var r in rates) RefreshRates.Add(new NamedValue(r <= 1 ? "Default" : r + " Hertz", r));
            _selectedRefreshRate = RefreshRates.FirstOrDefault(r => r.Value == keep) ?? RefreshRates.FirstOrDefault();
            Raise(nameof(SelectedRefreshRate));
        }

        private void Identify()
        {
            UiServices.IdentifyMonitors(Monitors.Select(m => new[]
            {
                m.Number, m.Info.Current.PositionX, m.Info.Current.PositionY, m.Info.Current.Width, m.Info.Current.Height
            }).ToList());
        }

        /// <summary>Windows 7 opens the adapter's property sheet; the setting it is used for is the refresh rate.</summary>
        private void ShowAdvancedSettings()
        {
            if (_selectedMonitor == null) return;
            var request = new PromptRequest
            {
                Title = _selectedMonitor.Info.MonitorName + " and " + _selectedMonitor.Info.AdapterName + " Properties",
                Heading = "Monitor Settings",
                Text = "Adapter: " + _selectedMonitor.Info.AdapterName + "\nMonitor: " + _selectedMonitor.Info.MonitorName
            };
            var field = new PromptField { Key = "rate", Label = "Screen refresh rate:", Kind = "choice", Value = _selectedRefreshRate?.Value.ToString(CultureInfo.InvariantCulture) };
            foreach (var r in RefreshRates) field.Choices.Add(new PromptChoice { Label = r.Label, Value = r.Value.ToString(CultureInfo.InvariantCulture) });
            request.Fields.Add(field);
            var result = UiServices.Prompt(request);
            if (result == null || !result.TryGetValue("rate", out var raw)) return;
            var rate = RefreshRates.FirstOrDefault(r => r.Value.ToString(CultureInfo.InvariantCulture) == raw);
            if (rate != null && rate != _selectedRefreshRate) SelectedRefreshRate = rate;
        }

        /// <summary>Windows 7's "Custom DPI Setting": a percentage of normal size; applied with Apply.</summary>
        private void ShowCustomDpi()
        {
            var setting = TextSizeSetting;
            if (setting == null) return;
            var request = new PromptRequest
            {
                Title = "Custom DPI Setting",
                Text = "For a custom DPI setting, select a percentage from the list."
            };
            var field = new PromptField { Key = "dpi", Label = "Scale to this percentage of normal size:", Kind = "choice", Value = setting.Value };
            foreach (var option in setting.Options)
            {
                ValueComparer.TryParseNumber(option.Value, out long dpi);
                field.Choices.Add(new PromptChoice { Label = (dpi * 100 / 96) + "%", Value = option.Value });
            }
            request.Fields.Add(field);
            var result = UiServices.Prompt(request);
            if (result == null || !result.TryGetValue("dpi", out var value)) return;
            setting.Value = value;
            FillTextSizes();
        }

        private void Launch(string path)
        {
            string error = SettingsBackend.Launch(path, null);
            if (error != null) UiServices.Error(error);
        }

        protected override async Task<bool> ApplyCoreAsync()
        {
            if (!_modeDirty || _selectedMonitor == null || _selectedResolution == null) return true;

            string device = _selectedMonitor.Info.DeviceName;
            bool portrait = _selectedOrientation != null && (_selectedOrientation.Value == 1 || _selectedOrientation.Value == 3);
            var mode = new DisplayMode
            {
                Width = portrait ? _selectedResolution.Height : _selectedResolution.Width,
                Height = portrait ? _selectedResolution.Width : _selectedResolution.Height,
                BitsPerPixel = _selectedMonitor.Info.Current.BitsPerPixel,
                Frequency = _selectedRefreshRate?.Value ?? 0,
                Orientation = _selectedOrientation?.Value ?? 0
            };

            int test = await Task.Run(() => Win32Interop.TestDisplayMode(device, mode));
            if (test != 0) { SetError(Win32Interop.DescribeDisplayChangeResult(test)); return false; }

            int applied = await Task.Run(() => Win32Interop.ApplyDisplayModeTemporary(device, mode));
            if (applied != 0) { SetError(Win32Interop.DescribeDisplayChangeResult(applied)); return false; }

            if (UiServices.ConfirmDisplaySettings())
            {
                await Task.Run(() => Win32Interop.PersistDisplayMode(device, mode));
                _modeDirty = false;
                return true;
            }

            await Task.Run(() => Win32Interop.RevertDisplayMode(device));
            _modeDirty = false;
            StatusIsError = false;
            StatusMessage = "The previous display settings were restored.";
            Reload();
            return false;
        }
    }

    // =============================================================================================
    //  System (in-frame overview page)
    // =============================================================================================

    public sealed class SystemViewModel : DialogViewModelBase
    {
        private SystemSummary _summary;
        private bool _isLoadingSummary;

        public SystemViewModel(MainViewModel main, AppletDefinition def) : base(main, def, modal: false)
        {
            Tasks = new List<TaskLinkViewModel>
            {
                new TaskLinkViewModel("Device Manager", main.OpenAppletCommand, "device_manager"),
                new TaskLinkViewModel("Remote settings", main.OpenAppletCommand, "system", !UacHelper.IsElevated),
                new TaskLinkViewModel("System protection", main.OpenAppletCommand, "backup_restore", !UacHelper.IsElevated),
                new TaskLinkViewModel("Advanced system settings", main.OpenAppletCommand, "performance")
            };
            SeeAlso = new List<TaskLinkViewModel>
            {
                new TaskLinkViewModel("Action Center", main.OpenAppletCommand, "action_center"),
                new TaskLinkViewModel("Windows Update", main.OpenAppletCommand, "windows_update"),
                new TaskLinkViewModel("Performance Information and Tools", main.OpenAppletCommand, "performance")
            };
        }

        public List<TaskLinkViewModel> Tasks { get; }
        public List<TaskLinkViewModel> SeeAlso { get; }
        public SystemSummary Summary { get => _summary; private set => Set(ref _summary, value); }
        public bool IsLoadingSummary { get => _isLoadingSummary; private set => Set(ref _isLoadingSummary, value); }

        /// <summary>Opens another applet: parameter "id" or "id/section".</summary>
        public ICommand OpenCommand => _open ?? (_open = new RelayCommand(p => Open(p as string)));
        private ICommand _open;

        public void Open(string target)
        {
            if (string.IsNullOrEmpty(target)) return;
            int slash = target.IndexOf('/');
            Main.OpenApplet(slash > 0 ? target.Substring(0, slash) : target, slash > 0 ? target.Substring(slash + 1) : null);
        }

        /// <summary>
        /// Windows 7's three Remote Desktop choices over two catalog settings: 0 = don't allow, 1 = any version
        /// (sy.remote.desktop on, sy.remote.nla off), 2 = Network Level Authentication only (both on).
        /// </summary>
        public int RemoteDesktopMode
        {
            get
            {
                var desktop = Settings?["sy.remote.desktop"];
                if (desktop == null || !desktop.IsChecked) return 0;
                return Settings["sy.remote.nla"]?.IsChecked == true ? 2 : 1;
            }
            set
            {
                var desktop = Settings?["sy.remote.desktop"];
                if (desktop == null) return;
                desktop.IsChecked = value != 0;
                var nla = Settings["sy.remote.nla"];
                if (nla != null && value != 0) nla.IsChecked = value == 2;
                Raise();
            }
        }

        /// <summary>Fixed drives for System Protection ("Local Disk (C:) (System)"); their protection state is not read yet.</summary>
        public List<ProtectionDrive> ProtectionDrives => _drives ?? (_drives = ProtectionDrive.List());
        private List<ProtectionDrive> _drives;

        public override async void Reload()
        {
            Loading = true;
            if (Settings != null) await Settings.LoadAsync();
            Loading = false;
            ClearDirtyAfterLoad();
            Raise(nameof(RemoteDesktopMode));

            if (_summary != null) return; // hardware facts do not change between applies
            IsLoadingSummary = true;
            Summary = await Task.Run(() => SystemSummary.Collect());
            IsLoadingSummary = false;
        }

        protected override Task<bool> ApplyCoreAsync() => Task.FromResult(true);
    }

    // =============================================================================================
    //  Mouse Properties (modal)
    // =============================================================================================

    public sealed class MouseViewModel : DialogViewModelBase
    {
        private MouseState _original = new MouseState();
        private MouseState _state = new MouseState();
        private ProviderTable _devices;
        private bool _testFolderOpen;
        private DateTime _lastTestClick = DateTime.MinValue;

        public MouseViewModel(MainViewModel main, AppletDefinition def) : base(main, def, modal: true) { }

        public override void SelectSection(string section)
        {
            switch (section)
            {
                case "pointers": SelectedTab = 1; break;
                case "options": SelectedTab = 2; break;
                case "wheel": SelectedTab = 3; break;
                case "hardware": SelectedTab = 4; break;
            }
        }

        public override async void Reload()
        {
            var state = await Task.Run(() => MouseSettings.Read());
            Loading = true;
            _original = state;
            _state = state.Clone();
            RaiseAll(nameof(SwapButtons), nameof(DoubleClickSpeed), nameof(ClickLock), nameof(PointerSpeed), nameof(EnhancePrecision),
                nameof(SnapToDefault), nameof(TrailsEnabled), nameof(TrailLength), nameof(HideWhileTyping), nameof(ShowLocationOnCtrl),
                nameof(PointerShadow), nameof(WheelLines), nameof(WheelOneScreen), nameof(WheelChars));
            Loading = false;
            ClearDirtyAfterLoad();
            if (_devices == null) Devices = await Task.Run(() => DataProviders.GetTable("PointingDevices"));
        }

        protected override async Task<bool> ApplyCoreAsync()
        {
            var original = _original;
            var target = _state.Clone();
            await Task.Run(() => MouseSettings.Write(original, target));
            return true;
        }

        private void Update(Action<MouseState> change, params string[] props)
        {
            change(_state);
            RaiseAll(props);
            MarkDirty();
        }

        public bool SwapButtons { get => _state.SwapButtons; set => Update(s => s.SwapButtons = value, nameof(SwapButtons)); }
        public double DoubleClickSpeed { get => _state.DoubleClickTime; set => Update(s => s.DoubleClickTime = (int)Math.Round(value / 10.0) * 10, nameof(DoubleClickSpeed)); }
        public bool ClickLock { get => _state.ClickLock; set => Update(s => s.ClickLock = value, nameof(ClickLock)); }
        public double PointerSpeed { get => _state.PointerSpeed; set => Update(s => s.PointerSpeed = (int)Math.Round(value), nameof(PointerSpeed)); }
        public bool EnhancePrecision { get => _state.EnhancePrecision; set => Update(s => s.EnhancePrecision = value, nameof(EnhancePrecision)); }
        public bool SnapToDefault { get => _state.SnapToDefault; set => Update(s => s.SnapToDefault = value, nameof(SnapToDefault)); }
        public bool HideWhileTyping { get => _state.HideWhileTyping; set => Update(s => s.HideWhileTyping = value, nameof(HideWhileTyping)); }
        public bool ShowLocationOnCtrl { get => _state.ShowLocationOnCtrl; set => Update(s => s.ShowLocationOnCtrl = value, nameof(ShowLocationOnCtrl)); }
        public bool PointerShadow { get => _state.PointerShadow; set => Update(s => s.PointerShadow = value, nameof(PointerShadow)); }

        public bool TrailsEnabled
        {
            get => _state.Trails > 1;
            set => Update(s => s.Trails = value ? Math.Max(2, TrailLengthOrDefault) : 0, nameof(TrailsEnabled), nameof(TrailLength));
        }

        private int TrailLengthOrDefault => _state.Trails > 1 ? _state.Trails : 7;
        public double TrailLength { get => TrailLengthOrDefault; set => Update(s => s.Trails = (int)Math.Round(value), nameof(TrailLength), nameof(TrailsEnabled)); }

        public bool WheelOneScreen
        {
            get => _state.WheelLines < 0;
            set => Update(s => s.WheelLines = value ? -1 : 3, nameof(WheelOneScreen), nameof(WheelLines));
        }

        public int WheelLines
        {
            get => _state.WheelLines < 0 ? 3 : _state.WheelLines;
            set => Update(s => s.WheelLines = Math.Max(1, Math.Min(100, value)), nameof(WheelLines), nameof(WheelOneScreen));
        }

        public int WheelChars { get => _state.WheelChars; set => Update(s => s.WheelChars = Math.Max(1, Math.Min(100, value)), nameof(WheelChars)); }

        public ProviderTable Devices { get => _devices; private set => Set(ref _devices, value); }

        public bool TestFolderOpen { get => _testFolderOpen; private set => Set(ref _testFolderOpen, value); }

        /// <summary>Double-click test area: uses the pending (not yet applied) speed, like Windows 7.</summary>
        public void RegisterTestClick()
        {
            var now = DateTime.Now;
            if ((now - _lastTestClick).TotalMilliseconds <= _state.DoubleClickTime)
            {
                TestFolderOpen = !TestFolderOpen;
                _lastTestClick = DateTime.MinValue;
            }
            else _lastTestClick = now;
        }
    }

    // =============================================================================================
    //  Sound (modal)
    // =============================================================================================

    public sealed class AudioDeviceViewModel : ObservableObject
    {
        private readonly SoundViewModel _owner;
        private int _volume;
        private bool _muted;
        private bool _isDefault;

        public AudioDeviceViewModel(SoundViewModel owner, AudioEndpointInfo info)
        {
            _owner = owner;
            Info = info;
            _volume = OriginalVolume = info.Volume;
            _muted = OriginalMuted = info.Muted;
            _isDefault = OriginalDefault = info.IsDefault;
        }

        public AudioEndpointInfo Info { get; }
        public string Name => Info.Name;
        public string Description => Info.Description;
        public int OriginalVolume { get; }
        public bool OriginalMuted { get; }
        public bool OriginalDefault { get; }

        public int Volume { get => _volume; set { if (Set(ref _volume, value)) _owner.OnDeviceChanged(); } }
        public bool Muted { get => _muted; set { if (Set(ref _muted, value)) _owner.OnDeviceChanged(); } }
        public bool IsDefault { get => _isDefault; set { if (Set(ref _isDefault, value)) Raise(nameof(Status)); } }
        public string Status => IsDefault ? "Default Device" : Info.IsDefaultCommunications ? "Default Communications Device" : "Ready";
        public bool VolumeChanged => _volume != OriginalVolume || _muted != OriginalMuted;
    }

    public sealed class SoundEventViewModel : ObservableObject
    {
        private readonly SoundViewModel _owner;
        private string _path;

        public SoundEventViewModel(SoundViewModel owner, SoundEvent e)
        {
            _owner = owner;
            Event = e;
            _path = e.Path;
        }

        public SoundEvent Event { get; }
        public string Label => Event.Label;
        public string Group => Event.AppLabel;
        public string Path { get => _path; set { if (Set(ref _path, value ?? string.Empty)) { Raise(nameof(HasSound)); _owner.OnEventChanged(); } } }
        public bool HasSound => !string.IsNullOrEmpty(_path);
        internal void SetSilently(string path) { _path = path ?? string.Empty; Raise(nameof(Path)); Raise(nameof(HasSound)); }
    }

    public sealed class SoundViewModel : DialogViewModelBase
    {
        private AudioDeviceViewModel _selectedPlayback;
        private AudioDeviceViewModel _selectedRecording;
        private SoundScheme _selectedScheme;
        private SoundEventViewModel _selectedEvent;
        private int _ducking;
        private int _originalDucking;
        private bool _soundsDirty;

        public SoundViewModel(MainViewModel main, AppletDefinition def) : base(main, def, modal: true)
        {
            SetDefaultPlaybackCommand = new RelayCommand(() => MakeDefault(PlaybackDevices, SelectedPlayback), () => SelectedPlayback != null && !SelectedPlayback.IsDefault);
            SetDefaultRecordingCommand = new RelayCommand(() => MakeDefault(RecordingDevices, SelectedRecording), () => SelectedRecording != null && !SelectedRecording.IsDefault);
            TestCommand = new RelayCommand(() => Win32Interop.PlaySoundFile(SelectedEvent?.Path), () => SelectedEvent?.HasSound == true);
            BrowseCommand = new RelayCommand(Browse, () => SelectedEvent != null);
            ClearSoundCommand = new RelayCommand(() => { if (SelectedEvent != null) SelectedEvent.Path = string.Empty; }, () => SelectedEvent?.HasSound == true);
        }

        public override void SelectSection(string section)
        {
            switch (section)
            {
                case "recording": SelectedTab = 1; break;
                case "sounds": SelectedTab = 2; break;
                case "communications": SelectedTab = 3; break;
            }
        }

        public ObservableCollection<AudioDeviceViewModel> PlaybackDevices { get; } = new ObservableCollection<AudioDeviceViewModel>();
        public ObservableCollection<AudioDeviceViewModel> RecordingDevices { get; } = new ObservableCollection<AudioDeviceViewModel>();
        public ObservableCollection<SoundScheme> Schemes { get; } = new ObservableCollection<SoundScheme>();
        public ObservableCollection<SoundEventViewModel> Events { get; } = new ObservableCollection<SoundEventViewModel>();

        public AudioDeviceViewModel SelectedPlayback { get => _selectedPlayback; set => Set(ref _selectedPlayback, value); }
        public AudioDeviceViewModel SelectedRecording { get => _selectedRecording; set => Set(ref _selectedRecording, value); }
        public SoundEventViewModel SelectedEvent { get => _selectedEvent; set { Set(ref _selectedEvent, value); CommandManager.InvalidateRequerySuggested(); } }

        public SoundScheme SelectedScheme
        {
            get => _selectedScheme;
            set
            {
                if (!Set(ref _selectedScheme, value) || value == null || Loading) return;
                // Load the scheme's sounds into the pending event list (Windows 7 behaviour).
                var schemeEvents = SoundSchemeService.GetEvents(value.Key).ToDictionary(e => e.App + "|" + e.Event, e => e.Path);
                foreach (var ev in Events)
                    ev.SetSilently(schemeEvents.TryGetValue(ev.Event.App + "|" + ev.Event.Event, out var p) ? p : string.Empty);
                _soundsDirty = true;
                MarkDirty();
            }
        }

        public int Ducking
        {
            get => _ducking;
            set { if (Set(ref _ducking, value)) { RaiseAll(nameof(DuckMute), nameof(DuckReduce80), nameof(DuckReduce50), nameof(DuckNothing)); MarkDirty(); } }
        }
        public bool DuckMute { get => _ducking == 0; set { if (value) Ducking = 0; } }
        public bool DuckReduce80 { get => _ducking == 1; set { if (value) Ducking = 1; } }
        public bool DuckReduce50 { get => _ducking == 2; set { if (value) Ducking = 2; } }
        public bool DuckNothing { get => _ducking == 3; set { if (value) Ducking = 3; } }

        public bool HasPlaybackDevices => PlaybackDevices.Count > 0;
        public bool HasRecordingDevices => RecordingDevices.Count > 0;

        public ICommand SetDefaultPlaybackCommand { get; }
        public ICommand SetDefaultRecordingCommand { get; }
        public ICommand TestCommand { get; }
        public ICommand BrowseCommand { get; }
        public ICommand ClearSoundCommand { get; }

        internal void OnDeviceChanged() => MarkDirty();

        internal void OnEventChanged()
        {
            _soundsDirty = true;
            MarkDirty();
        }

        private void MakeDefault(IEnumerable<AudioDeviceViewModel> list, AudioDeviceViewModel device)
        {
            if (device == null) return;
            foreach (var d in list) d.IsDefault = d == device;
            MarkDirty();
        }

        private void Browse()
        {
            var path = UiServices.BrowseFile("Wave Files (*.wav)|*.wav", Environment.ExpandEnvironmentVariables(SelectedEvent?.Path ?? @"%SystemRoot%\Media"));
            if (!string.IsNullOrEmpty(path) && SelectedEvent != null) SelectedEvent.Path = path;
        }

        public override async void Reload()
        {
            var data = await Task.Run(() => new
            {
                Playback = SafeEndpoints(false),
                Recording = SafeEndpoints(true),
                Schemes = SoundSchemeService.GetSchemes(),
                Current = SoundSchemeService.GetCurrentScheme(),
                Events = SoundSchemeService.GetEvents(".Current"),
                Ducking = SoundSchemeService.GetDuckingPreference()
            });

            Loading = true;
            string keepPlayback = SelectedPlayback?.Info.Id, keepRecording = SelectedRecording?.Info.Id;
            PlaybackDevices.Clear();
            foreach (var d in data.Playback) PlaybackDevices.Add(new AudioDeviceViewModel(this, d));
            RecordingDevices.Clear();
            foreach (var d in data.Recording) RecordingDevices.Add(new AudioDeviceViewModel(this, d));
            SelectedPlayback = PlaybackDevices.FirstOrDefault(d => d.Info.Id == keepPlayback) ?? PlaybackDevices.FirstOrDefault(d => d.IsDefault) ?? PlaybackDevices.FirstOrDefault();
            SelectedRecording = RecordingDevices.FirstOrDefault(d => d.Info.Id == keepRecording) ?? RecordingDevices.FirstOrDefault(d => d.IsDefault) ?? RecordingDevices.FirstOrDefault();

            Schemes.Clear();
            foreach (var s in data.Schemes) Schemes.Add(s);
            var current = Schemes.FirstOrDefault(s => s.Key == data.Current);
            if (current == null && !string.IsNullOrEmpty(data.Current))
            {
                current = new SoundScheme { Key = data.Current, Name = data.Current == ".Current" ? "Windows Default (modified)" : data.Current };
                Schemes.Add(current);
            }
            _selectedScheme = current;
            Raise(nameof(SelectedScheme));

            Events.Clear();
            foreach (var e in data.Events) Events.Add(new SoundEventViewModel(this, e));

            _ducking = _originalDucking = data.Ducking;
            RaiseAll(nameof(Ducking), nameof(DuckMute), nameof(DuckReduce80), nameof(DuckReduce50), nameof(DuckNothing),
                nameof(HasPlaybackDevices), nameof(HasRecordingDevices));
            _soundsDirty = false;
            Loading = false;
            ClearDirtyAfterLoad();
        }

        private static List<AudioEndpointInfo> SafeEndpoints(bool capture)
        {
            try { return AudioService.GetEndpoints(capture); }
            catch { return new List<AudioEndpointInfo>(); }
        }

        protected override async Task<bool> ApplyCoreAsync()
        {
            var devices = PlaybackDevices.Concat(RecordingDevices).ToList();
            var volumeChanges = devices.Where(d => d.VolumeChanged).Select(d => Tuple.Create(d.Info.Id, d.Volume, d.Muted)).ToList();
            var newDefaults = devices.Where(d => d.IsDefault && !d.OriginalDefault).Select(d => d.Info.Id).ToList();
            bool soundsDirty = _soundsDirty;
            string scheme = _selectedScheme?.Key ?? ".Current";
            var events = Events.Select(e => new SoundEvent { App = e.Event.App, Event = e.Event.Event, Path = e.Path }).ToList();
            int ducking = _ducking, originalDucking = _originalDucking;

            await Task.Run(() =>
            {
                foreach (var v in volumeChanges) AudioService.SetVolume(v.Item1, v.Item2, v.Item3);
                foreach (var id in newDefaults) AudioService.SetDefault(id);
                if (soundsDirty) SoundSchemeService.Apply(scheme, events);
                if (ducking != originalDucking) SoundSchemeService.SetDuckingPreference(ducking);
            });
            return true;
        }
    }

    // =============================================================================================
    //  Date and Time (modal)
    // =============================================================================================

    public sealed class AdditionalClockViewModel : ObservableObject
    {
        private readonly Action _changed;
        private bool _enabled;
        private TimeZoneInfo _zone;
        private string _name;

        public AdditionalClockViewModel(int index, AdditionalClock clock, Action changed)
        {
            Index = index;
            _changed = changed;
            _enabled = clock.Enabled;
            _name = clock.DisplayName;
            _zone = DateTimeViewModel.FindZone(clock.TimeZoneId);
        }

        public int Index { get; }
        public bool Enabled { get => _enabled; set { if (Set(ref _enabled, value)) _changed(); } }
        public TimeZoneInfo Zone { get => _zone; set { if (Set(ref _zone, value)) _changed(); } }
        public string DisplayName { get => _name; set { if (Set(ref _name, value)) _changed(); } }

        public AdditionalClock ToModel() => new AdditionalClock { Enabled = _enabled, DisplayName = _name, TimeZoneId = _zone?.Id };
    }

    public sealed class DateTimeViewModel : DialogViewModelBase
    {
        private readonly DispatcherTimer _timer;
        private DateTime _now = DateTime.Now;
        private TimeZoneInfo _selectedZone;
        private TimeZoneInfo _originalZone;
        private bool _autoDst, _originalAutoDst;
        private bool _isEditingDateTime;
        private DateTime _editDate;
        private string _editTime;
        private bool _ntpEnabled, _originalNtpEnabled;
        private string _ntpServer, _originalNtpServer;
        private string _ntpStatus;
        private bool _clocksDirty;

        public DateTimeViewModel(MainViewModel main, AppletDefinition def) : base(main, def, modal: true)
        {
            TimeZones = TimeZoneInfo.GetSystemTimeZones().ToList();
            NtpServers = new List<string> { "time.windows.com", "time.nist.gov", "time-nw.nist.gov", "time-a.nist.gov", "pool.ntp.org" };
            ChangeDateTimeCommand = new RelayCommand(() =>
            {
                EditDate = DateTime.Now.Date;
                EditTime = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                IsEditingDateTime = true;
                MarkDirty();
            });
            CancelEditCommand = new RelayCommand(() => { IsEditingDateTime = false; });
            UpdateNowCommand = new RelayCommand(UpdateNow, () => !IsBusy);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (s, e) => Tick();
            _timer.Start();
        }

        public static TimeZoneInfo FindZone(string id)
        {
            try { return string.IsNullOrEmpty(id) ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch { return TimeZoneInfo.Local; }
        }

        public override void SelectSection(string section)
        {
            switch (section)
            {
                case "clocks": SelectedTab = 1; break;
                case "internet": SelectedTab = 2; break;
            }
        }

        public override void Detach() => _timer.Stop();

        public List<TimeZoneInfo> TimeZones { get; }
        public List<string> NtpServers { get; }
        public ObservableCollection<AdditionalClockViewModel> Clocks { get; } = new ObservableCollection<AdditionalClockViewModel>();

        public ICommand ChangeDateTimeCommand { get; }
        public ICommand CancelEditCommand { get; }
        public ICommand UpdateNowCommand { get; }
        public bool ShowShieldForTime => !UacHelper.IsElevated;

        public override bool ApplyNeedsShield => !UacHelper.IsElevated &&
            (_isEditingDateTime || _ntpEnabled != _originalNtpEnabled || !string.Equals(_ntpServer, _originalNtpServer, StringComparison.OrdinalIgnoreCase));

        // ---- live clock ---------------------------------------------------------------------------

        private void Tick()
        {
            _now = DateTime.Now;
            RaiseAll(nameof(DateText), nameof(TimeText), nameof(HourAngle), nameof(MinuteAngle), nameof(SecondAngle));
        }

        public string DateText => _now.ToString("D", CultureInfo.CurrentCulture);
        public string TimeText => _now.ToString("T", CultureInfo.CurrentCulture);
        public double HourAngle => (_now.Hour % 12 + _now.Minute / 60.0) * 30;
        public double MinuteAngle => (_now.Minute + _now.Second / 60.0) * 6;
        public double SecondAngle => _now.Second * 6;

        public string CurrentZoneText => _originalZone?.DisplayName ?? TimeZoneInfo.Local.DisplayName;
        public string DstText => TimeService.DescribeDst(_originalZone ?? TimeZoneInfo.Local, DateTime.Now, _originalAutoDst);

        // ---- time zone -------------------------------------------------------------------------

        public TimeZoneInfo SelectedZone
        {
            get => _selectedZone;
            set
            {
                if (!Set(ref _selectedZone, value)) return;
                Raise(nameof(ZoneSupportsDst));
                MarkDirty();
            }
        }

        public bool ZoneSupportsDst => _selectedZone?.SupportsDaylightSavingTime == true;
        public bool AutoDst { get => _autoDst; set { if (Set(ref _autoDst, value)) MarkDirty(); } }

        // ---- date/time edit ----------------------------------------------------------------------

        public bool IsEditingDateTime { get => _isEditingDateTime; private set { Set(ref _isEditingDateTime, value); Raise(nameof(ApplyNeedsShield)); } }
        public DateTime EditDate { get => _editDate; set { if (Set(ref _editDate, value)) MarkDirty(); } }
        public string EditTime { get => _editTime; set { if (Set(ref _editTime, value)) MarkDirty(); } }

        // ---- internet time ------------------------------------------------------------------------

        public bool NtpEnabled { get => _ntpEnabled; set { if (Set(ref _ntpEnabled, value)) { MarkDirty(); RaiseAll(nameof(ApplyNeedsShield), nameof(NtpSummary), nameof(NtpScheduleText)); } } }
        public string NtpServer { get => _ntpServer; set { if (Set(ref _ntpServer, value)) { MarkDirty(); RaiseAll(nameof(ApplyNeedsShield), nameof(NtpSummary)); } } }
        // Internet Time tab, worded as Windows 7 does (pending values, so a change in Internet Time Settings shows at once).
        public string NtpSummary => _ntpEnabled
            ? "This computer is set to automatically synchronize with '" + _ntpServer + "'."
            : "This computer is not set to automatically synchronize.";
        public string NtpScheduleText => _ntpEnabled ? "This computer is set to automatically synchronize on a scheduled basis." : "";
        public string NtpStatus { get => _ntpStatus; private set => Set(ref _ntpStatus, value); }

        private async void UpdateNow()
        {
            NtpStatus = "Please wait while Windows synchronizes with " + (_originalNtpServer ?? "the time server") + "…";
            string result = await Task.Run(() => ApiBackends.Invoke("ResyncTime"));
            NtpStatus = result;
        }

        // ---- load / apply -------------------------------------------------------------------------

        public override async void Reload()
        {
            var data = await Task.Run(() => new
            {
                DstOff = TimeService.IsAutomaticDstDisabled(),
                Server = TimeService.GetNtpServer(),
                Ntp = TimeService.IsNtpEnabled(),
                Clock1 = TimeService.ReadClock(1),
                Clock2 = TimeService.ReadClock(2)
            });

            Loading = true;
            TimeZoneInfo.ClearCachedData();
            _originalZone = TimeZones.FirstOrDefault(z => z.Id == TimeZoneInfo.Local.Id) ?? TimeZoneInfo.Local;
            _selectedZone = _originalZone;
            _autoDst = _originalAutoDst = !data.DstOff;
            _ntpServer = _originalNtpServer = data.Server;
            _ntpEnabled = _originalNtpEnabled = data.Ntp;
            _isEditingDateTime = false;

            Clocks.Clear();
            Clocks.Add(new AdditionalClockViewModel(1, data.Clock1, OnClockChanged));
            Clocks.Add(new AdditionalClockViewModel(2, data.Clock2, OnClockChanged));
            _clocksDirty = false;

            RaiseAll(nameof(SelectedZone), nameof(ZoneSupportsDst), nameof(AutoDst), nameof(NtpServer), nameof(NtpEnabled), nameof(NtpSummary), nameof(NtpScheduleText),
                nameof(IsEditingDateTime), nameof(CurrentZoneText), nameof(DstText), nameof(ApplyNeedsShield));
            Loading = false;
            ClearDirtyAfterLoad();
        }

        private void OnClockChanged()
        {
            _clocksDirty = true;
            MarkDirty();
        }

        protected override async Task<bool> ApplyCoreAsync()
        {
            var elevated = new List<ElevatedOperation>();

            if (_isEditingDateTime)
            {
                if (!DateTime.TryParse(_editTime, CultureInfo.CurrentCulture, DateTimeStyles.None, out var t) &&
                    !DateTime.TryParseExact(_editTime, "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t))
                {
                    SetError("The time is not valid. Use the format HH:mm:ss.");
                    return false;
                }
                elevated.Add(TimeService.BuildSetTimeOperation(_editDate.Date + t.TimeOfDay));
            }

            bool ntpChanged = _ntpEnabled != _originalNtpEnabled || !string.Equals(_ntpServer, _originalNtpServer, StringComparison.OrdinalIgnoreCase);
            if (ntpChanged)
            {
                if (_ntpEnabled && !TimeService.IsValidServer(_ntpServer)) { SetError("The time server name is not valid."); return false; }
                elevated.AddRange(TimeService.BuildNtpOperations(_ntpServer, _ntpEnabled));
            }

            bool zoneChanged = _selectedZone != null && (_selectedZone.Id != _originalZone?.Id || _autoDst != _originalAutoDst);
            string zoneId = _selectedZone?.Id;
            bool dstOff = !_autoDst && ZoneSupportsDst;
            var clocks = _clocksDirty ? Clocks.Select(c => Tuple.Create(c.Index, c.ToModel())).ToList() : null;

            string error = await Task.Run(() =>
            {
                if (elevated.Count > 0)
                {
                    var r = UacHelper.RunElevated(elevated);
                    if (!r.Success) return r.Message;
                }
                if (zoneChanged) TimeService.SetTimeZone(zoneId, dstOff);
                if (clocks != null) foreach (var c in clocks) TimeService.WriteClock(c.Item1, c.Item2);
                return null;
            });

            if (error != null) { SetError(error); return false; }
            return true;
        }
    }
}
