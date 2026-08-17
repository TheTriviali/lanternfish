using System;
using System.Collections.Generic;
using System.Globalization;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using Lanternfish.Player.Logic.Audio;

namespace Lanternfish.Controls
{
    /// <summary>
    /// The EQ workshop (ROADMAP A8 / Player spec §10). See the XAML header for the product shape and
    /// the gamepad model; this file owns the wiring.
    ///
    /// Deliberately code-behind against named elements rather than a view-model with two-way
    /// bindings. The control is a fixed set of eighteen-odd controls over ONE immutable settings
    /// record, and a two-way binding graph over that record would re-enter itself on every
    /// service-raised change - the <see cref="_suppress"/> flag below is the whole mechanism a
    /// view-model would need anyway, minus a class.
    ///
    /// ⚠ Subscribes to an app-lifetime singleton's event, so it MUST unsubscribe. Wired in the
    /// constructor to Unloaded, per CLAUDE.md's 4 GB lesson.
    /// </summary>
    public sealed partial class EqualizerControl : UserControl
    {
        private const double BandSlotWidth = 34d;
        private const double BandSliderWidth = 24d;

        /// <summary>
        /// ⚠ Must stay in step with BandStrip's Height in the XAML, which needs this plus the label
        /// row (~16) and its 4 epx margin. Reduced 128 → 110 on 2026-08-16 to bring the wide layout
        /// under the Player modal's height cap without pushing the card out to the canvas edge -
        /// a control at the frame edge is a real overscan risk on a TV, not just an optical one.
        /// </summary>
        private const double BandSliderHeight = 110d;

        private readonly Slider[] _bandSliders = new Slider[EqBand.Count];
        private readonly Rectangle[] _previewBars = new Rectangle[EqBand.Count];
        private readonly List<PresetOption> _presetOptions = new List<PresetOption>();

        private Audio.EqSettingsService? _service;
        private Windows.Media.Playback.MediaPlayer? _player;
        private bool _suppress;
        private bool _applyingVolume;

        private sealed class PresetOption
        {
            public PresetOption(string id, string name)
            {
                Id = id;
                Name = name;
            }

            public string Id { get; }

            public string Name { get; }

            // ComboBox renders items via ToString when no ItemTemplate is set.
            public override string ToString() => Name;
        }

        public EqualizerControl()
        {
            InitializeComponent();
            BuildPresetOptions();
            BuildBandStrip();
            BuildPreviewBars();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        /// <summary>
        /// True to open straight into Advanced. Settings leaves this false (compact default); the
        /// Player-ribbon host, when it is built, sets it true - Noah's "expanded by default if
        /// jumped to from the player eq".
        /// </summary>
        public bool StartExpanded { get; set; }

        /// <summary>
        /// The control the band strip's LEFT edge hands focus to, and the fallback target for
        /// everything else on the left. Settings points this at its category rail, matching every
        /// other control on that page.
        /// </summary>
        public DependencyObject? LeftFocusTarget { get; set; }

        /// <summary>
        /// True to lay Advanced out as two columns - bands left, output controls right. Needs about
        /// 854 epx of interior, so it is the Player modal's layout, not Settings'.
        ///
        /// ⚠ This is a WIDTH capability, not a preference. Settings' pane is 638 epx, where the
        /// two-column form would overflow horizontally and clip band labels; the narrow form stacks
        /// the same two panels instead and scrolls, which that host already does. Set it only from a
        /// host that has genuinely measured the room.
        /// </summary>
        public bool WideLayout { get; set; }

        /// <summary>
        /// Focuses the workshop's first control, for a host that opens it as a layer. Returns what
        /// <see cref="Control.Focus(FocusState)"/> returned - ⚠ callers MUST check it: Focus()
        /// reports failure by returning false, and a layer that ends up with nothing focused costs
        /// its page every gamepad accelerator, B included.
        /// </summary>
        public bool FocusFirstControl() => EnabledSwitch.Focus(FocusState.Programmatic);

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // ⚠ Ordered so nothing here depends on the EQ service existing. Master volume is a
            // separate subsystem living in the same card (see the XAML header), and it must still
            // work if EqSettings is somehow absent - the early return below used to be the last
            // statement's guard, and putting volume after it would have silently killed the app's
            // only volume control on that path.
            ApplyAdvancedLayout();
            ApplyLeftFocusTargets();
            AttachVolume();

            if (StartExpanded && AdvancedPanel.Visibility != Visibility.Visible) SetAdvanced(true, focusFirst: false);

            _service = (Application.Current as App)?.EqSettings;
            if (_service == null) return;

            _service.Changed += OnServiceChanged;
            LoadFromService();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_service != null) _service.Changed -= OnServiceChanged;
            _service = null;
            DetachVolume();
        }

