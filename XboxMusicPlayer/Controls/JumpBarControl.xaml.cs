using System;
using System.ComponentModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Lanternfish.ViewModels;

namespace Lanternfish.Controls
{
    /// <summary>See this control's own XAML header - the Phase C jump-bar rail (design/ui-plan-artists-songs-jumpbar.html §03).</summary>
    public sealed partial class JumpBarControl : UserControl
    {
        /// <summary>
        /// Raised when the player picks a letter directly on the rail (gamepad A / mouse
        /// click on an enabled row). The host page owns what "jump" actually means
        /// (LibraryViewModel.JumpToEntry, then scrolling/focusing whichever grid is
        /// currently active) - this control only reports the choice, the same
        /// "control reports, page decides" split ContextMenuControl's own item Invoke
        /// delegates already use.
        /// </summary>
        public event EventHandler<JumpBarEntryViewModel>? LetterActivated;

        public JumpBarControl()
        {
            this.InitializeComponent();
            this.Unloaded += OnUnloaded;
        }

        /// <summary>
        /// True if gamepad/keyboard focus is currently anywhere inside this control's visual
        /// tree. The host page's KeyDown handler checks this the same way it already checks
        /// AlbumContextMenu.IsOpen - while true, B means "cancel back to the grid" instead of
        /// the page's normal Back-navigation meaning (design doc §03/06).
        /// </summary>
        public bool HasFocus => Core.FocusHelpers.PageHasFocus(this);

        /// <summary>
        /// "Dim, unfocusable" for an empty letter (design doc §03). A disabled ListViewItem is
        /// neither clickable nor focus-navigable, which is exactly that spec, for free from
        /// the platform - but IsEnabled has to be driven imperatively from here for two
        /// reasons that compound:
        ///
        /// 1. UWP's Setter.Value does not accept a {Binding} (unlike WPF), so it cannot be
        ///    bound to HasEntries in the ItemContainerStyle - the same limitation
        ///    CommonConverters.cs already documents as the reason this app has no
        ///    Style.Triggers/DataTrigger anywhere.
        /// 2. This event only fires when a container is realized or rebound to a DIFFERENT
        ///    item. LibraryViewModel.RebuildJumpBar deliberately reconciles the rail in place
        ///    and mutates existing entries (see JumpBarEntryViewModel's header for why it must
        ///    not Clear()), so a letter lighting up mid-crawl changes HasEntries on an entry
        ///    whose container is already realized and bound - this event will never fire
        ///    again for it.
        ///
        /// Hence the per-container PropertyChanged subscription below: realize-time sets the
        /// initial state, and the subscription catches every later transition. Tag holds the
        /// entry this container is currently subscribed to so the unsubscribe can be exact,
        /// rather than tracking a parallel dictionary.
        /// </summary>
        private void RailListView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.ItemContainer is not ListViewItem container) return;

            if (container.Tag is JumpBarEntryViewModel previous)
            {
                previous.PropertyChanged -= OnEntryPropertyChanged;
                container.Tag = null;
            }

            if (args.InRecycleQueue) return;
            if (args.Item is not JumpBarEntryViewModel entry) return;

            container.Tag = entry;
            entry.PropertyChanged += OnEntryPropertyChanged;
            container.IsEnabled = entry.HasEntries;
        }

        private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // FirstIndex churns on every crawl publish and has no visual - only HasEntries
            // changes what the container should do.
            if (e.PropertyName != nameof(JumpBarEntryViewModel.HasEntries)) return;
            if (sender is not JumpBarEntryViewModel entry) return;
            if (RailListView.ContainerFromItem(entry) is ListViewItem container) container.IsEnabled = entry.HasEntries;
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            // The entries outlive this control (they belong to BrowsePage's LibraryViewModel,
            // which BrowsePage disposes separately), so leaving these subscriptions attached
            // would keep the control - and through it the whole page - reachable. Same
            // "every subscription to something longer-lived than the page gets torn down"
            // rule CLAUDE.md draws from the 4GB memory-growth bug.
            for (int i = 0; i < RailListView.Items.Count; i++)
            {
                if (RailListView.ContainerFromIndex(i) is ListViewItem container &&
                    container.Tag is JumpBarEntryViewModel entry)
                {
                    entry.PropertyChanged -= OnEntryPropertyChanged;
                    container.Tag = null;
                }
            }
        }

        private void RailListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is JumpBarEntryViewModel entry) LetterActivated?.Invoke(this, entry);
        }
    }
}
