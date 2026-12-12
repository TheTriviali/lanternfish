// Part of the TrivialiVisualizerEffect Windows Runtime Component project — see the
// header of AudioTapEffect.cs for project-setup requirements.
//
// SampleBus is the bridge between the audio pipeline thread (AudioTapEffect writes) and
// the app's render loop (SpectrumSource reads). Single-writer/single-reader, lock-free,
// allocation-free after construction:
//
//   audio thread:  WriteMixdown() — interleaved→mono average into a power-of-two ring,
//                  one Volatile.Write cursor publish per frame batch.
//   UI thread:     FillLatest()  — copies the most recent N samples out, then re-checks
//                  the cursor (seqlock-style). If the writer lapped us mid-copy the read
//                  is torn, so we report failure and the caller keeps its previous frame.
//                  A torn 60fps visualizer frame is invisible; a lock on the audio
//                  pipeline thread is not.
//
// Ring capacity 16384 mono samples = ~341ms at 48kHz — comfortably more than one
// 60fps/30fps render interval plus a 2048-sample analysis window.
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;

namespace TrivialiVisualizerEffect
{
    public static class SampleBus
    {
        private const int Capacity = 16384; // power of two — mask indexing below relies on it
        private const int Mask = Capacity - 1;

        private static readonly float[] _ring = new float[Capacity];
        private static long _writeCursor;   // total mono samples ever written
        private static int _sampleRateHz;   // 0 = no live tap
        private static int _channelCount;
        private static string? _lastError;  // diagnostic only — see ReportError
        private static int _negotiationCount;
        private static long _formatOwner;   // id of the effect instance whose format is published; 0 = none
        private static long _nextOwnerId;

        // Visibility is published by the app; the audio callback reads this before
        // touching the frame. Do not reset format or ring ownership on this transition.
        private static int _captureEnabled = 1;
        internal static bool CaptureEnabled => Volatile.Read(ref _captureEnabled) != 0;

        public static void SetCaptureEnabled(bool enabled)
            => Volatile.Write(ref _captureEnabled, enabled ? 1 : 0);

        /// <summary>0 until an effect instance is active; poll this before trusting FillLatest.</summary>
        public static int SampleRateHz => Volatile.Read(ref _sampleRateHz);

        public static int ChannelCount => Volatile.Read(ref _channelCount);

        /// <summary>
        /// Diagnostic only: message from the last exception ProcessFrame swallowed, or
        /// null if none yet this process. Cleared on the next successful SetEncodingProperties
        /// (i.e. the next time a track's tap actually starts clean). Temporary — see
        /// AudioTapEffect.ProcessFrame's header comment; remove once Phase 2 is proven.
        /// </summary>
        public static string? LastError => Volatile.Read(ref _lastError);

        /// <summary>
        /// Diagnostic only: how many times the pipeline has asked the effect what formats
        /// it supports. This separates the two failure modes that otherwise look identical
        /// from the app side (SampleRateHz stuck at 0):
        ///   0  → the component was never activated at all — WinRT string activation of
        ///        "TrivialiVisualizerEffect.AudioTapEffect" failed (packaging/registration).
        ///   >0 → activation works; the pipeline asked, disliked every format we offered,
        ///        and dropped the effect silently (effectOptional=true). Widen
        ///        SupportedEncodingProperties.
        /// Remove along with the rest of the Phase 2 diagnostics once the tap is proven.
        /// </summary>
        public static int NegotiationCount => Volatile.Read(ref _negotiationCount);

        internal static void NoteNegotiation() => Interlocked.Increment(ref _negotiationCount);

        /// <summary>
        /// A per-effect-instance identity, so a departing instance can only retract ITS OWN
        /// format. Never 0 — that value means "nobody owns the published format".
        /// </summary>
        internal static long NextOwnerId() => Interlocked.Increment(ref _nextOwnerId);

        internal static void PublishFormat(long ownerId, int sampleRateHz, int channelCount)
        {
            Volatile.Write(ref _lastError, null);
            Volatile.Write(ref _channelCount, channelCount);
            Volatile.Write(ref _formatOwner, ownerId);
            Volatile.Write(ref _sampleRateHz, sampleRateHz);
        }

        /// <summary>
        /// Retract the published format, but ONLY if <paramref name="ownerId"/> is still the
        /// instance that published it.
        ///
        /// ⚠ This compare-and-clear is the whole point, and an unconditional clear here was a
        /// real bug: SampleBus is a process-wide static while AudioTapEffect is instantiated
        /// PER PLAYBACK ITEM, and MediaPlaybackList pre-rolls the next item while the current
        /// one is still playing. So the ordering across a track change is routinely
        ///     new instance SetEncodingProperties  →  OLD instance Close
        /// and a Close that zeroed unconditionally stamped 0 over a live tap's format. Nothing
        /// republishes until the *next* track change, and ScenePresenter.PumpAudio gates its
        /// entire drain loop on SampleRateHz > 0 — so the visualizer went black mid-playback
        /// and stayed black for the rest of the process. Leaving and re-entering the Player
        /// could not fix it either: the renderer is per-page, this state is per-process, so a
        /// fresh presenter drew one frame and then starved exactly like the old one.
        /// </summary>
        internal static void ClearFormat(long ownerId)
        {
            if (Interlocked.CompareExchange(ref _formatOwner, 0, ownerId) != ownerId) return;
            Volatile.Write(ref _sampleRateHz, 0);
            Volatile.Write(ref _channelCount, 0);
        }

