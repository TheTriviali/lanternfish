using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.UI.Text;
using Windows.UI.Xaml.Media.Imaging;
using Lanternfish.Core;
using Lanternfish.Core.Library;
using Lanternfish.Core.Models;

namespace Lanternfish.ViewModels
{
    /// <summary>One track row, ranked-best-first per TrackListCache.TrackMergeResult - what the track ListView binds to.</summary>
    public sealed partial class TrackRowViewModel : ObservableObject
    {
        public Track Primary { get; }
        public bool HasMultipleSources { get; }

        /// <summary>
        /// R2 render feedback (2026-08-16, Noah: "no highlight or feedback for what song is
        /// playing"). Set by AlbumViewModel from a PlaybackEngine.CurrentTrackChanged
        /// subscription, same pattern SearchTrackRowViewModel's own IsPlaying uses.
        /// </summary>
        [ObservableProperty]
        private bool isPlaying;

        /// <summary>
        /// Full ranked candidate list behind this row (Primary is always Candidates[0] per
        /// TrackMergeResult's own contract) - Phase B (HANDOFF.md) needs this so
        /// AlbumPage's single-track "Play now"/"Play next"/"Add to queue" actions can pass
        /// PlaybackEngine the whole failover list, not just the winner. Previously this
        /// view model discarded everything but Primary.
        /// </summary>
        public IReadOnlyList<Track> Candidates { get; }

        public TrackRowViewModel(TrackMergeResult result, bool startsDisc)
        {
            Primary = result.Primary;
            HasMultipleSources = result.HasMultipleSources;
            Candidates = result.Candidates;
            StartsDisc = startsDisc;
        }

        /// <summary>Reconstructs the TrackMergeResult this row was built from, for callers (AlbumPage) that need to hand the full candidate list to PlaybackEngine.</summary>
        public TrackMergeResult ToMergeResult() => new TrackMergeResult { Primary = Primary, Candidates = Candidates };

        public string TrackNumberText => Primary.TrackNumber?.ToString() ?? "";
        public bool StartsDisc { get; }
        public string DiscHeaderText => $"Disc {Primary.DiscNumber ?? 1}";
        public string Title => Primary.Title;
        public string DurationText => $"{(int)Primary.Duration.TotalMinutes}:{Primary.Duration.Seconds:D2}";

        /// <summary>The §4.3 "24/96"-style quality column - blank (not "0/0") when a source can't report it, per Track.cs's own header on why that's a real unknown.</summary>
        public string QualityText => Primary.BitDepth.HasValue && Primary.SampleRate.HasValue
            ? $"{Primary.BitDepth}/{(Primary.SampleRate.Value / 1000.0):0.#}"
            : string.Empty;
    }

    /// <summary>One source-provenance pill (ui-plan.html's Album screen, §4.7's "N sources" affordance made concrete).</summary>
    public sealed class SourcePillViewModel
    {
        public string DisplayName { get; }
        public bool IsSelected { get; }
        public bool IsOffline { get; }

        // Pre-computed, XAML-bindable display values rather than XAML converters - UWP has
        // no Style.Triggers/DataTrigger the way WPF does, and these are simple enough that a
        // view-model exposing display-ready properties directly is more honest than adding
        // three more one-off IValueConverter classes for a single template.
        public FontWeight NameWeight => IsSelected ? FontWeights.SemiBold : FontWeights.Normal;
        public double DimOpacity => IsOffline ? 0.42 : 1.0;
        public TextDecorations Decorations => IsOffline ? TextDecorations.Strikethrough : TextDecorations.None;
        public Windows.UI.Xaml.Media.Brush BorderBrush { get; }
        public Windows.UI.Xaml.Media.Brush NameBrush { get; }

