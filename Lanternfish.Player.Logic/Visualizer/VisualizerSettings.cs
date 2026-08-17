using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.Player.Logic.Visualizer
{
    public enum VisualizerChangeMode
    {
        Dynamic,
        Timed,
        Off,
    }

    public enum VisualizerSensitivity
    {
        Conservative,
        Normal,
        Eager,
    }

    public sealed class VisualizerSettings
    {
        public const int DefaultTimedSeconds = 30;
        public const int DefaultMinimumDwellSeconds = 20;

        private static readonly int[] TimedIntervals = { 15, 30, 60, 120, 300 };

        public VisualizerSettings(
            VisualizerChangeMode mode,
            int timedSeconds,
            int minimumDwellSeconds,
            VisualizerSensitivity sensitivity,
            bool favoritesOnly,
            IEnumerable<string>? favoriteSceneIds,
            IEnumerable<string>? disabledSceneIds)
        {
            Mode = mode;
            TimedSeconds = timedSeconds;
            MinimumDwellSeconds = minimumDwellSeconds;
            Sensitivity = sensitivity;
            FavoritesOnly = favoritesOnly;
            FavoriteSceneIds = CopyIds(favoriteSceneIds);
            DisabledSceneIds = CopyIds(disabledSceneIds);
        }

        public VisualizerChangeMode Mode { get; }
        public int TimedSeconds { get; }
        public int MinimumDwellSeconds { get; }
        public VisualizerSensitivity Sensitivity { get; }
        public bool FavoritesOnly { get; }
        public IReadOnlyList<string> FavoriteSceneIds { get; }
        public IReadOnlyList<string> DisabledSceneIds { get; }

        public static VisualizerSettings CreateDefault()
        {
            return new VisualizerSettings(
                VisualizerChangeMode.Dynamic,
                DefaultTimedSeconds,
                DefaultMinimumDwellSeconds,
                VisualizerSensitivity.Normal,
                false,
                Array.Empty<string>(),
                Array.Empty<string>());
        }

        public static bool IsSupportedTimedInterval(int seconds)
        {
            for (var i = 0; i < TimedIntervals.Length; i++)
            {
                if (TimedIntervals[i] == seconds) return true;
            }

            return false;
        }

        public static VisualizerSettings Normalize(VisualizerSettings? settings)
        {
            if (settings == null) return CreateDefault();

            var mode = settings.Mode == VisualizerChangeMode.Dynamic ||
                       settings.Mode == VisualizerChangeMode.Timed ||
                       settings.Mode == VisualizerChangeMode.Off
                ? settings.Mode
                : VisualizerChangeMode.Dynamic;

            var sensitivity = settings.Sensitivity == VisualizerSensitivity.Conservative ||
                              settings.Sensitivity == VisualizerSensitivity.Normal ||
                              settings.Sensitivity == VisualizerSensitivity.Eager
                ? settings.Sensitivity
                : VisualizerSensitivity.Normal;

            var timedSeconds = IsSupportedTimedInterval(settings.TimedSeconds)
                ? settings.TimedSeconds
                : DefaultTimedSeconds;

            // No product range is exposed yet. Reject corrupt/unbounded values while
            // retaining every practical Advanced-setting value.
            var minimumDwell = settings.MinimumDwellSeconds >= 0 &&
                               settings.MinimumDwellSeconds <= 3600
                ? settings.MinimumDwellSeconds
                : DefaultMinimumDwellSeconds;

            var favorites = NormalizeIds(settings.FavoriteSceneIds, null);
            var favoriteSet = new HashSet<string>(favorites, StringComparer.Ordinal);
            // A favorite is always enabled. This also repairs persisted documents from
            // an interrupted/older write where the sets overlap.
            var disabled = NormalizeIds(settings.DisabledSceneIds, favoriteSet);

            return new VisualizerSettings(
                mode,
                timedSeconds,
                minimumDwell,
                sensitivity,
                settings.FavoritesOnly,
                favorites,
                disabled);
        }

        internal static IReadOnlyList<string> NormalizeIds(
            IEnumerable<string>? values,
            ISet<string>? excluded)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (values != null)
            {
                foreach (var raw in values)
                {
                    var value = raw?.Trim();
                    if (string.IsNullOrEmpty(value)) continue;
                    if ((excluded != null && excluded.Contains(value!)) ||
                        !seen.Add(value!))
                    {
                        continue;
                    }

                    result.Add(value!);
                }
            }

            return new ReadOnlyCollection<string>(result);
        }

        private static IReadOnlyList<string> CopyIds(IEnumerable<string>? values)
        {
            var result = values == null ? new List<string>() : new List<string>(values);
            return new ReadOnlyCollection<string>(result);
        }
    }
}
