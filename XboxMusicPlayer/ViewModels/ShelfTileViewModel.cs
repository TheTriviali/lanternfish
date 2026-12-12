using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Core.Models;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>What a shelf tile actually points at, which decides what A and X do and which menu it offers.</summary>
    public enum ShelfTileKind
    {
        Album,
        Artist,
        Playlist,

        /// <summary>The single "Liked Songs" pseudo-container, as it appears on the Recently-played shelf. Not a shelf of its own - see <see cref="Track"/>.</summary>
        LikedSongs,

        /// <summary>
        /// One liked track, as shown on the "Liked songs" shelf.
        ///
        /// ⚠ DELIBERATE ADDITION beyond the approved design's §09 controller table, recorded per
        /// CLAUDE.md's rule about implementing a mockup literally. §04's shelf catalog lists
        /// "Liked songs (most recent first)" backed by LikeEntry timestamps - a shelf of TRACKS -
        /// while §09's table only assigns A to album/artist/playlist. That is an omission in the
        /// table, not a fourth thing the shelf could have been: nothing else "liked songs, most
        /// recent first" could mean. A and X here do what they already do on the Liked Songs
        /// list - play that track and continue through the rest of Liked Songs - rather than
        /// inventing a new meaning.
        /// </summary>
        Track,
    }

    /// <summary>
    /// Phase G (design/ui-plan-home.html §03) - one 96 epx tile on a Home shelf.
    ///
    /// ONE tile type for every shelf kind, deliberately, even though the shelves show four
    /// different things. A shelf's items are heterogeneous by construction - "Recently played"
    /// mixes albums, artists and playlists in a single strip (mockup G-1) - so a per-kind tile
    /// type would need a DataTemplateSelector and a reconciler that can compare across types.
    /// One type with a discriminator and a stable <see cref="Key"/> makes the strip a plain
    /// homogeneous list, which is what lets ShelfTileReconciler stay the same simple
    /// Remove/Insert/Move algorithm AlbumTileReconciler already is.
    ///
    /// ART: identical discipline to AlbumTileViewModel - realize/release driven by the host
    /// ListView's ContainerContentChanging, a generation counter so a late reply can't paint a
    /// recycled container, and the same ArtCache with the same (SourceId, itemId, cap) disk key
    /// and the same 300 px grid decode cap. A 96 epx tile is 192 physical px at 1080p and 384 at
    /// 4K, both under that cap, so no new cache key and no second decode path appears (§03).
    /// It is a separate implementation rather than a reuse of AlbumTileViewModel because the
    /// fallback differs per kind (monogram for an album, typeset name for an artist or
    /// playlist) and because a tile can have no album at all.
    /// </summary>
    public sealed partial class ShelfTileViewModel : ObservableObject
    {
        /// <summary>
        /// Stable identity for reconciliation, and for focus restoration across a Home rebuild.
        /// Composed as "kind:containerKey" so two shelves' tiles for the same underlying thing
        /// still compare equal within their own strip while never colliding across kinds - an
        /// artist and an album can normalize to the same string ("Weezer").
        /// </summary>
        public string Key { get; }

        public ShelfTileKind Kind { get; }

        /// <summary>The album this tile plays/opens, and its art source. Null for an artist tile, a playlist tile, or a history row whose container no longer resolves.</summary>
        public Album? Album { get; private set; }

        /// <summary>The artist this tile plays/opens. Null unless <see cref="Kind"/> is Artist.</summary>
        public ArtistSummary? Artist { get; private set; }

        /// <summary>The playlist this tile plays/opens. Null unless <see cref="Kind"/> is Playlist.</summary>
        public Playlist? Playlist { get; private set; }

        /// <summary>The liked track this tile plays. Null unless <see cref="Kind"/> is Track.</summary>
        public LikeEntry? Like { get; private set; }

        /// <summary>Non-null only for a tile on the Recently-played shelf - what "Remove from Recently played" names (§05).</summary>
        public string? RecentEntryId { get; private set; }

        [ObservableProperty]
        private string title = string.Empty;

        [ObservableProperty]
        private string subtitle = string.Empty;

        /// <summary>
        /// The container behind this tile can't be resolved in the live merged index right now -
        /// its source is disabled, offline, or gone. §05: the row STAYS VISIBLE, dimmed with a
        /// badge, and X reports "unavailable" rather than failing silently. Hiding it would be
        /// the quiet-disappearance behaviour Decision 2 exists to forbid.
        /// </summary>
        [ObservableProperty]
        private bool isUnavailable;

        [ObservableProperty]
        private BitmapImage? artBitmap;

        // See AlbumTileViewModel's identically-named fields for the full reasoning - art loading
        // hangs off container realization, not construction, and _artGeneration invalidates an
        // in-flight load whose tile has since been recycled or rebound.
        private bool _isRealized;
        private bool _artSuspended;
        private bool _loadInFlight;
        private int _artGeneration;

        private ShelfTileViewModel(string key, ShelfTileKind kind)
        {
            Key = key;
            Kind = kind;
        }

        public static ShelfTileViewModel ForAlbum(string containerKey, Album? album, string title, string subtitle, string? recentEntryId = null)
        {
            var tile = new ShelfTileViewModel("album:" + containerKey, ShelfTileKind.Album)
            {
                Album = album,
                RecentEntryId = recentEntryId,
                Title = title,
                Subtitle = subtitle,
                IsUnavailable = album == null,
            };
            return tile;
        }

        public static ShelfTileViewModel ForArtist(string containerKey, ArtistSummary? artist, string title, string subtitle, string? recentEntryId = null)
            => new ShelfTileViewModel("artist:" + containerKey, ShelfTileKind.Artist)
            {
                Artist = artist,
                RecentEntryId = recentEntryId,
                Title = title,
                Subtitle = subtitle,
                IsUnavailable = artist == null,
            };

        public static ShelfTileViewModel ForPlaylist(string containerKey, Playlist? playlist, string title, string subtitle, string? recentEntryId = null)
            => new ShelfTileViewModel("playlist:" + containerKey, ShelfTileKind.Playlist)
            {
                Playlist = playlist,
                RecentEntryId = recentEntryId,
                Title = title,
                Subtitle = subtitle,
                IsUnavailable = playlist == null,
            };

        /// <summary>
        /// One liked track. <paramref name="album"/> is the merged album it belongs to, looked
        /// up from the live index for art only - a miss just means a monogram, not an
        /// unavailable row, because a track's playability is about its own candidates' sources
        /// and not about whether its album happens to be in the browse index right now.
        /// </summary>
        public static ShelfTileViewModel ForTrack(LikeEntry like, Album? album, bool isUnavailable)
        {
            var primary = like.Candidates.Count > 0 ? like.Candidates[0] : null;
            return new ShelfTileViewModel("track:" + (primary == null ? like.Title : primary.SourceId + "|" + primary.TrackId), ShelfTileKind.Track)
            {
                Like = like,
                Album = album,
                Title = string.IsNullOrEmpty(like.Title) ? "Unknown title" : like.Title,
                Subtitle = like.Artist,
                IsUnavailable = isUnavailable,
            };
        }

        /// <summary>The single Liked Songs pseudo-container - there is exactly one, so its container key is empty and its tile key is a constant.</summary>
        public static ShelfTileViewModel ForLikedSongs(string subtitle, bool isEmpty, string? recentEntryId = null)
            => new ShelfTileViewModel("liked:", ShelfTileKind.LikedSongs)
            {
                RecentEntryId = recentEntryId,
                Title = "Liked Songs",
                Subtitle = subtitle,
                IsUnavailable = isEmpty,
            };

        /// <summary>
        /// True for tiles whose art plate typesets the full name (artist, playlist, Liked
        /// Songs) rather than showing cover art or a monogram - the treatment
        /// ArtistTileTemplate/PlaylistTileTemplate already established, reused here rather than
        /// reinvented at 96 epx.
        ///
        /// Exposed as a property instead of an inverse-of-a-bool converter because the album
        /// case has THREE states (art, monogram-while-loading-or-missing, never-art) and UWP has
        /// no multi-binding - putting the logic here keeps the template a set of plain
        /// visibility bindings with nothing to get subtly wrong in XAML.
        /// </summary>
        public bool ShowTypesetName => Kind is ShelfTileKind.Artist or ShelfTileKind.Playlist or ShelfTileKind.LikedSongs;

        /// <summary>The monogram plate under an album or track tile's art - visible only while there is no bitmap, exactly like AlbumTileTemplate's, which layers the Image over it.</summary>
        public bool ShowMonogram => !ShowTypesetName;

        /// <summary>
        /// Rebinds this SAME tile to refreshed backing data - the container resolved (or stopped
        /// resolving) as a crawl published, a source was enabled, or a playlist was renamed.
        /// Keeping the instance is what keeps its ListView container, and therefore a player's
        /// gamepad focus, across a rebuild - the same contract AlbumTileViewModel.UpdateAlbum
        /// and PlaylistTileViewModel.UpdatePlaylist have.
        /// </summary>
        public void UpdateFrom(ShelfTileViewModel fresh)
        {
            Title = fresh.Title;
            Subtitle = fresh.Subtitle;
            RecentEntryId = fresh.RecentEntryId;
            Artist = fresh.Artist;
            Playlist = fresh.Playlist;
            Like = fresh.Like;
            IsUnavailable = fresh.IsUnavailable;
            OnPropertyChanged(nameof(Artist));
            OnPropertyChanged(nameof(Playlist));
            OnPropertyChanged(nameof(Like));

            var previous = Album;
            Album = fresh.Album;
            OnPropertyChanged(nameof(Album));

            bool artIdentityChanged = previous?.SourceId != Album?.SourceId
                                   || previous?.Id != Album?.Id
                                   || previous?.ArtUri != Album?.ArtUri;
            if (!artIdentityChanged) return;

            // Same rule as AlbumTileViewModel.UpdateAlbum: drop the stale bitmap and invalidate
            // any in-flight load, but only start a new one if this tile is actually on screen -
            // an off-screen tile being refreshed by a crawl publish must not become a download.
            _artGeneration++;
            _loadInFlight = false;
            ArtBitmap = null;
            if (!_artSuspended && Lanternfish.Playback.AppForegroundState.IsForeground && _isRealized && Album != null) _ = LoadArtAsync();
        }

        public void EnsureArtLoaded()
        {
            _isRealized = true;
            if (_artSuspended || !Lanternfish.Playback.AppForegroundState.IsForeground ||
                Album == null || ArtBitmap != null || _loadInFlight) return;
            _ = LoadArtAsync();
        }

        public void ReleaseArt()
        {
            _isRealized = false;
            DropBitmap();
        }

        internal void SuspendArt()
        {
            _artSuspended = true;
            DropBitmap();
        }

        internal void ResumeArt()
        {
            _artSuspended = false;
            if (_isRealized) EnsureArtLoaded();
        }

        private void DropBitmap()
        {
            _artGeneration++;
            _loadInFlight = false;
            ArtBitmap = null;
        }

        private async Task LoadArtAsync()
        {
            var album = Album;
            if (album == null) return;

            int generation = _artGeneration;
            _loadInFlight = true;
            try
            {
                var artCache = ((App)Windows.UI.Xaml.Application.Current).ArtCache;
                var bitmap = await artCache.GetAsync(album.ArtUri, Core.ArtCache.GridDecodeCap, album.SourceId, album.Id);

                if (generation != _artGeneration) return;
                if (ReferenceEquals(Album, album)) ArtBitmap = bitmap;
            }
            catch
            {
                // No art this time - the monogram plate underneath covers it.
            }
            finally
            {
                if (generation == _artGeneration) _loadInFlight = false;
            }
        }
    }
}
