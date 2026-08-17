using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.Player.Logic.Visualizer
{
    public enum VisualizerSelectionReason
    {
        Manual,
        Random,
        Timed,
        Dynamic,
        EligibilityRepair,
    }

    public sealed class VisualizerSceneRequest
    {
        internal VisualizerSceneRequest(
            string sceneId,
            VisualizerSelectionReason reason,
            bool persistPreference)
        {
            SceneId = sceneId;
            Reason = reason;
            PersistPreference = persistPreference;
        }

        public string SceneId { get; }
        public VisualizerSelectionReason Reason { get; }
        public bool PersistPreference { get; }
    }

    public readonly struct VisualizerAutomationSample
    {
        public VisualizerAutomationSample(
            TimeSpan timestamp,
            string? trackKey,
            TimeSpan position,
            bool isPlaying,
            bool audioFeaturesAvailable,
            SectionFeatureSample features)
        {
            Timestamp = timestamp;
            TrackKey = trackKey;
            Position = position;
            IsPlaying = isPlaying;
            AudioFeaturesAvailable = audioFeaturesAvailable;
            Features = features;
        }

        public TimeSpan Timestamp { get; }
        public string? TrackKey { get; }
        public TimeSpan Position { get; }
        public bool IsPlaying { get; }
        public bool AudioFeaturesAvailable { get; }
        public SectionFeatureSample Features { get; }
    }

    /// <summary>
    /// Session-scoped visualizer policy. It owns no renderer and performs no I/O: callers load
    /// requested scenes through the one ScenePresenter, then acknowledge success or failure.
    /// Keeping that boundary makes shuffle, dwell, discontinuity, and Dynamic decisions fully
    /// deterministic under the portable test host.
    /// </summary>
    public sealed class VisualizerSelectionService
    {
        private readonly IReadOnlyList<VisualizerScene> _catalog;
        private readonly NoRepeatShuffleBag _bag;
        private readonly SectionChangeDetector _detector = new SectionChangeDetector();
        private VisualizerSettings _settings;
        private string? _currentSceneId;
        private string? _pendingAutomaticSceneId;
        private string? _trackKey;
        private TimeSpan _lastSampleTimestamp;
        private TimeSpan _lastPosition;
        private TimeSpan? _lastAppliedAt;
        private TimeSpan? _automationAnchorAt;
        private bool _wasPlaying;
        private bool _hasSample;

        public VisualizerSelectionService(
            IEnumerable<VisualizerScene> catalog,
            VisualizerSettings settings,
            string? initialSceneId,
            IRandomSource random)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var scenes = new List<VisualizerScene>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var scene in catalog)
            {
                if (scene != null && seen.Add(scene.SceneId)) scenes.Add(scene);
            }

            _catalog = new ReadOnlyCollection<VisualizerScene>(scenes);
            _settings = VisualizerEligibility.NormalizeForCatalog(_catalog, settings);
            _currentSceneId = ResolveInitialScene(initialSceneId);
            _bag = new NoRepeatShuffleBag(AutomaticIds(), random ?? throw new ArgumentNullException(nameof(random)));
        }

        public IReadOnlyList<VisualizerScene> Catalog => _catalog;
        public VisualizerSettings Settings => _settings;
        public string? CurrentSceneId => _currentSceneId;
        public bool IsDynamicFallbackActive { get; private set; }
        public VisualizerEligibilityResult AutomaticPool =>
            VisualizerEligibility.ResolveAutomaticPool(_catalog, _settings);

        public IReadOnlyList<VisualizerScene> ManualScenes =>
            VisualizerSceneOrder.Manual(VisualizerEligibility.GetEnabledScenes(_catalog, _settings));

        public void CycleMode()
        {
            SetMode(_settings.Mode == VisualizerChangeMode.Dynamic
                ? VisualizerChangeMode.Timed
                : _settings.Mode == VisualizerChangeMode.Timed
                    ? VisualizerChangeMode.Off
                    : VisualizerChangeMode.Dynamic);
        }

        public void SetMode(VisualizerChangeMode mode)
            => ReplaceSettings(mode: mode);

        public void SetTimedSeconds(int seconds)
            => ReplaceSettings(timedSeconds: seconds);

        public void SetMinimumDwellSeconds(int seconds)
            => ReplaceSettings(minimumDwellSeconds: seconds);

        public void SetSensitivity(VisualizerSensitivity sensitivity)
            => ReplaceSettings(sensitivity: sensitivity);

        public void SetFavoritesOnly(bool enabled)
            => ReplaceSettings(favoritesOnly: enabled);

        public void SetFavorite(string sceneId, bool isFavorite)
        {
            var state = VisualizerSelectionEditor.SetFavorite(
                new VisualizerSelectionState(_currentSceneId, _settings),
                sceneId,
                isFavorite);
            _settings = VisualizerEligibility.NormalizeForCatalog(_catalog, state.Settings);
            RefreshBag();
        }

        public VisualizerEditResult SetEnabled(string sceneId, bool isEnabled)
        {
            var result = VisualizerSelectionEditor.SetEnabled(
                _catalog,
                new VisualizerSelectionState(_currentSceneId, _settings),
                sceneId,
                isEnabled);
            _settings = VisualizerEligibility.NormalizeForCatalog(_catalog, result.State.Settings);
            RefreshBag();
            return result;
        }

        public VisualizerSceneRequest? SelectManual(string sceneId)
        {
            foreach (var scene in ManualScenes)
            {
                if (string.Equals(scene.SceneId, sceneId, StringComparison.Ordinal))
                    return Request(sceneId, VisualizerSelectionReason.Manual, true);
            }
            return null;
        }

        public VisualizerSceneRequest? NextManual(int direction) => NextManual(direction, null);

        /// <summary>
        /// Steps one scene in <paramref name="direction"/>, starting from
        /// <paramref name="fromSceneId"/> rather than the applied scene.
        ///
        /// <para>
        /// The overload exists because scene switching is coalesced at the Player: a switch
        /// that has been requested but not yet applied has not updated
        /// <c>_currentSceneId</c>, so five fast RB presses would otherwise all compute "the
        /// one after the scene we are still showing" and land one step forward. Passing the
        /// in-flight target makes the presses accumulate the way the user means them.
        /// </para>
        /// </summary>
        public VisualizerSceneRequest? NextManual(int direction, string? fromSceneId)
        {
            var sceneId = VisualizerEligibility.NextManualSceneId(
                _catalog, _settings,
                string.IsNullOrEmpty(fromSceneId) ? _currentSceneId : fromSceneId,
                direction);
            return sceneId == null ? null : Request(sceneId, VisualizerSelectionReason.Manual, true);
        }

        public VisualizerSceneRequest? NextRandom()
        {
            RefreshBag();
            var sceneId = _bag.Next(_currentSceneId);
            return sceneId == null ? null : Request(sceneId, VisualizerSelectionReason.Random, true);
        }

        public VisualizerSceneRequest? EligibilityRepair(string sceneId)
            => Request(sceneId, VisualizerSelectionReason.EligibilityRepair, true);

        public VisualizerSceneRequest? NextAfterFailure(VisualizerSceneRequest failed)
        {
            if (failed == null) throw new ArgumentNullException(nameof(failed));
            if (failed.Reason == VisualizerSelectionReason.Timed ||
                failed.Reason == VisualizerSelectionReason.Dynamic ||
                failed.Reason == VisualizerSelectionReason.Random)
            {
                RefreshBag();
                int attempts = AutomaticPool.Scenes.Count;
                while (attempts-- > 0)
                {
                    var candidate = _bag.Next(_currentSceneId);
                    if (candidate != null &&
                        !string.Equals(candidate, failed.SceneId, StringComparison.Ordinal) &&
                        !string.Equals(candidate, _currentSceneId, StringComparison.Ordinal))
                    {
                        return Request(candidate, failed.Reason, failed.PersistPreference);
                    }
                }
                return null;
            }

            var ordered = ManualScenes;
            int failedIndex = -1;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (string.Equals(ordered[i].SceneId, failed.SceneId, StringComparison.Ordinal))
                {
                    failedIndex = i;
                    break;
                }
            }
            for (var offset = 1; offset <= ordered.Count; offset++)
            {
                var candidate = ordered[(failedIndex + offset + ordered.Count) % ordered.Count].SceneId;
                if (!string.Equals(candidate, failed.SceneId, StringComparison.Ordinal) &&
                    !string.Equals(candidate, _currentSceneId, StringComparison.Ordinal))
                {
                    return Request(candidate, failed.Reason, failed.PersistPreference);
                }
            }
            return null;
        }

        public VisualizerSceneRequest? TryGetAutomaticCandidate(VisualizerAutomationSample sample)
        {
            ObserveContinuity(sample, out float deltaSeconds, out bool discontinuity);
            if (_settings.Mode == VisualizerChangeMode.Off || !sample.IsPlaying)
            {
                IsDynamicFallbackActive = false;
                return null;
            }

            if (_pendingAutomaticSceneId != null) return null;
            if (!_automationAnchorAt.HasValue) _automationAnchorAt = sample.Timestamp;

            bool dwellSatisfied = !_lastAppliedAt.HasValue ||
                sample.Timestamp - _lastAppliedAt.Value >= TimeSpan.FromSeconds(_settings.MinimumDwellSeconds);
            if (!dwellSatisfied) return null;

            bool timed = _settings.Mode == VisualizerChangeMode.Timed;
            // Give the effect/tap time to publish its first format and samples. Treating the
            // first layout frame as "tap unavailable" would flash a false fallback warning.
            IsDynamicFallbackActive = _settings.Mode == VisualizerChangeMode.Dynamic &&
                                      !sample.AudioFeaturesAvailable &&
                                      sample.Timestamp - _automationAnchorAt.Value >= TimeSpan.FromSeconds(2);
            timed |= IsDynamicFallbackActive;

            VisualizerSelectionReason reason;
            bool shouldChange;
            if (timed)
            {
                var anchor = _lastAppliedAt ?? _automationAnchorAt.Value;
                shouldChange = sample.Timestamp - anchor >= TimeSpan.FromSeconds(_settings.TimedSeconds);
                reason = VisualizerSelectionReason.Timed;
            }
            else
            {
                shouldChange = !discontinuity && _detector.Update(
                    sample.Features,
                    deltaSeconds,
                    sample.Position,
                    _settings.Sensitivity);
                reason = VisualizerSelectionReason.Dynamic;
            }

            if (!shouldChange) return null;
            RefreshBag();
            var next = _bag.Next(_currentSceneId);
            if (next == null || string.Equals(next, _currentSceneId, StringComparison.Ordinal))
            {
                _automationAnchorAt = sample.Timestamp;
                _lastAppliedAt = sample.Timestamp;
                return null;
            }

            _pendingAutomaticSceneId = next;
            return Request(next, reason, false);
        }

        public void NotifySceneApplied(VisualizerSceneRequest request, TimeSpan timestamp)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            _currentSceneId = request.SceneId;
            _pendingAutomaticSceneId = null;
            _lastAppliedAt = timestamp;
            _automationAnchorAt = timestamp;
            _detector.Reset();
        }

        public void NotifySceneFailed(VisualizerSceneRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            // A manual request may have superseded an automatic one. Either way there is no
            // renderer request outstanding after this acknowledgement.
            _pendingAutomaticSceneId = null;
        }

        public void ResetAutomation(TimeSpan timestamp)
        {
            _detector.Reset();
            _automationAnchorAt = timestamp;
            _pendingAutomaticSceneId = null;
            _hasSample = false;
        }

        public bool IsFavorite(string sceneId)
            => Contains(_settings.FavoriteSceneIds, sceneId);

        public bool IsEnabled(string sceneId)
            => !Contains(_settings.DisabledSceneIds, sceneId);

        private void ObserveContinuity(
            VisualizerAutomationSample sample,
            out float deltaSeconds,
            out bool discontinuity)
        {
            deltaSeconds = 0;
            discontinuity = !_hasSample ||
                !string.Equals(_trackKey, sample.TrackKey, StringComparison.Ordinal) ||
                (_wasPlaying != sample.IsPlaying);

            if (_hasSample)
            {
                var wall = sample.Timestamp - _lastSampleTimestamp;
                if (wall < TimeSpan.Zero) wall = TimeSpan.Zero;
                deltaSeconds = (float)Math.Min(0.5, wall.TotalSeconds);
                if (_wasPlaying && sample.IsPlaying && !discontinuity)
                {
                    var expected = _lastPosition + wall;
                    if (Math.Abs((sample.Position - expected).TotalSeconds) > 1.5)
                        discontinuity = true;
                }
            }

            if (discontinuity) _detector.Reset();
            _trackKey = sample.TrackKey;
            _lastPosition = sample.Position;
            _lastSampleTimestamp = sample.Timestamp;
            _wasPlaying = sample.IsPlaying;
            _hasSample = true;
        }

        private string? ResolveInitialScene(string? initialSceneId)
        {
            var enabled = VisualizerEligibility.GetEnabledScenes(_catalog, _settings);
            for (var i = 0; i < enabled.Count; i++)
            {
                if (string.Equals(enabled[i].SceneId, initialSceneId, StringComparison.Ordinal))
                    return initialSceneId;
            }
            return enabled.Count > 0 ? enabled[0].SceneId : null;
        }

        private void ReplaceSettings(
            VisualizerChangeMode? mode = null,
            int? timedSeconds = null,
            int? minimumDwellSeconds = null,
            VisualizerSensitivity? sensitivity = null,
            bool? favoritesOnly = null)
        {
            _settings = VisualizerEligibility.NormalizeForCatalog(_catalog, new VisualizerSettings(
                mode ?? _settings.Mode,
                timedSeconds ?? _settings.TimedSeconds,
                minimumDwellSeconds ?? _settings.MinimumDwellSeconds,
                sensitivity ?? _settings.Sensitivity,
                favoritesOnly ?? _settings.FavoritesOnly,
                _settings.FavoriteSceneIds,
                _settings.DisabledSceneIds));
            RefreshBag();
        }

        private void RefreshBag() => _bag.SetEligible(AutomaticIds());

        private IEnumerable<string> AutomaticIds()
        {
            foreach (var scene in VisualizerEligibility.ResolveAutomaticPool(_catalog, _settings).Scenes)
                yield return scene.SceneId;
        }

        private static VisualizerSceneRequest? Request(
            string sceneId,
            VisualizerSelectionReason reason,
            bool persistPreference)
        {
            if (string.IsNullOrEmpty(sceneId)) return null;
            return new VisualizerSceneRequest(sceneId, reason, persistPreference);
        }

        private static bool Contains(IEnumerable<string> values, string value)
        {
            foreach (var candidate in values)
            {
                if (string.Equals(candidate, value, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
