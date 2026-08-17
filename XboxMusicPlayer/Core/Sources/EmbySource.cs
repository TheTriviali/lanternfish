using System;
using System.Net.Http;

namespace Lanternfish.Core.Sources
{
    /// <summary>
    /// Native Emby client. Replaces the previous EmbySonic-plugin approach, which is
    /// effectively unmaintained and shouldn't be a load-bearing dependency.
    ///
    /// Divergences from Jellyfin, both handled by the overrides below:
    ///   - Emby expects the "X-Emby-Authorization" header (it does not accept the bare
    ///     "Authorization" form the way Jellyfin does).
    ///   - Emby did NOT follow Jellyfin's move to userId-as-query-param; it still uses
    ///     /Users/{userId}/Items.
    ///
    /// PathPrefix: many Emby deployments serve the API under an "/emby" prefix (both
    /// {base}/emby/Users/... and {base}/Users/... often work, depending on how the server
    /// and any reverse proxy are configured). Left empty by default since that's the more
    /// common direct-connection case; set it to "/emby" if requests 404 against a live
    /// server. This is worth exposing as a per-server setting in the UI rather than
    /// hardcoding, since it depends on the user's deployment, not on Emby itself.
    ///
    /// Auth note: Emby also supports API keys (Settings > Advanced > API Keys) passed as
    /// the api_key query param. Same controller-typing argument as Jellyfin - prefer it.
    /// </summary>
    public sealed class EmbySource : MediaBrowserSourceBase
    {
        private readonly string _pathPrefix;

        protected override string AuthHeaderName => "X-Emby-Authorization";
        protected override bool UseUserIdAsQueryParam => false;
        protected override string PathPrefix => _pathPrefix;
        protected override string NativeLyricsProviderId => "emby-native";

        public EmbySource(
            string sourceId,
            string displayName,
            Uri baseUri,
            IMediaBrowserAuthStrategy authStrategy,
            string deviceId,
            HttpClient? httpClient = null,
            string pathPrefix = "")
            : base(sourceId, displayName, baseUri, authStrategy, deviceId, httpClient)
        {
            _pathPrefix = pathPrefix;
        }
    }
}
