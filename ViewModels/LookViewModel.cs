using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using ClassicControlPanel.Models;

namespace ClassicControlPanel.ViewModels
{
    /// <summary>
    /// A Windows 7 look-alike screen (Views/Look) for an applet that has no dedicated view model yet. The screen
    /// copies the original's layout; controls bound to the applet's catalog settings (<c>Settings[id]</c>) work and
    /// are applied with OK / Apply, every other control is look-only for now.
    /// </summary>
    public sealed class LookViewModel : DialogViewModelBase
    {
        public LookViewModel(MainViewModel main, AppletDefinition def, bool modal) : base(main, def, modal)
        {
            OpenCommand = new RelayCommand(p =>
            {
                if (!(p is string target) || target.Length == 0) return;
                // "id" or "id/section"
                int slash = target.IndexOf('/');
                Action open = () =>
                {
                    if (slash > 0) Main.OpenApplet(target.Substring(0, slash), target.Substring(slash + 1));
                    else Main.OpenApplet(target);
                };
                if (!IsModal) { open(); return; }
                // A modal dialog's button ("Customize...") leaves the dialog first, then opens the target once it is gone.
                Close(false);
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(open);
            });
            SeeAlso = (def.SeeAlso ?? new List<string>())
                .Select(id => main.Catalog.FindApplet(id)).Where(a => a != null)
                .Select(a => new TaskLinkViewModel(a.Name, main.OpenAppletCommand, a.Id)).ToList();
        }

        /// <summary>Opens another applet: parameter "id" or "id/section".</summary>
        public ICommand OpenCommand { get; }
        public List<TaskLinkViewModel> SeeAlso { get; }

        public override void SelectSection(string section)
        {
            if (int.TryParse(section, out int tab)) SelectedTab = tab;
        }

        public override async void Reload()
        {
            if (Settings == null) return;
            Loading = true;
            await Settings.LoadAsync();
            Loading = false;
            ClearDirtyAfterLoad();
        }

        protected override Task<bool> ApplyCoreAsync() => Task.FromResult(true);
    }
}
