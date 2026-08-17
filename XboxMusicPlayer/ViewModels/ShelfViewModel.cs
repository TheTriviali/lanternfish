using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase G (design/ui-plan-home.html §03/§04) - one horizontal shelf on Home: a label, a
    /// count, and a strip of <see cref="ShelfTileViewModel"/>.
    ///
    /// ⚠ AN EMPTY SHELF IS COLLAPSED, NOT REMOVED FROM THE LIST. §04 requires that an empty
    /// shelf be "omitted entirely, never shown empty or disabled" - which is about what the
    /// player SEES, and a Collapsed control occupies no height, so the shelves below move up
    /// exactly as specified. Removing it from the bound collection instead would satisfy the
    /// same visual rule while reintroducing the bug class this app keeps hitting: shelves fill
    /// in one after another as a crawl publishes, so rows would be inserted into the outer list
    /// roughly once a second, destroying the container - and the player's gamepad focus - each
    /// time. The outer collection therefore changes ONLY when the user edits the layout, which
    /// is a user action on this same screen that re-focuses afterwards.
    /// </summary>
    public sealed partial class ShelfViewModel : ObservableObject
    {
        public ShelfKind Kind { get; }

        public ShelfViewModel(ShelfKind kind, string label)
        {
            Kind = kind;
            Label = label;
        }

        // Initialized here as well as in the constructor: the constructor assigns the GENERATED
        // property, which the compiler's definite-assignment analysis of this field cannot see,
        // so without this the build warns CS8618 on a field that is in fact always set.
        [ObservableProperty]
        private string label = string.Empty;

        public ObservableCollection<ShelfTileViewModel> Tiles { get; } = new();

        /// <summary>
        /// The dim count beside the label ("Your playlists  6"). Empty string for shelves where
        /// a count says nothing useful - a capped-at-12 recency list showing "12" would look
        /// like a total when it is a window.
        /// </summary>
        [ObservableProperty]
        private string countText = string.Empty;

        /// <summary>True while this shelf has something to show. See the type header for why this collapses the control rather than removing the row.</summary>
        [ObservableProperty]
        private bool isVisible;

        // IsFiller (true when HomeViewModel.Rebuild had borrowed this shelf to fill in for a
        // thin Recently played) was deleted 2026-08-16 along with the filler-promotion mechanism
        // itself - see HomeViewModel.Rebuild's own note. Every visible shelf is now genuinely on.

        /// <summary>
        /// Accents the label while a context menu opened from this shelf is on screen, so
        /// "Move shelf up" has an unambiguous referent (mockup G-4). Plain view state - it is
        /// not persisted and nothing else derives from it.
        /// </summary>
        [ObservableProperty]
        private bool isMenuTarget;

        /// <summary>The label shown for each shelf kind. One place, so the Menu's "Shelf · &lt;name&gt;" header and the shelf's own label can never disagree.</summary>
        public static string LabelFor(ShelfKind kind) => kind switch
        {
            ShelfKind.RecentlyPlayed => "Recently played",
            ShelfKind.RecentlyAdded => "Recently added",
            ShelfKind.Playlists => "Your playlists",
            ShelfKind.LikedSongs => "Liked songs",
            ShelfKind.FromYourLibrary => "From your library",
            ShelfKind.RecentArtists => "Recently played artists",
            _ => string.Empty,
        };
    }
}
