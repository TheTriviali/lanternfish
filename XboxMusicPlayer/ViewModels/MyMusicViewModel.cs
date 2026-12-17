using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Lanternfish.Core.Library;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>Liked Songs' ordering. Two options rather than one because the jump bar's correctness depends on it - see LibraryViewModel.SupportsLikedJumpBar.</summary>
    public enum LikedSortMode
    {
        RecentlyLiked,
        Title,
    }

    /// <summary>
    /// Phase D - the personal-library projections behind Browse's Liked Songs and Playlists
    /// subcategories, owned by LibraryViewModel but kept in its own file/type rather than
    /// swelling that class past readability.
    ///
    /// ⚠ PHASE G REMOVED THIS CLASS'S `Section` FIELD, and that removal is load-bearing rather
    /// than tidying. It used to carry a MyMusicSection that answered "which sub-tab is showing"
    /// while LibraryViewModel separately carried a mode - two peer fields deciding one thing,
    /// which is exactly what let four content views be gated on one and not the other and
    /// painted "No liked songs yet" across the Albums grid on 2026-08-08. Which category is
    /// showing is now answered in exactly one place, LibraryViewModel.Category. This class must
    /// never regain a field of that shape: it owns COLLECTIONS and their ordering, not
    /// navigation state.
    ///
    /// Subscribes to the app-lifetime PersonalLibraryService and to MusicLibrary.Sources, so
    /// it is IDisposable and BrowsePage must dispose it - CLAUDE.md's "every page/control that
    /// subscribes to an app-lifetime singleton's events must unsubscribe" rule, the one that
    /// caused a real 4GB memory-growth bug when it was missed. LibraryViewModel.Dispose
    /// chains into this one.
    /// </summary>
    public sealed partial class MyMusicViewModel : ObservableObject, IDisposable
    {
        private readonly PersonalLibraryService _personal;
        private readonly MusicLibrary _library;

        public MyMusicViewModel(PersonalLibraryService personal, MusicLibrary library)
        {
            _personal = personal;
            _library = library;

            ((INotifyCollectionChanged)_personal.Likes).CollectionChanged += OnLikesChanged;
            ((INotifyCollectionChanged)_personal.Playlists).CollectionChanged += OnPlaylistsChanged;
            // Availability is a function of which sources are registered, so it has to be
            // recomputed when that set changes - a server finishing its silent reconnect
            // flips rows from "unavailable" to playable while the list is on screen.
            ((INotifyCollectionChanged)_library.Sources).CollectionChanged += OnSourcesChanged;

            RebuildLikes();
            RebuildPlaylists();
            StatusText = _personal.LoadWarning; // "saved but unreadable" - see PersonalLibraryService.LoadWarning
        }

        public ObservableCollection<PersonalTrackRowViewModel> LikedSongs { get; } = new();
        public ObservableCollection<PlaylistTileViewModel> Playlists { get; } = new();

        [ObservableProperty]
        private LikedSortMode likedSortMode = LikedSortMode.RecentlyLiked;

        /// <summary>
        /// One shared line for the load warning and for any save failure. This is Phase D's
        /// exit condition made concrete ("a save failure is observable rather than silently
        /// discarding a user change") - every PersistResult a My Music action produces ends
        /// up here or in PlaylistPage's equivalent.
        /// </summary>
        [ObservableProperty]
        private string? statusText;

        /// <summary>
        /// The liked-song titles the jump bar buckets. Unconditional here - whether a rail is
        /// HONEST over the current category and sort is LibraryViewModel.SupportsLikedJumpBar's
        /// call, and it is deliberately not answered twice.
        /// </summary>
        public IReadOnlyList<string> JumpBarKeys => LikedSongs.Select(r => r.Title).ToList();

        /// <summary>Raised when something changed that the host page has to react to beyond plain data binding - specifically, recomputing the jump bar and the empty states (whose source collections this owns).</summary>
        public event EventHandler? ContentChanged;

        partial void OnLikedSortModeChanged(LikedSortMode value)
        {
            RebuildLikes();
        }

        private void OnLikesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildLikes();
        private void OnPlaylistsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildPlaylists();

        private void OnSourcesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            foreach (var row in LikedSongs) row.RefreshAvailability(_library);
        }

        private void RebuildLikes()
        {
            // PersonalLibraryService.Likes is already most-recently-liked-first, so
            // RecentlyLiked is a straight pass-through and only the Title sort reorders.
            // Ordinal tiebreak on the primary candidate's track id keeps equal titles in a
            // stable total order - same reasoning as every other sort in this app
            // (LibraryViewModel's header): without it, two same-titled rows can swap between
            // rebuilds and turn into focus-moving Moves for no reason.
            var source = LikedSortMode == LikedSortMode.Title
                ? _personal.Likes
                    .OrderBy(l => l.Title, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(l => l.Candidates.Count > 0 ? l.Candidates[0].TrackId : string.Empty, StringComparer.Ordinal)
                    .ToList()
                : _personal.Likes.ToList();

            var available = new Dictionary<(string?, string?, string?), Queue<PersonalTrackRowViewModel>>();
            foreach (var row in LikedSongs)
            {
                var key = LikeKey(row.Candidates, row.Title);
                if (!available.TryGetValue(key, out var occurrences))
                    available[key] = occurrences = new Queue<PersonalTrackRowViewModel>();
                occurrences.Enqueue(row);
            }

            var target = new List<PersonalTrackRowViewModel>(source.Count);
            foreach (var like in source)
            {
                var key = LikeKey(like.Candidates, like.Title);
                var row = available.TryGetValue(key, out var occurrences) && occurrences.Count > 0
                    ? occurrences.Dequeue() : PersonalTrackRowViewModel.ForLike(like);
                row.RefreshAvailability(_library);
                target.Add(row);
            }

            ReconcileRows(LikedSongs, target);
            ContentChanged?.Invoke(this, EventArgs.Empty);
        }

        // Structured keys avoid delimiter collisions, with title fallback for legacy
        // records without candidates. Each existing occurrence is claimed only once.
        private static (string?, string?, string?) LikeKey(IReadOnlyList<TrackReference> candidates, string title)
            => candidates.Count > 0 ? (candidates[0].SourceId, candidates[0].TrackId, null)
                : (null, null, string.IsNullOrEmpty(title) ? "Unknown title" : title);

        private void RebuildPlaylists()
        {
            var target = _personal.Playlists.ToList();

            // Same Remove/Insert/Move-in-place discipline as everywhere else, but hand-rolled
            // here rather than routed through a shared helper because the wrapper type and
            // its update method differ - see AlbumTileReconciler's header for the full
            // reasoning that applies identically.
            var targetIds = new HashSet<string>(target.Select(p => p.PlaylistId), StringComparer.Ordinal);
            for (int i = Playlists.Count - 1; i >= 0; i--)
            {
                if (!targetIds.Contains(Playlists[i].PlaylistId)) Playlists.RemoveAt(i);
            }

            for (int i = 0; i < target.Count; i++)
            {
                if (i < Playlists.Count && Playlists[i].PlaylistId == target[i].PlaylistId)
                {
                    if (!ReferenceEquals(Playlists[i].Playlist, target[i])) Playlists[i].UpdatePlaylist(target[i]);
                    continue;
                }

                int existing = -1;
                for (int j = i; j < Playlists.Count; j++)
                {
                    if (Playlists[j].PlaylistId == target[i].PlaylistId) { existing = j; break; }
                }
                if (existing >= 0)
                {
                    Playlists.Move(existing, i);
                    if (!ReferenceEquals(Playlists[i].Playlist, target[i])) Playlists[i].UpdatePlaylist(target[i]);
                }
                else
                {
                    Playlists.Insert(i, new PlaylistTileViewModel(target[i]));
                }
            }

            ContentChanged?.Invoke(this, EventArgs.Empty);
        }

        // Reuse rows and preserve focus. Membership is indexed; only actual moves
        // require a positional search in the ObservableCollection.
        private static void ReconcileRows(
            ObservableCollection<PersonalTrackRowViewModel> current,
            IReadOnlyList<PersonalTrackRowViewModel> target)
        {
            var retained = new HashSet<PersonalTrackRowViewModel>(target);
            for (int i = current.Count - 1; i >= 0; i--)
                if (!retained.Contains(current[i])) current.RemoveAt(i);

            var existing = new HashSet<PersonalTrackRowViewModel>(current);
            for (int i = 0; i < target.Count; i++)
            {
                if (i < current.Count && ReferenceEquals(current[i], target[i])) continue;
                if (existing.Contains(target[i])) current.Move(current.IndexOf(target[i]), i);
                else current.Insert(i, target[i]);
            }
        }

        public void Dispose()
        {
            ((INotifyCollectionChanged)_personal.Likes).CollectionChanged -= OnLikesChanged;
            ((INotifyCollectionChanged)_personal.Playlists).CollectionChanged -= OnPlaylistsChanged;
            ((INotifyCollectionChanged)_library.Sources).CollectionChanged -= OnSourcesChanged;
        }
    }
}
