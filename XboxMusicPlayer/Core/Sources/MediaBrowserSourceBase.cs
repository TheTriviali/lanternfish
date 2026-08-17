using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Core.Models;
using Lanternfish.Player.Logic.Lyrics;

namespace Lanternfish.Core.Sources
{
    /// <summary>
    /// Shared implementation for the "MediaBrowser family" of servers: Emby and Jellyfin.
    ///
    /// WHY A SHARED BASE: Jellyfin was forked from Emby, so both speak a near-identical
    /// protocol - same MediaBrowser authorization header format, same /Items query shape,
    /// same /Audio/{id}/stream endpoint. The parts that diverged (auth header name, whether
    /// userId goes in the path or the query string, optional /emby path prefix) are
    /// isolated as virtual members below. Two full independent clients would be ~90%
    /// duplicated code that drifts out of sync.
    ///
    /// AUTH: pluggable via IMediaBrowserAuthStrategy (see MediaBrowserAuth.cs) rather than a
    /// fixed username/password constructor - CLAUDE.md's locked-decisions table fixes the priority order the UI
    /// should offer per server: Jellyfin Quick Connect -> API key -> password; Emby API key
    /// -> password. Every strategy resolves to the same shape (AccessToken + UserId); every
    /// later request repeats the same header with Token="..." appended regardless of which
    /// strategy produced it.
    ///
    /// DeviceId must be STABLE across app launches - both servers create a session/device
    /// record per DeviceId, so a random GUID per launch spams the server's device list. See
    /// Lanternfish.Core.DeviceIdProvider (Phase 4) - persisted in LocalSettings on first run.
    /// </summary>
    public abstract class MediaBrowserSourceBase : IMusicSource, ILyricsSource, IArtistInfoSource, ISongEnumerationSource, IDisposable
    {
        protected const string ClientName = "Lanternfish";
        protected const string ClientVersion = "0.1.0";

        protected readonly HttpClient Http;
        private readonly bool _ownsHttp;
        protected readonly Uri BaseUri;
        private readonly IMediaBrowserAuthStrategy _authStrategy;
        private readonly string _deviceId;

        // Public (was protected) as of item 11 (see CHANGELOG.md's Phase 6.5 entry) - the connect flow
        // needs to read these back out after a successful ConnectAsync to save them via
        // CredentialVault.SaveApiKey, regardless of which IMediaBrowserAuthStrategy produced
        // them (see SourceReconnect.cs's header for why that unification is correct). Setter
        // stays private - only ConnectAsync itself may change these.
        public string? AccessToken { get; private set; }
        public string? UserId { get; private set; }

        public string SourceId { get; }
        public string DisplayName { get; }

        /// <summary>Jellyfin accepts both "Authorization" and "X-Emby-Authorization"; Emby wants "X-Emby-Authorization".</summary>
        protected abstract string AuthHeaderName { get; }

        /// <summary>Some Emby deployments sit under an /emby path prefix. Jellyfin serves from root.</summary>
        protected virtual string PathPrefix => string.Empty;

        /// <summary>
        /// Jellyfin deprecated path-embedded userId (/Users/{id}/Items) in favour of the
        /// query parameter (/Items?userId=...). Emby still uses the path form. NOTE: this
        /// is the single most likely thing to need adjusting against a live server - see
        /// HANDOFF.md's "Known open items" list for what's still unverified.
        /// </summary>
        protected abstract bool UseUserIdAsQueryParam { get; }

        protected abstract string NativeLyricsProviderId { get; }
        protected virtual string NativeLyricsProviderVersion => "1";
        protected virtual bool SupportsNativeLyricsLookup => false;
        public string LyricsProviderId => NativeLyricsProviderId;
        public string LyricsProviderVersion => NativeLyricsProviderVersion;

