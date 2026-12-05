using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ClassicControlPanel.Views.CustomDialogs
{
    /// <summary>
    /// Screen Resolution ▸ Identify, as on Windows 7: each monitor shows its number as a huge white figure with a
    /// thin black outline, centered on the monitor, for a few seconds (or until clicked).
    /// </summary>
    public static class IdentifyOverlay
    {
        private static readonly List<Window> Open = new List<Window>();

        /// <param name="monitors">number, x, y, width, height in device pixels.</param>
        public static void Show(Window owner, IList<int[]> monitors)
        {
            CloseAll();
            var source = PresentationSource.FromVisual(owner);
            double sx = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
            double sy = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

            foreach (var m in monitors)
            {
                double left = m[1] * sx, top = m[2] * sy, width = m[3] * sx, height = m[4] * sy;
                // Measured on Windows 7 at 1600x1200: Arial Bold, em ~90% of the monitor height, centered by its
                // advance width, baseline at 81% of the height (ink 587..922 x 200..970).
                var text = new FormattedText(m[0].ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface(new FontFamily("Arial"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    height * 0.896, Brushes.White, 1.0);
                var geometry = text.BuildGeometry(new Point((width - text.WidthIncludingTrailingWhitespace) / 2,
                    height * 0.8083 - text.Baseline));
                // A crisp 2px outline, not anti-aliased (as GDI draws it).
                var figure = new Path { Data = geometry, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 2 };
                RenderOptions.SetEdgeMode(figure, EdgeMode.Aliased);

                var window = new Window
                {
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    Topmost = true,
                    ResizeMode = ResizeMode.NoResize,
                    Left = left, Top = top, Width = width, Height = height,
                    Content = figure
                };
                window.MouseDown += (s, e) => CloseAll();
                window.Show();
                Open.Add(window);
            }

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) => { timer.Stop(); CloseAll(); };
            timer.Start();
        }

        private static void CloseAll()
        {
            foreach (var w in Open.ToArray()) w.Close();
            Open.Clear();
        }
    }
}
