using System;

namespace Lanternfish.Visualizer
{
    /// <summary>
    /// SECTION-LEVEL DYNAMICS ("loudness shelves"), from Noah's observation: "many songs have
    /// distinct sections with distinct loudness shelves - oftentimes an even multiple of 2 bars
    /// will be around a certain range of volume, until something like a beat drop where the
    /// volume increases."
    ///
    /// PORTED VERBATIM from VisualizerHarness/ShelfAnalyzer.cs (2026-08-09). The only edits are
    /// mechanical, forced by this assembly's netstandard2.0 API surface under .NET Native:
    /// `MathF` does not exist below netstandard2.1 and neither does `Math.Clamp`, so those are
    /// `(float)Math.*` and a local helper respectively. No constant, no branch and no ordering
    /// differs. ⚠ When changing either copy, change both.
    ///
    /// That observation is exactly right, and the useful data is not the plateau itself but WHERE
    /// THE CURRENT MOMENT SITS RELATIVE TO IT. A visualizer driven by absolute loudness is dull
    /// in a quiet verse and saturated in a chorus; one driven by shelf-relative loudness has full
    /// expressive range in both, and a drop becomes a discrete EVENT rather than just "everything
    /// got brighter".
    ///
    /// ---------------------------------------------------------------------------------------
    /// WHY A DECAYING HISTOGRAM, and not an average or a median
    /// ---------------------------------------------------------------------------------------
    /// A song that alternates a quiet verse with a loud chorus has a BIMODAL loudness
    /// distribution. Any single-value tracker - mean, median, percentile - reports a number
    /// somewhere between the two, i.e. a level the song never actually plays at, and it drifts
    /// continuously rather than stepping.
    ///
    /// A histogram with exponential decay keeps the whole distribution. Each section accumulates
    /// mass into its own bin range, so the shelves literally ARE the local maxima ("modes") of
    /// that histogram. Cost is 32 floats, one decay pass and one scan per 60Hz step: nothing.
    ///
    /// ---------------------------------------------------------------------------------------
    /// WHAT THIS DELIBERATELY DOES NOT DO
    /// ---------------------------------------------------------------------------------------
    /// No tempo, beat or bar tracking. Noah noted sections tend to be even multiples of 2 bars,
    /// which is true, but real-time downbeat detection is a substantially harder and much less
    /// reliable problem (onset-flux autocorrelation, ambiguous on sparse or rubato material).
    /// Nothing here needs it: shelves are found from loudness alone. A bar grid would only make
    /// transitions QUANTIZED, which is polish on top, not foundation underneath - so the two are
    /// kept uncoupled deliberately, and beat tracking remains a separate open question.
    /// </summary>
    public sealed class ShelfAnalyzer
    {
        private const int BinCount = 32;

        /// <summary>
        /// Histogram half-life. Long enough that a verse is still remembered through a chorus
        /// (so both read as shelves simultaneously), short enough to forget a previous song.
        /// </summary>
        private const float HistoryHalfLifeSeconds = 25f;

        /// <summary>
        /// A bin must hold at least this fraction of total mass to count as a shelf. Filters out
        /// the smear left by transitions between real sections.
        /// </summary>
        private const float ModeMassThreshold = 0.035f;

        private const int MaxShelves = 4;

        /// <summary>
        /// How long the nearest-shelf decision must disagree with the current one before a
        /// transition is committed. Prevents a single loud bar from registering as a new section.
        /// </summary>
        private const float TransitionHoldSeconds = 0.30f;

        /// <summary>Time constant for the level used to DECIDE which shelf we are on - not for
        /// the level reported to scenes. Roughly a bar at common tempos.</summary>
        private const float SectionLevelRate = 1.4f;

        /// <summary>
        /// Minimum time between committed transitions. Without this the analyzer fires REPEATEDLY
        /// on a single musical boundary: as the section level slews toward its new plateau it
        /// passes through the intermediate modes and commits at each one. Simulation against a
        /// synthetic six-section track produced 13 events for 5 real boundaries before this
        /// existed, in bursts about a second apart. Musically safe - sections do not change twice
        /// inside two seconds.
        /// </summary>
        private const float TransitionRefractorySeconds = 2.0f;

        /// <summary>
        /// A step smaller than this is a wobble in the detector, not a section change. Catches the
        /// small trailing steps that follow a big one as the histogram settles.
        /// </summary>
        private const float MinimumJump = 0.08f;

