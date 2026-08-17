using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Extracted from LibraryViewModel.ReconcileAlbums (Phase C, see HANDOFF.md) so
    /// ArtistPage's own album grid - one artist's albums, not the whole library - shares
    /// the exact same in-place reconcile discipline instead of a second hand-rolled copy.
    /// Behavior and complexity notes are unchanged from the original; see git history
    /// (LibraryViewModel.cs, Phase 7a/2026-08-07 scalability pass) for the full reasoning
    /// on why this is Remove/Insert/Move-only (never Clear()) and why the O(n²) traps it
    /// avoids matter at library scale.
    /// </summary>
    internal static class AlbumTileReconciler
    {
        public static void Reconcile(ObservableCollection<AlbumTileViewModel> current, IReadOnlyList<Core.Models.Album> target)
        {
            var targetIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var album in target) targetIds.Add(album.Id);

            for (int i = current.Count - 1; i >= 0; i--)
            {
                if (!targetIds.Contains(current[i].Album.Id)) current.RemoveAt(i);
            }

            // Membership of what SURVIVED the removal pass, maintained as rows are inserted
            // below so "is this id present at all" stays an O(1) question throughout.
            var currentIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tile in current) currentIds.Add(tile.Album.Id);

            for (int i = 0; i < target.Count; i++)
            {
                if (i < current.Count && current[i].Album.Id == target[i].Id)
                {
                    if (!ReferenceEquals(current[i].Album, target[i])) current[i].UpdateAlbum(target[i]);
                    continue;
                }

                if (!currentIds.Contains(target[i].Id))
                {
                    current.Insert(i, new AlbumTileViewModel(target[i]));
                    currentIds.Add(target[i].Id);
                    continue;
                }

                int existingIndex = IndexOfId(current, target[i].Id, i);
                if (existingIndex >= 0)
                {
                    current.Move(existingIndex, i);
                    if (!ReferenceEquals(current[i].Album, target[i])) current[i].UpdateAlbum(target[i]);
                }
                else
                {
                    // currentIds said present but the probe disagreed - only reachable if that
                    // set and the collection have drifted. Insert rather than drop the row.
                    current.Insert(i, new AlbumTileViewModel(target[i]));
                    currentIds.Add(target[i].Id);
                }
            }

            // Anything left dangling past target's length was already excluded by the Remove
            // pass above (it only kept ids present in target) - nothing further to trim.
        }

        private static int IndexOfId(ObservableCollection<AlbumTileViewModel> list, string id, int fromIndex)
        {
            for (int i = fromIndex; i < list.Count; i++)
            {
                if (list[i].Album.Id == id) return i;
            }
            // Defensive only - see Reconcile's own call site; a not-yet-placed id can't
            // actually end up before fromIndex given how this is always invoked.
            for (int i = 0; i < fromIndex && i < list.Count; i++)
            {
                if (list[i].Album.Id == id) return i;
            }
            return -1;
        }
    }
}
