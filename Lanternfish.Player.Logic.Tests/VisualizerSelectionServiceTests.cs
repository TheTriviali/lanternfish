using System;
using Lanternfish.Player.Logic.Visualizer;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class VisualizerSelectionServiceTests
    {
        [Fact]
        public void TimedModeWaitsForIntervalAndDoesNotPersistAutomaticChoice()
        {
            var service = Service(VisualizerChangeMode.Timed, timedSeconds: 15, dwellSeconds: 0);
            Assert.Null(service.TryGetAutomaticCandidate(Auto(0)));
            Assert.Null(service.TryGetAutomaticCandidate(Auto(14.9)));

            var request = service.TryGetAutomaticCandidate(Auto(15.1));

            Assert.NotNull(request);
            Assert.Equal(VisualizerSelectionReason.Timed, request!.Reason);
            Assert.False(request.PersistPreference);
        }

        [Fact]
        public void DynamicFallsBackToTimedWhenAudioFeaturesAreUnavailable()
        {
            var service = Service(VisualizerChangeMode.Dynamic, timedSeconds: 15, dwellSeconds: 0);
            service.TryGetAutomaticCandidate(Auto(0, audioAvailable: false));

            var request = service.TryGetAutomaticCandidate(Auto(15.1, audioAvailable: false));

            Assert.True(service.IsDynamicFallbackActive);
            Assert.NotNull(request);
            Assert.Equal(VisualizerSelectionReason.Timed, request!.Reason);
        }

        [Fact]
        public void DynamicConfirmedJumpProducesNonPersistentRequest()
        {
            var service = Service(VisualizerChangeMode.Dynamic, timedSeconds: 30, dwellSeconds: 0);
            service.TryGetAutomaticCandidate(Auto(0));
            service.TryGetAutomaticCandidate(Auto(0.25));

            var request = service.TryGetAutomaticCandidate(Auto(
                0.5,
                features: new SectionFeatureSample(
                    0.2f, 0.3f, 0.2f, 0.4f, 0.5f, 0.7f, 0.8f, 0.2f, 0.12f, 0.1f)));

            Assert.NotNull(request);
            Assert.Equal(VisualizerSelectionReason.Dynamic, request!.Reason);
            Assert.False(request.PersistPreference);
        }

        [Fact]
        public void SeekDiscontinuitySuppressesDynamicJump()
        {
            var service = Service(VisualizerChangeMode.Dynamic, timedSeconds: 30, dwellSeconds: 0);
            service.TryGetAutomaticCandidate(Auto(0));
            service.TryGetAutomaticCandidate(Auto(0.25));
            var jump = new SectionFeatureSample(
                0.2f, 0.3f, 0.2f, 0.4f, 0.5f, 0.7f, 0.8f, 0.2f, 0.12f, 0.1f);

            var request = service.TryGetAutomaticCandidate(new VisualizerAutomationSample(
                TimeSpan.FromSeconds(0.5),
                "track",
                TimeSpan.FromSeconds(90),
                true,
                true,
                jump));

            Assert.Null(request);
        }

        [Fact]
        public void AppliedSceneEnforcesMinimumDwell()
        {
            var service = Service(VisualizerChangeMode.Timed, timedSeconds: 15, dwellSeconds: 20);
            service.TryGetAutomaticCandidate(Auto(0));
            var manual = service.NextManual(1)!;
            service.NotifySceneApplied(manual, TimeSpan.FromSeconds(10));

            Assert.Null(service.TryGetAutomaticCandidate(Auto(29.9)));
            Assert.NotNull(service.TryGetAutomaticCandidate(Auto(30.1)));
        }

        [Fact]
        public void DisablingCurrentReturnsImmediateRepairRequestTarget()
        {
            var service = Service(VisualizerChangeMode.Off, timedSeconds: 30, dwellSeconds: 0);

            var edit = service.SetEnabled("alpha", false);
            var request = service.EligibilityRepair(edit.State.CurrentSceneId!);

            Assert.True(edit.CurrentSceneChanged);
            Assert.Equal("beta", request!.SceneId);
            Assert.True(request.PersistPreference);
        }

        [Fact]
        public void FailedManualSceneFallsForwardWithoutRetryingFailedOrCurrent()
        {
            var service = Service(VisualizerChangeMode.Off, timedSeconds: 30, dwellSeconds: 0);
            var failed = service.NextManual(1)!;

            var fallback = service.NextAfterFailure(failed);

            Assert.Equal("beta", failed.SceneId);
            Assert.Equal("gamma", fallback!.SceneId);
            Assert.Equal(VisualizerSelectionReason.Manual, fallback.Reason);
        }

        private static VisualizerSelectionService Service(
            VisualizerChangeMode mode,
            int timedSeconds,
            int dwellSeconds)
        {
            var catalog = new[]
            {
                new VisualizerScene("alpha", "Alpha", curatedFallbackRank: 1),
                new VisualizerScene("beta", "Beta", curatedFallbackRank: 2),
                new VisualizerScene("gamma", "Gamma"),
            };
            return new VisualizerSelectionService(
                catalog,
                new VisualizerSettings(
                    mode,
                    timedSeconds,
                    dwellSeconds,
                    VisualizerSensitivity.Normal,
                    false,
                    Array.Empty<string>(),
                    Array.Empty<string>()),
                "alpha",
                new SeededRandomSource(7));
        }

        private static VisualizerAutomationSample Auto(
            double seconds,
            bool audioAvailable = true,
            SectionFeatureSample? features = null)
            => new VisualizerAutomationSample(
                TimeSpan.FromSeconds(seconds),
                "track",
                TimeSpan.FromSeconds(12 + seconds),
                true,
                audioAvailable,
                features ?? new SectionFeatureSample(
                    0.2f, 0.3f, 0.2f, 0.4f, 0.5f, 0.4f, 0.2f, 8f, 0f, 0.1f));
    }
}
