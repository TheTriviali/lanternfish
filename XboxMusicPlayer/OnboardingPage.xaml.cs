using System.Collections.Generic;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Lanternfish.Core;

namespace Lanternfish
{
    /// <summary>
    /// Phase H (design/ui-plan-onboarding-h.md §2, screen [1]) - first-run welcome. Pushed onto
    /// the frame exactly once per install by App.OnSourcesRestoredForOnboarding, on top of
    /// Home, with App.IsOnboarding already set true before this page is constructed.
    ///
    /// Inherits AddSourcePage's geometry verbatim (§2's own instruction) - the same centered
    /// 700-wide column and card list. Deliberately NOT a kind picker itself: the welcome has to
    /// say what the app is and what a "source" means before offering four proper nouns, and
    /// AddSourcePage is also reached from Settings by a user who needs none of that context.
    /// </summary>
    public sealed partial class OnboardingPage : Page, IBackHandler
    {
        public OnboardingPage()
        {
            this.InitializeComponent();
            // §6.2 - Skip is deliberately the second, plainer card, "not a peer of Add a
            // source". A dim badge is what carries that here; both cards are otherwise
            // identical, so accenting Skip's glyph too would flatten exactly the hierarchy the
            // design gate asks for.
            CardListView.ItemsSource = new List<OnboardingCardOption>
            {
                new("+", "Add a source", "USB drive, Jellyfin, Emby, or Subsonic", true, OnboardingCardOption.Brush("TvAccentBrush")),
                new("—", "Skip for now", "The app stays empty until you add one", false, OnboardingCardOption.Brush("TvInkDimBrush")),
            };

            // §6.4 - land on the first card. Deferred one dispatcher tick for the reason
            // FocusHelpers documents: a synchronous Focus() before layout has realized the
            // container returns false and silently does nothing, and this page has no other
            // focusable element to fall back to, so a miss would leave the controller inert on
            // the very first screen a new user ever sees.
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

        private void CardListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not OnboardingCardOption option) return;

            if (option.EntersWizard)
            {
                Frame.Navigate(typeof(AddSourcePage));
                return;
            }

            // "Skip for now" (§6.2) - permanent for this install: OnboardingPolicy.HasRun was
            // already set the moment this page was triggered
            // (App.OnSourcesRestoredForOnboarding), so declining here just means the flow does
            // not re-offer on the next launch. Kept anyway as the escape hatch for a user who
            // wants to look around before typing a server address - a first-run flow with no
            // exit at all is a worse failure than the one press it costs.
            var app = (App)Application.Current;
            app.ExitOnboarding(Frame);
        }

        /// <summary>
        /// §6.1 - Welcome consumes B and does nothing. There is nothing behind this page but an
        /// empty Home, and letting B expose that is the exact state Phase H exists to prevent.
        /// Routed through App.HandleBack via IBackHandler, never KeyDown - see
        /// Core/IBackHandler.cs for why a page handling B itself doesn't actually work on
        /// hardware.
        /// </summary>
        public bool HandleBack() => true;
    }
}