        private void OnServiceChanged(object sender, EventArgs e) => LoadFromService();

        // ── construction ──────────────────────────────────────────────────────────────────────

        private void BuildPresetOptions()
        {
            foreach (var entry in EqPresets.All) _presetOptions.Add(new PresetOption(entry.Id, entry.Name));
            PresetCombo.ItemsSource = _presetOptions;
        }

        private void BuildBandStrip()
        {
            for (int b = 0; b < EqBand.Count; b++)
            {
                // ⚠ STAR, not the fixed BandSlotWidth it used to be (2026-08-16). The control has two
                // hosts of different widths, and a fixed 34 epx slot left the strip hugging the left
                // edge of the wider one. Star columns divide whatever the strip is given, and the
                // strip's own MaxWidth in XAML is what stops that from becoming absurd - so the
                // slot floor/ceiling lives in one place (that MaxWidth) instead of being a constant
                // each host has to agree with. BandSlotWidth remains the MINIMUM.
                BandStrip.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = BandSlotWidth,
                });

                var column = new StackPanel();
                Grid.SetColumn(column, b);

                var slider = new Slider
                {
                    Orientation = Orientation.Vertical,
                    Minimum = EqBand.MinGainDb,
                    Maximum = EqBand.MaxGainDb,
                    StepFrequency = 1,
                    SmallChange = 1,
                    LargeChange = 3,
                    TickFrequency = 6,
                    Height = BandSliderHeight,
                    Width = BandSliderWidth,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Tag = b,
                };
                slider.ValueChanged += BandSlider_ValueChanged;
                Windows.UI.Xaml.Automation.AutomationProperties.SetName(slider, EqBand.Label(b) + " Hz band");
                _bandSliders[b] = slider;

                var label = new TextBlock
                {
                    Text = EqBand.Label(b),
                    FontSize = 9.5,
                    FontFamily = new FontFamily("Consolas"),
                    Foreground = (Brush)Application.Current.Resources["TvInkDimBrush"],
                    HorizontalAlignment = HorizontalAlignment.Center,
                    LineHeight = 12,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    Margin = new Thickness(0, 4, 0, 0),
                };

