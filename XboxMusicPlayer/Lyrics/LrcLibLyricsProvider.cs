using System;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;
using Lanternfish.Core.Models;
using Lanternfish.Player.Logic.Lyrics;

namespace Lanternfish.Lyrics
{
    /// <summary>
    /// R5 (glm-work.md §4) - a fourth lyrics provider on the same
    /// <c>ILyricsSource</c>-shaped seam as the source-native ones (Subsonic structured, Jellyfin/
    /// Emby <c>LyricDto</c>, local sidecars), but the only one that is genuinely external:
    /// LRCLIB (https://lrclib.net), keyless, community-sourced. This is the only file in R5 that
    /// touches <see cref="HttpClient"/> - the response shape and the confidence check both live
    /// in the portable, unit-tested <see cref="LrcLibResponseParser"/>.
    ///
    /// Called only from <see cref="LyricsService.NotifyLyricsSurfaceVisible"/>, itself only once
    /// the current track's own source has confirmed a miss AND the lyrics overlay has actually
    /// become visible - never on the eager 5-second/every-track schedule the source-native
    /// providers use. See that method's header for the full trigger gate.
    ///
    /// A provider failure here is a lyric miss, never a playback fault: every exception this
    /// class can throw is caught and turned into null, mirroring the exact shape
    /// <see cref="LyricsService.LoadCurrentAsync"/> already uses around a source's own
    /// <c>GetLyricsAsync</c>.
    /// </summary>
    internal sealed class LrcLibLyricsProvider
    {
        // LRCLIB blocks requests carrying a missing or generic User-Agent outright - this is not
        // a soft throttle, it's a hard 400. The contact address is the app's own support inbox
        // (docs/privacy-policy.html's Contact section), never a developer's personal address -
        // this string ships to every install and is sent on every request.
        private const string UserAgent = "Lanternfish/1.0 (+mailto:lanternfishsupport@gmail.com)";
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

        private readonly HttpClient _http;

        public LrcLibLyricsProvider()
        {
            _http = new HttpClient { Timeout = RequestTimeout };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        }

        public string LyricsProviderId => "lrclib";
        public string LyricsProviderVersion => "1";

        public async Task<LyricDocument?> GetLyricsAsync(Track track, CancellationToken ct = default)
        {
            if (track == null) throw new ArgumentNullException(nameof(track));

            try
            {
                if (!IsNetworkReachable()) return null;

                using var response = await _http.GetAsync(BuildRequestUri(track), ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return null;

                // netstandard2.0 surface (CLAUDE.md's .NET Native rule) - no ReadAsStringAsync(ct).
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var candidate = LrcLibResponseParser.ParseBestCandidate(json, track.Duration);
                if (candidate == null) return null;

                return candidate.IsSynced
                    ? LrcParser.Parse(
                        candidate.LyricsText,
                        new LrcParseOptions(
                            track.SourceId + "\n" + track.Id,
                            LyricsProviderId,
                            LyricsProviderVersion,
                            displayTitle: track.Title))
                    : PlainTextDocument(track, candidate.LyricsText);
            }
            catch (HttpRequestException)
            {
                return null;
            }
            catch (JsonException)
            {
                return null;
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // A request timeout, not caller cancellation (which would rethrow as
                // OperationCanceledException below and be handled by LyricsService as the
                // expected "latest request wins" transition, not a miss).
                return null;
            }
        }

        /// <summary>
        /// Plain (unsynced) lyric text has no LRC timestamps for <see cref="LrcParser"/> to
        /// parse - it is already the whole document, one line per source line.
        /// </summary>
        private LyricDocument PlainTextDocument(Track track, string plainText)
        {
            var lines = plainText.Replace("\r\n", "\n").Split('\n');
            var document = new System.Collections.Generic.List<LyricLine>(lines.Length);
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                document.Add(new LyricLine(null, null, trimmed));
            }

            return new LyricDocument(
                track.SourceId + "\n" + track.Id,
                LyricsProviderId,
                LyricsProviderVersion,
                null,
                track.Title,
                LyricTimingKind.Unsynced,
                document);
        }

        private static Uri BuildRequestUri(Track track)
        {
            var builder = new StringBuilder("https://lrclib.net/api/get?");
            builder.Append("track_name=").Append(Uri.EscapeDataString(track.Title));
            builder.Append("&artist_name=").Append(Uri.EscapeDataString(track.Artist));
            if (!string.IsNullOrEmpty(track.Album))
            {
                builder.Append("&album_name=").Append(Uri.EscapeDataString(track.Album));
            }

            if (track.Duration > TimeSpan.Zero)
            {
                var seconds = (int)Math.Round(track.Duration.TotalSeconds);
                builder.Append("&duration=").Append(seconds.ToString(CultureInfo.InvariantCulture));
            }

            return new Uri(builder.ToString());
        }

        private static bool IsNetworkReachable()
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            return profile != null &&
                   profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
        }
    }
}
