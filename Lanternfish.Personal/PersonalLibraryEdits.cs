using System;
using System.Collections.Generic;

namespace Lanternfish.Personal
{
    /// <summary>
    /// Phase D - the pure list transforms behind every playlist edit, kept HERE rather than
    /// in the UWP project's PersonalLibraryService for one concrete reason: this is the part
    /// with real logic worth testing, and the UWP project has no test host (COMBINED-PLAN's
    /// Phase B notes that standing one up is unscoped prerequisite work). Phase B set the
    /// precedent - portable, dependency-free logic lives in this assembly and gets unit
    /// tests; the WinRT-touching orchestration stays over there.
    ///
    /// Every method returns a NEW Playlist rather than mutating - Playlist is init-only, and
    /// that immutability is what gives PersonalLibraryService its rollback-on-failed-save for
    /// free (the previous instance is still in a local).
    ///
    /// UpdatedAtUtc is passed in rather than read from the clock inside these methods, so a
    /// test can assert on it and so one logical edit can't end up with two slightly different
    /// timestamps if it ever composes two of these.
    /// </summary>
    public static class PersonalLibraryEdits
    {
        public static Playlist WithEntries(Playlist source, IReadOnlyList<PlaylistEntry> entries, DateTimeOffset updatedAtUtc) => new Playlist
        {
            PlaylistId = source.PlaylistId,
            Name = source.Name,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = updatedAtUtc,
            Entries = entries,
        };

        public static Playlist WithName(Playlist source, string name, DateTimeOffset updatedAtUtc) => new Playlist
        {
            PlaylistId = source.PlaylistId,
            Name = name,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = updatedAtUtc,
            Entries = source.Entries,
        };

        /// <summary>Appends. Duplicates are deliberately NOT filtered - Decision 2's "the same track can appear twice in one playlist."</summary>
        public static Playlist Append(Playlist source, IReadOnlyList<PlaylistEntry> entries, DateTimeOffset updatedAtUtc)
        {
            var combined = new List<PlaylistEntry>(source.Entries.Count + entries.Count);
            combined.AddRange(source.Entries);
            combined.AddRange(entries);
            return WithEntries(source, combined, updatedAtUtc);
        }

        /// <summary>
        /// Removes exactly ONE entry, matched on EntryId and not on track identity. Both
        /// halves of that matter when a playlist legally contains the same track twice
        /// (Decision 2): matching on identity would remove both rows, and removing every
        /// EntryId match would too if ids ever collided. Returns the source unchanged when
        /// nothing matched, so the caller can skip a pointless write.
        /// </summary>
        public static Playlist RemoveEntry(Playlist source, string entryId, DateTimeOffset updatedAtUtc)
        {
            var remaining = new List<PlaylistEntry>(source.Entries.Count);
            bool removed = false;
            foreach (var entry in source.Entries)
            {
                if (!removed && entry.EntryId == entryId) { removed = true; continue; }
                remaining.Add(entry);
            }
            return removed ? WithEntries(source, remaining, updatedAtUtc) : source;
        }

        /// <summary>
        /// Moves one entry to a new index. Remove-then-insert-at-the-target-index is correct
        /// for a single-element move in either direction with no index-shift correction -
        /// the same trick ObservableCollection.Move uses internally, and the same reasoning
        /// PlaybackEngine.Move already documents for the queue. Out-of-range or no-op moves
        /// return the source unchanged rather than throwing, so a caller can hand this a
        /// clamped-at-the-edge LB/RB press without pre-checking.
        /// </summary>
        public static Playlist MoveEntry(Playlist source, int fromIndex, int toIndex, DateTimeOffset updatedAtUtc)
        {
            if (fromIndex < 0 || fromIndex >= source.Entries.Count) return source;
            if (toIndex < 0 || toIndex >= source.Entries.Count) return source;
            if (fromIndex == toIndex) return source;

            var reordered = new List<PlaylistEntry>(source.Entries);
            var moved = reordered[fromIndex];
            reordered.RemoveAt(fromIndex);
            reordered.Insert(toIndex, moved);
            return WithEntries(source, reordered, updatedAtUtc);
        }

        /// <summary>
        /// Index of the like matching <paramref name="primary"/>, or -1. A like's identity is
        /// its PRIMARY candidate only (LikeEntry has no EntryId - see its own header): a like
        /// is either present or not for a given track, so unlike a playlist entry there is no
        /// meaningful duplicate to distinguish.
        /// </summary>
        public static int IndexOfLike(IReadOnlyList<LikeEntry> likes, TrackReference primary)
        {
            for (int i = 0; i < likes.Count; i++)
            {
                var candidates = likes[i].Candidates;
                if (candidates.Count > 0 && candidates[0].Equals(primary)) return i;
            }
            return -1;
        }

