// Part of the TrivialiVisualizerEffect Windows Runtime Component project - see AudioTapEffect.cs's
// header for why the effects cannot live in the app project.
//
// EqState is to EqualizerAudioEffect what SampleBus is to AudioTapEffect: the ONLY channel between
// the app's UI thread and the media pipeline's audio thread. It is deliberately the same shape.
//
// Why not IPropertySet? AddAudioEffect takes a configuration property set, but the effect is
// activated BY CLASS-ID STRING and instantiated per playback item, so the app never holds a
// reference to a live instance and has nothing to push an update into. A property set is a
// construction-time seed, not a live parameter channel. Static state plus a version stamp is the
// pattern this repo already proved.
//
// Direction of travel is the opposite of SampleBus's - the UI thread WRITES and the audio thread
// READS - so this is a seqlock rather than a ring buffer, but the rule is identical: the audio
// thread never locks, never allocates, and prefers stale data to blocking.
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;

namespace TrivialiVisualizerEffect
{
    public static class EqState
    {
        /// <summary>
        /// Must equal Lanternfish.Player.Logic.Audio.EqBand.Count. Not referenced through that
        /// constant on purpose: this file is the ABI between two threads and wants a literal that
        /// shows up in a diff, the same way SceneConstants/_common.hlsli are byte-matched by hand.
        /// Publish() rejects a mismatched array rather than writing a short curve.
        ///
        /// ⚠ INTERNAL const plus a public property, not a public const: WinMDExp rejects an
        /// externally visible constant field outright (WME1023 - "constants can only appear on
        /// Windows Runtime enumerations"), and this type is exported in the component's .winmd.
        /// </summary>
        internal const int BandCountValue = 15;

        /// <summary>The WinRT-legal projection of <see cref="BandCountValue"/>.</summary>
        public static int BandCount => BandCountValue;

        private static readonly float[] _gainsDb = new float[BandCountValue];
        private static float _preampGain = 1f;
        private static bool _enabled;
        private static bool _nightMode;
        private static bool _mono;
        private static float _balanceLeft = 1f;
        private static float _balanceRight = 1f;

        // Even = settled, odd = a write is in flight. Readers that see odd, or that see the value
        // change across their copy, took a torn snapshot and keep the previous frame's parameters.
        private static int _sequence;

        // Diagnostics, mirroring SampleBus's. The "reports why" half of spec §10.2's
        // "unsupported sample rate/channel layouts bypass safely and report why".
        private static int _activeSampleRateHz;
        private static int _activeChannelCount;
        private static bool _processing;
        private static string? _statusMessage;
        private static string? _lastError;
        private static long _statusOwner;

        /// <summary>Bumped on every settled publish; the audio thread compares against its own copy.</summary>
        public static int Version => Volatile.Read(ref _sequence);

        /// <summary>0 when no EQ effect instance has negotiated a format.</summary>
        public static int ActiveSampleRateHz => Volatile.Read(ref _activeSampleRateHz);

        public static int ActiveChannelCount => Volatile.Read(ref _activeChannelCount);

        /// <summary>
        /// True only when an effect instance is live AND actually filtering. False covers both
        /// "EQ is off" and "EQ is on but this format bypasses" - <see cref="StatusMessage"/> is what
        /// separates them, and is the string the UI shows.
        /// </summary>
        public static bool IsProcessing => Volatile.Read(ref _processing);

        public static string? StatusMessage => Volatile.Read(ref _statusMessage);

        /// <summary>Message from the last exception ProcessFrame swallowed, or null.</summary>
        public static string? LastError => Volatile.Read(ref _lastError);

