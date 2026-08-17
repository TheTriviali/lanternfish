using System;

namespace Lanternfish.Playback
{
    /// <summary>
    /// Phase 7b (see CHANGELOG.md / PHILOSOPHY.md §6.1) - the explicit foreground/background
    /// signal every visualizer render loop gates on. Exists because §6.1 names a REAL bug:
    /// `BrowsePage`'s old Phase 2 spike only ever subscribed/unsubscribed `CompositionTarget.
    /// Rendering` from `Loaded`/`Unloaded`, and `App_EnteredBackground`'s old comment
    /// asserted that was sufficient - untested and likely wrong, because `Unloaded` does NOT
    /// fire when the app is backgrounded (the page stays loaded; the window just stops being
    /// visible). "Probably fine by accident" is not good enough for the one behaviour that
    /// decides whether this app steals frames from the game the user is actually playing.
    ///
    /// `App.xaml.cs`'s `App_EnteredBackground`/`App_LeavingBackground` update this directly;
    /// every `SpectrumVisualizerControl` instance subscribes to `Changed` and starts/stops its
    /// own `CompositionTarget.Rendering` subscription from it - independent of, and in
    /// addition to, its own `Loaded`/`Unloaded` handling (which still matters for "did the
    /// user navigate away from this page entirely").
    /// </summary>
    public static class AppForegroundState
    {
        public static bool IsForeground { get; private set; } = true;

        public static event Action<bool>? Changed;

        public static void Set(bool isForeground)
        {
            if (IsForeground == isForeground) return;
            IsForeground = isForeground;
            Changed?.Invoke(isForeground);
        }
    }
}
