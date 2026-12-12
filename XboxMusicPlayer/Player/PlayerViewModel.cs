using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using Windows.Media.Playback;
using Windows.UI.Core;
using Lanternfish.Core.Models;
using Lanternfish.Lyrics;
using Lanternfish.Playback;
using Lanternfish.Player.Logic.Player;
using Lanternfish.ViewModels;

namespace Lanternfish.Player
{
    /// <summary>
    /// Production presentation adapter for Player vNext. Playback remains owned by the
    /// application-lifetime <see cref="PlaybackEngine"/>; this object owns only page-facing
    /// snapshots, reducer state, and subscriptions. The page owns focus and XAML state.
    /// </summary>
    internal sealed class PlayerViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly PlaybackEngine _engine;
        private readonly Core.Library.PersonalLibraryService _personal;
        private readonly LyricsService _lyrics;
        private readonly CoreDispatcher _dispatcher;
        private volatile bool _disposed;
        private volatile int _presentationGeneration;
        private bool _isApplyingVolume;
        private bool _isLiked;
        private double _volume;
        private PlayerSurfaceState _surfaceState = PlayerSurfaceState.Main;
        private Track? _currentTrack;
        private string _titleText = "Nothing playing";
        private string _artistText = string.Empty;
        private string _albumText = string.Empty;
        private string _sourceText = "PLAYER";
        private string _qualityText = string.Empty;
        private string _artMonogram = string.Empty;
        private string _elapsedText = "0:00";
        private string _remainingText = string.Empty;
        private TimeSpan _position;
        private TimeSpan _duration;
        private bool _canSeek;
        private bool _isPlaying;
        private string _queueCountText = "0 tracks";
        private string _lyricsOverlayText = "Start a track to look for lyrics.";
        private string _lyricsOverlayDetailText = string.Empty;
        private int _activeLyricLineIndex = -1;
        private bool _lyricsAreSynced;

        public PlayerViewModel(
            PlaybackEngine engine,
            Core.Library.PersonalLibraryService personal,
            LyricsService lyrics,
            CoreDispatcher dispatcher)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _personal = personal ?? throw new ArgumentNullException(nameof(personal));
            _lyrics = lyrics ?? throw new ArgumentNullException(nameof(lyrics));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

            _engine.CurrentTrackChanged += OnCurrentTrackChanged;
            _engine.QueueChanged += OnQueueChanged;
            _engine.PlayModeChanged += OnPlayModeChanged;
            _engine.PlaybackError += OnPlaybackError;
            _engine.NativePlayer.PlaybackSession.PlaybackStateChanged += OnPlaybackStateChanged;
            _engine.NativePlayer.VolumeChanged += OnVolumeChanged;
            _personal.Changed += OnPersonalChanged;
            _lyrics.Changed += OnLyricsChanged;
            _lyrics.ExternalLyricsFetched += OnExternalLyricsFetched;

            _volume = _engine.NativePlayer.Volume;
            RefreshTrackSnapshot();
            RebuildQueueRows();
            RefreshPlaybackSnapshot();
            RefreshLikeState();
            RefreshLyricsSnapshot();
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler? SurfaceStateChanged;
        public event EventHandler? CurrentTrackPresentationChanged;
        public event EventHandler<string>? PlaybackFailureRaised;
        public event EventHandler? LikeStateChanged;

        /// <summary>Raised when the followed lyric line changes, so the page can scroll to it. Not a property change: the page needs the edge, not the value.</summary>
        public event EventHandler? ActiveLyricLineChanged;

        /// <summary>Re-raised from <see cref="LyricsService.ExternalLyricsFetched"/>, marshalled to the UI thread - the page's cue for a one-shot toast, per glm-work.md §4.3.</summary>
        public event EventHandler? ExternalLyricsFetched;

        public ObservableCollection<QueueRowViewModel> QueueRows { get; } = new();
        public ObservableCollection<LyricLineRowViewModel> LyricLines { get; } = new();
        public ObservableCollection<VisualizerSceneRowViewModel> VisualizerSceneRows { get; } = new();

