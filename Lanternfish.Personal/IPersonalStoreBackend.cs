using System.Threading;
using System.Threading.Tasks;

namespace Lanternfish.Personal
{
    /// <summary>
    /// Dumb byte I/O only - no JSON, no schema knowledge. The real implementation
    /// (Core/Library/PersonalLibraryBackend.cs in the UWP project) wraps
    /// ApplicationData.Current.LocalFolder; tests use an in-memory fake. Deliberately
    /// allowed to THROW on failure (unlike SourceRegistry's file-access code, which
    /// swallows everything internally) - PersonalLibraryStore is the layer that turns a
    /// thrown exception into an observable PersistResult, so this interface must not eat
    /// the exception itself or there'd be nothing left to observe.
    /// </summary>
    public interface IPersonalStoreBackend
    {
        /// <summary>Null if nothing has ever been saved (no file exists yet) - distinct from a zero-length file, which ReadAsync should also just treat as "never saved" if it ever happens.</summary>
        Task<byte[]?> ReadAsync(CancellationToken ct = default);

        Task WriteAsync(byte[] data, CancellationToken ct = default);

        Task DeleteAsync();
    }
}
