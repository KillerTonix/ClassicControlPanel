using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using ClassicControlPanel.Models;
using ClassicControlPanel.Services;

namespace ClassicControlPanel.ViewModels
{
    /// <summary>
    /// Generic applet page: renders every catalog setting of one applet and implements the classic
    /// OK / Cancel / Apply lifecycle with dirty-state tracking. Also embedded by the custom pages.
    /// </summary>
    public sealed class AppletViewModel : ObservableObject, IDirtyPage, IRefreshablePage
    {
        private bool _isLoading;
        private bool _isBusy;
        private string _statusMessage;
        private bool _statusIsError;

        public AppletViewModel(MainViewModel main, AppletDefinition definition, IEnumerable<CatalogItem> items, bool embedded = false)
        {
            Main = main;
            Definition = definition;
            IsEmbedded = embedded;

            foreach (var group in items.GroupBy(i => i.Section ?? string.Empty))
            {
                var section = new SettingSectionViewModel(group.Key);
                foreach (var item in group) section.Settings.Add(new SettingViewModel(this, item));
                Sections.Add(section);
            }

            if (!string.IsNullOrEmpty(definition.Notice) && CapabilityProbe.Check(definition.NoticeWhen))
                Banners.Add(definition.Notice);
            if (AllSettings.Any(s => s.IsProtected))
                Banners.Add("Some settings on this page are protected by Windows (UCPD.sys) and are shown read-only.");

            SeeAlso = (definition.SeeAlso ?? new List<string>())
                .Select(id => main?.Catalog.FindApplet(id))
                .Where(a => a != null)
                .Select(a => new TaskLinkViewModel(a.Name, main.OpenAppletCommand, a.Id))
                .ToList();

            ApplyCommand = new RelayCommand(async () => await ApplyAsync(), () => HasChanges && !IsBusy);
            OkCommand = new RelayCommand(async () =>
            {
                if (!HasChanges || await ApplyAsync()) Main?.GoBack();
            }, () => !IsBusy);
            CancelCommand = new RelayCommand(() => { DiscardChanges(); Main?.GoBack(); }, () => !IsBusy);
            HomeCommand = new RelayCommand(() => Main?.GoHome());
            RestartElevatedCommand = new RelayCommand(() => Main?.RestartElevated());
        }

        public MainViewModel Main { get; }
        public AppletDefinition Definition { get; }
        public bool IsEmbedded { get; }
        public string Title => Definition.Name;
        public string Heading => string.IsNullOrEmpty(Definition.Heading) ? Definition.Name : Definition.Heading;
        public string Description => Definition.Description;
        public string IconKey => Definition.Icon;
        public string Accent => Definition.Accent;
        public string IconId => Definition.Id;
        public IList<string> IconSources => Definition.IconSources;

        public ObservableCollection<SettingSectionViewModel> Sections { get; } = new ObservableCollection<SettingSectionViewModel>();
        public ObservableCollection<string> Banners { get; } = new ObservableCollection<string>();
        public List<TaskLinkViewModel> SeeAlso { get; }
        public bool HasSeeAlso => SeeAlso.Count > 0;

        public IEnumerable<SettingViewModel> AllSettings => Sections.SelectMany(s => s.Settings);
        public bool HasNoSettings => !AllSettings.Any();
        public bool HasWritableSettings => AllSettings.Any(s => s.Def.IsWritable);
        public bool ShowButtons => !IsEmbedded && HasWritableSettings;

        public bool ShowRestartAsAdmin => !UacHelper.IsElevated &&
            AllSettings.Any(s => s.Def.RequiresAdmin || s.TableNeedsElevation);

        public bool HasChanges => AllSettings.Any(s => s.IsDirty);
        public bool ApplyNeedsShield => !UacHelper.IsElevated && AllSettings.Any(s => s.IsDirty && s.Def.RequiresAdmin);

