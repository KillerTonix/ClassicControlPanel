using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using ClassicControlPanel.Models;
using ClassicControlPanel.Services;
using ClassicControlPanel.ViewModels;
using ClassicControlPanel.Views;
using ClassicControlPanel.Views.CustomDialogs;

namespace ClassicControlPanel
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            // Elevated helper mode: perform the requested operations and exit without any UI.
            if (e.Args.Length >= 2 && e.Args[0] == UacHelper.ElevatedSwitch)
            {
                Shutdown(UacHelper.RunFromCommandLine(e.Args[1]));
                return;
            }

            base.OnStartup(e);
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            CatalogDocument catalog;
            try
            {
                catalog = CatalogDocument.Load();
            }
            catch (Exception ex)
            {
                MessageBox.Show("The Control Panel catalog could not be loaded:\n\n" + ex.Message, "Control Panel",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }

            var viewModel = new MainViewModel(catalog);
            Views.Look.LookViews.Catalog = catalog;
            var window = new MainWindow
            {
                DataContext = viewModel,
                // Genuine Control Panel icon for the caption and taskbar (null keeps the default).
                Icon = ShellIconService.Get("controlpanel",
                    new[] { "clsid:{21EC2020-3AEA-1069-A2DD-08002B30309D}", "res:imageres.dll,-27" }, 32)
            };
            MainWindow = window;
            WireUiServices(window);
            window.Show();
            LoadStockShield(window);

            // "--applet <id>" opens an applet directly (used when restarting as administrator).
            int index = Array.IndexOf(e.Args, "--applet");
            if (index >= 0 && index + 1 < e.Args.Length)
            {
                string id = e.Args[index + 1];
                Dispatcher.BeginInvoke(new Action(() => viewModel.OpenApplet(id)), DispatcherPriority.Loaded);
            }
        }

        /// <summary>
        /// The genuine UAC shield (the stock icon in imageres.dll) replaces the vector fallback in Themes/Icons.xaml.
        /// Views reference it as a DynamicResource, so the swap reaches pages that are already open.
        /// </summary>
        private void LoadStockShield(Window window)
        {
            double scale = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            var shield = ShellIconService.Get("uacshield", new[] { "res:imageres.dll,-78" }, (int)Math.Ceiling(16 * scale));
            if (shield != null) Resources["UacShield"] = shield;
        }

        private static Window ActiveOwner(Window fallback) =>
            Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? fallback;

        private static void WireUiServices(Window main)
        {
            UiServices.ShowMessage = (text, caption, buttons, image) =>
                MessageBox.Show(ActiveOwner(main), text, caption, buttons, image);

            UiServices.LookKind = Views.Look.LookViews.KindOf;
            UiServices.ShowDialog = vm =>
            {
                Window dialog;
                switch (vm)
                {
                    case MouseViewModel _: dialog = new MouseDialog(); break;
                    case SoundViewModel _: dialog = new SoundDialog(); break;
                    case DateTimeViewModel _: dialog = new DateTimeDialog(); break;
                    case LookViewModel look:
                        dialog = Views.Look.LookViews.CreateDialog(look.Definition.Id);
                        if (dialog == null) return null;
                        break;
                    default: return null;
                }
                dialog.DataContext = vm;
                dialog.Owner = main;
                if (vm is DialogViewModelBase d)
                {
                    Action<bool?> close = result => { if (dialog.IsVisible) dialog.DialogResult = result; };
                    d.CloseRequested += close;
                    dialog.Closed += (s, e) => d.CloseRequested -= close;
                }
                return dialog.ShowDialog();
            };

            UiServices.Prompt = request =>
            {
                var dialog = new PromptDialog(request) { Owner = ActiveOwner(main) };
                return dialog.ShowDialog() == true ? dialog.Result : null;
            };

            UiServices.IdentifyMonitors = monitors => IdentifyOverlay.Show(main, monitors);

            UiServices.ConfirmDisplaySettings = () =>
                new KeepDisplayDialog { Owner = ActiveOwner(main) }.ShowDialog() == true;

            UiServices.BrowseFile = (filter, initialPath) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Filter = string.IsNullOrEmpty(filter) ? "All files (*.*)|*.*" : filter,
                    CheckFileExists = true
                };
                try
                {
                    if (!string.IsNullOrEmpty(initialPath))
                    {
                        string dir = Directory.Exists(initialPath) ? initialPath : Path.GetDirectoryName(initialPath);
                        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
                    }
                }
                catch (ArgumentException) { }
                return dlg.ShowDialog(ActiveOwner(main)) == true ? dlg.FileName : null;
            };
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show("An unexpected error occurred:\n\n" + e.Exception.Message, "Control Panel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }
    }
}
