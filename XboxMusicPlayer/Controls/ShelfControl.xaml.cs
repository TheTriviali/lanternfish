using System;
using System.ComponentModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Lanternfish.ViewModels;

namespace Lanternfish.Controls
{
    /// <summary>See this control's own XAML header - Phase G's single horizontal shelf, including all of §03's geometry and why each number is what it is.</summary>
    public sealed partial class ShelfControl : UserControl
    {
        /// <summary>Raised when a tile is activated with A. The host page owns what "open" means per tile kind; this control only reports the tile.</summary>
        public event EventHandler<ShelfTileViewModel>? TileActivated;

        public ShelfControl()
        {
            this.InitializeComponent();

            // Phase I - the strip's right edge fades instead of hard-clipping. See
            // Core/StripEdgeFade.cs, including why this is per-container alpha rather than the
            // CompositionMaskBrush the spec names.
            Core.StripEdgeFade.Attach(Strip);

            // A UserControl inside an ItemsControl's template is Loaded/Unloaded as the outer
            // list realizes it. Subscribing in Loaded and unsubscribing in Unloaded (rather than
            // once in the constructor) is what keeps this from holding a ShelfViewModel alive
            // after Home is navigated away from - the same rule CLAUDE.md states for pages, and
            // the ShelfViewModel is reachable from the app-lifetime PersonalLibraryService's
            // consumer chain.
            this.Loaded += (_, __) => Attach();
            this.Unloaded += (_, __) => Detach();
        }

        /// <summary>The shelf this control renders. Set by the host's ItemTemplate binding.</summary>
        public ShelfViewModel? Shelf
        {
            get => (ShelfViewModel?)GetValue(ShelfProperty);
            set => SetValue(ShelfProperty, value);
        }

        public static readonly DependencyProperty ShelfProperty = DependencyProperty.Register(
            nameof(Shelf), typeof(ShelfViewModel), typeof(ShelfControl),
            new PropertyMetadata(null, OnShelfChanged));

        /// <summary>The tile strip, so the host page can scroll it, focus into it, and read which tile is focused.</summary>
        public ListView TileStrip => Strip;

        private static void OnShelfChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = (ShelfControl)d;
            if (e.OldValue is ShelfViewModel previous) previous.PropertyChanged -= control.OnShelfPropertyChanged;
            control.Attach();
        }

        private void Attach()
        {
            var shelf = Shelf;
            if (shelf == null) return;

            // Idempotent: -= on a handler that isn't subscribed is a no-op, so a second Attach
            // (property set, then Loaded) can't double-subscribe.
            shelf.PropertyChanged -= OnShelfPropertyChanged;
            shelf.PropertyChanged += OnShelfPropertyChanged;

            Strip.ItemsSource = shelf.Tiles;
            ApplyShelfState();
        }

        private void Detach()
        {
            if (Shelf != null) Shelf.PropertyChanged -= OnShelfPropertyChanged;
        }

        private void OnShelfPropertyChanged(object? sender, PropertyChangedEventArgs e) => ApplyShelfState();

        /// <summary>
        /// Label text, count, the menu-target accent, and this control's own visibility.
        ///
        /// Applied from code rather than bound in XAML for the same reason BrowsePage's sub-tab
        /// visuals are: the accent-vs-ink swap needs a brush chosen from a bool, and doing it
        /// here keeps the whole of a shelf's presentation in one method that is provably called
        /// on every input that can change it, instead of four separate bindings that a future
        /// property can be added alongside and silently missed.
        /// </summary>
        private void ApplyShelfState()
        {
            var shelf = Shelf;
            if (shelf == null) return;

            LabelText.Text = shelf.Label;
            CountText.Text = shelf.CountText;

            // Application.Current.Resources, never the bare indexer - see TopNavControl.
            LabelText.Foreground = (Brush)Application.Current.Resources[shelf.IsMenuTarget ? "TvAccentBrush" : "TvInkBrush"];

            // An empty shelf collapses rather than being removed from the bound list - see
            // ShelfViewModel's header for why that distinction protects gamepad focus during a
            // crawl. A collapsed control occupies no height, so the shelves below move up
            // exactly as §04 requires.
            Root.Visibility = shelf.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Strip_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is ShelfTileViewModel tile) TileActivated?.Invoke(this, tile);
        }

        /// <summary>
        /// Ties tile-art loading to container realization, exactly as BrowsePage's album grid does -
        /// see AlbumTileViewModel.EnsureArtLoaded for the memory arithmetic. This matters more
        /// here than it looks: a shelf's view-models are built per shelf ENTRY, so without a
        /// release-on-recycle signal every tile scrolled past would keep a decoded bitmap for as
        /// long as Home is open.
        /// </summary>
        private void Strip_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue)
            {
                if (args.Item is ShelfTileViewModel recycled) recycled.ReleaseArt();
                return;
            }
            if (args.Item is ShelfTileViewModel tile) tile.EnsureArtLoaded();
        }
    }
}
