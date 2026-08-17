using System;

namespace Lanternfish.Player.Logic.Audio
{
    /// <summary>
    /// One RBJ-cookbook peaking-EQ section, as coefficients only. Coefficients are shared across
    /// channels (they depend on rate/centre/gain/Q, not on which channel is being filtered) while
    /// <see cref="BiquadState"/> is per channel - which is why the two are separate types rather
    /// than the one object-per-channel-per-band shape the scaffolding sketched.
    /// </summary>
    public readonly struct BiquadCoefficients
    {
        public BiquadCoefficients(float b0, float b1, float b2, float a1, float a2)
        {
            B0 = b0;
            B1 = b1;
            B2 = b2;
            A1 = a1;
            A2 = a2;
        }

        public readonly float B0;
        public readonly float B1;
        public readonly float B2;
        public readonly float A1;
        public readonly float A2;

        /// <summary>Pass-through: y = x.</summary>
        public static BiquadCoefficients Identity => new BiquadCoefficients(1f, 0f, 0f, 0f, 0f);

        /// <summary>
        /// RBJ peaking EQ, normalised by a0.
        ///
        /// ⚠ Returns <see cref="Identity"/> when the band cannot exist at this rate. A 16 kHz band
        /// at 32 kHz is exactly Nyquist and at 22.05 kHz is above it - both are declared supported
        /// formats (AudioTapEffect's list covers 22050 upward), so this is a real case and not
        /// defensive padding. sin(w0) goes to zero there, alpha with it, and the section degenerates
        /// into a division by ~0 that produces inf/NaN coefficients - which would then poison the
        /// filter state permanently, exactly like the D5 visualizer bug.
        /// </summary>
        public static BiquadCoefficients Peaking(double sampleRate, double centerHz, double gainDb, double q)
        {
            if (!(sampleRate > 0) || !(centerHz > 0) || !(q > 0)) return Identity;
            if (double.IsNaN(gainDb) || double.IsInfinity(gainDb)) return Identity;

            // 0.45 * fs, not 0.5: a peaking section right at Nyquist has no usable skirt left and
            // its coefficients are numerically miserable well before the exact limit.
            if (centerHz >= sampleRate * 0.45) return Identity;
            if (gainDb == 0d) return Identity;

            double a = Math.Pow(10d, gainDb / 40d);
            double w0 = 2d * Math.PI * centerHz / sampleRate;
            double cosW0 = Math.Cos(w0);
            double alpha = Math.Sin(w0) / (2d * q);

            double b0 = 1d + (alpha * a);
            double b1 = -2d * cosW0;
            double b2 = 1d - (alpha * a);
            double a0 = 1d + (alpha / a);
            double a1 = -2d * cosW0;
            double a2 = 1d - (alpha / a);

            if (a0 == 0d || double.IsNaN(a0) || double.IsInfinity(a0)) return Identity;

            var result = new BiquadCoefficients(
                (float)(b0 / a0), (float)(b1 / a0), (float)(b2 / a0),
                (float)(a1 / a0), (float)(a2 / a0));

            return result.IsFinite() ? result : Identity;
        }

        public bool IsFinite()
            => IsFiniteValue(B0) && IsFiniteValue(B1) && IsFiniteValue(B2) &&
               IsFiniteValue(A1) && IsFiniteValue(A2);

        public bool IsIdentity() => B0 == 1f && B1 == 0f && B2 == 0f && A1 == 0f && A2 == 0f;

        /// <summary>
        /// |H(e^jw)| at <paramref name="hz"/>. Not used on the audio thread - this exists so the
        /// test suite can assert what the filter actually does, which is the only way the DSP half
        /// of this feature is checkable without ears.
        /// </summary>
        public double MagnitudeAt(double hz, double sampleRate)
        {
            double w = 2d * Math.PI * hz / sampleRate;
            double cos1 = Math.Cos(w), sin1 = Math.Sin(w);
            double cos2 = Math.Cos(2d * w), sin2 = Math.Sin(2d * w);

            // z^-1 = cos(-w) + j sin(-w)
            double numRe = B0 + (B1 * cos1) + (B2 * cos2);
            double numIm = -((B1 * sin1) + (B2 * sin2));
            double denRe = 1d + (A1 * cos1) + (A2 * cos2);
            double denIm = -((A1 * sin1) + (A2 * sin2));

            double num = Math.Sqrt((numRe * numRe) + (numIm * numIm));
            double den = Math.Sqrt((denRe * denRe) + (denIm * denIm));
            return den == 0d ? double.PositiveInfinity : num / den;
        }

        public double MagnitudeDbAt(double hz, double sampleRate)
            => 20d * Math.Log10(MagnitudeAt(hz, sampleRate));

        private static bool IsFiniteValue(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }

    /// <summary>
    /// Transposed direct form II state for one channel of one band. A struct on purpose: the
    /// processor holds a flat <c>BiquadState[channels * bands]</c> and indexes it, so there are no
    /// per-sample reference dereferences and nothing to allocate on the audio thread.
    /// </summary>
    public struct BiquadState
    {
        private float _z1;
        private float _z2;

        public void Reset()
        {
            _z1 = 0f;
            _z2 = 0f;
        }

        public float Process(in BiquadCoefficients c, float x)
        {
            float y = (c.B0 * x) + _z1;
            _z1 = (c.B1 * x) - (c.A1 * y) + _z2;
            _z2 = (c.B2 * x) - (c.A2 * y);
            return y;
        }

        /// <summary>
        /// Zeroes state that has gone non-finite (one NaN sample would otherwise make this section
        /// output NaN forever) or subnormal (a decaying tail below the float subnormal threshold
        /// costs orders of magnitude more per operation on x64 and buys nothing audible). Called
        /// once per buffer, not per sample. Returns true if it had to intervene on a non-finite
        /// value, which the caller reports as a diagnostic.
        /// </summary>
        public bool Sanitize()
        {
            bool poisoned = float.IsNaN(_z1) || float.IsInfinity(_z1) ||
                            float.IsNaN(_z2) || float.IsInfinity(_z2);
            if (poisoned)
            {
                Reset();
                return true;
            }

            const float DenormalFloor = 1e-18f;
            if (_z1 < DenormalFloor && _z1 > -DenormalFloor) _z1 = 0f;
            if (_z2 < DenormalFloor && _z2 > -DenormalFloor) _z2 = 0f;
            return false;
        }
    }
}
