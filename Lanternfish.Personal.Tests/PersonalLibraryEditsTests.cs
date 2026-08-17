using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Lanternfish.Personal;

namespace Lanternfish.Personal.Tests
{
    /// <summary>
    /// Phase D - the playlist edit transforms. The cases that actually earn tests are the ones
    /// where "obviously correct" and "correct" diverge: duplicate entries (which Decision 2
    /// makes legal, and which break any implementation that identifies a row by its track),
    /// and move semantics in both directions.
    /// </summary>
    public class PersonalLibraryEditsTests
    {
        private static readonly DateTimeOffset Now = new(2026, 8, 8, 12, 0, 0, TimeSpan.Zero);

        private static PlaylistEntry Entry(string entryId, string title, string trackId = "t1", string sourceId = "s1")
            => new PlaylistEntry
            {
                EntryId = entryId,
                Candidates = new[] { new TrackReference { SourceId = sourceId, TrackId = trackId } },
                Title = title,
                Artist = "Artist",
                Album = "Album",
                Duration = TimeSpan.FromSeconds(200),
                AddedAtUtc = Now,
            };

        private static Playlist PlaylistOf(params PlaylistEntry[] entries) => new Playlist
        {
            PlaylistId = "p1",
            Name = "Road Trip",
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
            Entries = entries,
        };

        private static IReadOnlyList<string> EntryIds(Playlist playlist) => playlist.Entries.Select(e => e.EntryId).ToList();

        [Fact]
        public void Append_KeepsDuplicateTracksAsSeparateEntries()
        {
            // Decision 2: the same track twice is valid, not a collision to deduplicate.
            var same = Entry("e1", "Two Weeks", trackId: "grizzly-2");
            var playlist = PlaylistOf(same);

            var result = PersonalLibraryEdits.Append(playlist, new[] { Entry("e2", "Two Weeks", trackId: "grizzly-2") }, Now);

            Assert.Equal(2, result.Entries.Count);
            Assert.Equal(new[] { "e1", "e2" }, EntryIds(result));
            Assert.Equal(result.Entries[0].Candidates[0], result.Entries[1].Candidates[0]); // same track...
            Assert.NotEqual(result.Entries[0].EntryId, result.Entries[1].EntryId);          // ...distinct rows
        }

        [Fact]
        public void RemoveEntry_RemovesOnlyTheMatchingRow_NotEveryCopyOfThatTrack()
        {
            // The whole reason removal is keyed on EntryId. Both rows are the same track; only
            // the one the player was focused on may disappear.
            var playlist = PlaylistOf(
                Entry("e1", "Two Weeks", trackId: "grizzly-2"),
                Entry("e2", "Two Weeks", trackId: "grizzly-2"),
                Entry("e3", "Home", trackId: "sharpe-1"));

            var result = PersonalLibraryEdits.RemoveEntry(playlist, "e2", Now);

            Assert.Equal(new[] { "e1", "e3" }, EntryIds(result));
        }

        [Fact]
        public void RemoveEntry_UnknownId_ReturnsSourceUnchanged()
        {
            // Lets the caller skip a pointless disk write rather than persisting a no-op.
            var playlist = PlaylistOf(Entry("e1", "A"));

            var result = PersonalLibraryEdits.RemoveEntry(playlist, "nope", Now);

            Assert.Same(playlist, result);
        }

        [Fact]
        public void MoveEntry_Downward_LandsAtTheRequestedIndex()
        {
            var playlist = PlaylistOf(Entry("e1", "A"), Entry("e2", "B"), Entry("e3", "C"), Entry("e4", "D"));

            var result = PersonalLibraryEdits.MoveEntry(playlist, 0, 2, Now);

            Assert.Equal(new[] { "e2", "e3", "e1", "e4" }, EntryIds(result));
        }

