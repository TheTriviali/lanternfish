// The second custom effect in this component, and the first one that WRITES.
//
// AudioTapEffect is a pass-through (UseInputFrameForOutput => true): the pipeline reuses the input
// frame and the effect only reads it. This one owns its output frame, which is the single change
// that turns the visualizer's existing plumbing into an equalizer, a preamp, a night mode, and a
// mono/balance control at once (ROADMAP A8).
//
// ⚠ TWO custom effects in one MediaPlayer chain is NEW here. The tap alone is hardware-proven; the
// pair is not. PlaybackEngine.ApplyAudioEffects installs them in a deterministic order - EQ first,
// tap second - so the visualizer analyses POST-EQ audio and the bars show what you actually hear
// (design/player-vnext-spec.md §10.1).
//
// Everything that could be tested headlessly deliberately is NOT in this file: the filters, the
// compressor, the mixdown and the numeric guards all live in Lanternfish.Player.Logic's EqProcessor,
// which xunit can reach. What is left here is WinRT frame plumbing.
using System;
using System.Collections.Generic;
using Windows.Foundation.Collections;
using Windows.Media;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using Lanternfish.Player.Logic.Audio;

namespace TrivialiVisualizerEffect
{
    public sealed class EqualizerAudioEffect : IBasicAudioEffect
    {
        private readonly EqProcessor _processor = new EqProcessor();
        private readonly float[] _gainsDb = new float[EqState.BandCount];
        private readonly long _ownerId = EqState.NextOwnerId();

        private int _channelCount;
        private int _sampleRate;
        private int _lastVersion = -1;
        private bool _enabled;
        private bool _formatSupported;

        // ⚠ Precomputed in SetEncodingProperties, NOT built where they are used. PublishStatus runs
        // from ProcessFrame whenever the parameter version moves, and string interpolation there
        // would be a managed allocation on the media pipeline's audio thread - the one thing this
        // whole design exists to avoid. Negotiation is the right place to pay for a string.
        private string _activeMessage = NoFormatMessage;
        private string _unsupportedMessage = NoFormatMessage;

        private const string NoFormatMessage = "Equalizer bypassed: no audio format negotiated.";
        private const string OffMessage = "Equalizer off.";
        private const string NeutralMessage = "Equalizer on, but the current settings change nothing.";

        /// <summary>
        /// FALSE - unlike the tap. This is the whole difference between the two effects: the
        /// pipeline hands us a separate output frame and we are responsible for filling it.
        /// </summary>
        public bool UseInputFrameForOutput => false;

        /// <summary>
        /// Byte-for-byte the same generosity as AudioTapEffect's list, and for the same reason: this
        /// is a hard filter, not a preference, and because PlaybackEngine adds the effect with
        /// effectOptional=true a missing entry means "EQ silently never activates" with no error
        /// anywhere. It must be at LEAST as wide as the tap's, or a format could reach the tap and
        /// skip the EQ, which would make the visualizer show pre-EQ audio on some files and post-EQ
        /// audio on others.
        /// </summary>
        public IReadOnlyList<AudioEncodingProperties> SupportedEncodingProperties
        {
            get
            {
                var supported = new List<AudioEncodingProperties>();
                foreach (var rate in new[] { 22050u, 32000u, 44100u, 48000u, 88200u, 96000u, 176400u, 192000u })
                {
                    foreach (var channels in new[] { 1u, 2u, 6u, 8u })
                    {
                        var p = AudioEncodingProperties.CreatePcm(rate, channels, 32);
                        p.Subtype = MediaEncodingSubtypes.Float;
                        supported.Add(p);
                    }
                }

                return supported;
            }
        }

        public void SetEncodingProperties(AudioEncodingProperties encodingProperties)
        {
            _sampleRate = (int)encodingProperties.SampleRate;
            _channelCount = (int)encodingProperties.ChannelCount;

            // Allocation happens HERE, on the negotiation callback, never in ProcessFrame.
            _processor.Configure(_sampleRate, _channelCount);
            _formatSupported = _processor.IsConfigured;

            _activeMessage = $"Equalizer active at {_sampleRate} Hz / {_channelCount} channels.";
            _unsupportedMessage = _sampleRate > 0
                ? $"Equalizer bypassed: {_sampleRate} Hz / {_channelCount} channels is not a supported layout."
                : NoFormatMessage;

            // Force a parameter refresh on the next frame: Configure() resets coefficients to the
            // new rate, so the version we last saw no longer describes what the processor holds.
            _lastVersion = -1;

            // NOTE: this effect must NOT call SampleBus.PublishFormat - the tap owns that, and a
            // second publisher would fight it over the same owner slot.
            PublishStatus();
        }

        public void SetProperties(IPropertySet configuration)
        {
            // Deliberately empty. EqState is the parameter transport - see its header for why a
            // property set cannot be one here.
        }

