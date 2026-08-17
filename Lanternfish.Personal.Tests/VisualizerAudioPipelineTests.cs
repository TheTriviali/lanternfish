using System;
using NAudio.Dsp;
using Xunit;
using Lanternfish.Visualizer;

namespace Lanternfish.Personal.Tests
{
    /// <summary>
    /// Tests for the scene audio pipeline ported from VisualizerHarness on 2026-08-09.
    ///
    /// The port's whole value is that the 74 shipped scenes see EXACTLY the signal they were
    /// tuned against, so these tests are aimed at the ways a port can be silently wrong rather
    /// than at the DSP's musical merit (which is a judgement call and was Noah's to make):
    ///
    ///   - a scale factor that differs from the harness's (VisualizerFftParityTests below),
    ///   - a filter whose coefficients drifted from the published standard,
    ///   - envelopes whose rate depends on the caller's frame rate, which is the exact bug the
    ///     harness's fixed 60Hz timestep was built to kill and which would come straight back if
    ///     the accumulator were ported wrong.
    /// </summary>
    public class VisualizerFftParityTests
    {
        /// <summary>
        /// ⚠ THE EIGHTH DIVERGENCE. docs/visualizer-harness-log.md listed seven ways the harness
        /// pipeline had drifted from the app; this was a hidden one, found only by measuring.
        ///
        /// NAudio's forward FFT divides by N. This project's FftProcessor multiplies by 2/N. So
        /// identical audio produces magnitudes exactly 2x apart, i.e. +6.02 dB into a -60 dB
        /// floor mapping - about a 10% lift on every band of every scene, with nothing anywhere
        /// to indicate it. AudioPipeline.FftMagnitudeScale (0.5) cancels it.
        ///
        /// If someone ever swaps the FFT implementation, this test is what tells them the
        /// constant has to be re-measured rather than assumed.
        /// </summary>
        [Fact]
        public void FftProcessorMagnitudesAreExactlyTwiceNAudios()
        {
            const int n = 2048;
            var rng = new Random(12345);

            // A single deterministic pseudo-random buffer exercises every bin at once; a pure
            // tone would only prove the scale at one frequency.
            var samples = new float[n];
            for (int i = 0; i < n; i++) samples[i] = (float)(rng.NextDouble() * 2.0 - 1.0);

            // App side: FftProcessor windows internally, so hand it the raw samples.
            var app = new float[n / 2];
            new FftProcessor(n).Process(samples, app);

            // Harness side: Hann window applied explicitly, exactly as AudioPipeline.cs did in
            // VisualizerHarness, then NAudio's FFT.
            var buffer = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                buffer[i].X = samples[i] * (float)FastFourierTransform.HannWindow(i, n);
                buffer[i].Y = 0f;
            }
            FastFourierTransform.FFT(true, 11, buffer);

            for (int i = 1; i < n / 2; i++)
            {
                double harness = Math.Sqrt(buffer[i].X * buffer[i].X + buffer[i].Y * buffer[i].Y);
                double scaled = app[i] * 0.5; // AudioPipeline.FftMagnitudeScale

                // 1% relative, with an absolute floor so near-null bins (where both sides are
                // dominated by float cancellation) don't produce meaningless ratios.
                //
                // The tolerance is loose ON PURPOSE and is still enormously tight enough for what
                // this test is for. These are two independent single-precision 2048-point FFTs
                // that sum their butterflies in different orders, so they disagree by ~0.15% on
                // real input - measured, not assumed; a 0.1% tolerance failed here for that
                // reason alone. The defect being guarded against is a MISSING OR WRONG SCALE
                // FACTOR, which shows up as 100% (or 300%, or 50%) - two orders of magnitude
                // outside this band. Tightening it further only buys flakiness.
                Assert.True(Math.Abs(scaled - harness) <= 1e-6 + 1e-2 * harness,
                    $"bin {i}: app*0.5 = {scaled}, harness = {harness}");
            }
        }

