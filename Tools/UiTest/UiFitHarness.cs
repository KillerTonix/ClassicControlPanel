// UiFitHarness.cs - @ui-tester layout / fit checker for Classic Control Panel.
//
// Opens every page of the main window at several window sizes (and every tab of every dialog),
// then checks automatically for:
//   CLIPPED      a control or text is cut off and cannot be reached by scrolling
//   HIDDEN       a control is laid out completely outside the visible area
//   OVERLAP      two controls / texts draw on top of each other
//   NOT-CENTERED a centered content block (Win7 style) is off-center in its viewport
//   TRIMMED      (warning) text shortened with an ellipsis
//   H-SCROLLBAR  (warning) a page needs a horizontal scrollbar
//   BINDING      WPF binding errors, EXCEPTION unhandled exceptions, MESSAGE-BOX unexpected message boxes
// and writes report.md, per-view contact sheets (sheets\*.png) and screenshots (shots\*.png).
//
// Built by Tools\UiTest\run-ui-tests.ps1 with the .NET Framework csc, which only supports C# 5:
// no string interpolation, ?. , nameof, expression-bodied members, out var or pattern matching.
// This file is excluded from ClassicControlPanel.csproj.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClassicControlPanel;
using ClassicControlPanel.Models;
using ClassicControlPanel.ViewModels;
using ClassicControlPanel.Views;
using ClassicControlPanel.Views.CustomDialogs;

namespace UiFit
{
    internal sealed class BindingCollector : TraceListener
    {
        private readonly StringBuilder _buf = new StringBuilder();
        public readonly List<KeyValuePair<string, string>> Messages = new List<KeyValuePair<string, string>>();
        public string Context = "";
        public override void Write(string message) { _buf.Append(message); }
        public override void WriteLine(string message)
        {
            _buf.Append(message);
            Messages.Add(new KeyValuePair<string, string>(Context, _buf.ToString()));
            _buf.Clear();
        }
    }

    internal sealed class Options
    {
        public string OutDir;
        public readonly List<string> Sizes = new List<string>();
        public double Scale = 1.0;
        public bool Full;
        public bool Dialogs = true;
        public readonly List<string> ViewFilters = new List<string>();

        public static Options Parse(string[] args)
        {
            var o = new Options();
            o.OutDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui-fit-results");
            string sizes = "min,800x600,1024x768,1366x768,1920x1080,2560x1440";
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                string next = i + 1 < args.Length ? args[i + 1] : null;
                if (a == "--out" && next != null) { o.OutDir = Path.GetFullPath(next); i++; }
                else if (a == "--sizes" && next != null) { sizes = next; i++; }
                else if (a == "--scale" && next != null) { o.Scale = double.Parse(next, CultureInfo.InvariantCulture); i++; }
                else if (a == "--views" && next != null) { o.ViewFilters.AddRange(Split(next)); i++; }
                else if (a == "--full") o.Full = true;
                else if (a == "--no-dialogs") o.Dialogs = false;
                else throw new ArgumentException("Unknown argument: " + args[i]);
            }
            o.Sizes.AddRange(Split(sizes));
            if (o.Scale < 0.5 || o.Scale > 4) throw new ArgumentException("--scale must be between 0.5 and 4");
            return o;
        }

