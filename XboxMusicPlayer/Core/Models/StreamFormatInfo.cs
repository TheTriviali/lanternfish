namespace Lanternfish.Core.Models
{
    /// <summary>
    /// What a source will ACTUALLY put on the wire for this track right now - distinct from
    /// <see cref="Track.Format"/>, which is the source's declared/library format and can be
    /// silently replaced by streaming. The gap is real and codified in CLAUDE.md's Streaming
    /// locked-decision row: MediaBrowser-family Opus transcodes server-side to HLS/AAC (Xbox's
    /// inbox Media Foundation stack rejected direct Opus on real hardware, 2026-08-10) even
    /// when the user's own preference is Direct, and either backend also transcodes everything
    /// when the user has explicitly chosen <see cref="RemoteStreamMode.Transcode"/>.
    /// Track.Format never changes to reflect this - it is what the source's library metadata
    /// says the file *is*, not what got sent for this play.
    ///
    /// Deliberately synchronous and derived only from data already on Track plus local
    /// PlaybackPreferences - never a network call, never the resolved stream Uri itself (which
    /// is credential-bearing and must not be shown - see CLAUDE.md's Track Info §5.6 rule and
    /// TrackInfoPage's own "deliberately performs no lookup" header). That's what makes it safe
    /// for a read-only, no-fetch surface to call synchronously in a loop over Populate().
    /// </summary>
    public readonly struct StreamFormatInfo
    {
        public bool IsTranscoded { get; }

        /// <summary>Short, human-facing description, e.g. "Opus (direct)" or
        /// "AAC via HLS (transcoded from Opus)". Never includes a URI, token, or backend id.</summary>
        public string Description { get; }

        public StreamFormatInfo(bool isTranscoded, string description)
        {
            IsTranscoded = isTranscoded;
            Description = description;
        }

        /// <summary>Shared with TrackInfoPage's own "Format" fact so the two labels agree.</summary>
        public static string FormatLabel(AudioFormat format)
            => format == AudioFormat.Unknown ? "Unknown" : format.ToString().ToUpperInvariant();
    }
}
