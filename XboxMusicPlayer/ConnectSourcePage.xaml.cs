using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Sources;

namespace Lanternfish
{
    /// <summary>
    /// What QuickConnectPage needs to finish the job ConnectSourcePage started - the server's
    /// URL/kind/path-prefix, gathered on the URL step before the auth-method choice, since
    /// Quick Connect skips straight past the password/API-key panels entirely. Jellyfin-only
    /// in practice (QuickConnectCard never shows for Emby - see MethodPanel's own XAML), but
    /// not type-restricted to that, since nothing about the shape itself is Jellyfin-specific.
    ///
    /// Also doubles as the "sign in with a password instead" parameter - see this page's own
    /// OnNavigatedTo, which recognizes a ConnectContext as "skip the URL step, land directly
    /// on the password panel with this data already known."
    /// </summary>
    public sealed class ConnectContext
    {
        public SourceKind Kind { get; }
        public Uri BaseUri { get; }
        public string PathPrefix { get; }
        public string DisplayName { get; }

        public ConnectContext(SourceKind kind, Uri baseUri, string pathPrefix, string displayName)
        {
            Kind = kind;
            BaseUri = baseUri;
            PathPrefix = pathPrefix;
            DisplayName = displayName;
        }
    }

    /// <summary>Phase 7c - add-source wizard step 2. See this page's own XAML header for the panel-swap-vs-separate-pages rationale.</summary>
    public sealed partial class ConnectSourcePage : Page
    {
        // A stuck-server (unreachable, firewalled, wrong port) shouldn't leave the user
        // staring at a busy spinner for HttpClient's ~100s default timeout - Noah's own
        // report ("doesn't time out"). Short enough to feel responsive, long enough for a
        // real LAN round-trip.
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

        private SourceKind _kind;
        private Uri? _baseUri;
        private string _pathPrefix = string.Empty;

        /// <summary>
        /// What the user typed in the optional Name box, or empty. Captured on Continue rather
        /// than read at connect time because the MediaBrowser routes leave that panel behind:
        /// Quick Connect navigates to another page entirely, and the password/API-key panels
        /// replace it.
        /// </summary>
        private string _nickname = string.Empty;

        /// <summary>Whether the user typed a scheme themselves, rather than TryParseUrl defaulting one. C3's precondition.</summary>
        private bool _schemeWasExplicit;

        /// <summary>The other-scheme URL that answered, while the offer is on screen. Null whenever SchemeRetryButton is collapsed.</summary>
        private Uri? _schemeRetryUrl;

        /// <summary>The nickname if one was given, otherwise the host - the previous behaviour.</summary>
        private string ResolvedDisplayName
            => _nickname.Length > 0 ? _nickname : _baseUri!.Host;

        public ConnectSourcePage()
        {
            this.InitializeComponent();
            // NavigationCacheMode stays the default (Disabled) - see this page's own XAML
            // header for the bug that came from changing it.
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            // "Sign in with a password instead" from QuickConnectPage - skip straight to the
            // password panel with the server already known, rather than the method picker.
            if (e.Parameter is ConnectContext ctx)
            {
                _kind = ctx.Kind;
                _baseUri = ctx.BaseUri;
                _pathPrefix = ctx.PathPrefix;
                // Coming back from Quick Connect: the context carries whatever name was
                // already chosen, so falling back to the password route doesn't silently
                // discard it. It equals the host when no name was given, which is exactly
                // what ResolvedDisplayName would have produced anyway.
                _nickname = string.Equals(ctx.DisplayName, ctx.BaseUri.Host, StringComparison.Ordinal)
                    ? string.Empty
                    : ctx.DisplayName;
                HeaderText.Text = $"Connect to {ctx.Kind}";
                SubHeaderText.Text = "Your username and password on this server";
                PasswordPanel.Visibility = Visibility.Visible;
                return;
            }

            if (e.Parameter is not SourceKind kind) return;

            _kind = kind;
            HeaderText.Text = $"Connect to {kind}";

            if (kind == SourceKind.Subsonic)
            {
                SubHeaderText.Text = "Your username and password on this server";
                SubsonicPanel.Visibility = Visibility.Visible;
                SubsonicUrlBox.Focus(FocusState.Programmatic);
                return;
            }

            SubHeaderText.Text = "Enter the server's address to get started";
            PathPrefixBox.Visibility = kind == SourceKind.Emby ? Visibility.Visible : Visibility.Collapsed;
            UrlPanel.Visibility = Visibility.Visible;
            UrlBox.Focus(FocusState.Programmatic);
        }