        // --- Phase G: "Recently played" history (design/ui-plan-home.html §05) ---

        /// <summary>
        /// §05: "cap the list at 12." The cap is what keeps whole-document rewrites cheap and
        /// keeps the shelf a recency list rather than an ever-growing log.
        /// </summary>
        public const int RecentCap = 12;

        /// <summary>
        /// Index of the history row for a container, or -1. Identity is
        /// (<paramref name="kind"/>, <paramref name="containerKey"/>) - NOT EntryId, which
        /// exists only so "Remove from Recently played" can name one row unambiguously. The
        /// key comparison is Ordinal because every producer of a ContainerKey normalizes it
        /// first (AlbumKey lowercases as step 2), so a culture-aware compare would buy nothing
        /// and cost the Turkish-I class of surprise.
        /// </summary>
        public static int IndexOfRecent(IReadOnlyList<RecentEntry> recents, RecentKind kind, string containerKey)
        {
            for (int i = 0; i < recents.Count; i++)
            {
                if (recents[i].Kind == kind && string.Equals(recents[i].ContainerKey, containerKey, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        /// <summary>
        /// §05's dedupe rule: "moving an existing entry to the front and incrementing its count
        /// rather than appending; cap the list at 12."
        ///
        /// An existing row keeps its <c>EntryId</c> and its accumulated <c>PlayCount</c> but
        /// takes the fresh timestamp and the fresh display snapshot - a renamed playlist or a
        /// retagged album should show its current name, and the snapshot is only ever a
        /// fallback for when the container can't be resolved, so a stale one is strictly worse.
        ///
        /// <paramref name="newEntryId"/> is passed in rather than generated here for the same
        /// reason <c>updatedAtUtc</c> is throughout this class: these transforms stay pure, so a
        /// test can assert on the result instead of on a Guid it cannot predict. It is only
        /// consumed when the row is genuinely new.
        /// </summary>
        public static IReadOnlyList<RecentEntry> RecordRecent(
            IReadOnlyList<RecentEntry> current,
            RecentKind kind,
            string containerKey,
            string title,
            string subtitle,
            DateTimeOffset playedAtUtc,
            string newEntryId)
        {
            int existing = IndexOfRecent(current, kind, containerKey);

            var updated = new RecentEntry
            {
                EntryId = existing >= 0 ? current[existing].EntryId : newEntryId,
                Kind = kind,
                ContainerKey = containerKey,
                Title = title,
                Subtitle = subtitle,
                PlayedAtUtc = playedAtUtc,
                PlayCount = (existing >= 0 ? current[existing].PlayCount : 0) + 1,
            };

            var result = new List<RecentEntry>(Math.Min(current.Count + 1, RecentCap));
            result.Add(updated);
            for (int i = 0; i < current.Count && result.Count < RecentCap; i++)
            {
                if (i == existing) continue;
                result.Add(current[i]);
            }
            return result;
        }

        /// <summary>
        /// "Remove from Recently played" (§05 - "without it, history is a list the user writes
        /// to and can never edit"). Matched on EntryId; returns the source list unchanged when
        /// nothing matched so the caller can skip a pointless whole-document write.
        /// </summary>
        public static IReadOnlyList<RecentEntry> RemoveRecent(IReadOnlyList<RecentEntry> current, string entryId)
        {
            int index = -1;
            for (int i = 0; i < current.Count; i++)
            {
                if (string.Equals(current[i].EntryId, entryId, StringComparison.Ordinal)) { index = i; break; }
            }
            if (index < 0) return current;

            var result = new List<RecentEntry>(current.Count - 1);
            for (int i = 0; i < current.Count; i++)
            {
                if (i != index) result.Add(current[i]);
            }
            return result;
        }

        // --- Phase G: Home's shelf layout (design/ui-plan-home.html §04) ---

        /// <summary>
        /// §04's default order, and the source of truth for it. "Recently played artists" ships
        /// LAST and DISABLED - six shelves out of the box is more scrolling than a default
        /// should ask for, and its whole point is that it is one Menu press away.
        /// </summary>
        private static readonly ShelfKind[] DefaultShelfOrder =
        {
            ShelfKind.RecentlyPlayed,
            ShelfKind.RecentlyAdded,
            ShelfKind.Playlists,
            ShelfKind.LikedSongs,
            ShelfKind.FromYourLibrary,
            ShelfKind.RecentArtists,
        };

        /// <summary>
        /// RE-DECIDED 2026-08-15 (Noah's call, Home dock feedback session): the "mode changing
        /// stuff" - a launch screen with up to five shelf kinds live at once - wasn't a goal he
        /// wanted kept. Only Recently played and From your library ship on by default now; the
        /// other four (Recently added, Playlists, Liked songs, Recently played artists) default
        /// OFF, same as RecentArtists always has, and stay one Menu press away via "Show hidden
        /// shelves…" - nothing about that path changed, only which kinds start on it.
        ///
        /// HomeViewModel.RebuildShelfList still surfaces some of these four automatically as
        /// FILLER when Recently played is too thin to be worth showing (Noah: "how can we
        /// address [a sparse library looking empty]... use the alternative shelves to address
        /// [it]") - that is a presentation-layer decision layered on top of this default, not a
        /// change to it. A shelf a player explicitly re-enables via the Menu is a different,
        /// stronger signal than one Home is temporarily borrowing as filler; HomeViewModel keeps
        /// the two apart with a session-only suppression set rather than persisting anything
        /// here, so this default stays the single source of truth for "what a fresh install
        /// looks like."
        /// </summary>
        private static bool DefaultEnabled(ShelfKind kind)
            => kind == ShelfKind.RecentlyPlayed || kind == ShelfKind.FromYourLibrary;

        /// <summary>
        /// Turns whatever was stored into a complete, duplicate-free layout covering every
        /// <see cref="ShelfKind"/> this build knows about.
        ///
        /// This is the single place three otherwise-scattered concerns are handled, and each is
        /// a real case rather than defensive padding:
        /// <list type="bullet">
        /// <item>An EMPTY stored list (a v1 file, or a first launch) becomes the default order -
        /// so "never customised" needs no separate representation and no null check upstream.</item>
        /// <item>A stored list MISSING a kind (this build added a shelf since the file was
        /// written, or an older build dropped one it did not recognise) gets that kind appended
        /// at its default enabled-ness, rather than the shelf being invisible forever with no
        /// way to bring it back.</item>
        /// <item>A DUPLICATE kind keeps its first occurrence. Nothing should produce one, but a
        /// layout with a shelf listed twice would render that shelf twice, and two shelves with
        /// the same identity make "Move shelf up" ambiguous.</item>
        /// </list>
        /// </summary>
        public static IReadOnlyList<ShelfPreference> NormalizeShelves(IReadOnlyList<ShelfPreference> stored)
        {
            var result = new List<ShelfPreference>(DefaultShelfOrder.Length);
            var seen = new HashSet<ShelfKind>();

            foreach (var preference in stored)
            {
                if (!seen.Add(preference.Kind)) continue;
                result.Add(preference);
            }

            foreach (var kind in DefaultShelfOrder)
            {
                if (seen.Contains(kind)) continue;
                result.Add(new ShelfPreference { Kind = kind, Enabled = DefaultEnabled(kind) });
            }

            return result;
        }

        /// <summary>
        /// "Move shelf up" / "Move shelf down". <paramref name="delta"/> is -1 or +1.
        ///
        /// The move is over the WHOLE normalized list, hidden shelves included, which is
        /// deliberate and is the only shape that behaves sanely: moving past a hidden shelf
        /// would otherwise take two presses with no visible feedback on the first, and the
        /// stored order has to keep meaning something for a shelf the user later un-hides.
        /// Clamps at the edges (returns the source unchanged) rather than wrapping, matching
        /// LibraryViewModel.StepLetter's reasoning - a repeated press at the end should be a
        /// safe no-op, not a surprise jump to the other end.
        /// </summary>
        public static IReadOnlyList<ShelfPreference> MoveShelf(IReadOnlyList<ShelfPreference> current, ShelfKind kind, int delta)
        {
            int from = IndexOfShelf(current, kind);
            if (from < 0) return current;

            int to = from + delta;
            if (to < 0 || to >= current.Count || delta == 0) return current;

            var reordered = new List<ShelfPreference>(current);
            var moved = reordered[from];
            reordered.RemoveAt(from);
            reordered.Insert(to, moved);
            return reordered;
        }

        /// <summary>"Hide this shelf" / "Show hidden shelves…". Position is preserved, so un-hiding puts the shelf back where it was rather than at the end.</summary>
        public static IReadOnlyList<ShelfPreference> SetShelfEnabled(IReadOnlyList<ShelfPreference> current, ShelfKind kind, bool enabled)
        {
            int index = IndexOfShelf(current, kind);
            if (index < 0 || current[index].Enabled == enabled) return current;

            var result = new List<ShelfPreference>(current);
            result[index] = new ShelfPreference { Kind = kind, Enabled = enabled };
            return result;
        }

        public static int IndexOfShelf(IReadOnlyList<ShelfPreference> shelves, ShelfKind kind)
        {
            for (int i = 0; i < shelves.Count; i++)
            {
                if (shelves[i].Kind == kind) return i;
            }
            return -1;
        }
    }
}
