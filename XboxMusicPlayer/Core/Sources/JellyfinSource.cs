using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lanternfish.Core.Sources
{
    /// <summary>
    /// C4 (docs/brief-connect-flow-hardening.md). What the Quick Connect probe learned.
    ///
    /// This used to be a <c>bool</c>, and that collapse is what produced Noah's original report.
    /// Four unrelated situations returned <c>false</c> - unreachable, not-a-Jellyfin-server,
    /// unparsable answer, and the server genuinely saying no - so a mistyped scheme was
    /// indistinguishable from a server with the feature turned off, and both looked to the user
    /// like the app had lost a feature. Only <see cref="DeclinedByServer"/> means "this server
    /// does not offer Quick Connect."
    /// </summary>
    public enum QuickConnectAvailability
    {
        /// <summary>The server answered <c>true</c>. Offer the card.</summary>
        Available,

        /// <summary>The server answered <c>false</c>. Say so, rather than silently showing one fewer card - an absent card is indistinguishable from a bug.</summary>
        DeclinedByServer,

        /// <summary>The question could not be put to the server at all. Says nothing about the feature. After C2's gate this should be unreachable from the wizard, but the probe still must not lie about which case it was.</summary>
        CouldNotAsk,
    }

    /// <summary>
    /// Native Jellyfin client. Jellyfin accepts the plain "Authorization" header (it also
    /// still accepts "X-Emby-Authorization" as a legacy alias, but the unprefixed form is
    /// the documented modern one).
    ///
    /// Jellyfin deprecated path-embedded userId (/Users/{id}/Items) in favour of the query
    /// parameter (/Items?userId=...). That said, community reports show some endpoints
    /// behaving inconsistently between the two forms across versions - if album listing
    /// returns empty or 4xx against a live server, flipping UseUserIdAsQueryParam is the
    /// first thing to try. Target and test against Jellyfin 10.10+.
    ///
    /// Alternative auth worth adding later: Jellyfin supports API keys (Dashboard > API
    /// Keys), passed as the token directly with no username/password round-trip. That's a
    /// much better UX on a console than typing a password with a controller - strongly
    /// consider making it the primary path and Quick Connect the secondary one.
    /// </summary>
    public sealed class JellyfinSource : MediaBrowserSourceBase
    {
        protected override string AuthHeaderName => "Authorization";
        protected override bool UseUserIdAsQueryParam => true;
        protected override string NativeLyricsProviderId => "jellyfin-native";
        protected override string NativeLyricsProviderVersion => "lyricdto-2";
        protected override bool SupportsNativeLyricsLookup => true;

        public JellyfinSource(
            string sourceId,
            string displayName,
            Uri baseUri,
            IMediaBrowserAuthStrategy authStrategy,
            string deviceId,
            HttpClient? httpClient = null)
            : base(sourceId, displayName, baseUri, authStrategy, deviceId, httpClient)
        {
        }

        /// <summary>
        /// Phase 7c (PHILOSOPHY.md §8): "probe /QuickConnect/Enabled first, never offer Quick
        /// Connect if the server has it disabled." Unauthenticated by design - the whole
        /// point is to decide what the auth picker even shows, so this has to run before any
        /// IMediaBrowserAuthStrategy is chosen. Jellyfin-only; Emby has no such endpoint at
        /// all (MediaBrowserAuth.cs's own header: Quick Connect is "Jellyfin-only"), so this
        /// deliberately isn't on the shared MediaBrowserSourceBase.
        ///
        /// Static, and takes a bare Uri rather than a constructed source - there's no
        /// IMusicSource to probe THROUGH yet at this point in the add-a-source flow, only a
        /// URL the user just typed. Any failure (network error, non-200, unparsable body,
        /// server too old to have the endpoint) collapses to false - per §8, offering a
        /// method that might not work is worse than not offering it, so an unconfirmed probe
        /// must never fail open.
        /// </summary>
        public static async Task<QuickConnectAvailability> ProbeQuickConnectAsync(Uri baseUri, HttpClient? httpClient = null, CancellationToken ct = default)
        {
            bool ownsHttp = httpClient == null;
            var http = httpClient ?? new HttpClient();
            try
            {
                var url = baseUri.ToString().TrimEnd('/') + "/QuickConnect/Enabled";
                using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return QuickConnectAvailability.CouldNotAsk;

                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                // Jellyfin returns a bare JSON boolean, not an object - no property to read.
                if (doc.RootElement.ValueKind == JsonValueKind.True) return QuickConnectAvailability.Available;
                if (doc.RootElement.ValueKind == JsonValueKind.False) return QuickConnectAvailability.DeclinedByServer;
                return QuickConnectAvailability.CouldNotAsk;
            }
            catch
            {
                return QuickConnectAvailability.CouldNotAsk;
            }
            finally
            {
                // A probe is one request; don't abandon a whole HttpClient/handler per
                // add-source attempt (same discipline as the sources' own Dispose).
                if (ownsHttp) http.Dispose();
            }
        }
    }
}
