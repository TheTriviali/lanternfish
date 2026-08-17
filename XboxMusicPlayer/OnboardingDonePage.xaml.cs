using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Media;
using Lanternfish.Core;
using Lanternfish.Core.Library;

namespace Lanternfish
{
    /// <summary>
    /// What OnboardingDonePage needs to say "Added Jellyfin (nas.local)." - the kind and
    /// display name of the source the wizard just finished connecting. Built by
    /// App.FinishWizard from exactly the same two values ConnectSourcePage/QuickConnectPage/
    /// AddSourcePage already had in hand at their own success path (uri.Host, ctx.DisplayName,
    /// or the LocalFileSource's DisplayName) - nothing new is threaded in from the sources.
    /// </summary>
    public sealed class OnboardingDoneContext
    {
        public SourceKind Kind { get; }
        public string DisplayName { get; }

        /// <summary>
        /// Added 2026-08-15 so this screen can offer to rename what was just added - Noah:
        /// "every time a source is added should be made easy to name". Every wizard exit
        /// already had the id in hand at the point it called App.FinishWizard; nothing new is
        /// threaded through the sources for it.
        /// </summary>
        public string SourceId { get; }

        public OnboardingDoneContext(SourceKind kind, string displayName, string sourceId)
        {
            Kind = kind;
            DisplayName = displayName;
            SourceId = sourceId;
        }
    }

    /// <summary>
    /// One row of a two-card onboarding list - shared by this page and OnboardingPage, which
    /// have the same shape: one card that enters the add-source wizard ("Add a source" /
    /// "Add another source") and one that leaves onboarding ("Skip for now" / "Done"). Same
    /// reasoning as AddSourcePage's SourceKindOption: a bound ItemsSource keeps e.ClickedItem
    /// unambiguous (CLAUDE.md's "e.ClickedItem is not reliably the ListViewItem for
    /// XAML-declared items" trap, which cost two consecutive shipped bugs on BrowsePage).
    ///
    /// <c>EntersWizard</c> is named for what the card DOES, not for its visual weight - those
    /// are deliberately different questions here. On Welcome the wizard card is also the
    /// emphasized one; on "All set" the emphasized card is arguably Done. So emphasis is
    /// carried separately by <c>BadgeBrush</c>, chosen per page at the construction site,
    /// rather than derived from the behaviour flag.
    /// </summary>
    /// <summary>What an onboarding card does when it is picked. Added when "All set" grew a third card (rename); the two-card pages still construct with the bool overload.</summary>
    public enum OnboardingCardAction
    {
        EnterWizard,
        Exit,
        RenameSource,
    }

    public sealed class OnboardingCardOption
    {
        public string Badge { get; }
        public string Title { get; }
        public string Description { get; }
        public OnboardingCardAction Action { get; }

        public bool EntersWizard => Action == OnboardingCardAction.EnterWizard;

        /// <summary>
        /// The badge glyph's colour. A Brush on a display-only option object rather than an
        /// ItemContainerStyle Setter, because UWP's Setter.Value does not accept a {Binding}
        /// (CLAUDE.md) - so per-item visual state has to come through the DataTemplate's own
        /// bindings, which is exactly what this is. Resolved via
        /// Application.Current.Resources at the call site, never the bare Resources indexer -
        /// see CLAUDE.md's note on the crash that caused.
        /// </summary>
        public Brush BadgeBrush { get; }

        public OnboardingCardOption(string badge, string title, string description, bool entersWizard, Brush badgeBrush)
            : this(badge, title, description,
                   entersWizard ? OnboardingCardAction.EnterWizard : OnboardingCardAction.Exit,
                   badgeBrush)
        {
        }

        public OnboardingCardOption(string badge, string title, string description, OnboardingCardAction action, Brush badgeBrush)
        {
            Badge = badge;
            Title = title;
            Description = description;
            Action = action;
            BadgeBrush = badgeBrush;
        }

        /// <summary>App-scope brush lookup for the two call sites, so neither re-derives the indexer rule.</summary>
        public static Brush Brush(string resourceKey) => (Brush)Application.Current.Resources[resourceKey];
    }

    /// <summary>
    /// Phase H (design/ui-plan-onboarding-h.md §2, screen [2]) - "All set", reached only by a
    /// SUCCESSFUL connect from inside onboarding (App.FinishWizard's branch). This is the
    /// one-time "want to add more sources now?" the product ask calls for; it never appears
    /// outside onboarding - reaching AddSourcePage from Settings still pops straight back to
    /// Settings, unchanged.
    /// </summary>
    public sealed partial class OnboardingDonePage : Page, IBackHandler
    {
        private OnboardingDoneContext? _ctx;
        private string _currentName = string.Empty;

        public OnboardingDonePage()
        {
            this.InitializeComponent();
            // §6.4 - land on the first card. OnNavigatedTo (which sets ItemsSource) always runs
            // before Loaded, so the items exist by the time this fires. Deferred a tick for the
            // realized-container reason FocusHelpers documents; see OnboardingPage's twin.
            this.Loaded += (_, __) => FocusFirstCard();
        }

