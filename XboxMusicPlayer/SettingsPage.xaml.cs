using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Lanternfish.Core.Library;
using Lanternfish.ViewModels;

namespace Lanternfish
{
    /// <summary>
    /// Picks between the real-source row template and the "+ Add a source" sentinel's
    /// template (SettingsViewModel.cs's own header explains why they're mixed in one
    /// ObservableCollection&lt;object&gt; rather than two separate controls).
    /// </summary>
    public sealed class SettingsRowTemplateSelector : DataTemplateSelector
    {
        public DataTemplate? RowTemplate { get; set; }
        public DataTemplate? AddTileTemplate { get; set; }

        protected override DataTemplate? SelectTemplateCore(object item)
            => item is AddSourceTileEntry ? AddTileTemplate : RowTemplate;

        protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container)
            => SelectTemplateCore(item);
    }

    /// <summary>
    /// Phase 7c (see CHANGELOG.md / design/ui-plan-7c-settings.html, approved
    /// 2026-08-05) - the Settings root. Reached via Menu from Library (BrowsePage.xaml.cs),
    /// replacing the temporary ContentDialog Phase 7b built for the 60fps toggle.
    /// </summary>
    public sealed partial class SettingsPage : Page, Core.IBackHandler
    {
        public SettingsViewModel ViewModel { get; }

        // Menu overflow's origin row (2026-08-08, same pattern as PlaylistPage's
        // _menuOriginContainer) - remembered across the menu's open/close round-trip purely
        // to refocus it on close, since RowsListView.ContainerFromItem isn't guaranteed
        // stable if a background refresh reconciled the list while the menu was up.
        private ListViewItem? _menuOriginContainer;

        public SettingsPage()
        {
            this.InitializeComponent();
            ViewModel = new SettingsViewModel(((App)Application.Current).Library!);
            this.DataContext = ViewModel;
            this.KeyDown += SettingsPage_KeyDown;
            this.Unloaded += (_, __) => ViewModel.Dispose();
        }

        // --- rail/pane are handled entirely by binding (SettingsViewModel.SelectedCategoryOption) ---

        private void RowsListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is AddSourceTileEntry)
            {
                Frame.Navigate(typeof(AddSourcePage));
            }
            // A on an existing source row: no per-source detail screen exists yet, so this
            // is deliberately a no-op rather than a dead-end navigation.
        }

        // --- Enable/disable + manual refresh (2026-08-08): mouse/pointer users click the
        //     row's own ToggleSwitch/refresh glyph directly (SettingsPage.xaml, both
        //     IsTabStop="False" so they never enter gamepad XYFocus navigation); gamepad
        //     users get the same two actions via Menu's contextual overflow on the focused
        //     row, same as every other screen in this app. See the row template's own XAML
        //     comment for why this splits mouse/gamepad rather than making the toggle/button
        //     independently focusable. ---

        // Both read DataContext rather than a bound Tag - see the row template's own comment
        // in SettingsPage.xaml for the container-recycling reason (a Tag can be stale relative
        // to IsOn at the instant a rebind raises Toggled; DataContext cannot).
        private static SettingsSourceRowViewModel? RowOf(object sender)
            => (sender as FrameworkElement)?.DataContext as SettingsSourceRowViewModel;

        private void RefreshSourceButton_Click(object sender, RoutedEventArgs e)
        {
            if (RowOf(sender) is SettingsSourceRowViewModel row) _ = ViewModel.RefreshSourceAsync(row.Status.SourceId);
        }

        private void SourceEnabledToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (RowOf(sender) is SettingsSourceRowViewModel row)
            {
                _ = ViewModel.SetSourceEnabledAsync(row.Status.SourceId, ((ToggleSwitch)sender).IsOn);
            }
        }

        private async void ClearLyricsCacheButton_Click(object sender, RoutedEventArgs e)
        {
            var service = ((App)Application.Current).LyricsService;
            if (service == null) return;
            ClearLyricsCacheButton.IsEnabled = false;
            LyricsCacheStatusText.Text = "Clearing lyric cache…";
            try
            {
                await service.ClearCacheAsync();
                LyricsCacheStatusText.Text = "Lyric cache cleared. Local sidecars were untouched.";
            }
            catch
            {
                LyricsCacheStatusText.Text = Core.ErrorCodes.Annotate("The lyric cache could not be cleared right now.", Core.ErrorCodes.LyricsCacheClearFailed);
            }
            finally
            {
                ClearLyricsCacheButton.IsEnabled = true;
            }
        }

        private void OpenSourceContextMenu()
        {
            _menuOriginContainer = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            var row = _menuOriginContainer != null
                ? RowsListView.ItemFromContainer(_menuOriginContainer) as SettingsSourceRowViewModel
                : null;
            if (row == null) return; // nothing focused, or the Add-source tile is focused - no source-scoped actions to offer

            bool enabled = row.Status.State != LibraryRefreshState.Disabled;
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem(enabled ? "Disable source" : "Enable source",
                    () => _ = ViewModel.SetSourceEnabledAsync(row.Status.SourceId, !enabled)),
            };
            if (enabled) items.Add(new ContextMenuItem("Refresh now", () => _ = ViewModel.RefreshSourceAsync(row.Status.SourceId)));

            // Read the SourceId out now, but the NAME inside the action: the menu can sit open
            // while something else renames or removes this source, so the seed value has to be
            // whatever is true when the prompt actually opens (the stale-closure rule in
            // CLAUDE.md, same shape as the queue's "Play next" bug).
            string sourceId = row.Status.SourceId;
            items.Add(new ContextMenuItem("Rename…", () => PromptRenameSource(sourceId)));

            SourceContextMenu.Show(row.Status.DisplayName, row.KindLabel, items);
        }

        private void PromptRenameSource(string sourceId)
        {
            string current = string.Empty;
            foreach (var entry in ViewModel.Rows)
            {
                if (entry is SettingsSourceRowViewModel row && row.Status.SourceId == sourceId)
                {
                    current = row.Status.DisplayName;
                    break;
                }
            }

            SourceNamePrompt.Show(
                "Rename source",
                current,
                name => _ = ViewModel.RenameSourceAsync(sourceId, name));
        }

        private void SourceContextMenu_Closed(object sender, EventArgs e)
        {
            // Note the ordering: ContextMenuControl fires Closed BEFORE it invokes the chosen
            // item, so the rename prompt is not open yet at this point. Restoring row focus
            // here is correct and the prompt takes focus from it a moment later.
            bool refocused = _menuOriginContainer != null && _menuOriginContainer.Focus(FocusState.Programmatic);
            _menuOriginContainer = null;
            if (!refocused) Core.FocusHelpers.EnsureListFocus(this, RowsListView);
        }

        private void SourceNamePrompt_Closed(object sender, EventArgs e)
            => Core.FocusHelpers.EnsureListFocus(this, RowsListView);

        // --- §9.2's controller map for this screen: X removes, LB/RB reorders, Menu opens
        //     the contextual overflow above - all only meaningful with a source row focused
        //     on the Sources pane. B (back) is handled for free by App.xaml.cs's
        //     SystemNavigationManager hookup EXCEPT while SourceContextMenu is open, where it
        //     must close the menu instead - same as PlaylistPage's EntryContextMenu. ---

        private async void SettingsPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // GamepadKeyboardMap also supplies the preferred label for switchable hints.
            var key = Core.GamepadKeyboardMap.Normalize(e.Key);

            // B is absent here - App's back chain owns it (HandleBack at the bottom of this
            // file, and Core/IBackHandler.cs for why).
            // The prompt is a text field: X, LB/RB and View must not act on the source list
            // while someone is typing a name into it.
            if (SourceContextMenu.IsOpen || SourceNamePrompt.IsOpen) return;

            // Checked first, unconditionally - unlike X/LB/RB below, View (§9.2/§7's
            // persistent-strip extension) is meaningful on either pane, not just Sources.
            if (key == VirtualKey.GamepadView)
            {
                Frame.Navigate(typeof(NowPlayingPage));
                e.Handled = true;
                return;
            }

            if (!ViewModel.IsSourcesSelected) return;

            if (key == VirtualKey.GamepadMenu)
            {
                OpenSourceContextMenu();
                e.Handled = true;
            }
            else if (key == VirtualKey.GamepadX)
            {
                var row = FocusedSourceRow();
                if (row == null) return;
                e.Handled = true;
                await ConfirmAndRemoveAsync(row);
            }
            else if (key is VirtualKey.GamepadLeftShoulder or VirtualKey.GamepadRightShoulder)
            {
                var row = FocusedSourceRow();
                if (row == null) return;
                e.Handled = true;
                await ViewModel.MoveAsync(row.Status.SourceId, key == VirtualKey.GamepadLeftShoulder ? -1 : 1);

                // SettingsViewModel.RebuildRows/ReconcileRows reuses the same row instance and
                // moves it (ObservableCollection.Move), same as MusicLibrary.ApplyMerged's
                // reconcile-in-place discipline - but a ListView's virtualizing panel doesn't
                // reliably keep the same CONTAINER focused across a Move even when the bound
                // item's identity is preserved. Same failure class HANDOFF.md's Settings-reorder
                // item describes; fix pattern copied from PlaylistPage.MoveFocusedEntryAsync.
                // Deferred a tick because the container at the new index isn't realized
                // synchronously after the move.
                int to = ViewModel.Rows.IndexOf(row);
                if (to >= 0)
                {
                    _ = this.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                    {
                        if (RowsListView.ContainerFromIndex(to) is Control c) c.Focus(FocusState.Programmatic);
                    });
                }
            }
        }

        private SettingsSourceRowViewModel? FocusedSourceRow()
        {
            var container = FindAncestorContainer<ListViewItem>(FocusManager.GetFocusedElement() as DependencyObject);
            if (container == null) return null;
            return RowsListView.ItemFromContainer(container) as SettingsSourceRowViewModel;
        }

        private async Task ConfirmAndRemoveAsync(SettingsSourceRowViewModel row)
        {
            var dialog = new ContentDialog
            {
                Title = $"Remove {row.Status.DisplayName}?",
                Content = "You'll need to add it again to use it. Its cached album data will be deleted.",
                PrimaryButtonText = "Remove",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                await ViewModel.RemoveSourceAsync(row.Status.SourceId);
            }
        }

        // Same pattern as BrowsePage.FindAncestorContainer<T> - kept as its own private copy
        // rather than shared, matching this codebase's general preference for locality over
        // a shared helper for something this small (e.g. SourceReconnect/MusicLibrary each
        // repeat their own "skip on error" loop rather than factoring it out).
        private static T? FindAncestorContainer<T>(DependencyObject? start) where T : DependencyObject
        {
            var current = start;
            while (current != null)
            {
                if (current is T match) return match;
                current = VisualTreeHelper.GetParent(current);
            }
            return null;
        }

        /// <summary>This page's slice of App's back chain. See Core/IBackHandler.cs.</summary>
        public bool HandleBack()
        {
            // Topmost first - the prompt is opened from the menu and outlives it.
            if (SourceNamePrompt.IsOpen) { SourceNamePrompt.HandleBack(); return true; }
            if (SourceContextMenu.IsOpen) { SourceContextMenu.HandleBack(); return true; }
            return false;
        }

    }
}
