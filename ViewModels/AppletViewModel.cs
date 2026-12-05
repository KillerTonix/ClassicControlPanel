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

        /// <summary>A setting by catalog id (XAML: <c>{Binding Settings[fo.hidden].IsChecked}</c>), or null.</summary>
        public SettingViewModel this[string id] => AllSettings.FirstOrDefault(s => string.Equals(s.Def.Id, id, StringComparison.OrdinalIgnoreCase));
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
            foreach (var s in AllSettings) s.NotifyCondition();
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

            foreach (var table in settings.Where(s => s.Def.HasTable))
                _ = table.LoadTableAsync();
        }

        /// <summary>Reloads every table on the page (after an account or list change).</summary>
        internal void ReloadTables()
        {
            foreach (var table in AllSettings.Where(s => s.Def.HasTable))
                _ = table.LoadTableAsync();
        }

        /// <summary>
        /// "enabled_when": "setting.id=value" holds while that setting's pending value equals value. A condition on a
        /// setting that is missing or unavailable on this Windows version never disables anything.
        /// </summary>
        internal bool IsConditionMet(string condition)
        {
            if (string.IsNullOrEmpty(condition)) return true;
            int eq = condition.IndexOf('=');
            if (eq < 0) return true;
            string id = condition.Substring(0, eq), value = condition.Substring(eq + 1);
            var other = AllSettings.FirstOrDefault(s => s.Def.Id == id);
            return other == null || !other.IsEnabled || ValueComparer.Equal(other.Value, value);
        }

        /// <summary>
        /// Puts settings back to their Windows defaults as pending changes (applied with OK/Apply like any other change):
        /// choice lists to each row's default, "empty deletes" values to empty, others to default_value.
        /// ids limits the reset to those settings.
        /// </summary>
        internal void ResetToDefaults(ICollection<string> ids)
        {
            foreach (var s in AllSettings.Where(s => s.IsEnabled && (ids == null || ids.Count == 0 || ids.Contains(s.Def.Id))))
            {
                if (s.Def.Control == "choice_list") s.ResetRows();
                else if (!s.Def.IsWritable) continue;
                else if (s.Def.EmptyDeletes) s.Value = string.Empty;
                else if (s.Def.DefaultValue != null) s.Value = s.Def.DefaultValue;
            }
            OnSettingChanged();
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

            var changes = dirty.Select(s => new PendingChange { Item = s.Def, NewValue = s.Value, Option = s.SelectedOptionDefinition, RowValues = s.ChangedRows }).ToList();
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
                foreach (var list in dirty.Where(s => s.Def.Control == "choice_list")) await list.LoadTableAsync();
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

        /// <summary>Enabled and its enabled_when condition holds (e.g. per-icon behaviours greyed while "Always show all icons" is on).</summary>
        public bool IsInteractive => IsEnabled && _owner.IsConditionMet(Def.EnabledWhen);

        internal void NotifyCondition()
        {
            if (string.IsNullOrEmpty(Def.EnabledWhen)) return;
            Raise(nameof(IsInteractive));
            foreach (var row in Rows) row.NotifyEnabled();
        }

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

        public bool IsDirty => Def.Control == "choice_list"
            ? IsEnabled && Rows.Any(r => r.IsDirty)
            : Def.IsWritable && IsEnabled && _value.IsDirty;

        // ---- choice_list rows ----------------------------------------------------------------------

        public ObservableCollection<ChoiceRowViewModel> Rows { get; } = new ObservableCollection<ChoiceRowViewModel>();

        /// <summary>The rows whose behaviour changed (key → new value), or null.</summary>
        public IDictionary<string, string> ChangedRows => Def.Control == "choice_list"
            ? Rows.Where(r => r.IsDirty).GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First().Value)
            : null;

        internal void OnRowChanged()
        {
            Raise(nameof(IsDirty));
            _owner.OnSettingChanged();
        }

        internal void ResetRows()
        {
            foreach (var row in Rows) row.ResetToDefault();
        }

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
            foreach (var row in Rows) row.Revert();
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

        public ProviderTable Table { get => _table; private set { Set(ref _table, value); RaiseAll(nameof(TableMessage), nameof(HasTableMessage), nameof(TableNeedsElevation), nameof(HasRows), nameof(FirstRow)); } }
        /// <summary>account_tile: the single row of the table.</summary>
        public ProviderRow FirstRow => _table?.Rows.FirstOrDefault();
        public bool IsTableLoading { get => _isTableLoading; private set => Set(ref _isTableLoading, value); }
        public string TableMessage => _table?.Message;
        public bool HasTableMessage => !string.IsNullOrEmpty(TableMessage);
        public bool TableNeedsElevation => _table != null && _table.NeedsElevation && !UacHelper.IsElevated;
        public bool HasRows => _table != null && _table.Rows.Count > 0;
        public bool IsTableReadOnly => _table != null && _table.IsReadOnly;

        public async Task LoadTableAsync()
        {
            if (IsUnavailable || string.IsNullOrEmpty(Def.Provider)) return;
            IsTableLoading = true;
            Table = await Task.Run(() => DataProviders.GetTable(Def.Provider));
            if (Def.Control == "choice_list")
            {
                // Keep the order the user saw: Explorer moves a changed tray icon to the top of its list,
                // and a reload after Apply should not make rows jump. New rows go to the end.
                var previous = new Dictionary<string, int>();
                foreach (var r in Rows) if (r.Key != null && !previous.ContainsKey(r.Key)) previous[r.Key] = previous.Count;
                var fresh = Table.Rows.Where(r => r.Choices != null && r.Key != null)
                    .Select((r, i) => new { Row = r, Order = previous.TryGetValue(r.Key, out int p) ? p : previous.Count + i })
                    .OrderBy(x => x.Order).Select(x => x.Row).ToList();
                Rows.Clear();
                foreach (var row in fresh) Rows.Add(new ChoiceRowViewModel(this, row));
                Raise(nameof(IsDirty));
                _owner.OnSettingChanged();
            }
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
            if (spec == "reset_defaults" || spec.StartsWith("reset_defaults:", StringComparison.Ordinal))
            {
                var ids = spec.Length > 15 ? spec.Substring(15).Split(',') : new string[0];
                _owner.ResetToDefaults(ids);
                return;
            }
            if (spec.StartsWith("account:", StringComparison.Ordinal))
            {
                await RunAccountTask(spec.Substring(8), null);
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
            if (action.Kind == "account")
            {
                await RunAccountTask(action.Payload, action.Payload2);
                return;
            }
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

        /// <summary>User Accounts tasks: ask for input on the UI thread, then change the account off it.</summary>
        private async Task RunAccountTask(string task, string user)
        {
            var work = AccountTasks.Prepare(task, user, _owner.Main);
            if (work == null) return;
            IsBusy = true;
            ActionStatus = "Working…";
            try
            {
                ActionStatus = await Task.Run(work);
                _owner.ReloadTables();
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

    /// <summary>One row of a choice_list (e.g. a notification area icon and its behaviour).</summary>
    public sealed class ChoiceRowViewModel : ObservableObject
    {
        private readonly SettingViewModel _owner;
        private readonly string _original;
        private string _value;

        public ChoiceRowViewModel(SettingViewModel owner, ProviderRow row)
        {
            _owner = owner;
            Row = row;
            _original = _value = row.Value;
            Choices = row.Choices;
            // A stored value outside the known choices is shown rather than silently mapped.
            if (!Choices.Any(c => c.Value == row.Value))
                Choices = Choices.Concat(new[] { new OptionDefinition { Label = "Custom (" + row.Value + ")", Value = row.Value } }).ToList();
        }

        public ProviderRow Row { get; }
        public string Key => Row.Key;
        public string Name => Row.Cells.FirstOrDefault();
        public string Detail => Row.Detail;
        public bool HasDetail => !string.IsNullOrEmpty(Row.Detail);
        public object Image => Row.Image;
        public List<OptionDefinition> Choices { get; }
        public string Value => _value;
        public bool IsDirty => _value != _original;
        public bool IsEnabled => _owner.IsInteractive && !_owner.IsTableReadOnly;

        public OptionDefinition Selected
        {
            get => Choices.FirstOrDefault(c => c.Value == _value);
            set
            {
                if (value == null || !IsEnabled || value.Value == _value) return;
                SetValue(value.Value);
            }
        }

        private void SetValue(string value)
        {
            _value = value;
            RaiseAll(nameof(Selected), nameof(IsDirty));
            _owner.OnRowChanged();
        }

        internal void ResetToDefault()
        {
            if (IsEnabled && Row.DefaultValue != null && Row.DefaultValue != _value) SetValue(Row.DefaultValue);
        }

        internal void Revert()
        {
            _value = _original;
            RaiseAll(nameof(Selected), nameof(IsDirty));
        }

        internal void NotifyEnabled() => Raise(nameof(IsEnabled));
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
