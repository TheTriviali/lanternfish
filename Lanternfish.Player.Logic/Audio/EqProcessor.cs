using System;

namespace Lanternfish.Player.Logic.Audio
{
    /// <summary>
    /// The whole EQ signal path, deliberately in the PORTABLE assembly rather than in the WinRT
    /// effect project - the UWP projects have no test host, and "correctness here is audible" is
    /// only half true: the half that is checkable (magnitude response, bypass transparency, NaN
    /// containment, compressor behaviour) is only checkable if it lives somewhere xunit can reach.
    /// The effect project owns exactly the WinRT frame plumbing and nothing else.
    ///
    /// Threading contract, identical to <c>SampleBus</c>'s: <see cref="Process(float*, int)"/> runs
    /// on the media pipeline's audio thread and must not allocate, lock, or block. Every array is
    /// sized in <see cref="Configure"/>, which runs on the format-negotiation callback.
    ///
    /// Per-frame order (scaffolding §4.5): sanitise → preamp+headroom → 15 peaking bands →
    /// night-mode compressor → mono → balance.
    /// </summary>
    public sealed class EqProcessor
    {
        // ── Night mode ─────────────────────────────────────────────────────────────────────
        // Downward compression so loud passages stop poking out over a game's audio. These four
        // numbers are TASTE and are the ones to move first when Noah says it pumps or does nothing;
        // spec §16 leaves them open. No makeup gain on purpose: the point is "quieter peaks", and
        // makeup would hand the headroom straight back and re-create the clipping case.
        private const float NightThresholdDb = -24f;
        private const float NightRatio = 4f;
        private const float NightAttackSeconds = 0.010f;
        private const float NightReleaseSeconds = 0.300f;

        private const float MaxPlausibleSample = 8f;

        private int _sampleRate;
        private int _channelCount;

        private BiquadCoefficients[] _coefficients = Array.Empty<BiquadCoefficients>();
        private bool[] _bandActive = Array.Empty<bool>();
        private BiquadState[] _states = Array.Empty<BiquadState>();
        private float[] _frame = Array.Empty<float>();
        private readonly float[] _pendingGainsDb = new float[EqBand.Count];
        private int _activeBandCount;

        private float _preampGain = 1f;
        private bool _nightMode;
        private bool _mono;
        private float _balanceLeft = 1f;
        private float _balanceRight = 1f;

        private float _envelope;
        private float _attackCoefficient;
        private float _releaseCoefficient;

        private bool _passthrough = true;
        private bool _rejectedInvalidSample;
        private bool _resetPoisonedState;

        public bool IsConfigured => _channelCount > 0 && _sampleRate > 0;

        public int SampleRate => _sampleRate;

        public int ChannelCount => _channelCount;

        /// <summary>
        /// True when <see cref="Process(float*, int)"/> is a no-op, i.e. the caller's raw
        /// input→output copy is the entire effect. This is what makes bypass (and a Flat curve with
        /// no preamp/night/mono/balance) genuinely bit-transparent instead of "identity to within
        /// fifteen biquads of float rounding" - spec §15.6's acceptance criterion.
        /// </summary>
        public bool IsPassthrough => _passthrough;

        /// <summary>Diagnostic, read-and-clear. Mirrors SampleBus.ReportError's role.</summary>
        public bool TakeRejectedInvalidSample()
        {
            bool value = _rejectedInvalidSample;
            _rejectedInvalidSample = false;
            return value;
        }

        public bool TakeResetPoisonedState()
        {
            bool value = _resetPoisonedState;
            _resetPoisonedState = false;
            return value;
        }

        /// <summary>
        /// Allocates for a negotiated format. Call from SetEncodingProperties only - never from the
        /// render callback. Passing an unusable format leaves the processor unconfigured, which
        /// forces permanent passthrough (spec §10.2's "unsupported layouts bypass safely").
        /// </summary>
        public void Configure(int sampleRate, int channelCount)
        {
            if (sampleRate <= 0 || channelCount <= 0 || channelCount > 8)
            {
                _sampleRate = 0;
                _channelCount = 0;
                _passthrough = true;
                return;
            }

            _sampleRate = sampleRate;
            _channelCount = channelCount;

            if (_coefficients.Length != EqBand.Count)
            {
                _coefficients = new BiquadCoefficients[EqBand.Count];
                _bandActive = new bool[EqBand.Count];
            }

            int stateCount = channelCount * EqBand.Count;
            if (_states.Length != stateCount) _states = new BiquadState[stateCount];
            if (_frame.Length != channelCount) _frame = new float[channelCount];

            _attackCoefficient = TimeConstant(NightAttackSeconds, sampleRate);
            _releaseCoefficient = TimeConstant(NightReleaseSeconds, sampleRate);

            Reset();

            // Coefficients were computed against the previous rate; recompute for this one.
            RecomputeCoefficients();
        }