        // --- the async-void boundary (C1) ---

        /// <summary>
        /// The ONE <c>async void</c> in this page. Every Click handler is a plain <c>void</c>
        /// that hands its body here.
        ///
        /// ⚠ An exception that escapes an <c>async void</c> handler does not fail the operation -
        /// it is rethrown on the dispatcher and TERMINATES THE PROCESS, with no message and
        /// nothing recorded. This page is onboarding, so that crash is the first thing a new
        /// user sees, and C1 (2026-08-15) was exactly that report.
        ///
        /// ⚠ Note what this does and does not claim. The original crash's throw site was never
        /// captured - the debugger named <c>ErrorText.Text = error;</c>, and that line cannot be
        /// it: every failure path into it returns a non-null message (verified by reading all
        /// three, plus <c>ParseAuthResponse</c>, which cannot return a result with a null token
        /// or user id). So the real throw was elsewhere in the awaited chain and the debugger
        /// surfaced the nearest user-code frame. Rather than guess which unguarded WinRT
        /// marshalling call site it was - <c>PasswordCredential</c>'s constructor, a registry
        /// write, a navigation - this makes the whole CLASS non-fatal: whatever throws, the user
        /// gets a readable message with a code instead of a dead app. It is not proof the
        /// underlying fault is gone, and HANDOFF says so.
        /// </summary>
        private async void Guarded(Func<Task> work)
        {
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                SetBusy(false, null);
                ShowError(ErrorCodes.Annotate(
                    "Something went wrong adding this source: " + Describe(ex),
                    ErrorCodes.ConnectUnexpectedFailure));
            }
        }

        /// <summary>
        /// <c>Exception.Message</c> is normally non-empty, but a WinRT HRESULT projected under
        /// .NET Native can arrive with nothing useful in it - and an empty message is exactly
        /// what would make this guard's output as unhelpful as the crash it replaced.
        /// </summary>
        private static string Describe(Exception ex)
        {
            var message = ex.Message;
            return string.IsNullOrWhiteSpace(message) ? ex.GetType().Name : message;
        }

        // --- Subsonic: one flat form ---

        private void SubsonicConnectButton_Click(object sender, RoutedEventArgs e) => Guarded(SubsonicConnectAsync);

        private async Task SubsonicConnectAsync()
        {
            ShowError(null);
            if (!TryParseUrl(SubsonicUrlBox.Text, out var uri))
            {
                SubsonicUrlBox.Focus(FocusState.Programmatic);
                SubsonicUrlBox.SelectAll();
                return;
            }

            var username = SubsonicUsernameBox.Text.Trim();
            var password = SubsonicPasswordBox.Password;
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                ShowError("Enter a username and password.");
                return;
            }