        protected MediaBrowserSourceBase(
            string sourceId,
            string displayName,
            Uri baseUri,
            IMediaBrowserAuthStrategy authStrategy,
            string deviceId,
            HttpClient? httpClient = null)
        {
            SourceId = sourceId;
            DisplayName = displayName;
            BaseUri = baseUri;
            _authStrategy = authStrategy;
            _deviceId = deviceId;
            _ownsHttp = httpClient == null;
            Http = httpClient ?? new HttpClient();
        }

        /// <summary>
        /// Only disposes the HttpClient this instance created itself (never a caller-supplied
        /// one). Exists for the FAILED-connect path in the add-source wizard - a registered,
        /// live source is app-lifetime and never disposed. See CHANGELOG.md's memory-leak
        /// entry (secondary candidate: discarded connect attempts leaking HttpClients).
        /// </summary>
        public void Dispose()
        {
            if (_ownsHttp) Http.Dispose();
        }

        // Deliberately no ConfigureAwait(false) anywhere in this method: the auth strategy
        // may need the UI thread (QuickConnectAuthStrategy's code-on-screen callback) - see
        // IMediaBrowserAuthStrategy's threading contract in MediaBrowserAuth.cs. Call
        // ConnectAsync from the UI thread.
        public async Task<bool> ConnectAsync(CancellationToken ct = default)
        {
            var authCtx = new MediaBrowserAuthContext(Http, AuthHeaderName, BuildUrl, BuildAuthHeaderValue);
            var result = await _authStrategy.AuthenticateAsync(authCtx, ct);
            if (result == null) return false;

            AccessToken = result.Value.AccessToken;
            UserId = result.Value.UserId;
            return true;
        }

        public async Task<IReadOnlyList<Album>> GetAlbumsAsync(int offset, int limit, CancellationToken ct = default)
        {
            var q = new Dictionary<string, string>
            {
                ["IncludeItemTypes"] = "MusicAlbum",
                ["Recursive"] = "true",
                ["SortBy"] = "SortName",
                ["SortOrder"] = "Ascending",
                ["StartIndex"] = offset.ToString(),
                ["Limit"] = limit.ToString(),
                ["Fields"] = "ProductionYear,ChildCount,DateCreated",
            };

            using var doc = await GetJsonAsync(ItemsEndpoint(q), ct).ConfigureAwait(false);
            return ParseAlbums(doc);
        }

        public async Task<IReadOnlyList<Album>> SearchAlbumsAsync(string query, CancellationToken ct = default)
        {
            var q = new Dictionary<string, string>
            {
                ["IncludeItemTypes"] = "MusicAlbum",
                ["Recursive"] = "true",
                ["SearchTerm"] = query,
                ["Limit"] = "25",
                ["Fields"] = "ProductionYear,ChildCount,DateCreated",
            };

            using var doc = await GetJsonAsync(ItemsEndpoint(q), ct).ConfigureAwait(false);
            return ParseAlbums(doc);
        }

        /// <summary>
        /// Phase E1. The same Items query SearchAlbumsAsync makes, with IncludeItemTypes=Audio
        /// instead of MusicAlbum - and parsed by the same MapTrack that GetAlbumTracksAsync
        /// below already uses, so no new parsing exists to drift out of step.
        ///
        /// Fields carries MediaSources,Path for the same reason GetAlbumTracksAsync does: a
        /// track from here is directly playable (X = play now on a search result), so it needs
        /// the same shape as one that arrived via an album, not a thinner one that would fail
        /// only at playback time.
        /// </summary>
        public async Task<IReadOnlyList<Track>> SearchTracksAsync(string query, CancellationToken ct = default)
        {
            var q = new Dictionary<string, string>
            {
                ["IncludeItemTypes"] = "Audio",
                ["Recursive"] = "true",
                ["SearchTerm"] = query,
                ["Limit"] = "25",
                ["Fields"] = "MediaSources,Path",
            };

            using var doc = await GetJsonAsync(ItemsEndpoint(q), ct).ConfigureAwait(false);
            var items = doc.RootElement.GetProperty("Items");

            var tracks = new List<Track>();
            foreach (var item in items.EnumerateArray())
            {
                tracks.Add(MapTrack(item));
            }
            return tracks;
        }

