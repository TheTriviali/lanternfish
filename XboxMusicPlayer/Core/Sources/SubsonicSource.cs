using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Core.Models;
using Lanternfish.Player.Logic.Lyrics;

namespace Lanternfish.Core.Sources
{
    /// <summary>
    /// Reference implementation for the Subsonic REST API (v1.16.1 shape) and its modern
    /// successor OpenSubsonic. Covers Navidrome, Airsonic-Advanced, Ampache, Gonic, LMS,
    /// Funkwhale, and anything else implementing the spec.
    ///
    /// SCOPE NOTE: this is deliberately NOT the path to Emby or Jellyfin. Emby has no
    /// native Subsonic support (the EmbySonic bridge plugin is unmaintained and not
    /// something to build on), and Jellyfin doesn't ship one either. Both are handled by
    /// their own native clients - see EmbySource.cs / JellyfinSource.cs. This class exists
    /// because OpenSubsonic is the lingua franca of dedicated self-hosted *music* servers,
    /// which is a genuinely different (and better-fitting) category than the general-media
    /// servers - one implementation, many servers.
    ///
    /// Auth uses the token scheme (never send the raw password after the first computation):
    ///   salt  = random string, generated once per app session
    ///   token = hex(md5(password + salt))
    /// Sent as query params on every request: u, t, s, v, c, f=json
    ///
    /// Note the MD5 here is not a security choice on our part - it's what the Subsonic spec
    /// mandates, and it's only as strong as the transport. Prefer HTTPS server URLs, and
    /// surface a warning in the UI if the user configures a plain-http remote (LAN-only is
    /// a reasonable exception).
    /// </summary>
    public sealed class SubsonicSource : IMusicSource, ILyricsSource, IArtistInfoSource, IDisposable
    {
        private const string ClientName = "Lanternfish";
        private const string ApiVersion = "1.16.1";

        private readonly HttpClient _http;
        private readonly bool _ownsHttp;
        private readonly Uri _baseUri;
        private readonly string _username;
        private readonly string _salt;
        private readonly string _token;
        private readonly Dictionary<string, int> _openSubsonicExtensionVersions =
            new(StringComparer.OrdinalIgnoreCase);

        public string SourceId { get; }
        public string DisplayName { get; }
        public string LyricsProviderId => "opensubsonic-native";
        public string LyricsProviderVersion =>
            _openSubsonicExtensionVersions.TryGetValue("songLyrics", out var version)
                ? "songLyrics-" + version
                : "songLyrics-unsupported";

        public SubsonicSource(string sourceId, string displayName, Uri baseUri, string username, string password, HttpClient? httpClient = null)
        {
            SourceId = sourceId;
            DisplayName = displayName;
            _baseUri = baseUri;
            _username = username;
            _ownsHttp = httpClient == null;
            _http = httpClient ?? new HttpClient();

            _salt = Guid.NewGuid().ToString("N").Substring(0, 12);
            _token = Md5Hex(password + _salt);
        }

        /// <summary>
        /// Only disposes the HttpClient this instance created itself (never a caller-supplied
        /// one). Exists for the FAILED-connect path in the add-source wizard - a registered,
        /// live source is app-lifetime and never disposed. See CHANGELOG.md's memory-leak
        /// entry (secondary candidate: discarded connect attempts leaking HttpClients).
        /// </summary>
        public void Dispose()
        {
            if (_ownsHttp) _http.Dispose();
        }

        /// <summary>
        /// Extensions advertised by the server via getOpenSubsonicExtensions. Empty on a
        /// plain legacy Subsonic server. Use this to progressively enhance rather than
        /// assuming capabilities - e.g. only offer transcode-quality options if the server
        /// says it supports the relevant extension.
        /// </summary>
        public IReadOnlyList<string> OpenSubsonicExtensions { get; private set; } = Array.Empty<string>();

        public bool IsOpenSubsonic { get; private set; }

        public async Task<bool> ConnectAsync(CancellationToken ct = default)
        {
            _openSubsonicExtensionVersions.Clear();
            OpenSubsonicExtensions = Array.Empty<string>();
            using var doc = await GetJsonAsync("ping.view", ct: ct).ConfigureAwait(false);
            var root = doc.RootElement.GetProperty("subsonic-response");
            var status = root.GetPropertyOrDefault("status");
            if (!string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase)) return false;

            // OpenSubsonic servers set an "openSubsonic": true flag on the ping response.
            IsOpenSubsonic = root.TryGetProperty("openSubsonic", out var os) &&
                             os.ValueKind == JsonValueKind.True;

