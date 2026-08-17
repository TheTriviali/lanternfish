using System;
using System.Collections.Generic;
using System.Text;
using Xunit;
using Lanternfish.Personal;

namespace Lanternfish.Personal.Tests
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html §05) - the "Recently played" history and the persisted
    /// shelf layout. Same testing rationale as PersonalLibraryEditsTests: the transforms live in
    /// the portable assembly precisely so this is possible, and the UWP project still has no
    /// test host.
    /// </summary>
    public class RecentEntryTests
    {
        private static readonly DateTimeOffset T0 = new DateTimeOffset(2026, 8, 9, 10, 0, 0, TimeSpan.Zero);

        private static IReadOnlyList<RecentEntry> Record(
            IReadOnlyList<RecentEntry> current, RecentKind kind, string key, string title = "T", string subtitle = "S", int minutes = 0)
            => PersonalLibraryEdits.RecordRecent(current, kind, key, title, subtitle, T0.AddMinutes(minutes), "id-" + kind + "-" + key);

        // --- RecordRecent ---

        [Fact]
        public void RecordRecent_PutsANewContainerAtTheFrontWithCountOne()
        {
            var list = Record(Array.Empty<RecentEntry>(), RecentKind.Album, "radiohead|kid a", "Kid A", "Radiohead");
            list = Record(list, RecentKind.Playlist, "pl-1", "Late Night Tales", "Playlist", minutes: 1);

            Assert.Equal(2, list.Count);
            Assert.Equal("pl-1", list[0].ContainerKey); // most recent first
            Assert.Equal("radiohead|kid a", list[1].ContainerKey);
            Assert.Equal(1, list[0].PlayCount);
        }

        [Fact]
        public void RecordRecent_MovesAnExistingContainerToTheFrontAndIncrementsItsCount()
        {
            var list = Record(Array.Empty<RecentEntry>(), RecentKind.Album, "a");
            list = Record(list, RecentKind.Album, "b", minutes: 1);
            list = Record(list, RecentKind.Album, "a", minutes: 2);

            Assert.Equal(2, list.Count); // moved, not appended
            Assert.Equal("a", list[0].ContainerKey);
            Assert.Equal(2, list[0].PlayCount);
            Assert.Equal("b", list[1].ContainerKey);
            Assert.Equal(1, list[1].PlayCount);
        }

        [Fact]
        public void RecordRecent_KeepsTheOriginalEntryIdWhenMovingAnExistingRowToTheFront()
        {
            // EntryId is what "Remove from Recently played" names, so replaying a container must
            // not silently re-identify its row.
            var first = PersonalLibraryEdits.RecordRecent(Array.Empty<RecentEntry>(), RecentKind.Album, "a", "T", "S", T0, "original-id");
            var second = PersonalLibraryEdits.RecordRecent(first, RecentKind.Album, "a", "T", "S", T0.AddMinutes(1), "a-different-id");

            Assert.Equal("original-id", second[0].EntryId);
        }

        [Fact]
        public void RecordRecent_RefreshesTheDisplaySnapshotAndTimestampOnReplay()
        {
            // The snapshot is only ever a fallback for an unresolvable container, so a stale one
            // is strictly worse than a fresh one - a renamed playlist must show its new name.
            var first = Record(Array.Empty<RecentEntry>(), RecentKind.Playlist, "pl-1", "Old Name", "Playlist · 3 songs");
            var second = Record(first, RecentKind.Playlist, "pl-1", "New Name", "Playlist · 9 songs", minutes: 5);

            Assert.Equal("New Name", second[0].Title);
            Assert.Equal("Playlist · 9 songs", second[0].Subtitle);
            Assert.Equal(T0.AddMinutes(5), second[0].PlayedAtUtc);
        }

        [Fact]
        public void RecordRecent_TreatsTheSameKeyUnderDifferentKindsAsDifferentContainers()
        {
            // An artist and an album can legitimately normalize to the same string ("Weezer" the
            // band, "Weezer" the album), so identity has to be the PAIR, not the key alone.
            var list = Record(Array.Empty<RecentEntry>(), RecentKind.Album, "weezer");
            list = Record(list, RecentKind.Artist, "weezer", minutes: 1);

            Assert.Equal(2, list.Count);
        }

        [Fact]
        public void RecordRecent_CapsAtTwelveAndDropsTheOldest()
        {
            IReadOnlyList<RecentEntry> list = Array.Empty<RecentEntry>();
            for (int i = 0; i < 20; i++) list = Record(list, RecentKind.Album, "album-" + i, minutes: i);

            Assert.Equal(PersonalLibraryEdits.RecentCap, list.Count);
            Assert.Equal("album-19", list[0].ContainerKey);  // newest kept
            Assert.Equal("album-8", list[11].ContainerKey);  // oldest survivor; 0..7 dropped
        }

        [Fact]
        public void RecordRecent_ReplayingTheOldestRowRescuesItFromTheCap()
        {
            IReadOnlyList<RecentEntry> list = Array.Empty<RecentEntry>();
            for (int i = 0; i < PersonalLibraryEdits.RecentCap; i++) list = Record(list, RecentKind.Album, "album-" + i, minutes: i);
            Assert.Equal("album-0", list[PersonalLibraryEdits.RecentCap - 1].ContainerKey);

            list = Record(list, RecentKind.Album, "album-0", minutes: 100);

            Assert.Equal(PersonalLibraryEdits.RecentCap, list.Count);
            Assert.Equal("album-0", list[0].ContainerKey);
            Assert.Equal(2, list[0].PlayCount);
        }

        // --- RemoveRecent ---

        [Fact]
        public void RemoveRecent_RemovesExactlyTheNamedRow()
        {
            var list = Record(Array.Empty<RecentEntry>(), RecentKind.Album, "a");
            list = Record(list, RecentKind.Album, "b", minutes: 1);

            var trimmed = PersonalLibraryEdits.RemoveRecent(list, list[0].EntryId);

            Assert.Single(trimmed);
            Assert.Equal("a", trimmed[0].ContainerKey);
        }

        [Fact]
        public void RemoveRecent_ReturnsTheSameInstanceWhenNothingMatched()
        {
            // The caller skips a whole-document write on this, so it has to be reference-equal.
            var list = Record(Array.Empty<RecentEntry>(), RecentKind.Album, "a");
            Assert.Same(list, PersonalLibraryEdits.RemoveRecent(list, "no-such-id"));
        }

        // --- shelf layout ---

        [Fact]
        public void NormalizeShelves_TurnsAnEmptyStoredListIntoTheDocumentedDefaultOrder()
        {
            var shelves = PersonalLibraryEdits.NormalizeShelves(Array.Empty<ShelfPreference>());

            Assert.Equal(
                new[]
                {
                    ShelfKind.RecentlyPlayed, ShelfKind.RecentlyAdded, ShelfKind.Playlists,
                    ShelfKind.LikedSongs, ShelfKind.FromYourLibrary, ShelfKind.RecentArtists,
                },
                Select(shelves));

            // Re-decided 2026-08-15: only Recently played and From your library ship on by
            // default now (PersonalLibraryEdits.DefaultEnabled's own header has the reasoning).
            foreach (var shelf in shelves)
            {
                bool expectedOn = shelf.Kind == ShelfKind.RecentlyPlayed || shelf.Kind == ShelfKind.FromYourLibrary;
                Assert.Equal(expectedOn, shelf.Enabled);
            }
        }

        [Fact]
        public void NormalizeShelves_KeepsStoredOrderAndBackFillsMissingKinds()
        {
            var stored = new[]
            {
                new ShelfPreference { Kind = ShelfKind.FromYourLibrary, Enabled = true },
                new ShelfPreference { Kind = ShelfKind.RecentlyPlayed, Enabled = false },
            };

            var shelves = PersonalLibraryEdits.NormalizeShelves(stored);

            Assert.Equal(6, shelves.Count);
            Assert.Equal(ShelfKind.FromYourLibrary, shelves[0].Kind);
            Assert.Equal(ShelfKind.RecentlyPlayed, shelves[1].Kind);
            Assert.False(shelves[1].Enabled);                       // stored flag wins
            Assert.Equal(ShelfKind.RecentlyAdded, shelves[2].Kind); // back-filled, default order
        }

        [Fact]
        public void NormalizeShelves_CollapsesADuplicateKindToItsFirstOccurrence()
        {
            var stored = new[]
            {
                new ShelfPreference { Kind = ShelfKind.Playlists, Enabled = false },
                new ShelfPreference { Kind = ShelfKind.Playlists, Enabled = true },
            };

            var shelves = PersonalLibraryEdits.NormalizeShelves(stored);

            Assert.Equal(6, shelves.Count);
            Assert.Equal(ShelfKind.Playlists, shelves[0].Kind);
            Assert.False(shelves[0].Enabled);
            Assert.Equal(-1, PersonalLibraryEdits.IndexOfShelf(Skip(shelves, 1), ShelfKind.Playlists));
        }

        [Fact]
        public void MoveShelf_MovesOneStepAndClampsAtBothEdges()
        {
            var shelves = PersonalLibraryEdits.NormalizeShelves(Array.Empty<ShelfPreference>());

            var moved = PersonalLibraryEdits.MoveShelf(shelves, ShelfKind.Playlists, -1);
            Assert.Equal(ShelfKind.Playlists, moved[1].Kind);
            Assert.Equal(ShelfKind.RecentlyAdded, moved[2].Kind);

            Assert.Same(shelves, PersonalLibraryEdits.MoveShelf(shelves, ShelfKind.RecentlyPlayed, -1)); // already first
            Assert.Same(shelves, PersonalLibraryEdits.MoveShelf(shelves, ShelfKind.RecentArtists, 1));   // already last
        }

        [Fact]
        public void SetShelfEnabled_PreservesPositionSoUnhidingPutsAShelfBackWhereItWas()
        {
            var shelves = PersonalLibraryEdits.NormalizeShelves(Array.Empty<ShelfPreference>());
            int index = PersonalLibraryEdits.IndexOfShelf(shelves, ShelfKind.LikedSongs);

            var hidden = PersonalLibraryEdits.SetShelfEnabled(shelves, ShelfKind.LikedSongs, false);
            var shown = PersonalLibraryEdits.SetShelfEnabled(hidden, ShelfKind.LikedSongs, true);

            Assert.False(hidden[index].Enabled);
            Assert.True(shown[index].Enabled);
            Assert.Equal(index, PersonalLibraryEdits.IndexOfShelf(shown, ShelfKind.LikedSongs));
        }

        // --- serialization ---

        [Fact]
        public void RoundTrip_PreservesRecentsAndShelvesInOrder()
        {
            var doc = new PersonalLibraryDocument
            {
                Recents = new[]
                {
                    new RecentEntry
                    {
                        EntryId = "r1", Kind = RecentKind.Artist, ContainerKey = "boards of canada",
                        Title = "Boards of Canada", Subtitle = "Artist",
                        PlayedAtUtc = T0, PlayCount = 4,
                    },
                    new RecentEntry
                    {
                        EntryId = "r2", Kind = RecentKind.LikedSongs, ContainerKey = string.Empty,
                        Title = "Liked Songs", Subtitle = "42 songs",
                        PlayedAtUtc = T0.AddMinutes(-5), PlayCount = 1,
                    },
                },
                Shelves = new[]
                {
                    new ShelfPreference { Kind = ShelfKind.FromYourLibrary, Enabled = true },
                    new ShelfPreference { Kind = ShelfKind.RecentlyPlayed, Enabled = false },
                },
            };

            var result = PersonalLibrarySerializer.Decode(PersonalLibrarySerializer.Encode(doc));

            Assert.Null(result.Warning);
            Assert.Equal(2, result.Document.Recents.Count);
            Assert.Equal("r1", result.Document.Recents[0].EntryId);
            Assert.Equal(RecentKind.Artist, result.Document.Recents[0].Kind);
            Assert.Equal("boards of canada", result.Document.Recents[0].ContainerKey);
            Assert.Equal(4, result.Document.Recents[0].PlayCount);
            Assert.Equal(T0, result.Document.Recents[0].PlayedAtUtc);
            Assert.Equal(RecentKind.LikedSongs, result.Document.Recents[1].Kind);

            Assert.Equal(2, result.Document.Shelves.Count);
            Assert.Equal(ShelfKind.FromYourLibrary, result.Document.Shelves[0].Kind);
            Assert.False(result.Document.Shelves[1].Enabled);
        }

        [Fact]
        public void Decode_ReadsAV1FileAsAValidDocumentWithEmptyRecentsAndShelves()
        {
            // ⚠ The regression this exists for: Decode originally required an EXACT schemaVersion
            // match, so bumping the constant to 2 without widening that check would have told
            // every existing user their playlists were corrupt and started them over.
            const string v1 = @"{
                ""schemaVersion"": 1,
                ""savedAtUtc"": ""2026-08-08T00:00:00.0000000+00:00"",
                ""playlists"": [{
                    ""playlistId"": ""pl-1"", ""name"": ""Road Trip"",
                    ""createdAtUtc"": ""2026-08-01T00:00:00.0000000+00:00"",
                    ""updatedAtUtc"": ""2026-08-01T00:00:00.0000000+00:00"",
                    ""entries"": [{
                        ""entryId"": ""e1"",
                        ""candidates"": [{ ""sourceId"": ""local"", ""trackId"": ""t1"" }],
                        ""title"": ""Kept"", ""artist"": ""A"", ""album"": ""B"",
                        ""durationSeconds"": 100,
                        ""addedAtUtc"": ""2026-08-01T00:00:00.0000000+00:00""
                    }]
                }],
                ""likes"": [{
                    ""candidates"": [{ ""sourceId"": ""local"", ""trackId"": ""t9"" }],
                    ""title"": ""Also Kept"", ""artist"": ""A"", ""album"": ""B"",
                    ""addedAtUtc"": ""2026-08-01T00:00:00.0000000+00:00""
                }]
            }";

            var result = PersonalLibrarySerializer.Decode(Encoding.UTF8.GetBytes(v1));

            Assert.Null(result.Warning);
            Assert.Equal("Kept", Assert.Single(Assert.Single(result.Document.Playlists).Entries).Title);
            Assert.Equal("Also Kept", Assert.Single(result.Document.Likes).Title);
            Assert.Empty(result.Document.Recents);
            Assert.Empty(result.Document.Shelves);
        }

        [Fact]
        public void Decode_RejectsASchemaVersionNewerThanThisBuildUnderstands()
        {
            var result = PersonalLibrarySerializer.Decode(
                Encoding.UTF8.GetBytes(@"{ ""schemaVersion"": 99, ""playlists"": [], ""likes"": [] }"));

            Assert.NotNull(result.Warning);
            Assert.Empty(result.Document.Playlists);
        }

        [Fact]
        public void Decode_DropsOnlyTheBadRecentRows()
        {
            // Same "skip just this row" policy ReadEntry/ReadLike already use: a row with no
            // entryId can never be removed by the user, and a kind this build doesn't recognize
            // can't be rendered or resolved - but neither is a reason to discard the good rows.
            const string json = @"{
                ""schemaVersion"": 2, ""playlists"": [], ""likes"": [],
                ""recents"": [
                    { ""kind"": ""album"", ""containerKey"": ""no-entry-id"" },
                    { ""entryId"": ""r2"", ""kind"": ""somethingFromTheFuture"", ""containerKey"": ""x"" },
                    { ""entryId"": ""r3"", ""kind"": ""album"", ""containerKey"": ""good"", ""title"": ""Good"" }
                ],
                ""shelves"": [
                    { ""kind"": ""notAShelf"" },
                    { ""kind"": ""likedSongs"", ""enabled"": false }
                ]
            }";

            var result = PersonalLibrarySerializer.Decode(Encoding.UTF8.GetBytes(json));

            Assert.Null(result.Warning);
            var recent = Assert.Single(result.Document.Recents);
            Assert.Equal("r3", recent.EntryId);
            Assert.Equal(1, recent.PlayCount); // absent playCount floors at 1 - the row proves one play

            var shelf = Assert.Single(result.Document.Shelves);
            Assert.Equal(ShelfKind.LikedSongs, shelf.Kind);
            Assert.False(shelf.Enabled);
        }

        [Fact]
        public void Decode_TreatsAShelfRowWithNoEnabledFlagAsShown()
        {
            // Defaulting a missing flag to hidden would let a truncated write silently blank Home.
            var result = PersonalLibrarySerializer.Decode(Encoding.UTF8.GetBytes(
                @"{ ""schemaVersion"": 2, ""playlists"": [], ""likes"": [], ""shelves"": [{ ""kind"": ""playlists"" }] }"));

            Assert.True(Assert.Single(result.Document.Shelves).Enabled);
        }

        private static ShelfKind[] Select(IReadOnlyList<ShelfPreference> shelves)
        {
            var kinds = new ShelfKind[shelves.Count];
            for (int i = 0; i < shelves.Count; i++) kinds[i] = shelves[i].Kind;
            return kinds;
        }

        private static IReadOnlyList<ShelfPreference> Skip(IReadOnlyList<ShelfPreference> shelves, int count)
        {
            var rest = new List<ShelfPreference>();
            for (int i = count; i < shelves.Count; i++) rest.Add(shelves[i]);
            return rest;
        }
    }
}
