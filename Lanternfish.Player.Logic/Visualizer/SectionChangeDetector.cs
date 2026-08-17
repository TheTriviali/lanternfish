using System;

namespace Lanternfish.Player.Logic.Visualizer
{
    /// <summary>
    /// Low-rate feature snapshot from the existing visualizer audio pipeline. This is
    /// deliberately renderer-agnostic so Dynamic selection can be trace-tested without
    /// creating another tap, FFT, timer, or Windows dependency.
    /// </summary>
    public readonly struct SectionFeatureSample
    {
        public SectionFeatureSample(
            float bass,
            float mid,
            float treble,
            float level,
            float shelfPosition,
            float shelfLevel,
            float shelfIndex,
            float shelfAge,
            float shelfJump,
            float punch)
        {
            Bass = bass;
            Mid = mid;
            Treble = treble;
            Level = level;
            ShelfPosition = shelfPosition;
            ShelfLevel = shelfLevel;
            ShelfIndex = shelfIndex;
            ShelfAge = shelfAge;
            ShelfJump = shelfJump;
            Punch = punch;
        }

        public float Bass { get; }
        public float Mid { get; }
        public float Treble { get; }
        public float Level { get; }
        public float ShelfPosition { get; }
        public float ShelfLevel { get; }
        public float ShelfIndex { get; }
        public float ShelfAge { get; }
        public float ShelfJump { get; }
        public float Punch { get; }
    }

    /// <summary>
    /// Detects confirmed musical-regime changes from the AudioPipeline features already
    /// computed for scenes. A ShelfJump is itself the ShelfAnalyzer's delayed, sustained
    /// confirmation; the parallel spectral path requires a stable shift for several low-rate
    /// samples and explicitly rejects punchy one-frame transients.
    /// </summary>
    public sealed class SectionChangeDetector
    {
        public static readonly TimeSpan StartupSuppression = TimeSpan.FromSeconds(10);

        private bool _hasBaseline;
        private float _bass;
        private float _mid;
        private float _treble;
        private float _level;
        private float _sustainedSeconds;
        private bool _jumpActive;

        public void Reset()
        {
            _hasBaseline = false;
            _sustainedSeconds = 0;
            _jumpActive = false;
        }

        public bool Update(
            SectionFeatureSample sample,
            float deltaSeconds,
            TimeSpan trackPosition,
            VisualizerSensitivity sensitivity)
        {
            if (deltaSeconds < 0) deltaSeconds = 0;
            if (deltaSeconds > 0.5f) deltaSeconds = 0.5f;

            if (!_hasBaseline)
            {
                SetBaseline(sample);
                return false;
            }

            if (trackPosition < StartupSuppression)
            {
                Follow(sample, deltaSeconds, 0.65f);
                _sustainedSeconds = 0;
                return false;
            }

            Thresholds(sensitivity, out float jumpThreshold, out float regimeThreshold,
                out float requiredSeconds);

            // ShelfAnalyzer commits only after a candidate level has remained stable. ShelfAge
            // keeps this event edge-triggered even though ShelfJump decays over several frames.
            float jumpMagnitude = Math.Abs(sample.ShelfJump);
            if (jumpMagnitude < jumpThreshold * 0.5f || sample.ShelfAge > 2.5f)
                _jumpActive = false;
            if (jumpMagnitude >= jumpThreshold && sample.ShelfAge <= 2.5f && !_jumpActive)
            {
                _jumpActive = true;
                SetBaseline(sample);
                return true;
            }

            float total = Math.Max(0.0001f, sample.Bass + sample.Mid + sample.Treble);
            float bass = sample.Bass / total;
            float mid = sample.Mid / total;
            float treble = sample.Treble / total;
            float baselineTotal = Math.Max(0.0001f, _bass + _mid + _treble);
            float spectralDelta =
                Math.Abs(bass - (_bass / baselineTotal)) +
                Math.Abs(mid - (_mid / baselineTotal)) +
                Math.Abs(treble - (_treble / baselineTotal));
            float levelDelta = Math.Abs(sample.Level - _level);
            float shelfDelta = Math.Abs(sample.ShelfLevel - _level) * 0.35f;
            float regimeDelta = spectralDelta + (levelDelta * 0.55f) + shelfDelta;

            // Punch is explicitly a transient feature. A large one may accompany a real
            // boundary, but ShelfAnalyzer will confirm that boundary through ShelfJump; the
            // spectral fallback must not turn a single snare hit into a scene change.
            if (regimeDelta >= regimeThreshold && sample.Punch < 0.72f)
                _sustainedSeconds += deltaSeconds;
            else
                _sustainedSeconds = Math.Max(0, _sustainedSeconds - (deltaSeconds * 1.75f));

            Follow(sample, deltaSeconds, 0.10f);
            if (_sustainedSeconds < requiredSeconds) return false;

            SetBaseline(sample);
            return true;
        }

        private void SetBaseline(SectionFeatureSample sample)
        {
            _bass = sample.Bass;
            _mid = sample.Mid;
            _treble = sample.Treble;
            _level = sample.Level;
            _hasBaseline = true;
            _sustainedSeconds = 0;
        }

        private void Follow(SectionFeatureSample sample, float deltaSeconds, float speed)
        {
            float amount = Math.Min(1f, deltaSeconds * speed);
            _bass += (sample.Bass - _bass) * amount;
            _mid += (sample.Mid - _mid) * amount;
            _treble += (sample.Treble - _treble) * amount;
            _level += (sample.Level - _level) * amount;
        }

        private static void Thresholds(
            VisualizerSensitivity sensitivity,
            out float jumpThreshold,
            out float regimeThreshold,
            out float requiredSeconds)
        {
            switch (sensitivity)
            {
                case VisualizerSensitivity.Conservative:
                    jumpThreshold = 0.045f;
                    regimeThreshold = 0.58f;
                    requiredSeconds = 1.35f;
                    break;
                case VisualizerSensitivity.Eager:
                    jumpThreshold = 0.018f;
                    regimeThreshold = 0.34f;
                    requiredSeconds = 0.65f;
                    break;
                default:
                    jumpThreshold = 0.028f;
                    regimeThreshold = 0.44f;
                    requiredSeconds = 0.95f;
                    break;
            }
        }
    }
}
