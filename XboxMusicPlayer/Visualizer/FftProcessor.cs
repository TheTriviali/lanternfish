using System;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// Iterative radix-2 FFT with everything precomputed at construction: Hann window,
    /// bit-reversal permutation, twiddle tables, work buffers. Process() performs ZERO
    /// heap allocations — this runs every render tick (up to 60fps) and on an Xbox One
    /// era Jaguar core we cannot afford per-frame GC pressure. (The recursive FFT in
    /// SpectrumTap.cs allocates O(n log n) arrays per call; fine for a one-off evaluation
    /// harness, wrong for a steady-state render loop. This replaces it for real use.)
    ///
    /// Deliberately no NuGet DSP dependency — keeps the .NET Native compile surface
    /// boring, and a visualizer needs nothing a textbook FFT doesn't provide.
    /// </summary>
    public sealed class FftProcessor
    {
        private readonly int _size;
        private readonly float[] _window;   // Hann
        private readonly int[] _bitrev;
        private readonly float[] _cos;      // cos(2πk/size), k in [0, size/2)
        private readonly float[] _sin;      // sin(2πk/size)
        private readonly float[] _re;
        private readonly float[] _im;
        private readonly float _outputScale;

        public FftProcessor(int size)
        {
            if (size < 2 || (size & (size - 1)) != 0)
                throw new ArgumentException("FFT size must be a power of two.", nameof(size));

            _size = size;
            _outputScale = 2f / size; // window-agnostic amplitude normalization, good enough for display

            _window = new float[size];
            for (int i = 0; i < size; i++)
                _window[i] = 0.5f * (1f - (float)Math.Cos(2 * Math.PI * i / (size - 1)));

            _bitrev = new int[size];
            int bits = 0;
            for (int s = size; s > 1; s >>= 1) bits++;
            for (int i = 0; i < size; i++)
            {
                int r = 0, v = i;
                for (int b = 0; b < bits; b++) { r = (r << 1) | (v & 1); v >>= 1; }
                _bitrev[i] = r;
            }

            _cos = new float[size / 2];
            _sin = new float[size / 2];
            for (int k = 0; k < size / 2; k++)
            {
                _cos[k] = (float)Math.Cos(2 * Math.PI * k / size);
                _sin[k] = (float)Math.Sin(2 * Math.PI * k / size);
            }

            _re = new float[size];
            _im = new float[size];
        }

        /// <summary>
        /// Windows <paramref name="samples"/> (length must equal the constructed size),
        /// transforms, and writes linear magnitude into <paramref name="magnitudesOut"/>
        /// (length must be size/2). Not thread-safe — one instance per consumer.
        /// </summary>
        public void Process(float[] samples, float[] magnitudesOut)
        {
            if (samples.Length != _size) throw new ArgumentException("Wrong input length.", nameof(samples));
            if (magnitudesOut.Length != _size / 2) throw new ArgumentException("Wrong output length.", nameof(magnitudesOut));

            // Window + bit-reversal permutation in one pass.
            for (int i = 0; i < _size; i++)
            {
                int j = _bitrev[i];
                _re[j] = samples[i] * _window[i];
                _im[j] = 0f;
            }

            // In-place butterflies. Twiddle for stage length `len` at index k is
            // e^(-2πi·k/len) = tables[k * (size/len)].
            for (int len = 2; len <= _size; len <<= 1)
            {
                int half = len >> 1;
                int stride = _size / len;
                for (int block = 0; block < _size; block += len)
                {
                    for (int k = 0; k < half; k++)
                    {
                        int tw = k * stride;
                        float wr = _cos[tw];
                        float wi = -_sin[tw];
                        int a = block + k;
                        int b = a + half;
                        float tr = _re[b] * wr - _im[b] * wi;
                        float ti = _re[b] * wi + _im[b] * wr;
                        _re[b] = _re[a] - tr;
                        _im[b] = _im[a] - ti;
                        _re[a] += tr;
                        _im[a] += ti;
                    }
                }
            }

            for (int i = 0; i < magnitudesOut.Length; i++)
            {
                magnitudesOut[i] = _outputScale *
                    (float)Math.Sqrt(_re[i] * _re[i] + _im[i] * _im[i]);
            }
        }
    }
}
