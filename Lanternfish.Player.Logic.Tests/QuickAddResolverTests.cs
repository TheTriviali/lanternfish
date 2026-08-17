using System;
using System.Collections.Generic;
using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public class QuickAddResolverTests
    {
        private static IReadOnlyList<QuickAddPlaylist> Playlists(params (string Id, string Name)[] items)
        {
            var list = new List<QuickAddPlaylist>();
            foreach (var item in items) list.Add(new QuickAddPlaylist(item.Id, item.Name));
            return list;
        }

        [Fact]
        public void ResolvesASavedTargetThatStillExists()
        {
            var resolved = QuickAddResolver.Resolve("p2", Playlists(("p1", "Drive"), ("p2", "Focus")));
            Assert.NotNull(resolved);
            Assert.Equal("p2", resolved!.PlaylistId);
            Assert.Equal("Focus", resolved.Name);
        }

        [Fact]
        public void ResolvedNameFollowsARename()
        {
            // The menu must show the playlist's CURRENT name, not the name captured when the
            // target was chosen, so the persisted record is an id and the name is re-read.
            var resolved = QuickAddResolver.Resolve("p1", Playlists(("p1", "Renamed")));
            Assert.Equal("Renamed", resolved!.Name);
        }

        [Fact]
        public void DeletedTargetResolvesToNullRatherThanFailing()
        {
            // Spec §5.4: clear it and fall back "without an error dialog" — an unresolvable
            // id is an ordinary outcome, so it must not be reported as a failure.
            Assert.Null(QuickAddResolver.Resolve("gone", Playlists(("p1", "Drive"))));
        }

        [Fact]
        public void NoSavedTargetResolvesToNull()
        {
            Assert.Null(QuickAddResolver.Resolve(null, Playlists(("p1", "Drive"))));
            Assert.Null(QuickAddResolver.Resolve(string.Empty, Playlists(("p1", "Drive"))));
        }

        [Fact]
        public void EmptyPlaylistSetResolvesToNull()
        {
            Assert.Null(QuickAddResolver.Resolve("p1", Playlists()));
        }

        [Fact]
        public void MatchingIsOrdinalNotCaseInsensitive()
        {
            // Playlist ids are generated identifiers, not user text; a case-folded match could
            // bind quick-add to a different playlist than the one the user picked.
            Assert.Null(QuickAddResolver.Resolve("P1", Playlists(("p1", "Drive"))));
        }

        [Fact]
        public void PlanOffersQuickAddAndPickerWhenATargetResolves()
        {
            var plan = QuickAddResolver.Plan(new QuickAddTarget("p1", "Drive"));
            Assert.Equal(
                new[] { QuickAddMenuItem.QuickAddToTarget, QuickAddMenuItem.ChoosePlaylist },
                plan);
        }

        [Fact]
        public void PlanOffersPickerAndSetterWhenNoTargetResolves()
        {
            var plan = QuickAddResolver.Plan(null);
            Assert.Equal(
                new[] { QuickAddMenuItem.ChoosePlaylist, QuickAddMenuItem.SetQuickAddTarget },
                plan);
        }

        [Fact]
        public void ChoosePlaylistIsAlwaysAvailable()
        {
            Assert.Contains(QuickAddMenuItem.ChoosePlaylist, QuickAddResolver.Plan(null));
            Assert.Contains(
                QuickAddMenuItem.ChoosePlaylist,
                QuickAddResolver.Plan(new QuickAddTarget("p1", "Drive")));
        }
    }
}