        [Fact]
        public void MoveEntry_Upward_LandsAtTheRequestedIndex()
        {
            // The direction that would need index-shift correction if this were implemented
            // as insert-then-remove instead of remove-then-insert.
            var playlist = PlaylistOf(Entry("e1", "A"), Entry("e2", "B"), Entry("e3", "C"), Entry("e4", "D"));

            var result = PersonalLibraryEdits.MoveEntry(playlist, 3, 1, Now);

            Assert.Equal(new[] { "e1", "e4", "e2", "e3" }, EntryIds(result));
        }

        [Theory]
        [InlineData(-1, 1)]
        [InlineData(0, 5)]
        [InlineData(1, 1)]
        public void MoveEntry_OutOfRangeOrNoOp_ReturnsSourceUnchanged(int from, int to)
        {
            // LB/RB at the edge of the list hands this an out-of-range target; it must clamp
            // to "nothing happened", not throw and not write.
            var playlist = PlaylistOf(Entry("e1", "A"), Entry("e2", "B"));

            var result = PersonalLibraryEdits.MoveEntry(playlist, from, to, Now);

            Assert.Same(playlist, result);
        }

        [Fact]
        public void Edits_PreserveIdentityAndCreationTime_AndStampUpdatedAt()
        {
            var playlist = PlaylistOf(Entry("e1", "A"));
            var later = Now.AddHours(3);

            var renamed = PersonalLibraryEdits.WithName(playlist, "Focus Mix", later);

            Assert.Equal("p1", renamed.PlaylistId);
            Assert.Equal(Now, renamed.CreatedAtUtc);
            Assert.Equal(later, renamed.UpdatedAtUtc);
            Assert.Equal("Focus Mix", renamed.Name);
            Assert.Equal(EntryIds(playlist), EntryIds(renamed));
        }

        [Fact]
        public void IndexOfLike_MatchesOnPrimaryCandidateOnly()
        {
            // A like's identity is Candidates[0]. A different track that happens to share a
            // FALLBACK candidate with a liked one must not read as already-liked.
            var likes = new List<LikeEntry>
            {
                new LikeEntry { Candidates = new[] { new TrackReference { SourceId = "s1", TrackId = "a" }, new TrackReference { SourceId = "s2", TrackId = "shared" } } },
                new LikeEntry { Candidates = new[] { new TrackReference { SourceId = "s1", TrackId = "b" } } },
            };

            Assert.Equal(0, PersonalLibraryEdits.IndexOfLike(likes, new TrackReference { SourceId = "s1", TrackId = "a" }));
            Assert.Equal(1, PersonalLibraryEdits.IndexOfLike(likes, new TrackReference { SourceId = "s1", TrackId = "b" }));
            Assert.Equal(-1, PersonalLibraryEdits.IndexOfLike(likes, new TrackReference { SourceId = "s2", TrackId = "shared" }));
            Assert.Equal(-1, PersonalLibraryEdits.IndexOfLike(likes, new TrackReference { SourceId = "s9", TrackId = "a" }));
        }

        [Fact]
        public void EditedPlaylist_SurvivesASerializerRoundTrip_IncludingDuplicates()
        {
            // Ties the edit layer to the persistence layer: a reordered playlist containing a
            // duplicate must come back off disk in exactly the same order, with both rows.
            var playlist = PlaylistOf(
                Entry("e1", "Two Weeks", trackId: "grizzly-2"),
                Entry("e2", "Home", trackId: "sharpe-1"),
                Entry("e3", "Two Weeks", trackId: "grizzly-2"));
            var reordered = PersonalLibraryEdits.MoveEntry(playlist, 2, 0, Now);

            var encoded = PersonalLibrarySerializer.Encode(new PersonalLibraryDocument { Playlists = new[] { reordered } });
            var decoded = PersonalLibrarySerializer.Decode(encoded);

            Assert.Null(decoded.Warning);
            var roundTripped = Assert.Single(decoded.Document.Playlists);
            Assert.Equal(new[] { "e3", "e1", "e2" }, EntryIds(roundTripped));
        }
    }
}
