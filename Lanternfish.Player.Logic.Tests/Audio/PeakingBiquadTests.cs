using System;
using Lanternfish.Player.Logic.Audio;
using Xunit;

namespace Lanternfish.Player.Logic.Tests.Audio
{
    /// <summary>
    /// The DSP half of EQ is the part an unattended agent CAN grade: a peaking filter either has
    /// the requested gain at its centre or it does not. Tuning (Q, preset curves, night-mode knee)
    /// is Noah's ears; these tests only pin the claims the code makes about itself.
    /// </summary>
    public class PeakingBiquadTests
    {
        private static readonly double[] Rates = { 22050, 32000, 44100, 48000, 88200, 96000, 176400, 192000 };

        [Theory]
        [InlineData(-12)]
        [InlineData(-6)]
        [InlineData(-3)]
        [InlineData(3)]
        [InlineData(6)]
        [InlineData(12)]
        public void MagnitudeAtCenterEqualsRequestedGain(double gainDb)
        {
            const double rate = 48000;
            for (int b = 0; b < EqBand.Count; b++)
            {
                double f0 = EqBand.CenterHz[b];
                var c = BiquadCoefficients.Peaking(rate, f0, gainDb, EqBand.DefaultQ);
                Assert.False(c.IsIdentity());

                // 2 decimal places, not more: coefficients are stored as float32 so the audio
                // thread does not pay for doubles, and that quantisation costs ~0.001 dB at the
                // centre. Verified against a double-precision reference - it is rounding, not a
                // conditioning problem, and it is four orders of magnitude below audible.
                Assert.Equal(gainDb, c.MagnitudeDbAt(f0, rate), 2);
            }
        }

        [Fact]
        public void MagnitudeFarFromCenterIsUnity()
        {
            const double rate = 48000;
            var c = BiquadCoefficients.Peaking(rate, 1000, 12, EqBand.DefaultQ);

            // Four octaves out in each direction: the skirt of a Q=1 section is long gone.
            Assert.InRange(c.MagnitudeDbAt(62.5, rate), -0.5, 0.5);
            Assert.InRange(c.MagnitudeDbAt(16000, rate), -0.5, 0.5);
        }

        [Fact]
        public void HigherQNarrowsTheSkirt()
        {
            const double rate = 48000;
            var wide = BiquadCoefficients.Peaking(rate, 1000, 12, 0.5);
            var narrow = BiquadCoefficients.Peaking(rate, 1000, 12, 4.0);

            // Both hit +12 at the centre; only the wide one is still lifting an octave away.
            Assert.Equal(12d, wide.MagnitudeDbAt(1000, rate), 3);
            Assert.Equal(12d, narrow.MagnitudeDbAt(1000, rate), 3);
            Assert.True(wide.MagnitudeDbAt(2000, rate) > narrow.MagnitudeDbAt(2000, rate) + 3d);
        }

        [Fact]
        public void ZeroGainIsIdentity()
        {
            var c = BiquadCoefficients.Peaking(48000, 1000, 0, EqBand.DefaultQ);
            Assert.True(c.IsIdentity());
        }

        [Fact]
        public void BandsAboveNyquistDegradeToIdentityRatherThanNaN()
        {
            // 22.05 kHz has a Nyquist of 11025, so the 16k and 10k bands cannot exist. That rate is
            // in the effect's declared SupportedEncodingProperties, so this is a live case.
            var sixteenK = BiquadCoefficients.Peaking(22050, 16000, 12, EqBand.DefaultQ);
            Assert.True(sixteenK.IsIdentity());

            // 32 kHz puts the 16k band exactly at Nyquist - the degenerate case where sin(w0) is 0.
            var atNyquist = BiquadCoefficients.Peaking(32000, 16000, 12, EqBand.DefaultQ);
            Assert.True(atNyquist.IsIdentity());
        }

        [Fact]
        public void EveryBandIsFiniteAndStableAtEveryDeclaredRate()
        {
            foreach (double rate in Rates)
            {
                for (int b = 0; b < EqBand.Count; b++)
                {
                    foreach (double gain in new[] { -12d, 12d })
                    {
                        var c = BiquadCoefficients.Peaking(rate, EqBand.CenterHz[b], gain, EqBand.DefaultQ);
                        Assert.True(c.IsFinite(), $"non-finite at {rate} Hz band {b}");

                        // Pole radius < 1 is the stability condition for a two-pole section:
                        // |a2| < 1 and |a1| < 1 + a2.
                        Assert.True(Math.Abs(c.A2) < 1.0 + 1e-6, $"unstable a2 at {rate} band {b}");
                        Assert.True(Math.Abs(c.A1) < 1.0 + c.A2 + 1e-6, $"unstable a1 at {rate} band {b}");

                        // DC and Nyquist must not blow up.
                        Assert.True(c.MagnitudeAt(0, rate) < 100);
                        Assert.True(c.MagnitudeAt(rate / 2, rate) < 100);
                    }
                }
            }
        }

        [Fact]
        public void ImpulseResponseDecaysRatherThanRinging()
        {
            const double rate = 48000;
            var c = BiquadCoefficients.Peaking(rate, 100, 12, EqBand.DefaultQ);
            var state = default(BiquadState);

            float first = state.Process(c, 1f);
            Assert.True(Math.Abs(first) > 0f);

            float tail = 0f;
            for (int i = 0; i < 48000; i++)
            {
                float y = state.Process(c, 0f);
                if (i > 40000 && Math.Abs(y) > tail) tail = Math.Abs(y);
            }

            Assert.True(tail < 1e-4f, $"tail {tail} did not decay");
        }

        [Fact]
        public void SanitizeClearsPoisonedState()
        {
            var c = BiquadCoefficients.Peaking(48000, 1000, 6, EqBand.DefaultQ);
            var state = default(BiquadState);
            state.Process(c, float.NaN);

            Assert.True(float.IsNaN(state.Process(c, 1f)));
            Assert.True(state.Sanitize());
            Assert.False(float.IsNaN(state.Process(c, 1f)));
        }
    }
}
