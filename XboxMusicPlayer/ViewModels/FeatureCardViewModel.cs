using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;
using Lanternfish.Personal;

namespace Lanternfish.ViewModels
{
    /// <summary>Which of the two states the card is in - see <see cref="FeatureCardViewModel"/>.</summary>
    public enum FeatureCardMode
    {
        /// <summary>"Pick up where you left off" - the default whenever there is something to pick up.</summary>
        Resume,

        /// <summary>"Try something new" - first launch, a fresh library, or the player pressed the reroll button.</summary>
        Discover,
    }

    /// <summary>
    /// Phase I (design/ui-plan-home-i.html) - the 148 epx card above Home's shelves, and the
    /// reason Home is worth landing on: the whole point of decision 1 is that <b>pressing A on a
    /// cold launch starts music</b>, so this card's primary button is Home's first focus.
    ///
    /// ================= WHAT "RESUME" CAN HONESTLY MEAN =================
    /// ⚠ Nothing in this app persists a playback position, and RecentEntry is recorded PER
    /// CONTAINER, never per track (its own header explains why - the personal-library store
    /// rewrites the whole document per mutation, so a per-track write would rewrite it once a
    /// song, forever). The spec's mockup draws "▶ Resume — track 4"; that string is only
    /// truthful while a queue is actually loaded in this process. So:
    ///
    ///   - a live queue          -> "Resume — track N", and the action is a bare Play()
    ///   - otherwise, history    -> "Play", and the action starts the album from its first track
    ///
    /// Saying "Resume" over a cold start would promise a position the app does not store. The
    /// button text is derived, not decorative.
    ///
    /// ================= WHY ALBUMS ONLY =================
    /// The card is album-shaped by construction (square art, "Artist · Year · N tracks"), so the
    /// Resume state resolves the most recent ALBUM history row. A history row that is a playlist,
    /// an artist or Liked Songs is represented by the Recently played shelf immediately below,
    /// which renders all four kinds - rather than by a card that would have to grow a second
    /// layout. Documented as a deviation from the mockup, which only ever draws an album.
    ///
    /// ================= THE DISCOVER PICK =================
    /// HANDOFF's rule: "not in the recent 12 and was added a while ago", showing the reason on
    /// the card. Both halves are answerable from what is already persisted.
    ///
    /// ⚠ The mockup's second reason line reads "Never played" and this deliberately does NOT say
    /// that. The history caps at 12 rows, so "this has never been played" is not knowable - only
    /// "it is not in the last 12 things you played" is. The card says <b>"Not played recently"</b>,
    /// which is exactly the claim the data supports. Same discipline as
    /// HomeViewModel.BuildRecentlyAddedTiles excluding albums with no DateCreated rather than
    /// sorting them last: a shelf (or a card) that tells a small lie is worse than one that says
    /// slightly less.
    /// </summary>
    public sealed partial class FeatureCardViewModel : ObservableObject
    {
        /// <summary>
        /// How old an album has to be before "added a while ago" is a fair description. Thirty
        /// days is long enough that the Recently added shelf has stopped showing it, which is the
        /// real requirement - the card should not suggest what the shelf below is already
        /// offering.
        /// </summary>
        private static readonly TimeSpan DiscoverMinimumAge = TimeSpan.FromDays(30);

        /// <summary>
        /// The discover pick is drawn from the oldest N candidates rather than from the single
        /// oldest, so pressing "Something else" actually produces something else on a library
        /// where one album is decisively the oldest.
        /// </summary>
        private const int DiscoverPoolSize = 60;

        private readonly Random _random = new();

        [ObservableProperty]
        private FeatureCardMode mode = FeatureCardMode.Resume;

        /// <summary>False when the library has nothing to feature at all - the card collapses and Home falls back to its empty state.</summary>
        [ObservableProperty]
        private bool hasContent;

        [ObservableProperty]
        private string eyebrow = string.Empty;

        [ObservableProperty]
        private string title = string.Empty;

        [ObservableProperty]
        private string subtitle = string.Empty;

        /// <summary>The primary button's label - "Resume — track N", "Play". See the type header for why this is derived rather than fixed.</summary>
        [ObservableProperty]
        private string primaryActionText = "Play";

        /// <summary>Discover only: why this album was picked. A random album with no reason attached is just noise (spec).</summary>
        [ObservableProperty]
        private string? reasonLine;

        [ObservableProperty]
        private string? reasonSubline;

        [ObservableProperty]
        private BitmapImage? artBitmap;