        public unsafe void ProcessFrame(ProcessAudioFrameContext context)
        {
            // Same swallow-everything contract as AudioTapEffect: an exception crossing back out
            // through the COM boundary does not drop a frame, it can permanently disable the effect
            // for the rest of the MediaPlayer's life. Here that would mean silence rather than a
            // dead visualizer, so it matters more.
            try
            {
                RefreshParameters();

                AudioFrame input = context.InputFrame;
                AudioFrame output = context.OutputFrame;

                using (AudioBuffer inputBuffer = input.LockBuffer(AudioBufferAccessMode.Read))
                using (Windows.Foundation.IMemoryBufferReference inputReference = inputBuffer.CreateReference())
                using (AudioBuffer outputBuffer = output.LockBuffer(AudioBufferAccessMode.Write))
                using (Windows.Foundation.IMemoryBufferReference outputReference = outputBuffer.CreateReference())
                {
                    ((IMemoryBufferByteAccess)inputReference).GetBuffer(out byte* inputData, out uint inputCapacity);
                    ((IMemoryBufferByteAccess)outputReference).GetBuffer(out byte* outputData, out uint outputCapacity);

                    // GetBuffer returns allocation CAPACITY; valid audio ends at AudioBuffer.Length.
                    // Copying to capacity would drag padding/stale bytes into the output frame, and
                    // those decode as arbitrary float bit patterns - the exact mechanism behind the
                    // D5 "visualizer reacts briefly then goes black" bug, except downstream of an
                    // EQ it would be audible.
                    uint validBytes = inputBuffer.Length;
                    if (validBytes > inputCapacity) validBytes = inputCapacity;
                    if (validBytes > outputCapacity) validBytes = outputCapacity;

                    // The copy IS the bypass path, and it is why bypass is bit-transparent
                    // (spec §15.6): no gain stage runs, not even a multiply by 1.0f.
                    Buffer.MemoryCopy(inputData, outputData, outputCapacity, validBytes);
                    outputBuffer.Length = validBytes;

                    if (!_enabled || !_formatSupported || _processor.IsPassthrough) return;

                    int floatCount = (int)(validBytes / sizeof(float));
                    int frames = _channelCount > 0 ? floatCount / _channelCount : 0;
                    if (frames <= 0) return;

                    _processor.Process((float*)outputData, frames);

                    if (_processor.TakeRejectedInvalidSample())
                        EqState.ReportError("Equalizer rejected invalid PCM samples.");
                    if (_processor.TakeResetPoisonedState())
                        EqState.ReportError("Equalizer reset a poisoned filter state.");
                }
            }
            catch (Exception ex)
            {
                EqState.ReportError(ex.Message);
            }
        }

        /// <summary>
        /// One volatile read per frame in the common case. Coefficients are recomputed only when the
        /// version stamp actually moves - once per user change, not once per sample and not once per
        /// frame - and the recompute is allocation-free, which is what makes it legal here.
        /// </summary>
        private void RefreshParameters()
        {
            int version = EqState.Version;
            if (version == _lastVersion) return;

            if (!EqState.TrySnapshot(
                    _gainsDb,
                    out float preampGain,
                    out bool enabled,
                    out bool nightMode,
                    out bool mono,
                    out float balanceLeft,
                    out float balanceRight,
                    out int observedVersion))
            {
                // Torn read twice running. Keep the parameters we already have and try next frame;
                // _lastVersion stays put so we do not mark stale state as current.
                return;
            }

            _enabled = enabled;
            _lastVersion = observedVersion;

            if (enabled)
            {
                _processor.ApplyParameters(_gainsDb, preampGain, nightMode, mono, balanceLeft, balanceRight);
            }
            else
            {
                // Neutral rather than "leave the last curve loaded": IsPassthrough must become true
                // so the copy above is the entire effect.
                for (int i = 0; i < _gainsDb.Length; i++) _gainsDb[i] = 0f;
                _processor.ApplyParameters(_gainsDb, 1f, false, false, 1f, 1f);
                _processor.Reset();
            }

            PublishStatus();
        }

        private void PublishStatus()
        {
            // Allocation-free by construction - every branch returns a cached or constant string.
            string message;
            bool processing;

            if (!_formatSupported)
            {
                processing = false;
                message = _unsupportedMessage;
            }
            else if (!_enabled)
            {
                processing = false;
                message = OffMessage;
            }
            else if (_processor.IsPassthrough)
            {
                processing = false;
                message = NeutralMessage;
            }
            else
            {
                processing = true;
                message = _activeMessage;
            }

            EqState.PublishStatus(_ownerId, _formatSupported ? _sampleRate : 0, _channelCount, processing, message);
        }

        public void DiscardQueuedFrames()
        {
            // Seek/flush. Filter state describes audio that is no longer adjacent to what comes
            // next, so carrying the tail across the discontinuity is an audible click.
            _processor.Reset();
        }

        public void Close(MediaEffectClosedReason reason)
        {
            _processor.Reset();
            EqState.ClearStatus(_ownerId);
        }
    }
}
