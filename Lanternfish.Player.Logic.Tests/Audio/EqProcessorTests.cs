using System;
using Lanternfish.Player.Logic.Audio;
using Xunit;

namespace Lanternfish.Player.Logic.Tests.Audio
{
    public class EqProcessorTests
    {
        private static EqProcessor Configured(int rate = 48000, int channels = 2)
        {
            var p = new EqProcessor();
            p.Configure(rate, channels);
            return p;
        }

        private static float[] Flat() => new float[EqBand.Count];

        private static float[] Tone(double hz, double rate, int frames, int channels, float amplitude = 0.5f)
        {
            var buffer = new float[frames * channels];
            for (int i = 0; i < frames; i++)
            {
                float s = (float)(amplitude * Math.Sin(2d * Math.PI * hz * i / rate));
                for (int c = 0; c < channels; c++) buffer[(i * channels) + c] = s;
            }

            return buffer;
        }

        /// <summary>
        /// Sine amplitude of the settled second half, derived from RMS rather than the largest
        /// sample. ⚠ Peak-of-samples is the obvious implementation and it is WRONG here: a probe at
        /// 8 kHz against a 48 kHz rate has six samples per period and never lands on the crest, so
        /// an untouched 0.2 tone measures 0.173 and reads as 1.2 dB of attenuation the filter never
        /// applied. RMS x sqrt(2) is rate-independent.
        /// </summary>
        private static float AmplitudeOfSecondHalf(float[] buffer, int channels, int channel)
        {
            int frames = buffer.Length / channels;
            int start = frames / 2;
            double sum = 0d;
            for (int i = start; i < frames; i++)
            {
                double s = buffer[(i * channels) + channel];
                sum += s * s;
            }

            int count = frames - start;
            return count == 0 ? 0f : (float)(Math.Sqrt(sum / count) * Math.Sqrt(2d));
        }

        [Fact]
        public void UnconfiguredProcessorIsPassthrough()
        {
            var p = new EqProcessor();
            p.ApplyParameters(Flat(), 1f, false, false, 1f, 1f);
            Assert.True(p.IsPassthrough);
            Assert.False(p.IsConfigured);

            var buffer = new float[] { 0.25f, -0.25f };
            p.Process(buffer, 1);
            Assert.Equal(0.25f, buffer[0]);
        }

        [Fact]
        public void AnUnsupportedLayoutRefusesConfigurationRatherThanGuessing()
        {
            var p = new EqProcessor();
            p.Configure(48000, 16);
            Assert.False(p.IsConfigured);
            Assert.True(p.IsPassthrough);

            p.Configure(0, 2);
            Assert.False(p.IsConfigured);
        }

        /// <summary>Spec §15.6: "EQ bypass is bit-transparent."</summary>
        [Fact]
        public void FlatWithNoStagesIsBitTransparent()
        {
            var p = Configured();
            p.ApplyParameters(Flat(), 1f, false, false, 1f, 1f);
            Assert.True(p.IsPassthrough);

            var buffer = Tone(1000, 48000, 512, 2);
            var original = (float[])buffer.Clone();
            p.Process(buffer, 512);

            for (int i = 0; i < buffer.Length; i++)
            {
                Assert.Equal(original[i].ToString("R"), buffer[i].ToString("R"));
            }
        }

        [Fact]
        public void ABoostedBandRaisesAToneAtThatBand()
        {
            const int rate = 48000;
            const int frames = 24000;
            var gains = Flat();
            gains[8] = 12f;                       // 1 kHz

            var p = Configured(rate);
            // Preamp deliberately 1.0 here: this test measures the band, not the headroom policy.
            p.ApplyParameters(gains, 1f, false, false, 1f, 1f);
            Assert.False(p.IsPassthrough);

            var buffer = Tone(1000, rate, frames, 2, 0.2f);
            p.Process(buffer, frames);

            float peak = AmplitudeOfSecondHalf(buffer, 2, 0);
            float expected = 0.2f * EqHeadroom.DbToLinear(12f);
            Assert.InRange(peak, expected * 0.95f, expected * 1.05f);
        }