        /// <summary>
        /// The album the card's buttons act on. Null only when <see cref="HasContent"/> is false.
        ///
        /// Observable, not a plain auto-property: the quality tag binds through it, and HomePage
        /// drives the ambient art bed off this exact signal so the bed and the card can never
        /// disagree about what Home is currently about.
        /// </summary>
        public Album? Album
        {
            get => album;
            private set
            {
                if (!SetProperty(ref album, value)) return;
                // ⚠ FOUND ON A REAL RENDER: ArtBitmap existed and was bound, and nothing ever
                // assigned it - the card sat on its monogram plate forever while the shelf tile
                // directly below it showed the same album's real cover. Art loading hangs off the
                // album changing rather than off Refresh, so the ~once-a-second rebuilds during a
                // crawl (which mostly re-resolve the SAME album) cost nothing.
                if (!_artSuspended) _ = LoadArtAsync(value);
            }
        }

        private Album? album;

        // Guards an out-of-order finish: two loads in flight, the first slower, would otherwise
        // leave the card showing the previous album's cover. Same shape as ShelfTileViewModel's.
        private int _artGeneration;

        private bool _artSuspended;

        internal void SuspendArt()
        {
            _artSuspended = true;
            _artGeneration++;
            ArtBitmap = null;
        }

        internal void ResumeArt()
        {
            if (!_artSuspended) return;
            _artSuspended = false;
            _ = LoadArtAsync(Album);
        }

        private async System.Threading.Tasks.Task LoadArtAsync(Album? target)
        {
            int generation = ++_artGeneration;
            if (target?.ArtUri == null)
            {
                ArtBitmap = null;
                return;
            }

            try
            {
                // GridDecodeCap (300), not the 1080 now-playing cap: the card's plate is 148 epx,
                // so the grid cap is already generous, and it is the variant every album in the
                // library is most likely to have on disk already from the shelves.
                // Null-checked rather than cast: a headless host has no App, the same reason
                // HomeViewModel's _app and _dispatcher are nullable.
                if (Windows.UI.Xaml.Application.Current is not App app) return;
                var bitmap = await app.ArtCache.GetAsync(target.ArtUri, Core.ArtCache.GridDecodeCap, target.SourceId, target.Id);
                if (generation != _artGeneration) return;
                ArtBitmap = bitmap;
            }
            catch (Exception)
            {
                // The monogram plate underneath is the designed fallback, so a failed decode has
                // a correct visual answer already. Nothing for the player to act on.
                if (generation == _artGeneration) ArtBitmap = null;
            }
        }

        /// <summary>True when the primary action is a bare Play() on an already-loaded queue rather than starting <see cref="Album"/> from its first track.</summary>
        public bool ResumesLiveQueue { get; private set; }

        // Convenience for XAML visibility, since the two states differ by more than text. Both
        // directions are exposed because UWP has no inverting converter here and adding one for a
        // single call site is worse than a second computed property.
        public bool IsDiscover => Mode == FeatureCardMode.Discover;

        public bool IsResume => Mode == FeatureCardMode.Resume;

        partial void OnModeChanged(FeatureCardMode value)
        {
            OnPropertyChanged(nameof(IsDiscover));
            OnPropertyChanged(nameof(IsResume));
        }

        /// <summary>
        /// Set when the player presses "Try something new". Sticky for the life of this
        /// view-model - i.e. until Home is left and re-entered - so a rebuild triggered by a
        /// crawl publishing a page cannot silently snap the card back to Resume under the
        /// player's thumb. Same reasoning as HomeViewModel's frozen sample.
        /// </summary>
        private bool _discoverRequested;

        /// <summary>The keys the discover state has already offered this visit, so "Something else" does not offer the same album twice in a row.</summary>
        private readonly HashSet<string> _discoverSeen = new(StringComparer.Ordinal);

        private string? _discoverKey;

        /// <summary>Switches to the discover state, or rerolls it if already there.</summary>
        public void RequestDiscover()
        {
            _discoverRequested = true;
            _discoverKey = null; // force a fresh pick on the next Refresh
        }

        /// <summary>
        /// Back to "pick up where you left off".
        ///
        /// ⚠ NOT IN THE APPROVED MOCKUP, and added because using it showed the gap (Noah,
        /// 2026-08-09): the spec gives the discover state a reroll ("Something else") and no way
        /// home, so once you pressed "Try something new" the only route back to your own listening
        /// was to leave Home and re-enter it. A one-way door on the screen's headline control.
        /// </summary>
        public void ReturnToResume()
        {
            _discoverRequested = false;
            _discoverKey = null;
        }

        /// <summary>
        /// True when the card is showing a discover pick AND there is a resume state to go back
        /// to. False on a fresh library, where discover is not a detour but the only thing the
        /// card can be - offering "where you left off" there would be a button to nowhere.
        /// </summary>
        [ObservableProperty]
        private bool canReturnToResume;

