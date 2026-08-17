namespace Lanternfish.Core
{
    /// <summary>
    /// A page that wants first refusal on "back" before the Frame pops.
    ///
    /// ⚠ WHY THIS EXISTS, and why the obvious alternative does not work. Every page used to
    /// consume B for its own overlays inside its <c>KeyDown</c> handler, setting
    /// <c>e.Handled = true</c>. On real hardware that does NOT stop the back navigation: the
    /// shell raises <c>BackRequested</c> from the B button on its own, and a handled
    /// <b>KeyDown</b> does not mark the corresponding <b>KeyUp</b> handled. So the press did
    /// both things - Noah, 2026-08-08, first console session: "when queue is open... you hit b
    /// [and it] backs all the way out of now playing" - the queue closed AND the page popped.
    /// Core/ModalOverlayState.cs asserted the opposite ("Gamepad B is unaffected") and was
    /// simply wrong; it was written and tested on a PC keyboard, where B takes a different path.
    /// That assertion is exactly the kind CLAUDE.md's "distrust a comment that asserts a rule
    /// doesn't apply here" rule is about.
    ///
    /// The fix is to stop racing the platform: pages no longer handle B in KeyDown at all.
    /// There is ONE back chain, in App.xaml.cs, which asks the current page first and pops the
    /// Frame only if the page declines. That is correct under either mechanism - if a handled
    /// KeyDown ever did suppress BackRequested, this path simply never runs and B still does the
    /// right thing - which matters because the mechanism cannot be verified from the dev box.
    ///
    /// Implementations must be ordered by what is visually on top: a prompt over a menu over a
    /// panel over the page itself. Return false to mean "nothing of mine consumed this, go back".
    /// </summary>
    public interface IBackHandler
    {
        /// <summary>True if this page consumed the back press; false to let the Frame pop.</summary>
        bool HandleBack();
    }
}