        public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }
        public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); } }
        public string StatusMessage { get => _statusMessage; set { Set(ref _statusMessage, value); Raise(nameof(HasStatus)); } }
        public bool StatusIsError { get => _statusIsError; set => Set(ref _statusIsError, value); }
        public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);

        public ICommand ApplyCommand { get; }
        public ICommand OkCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand HomeCommand { get; }
        public ICommand RestartElevatedCommand { get; }

        /// <summary>Raised whenever a setting's pending value changes (used by custom pages hosting this VM).</summary>
        public event EventHandler Changed;

        internal void OnSettingChanged()
        {
            RaiseAll(nameof(HasChanges), nameof(ApplyNeedsShield));
            if (HasChanges) StatusMessage = null;
            CommandManager.InvalidateRequerySuggested();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        internal void OnTableStateChanged() => Raise(nameof(ShowRestartAsAdmin));

        // ---- Load ------------------------------------------------------------------------------

        public async Task LoadAsync()
        {
            IsLoading = true;
            var settings = AllSettings.ToList();
            var loaded = await Task.Run(() => settings.Select(s => new
            {
                Setting = s,
                Options = s.Def.OptionsProvider == null ? null : SafeOptions(s.Def.OptionsProvider),
                Value = s.Def.IsWritable || s.Def.Control == "info" ? SettingsBackend.Read(s.Def) : null
            }).ToList());

            foreach (var entry in loaded)
            {
                if (entry.Options != null) entry.Setting.SetOptions(entry.Options);
                entry.Setting.Load(entry.Value);
            }
            IsLoading = false;
            OnSettingChanged();

            foreach (var table in settings.Where(s => s.Def.Control == "info_list"))
                _ = table.LoadTableAsync();
        }

        private static List<OptionDefinition> SafeOptions(string provider)
        {
            try { return DataProviders.GetOptions(provider); }
            catch { return new List<OptionDefinition>(); }
        }

        public void Reload()
        {
            StatusMessage = null;
            _ = LoadAsync();
        }

        // ---- Apply / discard ------------------------------------------------------------------

        public async Task<bool> ApplyAsync()
        {
            var dirty = AllSettings.Where(s => s.IsDirty).ToList();
            if (dirty.Count == 0) return true;

            IsBusy = true;
            StatusIsError = false;
            StatusMessage = "Applying changes…";

            var changes = dirty.Select(s => new PendingChange { Item = s.Def, NewValue = s.Value, Option = s.SelectedOptionDefinition }).ToList();
            ApplyResult result;
            try { result = await Task.Run(() => SettingsBackend.ApplyChanges(changes)); }
            catch (Exception ex)
            {
                result = new ApplyResult { Success = false };
                result.Errors.Add(SettingsBackend.Describe(ex));
            }

            if (result.Success)
            {
                // Re-read from the OS so the page shows what Windows actually stored.
                var reread = await Task.Run(() => dirty.Select(s => SettingsBackend.Read(s.Def)).ToList());
                for (int i = 0; i < dirty.Count; i++) dirty[i].Load(reread[i]);
                StatusIsError = false;
                StatusMessage = result.Notices.Count > 0 ? string.Join(" ", result.Notices) : "Your changes have been applied.";
            }
            else
            {
                StatusIsError = true;
                StatusMessage = string.Join(" ", result.Errors.Concat(result.Notices));
            }

            IsBusy = false;
            OnSettingChanged();
            return result.Success;
        }

        public void DiscardChanges()
        {
            foreach (var s in AllSettings) s.Revert();
            OnSettingChanged();
        }
    }

    public sealed class SettingSectionViewModel
    {
        public SettingSectionViewModel(string title) { Title = title; }
        public string Title { get; }
        public bool HasTitle => !string.IsNullOrEmpty(Title);
        public ObservableCollection<SettingViewModel> Settings { get; } = new ObservableCollection<SettingViewModel>();
    }

    public sealed class SettingViewModel : ObservableObject
    {
        private readonly AppletViewModel _owner;
        private readonly TrackedValue _value = new TrackedValue();
        private readonly string _groupName = Guid.NewGuid().ToString("N");
        private ProviderTable _table;
        private bool _isTableLoading;
        private bool _isBusy;
        private string _actionStatus;

        public SettingViewModel(AppletViewModel owner, CatalogItem definition)
        {
            _owner = owner;
            Def = definition;

            foreach (var o in definition.Options) Options.Add(new OptionViewModel(this, o, _groupName));

            var notes = new List<string>();
            IsEnabled = true;
            if (!CapabilityProbe.Check(definition.RequiresCapability, out string failed))
            {
                IsEnabled = false;
                IsUnavailable = true;
                notes.Add("Not available on this computer (requires " + CapabilityProbe.DescribeRequirement(failed) + ").");
            }
            string w11 = CapabilityProbe.Win11StatusNote(definition.Win11Status, out bool blocks);
            if (w11 != null) notes.Add(w11);
            if (blocks) { IsEnabled = false; IsProtected = true; }
            Note = string.Join(" ", notes);

            ActionCommand = new RelayCommand(ExecuteAction, () => IsEnabled && !IsBusy);
            RowActionCommand = new RelayCommand(ExecuteRowAction, _ => !IsBusy);
            RefreshTableCommand = new RelayCommand(() => _ = LoadTableAsync());
            BrowseCommand = new RelayCommand(Browse, () => IsEnabled);
            RestartElevatedCommand = new RelayCommand(() => _owner.Main?.RestartElevated());
        }

        public CatalogItem Def { get; }
        public string Label => Def.Label;
        public string Description => Def.Description;
        public bool HasDescription => !string.IsNullOrEmpty(Def.Description);
        public string Control => Def.Control;
        public bool IsEnabled { get; }
        public bool IsUnavailable { get; }
        public bool IsProtected { get; }
        public string Note { get; }
        public bool HasNote => !string.IsNullOrEmpty(Note);
        public bool ShowShield => Def.RequiresAdmin && !UacHelper.IsElevated;

        public ObservableCollection<OptionViewModel> Options { get; } = new ObservableCollection<OptionViewModel>();

        // ---- value ---------------------------------------------------------------------------

        public string Value
        {
            get => _value.Current;
            set
            {
                if (!IsEnabled || string.Equals(_value.Current, value, StringComparison.Ordinal)) return;
                _value.Current = value;
                NotifyValue();
                _owner.OnSettingChanged();
            }
        }

        public bool IsDirty => Def.IsWritable && IsEnabled && _value.IsDirty;

        public bool IsChecked
        {
            get => ValueComparer.Equal(Value, Def.OnValue);
            set => Value = value ? Def.OnValue : Def.OffValue;
        }

        public string Text
        {
            get => Value;
            set => Value = value ?? string.Empty;
        }

        public double SliderMinimum => Def.Min ?? 0;
        public double SliderMaximum => Def.Max ?? 100;
        public bool SliderReversed => Def.Reverse;
        public string LeftLabel => Def.LeftLabel;
        public string RightLabel => Def.RightLabel;

        public double SliderValue
        {
            get
            {
                ValueComparer.TryParseNumber(Value, out long v);
                return Math.Max(SliderMinimum, Math.Min(SliderMaximum, v));
            }
            set => Value = ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        }

        public string SliderText => Value + (string.IsNullOrEmpty(Def.Unit) ? string.Empty : " " + Def.Unit);

        public OptionViewModel SelectedOption
        {
            get => Options.FirstOrDefault(o => ValueComparer.Equal(o.Value, Value));
            set { if (value != null) Value = value.Value; }
        }

        public OptionDefinition SelectedOptionDefinition => SelectedOption?.Definition;

        public string InfoText
        {
            get
            {
                if (IsUnavailable) return "Not available";
                if (Def.Control != "info") return Value;
                if (string.IsNullOrEmpty(Value)) return "Not available on this version of Windows";
                return Value;
            }
        }

        internal void SetOptions(IEnumerable<OptionDefinition> options)
        {
            Options.Clear();
            foreach (var o in options) Options.Add(new OptionViewModel(this, o, _groupName));
        }

        internal void Load(string raw)
        {
            _value.Reset(Normalize(raw));
            NotifyValue();
        }

        internal void Revert()
        {
            _value.Revert();
            NotifyValue();
        }

        private string Normalize(string raw)
        {
            switch (Def.Control)
            {
                case "checkbox":
                    return ValueComparer.Equal(raw, Def.OnValue) ? Def.OnValue : Def.OffValue;
                case "radio":
                case "dropdown":
                {
                    var match = Options.FirstOrDefault(o => ValueComparer.Equal(o.Value, raw));
                    if (match != null) return match.Value;
                    if (raw == null) return string.Empty;
                    // Value set outside this catalog: show it rather than silently mapping it to an option.
                    Options.Add(new OptionViewModel(this, new OptionDefinition
                    {
                        Label = raw.Length == 0 ? "(Not set)" : "Custom (" + raw + ")",
                        Value = raw,
                        AlsoSet = new List<ValueWrite>()
                    }, _groupName));
                    return raw;
                }
                case "slider":
                {
                    ValueComparer.TryParseNumber(raw, out long v);
                    v = (long)Math.Max(SliderMinimum, Math.Min(SliderMaximum, v));
                    return v.ToString(CultureInfo.InvariantCulture);
                }
                default:
                    return raw ?? string.Empty;
            }
        }

        private void NotifyValue()
        {
            RaiseAll(nameof(Value), nameof(IsChecked), nameof(Text), nameof(SliderValue), nameof(SliderText),
                nameof(SelectedOption), nameof(InfoText), nameof(IsDirty));
            foreach (var o in Options) o.NotifySelection();
        }

        // ---- info_list tables -------------------------------------------------------------------

        public ProviderTable Table { get => _table; private set { Set(ref _table, value); RaiseAll(nameof(TableMessage), nameof(HasTableMessage), nameof(TableNeedsElevation), nameof(HasRows)); } }
        public bool IsTableLoading { get => _isTableLoading; private set => Set(ref _isTableLoading, value); }
        public string TableMessage => _table?.Message;
        public bool HasTableMessage => !string.IsNullOrEmpty(TableMessage);
        public bool TableNeedsElevation => _table != null && _table.NeedsElevation && !UacHelper.IsElevated;
        public bool HasRows => _table != null && _table.Rows.Count > 0;

        public async Task LoadTableAsync()
        {
            if (IsUnavailable || string.IsNullOrEmpty(Def.Provider)) return;
            IsTableLoading = true;
            Table = await Task.Run(() => DataProviders.GetTable(Def.Provider));
            IsTableLoading = false;
            _owner.OnTableStateChanged();
        }

        // ---- actions ------------------------------------------------------------------------------

        public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); } }
        public string ActionStatus { get => _actionStatus; private set { Set(ref _actionStatus, value); Raise(nameof(HasActionStatus)); } }
        public bool HasActionStatus => !string.IsNullOrEmpty(ActionStatus);

        public ICommand ActionCommand { get; }
        public ICommand RowActionCommand { get; }
        public ICommand RefreshTableCommand { get; }
        public ICommand BrowseCommand { get; }
        public ICommand RestartElevatedCommand { get; }

        private async void ExecuteAction()
        {
            string spec = Def.ApiOrCommand ?? string.Empty;
            if (spec.StartsWith("applet:", StringComparison.Ordinal))
            {
                _owner.Main?.OpenApplet(spec.Substring(7));
                return;
            }
            if (spec == "restart_elevated")
            {
                _owner.Main?.RestartElevated();
                return;
            }

            IsBusy = true;
            ActionStatus = "Working…";
            try { ActionStatus = await Task.Run(() => SettingsBackend.ExecuteAction(spec)); }
            catch (Exception ex) { ActionStatus = SettingsBackend.Describe(ex); }
            finally { IsBusy = false; }
        }

        private async void ExecuteRowAction(object parameter)
        {
            if (!(parameter is RowAction action)) return;
            if (!string.IsNullOrEmpty(action.Confirm) && !UiServices.Confirm(action.Confirm)) return;

            IsBusy = true;
            try
            {
                ActionStatus = await Task.Run(() => SettingsBackend.ExecuteRowAction(action));
                if (action.Kind == "cred_delete" || action.Kind == "elevated_run") await LoadTableAsync();
            }
            catch (Exception ex) { ActionStatus = SettingsBackend.Describe(ex); }
            finally { IsBusy = false; }
        }

        private void Browse()
        {
            string path = UiServices.BrowseFile(Def.FileFilter, Environment.ExpandEnvironmentVariables(Value ?? string.Empty));
            if (!string.IsNullOrEmpty(path)) Value = path;
        }
    }

    public sealed class OptionViewModel : ObservableObject
    {
        private readonly SettingViewModel _owner;

        public OptionViewModel(SettingViewModel owner, OptionDefinition definition, string groupName)
        {
            _owner = owner;
            Definition = definition;
            GroupName = groupName;
        }

        public OptionDefinition Definition { get; }
        public string Label => Definition.Label;
        public string Value => Definition.Value;
        public string GroupName { get; }
        public bool IsEnabled => _owner.IsEnabled;

        public bool IsSelected
        {
            get => ValueComparer.Equal(_owner.Value, Value);
            set { if (value) _owner.Value = Value; }
        }

        internal void NotifySelection() => Raise(nameof(IsSelected));
        public override string ToString() => Label;
    }
}