        /// <summary>
        /// Recomputes the card from the live index, the history, and the engine's current queue.
        /// Called from HomeViewModel.Rebuild, so it runs on the same coalesced cadence as the
        /// shelves rather than on its own timer.
        /// </summary>
        /// <param name="albumsByKey">The merged index, already built once per rebuild by the caller.</param>
        public void Refresh(
            IReadOnlyList<RecentEntry> recents,
            Dictionary<string, Album> albumsByKey,
            Track? currentTrack,
            int currentQueueIndex,
            bool isActivelyPlaying = false)
        {
            // Resolved BEFORE deciding which state to show, because the answer is needed twice:
            // it picks the resume state, and - when the player has stepped into discover - it is
            // also what decides whether "where you left off" is a real place to go back to.
            var (resumeAlbum, resumeIsLive) = FindResumeAlbum(recents, albumsByKey, currentTrack);

            // ⚠ Added 2026-08-15 (Noah): a live queue that is actually PLAYING right now is not a
            // "pick up where you left off" - there's nothing to pick up, it's already going. That
            // label is only honest for a live queue that's PAUSED (the literal resume case) or for
            // history with no live queue at all (start it fresh). So a resume candidate that is
            // both live AND playing is treated as "nothing to resume" here and falls through to
            // Discover instead, same as an empty history would.
            bool suppressBecauseAlreadyPlaying = resumeIsLive && isActivelyPlaying;
            string? livePlayingKey = suppressBecauseAlreadyPlaying && currentTrack != null
                ? AlbumKey.ForAlbum(currentTrack.Artist, currentTrack.Album)
                : null;

            if (!_discoverRequested && !suppressBecauseAlreadyPlaying && resumeAlbum != null)
            {
                BuildResume(resumeAlbum, resumeIsLive, currentQueueIndex);
                CanReturnToResume = false;
                return;
            }

            if (TryBuildDiscover(recents, albumsByKey, livePlayingKey))
            {
                CanReturnToResume = _discoverRequested && !suppressBecauseAlreadyPlaying && resumeAlbum != null;
                return;
            }

            // Discover found nothing else to offer (a tiny library where the playing album is
            // everything there is). Falling back to the live Resume card is a better answer than
            // an empty one even though the label is slightly off in this corner case - collapsing
            // entirely would be worse.
            if (suppressBecauseAlreadyPlaying && resumeAlbum != null)
            {
                BuildResume(resumeAlbum, resumeIsLive, currentQueueIndex);
                CanReturnToResume = false;
                return;
            }

            // Nothing indexed yet. Collapse rather than showing a card with no album behind it -
            // Home's own empty state is the right thing to be looking at in that case.
            HasContent = false;
            CanReturnToResume = false;
            Album = null;
        }

        private (Album? Album, bool IsLive) FindResumeAlbum(
            IReadOnlyList<RecentEntry> recents,
            Dictionary<string, Album> albumsByKey,
            Track? currentTrack)
        {
            // A queue loaded in this process is the strongest form of "where you left off", and
            // the only one that can name a track number honestly.
            if (currentTrack != null
                && albumsByKey.TryGetValue(AlbumKey.ForAlbum(currentTrack.Artist, currentTrack.Album), out var playing))
            {
                return (playing, true);
            }

            foreach (var recent in recents)
            {
                if (recent.Kind != RecentKind.Album) continue; // see the type header - albums only
                if (albumsByKey.TryGetValue(recent.ContainerKey, out var album)) return (album, false);
            }

            return (null, false);
        }

        private void BuildResume(Album album, bool live, int currentQueueIndex)
        {
            Mode = FeatureCardMode.Resume;
            HasContent = true;
            Album = album;
            ResumesLiveQueue = live;
            Eyebrow = "Pick up where you left off";
            Title = album.Title;
            Subtitle = DescribeAlbum(album);
            PrimaryActionText = live && currentQueueIndex >= 0
                ? "▶  Resume — track " + (currentQueueIndex + 1)
                : "▶  Play";
            ReasonLine = null;
            ReasonSubline = null;
        }

