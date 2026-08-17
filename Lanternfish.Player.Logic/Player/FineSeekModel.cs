using System;

namespace Lanternfish.Player.Logic.Player
{
    /// <summary>
    /// Pure Fine Seek preview state (Player vNext spec §5.2). Fine Seek is a *preview*
    /// gesture: nudges move a candidate position only, and exactly one seek is issued when
    /// the user commits. That is what satisfies the spec's "preview changes do not issue a
    /// seek on every repeat; throttle/coalesce, then commit once" — coalescing falls out of
    /// the model rather than needing a timer, because nothing is sent until <see cref="Commit"/>.
    ///
    /// ⚠ Two clamping rules are copied deliberately from <c>PlaybackEngine.Seek</c>/<c>SeekTo</c>
    /// rather than from the spec's plainer "clamp to [0, NaturalDuration]", because the engine's
    /// behavior is the load-bearing one:
    ///
    /// 1. The ceiling parks <see cref="EndGuard"/> short of the end. Seeking to exactly
    ///    NaturalDuration does not "stop at the end", it ENDS the track — and on the last queue
    ///    item that ends the whole list. A scrub gesture must not be a stop gesture. The preview
    ///    therefore shows the same ceiling the engine will actually honour, so the number on
    ///    screen is not a lie about where playback will land.
    /// 2. When duration is unknown, forward nudges are REFUSED rather than applied unbounded.
    ///    NaturalDuration reads Zero transiently while seeking/rebuffering, so "do I know enough
    ///    to clamp?" must choose between clamp and refuse — never between clamp and proceed.
    ///    Backward is always safe and stays allowed.
    /// </summary>
    public sealed class FineSeekModel
    {
        /// <summary>D-pad left/right step (spec §5.2).</summary>
        public static readonly TimeSpan FineStep = TimeSpan.FromMilliseconds(500);

        /// <summary>LB/RB step (spec §5.2).</summary>
        public static readonly TimeSpan CoarseStep = TimeSpan.FromSeconds(5);

        /// <summary>Matches <c>PlaybackEngine.EndOfTrackGuard</c>. Keep the two in agreement.</summary>
        public static readonly TimeSpan DefaultEndGuard = TimeSpan.FromMilliseconds(500);

        private TimeSpan _preview;

        public FineSeekModel(TimeSpan entryPosition, TimeSpan duration, TimeSpan? endGuard = null)
        {
            EndGuard = endGuard ?? DefaultEndGuard;
            Duration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
            EntryPosition = Clamp(entryPosition);
            _preview = EntryPosition;
        }

        /// <summary>Position when the overlay opened; <see cref="Cancel"/> returns here.</summary>
        public TimeSpan EntryPosition { get; }

        public TimeSpan Duration { get; }

        public TimeSpan EndGuard { get; }

        /// <summary>The candidate position. No seek has been issued for this value.</summary>
        public TimeSpan PreviewPosition => _preview;

        /// <summary>False while duration is unknown, which refuses forward movement.</summary>
        public bool HasKnownDuration => Duration > TimeSpan.Zero;

        /// <summary>True once the preview has moved off the entry position.</summary>
        public bool IsDirty => _preview != EntryPosition;

        /// <summary>
        /// The highest position this model will ever preview or commit. Zero-floored so a
        /// track shorter than the guard cannot produce a negative ceiling.
        /// </summary>
        public TimeSpan Ceiling
        {
            get
            {
                if (!HasKnownDuration) return TimeSpan.MaxValue;
                var ceiling = Duration - EndGuard;
                return ceiling < TimeSpan.Zero ? TimeSpan.Zero : ceiling;
            }
        }

        /// <summary>
        /// Moves the preview by <paramref name="delta"/>. Returns true when the preview
        /// actually changed, so a caller can skip re-announcing an unchanged value at a
        /// clamped boundary.
        /// </summary>
        public bool Nudge(TimeSpan delta)
        {
            // Fail closed: with no known duration there is no safe forward target, so do not
            // invent one. Backward remains safe because zero is always a valid floor.
            if (delta > TimeSpan.Zero && !HasKnownDuration) return false;

            var next = Clamp(_preview + delta);
            if (next == _preview) return false;
            _preview = next;
            return true;
        }

        /// <summary>A: the single position to seek to, after which the overlay closes.</summary>
        public TimeSpan Commit() => _preview;

        /// <summary>B: discards the preview and reports the position to restore.</summary>
        public TimeSpan Cancel()
        {
            _preview = EntryPosition;
            return EntryPosition;
        }

        private TimeSpan Clamp(TimeSpan value)
        {
            if (value < TimeSpan.Zero) return TimeSpan.Zero;
            if (!HasKnownDuration) return value;
            var ceiling = Ceiling;
            return value > ceiling ? ceiling : value;
        }
    }
}