        [Fact]
        public void ABandLeavesADistantToneAlone()
        {
            const int rate = 48000;
            const int frames = 24000;
            var gains = Flat();
            gains[0] = 12f;                       // 25 Hz

            var p = Configured(rate);
            p.ApplyParameters(gains, 1f, false, false, 1f, 1f);

            var buffer = Tone(8000, rate, frames, 2, 0.2f);
            p.Process(buffer, frames);

            Assert.InRange(AmplitudeOfSecondHalf(buffer, 2, 0), 0.19f, 0.21f);
        }

        /// <summary>
        /// The point of automatic headroom: a +12 dB band must not push a hot signal past full
        /// scale. Everything else gets quieter instead - which is the honest trade, and the reason
        /// the UI has to say so.
        /// </summary>
        [Fact]
        public void AutomaticHeadroomKeepsABoostedToneBelowFullScale()
        {
            const int rate = 48000;
            const int frames = 24000;
            var gains = Flat();
            gains[8] = 12f;

            var p = Configured(rate);
            float preamp = EqHeadroom.DbToLinear(EqHeadroom.ComputeEffectivePreampDb(gains, 0f));
            p.ApplyParameters(gains, preamp, false, false, 1f, 1f);

            var buffer = Tone(1000, rate, frames, 2, 0.9f);
            p.Process(buffer, frames);

            Assert.True(AmplitudeOfSecondHalf(buffer, 2, 0) <= 1.0f);
            Assert.InRange(AmplitudeOfSecondHalf(buffer, 2, 0), 0.85f, 0.95f);
        }

        [Fact]
        public void MonoAveragesEveryChannel()
        {
            var p = Configured(48000, 2);
            p.ApplyParameters(Flat(), 1f, false, true, 1f, 1f);
            Assert.False(p.IsPassthrough);

            var buffer = new[] { 1f, 0f, 0.5f, -0.5f };
            p.Process(buffer, 2);

            Assert.Equal(0.5f, buffer[0], 5);
            Assert.Equal(0.5f, buffer[1], 5);
            Assert.Equal(0f, buffer[2], 5);
            Assert.Equal(0f, buffer[3], 5);
        }

        [Fact]
        public void MonoIsIgnoredOnASingleChannelStream()
        {
            var p = Configured(48000, 1);
            p.ApplyParameters(Flat(), 1f, false, true, 1f, 1f);
            Assert.True(p.IsPassthrough);
        }

        [Fact]
        public void BalanceTrimsOneSideAndLeavesCentreAndLfeAlone()
        {
            var p = Configured(48000, 6);
            EqHeadroom.ComputeBalanceGains(1f, out float l, out float r);
            p.ApplyParameters(Flat(), 1f, false, false, l, r);

            var buffer = new[] { 1f, 1f, 1f, 1f, 1f, 1f };
            p.Process(buffer, 1);

            Assert.Equal(0f, buffer[0]);   // FL silenced
            Assert.Equal(1f, buffer[1]);   // FR
            Assert.Equal(1f, buffer[2]);   // C  untouched
            Assert.Equal(1f, buffer[3]);   // LFE untouched
            Assert.Equal(0f, buffer[4]);   // SL follows FL
            Assert.Equal(1f, buffer[5]);   // SR
        }

        [Fact]
        public void NightModePullsDownLoudMaterialAndLeavesQuietMaterialAlone()
        {
            const int rate = 48000;
            const int frames = 48000;

            var loud = Configured(rate);
            loud.ApplyParameters(Flat(), 1f, true, false, 1f, 1f);
            var loudBuffer = Tone(200, rate, frames, 2, 0.9f);
            loud.Process(loudBuffer, frames);
            float loudPeak = AmplitudeOfSecondHalf(loudBuffer, 2, 0);
            Assert.True(loudPeak < 0.35f, $"night mode barely moved a hot signal: {loudPeak}");

            var quiet = Configured(rate);
            quiet.ApplyParameters(Flat(), 1f, true, false, 1f, 1f);
            // -30 dBFS, comfortably under the -24 dB threshold.
            var quietBuffer = Tone(200, rate, frames, 2, 0.03f);
            quiet.Process(quietBuffer, frames);
            Assert.InRange(AmplitudeOfSecondHalf(quietBuffer, 2, 0), 0.029f, 0.031f);
        }

