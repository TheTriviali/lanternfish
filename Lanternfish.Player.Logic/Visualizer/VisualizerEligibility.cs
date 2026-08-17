using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.Player.Logic.Visualizer
{
    public enum VisualizerPoolKind
    {
        AllEnabled,
        EnabledFavorites,
        CuratedFallback,
        StableCatalogFallback,
    }

    public enum VisualizerEligibilityWarning
    {
        None,
        FavoritesOnlyHasNoFavorites,
        CuratedFallbackMetadataMissing,
    }

    public sealed class VisualizerEligibilityResult
    {
        internal VisualizerEligibilityResult(
            IEnumerable<VisualizerScene> scenes,
            VisualizerPoolKind poolKind,
            VisualizerEligibilityWarning warning)
        {
            Scenes = new ReadOnlyCollection<VisualizerScene>(new List<VisualizerScene>(scenes));
            PoolKind = poolKind;
            Warning = warning;
        }

        public IReadOnlyList<VisualizerScene> Scenes { get; }
        public VisualizerPoolKind PoolKind { get; }
        public VisualizerEligibilityWarning Warning { get; }
    }

    public static class VisualizerEligibility
    {
        public const int StableFallbackCount = 3;

        public static IReadOnlyList<VisualizerScene> GetEnabledScenes(
            IEnumerable<VisualizerScene> catalog,
            VisualizerSettings settings)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            settings = VisualizerSettings.Normalize(settings);
            var disabled = new HashSet<string>(settings.DisabledSceneIds, StringComparer.Ordinal);
            var result = new List<VisualizerScene>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var scene in catalog)
            {
                if (scene != null &&
                    scene.IsReleaseEligible &&
                    !disabled.Contains(scene.SceneId) &&
                    seen.Add(scene.SceneId))
                {
                    result.Add(scene);
                }
            }

            return new ReadOnlyCollection<VisualizerScene>(result);
        }

        public static VisualizerSettings NormalizeForCatalog(
            IEnumerable<VisualizerScene> catalog,
            VisualizerSettings settings)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var catalogList = new List<VisualizerScene>(catalog);
            settings = VisualizerSettings.Normalize(settings);
            if (GetEnabledScenes(catalogList, settings).Count > 0)
            {
                return settings;
            }

            // Repair an all-disabled persisted state by enabling the first packaged
            // production scene in stable catalogue order.
            VisualizerScene? first = null;
            for (var i = 0; i < catalogList.Count; i++)
            {
                if (catalogList[i] != null && catalogList[i].IsReleaseEligible)
                {
                    first = catalogList[i];
                    break;
                }
            }

            if (first == null) return settings;
            var disabled = new List<string>();
            for (var i = 0; i < settings.DisabledSceneIds.Count; i++)
            {
                if (!string.Equals(settings.DisabledSceneIds[i], first.SceneId, StringComparison.Ordinal))
                {
                    disabled.Add(settings.DisabledSceneIds[i]);
                }
            }

            return VisualizerSettings.Normalize(new VisualizerSettings(
                settings.Mode,
                settings.TimedSeconds,
                settings.MinimumDwellSeconds,
                settings.Sensitivity,
                settings.FavoritesOnly,
                settings.FavoriteSceneIds,
                disabled));
        }

        public static VisualizerEligibilityResult ResolveAutomaticPool(
            IEnumerable<VisualizerScene> catalog,
            VisualizerSettings settings)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var catalogList = new List<VisualizerScene>(catalog);
            settings = NormalizeForCatalog(catalogList, settings);
            var enabled = new List<VisualizerScene>(GetEnabledScenes(catalogList, settings));

            if (!settings.FavoritesOnly)
            {
                return new VisualizerEligibilityResult(
                    enabled,
                    VisualizerPoolKind.AllEnabled,
                    VisualizerEligibilityWarning.None);
            }

            var favorites = new HashSet<string>(settings.FavoriteSceneIds, StringComparer.Ordinal);
            var enabledFavorites = new List<VisualizerScene>();
            for (var i = 0; i < enabled.Count; i++)
            {
                if (favorites.Contains(enabled[i].SceneId)) enabledFavorites.Add(enabled[i]);
            }

            if (enabledFavorites.Count > 0)
            {
                return new VisualizerEligibilityResult(
                    enabledFavorites,
                    VisualizerPoolKind.EnabledFavorites,
                    VisualizerEligibilityWarning.None);
            }

            var curated = new List<VisualizerScene>();
            for (var i = 0; i < enabled.Count; i++)
            {
                if (enabled[i].CuratedFallbackRank.HasValue) curated.Add(enabled[i]);
            }

            curated.Sort((left, right) =>
            {
                var rank = left.CuratedFallbackRank!.Value.CompareTo(right.CuratedFallbackRank!.Value);
                return rank != 0 ? rank : VisualizerSceneOrder.CompareManual(left, right);
            });
            if (curated.Count > 0)
            {
                return new VisualizerEligibilityResult(
                    curated,
                    VisualizerPoolKind.CuratedFallback,
                    VisualizerEligibilityWarning.FavoritesOnlyHasNoFavorites);
            }

            var fallback = new List<VisualizerScene>();
            for (var i = 0; i < enabled.Count && fallback.Count < StableFallbackCount; i++)
            {
                fallback.Add(enabled[i]);
            }

            return new VisualizerEligibilityResult(
                fallback,
                VisualizerPoolKind.StableCatalogFallback,
                VisualizerEligibilityWarning.CuratedFallbackMetadataMissing);
        }

        public static string? NextManualSceneId(
            IEnumerable<VisualizerScene> catalog,
            VisualizerSettings settings,
            string? currentSceneId,
            int direction)
        {
            if (direction != -1 && direction != 1)
            {
                throw new ArgumentOutOfRangeException(nameof(direction));
            }

            var ordered = VisualizerSceneOrder.Manual(GetEnabledScenes(catalog, settings));
            if (ordered.Count == 0) return null;

            var currentIndex = -1;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (string.Equals(ordered[i].SceneId, currentSceneId, StringComparison.Ordinal))
                {
                    currentIndex = i;
                    break;
                }
            }

            if (currentIndex < 0) return ordered[0].SceneId;
            var nextIndex = (currentIndex + direction + ordered.Count) % ordered.Count;
            return ordered[nextIndex].SceneId;
        }
    }
}