            if (IsOpenSubsonic)
            {
                await ProbeExtensionsAsync(ct).ConfigureAwait(false);
            }
            return true;
        }

        private async Task ProbeExtensionsAsync(CancellationToken ct)
        {
            try
            {
                using var doc = await GetJsonAsync("getOpenSubsonicExtensions.view", ct: ct).ConfigureAwait(false);
                var root = doc.RootElement.GetProperty("subsonic-response");
                if (!root.TryGetProperty("openSubsonicExtensions", out var exts) ||
                    exts.ValueKind != JsonValueKind.Array)
                {
                    return;
                }

                var names = new List<string>();
                foreach (var e in exts.EnumerateArray())
                {
                    var name = e.GetPropertyOrDefault("name");
                    if (string.IsNullOrEmpty(name)) continue;
                    names.Add(name!);

                    var maximumVersion = 1;
                    if (e.TryGetProperty("versions", out var versions) && versions.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var candidate in versions.EnumerateArray())
                        {
                            if (candidate.TryGetInt32(out var parsed) && parsed > maximumVersion)
                                maximumVersion = parsed;
                        }
                    }
                    _openSubsonicExtensionVersions[name!] = maximumVersion;
                }
                OpenSubsonicExtensions = names;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Non-fatal: server claimed OpenSubsonic but didn't answer the extensions
                // probe. Degrade to base-spec behaviour rather than failing the connection.
            }
        }

        public async Task<IReadOnlyList<Album>> GetAlbumsAsync(int offset, int limit, CancellationToken ct = default)
        {
            var extra = new Dictionary<string, string>
            {
                ["type"] = "alphabeticalByName",
                ["size"] = limit.ToString(),
                ["offset"] = offset.ToString(),
            };
            using var doc = await GetJsonAsync("getAlbumList2.view", extra, ct).ConfigureAwait(false);
            var root = doc.RootElement.GetProperty("subsonic-response");
            if (!root.TryGetProperty("albumList2", out var albumList) ||
                !albumList.TryGetProperty("album", out var albumsEl))
            {
                return Array.Empty<Album>();
            }

            var result = new List<Album>();
            foreach (var a in albumsEl.EnumerateArray())
            {
                result.Add(new Album
                {
                    Id = $"{SourceId}:{a.GetProperty("id").GetString()}",
                    SourceId = SourceId,
                    Title = a.GetPropertyOrDefault("name") ?? "(unknown)",
                    Artist = a.GetPropertyOrDefault("artist") ?? "(unknown)",
                    Year = a.TryGetProperty("year", out var y) ? y.GetInt32() : (int?)null,
                    TrackCount = a.TryGetProperty("songCount", out var sc) ? sc.GetInt32() : 0,
                    ArtUri = BuildCoverArtUri(a.GetPropertyOrDefault("coverArt")),
                    // "created" is a base-spec AlbumID3 field (it's what getAlbumList2?type=newest
                    // sorts on server-side) - unlike bitDepth/samplingRate this isn't an
                    // OpenSubsonic extension, so it's expected on a plain legacy server too.
                    // ISO 8601 string; parse failure just means "unknown", same as every other
                    // optional field in this mapping.
                    DateCreated = a.TryGetProperty("created", out var cr) && cr.ValueKind == JsonValueKind.String &&
                        DateTimeOffset.TryParse(cr.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.RoundtripKind, out var parsedCreated)
                        ? parsedCreated : (DateTimeOffset?)null,
                });
            }
            return result;
        }

        public async Task<IReadOnlyList<Track>> GetAlbumTracksAsync(string albumId, CancellationToken ct = default)
        {
            var rawId = StripSourcePrefix(albumId);
            using var doc = await GetJsonAsync("getAlbum.view", new() { ["id"] = rawId }, ct).ConfigureAwait(false);
            var root = doc.RootElement.GetProperty("subsonic-response").GetProperty("album");
            if (!root.TryGetProperty("song", out var songsEl))
            {
                return Array.Empty<Track>();
            }

            var tracks = new List<Track>();
            foreach (var s in songsEl.EnumerateArray())
            {
                tracks.Add(MapSong(s));
            }
            return tracks;
        }

        public async Task<IReadOnlyList<Album>> SearchAlbumsAsync(string query, CancellationToken ct = default)
        {
            var extra = new Dictionary<string, string>
            {
                ["query"] = query,
                ["albumCount"] = "25",
                ["songCount"] = "0",
                ["artistCount"] = "0",
            };
            using var doc = await GetJsonAsync("search3.view", extra, ct).ConfigureAwait(false);
            var root = doc.RootElement.GetProperty("subsonic-response");
            if (!root.TryGetProperty("searchResult3", out var sr) || !sr.TryGetProperty("album", out var albumsEl))
            {
                return Array.Empty<Album>();
            }

            return albumsEl.EnumerateArray().Select(a => new Album
            {
                Id = $"{SourceId}:{a.GetProperty("id").GetString()}",
                SourceId = SourceId,
                Title = a.GetPropertyOrDefault("name") ?? "(unknown)",
                Artist = a.GetPropertyOrDefault("artist") ?? "(unknown)",
                ArtUri = BuildCoverArtUri(a.GetPropertyOrDefault("coverArt")),
            }).ToList();
        }

        /// <summary>
        /// R3 (IArtistInfoSource). Two calls, because Subsonic's artist detail is id-keyed and
        /// this app only ever has a name (see IArtistInfoSource's header for why it stays that
        /// way): search3.view resolves the name to an artist id, then getArtistInfo2.view
        /// returns the biography, image and similar artists.
        ///
        /// ⚠ NOT getArtistInfo.view - that is the ID3-less legacy variant keyed on browse-tree
        /// ids, and mixing it with search3's ID3 artist ids returns nothing on some servers
        /// while working on others. The "2" endpoints are the ID3 family this source already
        /// uses everywhere else (getAlbumList2, search3).
        ///
        /// Image preference is large → medium → small: this feeds a hero-sized presentation,
        /// and the caller's cap is advisory here because Subsonic serves fixed sizes rather
        /// than an arbitrary maxDimension. Taking the largest and letting the decode cap do the
        /// bounding matches how BuildCoverArtUri already behaves.
        ///
        /// Any miss - no artist match, no info block, a transport failure - is a null return.
        /// </summary>
        public async Task<ArtistInfo?> GetArtistInfoAsync(string artistName, int maxImageDimension, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(artistName)) return null;

            try
            {
                var lookup = new Dictionary<string, string>
                {
                    ["query"] = artistName,
                    ["artistCount"] = "10",
                    ["albumCount"] = "0",
                    ["songCount"] = "0",
                };

                string? artistId = null;
                string resolvedName = artistName;
                using (var searchDoc = await GetJsonAsync("search3.view", lookup, ct).ConfigureAwait(false))
                {
                    var searchRoot = searchDoc.RootElement.GetProperty("subsonic-response");
                    if (!searchRoot.TryGetProperty("searchResult3", out var sr) ||
                        !sr.TryGetProperty("artist", out var artistsEl) ||
                        artistsEl.ValueKind != JsonValueKind.Array)
                    {
                        return null;
                    }

                    foreach (var a in artistsEl.EnumerateArray())
                    {
                        var name = a.GetPropertyOrDefault("name");
                        // Exact (case-insensitive) only - search3 is fuzzy, and a near miss here
                        // would attach another artist's biography to this page.
                        if (string.IsNullOrEmpty(name) ||
                            !string.Equals(name, artistName, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        artistId = a.GetPropertyOrDefault("id");
                        resolvedName = name!;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(artistId)) return null;

                using var infoDoc = await GetJsonAsync(
                    "getArtistInfo2.view",
                    new Dictionary<string, string> { ["id"] = artistId! },
                    ct).ConfigureAwait(false);

                var infoRoot = infoDoc.RootElement.GetProperty("subsonic-response");
                if (!infoRoot.TryGetProperty("artistInfo2", out var info)) return null;

                var biography = info.GetPropertyOrDefault("biography");
                var imageText =
                    info.GetPropertyOrDefault("largeImageUrl") ??
                    info.GetPropertyOrDefault("mediumImageUrl") ??
                    info.GetPropertyOrDefault("smallImageUrl");

                Uri? image = null;
                if (!string.IsNullOrWhiteSpace(imageText) &&
                    Uri.TryCreate(imageText, UriKind.Absolute, out var parsed))
                {
                    image = parsed;
                }

                var similar = new List<string>();
                if (info.TryGetProperty("similarArtist", out var similarEl) &&
                    similarEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in similarEl.EnumerateArray())
                    {
                        var name = s.GetPropertyOrDefault("name");
                        if (!string.IsNullOrWhiteSpace(name)) similar.Add(name!);
                    }
                }

                // No genres: Subsonic carries genre on albums and songs, never on an artist.
                return new ArtistInfo(
                    resolvedName,
                    biography,
                    image,
                    null,
                    similar,
                    info.GetPropertyOrDefault("musicBrainzId"));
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

        /// <summary>
        /// Phase E1. Same search3.view call SearchAlbumsAsync makes - this endpoint has always
        /// returned songs, albums and artists together, and the album path above was explicitly
        /// throwing the songs away with songCount=0. Here that is inverted: songs are what we
        /// want, and albumCount/artistCount stay 0 because the local crawled index already
        /// answers those two more completely than any capped server result could (see
        /// design/ui-plan-search-e1.md §2).
        ///
        /// Parses through the same MapSong that GetAlbumTracksAsync uses - searchResult3's song
        /// entries are ordinary Child elements with the identical shape, so there is no second
        /// parser to keep in step with the first.
        /// </summary>
        public async Task<IReadOnlyList<Track>> SearchTracksAsync(string query, CancellationToken ct = default)
        {
            var extra = new Dictionary<string, string>
            {
                ["query"] = query,
                ["songCount"] = "25",
                ["albumCount"] = "0",
                ["artistCount"] = "0",
            };
            using var doc = await GetJsonAsync("search3.view", extra, ct).ConfigureAwait(false);
            var root = doc.RootElement.GetProperty("subsonic-response");
            if (!root.TryGetProperty("searchResult3", out var sr) || !sr.TryGetProperty("song", out var songsEl))
            {
                return Array.Empty<Track>();
            }

            var tracks = new List<Track>();
            foreach (var s in songsEl.EnumerateArray())
            {
                tracks.Add(MapSong(s));
            }
            return tracks;
        }

        public Task<Uri> ResolveStreamUriAsync(Track track, CancellationToken ct = default)
        {
            var rawId = StripSourcePrefix(track.Id);
            // maxBitRate=0 alone does NOT guarantee passthrough - confirmed live against a
            // real Subsonic server: maxBitRate=0 with no format param still transcoded a
            // FLAC to mp3 (server-side default transcoding rule fired regardless of the
            // bitrate cap). format=raw is the actual "give me the original bytes,
            // unconditionally skip transcoding" switch - verified it returns the exact
            // source file (Content-Length and magic bytes both matched the real FLAC).
            // Keep both: format=raw is the one doing the work, maxBitRate=0 documents
            // intent and is harmless alongside it. The explicit transcode preference changes
            // both fields: a finite bitrate plus mp3 tells compatible servers to produce the
            // capped remote-friendly output instead.
            var transcode = PlaybackPreferences.RemoteStreamMode == RemoteStreamMode.Transcode;
            var uri = BuildUri("stream.view", new()
            {
                ["id"] = rawId,
                ["maxBitRate"] = transcode ? PlaybackPreferences.RemoteBitrateKbps.ToString() : "0",
                ["format"] = transcode ? "mp3" : "raw",
            });
            return Task.FromResult(uri);
        }

        // Same branch as ResolveStreamUriAsync, read instead of acted on - see
        // StreamFormatInfo's own header for why the two can't be allowed to drift apart.
        public StreamFormatInfo DescribeStreamFormat(Track track)
        {
            bool transcode = PlaybackPreferences.RemoteStreamMode == RemoteStreamMode.Transcode;
            return transcode
                ? new StreamFormatInfo(true, $"MP3 ~{PlaybackPreferences.RemoteBitrateKbps} kbps (transcoded from {StreamFormatInfo.FormatLabel(track.Format)})")
                : new StreamFormatInfo(false, $"{StreamFormatInfo.FormatLabel(track.Format)} (direct)");
        }

        public Task<Uri?> ResolveArtUriAsync(Track track, int maxDimension, CancellationToken ct = default)
        {
            var coverId = string.IsNullOrEmpty(track.ArtItemId)
                ? StripSourcePrefix(track.Id)
                : track.ArtItemId!;
            var uri = BuildUri("getCoverArt.view", new()
            {
                ["id"] = coverId,
                ["size"] = maxDimension.ToString(),
            });
            return Task.FromResult<Uri?>(uri);
        }

        public async Task<LyricDocument?> GetLyricsAsync(Track track, CancellationToken ct = default)
        {
            if (!_openSubsonicExtensionVersions.TryGetValue("songLyrics", out var extensionVersion))
                return null;

            try
            {
                using var doc = await GetJsonAsync(
                    "getLyricsBySongId.view",
                    new Dictionary<string, string>
                    {
                        ["id"] = StripSourcePrefix(track.Id),
                        ["enhanced"] = extensionVersion >= 2 ? "true" : "false",
                    },
                    ct).ConfigureAwait(false);
                return OpenSubsonicLyricParser.Parse(
                    doc.RootElement.GetRawText(),
                    track.SourceId + "\n" + track.Id,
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

        private Track MapSong(JsonElement s)
        {
            var suffix = s.GetPropertyOrDefault("suffix")?.ToLowerInvariant();
            var format = suffix switch
            {
                "flac" => AudioFormat.Flac,
                "mp3" => AudioFormat.Mp3,
                "m4a" or "aac" => AudioFormat.Aac,
                "ogg" => AudioFormat.Ogg,
                "opus" => AudioFormat.Opus,
                "wav" => AudioFormat.Wav,
                _ => AudioFormat.Unknown,
            };

            return new Track
            {
                Id = $"{SourceId}:{s.GetProperty("id").GetString()}",
                SourceId = SourceId,
                Title = s.GetPropertyOrDefault("title") ?? "(unknown)",
                Artist = s.GetPropertyOrDefault("artist") ?? "(unknown)",
                Album = s.GetPropertyOrDefault("album") ?? "(unknown)",
                // ValueKind-guarded, unlike the shape this line was copied from: GetInt32 on a
                // non-number throws, and OpenSubsonic servers are not consistent about whether
                // these arrive as JSON numbers or strings. A tagging quirk on one album must not
                // take out the whole album's track list.
                DiscNumber = s.TryGetProperty("discNumber", out var disc) && disc.ValueKind == JsonValueKind.Number
                    ? disc.GetInt32() : (int?)null,
                TrackNumber = s.TryGetProperty("track", out var t) && t.ValueKind == JsonValueKind.Number
                    ? t.GetInt32() : (int?)null,
                Duration = s.TryGetProperty("duration", out var d) ? TimeSpan.FromSeconds(d.GetInt32()) : TimeSpan.Zero,
                Format = format,
                BitDepth = s.TryGetProperty("bitDepth", out var bd) ? bd.GetInt32() : (int?)null,
                SampleRate = s.TryGetProperty("samplingRate", out var sr) ? sr.GetInt32() : (int?)null,
                SizeBytes = s.TryGetProperty("size", out var sz) ? sz.GetInt64() : (long?)null,
                // Subsonic's coverArt id is its own value, not always the song id - which is
                // why this was already read here for ArtUri. Carrying it on the Track means
                // ResolveArtUriAsync can use the same id instead of guessing with the song's.
                ArtItemId = s.GetPropertyOrDefault("coverArt"),
                ArtUri = BuildCoverArtUri(s.GetPropertyOrDefault("coverArt")),
            };
        }

        private Uri? BuildCoverArtUri(string? coverArtId, int size = 300)
        {
            // `is null or { Length: 0 }` rather than string.IsNullOrEmpty: the UWP BCL's
            // IsNullOrEmpty lacks [NotNullWhen(false)], so flow analysis wouldn't narrow
            // coverArtId to non-null for the dictionary assignment below.
            if (coverArtId is null or { Length: 0 }) return null;
            return BuildUri("getCoverArt.view", new() { ["id"] = coverArtId, ["size"] = size.ToString() });
        }

        private string StripSourcePrefix(string id)
        {
            var prefix = SourceId + ":";
            return id.StartsWith(prefix, StringComparison.Ordinal) ? id.Substring(prefix.Length) : id;
        }

        private async Task<JsonDocument> GetJsonAsync(string endpoint, Dictionary<string, string>? extra = null, CancellationToken ct = default)
        {
            var uri = BuildUri(endpoint, extra);
            using var resp = await _http.GetAsync(uri, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        }

        private Uri BuildUri(string endpoint, Dictionary<string, string>? extra)
        {
            var sb = new StringBuilder();
            sb.Append(_baseUri.ToString().TrimEnd('/'));
            sb.Append("/rest/").Append(endpoint);
            sb.Append("?u=").Append(Uri.EscapeDataString(_username));
            sb.Append("&t=").Append(_token);
            sb.Append("&s=").Append(_salt);
            sb.Append("&v=").Append(ApiVersion);
            sb.Append("&c=").Append(ClientName);
            sb.Append("&f=json");
            if (extra != null)
            {
                foreach (var kv in extra)
                {
                    sb.Append('&').Append(kv.Key).Append('=').Append(Uri.EscapeDataString(kv.Value));
                }
            }
            return new Uri(sb.ToString());
        }

        private static string Md5Hex(string input)
        {
            using var md5 = MD5.Create();
            var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(input));
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    internal static class JsonElementExtensions
    {
        public static string? GetPropertyOrDefault(this JsonElement el, string name)
            => el.TryGetProperty(name, out var v) ? v.GetString() : null;
    }
}
