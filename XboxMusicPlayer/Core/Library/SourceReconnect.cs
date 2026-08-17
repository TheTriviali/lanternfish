using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Core.Sources;

namespace Lanternfish.Core.Library
{
    /// <summary>
    /// Phase 6.5 item 11 (see CHANGELOG.md's Phase 6.5 entry): "wire CredentialVault into the connect flows - save
    /// on success, silent reconnect on launch." The piece that turns SourceRegistry (item 9,
    /// non-secret config) + CredentialVault (Phase 5, secrets) back into live IMusicSource
    /// instances, and the piece the connect flows call to persist both after a fresh success.
    ///
    /// UNIFICATION, the one design decision worth understanding before touching this file:
    /// every MediaBrowser auth method (password, Quick Connect, API key) resolves to the same
    /// MediaBrowserAuthResult shape (AccessToken + UserId - MediaBrowserAuthContext's own doc
    /// comment says as much). So rather than persisting "how we originally authenticated" and
    /// replaying THAT method silently (impossible for Quick Connect - it prints a code for
    /// another device, per CLAUDE.md's locked-decisions table: "Quick Connect can't be attempted
    /// silently"), this saves the RESULTING AccessToken+UserId via CredentialVault.SaveApiKey
    /// after EVERY successful connect, regardless of method, and silent reconnect always
    /// replays it via ApiKeyAuthStrategy. This is exactly what real Jellyfin/Emby clients do
    /// (authenticate once, then reuse the session token) and it collapses three reconnect
    /// paths into one. SourceConfig.AuthMethod is kept anyway - not for this, but for Phase
    /// 7c's picker UI to know which method to preselect/offer again if the saved token ever
    /// stops working. Subsonic has no such session-token concept (MapSong/ResolveStreamUriAsync
    /// need a fresh salted token per session, computed from the raw password - see
    /// SubsonicSource's own header) - it's the one case where the actual password is what gets
    /// saved via CredentialVault.SavePassword, unchanged from how Phase 5 already built
    /// CredentialVault.
    ///
    /// SCOPE: this class only reconstructs and (re)authenticates IMusicSource instances - it
    /// does NOT register them with MusicLibrary or decide when to run. The caller (App.xaml.cs
    /// for the real "silent reconnect on launch" path, or a connect-flow button for "save on
    /// success") owns that. A source that fails to reconnect (expired token, server down) is
    /// still perfectly fine to hand to MusicLibrary.AddSourceAsync - "a source registered but
    /// never connected simply fails its first crawl and lands in Offline" is already
    /// MusicLibrary's own documented behaviour, so a stale credential degrades exactly the same
    /// way a never-connected one does, not into a special error case.
    /// </summary>
    public static class SourceReconnect
    {
        /// <summary>
        /// Loads the current registry, upserts `config` by SourceId (replace if present,
        /// append if not), and saves it back. Called by every connect flow after a fresh
        /// success - see this file's header.
        ///
        /// PriorityOrder handling: if nothing has been explicitly ordered yet
        /// (PriorityOrder.Count == 0 - "never configured" or "configured but never
        /// customized"), seeds it via SourceRegistry.ComputeDefaultPriorityOrder (item 9's
        /// local-first default) over the FULL updated source list. Otherwise, an existing
        /// order is left alone and `config`'s SourceId is only appended if genuinely missing
        /// from it (a source reconnecting for the first time after the user already
        /// customized their order) - never silently re-sorted, which would be surprising the
        /// moment Phase 7c lets someone actually drag-reorder their sources.
        /// </summary>
        public static async Task UpsertSourceConfigAsync(SourceConfig config, CancellationToken ct = default)
        {
            var snapshot = await SourceRegistry.LoadAsync(ct).ConfigureAwait(false);
            var (sources, priorityOrder) = MergeSourceConfig(
                snapshot?.Sources ?? Array.Empty<SourceConfig>(),
                snapshot?.PriorityOrder ?? Array.Empty<string>(),
                config);
            await SourceRegistry.SaveAsync(sources, priorityOrder, snapshot?.MergeDuplicates ?? true, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// Persists a new display name for an already-registered source, leaving every other
        /// field of its config alone (2026-08-15).
        ///
        /// <para>
        /// Lives here rather than on SettingsViewModel because two screens rename: Settings'
        /// row menu, and the onboarding "All set" step. Both need the same read-modify-write
        /// against the one registry file, and neither should have to reconstruct a full
        /// SourceConfig to change one string. This does NOT touch the live
        /// <see cref="MusicLibrary.SetSourceDisplayName"/> - the caller does that, because only
        /// it knows whether a library is even running yet.
        /// </para>
        ///
        /// <para>No-op for an unknown SourceId or a blank name.</para>
        /// </summary>
        public static async Task RenameSourceConfigAsync(
            string sourceId, string displayName, CancellationToken ct = default)
        {
            var name = (displayName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(sourceId) || name.Length == 0) return;

            var snapshot = await SourceRegistry.LoadAsync(ct).ConfigureAwait(false);
            if (snapshot == null) return;

            SourceConfig? existing = null;
            foreach (var config in snapshot.Sources)
            {
                if (config.SourceId != sourceId) continue;
                existing = config;
                break;
            }
            if (existing == null || existing.DisplayName == name) return;

            // SourceConfig is an init-only class, not a record - see its own header - so this
            // is a full copy rather than a with-expression.
            await UpsertSourceConfigAsync(new SourceConfig
            {
                SourceId = existing.SourceId,
                DisplayName = name,
                Kind = existing.Kind,
                BaseUrl = existing.BaseUrl,
                PathPrefix = existing.PathPrefix,
                AuthMethod = existing.AuthMethod,
                Username = existing.Username,
                Enabled = existing.Enabled,
            }, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// Pure merge step, factored out of UpsertSourceConfigAsync specifically so it's
        /// headlessly testable without Windows.Storage (see the scratch verify harness) - the
        /// exact "why a separate pure function" reasoning MusicLibrary.cs's own header gives
        /// for the risky-spots list, applied here even though this file isn't one of the three
        /// named risky spots itself.
        /// </summary>
        internal static (List<SourceConfig> Sources, List<string> PriorityOrder) MergeSourceConfig(
            IReadOnlyList<SourceConfig> existingSources,
            IReadOnlyList<string> existingPriorityOrder,
            SourceConfig config)
        {
            var sources = new List<SourceConfig>(existingSources);
            int existingIndex = sources.FindIndex(s => s.SourceId == config.SourceId);
            if (existingIndex >= 0) sources[existingIndex] = config;
            else sources.Add(config);

            var priorityOrder = existingPriorityOrder.Count > 0
                ? new List<string>(existingPriorityOrder)
                : new List<string>(SourceRegistry.ComputeDefaultPriorityOrder(sources));
            if (!priorityOrder.Contains(config.SourceId)) priorityOrder.Add(config.SourceId);

            return (sources, priorityOrder);
        }

        /// <summary>
        /// "Silent reconnect on launch" - loads the registry and attempts to rebuild + connect
        /// every configured source from its saved credential. A source with NO saved
        /// credential at all (Local, which needs none; or a MediaBrowser/Subsonic source whose
        /// SourceConfig somehow exists without a paired CredentialVault entry - shouldn't
        /// happen since UpsertSourceConfigAsync and the credential save always run together on
        /// success, but defensive regardless) is skipped entirely, not registered - there was
        /// never a successful connect to replay. A source WITH a saved credential is always
        /// returned even if THIS attempt's ConnectAsync fails (expired token, server
        /// rebooting) - see this file's header for why that's the correct degrade, not a bug.
        /// </summary>
        public static async Task<IReadOnlyList<IMusicSource>> TryReconnectAllAsync(
            string deviceId, HttpClient? httpClient = null, CancellationToken ct = default)
        {
            var snapshot = await SourceRegistry.LoadAsync(ct).ConfigureAwait(false);
            if (snapshot == null || snapshot.Sources.Count == 0) return Array.Empty<IMusicSource>();

            var results = new List<IMusicSource>(snapshot.Sources.Count);
            foreach (var config in snapshot.Sources)
            {
                ct.ThrowIfCancellationRequested();
                var source = await TryBuildAndConnectAsync(config, deviceId, httpClient, ct).ConfigureAwait(false);
                if (source != null) results.Add(source);
            }
            return results;
        }

        private static async Task<IMusicSource?> TryBuildAndConnectAsync(
            SourceConfig config, string deviceId, HttpClient? httpClient, CancellationToken ct)
        {
            try
            {
                switch (config.Kind)
                {
                    case SourceKind.Local:
                    {
                        var local = new LocalFileSource(config.SourceId, config.DisplayName);
                        await local.ConnectAsync(ct).ConfigureAwait(false); // always returns true - see LocalFileSource.ConnectAsync
                        return local;
                    }
                    case SourceKind.Subsonic:
                    {
                        if (config.BaseUrl == null) return null;
                        var saved = CredentialVault.TryGetPassword(config.SourceId);
                        if (saved == null) return null; // never actually connected before - nothing to silently retry
                        var subsonic = new SubsonicSource(
                            config.SourceId, config.DisplayName, new Uri(config.BaseUrl),
                            saved.Value.Username, saved.Value.Password, httpClient);
                        await subsonic.ConnectAsync(ct).ConfigureAwait(false); // failure is fine - see this file's header
                        return subsonic;
                    }
                    case SourceKind.Jellyfin:
                    case SourceKind.Emby:
                    {
                        if (config.BaseUrl == null) return null;
                        var saved = CredentialVault.TryGetApiKey(config.SourceId);
                        if (saved == null) return null;
                        var strategy = new ApiKeyAuthStrategy(saved.Value.ApiKey, saved.Value.UserId);
                        MediaBrowserSourceBase mb = config.Kind == SourceKind.Jellyfin
                            ? new JellyfinSource(config.SourceId, config.DisplayName, new Uri(config.BaseUrl), strategy, deviceId, httpClient)
                            : new EmbySource(config.SourceId, config.DisplayName, new Uri(config.BaseUrl), strategy, deviceId, httpClient, config.PathPrefix ?? string.Empty);
                        await mb.ConnectAsync(ct).ConfigureAwait(false); // failure is fine - see this file's header
                        return mb;
                    }
                    default:
                        return null;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Malformed config (e.g. an unparsable BaseUrl) or a constructor throwing -
                // skip just this one source, not the whole reconnect pass. Same "one bad
                // entry doesn't cost you the rest" policy every per-item loop in this codebase
                // already follows (LocalFileSource.BuildIndexAsync, LibraryIndex.LoadAsync's
                // per-album skip, etc.).
                return null;
            }
        }
    }
}
