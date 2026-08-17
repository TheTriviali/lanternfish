using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Core.Library;

namespace Lanternfish.Core.Sources
{
    /// <summary>What the URL step learned about the address the user typed.</summary>
    public enum ServerProbeOutcome
    {
        /// <summary>Answered, and answered like the MediaBrowser-family server the user picked.</summary>
        Reachable,

        /// <summary>Answered like a MediaBrowser server, but the WRONG one - a Jellyfin server entered as Emby, or the reverse.</summary>
        WrongKind,

        /// <summary>Something answered at this address, and it is not a Jellyfin/Emby API - a non-2xx, a non-JSON body, or JSON without the public-info shape.</summary>
        NotAMediaServer,

        /// <summary>Nothing answered - DNS, TCP, or TLS failure. <see cref="ServerProbeResult.Detail"/> carries the transport's own words.</summary>
        Unreachable,

        /// <summary>Nothing answered before the caller's deadline.</summary>
        TimedOut,
    }

    /// <summary>The outcome plus whatever the server was willing to say about itself.</summary>
    public sealed class ServerProbeResult
    {
        public ServerProbeOutcome Outcome { get; }

        /// <summary>The kind the server identified itself as, or null when it did not say (older Emby omits ProductName).</summary>
        public SourceKind? DetectedKind { get; }

        /// <summary>The server's own name, e.g. "PHILOSOPHERPAD". Null unless <see cref="Outcome"/> is Reachable or WrongKind.</summary>
        public string? ServerName { get; }

        /// <summary>The server version, e.g. "10.11.11".</summary>
        public string? Version { get; }

        /// <summary>Transport detail for an Unreachable result - the exception's own message.</summary>
        public string? Detail { get; }

        public ServerProbeResult(
            ServerProbeOutcome outcome,
            SourceKind? detectedKind = null,
            string? serverName = null,
            string? version = null,
            string? detail = null)
        {
            Outcome = outcome;
            DetectedKind = detectedKind;
            ServerName = serverName;
            Version = version;
            Detail = detail;
        }
    }

    /// <summary>
    /// C2 (docs/brief-connect-flow-hardening.md). Proves a server is there, and is the kind the
    /// user picked, BEFORE the wizard asks for credentials.
    ///
    /// Noah's framing, which is the whole reason this exists: *"if the quick connect button isn't
    /// coming up it must be an invalid server or non reachable right, so shouldn't we just throw
    /// an error in that instance rather than letting them continue to put credentials for a faulty
    /// server address? otherwise there's no reason to not make the whole login process just 1 page
    /// in the first place."* A multi-step wizard only earns its extra steps if each step validates
    /// something; before this, step 1 accepted anything.
    ///
    /// ⚠ Uses an UNAUTHENTICATED endpoint on purpose. The obvious implementation - attempt a real
    /// ConnectAsync - needs credentials the user has not been asked for yet. Both server families
    /// expose <c>/System/Info/Public</c> without auth, and it answers the identity question for
    /// free. Verified against a live Jellyfin 10.11.11 on 2026-08-15: 200,
    /// <c>{"LocalAddress":..,"ServerName":"PHILOSOPHERPAD","Version":"10.11.11",
    /// "ProductName":"Jellyfin Server","Id":..,"StartupWizardCompleted":true}</c>.
    ///
    /// ⚠ The Emby path prefix participates. A server behind <c>/emby</c> is unreachable without
    /// it, so the probe composes base+prefix+path exactly the way MediaBrowserSourceBase.BuildUrl
    /// does - otherwise the probe and the source would disagree about what "reachable" means, and
    /// the step would reject servers that actually work.
    ///
    /// ⚠ Absence of ProductName is NOT a failure. Jellyfin sends it; older Emby builds do not. A
    /// response carrying the public-info shape but no product name is accepted as "the family, kind
    /// unconfirmed" rather than rejected - refusing to connect to a working server because it
    /// declined to name itself would be a worse bug than the one this fixes.
    /// </summary>
    public static class ServerProbe
    {
        public const string PublicInfoPath = "/System/Info/Public";

