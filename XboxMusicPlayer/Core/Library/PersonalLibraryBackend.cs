using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;
using Lanternfish.Personal;

namespace Lanternfish.Core.Library
{
    /// <summary>
    /// Phase B (HANDOFF.md) - the WinRT half of the personal-library store. Thin dumb-I/O
    /// wrapper implementing Lanternfish.Personal.IPersonalStoreBackend; all JSON
    /// shape/versioning knowledge lives in the portable PersonalLibrarySerializer, not
    /// here - this class only moves bytes.
    ///
    /// Uses ApplicationData.Current.LocalFolder (durable config), same choice
    /// SourceRegistry.cs makes and for the same reason (see its own header): a user's
    /// playlists/Likes are data whose loss meaningfully hurts them, not a reclaimable
    /// cache, so this must NOT live in LocalCacheFolder alongside LibraryIndex/
    /// TrackListCache/ArtCache.
    ///
    /// Deliberately THROWS on failure rather than swallowing (unlike SourceRegistry's own
    /// file access) - PersonalLibraryStore.SaveAsync is what turns an exception from here
    /// into an observable PersistResult; if this class ate the exception itself there'd be
    /// nothing left for that layer to surface.
    ///
    /// Not registered anywhere app-wide yet (no App.xaml.cs singleton) - there is no UI
    /// consumer until Phase D's playlist/Likes screens exist. Building this now, without
    /// wiring it up, is this phase's one deliberate "seam, not a feature" call.
    /// </summary>
    public sealed class PersonalLibraryBackend : IPersonalStoreBackend
    {
        private const string FileName = "PersonalLibrary.json";

        public async Task<byte[]?> ReadAsync(CancellationToken ct = default)
        {
            var folder = ApplicationData.Current.LocalFolder;
            if (!(await folder.TryGetItemAsync(FileName) is StorageFile file)) return null;

            ct.ThrowIfCancellationRequested();

            var buffer = await FileIO.ReadBufferAsync(file);
            var raw = new byte[buffer.Length];
            using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(raw);
            return raw;
        }

        public async Task WriteAsync(byte[] data, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();

            var folder = ApplicationData.Current.LocalFolder;
            var file = await folder.CreateFileAsync(FileName, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteBytesAsync(file, data);
        }

        public async Task DeleteAsync()
        {
            var folder = ApplicationData.Current.LocalFolder;
            if (await folder.TryGetItemAsync(FileName) is StorageFile file) await file.DeleteAsync();
        }
    }
}