        [Fact]
        public void NightModeCompressesSmoothlyRatherThanClipping()
        {
            const int rate = 48000;
            const int frames = 4800;

            var p = Configured(rate);
            p.ApplyParameters(Flat(), 1f, true, false, 1f, 1f);

            // A step from silence into a hot tone. The attack must not produce a discontinuity
            // larger than the tone's own sample-to-sample step.
            var buffer = Tone(100, rate, frames, 2, 0.9f);
            p.Process(buffer, frames);

            float maxStep = 0f;
            for (int i = 2; i < frames; i++)
            {
                float step = Math.Abs(buffer[i * 2] - buffer[(i - 1) * 2]);
                if (step > maxStep) maxStep = step;
            }

            Assert.True(maxStep < 0.05f, $"night mode stepped by {maxStep}");
        }

        [Fact]
        public void NonFiniteInputIsRejectedBeforeItReachesTheFilters()
        {
            var gains = Flat();
            gains[8] = 6f;

            var p = Configured();
            p.ApplyParameters(gains, 1f, false, false, 1f, 1f);

            var poison = new float[64];
            poison[0] = float.NaN;
            poison[1] = float.PositiveInfinity;
            poison[2] = 1e9f;
            p.Process(poison, 32);
            Assert.True(p.TakeRejectedInvalidSample());
            Assert.False(p.TakeRejectedInvalidSample());

            // The filters must still be usable: this is the D5 failure mode, where one bad sample
            // silently killed every later frame.
            var buffer = Tone(1000, 48000, 4800, 2, 0.2f);
            p.Process(buffer, 4800);
            foreach (float s in buffer) Assert.False(float.IsNaN(s) || float.IsInfinity(s));
            Assert.True(AmplitudeOfSecondHalf(buffer, 2, 0) > 0.2f);
        }

        [Fact]
        public void ReconfiguringForANewFormatRecomputesRatherThanReusingCoefficients()
        {
            var gains = Flat();
            gains[14] = 12f;                      // 16 kHz

            var p = Configured(48000);
            p.ApplyParameters(gains, 1f, false, false, 1f, 1f);
            Assert.False(p.IsPassthrough);

            // 22.05 kHz cannot host a 16 kHz band, so the only active band drops out and the
            // processor must fall back to passthrough rather than filtering with stale 48 kHz
            // coefficients.
            p.Configure(22050, 2);
            Assert.True(p.IsPassthrough);
        }

        [Fact]
        public void ResetClearsFilterTails()
        {
            var gains = Flat();
            gains[0] = 12f;

            var p = Configured();
            p.ApplyParameters(gains, 1f, false, false, 1f, 1f);

            var loud = Tone(25, 48000, 4800, 2, 0.9f);
            p.Process(loud, 2400);
            p.Reset();

            var silence = new float[2048];
            p.Process(silence, 1024);
            foreach (float s in silence) Assert.Equal(0f, s);
        }

        [Fact]
        public void ProcessingIsStableAcrossEveryDeclaredFormat()
        {
            var gains = Flat();
            for (int b = 0; b < EqBand.Count; b++) gains[b] = b % 2 == 0 ? 12f : -12f;
            float preamp = EqHeadroom.DbToLinear(EqHeadroom.ComputeEffectivePreampDb(gains, 0f));

            foreach (int rate in new[] { 22050, 32000, 44100, 48000, 88200, 96000, 176400, 192000 })
            {
                foreach (int channels in new[] { 1, 2, 6, 8 })
                {
                    var p = Configured(rate, channels);
                    p.ApplyParameters(gains, preamp, true, false, 1f, 1f);

                    var buffer = Tone(440, rate, 2048, channels, 0.8f);
                    p.Process(buffer, 2048);

                    foreach (float s in buffer)
                    {
                        Assert.False(float.IsNaN(s) || float.IsInfinity(s), $"{rate}/{channels} produced non-finite output");
                        Assert.InRange(s, -2f, 2f);
                    }
                }
            }
        }
    }
}
