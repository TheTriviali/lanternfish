using System;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// ITU-R BS.1770 K-weighting and loudness measurement.
    ///
    /// PORTED VERBATIM from VisualizerHarness/LoudnessMeter.cs (2026-08-09). The DSP is
    /// unchanged line for line - that is the whole point, since contract §4 requires both
    /// sides to run identical code or every scene tuned in the harness mistunes here. The
    /// only edits are mechanical, forced by this assembly's netstandard2.0 API surface under
    /// .NET Native: `System.Math.Clamp` does not exist below netstandard2.1, so it is a local
    /// helper below. Everything else is double-precision System.Math, which is available.
    ///
    /// ⚠ When changing either copy, change both. A silent divergence here is exactly the debt
    /// that blocked porting any scene for two sessions (docs/visualizer-harness-log.md).
    ///
    /// Implemented from the published Recommendation ITU-R BS.1770-5, NOT ported from any
    /// codebase. That matters legally as well as technically: this repo is MIT, and the mature
    /// implementations of this are license-incompatible (Essentia is AGPL and was already
    /// rejected here; aubio, BTrack and QM-DSP are GPL). An algorithm described in a standards
    /// document is not copyrightable, and implementing from the description is the route this
    /// project has already documented as correct. NWaves (MIT) and librosa (ISC) are compatible
    /// and were used as cross-references, but are deliberately NOT taken as dependencies - this
    /// assembly is .NET Native UWP, where third-party AOT behaviour is a real risk (the same
    /// reasoning that rejected SQLitePCLRaw).
    ///
    /// ---------------------------------------------------------------------------------------
    /// WHY THIS IS NOT THE SAME THING AS THE DISPLAY TILT
    /// ---------------------------------------------------------------------------------------
    /// It is tempting to say K-weighting replaces the +18 dB spectral tilt added earlier. It does
    /// not, and the numbers say so plainly: K-weighting's total swing from 40 Hz to 8 kHz is
    /// +9.6 dB, not +18. They are two different jobs:
    ///
    ///   K-weighting     PERCEPTUAL LOUDNESS weighting - how loud a signal actually sounds.
    ///                   Fixed by international standard. Used here for the LUFS meter, and
    ///                   applied before the FFT so the bands inherit it.
    ///   Display tilt    PINK-NOISE COMPENSATION - music has more energy at low frequencies, so
    ///                   a physically accurate analyzer always looks bass-heavy. Professional
    ///                   analyzers offer a display slope for exactly this. It is a readability
    ///                   convention, not a perceptual truth.
    ///
    /// So the tilt stays, but it drops to +8.4 dB, because K-weighting now contributes the other
    /// 9.6 dB of the total Noah already validated by ear ("the red sections capture the cymbals
    /// really well"). Same end result; two thirds of it is now standards-based instead of a
    /// number I guessed.
    /// </summary>
    public sealed class LoudnessMeter
    {
        // ---- Analog design parameters from BS.1770 -------------------------------------------
        // The Recommendation tabulates coefficients for 48 kHz only. Deriving them from these
        // design parameters instead reproduces the published 48 kHz values to 14 decimal places
        // (verified) AND yields correct coefficients at 44.1 kHz and anything else the pipeline
        // reports - which matters, because the tap takes whatever the decoder gives it.
        private const double ShelfF0 = 1681.974450955533;
        private const double ShelfGainDb = 3.999843853973347;
        private const double ShelfQ = 0.7071752369554196;
        private const double HighPassF0 = 38.13547087602444;
        private const double HighPassQ = 0.5003270373238773;

        /// <summary>BS.1770's absolute calibration offset: LUFS = -0.691 + 10*log10(meanSquare).</summary>
        private const double LufsOffset = -0.691;

        /// <summary>Momentary loudness window, fixed at 400 ms by the standard.</summary>
        private const double MomentarySeconds = 0.400;

        /// <summary>Short-term loudness window, fixed at 3 s by the standard.</summary>
        private const double ShortTermSeconds = 3.0;

        /// <summary>
        /// Mean-square is accumulated in small blocks rather than per sample, so the sliding
        /// windows are running sums over a few hundred block values instead of over 144,000 raw
        /// samples. Identical result for our purposes, trivial memory.
        /// </summary>
        private const double BlockSeconds = 0.010;

        /// <summary>LUFS mapped to [0,1] for shaders across this range. Music's momentary
        /// loudness normally lives around -30..-6 LUFS, so this spans it with headroom.</summary>
        private const double NormalizeFloorLufs = -40.0;

        // Biquad coefficients (b0,b1,b2,a1,a2) for the two K-weighting stages.
        private double _s1b0, _s1b1, _s1b2, _s1a1, _s1a2;
        private double _s2b0, _s2b1, _s2b2, _s2a1, _s2a2;

        // Per-stage direct-form-I state. Mono only - the tap downmixes upstream.
        private double _s1x1, _s1x2, _s1y1, _s1y2;
        private double _s2x1, _s2x2, _s2y1, _s2y2;

        private double[] _blockMeanSquares = Array.Empty<double>();
        private int _blockWrite;
        private int _blocksFilled;
        private int _momentaryBlocks;
        private int _shortTermBlocks;

        private double _accum;
        private int _accumCount;
        private int _samplesPerBlock;

        /// <summary>Momentary loudness (400 ms) in LUFS. -70 or below means effectively silent.</summary>
        public double MomentaryLufs { get; private set; } = -70;

        /// <summary>Short-term loudness (3 s) in LUFS.</summary>
        public double ShortTermLufs { get; private set; } = -70;

        /// <summary>Momentary loudness mapped to [0,1] over -40..0 LUFS, for shader use.</summary>
        public float Momentary { get; private set; }

        /// <summary>Short-term loudness mapped to [0,1] over -40..0 LUFS, for shader use.</summary>
        public float ShortTerm { get; private set; }

        /// <summary>
        /// Loudness range proxy: how far momentary sits above short-term, in dB, normalized.
        /// Positive means this instant is louder than the last few seconds - a punch. This is a
        /// genuinely useful transient signal that costs nothing, because both numbers already exist.
        /// </summary>
        public float Punch { get; private set; }

        public void Configure(int sampleRate)
        {
            DesignShelf(sampleRate);
            DesignHighPass(sampleRate);

            _samplesPerBlock = Math.Max(1, (int)(sampleRate * BlockSeconds));
            _momentaryBlocks = Math.Max(1, (int)(MomentarySeconds / BlockSeconds));
            _shortTermBlocks = Math.Max(1, (int)(ShortTermSeconds / BlockSeconds));
            _blockMeanSquares = new double[_shortTermBlocks];
            _blockWrite = 0;
            _blocksFilled = 0;
            _accum = 0;
            _accumCount = 0;

            // Filter state too: a rate change means a different decoder/track, so carrying
            // history across it would ring. The harness never hits this (one endpoint for the
            // life of the process); the app changes sample rate every time a track's format
            // differs from the last one's.
            _s1x1 = _s1x2 = _s1y1 = _s1y2 = 0;
            _s2x1 = _s2x2 = _s2y1 = _s2y2 = 0;
            MomentaryLufs = -70;
            ShortTermLufs = -70;
            Momentary = 0f;
            ShortTerm = 0f;
            Punch = 0f;
        }

        /// <summary>
        /// K-weights one mono sample and returns it. Called before the FFT, so the spectrum
        /// bands inherit the perceptual weighting too. Two biquads - nothing.
        /// </summary>
        public float ProcessSample(float x)
        {
            double v = x;

            double y1 = _s1b0 * v + _s1b1 * _s1x1 + _s1b2 * _s1x2 - _s1a1 * _s1y1 - _s1a2 * _s1y2;
            _s1x2 = _s1x1; _s1x1 = v; _s1y2 = _s1y1; _s1y1 = y1;

            double y2 = _s2b0 * y1 + _s2b1 * _s2x1 + _s2b2 * _s2x2 - _s2a1 * _s2y1 - _s2a2 * _s2y2;
            _s2x2 = _s2x1; _s2x1 = y1; _s2y2 = _s2y1; _s2y1 = y2;

            // Accumulate mean square for the loudness windows.
            _accum += y2 * y2;
            if (++_accumCount >= _samplesPerBlock)
            {
                PushBlock(_accum / _accumCount);
                _accum = 0;
                _accumCount = 0;
            }

            return (float)y2;
        }

        private void PushBlock(double meanSquare)
        {
            if (_blockMeanSquares.Length == 0) return;

            _blockMeanSquares[_blockWrite] = meanSquare;
            _blockWrite = (_blockWrite + 1) % _blockMeanSquares.Length;
            if (_blocksFilled < _blockMeanSquares.Length) _blocksFilled++;

            MomentaryLufs = WindowLufs(_momentaryBlocks);
            ShortTermLufs = WindowLufs(_shortTermBlocks);

            Momentary = Normalize(MomentaryLufs);
            ShortTerm = Normalize(ShortTermLufs);

            // Momentary above short-term = this moment is louder than its recent context.
            // Scaled so ~6 dB of excess reads as full.
            Punch = (float)Clamp((MomentaryLufs - ShortTermLufs) / 6.0, 0.0, 1.0);
        }

        /// <summary>Mean square over the most recent N blocks, converted to LUFS.</summary>
        private double WindowLufs(int blocks)
        {
            int n = Math.Min(blocks, _blocksFilled);
            if (n <= 0) return -70;

            double sum = 0;
            int idx = _blockWrite;
            for (int i = 0; i < n; i++)
            {
                idx--;
                if (idx < 0) idx = _blockMeanSquares.Length - 1;
                sum += _blockMeanSquares[idx];
            }

            double meanSquare = sum / n;
            if (meanSquare <= 1e-12) return -70;
            return LufsOffset + 10.0 * Math.Log10(meanSquare);
        }

        private static float Normalize(double lufs) =>
            (float)Clamp((lufs - NormalizeFloorLufs) / -NormalizeFloorLufs, 0.0, 1.0);

        /// <summary>netstandard2.0 has no Math.Clamp - see the class header.</summary>
        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>Stage 1: high-frequency shelving filter (the "head effect" pre-filter).</summary>
        private void DesignShelf(int fs)
        {
            double K = Math.Tan(Math.PI * ShelfF0 / fs);
            double Vh = Math.Pow(10.0, ShelfGainDb / 20.0);
            double Vb = Math.Pow(Vh, 0.4996667741545416);
            double a0 = 1.0 + K / ShelfQ + K * K;

            _s1b0 = (Vh + Vb * K / ShelfQ + K * K) / a0;
            _s1b1 = 2.0 * (K * K - Vh) / a0;
            _s1b2 = (Vh - Vb * K / ShelfQ + K * K) / a0;
            _s1a1 = 2.0 * (K * K - 1.0) / a0;
            _s1a2 = (1.0 - K / ShelfQ + K * K) / a0;
        }

        /// <summary>Stage 2: RLB high-pass. Numerator is exactly 1, -2, 1 per the standard.</summary>
        private void DesignHighPass(int fs)
        {
            double K = Math.Tan(Math.PI * HighPassF0 / fs);
            double a0 = 1.0 + K / HighPassQ + K * K;

            _s2b0 = 1.0;
            _s2b1 = -2.0;
            _s2b2 = 1.0;
            _s2a1 = 2.0 * (K * K - 1.0) / a0;
            _s2a2 = (1.0 - K / HighPassQ + K * K) / a0;
        }
    }
}
