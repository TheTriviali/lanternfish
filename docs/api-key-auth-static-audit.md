# API-key authentication static audit

**Date:** 2026-08-15  
**Scope:** `ApiKeyAuthStrategy`, `MediaBrowserSourceBase`, `JellyfinSource`, `EmbySource`,
and the add-source/reconnect call sites. This is a code-path audit, not a live-server result.

## What the code does

`ApiKeyAuthStrategy` is deliberately synchronous: it returns the pasted API key as the access
token and the separately pasted User ID as the user identity. It makes no network request and
does not inspect the cancellation token. `MediaBrowserSourceBase.ConnectAsync` therefore always
reports success for non-null inputs, then `ConnectSourcePage` saves the pair in `PasswordVault`,
registers the source, and starts its first refresh. Silent reconnect performs the same replay.

This is correct for a server-wide API key, which is not intrinsically attached to one user, but it
means **the success page proves only that the values were stored, not that the server accepts their
combination**. The first browse, art, or stream request is the real authentication check.

Every JSON library request adds the appropriate MediaBrowser header:

| Server | Header | First library request | User selection |
|---|---|---|---|
| Jellyfin | `Authorization: MediaBrowser …, Token="<key>"` | `GET /Items?...` | `userId=<pasted id>` query parameter |
| Emby | `X-Emby-Authorization: MediaBrowser …, Token="<key>"` | `GET /Users/<pasted id>/Items?...` | path parameter; optional saved `/emby` prefix applies |

The direct-stream, universal-transcode, and artwork URLs additionally carry `api_key=<key>` in
the query because the media/art consumer cannot attach the custom request header. The universal
audio URL also carries the stored User ID and Device ID.

## Expected response shapes and live-test matrix

| Server response / observation | Current code path | What the live test must confirm |
|---|---|---|
| Initial API-key form has either field blank | The page refuses locally; no source is made. | Both empty/whitespace cases stay on the form with the validation message. |
| Valid key + valid User ID, `200` JSON `{ "Items": [...] }` | `GetJsonAsync` accepts the response; album crawl proceeds. | Add source, wait for crawl, browse albums, open one album. |
| Valid key + valid User ID, empty `Items` array | Treated as a valid empty library. | Confirm the selected account really has an empty library, so this is not confused with bad authorization. |
| Invalid/revoked key, `401` or `403` | `EnsureSuccessStatusCode` faults the crawl; cached data remains and the source becomes unavailable/offline. | Confirm the add flow itself can complete, then the first refresh fails visibly and does not erase existing library data. |
| Valid key + wrong/nonexistent User ID, `401`/`403`/`404` | Same failed-crawl path as invalid credentials. | Capture the server's actual status/body; Jellyfin query and Emby path may differ. |
| Valid key + wrong User ID, `200` empty `Items` | Indistinguishable in code from an empty library. | Verify this server's behavior explicitly; it is the one ambiguous response shape. |
| Library crawl works but image/audio request is rejected | Browse succeeds; art falls back to a monogram and playback fails/fails over. | Open album art, direct stream, and Opus/universal-transcode playback to prove query-string `api_key` authorization. |
| Emby served under `/emby` | `EmbySource.PathPrefix` is prepended to every endpoint. | Test both root and configured-prefix deployments; a 404 is an endpoint/path issue, not proof the key is bad. |

## Static conclusions and remaining live risk

- The API key and User ID are trimmed by the page and preserved separately through the credential
  vault and silent reconnect path; no password-auth fallback is accidentally invoked.
- Header selection and user-ID endpoint shape are correctly isolated per server family. The
  high-risk live differences are Emby's optional prefix and the status returned for an invalid
  user ID, not a code path that merges the two families.
- Header text is constructed with the key inside a quoted `Token` value without quote escaping.
  Normal Jellyfin/Emby API keys are opaque token strings and should not contain a quote; if a live
  server permits one, this exact header format needs revisiting.
- No portable test is appropriate: the strategy's entire behavior is a synchronous value handoff,
  while the unresolved contract is server compatibility. The live matrix above is the required
  proof.