        public SourcePillViewModel(string displayName, bool isSelected, bool isOffline, Windows.UI.Xaml.Media.Brush selectedBrush, Windows.UI.Xaml.Media.Brush mutedBrush)
        {
            DisplayName = displayName;
            IsSelected = isSelected;
            IsOffline = isOffline;
            BorderBrush = isSelected ? selectedBrush : new Windows.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x38, 0xEA, 0xF2, 0xED));
            NameBrush = isSelected ? selectedBrush : mutedBrush;
        }
    }

    /// <summary>
    /// Phase 7a (see CHANGELOG.md / PHILOSOPHY.md §4.7, §9) - the album-detail page's view-model.
    /// First real caller of TrackListCache.GetMergedTracksAsync (it "has no caller in the real
    /// app yet" per item 8's own status note) - wires it through MusicLibrary.MergeProvenance
    /// (the ranked-candidate lookup item 13 built) and MusicLibrary.TryGetSource (new this
    /// session, purely for this).
    /// </summary>
    public sealed partial class AlbumViewModel : ObservableObject, IDisposable
    {
        private readonly MusicLibrary _library;

        /// <summary>
        /// R2 render feedback (2026-08-16) - null in a headless host, same nullable-optional
        /// pattern MyMusicViewModel/App use elsewhere on this class's siblings. Unsubscribed in Dispose.
        /// </summary>
        private readonly Lanternfish.Playback.PlaybackEngine? _engine;

        /// <summary>
        /// Needed for exactly one reason: marshalling CurrentTrackChanged back to the UI thread -
        /// see OnCurrentTrackChanged. Null in a headless host, same as LibraryViewModel's.
        /// </summary>
        private readonly Windows.UI.Core.CoreDispatcher? _dispatcher;

        private readonly CatalogViewLifetime _lifetime;
        private AlbumMergeResult? _mergeResult;

        public Album Album { get; }
        public ObservableCollection<TrackRowViewModel> Tracks { get; } = new();
        public ObservableCollection<SourcePillViewModel> SourcePills { get; } = new();

        [ObservableProperty]
        private BitmapImage? artBitmap;

        [ObservableProperty]
        private bool isLoading = true;

        [ObservableProperty]
        private string? errorText;

        [ObservableProperty]
        private string albumFactsText = string.Empty;

        [ObservableProperty]
        private string? qualityRollupText;

        public AlbumViewModel(MusicLibrary library, Album album, Lanternfish.Playback.PlaybackEngine? engine = null)
        {
            _library = library;
            Album = album;
            _engine = engine;
            _dispatcher = Windows.UI.Xaml.Window.Current?.Dispatcher;
            AlbumFactsText = SubtitleText;
            _lifetime = new CatalogViewLifetime(library, () => ArtBitmap = null, Resume);
            if (_engine != null) _engine.CurrentTrackChanged += OnCurrentTrackChanged;
            if (_lifetime.IsActive) Resume();
        }

        private void Resume()
        {
            // Independent loads. Keep completed rows and their focus targets across a game.
            var token = _lifetime.Token;
            _ = LoadArtAsync(token);
            if (IsLoading) _ = LoadTracksAsync(token);
            else ApplyNowPlaying();
        }

        /// <summary>
        /// ⚠ MUST MARSHAL - see LibraryViewModel.OnCurrentTrackChanged's header for the full
        /// writeup. Short version: PlaybackEngine raises this from
        /// MediaPlaybackList.CurrentItemChanged on a media-pipeline thread, and setting an
        /// [ObservableProperty] from there constructs a projected WinRT PropertyChangedEventArgs
        /// off its owning thread, which throws HRESULT 0x8001010E and kills the process.
        ///
        /// This page shipped the identical bug in the identical change (2026-08-16's now-playing
        /// highlight) and simply had not been hit yet - Noah found it on the Songs tab first
        /// because that is where he happened to press A. Both were fixed together; do not fix one
        /// of these and leave the other.
        ///
        /// ApplyNowPlaying's OTHER caller (after LoadTracksAsync populates Tracks) is already on
        /// the UI thread, which is why the direct call there is correct and this one is not.
        /// </summary>
        private void OnCurrentTrackChanged(object? sender, EventArgs e)
        {
            if (_dispatcher == null || !Playback.AppForegroundState.IsForeground) return;
            _ = _dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (_lifetime.IsActive) ApplyNowPlaying();
            });
        }

        /// <summary>
        /// Sets every row's IsPlaying by comparing Track.Id to the engine's live CurrentTrack -
        /// called both from the subscription above (playback advances while this page is open)
        /// and once after LoadTracksAsync populates Tracks (the album might already contain
        /// whatever's currently playing the moment it's opened). O(n) over this album's own
        /// track list, never the whole library.
        /// </summary>
        private void ApplyNowPlaying()
        {
            string? currentId = _engine?.CurrentTrack?.Id;
            foreach (var row in Tracks) row.IsPlaying = currentId != null && row.Primary.Id == currentId;
        }

        public string Title => Album.Title;
        public string Artist => Album.Artist;
        public string SubtitleText
        {
            get
            {
                var parts = new List<string>();
                if (Album.Year.HasValue) parts.Add(Album.Year.Value.ToString());
                parts.Add(Album.TrackCount == 1 ? "1 track" : $"{Album.TrackCount} tracks");
                return string.Join(" · ", parts);
            }
        }

        /// <summary>
        /// Independent of LoadTracksAsync, deliberately (see that method's own comment for
        /// why they used to be sequential and what that cost). Art is near-guaranteed to need
        /// a real network fetch on the FIRST open of any album, even one whose grid tile art
        /// is already ArtCache-hit: the grid caches at GridDecodeCap (300px), this page reads
        /// NowPlayingDecodeCap (1080px) - a different decode cap is a different disk-cache
        /// key by design (PHILOSOPHY.md §5.3, CLAUDE.md's art-cache row), so it's always a fresh fetch, never a hit off
        /// the grid's own request.
        /// </summary>
        private async Task LoadArtAsync(CancellationToken ct)
        {
            try
            {
                var artCache = ((App)Windows.UI.Xaml.Application.Current).ArtCache;
                var bitmap = await artCache.GetAsync(Album.ArtUri, Core.ArtCache.NowPlayingDecodeCap, Album.SourceId, Album.Id, ct);
                if (!ct.IsCancellationRequested) ArtBitmap = bitmap;
            }
            catch
            {
                // No art - the page's own placeholder monogram covers it (see AlbumPage.xaml).
            }
        }

        /// <summary>
        /// Was folded into one sequential LoadAsync() that awaited art FIRST, before even
        /// starting the track fetch - meaning every album open stayed behind a spinner for as
        /// long as art took, regardless of whether the track list itself was already sitting
        /// in TrackListCache's disk cache and ready near-instantly (Noah's report: a
        /// noticeable delay before track titles appear, "partially defeats the purpose of
        /// caching"). Art and the track list are unrelated fetches with very different
        /// worst-case latency - see LoadArtAsync's own comment for why art in particular is
        /// close to guaranteed-slow on a first open - so there's no reason for the fast one to
        /// wait on the slow one. ArtBitmap starting null already renders correctly (the page's
        /// monogram placeholder, via AlbumPage.xaml's NullToVisibilityConverter binding), so
        /// letting art arrive later than the track list costs nothing visually.
        /// </summary>
        private async Task LoadTracksAsync(CancellationToken ct)
        {
            try
            {
                // Preserve the navigation snapshot through a canceled fetch. The library
                // drops merge provenance in the background, and pills are built only once.
                if (_mergeResult == null)
                {
                    _mergeResult = _library.MergeProvenance.TryGetValue(Album.Id, out var found)
                        ? found : new AlbumMergeResult { Primary = Album, Candidates = new[] { Album } };
                    BuildSourcePills(_mergeResult);
                }

                var merged = await TrackListCache.GetMergedTracksAsync(_mergeResult, _library.SourcePriorityOrder, _library.TryGetSource, ct);
                if (ct.IsCancellationRequested) return;
                bool hasMultipleDiscs = merged.Any(slot => (slot.Primary.DiscNumber ?? 1) > 1);
                int? previousDisc = null;
                foreach (var slot in merged)
                {
                    int disc = slot.Primary.DiscNumber ?? 1;
                    bool startsDisc = hasMultipleDiscs && previousDisc != disc;
                    Tracks.Add(new TrackRowViewModel(slot, startsDisc));
                    previousDisc = disc;
                }

                var total = TimeSpan.Zero;
                foreach (var slot in merged) total += slot.Primary.Duration;
                AlbumFactsText = total > TimeSpan.Zero
                    ? SubtitleText + " · " + FormatTotalRuntime(total)
                    : SubtitleText;
                QualityRollupText = BuildQualityRollup(merged);
                ApplyNowPlaying(); // this album may already contain whatever's playing right now
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                // Primary's own fetch failing propagates per GetMergedTracksAsync's own
                // documented failure policy - there's genuinely nothing to show, so surface it
                // rather than leaving a silently-empty track list the user can't tell apart
                // from "this album really has zero tracks."
                ErrorText = Core.ErrorCodes.Annotate($"Couldn't load tracks: {ex.Message}", Core.ErrorCodes.TrackListLoadFailed);
            }
            finally
            {
                if (!ct.IsCancellationRequested)
                {
                    _mergeResult = null;
                    IsLoading = false;
                }
            }
        }

        private void BuildSourcePills(AlbumMergeResult mergeResult)
        {
            var offlineSourceIds = new HashSet<string>(
                _library.Sources.Where(s => s.State == LibraryRefreshState.Offline).Select(s => s.SourceId));

            var resources = Windows.UI.Xaml.Application.Current.Resources;
            var selectedBrush = (Windows.UI.Xaml.Media.Brush)resources["TvAccentBrush"];
            var mutedBrush = (Windows.UI.Xaml.Media.Brush)resources["TvInkMutedBrush"];

            foreach (var candidate in mergeResult.Candidates)
            {
                bool isSelected = candidate.SourceId == mergeResult.Primary.SourceId;
                bool isOffline = offlineSourceIds.Contains(candidate.SourceId);
                string quality = candidate.Format.HasValue
                    ? candidate.BitDepth.HasValue && candidate.SampleRate.HasValue
                        ? $"{candidate.Format} {candidate.BitDepth}/{(candidate.SampleRate.Value / 1000.0):0.#}"
                        : candidate.Format.ToString()!
                    : "unknown quality";
                SourcePills.Add(new SourcePillViewModel($"{DisplayNameFor(candidate.SourceId)} · {quality}", isSelected, isOffline, selectedBrush, mutedBrush));
            }
        }

        private string DisplayNameFor(string sourceId)
            => _library.Sources.FirstOrDefault(s => s.SourceId == sourceId)?.DisplayName ?? sourceId;

        private static string FormatTotalRuntime(TimeSpan total)
            => total.TotalHours >= 1
                ? $"{(int)total.TotalHours}h {total.Minutes}m"
                : $"{total.Minutes}m";

        private static string? BuildQualityRollup(IReadOnlyList<TrackMergeResult> tracks)
        {
            var descriptions = new HashSet<string>(StringComparer.Ordinal);
            bool hasUnknown = false;
            foreach (var result in tracks)
            {
                var track = result.Primary;
                if (track.Format == AudioFormat.Unknown)
                {
                    hasUnknown = true;
                    continue;
                }

                string description = track.Format.ToString().ToUpperInvariant();
                if (track.BitDepth.HasValue && track.SampleRate.HasValue)
                {
                    description += $" · {track.BitDepth}-bit / {(track.SampleRate.Value / 1000.0):0.#} kHz";
                }
                descriptions.Add(description);
            }

            if (descriptions.Count == 0) return null;
            return descriptions.Count == 1 && !hasUnknown ? descriptions.First() : "Mixed quality";
        }

        /// <summary>
        /// R2 (2026-08-16) is the first future subscription this class's own header anticipated -
        /// PlaybackEngine.CurrentTrackChanged, an app-lifetime singleton, unsubscribed here exactly
        /// as CLAUDE.md's rule requires (wired to AlbumPage's Unloaded).
        /// </summary>
        public void Dispose()
        {
            _lifetime.Dispose();
            if (_engine != null) _engine.CurrentTrackChanged -= OnCurrentTrackChanged;
        }
    }
}
