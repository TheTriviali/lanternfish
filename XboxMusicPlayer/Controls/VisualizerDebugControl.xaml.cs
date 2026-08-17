using System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using Lanternfish.Visualizer;

namespace Lanternfish.Controls
{
    /// <summary>
    /// Noah's ask (2026-08-15): "a visualizer debug panel accessible by controller to see stuff
    /// thats easily human interpretable like section detection info, intensity level, fps, etc".
    ///
    /// It reads a <see cref="VisualizerDebugSnapshot"/> and does no analysis of its own, so it
    /// can never disagree with what the shader was actually handed - see that class's header.
    ///
    /// POLLED, NOT PER-FRAME. The scene runs at 60fps; numbers changing 60 times a second are
    /// unreadable, and updating this much text every frame would cost more than the thing being
    /// measured. 10Hz is fast enough to see a section change land and slow enough to read.
    /// The bars are what carry the fast movement; the digits are for reading a steady state.
    /// </summary>
    public sealed partial class VisualizerDebugControl : UserControl
    {
        private const double BarTrackWidth = 118; // matches the star column width the Grid gives us at 250 wide

        private readonly Row[] _intensity;
        private readonly Row[] _shelf;
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };

        /// <summary>
        /// Set by the host page. Returning null simply parks the panel on its last values, which
        /// is the correct behaviour while the renderer is being rebuilt.
        /// </summary>
        public Func<VisualizerDebugSnapshot?>? SnapshotProvider { get; set; }

        public VisualizerDebugControl()
        {
            this.InitializeComponent();

            _intensity = new[]
            {
                BuildRow(IntensityRows, 0, "bass"),
                BuildRow(IntensityRows, 1, "mid"),
                BuildRow(IntensityRows, 2, "treble"),
                BuildRow(IntensityRows, 3, "level"),
            };
            _shelf = new[]
            {
                BuildRow(ShelfRows, 0, "level"),
                BuildRow(ShelfRows, 1, "pos"),
                BuildRow(ShelfRows, 2, "jump"),
                BuildRow(ShelfRows, 3, "head"),
            };

            _timer.Tick += (_, __) => Refresh();

            // Same lifetime rule every control in this app follows: the timer is a live
            // subscription, so it stops when the control leaves the tree. A debug panel that
            // kept ticking behind a navigated-away page would be a leak like any other.
            this.Loaded += (_, __) => { Refresh(); _timer.Start(); };
            this.Unloaded += (_, __) => _timer.Stop();
        }

        private static Row BuildRow(Grid host, int rowIndex, string label)
        {
            var name = new TextBlock
            {
                Text = label,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 9.5,
                Foreground = (Brush)Application.Current.Resources["TvInkMutedBrush"],
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(name, rowIndex);
            Grid.SetColumn(name, 0);

            var track = new Rectangle
            {
                Height = 7,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = new SolidColorBrush(Color.FromArgb(0x2A, 0xEA, 0xF2, 0xED)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(track, rowIndex);
            Grid.SetColumn(track, 1);

            var fill = new Rectangle
            {
                Height = 7,
                Width = 0,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = (Brush)Application.Current.Resources["TvAccentBrush"],
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(fill, rowIndex);
            Grid.SetColumn(fill, 1);

            var value = new TextBlock
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 9.5,
                Foreground = (Brush)Application.Current.Resources["TvInkBrush"],
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(value, rowIndex);
            Grid.SetColumn(value, 2);

            host.Children.Add(name);
            host.Children.Add(track);
            host.Children.Add(fill);
            host.Children.Add(value);
            return new Row(fill, value);
        }

        private void Refresh()
        {
            var s = SnapshotProvider?.Invoke();
            if (s == null) return;

            FpsText.Text = $"{s.Fps,5:0.0} fps   {s.DeltaMs,5:0.0} ms";
            SceneText.Text = $"{s.SceneId}  {s.ResolutionX}x{s.ResolutionY}  #{s.PresentedFrames}";

            // The headline number, and the one that made the 2026-08-15 black-screen bug
            // invisible for so long: a live tap reads a real rate here, a dead one reads 0
            // while audio keeps playing.
            TapText.Text = s.TapSampleRateHz > 0
                ? $"LIVE  {s.TapSampleRateHz} Hz x{s.TapChannelCount}"
                : "NO TAP  (rate 0)";
            TapText.Foreground = (Brush)Application.Current.Resources[
                s.TapSampleRateHz > 0 ? "TvInkBrush" : "TvAccentBrush"];
            TapDetailText.Text = $"neg {s.TapNegotiations}  starve {s.StarvedSeconds,4:0.00}s  smp {s.SamplesLastFrame}";

            bool hasError = !string.IsNullOrEmpty(s.TapLastError);
            TapErrorText.Text = s.TapLastError ?? string.Empty;
            TapErrorText.Visibility = hasError ? Visibility.Visible : Visibility.Collapsed;

            SetRow(_intensity[0], s.Bass);
            SetRow(_intensity[1], s.Mid);
            SetRow(_intensity[2], s.Treble);
            SetRow(_intensity[3], s.Level);

            LoudnessText.Text = $"M {s.MomentaryLufs,6:0.0}  S {s.ShortTermLufs,6:0.0} LUFS";

            SetRow(_shelf[0], s.ShelfLevel);
            SetRow(_shelf[1], s.ShelfPos);
            SetRow(_shelf[2], s.ShelfJump);
            SetRow(_shelf[3], s.Headroom);
            ShelfDetailText.Text = $"idx {s.ShelfIndex,4:0.00}  age {s.ShelfAge,5:0.0}s  punch {s.Punch,4:0.00}";
        }

        /// <summary>
        /// Values here are nominally 0..1 but are not guaranteed to be - Headroom and ShelfJump
        /// can legitimately exceed it. The bar clamps so it cannot paint outside its track; the
        /// digits stay unclamped so an out-of-range value is still visible as a number rather
        /// than being silently flattened into "1.00".
        /// </summary>
        private static void SetRow(Row row, float value)
        {
            double clamped = value < 0 ? 0 : value > 1 ? 1 : value;
            row.Fill.Width = BarTrackWidth * clamped;
            row.Value.Text = value.ToString("0.00");
        }

        private sealed class Row
        {
            public Row(Rectangle fill, TextBlock value) { Fill = fill; Value = value; }
            public Rectangle Fill { get; }
            public TextBlock Value { get; }
        }
    }
}
