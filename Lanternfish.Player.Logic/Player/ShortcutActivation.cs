namespace Lanternfish.Player.Logic.Player
{
    /// <summary>Outcome of one X/Y/RT shortcut press on Player.</summary>
    public enum ShortcutActivation
    {
        /// <summary>Something else owns input (modal, transient, queue dock, prompt, destination,
        /// hidden UI), or this key event is an autorepeat rather than a fresh press.</summary>
        Suppressed,
        FocusTarget,
        ActivateTarget,
    }

    /// <summary>
    /// The whole of Player's "press a shortcut once to jump, AND again to activate" rule.
    /// <para>
    /// This type is deliberately <b>stateless</b>, and that is the contract rather than an
    /// implementation detail: there is no armed flag, no double-click interval, and no memory of
    /// the previous press. The second press activates only because the first one left focus on the
    /// target, so reaching the target directionally activates on the *first* shortcut press, and
    /// focus moving away between two presses makes the next press jump again instead of activating
    /// a hero the user is no longer looking at. Every one of those behaviours is a consequence of
    /// reading live focus here rather than remembering anything.
    /// </para>
    /// </summary>
    public static class ShortcutActivationDecider
    {
        /// <param name="surfaceAcceptsShortcuts">
        /// True only on plain Main. Modal, transient, Queue, prompt, destination, and hidden-UI
        /// surfaces own input, and a shortcut must never activate a hero underneath one of them.
        /// </param>
        /// <param name="isFreshPress">
        /// False for an autorepeat. A held trigger must not retoggle playback every repeat.
        /// </param>
        /// <param name="targetOwnsFocus">Live focus, read at press time - never a remembered flag.</param>
        public static ShortcutActivation Decide(
            bool surfaceAcceptsShortcuts,
            bool isFreshPress,
            bool targetOwnsFocus)
        {
            if (!surfaceAcceptsShortcuts || !isFreshPress) return ShortcutActivation.Suppressed;
            return targetOwnsFocus ? ShortcutActivation.ActivateTarget : ShortcutActivation.FocusTarget;
        }
    }
}
