using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Sources;
using Lanternfish.Playback;
using Lanternfish.Lyrics;
using Lanternfish.Player.Logic.Visualizer;

namespace Lanternfish
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    sealed partial class App : Application
    {
        // App-wide services (see CHANGELOG.md's Phase 4 entry). These live here, not on a page, because
        // both need to survive page navigation and background/foreground transitions -
        // MainPage was the only page when this was written; that stopped being true at Phase 7. Access as
        // ((App)Application.Current).ArtCache etc. from any page.
        public MemoryPressureManager MemoryPressure { get; } = new();
        public ArtCache ArtCache { get; } = new();
        public string DeviceId { get; } = DeviceIdProvider.GetOrCreate();

        /// <summary>
        /// Phase D (HANDOFF.md) - playlists and Liked Songs. Phase B built both halves
        /// (the portable PersonalLibraryStore and the WinRT PersonalLibraryBackend) and
        /// deliberately left them uninstantiated with no consumer; this is that consumer.
        ///
        /// A plain field initializer, like ArtCache/MemoryPressure and unlike Library:
        /// nothing in its construction path touches Window.Current or a CoreDispatcher (see
        /// EnsureLibrary's comment for why MusicLibrary can't be one). Its actual file read
        /// is a separate LoadAsync, kicked off from OnLaunchedCore.
        /// </summary>
        public PersonalLibraryService PersonalLibrary { get; } = new(new PersonalLibraryBackend());

        /// <summary>
        /// Item 12 (see CHANGELOG.md's Phase 6.5 entry) - the other half of "move PlaybackEngine and
        /// MusicLibrary onto App" (item 10 already did MusicLibrary's half, forced early by
        /// its own dependency on EnteredBackground/LeavingBackground). PlaybackEngine has no
        /// CoreDispatcher/Window.Current dependency the way MusicLibrary does (see
        /// EnsureLibrary's own comment) - MediaPlayer/MediaPlaybackList construct fine off
        /// the UI thread - so unlike Library, this can be a plain field initializer alongside
        /// MemoryPressure/ArtCache/DeviceId above, no deferred-construction dance needed.
        /// </summary>
        public PlaybackEngine PlaybackEngine { get; } = new(Array.Empty<IMusicSource>());

        /// <summary>
        /// A8 / P6 - the equalizer's app-lifetime settings owner. A plain field initializer for the
        /// same reason PlaybackEngine is one: nothing in its construction touches Window.Current or
        /// a CoreDispatcher, and it must be publishing (a bypassed default, at first) before the
        /// media pipeline can negotiate its first format. The disk read is a separate LoadAsync,
        /// kicked off from OnLaunchedCore alongside the personal library's.
        ///
        /// ⚠ Anything subscribing to its Changed event must unsubscribe - see the service's header.
        /// </summary>
        internal Audio.EqSettingsService EqSettings { get; } = new();

        private bool _initializationStarted;
        private bool _navigationHandlersInstalled;
        private bool _onboardingEvaluated;
        private Task<VisualizerSelectionService>? _visualizerSelectionTask;
        private Popup? _inputGlyphPopup;
        private DispatcherTimer? _inputGlyphPopupTimer;

        /// <summary>
        /// Player vNext P2 session policy. The catalogue/settings load is asynchronous, while
        /// the resulting pure service stays app-owned so timed/dynamic bag progress survives
        /// navigation away from and back to Player without persisting every automatic scene.
        /// ScenePresenter remains page-owned and is still the only renderer.
        /// </summary>
        internal Task<VisualizerSelectionService> GetVisualizerSelectionServiceAsync()
        {
            if (_visualizerSelectionTask == null)
                _visualizerSelectionTask = CreateVisualizerSelectionServiceAsync();
            return _visualizerSelectionTask;
        }

        private async Task<VisualizerSelectionService> CreateVisualizerSelectionServiceAsync()
        {
            var catalog = await Visualizer.VisualizerSceneCatalog.LoadAsync();
            var settings = await Visualizer.VisualizerSettingsStore.LoadAsync();
            string preference = Visualizer.VisualizerPreference.Get();
            var service = new VisualizerSelectionService(
                catalog,
                settings,
                preference,
                new SeededRandomSource(unchecked(Environment.TickCount ^ DeviceId.GetHashCode())));

            // A saved scene can become disabled or disappear from a later package. Repair the
            // stable preference once here so a future launch does not retry an ineligible id.
            if (!string.IsNullOrEmpty(service.CurrentSceneId) &&
                !string.Equals(service.CurrentSceneId, preference, StringComparison.Ordinal))
            {
                Visualizer.VisualizerPreference.Set(service.CurrentSceneId!);
            }

            return service;
        }

        /// <summary>
        /// Item 10 (see CHANGELOG.md's Phase 6.5 entry) pulls forward the MusicLibrary half of item 12's
        /// "move onto App" - EnteredBackground/LeavingBackground live here, not on a page, so
        /// the memory index they drop/rebuild has to live here too. PlaybackEngine stays
        /// page-owned for now; item 12's own note gates ITS move on "Phase 7 adds real
        /// navigation," which still hasn't happened and isn't what item 10 needs.
        ///
        /// Nullable and NOT a field initializer, unlike MemoryPressure/ArtCache/DeviceId above
        /// - MusicLibrary needs a CoreDispatcher (via CoreDispatcherUiScheduler), and
        /// Window.Current is null while field initializers run (see
        /// CoreDispatcherUiScheduler's own doc comment in LibraryHost.cs). EnsureLibrary()
        /// below constructs it from OnLaunchedCore instead, after Window.Current exists and
        /// before the first page is navigated to - so by the time any page code runs, this is always
        /// non-null (see BrowsePage.GetOrCreateLibrary() and HomePage's ctor).
        /// </summary>
        public MusicLibrary? Library { get; private set; }
        internal LyricsService? LyricsService { get; private set; }

        /// <summary>
        /// True once SilentReconnectAsync has finished registering every source
        /// SourceRegistry remembered (successfully or not - a source that failed to connect
        /// is still registered, see that method's own header). Exists for exactly one
        /// reason: "are there genuinely no sources configured?" is unanswerable before that
        /// completes, and Phase C made that question load-bearing - "+ Add Source" is
        /// onboarding-only chrome now (design/ui-plan-artists-songs-jumpbar.html §01/07), so
        /// without this flag it would flash on screen for a moment on EVERY launch for an
        /// existing user, between the first page being constructed and the first source landing.
        /// A brief appearing-then-vanishing header button is precisely the layout shift
        /// PHILOSOPHY.md's P2 argues against.
        /// </summary>
        public bool SourcesRestored { get; private set; }

        /// <summary>Raised once, on the UI thread, when SourcesRestored flips true.</summary>
        public event EventHandler? SourcesRestoredChanged;

        /// <summary>
        /// Phase H (design/ui-plan-onboarding-h.md §4) - true while the first-run welcome flow
        /// is on screen, including while it has pushed forward into the existing add-source
        /// wizard (AddSourcePage/ConnectSourcePage/QuickConnectPage). Those three pages branch
        /// on this flag at their single existing exit point, via FinishWizard below: normally
        /// they unwind back to Settings, but inside onboarding they land on OnboardingDonePage
        /// instead.
        ///
        /// A plain settable property, not threaded through navigation parameters - the design
        /// doc's own rejected alternative. Those parameters (SourceKind, ConnectContext) are
        /// already typed and load-bearing; this is a property of the SESSION, not of the step,
        /// and a session-scoped flag has one owner and one lifetime where a parameter has four
        /// navigation call sites to forget it at.
        ///
        /// Cleared on every exit from onboarding via ExitOnboarding below - Done and Skip both
        /// route through it, never only the happy path.
        /// </summary>
        public bool IsOnboarding { get; set; }

        private void EnsureLibrary()
        {
            if (Library != null) return;
            var library = new MusicLibrary(new CoreDispatcherUiScheduler(Window.Current.Dispatcher), new LibraryIndexSnapshotStore());
            // Background entry owns destructive index eviction. Foreground memory
            // warnings must not clear a live, focusable library.
            Library = library;
            var lyrics = new LyricsService(PlaybackEngine, library, new LyricsCache(), new LrcLibLyricsProvider());
            MemoryPressure.RegisterTrimCallback(lyrics.TrimMemoryAndCancel);
            LyricsService = lyrics;
        }

        /// <summary>
        /// Item 11 (see CHANGELOG.md's Phase 6.5 entry): rebuild+connect every source SourceRegistry
        /// remembers being configured (via SourceReconnect.TryReconnectAllAsync, which reads
        /// SourceRegistry + CredentialVault - see that class's header for the full design),
        /// register each with Library, then let Library's own load/crawl take over. Registered
        /// even on a failed reconnect (expired token, server down) - see
        /// SourceReconnect.TryBuildAndConnectAsync's own comment for why that's correct, not a
        /// bug: it lands Offline through MusicLibrary's existing, already-proven failure path
        /// rather than a special "reconnect failed" case.
        ///
        /// Also registers each source with PlaybackEngine (item 12) - MusicLibrary owns browse
        /// and PlaybackEngine owns the queue/transport (PHILOSOPHY.md §5.4's clean split), but
        /// both need the SAME IMusicSource instances to resolve tracks, and a silently
        /// reconnected source should be playable the moment it's tapped, not just browsable -
        /// there's no separate "connect for playback" step for Phase 7 to remember to add.
        /// </summary>
        private async Task SilentReconnectAsync()
        {
            var library = Library;
            if (library == null) return; // shouldn't happen - EnsureLibrary() always runs first in OnLaunchedCore; defensive only

            try
            {
                var sources = await SourceReconnect.TryReconnectAllAsync(DeviceId);
                foreach (var source in sources)
                {
                    await library.AddSourceAsync(source);
                    var registered = library.TryGetSource(source.SourceId);
                    if (registered != null) PlaybackEngine.AddSource(registered);
                }

                // Phase 7c: apply what Settings persisted (SourceRegistry.SaveAsync's own
                // priorityOrder/mergeDuplicates fields) onto the live MusicLibrary. This was
                // a real gap until now - TryReconnectAllAsync above only rebuilds the
                // IMusicSource instances, it never read these two fields back out, so a
                // reorder or a merge-toggle flip in Settings would persist to disk (the file
                // genuinely gets written) but silently NOT take effect again on the next
                // launch. A second SourceRegistry.LoadAsync here (TryReconnectAllAsync did
                // its own internally) is one extra small local-file read, not worth adding a
                // new return shape to that method just to avoid it.
                var registry = await SourceRegistry.LoadAsync();
                if (registry != null)
                {
                    library.SourcePriorityOrder = registry.PriorityOrder.Count > 0
                        ? registry.PriorityOrder
                        : SourceRegistry.ComputeDefaultPriorityOrder(registry.Sources); // item 9's local-first default
                    library.MergeDuplicates = registry.MergeDuplicates;
                    library.CopyPreference = PlaybackPreferences.CopyPreference;
                }

                // BEFORE MarkSourcesRestored and before the registry read below, both
                // deliberately: a drive found here has to be in the registry snapshot that
                // seeds SourcePriorityOrder, and it has to be registered before any UI is
                // allowed to conclude "no sources configured" and offer onboarding.
                await TryAutoAddRemovableSourceAsync(library);

                MarkSourcesRestored(); // every remembered source is registered by here - see the property's own header

                await library.EnsureLoadedAsync(); // instant, disk-only (MusicLibrary's own contract)

                // Settings-side per-source enable/disable (2026-08-08): apply AFTER
                // EnsureLoadedAsync, not before - EnsureLoadedAsync unconditionally sets
                // Ready on every entry it finds a disk snapshot for, so calling this any
                // earlier would just get overwritten back to Ready. RefreshStaleAsync below
                // already skips disabled entries on its own (SourceEntry.IsEnabled), so this
                // loop's only job is making sure a disabled source's STATUS/merge membership
                // reflects the user's saved choice from the very first frame, not just once
                // Settings happens to be opened.
                if (registry != null)
                {
                    foreach (var config in registry.Sources)
                    {
                        if (!config.Enabled) await library.SetSourceEnabledAsync(config.SourceId, false);
                    }
                }

                // Match foreground return: the disk snapshot above also restored each source's
                // last-successful-crawl timestamp, so only stale or uncached sources crawl here.
                // Settings' per-source refresh remains the explicit force-sync route.
                await library.RefreshStaleAsync();
            }
            catch
            {
                // Best-effort, matching MusicLibrary's own failure policy elsewhere - this
                // catch is only a backstop against something escaping AddSourceAsync/
                // EnsureLoadedAsync/RefreshStaleAsync's own already-thorough error handling, not
                // the primary way failures are expected to surface.
            }
            finally
            {
                // Also in the failure path, deliberately: if reconnect blew up partway, the
                // honest answer to "how many sources are configured" is whatever actually
                // registered, and a UI waiting on this flag must not hang forever on a
                // question that will never get a better answer.
                MarkSourcesRestored();
            }
        }

        /// <summary>
        /// If a USB drive with music is plugged in and no local source is configured, configure
        /// one - no picker, no button, no onboarding step (Noah, 2026-08-08: "it wouldn't be that
        /// hard to check if a usb is plugged in and just load the music automatically... then you
        /// wouldn't have to hit anything for the program to just work").
        ///
        /// Three things keep this from being pushy:
        ///  • It probes for the FIRST audio file and stops (LocalFileSource.HasRemovableMusicAsync),
        ///    so a drive with no music costs a directory listing, not a crawl. This runs inside
        ///    launch, so it must stay cheap - the real enumeration happens later inside the crawl.
        ///  • It never touches an existing "usb" source. That source picks the drive up on its own
        ///    next index build; re-registering would be a no-op at best.
        ///  • It respects AutoLocalSourcePolicy, so removing the source in Settings actually
        ///    sticks instead of being undone on the next launch.
        ///
        /// Persisted through the same UpsertSourceConfigAsync path AddSourcePage uses, so an
        /// auto-added source is indistinguishable from a hand-added one afterwards - it shows in
        /// Settings, can be reordered, disabled and removed. Nothing here is a special case
        /// downstream, which is the point.
        /// </summary>
        private async Task TryAutoAddRemovableSourceAsync(MusicLibrary library)
        {
            try
            {
                if (AutoLocalSourcePolicy.IsSuppressed) return;
                if (library.TryGetSource("usb") != null) return;
                if (!await LocalFileSource.HasRemovableMusicAsync()) return;

                var source = new LocalFileSource();
                await source.ConnectAsync(); // always true for Local; kept for symmetry with every other registration path
                await SourceReconnect.UpsertSourceConfigAsync(new SourceConfig
                {
                    SourceId = source.SourceId,
                    DisplayName = source.DisplayName,
                    Kind = SourceKind.Local,
                });
                await library.AddSourceAsync(source);
                PlaybackEngine.AddSource(source);
            }
            catch
            {
                // Best-effort, exactly like the reconnect around it. A drive that can't be read
                // must cost nothing - the picker path is still there, and so is every remote
                // source that already registered above.
            }
        }

        private static bool IsTextFieldFocused()
            => FocusManager.GetFocusedElement() is TextBox or PasswordBox or AutoSuggestBox or RichEditBox;

        private void ShowInputGlyphModeConfirmation(InputGlyphMode mode)
        {
            _inputGlyphPopupTimer?.Stop();
            if (_inputGlyphPopup == null)
            {
                _inputGlyphPopup = new Popup { IsLightDismissEnabled = false };
                _inputGlyphPopupTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
                _inputGlyphPopupTimer.Tick += (_, __) =>
                {
                    _inputGlyphPopupTimer.Stop();
                    _inputGlyphPopup.IsOpen = false;
                };
            }

            var text = new TextBlock
            {
                Text = mode == InputGlyphMode.Keyboard ? "Keyboard hints" : "Xbox controller hints",
                FontSize = 12,
                Foreground = (Brush)Current.Resources["TvInkBrush"],
            };
            _inputGlyphPopup.Child = new Border
            {
                Child = text,
                Padding = new Thickness(14, 9, 14, 9),
                CornerRadius = new CornerRadius(4),
                Background = (Brush)Current.Resources["TvTileBgBrush"],
                BorderBrush = (Brush)Current.Resources["TvChromeStrokeBrush"],
                BorderThickness = new Thickness(1),
            };
            _inputGlyphPopup.HorizontalOffset = Math.Max(24, (Window.Current.Bounds.Width - 180) / 2);
            _inputGlyphPopup.VerticalOffset = 24;
            _inputGlyphPopup.IsOpen = true;
            _inputGlyphPopupTimer?.Start();
        }

        /// <summary>
        /// THE one back chain. Both back paths - the shell's BackRequested (gamepad B, the
        /// desktop back button, Alt+Left) and the dev-convenience keyboard shortcut - come
        /// through here, so "what does back do right now" has exactly one answer.
        ///
        /// ⚠ Pages must NOT consume B in their own KeyDown handlers. They used to, and on real
        /// hardware it did not work: the shell raises BackRequested from B independently, and a
        /// handled KeyDown does not mark the matching KeyUp handled, so an overlay closed AND
        /// the page popped on a single press. See Core/IBackHandler.cs for the full account -
        /// that file also records that Core/ModalOverlayState.cs's claim to the contrary was
        /// simply wrong. Ask the page here instead.
        ///
        /// Returns whether the press was consumed. Note an open overlay that declines to consume
        /// still returns true: something is on top of the page, and leaving the page out from
        /// under it is worse than doing nothing.
        /// </summary>
        private static bool HandleBack(Frame rootFrame, bool allowFramePop = true)
        {
            if (rootFrame.Content is Core.IBackHandler handler && handler.HandleBack()) return true;
            if (Core.ModalOverlayState.IsAnyOpen) return true;
            if (!allowFramePop || !rootFrame.CanGoBack) return false;

            rootFrame.GoBack();
            return true;
        }

        private async Task LoadPersonalLibraryAsync()
        {
            try
            {
                await PersonalLibrary.LoadAsync();
            }
            catch
            {
                // PersonalLibraryStore.LoadAsync documents that it never throws (a read
                // failure comes back as an empty document plus a LoadWarning the UI shows) -
                // this is only a backstop so a fire-and-forget task can't go unobserved if
                // that contract is ever broken.
            }
        }

        private void MarkSourcesRestored()
        {
            if (SourcesRestored) return;
            SourcesRestored = true;
            SourcesRestoredChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Phase H (design/ui-plan-onboarding-h.md §3) - decides, once, whether a first-run
        /// user sees the welcome flow. Wired to SourcesRestoredChanged (in OnLaunchedCore)
        /// rather than evaluated inline at the end of SilentReconnectAsync, because
        /// SourcesRestored's own header is exactly the point "are there genuinely zero
        /// sources" first becomes answerable - checking any earlier would race the silent
        /// reconnect and the USB auto-add, both of which can register a source first.
        ///
        /// OnboardingPolicy.MarkRun() happens HERE, unconditionally, regardless of whether
        /// onboarding actually triggers - see that class's own header for why "first run has
        /// happened" and "the user completed the flow" are deliberately different questions.
        /// </summary>
        private void OnSourcesRestoredForOnboarding(object? sender, EventArgs e)
            => TryShowOnboarding();

        private void TryShowOnboarding()
        {
            // Restoration can complete synchronously (or during prelaunch),
            // before there is a Home page to serve as the back-stack root.
            // Do not consume the first-run marker until the visible launch.
            if (_onboardingEvaluated || !SourcesRestored || Library == null ||
                Window.Current.Content is not Frame frame || frame.Content == null) return;
            _onboardingEvaluated = true;
            bool shouldOnboard = !Core.OnboardingPolicy.HasRun && Library.Sources.Count == 0;
            Core.OnboardingPolicy.MarkRun();
            if (!shouldOnboard) return;

            IsOnboarding = true;
            frame.Navigate(typeof(OnboardingPage));
        }

        /// <summary>
        /// Phase H (design/ui-plan-onboarding-h.md §4) - the wizard's single existing exit
        /// point, branching on whether it's running inside onboarding. Called from
        /// AddSourcePage/ConnectSourcePage/QuickConnectPage at the exact spot each used to
        /// call its own NavigateBackToSettings unconditionally. Outside onboarding this IS
        /// that original unwind-to-Settings loop. Inside onboarding there is no Settings to
        /// unwind to - Welcome pushed the wizard directly onto the frame - so it
        /// forward-navigates to OnboardingDonePage instead, carrying what was just added for
        /// its subtitle.
        /// </summary>
        public void FinishWizard(Frame frame, SourceKind kind, string displayName, string sourceId)
        {
            if (IsOnboarding)
            {
                frame.Navigate(typeof(OnboardingDonePage), new OnboardingDoneContext(kind, displayName, sourceId));
                return;
            }

            while (frame.CanGoBack)
            {
                frame.GoBack();
                if (frame.Content is SettingsPage) return;
            }
        }

        /// <summary>
        /// §6.3 - the only correct way out of onboarding to Home, shared by Skip (Welcome) and
        /// Done (All set). Clears IsOnboarding and clears the back stack - without the clear, B
        /// on a fresh Home would walk a brand-new user back into the welcome flow (the
        /// Navigate(HomePage) alone is not enough - this is the same inherited constraint
        /// OnLaunchedCore's own comment already names).
        /// </summary>
        public void ExitOnboarding(Frame frame)
        {
            IsOnboarding = false;
            frame.Navigate(typeof(HomePage));
            frame.BackStack.Clear();
        }

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            try
            {
                // Xbox gamepad-UX requirement (Store cert reviews this): without it, UWP on
                // Xbox can fall back to the "virtual mouse" cursor mode, which reads as broken
                // on a D-pad-driven UI. WhenRequested keeps mouse mode off by default while
                // still allowing a page to opt in explicitly if one ever genuinely needs it
                // (none does today). Must be set before the first window/content is created,
                // hence first line of the ctor. Harmless on PC - a real mouse still works.
                this.RequiresPointerMode = ApplicationRequiresPointerMode.WhenRequested;

                this.InitializeComponent();
                this.Suspending += OnSuspending;
                this.EnteredBackground += App_EnteredBackground;
                this.LeavingBackground += App_LeavingBackground;
                this.UnhandledException += (s, e) => LogStartupFailure(e.Exception, "Application.UnhandledException");
                AppDomain.CurrentDomain.UnhandledException +=
                    (s, e) => LogStartupFailure(e.ExceptionObject as Exception, "AppDomain.UnhandledException");

                ArtCache.RegisterWith(MemoryPressure);
                MemoryPressure.Start();
            }
            catch (Exception ex)
            {
                LogStartupFailure(ex, "App..ctor");
                throw;
            }
        }

        /// <summary>
        /// Fires when the app moves to the background - on Xbox specifically, this is also
        /// roughly when the memory ceiling is about to drop from 1024MB to 128MB (see
        /// MemoryPressureManager, which reacts to the actual limit-changing event
        /// independently of this one - the two are complementary, not redundant: that one
        /// fires on the real limit transition and covers every registered trim callback
        /// including ArtCache's, this one is specifically "we're backgrounding" and is where
        /// item 10 (see CHANGELOG.md's Phase 6.5 entry) drops the in-memory album index on purpose, not just as a
        /// side effect of a memory-pressure signal that might arrive late).
        /// DropMemoryIndex() is synchronous and returns promptly (it only queues the actual
        /// collection clear - see its own doc comment), so calling it inline here before
        /// completing the deferral is fine; there's still nothing else to tear down
        /// (backgroundMediaPlayback means playback itself isn't affected, and each page
        /// manages its own CompositionTarget.Rendering subscription via Loaded/Unloaded, not
        /// from the App level).
        /// </summary>
        private void App_EnteredBackground(object sender, EnteredBackgroundEventArgs e)
        {
            var deferral = e.GetDeferral();
            try
            {
                MemoryPressureManager.TraceUsage("enter-before-trim");
                // Close presentation admission BEFORE clearing observable catalog data.
                AppForegroundState.Set(isForeground: false);
                ArtCache.Trim();
                Library?.DropMemoryIndex(suspend: true);
                LyricsService?.EnterBackground();
                MemoryPressureManager.TraceUsage("enter-after-trim");
            }
            finally
            {
                deferral.Complete();
            }
        }

        /// <summary>
        /// Mirror of App_EnteredBackground for the other direction - item 10 (see CHANGELOG.md's Phase 6.5 entry):
        /// reload the index from disk, re-probe local volumes, refresh whatever's actually
        /// stale (MusicLibrary.OnLeavingBackgroundAsync, built in items 3/7).
        ///
        /// Deliberately NOT awaited before completing the deferral. LeavingBackground's
        /// deferral is for quick "about to resume" bookkeeping, not a multi-second network
        /// refresh against however many homelab servers are configured - RefreshStaleAsync
        /// inside OnLeavingBackgroundAsync can genuinely take that long against a slow or
        /// rebooting server, and blocking the platform's foreground transition on that would
        /// be a worse user experience than just letting the refresh land whenever it lands
        /// (stale-while-revalidate is the whole point of MusicLibrary's design - the disk
        /// reload inside OnLeavingBackgroundAsync already makes browsing instant regardless of
        /// how long the network part takes). The deferral only exists to satisfy the
        /// event's own contract, not to gate this work.
        /// </summary>
        private void App_LeavingBackground(object sender, LeavingBackgroundEventArgs e)
        {
            var deferral = e.GetDeferral();
            try
            {
                MemoryPressureManager.TraceUsage("leave-before-restore");
                AppForegroundState.Set(isForeground: true);
                LyricsService?.LeaveBackground();
                _ = RunLeavingBackgroundRefreshAsync();
            }
            finally
            {
                deferral.Complete();
            }
        }

        private async Task RunLeavingBackgroundRefreshAsync()
        {
            try
            {
                if (Library != null) await Library.OnLeavingBackgroundAsync();
            }
            catch
            {
                // MusicLibrary.OnLeavingBackgroundAsync already has its own internal failure
                // policy (a failed refresh just leaves cached data serving, that source marked
                // Offline) - this catch is only a backstop against something escaping that, so
                // a stray exception here can't take down a fire-and-forget background task
                // unobserved.
            }
        }

        // TEMPORARY Phase 1 diagnostic. The UWP crash path gives no managed stack in the
        // Windows event log (bare 0xe0434352), so failures are written to
        // LocalState\startup-crash.log instead. Keep until the shell is proven, then
        // decide whether a permanent logger is worth it for console debugging (Phase 8).
        private static void LogStartupFailure(Exception? ex, string phase)
        {
            try
            {
                var path = System.IO.Path.Combine(
                    Windows.Storage.ApplicationData.Current.LocalFolder.Path, "startup-crash.log");
                System.IO.File.AppendAllText(path, $"[{DateTime.Now:O}] {phase}\r\n{ex}\r\n\r\n");
            }
            catch
            {
                // Diagnostics must never mask the original failure.
            }
        }

        /// <summary>
        /// Invoked when the application is launched normally by the end user.  Other entry points
        /// will be used such as when the application is launched to open a specific file.
        /// </summary>
        /// <param name="e">Details about the launch request and process.</param>
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            try
            {
                OnLaunchedCore(e);
            }
            catch (Exception ex)
            {
                LogStartupFailure(ex, "OnLaunched");
                throw;
            }
        }

        private void OnLaunchedCore(LaunchActivatedEventArgs e)
        {
            MemoryPressureManager.TraceUsage($"launch previous={e.PreviousExecutionState}");
            // Window.Current exists by this point (unlike during field initializers above) -
            // this is the earliest correct place for EnsureLibrary(), and it must run before
            // the Navigate() call below so no page ever sees a null
            // Library.
            EnsureLibrary();

            Frame? rootFrame = Window.Current.Content as Frame;

            // Do not repeat app initialization when the Window already has content,
            // just ensure that the window is active
            if (rootFrame == null)
            {
                // Create a Frame to act as the navigation context and navigate to the first page
                rootFrame = new Frame();

                rootFrame.NavigationFailed += OnNavigationFailed;

                if (e.PreviousExecutionState == ApplicationExecutionState.Terminated)
                {
                    //TODO: Load state from previously suspended application
                }

                // Place the frame in the current Window
                Window.Current.Content = rootFrame;
            }

            EnsureNavigationHandlers();
            EnsureProcessInitialization();

            if (e.PrelaunchActivated == false)
            {
                if (rootFrame.Content == null)
                {
                    // When the navigation stack isn't restored navigate to the first page,
                    // configuring the new page by passing required information as a navigation
                    // parameter
                    // Phase G - launch lands on HOME, not the album grid. Home is also the
                    // back-stack root, which is what makes TopNavControl's pop-don't-push rule
                    // bounded (§02) and what makes B on Home correctly do nothing.
                    //
                    // ⚠ Constraint Phase H inherits (§02): onboarding must finish with
                    // Navigate(typeof(HomePage)) AND clear rootFrame.BackStack. Without the
                    // clear, B on Home walks a brand-new user back into the welcome flow.
                    rootFrame.Navigate(typeof(HomePage), e.Arguments);
                }

                // Handle restoration that completed before this visible launch.
                // The event handles restoration that completes after it.
                TryShowOnboarding();

                // Ensure the current window is active
                Window.Current.Activate();
            }
        }

        // Activation is not process initialization. These callbacks and service
        // loads are owned by App, not by each invocation of OnLaunched.
        private void EnsureNavigationHandlers()
        {
            if (_navigationHandlersInstalled) return;
            _navigationHandlersInstalled = true;
            var navigation = Windows.UI.Core.SystemNavigationManager.GetForCurrentView();
            navigation.AppViewBackButtonVisibility = Windows.UI.Core.AppViewBackButtonVisibility.Collapsed;
            navigation.BackRequested += OnRootBackRequested;
            Window.Current.CoreWindow.KeyDown += OnRootKeyDown;
            SourcesRestoredChanged += OnSourcesRestoredForOnboarding;
        }

        private void OnRootBackRequested(object sender, Windows.UI.Core.BackRequestedEventArgs args)
        {
            if (Window.Current.Content is Frame rootFrame)
                args.Handled = HandleBack(rootFrame);
        }

        private void OnRootKeyDown(Windows.UI.Core.CoreWindow sender, Windows.UI.Core.KeyEventArgs keyArgs)
        {
            var coreWindow = sender;
            bool control = (coreWindow.GetKeyState(Windows.System.VirtualKey.Control) &
                Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
            bool shift = (coreWindow.GetKeyState(Windows.System.VirtualKey.Shift) &
                Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
            bool glyphShortcut = control && shift &&
                (keyArgs.VirtualKey == Windows.System.VirtualKey.K ||
                 keyArgs.VirtualKey == Windows.System.VirtualKey.X);
            if (glyphShortcut)
            {
                if (IsTextFieldFocused() || ModalOverlayState.IsAnyOpen) return;
                var mode = keyArgs.VirtualKey == Windows.System.VirtualKey.K
                    ? InputGlyphMode.Keyboard
                    : InputGlyphMode.Xbox;
                InputGlyphSettings.Mode = mode;
                ShowInputGlyphModeConfirmation(mode);
                keyArgs.Handled = true;
                return;
            }

            bool isEscape = keyArgs.VirtualKey == Windows.System.VirtualKey.Escape;
            if (!isEscape && keyArgs.VirtualKey != Windows.System.VirtualKey.B) return;

            // The literal "B" is a letter, so it stands down entirely for a text field -
            // typing "b" into Search used to navigate away mid-word (a real shipped bug).
            // ESCAPE does not stand down here anymore: it has to reach the back chain so
            // it can cancel the very prompt that has focus. HandleBack declining is what
            // keeps it from also leaving the page.
            if (!isEscape && IsTextFieldFocused()) return;

            if (Window.Current.Content is Frame rootFrame)
                keyArgs.Handled = HandleBack(rootFrame, allowFramePop: !IsTextFieldFocused());
        }

        private void EnsureProcessInitialization()
        {
            // OnLaunched runs on the UI thread; set the guard before any async
            // operation can synchronously publish a notification or re-enter.
            if (_initializationStarted) return;
            _initializationStarted = true;
            // Item 11 (see CHANGELOG.md's Phase 6.5 entry): "silent reconnect on launch." Deliberately
            // NOT awaited - SourceReconnect.TryReconnectAllAsync makes real network calls
            // (one ConnectAsync per configured server), and launch must not block on that any
            // more than App_LeavingBackground's refresh does (same reasoning, see that
            // method). The first page renders and EnsureLoadedAsync's own disk-only load already
            // makes browsing instant regardless of how long real reconnects take.
            _ = SilentReconnectAsync();

            // Phase D - the personal library (playlists/Likes) is a small local file, so
            // unlike SilentReconnectAsync above this genuinely is fast; it's still not
            // awaited, for the same reason nothing else on this path is (launch must not
            // block on I/O) and because every consumer already handles the not-yet-loaded
            // state - PersonalLibraryService's collections simply start empty and fill.
            _ = LoadPersonalLibraryAsync();

            // Same treatment, same reasoning: a tiny local file, not awaited, and every consumer
            // already handles the not-yet-loaded state - EqSettingsService starts on the bypassed
            // default and publishes again once the real document lands. A track that opens in the
            // gap is unfiltered for a moment, which is the correct failure direction.
            _ = EqSettings.LoadAsync();
        }

        /// <summary>
        /// Invoked when Navigation to a certain page fails
        /// </summary>
        /// <param name="sender">The Frame which failed navigation</param>
        /// <param name="e">Details about the navigation failure</param>
        void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        /// <summary>
        /// Invoked when application execution is being suspended.  Application state is saved
        /// without knowing whether the application will be terminated or resumed with the contents
        /// of memory still intact.
        /// </summary>
        /// <param name="sender">The source of the suspend request.</param>
        /// <param name="e">Details about the suspend request.</param>
        private void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            //TODO: Save application state and stop any background activity
            _ = FlushOnSuspendAsync(deferral);
        }

        /// <summary>
        /// EqSettingsService coalesces its writes over a 500 ms quiet period (see its own header on
        /// why - a held D-pad on a band slider). A suspend landing inside that window would drop the
        /// last edit, so flush before completing the deferral. Everything here must be
        /// best-effort and must complete the deferral on every path, including failure: an
        /// uncompleted deferral is a suspend timeout, which the OS resolves by killing the app.
        /// </summary>
        private async Task FlushOnSuspendAsync(Windows.ApplicationModel.SuspendingDeferral deferral)
        {
            try
            {
                await EqSettings.FlushPendingSaveAsync();
            }
            catch
            {
                // Already logged with a code inside the service; nothing further to do here.
            }
            finally
            {
                deferral.Complete();
            }
        }
    }
}