        /// <summary>
        /// UI thread. <paramref name="gainsDb"/> must have exactly <see cref="BandCount"/> entries.
        /// Everything arriving here is already resolved: <paramref name="preampGain"/> is LINEAR and
        /// already includes automatic headroom, and the balance trims are linear per-side gains. The
        /// audio thread does no dB arithmetic and no policy.
        /// </summary>
        public static void Publish(
            [ReadOnlyArray] float[] gainsDb,
            float preampGain,
            bool enabled,
            bool nightMode,
            bool mono,
            float balanceLeft,
            float balanceRight)
        {
            if (gainsDb == null || gainsDb.Length != BandCount) return;

            int start = _sequence;
            Volatile.Write(ref _sequence, start + 1);   // odd: write in flight
            Interlocked.MemoryBarrier();

            for (int i = 0; i < BandCountValue; i++) _gainsDb[i] = gainsDb[i];
            _preampGain = preampGain;
            _enabled = enabled;
            _nightMode = nightMode;
            _mono = mono;
            _balanceLeft = balanceLeft;
            _balanceRight = balanceRight;

            Interlocked.MemoryBarrier();
            Volatile.Write(ref _sequence, start + 2);   // even again: settled
        }

        /// <summary>
        /// Audio thread. Copies the current parameter set into caller-owned storage. Returns false
        /// on a torn read after one retry; the caller's only correct response is to keep the
        /// parameters it already has. One buffer of stale EQ is inaudible - a lock on the media
        /// pipeline's audio thread is not.
        /// </summary>
        internal static bool TrySnapshot(
            float[] destinationGainsDb,
            out float preampGain,
            out bool enabled,
            out bool nightMode,
            out bool mono,
            out float balanceLeft,
            out float balanceRight,
            out int version)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int before = Volatile.Read(ref _sequence);
                if ((before & 1) != 0) continue;        // a write is in flight

                for (int i = 0; i < BandCountValue; i++) destinationGainsDb[i] = _gainsDb[i];
                preampGain = _preampGain;
                enabled = _enabled;
                nightMode = _nightMode;
                mono = _mono;
                balanceLeft = _balanceLeft;
                balanceRight = _balanceRight;

                Interlocked.MemoryBarrier();
                if (Volatile.Read(ref _sequence) == before)
                {
                    version = before;
                    return true;
                }
            }

            preampGain = 1f;
            enabled = false;
            nightMode = false;
            mono = false;
            balanceLeft = 1f;
            balanceRight = 1f;
            version = -1;
            return false;
        }

        /// <summary>
        /// A per-effect-instance identity so a departing instance can only retract ITS OWN status.
        /// Shares SampleBus's counter, which guarantees the two effects can never collide on an id.
        /// The reason this matters is the same track-change race SampleBus.ClearFormat documents at
        /// length: MediaPlaybackList pre-rolls the next item, so the incoming instance has usually
        /// published before the outgoing one closes.
        /// </summary>
        internal static long NextOwnerId() => SampleBus.NextOwnerId();

        internal static void PublishStatus(
            long ownerId,
            int sampleRateHz,
            int channelCount,
            bool processing,
            string? statusMessage)
        {
            Volatile.Write(ref _lastError, null);
            Volatile.Write(ref _statusOwner, ownerId);
            Volatile.Write(ref _activeSampleRateHz, sampleRateHz);
            Volatile.Write(ref _activeChannelCount, channelCount);
            Volatile.Write(ref _processing, processing);
            Volatile.Write(ref _statusMessage, statusMessage);
        }

        /// <summary>Compare-and-clear, never an unconditional zero. See <see cref="NextOwnerId"/>.</summary>
        internal static void ClearStatus(long ownerId)
        {
            if (Interlocked.CompareExchange(ref _statusOwner, 0, ownerId) != ownerId) return;
            Volatile.Write(ref _activeSampleRateHz, 0);
            Volatile.Write(ref _activeChannelCount, 0);
            Volatile.Write(ref _processing, false);
            Volatile.Write(ref _statusMessage, null);
        }

        /// <summary>
        /// Audio thread. Volatile-only, so it is safe where a log write is not - the same reason
        /// SampleBus.ReportError exists.
        /// </summary>
        internal static void ReportError(string message) => Volatile.Write(ref _lastError, message);
    }
}