        public async Task<IReadOnlyList<Track>> GetAlbumTracksAsync(string albumId, CancellationToken ct = default)
        {
            var rawId = StripSourcePrefix(albumId);
            var q = new Dictionary<string, string>
            {
                ["ParentId"] = rawId,
                ["IncludeItemTypes"] = "Audio",
                ["Recursive"] = "true",
                ["SortBy"] = "ParentIndexNumber,IndexNumber,SortName",
                ["Fields"] = "MediaSources,Path",
            };

            using var doc = await GetJsonAsync(ItemsEndpoint(q), ct).ConfigureAwait(false);
            var items = doc.RootElement.GetProperty("Items");

            var tracks = new List<Track>();
            foreach (var item in items.EnumerateArray())
            {
                tracks.Add(MapTrack(item));
            }
            return tracks;
        }

        /// <summary>
        /// R2's fast path (ISongEnumerationSource). The same Items query GetAlbumsAsync makes
        /// with IncludeItemTypes=Audio and no ParentId - one sorted, paged, server-side
        /// enumeration instead of MusicLibrary walking every album.
        ///
        /// ⚠ SortBy=SortName here must stay consistent with whatever MusicLibrary's fallback
        /// path orders by, or the same library lists songs in two different orders depending on
        /// which path served it - see ISongEnumerationSource's header. Fields carries
        /// MediaSources,Path for the same reason SearchTracksAsync does: a row here is directly
        /// playable, so it must arrive in the same shape as one that came via an album.
        /// </summary>
        public async Task<IReadOnlyList<Track>> GetSongsAsync(int offset, int limit, CancellationToken ct = default)
        {
            var q = new Dictionary<string, string>
            {
                ["IncludeItemTypes"] = "Audio",
                ["Recursive"] = "true",
                ["SortBy"] = "SortName",
                ["SortOrder"] = "Ascending",
                ["StartIndex"] = offset.ToString(),
                ["Limit"] = limit.ToString(),
                ["Fields"] = "MediaSources,Path",
            };

            using var doc = await GetJsonAsync(ItemsEndpoint(q), ct).ConfigureAwait(false);
            var items = doc.RootElement.GetProperty("Items");

            var tracks = new List<Track>();
            foreach (var item in items.EnumerateArray())
            {
                tracks.Add(MapTrack(item));
            }
            return tracks;
        }

        /// <summary>
        /// R3 (IArtistInfoSource). Jellyfin and Emby both expose real MusicArtist items, so one
        /// implementation serves both - the same reason every other MediaBrowser behavior lives
        /// on this base rather than in the two subclasses.
        ///
        /// Looks the artist up BY NAME because that is all this app has (see IArtistInfoSource's
        /// header). SearchTerm is a fuzzy match, so the result is filtered back down to an exact
        /// case-insensitive name hit rather than trusted - "Tool" must not resolve to "Toolshed".
        ///
        /// A miss, a 404, or a server that simply has no artist entity is a null return, never
        /// an exception: this decorates a page that must render fine without it.
        /// </summary>
        public async Task<ArtistInfo?> GetArtistInfoAsync(string artistName, int maxImageDimension, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(artistName)) return null;