        /// <summary>
        /// Installs a parameter set. Allocation-free, so it is safe to call from the render callback
        /// when the version stamp changes - which is the point: recomputing 15 sets of coefficients
        /// once per user change costs nothing, and it avoids the torn-state window a lock-free
        /// coefficient double-buffer has.
        /// </summary>
        public void ApplyParameters(
            float[] gainsDb,
            float preampGain,
            bool nightMode,
            bool mono,
            float balanceLeft,
            float balanceRight)
        {
            _preampGain = IsFinite(preampGain) && preampGain > 0f ? preampGain : 1f;
            _nightMode = nightMode;
            _mono = mono && _channelCount > 1;
            _balanceLeft = IsFinite(balanceLeft) ? Clamp01(balanceLeft) : 1f;
            _balanceRight = IsFinite(balanceRight) ? Clamp01(balanceRight) : 1f;

            // Stored unconditionally, even while unconfigured: Configure() may not have run yet
            // (the app can publish settings before a format is negotiated), and it replays these.
            for (int b = 0; b < EqBand.Count; b++)
            {
                _pendingGainsDb[b] = gainsDb != null && b < gainsDb.Length ? EqBand.ClampGainDb(gainsDb[b]) : 0f;
            }

            RecomputeCoefficients();
        }

        private void RecomputeCoefficients()
        {
            if (!IsConfigured || _coefficients.Length != EqBand.Count)
            {
                _activeBandCount = 0;
                _passthrough = true;
                return;
            }

            _activeBandCount = 0;
            for (int b = 0; b < EqBand.Count; b++)
            {
                var c = BiquadCoefficients.Peaking(
                    _sampleRate, EqBand.CenterHz[b], _pendingGainsDb[b], EqBand.DefaultQ);
                _coefficients[b] = c;

                // Peaking() already returns Identity for a 0 dB band and for any band above this
                // rate's usable range, so "not identity" is exactly "this band does something".
                // Skipping the inactive ones is both the CPU win at 8ch/192 kHz and the reason a
                // Flat curve is bit-transparent rather than identity-within-rounding.
                //
                // A band that just went flat drops out of the chain still holding a tail. That tail
                // is at most a few milliseconds and is not re-injected anywhere, so it dies with
                // the coefficient change rather than clicking - Sanitize() zeroes the residue on
                // the next buffer.
                bool active = !c.IsIdentity();
                _bandActive[b] = active;
                if (active) _activeBandCount++;
            }

            _passthrough =
                _activeBandCount == 0 &&
                _preampGain == 1f &&
                !_nightMode &&
                !_mono &&
                _balanceLeft == 1f &&
                _balanceRight == 1f;
        }

        /// <summary>Clears every filter tail and the compressor envelope. Use on seek/flush.</summary>
        public void Reset()
        {
            for (int i = 0; i < _states.Length; i++) _states[i].Reset();
            _envelope = 0f;
        }

        /// <summary>
        /// Managed-array entry point. Exists for the test suite; the audio thread uses the pointer
        /// overload so nothing has to be copied out of the WinRT frame buffer first.
        /// </summary>
        public unsafe void Process(float[] interleaved, int frames)
        {
            if (interleaved == null) return;
            fixed (float* p = interleaved) Process(p, frames);
        }

