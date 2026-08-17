using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Lanternfish.Personal;

namespace Lanternfish.Personal.Tests
{
    public class PersonalLibrarySerializerTests
    {
        private static TrackReference Ref(string sourceId, string trackId) =>
            new TrackReference { SourceId = sourceId, TrackId = trackId };

        private static PlaylistEntry Entry(string entryId, params TrackReference[] candidates) =>
            new PlaylistEntry
            {
                EntryId = entryId,
                Candidates = candidates,
                Title = "Title " + entryId,
                Artist = "Artist",
                Album = "Album",
                Duration = TimeSpan.FromSeconds(217),
                AddedAtUtc = new DateTimeOffset(2026, 8, 9, 12, 0, 0, TimeSpan.Zero),
            };

        [Fact]
        public void RoundTrip_PreservesPlaylistsAndLikesInOrder()
        {
            var playlist = new Playlist
            {
                PlaylistId = "pl-1",
                Name = "Road Trip",
                CreatedAtUtc = new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero),
                UpdatedAtUtc = new DateTimeOffset(2026, 8, 9, 0, 0, 0, TimeSpan.Zero),
                Entries = new[]
                {
                    Entry("e1", Ref("subsonic-1", "t1"), Ref("jellyfin-1", "t1-alt")),
                    Entry("e2", Ref("local", "t2")),
                },
            };
            var like = new LikeEntry
            {
                Candidates = new[] { Ref("subsonic-1", "t9") },
                Title = "Liked Track",
                Artist = "Someone",
                Album = "Somewhere",
                AddedAtUtc = new DateTimeOffset(2026, 8, 5, 0, 0, 0, TimeSpan.Zero),
            };
            var doc = new PersonalLibraryDocument { Playlists = new[] { playlist }, Likes = new[] { like } };

            var bytes = PersonalLibrarySerializer.Encode(doc);
            var result = PersonalLibrarySerializer.Decode(bytes);

            Assert.Null(result.Warning);
            var loadedPlaylist = Assert.Single(result.Document.Playlists);
            Assert.Equal("pl-1", loadedPlaylist.PlaylistId);
            Assert.Equal("Road Trip", loadedPlaylist.Name);
            Assert.Equal(2, loadedPlaylist.Entries.Count);
            Assert.Equal("e1", loadedPlaylist.Entries[0].EntryId); // order preserved
            Assert.Equal("e2", loadedPlaylist.Entries[1].EntryId);
            Assert.Equal(2, loadedPlaylist.Entries[0].Candidates.Count);
            Assert.Equal("subsonic-1", loadedPlaylist.Entries[0].Candidates[0].SourceId); // rank order preserved
            Assert.Equal("jellyfin-1", loadedPlaylist.Entries[0].Candidates[1].SourceId);

            var loadedLike = Assert.Single(result.Document.Likes);
            Assert.Equal("Liked Track", loadedLike.Title);
            Assert.Equal("t9", loadedLike.Candidates[0].TrackId);
        }

        [Fact]
        public void RoundTrip_DuplicatePlaylistEntries_BothSurvive()
        {
            // Same candidates/title, different EntryId - Decision 2's "duplicate entries
            // are valid" requirement.
            var playlist = new Playlist
            {
                PlaylistId = "pl-dupe",
                Name = "Repeat",
                Entries = new[]
                {
                    Entry("e1", Ref("subsonic-1", "same-track")),
                    Entry("e2", Ref("subsonic-1", "same-track")),
                },
            };
            var doc = new PersonalLibraryDocument { Playlists = new[] { playlist } };

            var result = PersonalLibrarySerializer.Decode(PersonalLibrarySerializer.Encode(doc));

            var loaded = result.Document.Playlists[0];
            Assert.Equal(2, loaded.Entries.Count);
            Assert.Equal("e1", loaded.Entries[0].EntryId);
            Assert.Equal("e2", loaded.Entries[1].EntryId);
            Assert.Equal(loaded.Entries[0].Candidates[0].TrackId, loaded.Entries[1].Candidates[0].TrackId);
        }

        [Fact]
        public void Decode_UnrecognizedSchemaVersion_ReturnsEmptyWithWarning()
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes("{\"schemaVersion\":9999,\"playlists\":[],\"likes\":[]}");

            var result = PersonalLibrarySerializer.Decode(bytes);

            Assert.NotNull(result.Warning);
            Assert.Empty(result.Document.Playlists);
            Assert.Empty(result.Document.Likes);
        }

        [Fact]
        public void Decode_GarbageBytes_ReturnsEmptyWithWarning_DoesNotThrow()
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes("not json at all {{{");

            var result = PersonalLibrarySerializer.Decode(bytes);

            Assert.NotNull(result.Warning);
            Assert.Empty(result.Document.Playlists);
        }

        [Fact]
        public void Decode_NullOrEmptyBytes_TreatedAsNeverSaved_NoWarning()
        {
            Assert.Null(PersonalLibrarySerializer.Decode(null).Warning);
            Assert.Null(PersonalLibrarySerializer.Decode(Array.Empty<byte>()).Warning);
        }

        [Fact]
        public void Decode_EntryWithNoCandidates_IsDropped_ButSiblingRowsSurvive()
        {
            var playlist = new Playlist
            {
                PlaylistId = "pl-1",
                Name = "Mixed",
                Entries = new[]
                {
                    Entry("good", Ref("subsonic-1", "t1")),
                    new PlaylistEntry { EntryId = "bad-no-candidates", Candidates = Array.Empty<TrackReference>() },
                },
            };
            var doc = new PersonalLibraryDocument { Playlists = new[] { playlist } };

            var result = PersonalLibrarySerializer.Decode(PersonalLibrarySerializer.Encode(doc));

            var loaded = Assert.Single(result.Document.Playlists).Entries;
            var entry = Assert.Single(loaded);
            Assert.Equal("good", entry.EntryId);
        }

        [Fact]
        public void Decode_EntryWithUnregisteredSourceCandidates_StaysPresent()
        {
            // "Unavailable" (no currently-registered source can satisfy any candidate) is a
            // resolution-time concept, not a parse-time one - the row must still round-trip.
            var playlist = new Playlist
            {
                PlaylistId = "pl-1",
                Name = "Offline Server",
                Entries = new[] { Entry("e1", Ref("a-server-that-no-longer-exists", "t1")) },
            };
            var doc = new PersonalLibraryDocument { Playlists = new[] { playlist } };

            var result = PersonalLibrarySerializer.Decode(PersonalLibrarySerializer.Encode(doc));

            var entry = Assert.Single(Assert.Single(result.Document.Playlists).Entries);
            Assert.Equal("a-server-that-no-longer-exists", entry.Candidates[0].SourceId);
        }
    }
}
