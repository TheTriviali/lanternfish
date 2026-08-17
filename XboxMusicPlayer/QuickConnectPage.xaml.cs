using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Sources;

namespace Lanternfish
{
    /// <summary>Phase 7c - the already-mocked Quick Connect screen, wired to QuickConnectAuthStrategy for real. See this page's own XAML header.</summary>
    public sealed partial class QuickConnectPage : Page
    {
        private ConnectContext? _ctx;
        private CancellationTokenSource? _cts;

        public QuickConnectPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is not ConnectContext ctx)
            {
                Frame.GoBack();
                return;
            }

            _ctx = ctx;
            KickerText.Text = $"{ctx.Kind} · {ctx.DisplayName}";
            StartPulse();
            _ = RunQuickConnectAsync(ctx);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            // Covers both B (cancel) and the "sign in with a password instead" link below -
            // either way, stop polling rather than leaving AuthenticateAsync's up-to-5-minute
            // wait running unobserved against a page nobody's looking at anymore.
            _cts?.Cancel();
        }

        private void StartPulse()
        {
            var anim = new DoubleAnimation
            {
                From = 1.0,
                To = 0.3,
                Duration = new Duration(TimeSpan.FromSeconds(0.8)),
                AutoReverse = true,
            };
            Storyboard.SetTarget(anim, PulseDot);
            Storyboard.SetTargetProperty(anim, "Opacity");

            var storyboard = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
            storyboard.Children.Add(anim);
            storyboard.Begin();
        }

        private async Task RunQuickConnectAsync(ConnectContext ctx)
        {
            _cts = new CancellationTokenSource();
            try
            {
                var app = (App)Application.Current;

                // QuickConnectAuthStrategy's own threading contract (MediaBrowserAuth.cs):
                // no ConfigureAwait(false) anywhere in it, called here from the UI thread -
                // the onCodeReady callback below is guaranteed to still be on the UI thread.
                var strategy = new QuickConnectAuthStrategy(code => CodeText.Text = FormatCode(code));

                var sourceId = $"jellyfin-{Guid.NewGuid():N}";
                var source = new JellyfinSource(sourceId, ctx.DisplayName, ctx.BaseUri, strategy, app.DeviceId);

                bool ok;
                try
                {
                    ok = await source.ConnectAsync(_cts.Token);
                }
                catch (OperationCanceledException)
                {
                    source.Dispose(); // navigated away (B, or the password-instead link) - discarded attempt, free its HttpClient
                    return;
                }
                catch
                {
                    ok = false;
                }

                if (!ok)
                {
                    source.Dispose(); // discarded attempt - same reasoning as ConnectSourcePage's failure paths
                    WaitPanel.Visibility = Visibility.Collapsed;
                    SubText.Text = "Quick Connect timed out or wasn't approved. Go back and try again, or sign in with a password.";
                    return;
                }

                CredentialVault.SaveApiKey(sourceId, source.UserId!, source.AccessToken!);
                await SourceReconnect.UpsertSourceConfigAsync(new SourceConfig
                {
                    SourceId = sourceId,
                    DisplayName = ctx.DisplayName,
                    Kind = SourceKind.Jellyfin,
                    BaseUrl = ctx.BaseUri.ToString(),
                    AuthMethod = MediaBrowserAuthMethod.QuickConnect,
                });

                var library = app.Library!;
                await library.AddSourceAsync(source);
                app.PlaybackEngine.AddSource(source);
                // Not awaited - same reasoning as ConnectSourcePage's identical line: the
                // first crawl runs in the background with incremental publishing, don't hold
                // this page hostage for it.
                _ = library.RefreshSourceAsync(sourceId);

                // Phase H (§4) - see App.FinishWizard. Outside onboarding this is exactly the
                // unwind-to-Settings loop that used to live here.
                app.FinishWizard(Frame, SourceKind.Jellyfin, ctx.DisplayName, sourceId);
            }
            catch (Exception ex)
            {
                // C1's sibling. This method is fire-and-forget (`_ = RunQuickConnectAsync(ctx)`),
                // so an exception here is not a crash - it is worse in one specific way: it is
                // swallowed as an unobserved task exception and the page keeps pulsing its dot
                // forever, with no way for the user to learn that the approval they already gave
                // on their phone went nowhere. Everything after the `ok` check is unguarded work
                // that can genuinely fail (credential vault, source registry, library
                // registration), so it gets a visible, coded failure like every other path.
                WaitPanel.Visibility = Visibility.Collapsed;
                SubText.Text = ErrorCodes.Annotate(
                    "Signed in, but the source couldn't be saved: " +
                    (string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message),
                    ErrorCodes.QuickConnectFinishFailed);
            }
            finally
            {
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void PasswordInsteadLink_Click(object sender, RoutedEventArgs e)
        {
            // Forward-navigates to a FRESH ConnectSourcePage carrying the already-known
            // server (kind/URL/path-prefix) as a ConnectContext - that page recognizes a
            // ConnectContext parameter and jumps straight to the password panel, skipping the
            // URL step and the method picker entirely. §8's "escape hatch stays visible"
            // requirement, made to actually work.
            //
            // Earlier build did this with a plain Frame.GoBack() plus
            // ConnectSourcePage.NavigationCacheMode=Enabled so GoBack would land on the same
            // cached instance - that caching turned out to be the cause of a real bug (a
            // stale cached page reappearing for an unrelated fresh "add a source" attempt,
            // see ConnectSourcePage.xaml's own header) and is gone now. This forward-Navigate
            // needs no caching trick at all.
            if (_ctx != null)
            {
                Frame.Navigate(typeof(ConnectSourcePage), _ctx);
            }
            else
            {
                Frame.GoBack();
            }
        }

        private static string FormatCode(string code) => string.Join(" ", code.ToCharArray());
    }
}
