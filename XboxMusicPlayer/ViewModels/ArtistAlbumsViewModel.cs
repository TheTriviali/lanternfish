using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;

namespace Lanternfish.ViewModels
{
    /// <summary>Which body ArtistPage is showing - the ONLY thing that decides it, same one-enum
    /// rule LibraryViewModel's BrowseCategory documents (CLAUDE.md's "two peer fields is the
    /// hazard, not two levels" note). No second field anywhere on this view-model may also gate
    /// content visibility.</summary>
    public enum ArtistSubcategory
    {
        Albums,
        Tracks,
    }

    /// <summary>One row in ArtistPage's Tracks list - a TrackRowViewModel plus the album-group
    /// header info a flat multi-album list needs (AlbumPage's DiscHeaderText grouping, one level
    /// up: there the groups are discs of one album, here they're albums of one artist).</summary>
    public sealed class ArtistTrackRowViewModel
    {
        public TrackRowViewModel Row { get; }
        public bool StartsAlbumGroup { get; }
        public string AlbumHeaderText { get; }

        public ArtistTrackRowViewModel(TrackRowViewModel row, bool startsAlbumGroup, string albumHeaderText)
        {
            Row = row;
            StartsAlbumGroup = startsAlbumGroup;
            AlbumHeaderText = albumHeaderText;
        }

        // Flattened pass-throughs so the DataTemplate can bind directly against this row
        // without a nested {Binding Row.X} path for every field.
        public Track Primary => Row.Primary;
        public string TrackNumberText => Row.TrackNumberText;
        public string Title => Row.Title;
        public string DurationText => Row.DurationText;
        public string QualityText => Row.QualityText;
    }

    /// <summary>
    /// Phase C - ArtistPage's view-model. Takes a static ArtistSummary snapshot (the same
    /// object LibraryViewModel.DisplayedArtists just handed BrowsePage as a nav parameter,
    /// exactly the way an Album flows from BrowsePage into AlbumPage today) and projects its
    /// Albums into the same AlbumTileViewModel wrapper the Albums-mode grid uses - so
    /// ArtistPage's grid is genuinely the same tile type/art-loading discipline, not a
    /// parallel implementation.
    ///
    /// Artist membership is a point-in-time snapshot. Catalog readiness only gates
    /// resuming interrupted work. A re-merge must not change membership mid-browse.
    ///
    /// Extended 2026-08-16 (Noah - "we need to make [Artist] good and finished") with a hero
    /// art thumbnail, an album sort mode, and a lazily-loaded Tracks body. Two things on the
    /// original ROADMAP wishlist are deliberately NOT here, same "no cheap data, don't fake it"
    /// standard ROADMAP's own "Similar albums" rejection already uses:
    ///   - "Top tracks" - no source exposes play counts/popularity, so there is nothing honest
    ///     to rank by. Tracks (below) is the substitute, same shape as "More by this artist"
    ///     substituting for "Similar albums" - real data, not a fake ranking.
    ///   - "Appears-on" (guest spots on other artists' albums) - would mean scanning every
    ///     track of every album in the WHOLE library for a matching Track.Artist, which is
    ///     exactly the "no cheap index" case PHILOSOPHY.md's stale-while-revalidate design
    ///     exists to avoid paying per screen-open. Needs a real index if it's ever built, not a
    ///     linear scan from this page.
    ///   - True album-type grouping (Album vs EP vs Single vs Compilation) needs a ReleaseType
    ///     field no IMusicSource reports today - an interface-contract change per CLAUDE.md's
    ///     IMusicSource bar, not a frontend-only addition. Not attempted here.
    /// </summary>
    public sealed partial class ArtistAlbumsViewModel : ObservableObject, IDisposable
    {
        private readonly MusicLibrary _library;
        private readonly List<Album> _sortedAlphabetical;
        private readonly List<Album> _sortedRecentlyAdded;
        private readonly CatalogViewLifetime _lifetime;
        private int _nextAlbum;
        private string? _lastTrackError;
        private bool _infoLoaded;
        private Uri? _photoUri;

