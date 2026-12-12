using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Core;
using Lanternfish.Core.Models;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase 7a - one GridView tile's view-model. Exists as a thin per-item wrapper (rather
    /// than binding the GridView directly to Album, plain data) for exactly one reason: art
    /// has to load asynchronously through ArtCache, and a wrapper with its own observable
    /// ArtBitmap property is the simplest correct way to do that against x:Bind/{Binding}
    /// without hand-rolling GridView.ContainerContentChanging + container-reuse-race guards
    /// in code-behind - each wrapper has its own lifecycle, so there's no container-recycling
    /// race to guard against the way there would be with a virtualization-phase approach.
    ///
    /// Construction MUST happen on the UI thread - ArtCache.GetAsync's own header requires it
    /// (BitmapImage is a XAML DependencyObject). LibraryViewModel.Rebuild only ever runs
    /// inside MusicLibrary's RunOnUiAsync-driven CollectionChanged handlers, so that holds.
    /// </summary>
    public sealed partial class AlbumTileViewModel : ObservableObject
    {
        public Album Album { get; private set; }

        public string Title => Album.Title;
        public string Artist => Album.Artist;

        [ObservableProperty]
        private BitmapImage? artBitmap;

        // Realization state, driven by the host GridView's ContainerContentChanging (see
        // EnsureArtLoaded/ReleaseArt). _artGeneration invalidates an in-flight load whose
        // tile has since been recycled or rebound, so a late reply can never assign a
        // bitmap onto a tile that no longer wants one.
        private bool _isRealized;
        private bool _artSuspended;
        private bool _loadInFlight;
        private int _artGeneration;

        public AlbumTileViewModel(Album album)
        {
            Album = album;
        }

        /// <summary>
        /// Called when this tile's container is realized. Art loading hangs off realization
        /// rather than construction, and that distinction is the whole ballgame at scale:
        /// LibraryViewModel.ReconcileAlbums creates one of these per album in the LIBRARY,
        /// not per visible tile, so a constructor-triggered load meant a 20,000-album
        /// library started 20,000 downloads and held 20,000 decoded 300px bitmaps - about
        /// 7 GB, against an Xbox ceiling that terminates rather than throttles. Container
        /// virtualization does not help there, because it bounds CONTAINERS and nothing
        /// bounded view-models.
        ///
        /// Idempotent, and cheap to call repeatedly - a container that gets re-realized
        /// while its bitmap is still held does nothing here. An ArtCache memory-tier hit
        /// completes synchronously (its GetAsync returns an already-completed task on that
        /// path), so a tile scrolled back into view repaints without a placeholder flash.
        /// </summary>
        public void EnsureArtLoaded()
        {
            _isRealized = true;
            if (_artSuspended || !Lanternfish.Playback.AppForegroundState.IsForeground ||
                ArtBitmap != null || _loadInFlight) return;
            _ = LoadArtAsync();
        }

        /// <summary>
        /// Called when this tile's container goes to the recycle queue. Dropping the
        /// reference is what actually frees the decoded pixels - ArtCache evicting its own
        /// dictionary entry frees nothing while a view-model still holds the BitmapImage,
        /// which is why ArtCache's memory cap had no authority over peak memory before this.
        /// </summary>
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
            _artGeneration++;   // any in-flight load is now stale
            _loadInFlight = false;
            ArtBitmap = null;
        }

        /// <summary>
        /// Rebinds this SAME wrapper to an updated Album with the same Id (a re-merge can
        /// change Sources[]/quality hints without changing identity) - notifies every
        /// Album-derived binding, and only re-fetches art if the art identity actually
        /// changed (the common case - a re-merge rarely changes which copy's art is shown).
        /// </summary>
        public void UpdateAlbum(Album album)
        {
            bool artIdentityChanged = Album.SourceId != album.SourceId || Album.Id != album.Id || Album.ArtUri != album.ArtUri;
            Album = album;
            OnPropertyChanged(nameof(Album));
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Artist));

            if (!artIdentityChanged) return;

            // The art this tile is holding now belongs to a different image. Drop it and
            // invalidate any in-flight load, but only start a new one if this tile is
            // actually on screen - an off-screen wrapper being re-merged must not become a
            // download, which is the same rule EnsureArtLoaded exists to enforce.
            _artGeneration++;
            _loadInFlight = false;
            ArtBitmap = null;
            if (!_artSuspended && Lanternfish.Playback.AppForegroundState.IsForeground && _isRealized) _ = LoadArtAsync();
        }

        private async Task LoadArtAsync()
        {
            var album = Album;
            int generation = _artGeneration;
            _loadInFlight = true;
            try
            {
                var artCache = ((App)Windows.UI.Xaml.Application.Current).ArtCache;
                var bitmap = await artCache.GetAsync(album.ArtUri, Core.ArtCache.GridDecodeCap, album.SourceId, album.Id);

                // Recycled or rebound while this was in flight - the reply belongs to a tile
                // that no longer exists in that form, so assigning it would both show the
                // wrong art and resurrect a bitmap ReleaseArt just freed.
                if (generation != _artGeneration) return;
                if (ReferenceEquals(Album, album)) ArtBitmap = bitmap;
            }
            catch
            {
                // No art this time - the tile's monogram placeholder (bound off Title) covers it.
            }
            finally
            {
                if (generation == _artGeneration) _loadInFlight = false;
            }
        }
    }
}
