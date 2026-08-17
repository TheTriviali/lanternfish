using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Lanternfish.Controls
{
    /// <summary>
    /// See this control's own XAML header - Phase I's feature card, its geometry, and why the two
    /// states share one layout.
    ///
    /// This control renders and raises; it does not play. The host page owns what Play, Shuffle
    /// and the reroll actually do, for the same reason ShelfControl reports a tile rather than
    /// opening it: the queue, the recents recorder and the error line all live on the page.
    ///
    /// No view-model subscription and nothing to dispose - everything the card shows is a plain
    /// {Binding} against FeatureCardViewModel, including the monogram fallback (through the same
    /// AlbumMonogramConverter every tile template uses).
    /// </summary>
    public sealed partial class FeatureCardControl : UserControl
    {
        /// <summary>A - start the featured album, or resume a live queue. The view-model decides which, and says so on the button.</summary>
        public event EventHandler? PlayRequested;

        /// <summary>Start the featured album shuffled.</summary>
        public event EventHandler? ShuffleRequested;

        /// <summary>"Try something new" / "Something else" - swap to, or reroll, the discover state.</summary>
        public event EventHandler? DiscoverRequested;

        /// <summary>"Where you left off" - back out of the discover state. See the XAML header for why this exists at all; the approved mockup has no way back.</summary>
        public event EventHandler? ReturnToResumeRequested;

        public FeatureCardControl()
        {
            this.InitializeComponent();
        }

        /// <summary>The primary button, so the page can make it Home's first focus - decision 1's whole point.</summary>
        public Control PrimaryAction => PrimaryButton;

        /// <summary>
        /// Points D-pad-down out of the whole action row at one element (the first visible shelf),
        /// or restores geometry when passed null.
        /// </summary>
        /// <remarks>
        /// ⚠ This XAML used to CLAIM this was already wired - "XYFocusDown out of the row is wired
        /// by HomePage to the first shelf" - and it was not. HomePage set no XYFocusDown anywhere;
        /// the only one in the app was on PlaylistPage. The comment described an intention that
        /// was never implemented, and Home's entire vertical chain ran on bare geometry as a
        /// result. Exactly the failure mode CLAUDE.md's "distrust a comment that asserts a rule is
        /// handled elsewhere" rule exists for - the claim was checked against the other file only
        /// on 2026-08-09, after Noah hit it on hardware.
        /// </remarks>
        public void SetActionsDownTarget(DependencyObject? target)
        {
            PrimaryButton.XYFocusDown = target;
            ShuffleButton.XYFocusDown = target;
            SomethingElseButton.XYFocusDown = target;
        }

        private void PrimaryButton_Click(object sender, RoutedEventArgs e) => PlayRequested?.Invoke(this, EventArgs.Empty);

        private void ShuffleButton_Click(object sender, RoutedEventArgs e) => ShuffleRequested?.Invoke(this, EventArgs.Empty);

        private void DiscoverButton_Click(object sender, RoutedEventArgs e) => DiscoverRequested?.Invoke(this, EventArgs.Empty);

        private void ReturnToResumeButton_Click(object sender, RoutedEventArgs e) => ReturnToResumeRequested?.Invoke(this, EventArgs.Empty);
    }
}