        private static IEnumerable<string> Split(string s)
        {
            return s.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0);
        }

        /// <summary>"home", "category:*", "applet:display", "dialog:*" ... (a trailing * matches a prefix).</summary>
        public bool Wants(string view)
        {
            if (ViewFilters.Count == 0) return true;
            foreach (var f in ViewFilters)
            {
                if (f.EndsWith("*"))
                {
                    if (view.StartsWith(f.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)) return true;
                }
                else if (string.Equals(view, f, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    internal sealed class TestSize
    {
        public string Key;     // "800x600" - used in file names
        public string Label;   // "680x440 (min)"
        public double Width;
        public double Height;
    }

    internal sealed class Issue
    {
        public string View, Size, Severity, Kind, Element, Detail;
        public Rect Bounds = Rect.Empty;
    }

    internal sealed class ViewSpec
    {
        public string Name;
        public Action Open;
        public int WaitMs;
        public List<TestSize> Sizes; // null = all sizes
    }

    internal sealed class Tile
    {
        public string Label;
        public BitmapSource Image;
        public double DipWidth, DipHeight;
        public int Errors, Warnings;
    }

    internal sealed class ClipInfo
    {
        // F* = what is on screen now; R* = what can be brought on screen by scrolling.
        public double FX1, FX2, FY1, FY2, RX1, RX2, RY1, RY2;
        public bool Hidden { get { return RX2 - RX1 <= 0.5 || RY2 - RY1 <= 0.5; } }
        public Rect Onscreen
        {
            get { return FX2 > FX1 && FY2 > FY1 ? new Rect(FX1, FY1, FX2 - FX1, FY2 - FY1) : Rect.Empty; }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                return new Runner(Options.Parse(args)).Run();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FATAL: " + ex);
                return 2;
            }
        }
    }

    internal sealed class Runner
    {
        private const int WM_GETMINMAXINFO = 0x0024;
        private static HwndSourceHook _maxTrackHook; // kept alive for the window's lifetime

        private readonly Options _o;
        private readonly List<Issue> _issues = new List<Issue>();
        private readonly BindingCollector _bindings = new BindingCollector();
        private readonly List<string> _viewOrder = new List<string>();
        private readonly List<string> _dialogOrder = new List<string>();
        private readonly Dictionary<string, HashSet<string>> _tested = new Dictionary<string, HashSet<string>>();
        private readonly Dictionary<string, string> _clientSizes = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _shotFiles = new Dictionary<string, string>();
        private List<TestSize> _sizes;
        private string _curView = "startup", _curSize = "";
        private string _shotDir, _sheetDir;

        public Runner(Options o) { _o = o; }

        // ------------------------------------------------------------------ run

        public int Run()
        {
            var sw = Stopwatch.StartNew();
            Directory.CreateDirectory(_o.OutDir);
            _shotDir = Path.Combine(_o.OutDir, "shots");
            _sheetDir = Path.Combine(_o.OutDir, "sheets");
            Directory.CreateDirectory(_shotDir);
            Directory.CreateDirectory(_sheetDir);
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var app = new App();
            app.InitializeComponent();
            app.DispatcherUnhandledException += (s, e) =>
            {
                AddRaw("ERROR", "EXCEPTION", "", e.Exception.GetType().Name + ": " + e.Exception.Message);
                e.Handled = true;
            };
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(_bindings);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;

            UiServices.ShowMessage = (t, c, b, i) => { AddRaw("WARN", "MESSAGE-BOX", "", c + ": " + t); return MessageBoxResult.No; };
            UiServices.ShowDialog = _ => null;
            // Any modal dialog would wait for a person to close it: report it with its call stack and close it.
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
            {
                var win = s as Window;
                if (win == null || win is MainWindow || win.Left < -5000) return;
                AddRaw("ERROR", "MODAL", win.Title, "a window opened on screen (the harness only shows windows off-screen); closed it");
                Console.WriteLine("UNEXPECTED WINDOW '" + win.Title + "'" + Environment.NewLine + Environment.StackTrace);
                win.Dispatcher.BeginInvoke(new Action(() => { try { win.Close(); } catch (InvalidOperationException) { } }));
            }));
            UiServices.ConfirmDisplaySettings = () => false;

            CatalogDocument catalog;
            using (var stream = File.OpenRead(Path.Combine(baseDir, "Data", "catalog.json")))
                catalog = CatalogDocument.Parse(stream);
            var vm = new MainViewModel(catalog);

            var w = new MainWindow
            {
                DataContext = vm,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -9000,
                Top = -9000,
                ShowActivated = false,
                ShowInTaskbar = false
            };
            // Allow windows larger than this machine's screen (the OS caps the size at the screen otherwise).
            var helper = new WindowInteropHelper(w);
            helper.EnsureHandle();
            _maxTrackHook = MaxTrackHook;
            HwndSource.FromHwnd(helper.Handle).AddHook(_maxTrackHook);
            w.Show();
            Pump(1200);
            // App startup wires the real services (modal dialogs, message boxes); the harness keeps its stubs, and the
            // look screens resolve as in the app.
            UiServices.ShowDialog = _ => null;
            UiServices.ShowMessage = (t, c, b, i) => { AddRaw("WARN", "MESSAGE-BOX", "", c + ": " + t); return MessageBoxResult.No; };
            UiServices.ConfirmDisplaySettings = () => false;
            UiServices.LookKind = ClassicControlPanel.Views.Look.LookViews.KindOf;

            // Prove binding tracing works (otherwise "0 binding errors" would mean nothing).
            _bindings.Context = "canary";
            var canary = new TextBlock { DataContext = vm };
            canary.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("UiFitCanaryPropertyThatDoesNotExist"));
            bool traceWorks = _bindings.Messages.Any(m => m.Key == "canary");
            _bindings.Messages.RemoveAll(m => m.Key == "canary");

            _sizes = ResolveSizes(w);
            var views = BuildViews(vm, catalog);

            foreach (var v in views)
            {
                if (!_o.Wants(v.Name)) continue;
                SetContext(v.Name, "open");
                if (!string.IsNullOrEmpty(vm.SearchText)) { vm.SearchText = ""; Pump(400); }
                w.Width = 1040; w.Height = 720; Pump(150);
                v.Open();
                Pump(v.WaitMs);
                _viewOrder.Add(v.Name);
                var tiles = new List<Tile>();
                foreach (var s in v.Sizes ?? _sizes)
                {
                    SetContext(v.Name, s.Label);
                    w.Width = s.Width;
                    w.Height = s.Height;
                    Pump(450);
                    var root = (FrameworkElement)w.Content;
                    root.UpdateLayout();
                    _clientSizes[s.Label] = Fmt(root.ActualWidth) + "x" + Fmt(root.ActualHeight);
                    var found = Analyze(root, true);
                    Register(v.Name, s.Label, found);
                    tiles.Add(Capture(root, w.Background, v.Name, s.Key, s.Label, found));
                }
                WriteSheet(v.Name, tiles);
                Console.WriteLine("  " + v.Name + ": " + Summary(v.Name));
            }

            if (_o.Dialogs) RunDialogs(vm, catalog);
            w.Close();

            foreach (var group in _bindings.Messages.GroupBy(m => m.Value))
            {
                var first = group.First();
                string[] ctx = first.Key.Split('|');
                _issues.Add(new Issue
                {
                    View = ctx[0],
                    Size = ctx.Length > 1 ? ctx[1] : "",
                    Severity = "ERROR",
                    Kind = "BINDING",
                    Element = "",
                    Detail = Shorten(first.Value, 400)
                });
            }

            int errors = _issues.Count(i => i.Severity == "ERROR");
            int warnings = _issues.Count(i => i.Severity == "WARN");
            string report = Path.Combine(_o.OutDir, "report.md");
            File.WriteAllText(report, BuildReport(traceWorks, sw.Elapsed), new UTF8Encoding(false));
            Console.WriteLine();
            Console.WriteLine((errors == 0 ? "PASS" : "FAIL") + ": " + errors + " error(s), " + warnings + " warning(s) in " +
                              _viewOrder.Count + " views and " + _dialogOrder.Count + " dialog tabs.");
            if (!traceWorks) Console.WriteLine("WARNING: binding trace canary was not captured; binding results are unreliable.");
            Console.WriteLine("Report: " + report);
            return errors == 0 ? 0 : 1;
        }

        private List<TestSize> ResolveSizes(Window w)
        {
            var list = new List<TestSize>();
            foreach (var raw in _o.Sizes)
            {
                if (raw.Equals("min", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(new TestSize
                    {
                        Key = Fmt(w.MinWidth) + "x" + Fmt(w.MinHeight),
                        Label = Fmt(w.MinWidth) + "x" + Fmt(w.MinHeight) + " (min)",
                        Width = w.MinWidth,
                        Height = w.MinHeight
                    });
                    continue;
                }
                string[] p = raw.ToLowerInvariant().Split('x');
                double width, height;
                if (p.Length != 2 || !double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out width) ||
                    !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out height))
                    throw new ArgumentException("Bad size '" + raw + "' (use WIDTHxHEIGHT or min)");
                string label = Fmt(width) + "x" + Fmt(height);
                if (width < w.MinWidth || height < w.MinHeight) label += " (below min, clamped)";
                list.Add(new TestSize { Key = Fmt(width) + "x" + Fmt(height), Label = label, Width = width, Height = height });
            }
            return list;
        }

        private List<ViewSpec> BuildViews(MainViewModel vm, CatalogDocument catalog)
        {
            var views = new List<ViewSpec>();
            views.Add(new ViewSpec { Name = "home", Open = () => vm.SetViewModeCommand.Execute("Category"), WaitMs = 800 });
            views.Add(new ViewSpec { Name = "large-icons", Open = () => vm.SetViewModeCommand.Execute("LargeIcons"), WaitMs = 800 });
            views.Add(new ViewSpec { Name = "small-icons", Open = () => vm.SetViewModeCommand.Execute("SmallIcons"), WaitMs = 800 });
            views.Add(new ViewSpec
            {
                Name = "search-results",
                Open = () => { vm.SetViewModeCommand.Execute("Category"); vm.SearchText = "mouse"; },
                WaitMs = 1200
            });
            foreach (var c in catalog.Categories)
            {
                string id = c.Id;
                views.Add(new ViewSpec { Name = "category:" + id, Open = () => vm.OpenCategory(id), WaitMs = 600 });
            }

            // Smallest and largest sizes for every applet; all sizes for the custom pages and with --full.
            var extremes = new List<TestSize>();
            var ordered = _sizes.OrderBy(s => s.Width * s.Height).ToList();
            if (ordered.Count > 0) extremes.Add(ordered.First());
            if (ordered.Count > 1) extremes.Add(ordered.Last());
            var allSizes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "display", "system", "programs_features", "folder_options" };
            // Applets shown as a Windows 7 property sheet are tested as dialogs (RunDialogs), not as pages.
            foreach (var a in catalog.Applets.Where(x => !x.IsModalDialog && ClassicControlPanel.Views.Look.LookViews.KindOf(x.Id) != "dialog"))
            {
                string id = a.Id;
                views.Add(new ViewSpec
                {
                    Name = "applet:" + id,
                    Open = () => vm.OpenApplet(id),
                    WaitMs = id == "system" || id == "programs_features" ? 4500 : 2500,
                    Sizes = _o.Full || allSizes.Contains(id) ? null : extremes
                });
                // Sub-pages (Display ▸ Screen Resolution) are views of their own: "applet:display/resolution".
                if (a.SubPages != null)
                    foreach (var sub in a.SubPages)
                    {
                        string section = sub.Id;
                        views.Add(new ViewSpec
                        {
                            Name = "applet:" + id + "/" + section,
                            Open = () => vm.OpenApplet(id, section),
                            WaitMs = 2500,
                            Sizes = _o.Full || allSizes.Contains(id) ? null : extremes
                        });
                    }
            }
            return views;
        }

        private void RunDialogs(MainViewModel vm, CatalogDocument catalog)
        {
            foreach (var a in catalog.Applets.Where(x => x.IsModalDialog))
            {
                string baseName = "dialog:" + a.Id;
                if (!_o.Wants(baseName)) continue;
                SetContext(baseName, "open");
                DialogViewModelBase d;
                Window dlg;
                switch (a.CustomView)
                {
                    case "Mouse": d = new MouseViewModel(vm, a); dlg = new MouseDialog(); break;
                    case "Sound": d = new SoundViewModel(vm, a); dlg = new SoundDialog(); break;
                    default: d = new DateTimeViewModel(vm, a); dlg = new DateTimeDialog(); break;
                }
                d.Reload();
                dlg.DataContext = d;
                TestDialog(baseName, dlg, 2000);
                d.Detach();
            }

            // Windows 7 look-alike property sheets (Views/Look/<Name>Dialog.xaml) of applets that are pages elsewhere.
            foreach (var a in catalog.Applets.Where(x => !x.IsModalDialog && ClassicControlPanel.Views.Look.LookViews.KindOf(x.Id) == "dialog"))
            {
                string baseName = "dialog:" + a.Id;
                if (!_o.Wants(baseName)) continue;
                SetContext(baseName, "open");
                var look = new LookViewModel(vm, a, true);
                look.Reload();
                Window dlg = ClassicControlPanel.Views.Look.LookViews.CreateDialog(a.Id);
                dlg.DataContext = look;
                TestDialog(baseName, dlg, 2000);
                look.Detach();
            }

            // Sub-dialogs that a page or dialog opens over its own view model.
            var system = catalog.Applets.FirstOrDefault(x => x.Id == "system");
            if (system != null && _o.Wants("dialog:system-properties"))
            {
                SetContext("dialog:system-properties", "open");
                var s = new SystemViewModel(vm, system);
                s.Reload();
                TestDialog("dialog:system-properties", new SystemPropertiesDialog { DataContext = s }, 2500);
            }
            var dateTime = catalog.Applets.FirstOrDefault(x => x.Id == "date_time");
            if (dateTime != null)
            {
                var subs = new[]
                {
                    new KeyValuePair<string, Func<Window>>("dialog:date-time-settings", () => new DateTimeSettingsDialog()),
                    new KeyValuePair<string, Func<Window>>("dialog:time-zone-settings", () => new TimeZoneSettingsDialog()),
                    new KeyValuePair<string, Func<Window>>("dialog:internet-time-settings", () => new InternetTimeSettingsDialog())
                };
                foreach (var sub in subs)
                {
                    if (!_o.Wants(sub.Key)) continue;
                    SetContext(sub.Key, "open");
                    var d = new DateTimeViewModel(vm, dateTime);
                    d.Reload();
                    Window w = sub.Value();
                    w.DataContext = d;
                    TestDialog(sub.Key, w, 1500);
                    d.Detach();
                }
            }

            if (_o.Wants("dialog:keep-display"))
            {
                SetContext("dialog:keep-display", "open");
                TestDialog("dialog:keep-display", new KeepDisplayDialog(), 1300);
            }
        }

        private void TestDialog(string baseName, Window dlg, int waitMs)
        {
            dlg.WindowStartupLocation = WindowStartupLocation.Manual;
            dlg.Left = -9000;
            dlg.Top = -9000;
            dlg.ShowActivated = false;
            dlg.Topmost = false;
            dlg.Show();
            Pump(waitMs);
            var root = (FrameworkElement)dlg.Content;
            var all = new List<FrameworkElement>();
            Walk(root, all);
            var tabs = all.OfType<TabControl>().FirstOrDefault();
            int count = tabs == null ? 1 : tabs.Items.Count;
            var tiles = new List<Tile>();
            for (int t = 0; t < count; t++)
            {
                string name = baseName;
                if (tabs != null)
                {
                    tabs.SelectedIndex = t;
                    Pump(700);
                    var item = tabs.Items[t] as TabItem;
                    name = baseName + "/" + (item != null && item.Header != null ? item.Header.ToString() : "tab" + t);
                }
                SetContext(name, "fixed");
                root.UpdateLayout();
                _dialogOrder.Add(name);
                var found = Analyze(root, false);
                Register(name, "fixed", found);
                string size = Fmt(root.ActualWidth) + "x" + Fmt(root.ActualHeight);
                tiles.Add(Capture(root, dlg.Background, name, "fixed", name.Substring(baseName.Length).TrimStart('/') + "  (client " + size + ")", found));
                Console.WriteLine("  " + name + ": " + Summary(name));
            }
            WriteSheet(baseName, tiles);
            dlg.Close();
        }

        private static IntPtr MaxTrackHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_GETMINMAXINFO)
            {
                // MINMAXINFO.ptMaxTrackSize is at byte offset 32 (after four POINTs).
                Marshal.WriteInt32(lParam, 32, 20000);
                Marshal.WriteInt32(lParam, 36, 20000);
            }
            return IntPtr.Zero;
        }

        private void SetContext(string view, string size)
        {
            _curView = view;
            _curSize = size;
            _bindings.Context = view + "|" + size;
        }

        private void AddRaw(string severity, string kind, string element, string detail)
        {
            _issues.Add(new Issue { View = _curView, Size = _curSize, Severity = severity, Kind = kind, Element = element, Detail = detail });
        }

        private void Register(string view, string size, List<Issue> found)
        {
            HashSet<string> set;
            if (!_tested.TryGetValue(view, out set)) _tested[view] = set = new HashSet<string>();
            set.Add(size);
            _issues.AddRange(found);
        }

        private string Summary(string view)
        {
            Func<Issue, bool> mine = i => i.View == view || i.View.StartsWith(view + "/", StringComparison.Ordinal);
            int e = _issues.Where(mine).Count(i => i.Severity == "ERROR");
            int w = _issues.Where(mine).Count(i => i.Severity == "WARN");
            return e == 0 && w == 0 ? "ok" : e + " error(s), " + w + " warning(s)";
        }

        // ------------------------------------------------------------------ checks

        private List<Issue> Analyze(FrameworkElement root, bool mainWindow)
        {
            var result = new List<Issue>();
            var all = new List<FrameworkElement>();
            Walk(root, all);
            var reported = new HashSet<DependencyObject>();
            var leaves = new List<KeyValuePair<FrameworkElement, Rect>>();

            foreach (var fe in all)
            {
                if (!fe.IsVisible || fe.ActualWidth < 1 || fe.ActualHeight < 1) continue;
                if (!IsCandidate(fe)) continue;
                if (HasAncestor(fe, root, IsComposite)) continue; // internals of ComboBox, Slider, TextBox, ScrollBar ...
                var header = fe as GridViewColumnHeader;
                if (header != null && header.Role != GridViewColumnHeaderRole.Normal) continue; // WPF's filler/drag headers
                Rect b = BoundsIn(fe, root);
                if (b.IsEmpty) continue;
                // A UniformToFill picture is cropped to its slot on purpose (wallpaper thumbnails): judge only the slot.
                var fill = fe as Image;
                if (fill != null && fill.Stretch == Stretch.UniformToFill && VisualTreeHelper.GetParent(fe) is FrameworkElement)
                {
                    b.Intersect(BoundsIn((FrameworkElement)VisualTreeHelper.GetParent(fe), root));
                    if (b.IsEmpty) continue;
                }
                ClipInfo c = ComputeClip(fe, root, b);

                if (!HasAncestor(fe, root, x => reported.Contains(x)))
                {
                    if (c.Hidden)
                    {
                        result.Add(Make("ERROR", "HIDDEN", fe, b, "laid out completely outside the visible area"));
                        reported.Add(fe);
                    }
                    else
                    {
                        double hx = b.Width - (c.RX2 - c.RX1), hy = b.Height - (c.RY2 - c.RY1);
                        if (hx > 1.5 || hy > 1.5)
                        {
                            var parts = new List<string>();
                            if (hx > 1.5) parts.Add(Fmt(hx) + "px of " + Fmt(b.Width) + "px cut off horizontally");
                            if (hy > 1.5) parts.Add(Fmt(hy) + "px of " + Fmt(b.Height) + "px cut off vertically");
                            string severity = HasAncestor(fe, root, IsListCell) ? "WARN" : "ERROR";
                            result.Add(Make(severity, "CLIPPED", fe, b, string.Join("; ", parts)));
                            reported.Add(fe);
                        }
                    }
                }

                var tb = fe as TextBlock;
                if (tb != null && tb.TextTrimming != TextTrimming.None && tb.TextWrapping == TextWrapping.NoWrap && IsTrimmed(tb))
                    result.Add(Make("WARN", "TRIMMED", fe, b, "text shortened with an ellipsis"));

                if (!HasAncestor(fe, root, IsCandidate) && fe.IsHitTestVisible && !c.Onscreen.IsEmpty)
                    leaves.Add(new KeyValuePair<FrameworkElement, Rect>(fe, c.Onscreen));
            }

            for (int i = 0; i < leaves.Count; i++)
            {
                for (int j = i + 1; j < leaves.Count; j++)
                {
                    Rect r = Rect.Intersect(leaves[i].Value, leaves[j].Value);
                    if (r.IsEmpty || r.Width <= 2 || r.Height <= 2) continue;
                    var a = leaves[i].Key;
                    var b = leaves[j].Key;
                    if (a.IsAncestorOf(b) || b.IsAncestorOf(a)) continue;
                    // Deliberately embedded chrome, e.g. the magnifier button inside the search box.
                    if (Embeds(a, leaves[i].Value, leaves[j].Value) || Embeds(b, leaves[j].Value, leaves[i].Value)) continue;
                    result.Add(Make("ERROR", "OVERLAP", a, r,
                        "overlaps " + Describe(b) + " by " + Fmt(r.Width) + "x" + Fmt(r.Height) + "px"));
                }
            }

            if (mainWindow) CheckCentering(root, all, result);
            return result;
        }

        private void CheckCentering(FrameworkElement root, List<FrameworkElement> all, List<Issue> result)
        {
            foreach (var sv in all.OfType<ScrollViewer>())
            {
                if (!sv.IsVisible || sv.TemplatedParent != null) continue; // only page-level scroll viewers
                if (sv.ComputedHorizontalScrollBarVisibility == Visibility.Visible)
                    result.Add(Make("WARN", "H-SCROLLBAR", sv, BoundsIn(sv, root), "page shows a horizontal scrollbar"));

                var content = sv.Content as FrameworkElement;
                if (content == null || !content.IsVisible) continue;
                // Center, or Stretch capped by MaxWidth (WPF centers that). Left/Right + MaxWidth is a deliberate
                // left-aligned block, e.g. the Windows 7 icon views capped at 5 columns.
                var ha = content.HorizontalAlignment;
                bool meantToCenter = ha == HorizontalAlignment.Center ||
                                     (ha == HorizontalAlignment.Stretch && !double.IsPositiveInfinity(content.MaxWidth));
                if (!meantToCenter) continue;
                var scp = all.OfType<ScrollContentPresenter>().FirstOrDefault(p => p.TemplatedParent == sv);
                if (scp == null) continue;
                Rect vp = BoundsIn(scp, root), cb = BoundsIn(content, root);
                double left = cb.Left - content.Margin.Left - vp.Left;
                double right = vp.Right - (cb.Right + content.Margin.Right);
                if (Math.Abs(left - right) > 2.5)
                    result.Add(Make("ERROR", "NOT-CENTERED", content, cb,
                        "content block is off-center: " + Fmt(left) + "px free on the left, " + Fmt(right) + "px on the right"));
            }
        }

        private static bool IsCandidate(DependencyObject d)
        {
            return d is TextBlock || d is ButtonBase || d is TextBox || d is ComboBox || d is Slider ||
                   d is Image || d is ProgressBar || d is ListBox || d is PasswordBox;
        }

        private static bool IsComposite(DependencyObject d)
        {
            return d is ComboBox || d is Slider || d is TextBoxBase || d is ScrollBar || d is ProgressBar || d is PasswordBox;
        }

        private static bool Embeds(FrameworkElement host, Rect hostRect, Rect inner)
        {
            return (host is TextBoxBase || host is ComboBox || host is ListBox) && hostRect.Contains(inner);
        }

        private static bool IsListCell(DependencyObject d)
        {
            return d is GridViewRowPresenter || d is GridViewHeaderRowPresenter || d is DataGridCell || d is DataGridColumnHeader;
        }

        private static bool HasAncestor(DependencyObject d, DependencyObject root, Func<DependencyObject, bool> test)
        {
            if (d == root) return false;
            var cur = VisualTreeHelper.GetParent(d);
            while (cur != null)
            {
                if (test(cur)) return true;
                if (cur == root) return false;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private static ClipInfo ComputeClip(FrameworkElement fe, FrameworkElement root, Rect b)
        {
            var c = new ClipInfo { FX1 = b.Left, FX2 = b.Right, FY1 = b.Top, FY2 = b.Bottom, RX1 = b.Left, RX2 = b.Right, RY1 = b.Top, RY2 = b.Bottom };
            bool freeX = false, freeY = false;
            DependencyObject cur = fe;
            while (cur != null)
            {
                var ue = cur as UIElement;
                if (ue != null)
                {
                    Rect clip = Rect.Empty;
                    if (cur is GridViewHeaderRowPresenter) freeX = true; // list headers scroll with the list
                    var scp = cur as ScrollContentPresenter;
                    if (scp != null)
                    {
                        // Content beyond a scrollable viewport is reachable, so that axis stops counting.
                        var sv = scp.TemplatedParent as ScrollViewer;
                        if (sv != null)
                        {
                            if (CanScroll(sv.HorizontalScrollBarVisibility)) freeX = true;
                            if (CanScroll(sv.VerticalScrollBarVisibility)) freeY = true;
                        }
                        clip = BoundsIn(scp, root);
                    }
                    else
                    {
                        Geometry g = null;
                        var f = cur as FrameworkElement;
                        if (f != null) g = LayoutInformation.GetLayoutClip(f);
                        if (g == null) g = ue.Clip;
                        if (g != null && !g.Bounds.IsEmpty)
                        {
                            try { clip = cur == root ? g.Bounds : ue.TransformToAncestor(root).TransformBounds(g.Bounds); }
                            catch (InvalidOperationException) { clip = Rect.Empty; }
                        }
                    }
                    if (!clip.IsEmpty) Apply(c, clip, freeX, freeY);
                }
                if (cur == root) break;
                cur = VisualTreeHelper.GetParent(cur);
            }
            Apply(c, new Rect(0, 0, root.ActualWidth, root.ActualHeight), freeX, freeY);
            return c;
        }

        private static bool CanScroll(ScrollBarVisibility v)
        {
            return v == ScrollBarVisibility.Auto || v == ScrollBarVisibility.Visible;
        }

        private static void Apply(ClipInfo c, Rect r, bool freeX, bool freeY)
        {
            c.FX1 = Math.Max(c.FX1, r.Left); c.FX2 = Math.Min(c.FX2, r.Right);
            c.FY1 = Math.Max(c.FY1, r.Top); c.FY2 = Math.Min(c.FY2, r.Bottom);
            if (!freeX) { c.RX1 = Math.Max(c.RX1, r.Left); c.RX2 = Math.Min(c.RX2, r.Right); }
            if (!freeY) { c.RY1 = Math.Max(c.RY1, r.Top); c.RY2 = Math.Min(c.RY2, r.Bottom); }
        }

        private static bool IsTrimmed(TextBlock tb)
        {
            string text = tb.Text;
            if (string.IsNullOrEmpty(text)) return false;
            var face = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
#pragma warning disable 618
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, tb.FlowDirection, face, tb.FontSize, Brushes.Black,
                null, TextOptions.GetTextFormattingMode(tb), VisualTreeHelper.GetDpi(tb).PixelsPerDip);
#pragma warning restore 618
            double available = tb.ActualWidth - tb.Padding.Left - tb.Padding.Right;
            return ft.WidthIncludingTrailingWhitespace > available + 1.0;
        }

        private Issue Make(string severity, string kind, FrameworkElement fe, Rect bounds, string detail)
        {
            return new Issue
            {
                View = _curView,
                Size = _curSize,
                Severity = severity,
                Kind = kind,
                Element = fe == null ? "" : Describe(fe),
                Detail = detail,
                Bounds = bounds
            };
        }

        // ------------------------------------------------------------------ tree helpers

        private static void Walk(DependencyObject d, List<FrameworkElement> list)
        {
            var fe = d as FrameworkElement;
            if (fe != null) list.Add(fe);
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i), list);
        }

        private static Rect BoundsIn(FrameworkElement fe, FrameworkElement root)
        {
            var r = new Rect(0, 0, fe.ActualWidth, fe.ActualHeight);
            if (fe == root) return r;
            try { return fe.TransformToAncestor(root).TransformBounds(r); }
            catch (InvalidOperationException) { return Rect.Empty; }
        }

        private static string Describe(FrameworkElement fe)
        {
            string type = fe.GetType().Name;
            if (!string.IsNullOrEmpty(fe.Name)) type += "#" + fe.Name;
            string text = TextOf(fe);
            return string.IsNullOrEmpty(text) ? type : type + " \"" + Shorten(text.Replace("\r", " ").Replace("\n", " "), 50) + "\"";
        }

        private static string TextOf(FrameworkElement fe)
        {
            var tb = fe as TextBlock;
            if (tb != null) return tb.Text;
            var box = fe as TextBox;
            if (box != null) return box.Text;
            var cc = fe as ContentControl;
            if (cc != null && cc.Content is string) return (string)cc.Content;
            var list = new List<FrameworkElement>();
            Walk(fe, list);
            foreach (var x in list)
            {
                var t = x as TextBlock;
                if (t != null && !string.IsNullOrEmpty(t.Text)) return t.Text;
            }
            return null;
        }

        // ------------------------------------------------------------------ images

        private Tile Capture(FrameworkElement root, Brush background, string view, string sizeKey, string label, List<Issue> issues)
        {
            double w = root.ActualWidth, h = root.ActualHeight, s = _o.Scale;
            var rect = new Rect(0, 0, w, h);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(background ?? Brushes.White, null, rect);
                dc.DrawRectangle(new VisualBrush(root)
                {
                    Stretch = Stretch.None,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = rect
                }, null, rect);
            }
            var clean = Render(dv, w, h, s);
            string name = Safe(view) + "@" + Safe(sizeKey);
            Save(clean, Path.Combine(_shotDir, name + ".png"));
            _shotFiles[view + "|" + _curSize] = "shots/" + name + ".png";

            BitmapSource tileImage = clean;
            if (issues.Count > 0)
            {
                var dv2 = new DrawingVisual();
                using (var dc = dv2.RenderOpen())
                {
                    dc.DrawImage(clean, rect);
                    foreach (var i in issues.Where(x => !x.Bounds.IsEmpty))
                    {
                        var r = i.Bounds;
                        r.Inflate(1, 1);
                        dc.DrawRectangle(null, new Pen(i.Severity == "ERROR" ? Brushes.Red : Brushes.Orange, 2), r);
                    }
                }
                tileImage = Render(dv2, w, h, s);
                Save(tileImage, Path.Combine(_shotDir, name + ".issues.png"));
                _shotFiles[view + "|" + _curSize] = "shots/" + name + ".issues.png";
            }
            return new Tile
            {
                Label = label,
                Image = tileImage,
                DipWidth = w,
                DipHeight = h,
                Errors = issues.Count(i => i.Severity == "ERROR"),
                Warnings = issues.Count(i => i.Severity == "WARN")
            };
        }

        private static BitmapSource Render(Visual v, double w, double h, double scale)
        {
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(v);
            bmp.Freeze();
            return bmp;
        }

        private void WriteSheet(string view, List<Tile> tiles)
        {
            if (tiles.Count == 0) return;
            const double tileWidth = 520, gap = 16, labelHeight = 22, titleHeight = 34;
            int cols = Math.Min(3, tiles.Count);
            var face = new Typeface("Segoe UI");
            var rowHeights = new List<double>();
            for (int i = 0; i < tiles.Count; i += cols)
                rowHeights.Add(tiles.Skip(i).Take(cols).Max(t => t.DipHeight * Math.Min(1.0, tileWidth / t.DipWidth)) + labelHeight + gap);
            double width = gap + cols * (tileWidth + gap);
            double height = titleHeight + rowHeights.Sum() + gap;

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                dc.DrawText(Text(view + "  -  " + Summary(view), face, 16, Brushes.Black), new Point(gap, 8));
                double y = titleHeight;
                for (int r = 0; r < rowHeights.Count; r++)
                {
                    for (int c = 0; c < cols && r * cols + c < tiles.Count; c++)
                    {
                        var t = tiles[r * cols + c];
                        double scale = Math.Min(1.0, tileWidth / t.DipWidth);
                        double x = gap + c * (tileWidth + gap);
                        Brush color = t.Errors > 0 ? Brushes.Red : t.Warnings > 0 ? Brushes.DarkOrange : Brushes.Green;
                        string state = t.Errors == 0 && t.Warnings == 0 ? "ok" : t.Errors + " err, " + t.Warnings + " warn";
                        dc.DrawText(Text(t.Label + "  -  " + state, face, 12, color), new Point(x, y));
                        var img = new Rect(x, y + labelHeight, t.DipWidth * scale, t.DipHeight * scale);
                        dc.DrawImage(t.Image, img);
                        dc.DrawRectangle(null, new Pen(Brushes.Gray, 1), img);
                    }
                    y += rowHeights[r];
                }
            }
            Save(Render(dv, width, height, 1.0), Path.Combine(_sheetDir, Safe(view) + ".png"));
        }

        private static FormattedText Text(string s, Typeface face, double size, Brush brush)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, 1.0);
        }

        private static void Save(BitmapSource bmp, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(path)) enc.Save(fs);
        }

        // ------------------------------------------------------------------ report

        private string BuildReport(bool traceWorks, TimeSpan elapsed)
        {
            var sb = new StringBuilder();
            int errors = _issues.Count(i => i.Severity == "ERROR");
            int warnings = _issues.Count(i => i.Severity == "WARN");
            sb.AppendLine("# UI fit report");
            sb.AppendLine();
            sb.AppendLine("**Result: " + (errors == 0 ? "PASS" : "FAIL") + "** - " + errors + " error(s), " + warnings + " warning(s); " +
                          _viewOrder.Count + " views, " + _dialogOrder.Count + " dialog tabs; " + Fmt(elapsed.TotalSeconds) + " s.");
            sb.AppendLine();
            sb.AppendLine("- Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                          (_o.Full ? " (full run)" : " (default run: every applet at the smallest and largest size; core views at all sizes)"));
            sb.AppendLine("- Window sizes (DIPs, outer window): " + string.Join(", ", _sizes.Select(s => s.Label)));
            sb.AppendLine("- Client area per size: " + string.Join(", ", _sizes.Where(s => _clientSizes.ContainsKey(s.Label)).Select(s => s.Key + " -> " + _clientSizes[s.Label])));
            sb.AppendLine("- Screenshot scale: " + Fmt(_o.Scale) + "x (" + Fmt(96 * _o.Scale) + " dpi)");
            if (!traceWorks) sb.AppendLine("- **WARNING:** binding trace canary was not captured; BINDING results are unreliable.");
            sb.AppendLine();

            sb.AppendLine("## Main window matrix");
            sb.AppendLine();
            sb.AppendLine("| View | " + string.Join(" | ", _sizes.Select(s => s.Label)) + " |");
            sb.AppendLine("|---|" + string.Join("|", _sizes.Select(s => "---")) + "|");
            foreach (var v in _viewOrder)
            {
                var cells = _sizes.Select(s => Cell(v, s.Label));
                sb.AppendLine("| " + v + " | " + string.Join(" | ", cells) + " |");
            }
            sb.AppendLine();
            if (_dialogOrder.Count > 0)
            {
                sb.AppendLine("## Dialogs (fixed size)");
                sb.AppendLine();
                sb.AppendLine("| Dialog / tab | Result |");
                sb.AppendLine("|---|---|");
                foreach (var d in _dialogOrder) sb.AppendLine("| " + d + " | " + Cell(d, "fixed") + " |");
                sb.AppendLine();
            }

            sb.AppendLine("## Issues");
            sb.AppendLine();
            if (_issues.Count == 0) sb.AppendLine("None.");
            var order = _viewOrder.Concat(_dialogOrder).ToList();
            foreach (var view in _issues.Select(i => i.View).Distinct().OrderBy(v => order.IndexOf(v) < 0 ? int.MaxValue : order.IndexOf(v)))
            {
                sb.AppendLine("### " + view);
                sb.AppendLine();
                var groups = _issues.Where(i => i.View == view)
                    .GroupBy(i => i.Severity + "|" + i.Kind + "|" + i.Element + "|" + (i.Kind == "OVERLAP" || i.Kind == "BINDING" || i.Kind == "MESSAGE-BOX" || i.Kind == "EXCEPTION" ? i.Detail : ""))
                    .OrderBy(g => g.First().Severity == "ERROR" ? 0 : 1);
                foreach (var g in groups)
                {
                    var f = g.First();
                    var where = g.Select(i => i.Size + ": " + i.Detail).Distinct().ToList();
                    string shot;
                    _shotFiles.TryGetValue(f.View + "|" + f.Size, out shot);
                    sb.Append("- **" + f.Severity + " " + f.Kind + "**");
                    if (!string.IsNullOrEmpty(f.Element)) sb.Append(" `" + f.Element.Replace("`", "'") + "`");
                    sb.Append(" - " + string.Join("; ", where.Take(8)));
                    if (where.Count > 8) sb.Append("; ... (" + (where.Count - 8) + " more)");
                    if (shot != null) sb.Append(" - `" + shot + "`");
                    sb.AppendLine();
                }
                sb.AppendLine();
            }

            sb.AppendLine("## Files");
            sb.AppendLine();
            sb.AppendLine("- `sheets/<view>.png` - contact sheet per view: all sizes side by side, issues outlined (red = error, orange = warning).");
            sb.AppendLine("- `shots/<view>@<size>.png` - full screenshot; `*.issues.png` - same with issues outlined.");
            sb.AppendLine();
            sb.AppendLine("## Checks");
            sb.AppendLine();
            sb.AppendLine("- CLIPPED / HIDDEN: controls and text must be fully visible or reachable by scrolling (inside list/grid cells: warning).");
            sb.AppendLine("- OVERLAP: controls and text blocks must not draw over each other (overlap > 2px both ways).");
            sb.AppendLine("- NOT-CENTERED: page content blocks with HorizontalAlignment=Center, or Stretch with a MaxWidth, must be centered (tolerance 2.5px).");
            sb.AppendLine("- TRIMMED (warning): text cut with an ellipsis. H-SCROLLBAR (warning): page needs horizontal scrolling.");
            sb.AppendLine("- BINDING / EXCEPTION / MESSAGE-BOX: WPF binding errors, unhandled exceptions, message boxes while opening pages.");
            return sb.ToString();
        }

        private string Cell(string view, string size)
        {
            HashSet<string> set;
            if (!_tested.TryGetValue(view, out set) || !set.Contains(size)) return "-";
            int e = _issues.Count(i => i.View == view && i.Size == size && i.Severity == "ERROR");
            int w = _issues.Count(i => i.View == view && i.Size == size && i.Severity == "WARN");
            if (e == 0 && w == 0) return "ok";
            var parts = new List<string>();
            if (e > 0) parts.Add("**" + e + " err**");
            if (w > 0) parts.Add(w + " warn");
            return string.Join(", ", parts);
        }

        // ------------------------------------------------------------------ misc

        private static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        private static string Fmt(double v)
        {
            return Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture);
        }

        private static string Shorten(string s, int max)
        {
            return s.Length <= max ? s : s.Substring(0, max - 3) + "...";
        }

        private static string Safe(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s) sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == '.' ? ch : '_');
            return sb.ToString();
        }
    }
}
