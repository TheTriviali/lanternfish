using System.Collections.Generic;
using System.Threading.Tasks;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Playback;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase C - "play this whole artist" (design doc §02's hint bar: X means Play on an
    /// Artist tile, same as it already does on an Album tile), shared between BrowsePage's
    /// Artists-grid X accelerator and ArtistPage's own X accelerator rather than two copies
    /// of the same resolve-every-album/queue/play sequence. Queues every album's tracks in
    /// the order given (both callers already sort their albums consistently, alphabetically
    /// by title) and starts playback from track 0 of the first - the same "X skips the detail
    /// page" shape BrowsePage.PlayAlbumNow already uses for a single album, one level up.
    /// </summary>
    internal static class ArtistPlaybackHelper
    {
        /// <summary>
        /// shuffle sets PlaybackEngine's own platform-owned shuffle flag before queuing (same
        /// mechanism AlbumPage's Shuffle button uses - see its PlayAlbumAsync) rather than
        /// pre-shuffling this list, so shuffle semantics stay identical everywhere in the app.
        /// </summary>
        public static async Task<(int queued, string? error)> PlayAllAsync(MusicLibrary library, PlaybackEngine engine, IEnumerable<Album> albums, bool shuffle = false)
        {
            var allTracks = new List<TrackMergeResult>();
            foreach (var album in albums)
            {
                allTracks.AddRange(await library.ResolveTracksAsync(album));
            }
            if (allTracks.Count == 0) return (0, "this artist has no tracks");

            engine.Shuffle = shuffle;
            var (queued, error) = await engine.SetQueueAsync(allTracks);
            if (queued > 0) engine.Play();
            return (queued, error);
        }
    }
}