        public PlaybackEngine Engine => _engine;
        public PlayerSurfaceState SurfaceState => _surfaceState;
        public Track? CurrentTrack => _currentTrack;
        public string TitleText => _titleText;
        public string ArtistText => _artistText;
        public string AlbumText => _albumText;
        public string SourceText => _sourceText;
        public string QualityText => _qualityText;
        public string ArtMonogram => _artMonogram;
        public string ElapsedText => _elapsedText;
        public string RemainingText => _remainingText;
        public TimeSpan Position => _position;
        public TimeSpan Duration => _duration;
        public bool CanSeek => _canSeek;
        public bool IsPlaying => _isPlaying;
        public string QueueCountText => _queueCountText;
        public string LyricsOverlayText => _lyricsOverlayText;
        public string LyricsOverlayDetailText => _lyricsOverlayDetailText;

        /// <summary>Index into <see cref="LyricLines"/> of the line playback is on, or -1 when nothing is followed (unsynced document, no lyrics, or before the first cue).</summary>
        public int ActiveLyricLineIndex => _activeLyricLineIndex;

        /// <summary>True when the loaded document carries per-line (or per-word) timing, i.e. when following is possible at all.</summary>
        public bool LyricsAreSynced => _lyricsAreSynced;

        public bool HasLyricLines => LyricLines.Count > 0;

        public bool Shuffle => _engine.Shuffle;
        public RepeatMode Repeat => _engine.Repeat;

        /// <summary>
        /// P3 Like state.
        ///
        /// ⚠ Deliberate deviation from spec §5.1, which says Like "delegates to the current
        /// source only when that source supports rating/favorite mutation; otherwise disable
        /// the control." No <c>IMusicSource</c> in this repo has rating mutation, so
        /// implementing that sentence literally would leave Player's Like permanently
        /// disabled - and, worse, disagreeing with the Liked Songs subcategory, which is
        /// backed by the LOCAL personal library. Player therefore likes the same way
        /// AlbumPage, BrowsePage, and HomePage already do. If a source ever gains real
        /// server-side favorites, that becomes a capability interface and this is where it
        /// would branch; see CLAUDE.md's IMusicSource bar.
        /// </summary>
        public bool IsCurrentTrackLiked => _isLiked;

        public bool CanLike => _currentTrack != null;

        /// <summary>0..1, live-bound to the shared player (spec §5.3).</summary>
        public double Volume
        {
            get => _volume;
            set
            {
                double clamped = value < 0 ? 0 : value > 1 ? 1 : value;
                if (Math.Abs(_volume - clamped) < 0.0005) return;
                _volume = clamped;

                // Writing Volume raises VolumeChanged synchronously, which would otherwise
                // bounce straight back into this setter and fight an in-flight drag.
                _isApplyingVolume = true;
                try
                {
                    _engine.NativePlayer.Volume = clamped;
                }
                finally
                {
                    _isApplyingVolume = false;
                }

                OnPropertyChanged(nameof(Volume));
                OnPropertyChanged(nameof(VolumePercentText));
            }
        }

        public string VolumePercentText => (int)Math.Round(_volume * 100) + "%";

        /// <summary>
        /// The current row's full failover candidate list, for persisting a like or playlist
        /// entry. Falls back to the resolved track alone when the queue has no candidate
        /// record for it, so a like is still saved rather than silently dropped.
        /// </summary>
        public IReadOnlyList<Track> CurrentCandidates
        {
            get
            {
                var candidates = _engine.CandidatesAt(_engine.CurrentIndex);
                if (candidates.Count > 0) return candidates;
                return _currentTrack != null ? new[] { _currentTrack } : Array.Empty<Track>();
            }
        }

        public void RefreshLikeState()
        {
            bool liked = false;

            // ⚠ Identity is the PRIMARY candidate, not the playing track. Those differ
            // whenever playback failed over to an alternate source: a row liked as
            // subsonic:123 that is currently playing from jellyfin:456 is still liked, and
            // testing the playing track would report it as unliked and then create a
            // duplicate like on toggle. ToggleLikeAsync uses Candidates[0] for the same
            // reason, so both halves have to read the same reference.
            var candidates = CurrentCandidates;
            if (candidates.Count > 0)
            {
                liked = _personal.IsLiked(new Lanternfish.Personal.TrackReference
                {
                    SourceId = candidates[0].SourceId,
                    TrackId = candidates[0].Id,
                });
            }

            if (Set(ref _isLiked, liked, nameof(IsCurrentTrackLiked)))
                LikeStateChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Builds the like record for the current row, candidates included.</summary>
        public Lanternfish.Personal.LikeEntry? BuildCurrentLikeEntry()
        {
            var candidates = CurrentCandidates;
            if (candidates.Count == 0 || _currentTrack == null) return null;

            var references = new List<Lanternfish.Personal.TrackReference>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                references.Add(new Lanternfish.Personal.TrackReference
                {
                    SourceId = candidates[i].SourceId,
                    TrackId = candidates[i].Id,
                });
            }

            return new Lanternfish.Personal.LikeEntry
            {
                Candidates = references,
                Title = _currentTrack.Title,
                Artist = _currentTrack.Artist,
                Album = _currentTrack.Album,
                AddedAtUtc = DateTimeOffset.UtcNow,
            };
        }

