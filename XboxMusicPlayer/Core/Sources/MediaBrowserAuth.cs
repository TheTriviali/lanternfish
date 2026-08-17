using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lanternfish.Core.Sources
{
    /// <summary>
    /// Everything an auth strategy needs to talk to a MediaBrowser-family server (Jellyfin
    /// or Emby) without duplicating MediaBrowserSourceBase's URL/header-building logic -
    /// BuildUrl and BuildAuthHeaderValue are handed in as delegates bound to the owning
    /// source's own (private) methods, so there's exactly one implementation of each, not
    /// one in the base class and a second copy here.
    /// </summary>
    public sealed class MediaBrowserAuthContext
    {
        public HttpClient Http { get; }
        public string AuthHeaderName { get; }

        private readonly Func<string, Dictionary<string, string>?, string> _buildUrl;
        private readonly Func<string?, string> _buildAuthHeaderValue;

        public MediaBrowserAuthContext(
            HttpClient http,
            string authHeaderName,
            Func<string, Dictionary<string, string>?, string> buildUrl,
            Func<string?, string> buildAuthHeaderValue)
        {
            Http = http;
            AuthHeaderName = authHeaderName;
            _buildUrl = buildUrl;
            _buildAuthHeaderValue = buildAuthHeaderValue;
        }

        public string BuildUrl(string path, Dictionary<string, string>? query = null) => _buildUrl(path, query);

        /// <summary>The unauthenticated device-identity header (no Token=) - what /QuickConnect/Initiate and the AuthenticateByName call itself send.</summary>
        public string BuildDeviceHeaderValue() => _buildAuthHeaderValue(null);
    }

    public readonly struct MediaBrowserAuthResult
    {
        public string AccessToken { get; }
        public string UserId { get; }

        public MediaBrowserAuthResult(string accessToken, string userId)
        {
            AccessToken = accessToken;
            UserId = userId;
        }
    }

    /// <summary>
    /// One authentication method against a Jellyfin/Emby server. CLAUDE.md's locked-decisions table locks the
    /// priority order the UI should offer these in: Jellyfin Quick Connect -> API key ->
    /// password; Emby API key -> password (no Quick Connect - it's a Jellyfin-only feature).
    ///
    /// THREAD AFFINITY (QuickConnectAuthStrategy only, but the contract is on the interface
    /// for consistency): none of these implementations use ConfigureAwait(false). Quick
    /// Connect needs to invoke a caller-supplied UI callback (the code-on-screen moment) on
    /// the UI thread, and the simplest way to guarantee that is to never leave the UI
    /// SynchronizationContext in the first place - same reasoning as ArtCache. Call
    /// AuthenticateAsync from the UI thread.
    /// </summary>
    public interface IMediaBrowserAuthStrategy
    {
        Task<MediaBrowserAuthResult?> AuthenticateAsync(MediaBrowserAuthContext ctx, CancellationToken ct);
    }

    /// <summary>The original (and still lowest-priority) method: POST /Users/AuthenticateByName with a plaintext password. Miserable on a controller, but the universal fallback.</summary>
    public sealed class PasswordAuthStrategy : IMediaBrowserAuthStrategy
    {
        private readonly string _username;
        private readonly string _password;

        public PasswordAuthStrategy(string username, string password)
        {
            _username = username;
            _password = password;
        }

        public async Task<MediaBrowserAuthResult?> AuthenticateAsync(MediaBrowserAuthContext ctx, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, ctx.BuildUrl("/Users/AuthenticateByName"));
            request.Headers.TryAddWithoutValidation(ctx.AuthHeaderName, ctx.BuildDeviceHeaderValue());
            request.Content = new StringContent(WriteJson(_username, _password), Encoding.UTF8, "application/json");

            using var resp = await ctx.Http.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return ParseAuthResponse(doc);
        }

        // Hand-built via Utf8JsonWriter, not JsonSerializer.Serialize(new {...}) - see
        // MediaBrowserSourceBase's header comment on why (.NET Native/anonymous types).
        private static string WriteJson(string username, string password)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("Username", username);
                writer.WriteString("Pw", password);
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        internal static MediaBrowserAuthResult? ParseAuthResponse(JsonDocument doc)
        {
            var token = doc.RootElement.TryGetProperty("AccessToken", out var t) ? t.GetString() : null;
            var userId = doc.RootElement.TryGetProperty("User", out var u) && u.TryGetProperty("Id", out var idEl)
                ? idEl.GetString() : null;
            return string.IsNullOrEmpty(token) || string.IsNullOrEmpty(userId)
                ? null
                : new MediaBrowserAuthResult(token!, userId!);
        }
    }

    /// <summary>
    /// Jellyfin-only. Flow (see CHANGELOG.md's Phase 5 entry):
    ///   POST /QuickConnect/Initiate               -> { Secret, Code }
    ///   (show Code on the TV; approval happens on a SEPARATE device running the Jellyfin
    ///    app, which is not this client's concern)
    ///   poll GET /QuickConnect/Connect?secret=...  -> { Authenticated: bool }
    ///   POST /Users/AuthenticateWithQuickConnect   -> { AccessToken, User: { Id } }
    ///
    /// NOT YET VERIFIED AGAINST A LIVE SERVER. Field names (Secret/Code/Authenticated) are
    /// per Jellyfin's published API shape, but this project's own pattern for every prior
    /// phase has been "curl smoke test first, fix endpoint drift here" - that hasn't
    /// happened yet for this endpoint family because there's no Jellyfin server to test
    /// against in this session. Treat this implementation as the Phase 2/3 spike-equivalent
    /// of "written from documentation, not yet proven" until that happens.
    /// </summary>
    public sealed class QuickConnectAuthStrategy : IMediaBrowserAuthStrategy
    {
        private readonly Action<string> _onCodeReady;
        private readonly TimeSpan _pollInterval;
        private readonly TimeSpan _timeout;

        public QuickConnectAuthStrategy(Action<string> onCodeReady, TimeSpan? pollInterval = null, TimeSpan? timeout = null)
        {
            _onCodeReady = onCodeReady;
            _pollInterval = pollInterval ?? TimeSpan.FromSeconds(2);
            _timeout = timeout ?? TimeSpan.FromMinutes(5);
        }

        public async Task<MediaBrowserAuthResult?> AuthenticateAsync(MediaBrowserAuthContext ctx, CancellationToken ct)
        {
            using var initiateReq = new HttpRequestMessage(HttpMethod.Post, ctx.BuildUrl("/QuickConnect/Initiate"));
            initiateReq.Headers.TryAddWithoutValidation(ctx.AuthHeaderName, ctx.BuildDeviceHeaderValue());
            using var initiateResp = await ctx.Http.SendAsync(initiateReq, ct);
            if (!initiateResp.IsSuccessStatusCode) return null;

            using var initiateDoc = JsonDocument.Parse(await initiateResp.Content.ReadAsStringAsync());
            var root = initiateDoc.RootElement;
            var secret = root.TryGetProperty("Secret", out var secretEl) ? secretEl.GetString() : null;
            var code = root.TryGetProperty("Code", out var codeEl) ? codeEl.GetString() : null;
            if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(code)) return null;

            _onCodeReady(code!); // caller displays this - HANDOFF §6 Phase 7: "Quick Connect code displayed BIG"

            var deadline = DateTime.UtcNow + _timeout;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(_pollInterval, ct);
                ct.ThrowIfCancellationRequested();

                using var pollReq = new HttpRequestMessage(HttpMethod.Get,
                    ctx.BuildUrl("/QuickConnect/Connect", new() { ["secret"] = secret! }));
                using var pollResp = await ctx.Http.SendAsync(pollReq, ct);
                if (!pollResp.IsSuccessStatusCode) continue; // transient - keep polling until timeout

                using var pollDoc = JsonDocument.Parse(await pollResp.Content.ReadAsStringAsync());
                var authenticated = pollDoc.RootElement.TryGetProperty("Authenticated", out var a) &&
                                     a.ValueKind == JsonValueKind.True;
                if (!authenticated) continue;

                using var exchangeReq = new HttpRequestMessage(HttpMethod.Post, ctx.BuildUrl("/Users/AuthenticateWithQuickConnect"));
                exchangeReq.Headers.TryAddWithoutValidation(ctx.AuthHeaderName, ctx.BuildDeviceHeaderValue());
                exchangeReq.Content = new StringContent(WriteSecretJson(secret!), Encoding.UTF8, "application/json");

                using var exchangeResp = await ctx.Http.SendAsync(exchangeReq, ct);
                if (!exchangeResp.IsSuccessStatusCode) return null;

                using var exchangeDoc = JsonDocument.Parse(await exchangeResp.Content.ReadAsStringAsync());
                return PasswordAuthStrategy.ParseAuthResponse(exchangeDoc);
            }

            return null; // timed out waiting for approval on the other device
        }

        private static string WriteSecretJson(string secret)
        {
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("Secret", secret);
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    /// <summary>
    /// Works for both Jellyfin and Emby: an API key is used exactly like a session
    /// AccessToken in the same auth header's Token="..." slot, so there's no network
    /// round-trip at all - just a synchronous "here's your token."
    ///
    /// userId is a required parameter, not something this strategy can discover: API keys
    /// on both servers are server-wide credentials, not bound to a single user account, but
    /// this app's endpoints (GetAlbumsAsync -> /Items?userId=... or /Users/{id}/Items) need
    /// a specific user's library view. The UI needs to have the user paste their own User
    /// ID from the server's admin panel alongside the key - there's no bare-API-key way to
    /// derive "the" user. NOT YET VERIFIED against a live server - same caveat as
    /// QuickConnectAuthStrategy above.
    /// </summary>
    public sealed class ApiKeyAuthStrategy : IMediaBrowserAuthStrategy
    {
        private readonly string _apiKey;
        private readonly string _userId;

        public ApiKeyAuthStrategy(string apiKey, string userId)
        {
            _apiKey = apiKey;
            _userId = userId;
        }

        public Task<MediaBrowserAuthResult?> AuthenticateAsync(MediaBrowserAuthContext ctx, CancellationToken ct)
            => Task.FromResult<MediaBrowserAuthResult?>(new MediaBrowserAuthResult(_apiKey, _userId));
    }
}
