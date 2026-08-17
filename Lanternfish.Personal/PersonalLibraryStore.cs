using System.Threading;
using System.Threading.Tasks;

namespace Lanternfish.Personal
{
    /// <summary>
    /// Orchestrates IPersonalStoreBackend + PersonalLibrarySerializer. This is Phase B's
    /// actual deliverable: a store for playlists/Likes whose SaveAsync surfaces failure to
    /// the caller, unlike SourceRegistry.SaveAsync's `catch { /* best-effort */ }`. Personal
    /// listening data (a user's playlists, their Likes) is a worse silent-loss case than
    /// source config (re-typing a server URL) - COMBINED-PLAN.md's Phase B text calls this
    /// out explicitly, so this class is where that requirement actually lives.
    /// </summary>
    public sealed class PersonalLibraryStore
    {
        private readonly IPersonalStoreBackend _backend;

        public PersonalLibraryStore(IPersonalStoreBackend backend)
        {
            _backend = backend;
        }

        /// <summary>
        /// Never throws. LoadWarning is non-null only for "saved but unreadable" (corrupt
        /// bytes / schema mismatch) - see PersonalLibraryDecodeResult's header. A read
        /// failure from the backend itself (I/O error, not "file doesn't exist") is treated
        /// the same as corrupt content: the caller gets PersonalLibraryDocument.Empty plus a
        /// warning, never an unhandled exception.
        /// </summary>
        public async Task<(PersonalLibraryDocument Document, string? LoadWarning, PersonalLoadFailure Failure)> LoadAsync(CancellationToken ct = default)
        {
            byte[]? raw;
            try
            {
                raw = await _backend.ReadAsync(ct);
            }
            catch (System.Exception ex)
            {
                return (PersonalLibraryDocument.Empty, $"Couldn't read the personal library file: {ex.Message}", PersonalLoadFailure.ReadFailed);
            }

            var result = PersonalLibrarySerializer.Decode(raw);
            return (result.Document, result.Warning, result.Failure);
        }

        /// <summary>
        /// The concrete difference from SourceRegistry.SaveAsync: a backend write failure
        /// becomes a failed PersistResult instead of being swallowed, so a caller (the
        /// eventual Phase D playlist UI) can warn the user or retry instead of silently
        /// losing the change.
        /// </summary>
        public async Task<PersistResult> SaveAsync(PersonalLibraryDocument document, CancellationToken ct = default)
        {
            try
            {
                var bytes = PersonalLibrarySerializer.Encode(document);
                await _backend.WriteAsync(bytes, ct);
                return PersistResult.Success;
            }
            catch (System.Exception ex)
            {
                return PersistResult.Failure(ex.Message);
            }
        }

        public Task DeleteAsync() => _backend.DeleteAsync();
    }
}
