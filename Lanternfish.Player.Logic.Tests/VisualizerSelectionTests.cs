using System;
using System.Collections.Generic;
using Lanternfish.Player.Logic.Visualizer;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class VisualizerSelectionTests
    {
        [Fact]
        public void SettingsNormalizationUsesDefaultsAndRepairsFavoriteDisabledOverlap()
        {
            var corrupt = new VisualizerSettings(
                (VisualizerChangeMode)99,
                29,
                -1,
                (VisualizerSensitivity)99,
                true,
                new[] { " favorite ", "favorite", "", "missing" },
                new[] { "favorite", "disabled", "disabled", "" });

            var normalized = VisualizerSettings.Normalize(corrupt);

            Assert.Equal(VisualizerChangeMode.Dynamic, normalized.Mode);
            Assert.Equal(30, normalized.TimedSeconds);
            Assert.Equal(20, normalized.MinimumDwellSeconds);
            Assert.Equal(VisualizerSensitivity.Normal, normalized.Sensitivity);
            Assert.True(normalized.FavoritesOnly);
            Assert.Equal(new[] { "favorite", "missing" }, normalized.FavoriteSceneIds);
            Assert.Equal(new[] { "disabled" }, normalized.DisabledSceneIds);
        }

        [Theory]
        [InlineData(15)]
        [InlineData(30)]
        [InlineData(60)]
        [InlineData(120)]
        [InlineData(300)]
        public void EverySpecifiedTimedIntervalSurvivesNormalization(int seconds)
        {
            var settings = new VisualizerSettings(
                VisualizerChangeMode.Timed,
                seconds,
                20,
                VisualizerSensitivity.Normal,
                false,
                Array.Empty<string>(),
                Array.Empty<string>());

            Assert.Equal(seconds, VisualizerSettings.Normalize(settings).TimedSeconds);
        }

        [Fact]
        public void EnabledSetFiltersDisabledAndNonReleaseScenesButPreservesUnknownIds()
        {
            var catalog = Catalog();
            var settings = Settings(disabled: new[] { "beta", "missing-future-scene" });

            var enabled = VisualizerEligibility.GetEnabledScenes(catalog, settings);

            Assert.Equal(new[] { "zeta", "alpha" }, Ids(enabled));
            Assert.Contains("missing-future-scene", VisualizerSettings.Normalize(settings).DisabledSceneIds);
        }

        [Fact]
        public void FavoritingDisabledSceneEnablesIt()
        {
            var state = new VisualizerSelectionState("alpha", Settings(disabled: new[] { "beta" }));

            var updated = VisualizerSelectionEditor.SetFavorite(state, "beta", true);

            Assert.Contains("beta", updated.Settings.FavoriteSceneIds);
            Assert.DoesNotContain("beta", updated.Settings.DisabledSceneIds);
        }

        [Fact]
        public void DisablingFavoriteRemovesFavorite()
        {
            var state = new VisualizerSelectionState("alpha", Settings(favorites: new[] { "beta" }));

            var result = VisualizerSelectionEditor.SetEnabled(Catalog(), state, "beta", false);

            Assert.Equal(VisualizerEditStatus.Applied, result.Status);
            Assert.Contains("beta", result.State.Settings.DisabledSceneIds);
            Assert.DoesNotContain("beta", result.State.Settings.FavoriteSceneIds);
        }

        [Fact]
        public void LastEnabledProductionSceneCannotBeDisabled()
        {
            var state = new VisualizerSelectionState(
                "alpha",
                Settings(disabled: new[] { "zeta", "beta" }));

            var result = VisualizerSelectionEditor.SetEnabled(Catalog(), state, "alpha", false);

            Assert.Equal(VisualizerEditStatus.BlockedLastEnabled, result.Status);
            Assert.Equal("alpha", result.State.CurrentSceneId);
            Assert.DoesNotContain("alpha", result.State.Settings.DisabledSceneIds);
        }

        [Fact]
        public void DisablingCurrentSceneSelectsNextManualEligibleScene()
        {
            var state = new VisualizerSelectionState("alpha", Settings());

            var result = VisualizerSelectionEditor.SetEnabled(Catalog(), state, "alpha", false);

            Assert.True(result.CurrentSceneChanged);
            Assert.Equal("beta", result.State.CurrentSceneId);
        }

        [Fact]
        public void FavoritesOnlyUsesEnabledFavoritesWhenPresent()
        {
            var result = VisualizerEligibility.ResolveAutomaticPool(
                Catalog(),
                Settings(favoritesOnly: true, favorites: new[] { "beta", "alpha" }, disabled: new[] { "beta" }));

            Assert.Equal(VisualizerPoolKind.EnabledFavorites, result.PoolKind);
            Assert.Equal(VisualizerEligibilityWarning.None, result.Warning);
            // Normalization repairs favorite/disabled overlap in favor of the
            // favorite invariant, so both favorites are enabled and eligible.
            Assert.Equal(new[] { "beta", "alpha" }, Ids(result.Scenes));
        }

        [Fact]
        public void FavoritesOnlyWithoutFavoritesQuietlyUsesCuratedFallback()
        {
            var result = VisualizerEligibility.ResolveAutomaticPool(
                Catalog(),
                Settings(favoritesOnly: true));

            Assert.Equal(VisualizerPoolKind.CuratedFallback, result.PoolKind);
            Assert.Equal(VisualizerEligibilityWarning.FavoritesOnlyHasNoFavorites, result.Warning);
            Assert.Equal(new[] { "beta", "zeta" }, Ids(result.Scenes));
        }

        [Fact]
        public void MissingCuratedMetadataUsesFirstStableCatalogScenes()
        {
            var catalog = new[]
            {
                new VisualizerScene("one"),
                new VisualizerScene("two"),
                new VisualizerScene("three"),
                new VisualizerScene("four"),
            };

            var result = VisualizerEligibility.ResolveAutomaticPool(
                catalog,
                Settings(favoritesOnly: true));

            Assert.Equal(VisualizerPoolKind.StableCatalogFallback, result.PoolKind);
            Assert.Equal(VisualizerEligibilityWarning.CuratedFallbackMetadataMissing, result.Warning);
            Assert.Equal(new[] { "one", "two", "three" }, Ids(result.Scenes));
        }

        [Fact]
        public void ManualOrderIsDisplayNameOrdinalIgnoreCaseWithIdTieBreak()
        {
            var catalog = new[]
            {
                new VisualizerScene("id-z", "Bloom"),
                new VisualizerScene("id-a", "bloom"),
                new VisualizerScene("aurora", "Aurora"),
            };

            var ordered = VisualizerSceneOrder.Manual(catalog);

            Assert.Equal(new[] { "aurora", "id-a", "id-z" }, Ids(ordered));
        }

        [Fact]
        public void ManualCycleWrapsAndIgnoresFavoritesOnlyFilter()
        {
            var settings = Settings(favoritesOnly: true, favorites: new[] { "alpha" });

            var previous = VisualizerEligibility.NextManualSceneId(Catalog(), settings, "alpha", -1);
            var next = VisualizerEligibility.NextManualSceneId(Catalog(), settings, "zeta", 1);

            Assert.Equal("zeta", previous);
            Assert.Equal("alpha", next);
        }

        private static VisualizerScene[] Catalog()
        {
            return new[]
            {
                new VisualizerScene("zeta", "Zeta", curatedFallbackRank: 2),
                new VisualizerScene("beta", "Beta", curatedFallbackRank: 1),
                new VisualizerScene("alpha", "Alpha"),
                new VisualizerScene("debug-test", "Debug", isReleaseEligible: false),
            };
        }

        private static VisualizerSettings Settings(
            bool favoritesOnly = false,
            IEnumerable<string>? favorites = null,
            IEnumerable<string>? disabled = null)
        {
            return new VisualizerSettings(
                VisualizerChangeMode.Dynamic,
                30,
                20,
                VisualizerSensitivity.Normal,
                favoritesOnly,
                favorites,
                disabled);
        }

        private static string[] Ids(IReadOnlyList<VisualizerScene> scenes)
        {
            var ids = new string[scenes.Count];
            for (var i = 0; i < scenes.Count; i++) ids[i] = scenes[i].SceneId;
            return ids;
        }
    }
}
