using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Lanternfish.ViewModels;

namespace Lanternfish.Controls
{
    /// <summary>See this control's own XAML header - the shared album/track context menu (design/ui-plan-context-menu.html, 2026-08-05).</summary>
    public sealed partial class ContextMenuControl : UserControl
    {
        private readonly ObservableCollection<ContextMenuItem> _items = new();

        /// <summary>Fired when the menu closes, for any reason (B, an item invoked, or Close() called directly) - the host page's cue to hand gamepad focus back to wherever it came from, same shape as NowPlayingPage's queue-panel open/close.</summary>
        public event EventHandler? Closed;

        public bool IsOpen { get; private set; }

        public ContextMenuControl()
        {
            this.InitializeComponent();
            ItemsListView.ItemsSource = _items;

            // ⚠ LEAK GUARD, and it is load-bearing rather than defensive. ModalOverlayState is a
            // COUNTER, and Close() below was the only thing that ever decremented it - so a page
            // that navigated away with this menu still open destroyed the control without ever
            // popping, leaving the count stuck at 1 for the rest of the process. From that moment
            // App.HandleBack's "refuse to pop the Frame while something is layered over the page"
            // check matches forever and BACK IS DEAD APP-WIDE, on every page, not just this one.
            //
            // Reported by Noah on hardware 2026-08-09 as "when i go to settings in now playing i
            // cant leave that subscreen" - the Now Playing overflow menu was the overlay that
            // leaked, and what he actually hit afterwards was global.
            //
            // Deliberately NOT raising Closed: the host page is being torn down, and running its
            // close logic against a dead visual tree is a second bug, not a courtesy. This only
            // has to release the app-wide state this control took.
            this.Unloaded += (_, __) =>
            {
                if (!IsOpen) return;
                IsOpen = false;
                Root.Visibility = Visibility.Collapsed;
                Core.ModalOverlayState.Pop();
            };
        }

        /// <summary>
        /// Opens the menu for one target (an album or a track - the caller decides what "Play
        /// now" etc. actually do via each item's own Invoke delegate).
        ///
        /// <paramref name="extraHint"/> is a second hint-footer line beyond the fixed "A Select /
        /// B Cancel" - optional and collapsed by default so every other call site is unaffected.
        /// <paramref name="preferredFocusIndex"/> lets a long picker open on its current value;
        /// an invalid index falls back to the first invokable row. Safe to call again while
        /// already open (IsOpen short-circuits the ModalOverlayState push below).
        /// </summary>
        public void Show(string title, string subtitle, IReadOnlyList<ContextMenuItem> items, string? extraHint = null, int preferredFocusIndex = -1)
        {
            TitleText.Text = title;
            SubtitleText.Text = subtitle;
            ExtraHintText.Text = extraHint ?? string.Empty;
            ExtraHintText.Visibility = string.IsNullOrEmpty(extraHint) ? Visibility.Collapsed : Visibility.Visible;

            _items.Clear(); // a fresh, small, non-focus-bearing list every open - unlike the queue panel's rows, nothing here persists across opens, so Clear() is fine (see QueueRowViewModel's own header for why it ISN'T fine there).
            foreach (var item in items) _items.Add(item);

            if (!IsOpen) Core.ModalOverlayState.Push(); // see that class - keeps App's keyboard Escape shortcut from navigating out from under an open menu
            IsOpen = true;
            Root.Visibility = Visibility.Visible;

            // ⚠ Root was Collapsed until the line above, so NOTHING in this list has a container
            // yet and a plain Dispatcher hop does not change that - see
            // FocusHelpers.FocusItemWhenRealized's header for the full mechanism and for why the
            // old `ItemsListView.Focus()` fallback could never have worked. This was the reason
            // the menu opened un-navigable on hardware.
            // A long picker has a meaningful current row.  Start there, not at index zero,
            // so the checked value is on screen and is the one controller focus describes.
            // Ordinary context menus leave preferredFocusIndex at -1 and retain their
            // established first-invokable-row behavior.
            Core.FocusHelpers.FocusItemWhenRealized(ItemsListView, () =>
                preferredFocusIndex >= 0 && preferredFocusIndex < _items.Count && !_items[preferredFocusIndex].IsSection
                    ? preferredFocusIndex
                    : FirstInvokableIndex());
        }

