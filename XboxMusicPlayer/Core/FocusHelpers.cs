using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace Lanternfish.Core
{
    /// <summary>
    /// Small defensive helper for a gamepad-focus failure mode found 2026-08-07 while
    /// investigating Noah's "controller takes several tries to register" report: this app's
    /// page-level KeyDown handlers are routed events, so they only fire while SOMETHING
    /// inside the page has keyboard focus. Two ways that silently goes to zero:
    /// (1) a page's list is still empty when Loaded fires (its items arrive later - a library
    ///     crawl publishing pages, or an async track-list fetch) and nothing ever claims focus
    ///     once they do; (2) a stashed container reference used to restore focus after a modal
    ///     (context menu) closes has gone stale - recycled by the virtualizing panel while the
    ///     modal was open, or by an incremental rebuild - so Control.Focus() on it silently
    ///     returns false instead of throwing.
    /// Either way, gamepad/keyboard input has nowhere to route until the player happens to
    /// press a D-pad direction, which is what triggers UWP's own "establish focus on the
    /// nearest focusable element" fallback - matching the "only works after hitting one
    /// random control first" symptom exactly. Call EnsureListFocus after anything that could
    /// have caused either case (Loaded, the bound list's CollectionChanged, and a failed
    /// restore-focus-to-origin-container call after a modal closes).
    ///
    /// Diagnosed by reading the code, not yet confirmed on real hardware with a gamepad -
    /// this is a plausible root cause given the symptom shape and the codebase's own history
    /// with this exact class of bug (NowPlayingPage's Pause fix, 2026-08-05), not a proven one.
    /// </summary>
    public static class FocusHelpers
    {
        /// <summary>True if the currently focused element is this page or a descendant of it.</summary>
        public static bool PageHasFocus(FrameworkElement page)
        {
            var current = FocusManager.GetFocusedElement() as DependencyObject;
            while (current != null)
            {
                if (ReferenceEquals(current, page)) return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        /// <summary>True if <paramref name="element"/> is <paramref name="root"/> or sits inside it.</summary>
        public static bool IsWithin(DependencyObject? element, DependencyObject root)
        {
            var current = element;
            while (current != null)
            {
                if (ReferenceEquals(current, root)) return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        /// <summary>
        /// Initial focus on entering a page: hands focus to the page's CONTENT rather than
        /// leaving it wherever the platform put it.
        ///
        /// ⚠ Deliberately does NOT stand down on PageHasFocus, which is what separates it from
        /// EnsureListFocus below. On entry the page essentially always "has focus" already - the
        /// top nav row is the first tab stop, so it takes it - which meant EnsureListFocus
        /// no-opped every single time and every page opened with the nav's Home pill focused
        /// (Noah, 2026-08-08: "default focus when opening browse is home... maybe land on the
        /// topmost actual element to save time"). The guard is narrower instead: only claim
        /// focus while it is still sitting on the chrome, never yank it from something the
        /// player deliberately moved to.
        ///
        /// Same one-tick defer as EnsureListFocus, for the same realized-container reason.
        /// </summary>
        public static void FocusContentOnEntry(ListViewBase list, DependencyObject chromeRoot)
        {
            if (list.Items.Count == 0) return; // nothing to land on yet - the caller re-runs when items arrive

            var focused = FocusManager.GetFocusedElement() as DependencyObject;
            if (focused != null && !IsWithin(focused, chromeRoot)) return;

            _ = list.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (list.Items.Count == 0) return;
                var stillFocused = FocusManager.GetFocusedElement() as DependencyObject;
                if (stillFocused != null && !IsWithin(stillFocused, chromeRoot)) return;
                list.Focus(FocusState.Programmatic);
            });
        }

        /// <summary>
        /// Moves gamepad focus onto one container of a list that has JUST been made visible,
        /// and is the ONLY correct way to do that in this app. Returns whether focus landed
        /// synchronously.
        ///
        /// ⚠ THE ONE-DISPATCHER-TICK PATTERN THE REST OF THIS FILE DESCRIBES IS NOT ENOUGH FOR
        /// A SUBTREE THAT WAS COLLAPSED (Noah, on hardware 2026-08-09: the Player's overflow
        /// menu and queue panel both open and then "it's impossible to get focus with dpad or
        /// analog stick"). Two things compound:
        ///
        /// 1. A collapsed subtree is never measured, so NO container exists for any item. A
        ///    Dispatcher.RunAsync(Normal) callback posted from an input handler runs BEFORE the
        ///    next layout pass, so ContainerFromIndex still returns null when it fires - the
        ///    defer buys nothing here. UpdateLayout() forces the measure/arrange synchronously,
        ///    which is what actually realizes the containers.
        /// 2. The old fallback - list.Focus() on the ListView itself - CANNOT work: UWP's
        ///    default ListView style sets IsTabStop="False" (focus is meant to land on items),
        ///    so Focus() returns false and silently does nothing.
        ///
        /// Both together mean focus stays wherever it already was. On the Player that is the
        /// PAGE, which is IsTabStop=true and fills the window (see NowPlayingPage's constructor
        /// for why) - and XY focus navigation cannot escape a reference element whose bounds
        /// enclose every candidate, so the D-pad genuinely has nowhere to go. The overlay is
        /// visible, focusable, and unreachable.
        ///
        /// The retry is kept as a backstop for the case where the list's ItemsSource is still
        /// being populated asynchronously, at Low priority so it lands after layout either way.
        /// </summary>
        public static bool FocusItemWhenRealized(ListViewBase list, System.Func<int> pickIndex)
        {
            if (TryFocusIndex(list, pickIndex())) return true;

            _ = list.Dispatcher.RunAsync(
                Windows.UI.Core.CoreDispatcherPriority.Low,
                () => TryFocusIndex(list, pickIndex()));
            return false;
        }

        private static bool TryFocusIndex(ListViewBase list, int index)
        {
            if (index < 0 || index >= list.Items.Count) return false;

            // A container outside the current viewport does not exist yet, and UpdateLayout()
            // cannot manufacture one while the panel has no reason to realize it.  Request the
            // item first so a picker can restore focus to (and visibly reveal) a saved choice
            // near the end of a long list rather than silently falling back to its first row.
            // For an already-visible item this is a no-op.
            list.ScrollIntoView(list.Items[index]);

            // Forces the measure/arrange that a just-uncollapsed subtree has never had - see
            // FocusItemWhenRealized's header. Without this ContainerFromIndex returns null.
            list.UpdateLayout();

            return list.ContainerFromIndex(index) is Control container
                && container.Focus(FocusState.Programmatic);
        }

        /// <summary>
        /// If nothing in `page` currently has focus, hands focus to `list` - a no-op if the
        /// list itself has no items yet, since there's nothing to focus onto until it does.
        ///
        /// Deferred one dispatcher tick (2026-08-08, Noah's hands-on report: auto-focus only
        /// worked with a controller plugged in, not keyboard-only). Root cause: the original
        /// synchronous `list.Focus(...)` call ran inside the bound collection's
        /// CollectionChanged handler, at the exact moment the first item is inserted - but
        /// XAML doesn't realize a container for that item until the next layout pass, so at
        /// that instant the GridView may have nothing focusable yet and Control.Focus()
        /// silently returns false. A connected gamepad appears to trigger Windows' own
        /// gamepad-focus-establishment pass a moment later, landing after layout has caught
        /// up - masking the gap for controller sessions while leaving keyboard-only ones
        /// stuck. Posting through Dispatcher.RunAsync (same pattern as NowPlayingPage /
        /// ContextMenuControl) lets layout run first.
        /// </summary>
        public static void EnsureListFocus(FrameworkElement page, ListViewBase list)
        {
            if (PageHasFocus(page)) return;
            if (list.Items.Count == 0) return;
            _ = list.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (PageHasFocus(page)) return;
                if (list.Items.Count == 0) return;
                list.Focus(FocusState.Programmatic);
            });
        }
    }
}
