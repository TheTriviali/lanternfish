using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Core;
using Lanternfish.Core.Library;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase D - PlaylistPage's view-model. Unlike ArtistAlbumsViewModel (a static snapshot
    /// of data the caller already had), this one stays LIVE against PersonalLibraryService:
    /// every edit the page offers - reorder, remove, rename - goes through the service and
    /// comes back as a replaced immutable Playlist, so the page has to re-project rather than
    /// mutate its own copy. Being live is also what keeps the header count and the row
    /// numbering honest after each edit without the page hand-patching them.
    ///
    /// Subscribes to an app-lifetime singleton, so it is IDisposable and PlaylistPage wires it
    /// to Unloaded - CLAUDE.md's rule, the one that caused a real 4GB memory-growth bug when
    /// it was missed.
    /// </summary>
    public sealed partial class PlaylistDetailViewModel : ObservableObject, IDisposable
    {
        private readonly PersonalLibraryService _personal;
        private readonly MusicLibrary _library;
        private int _artLoadGeneration;

        public string PlaylistId { get; }

        public PlaylistDetailViewModel(PersonalLibraryService personal, MusicLibrary library, string playlistId)
        {
            _personal = personal;
            _library = library;
            PlaylistId = playlistId;

            ((INotifyCollectionChanged)_personal.Playlists).CollectionChanged += OnPlaylistsChanged;
            ((INotifyCollectionChanged)_library.Sources).CollectionChanged += OnSourcesChanged;

            Rebuild();
        }

        public ObservableCollection<PersonalTrackRowViewModel> Entries { get; } = new();

        [ObservableProperty]
        private string name = string.Empty;

        [ObservableProperty]
        private string subtitleText = string.Empty;

        [ObservableProperty]
        private bool isEmpty;

        [ObservableProperty]
        private string unavailableSummaryText = string.Empty;

        [ObservableProperty]
        private BitmapImage? art1;

        [ObservableProperty]
        private BitmapImage? art2;

        [ObservableProperty]
        private BitmapImage? art3;

        [ObservableProperty]
        private BitmapImage? art4;

        /// <summary>False once the playlist has been deleted out from under this page (from the Menu action here, or conceivably elsewhere) - PlaylistPage navigates back rather than sitting on a detail view of something that no longer exists.</summary>
        public bool Exists { get; private set; } = true;

        /// <summary>Raised when the underlying playlist disappears, so the hosting page can leave.</summary>
        public event EventHandler? Deleted;

        private void OnPlaylistsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

        private void OnSourcesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            foreach (var row in Entries) row.RefreshAvailability(_library);
            UpdateUnavailableSummary();
        }

        private void Rebuild()
        {
            var playlist = _personal.FindPlaylist(PlaylistId);
            if (playlist == null)
            {
                if (!Exists) return;
                Exists = false;
                Deleted?.Invoke(this, EventArgs.Empty);
                return;
            }

            Name = playlist.Name;

            var total = TimeSpan.Zero;
            foreach (var entry in playlist.Entries) total += entry.Duration;
            string count = playlist.Entries.Count == 1 ? "1 track" : $"{playlist.Entries.Count} tracks";
            // Total runtime is omitted rather than shown as "0m" when nothing in the playlist
            // has a stored duration - a like-sourced entry genuinely has none (LikeEntry
            // doesn't persist one), and a confidently wrong "0m" is worse than silence.
            SubtitleText = total > TimeSpan.Zero
                ? $"{count} · {FormatTotal(total)}"
                : count;

            IsEmpty = playlist.Entries.Count == 0;

            // Rebuilt wholesale rather than reconciled, and that IS the right call here
            // despite the app-wide "reconcile in place" rule: the rule exists to protect
            // gamepad focus across rebuilds driven by BACKGROUND events (a crawl publishing
            // pages). Every rebuild on this page is instead the direct result of a user edit
            // on this page, and the page explicitly re-focuses the moved/adjacent row
            // afterwards - see PlaylistPage's own reorder handling. Reconciling would also be
            // genuinely harder to get right than usual, because duplicate entries are legal
            // (Decision 2) so rows are not identifiable by content, only by EntryId.
            Entries.Clear();
            for (int i = 0; i < playlist.Entries.Count; i++)
            {
                var row = PersonalTrackRowViewModel.ForPlaylistEntry(playlist.Entries[i], i + 1);
                row.RefreshAvailability(_library);
                Entries.Add(row);
            }
            UpdateUnavailableSummary();
            _ = LoadArtworkAsync(playlist.Entries);
        }

        private void UpdateUnavailableSummary()
        {
            int unavailable = 0;
            foreach (var row in Entries) if (row.IsUnavailable) unavailable++;
            UnavailableSummaryText = unavailable == 0
                ? string.Empty
                : unavailable == 1 ? "1 track unavailable" : unavailable + " tracks unavailable";
        }

        private async Task LoadArtworkAsync(IReadOnlyList<Personal.PlaylistEntry> entries)
        {
            int generation = ++_artLoadGeneration;
            Art1 = Art2 = Art3 = Art4 = null;
            var targets = new List<Core.Models.Album>(4);
            foreach (var entry in entries)
            {
                var album = TrackNavigationTargets.FindAlbum(_library, entry.Album, entry.Artist);
                if (album == null || targets.Exists(existing => existing.Id == album.Id)) continue;
                targets.Add(album);
                if (targets.Count == 4) break;
            }

            var cache = ((App)Windows.UI.Xaml.Application.Current).ArtCache;
            for (int i = 0; i < targets.Count; i++)
            {
                try
                {
                    var album = targets[i];
                    var bitmap = await cache.GetAsync(album.ArtUri, ArtCache.GridDecodeCap, album.SourceId, album.Id);
                    if (generation != _artLoadGeneration) return;
                    switch (i)
                    {
                        case 0: Art1 = bitmap; break;
                        case 1: Art2 = bitmap; break;
                        case 2: Art3 = bitmap; break;
                        case 3: Art4 = bitmap; break;
                    }
                }
                catch
                {
                    // One unavailable cover leaves its quadrant as the intentional dark plate.
                }
            }
        }

        private static string FormatTotal(TimeSpan total)
            => total.TotalHours >= 1
                ? $"{(int)total.TotalHours}h {total.Minutes}m"
                : $"{total.Minutes}m";

        public void Dispose()
        {
            ((INotifyCollectionChanged)_personal.Playlists).CollectionChanged -= OnPlaylistsChanged;
            ((INotifyCollectionChanged)_library.Sources).CollectionChanged -= OnSourcesChanged;
        }
    }
}
