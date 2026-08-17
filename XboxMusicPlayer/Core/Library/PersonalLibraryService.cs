using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Lanternfish.Personal;

namespace Lanternfish.Core.Library
{
    /// <summary>
    /// Phase D (HANDOFF.md / COMBINED-PLAN.md) - the app-lifetime singleton over Phase B's
    /// portable PersonalLibraryStore. Phase B deliberately built the store and its WinRT
    /// backend without instantiating either ("a seam, not a feature"); this is the consumer
    /// that phase was waiting for.
    ///
    /// Division of labour, kept strict on purpose: everything about JSON shape, schema
    /// versioning, and failure-to-PersistResult conversion stays in the portable
    /// Lanternfish.Personal assembly (which is unit-tested); this class owns only the
    /// live in-memory model, its change notifications, and the mutate-then-persist sequencing
    /// the UI needs. No JSON knowledge leaks up here.
    ///
    /// ⚠ EVERY MUTATION RETURNS A PersistResult AND CALLERS MUST SURFACE A FAILURE. That is
    /// not politeness, it is Phase D's stated exit condition ("a save failure is observable
    /// rather than silently discarding a user change") and the entire reason Phase B built a
    /// store that reports failures instead of copying SourceRegistry.SaveAsync's
    /// `catch { /* best-effort */ }`. A caller that discards the returned PersistResult has
    /// silently reintroduced exactly the bug this store exists to avoid - see
    /// MyMusicViewModel/PlaylistPage for the established "route it into an on-screen error
    /// line" pattern.
    ///
    /// THREADING: UI thread only. Every caller is a page or view-model, LoadAsync is kicked
    /// off from App.OnLaunchedCore (UI thread), and every await inside resumes on the captured
    /// UI SynchronizationContext - so the ObservableCollections below are only ever touched
    /// from the thread XAML requires. This is why it needs no IUiScheduler the way MusicLibrary
    /// does (MusicLibrary genuinely does background crawl work; this class never does).
    ///
    /// PERSISTENCE MODEL: the whole document is rewritten on every mutation, matching
    /// SourceRegistry rather than trying to patch a file in place. A personal library is
    /// kilobytes - a playlist entry is five short strings - so there is no scale argument for
    /// anything cleverer, and one atomic whole-file write can't leave playlists and likes
    /// disagreeing with each other after a crash (PersonalLibrarySerializer's own header makes
    /// the same argument for keeping both in one envelope).
    /// </summary>
    public sealed class PersonalLibraryService
    {
        private readonly PersonalLibraryStore _store;

        public PersonalLibraryService(IPersonalStoreBackend backend)
        {
            _store = new PersonalLibraryStore(backend);
        }

        /// <summary>Playlists in user-visible order (creation order; there's no manual reordering of playlists themselves in v1, only of entries within one).</summary>
        public ObservableCollection<Playlist> Playlists { get; } = new();

        /// <summary>Liked tracks, most-recently-liked first - see RebuildLikes for why that ordering is the model's, not the view's.</summary>
        public ObservableCollection<LikeEntry> Likes { get; } = new();

        /// <summary>
        /// Phase G - "Recently played", most-recent-first, capped at
        /// PersonalLibraryEdits.RecentCap. Not an ObservableCollection, unlike the two above,
        /// and that is deliberate: nothing binds to this list. Home derives a shelf of tiles
        /// from it through the same reconcile-in-place discipline every other list in this app
        /// uses, so publishing granular add/move events here would only invite a future consumer
        /// to bind straight to it and inherit a Reset on every rebuild.
        /// </summary>
        public IReadOnlyList<RecentEntry> Recents { get; private set; } = Array.Empty<RecentEntry>();

        /// <summary>
        /// Phase G - Home's shelf layout, in display order, always complete (every ShelfKind
        /// this build knows, hidden ones included) because every read and write runs through
        /// PersonalLibraryEdits.NormalizeShelves. A consumer never has to handle "empty means
        /// defaults" itself.
        /// </summary>
        public IReadOnlyList<ShelfPreference> Shelves { get; private set; } = PersonalLibraryEdits.NormalizeShelves(Array.Empty<ShelfPreference>());