        /// <summary>
        /// In-place, on the audio thread. <paramref name="interleaved"/> must hold at least
        /// <c>frames * ChannelCount</c> floats.
        /// </summary>
        public unsafe void Process(float* interleaved, int frames)
        {
            if (_passthrough || !IsConfigured || frames <= 0 || interleaved == null) return;

            int channels = _channelCount;
            var frame = _frame;

            for (int i = 0; i < frames; i++)
            {
                int baseIndex = i * channels;

                // 1. Sanitise, 2. preamp + automatic headroom, 3. the band cascade.
                //
                // The sanitise step is the same rule SampleBus.WriteMixdown applies and for the
                // same reason: one non-finite sample entering a stateful biquad makes that biquad
                // output NaN for the rest of the process, which here would mean SILENCE (or worse)
                // rather than a black visualizer. Padding bytes past AudioBuffer.Length are the
                // known source; a decoder glitch is the unknown one.
                for (int c = 0; c < channels; c++)
                {
                    float s = interleaved[baseIndex + c];
                    if (float.IsNaN(s) || float.IsInfinity(s) || s < -MaxPlausibleSample || s > MaxPlausibleSample)
                    {
                        s = 0f;
                        _rejectedInvalidSample = true;
                    }

                    s *= _preampGain;

                    int stateBase = c * EqBand.Count;
                    for (int b = 0; b < EqBand.Count; b++)
                    {
                        if (!_bandActive[b]) continue;
                        s = _states[stateBase + b].Process(_coefficients[b], s);
                    }

                    frame[c] = s;
                }

                // 4. Night mode: one envelope across all channels, so the image doesn't wander
                //    when the compressor engages on one side only.
                if (_nightMode)
                {
                    float peak = 0f;
                    for (int c = 0; c < channels; c++)
                    {
                        float a = frame[c];
                        if (a < 0f) a = -a;
                        if (a > peak) peak = a;
                    }

                    float coefficient = peak > _envelope ? _attackCoefficient : _releaseCoefficient;
                    _envelope = (coefficient * (_envelope - peak)) + peak;

                    float gain = CompressorGain(_envelope);
                    if (gain != 1f)
                    {
                        for (int c = 0; c < channels; c++) frame[c] *= gain;
                    }
                }

                // 5. Mono. Full average across every channel, including surrounds - the simple
                //    reading of "mono", and an accessibility control rather than a downmix matrix.
                //    ⚠ Open question in docs/eq-scaffolding.md §8 ("Mono semantics"); if Noah wants
                //    5.1 to fold the way a real downmix does, that is a matrix here, not a tweak.
                if (_mono)
                {
                    float sum = 0f;
                    for (int c = 0; c < channels; c++) sum += frame[c];
                    float average = sum / channels;
                    for (int c = 0; c < channels; c++) frame[c] = average;
                }

                // 6. Balance. Front/side pairs only; centre and LFE are left alone, because
                //    trimming the centre channel would move dialogue-like content instead of the
                //    stereo image.
                if (_balanceLeft != 1f || _balanceRight != 1f)
                {
                    for (int c = 0; c < channels; c++)
                    {
                        float g = BalanceGainForChannel(c, channels);
                        if (g != 1f) frame[c] *= g;
                    }
                }

                for (int c = 0; c < channels; c++) interleaved[baseIndex + c] = frame[c];
            }

            // Once per buffer, not per sample: clear subnormal tails and any state a bad sample
            // poisoned before the guard above caught it (a coefficient set can still go non-finite
            // if a future caller hands us a rate this class did not compute against).
            for (int i = 0; i < _states.Length; i++)
            {
                if (_states[i].Sanitize()) _resetPoisonedState = true;
            }

            if (!IsFinite(_envelope)) _envelope = 0f;
        }

        private float CompressorGain(float envelope)
        {
            if (envelope <= 0f || !IsFinite(envelope)) return 1f;

            float levelDb = 20f * (float)Math.Log10(envelope);
            if (levelDb <= NightThresholdDb) return 1f;

            float outputDb = NightThresholdDb + ((levelDb - NightThresholdDb) / NightRatio);
            return (float)Math.Pow(10d, (outputDb - levelDb) / 20d);
        }

        private float BalanceGainForChannel(int channel, int channels)
        {
            if (channels < 2) return 1f;

            // WAVE/WinRT channel order: 0 FL, 1 FR, 2 C, 3 LFE, 4 SL/BL, 5 SR/BR, 6 SL, 7 SR.
            switch (channel)
            {
                case 0:
                case 4:
                case 6:
                    return _balanceLeft;
                case 1:
                case 5:
                case 7:
                    return _balanceRight;
                default:
                    return 1f;
            }
        }

        private static float TimeConstant(float seconds, int sampleRate)
        {
            if (seconds <= 0f || sampleRate <= 0) return 0f;
            return (float)Math.Exp(-1d / (seconds * sampleRate));
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
