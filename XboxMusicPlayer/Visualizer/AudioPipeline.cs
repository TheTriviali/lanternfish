using System;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// The scene audio pipeline: mono samples in, 64 log-spaced bands plus the aggregate,
    /// shelf and loudness signals of <see cref="SceneConstants"/> out.
    ///
    /// ---------------------------------------------------------------------------------
    /// PORTED FROM VisualizerHarness/AudioPipeline.cs (2026-08-09)
    /// ---------------------------------------------------------------------------------
    /// This is the app-side half of the port that paid down the seven-way harness-vs-app
    /// divergence recorded in docs/visualizer-harness-log.md. Every DSP constant and every
    /// stage is byte-identical to the harness's, in the same order, because contract §4
    /// requires it: the 74 scenes were tuned against this exact chain, and a scene that reads
    /// a differently-shaped spectrum reads WRONG rather than merely different.
    ///
    /// Four things had to change, and only these four. All are about how samples ARRIVE, not
    /// about what happens to them:
    ///
    /// 1. NO WASAPI, NO NAUDIO. The harness captures loopback on its own audio thread and
    ///    K-weights the sample inside that callback. Here samples come from the app's own
    ///    output tap (TrivialiVisualizerEffect's SampleBus) and are handed in by the render
    ///    loop via <see cref="PushSamples"/>. K-weighting therefore happens in PushSamples
    ///    instead - same position in the chain (before the ring, before the FFT), different
    ///    thread. ⚠ The samples must arrive CONTIGUOUS and IN ORDER: LoudnessMeter is a pair
    ///    of biquads with state, and BS.1770's windows are defined over the continuous signal,
    ///    so feeding it the overlapping windows SpectrumSource reads would be meaningless.
    ///    That is why ScenePresenter drains SampleBus by cursor rather than calling FillLatest.
    ///
    /// 2. NO LOCK. In the harness the ring is written by the audio thread and read by the
    ///    render thread. Here PushSamples and Update are both called from the UI thread by
    ///    ScenePresenter, in that order, every frame. Single-threaded by construction.
    ///
    /// 3. NAudio's FFT is replaced by this project's FftProcessor - and ⚠ THEY SCALE
    ///    DIFFERENTLY. Measured, not assumed: NAudio's forward transform divides by N, while
    ///    FftProcessor multiplies by 2/N, so raw app magnitudes are exactly 2x the harness's,
    ///    i.e. +6.02 dB into a -60 dB floor mapping - about a 10% lift on every band, on every
    ///    scene. <see cref="FftMagnitudeScale"/> cancels it. This was an EIGHTH divergence the
    ///    original seven-item table never listed, and it would have been invisible: every scene
    ///    would simply have looked slightly hotter here than where it was tuned.
    ///
    /// 4. Silence is EXPLICIT. Loopback capture always delivers samples, so the harness decays
    ///    to zero on its own when the music stops. The app's tap stops delivering entirely on
    ///    pause, which would freeze every envelope at its last value; ScenePresenter pushes real
    ///    zeros through <see cref="PushSilence"/> once starved, so pausing looks like silence
    ///    rather than like a crash.
    ///
    /// ⚠ When changing either copy, change both.
    ///
    /// This does NOT replace <see cref="SpectrumSource"/>, which still drives the XAML spectrum
    /// bars and the Home/Browse ambient bed. That path wants a cheap 32-band envelope and has
    /// its own tuning; this one exists to feed the GPU scenes exactly what they were built for.
    /// </summary>
    public sealed class AudioPipeline
    {
        private const int WindowSize = 2048;
        private const int BandCount = 64;           // contract §3: 64 bands
        private const float MinFrequencyHz = 40f;

        /// <summary>
        /// Was 16000. Lowered 2026-08-09 after Noah watched debug-spectrum against YouTube: the
        /// rightmost ~5 bars never moved. They shouldn't - at 40Hz..16kHz over 64 log bands, band
        /// b sits at 40 * 400^(b/64), so those bars cover ~10-16kHz, which is precisely where
        /// YouTube's AAC/Opus lowpass removes the content. Spending 8% of the display on a range
        /// most streamed audio does not contain is a waste of the axis every scene maps onto.
        ///
        /// Bands are RESPANNED rather than dropped: still 64 bands, now covering 40Hz..8kHz, so
        /// every bar carries signal and the mid-range gets finer resolution instead. 8kHz drops
        /// the genuinely dead region and nothing else - 5.2kHz would have been inside
        /// hi-hat/cymbal presence, and a visualizer that cannot see a cymbal loses a percussive
        /// cue worth having. If it should go lower, this constant is the only thing to change.
        /// </summary>
        private const float MaxFrequencyHz = 8000f;
        private const float FloorDb = -60f;

        /// <summary>
        /// Cancels FftProcessor's 2/N output scaling down to the 1/N the harness's NAudio FFT
        /// applied, so identical audio produces identical dB here and there. See divergence 3 in
        /// the class header - this is not a fudge factor, it is a measured unit conversion.
        /// </summary>
        private const float FftMagnitudeScale = 0.5f;

        // ---- Program-dependent attack --------------------------------------------------------
        // Noah asked for "smooth a little more", then for the attack to be increased. Those only
        // conflict if attack is one fixed number - which it was, so a kick drum and a bit of
        // cymbal shimmer rose at exactly the same rate, and any setting had to be a compromise
        // between punch and jitter.
        //
        // Attack now scales with the SIZE of the jump. A small rise is mostly noise or a gentle
        // swell and gets smoothed; a large rise is a real transient and gets through faster than
        // the original fixed 0.55 ever allowed. Result: hits punch harder than before AND
        // background shimmer is calmer than before, which is what both requests actually wanted.

        /// <summary>Attack for a jump at or below the knee - gentler than the old fixed value.</summary>
        private const float AttackAlphaMin = 0.30f;

        /// <summary>Attack for a full-scale transient - snappier than the original 0.55.</summary>
        private const float AttackAlphaMax = 0.78f;

        /// <summary>
        /// Rise size (in normalized band units) that counts as a full transient. Below this the
        /// attack rate ramps between the two values above. 0.25 is roughly "a quarter of full
        /// scale in one 60Hz step", which a drum hit clears easily and a sustained pad does not.
        /// </summary>
        private const float TransientKnee = 0.25f;

        /// <summary>
        /// Release. Lowered slightly 0.10 -> 0.085 so values sink a touch more gently, which
        /// lengthens trails and reads as calmer without making the response feel late.
        /// </summary>
        private const float DecayAlpha = 0.085f;

        /// <summary>
        /// Spectral tilt in dB applied across the band range, low to high, before the floor
        /// mapping. Noah 2026-08-09: "low end is more prominent than mid and the highs even less".
        ///
        /// That is a real property of music, not a bug in the analysis - acoustic spectra fall off
        /// roughly 3-6 dB per octave, so a flat analyzer always shows a downward ramp. This is
        /// deliberately a FIXED EQ CURVE rather than more adaptive gain: a fixed tilt cannot add
        /// twitchiness (it is the same correction every frame regardless of content), whereas
        /// raising NormalizeStrength would. Bands are log-spaced, so a boost linear in band index
        /// is a constant dB-per-octave slope.
        ///
        /// 18 -> 8.4 dB when K-weighting was added ahead of the FFT (see LoudnessMeter). That
        /// contributes +9.6 dB of slope across this same 40Hz..8kHz span, so the TOTAL is
        /// unchanged at ~18 dB - which matters, because Noah validated that total by ear. What
        /// remains here is honestly labelled PINK-NOISE COMPENSATION, not perceptual weighting.
        /// </summary>
        private const float TiltDb = 8.4f;

        /// <summary>The app's render tick. Ballistics run at exactly this rate; see class header.</summary>
        private const double BallisticsHz = 60.0;
        private const double BallisticsStep = 1.0 / BallisticsHz;

        /// <summary>
        /// Bounds catch-up after a stall (GC pause, page transition) so a large delta can't fire
        /// hundreds of steps in one frame. 4 steps = 66ms of envelope; beyond that the remainder
        /// is dropped rather than spiralling.
        /// </summary>
        private const int MaxCatchUpSteps = 4;

        private readonly FftProcessor _fft = new FftProcessor(WindowSize);

        // Ring of recent K-weighted mono samples. Single-threaded - see divergence 2. Sized well
        // above WindowSize so a late Update() still finds a full window intact.
        private readonly float[] _ring = new float[WindowSize * 4];
        private int _ringWrite;
        private long _ringTotalWritten;

        private readonly float[] _magnitudes = new float[WindowSize / 2];
        private readonly float[] _scratch = new float[WindowSize];
        private readonly int[] _bandEdges = new int[BandCount + 1];
        private readonly float[] _targets = new float[BandCount];
        private readonly float[] _bands = new float[BandCount];

        // ---- Output smoothing stage ----------------------------------------------------------
        // Chosen by Noah 2026-08-09 by watching debug-smoothing-lab and picking, rather than by
        // guessing at another constant: "maybe we can do a mean of 2 and 7... im sure diversity
        // of data could help a bit if so blend 1 and 4".
        //
        // Lane 2 was EMA rate 6, lane 7 was a 2.2/sec slew limit. Averaging them is a genuinely
        // good combination and not just a compromise: the EMA is a curve with no bound on its
        // rate (it moves fastest exactly when a transient arrives), while the slew limiter has a
        // hard rate bound but a mechanical straight-line shape. Their mean bounds the worst-case
        // jump the way the limiter does, while keeping the natural ease-out of the EMA.
        //
        // ⚠ CRITICAL to reproduce what he actually judged: the lab's filters ran on `Bass`, which
        // is ALREADY post-ballistics. So this is a stage AFTER the ballistics, not a replacement
        // for them.
        private readonly float[] _outEma = new float[BandCount];
        private readonly float[] _outSlew = new float[BandCount];
        private readonly float[] _outSlow = new float[BandCount];
        private readonly float[] _output = new float[BandCount];

        /// <summary>Lane 2: EMA rate 6, expressed per 60Hz step.</summary>
        private const float OutEmaRate = 6f;

        /// <summary>Lane 7: slew limit in units per second.</summary>
        private const float OutSlewPerSecond = 2.2f;

        /// <summary>Lane 4: the slow EMA used for the diversity blend.</summary>
        private const float OutSlowRate = 1.5f;

        /// <summary>
        /// How much of the "diversity" blend (lane 1 RAW + lane 4 EMA-slow, meaned) to mix into
        /// the primary (lane 2 + lane 7) result. Noah's "if so" - offered conditionally, so it is
        /// deliberately a small default rather than an equal partner. At 0.25 the output is ~12%
        /// raw, enough to keep a hard transient from being completely swallowed without
        /// reintroducing jitter. Set to 0 for the pure 2+7 mean.
        /// </summary>
        private const float DiversityMix = 0.25f;

        // ---- Per-band adaptive normalization ------------------------------------------------
        // Music rolls off steeply with frequency: with a plain shared -60dB floor, bass bands sit
        // high and treble bands sit near zero on essentially all real material. Any scene that
        // maps band index onto a spatial axis (angle, x, radius) therefore renders one end of that
        // axis systematically dark - which is exactly the "right side bias / dark on the left"
        // Noah reported across every scene whose angular lookup had just been mirrored. Mirroring
        // only decided WHICH side was dark; the asymmetry itself is this.
        //
        // Fix: track a slowly-decaying per-band peak and normalize each band against its own
        // recent loudness, so a quiet treble band still swings 0..1 on its own terms.
        private readonly float[] _bandPeak = new float[BandCount];

        /// <summary>
        /// Floor under the per-band peak. Without it, silence drives every peak toward zero and
        /// the normalizer amplifies the noise floor into a full-scale light show during quiet
        /// passages. At this value a band must reach ~12% of full scale before it can read as 1.0.
        /// </summary>
        private const float MinBandPeak = 0.12f;

        /// <summary>Peak decay per 60Hz step. 0.9985 ^ 60 ~= 0.914/sec, i.e. a ~7.7s half-life -
        /// slow enough to span a phrase, fast enough to follow a genre change within a track.</summary>
        private const float PeakDecay = 0.9985f;

        /// <summary>
        /// How hard to whiten. 1.0 = full division by the band's own peak, which Noah immediately
        /// spotted as an over-correction: normalization ON was BRIGHTER and TWITCHIER than raw,
        /// because dividing by a small peak is a large multiplier that amplifies the band's noise
        /// along with its signal. Below 1 this becomes partial whitening: divide by peak^strength
        /// instead. Since peak is less than 1, peak^0.6 is LARGER than peak, so the multiplier is
        /// gentler. Quiet bands still lift out of the floor (which is what fixes the dark side of
        /// every angular scene) but keep some of their natural relative quietness.
        /// </summary>
        private const float NormalizeStrength = 0.6f;

        // ---- Upward compression -------------------------------------------------------------
        // Noah 2026-08-09: "normalize signal so if it is quiet it gets a little boost
        // (compression maybe)". Distinct from the per-band normalization above, and both are
        // wanted: that one fixes the balance BETWEEN bands at a given moment, this one fixes the
        // overall level ACROSS a track's quiet and loud sections. Deliberately UPWARD-ONLY, and
        // applied as one gain across all bands so it cannot disturb the spectral balance the tilt
        // and normalizer just established.

        /// <summary>
        /// Loudness the compressor aims to lift quiet passages toward. Simulated against a
        /// -4.5 dB/octave spectrum, 0.40 leaves loud and moderate material completely untouched
        /// (gain clamps to 1.0) and starts lifting from roughly -38 dB down, reaching ~1.9x by
        /// -46 dB. Raise it to engage sooner.
        /// </summary>
        private const float CompressorTarget = 0.40f;

        /// <summary>
        /// 0 = off, 1 = force everything to CompressorTarget (kills all dynamics). 0.55 lifts a
        /// quiet passage most of the way without flattening the track.
        /// </summary>
        private const float CompressorRatio = 0.55f;

        /// <summary>Ceiling on the boost, so a near-silent passage can't be amplified into noise.</summary>
        private const float CompressorMaxGain = 2.6f;

        /// <summary>
        /// Below this mean level the input is treated as silence and the boost is faded out
        /// entirely - otherwise the compressor would hunt for signal in the noise floor between
        /// tracks and produce a light show out of nothing.
        /// </summary>
        private const float CompressorNoiseGate = 0.05f;

        /// <summary>
        /// Loudness envelope, per 60Hz step. Slow on the way up (~1.5s) so a single hit doesn't
        /// yank the gain down, faster on the way down (~0.5s) so the boost arrives promptly when
        /// a track actually drops to a quiet section. Slow envelope == no pumping.
        /// </summary>
        private const float LoudnessRise = 0.011f;
        private const float LoudnessFall = 0.033f;

        private float _loudnessEnv;

        private double _accumulator;

        /// <summary>
        /// Whether the corrected per-band normalization is applied. ON, matching the harness
        /// default - the pre-fix asymmetry is a bug, not a look worth defaulting to.
        /// </summary>
        public bool NormalizeBands { get; set; } = true;

        /// <summary>The sample rate this pipeline is configured for; 0 until Configure is called.</summary>
        public int SampleRate { get; private set; }

        /// <summary>
        /// The post-smoothing output - this is what scenes see, both as the Spectrum texture and
        /// via the aggregates below. Exactly 64 long, matching SceneRenderer.SpectrumBands.
        /// `_bands` is the intermediate ballistics result and is deliberately not exposed.
        /// </summary>
        public float[] Bands => _output;

        public float Bass { get; private set; }
        public float Mid { get; private set; }
        public float Treble { get; private set; }
        public float Level { get; private set; }

        /// <summary>Section-level dynamics. Driven from Level on the same fixed 60Hz step.</summary>
        public ShelfAnalyzer Shelf { get; } = new ShelfAnalyzer();

        /// <summary>
        /// ITU-R BS.1770 loudness. Fed every sample by PushSamples, not the 60Hz analysis window,
        /// because the standard's windows are defined over the continuous signal.
        /// </summary>
        public LoudnessMeter Loudness { get; } = new LoudnessMeter();

        /// <summary>
        /// Rebuilds band edges and loudness coefficients for a new sample rate. Cheap; call it
        /// whenever the tap reports a rate different from <see cref="SampleRate"/>. Coefficients
        /// are DERIVED per rate rather than table-looked-up, so a 44.1kHz track is as correct as
        /// a 48kHz one.
        /// </summary>
        public void Configure(int sampleRate)
        {
            if (sampleRate <= 0) return;

            SampleRate = sampleRate;
            RebuildBandEdges(sampleRate);
            Loudness.Configure(sampleRate);

            // The ring holds K-weighted samples from the PREVIOUS rate's filter state; a window
            // spanning the change would be analysed as if it were one continuous signal. Cheaper
            // and more honest to start the window over - it refills in ~43ms.
            Array.Clear(_ring, 0, _ring.Length);
            _ringWrite = 0;
            _ringTotalWritten = 0;
            _accumulator = 0;
        }

        /// <summary>
        /// Hands the pipeline <paramref name="count"/> contiguous mono samples. K-weights them
        /// (which is what feeds the LUFS meter) and stores them for the next FFT.
        ///
        /// ⚠ Samples must be contiguous and in order - see divergence 1 in the class header.
        /// </summary>
        public void PushSamples(float[] buffer, int count)
        {
            if (SampleRate <= 0 || buffer == null) return;
            if (count > buffer.Length) count = buffer.Length;

            for (int i = 0; i < count; i++)
            {
                // K-weight BEFORE the sample is stored. Two consequences, both wanted: the LUFS
                // meter sees every sample as the standard requires, and the FFT downstream reads
                // an already perceptually-weighted signal, so the bands inherit it without a
                // second filtering pass.
                _ring[_ringWrite] = Loudness.ProcessSample(buffer[i]);
                _ringWrite = (_ringWrite + 1) % _ring.Length;
                _ringTotalWritten++;
            }
        }

        /// <summary>
        /// Pushes <paramref name="count"/> samples of true silence. Used when the tap has stopped
        /// delivering (paused, stopped, between tracks) so every envelope decays the way it would
        /// against real silence instead of freezing at its last value - see divergence 4.
        /// </summary>
        public void PushSilence(int count)
        {
            if (SampleRate <= 0) return;
            for (int i = 0; i < count; i++)
            {
                _ring[_ringWrite] = Loudness.ProcessSample(0f);
                _ringWrite = (_ringWrite + 1) % _ring.Length;
                _ringTotalWritten++;
            }
        }

        /// <summary>
        /// Call once per rendered frame with the real elapsed seconds, AFTER pushing that frame's
        /// samples. Runs a fixed number of 60Hz ballistics steps regardless of the caller's frame
        /// rate, so the envelopes are identical to the harness's and cannot change shape because
        /// a scene got more expensive to draw.
        /// </summary>
        public void Update(double deltaSeconds)
        {
            if (SampleRate <= 0) return;

            if (deltaSeconds < 0.0) deltaSeconds = 0.0;
            else if (deltaSeconds > 1.0) deltaSeconds = 1.0;
            _accumulator += deltaSeconds;

            int steps = 0;
            while (_accumulator >= BallisticsStep && steps < MaxCatchUpSteps)
            {
                _accumulator -= BallisticsStep;
                steps++;
            }
            if (steps == 0) return;

            // Hit the catch-up cap: drop the backlog instead of letting it grow forever.
            if (_accumulator > BallisticsStep) _accumulator = 0;

            // One FFT serves all catch-up steps. They'd all read the same "latest samples"
            // window anyway, so re-running it per step would burn time for an identical result.
            ComputeTargets();
            for (int s = 0; s < steps; s++)
            {
                ApplyBallisticsStep();
                ApplyOutputSmoothingStep();
                UpdateAggregates();
                // Section detection runs on ITU-R BS.1770 MOMENTARY LOUDNESS rather than the mean
                // of the band envelopes. More principled: the 400ms window is a standardized
                // perceptual measure of "how loud is this passage", which is exactly the question
                // shelf detection is asking, whereas a band mean is an artifact of our own band
                // layout and inherits every smoothing decision upstream of it.
                Shelf.Step(Loudness.Momentary, (float)BallisticsStep);
            }
        }

        /// <summary>FFT over the most recent WindowSize samples -> per-band [0,1] targets.</summary>
        private void ComputeTargets()
        {
            if (_ringTotalWritten < WindowSize)
            {
                Array.Clear(_scratch, 0, WindowSize); // not enough audio yet: treat as silence
            }
            else
            {
                // Oldest-to-newest copy of the newest WindowSize samples.
                int start = ((_ringWrite - WindowSize) % _ring.Length + _ring.Length) % _ring.Length;
                int first = Math.Min(WindowSize, _ring.Length - start);
                Array.Copy(_ring, start, _scratch, 0, first);
                if (first < WindowSize) Array.Copy(_ring, 0, _scratch, first, WindowSize - first);
            }

            // FftProcessor applies the same Hann window the harness precomputed from NAudio's
            // (both are 0.5*(1-cos(2*pi*i/(n-1)))), then writes linear magnitudes.
            _fft.Process(_scratch, _magnitudes);

            for (int b = 0; b < BandCount; b++)
            {
                int lo = _bandEdges[b];
                int hi = _bandEdges[b + 1]; // exclusive; RebuildBandEdges guarantees hi > lo

                float sum = 0f;
                for (int i = lo; i < hi; i++) sum += _magnitudes[i];

                float avg = sum / (hi - lo) * FftMagnitudeScale;
                float db = 20f * (float)Math.Log10(avg + 1e-9f);

                // Spectral tilt: lift the highs to compensate music's natural downward slope.
                // Linear in band index == constant dB/octave, because the bands are log-spaced.
                db += TiltDb * (b / (float)(BandCount - 1));

                _targets[b] = Clamp((db - FloorDb) / -FloorDb, 0f, 1f);
            }

            // Per-band adaptive normalization - see the _bandPeak block up top for why this
            // exists. The peak always tracks, only its application is gated.
            for (int b = 0; b < BandCount; b++)
            {
                // Instant rise, slow decay: a peak should be reached immediately and forgotten
                // gradually, the opposite ballistics from the band envelope itself.
                _bandPeak[b] = Math.Max(_targets[b], _bandPeak[b] * PeakDecay);
            }

            if (!NormalizeBands) return;

            for (int b = 0; b < BandCount; b++)
            {
                // peak^strength, not peak - see NormalizeStrength for why full division
                // over-amplifies. Pow on a clamped, strictly-positive base, so no guard beyond
                // MinBandPeak is needed.
                float divisor = (float)Math.Pow(Math.Max(_bandPeak[b], MinBandPeak), NormalizeStrength);
                _targets[b] = Clamp(_targets[b] / divisor, 0f, 1f);
            }

            ApplyUpwardCompression();
        }

        /// <summary>
        /// One gain across all bands, lifting quiet passages toward CompressorTarget and never
        /// reducing loud ones. The short version is that this handles loud-vs-quiet over TIME,
        /// where the per-band normalizer handles balance ACROSS the spectrum at one instant.
        /// </summary>
        private void ApplyUpwardCompression()
        {
            float mean = 0f;
            for (int b = 0; b < BandCount; b++) mean += _targets[b];
            mean /= BandCount;

            // Asymmetric envelope: slow to acknowledge loudness, quicker to notice quiet.
            float alpha = mean > _loudnessEnv ? LoudnessRise : LoudnessFall;
            _loudnessEnv += alpha * (mean - _loudnessEnv);

            if (_loudnessEnv <= 1e-5f) return;

            // Upward only: clamped at a minimum of 1.0, so this can never duck a loud passage.
            float gain = (float)Math.Pow(CompressorTarget / _loudnessEnv, CompressorRatio);
            gain = Clamp(gain, 1f, CompressorMaxGain);

            // Fade the boost out into true silence so the noise floor is never amplified. Uses
            // the envelope rather than the instantaneous mean so it can't flicker between frames.
            float gate = Clamp(_loudnessEnv / CompressorNoiseGate, 0f, 1f);
            gain = 1f + (gain - 1f) * gate * gate;   // squared: a soft knee into silence

            if (gain <= 1.0001f) return;

            for (int b = 0; b < BandCount; b++)
                _targets[b] = Clamp(_targets[b] * gain, 0f, 1f);
        }

        /// <summary>
        /// One 60Hz attack/decay step. Attack is program-dependent (see the AttackAlphaMin/Max
        /// block), release is a single slow rate.
        /// </summary>
        private void ApplyBallisticsStep()
        {
            for (int b = 0; b < BandCount; b++)
            {
                float current = _bands[b];
                float target = _targets[b];
                float delta = target - current;

                float alpha;
                if (delta > 0f)
                {
                    // Bigger jump == faster attack. Clamped ramp, so a full-scale transient gets
                    // AttackAlphaMax and anything gentler is smoothed toward AttackAlphaMin.
                    float transient = Clamp(delta / TransientKnee, 0f, 1f);
                    alpha = AttackAlphaMin + (AttackAlphaMax - AttackAlphaMin) * transient;
                }
                else
                {
                    alpha = DecayAlpha;
                }

                _bands[b] = current + alpha * delta;
            }
        }

        /// <summary>
        /// The output smoothing stage Noah selected from debug-smoothing-lab: the mean of an EMA
        /// and a slew limiter, with a small mix of (raw + slow EMA). Runs at the same fixed 60Hz
        /// as the ballistics it follows, so every rate constant here is per-step and the whole
        /// chain stays framerate-independent.
        /// </summary>
        private void ApplyOutputSmoothingStep()
        {
            // Per-step coefficients from continuous rates. exp() form rather than rate/60 so
            // these stay correct if BallisticsHz is ever changed.
            float emaK = 1f - (float)Math.Exp(-OutEmaRate * BallisticsStep);
            float slowK = 1f - (float)Math.Exp(-OutSlowRate * BallisticsStep);
            float slewStep = OutSlewPerSecond * (float)BallisticsStep;

            for (int b = 0; b < BandCount; b++)
            {
                float src = _bands[b];

                _outEma[b] += emaK * (src - _outEma[b]);                              // lane 2
                _outSlew[b] += Clamp(src - _outSlew[b], -slewStep, slewStep);         // lane 7
                _outSlow[b] += slowK * (src - _outSlow[b]);                           // lane 4

                float primary = 0.5f * (_outEma[b] + _outSlew[b]);      // Noah's "mean of 2 and 7"
                float diversity = 0.5f * (src + _outSlow[b]);           // his "blend 1 and 4"

                _output[b] = Clamp(primary + (diversity - primary) * DiversityMix, 0f, 1f);
            }
        }

        /// <summary>
        /// Contract §4's exact index ranges - bands 0..16 / 17..41 / 42..63 / 0..63. The Hz
        /// labels in the contract are approximate; these indices are what's authoritative.
        /// Reads the smoothed OUTPUT, so the aggregates and the Spectrum texture always agree.
        /// </summary>
        private void UpdateAggregates()
        {
            float bass = 0f, mid = 0f, treble = 0f, level = 0f;
            for (int b = 0; b <= 16; b++) bass += _output[b];
            for (int b = 17; b <= 41; b++) mid += _output[b];
            for (int b = 42; b <= 63; b++) treble += _output[b];
            for (int b = 0; b < BandCount; b++) level += _output[b];

            Bass = bass / 17f;
            Mid = mid / 25f;
            Treble = treble / 22f;
            Level = level / BandCount;
        }

        /// <summary>
        /// Log-spaced band edges, skipping the DC bin and forcing every band to own at least one
        /// bin - low bands can otherwise collapse to zero width, because log spacing is finer
        /// than the 23.4 Hz bin resolution down there.
        /// </summary>
        private void RebuildBandEdges(int sampleRate)
        {
            float nyquist = sampleRate / 2f;
            float fLo = MinFrequencyHz;
            float fHi = Math.Min(MaxFrequencyHz, nyquist * 0.95f);
            float binHz = (float)sampleRate / WindowSize;
            int maxBin = WindowSize / 2;

            int previous = Math.Max(1, (int)(fLo / binHz)); // skip DC
            _bandEdges[0] = previous;
            for (int b = 1; b <= BandCount; b++)
            {
                float f = fLo * (float)Math.Pow(fHi / fLo, (double)b / BandCount);
                int edge = (int)(f / binHz);
                if (edge <= previous) edge = previous + 1;
                if (edge > maxBin) edge = maxBin;
                _bandEdges[b] = edge;
                previous = edge;
            }
        }

        /// <summary>netstandard2.0 has no Math.Clamp - see the class header.</summary>
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
