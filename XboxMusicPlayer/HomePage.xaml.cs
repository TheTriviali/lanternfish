using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Lanternfish.Controls;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Personal;
using Lanternfish.Player.Logic.Player;
using Lanternfish.ViewModels;

namespace Lanternfish
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html) - Home. See this page's own XAML header for layout and
    /// for why NavigationCacheMode stays Disabled.
    ///
    /// Controller map (§09), REVISED 2026-08-15 (Noah's discoverability pass): A opens the item
    /// (free via IsItemClickEnabled), B does nothing because Home is the back-stack root (already
    /// guarded on CanGoBack), View is the Player, LB goes to Browse and RB to Search (changed
    /// 2026-08-09 - they used to step between shelves; see the LB/RB cases in OnKeyDown for why
    /// that was the weaker use of the app's only free shoulder pair), and Menu opens the focused
    /// item's actions plus a <c>Shelf ▸</c> section.
    ///
    /// X/Y/RT are Player-style jump-or-activate shortcuts onto the dock (ApplyShortcut, same
    /// decider Player uses) - RT the Play/Pause button, X the Now Playing identity block, Y the
    /// Visualizer preview - and LT is a straight one-hit jump to Settings, the one gamepad button
    /// Settings never had before. X and Y gave up their old Home-only meanings ("Play now" on a
    /// focused tile, and Search) to make room: Search is still one press away via RB or the
    /// Search tab, "Play now" still lives in a focused tile's Menu actions, and Y goes back to
    /// meaning Search everywhere else in the app the moment you leave Home - this only applies
    /// here.
    /// </summary>
    public sealed partial class HomePage : Page, Core.IBackHandler
    {
        public HomeViewModel ViewModel { get; }

        // Set right before ShelfContextMenu.Show and consumed on Closed - the menu takes focus
        // away from whichever tile was focused, so closing it has to hand focus back. Same shape
        // as BrowsePage's own field, and the same caveat: the container can be recycled while the
        // menu is open, so Focus()'s return value has to be checked (FocusHelpers' header).
        private Control? _menuOriginControl;
        private ShelfViewModel? _menuShelf;

        public HomePage()
        {
            this.InitializeComponent();

            var app = (App)Application.Current;
            ViewModel = new HomeViewModel(app.Library!, app.PersonalLibrary, app.PlaybackEngine);
            this.DataContext = ViewModel;

            // Phase I - the bed follows whatever the card is featuring, which is the currently
            // loaded album when there is one. Driven off the card's own PropertyChanged rather
            // than off the engine directly, so there is exactly one place that decides "what is
            // Home about right now" and the bed can't disagree with the card above it.
            ViewModel.FeatureCard.PropertyChanged += OnFeatureCardPropertyChanged;
            AmbientBed.SetAlbum(ViewModel.FeatureCard.Album);
            this.KeyDown += HomePage_KeyDown;

            this.Loaded += (_, __) => AmbientVisualizer.IsHighFrameRate = AmbientVisualizerSettings.HighFrameRate;
            this.Loaded += (_, __) => RestoreFocus();
            this.Loaded += (_, __) => FocusContentOnEntry();
            this.Loaded += (_, __) => UpdateVerticalFocusChain();

            // ⚠ The vertical ScrollViewer does NOT bring a newly focused tile into view on its
            // own (Noah, 2026-08-08: "hitting down on the dpad jumps you down to an element in
            // 'from your library' but doesn't actually scroll it so it appears that nothing is
            // highlighted, then when dpad down is pressed again it scrolls"). XYFocus finds the
            // geometrically-correct container below the fold and focuses it; the scroller only
            // catches up on the NEXT press, so the first press reads as "focus vanished". Each
            // shelf's own horizontal ListView handles its own axis, which is why this only ever
            // showed up going down the page, not across a shelf.
            this.GotFocus += HomePage_GotFocus;

            // Shelves fill in asynchronously - a crawl publishes its first page seconds after
            // this page is constructed, and the personal library loads off disk on its own
            // schedule. So "focus something" cannot be a one-shot on Loaded; it has to re-run
            // whenever a shelf's contents actually change. Same reasoning as BrowsePage hooking
            // DisplayedAlbums.CollectionChanged, one level deeper because there are N strips.
            ViewModel.Shelves.CollectionChanged += OnShelvesCollectionChanged;
            SubscribeToTileCollections();

            this.Unloaded += (_, __) =>
            {
                ViewModel.FeatureCard.PropertyChanged -= OnFeatureCardPropertyChanged;
                ViewModel.Shelves.CollectionChanged -= OnShelvesCollectionChanged;
                UnsubscribeFromTileCollections();
                // CLAUDE.md's rule, and the fix for a real 4 GB memory climb: this page is
                // rebuilt on every navigation back to it, and its view-model subscribes to two
                // app-lifetime singletons.
                ViewModel.Dispose();
            };
        }

        private PersonalLibraryService Personal => ((App)Application.Current).PersonalLibrary;
        private MusicLibrary Library => ((App)Application.Current).Library!;
        private Playback.PlaybackEngine Engine => ((App)Application.Current).PlaybackEngine;

        // --- focus memory (§09) ---

        /// <summary>
        /// Records where focus was, by IDENTITY, on the way out. §09's trap in full: restoring by
        /// (shelfIndex, itemIndex) is wrong in the single most common case there is - you play an
        /// album, come back, and that album is now FIRST on Recently played, so the remembered
        /// index points at whatever it displaced, and if nothing had been played before, the
        /// shelf did not exist at all and every index below it has shifted too.
        /// </summary>
        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);

            var container = FindAncestor<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            var shelfControl = FindAncestor<ShelfControl>(container);
            if (container == null || shelfControl?.Shelf == null) return;
            if (shelfControl.TileStrip.ItemFromContainer(container) is not ShelfTileViewModel tile) return;

            HomeFocusMemory.Remember(shelfControl.Shelf.Kind, tile.Key, shelfControl.TileStrip.IndexFromContainer(container));
        }

        private void HomePlayerDock_LyricsRequested(object sender, EventArgs e)
            => Frame.Navigate(typeof(NowPlayingPage), PlayerEntryIntent.Lyrics);

        private void HomePlayerDock_VisualizerRequested(object sender, EventArgs e)
            => Frame.Navigate(typeof(NowPlayingPage));

        private async void HomePlayerDock_LikeRequested(object sender, EventArgs e)
        {
            var entry = CurrentPersonalTrackEntry();
            if (entry == null)
            {
                ViewModel.StatusText = "Nothing playing to like.";
                return;
            }

            var (isLiked, persist) = await Personal.ToggleLikeAsync(PersonalTrackResolver.ToLikeEntry(entry.Value));
            ReportPersist(persist, isLiked ? "Liked this track." : "Removed this track from Liked Songs.");
        }

        private void HomePlayerDock_AddRequested(object sender, EventArgs e)
        {
            var entry = CurrentPersonalTrackEntry();
            if (entry == null)
            {
                ViewModel.StatusText = "Nothing playing to add.";
                return;
            }

            _menuOriginControl = HomePlayerDock.AddAction;
            ShowAddEntriesToPlaylist(entry.Value.Title, new[] { PersonalTrackResolver.ToPlaylistEntry(entry.Value) });
        }

        private PersonalTrackResolver.Entry? CurrentPersonalTrackEntry()
        {
            var track = Engine.CurrentTrack;
            if (track == null) return null;

            var candidates = Engine.CandidatesAt(Engine.CurrentIndex);
            if (candidates.Count == 0) candidates = new[] { track };

            var references = new List<TrackReference>(candidates.Count);
            foreach (var candidate in candidates)
                references.Add(new TrackReference { SourceId = candidate.SourceId, TrackId = candidate.Id });

            return new PersonalTrackResolver.Entry(references, track.Title, track.Artist, track.Album, track.Duration);
        }

        /// <summary>
        /// Puts focus back where §09 says it belongs: (shelf kind, item key), falling back to the
        /// same index within that shelf, falling back to the first item of the first visible
        /// shelf.
        ///
        /// Everything goes through a deferred focus attempt for the reason FocusHelpers
        /// documents - a synchronous Focus() before layout has realized a container returns
        /// false and silently does nothing, which is the exact bug already fixed once in this
        /// app (and which only showed up without a controller plugged in).
        /// </summary>
        private void RestoreFocus()
        {
            if (!Lanternfish.Playback.AppForegroundState.IsForeground) return;
            if (FocusHelpers.PageHasFocus(this)) return;

            ShelfViewModel? shelf = null;
            int index = -1;

            if (HomeFocusMemory.HasValue)
            {
                foreach (var candidate in ViewModel.Shelves)
                {
                    if (candidate.Kind != HomeFocusMemory.Shelf) continue;
                    shelf = candidate;
                    for (int i = 0; i < candidate.Tiles.Count; i++)
                    {
                        if (candidate.Tiles[i].Key == HomeFocusMemory.TileKey) { index = i; break; }
                    }
                    // Second fallback: the remembered tile is genuinely gone (a playlist deleted,
                    // a source disabled). Roughly the same spot in the same shelf beats jumping
                    // to the top of the page.
                    if (index < 0 && candidate.Tiles.Count > 0) index = Math.Min(HomeFocusMemory.TileIndex, candidate.Tiles.Count - 1);
                    break;
                }
            }

            if (shelf == null || index < 0 || !shelf.IsVisible)
            {
                shelf = FirstVisibleShelf();
                index = 0;
            }
            if (shelf == null || shelf.Tiles.Count == 0)
            {
                // Phase I: before falling back to onboarding chrome, try the card. On a library
                // with albums but no history there is no visible shelf at all and the card is the
                // entire page - and it is also the thing this screen exists to put under the
                // thumb.
                if (ViewModel.FeatureCard.HasContent && FeatureCard.PrimaryAction.Focus(FocusState.Programmatic)) return;

                // Nothing to focus on the page itself. If onboarding chrome is showing, that
                // button IS the page's content and has to take focus, or a first-run Home leaves
                // the controller with nothing below the nav row to move onto.
                if (ViewModel.ShowAddSourceButton && ViewModel.ShowEmptyState) AddSourceButton.Focus(FocusState.Programmatic);
                return;
            }

            FocusTile(shelf, index);
        }

        /// <summary>
        /// Brings whatever just took focus inside the shelf stack into view. Minimal scroll (no
        /// alignment ratio) so it nudges rather than recentres - a jump to centre reads as the
        /// page lurching when you are only stepping one shelf down.
        /// </summary>
        private void HomePage_GotFocus(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is not FrameworkElement element) return;
            if (!FocusHelpers.IsWithin(element, ShelfScroller)) return;
            element.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true });
        }

        /// <summary>
        /// Land on the page's content rather than on the nav row when it opens. Separate from
        /// RestoreFocus, which stands down whenever the page already "has focus" - and on entry
        /// it always does, because the nav row is the first tab stop. One-shot: a crawl raises the
        /// tile-collection path about once a second, and re-claiming focus on each of those would
        /// drag the player back down the page while they were trying to leave it.
        ///
        /// ⚠ PHASE I: "content" means THE CARD'S PRIMARY BUTTON, not the first tile. That is
        /// decision 1's entire point - pressing A on a cold launch should start music, not open
        /// an album page. The first tile is the fallback for a Home that has shelves but no card,
        /// which in practice means a library still settling.
        /// </summary>
        private bool _entryFocusDone;

        private void FocusContentOnEntry()
        {
            if (!Lanternfish.Playback.AppForegroundState.IsForeground) return;
            if (_entryFocusDone) return;

            var focused = FocusManager.GetFocusedElement() as DependencyObject;
            if (focused != null && !FocusHelpers.IsWithin(focused, TopNav)) return;

            if (ViewModel.FeatureCard.HasContent)
            {
                // Deferred for the reason FocusHelpers documents: a synchronous Focus() before
                // layout has realized the button returns false and silently does nothing. The
                // card can appear on the same tick a crawl publishes its first page.
                _entryFocusDone = true;
                _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                {
                    if (!FeatureCard.PrimaryAction.Focus(FocusState.Programmatic)) _entryFocusDone = false;
                });
                return;
            }

            var shelf = FirstVisibleShelf();
            if (shelf == null || shelf.Tiles.Count == 0) return;

            _entryFocusDone = true;
            FocusTile(shelf, 0);
        }

        /// <summary>
        /// Wires Home's vertical focus chain EXPLICITLY: nav row → the card's primary button →
        /// the first visible shelf. Re-run whenever any link in that chain appears or disappears.
        ///
        /// ⚠ Why this exists at all, since every other page gets down-navigation free from
        /// geometry: Home is the only page with a GAP under the nav row. Browse and Search put
        /// their subcategory row directly beneath the tabs at the same x, so the nearest candidate
        /// below is the obvious one. Home's status row leaves its left zone deliberately empty, so
        /// the first focusable thing below the tabs is 40+ epx down inside the feature card, and
        /// which candidate wins is then a scoring question rather than an obvious answer. Noah, on
        /// hardware 2026-08-09: "its goin wrong when hitting dpad down navving away from Home...
        /// only having that issue on the home screen." Only-on-Home is the tell, and it points at
        /// the layout gap rather than at anything Home does differently with focus.
        ///
        /// ⚠ Recomputed rather than declared in markup because a target that can be Collapsed is
        /// a silent dead end (TopNavControl's XAML header states that rule). Every link here is
        /// conditional: the card hides on an empty library, shelves collapse individually while a
        /// crawl runs, and the onboarding button only exists at zero sources. A null target
        /// restores plain geometry, which is the correct behaviour when there is genuinely
        /// nothing below.
        /// </summary>
        private void UpdateVerticalFocusChain()
        {
            var shelf = FirstVisibleShelf();
            DependencyObject? firstShelfStrip = shelf != null && shelf.Tiles.Count > 0
                ? FindShelfControl(shelf)?.TileStrip
                : null;

            DependencyObject? belowNav = null;
            if (ViewModel.FeatureCard.HasContent) belowNav = FeatureCard.PrimaryAction;
            else if (ViewModel.ShowAddSourceButton && ViewModel.ShowEmptyState) belowNav = AddSourceButton;

            // No card and no onboarding chrome means the shelves ARE the top of the content, so
            // the nav row has to reach them directly rather than falling back to geometry across
            // an even larger empty band than the one that caused this.
            belowNav ??= firstShelfStrip;

            TopNav.SetTabsDownTarget(belowNav);
            FeatureCard.SetActionsDownTarget(firstShelfStrip);
            HomePlayerDock.SetActionsUpTarget(firstShelfStrip ?? belowNav);
        }

        private ShelfViewModel? FirstVisibleShelf()
        {
            foreach (var shelf in ViewModel.Shelves)
            {
                if (shelf.IsVisible) return shelf;
            }
            return null;
        }

        /// <summary>Scrolls a shelf's strip to <paramref name="index"/> and focuses that container once it is realized - ScrollIntoView doesn't guarantee one exists on the same tick, the same caveat BrowsePage.JumpToDisplayIndex documents.</summary>
        private void FocusTile(ShelfViewModel shelf, int index)
        {
            var control = FindShelfControl(shelf);
            if (control == null || index < 0 || index >= control.TileStrip.Items.Count) return;

            control.TileStrip.ScrollIntoView(control.TileStrip.Items[index]);
            _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (control.TileStrip.ContainerFromIndex(index) is Control c && c.Focus(FocusState.Programmatic)) return;
                control.TileStrip.Focus(FocusState.Programmatic);
            });
        }

        // --- keeping the "something has focus" invariant while shelves fill in ---

        private void OnShelvesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            SubscribeToTileCollections();
            RestoreFocus();
            FocusContentOnEntry();
            UpdateVerticalFocusChain(); // the first visible shelf may have just changed identity
        }

        private void OnTilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            RestoreFocus();
            FocusContentOnEntry(); // shelves are usually still empty at Loaded - see its one-shot guard
            UpdateVerticalFocusChain(); // a shelf that was empty (and collapsed) may now be the first visible one
        }

        // Idempotent: -= on an unsubscribed handler is a no-op, so re-running this after the
        // shelf list changes can't double-subscribe. Cheap enough to just re-do wholesale
        // rather than diffing - there are at most six shelves.
        private void SubscribeToTileCollections()
        {
            foreach (var shelf in ViewModel.Shelves)
            {
                ((INotifyCollectionChanged)shelf.Tiles).CollectionChanged -= OnTilesChanged;
                ((INotifyCollectionChanged)shelf.Tiles).CollectionChanged += OnTilesChanged;
            }
        }

        private void UnsubscribeFromTileCollections()
        {
            foreach (var shelf in ViewModel.Shelves)
            {
                ((INotifyCollectionChanged)shelf.Tiles).CollectionChanged -= OnTilesChanged;
            }
        }

        // --- the feature card (Phase I, decision 1) ---

        private void OnFeatureCardPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(FeatureCardViewModel.Album)) AmbientBed.SetAlbum(ViewModel.FeatureCard.Album);

            // The card appearing for the first time (a crawl's first page landing) is the moment
            // first focus becomes possible - at Loaded there was nothing to focus.
            if (e.PropertyName == nameof(FeatureCardViewModel.HasContent))
            {
                FocusContentOnEntry();
                // The card is the middle link of the nav → card → shelves chain, so its arrival or
                // departure re-points BOTH ends. See UpdateVerticalFocusChain.
                UpdateVerticalFocusChain();
            }
        }

        /// <summary>
        /// A on the card. Resumes a live queue where there is one, and otherwise starts the
        /// featured album from its first track - the view-model already decided which, and the
        /// button says so, so this only has to honour it (see FeatureCardViewModel's header for
        /// why "Resume" over a cold start would be a promise the app can't keep).
        /// </summary>
        private void FeatureCard_PlayRequested(object sender, EventArgs e)
        {
            var card = ViewModel.FeatureCard;
            if (card.ResumesLiveQueue)
            {
                Engine.Play();
                return;
            }
            if (card.Album != null)
            {
                ViewModel.StatusText = null;
                Engine.Shuffle = false;
                _ = PlayAlbumAsync(card.Album);
            }
        }

        private void FeatureCard_ShuffleRequested(object sender, EventArgs e)
        {
            var album = ViewModel.FeatureCard.Album;
            if (album == null) return;

            ViewModel.StatusText = null;
            // Set BEFORE the queue is built so the very first track honours it - MediaPlaybackList
            // picks its traversal start when items are added, the same note PlayPlaylistAsync
            // below carries.
            Engine.Shuffle = true;
            _ = PlayAlbumAsync(album);
        }

        /// <summary>
        /// "Try something new" / "Something else". Re-focuses the primary button afterwards: the
        /// card's contents change under the player, and on the resume -> discover transition the
        /// button they pressed (top-right) disappears entirely, which would strand focus.
        /// </summary>
        private void FeatureCard_DiscoverRequested(object sender, EventArgs e)
        {
            ViewModel.FeatureCard.RequestDiscover();
            RefreshCardAndRefocus();
        }

        /// <summary>
        /// "Where you left off" - back out of the discover state. Not in the approved mockup; see
        /// FeatureCardViewModel.ReturnToResume for why it had to exist.
        /// </summary>
        private void FeatureCard_ReturnToResumeRequested(object sender, EventArgs e)
        {
            ViewModel.FeatureCard.ReturnToResume();
            RefreshCardAndRefocus();
        }

        /// <summary>
        /// Rebuild now, then put focus back on the primary button.
        ///
        /// ⚠ The refocus is load-bearing, not tidiness: both state switches can REMOVE the button
        /// that was just pressed (the top-right slot swaps one button for the other, and either
        /// can be hidden), and a focused element disappearing strands gamepad focus with nothing
        /// selected. Deferred a tick so the new button exists to receive it.
        /// </summary>
        private void RefreshCardAndRefocus()
        {
            ViewModel.Refresh();
            _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal,
                () => FeatureCard.PrimaryAction.Focus(FocusState.Programmatic));
        }

        // --- controller map (§09) ---

        private void HomePage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            var key = GamepadKeyboardMap.Normalize(e.Key);

            // Overlays first, unconditionally - the same discipline every other modal-hosting
            // KeyDown handler in this app uses. The prompt is checked before the menu because it
            // can open ON TOP of it, and it swallows every other key: the field is focused and
            // the player is typing, so X/Y/Menu must not fire page accelerators mid-word.
            // B is absent from every branch below - App's back chain owns it (HandleBack at the
            // bottom of this file, and Core/IBackHandler.cs for why).
            if (NamePrompt.IsOpen) return;
            if (ShelfContextMenu.IsOpen) return;

            switch (key)
            {
                // ⚠ CHANGED 2026-08-15 (Noah): X/Y gave up "Play now" / "Search" for Player-style
                // jump-or-activate shortcuts onto the dock - "we forget play now and search, they
                // become jump buttons like in Player." Search is still one press away without Y
                // (RB is already the Search tab, below), and "Play now" on a focused tile is still
                // reachable through Menu's per-tile actions (AddItemActions) - both were judged a
                // fair trade for the dock finally having direct shortcuts of its own, the same
                // discoverability ask that started this session (HomePlayerDockControl's chevrons).
                // 2026-08-16 render feedback (Noah, then a correction the same session: "I meant
                // the big play button on the bottom of the screen of Home not the play button in
                // our widget"). "RT's actions on Player's Play button" IS this - jump-or-activate
                // onto HomePlayerDock's own Play/Pause toggle via the same ApplyShortcut/
                // ShortcutActivationDecider mechanism Player's RT uses on its own PlayButton (see
                // NowPlayingPage.xaml.cs). This case briefly grew a second branch targeting the
                // hero card's own Play button instead - reverted; the glyph moved to
                // Controls/HomePlayerDockControl.xaml, the button this was always about.
                case VirtualKey.GamepadRightTrigger:
                    ApplyShortcut(!e.KeyStatus.WasKeyDown, HomePlayerDock.PlayShortcutTarget, HomePlayerDock.ActivatePlayShortcut);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadX:
                    ApplyShortcut(!e.KeyStatus.WasKeyDown, HomePlayerDock.NowPlayingShortcutTarget, HomePlayerDock.ActivateNowPlayingShortcut);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadY:
                    ApplyShortcut(!e.KeyStatus.WasKeyDown, HomePlayerDock.VisualizerShortcutTarget, HomePlayerDock.ActivateVisualizerShortcut);
                    e.Handled = true;
                    break;

                // Settings had no gamepad shortcut at all before this (CLAUDE.md's locked map:
                // "Settings itself lives on a focusable gear icon... not on any gamepad button").
                // LT was the one fully unclaimed button on Home, and pairs naturally with RT above.
                // A straight one-hit navigate, not a jump-or-activate pair - there's nothing on
                // Home worth a two-step "focus Settings, then open Settings."
                case VirtualKey.GamepadLeftTrigger:
                    Frame.Navigate(typeof(SettingsPage));
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadView:
                    Frame.Navigate(typeof(NowPlayingPage));
                    e.Handled = true;
                    break;

                // ⚠ CHANGED 2026-08-09 (Noah): LB/RB are the other two TABS here, not shelf
                // stepping. "LB / RB in home make Browse LB and Search RB, forget the 'shelf'
                // movement controls."
                //
                // Shelf stepping was a weak use of the only free shoulder pair in the app: the
                // shelves are a short vertical stack that D-pad Down already walks, so LB/RB
                // duplicated an axis that was never hard to travel. Reaching the other two
                // top-level tabs without going up to the nav row is worth more.
                //
                // Deliberately NOT a left/right cycle through Home | Browse | Search - each
                // shoulder is a fixed destination, so the gesture is "LB is Browse" rather than
                // "LB is whatever is one to the left of wherever I am". Routed through
                // TopNavControl so it obeys the pop-don't-push back-stack rule (see ActivateTab).
                case VirtualKey.GamepadLeftShoulder:
                    TopNav.ActivateTab(Controls.TopNavTab.Browse);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadRightShoulder:
                    TopNav.ActivateTab(Controls.TopNavTab.Search);
                    e.Handled = true;
                    break;

                case VirtualKey.GamepadMenu:
                    OpenShelfMenu();
                    e.Handled = true;
                    break;
            }
        }

        /// <summary>
        /// Home's own copy of Player's §4.3 focus-or-activate rule, same decider
        /// (<see cref="ShortcutActivationDecider"/>), same reasoning: reading live focus rather
        /// than remembering a press is what makes directional D-pad arrival on a dock target
        /// activate on the first shortcut press, and focus wandering away between two presses
        /// re-jump instead of firing a target the player has left. surfaceAcceptsShortcuts is
        /// always true here - the two overlays that would need to suppress it (NamePrompt,
        /// ShelfContextMenu) already return out of KeyDown entirely above, unlike Player which
        /// has several non-modal surfaces (Queue, transients) that still need the flag.
        /// </summary>
        private void ApplyShortcut(bool isFreshPress, Control target, Action activate)
        {
            bool ownsFocus = FocusHelpers.IsWithin(FocusManager.GetFocusedElement() as DependencyObject, target);
            switch (ShortcutActivationDecider.Decide(surfaceAcceptsShortcuts: true, isFreshPress, ownsFocus))
            {
                case ShortcutActivation.ActivateTarget:
                    activate();
                    break;
                case ShortcutActivation.FocusTarget:
                    target.Focus(FocusState.Keyboard);
                    break;
            }
        }

        // StepShelf (LB/RB = previous/next shelf) was deleted 2026-08-09 when the shoulders became
        // Browse/Search - see the LB/RB cases above. Nothing replaced it: shelves are a short
        // stack that D-pad Down already walks, and with two shelves per row D-pad Right crosses
        // between them, so no axis lost a way to travel it.

        // --- opening and playing ---

        private void Shelf_TileActivated(object sender, ShelfTileViewModel tile) => OpenTile(tile);

        /// <summary>A - open (§09). A track tile has no detail page of its own, so A plays it, exactly as A does on the Liked Songs list.</summary>
        private void OpenTile(ShelfTileViewModel tile)
        {
            switch (tile.Kind)
            {
                case ShelfTileKind.Album when tile.Album != null:
                    Frame.Navigate(typeof(AlbumPage), tile.Album);
                    break;
                case ShelfTileKind.Artist when tile.Artist != null:
                    Frame.Navigate(typeof(ArtistPage), tile.Artist);
                    break;
                case ShelfTileKind.Playlist when tile.Playlist != null:
                    Frame.Navigate(typeof(PlaylistPage), tile.Playlist.PlaylistId);
                    break;
                case ShelfTileKind.LikedSongs:
                    Frame.Navigate(typeof(BrowsePage), BrowseCategory.LikedSongs);
                    break;
                case ShelfTileKind.Track:
                    _ = PlayTileAsync(tile);
                    break;
                default:
                    // Unavailable: the container is gone, so there is nothing to open. Say so
                    // rather than no-op silently - §05's whole point is that the row stays honest.
                    ViewModel.StatusText = ErrorCodes.Annotate($"“{tile.Title}” isn't available right now — its source is off or unreachable.", ErrorCodes.TrackUnavailable);
                    break;
            }
        }

        /// <summary>X - play now (§09). Records the container in Recently played, but only after playback actually started - see RecentPlayRecorder's header.</summary>
        private async Task PlayTileAsync(ShelfTileViewModel tile)
        {
            ViewModel.StatusText = null;
            try
            {
                switch (tile.Kind)
                {
                    case ShelfTileKind.Album when tile.Album != null:
                        await PlayAlbumAsync(tile.Album);
                        break;

                    case ShelfTileKind.Artist when tile.Artist != null:
                        var (artistQueued, artistError) = await ArtistPlaybackHelper.PlayAllAsync(Library, Engine, tile.Artist.Albums);
                        if (artistQueued == 0) ViewModel.StatusText = ErrorCodes.Annotate($"Couldn't play: {artistError}", ErrorCodes.PlayQueueFailed);
                        else ReportPersist(await RecentPlayRecorder.ArtistAsync(Personal, tile.Artist));
                        break;

                    case ShelfTileKind.Playlist when tile.Playlist != null:
                        await PlayPlaylistAsync(tile.Playlist, shuffle: false);
                        break;

                    case ShelfTileKind.LikedSongs:
                        await PlayLikedSongsAsync(0);
                        break;

                    case ShelfTileKind.Track when tile.Like != null:
                        await PlayLikedSongsAsync(Personal.Likes.IndexOf(tile.Like));
                        break;

                    default:
                        ViewModel.StatusText = ErrorCodes.Annotate($"“{tile.Title}” isn't available right now — its source is off or unreachable.", ErrorCodes.TrackUnavailable);
                        break;
                }
            }
            catch (Exception ex)
            {
                ViewModel.StatusText = ErrorCodes.Annotate($"Couldn't play: {ex.Message}", ErrorCodes.PlayActionFailed);
            }
        }

        private async Task PlayAlbumAsync(Album album)
        {
            var tracks = await Library.ResolveTracksAsync(album);
            if (tracks.Count == 0)
            {
                ViewModel.StatusText = ErrorCodes.Annotate("Couldn't play: this album has no tracks.", ErrorCodes.TrackUnavailable);
                return;
            }

            var (queued, error) = await Engine.SetQueueAsync(tracks);
            if (queued == 0)
            {
                ViewModel.StatusText = ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play this album.", ErrorCodes.PlayQueueFailed);
                return;
            }
            Engine.Play();
            ReportPersist(await RecentPlayRecorder.AlbumAsync(Personal, album));
        }

        private async Task PlayPlaylistAsync(Playlist playlist, bool shuffle)
        {
            var rows = new List<PersonalTrackRowViewModel>(playlist.Entries.Count);
            for (int i = 0; i < playlist.Entries.Count; i++) rows.Add(PersonalTrackRowViewModel.ForPlaylistEntry(playlist.Entries[i], i + 1));

            // Set BEFORE the queue is built so the very first track honours it - MediaPlaybackList
            // picks its traversal start when items are added (same note BrowsePage.PlayPlaylistAsync
            // carries).
            Engine.Shuffle = shuffle;
            if (await PlayPersonalRowsAsync(rows, 0)) ReportPersist(await RecentPlayRecorder.PlaylistAsync(Personal, playlist));
        }

        private async Task PlayLikedSongsAsync(int startIndex)
        {
            if (Personal.Likes.Count == 0) return;

            var rows = new List<PersonalTrackRowViewModel>(Personal.Likes.Count);
            foreach (var like in Personal.Likes) rows.Add(PersonalTrackRowViewModel.ForLike(like));

            if (await PlayPersonalRowsAsync(rows, Math.Max(0, startIndex)))
            {
                ReportPersist(await RecentPlayRecorder.LikedSongsAsync(Personal, Personal.Likes.Count));
            }
        }

        /// <summary>Shared "play this personal-library list from index N", mirroring BrowsePage's. Returns whether playback actually started, which is what gates recording a history entry.</summary>
        private async Task<bool> PlayPersonalRowsAsync(IReadOnlyList<PersonalTrackRowViewModel> rows, int startIndex)
        {
            var entries = new List<PersonalTrackResolver.Entry>(rows.Count);
            foreach (var row in rows) entries.Add(row.ToResolverEntry());

            var queue = await PersonalTrackResolver.ToQueueAsync(Library, entries);
            if (queue.Count == 0)
            {
                ViewModel.StatusText = ErrorCodes.Annotate("Couldn't play: nothing here is available right now.", ErrorCodes.TrackUnavailable);
                return false;
            }

            var (queued, error) = await Engine.SetQueueAsync(queue, Math.Min(startIndex, queue.Count - 1));
            if (queued == 0)
            {
                ViewModel.StatusText = ErrorCodes.Annotate(error != null ? $"Couldn't play: {error}" : "Couldn't play these tracks.", ErrorCodes.PlayQueueFailed);
                return false;
            }
            Engine.Play();
            return true;
        }

        // --- Menu: item actions plus a Shelf section, one press (§04, mockup G-4) ---

        private void OpenShelfMenu()
        {
            var (shelf, tile) = FocusedTile();
            if (shelf == null) return;

            _menuShelf = shelf;
            _menuOriginControl = FindAncestor<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);

            // The focused shelf's label turns accent while the menu is open, so "Move shelf up"
            // has an unambiguous referent (mockup G-4).
            shelf.IsMenuTarget = true;

            var items = new List<ContextMenuItem>();
            if (tile != null) AddItemActions(items, tile);

            items.Add(ContextMenuItem.Section("Shelf · " + shelf.Label));
            var kind = shelf.Kind;
            items.Add(new ContextMenuItem("Move shelf up", () => _ = MoveShelfAsync(kind, -1)));
            items.Add(new ContextMenuItem("Move shelf down", () => _ = MoveShelfAsync(kind, 1)));
            items.Add(new ContextMenuItem("Hide this shelf", () => _ = HideShelfAsync(shelf)));
            // Omitted entirely when nothing is hidden, rather than shown leading to an empty
            // list - the same rule the app applies to empty shelves and to the My Music pill.
            if (ViewModel.HiddenShelfKinds.Count > 0) items.Add(new ContextMenuItem("Show hidden shelves…", ShowHiddenShelvesMenu));

            ShelfContextMenu.Show(tile?.Title ?? shelf.Label, tile?.Subtitle ?? string.Empty, items);
        }

        private void AddItemActions(List<ContextMenuItem> items, ShelfTileViewModel tile)
        {
            switch (tile.Kind)
            {
                case ShelfTileKind.Album when tile.Album != null:
                    var album = tile.Album;
                    items.Add(new ContextMenuItem("Play now", () => _ = PlayTileAsync(tile)));
                    items.Add(new ContextMenuItem("Play next", () => _ = QueueAlbumAsync(album, playNext: true)));
                    items.Add(new ContextMenuItem("Add to queue", () => _ = QueueAlbumAsync(album, playNext: false)));
                    // No "Like" on an album, deliberately - a like is per-TRACK, so an
                    // album-level like would silently create one per track. Same call BrowsePage
                    // makes, for the same reason.
                    items.Add(new ContextMenuItem("Add to playlist…", () => _ = ShowAddAlbumToPlaylistAsync(album)));
                    break;

                case ShelfTileKind.Artist when tile.Artist != null:
                    // No artist-scoped actions beyond playing exist anywhere in the app yet - an
                    // "artist" isn't a queueable thing the way an album, a track or a playlist is.
                    items.Add(new ContextMenuItem("Play now", () => _ = PlayTileAsync(tile)));
                    break;

                case ShelfTileKind.Playlist when tile.Playlist != null:
                    var playlist = tile.Playlist;
                    items.Add(new ContextMenuItem("Play", () => _ = PlayPlaylistAsync(playlist, shuffle: false)));
                    items.Add(new ContextMenuItem("Shuffle", () => _ = PlayPlaylistAsync(playlist, shuffle: true)));
                    break;

                case ShelfTileKind.LikedSongs:
                    items.Add(new ContextMenuItem("Play", () => _ = PlayLikedSongsAsync(0)));
                    break;

                case ShelfTileKind.Track when tile.Like != null:
                    var like = tile.Like;
                    items.Add(new ContextMenuItem("Play now", () => _ = PlayTileAsync(tile)));
                    items.Add(new ContextMenuItem("Unlike", () => _ = UnlikeAsync(like)));
                    items.Add(new ContextMenuItem("Add to playlist…", () => ShowAddEntriesToPlaylist(
                        like.Title,
                        new[] { PersonalLibraryService.BuildEntry(like.Candidates, like.Title, like.Artist, like.Album, TimeSpan.Zero) })));
                    break;
            }

            // §05: "without it, history is a list the user writes to and can never edit."
            if (tile.RecentEntryId != null)
            {
                string entryId = tile.RecentEntryId;
                items.Add(new ContextMenuItem("Remove from Recently played", () => _ = RemoveRecentAsync(entryId)));
            }
        }

        private void ShowHiddenShelvesMenu()
        {
            var items = new List<ContextMenuItem>();
            foreach (var kind in ViewModel.HiddenShelfKinds)
            {
                var captured = kind;
                items.Add(new ContextMenuItem(ShelfViewModel.LabelFor(captured), () => _ = ShowShelfAsync(captured)));
            }
            // A second pass of the SAME control rather than a nested flyout - the shape
            // "Add to playlist…" already established, which inherits the scrim, focus handling
            // and A/B footer for free.
            ShelfContextMenu.Show("Show hidden shelves", string.Empty, items);
        }

        private async Task MoveShelfAsync(ShelfKind kind, int delta)
        {
            ReportPersist(await Personal.MoveShelfAsync(kind, delta));
            RefocusShelf(kind);
        }

        private async Task HideShelfAsync(ShelfViewModel shelf)
        {
            // Filler promotion (and the IsFiller/SuppressFiller branch this used to need, since a
            // filler shelf's own preference was already Enabled=false and persisting that same
            // value again would have been a no-op) was retired 2026-08-16 - see
            // HomeViewModel.Rebuild's own note. Every visible shelf is genuinely on now, so "Hide
            // this shelf" always has a real preference to flip.
            ReportPersist(await Personal.SetShelfEnabledAsync(shelf.Kind, false));
            // The shelf that was focused no longer exists, so there is nothing to refocus TO -
            // fall back to the top of the page rather than leaving focus stranded on a removed
            // container, which is how a page ends up with zero focus and an inert controller.
            HomeFocusMemory.Clear();
            RestoreFocus();
        }

        private async Task ShowShelfAsync(ShelfKind kind)
        {
            ReportPersist(await Personal.SetShelfEnabledAsync(kind, true));
            RefocusShelf(kind);
        }

        /// <summary>
        /// Puts focus on the shelf the layout edit acted upon, at its first tile. A wholesale
        /// re-focus is right here for the reason CLAUDE.md gives about reconcile-in-place: this
        /// rebuild is the direct result of a user edit on this same screen, not a background
        /// publish, and the user's attention is on the shelf they just moved.
        /// </summary>
        private void RefocusShelf(ShelfKind kind)
        {
            HomeFocusMemory.Clear();
            foreach (var shelf in ViewModel.Shelves)
            {
                if (shelf.Kind != kind) continue;
                // Deferred: the outer ItemsControl has just been reordered, so the moved shelf's
                // container is not laid out on this tick.
                var target = shelf;
                _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => FocusTile(target, 0));
                return;
            }
        }

        private async Task RemoveRecentAsync(string entryId)
        {
            HomeFocusMemory.Clear(); // the tile being removed is the one focus was on
            ReportPersist(await Personal.RemoveRecentAsync(entryId));
            RestoreFocus();
        }

        private async Task UnlikeAsync(LikeEntry like)
        {
            var (_, result) = await Personal.ToggleLikeAsync(like);
            ReportPersist(result);
        }

        private async Task QueueAlbumAsync(Album album, bool playNext)
        {
            ViewModel.StatusText = null;
            try
            {
                var tracks = await Library.ResolveTracksAsync(album);
                if (tracks.Count == 0)
                {
                    ViewModel.StatusText = ErrorCodes.Annotate("Couldn't queue: this album has no tracks.", ErrorCodes.TrackUnavailable);
                    return;
                }

                var (queued, error) = playNext
                    ? await Engine.InsertNextAsync(tracks)
                    : await Engine.AppendAsync(tracks);
                if (queued == 0) ViewModel.StatusText = ErrorCodes.Annotate(error != null ? $"Couldn't queue: {error}" : "Couldn't queue this album.", ErrorCodes.QueueRequestFailed);

                // Deliberately NOT recorded in Recently played: §05 excludes "Play next" and
                // "Add to queue" because they are queue edits, not statements of intent.
            }
            catch (Exception ex)
            {
                ViewModel.StatusText = ErrorCodes.Annotate($"Couldn't queue: {ex.Message}", ErrorCodes.QueueActionFailed);
            }
        }

        // --- add to playlist (same two-pass shape BrowsePage uses) ---

        private async Task ShowAddAlbumToPlaylistAsync(Album album)
        {
            ViewModel.StatusText = null;
            try
            {
                var tracks = await Library.ResolveTracksAsync(album);
                if (tracks.Count == 0)
                {
                    ViewModel.StatusText = ErrorCodes.Annotate("Couldn't add: this album has no tracks.", ErrorCodes.TrackUnavailable);
                    return;
                }

                var entries = new List<PlaylistEntry>(tracks.Count);
                foreach (var track in tracks) entries.Add(PersonalTrackResolver.ToPlaylistEntry(track));
                ShowAddEntriesToPlaylist(album.Title, entries);
            }
            catch (Exception ex)
            {
                ViewModel.StatusText = ErrorCodes.Annotate($"Couldn't add: {ex.Message}", ErrorCodes.TrackListLoadFailed);
            }
        }

        private void ShowAddEntriesToPlaylist(string subject, IReadOnlyList<PlaylistEntry> entries)
        {
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("New playlist…", () => NamePrompt.Show("New playlist", string.Empty, name => _ = CreatePlaylistAsync(name, entries))),
            };
            foreach (var playlist in Personal.Playlists)
            {
                string id = playlist.PlaylistId;
                string name = playlist.Name;
                items.Add(new ContextMenuItem(name, () => _ = AddEntriesAsync(id, name, entries)));
            }
            ShelfContextMenu.Show("Add to playlist", subject, items);
        }

        private async Task CreatePlaylistAsync(string name, IReadOnlyList<PlaylistEntry> entries)
        {
            var (playlist, result) = await Personal.CreatePlaylistAsync(name, entries);
            ReportPersist(result, playlist != null ? $"Added {entries.Count} to “{playlist.Name}”." : null);
        }

        private async Task AddEntriesAsync(string playlistId, string playlistName, IReadOnlyList<PlaylistEntry> entries)
        {
            bool duplicate = entries.Any(entry => Personal.ContainsTrack(playlistId, entry));
            var result = await Personal.AddEntriesAsync(playlistId, entries);
            ReportPersist(result, duplicate
                ? $"“{playlistName}” already had one of those tracks; added another copy."
                : $"Added {entries.Count} to “{playlistName}”.");
        }

        /// <summary>
        /// The single place a PersistResult becomes something the user can see - Phase D's exit
        /// condition, plus Phase G's error code (§06). Never discard a PersistResult; see
        /// PersonalLibraryService's header.
        /// </summary>
        private void ReportPersist(PersistResult result, string? successMessage = null)
        {
            ViewModel.StatusText = result.Succeeded
                ? successMessage
                : PersonalLibraryService.Annotate($"Couldn't save your change: {result.ErrorMessage}", result.Code);
        }

        /// <summary>Onboarding chrome in the empty state - the same destination BrowsePage's header button reaches, so a first-run player never has to be told to go to Settings.</summary>
        private void AddSourceButton_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(AddSourcePage));

        private void NamePrompt_Closed(object sender, EventArgs e) => RestoreFocus();

        private void ShelfContextMenu_Closed(object sender, EventArgs e)
        {
            if (_menuShelf != null) _menuShelf.IsMenuTarget = false;
            _menuShelf = null;

            // The origin container can be stale - recycled by the virtualizing panel while the
            // menu was open - and Focus() fails silently rather than throwing, so its return
            // value has to actually be checked (FocusHelpers' header).
            bool refocused = _menuOriginControl != null && _menuOriginControl.Focus(FocusState.Programmatic);
            _menuOriginControl = null;
            if (!refocused) RestoreFocus();
        }

        // --- visual-tree helpers ---

        /// <summary>The (shelf, tile) gamepad focus is currently on, or (null, null). The shelf can be non-null with a null tile only if focus is inside a strip but not on a container.</summary>
        private (ShelfViewModel? Shelf, ShelfTileViewModel? Tile) FocusedTile()
        {
            var focused = FocusManager.GetFocusedElement() as DependencyObject;
            var shelfControl = FindAncestor<ShelfControl>(focused);
            if (shelfControl?.Shelf == null) return (null, null);

            var container = FindAncestor<ListViewItem>(focused);
            var tile = container == null ? null : shelfControl.TileStrip.ItemFromContainer(container) as ShelfTileViewModel;
            return (shelfControl.Shelf, tile);
        }

        private ShelfControl? FindShelfControl(ShelfViewModel shelf)
        {
            // ShelfList is a non-virtualizing ItemsControl, so every shelf has a container as
            // soon as layout has run - which is why the focus paths above defer a tick rather
            // than retrying.
            var container = ShelfList.ContainerFromItem(shelf) as DependencyObject;
            return container == null ? null : FindDescendant<ShelfControl>(container);
        }

        private static T? FindAncestor<T>(DependencyObject? start) where T : DependencyObject
        {
            var current = start;
            while (current != null)
            {
                if (current is T match) return match;
                current = VisualTreeHelper.GetParent(current);
            }
            return null;
        }

        private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T match) return match;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var found = FindDescendant<T>(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>
        /// This page's slice of App's back chain. Home is the back-stack root, so returning false
        /// correctly does nothing at all - App only pops when the Frame CanGoBack.
        /// See Core/IBackHandler.cs.
        /// </summary>
        public bool HandleBack()
        {
            if (NamePrompt.IsOpen) return NamePrompt.HandleBack();
            if (ShelfContextMenu.IsOpen) { ShelfContextMenu.HandleBack(); return true; }
            return false;
        }

    }
}
