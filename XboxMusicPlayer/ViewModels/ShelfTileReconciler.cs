using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// Phase G - the same Remove/Insert/Move-only reconcile AlbumTileReconciler performs, over
    /// ShelfTileViewModel keyed on its own <see cref="ShelfTileViewModel.Key"/>. Never Clear():
    /// a crawl publishes roughly once a second and rebuilds every shelf, so a Reset here would
    /// destroy a player's gamepad focus about once a second for the length of a crawl.
    ///
    /// ⚠ DELIBERATE DEVIATION FROM THE APPROVED DESIGN, recorded per CLAUDE.md's rule about
    /// implementing a mockup literally. §04 says "every other shelf goes through
    /// ViewModels/AlbumTileReconciler.cs - the existing O(n) reconcile-in-place algorithm". That
    /// file is typed to AlbumTileViewModel and identifies rows by Album.Id, and three of the six
    /// shelf kinds hold no albums at all (artists, playlists, Liked Songs), while "Recently
    /// played" mixes kinds inside one strip. The load-bearing part of that instruction is the
    /// ALGORITHM AND ITS DISCIPLINE, not the literal file, so this is a second instance of it
    /// rather than a call into the first - the same structure, the same O(n) membership set, the
    /// same "no Move pass shortcut" reasoning, one field different.
    /// </summary>
    internal static class ShelfTileReconciler
    {
        public static void Reconcile(ObservableCollection<ShelfTileViewModel> current, IReadOnlyList<ShelfTileViewModel> target)
        {
            var targetKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tile in target) targetKeys.Add(tile.Key);

            for (int i = current.Count - 1; i >= 0; i--)
            {
                if (!targetKeys.Contains(current[i].Key)) current.RemoveAt(i);
            }

            // Membership of what SURVIVED the removal pass, kept up to date as rows are inserted
            // so "is this key present at all" stays an O(1) question throughout.
            var currentKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tile in current) currentKeys.Add(tile.Key);

            for (int i = 0; i < target.Count; i++)
            {
                if (i < current.Count && current[i].Key == target[i].Key)
                {
                    // Same tile, possibly refreshed backing data (a container that just resolved
                    // as the crawl published, a renamed playlist). Update in place - replacing
                    // the instance would cost the row its container and its focus.
                    if (!ReferenceEquals(current[i], target[i])) current[i].UpdateFrom(target[i]);
                    continue;
                }

                if (!currentKeys.Contains(target[i].Key))
                {
                    current.Insert(i, target[i]);
                    currentKeys.Add(target[i].Key);
                    continue;
                }

                int existingIndex = IndexOfKey(current, target[i].Key, i);
                if (existingIndex >= 0)
                {
                    current.Move(existingIndex, i);
                    if (!ReferenceEquals(current[i], target[i])) current[i].UpdateFrom(target[i]);
                }
                else
                {
                    // currentKeys said present but the probe disagreed - only reachable if the
                    // two have drifted. Insert rather than drop the row.
                    current.Insert(i, target[i]);
                    currentKeys.Add(target[i].Key);
                }
            }
        }

        private static int IndexOfKey(ObservableCollection<ShelfTileViewModel> list, string key, int fromIndex)
        {
            for (int i = fromIndex; i < list.Count; i++)
            {
                if (list[i].Key == key) return i;
            }
            for (int i = 0; i < fromIndex && i < list.Count; i++)
            {
                if (list[i].Key == key) return i;
            }
            return -1;
        }
    }
}