        /// <summary>
        /// The two windows must also agree, or the parity above would hold on scale while the
        /// spectrum itself differed. Both are 0.5*(1-cos(2*pi*i/(n-1))).
        /// </summary>
        [Fact]
        public void HannWindowMatchesNAudios()
        {
            const int n = 2048;
            for (int i = 0; i < n; i++)
            {
                double expected = FastFourierTransform.HannWindow(i, n);
                double actual = 0.5 * (1.0 - Math.Cos(2 * Math.PI * i / (n - 1)));
                Assert.True(Math.Abs(expected - actual) < 1e-12, $"i={i}");
            }
        }
    }

    public class LoudnessMeterTests
    {
        // The coefficients ITU-R BS.1770 publishes for 48 kHz. LoudnessMeter deliberately does
        // NOT hardcode these - it derives them from the analog design parameters, so that
        // 44.1 kHz content is as correct as 48 kHz. This test is the external anchor proving the
        // derivation still lands on the published values.
        private const double S1B0 = 1.53512485958697, S1B1 = -2.69169618940638, S1B2 = 1.19839281085285;
        private const double S1A1 = -1.69065929318241, S1A2 = 0.73248077421585;
        private const double S2A1 = -1.99004745483398, S2A2 = 0.99007225036621;

        /// <summary>
        /// Drives an impulse through the meter and compares the K-weighted output, sample by
        /// sample, against the difference equation built from the published coefficients. An
        /// impulse response is a complete fingerprint of a linear filter, so this catches any
        /// coefficient error, any sign error, and any state-update error in ProcessSample.
        /// </summary>
        [Fact]
        public void KWeightingImpulseResponseMatchesPublished48kCoefficients()
        {
            var meter = new LoudnessMeter();
            meter.Configure(48000);

            double s1x1 = 0, s1x2 = 0, s1y1 = 0, s1y2 = 0;
            double s2x1 = 0, s2x2 = 0, s2y1 = 0, s2y2 = 0;

            for (int i = 0; i < 512; i++)
            {
                double x = i == 0 ? 1.0 : 0.0;

                double y1 = S1B0 * x + S1B1 * s1x1 + S1B2 * s1x2 - S1A1 * s1y1 - S1A2 * s1y2;
                s1x2 = s1x1; s1x1 = x; s1y2 = s1y1; s1y1 = y1;

                double y2 = 1.0 * y1 + -2.0 * s2x1 + 1.0 * s2x2 - S2A1 * s2y1 - S2A2 * s2y2;
                s2x2 = s2x1; s2x1 = y1; s2y2 = s2y1; s2y1 = y2;

                float actual = meter.ProcessSample((float)x);

                // float output, so the tolerance is single-precision rounding, not the 14 decimal
                // places the coefficients themselves agree to.
                Assert.True(Math.Abs(actual - y2) < 1e-5, $"sample {i}: {actual} vs {y2}");
            }
        }

        [Fact]
        public void SilenceReadsAsTheSilenceFloor()
        {
            var meter = new LoudnessMeter();
            meter.Configure(48000);

            for (int i = 0; i < 48000; i++) meter.ProcessSample(0f);

            Assert.Equal(-70, meter.MomentaryLufs);
            Assert.Equal(0f, meter.Momentary);
            Assert.Equal(0f, meter.Punch);
        }

        /// <summary>
        /// Louder input must read as louder, and a 20 dB amplitude increase must show up as
        /// ~20 dB of LUFS - the meter is a power measurement, so this is the check that the
        /// 10*log10(meanSquare) side is right rather than 20*log10.
        /// </summary>
        [Fact]
        public void LufsTracksAmplitudeInDecibels()
        {
            double Measure(float amplitude)
            {
                var meter = new LoudnessMeter();
                meter.Configure(48000);
                for (int i = 0; i < 48000; i++)
                    meter.ProcessSample(amplitude * (float)Math.Sin(2 * Math.PI * 1000 * i / 48000.0));
                return meter.MomentaryLufs;
            }

            double loud = Measure(1.0f);
            double quiet = Measure(0.1f);

            Assert.True(loud > quiet);
            Assert.True(Math.Abs((loud - quiet) - 20.0) < 0.5, $"loud {loud}, quiet {quiet}");
        }

        /// <summary>Momentary maps -40..0 LUFS onto 0..1; the floor must clamp, not go negative.</summary>
        [Fact]
        public void NormalizedLoudnessStaysInUnitRange()
        {
            var meter = new LoudnessMeter();
            meter.Configure(44100);
            for (int i = 0; i < 44100; i++)
                meter.ProcessSample((float)Math.Sin(2 * Math.PI * 1000 * i / 44100.0));

            Assert.InRange(meter.Momentary, 0f, 1f);
            Assert.InRange(meter.ShortTerm, 0f, 1f);
            Assert.InRange(meter.Punch, 0f, 1f);
        }
    }

    public class ShelfAnalyzerTests
    {
        private const float Step = 1f / 60f;

        /// <summary>
        /// The regression the harness's own simulation caught: a section level slewing toward a
        /// new plateau passes THROUGH the intermediate histogram modes and used to commit a
        /// transition at each one - 13 events for 5 real boundaries. The refractory period and
        /// the minimum-jump gate are what fixed it, and this pins both.
        /// </summary>
        [Fact]
        public void OneMusicalBoundaryProducesOneJump()
        {
            var shelf = new ShelfAnalyzer();
            int jumps = 0;
            bool jumpActive = false;

            void Run(float level, double seconds)
            {
                for (int i = 0; i < (int)(seconds * 60); i++)
                {
                    shelf.Step(level, Step);
                    bool nowActive = Math.Abs(shelf.ShelfJump) > 0.02f;
                    if (nowActive && !jumpActive) jumps++;
                    jumpActive = nowActive;
                }
            }

            Run(0.25f, 20); // a quiet verse, long enough for the histogram to learn it
            Run(0.75f, 20); // one drop into a loud chorus

            Assert.Equal(1, jumps);
        }

        /// <summary>
        /// The point of the whole class: after learning both sections, the loud one must report
        /// as the top shelf and the quiet one as the bottom, so a scene reading ShelfIndex gets
        /// "verse vs chorus" rather than raw loudness.
        /// </summary>
        [Fact]
        public void ShelfIndexRanksTheSectionsItHasLearned()
        {
            var shelf = new ShelfAnalyzer();

            for (int i = 0; i < 20 * 60; i++) shelf.Step(0.25f, Step);
            for (int i = 0; i < 20 * 60; i++) shelf.Step(0.75f, Step);
            Assert.Equal(1f, shelf.ShelfIndex);

            for (int i = 0; i < 20 * 60; i++) shelf.Step(0.25f, Step);
            Assert.Equal(0f, shelf.ShelfIndex);
        }

        /// <summary>
        /// Before anything has been learned, ShelfPos degrades to plain level rather than sitting
        /// at zero - otherwise every scene driven by it would be dead for the first second of a
        /// track, which is precisely when someone is looking at it.
        /// </summary>
        [Fact]
        public void ShelfPosFallsBackToLevelBeforeAnythingIsLearned()
        {
            var shelf = new ShelfAnalyzer();
            shelf.Step(0.6f, Step);
            Assert.Equal(0.6f, shelf.ShelfPos, 3);
        }

        [Fact]
        public void OutputsStayInUnitRange()
        {
            var shelf = new ShelfAnalyzer();
            var rng = new Random(7);
            for (int i = 0; i < 60 * 60; i++)
            {
                shelf.Step((float)rng.NextDouble(), Step);
                Assert.InRange(shelf.ShelfPos, 0f, 1f);
                Assert.InRange(shelf.ShelfLevel, 0f, 1f);
                Assert.InRange(shelf.ShelfIndex, 0f, 1f);
                Assert.InRange(shelf.Headroom, 0f, 1f);
            }
        }
    }

    public class AudioPipelineTests
    {
        private const int Rate = 48000;

        private static void Feed(AudioPipeline pipeline, Func<int, float> signal, double seconds, double frameSeconds)
        {
            int written = 0;
            int frames = (int)(seconds / frameSeconds);
            var buffer = new float[(int)(frameSeconds * Rate) + 2];

            for (int f = 0; f < frames; f++)
            {
                int count = (int)((f + 1) * frameSeconds * Rate) - written;
                for (int i = 0; i < count; i++) buffer[i] = signal(written + i);
                pipeline.PushSamples(buffer, count);
                written += count;
                pipeline.Update(frameSeconds);
            }
        }

        [Fact]
        public void UnconfiguredPipelineProducesNothing()
        {
            var pipeline = new AudioPipeline();
            pipeline.Update(1.0 / 60);

            Assert.Equal(0, pipeline.SampleRate);
            Assert.Equal(0f, pipeline.Level);
            Assert.All(pipeline.Bands, b => Assert.Equal(0f, b));
        }

        [Fact]
        public void SilenceProducesSilentBands()
        {
            var pipeline = new AudioPipeline();
            pipeline.Configure(Rate);
            Feed(pipeline, _ => 0f, 2.0, 1.0 / 60);

            Assert.Equal(64, pipeline.Bands.Length);
            Assert.All(pipeline.Bands, b => Assert.True(b < 0.01f, $"band {b} not silent"));
            Assert.True(pipeline.Level < 0.01f);
            Assert.Equal(0f, pipeline.Loudness.Momentary);
        }

        /// <summary>
        /// A bass tone must light the bass aggregate and not the treble one. This is the coarse
        /// check that the band edges, the tilt and the per-band normalizer did not get wired in
        /// an order that scrambles the frequency axis - which would be invisible in a build and
        /// obvious on any scene that maps band index to an angle or an x coordinate.
        /// </summary>
        [Fact]
        public void ABassToneLandsInTheBassBands()
        {
            var pipeline = new AudioPipeline();
            pipeline.Configure(Rate);
            Feed(pipeline, i => 0.5f * (float)Math.Sin(2 * Math.PI * 80 * i / (double)Rate), 3.0, 1.0 / 60);

            Assert.True(pipeline.Bass > pipeline.Treble,
                $"bass {pipeline.Bass} should exceed treble {pipeline.Treble}");
            Assert.True(pipeline.Bass > 0.1f, $"bass {pipeline.Bass} did not register");
        }

        [Fact]
        public void ATrebleToneLandsInTheTrebleBands()
        {
            var pipeline = new AudioPipeline();
            pipeline.Configure(Rate);
            Feed(pipeline, i => 0.5f * (float)Math.Sin(2 * Math.PI * 6000 * i / (double)Rate), 3.0, 1.0 / 60);

            Assert.True(pipeline.Treble > pipeline.Bass,
                $"treble {pipeline.Treble} should exceed bass {pipeline.Bass}");
        }

        /// <summary>
        /// ⚠ THE REASON THE FIXED 60Hz TIMESTEP EXISTS. The harness's original pipeline ran its
        /// ballistics once per audio block (~23 Hz) while the app ran them once per rendered
        /// frame (~60 Hz), so the same constants produced envelopes ~2.5x apart and every scene
        /// tuned in one place mistuned in the other.
        ///
        /// The fix decoupled the ballistics from both clocks. This test is the guard: feed two
        /// pipelines identical audio, drive one at 60fps and one at 30fps, and require the same
        /// answer. If someone ever "simplifies" the accumulator away, this fails.
        /// </summary>
        [Fact]
        public void EnvelopesAreIndependentOfTheCallersFrameRate()
        {
            Func<int, float> signal = i =>
                0.4f * (float)Math.Sin(2 * Math.PI * 220 * i / (double)Rate) +
                0.3f * (float)Math.Sin(2 * Math.PI * 1500 * i / (double)Rate);

            var fast = new AudioPipeline();
            fast.Configure(Rate);
            Feed(fast, signal, 4.0, 1.0 / 60);

            var slow = new AudioPipeline();
            slow.Configure(Rate);
            Feed(slow, signal, 4.0, 1.0 / 30);

            Assert.True(Math.Abs(fast.Level - slow.Level) < 0.02f,
                $"60fps Level {fast.Level} vs 30fps Level {slow.Level}");
            Assert.True(Math.Abs(fast.Bass - slow.Bass) < 0.03f,
                $"60fps Bass {fast.Bass} vs 30fps Bass {slow.Bass}");
        }

        /// <summary>
        /// PushSilence is the app-only stage that stands in for the loopback capture the harness
        /// got for free: when playback pauses, the tap stops delivering rather than delivering
        /// zeros, so without this every envelope would freeze at its last audible value and a
        /// paused player would be indistinguishable from a hung one.
        /// </summary>
        [Fact]
        public void PushSilenceDecaysAPreviouslyLoudSignal()
        {
            var pipeline = new AudioPipeline();
            pipeline.Configure(Rate);
            Feed(pipeline, i => 0.6f * (float)Math.Sin(2 * Math.PI * 200 * i / (double)Rate), 3.0, 1.0 / 60);

            float loudLevel = pipeline.Level;
            Assert.True(loudLevel > 0.1f, $"setup failed: level was only {loudLevel}");

            for (int f = 0; f < 120; f++)
            {
                pipeline.PushSilence(Rate / 60);
                pipeline.Update(1.0 / 60);
            }

            Assert.True(pipeline.Level < loudLevel * 0.2f,
                $"level {pipeline.Level} did not decay from {loudLevel}");
        }

        /// <summary>
        /// Reconfiguring for a new sample rate must not carry the previous track's window or
        /// filter state across - a window spanning the change would be analysed as one
        /// continuous signal, and the K-weighting biquads would ring on the discontinuity.
        /// </summary>
        [Fact]
        public void ReconfiguringResetsTheAnalysisWindow()
        {
            var pipeline = new AudioPipeline();
            pipeline.Configure(Rate);
            Feed(pipeline, i => 0.6f * (float)Math.Sin(2 * Math.PI * 200 * i / (double)Rate), 2.0, 1.0 / 60);
            Assert.True(pipeline.Level > 0.1f);

            pipeline.Configure(44100);
            Assert.Equal(44100, pipeline.SampleRate);
            Assert.Equal(0f, pipeline.Loudness.Momentary);

            // One frame in, the window is still refilling and must read as silence rather than
            // as whatever the 48kHz track left behind.
            pipeline.Update(1.0 / 60);
            Assert.True(pipeline.Bands[0] < 0.5f);
        }

        [Fact]
        public void BandsAndAggregatesStayInUnitRange()
        {
            var pipeline = new AudioPipeline();
            pipeline.Configure(Rate);

            var rng = new Random(99);
            Feed(pipeline, _ => (float)(rng.NextDouble() * 2.0 - 1.0), 3.0, 1.0 / 60);

            Assert.All(pipeline.Bands, b => Assert.InRange(b, 0f, 1f));
            Assert.InRange(pipeline.Bass, 0f, 1f);
            Assert.InRange(pipeline.Mid, 0f, 1f);
            Assert.InRange(pipeline.Treble, 0f, 1f);
            Assert.InRange(pipeline.Level, 0f, 1f);
        }
    }
}
