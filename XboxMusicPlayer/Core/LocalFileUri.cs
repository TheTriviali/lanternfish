using System;

namespace Lanternfish.Core
{
    /// <summary>
    /// The winrt-storage-file:///{ref} URI scheme carries an encoded <see cref="LocalFileRef"/>
    /// (a FutureAccessList token, or a path since 2026-08-08 - see that type for the split)
    /// through the source-agnostic
    /// Track.StreamUri / IMusicSource.ResolveStreamUriAsync pipeline, which is Uri-typed
    /// for every source - Subsonic/Jellyfin/Emby hand back real http(s) URLs, but local
    /// files have no natural URL, so this is the deliberate stand-in PlaybackEngine
    /// special-cases when building a MediaSource.
    ///
    /// Lives here (Core), not on LocalFileSource (Core.Sources) or PlaybackEngine
    /// (Playback), specifically to avoid a circular dependency: LocalFileSource builds
    /// these, PlaybackEngine parses them, and Core has no dependency on Playback while
    /// Playback already depends on Core - putting this on either endpoint would create a
    /// cycle.
    ///
    /// Hierarchical form (triple slash) rather than the bare "scheme:token" form used
    /// before Phase 6 - deliberate, since .NET's Uri class only reliably treats an
    /// unregistered custom scheme as hierarchical (giving a working AbsolutePath) when the
    /// string actually looks hierarchical. "scheme:opaquedata" risks being parsed as an
    /// opaque URI instead, which doesn't expose the token cleanly.
    /// </summary>
    public static class LocalFileUri
    {
        private const string Scheme = "winrt-storage-file";

        public static Uri Build(LocalFileRef fileRef)
            => new Uri($"{Scheme}:///{Uri.EscapeDataString(fileRef.Encode())}");

        /// <summary>
        /// Reads back what Build wrote. A URI written before the path form existed decodes as a
        /// token, unchanged - see LocalFileRef's encoding note, since persisted TrackListCache
        /// entries go through here.
        /// </summary>
        public static bool TryGetRef(Uri uri, out LocalFileRef fileRef)
        {
            if (uri.Scheme != Scheme)
            {
                fileRef = LocalFileRef.ForToken(string.Empty);
                return false;
            }
            fileRef = LocalFileRef.Decode(Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')));
            return true;
        }
    }
}