        /// <summary>ShelfJump is an event pulse, not a state; it decays back to zero this fast.</summary>
        private const float JumpDecayRate = 0.8f;

        private readonly float[] _hist = new float[BinCount];
        private readonly float[] _smooth = new float[BinCount];
        private readonly float[] _shelfLevels = new float[MaxShelves];
        private int _shelfCount;

        private float _sectionLevel;         // medium-smoothed level, drives shelf identification
        private int _currentShelf = -1;      // index into _shelfLevels
        private int _candidateShelf = -1;
        private float _candidateHeld;
        private float _lastShelfLevel;
        private float _refractory;

        // ---- Outputs, all consumed by SceneConstants ----------------------------------------

        /// <summary>Loudness of the shelf currently occupied, [0,1].</summary>
        public float ShelfLevel { get; private set; }

        /// <summary>
        /// Where the instantaneous level sits within the current shelf's spread, [0,1]. THE
        /// expressive signal: it uses the full range in a quiet verse and in a loud chorus alike.
        /// </summary>
        public float ShelfPos { get; private set; }

        /// <summary>
        /// Rank of the current shelf among those detected, normalized so 0 = the quietest shelf
        /// this song uses and 1 = the loudest. Effectively "how intense is this section, for this
        /// song" - which is the verse/chorus distinction as a number.
        /// </summary>
        public float ShelfIndex { get; private set; }

        /// <summary>Seconds since the last committed shelf change. Unbounded; for building tension.</summary>
        public float ShelfAge { get; private set; }

        /// <summary>
        /// Signed size of the most recent shelf change, decaying back to 0 over ~1s. Positive is
        /// a drop/lift, negative a breakdown. This is an impulse to trigger on, not a state.
        /// </summary>
        public float ShelfJump { get; private set; }

        /// <summary>
        /// Distance from the current level up to the next shelf above, [0,1]; 0 when already on
        /// the loudest. Lets a scene anticipate rather than only react.
        /// </summary>
        public float Headroom { get; private set; }

        /// <summary>Read-only view of the smoothed histogram, for the debug scene.</summary>
        public float[] Histogram => _smooth;

        /// <summary>
        /// One fixed 60Hz step. <paramref name="level"/> is the pipeline's post-smoothing Level.
        /// </summary>
        public void Step(float level, float dtSeconds)
        {
            level = Clamp(level, 0f, 1f);

            // ---- 1. Accumulate into the decaying histogram ---------------------------------
            float decay = (float)Math.Pow(0.5, dtSeconds / HistoryHalfLifeSeconds);
            for (int i = 0; i < BinCount; i++) _hist[i] *= decay;

            // Deposit across three bins rather than one, so a level sitting exactly on a bin
            // boundary doesn't flicker between two shelves.
            float pos = level * (BinCount - 1);
            // Math.Round's default is MidpointRounding.ToEven, which is also MathF.Round's
            // default - so this matches the harness. Do not "fix" it to AwayFromZero.
            int centre = ClampInt((int)Math.Round((double)pos), 0, BinCount - 1);
            _hist[centre] += 0.5f;
            if (centre > 0) _hist[centre - 1] += 0.25f;
            if (centre < BinCount - 1) _hist[centre + 1] += 0.25f;

            // ---- 2. Spatially smooth, then find modes --------------------------------------
            float total = 0f;
            for (int i = 0; i < BinCount; i++)
            {
                float a = _hist[Math.Max(i - 1, 0)];
                float b = _hist[i];
                float c = _hist[Math.Min(i + 1, BinCount - 1)];
                _smooth[i] = (a + 2f * b + c) * 0.25f;
                total += _smooth[i];
            }

            _shelfCount = 0;
            if (total > 1e-4f)
            {
                float threshold = total * ModeMassThreshold;
                for (int i = 0; i < BinCount && _shelfCount < MaxShelves; i++)
                {
                    float b = _smooth[i];
                    if (b < threshold) continue;

                    float prev = i > 0 ? _smooth[i - 1] : 0f;
                    float next = i < BinCount - 1 ? _smooth[i + 1] : 0f;
                    // Local maximum; >= on one side so a flat top still registers exactly once.
                    if (b >= prev && b > next)
                        _shelfLevels[_shelfCount++] = i / (float)(BinCount - 1);
                }
            }

            // ---- 3. Decide which shelf we are on -------------------------------------------
            // Uses a medium-smoothed level so a single kick cannot move sections.
            _sectionLevel += (1f - (float)Math.Exp(-SectionLevelRate * dtSeconds)) * (level - _sectionLevel);

            int nearest = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < _shelfCount; i++)
            {
                float d = Math.Abs(_shelfLevels[i] - _sectionLevel);
                if (d < bestDist) { bestDist = d; nearest = i; }
            }

