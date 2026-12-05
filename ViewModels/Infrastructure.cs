using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace ClassicControlPanel.ViewModels
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Raise([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        protected void RaiseAll(params string[] names)
        {
            foreach (var n in names) Raise(n);
        }

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }
    }

    public sealed class RelayCommand : ICommand
    {
        private readonly Action<object> _execute;
        private readonly Func<object, bool> _canExecute;

        public RelayCommand(Action<object> execute, Func<object, bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public RelayCommand(Action execute, Func<bool> canExecute = null)
            : this(_ => execute(), canExecute == null ? (Func<object, bool>)null : _ => canExecute())
        {
        }

        public event EventHandler CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object parameter) => _canExecute?.Invoke(parameter) ?? true;
        public void Execute(object parameter) => _execute(parameter);
    }

    /// <summary>Pages whose unsaved changes must be confirmed before navigating away.</summary>
    public interface IDirtyPage
    {
        bool HasChanges { get; }
        Task<bool> ApplyAsync();
        void DiscardChanges();
    }

    /// <summary>A small input dialog (used by the User Accounts tasks).</summary>
    public sealed class PromptRequest
    {
        public string Title { get; set; }
        public string Heading { get; set; }
        public string Text { get; set; }
        public string Warning { get; set; }
        public string OkText { get; set; } = "OK";
        public List<PromptField> Fields { get; } = new List<PromptField>();
        /// <summary>Returns an error message to keep the dialog open, or null to accept.</summary>
        public Func<IDictionary<string, string>, string> Validate { get; set; }
    }

    public sealed class PromptField
    {
        public string Key { get; set; }
        public string Label { get; set; }
        /// <summary>text | password | choice</summary>
        public string Kind { get; set; } = "text";
        public string Value { get; set; }
        public int MaxLength { get; set; }
        public string Hint { get; set; }
        public List<PromptChoice> Choices { get; } = new List<PromptChoice>();
    }

    public sealed class PromptChoice
    {
        public string Label { get; set; }
        public string Value { get; set; }
        public string Description { get; set; }
    }

    /// <summary>Pages that can be reloaded by the Refresh button.</summary>
    public interface IRefreshablePage
    {
        void Reload();
    }

    /// <summary>
    /// UI services injected by the view layer so ViewModels never construct windows directly.
    /// </summary>
    public static class UiServices
    {
        public static Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult> ShowMessage =
            (text, caption, buttons, image) => MessageBox.Show(text, caption, buttons, image);

        /// <summary>Shows a modal dialog for a dialog ViewModel (Mouse, Sound, Date and Time).</summary>
        public static Func<object, bool?> ShowDialog = _ => null;

        /// <summary>
        /// "page" or "dialog" when a Windows 7 look-alike screen exists for an applet id (Views/Look), else null.
        /// </summary>
        public static Func<string, string> LookKind = _ => null;

        /// <summary>Shows "Keep these display settings?" with a 15-second auto-revert. Returns true to keep.</summary>
        public static Func<bool> ConfirmDisplaySettings = () => true;

        /// <summary>Shows each monitor's number over it for a few seconds (Screen Resolution ▸ Identify).
        /// Bounds are in device pixels: number, x, y, width, height.</summary>
        public static Action<IList<int[]>> IdentifyMonitors = _ => { };

        /// <summary>(filter, initialPath) → selected path or null.</summary>
        public static Func<string, string, string> BrowseFile = (_, __) => null;

        /// <summary>Asks for a few values (names, passwords, a choice) in a small modal dialog. Returns null when cancelled.</summary>
        public static Func<PromptRequest, IDictionary<string, string>> Prompt = _ => null;

        public static void Info(string text, string caption = "Control Panel") =>
            ShowMessage(text, caption, MessageBoxButton.OK, MessageBoxImage.Information);

        public static void Error(string text, string caption = "Control Panel") =>
            ShowMessage(text, caption, MessageBoxButton.OK, MessageBoxImage.Warning);

        public static bool Confirm(string text, string caption = "Control Panel") =>
            ShowMessage(text, caption, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }
}