        private bool TryBuildDiscover(IReadOnlyList<RecentEntry> recents, Dictionary<string, Album> albumsByKey, string? excludeKey = null)
        {
            // Already holding a pick that still resolves: keep it. A crawl publishes about once a
            // second and every publish calls Refresh; re-picking on each would reshuffle the card
            // under the player's thumb, which is the same failure the frozen sample exists to
            // avoid one row further down the screen.
            //
            // The one exception is excludeKey: if the held pick is the album that just started
            // playing (the player picked "Try something new" and then pressed Play on it), keep
            // showing what's IN the card - it's still a legitimate discover pick, just now also
            // the live queue. Refresh's own suppressBecauseAlreadyPlaying only reaches this method
            // when the RESUME state would have been the confusing one; a held discover pick is
            // exempt from its own exclusion.
            if (_discoverKey != null && albumsByKey.TryGetValue(_discoverKey, out var held))
            {
                HasContent = true;
                Album = held;
                Title = held.Title;
                Subtitle = DescribeAlbum(held);
                return true;
            }

            var recentKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var recent in recents)
            {
                if (recent.Kind == RecentKind.Album) recentKeys.Add(recent.ContainerKey);
            }
            // Belt-and-suspenders alongside recentKeys (Noah, 2026-08-15: "make sure it's not
            // showing what is now playing") - a track that just started may not have landed in
            // the personal-library history yet, so the live album's key is excluded explicitly
            // rather than trusting recents to have caught up.
            if (excludeKey != null) recentKeys.Add(excludeKey);

            var cutoff = DateTimeOffset.UtcNow - DiscoverMinimumAge;
            var aged = new List<KeyValuePair<string, Album>>();
            var anyEligible = new List<KeyValuePair<string, Album>>();

            foreach (var pair in albumsByKey)
            {
                if (recentKeys.Contains(pair.Key)) continue;
                anyEligible.Add(pair);
                if (pair.Value.DateCreated.HasValue && pair.Value.DateCreated.Value <= cutoff) aged.Add(pair);
            }

            // Prefer albums that have actually been sitting there a while; fall back to anything
            // outside the history when no source reports DateCreated (Subsonic/Jellyfin/Emby all
            // may leave it null - see Album.DateCreated's own note). The fallback drops the
            // "Added N ago" line rather than inventing one.
            var pool = aged.Count > 0 ? aged : anyEligible;
            if (pool.Count == 0) return false;

            if (aged.Count > 0)
            {
                pool.Sort((a, b) => a.Value.DateCreated!.Value.CompareTo(b.Value.DateCreated!.Value));
                if (pool.Count > DiscoverPoolSize) pool = pool.GetRange(0, DiscoverPoolSize);
            }

            var pick = ChooseUnseen(pool);

            Mode = FeatureCardMode.Discover;
            HasContent = true;
            _discoverKey = pick.Key;
            _discoverSeen.Add(pick.Key);
            Album = pick.Value;
            ResumesLiveQueue = false;
            Eyebrow = "Try something new";
            Title = pick.Value.Title;
            Subtitle = DescribeAlbum(pick.Value);
            PrimaryActionText = "▶  Play";
            ReasonLine = pick.Value.DateCreated.HasValue ? "Added " + DescribeAge(pick.Value.DateCreated.Value) : "From your library";
            // ⚠ Not "Never played" - see the type header. The history is 12 rows deep, so this is
            // the strongest claim the stored data supports.
            ReasonSubline = "Not played recently";
            return true;
        }

        private KeyValuePair<string, Album> ChooseUnseen(List<KeyValuePair<string, Album>> pool)
        {
            // One pass looking for something not yet offered this visit; if the pool is exhausted
            // (a tiny library), forget what has been seen and start over rather than refusing to
            // reroll - a button that does nothing is worse than a repeat.
            for (int attempt = 0; attempt < pool.Count; attempt++)
            {
                var candidate = pool[_random.Next(pool.Count)];
                if (!_discoverSeen.Contains(candidate.Key)) return candidate;
            }
            _discoverSeen.Clear();
            return pool[_random.Next(pool.Count)];
        }

        /// <summary>"Artist · 2019 · 11 tracks", skipping whatever a source didn't report rather than printing a placeholder.</summary>
        private static string DescribeAlbum(Album album)
        {
            var parts = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(album.Artist)) parts.Add(album.Artist);
            if (album.Year.HasValue && album.Year.Value > 0) parts.Add(album.Year.Value.ToString());
            if (album.TrackCount > 0) parts.Add(album.TrackCount == 1 ? "1 track" : album.TrackCount + " tracks");
            return string.Join("  ·  ", parts);
        }

        /// <summary>
        /// "8 months ago" / "3 years ago" / "6 weeks ago". Coarse on purpose: the line exists to
        /// justify the pick at ten feet, not to be a timestamp, and a coarse unit is also the
        /// honest resolution for a DateCreated that means "when this file landed on this server".
        /// </summary>
        private static string DescribeAge(DateTimeOffset added)
        {
            double days = (DateTimeOffset.UtcNow - added).TotalDays;
            if (days >= 730) return (int)(days / 365) + " years ago";
            if (days >= 365) return "a year ago";
            if (days >= 60) return (int)(days / 30) + " months ago";
            if (days >= 30) return "a month ago";
            if (days >= 14) return (int)(days / 7) + " weeks ago";
            return "recently";
        }
    }
}
