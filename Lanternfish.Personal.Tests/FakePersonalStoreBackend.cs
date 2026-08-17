using System;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Personal;

namespace Lanternfish.Personal.Tests
{
    /// <summary>In-memory stand-in for the real ApplicationData.LocalFolder-backed implementation. WriteAsync can be told to throw, to prove PersonalLibraryStore.SaveAsync turns that into a failed PersistResult instead of swallowing it.</summary>
    public sealed class FakePersonalStoreBackend : IPersonalStoreBackend
    {
        private byte[]? _stored;

        public bool ThrowOnWrite { get; set; }
        public string WriteFailureMessage { get; set; } = "Simulated write failure.";

        public Task<byte[]?> ReadAsync(CancellationToken ct = default) => Task.FromResult(_stored);

        public Task WriteAsync(byte[] data, CancellationToken ct = default)
        {
            if (ThrowOnWrite) throw new InvalidOperationException(WriteFailureMessage);
            _stored = data;
            return Task.CompletedTask;
        }

        public Task DeleteAsync()
        {
            _stored = null;
            return Task.CompletedTask;
        }
    }
}