                column.Children.Add(slider);
                column.Children.Add(label);
                BandStrip.Children.Add(column);
            }

            // ⚠ A focused vertical Slider eats Up/Down, so the only way out of this strip is
            // sideways. Wire both ends explicitly rather than trusting spatial navigation to find
            // something: the right edge must reach the rest of Advanced, or the fifteen bands are a
            // trap you can only leave by walking back to the left edge.
            //
            // No XYFocusUp/Down here on purpose: the slider consumes both, so wiring them would be
            // dead code that reads like a working escape route. The strip has exactly two exits -
            // left off band 0 (to LeftFocusTarget, set later) and right off band 14 (to Preamp).
            // ⚠ This is the part of A8 most likely to want changing after a controller session; it
            // is the "iterate on hardware, don't ship blind" item.
            _bandSliders[EqBand.Count - 1].XYFocusRight = PreampSlider;
            PreampSlider.XYFocusUp = _bandSliders[EqBand.Count - 1];
        }

        private void BuildPreviewBars()
        {
            var host = new Grid();
            for (int b = 0; b < EqBand.Count; b++)
            {
                host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var bar = new Rectangle
                {
                    Width = 4,
                    RadiusX = 2,
                    RadiusY = 2,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Height = 2,
                    Fill = (Brush)Application.Current.Resources["TvInkDimBrush"],
                };
                Grid.SetColumn(bar, b);
                _previewBars[b] = bar;
                host.Children.Add(bar);
            }

            PreviewHost.Child = host;
        }

        /// <summary>
        /// The XAML declares the wide (two-column) form because that is the one whose proportions
        /// need to be readable in markup. This collapses it to one column for a narrow host by
        /// moving the output panel below the bands - the same two panels, restacked, rather than a
        /// second copy of the markup that would drift out of sync with this one.
        /// </summary>
        private void ApplyAdvancedLayout()
        {
            if (WideLayout)
            {
                // Reclaim the left column's dead space: the band strip is much shorter than the
                // output column beside it, so the actions sit under the bands rather than adding a
                // full-width row below both. Re-parented rather than duplicated in XAML.
                AdvancedPanel.Children.Remove(ActionsPanel);
                BandsPanel.Children.Add(ActionsPanel);
                return;
            }

            // One star column; the fixed 300 epx output column would otherwise still reserve its
            // width and squeeze the bands past their 34 epx-per-slot floor.
            OutputColumn.Width = new GridLength(0);
            OutputColumn.MinWidth = 0;
            BandColumn.MinWidth = 0;

            Grid.SetColumn(OutputPanel, 0);
            Grid.SetRow(OutputPanel, 1);
            Grid.SetColumnSpan(OutputPanel, 2);
            OutputPanel.Margin = new Thickness(0, 14, 0, 0);
        }

        private void ApplyLeftFocusTargets()
        {
            if (LeftFocusTarget == null) return;

            PresetCombo.XYFocusLeft = LeftFocusTarget;
            EnabledSwitch.XYFocusLeft = LeftFocusTarget;
            AdvancedButton.XYFocusLeft = LeftFocusTarget;
            PreampSlider.XYFocusLeft = LeftFocusTarget;
            BalanceSlider.XYFocusLeft = LeftFocusTarget;
            NightModeSwitch.XYFocusLeft = LeftFocusTarget;
            MonoSwitch.XYFocusLeft = LeftFocusTarget;
            ResetButton.XYFocusLeft = LeftFocusTarget;
            VolumeSlider.XYFocusLeft = LeftFocusTarget;
            _bandSliders[0].XYFocusLeft = LeftFocusTarget;
        }

        // ── master volume ─────────────────────────────────────────────────────────────────────
        // See the XAML header on why this drives MediaPlayer.Volume rather than a DSP gain. The
        // suppress flag is the same shape PlayerViewModel.Volume uses and for the same reason:
        // writing Volume raises VolumeChanged synchronously, which would otherwise bounce back into
        // the setter and fight an in-flight drag.

        private void AttachVolume()
        {
            var player = (Application.Current as App)?.PlaybackEngine.NativePlayer;
            if (player == null) return;

            _player = player;
            _player.VolumeChanged += OnPlayerVolumeChanged;
            SyncVolumeFromPlayer();
        }

        private void DetachVolume()
        {
            if (_player != null) _player.VolumeChanged -= OnPlayerVolumeChanged;
            _player = null;
        }

        /// <summary>
        /// ⚠ MediaPlayer raises this off the UI thread, and the volume can move without us -
        /// SMTC and the system mixer both write it. Marshal before touching any control.
        /// </summary>
        private void OnPlayerVolumeChanged(Windows.Media.Playback.MediaPlayer sender, object args)
        {
            if (_applyingVolume) return;
            var _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, SyncVolumeFromPlayer);
        }

        private void SyncVolumeFromPlayer()
        {
            var player = _player;
            if (player == null) return;

            double percent = Math.Round(player.Volume * 100);
            if (Math.Abs(VolumeSlider.Value - percent) >= 0.5)
            {
                _applyingVolume = true;
                try
                {
                    VolumeSlider.Value = percent;
                }
                finally
                {
                    _applyingVolume = false;
                }
            }

            RefreshVolumeText(percent);
        }

        private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_applyingVolume) return;

            var player = _player;
            double percent = Math.Round(e.NewValue);
            RefreshVolumeText(percent);
            if (player == null) return;

            _applyingVolume = true;
            try
            {
                player.Volume = percent / 100d;
            }
            finally
            {
                _applyingVolume = false;
            }
        }

        private void RefreshVolumeText(double percent)
            => VolumeValueText.Text = ((int)percent).ToString(CultureInfo.InvariantCulture) + "%";

        // ── service → UI ──────────────────────────────────────────────────────────────────────

        private void LoadFromService()
        {
            var service = _service;
            if (service == null) return;

            var settings = service.Current;
            var gains = settings.ResolveGainsDb();

            _suppress = true;
            try
            {
                EnabledSwitch.IsOn = settings.Enabled;
                SelectPreset(settings.ActivePresetId);
                for (int b = 0; b < EqBand.Count; b++) _bandSliders[b].Value = gains[b];
                PreampSlider.Value = settings.PreampDb;
                NightModeSwitch.IsOn = settings.NightMode;
                MonoSwitch.IsOn = settings.Mono;
                BalanceSlider.Value = settings.Balance;
            }
            finally
            {
                _suppress = false;
            }

            UpdateReadouts(settings, gains);
        }

        private void SelectPreset(string presetId)
        {
            for (int i = 0; i < _presetOptions.Count; i++)
            {
                if (!string.Equals(_presetOptions[i].Id, presetId, StringComparison.Ordinal)) continue;
                PresetCombo.SelectedIndex = i;
                return;
            }

            PresetCombo.SelectedIndex = 0;
        }

        private void UpdateReadouts(EqSettings settings, float[] gains)
        {
            // Compact status. The point is that a glance answers "is anything happening, and what",
            // without opening Advanced.
            string presetName = EqPresets.DisplayName(settings.ActivePresetId);
            if (!settings.Enabled)
            {
                StatusText.Text = "Off. Fifteen bands, presets, preamp, night mode and mono/balance.";
            }
            else
            {
                var extras = new List<string>();
                if (settings.NightMode) extras.Add("night mode");
                if (settings.Mono) extras.Add("mono");
                if (settings.Balance != 0f) extras.Add("balance");
                if (settings.PreampDb != 0f)
                    extras.Add(settings.PreampDb.ToString("0.#", CultureInfo.InvariantCulture) + " dB preamp");

                StatusText.Text = extras.Count == 0
                    ? "On - " + presetName + "."
                    : "On - " + presetName + ", plus " + string.Join(", ", extras) + ".";
            }

            // Curve preview. 42 epx of drawable height inside the 46 epx host, +/-12 dB mapped onto
            // +/-19 epx around the centre line, floor of 2 so a flat curve still reads as a curve
            // rather than as an empty box.
            for (int b = 0; b < EqBand.Count; b++)
            {
                double magnitude = Math.Abs(gains[b]) / EqBand.MaxGainDb;
                double height = 2d + (magnitude * 30d);
                _previewBars[b].Height = height;
                _previewBars[b].Fill = (Brush)Application.Current.Resources[
                    settings.Enabled && gains[b] != 0f ? "TvAccentBrush" : "TvInkDimBrush"];
                _previewBars[b].Opacity = settings.Enabled ? 1d : 0.5d;
            }

            PreampValueText.Text = settings.PreampDb.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
            BalanceValueText.Text = DescribeBalance(settings.Balance);

            // Automatic headroom is not optional and it is not free - say what it costs, because
            // "I boosted the bass and everything got quieter" is otherwise a bug report.
            float headroom = EqHeadroom.LargestBoostDb(gains);
            HeadroomText.Text = headroom > 0f
                ? "Automatic headroom is holding the signal " +
                  headroom.ToString("0.#", CultureInfo.InvariantCulture) +
                  " dB down so the loudest band cannot clip. Boosting a band makes everything else quieter, not that band louder."
                : "No boost, so no automatic headroom is needed. Cutting bands leaves the rest untouched.";

            string? effectStatus = _service?.EffectStatus;
            EffectStatusText.Text = string.IsNullOrEmpty(effectStatus)
                ? "Nothing is playing, so there is no audio format to report on yet."
                : effectStatus!;
        }

        private static string DescribeBalance(float balance)
        {
            if (balance == 0f) return "Centre";
            int percent = (int)Math.Round(Math.Abs(balance) * 100d);
            return balance < 0f ? percent + "% left" : percent + "% right";
        }

        // ── UI → service ──────────────────────────────────────────────────────────────────────

        private void Commit(EqSettings settings)
        {
            var service = _service;
            if (service == null) return;

            service.Update(settings);

            // Update() raises Changed synchronously, and this control is subscribed, so the readouts
            // have already refreshed by the time we return. Nothing further to do here - and
            // deliberately no second LoadFromService() call, which would fight the slider the user
            // is currently holding.
        }

        private void EnabledSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            if (_suppress || _service == null) return;
            Commit(_service.Current.With(enabled: EnabledSwitch.IsOn));
        }

        private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress || _service == null) return;
            if (!(PresetCombo.SelectedItem is PresetOption option)) return;
            Commit(_service.Current.With(activePresetId: option.Id));
        }

        private void BandSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!(sender is Slider slider) || !(slider.Tag is int band)) return;

            // Announced value first, outside the suppress guard: a screen reader must describe the
            // slider correctly whether the change came from the user or from a preset being loaded.
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(
                slider,
                EqBand.Label(band) + " Hz band, " +
                e.NewValue.ToString("0", CultureInfo.InvariantCulture) + " decibels");

            if (_suppress || _service == null) return;

            // Editing a band is what "Custom" MEANS. Moving a slider while a built-in preset is
            // selected forks the built-in curve into the custom one rather than silently editing a
            // preset the user could later re-select and find changed.
            var current = _service.Current;
            var curve = current.ResolveGainsDb();
            curve[band] = (float)e.NewValue;

            Commit(current.With(activePresetId: EqPresets.CustomId, customGainsDb: curve));
        }

        private void PreampSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_suppress || _service == null) return;
            Commit(_service.Current.With(preampDb: (float)e.NewValue));
        }

        private void NightModeSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            if (_suppress || _service == null) return;
            Commit(_service.Current.With(nightMode: NightModeSwitch.IsOn));
        }

        private void MonoSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            if (_suppress || _service == null) return;
            Commit(_service.Current.With(mono: MonoSwitch.IsOn));
        }

        private void BalanceSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_suppress || _service == null) return;
            Commit(_service.Current.With(balance: (float)e.NewValue));
        }

        private void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            if (_service == null) return;

            // Resets the CURVE and the stages, not the on/off switch: someone who reaches for
            // "reset" while listening wants to hear flat, not silence the feature and have to find
            // the switch again.
            Commit(_service.Current.With(
                activePresetId: EqPresets.FlatId,
                customGainsDb: new float[EqBand.Count],
                preampDb: 0f,
                nightMode: false,
                mono: false,
                balance: 0f));

            ResetButton.Focus(FocusState.Programmatic);
        }

        private void AdvancedButton_Click(object sender, RoutedEventArgs e)
            => SetAdvanced(AdvancedPanel.Visibility != Visibility.Visible, focusFirst: true);

        /// <summary>
        /// Expands or collapses Advanced IN PLACE. ⚠ A panel swap owes its new panel an explicit
        /// focus call and must CHECK the return - making one panel visible and another collapsed
        /// does not move focus, it destroys it, and Focus() returns false rather than throwing
        /// (CLAUDE.md, twice).
        /// </summary>
        private void SetAdvanced(bool expanded, bool focusFirst)
        {
            AdvancedPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            AdvancedButton.Content = expanded ? "Hide advanced" : "Advanced";

            if (!focusFirst) return;

            if (expanded)
            {
                if (!_bandSliders[0].Focus(FocusState.Programmatic))
                    AdvancedButton.Focus(FocusState.Programmatic);
            }
            else if (!AdvancedButton.Focus(FocusState.Programmatic))
            {
                EnabledSwitch.Focus(FocusState.Programmatic);
            }
        }
    }
}
