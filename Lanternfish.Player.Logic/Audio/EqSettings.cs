using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.Player.Logic.Audio
{
    /// <summary>
    /// The fixed band layout, from design/player-vnext-spec.md §10.2. Do not re-derive.
    ///
    /// ⚠ Persisted documents carry band INDEXES only, never Hz values, so this table can be
    /// retuned without a schema break. <see cref="Count"/> changing IS a schema break, because
    /// a stored custom curve is a positional array - EqSettings.Normalize pads/truncates rather
    /// than failing, so a shrink silently discards the top bands and a grow silently flattens
    /// the new ones. Decide that deliberately if it ever happens.
    /// </summary>
    public static class EqBand
    {
        public const int Count = 15;

        public const float MinGainDb = -12f;
        public const float MaxGainDb = 12f;

        /// <summary>
        /// Preamp only ATTENUATES. Boost is what the bands are for, and a positive preamp on top
        /// of a positive band gain is the clipping case automatic headroom exists to prevent -
        /// see <see cref="EqHeadroom"/>.
        /// </summary>
        public const float MinPreampDb = -12f;
        public const float MaxPreampDb = 0f;

        /// <summary>
        /// Shared Q for every band. 1.0 is roughly one octave of skirt at these ~2/3-octave
        /// spacings, so adjacent bands overlap enough that a smooth curve stays smooth instead of
        /// turning into fifteen visible bumps. ⚠ This is a CALIBRATION value the spec (§16)
        /// explicitly leaves open to Noah's ears - it is not a contract number.
        /// </summary>
        public const float DefaultQ = 1.0f;

        private static readonly float[] Centers =
        {
            25f, 40f, 63f, 100f, 160f, 250f, 400f, 630f, 1000f,
            1600f, 2500f, 4000f, 6300f, 10000f, 16000f,
        };

        public static IReadOnlyList<float> CenterHz { get; } = new ReadOnlyCollection<float>(Centers);

        /// <summary>Short label for the UI - "63" / "1k" / "16k", not "1000 Hz".</summary>
        public static string Label(int bandIndex)
        {
            if (bandIndex < 0 || bandIndex >= Count) return string.Empty;
            float hz = Centers[bandIndex];
            if (hz < 1000f) return ((int)hz).ToString(System.Globalization.CultureInfo.InvariantCulture);
            float k = hz / 1000f;
            return k == (int)k
                ? ((int)k).ToString(System.Globalization.CultureInfo.InvariantCulture) + "k"
                : k.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "k";
        }

        public static float ClampGainDb(float value)
            => float.IsNaN(value) ? 0f : value < MinGainDb ? MinGainDb : value > MaxGainDb ? MaxGainDb : value;

        public static float ClampPreampDb(float value)
            => float.IsNaN(value) ? 0f : value < MinPreampDb ? MinPreampDb : value > MaxPreampDb ? MaxPreampDb : value;

        public static float ClampBalance(float value)
            => float.IsNaN(value) ? 0f : value < -1f ? -1f : value > 1f ? 1f : value;
    }

    /// <summary>
    /// The persisted EQ document. Immutable and pure, in the same shape as
    /// <see cref="Visualizer.VisualizerSettings"/> so the store/normalize/test pattern is the one
    /// this repo already has rather than a second one.
    ///
    /// Bypass (<see cref="Enabled"/> == false) is the default, per spec §10.2.
    /// </summary>
    public sealed class EqSettings
    {
        public EqSettings(
            bool enabled,
            string? activePresetId,
            IEnumerable<float>? customGainsDb,
            float preampDb,
            bool nightMode,
            bool mono,
            float balance)
        {
            Enabled = enabled;
            ActivePresetId = activePresetId ?? EqPresets.FlatId;
            CustomGainsDb = CopyGains(customGainsDb);
            PreampDb = preampDb;
            NightMode = nightMode;
            Mono = mono;
            Balance = balance;
        }

        public bool Enabled { get; }

        public string ActivePresetId { get; }

        /// <summary>Always exactly <see cref="EqBand.Count"/> entries after Normalize.</summary>
        public IReadOnlyList<float> CustomGainsDb { get; }

        public float PreampDb { get; }

        public bool NightMode { get; }

        public bool Mono { get; }

        /// <summary>-1 (full left) .. 0 (center) .. +1 (full right).</summary>
        public float Balance { get; }

        public static EqSettings CreateDefault()
            => new EqSettings(false, EqPresets.FlatId, null, 0f, false, false, 0f);

        public static EqSettings Normalize(EqSettings? settings)
        {
            if (settings == null) return CreateDefault();

            string presetId = EqPresets.IsKnownId(settings.ActivePresetId)
                ? settings.ActivePresetId
                : EqPresets.FlatId;

            var gains = new float[EqBand.Count];
            var source = settings.CustomGainsDb;
            int copy = source.Count < EqBand.Count ? source.Count : EqBand.Count;
            for (int i = 0; i < copy; i++) gains[i] = EqBand.ClampGainDb(source[i]);

            return new EqSettings(
                settings.Enabled,
                presetId,
                gains,
                EqBand.ClampPreampDb(settings.PreampDb),
                settings.NightMode,
                settings.Mono,
                EqBand.ClampBalance(settings.Balance));
        }

        /// <summary>
        /// The curve that is actually in force: the built-in preset table, or the user's own array
        /// when <see cref="ActivePresetId"/> is <see cref="EqPresets.CustomId"/>. Returns a fresh
        /// caller-owned array so nothing downstream can mutate persisted state.
        /// </summary>
        public float[] ResolveGainsDb()
        {
            if (string.Equals(ActivePresetId, EqPresets.CustomId, StringComparison.Ordinal))
            {
                var custom = new float[EqBand.Count];
                int copy = CustomGainsDb.Count < EqBand.Count ? CustomGainsDb.Count : EqBand.Count;
                for (int i = 0; i < copy; i++) custom[i] = EqBand.ClampGainDb(CustomGainsDb[i]);
                return custom;
            }

            return EqPresets.TryGetGainsDb(ActivePresetId, out var gains) ? gains : new float[EqBand.Count];
        }

        /// <summary>
        /// True when the settings would leave the signal untouched even with Enabled on. The
        /// processor short-circuits on this, which is what keeps a Flat preset genuinely
        /// bit-transparent rather than "identity within float rounding across 15 biquads".
        /// </summary>
        public bool IsTransparent()
        {
            if (NightMode || Mono) return false;
            if (Balance != 0f) return false;
            if (PreampDb != 0f) return false;
            var gains = ResolveGainsDb();
            for (int i = 0; i < gains.Length; i++)
            {
                if (gains[i] != 0f) return false;
            }

            return true;
        }

        public EqSettings With(
            bool? enabled = null,
            string? activePresetId = null,
            IEnumerable<float>? customGainsDb = null,
            float? preampDb = null,
            bool? nightMode = null,
            bool? mono = null,
            float? balance = null)
            => Normalize(new EqSettings(
                enabled ?? Enabled,
                activePresetId ?? ActivePresetId,
                customGainsDb ?? CustomGainsDb,
                preampDb ?? PreampDb,
                nightMode ?? NightMode,
                mono ?? Mono,
                balance ?? Balance));

        private static IReadOnlyList<float> CopyGains(IEnumerable<float>? values)
        {
            var list = new List<float>(EqBand.Count);
            if (values != null) list.AddRange(values);
            return new ReadOnlyCollection<float>(list);
        }
    }
}
