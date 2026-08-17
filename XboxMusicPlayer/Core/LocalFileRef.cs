using System;
using System.Threading.Tasks;
using System.Threading;
using Windows.Storage;
using Windows.Storage.AccessCache;

namespace Lanternfish.Core
{
    /// <summary>
    /// How a local file is named across the source-agnostic pipeline. TWO forms, deliberately,
    /// because the app acquires local files two different ways since 2026-08-08:
    ///
    ///   • <b>Token</b> — a <c>StorageApplicationPermissions.FutureAccessList</c> token, the only
    ///     durable handle a file picked through <c>FileOpenPicker</c> has. This is the original
    ///     and only form before this date, and every persisted <c>TrackListCache</c> entry
    ///     written before it carries this shape, unprefixed.
    ///   • <b>Path</b> — an absolute filesystem path, resolvable via
    ///     <c>StorageFile.GetFileFromPathAsync</c> because the package declares the
    ///     <c>removableStorage</c> capability plus the file-type associations that scope it (see
    ///     Package.appxmanifest). Used for everything the removable-device scan finds.
    ///
    /// <b>Why the second form exists at all:</b> the FutureAccessList caps at roughly 1000
    /// entries — about 70 albums — which the auto-scan of a real USB music drive blows straight
    /// through. A path costs nothing to store, has no ceiling, and stays valid across launches.
    /// The token form is kept rather than migrated because it is the ONLY way to keep access to a
    /// file the user picked from somewhere the capability doesn't cover.
    ///
    /// <b>Encoding is append-only and backward compatible.</b> <see cref="Encode"/> emits a bare
    /// token unchanged, and prefixes a path with <c>path:</c>. <see cref="Decode"/> therefore
    /// reads every pre-2026-08-08 persisted id and stream URI as a token, which is exactly what
    /// they are. Don't give the token form a prefix later "for symmetry" — that would orphan
    /// every cached track id written before the change.
    /// </summary>
    public readonly struct LocalFileRef
    {
        private const string PathPrefix = "path:";

        /// <summary>The token, or the absolute path — which one is told by <see cref="IsPath"/>.</summary>
        public string Value { get; }

        public bool IsPath { get; }

        private LocalFileRef(string value, bool isPath)
        {
            Value = value;
            IsPath = isPath;
        }

        public static LocalFileRef ForToken(string token) => new LocalFileRef(token, false);

        public static LocalFileRef ForPath(string path) => new LocalFileRef(path, true);

        /// <summary>The wire form: what goes inside a Track.Id, a <c>winrt-storage-file</c> URI and a <c>winrt-local-thumbnail</c> URI. Escaped, so a path containing a URI-significant character survives a round trip through all three.</summary>
        public string Encode() => IsPath ? PathPrefix + Uri.EscapeDataString(Value) : Value;

        public static LocalFileRef Decode(string encoded)
            => encoded.StartsWith(PathPrefix, StringComparison.Ordinal)
                ? ForPath(Uri.UnescapeDataString(encoded.Substring(PathPrefix.Length)))
                : ForToken(encoded);

        /// <summary>
        /// Throws — like both underlying APIs — when the file is gone (drive unplugged, file
        /// deleted, token evicted). Every caller in this app already treats that as "this copy
        /// isn't available right now" rather than an error to surface, which is what
        /// PHILOSOPHY.md §4.6 calls the real safety net.
        /// </summary>
        public Task<StorageFile> ResolveAsync()
            => IsPath
                ? StorageFile.GetFileFromPathAsync(Value).AsTask()
                : StorageApplicationPermissions.FutureAccessList.GetFileAsync(Value).AsTask();

        public Task<StorageFile> ResolveAsync(CancellationToken ct)
            => IsPath
                ? StorageFile.GetFileFromPathAsync(Value).AsTask(ct)
                : StorageApplicationPermissions.FutureAccessList.GetFileAsync(Value).AsTask(ct);
    }
}