            try
            {
                var q = new Dictionary<string, string>
                {
                    ["IncludeItemTypes"] = "MusicArtist",
                    ["Recursive"] = "true",
                    ["SearchTerm"] = artistName,
                    ["Limit"] = "10",
                    ["Fields"] = "Overview,Genres,ProviderIds",
                };

                using var doc = await GetJsonAsync(ItemsEndpoint(q), ct).ConfigureAwait(false);
                if (!doc.RootElement.TryGetProperty("Items", out var items) ||
                    items.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }

                foreach (var item in items.EnumerateArray())
                {
                    var name = item.GetStringOrNull("Name");
                    if (string.IsNullOrEmpty(name) ||
                        !string.Equals(name, artistName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var id = item.GetStringOrNull("Id");

                    // Only build an image URI when the server says there IS one. Asking for a
                    // Primary image that doesn't exist yields a 404 the Image control would
                    // render as an empty box - the same class of mistake as building track art
                    // from a song id (see ArtItemIdFor below).
                    Uri? image = null;
                    if (!string.IsNullOrEmpty(id) &&
                        item.TryGetProperty("ImageTags", out var tags) &&
                        tags.ValueKind == JsonValueKind.Object &&
                        tags.TryGetProperty("Primary", out var primary) &&
                        primary.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrEmpty(primary.GetString()))
                    {
                        image = BuildArtUri(id!, maxImageDimension);
                    }

                    var genres = new List<string>();
                    if (item.TryGetProperty("Genres", out var genreArray) &&
                        genreArray.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var genre in genreArray.EnumerateArray())
                        {
                            var text = genre.GetString();
                            if (!string.IsNullOrWhiteSpace(text)) genres.Add(text!);
                        }
                    }

                    string? mbid = null;
                    if (item.TryGetProperty("ProviderIds", out var providers) &&
                        providers.ValueKind == JsonValueKind.Object &&
                        providers.TryGetProperty("MusicBrainzArtist", out var mb) &&
                        mb.ValueKind == JsonValueKind.String)
                    {
                        mbid = mb.GetString();
                    }

                    var overview = item.GetStringOrNull("Overview");

                    // Similar artists would be a second round trip (/Artists/{id}/Similar) for a
                    // field the panel shows last. Deliberately not fetched - one request per
                    // artist visit is the budget. Revisit only if the panel proves it earns it.
                    return new ArtistInfo(name!, overview, image, genres, null, mbid);
                }

                return null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException)
            {
                return null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public Task<Uri> ResolveStreamUriAsync(Track track, CancellationToken ct = default)
        {
            var rawId = StripSourcePrefix(track.Id);
            // Xbox's inbox Media Foundation stack rejected direct Opus playback on real
            // hardware (2026-08-10). A user may also deliberately request transcoding for all
            // remote music; either path stays server-owned rather than adding a second decoder.
            // HLS/AAC is deliberate: both are guaranteed Xbox media formats, and Emby's own
            // Audio Streaming guidance recommends HLS because progressive transcodes make
            // seeking server-managed rather than client-side.
            if (PlaybackPreferences.RemoteStreamMode == RemoteStreamMode.Transcode || track.Format == AudioFormat.Opus)
            {
                var transcode = new Dictionary<string, string>
                {
                    ["UserId"] = UserId ?? string.Empty,
                    ["DeviceId"] = _deviceId,
                    ["MaxStreamingBitrate"] = (PlaybackPreferences.RemoteBitrateKbps * 1000).ToString(),
                    // Exclude Ogg/Opus so the universal endpoint cannot decide to direct-play
                    // the very input Xbox just proved it cannot decode.
                    ["Container"] = "aac,mp3",
                    ["TranscodingContainer"] = "ts",
                    ["TranscodingProtocol"] = "hls",
                    ["AudioCodec"] = "aac",
                    ["MaxSampleRate"] = "48000",
                    ["MaxAudioChannels"] = "2",
                    ["PlaySessionId"] = Guid.NewGuid().ToString("N"),
                    ["api_key"] = AccessToken ?? string.Empty,
                };
                return Task.FromResult(new Uri(BuildUrl($"/Audio/{rawId}/universal", transcode)));
            }

            // static=true means "give me the original file, do not transcode". This is the
            // direct-streaming preference for Xbox-supported formats; Opus remains the one
            // hardware-proven safety exception even when the user otherwise prefers direct.
            var q = new Dictionary<string, string>
            {
                ["static"] = "true",
                ["api_key"] = AccessToken ?? string.Empty,
            };
            return Task.FromResult(new Uri(BuildUrl($"/Audio/{rawId}/stream", q)));
        }

        // Same branch as ResolveStreamUriAsync, read instead of acted on - see
        // StreamFormatInfo's own header for why the two can't be allowed to drift apart.
        public StreamFormatInfo DescribeStreamFormat(Track track)
        {
            bool transcode = PlaybackPreferences.RemoteStreamMode == RemoteStreamMode.Transcode || track.Format == AudioFormat.Opus;
            if (!transcode) return new StreamFormatInfo(false, $"{StreamFormatInfo.FormatLabel(track.Format)} (direct)");

            string why = track.Format == AudioFormat.Opus
                ? $"transcoded from {StreamFormatInfo.FormatLabel(track.Format)} - Opus isn't Xbox-safe direct"
                : $"transcoded from {StreamFormatInfo.FormatLabel(track.Format)}";
            return new StreamFormatInfo(true, $"AAC via HLS ({why})");
        }

        /// <summary>
        /// ⚠ Resolves against <see cref="Track.ArtItemId"/> when the track has one, NOT against
        /// the track's own id. See that field: an audio item on these servers usually has no
        /// Primary image, and this endpoint 404s rather than walking up to the album.
        /// </summary>
        public Task<Uri?> ResolveArtUriAsync(Track track, int maxDimension, CancellationToken ct = default)
        {
            var rawId = string.IsNullOrEmpty(track.ArtItemId)
                ? StripSourcePrefix(track.Id)
                : track.ArtItemId!;
            return Task.FromResult<Uri?>(BuildArtUri(rawId, maxDimension));
        }

        /// <summary>
        /// Jellyfin exposes its native LyricDto at this endpoint. Emby inherits the optional
        /// capability shape but keeps SupportsNativeLyricsLookup false until an official
        /// retrieval contract can be cited; do not guess a Jellyfin endpoint against Emby.
        /// A Jellyfin 404/405 remains a clean capability miss, never a playback dependency.
        /// </summary>
        public async Task<LyricDocument?> GetLyricsAsync(Track track, CancellationToken ct = default)
        {
            if (!SupportsNativeLyricsLookup) return null;
            try
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    BuildUrl($"/Audio/{StripSourcePrefix(track.Id)}/Lyrics"));
                request.Headers.TryAddWithoutValidation(AuthHeaderName, BuildAuthHeaderValue(AccessToken));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound ||
                    response.StatusCode == System.Net.HttpStatusCode.MethodNotAllowed)
                {
                    return null;
                }

                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return MediaBrowserLyricParser.Parse(
                    json,
                    track.SourceId + "\n" + track.Id,
                    LyricsProviderId,
                    LyricsProviderVersion);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException)
            {
                return null;
            }
            catch (JsonException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // --- internals ---

        private IReadOnlyList<Album> ParseAlbums(JsonDocument doc)
        {
            var items = doc.RootElement.GetProperty("Items");
            var albums = new List<Album>();
            foreach (var item in items.EnumerateArray())
            {
                var id = item.GetProperty("Id").GetString()!;
                albums.Add(new Album
                {
                    Id = $"{SourceId}:{id}",
                    SourceId = SourceId,
                    Title = item.GetStringOrNull("Name") ?? "(unknown album)",
                    Artist = item.GetStringOrNull("AlbumArtist") ?? "(unknown artist)",
                    Year = item.TryGetProperty("ProductionYear", out var y) && y.ValueKind == JsonValueKind.Number
                        ? y.GetInt32() : (int?)null,
                    TrackCount = item.TryGetProperty("ChildCount", out var cc) && cc.ValueKind == JsonValueKind.Number
                        ? cc.GetInt32() : 0,
                    ArtUri = BuildArtUri(id, 300),
                    // ISO 8601 string on both servers (e.g. "2021-05-01T12:34:56.0000000Z").
                    // Requested via Fields=DateCreated above - not returned by default, but
                    // needs no IMusicSource change, just this one added field name.
                    DateCreated = item.TryGetProperty("DateCreated", out var dc) && dc.ValueKind == JsonValueKind.String &&
                        DateTimeOffset.TryParse(dc.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.RoundtripKind, out var parsedDate)
                        ? parsedDate : (DateTimeOffset?)null,
                });
            }
            return albums;
        }

        private Track MapTrack(JsonElement item)
        {
            var id = item.GetProperty("Id").GetString()!;
            var artItemId = ArtItemIdFor(item, id);

            // Container/bit-depth live under MediaSources[0].MediaStreams when requested via
            // Fields=MediaSources. Both servers populate this, but shapes vary slightly by
            // version - guard everything.
            var format = AudioFormat.Unknown;
            int? bitDepth = null, sampleRate = null;

            if (item.TryGetProperty("MediaSources", out var sources) &&
                sources.ValueKind == JsonValueKind.Array &&
                sources.GetArrayLength() > 0)
            {
                var src = sources[0];
                format = (src.GetStringOrNull("Container")?.ToLowerInvariant()) switch
                {
                    "flac" => AudioFormat.Flac,
                    "mp3" => AudioFormat.Mp3,
                    "m4a" or "aac" or "mp4" => AudioFormat.Aac,
                    "ogg" => AudioFormat.Ogg,
                    "opus" => AudioFormat.Opus,
                    "wav" => AudioFormat.Wav,
                    "alac" => AudioFormat.Alac,
                    _ => AudioFormat.Unknown,
                };

                if (src.TryGetProperty("MediaStreams", out var streams) && streams.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in streams.EnumerateArray())
                    {
                        if (s.GetStringOrNull("Type") != "Audio") continue;
                        // Emby can report an Opus elementary stream in an "ogg" container.
                        // Container alone would mislabel it as Vorbis and bypass the Xbox
                        // transcode fallback, so the actual audio codec is authoritative.
                        if (string.Equals(s.GetStringOrNull("Codec"), "opus", StringComparison.OrdinalIgnoreCase))
                            format = AudioFormat.Opus;
                        if (s.TryGetProperty("BitDepth", out var bd) && bd.ValueKind == JsonValueKind.Number)
                            bitDepth = bd.GetInt32();
                        if (s.TryGetProperty("SampleRate", out var sr) && sr.ValueKind == JsonValueKind.Number)
                            sampleRate = sr.GetInt32();
                        break;
                    }
                }
            }

            return new Track
            {
                Id = $"{SourceId}:{id}",
                SourceId = SourceId,
                Title = item.GetStringOrNull("Name") ?? "(unknown)",
                Artist = item.GetStringOrNull("AlbumArtist") ?? item.GetStringOrNull("Artists") ?? "(unknown)",
                Album = item.GetStringOrNull("Album") ?? "(unknown)",
                DiscNumber = item.TryGetProperty("ParentIndexNumber", out var disc) && disc.ValueKind == JsonValueKind.Number
                    ? disc.GetInt32() : (int?)null,
                TrackNumber = item.TryGetProperty("IndexNumber", out var idx) && idx.ValueKind == JsonValueKind.Number
                    ? idx.GetInt32() : (int?)null,
                // RunTimeTicks is in 100-nanosecond units (standard .NET tick).
                Duration = item.TryGetProperty("RunTimeTicks", out var ticks) && ticks.ValueKind == JsonValueKind.Number
                    ? TimeSpan.FromTicks(ticks.GetInt64()) : TimeSpan.Zero,
                Format = format,
                BitDepth = bitDepth,
                SampleRate = sampleRate,
                PreferDirectStream = format != AudioFormat.Opus,
                ArtItemId = artItemId,
                ArtUri = BuildArtUri(artItemId, 300),
            };
        }

