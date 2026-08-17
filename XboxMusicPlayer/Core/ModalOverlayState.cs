namespace Lanternfish.Core
{
    /// <summary>
    /// Tracks whether any in-page modal overlay (the shared context menu, the text prompt) is
    /// currently open, app-wide.
    ///
    /// ⚠ THIS FILE USED TO CLAIM "Gamepad B is unaffected (it goes through
    /// SystemNavigationManager.BackRequested, which a handled KeyDown does suppress)". That was
    /// WRONG, and it cost a real bug on the first console session (2026-08-08): B closed the Now
    /// Playing queue *and* popped the page in one press. A handled KeyDown does not mark the
    /// matching KeyUp handled, which is what the shell watches. Back is now decided in exactly
    /// one place - App.HandleBack, via Core/IBackHandler.cs - and pages no longer consume B in
    /// their KeyDown handlers at all. Read that file before touching anything back-related.
    ///
    /// What remains true, and why this counter still exists: App.xaml.cs installs a
    /// CoreWindow.KeyDown handler treating Escape and the literal "B" key as back - a dev
    /// convenience so keyboard testing doesn't need the one physical controller - and
    /// CoreWindow.KeyDown is a low-level window event raised BEFORE XAML's routed chain, so a
    /// control cannot suppress it retroactively. This counter is the backstop App.HandleBack
    /// uses to refuse to pop the Frame while something is layered over the page, whatever that
    /// something is and whether or not it chose to consume the press.
    ///
    /// A counter rather than a bool because two overlays can legitimately be open at once
    /// (PlaylistPage opens its rename prompt from its own context menu, and the menu closes
    /// itself only after the prompt is up).
    /// </summary>
    public static class ModalOverlayState
    {
        private static int _openCount;

        public static bool IsAnyOpen => _openCount > 0;

        public static void Push() => _openCount++;

        public static void Pop()
        {
            if (_openCount > 0) _openCount--;
        }
    }
}