        public string ArtistName { get; }
        public string Monogram { get; }
        public ObservableCollection<AlbumTileViewModel> Albums { get; } = new();
        public ObservableCollection<ArtistTrackRowViewModel> Tracks { get; } = new();

        /// <summary>
        /// The one representative album both the hero thumbnail (LoadArtAsync) and the page's
        /// AmbientArtBedControl derive from - the first alphabetical album, decided ONCE here so
        /// the bed can never disagree with the hero art. The bed does its own art-cache fetch at
        /// its own 24 px cap by design; this property is an album reference, not a second art
        /// path. Null when the artist has no albums at all.
        /// </summary>
        public Album? HeroAlbum { get; }

        /// <summary>
        /// The snapshot this page was navigated with. Kept (Phase G) so "play this artist" can
        /// record a Recently-played entry keyed on ArtistSummary.ArtistKey - the SAME key
        /// ArtistGrouping hands back when Home resolves that row. Deriving the key from
        /// <see cref="ArtistName"/> instead would re-normalize a display string and is exactly
        /// the divergence RecentPlayRecorder exists to prevent.
        /// </summary>
        public ArtistSummary Artist { get; }

        [ObservableProperty]
        private BitmapImage? artBitmap;

        [ObservableProperty]
        private string factsText = string.Empty;

        /// <summary>
        /// R4. The artist's biography, when a source has one. Empty string rather than null -
        /// this binds to a TextBlock, and a null crossing the WinRT boundary throws (CLAUDE.md).
        /// </summary>
        [ObservableProperty]
        private string biographyText = string.Empty;

        /// <summary>R4. "Rock · Metal" or empty. Same non-null rule as BiographyText.</summary>
        [ObservableProperty]
        private string genresText = string.Empty;

        /// <summary>
        /// R4. The artist's own photo when a source has one, replacing the first-album cover in
        /// the hero slot. Null leaves <see cref="ArtBitmap"/> showing, which is exactly the
        /// pre-R3 behavior - a local-only artist is unchanged, by design.
        /// </summary>
        [ObservableProperty]
        private BitmapImage? artistPhoto;

        /// <summary>
        /// Whether the info panel has anything to paint. Bound to the panel's Visibility so an
        /// artist nobody has detail for shows no empty box - see ArtistInfo.HasAnything.
        /// </summary>
        [ObservableProperty]
        private bool hasArtistInfo;

        [ObservableProperty]
        private AlbumSortMode sortMode = AlbumSortMode.Alphabetical;

        [ObservableProperty]
        private ArtistSubcategory subcategory = ArtistSubcategory.Albums;

        [ObservableProperty]
        private bool isTracksLoading;

        [ObservableProperty]
        private string? tracksErrorText;

        public ArtistAlbumsViewModel(MusicLibrary library, ArtistSummary artist)
        {
            _library = library;
            Artist = artist;
            ArtistName = artist.Name;
            Monogram = string.IsNullOrWhiteSpace(artist.Name) ? "?" : artist.Name.Substring(0, 1).ToUpperInvariant();

            // Same tiebreak discipline as every sort elsewhere in this app (LibraryViewModel's
            // own header) - without it, equal-comparing albums (same title, or same/no date)
            // have no stable order.
            _sortedAlphabetical = artist.Albums
                .OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.Id, StringComparer.Ordinal)
                .ToList();
            _sortedRecentlyAdded = artist.Albums
                .OrderByDescending(a => a.DateCreated ?? DateTimeOffset.MinValue)
                .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.Id, StringComparer.Ordinal)
                .ToList();