        private void FocusFirstCard()
        {
            _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (CardListView.ContainerFromIndex(0) is Control container && container.Focus(FocusState.Programmatic)) return;
                CardListView.Focus(FocusState.Programmatic);
            });
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is OnboardingDoneContext ctx)
            {
                _ctx = ctx;
                _currentName = ctx.DisplayName;
                SubtitleText.Text = FormatAddedMessage(ctx.Kind, ctx.DisplayName);
            }

            // Neither card is the lesser choice here, unlike Welcome's Skip - a user who is
            // finished is as "correct" as one adding a second server. So Done gets full ink
            // rather than the dim treatment Skip carries.
            var cards = new List<OnboardingCardOption>
            {
                new("+", "Add another source", "Connect a second server or a USB drive",
                    OnboardingCardAction.EnterWizard, OnboardingCardOption.Brush("TvAccentBrush")),
                new("✓", "Done", "Go to Home. You can add more any time in Settings.",
                    OnboardingCardAction.Exit, OnboardingCardOption.Brush("TvInkBrush")),
            };

            // Naming offered here, not in a step of its own: this screen already exists, is
            // already the one every in-onboarding add lands on, and a name is only worth
            // choosing once you can see what the automatic one turned out to be. Sits between
            // the two existing cards so it is the first thing below what was just added.
            if (_ctx != null)
            {
                cards.Insert(1, new OnboardingCardOption(
                    "✎", "Name this source",
                    "Currently “" + _currentName + "”. Rename it to something shorter.",
                    OnboardingCardAction.RenameSource,
                    OnboardingCardOption.Brush("TvInkMutedBrush")));
            }

            CardListView.ItemsSource = cards;
        }

        /// <summary>
        /// §2's example is "Added Jellyfin (nas.local)." - Kind plus the host/display name in
        /// parens. Local doesn't fit that shape (there's no host, and LocalFileSource's own
        /// DisplayName - "USB / Local Files" by default - already says what was added), so it
        /// gets its own, simpler form rather than reading "Added Local (USB / Local Files)."
        /// </summary>
        private static string FormatAddedMessage(SourceKind kind, string displayName)
            => kind == SourceKind.Local ? $"Added {displayName}." : $"Added {kind} ({displayName}).";

        private void CardListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not OnboardingCardOption option) return;

            switch (option.Action)
            {
                case OnboardingCardAction.EnterWizard:
                    // Back to [3] Add a source (§2's flow diagram) - still inside onboarding,
                    // App.IsOnboarding untouched, so a second successful connect lands back here.
                    Frame.Navigate(typeof(AddSourcePage));
                    return;

                case OnboardingCardAction.RenameSource:
                    if (_ctx == null) return;
                    NamePrompt.Show("Name this source", _currentName, ApplyRename);
                    return;

                default:
                    ((App)Application.Current).ExitOnboarding(Frame);
                    return;
            }
        }

        private async void ApplyRename(string name)
        {
            var ctx = _ctx;
            if (ctx == null) return;
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0) return;

            _currentName = name;
            SubtitleText.Text = FormatAddedMessage(ctx.Kind, name);
            RefreshRenameCard();

            // Live first, then persisted - the same two halves Settings' rename does, for the
            // same reason: SourceStatus is what every screen binds, SourceConfig is what the
            // next launch rebuilds the source from.
            ((App)Application.Current).Library?.SetSourceDisplayName(ctx.SourceId, name);
            try
            {
                await SourceReconnect.RenameSourceConfigAsync(ctx.SourceId, name);
            }
            catch
            {
                // A failed registry write leaves the session-live name in place; the source is
                // added and working either way, and this screen has no error surface.
            }
        }

        private void RefreshRenameCard()
        {
            if (CardListView.ItemsSource is not List<OnboardingCardOption> cards) return;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].Action != OnboardingCardAction.RenameSource) continue;
                cards[i] = new OnboardingCardOption(
                    "✎", "Name this source",
                    "Currently “" + _currentName + "”. Rename it to something shorter.",
                    OnboardingCardAction.RenameSource,
                    OnboardingCardOption.Brush("TvInkMutedBrush"));
                // A plain List is not observable, so the list is re-set to repaint. This is a
                // three-item, user-initiated rebuild on a screen with one focusable list, and
                // focus is restored explicitly below - the reconcile-in-place rule is about
                // BACKGROUND-driven rebuilds destroying gamepad focus (see
                // PlaylistDetailViewModel.Rebuild for the same exemption, same reasoning).
                CardListView.ItemsSource = null;
                CardListView.ItemsSource = cards;
                FocusFirstCard();
                return;
            }
        }

        /// <summary>
        /// §6.1 - "the source is already added, and there is no coherent back from it." Same
        /// consume-and-do-nothing shape as OnboardingPage.HandleBack, routed through
        /// App.HandleBack via IBackHandler - see Core/IBackHandler.cs.
        /// </summary>
        public bool HandleBack()
        {
            // The name prompt is the one thing here B has a coherent meaning for: cancel it.
            if (NamePrompt.IsOpen) { NamePrompt.HandleBack(); return true; }
            return true;
        }
    }
}
