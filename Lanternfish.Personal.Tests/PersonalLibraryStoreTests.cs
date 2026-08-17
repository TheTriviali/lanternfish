using System;
using System.Threading.Tasks;
using Xunit;
using Lanternfish.Personal;

namespace Lanternfish.Personal.Tests
{
    public class PersonalLibraryStoreTests
    {
        [Fact]
        public async Task LoadAsync_NothingEverSaved_ReturnsEmptyWithNoWarning()
        {
            var store = new PersonalLibraryStore(new FakePersonalStoreBackend());

            var (document, warning, _) = await store.LoadAsync();

            Assert.Null(warning);
            Assert.Empty(document.Playlists);
            Assert.Empty(document.Likes);
        }

        [Fact]
        public async Task SaveThenLoad_RoundTrips()
        {
            var backend = new FakePersonalStoreBackend();
            var store = new PersonalLibraryStore(backend);
            var playlist = new Playlist
            {
                PlaylistId = "pl-1",
                Name = "Test",
                Entries = new[]
                {
                    new PlaylistEntry
                    {
                        EntryId = "e1",
                        Candidates = new[] { new TrackReference { SourceId = "subsonic-1", TrackId = "t1" } },
                        Title = "A Song",
                    },
                },
            };

            var saveResult = await store.SaveAsync(new PersonalLibraryDocument { Playlists = new[] { playlist } });
            Assert.True(saveResult.Succeeded);
            Assert.Null(saveResult.ErrorMessage);

            var (loaded, warning, _) = await store.LoadAsync();
            Assert.Null(warning);
            Assert.Single(loaded.Playlists);
            Assert.Equal("Test", loaded.Playlists[0].Name);
        }

        [Fact]
        public async Task SaveAsync_BackendThrows_ReturnsFailedPersistResult_DoesNotThrow()
        {
            // This is Phase B's actual requirement: unlike SourceRegistry.SaveAsync's
            // catch{}, a write failure here must be observable by the caller.
            var backend = new FakePersonalStoreBackend { ThrowOnWrite = true, WriteFailureMessage = "disk is full" };
            var store = new PersonalLibraryStore(backend);

            var result = await store.SaveAsync(PersonalLibraryDocument.Empty);

            Assert.False(result.Succeeded);
            Assert.Equal("disk is full", result.ErrorMessage);
        }

        [Fact]
        public async Task LoadAsync_BackendThrowsOnRead_ReturnsEmptyWithWarning_DoesNotThrow()
        {
            var store = new PersonalLibraryStore(new ThrowingReadBackend());

            var (document, warning, _) = await store.LoadAsync();

            Assert.NotNull(warning);
            Assert.Empty(document.Playlists);
        }

        private sealed class ThrowingReadBackend : IPersonalStoreBackend
        {
            public Task<byte[]?> ReadAsync(System.Threading.CancellationToken ct = default) =>
                throw new InvalidOperationException("access denied");

            public Task WriteAsync(byte[] data, System.Threading.CancellationToken ct = default) => Task.CompletedTask;

            public Task DeleteAsync() => Task.CompletedTask;
        }
    }
}
