using System;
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

        /// <summary>Shows "Keep these display settings?" with a 15-second auto-revert. Returns true to keep.</summary>
        public static Func<bool> ConfirmDisplaySettings = () => true;

        /// <summary>(filter, initialPath) → selected path or null.</summary>
        public static Func<string, string, string> BrowseFile = (_, __) => null;

        public static void Info(string text, string caption = "Control Panel") =>
            ShowMessage(text, caption, MessageBoxButton.OK, MessageBoxImage.Information);

        public static void Error(string text, string caption = "Control Panel") =>
            ShowMessage(text, caption, MessageBoxButton.OK, MessageBoxImage.Warning);

        public static bool Confirm(string text, string caption = "Control Panel") =>
            ShowMessage(text, caption, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }
}