        public void Dispatch(PlayerSurfaceAction action)
        {
            var wasLyricsVisible = _surfaceState.LyricsVisible;
            SetSurfaceState(PlayerSurfaceReducer.Reduce(_surfaceState, action));

            // R5's trigger site (glm-work.md §4.1): only the false→true edge counts as "the
            // user actually opened lyrics" - toggling it off, or any action that doesn't touch
            // LyricsVisible at all, must not re-arm the external fallback. NotifyLyricsSurfaceVisible
            // is itself a no-op unless the source-native lookup already came back negative for the
            // current track, so this is cheap to call unconditionally on the edge.
            if (!wasLyricsVisible && _surfaceState.LyricsVisible) _lyrics.NotifyLyricsSurfaceVisible();
        }

        public PlayerBackResult ReduceBack(PlayerBackContext? context = null)
        {
            var result = PlayerSurfaceReducer.ReduceBack(_surfaceState, context);
            SetSurfaceState(result.State);
            return result;
        }

        public void RefreshPlaybackSnapshot()
        {
            if (_disposed || !AppForegroundState.IsForeground) return;

            var session = _engine.NativePlayer.PlaybackSession;
            bool hasTrack = _engine.CurrentTrack != null;
            var position = hasTrack ? session.Position : TimeSpan.Zero;
            var duration = hasTrack ? session.NaturalDuration : TimeSpan.Zero;
            if (position < TimeSpan.Zero) position = TimeSpan.Zero;
            if (duration > TimeSpan.Zero && position > duration) position = duration;

            Set(ref _position, position, nameof(Position));
            Set(ref _duration, duration, nameof(Duration));
            Set(ref _canSeek, hasTrack && duration > TimeSpan.Zero, nameof(CanSeek));
            Set(ref _isPlaying, session.PlaybackState == MediaPlaybackState.Playing, nameof(IsPlaying));
            Set(ref _elapsedText, Format(position), nameof(ElapsedText));
            Set(ref _remainingText,
                duration > TimeSpan.Zero ? "-" + Format(duration - position) : string.Empty,
                nameof(RemainingText));

            // Lyric follow rides the existing 250ms progress tick rather than a timer of its
            // own. A line boundary is never tighter than that, and adding a second clock to
            // the Player would mean two sources of truth for "where are we".
            UpdateActiveLyricLine();
        }

        internal void SuspendPresentation()
        {
            _presentationGeneration++;
            RebuildLyricLines(null);
        }

