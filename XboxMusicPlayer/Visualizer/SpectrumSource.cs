using System;
using TrivialiVisualizerEffect; // project reference to the WinRT component — see AudioTapEffect.cs header

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// App-side consumer of the Path C tap: polls SampleBus, runs the FFT, and turns raw
    /// bins into something that actually looks good on screen — log-spaced frequency
    /// bands with dB scaling and attack/decay ballistics. The raw-FFT-bars look that
    /// plagues amateur visualizers comes from skipping exactly these three steps
    /// (linear bins over-represent treble, linear amplitude hides dynamics, unsmoothed
    /// frames strobe).
    ///
    /// Usage: create once, call Update() from your render tick (CompositionTarget.Rendering
    /// or a DispatcherTimer), read Bands. Update() returns false when there's no fresh
    /// audio (paused, tap not active, torn read) — keep drawing the previous frame; decay
    /// ballistics make that look like a natural fall-off rather than a freeze.
    ///
    /// Everything is preallocated; Update() does no heap allocation.
    /// </summary>
    public sealed class SpectrumSource
    {
        private const int WindowSize = 2048;         // ~43ms at 48kHz: good bass resolution, low latency
        private const float MinFrequencyHz = 40f;    // bottom of the lowest band
        private const float MaxFrequencyHz = 16000f; // top of the highest band (clamped to Nyquist)
        private const float FloorDb = -60f;          // maps to band value 0.0
        private const float AttackAlpha = 0.55f;     // fast rise — beats should hit instantly
        private const float DecayAlpha = 0.10f;      // slow fall — bars sink, not strobe

        private readonly FftProcessor _fft = new FftProcessor(WindowSize);
        private readonly float[] _samples = new float[WindowSize];
        private readonly float[] _magnitudes = new float[WindowSize / 2];
        private readonly float[] _bands;
        private readonly int[] _bandEdges; // BandCount+1 bin indices, log-spaced
        private int _configuredSampleRate;

        public int BandCount { get; }

        /// <summary>Smoothed band values in [0,1], low frequencies first. Read after Update().</summary>
        public float[] Bands => _bands;

        public SpectrumSource(int bandCount = 32)
        {
            if (bandCount < 4) throw new ArgumentOutOfRangeException(nameof(bandCount));
            BandCount = bandCount;
            _bands = new float[bandCount];
            _bandEdges = new int[bandCount + 1];
        }

        public bool Update()
        {
            int rate = SampleBus.SampleRateHz;
            if (rate <= 0) return false; // tap not active

            if (rate != _configuredSampleRate)
            {
                RebuildBandEdges(rate);
                _configuredSampleRate = rate;
            }

            if (SampleBus.FillLatest(_samples) == 0) return false; // not enough audio / torn read

            _fft.Process(_samples, _magnitudes);

            for (int b = 0; b < BandCount; b++)
            {
                // Average the magnitude across this band's bin range.
                int lo = _bandEdges[b];
                int hi = _bandEdges[b + 1]; // exclusive; RebuildBandEdges guarantees hi > lo
                float sum = 0f;
                for (int i = lo; i < hi; i++) sum += _magnitudes[i];
                float avg = sum / (hi - lo);

                // Linear → dB → [0,1]. The 1e-9 floor keeps log10 finite on silence.
                float db = 20f * (float)Math.Log10(avg + 1e-9f);
                float target = Clamp01((db - FloorDb) / -FloorDb);

                // Attack/decay ballistics.
                float current = _bands[b];
                float alpha = target > current ? AttackAlpha : DecayAlpha;
                _bands[b] = current + alpha * (target - current);
            }

            return true;
        }

        private void RebuildBandEdges(int sampleRate)
        {
            float nyquist = sampleRate / 2f;
            float fLo = MinFrequencyHz;
            float fHi = Math.Min(MaxFrequencyHz, nyquist * 0.95f);
            float binHz = (float)sampleRate / WindowSize;

            int previous = Math.Max(1, (int)(fLo / binHz)); // skip DC bin
            _bandEdges[0] = previous;
            for (int b = 1; b <= BandCount; b++)
            {
                float f = fLo * (float)Math.Pow(fHi / fLo, (double)b / BandCount);
                int edge = (int)(f / binHz);
                // Low bands can collapse to zero-width at coarse bin resolution — force
                // each band to own at least one bin so nothing divides by zero.
                if (edge <= previous) edge = previous + 1;
                if (edge > _magnitudes.Length) edge = _magnitudes.Length;
                _bandEdges[b] = edge;
                previous = edge;
            }
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