        /// <summary>
        /// Which item's Primary image represents this song. Prefer the song's own image when
        /// it actually has one (a standalone file with embedded art the server extracted),
        /// otherwise the album's.
        ///
        /// ⚠ The fallback is the normal case, not the exotic one: Jellyfin and Emby both hang
        /// the artwork off the album item and leave ImageTags empty on the tracks, and
        /// /Items/{songId}/Images/Primary answers 404 instead of walking up to the parent. The
        /// library grid never saw this because it builds its URIs from album ids.
        /// </summary>
        private static string ArtItemIdFor(JsonElement item, string songId)
        {
            if (item.TryGetProperty("ImageTags", out var tags) &&
                tags.ValueKind == JsonValueKind.Object &&
                tags.TryGetProperty("Primary", out var primary) &&
                primary.ValueKind == JsonValueKind.String &&
                !string.IsNullOrEmpty(primary.GetString()))
            {
                return songId;
            }

            var albumId = item.GetStringOrNull("AlbumId");
            return string.IsNullOrEmpty(albumId) ? songId : albumId!;
        }

        private Uri? BuildArtUri(string itemId, int maxDimension)
        {
            var q = new Dictionary<string, string>
            {
                ["maxWidth"] = maxDimension.ToString(),
                ["maxHeight"] = maxDimension.ToString(),
                ["api_key"] = AccessToken ?? string.Empty,
            };
            return new Uri(BuildUrl($"/Items/{itemId}/Images/Primary", q));
        }