        internal void ResumePresentation()
        {
            if (_disposed || !AppForegroundState.IsForeground) return;
            RefreshTrackSnapshot();
            RebuildQueueRows();
            RefreshPlaybackSnapshot();
            RefreshLikeState();
            RefreshLyricsSnapshot();
            _volume = _engine.NativePlayer.Volume;
            OnPropertyChanged(nameof(Volume));
            OnPropertyChanged(nameof(VolumePercentText));
            OnPropertyChanged(nameof(Shuffle));
            OnPropertyChanged(nameof(Repeat));
            OnPropertyChanged(nameof(CanLike));
            CurrentTrackPresentationChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnCurrentTrackChanged(object sender, EventArgs e)
        {
            RunOnUi(() =>
            {
                RefreshTrackSnapshot();
                RebuildQueueRows();
                RefreshPlaybackSnapshot();
                RefreshLikeState();
                OnPropertyChanged(nameof(CanLike));
                CurrentTrackPresentationChanged?.Invoke(this, EventArgs.Empty);
            });
        }

        private void OnQueueChanged(object sender, EventArgs e)
            => RunOnUi(RebuildQueueRows);

        private void OnPlayModeChanged(object sender, EventArgs e)
        {
            RunOnUi(() =>
            {
                OnPropertyChanged(nameof(Shuffle));
                OnPropertyChanged(nameof(Repeat));
            });
        }

        private void OnPlaybackStateChanged(MediaPlaybackSession sender, object args)
            => RunOnUi(RefreshPlaybackSnapshot);

        private void OnVolumeChanged(MediaPlayer sender, object args)
        {
            if (_isApplyingVolume) return;
            RunOnUi(() =>
            {
                double actual = _engine.NativePlayer.Volume;
                if (Math.Abs(_volume - actual) < 0.0005) return;
                _volume = actual;
                OnPropertyChanged(nameof(Volume));
                OnPropertyChanged(nameof(VolumePercentText));
            });
        }

        private void OnPersonalChanged(object sender, EventArgs e)
            => RunOnUi(RefreshLikeState);

        private void OnLyricsChanged(object sender, EventArgs e)
            => RunOnUi(RefreshLyricsSnapshot);

        private void OnExternalLyricsFetched(object sender, EventArgs e)
            => RunOnUi(() => ExternalLyricsFetched?.Invoke(this, EventArgs.Empty));

        private void RefreshLyricsSnapshot()
        {
            var snapshot = _lyrics.Current;
            string text;
            string detail = string.Empty;
            switch (snapshot.State)
            {
                case LyricsLoadState.WaitingForStablePlayback:
                    text = "Lyrics will load after playback settles.";
                    break;
                case LyricsLoadState.Loading:
                    text = "Looking in the lyric cache, source, and local sidecars…";
                    break;
                case LyricsLoadState.Available when snapshot.Document != null:
                    text = string.Empty; // the lines themselves are the content now
                    detail = TimingLabel(snapshot.Document.TimingKind) + "  ·  " + snapshot.Document.ProviderId;
                    break;
                case LyricsLoadState.NotFound:
                    text = "No source or same-folder lyrics were found for this track.";
                    break;
                case LyricsLoadState.PausedForResources:
                    text = "Lyrics paused to keep playback responsive.";
                    break;
                default:
                    text = "Start a track to look for lyrics.";
                    break;
            }

            RebuildLyricLines(snapshot.State == LyricsLoadState.Available ? snapshot.Document : null);
            if (text.Length == 0 && LyricLines.Count == 0)
                text = "Lyrics are available for this track, but carried no readable lines.";

            Set(ref _lyricsOverlayText, text, nameof(LyricsOverlayText));
            Set(ref _lyricsOverlayDetailText, detail, nameof(LyricsOverlayDetailText));
        }

        /// <summary>
        /// Rebuilds the whole column wholesale.
        ///
        /// ⚠ This is a deliberate exception to the reconcile-in-place rule, and the reason is
        /// checked against the markup rather than asserted: the rule exists to protect gamepad
        /// focus when a background event rebuilds a bound list. <c>LyricLines</c> is hosted by
        /// a plain <c>ItemsControl</c> (not a ListView/GridView) inside
        /// <c>LyricsOverlayLayer</c>, which is <c>IsHitTestVisible="False"</c> over a
        /// <c>ScrollViewer</c> with <c>IsTabStop="False"</c> - there is no focusable container
        /// in this subtree for a Reset to destroy. If that ever stops being true, this needs
        /// to become a real reconcile.
        /// </summary>
        private void RebuildLyricLines(Lanternfish.Player.Logic.Lyrics.LyricDocument? document)
        {
            LyricLines.Clear();
            _activeLyricLineIndex = -1;
            _lyricsAreSynced = false;

            if (document == null)
            {
                OnPropertyChanged(nameof(HasLyricLines));
                OnPropertyChanged(nameof(LyricsAreSynced));
                return;
            }

            _lyricsAreSynced = document.TimingKind != Lanternfish.Player.Logic.Lyrics.LyricTimingKind.Unsynced;

            // The provider offset is a whole-document shift the source ships to compensate for
            // its own encoding; applying it here means the follow logic below never has to
            // know it exists.
            var offset = document.ProviderOffset ?? TimeSpan.Zero;
            foreach (var line in document.Lines)
            {
                var text = line.Text.Trim();
                if (text.Length == 0) continue;
                var start = line.Start.HasValue ? line.Start.Value + offset : (TimeSpan?)null;
                LyricLines.Add(new LyricLineRowViewModel(text, start));
            }

            OnPropertyChanged(nameof(HasLyricLines));
            OnPropertyChanged(nameof(LyricsAreSynced));
            UpdateActiveLyricLine();
        }

        /// <summary>
        /// Picks the line whose start time is the latest one at or before the current
        /// position, and tells the page when that changes so it can scroll.
        ///
        /// Linear from the last known index rather than a binary search: the index moves by
        /// one line most of the time, and the loop below stays correct after a seek because
        /// it restarts from zero whenever the position went backwards.
        /// </summary>
        private void UpdateActiveLyricLine()
        {
            if (!_lyricsAreSynced || LyricLines.Count == 0)
            {
                if (_activeLyricLineIndex >= 0) SetActiveLyricLine(-1);
                return;
            }

            int index = -1;
            for (int i = 0; i < LyricLines.Count; i++)
            {
                var start = LyricLines[i].Start;
                if (!start.HasValue) continue;
                if (start.Value > _position) break;
                index = i;
            }

            SetActiveLyricLine(index);
        }

        private void SetActiveLyricLine(int index)
        {
            if (index == _activeLyricLineIndex) return;

            if (_activeLyricLineIndex >= 0 && _activeLyricLineIndex < LyricLines.Count)
                LyricLines[_activeLyricLineIndex].IsActive = false;

            _activeLyricLineIndex = index;

            if (index >= 0 && index < LyricLines.Count)
                LyricLines[index].IsActive = true;

            OnPropertyChanged(nameof(ActiveLyricLineIndex));
            ActiveLyricLineChanged?.Invoke(this, EventArgs.Empty);
        }

        private static string TimingLabel(Lanternfish.Player.Logic.Lyrics.LyricTimingKind timing)
        {
            switch (timing)
            {
                case Lanternfish.Player.Logic.Lyrics.LyricTimingKind.Word: return "WORD-SYNC";
                case Lanternfish.Player.Logic.Lyrics.LyricTimingKind.Line: return "LINE-SYNC";
                default: return "UNSYNCED";
            }
        }

        private void OnPlaybackError(object sender, PlaybackErrorEventArgs e)
        {
            RunOnUi(() =>
            {
                string title = e.Track?.Title ?? "A track";
                string text = e.Failures.Count > 1
                    ? $"Couldn't play \u201c{title}\u201d \u2014 tried {e.Failures.Count} sources."
                    : $"Couldn't play \u201c{title}\u201d.";
                if (!string.IsNullOrEmpty(e.MediaFailure)) text += " " + e.MediaFailure + ".";
                PlaybackFailureRaised?.Invoke(this, Core.ErrorCodes.Annotate(text, Core.ErrorCodes.TrackOpenFailed));
            });
        }

        private void RefreshTrackSnapshot()
        {
            var track = _engine.CurrentTrack;
            if (ReferenceEquals(_currentTrack, track) && track != null) return;

            _currentTrack = track;
            OnPropertyChanged(nameof(CurrentTrack));

            if (track == null)
            {
                Set(ref _titleText, "Nothing playing", nameof(TitleText));
                Set(ref _artistText, string.Empty, nameof(ArtistText));
                Set(ref _albumText, string.Empty, nameof(AlbumText));
                Set(ref _sourceText, "PLAYER", nameof(SourceText));
                Set(ref _qualityText, string.Empty, nameof(QualityText));
                Set(ref _artMonogram, string.Empty, nameof(ArtMonogram));
                return;
            }

            Set(ref _titleText, track.Title, nameof(TitleText));
            Set(ref _artistText, track.Artist, nameof(ArtistText));
            Set(ref _albumText, track.Album, nameof(AlbumText));
            Set(ref _sourceText, "FROM " + track.SourceId, nameof(SourceText));
            Set(ref _artMonogram, MonogramOf(track.Title), nameof(ArtMonogram));

            var quality = new List<string>();
            if (track.Format != AudioFormat.Unknown)
                quality.Add(track.Format.ToString().ToUpperInvariant());
            if (track.BitDepth.HasValue && track.SampleRate.HasValue)
                quality.Add($"{track.BitDepth}-bit / {(track.SampleRate.Value / 1000.0):0.#} kHz");
            else if (track.Bitrate.HasValue)
                quality.Add($"{track.Bitrate.Value} kbps");
            Set(ref _qualityText, string.Join("   ", quality), nameof(QualityText));
        }

        private void RebuildQueueRows()
        {
            var tracks = _engine.Queue;
            int currentIndex = _engine.CurrentIndex;
            var target = new List<QueueRowViewModel>(tracks.Count);
            for (int i = 0; i < tracks.Count; i++)
            {
                var track = tracks[i];
                // ⚠ Reuse each existing row AT MOST ONCE. The same Track instance can legally
                // sit in the queue twice - "Add to queue" on the same song twice hands back
                // the same cached object, and duplicate playlist entries are legal - and
                // matching purely by reference then put ONE row view-model at two positions.
                // ReconcileQueueRows resolves a duplicate as a Move rather than an Insert, so
                // the second position stole the first one's row and the list came out short.
                var row = FindQueueRow(track, target) ?? new QueueRowViewModel(track);
                row.IsPast = i < currentIndex;
                row.IsNowPlaying = i == currentIndex;
                target.Add(row);
            }

            ReconcileQueueRows(target);
            Set(ref _queueCountText,
                tracks.Count == 1 ? "1 track" : tracks.Count + " tracks",
                nameof(QueueCountText));
        }

        /// <summary>
        /// The existing row for <paramref name="track"/> that has not already been claimed by
        /// an earlier position in this rebuild, or null to build a fresh one.
        /// </summary>
        private QueueRowViewModel? FindQueueRow(Track track, IReadOnlyList<QueueRowViewModel> claimed)
        {
            foreach (var row in QueueRows)
            {
                if (!ReferenceEquals(row.Track, track)) continue;
                if (ContainsReference(claimed, row)) continue;
                return row;
            }
            return null;
        }

        private void ReconcileQueueRows(IReadOnlyList<QueueRowViewModel> target)
        {
            for (int i = QueueRows.Count - 1; i >= 0; i--)
            {
                if (!ContainsReference(target, QueueRows[i])) QueueRows.RemoveAt(i);
            }

            for (int i = 0; i < target.Count; i++)
            {
                if (i < QueueRows.Count && ReferenceEquals(QueueRows[i], target[i])) continue;
                int existingIndex = QueueRows.IndexOf(target[i]);
                if (existingIndex >= 0) QueueRows.Move(existingIndex, i);
                else QueueRows.Insert(i, target[i]);
            }
        }

        private static bool ContainsReference(
            IReadOnlyList<QueueRowViewModel> rows,
            QueueRowViewModel candidate)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (ReferenceEquals(rows[i], candidate)) return true;
            }
            return false;
        }

        private void SetSurfaceState(PlayerSurfaceState state)
        {
            if (ReferenceEquals(_surfaceState, state)) return;
            _surfaceState = state;
            OnPropertyChanged(nameof(SurfaceState));
            SurfaceStateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void RunOnUi(Action action)
        {
            if (_disposed || !AppForegroundState.IsForeground) return;
            int generation = _presentationGeneration;
            if (_dispatcher.HasThreadAccess)
            {
                action();
                return;
            }

            _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!_disposed && AppForegroundState.IsForeground &&
                    generation == _presentationGeneration) action();
            });
        }

        private bool Set<T>(ref T field, T value, string propertyName)
        {
            if (Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private static string Format(TimeSpan value)
            => $"{(int)value.TotalMinutes}:{Math.Abs(value.Seconds):D2}";

        private static string MonogramOf(string title)
        {
            foreach (char ch in title ?? string.Empty)
            {
                if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString();
            }
            return "?";
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _engine.CurrentTrackChanged -= OnCurrentTrackChanged;
            _engine.QueueChanged -= OnQueueChanged;
            _engine.PlayModeChanged -= OnPlayModeChanged;
            _engine.PlaybackError -= OnPlaybackError;
            _engine.NativePlayer.PlaybackSession.PlaybackStateChanged -= OnPlaybackStateChanged;
            _engine.NativePlayer.VolumeChanged -= OnVolumeChanged;
            _personal.Changed -= OnPersonalChanged;
            _lyrics.Changed -= OnLyricsChanged;
            _lyrics.ExternalLyricsFetched -= OnExternalLyricsFetched;
        }
    }
}