        /// <summary>
        /// First INVOKABLE row, not literally index 0 - Phase G's shelf menu can open with a
        /// section caption above nothing (it never does today, but focusing a row that
        /// ItemsListView_ContainerContentChanging has just made unfocusable would leave the whole
        /// menu inert, which is the "page has no focus, every button is dead" failure FocusHelpers
        /// exists for).
        /// </summary>
        private int FirstInvokableIndex()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsInvokable) return i;
            }
            return -1;
        }

        /// <summary>
        /// Self-healing backstop for the host page's KeyDown: if the menu is open but focus is
        /// somewhere outside it, pull focus back in rather than letting the press fall on the
        /// floor.
        ///
        /// Deliberately a re-focus rather than making the host page un-focusable while a menu is
        /// open. That was the other candidate fix and it is worse: the page's KeyDown is a routed
        /// event, so a page that cannot hold focus stops receiving keys entirely if focus ever
        /// fails to land - trading an unreachable menu for an unreachable page.
        /// </summary>
        public void EnsureFocusInside()
        {
            if (!IsOpen) return;
            if (Core.FocusHelpers.IsWithin(FocusManager.GetFocusedElement() as DependencyObject, Root)) return;
            Core.FocusHelpers.FocusItemWhenRealized(ItemsListView, FirstInvokableIndex);
        }

        /// <summary>
        /// Makes a section caption (Phase G, §04's <c>Shelf ▸</c> block) skip the focus order, so
        /// gamepad Down steps from the last item action straight onto "Move shelf up".
        ///
        /// In code-behind rather than an ItemContainerStyle because UWP's <c>Setter.Value</c>
        /// does not accept a <c>{Binding}</c> (CLAUDE.md's own note), so per-item container state
        /// cannot be bound. The compounding trap that note also warns about - that
        /// ContainerContentChanging never re-fires when a property on an already-bound item
        /// changes - does not apply here, and this is the reason why: ContextMenuItem is
        /// immutable and Show() rebuilds the whole list on every open, so IsSection cannot change
        /// under a realized container. If that ever stops being true, this needs
        /// JumpBarControl's per-item subscription treatment instead.
        /// </summary>
        private void ItemsListView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.ItemContainer is not ListViewItem container) return;

            // Both a section caption and a DISABLED action are non-focusable, for the same
            // reason and by the same mechanism: a row that focus can land on but A cannot
            // activate is precisely the "pressed it and nothing happened" behavior §7.2 asks
            // us to avoid. The row stays visible and dimmed so the menu's shape does not
            // change from track to track; it just does not take focus.
            bool invokable = args.Item is ContextMenuItem { IsInvokable: true };
            container.IsTabStop = invokable;
            container.IsHitTestVisible = invokable;
            // Reset on recycle as well as on realize - a container that once held a section is
            // reused for an ordinary action, and leaving it unfocusable would silently drop a
            // command out of the menu.
            container.UseSystemFocusVisuals = invokable;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Core.ModalOverlayState.Pop();
            Root.Visibility = Visibility.Collapsed;
            Closed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// The host page's own KeyDown handler routes B here while IsOpen - this control
        /// doesn't install any handler of its own (matches this app's general preference for
        /// page-owned KeyDown routing; see NowPlayingPage's HandleQueueKeyDown for the same
        /// shape). A/Up/Down need nothing extra: ListView.IsItemClickEnabled already turns
        /// gamepad-A into ItemClick, and Up/Down are native focus navigation.
        /// </summary>
        public bool HandleBack()
        {
            if (!IsOpen) return false;
            Close();
            return true;
        }

        private void ItemsListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is ContextMenuItem item)
            {
                // A caption or a disabled action - see ItemsListView_ContainerContentChanging.
                // Both are already unfocusable and non-hit-testable; this is the backstop.
                if (!item.IsInvokable) return;
                Close(); // close first - the invoked action (e.g. navigating to Settings, or a track-list reload) shouldn't have to know or care that a menu was covering the screen
                item.Invoke();
            }
        }
    }
}