            SetBusy(true, "Connecting…");
            try
            {
                var app = (App)Application.Current;
                var sourceId = $"subsonic-{Guid.NewGuid():N}";
                var nickname = SubsonicNameBox.Text.Trim();
                var displayName = nickname.Length > 0 ? nickname : uri.Host;
                var source = new SubsonicSource(sourceId, displayName, uri, username, password);

                var (ok, error) = await TryConnectAsync(ct => source.ConnectAsync(ct));
                if (!ok)
                {
                    source.Dispose(); // discarded attempt - don't leak its HttpClient until GC gets around to it
                    ShowError(error);
                    return;
                }

                CredentialVault.SavePassword(sourceId, username, password);
                await SourceReconnect.UpsertSourceConfigAsync(new SourceConfig
                {
                    SourceId = sourceId,
                    DisplayName = displayName,
                    Kind = SourceKind.Subsonic,
                    BaseUrl = uri.ToString(),
                    Username = username,
                });

                var library = app.Library!;
                await library.AddSourceAsync(source);
                app.PlaybackEngine.AddSource(source);
                // Deliberately NOT awaited: this is the full first crawl of the server, and
                // against a large library it takes minutes - awaiting it here held the wizard's
                // busy spinner up the whole time (Noah's "it seems to have worked after a while
                // waiting"). MusicLibrary now publishes the crawl incrementally, so going back
                // immediately lands the user on a grid that visibly fills - and is playable -
                // while the crawl finishes behind it. Safe to fire-and-forget: RefreshSourceAsync
                // catches everything internally (a failure just marks the source Offline).
                _ = library.RefreshSourceAsync(sourceId);

                // Phase H (§4) - see App.FinishWizard. Outside onboarding this is exactly the
                // unwind-to-Settings loop that used to live here.
                app.FinishWizard(Frame, SourceKind.Subsonic, displayName, sourceId);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        // --- Jellyfin/Emby: URL -> capability-probed picker -> password/API key ---

        private void ContinueButton_Click(object sender, RoutedEventArgs e) => Guarded(ContinueAsync);

        private async Task ContinueAsync()
        {
            ShowError(null);
            // A stale offer from a previous attempt would point at an address the user has since
            // edited - clear it before anything can return early.
            ClearSchemeRetry();
            if (!TryParseUrl(UrlBox.Text, out var uri))
            {
                UrlBox.Focus(FocusState.Programmatic);
                UrlBox.SelectAll();
                return;
            }

            var pathPrefix = _kind == SourceKind.Emby
                ? ServerProbe.NormalizePathPrefix(PathPrefixBox.Text)
                : string.Empty;

            // ===== C2: the step now validates something =====
            //
            // Noah's test for this whole flow: "otherwise there's no reason to not make the whole
            // login process just 1 page in the first place." Before this, Continue parsed the text
            // and advanced unconditionally, so a user could type credentials for a server the app
            // had already failed to reach. Nothing past this point is reached without an answer
            // from the address.
            ServerProbeResult probe;
            SetBusy(true, "Checking the server…");
            try
            {
                using var cts = new CancellationTokenSource(ConnectTimeout);
                probe = await ServerProbe.ProbeAsync(uri, pathPrefix, _kind, null, cts.Token);
            }
            finally
            {
                SetBusy(false, null);
            }

            if (probe.Outcome != ServerProbeOutcome.Reachable)
            {
                await ReportUnusableServerAsync(uri, pathPrefix, probe);
                return;
            }

            _baseUri = uri;
            _pathPrefix = pathPrefix;
            _nickname = NameBox.Text.Trim();
            ClearSchemeRetry();

            // ===== C4: "unavailable" now means exactly one thing =====
            var quickConnect = QuickConnectAvailability.CouldNotAsk;
            if (_kind == SourceKind.Jellyfin)
            {
                // PHILOSOPHY.md §8: probe first, never offer what the server can't do. Emby has
                // no Quick Connect at all, so this is deliberately not called for it rather than
                // called and ignored - and MethodPanel's note stays hidden for Emby, since "this
                // server has it turned off" would be a false statement about a feature the
                // product does not have.
                SetBusy(true, "Checking sign-in options…");
                try
                {
                    using var cts = new CancellationTokenSource(ConnectTimeout);
                    quickConnect = await JellyfinSource.ProbeQuickConnectAsync(_baseUri, null, cts.Token);
                }
                catch
                {
                    quickConnect = QuickConnectAvailability.CouldNotAsk;
                }
                finally
                {
                    SetBusy(false, null);
                }
            }

            QuickConnectCard.Visibility = quickConnect == QuickConnectAvailability.Available
                ? Visibility.Visible
                : Visibility.Collapsed;

            // An absent card is indistinguishable from a bug - that is precisely the report this
            // brief came from. When the server itself says no, say so.
            QuickConnectOffNote.Visibility = quickConnect == QuickConnectAvailability.DeclinedByServer
                ? Visibility.Visible
                : Visibility.Collapsed;

            UrlPanel.Visibility = Visibility.Collapsed;
            MethodPanel.Visibility = Visibility.Visible;
            FocusMethodPanel();
        }

        /// <summary>
        /// The four non-advancing outcomes, each with wording that says what was actually learned.
        /// Also owns C3's scheme retry, because "we could not reach it" is the only outcome where
        /// a wrong scheme is a plausible explanation.
        /// </summary>
        private async Task ReportUnusableServerAsync(Uri uri, string pathPrefix, ServerProbeResult probe)
        {
            ClearSchemeRetry();

            switch (probe.Outcome)
            {
                case ServerProbeOutcome.WrongKind:
                    ShowError(ErrorCodes.Annotate(
                        $"Reached {uri.Host}, but it's a {probe.DetectedKind} server, not {_kind}. Go back and pick {probe.DetectedKind} instead.",
                        ErrorCodes.ServerWrongKind));
                    break;

                case ServerProbeOutcome.NotAMediaServer:
                    ShowError(ErrorCodes.Annotate(
                        $"Something answered at {uri.Host}, but it doesn't look like a {_kind} server. Check the port" +
                        (_kind == SourceKind.Emby ? " and the path prefix." : "."),
                        ErrorCodes.ServerWrongKind));
                    break;

                case ServerProbeOutcome.TimedOut:
                    ShowError(ErrorCodes.Annotate(
                        $"Couldn't reach {uri.Host} - timed out after {(int)ConnectTimeout.TotalSeconds}s. Check the address and that the server is running.",
                        ErrorCodes.ServerUnreachable));
                    break;

                default:
                    await ReportUnreachableAsync(uri, pathPrefix, probe);
                    break;
            }

            UrlBox.Focus(FocusState.Programmatic);
        }

        /// <summary>
        /// C3. Someone who types <c>https://192.168.1.20:8097</c> at a plain-HTTP server should
        /// not have to guess - that was Noah's actual mistake, and the flow gave him no way to
        /// learn it.
        ///
        /// ⚠ The other scheme is OFFERED, never applied. Quietly moving someone from TLS to
        /// plaintext is wrong on its own terms, and this app stores a credential against that
        /// address. Accepting rewrites the box, so what is saved is what the user agreed to.
        ///
        /// ⚠ Only for an EXPLICITLY typed scheme. TryParseUrl still defaults a bare "host:port"
        /// to http:// - that is unchanged and still right, and re-offering https for a scheme the
        /// user never typed would be noise.
        /// </summary>
        private async Task ReportUnreachableAsync(Uri uri, string pathPrefix, ServerProbeResult probe)
        {
            var baseMessage = $"Couldn't reach {uri.Host}. " + (probe.Detail ?? string.Empty);

            var alternate = _schemeWasExplicit ? TrySwapScheme(uri) : null;
            if (alternate == null)
            {
                ShowError(ErrorCodes.Annotate(baseMessage.TrimEnd(), ErrorCodes.ServerUnreachable));
                return;
            }

            SetBusy(true, $"Trying {alternate.Scheme}…");
            ServerProbeResult retry;
            try
            {
                using var cts = new CancellationTokenSource(ConnectTimeout);
                retry = await ServerProbe.ProbeAsync(alternate, pathPrefix, _kind, null, cts.Token);
            }
            finally
            {
                SetBusy(false, null);
            }

            if (retry.Outcome != ServerProbeOutcome.Reachable)
            {
                ShowError(ErrorCodes.Annotate(baseMessage.TrimEnd(), ErrorCodes.ServerUnreachable));
                return;
            }

            _schemeRetryUrl = alternate;
            SchemeRetryButton.Content = $"Use {TrimForDisplay(alternate)} instead";
            SchemeRetryButton.Visibility = Visibility.Visible;
            ShowError(ErrorCodes.Annotate(
                $"Couldn't reach {uri.Host} over {uri.Scheme}, but it answered over {alternate.Scheme}.",
                ErrorCodes.ServerUnreachable));
        }

        private void SchemeRetryButton_Click(object sender, RoutedEventArgs e)
        {
            if (_schemeRetryUrl == null) return;
            UrlBox.Text = TrimForDisplay(_schemeRetryUrl);
            ClearSchemeRetry();
            ShowError(null);
            Guarded(ContinueAsync);
        }

        private void ClearSchemeRetry()
        {
            _schemeRetryUrl = null;
            SchemeRetryButton.Visibility = Visibility.Collapsed;
        }

        /// <summary>Uri.ToString() appends a trailing slash to an authority-only URL; the user never typed one and shouldn't be shown one.</summary>
        private static string TrimForDisplay(Uri uri) => uri.ToString().TrimEnd('/');

        /// <summary>
        /// Preserves an explicit port while swapping scheme, and drops an implied one. Without the
        /// IsDefaultPort check, "https://host" (port 443) becomes "http://host:443" - a retry
        /// against a port nothing is listening on, offered to the user as if it were the answer.
        /// </summary>
        private static Uri? TrySwapScheme(Uri uri)
        {
            var other = uri.Scheme == "https" ? "http" : uri.Scheme == "http" ? "https" : null;
            if (other == null) return null;

            var builder = new UriBuilder(uri) { Scheme = other };
            if (uri.IsDefaultPort) builder.Port = -1;
            return builder.Uri;
        }

        /// <summary>
        /// Every other panel swap on this page focuses its first control; the method picker was
        /// the one that did not, so arriving here left focus wherever it had been - on a control
        /// that had just been collapsed, which means nowhere. On a controller that is a dead
        /// screen. Prefers Quick Connect when it is offered, since it is the recommended route.
        /// </summary>
        private void FocusMethodPanel()
        {
            if (QuickConnectCard.Visibility == Visibility.Visible)
            {
                QuickConnectCard.Focus(FocusState.Programmatic);
                return;
            }
            PasswordCard.Focus(FocusState.Programmatic);
        }

        private void QuickConnectCard_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(QuickConnectPage), new ConnectContext(_kind, _baseUri!, _pathPrefix, ResolvedDisplayName));
        }

        private void PasswordCard_Click(object sender, RoutedEventArgs e)
        {
            MethodPanel.Visibility = Visibility.Collapsed;
            PasswordPanel.Visibility = Visibility.Visible;
            PasswordUsernameBox.Focus(FocusState.Programmatic);
        }

        private void ApiKeyCard_Click(object sender, RoutedEventArgs e)
        {
            MethodPanel.Visibility = Visibility.Collapsed;
            ApiKeyPanel.Visibility = Visibility.Visible;
            ApiKeyPasswordBox.Focus(FocusState.Programmatic);
        }

        private void BackToMethodLink_Click(object sender, RoutedEventArgs e)
        {
            ShowError(null);
            PasswordPanel.Visibility = Visibility.Collapsed;
            ApiKeyPanel.Visibility = Visibility.Collapsed;
            MethodPanel.Visibility = Visibility.Visible;
            FocusMethodPanel();
        }

        private void PasswordConnectButton_Click(object sender, RoutedEventArgs e) => Guarded(PasswordConnectAsync);

        private async Task PasswordConnectAsync()
        {
            ShowError(null);
            var username = PasswordUsernameBox.Text.Trim();
            var password = PasswordPasswordBox.Password;
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                ShowError("Enter a username and password.");
                return;
            }

            SetBusy(true, "Signing in…");
            try
            {
                var strategy = new PasswordAuthStrategy(username, password);
                var (ok, error) = await ConnectMediaBrowserAsync(strategy, MediaBrowserAuthMethod.Password, username);
                if (!ok) ShowError(error);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void ApiKeyConnectButton_Click(object sender, RoutedEventArgs e) => Guarded(ApiKeyConnectAsync);

        private async Task ApiKeyConnectAsync()
        {
            ShowError(null);
            var apiKey = ApiKeyPasswordBox.Password.Trim();
            var userId = ApiKeyUserIdBox.Text.Trim();
            if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(userId))
            {
                ShowError("Enter both the API key and the User ID.");
                return;
            }

            SetBusy(true, "Connecting…");
            try
            {
                var strategy = new ApiKeyAuthStrategy(apiKey, userId);
                var (ok, error) = await ConnectMediaBrowserAsync(strategy, MediaBrowserAuthMethod.ApiKey, userId);
                if (!ok) ShowError(error);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        /// <summary>
        /// Shared by the password and API-key panels - both end the same way regardless of
        /// which method authenticated (SourceReconnect.cs's own "unification" design: every
        /// MediaBrowser connect saves the resulting AccessToken+UserId via
        /// CredentialVault.SaveApiKey, and silent reconnect always replays it via
        /// ApiKeyAuthStrategy, never by re-running the original method).
        /// </summary>
        private async Task<(bool Ok, string? Error)> ConnectMediaBrowserAsync(IMediaBrowserAuthStrategy strategy, MediaBrowserAuthMethod method, string? username)
        {
            var app = (App)Application.Current;
            var sourceId = $"{_kind.ToString().ToLowerInvariant()}-{Guid.NewGuid():N}";
            var displayName = ResolvedDisplayName;

            MediaBrowserSourceBase source = _kind == SourceKind.Jellyfin
                ? new JellyfinSource(sourceId, displayName, _baseUri, strategy, app.DeviceId)
                : new EmbySource(sourceId, displayName, _baseUri, strategy, app.DeviceId, pathPrefix: _pathPrefix);

            var (ok, error) = await TryConnectAsync(ct => source.ConnectAsync(ct));
            if (!ok)
            {
                source.Dispose(); // discarded attempt - see the Subsonic path's same line
                return (false, error);
            }

            CredentialVault.SaveApiKey(sourceId, source.UserId!, source.AccessToken!);
            await SourceReconnect.UpsertSourceConfigAsync(new SourceConfig
            {
                SourceId = sourceId,
                DisplayName = displayName,
                Kind = _kind,
                BaseUrl = _baseUri.ToString(),
                PathPrefix = _kind == SourceKind.Emby ? _pathPrefix : null,
                AuthMethod = method,
                Username = username,
            });

            var library = app.Library!;
            await library.AddSourceAsync(source);
            app.PlaybackEngine.AddSource(source);
            // Not awaited - same reasoning as the Subsonic path's identical line above.
            _ = library.RefreshSourceAsync(sourceId);

            // Phase H (§4) - see App.FinishWizard, and the Subsonic path's identical line.
            app.FinishWizard(Frame, _kind, displayName, sourceId);
            return (true, null);
        }

        /// <summary>
        /// Wraps any ConnectAsync call with a real timeout and a message that actually says
        /// what happened (Noah's own ask: "if it fails and why if possible") - distinguishing
        /// "the server took too long to answer" from "reached it, but the login was wrong"
        /// from "couldn't reach it at all", which a bare `catch { ok = false; }` collapses
        /// into one indistinguishable "couldn't sign in" for every case.
        /// </summary>
        private static async Task<(bool Ok, string? Error)> TryConnectAsync(Func<CancellationToken, Task<bool>> connect)
        {
            using var cts = new CancellationTokenSource(ConnectTimeout);
            try
            {
                bool ok = await connect(cts.Token);
                return ok
                    ? (true, null)
                    : (false, ErrorCodes.Annotate(
                        "Sign-in failed - check your username and password.",
                        ErrorCodes.SignInRejected));
            }
            catch (OperationCanceledException)
            {
                return (false, ErrorCodes.Annotate(
                    $"Couldn't reach the server - timed out after {(int)ConnectTimeout.TotalSeconds}s. Check the address and that the server is running.",
                    ErrorCodes.ServerUnreachable));
            }
            catch (Exception ex)
            {
                return (false, ErrorCodes.Annotate(
                    "Couldn't reach the server: " + Describe(ex),
                    ErrorCodes.ServerUnreachable));
            }
        }

        // --- shared ---

        /// <summary>
        /// Accepts a bare "host:port" (the common case for a self-hosted server on a LAN) by
        /// defaulting to http:// - Noah's own point: the port is what matters, not typing a
        /// scheme nobody thinks of as part of "the address". https:// still works fine if
        /// typed explicitly (e.g. a reverse proxy with TLS) - it's just no longer required.
        /// </summary>
        private bool TryParseUrl(string raw, out Uri uri)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                ShowError("Enter the server's address.");
                uri = null!;
                _schemeWasExplicit = false;
                return false;
            }

            // C3 keys off this: an explicitly typed scheme that fails is worth offering the other
            // one for; a defaulted scheme is not, because the user never asserted it.
            _schemeWasExplicit = trimmed.Contains("://");
            if (!_schemeWasExplicit)
            {
                trimmed = "http://" + trimmed;
            }

            if (Uri.TryCreate(trimmed, UriKind.Absolute, out uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
            {
                return true;
            }

            ShowError("That doesn't look like a valid address. Example: 192.168.1.20:4533");
            uri = null!;
            return false;
        }

        /// <summary>
        /// The ONE way anything on this page reaches ErrorText. Centralises the null guard (see
        /// Guarded's own header for why a null string here used to be fatal) and the collapse,
        /// so an empty message can never leave a stale error on screen or an empty red gap in
        /// the form column.
        /// </summary>
        private void ShowError(string? message)
        {
            var text = message ?? string.Empty;
            ErrorText.Text = text;
            ErrorText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// ⚠ <c>IsHitTestVisible = false</c> on the PAGE does not merely block clicks - it makes
        /// every descendant unfocusable, so the focused control loses focus the moment a connect
        /// starts, and UWP does <b>not</b> give it back when the flag is restored. With a mouse
        /// that is invisible, which is why it survived every dev-box test; on a controller it
        /// means that after a failed sign-in the page has NO focus at all and the D-pad and A
        /// button do nothing - indistinguishable from "it didn't say anything and I can't do
        /// anything about it", which is the shape of Noah's 2026-08-15 report.
        ///
        /// So the focused element is captured on the way in and restored on the way out. This is
        /// the same class as CLAUDE.md's "never set IsEnabled=false on a focus target" rule -
        /// availability is presented, not enforced by removing things from the focus graph.
        /// </summary>
        private Control? _focusBeforeBusy;

        private void SetBusy(bool busy, string? statusText)
        {
            if (busy && !_isBusy)
            {
                _focusBeforeBusy = FocusManager.GetFocusedElement() as Control;
            }

            BusyRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            BusyRing.IsActive = busy;
            BusyText.Text = statusText ?? string.Empty;
            IsHitTestVisible = !busy;
            _isBusy = busy;

            if (!busy)
            {
                var restore = _focusBeforeBusy;
                _focusBeforeBusy = null;
                // Only if it is still in the tree and still reachable - a successful connect
                // swaps panels or navigates away entirely, and re-focusing a control that is
                // now collapsed would be worse than leaving focus where the new panel put it.
                if (restore != null && restore.Visibility == Visibility.Visible && restore.IsEnabled)
                {
                    restore.Focus(FocusState.Programmatic);
                }
            }
        }

        private bool _isBusy;
    }
}
