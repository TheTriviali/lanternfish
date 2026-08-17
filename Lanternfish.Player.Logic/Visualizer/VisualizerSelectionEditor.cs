using System;
using System.Collections.Generic;

namespace Lanternfish.Player.Logic.Visualizer
{
    public sealed class VisualizerSelectionState
    {
        public VisualizerSelectionState(string? currentSceneId, VisualizerSettings settings)
        {
            CurrentSceneId = currentSceneId;
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public string? CurrentSceneId { get; }
        public VisualizerSettings Settings { get; }
    }

    public enum VisualizerEditStatus
    {
        Applied,
        Unchanged,
        BlockedLastEnabled,
        SceneUnavailable,
    }

    public sealed class VisualizerEditResult
    {
        internal VisualizerEditResult(
            VisualizerSelectionState state,
            VisualizerEditStatus status,
            bool currentSceneChanged)
        {
            State = state;
            Status = status;
            CurrentSceneChanged = currentSceneChanged;
        }

        public VisualizerSelectionState State { get; }
        public VisualizerEditStatus Status { get; }
        public bool CurrentSceneChanged { get; }
    }

    public static class VisualizerSelectionEditor
    {
        public static VisualizerSelectionState SetFavorite(
            VisualizerSelectionState state,
            string sceneId,
            bool isFavorite)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (string.IsNullOrWhiteSpace(sceneId)) throw new ArgumentException("A scene id is required.", nameof(sceneId));
            var settings = VisualizerSettings.Normalize(state.Settings);
            var favorites = new List<string>(settings.FavoriteSceneIds);
            var disabled = new List<string>(settings.DisabledSceneIds);

            SetMembership(favorites, sceneId, isFavorite);
            if (isFavorite)
            {
                // Favoriting a disabled scene enables it.
                SetMembership(disabled, sceneId, false);
            }

            return new VisualizerSelectionState(
                state.CurrentSceneId,
                VisualizerSettings.Normalize(new VisualizerSettings(
                    settings.Mode,
                    settings.TimedSeconds,
                    settings.MinimumDwellSeconds,
                    settings.Sensitivity,
                    settings.FavoritesOnly,
                    favorites,
                    disabled)));
        }

        public static VisualizerEditResult SetEnabled(
            IEnumerable<VisualizerScene> catalog,
            VisualizerSelectionState state,
            string sceneId,
            bool isEnabled)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (string.IsNullOrWhiteSpace(sceneId)) throw new ArgumentException("A scene id is required.", nameof(sceneId));

            var catalogList = new List<VisualizerScene>(catalog);
            var scene = FindReleaseScene(catalogList, sceneId);
            if (scene == null)
            {
                return new VisualizerEditResult(state, VisualizerEditStatus.SceneUnavailable, false);
            }

            var settings = VisualizerEligibility.NormalizeForCatalog(catalogList, state.Settings);
            var disabled = new List<string>(settings.DisabledSceneIds);
            var favorites = new List<string>(settings.FavoriteSceneIds);
            var currentlyEnabled = !Contains(disabled, sceneId);
            if (currentlyEnabled == isEnabled)
            {
                return new VisualizerEditResult(
                    new VisualizerSelectionState(state.CurrentSceneId, settings),
                    VisualizerEditStatus.Unchanged,
                    false);
            }

            if (!isEnabled && VisualizerEligibility.GetEnabledScenes(catalogList, settings).Count <= 1)
            {
                return new VisualizerEditResult(
                    new VisualizerSelectionState(state.CurrentSceneId, settings),
                    VisualizerEditStatus.BlockedLastEnabled,
                    false);
            }

            SetMembership(disabled, sceneId, !isEnabled);
            if (!isEnabled)
            {
                // Disabling a favorite removes the favorite.
                SetMembership(favorites, sceneId, false);
            }

            var updatedSettings = VisualizerSettings.Normalize(new VisualizerSettings(
                settings.Mode,
                settings.TimedSeconds,
                settings.MinimumDwellSeconds,
                settings.Sensitivity,
                settings.FavoritesOnly,
                favorites,
                disabled));

            var currentSceneId = state.CurrentSceneId;
            var currentChanged = false;
            if (!isEnabled && string.Equals(currentSceneId, sceneId, StringComparison.Ordinal))
            {
                currentSceneId = FindNextAfterDisabled(catalogList, settings, updatedSettings, sceneId);
                currentChanged = true;
            }

            return new VisualizerEditResult(
                new VisualizerSelectionState(currentSceneId, updatedSettings),
                VisualizerEditStatus.Applied,
                currentChanged);
        }

        private static string? FindNextAfterDisabled(
            IReadOnlyList<VisualizerScene> catalog,
            VisualizerSettings oldSettings,
            VisualizerSettings newSettings,
            string disabledSceneId)
        {
            var oldOrder = VisualizerSceneOrder.Manual(VisualizerEligibility.GetEnabledScenes(catalog, oldSettings));
            var newEnabled = new HashSet<string>(StringComparer.Ordinal);
            foreach (var scene in VisualizerEligibility.GetEnabledScenes(catalog, newSettings))
            {
                newEnabled.Add(scene.SceneId);
            }

            var oldIndex = -1;
            for (var i = 0; i < oldOrder.Count; i++)
            {
                if (string.Equals(oldOrder[i].SceneId, disabledSceneId, StringComparison.Ordinal))
                {
                    oldIndex = i;
                    break;
                }
            }

            for (var offset = 1; offset <= oldOrder.Count; offset++)
            {
                var index = (oldIndex + offset + oldOrder.Count) % oldOrder.Count;
                if (newEnabled.Contains(oldOrder[index].SceneId)) return oldOrder[index].SceneId;
            }

            return null;
        }

        private static VisualizerScene? FindReleaseScene(
            IEnumerable<VisualizerScene> catalog,
            string sceneId)
        {
            foreach (var scene in catalog)
            {
                if (scene.IsReleaseEligible && string.Equals(scene.SceneId, sceneId, StringComparison.Ordinal))
                {
                    return scene;
                }
            }

            return null;
        }

        private static bool Contains(IEnumerable<string> values, string value)
        {
            foreach (var candidate in values)
            {
                if (string.Equals(candidate, value, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static void SetMembership(List<string> values, string value, bool included)
        {
            for (var i = values.Count - 1; i >= 0; i--)
            {
                if (string.Equals(values[i], value, StringComparison.Ordinal)) values.RemoveAt(i);
            }

            if (included) values.Add(value);
        }
    }
}