            if (nearest >= 0)
            {
                if (_currentShelf < 0)
                {
                    // First lock-on: adopt immediately, but don't report it as a musical event.
                    _currentShelf = nearest;
                    _lastShelfLevel = _shelfLevels[nearest];
                    _candidateShelf = -1;
                    _candidateHeld = 0f;
                }
                else if (!SameShelf(nearest, _currentShelf))
                {
                    // Hysteresis: a candidate must persist before it becomes a transition.
                    if (nearest == _candidateShelf) _candidateHeld += dtSeconds;
                    else { _candidateShelf = nearest; _candidateHeld = 0f; }

                    if (_candidateHeld >= TransitionHoldSeconds)
                    {
                        float newLevel = _shelfLevels[nearest];
                        float delta = newLevel - _lastShelfLevel;

                        // Only REPORT a transition if it clears both gates; always adopt the new
                        // shelf either way, so the tracker keeps following the music even when
                        // the step itself wasn't worth announcing.
                        if (_refractory <= 0f && Math.Abs(delta) >= MinimumJump)
                        {
                            ShelfJump = delta;
                            ShelfAge = 0f;
                            _refractory = TransitionRefractorySeconds;
                        }

                        _lastShelfLevel = newLevel;
                        _currentShelf = nearest;
                        _candidateShelf = -1;
                        _candidateHeld = 0f;
                    }
                }
                else
                {
                    _candidateShelf = -1;
                    _candidateHeld = 0f;
                }
            }

            ShelfAge += dtSeconds;
            ShelfJump *= (float)Math.Exp(-JumpDecayRate * dtSeconds);
            if (_refractory > 0f) _refractory -= dtSeconds;

            // ---- 4. Derived outputs ---------------------------------------------------------
            if (_currentShelf >= 0 && _currentShelf < _shelfCount)
            {
                ShelfLevel = _shelfLevels[_currentShelf];

                // The shelf's span reaches halfway to its neighbours, so ShelfPos covers the
                // region this section actually occupies rather than a fixed arbitrary width.
                float lo = 0f, hi = 1f;
                for (int i = 0; i < _shelfCount; i++)
                {
                    if (i == _currentShelf) continue;
                    float other = _shelfLevels[i];
                    if (other < ShelfLevel) lo = Math.Max(lo, (ShelfLevel + other) * 0.5f);
                    else hi = Math.Min(hi, (ShelfLevel + other) * 0.5f);
                }
                // Floor the span so a cluster of near-identical shelves can't make ShelfPos a
                // divide-by-almost-zero and turn into a strobe.
                float span = Math.Max(hi - lo, 0.10f);
                ShelfPos = Clamp((level - lo) / span, 0f, 1f);

                ShelfIndex = _shelfCount > 1 ? _currentShelf / (float)(_shelfCount - 1) : 0f;

                float above = -1f;
                for (int i = 0; i < _shelfCount; i++)
                    if (_shelfLevels[i] > ShelfLevel && (above < 0f || _shelfLevels[i] < above))
                        above = _shelfLevels[i];
                Headroom = above < 0f ? 0f : Clamp(above - level, 0f, 1f);
            }
            else
            {
                // Nothing learned yet (first second or so): degrade to plain level so scenes
                // reading ShelfPos still look alive rather than frozen at zero.
                ShelfLevel = level;
                ShelfPos = level;
                ShelfIndex = 0f;
                Headroom = 0f;
            }
        }

        /// <summary>
        /// Modes are recomputed every step, so their INDEX is not stable across frames - a new
        /// mode appearing below the current one renumbers everything. Compare by level instead,
        /// within one bin's width. Comparing raw indices here caused phantom transitions.
        /// </summary>
        private bool SameShelf(int candidateIdx, int currentIdx)
        {
            if (candidateIdx < 0 || candidateIdx >= _shelfCount) return false;
            return Math.Abs(_shelfLevels[candidateIdx] - _lastShelfLevel) <= 1.5f / (BinCount - 1);
        }

        /// <summary>netstandard2.0 has no Math.Clamp - see the class header.</summary>
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        private static int ClampInt(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