        /// <summary>Raised when the Recently-played history changed. Separate from <see cref="Changed"/> so Home doesn't rebuild its history shelf every time an unrelated like is toggled.</summary>
        public event EventHandler? RecentsChanged;

        /// <summary>Raised when the shelf layout changed (move/hide/show). Separate from <see cref="Changed"/> for the same reason as <see cref="RecentsChanged"/>.</summary>
        public event EventHandler? ShelvesChanged;

        /// <summary>
        /// Non-null only for "saved but unreadable" (corrupt file / unrecognized schema) -
        /// NOT for a first launch with nothing saved yet. PersonalLibraryDecodeResult keeps
        /// those two cases distinct precisely so this can be shown to the user instead of
        /// silently starting their playlists over; BrowsePage surfaces it once on load.
        /// </summary>
        public string? LoadWarning { get; private set; }

        public bool IsLoaded { get; private set; }

        /// <summary>
        /// Appends an error code to a user-facing message, per the design gate's §06 format:
        /// "Couldn't save your playlist. (XMP-PER03)". One helper rather than string
        /// interpolation at each call site, so the punctuation can't drift between them and a
        /// grep for "(XMP-" finds every place a code reaches the screen.
        /// </summary>
        /// <remarks>
        /// The implementation moved to <see cref="Core.ErrorCodes.Annotate"/> at E1, when a
        /// non-personal-store caller (search failures) needed the same format. This forwards
        /// rather than being deleted so the existing call sites stay untouched, and rather than
        /// being duplicated so the punctuation cannot drift between the two.
        /// </remarks>
        public static string Annotate(string message, string? code)
            => Core.ErrorCodes.Annotate(message, code);

        /// <summary>Raised after any load or mutation that changed Playlists/Likes membership or content. Coarse on purpose - the collections themselves raise the granular events a bound list needs; this is for view-models that derive something from the whole set (e.g. "is this track liked" recomputed across a visible list).</summary>
        public event EventHandler? Changed;

        // --- load ---

        public async Task LoadAsync()
        {
            if (IsLoaded) return;

            var (document, warning, failure) = await _store.LoadAsync();

            // §06 - the code is chosen from the store's TYPED failure reason, never by sniffing
            // the message text, which would quietly stop working the first time that sentence is
            // reworded.
            LoadWarning = warning == null ? null : Annotate(warning, failure switch
            {
                PersonalLoadFailure.ReadFailed => ErrorCodes.PersonalLoadFailed,
                PersonalLoadFailure.Undecodable => ErrorCodes.PersonalFileUnreadable,
                _ => null,
            });

            foreach (var playlist in document.Playlists) Playlists.Add(playlist);
            foreach (var like in SortLikes(document.Likes)) Likes.Add(like);

            // Phase G. Recents arrive already most-recent-first (RecordRecent only ever inserts
            // at the front), so unlike Likes there is nothing to re-sort on load. Shelves are
            // normalized on the way in, which is what turns a v1 file - or a first launch - into
            // the documented default layout with no separate "never customised" state.
            Recents = document.Recents;
            Shelves = PersonalLibraryEdits.NormalizeShelves(document.Shelves);

            IsLoaded = true;
            Changed?.Invoke(this, EventArgs.Empty);
            RecentsChanged?.Invoke(this, EventArgs.Empty);
            ShelvesChanged?.Invoke(this, EventArgs.Empty);
        }

        // --- Phase G: recently played (design/ui-plan-home.html §05) ---

