using System;
using System.Diagnostics;
using System.Threading;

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
        private static int _foreground = 1;
        public static bool IsForeground => Volatile.Read(ref _foreground) != 0;

        public static event Action<bool>? Changed;

        public static void Set(bool isForeground)
        {
            if (Interlocked.Exchange(ref _foreground, isForeground ? 1 : 0) == (isForeground ? 1 : 0)) return;

            // Leave the effect installed so resuming does not renegotiate playback.
            TrivialiVisualizerEffect.SampleBus.SetCaptureEnabled(isForeground);

            // Called by the app lifecycle on the UI thread. One failing presentation
            // observer must not prevent the other observers from stopping their work.
            var handlers = Changed;
            if (handlers == null) return;
            foreach (Action<bool> handler in handlers.GetInvocationList())
            {
                try { handler(isForeground); }
                catch (Exception ex) { Debug.WriteLine("[Foreground] " + ex); }
            }
        }
    }
}
