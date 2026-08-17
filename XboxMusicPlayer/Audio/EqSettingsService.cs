using System;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Core;
using Lanternfish.Player.Logic.Audio;
using TrivialiVisualizerEffect;

namespace Lanternfish.Audio
{
    /// <summary>
    /// App-lifetime owner of the equalizer's settings. One instance, constructed as a field
    /// initializer on <see cref="App"/> beside PlaybackEngine/ArtCache, because the audio thread's
    /// parameters must be correct from the moment the first track opens - not from the moment some
    /// page happens to be navigated to.
    ///
    /// ⚠ This is a NEW pattern for this codebase and it is deliberate: nothing else here has a
    /// <c>Current</c> + <c>Changed</c> pair. VisualizerSelectionService is session-scoped and built
    /// lazily; that shape does not fit, because EQ has to be live before any UI exists. Every
    /// subscriber to <see cref="Changed"/> MUST unsubscribe - view-model implements IDisposable, the
    /// page wires <c>Unloaded</c>. That is the 4 GB lesson in CLAUDE.md, and this singleton is
    /// exactly the kind that caused it.
    ///
    /// Policy lives here and nowhere else. By the time values reach <see cref="EqState"/> they are
    /// linear gains with automatic headroom already folded in, so the audio thread does no dB
    /// arithmetic and makes no decisions.
    /// </summary>
    internal sealed class EqSettingsService
    {
        private readonly object _gate = new object();
        private bool _loaded;

        public EqSettingsService()
        {
            // Publish the bypassed default immediately. Without this, an effect instance that
            // negotiates before LoadAsync completes would see version 0 and whatever the statics
            // were initialised to - which happens to be correct, but only by accident.
            PublishToAudioThread(Current);
        }

        /// <summary>The settings in force. Never null; starts at the bypassed default.</summary>
        public EqSettings Current { get; private set; } = EqSettings.CreateDefault();

        /// <summary>
        /// Raised on whichever thread called <see cref="UpdateAsync"/> - in practice always the UI
        /// thread, since every caller is a user action.
        /// </summary>
        public event EventHandler? Changed;

        /// <summary>
        /// Reads the persisted document once. Safe to call more than once; the second call is a
        /// no-op rather than a re-read that could stomp an edit made while the first was in flight.
        /// </summary>
        public async Task LoadAsync()
        {
            lock (_gate)
            {
                if (_loaded) return;
                _loaded = true;
            }

            var loaded = await EqSettingsStore.LoadAsync();
            Current = loaded;
            PublishToAudioThread(loaded);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Applies a new settings document: normalize, push to the audio thread immediately so the
        /// change is audible on the next buffer, notify, and schedule a coalesced write.
        ///
        /// ⚠ The write is DEBOUNCED and that is not an optimisation. A held D-pad on a band slider
        /// autorepeats far faster than a LocalFolder write completes, so a save-per-change would
        /// stack dozens of overlapping <c>CreateFileAsync(ReplaceExisting)</c> calls against one
        /// file during a single gesture - CLAUDE.md's "test held buttons, not just presses" rule,
        /// applied to storage instead of to seeking. The audible half is never debounced.
        /// </summary>
        public void Update(EqSettings settings)
        {
            var normalized = EqSettings.Normalize(settings);
            Current = normalized;
            PublishToAudioThread(normalized);
            Changed?.Invoke(this, EventArgs.Empty);
            ScheduleSave();
        }

        private int _saveGeneration;
        private const int SaveDebounceMilliseconds = 500;

        private void ScheduleSave()
        {
            int generation = Interlocked.Increment(ref _saveGeneration);
            _ = SaveAfterQuietPeriodAsync(generation);
        }

        private async Task SaveAfterQuietPeriodAsync(int generation)
        {
            try
            {
                await Task.Delay(SaveDebounceMilliseconds).ConfigureAwait(false);

                // A newer change arrived while we waited; it owns the write.
                if (Volatile.Read(ref _saveGeneration) != generation) return;
                await WriteCurrentAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // This is a fire-and-forget continuation, so an escaping exception has nowhere to
                // go - CLAUDE.md's async-void/fire-and-forget rule. Swallow with a coded line.
                System.Diagnostics.Debug.WriteLine(
                    "(" + ErrorCodes.EqSettingsSaveFailed + ") " + ex.Message);
            }
        }

        /// <summary>
        /// Writes any change the debounce has not flushed yet. Called from App's suspend handler:
        /// a console suspending inside the 500 ms window would otherwise lose the last edit, and
        /// "the slider I just moved was back where it started" is exactly the bug users report as
        /// "it doesn't save".
        /// </summary>
        public Task FlushPendingSaveAsync() => WriteCurrentAsync();

        private async Task WriteCurrentAsync()
        {
            if (!await EqSettingsStore.SaveAsync(Current).ConfigureAwait(false))
            {
                System.Diagnostics.Debug.WriteLine(
                    "(" + ErrorCodes.EqSettingsSaveFailed + ") Equalizer settings could not be saved.");
            }
        }

        /// <summary>
        /// What the effect is actually doing right now, straight from the audio thread's own status
        /// publication - "Equalizer active at 48000 Hz / 2 channels", or the reason it is bypassing.
        /// Spec §10.2's "report why" half. Null before any track has negotiated a format.
        /// </summary>
        public string? EffectStatus => EqState.StatusMessage;

        /// <summary>
        /// True when the effect is live AND filtering. Distinct from <c>Current.Enabled</c>, which is
        /// only what the user asked for: an unsupported layout, or a Flat curve with nothing else
        /// switched on, both leave this false while Enabled stays true.
        /// </summary>
        public bool IsProcessing => EqState.IsProcessing;

        private static void PublishToAudioThread(EqSettings settings)
        {
            var gains = settings.ResolveGainsDb();

            // Automatic headroom is computed HERE, once per change, on the UI thread - spec §10.2.
            // The audio thread receives a linear multiplier and never learns what a decibel is.
            float preampGain = EqHeadroom.DbToLinear(
                EqHeadroom.ComputeEffectivePreampDb(gains, settings.PreampDb));

            EqHeadroom.ComputeBalanceGains(settings.Balance, out float left, out float right);

            // When bypassed, publish a genuinely neutral set as well as enabled=false. Belt and
            // braces: the effect refuses to filter on the flag alone, but a neutral payload means a
            // future reader that forgets the flag still cannot colour the signal.
            if (!settings.Enabled)
            {
                EqState.Publish(new float[EqBand.Count], 1f, false, false, false, 1f, 1f);
                return;
            }

            EqState.Publish(gains, preampGain, true, settings.NightMode, settings.Mono, left, right);
        }
    }
}