        /// <summary>
        /// Records that a CONTAINER started playing - an album, an artist, a playlist, or Liked
        /// Songs. Deliberately not called for "Play next" or "Add to queue", which are queue
        /// edits rather than statements of intent, and never per track (see RecentEntry's header
        /// for why per-track would rewrite the whole document once per song).
        ///
        /// ⚠ THE RETURNED PersistResult MUST BE SURFACED, exactly like every other mutation on
        /// this class. The design gate's rev 1 proposed making history the one silent exception;
        /// Noah ruled no exception - Phase D's "every persist failure is observable" rule stays
        /// absolute, and the error code (XMP-PER05) is what makes the resulting message
        /// identifiable rather than merely visible.
        /// </summary>
        public async Task<PersistResult> RecordRecentAsync(RecentKind kind, string containerKey, string title, string subtitle)
        {
            var previous = Recents;
            Recents = PersonalLibraryEdits.RecordRecent(
                previous, kind, containerKey, title, subtitle, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"));

            var result = await SaveAsync();
            if (!result.Succeeded) Recents = previous; // roll back, same discipline as every other mutation here
            else RecentsChanged?.Invoke(this, EventArgs.Empty);
            return result.WithCode(ErrorCodes.RecentSaveFailed);
        }

        /// <summary>"Remove from Recently played" - without it, history is a list the user writes to and can never edit (§05).</summary>
        public async Task<PersistResult> RemoveRecentAsync(string entryId)
        {
            var previous = Recents;
            var trimmed = PersonalLibraryEdits.RemoveRecent(previous, entryId);
            if (ReferenceEquals(trimmed, previous)) return PersistResult.Success; // nothing matched - skip a pointless whole-document write

            Recents = trimmed;
            var result = await SaveAsync();
            if (!result.Succeeded) Recents = previous;
            else RecentsChanged?.Invoke(this, EventArgs.Empty);
            return result.WithCode(ErrorCodes.RecentSaveFailed);
        }

        // --- Phase G: Home's shelf layout (design/ui-plan-home.html §04) ---

        /// <summary>"Move shelf up" (delta -1) / "Move shelf down" (delta +1). Clamps at the edges - a repeated press at the end is a safe no-op, not a wrap.</summary>
        public Task<PersistResult> MoveShelfAsync(ShelfKind kind, int delta)
            => ReplaceShelvesAsync(PersonalLibraryEdits.MoveShelf(Shelves, kind, delta));

        /// <summary>"Hide this shelf" / "Show hidden shelves…". Position is preserved across a hide, so un-hiding puts the shelf back where it was.</summary>
        public Task<PersistResult> SetShelfEnabledAsync(ShelfKind kind, bool enabled)
            => ReplaceShelvesAsync(PersonalLibraryEdits.SetShelfEnabled(Shelves, kind, enabled));

        private async Task<PersistResult> ReplaceShelvesAsync(IReadOnlyList<ShelfPreference> updated)
        {
            var previous = Shelves;
            if (ReferenceEquals(updated, previous)) return PersistResult.Success; // the transform declined (clamped move, already in that state)

            Shelves = updated;
            var result = await SaveAsync();
            if (!result.Succeeded) Shelves = previous;
            else ShelvesChanged?.Invoke(this, EventArgs.Empty);
            return result.WithCode(ErrorCodes.ShelfLayoutSaveFailed);
        }

        // Most-recently-liked first. Sorted here, in the model, rather than in each view that
        // shows likes: it's the collection's natural order (there is no user-chosen ordering
        // for likes the way there is for playlist entries), and doing it once on load keeps
        // ToggleLike's insert a plain Insert(0, ...) instead of a re-sort.
        private static IEnumerable<LikeEntry> SortLikes(IEnumerable<LikeEntry> likes)
            => likes.OrderByDescending(l => l.AddedAtUtc);

        // --- likes ---

        /// <summary>
        /// A like's identity is its PRIMARY candidate (Candidates[0]) - see LikeEntry's own
        /// header for why it has no separate EntryId: unlike a playlist entry, a like is
        /// either present or not for a given track, so duplicates are meaningless rather than
        /// meaningful.
        /// </summary>
        public bool IsLiked(TrackReference primary)
            => IndexOfLike(primary) >= 0;

        private int IndexOfLike(TrackReference primary) => PersonalLibraryEdits.IndexOfLike(Likes, primary);

        /// <summary>
        /// Toggles and persists. Returns the resulting state alongside the PersistResult so a
        /// caller can update its own UI without re-querying - and so a FAILED save can be
        /// reported without the UI having already drawn the wrong state.
        ///
        /// The in-memory collection is mutated BEFORE the write and rolled back if the write
        /// fails, rather than written-then-applied. Applying first keeps the UI instant (a
        /// like is a one-button action that must feel immediate) while the rollback keeps the
        /// model honest if the disk says no - the alternative, awaiting the write before
        /// showing the heart fill, makes every like wait on file I/O for a failure case that
        /// essentially never happens.
        /// </summary>
        public async Task<(bool IsLiked, PersistResult Persist)> ToggleLikeAsync(LikeEntry entry)
        {
            if (entry.Candidates.Count == 0) return (false, PersistResult.Failure("This track has no source to remember.", ErrorCodes.LikeSaveFailed));

            var primary = entry.Candidates[0];
            int existing = IndexOfLike(primary);
            bool nowLiked;

            if (existing >= 0)
            {
                var removed = Likes[existing];
                Likes.RemoveAt(existing);
                nowLiked = false;

                var result = await SaveAsync();
                if (!result.Succeeded) Likes.Insert(existing, removed); // roll back - see summary
                else Changed?.Invoke(this, EventArgs.Empty);
                return (result.Succeeded ? nowLiked : true, result.WithCode(ErrorCodes.LikeSaveFailed));
            }

            Likes.Insert(0, entry); // most-recently-liked first, matching SortLikes' load order
            nowLiked = true;

            var addResult = await SaveAsync();
            if (!addResult.Succeeded) Likes.RemoveAt(0);
            else Changed?.Invoke(this, EventArgs.Empty);
            return (addResult.Succeeded ? nowLiked : false, addResult.WithCode(ErrorCodes.LikeSaveFailed));
        }

        // --- playlists ---

        public Playlist? FindPlaylist(string playlistId)
        {
            foreach (var playlist in Playlists)
            {
                if (playlist.PlaylistId == playlistId) return playlist;
            }
            return null;
        }

        private int IndexOfPlaylist(string playlistId)
        {
            for (int i = 0; i < Playlists.Count; i++)
            {
                if (Playlists[i].PlaylistId == playlistId) return i;
            }
            return -1;
        }

        /// <summary>
        /// Playlists deliberately permit duplicate entries, but callers can warn before adding
        /// another copy. Identity follows Likes: the first ranked candidate is the stable
        /// primary identity, while EntryId remains the identity of each individual placement.
        /// </summary>
        public bool ContainsTrack(string playlistId, PlaylistEntry candidate)
        {
            var playlist = FindPlaylist(playlistId);
            if (playlist == null || candidate.Candidates.Count == 0) return false;
            var primary = candidate.Candidates[0];
            foreach (var entry in playlist.Entries)
            {
                if (entry.Candidates.Count > 0 && entry.Candidates[0].Equals(primary)) return true;
            }
            return false;
        }

        public async Task<(Playlist? Playlist, PersistResult Persist)> CreatePlaylistAsync(string name, IReadOnlyList<PlaylistEntry>? initialEntries = null)
        {
            var now = DateTimeOffset.UtcNow;
            var playlist = new Playlist
            {
                PlaylistId = Guid.NewGuid().ToString("N"),
                Name = string.IsNullOrWhiteSpace(name) ? "Untitled playlist" : name.Trim(),
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                Entries = initialEntries ?? Array.Empty<PlaylistEntry>(),
            };

            Playlists.Add(playlist);
            var result = await SaveAsync();
            if (!result.Succeeded)
            {
                Playlists.Remove(playlist);
                return (null, result.WithCode(ErrorCodes.PlaylistSaveFailed));
            }
            Changed?.Invoke(this, EventArgs.Empty);
            return (playlist, result);
        }

        public Task<PersistResult> RenamePlaylistAsync(string playlistId, string newName)
            => ReplacePlaylistAsync(playlistId, existing => PersonalLibraryEdits.WithName(
                existing,
                string.IsNullOrWhiteSpace(newName) ? existing.Name : newName.Trim(),
                DateTimeOffset.UtcNow));

        public async Task<PersistResult> DeletePlaylistAsync(string playlistId)
        {
            int index = IndexOfPlaylist(playlistId);
            if (index < 0) return PersistResult.Failure("That playlist no longer exists.", ErrorCodes.PlaylistSaveFailed);

            var removed = Playlists[index];
            Playlists.RemoveAt(index);

            var result = await SaveAsync();
            if (!result.Succeeded) Playlists.Insert(index, removed);
            else Changed?.Invoke(this, EventArgs.Empty);
            return result.WithCode(ErrorCodes.PlaylistSaveFailed);
        }

        // The three edits below are one-liners over PersonalLibraryEdits, which is where the
        // actual list logic lives - portable, dependency-free, and unit-tested, unlike
        // anything in this project (see that class's own header for why it's over there).

        /// <summary>Appends entries. Duplicates are valid and deliberately not filtered - Decision 2's "the same track can appear twice in one playlist," and PlaylistEntry.EntryId (a fresh GUID per row, see BuildEntry) is what keeps two identical-looking rows individually addressable for remove/reorder.</summary>
        public Task<PersistResult> AddEntriesAsync(string playlistId, IReadOnlyList<PlaylistEntry> entries)
        {
            if (entries.Count == 0) return Task.FromResult(PersistResult.Success);
            return ReplacePlaylistAsync(playlistId, existing => PersonalLibraryEdits.Append(existing, entries, DateTimeOffset.UtcNow));
        }

        public Task<PersistResult> RemoveEntryAsync(string playlistId, string entryId)
            => ReplacePlaylistAsync(playlistId, existing => PersonalLibraryEdits.RemoveEntry(existing, entryId, DateTimeOffset.UtcNow));

        public Task<PersistResult> MoveEntryAsync(string playlistId, int fromIndex, int toIndex)
            => ReplacePlaylistAsync(playlistId, existing => PersonalLibraryEdits.MoveEntry(existing, fromIndex, toIndex, DateTimeOffset.UtcNow));

        /// <summary>
        /// The one shared mutate-persist-or-roll-back path every playlist edit goes through.
        /// Playlist is immutable (init-only, per Phase B's model), so an edit is always
        /// "build a replacement and swap it into the collection at the same index" - which
        /// also gives rollback for free: the old instance is still sitting in a local.
        /// </summary>
        private async Task<PersistResult> ReplacePlaylistAsync(string playlistId, Func<Playlist, Playlist> transform)
        {
            int index = IndexOfPlaylist(playlistId);
            if (index < 0) return PersistResult.Failure("That playlist no longer exists.", ErrorCodes.PlaylistSaveFailed);

            var original = Playlists[index];
            var updated = transform(original);
            if (ReferenceEquals(updated, original)) return PersistResult.Success; // transform declined (out-of-range move) - nothing to write

            Playlists[index] = updated;

            var result = await SaveAsync();
            if (!result.Succeeded) Playlists[index] = original;
            else Changed?.Invoke(this, EventArgs.Empty);
            return result.WithCode(ErrorCodes.PlaylistSaveFailed);
        }

        // ⚠ Every field of the document, every time. This class holds the whole personal library
        // in memory and the store rewrites the whole file, so a field omitted here is not "left
        // alone" - it is erased from disk on the next unrelated save. That is the exact shape of
        // the schema-v1-strict-check bug this phase had to fix in the serializer, one layer up.
        private Task<PersistResult> SaveAsync()
            => _store.SaveAsync(new PersonalLibraryDocument
            {
                Playlists = Playlists.ToList(),
                Likes = Likes.ToList(),
                Recents = Recents,
                Shelves = Shelves,
            });

        /// <summary>Fresh EntryId per call, deliberately - see AddEntriesAsync on why two identical-looking rows must stay individually addressable.</summary>
        public static PlaylistEntry BuildEntry(IReadOnlyList<TrackReference> candidates, string title, string artist, string album, TimeSpan duration)
            => new PlaylistEntry
            {
                EntryId = Guid.NewGuid().ToString("N"),
                Candidates = candidates,
                Title = title,
                Artist = artist,
                Album = album,
                Duration = duration,
                AddedAtUtc = DateTimeOffset.UtcNow,
            };
    }
}