            RebuildFacts();
            HeroAlbum = _sortedAlphabetical.FirstOrDefault();
            ApplySortMode();
            _lifetime = new CatalogViewLifetime(library, Suspend, Resume);
        }

        private void Suspend()
        {
            ArtBitmap = null;
            ArtistPhoto = null;
            IsTracksLoading = false;
            foreach (var tile in Albums) tile.SuspendArt();
        }

        private void Resume()
        {
            _ = LoadArtAsync();
            _ = LoadArtistInfoAsync();
            foreach (var tile in Albums) tile.ResumeArt();
            TryLoadTracks();
        }

        partial void OnSortModeChanged(AlbumSortMode value) => ApplySortMode();

        partial void OnSubcategoryChanged(ArtistSubcategory value) => TryLoadTracks();

        private void TryLoadTracks()
        {
            if (!_lifetime.IsActive || Subcategory != ArtistSubcategory.Tracks || IsTracksLoading) return;
            if (_nextAlbum < _sortedAlphabetical.Count) _ = LoadTracksAsync(_lifetime.Token);
            else if (Tracks.Count == 0 && TracksErrorText == null) TracksErrorText = "No tracks found.";
        }

        private void ApplySortMode()
        {
            var source = SortMode == AlbumSortMode.RecentlyAdded ? _sortedRecentlyAdded : _sortedAlphabetical;

            // R6 fix (2026-08-16) - this used to Clear() the bound collection under a comment
            // claiming it "reconciled in place", which it did not: Clear() raises a Reset,
            // which drops every GridView container and the gamepad focus riding on one
            // (CLAUDE.md's "distrust a comment that asserts a rule doesn't apply here" entry is
            // this exact bug). AlbumTileReconciler was extracted from LibraryViewModel's own
            // ReconcileAlbums specifically so this page could share the real Remove/Insert/Move
            // algorithm instead of a second hand-rolled copy - see that file's header. A
            // sort-mode switch never changes which albums are present, only their order, so in
            // practice this is Move-only and every tile - and its already-loaded art - survives.
            AlbumTileReconciler.Reconcile(Albums, source);
        }

        private void RebuildFacts()
        {
            int trackTotal = Artist.Albums.Sum(a => a.TrackCount);
            var parts = new List<string>
            {
                Artist.AlbumCount == 1 ? "1 album" : $"{Artist.AlbumCount} albums",
            };
            if (trackTotal > 0) parts.Add(trackTotal == 1 ? "1 track" : $"{trackTotal} tracks");
            if (Artist.SourceIds.Count > 1) parts.Add($"{Artist.SourceIds.Count} sources");
            FactsText = string.Join(" · ", parts);
        }

        /// <summary>
        /// One representative image rather than a fabricated collage - <see cref="HeroAlbum"/>'s
        /// own art, same NowPlayingDecodeCap AlbumViewModel's hero image reads (this is
        /// a comparable hero-sized presentation, not a grid tile).
        ///
        /// ⚠ This used to say "no IMusicSource exposes a distinct artist photo", which stopped
        /// being true at R3 (2026-08-16). It is now the FALLBACK: <see cref="LoadArtistInfoAsync"/>
        /// may replace it with a real artist photo, and this album cover is what a local-only
        /// artist - or any artist no source has detail for - still gets. Both run independently
        /// so the slower network lookup never delays the cover that is usually already cached
        /// (CLAUDE.md's independent-async-work rule; this page's own bug history).
        /// </summary>
        public async Task LoadArtAsync()
        {
            var ct = _lifetime.Token;
            if (ct.IsCancellationRequested || HeroAlbum == null) return;
            try
            {
                var artCache = ((App)Windows.UI.Xaml.Application.Current).ArtCache;
                var bitmap = await artCache.GetAsync(HeroAlbum.ArtUri, Core.ArtCache.NowPlayingDecodeCap, HeroAlbum.SourceId, HeroAlbum.Id, ct);
                if (!ct.IsCancellationRequested) ArtBitmap = bitmap;
            }
            catch
            {
                // No art - the page's own monogram placeholder covers it (see ArtistPage.xaml).
            }
        }

        /// <summary>
        /// R3/R4. Asks the artist's own sources for a biography, genres and a real photo, via
        /// MusicLibrary's priority-ordered fan-in. Everything here is decoration: a miss, an
        /// offline server, or a purely local artist all leave the page exactly as it was before
        /// R3 shipped, which is why nothing about this method is awaited by the page's load.
        ///
        /// ⚠ The photo is cached under a synthetic "artist:{key}" item id, never under the
        /// resolved URI - Subsonic's artist image URLs are third-party (last.fm) and the
        /// MediaBrowser ones embed an api_key, so URI-keying would miss on every launch. Same
        /// rule, same reason, as the disk tier's (SourceId, itemId, cap) key.
        /// </summary>
        public async Task LoadArtistInfoAsync()
        {
            var ct = _lifetime.Token;
            if (ct.IsCancellationRequested) return;
            try
            {
                if (!_infoLoaded)
                {
                    var info = await _library.GetArtistInfoAsync(ArtistName, Artist.SourceIds, Core.ArtCache.NowPlayingDecodeCap, ct);
                    if (ct.IsCancellationRequested) return;
                    _infoLoaded = true;
                    if (info == null) return;

                    BiographyText = info.Biography ?? string.Empty;
                    GenresText = info.Genres.Count > 0 ? string.Join(" · ", info.Genres) : string.Empty;
                    HasArtistInfo = !string.IsNullOrWhiteSpace(BiographyText) || !string.IsNullOrWhiteSpace(GenresText);
                    _photoUri = info.ImageUri;
                }

                if (_photoUri != null)
                {
                    var artCache = ((App)Windows.UI.Xaml.Application.Current).ArtCache;
                    var photo = await artCache.GetAsync(_photoUri, Core.ArtCache.NowPlayingDecodeCap, PhotoSourceId, PhotoItemId, ct);
                    if (!ct.IsCancellationRequested) ArtistPhoto = photo;
                }
            }
            catch
            {
                // Decoration only - the hero cover and monogram already cover this page.
            }
        }

        internal string PhotoSourceId => Artist.SourceIds.Count > 0 ? Artist.SourceIds[0] : ArtistName;
        internal string PhotoItemId => "artist:" + Artist.ArtistKey;

        /// <summary>
        /// Flattens every album's resolved tracks (MusicLibrary.ResolveTracksAsync - the same
        /// merge-aware resolution ArtistPlaybackHelper.PlayAllAsync already uses to actually
        /// play this artist, so "what you can play" and "what this list shows" can't drift
        /// apart) into one list, grouped visually by album in the same alphabetical order the
        /// Albums tab uses. A per-album failure is annotated inline rather than failing the
        /// whole list - one bad source shouldn't hide every other album's tracks.
        /// </summary>
        private async Task LoadTracksAsync(CancellationToken ct)
        {
            IsTracksLoading = true;
            try
            {
                // Commit an album at a time. An interrupted request leaves its cursor in
                // place, even if the old source finishes after its replacement.
                while (_nextAlbum < _sortedAlphabetical.Count)
                {
                    if (ct.IsCancellationRequested || Subcategory != ArtistSubcategory.Tracks) return;
                    var album = _sortedAlphabetical[_nextAlbum];
                    IReadOnlyList<TrackMergeResult> resolved;
                    try
                    {
                        resolved = await _library.ResolveTracksAsync(album, ct);
                    }
                    catch (Exception ex)
                    {
                        if (ct.IsCancellationRequested) return;
                        _lastTrackError = ex.Message;
                        _nextAlbum++;
                        continue;
                    }

                    if (ct.IsCancellationRequested) return;
                    bool first = true;
                    foreach (var slot in resolved)
                    {
                        Tracks.Add(new ArtistTrackRowViewModel(new TrackRowViewModel(slot, startsDisc: false), first, album.Title));
                        first = false;
                    }
                    _nextAlbum++;
                }

                if (Tracks.Count == 0)
                    TracksErrorText = _lastTrackError == null ? "No tracks found."
                        : Core.ErrorCodes.Annotate($"Couldn't load tracks: {_lastTrackError}", Core.ErrorCodes.TrackListLoadFailed);
            }
            finally
            {
                if (!ct.IsCancellationRequested) IsTracksLoading = false;
            }
        }

        public void Dispose() => _lifetime.Dispose();
    }
}