        /// <summary>
        /// Audio-thread side. ProcessFrame must never let an exception escape across the
        /// WinRT/COM boundary — the pipeline's response to that is undefined and, per the
        /// symptom that motivated this, can silently and permanently disable the effect
        /// for the rest of the MediaPlayer's life rather than just drop a frame. Call this
        /// from ProcessFrame's catch block instead of doing I/O there (this is Volatile-only,
        /// safe on the audio thread; a log write is not).
        /// </summary>
        internal static void ReportError(string message) => Volatile.Write(ref _lastError, message);

        /// <summary>Audio-thread side. Mixes interleaved float PCM down to mono into the ring.</summary>
        internal static unsafe void WriteMixdown(float* interleaved, int frames, int channels)
        {
            if (channels <= 0) return;
            long cursor = _writeCursor;
            float inv = 1f / channels;
            bool rejectedInvalidSample = false;
            for (int i = 0; i < frames; i++)
            {
                float sum = 0f;
                int baseIndex = i * channels;
                for (int c = 0; c < channels; c++)
                {
                    float sample = interleaved[baseIndex + c];

                    // A non-finite value would permanently poison AudioPipeline's stateful
                    // biquads: every later finite sample still produces NaN, so all scenes stay
                    // black until a new presenter/pipeline is constructed. Values outside this
                    // deliberately generous bound are not plausible decoded PCM either (normal
                    // float PCM is nominally -1..1 with modest overshoot), so fail closed to
                    // silence rather than allowing corrupt padding/data to reach the filters.
                    if (float.IsNaN(sample) || float.IsInfinity(sample) ||
                        sample < -8f || sample > 8f)
                    {
                        sample = 0f;
                        rejectedInvalidSample = true;
                    }

                    sum += sample;
                }
                _ring[(int)(cursor & Mask)] = sum * inv;
                cursor++;
            }

            if (rejectedInvalidSample)
                ReportError("Audio tap rejected invalid PCM samples.");

            // Single publish after the batch: readers never see a cursor ahead of data.
            Volatile.Write(ref _writeCursor, cursor);
        }

        /// <summary>
        /// App side. Total mono samples ever written, i.e. the cursor one past the newest
        /// sample. Pair it with <see cref="ReadFrom"/> to consume the stream CONTIGUOUSLY.
        ///
        /// FillLatest is the right call for an FFT-only consumer, which only ever wants "the
        /// newest N samples" and does not care that consecutive reads overlap. It is the WRONG
        /// call for anything with filter state: AudioPipeline's ITU-R BS.1770 meter is a pair of
        /// biquads and its loudness windows are defined over the continuous signal, so it must
        /// see every sample exactly once, in order. Hence this second, cursor-based path rather
        /// than a widened FillLatest.
        /// </summary>
        public static long WriteCursor => Volatile.Read(ref _writeCursor);

        /// <summary>
        /// App side. Copies samples from <paramref name="startCursor"/> forward, up to
        /// destination.Length of them, and returns how many were copied - 0 when the caller is
        /// already current.
        ///
        /// Returns -1 when <paramref name="startCursor"/> can no longer be served: the writer
        /// has lapped it (the caller stalled for more than the ring's ~341ms), the copy tore, or
        /// the cursor is ahead of the writer. The caller's only correct response is to resync to
        /// <see cref="WriteCursor"/> and accept the gap - the alternative would be handing a
        /// stateful consumer a discontinuity while telling it the stream was continuous.
        /// </summary>
        public static int ReadFrom(long startCursor, [WriteOnlyArray] float[] destination)
        {
            long end = Volatile.Read(ref _writeCursor);
            if (startCursor > end || end - startCursor > Capacity) return -1;

            long available = end - startCursor;
            int n = destination.Length < available ? destination.Length : (int)available;
            for (int i = 0; i < n; i++)
            {
                destination[i] = _ring[(int)((startCursor + i) & Mask)];
            }

            // Seqlock re-check, same rule as FillLatest: if the writer advanced past
            // (startCursor + Capacity) during the copy, part of what we read was overwritten.
            long endAfter = Volatile.Read(ref _writeCursor);
            return endAfter - startCursor > Capacity ? -1 : n;
        }

        /// <summary>
        /// App side. Fills <paramref name="destination"/> with the most recent
        /// destination.Length mono samples. Returns the number of samples written:
        /// destination.Length on success, 0 if there isn't enough audio yet or the
        /// writer overwrote the window mid-copy (keep your previous frame and retry
        /// next tick). destination.Length must be &lt; ring capacity (16384).
        /// </summary>
        public static int FillLatest([WriteOnlyArray] float[] destination)
        {
            int n = destination.Length;
            long end = Volatile.Read(ref _writeCursor);
            if (end < n) return 0;

            long start = end - n;
            for (int i = 0; i < n; i++)
            {
                destination[i] = _ring[(int)((start + i) & Mask)];
            }

            // Seqlock re-check: if the writer advanced past (start + Capacity) during the
            // copy, some of what we read was already overwritten.
            long endAfter = Volatile.Read(ref _writeCursor);
            return endAfter - start > Capacity ? 0 : n;
        }
    }
}