        /// <summary>Builds the item-query endpoint, honouring the userId-in-path vs userId-in-query divergence.</summary>
        private string ItemsEndpoint(Dictionary<string, string> query)
        {
            if (UseUserIdAsQueryParam)
            {
                query["userId"] = UserId ?? string.Empty;
                return BuildUrl("/Items", query);
            }
            return BuildUrl($"/Users/{UserId}/Items", query);
        }

        protected async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation(AuthHeaderName, BuildAuthHeaderValue(AccessToken));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var resp = await Http.SendAsync(request, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            return JsonDocument.Parse(json);
        }

        private string BuildAuthHeaderValue(string? token)
        {
            var sb = new StringBuilder();
            sb.Append("MediaBrowser ");
            sb.Append($"Client=\"{ClientName}\", ");
            sb.Append("Device=\"Xbox\", ");
            sb.Append($"DeviceId=\"{_deviceId}\", ");
            sb.Append($"Version=\"{ClientVersion}\"");
            if (!string.IsNullOrEmpty(token))
            {
                sb.Append($", Token=\"{token}\"");
            }
            return sb.ToString();
        }

        protected string BuildUrl(string path, Dictionary<string, string>? query = null)
        {
            var sb = new StringBuilder();
            sb.Append(BaseUri.ToString().TrimEnd('/'));
            sb.Append(PathPrefix);
            sb.Append(path);
            if (query is { Count: > 0 })
            {
                sb.Append('?');
                var first = true;
                foreach (var kv in query)
                {
                    if (!first) sb.Append('&');
                    sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value));
                    first = false;
                }
            }
            return sb.ToString();
        }

        protected string StripSourcePrefix(string id)
        {
            var prefix = SourceId + ":";
            return id.StartsWith(prefix, StringComparison.Ordinal) ? id.Substring(prefix.Length) : id;
        }
    }

    internal static class MediaBrowserJsonExtensions
    {
        public static string? GetStringOrNull(this JsonElement el, string name)
        {
            if (!el.TryGetProperty(name, out var v)) return null;
            return v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                // "Artists" comes back as an array on both servers - flatten it.
                JsonValueKind.Array when v.GetArrayLength() > 0 => v[0].GetString(),
                _ => null,
            };
        }
    }
}
