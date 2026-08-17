using System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using Lanternfish.Playback;
using Lanternfish.Visualizer;

namespace Lanternfish.Controls
{
    /// <summary>
    /// Phase 7b (see CHANGELOG.md / PHILOSOPHY.md §6) - one instance of this backs each of the
    /// three visualizer states (ambient behind the Library grid, Now Playing, full-screen),
    /// parameterized by <see cref="Amplitude"/> and <see cref="IsHighFrameRate"/> rather than
    /// three separate implementations.
    ///
    /// RENDER-LOOP LIFECYCLE (§6.1's explicit requirement, the reason this isn't just the old
    /// Phase 2 spike copy-pasted three times): this control's `CompositionTarget.Rendering`
    /// subscription is driven by <see cref="AppForegroundState"/>, not by `Loaded`/`Unloaded`
    /// alone. `Loaded`/`Unloaded` still matter - they're what makes this control stop doing
    /// work the moment the user navigates to a different page (Frame swaps content out,
    /// `NavigationCacheMode` is `Disabled` everywhere in this app, so the old page's controls
    /// genuinely unload) - but backgrounding the WHOLE APP does not fire `Unloaded` (the page
    /// stays loaded; the window just stops being visible), which is exactly the bug §6.1 names
    /// and the reason `AppForegroundState` exists at all. Both signals gate the same
    /// subscription; either one being false stops it.
    ///
    /// Only one instance is ever actually rendering at a time under normal Frame navigation
    /// (each page fully unloads the previous one), so there's no concern about
    /// `SampleBus.FillLatest` getting called concurrently from two instances - though reading
    /// its implementation, it's actually safe even if that happened (no reader-side mutable
    /// state, despite the "single-reader" framing in its own header).
    /// </summary>
    public sealed partial class SpectrumVisualizerControl : UserControl
    {
        private const int BandCount = 48;
        private const double Gap = 3;
        private const double BarMaxHeightFraction = 0.92; // leaves a hair of headroom so a maxed-out band doesn't touch the very top

        private readonly SpectrumSource _spectrum = new(BandCount);
        private readonly Rectangle[] _bars = new Rectangle[BandCount];
        private bool _rendering;
        private int _frameParity;

        /// <summary>Scales bar height - dimmed for ambient, full for Now Playing/full-screen (§6's three states).</summary>
        public double Amplitude { get; set; } = 1.0;

        /// <summary>
        /// The floor applied to a rendered band. Ambient Home sets this to zero so silence does
        /// not leave a 48-segment dotted baseline immediately above the player dock; the other
        /// visualizer hosts retain the established two-epx floor.
        /// </summary>
        public double MinimumBarHeight { get; set; } = 2.0;

        /// <summary>
        /// True = every CompositionTarget.Rendering tick (~60fps, Now Playing/full-screen -
        /// §6 says these are already 60fps, unaffected by the ambient toggle). False = every
        /// other tick (~30fps default for ambient, or 60fps if the sticky toggle - §6.2 - is on;
        /// the caller sets this property, this control doesn't know about the toggle itself).
        /// </summary>
        public bool IsHighFrameRate { get; set; } = true;

        public SpectrumVisualizerControl()
        {
            this.InitializeComponent();
            BuildBars();
            this.SizeChanged += (_, __) => LayoutBarPositions();
            this.Loaded += OnControlLoaded;
            this.Unloaded += OnControlUnloaded;
        }

        private void OnControlLoaded(object sender, RoutedEventArgs e)
        {
            // Populate the default floor on the hosts that retain it. Home supplies zero, so a
            // silent or not-yet-fed spectrum remains visually absent instead of reading as a
            // dashed horizontal rule.
            foreach (var bar in _bars) bar.Height = MinimumBarHeight;
            AppForegroundState.Changed += OnForegroundChanged;
            if (AppForegroundState.IsForeground) StartRendering();
        }

        private void OnControlUnloaded(object sender, RoutedEventArgs e)
        {
            AppForegroundState.Changed -= OnForegroundChanged;
            StopRendering();
        }

        private void OnForegroundChanged(bool isForeground)
        {
            if (isForeground) StartRendering();
            else StopRendering();
        }

        private void StartRendering()
        {
            if (_rendering) return;
            _rendering = true;
            CompositionTarget.Rendering += OnRendering;
        }

        private void StopRendering()
        {
            if (!_rendering) return;
            _rendering = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private void BuildBars()
        {
            var accent = ((SolidColorBrush)Application.Current.Resources["TvAccentBrush"]).Color;
            var fill = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 1), EndPoint = new Windows.Foundation.Point(0, 0) };
            fill.GradientStops.Add(new GradientStop { Color = accent, Offset = 0 });
            fill.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, accent.R, accent.G, accent.B), Offset = 1 });

            for (int i = 0; i < BandCount; i++)
            {
                var rect = new Rectangle
                {
                    Fill = fill, // shared brush instance across every bar - one gradient, not 48
                    Height = 2,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    RadiusX = 1,
                    RadiusY = 1,
                };
                _bars[i] = rect;
                BarsHost.Children.Add(rect);
            }
        }

        private void LayoutBarPositions()
        {
            double width = ActualWidth;
            if (width <= 0) return;
            double barWidth = Math.Max(1, (width - (BandCount - 1) * Gap) / BandCount);
            for (int i = 0; i < BandCount; i++)
            {
                _bars[i].Width = barWidth;
                _bars[i].Margin = new Thickness(i * (barWidth + Gap), 0, 0, 0);
            }
        }

        private void OnRendering(object sender, object e)
        {
            if (!IsHighFrameRate)
            {
                _frameParity++;
                if (_frameParity % 2 != 0) return; // ~half the platform's render rate
            }

            if (!_spectrum.Update()) return; // no fresh audio this tick - leave bars at their last frame, per SpectrumSource's own guidance

            double maxHeight = ActualHeight * BarMaxHeightFraction;
            if (maxHeight <= 0) return;

            var bands = _spectrum.Bands;
            for (int i = 0; i < _bars.Length; i++)
            {
                _bars[i].Height = Math.Max(MinimumBarHeight, Math.Min(maxHeight, bands[i] * Amplitude * maxHeight));
            }
        }
    }
}