        /// <summary>
        /// Turns what a user typed in the "Path prefix (advanced)" box into what BuildUrl expects -
        /// a leading slash, no trailing one, or empty. "emby", "/emby", "emby/" and "/emby/" all
        /// mean the same thing to a person and must mean the same thing here; BuildUrl concatenates
        /// raw, so an unnormalized "emby" would silently produce "http://host:8096embyUsers/...".
        /// Applied to the value the wizard STORES as well as the one it probes, so the two can
        /// never disagree.
        /// </summary>
        public static string NormalizePathPrefix(string? raw)
        {
            var trimmed = (raw ?? string.Empty).Trim().TrimEnd('/');
            if (trimmed.Length == 0) return string.Empty;
            return trimmed[0] == '/' ? trimmed : "/" + trimmed;
        }

        public static async Task<ServerProbeResult> ProbeAsync(
            Uri baseUri,
            string pathPrefix,
            SourceKind expectedKind,
            HttpClient? httpClient = null,
            CancellationToken ct = default)
        {
            bool ownsHttp = httpClient == null;
            var http = httpClient ?? new HttpClient();
            try
            {
                var url = baseUri.ToString().TrimEnd('/') + NormalizePathPrefix(pathPrefix) + PublicInfoPath;

                using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    // Something is listening and it answered - it just isn't this API. A bare web
                    // server, a router admin page, the wrong port on the right machine.
                    return new ServerProbeResult(ServerProbeOutcome.NotAMediaServer);
                }

                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                return Interpret(body, expectedKind);
            }
            catch (OperationCanceledException)
            {
                return new ServerProbeResult(ServerProbeOutcome.TimedOut);
            }
            catch (Exception ex)
            {
                // ⚠ A wrong scheme lands HERE, not in NotAMediaServer: sending TLS to a plain-HTTP
                // port fails during the handshake, before any status code exists. That is exactly
                // Noah's original mistake, and it is what C3's scheme retry keys off - so the
                // transport's own words are carried through rather than flattened.
                return new ServerProbeResult(
                    ServerProbeOutcome.Unreachable,
                    detail: string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message);
            }
            finally
            {
                // One request; don't abandon a whole HttpClient/handler per add-source attempt
                // (same discipline as the sources' own Dispose).
                if (ownsHttp) http.Dispose();
            }
        }

        /// <summary>
        /// Split out so the shape rules are testable by eye against a captured body, and so the
        /// network half above stays a thin wrapper. Hand-parsed with JsonDocument - CLAUDE.md's
        /// .NET Native rule, no reflection-based deserialization anywhere in this app.
        /// </summary>
        private static ServerProbeResult Interpret(string body, SourceKind expectedKind)
        {
            string? serverName;
            string? version;
            string? productName;
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return new ServerProbeResult(ServerProbeOutcome.NotAMediaServer);
                }

                serverName = ReadString(root, "ServerName");
                version = ReadString(root, "Version");
                productName = ReadString(root, "ProductName");

                // Version + Id is the minimum both families have always sent. Without them this
                // is 200-OK JSON from something else entirely.
                if (string.IsNullOrEmpty(version) || ReadString(root, "Id") == null)
                {
                    return new ServerProbeResult(ServerProbeOutcome.NotAMediaServer);
                }
            }
            catch (JsonException)
            {
                return new ServerProbeResult(ServerProbeOutcome.NotAMediaServer);
            }

            var detected = DetectKind(productName);
            if (detected != null && detected != expectedKind)
            {
                return new ServerProbeResult(ServerProbeOutcome.WrongKind, detected, serverName, version);
            }

            return new ServerProbeResult(ServerProbeOutcome.Reachable, detected, serverName, version);
        }

        private static SourceKind? DetectKind(string? productName)
        {
            if (string.IsNullOrEmpty(productName)) return null;
            if (productName!.IndexOf("jellyfin", StringComparison.OrdinalIgnoreCase) >= 0) return SourceKind.Jellyfin;
            if (productName.IndexOf("emby", StringComparison.OrdinalIgnoreCase) >= 0) return SourceKind.Emby;
            return null;
        }

        private static string? ReadString(JsonElement root, string name)
            => root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
                ? el.GetString()
                : null;
    }
}
