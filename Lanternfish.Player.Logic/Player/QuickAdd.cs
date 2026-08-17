using System;
using System.Collections.Generic;

namespace Lanternfish.Player.Logic.Player
{
    /// <summary>
    /// One selectable playlist, reduced to the two fields quick-add resolution needs.
    /// Deliberately not <c>Lanternfish.Personal.Playlist</c>: this assembly stays free of the
    /// personal-library model so the resolution rules can be tested without constructing a
    /// whole persisted document.
    /// </summary>
    public readonly struct QuickAddPlaylist
    {
        public QuickAddPlaylist(string playlistId, string name)
        {
            PlaylistId = playlistId ?? string.Empty;
            Name = name ?? string.Empty;
        }

        public string PlaylistId { get; }
        public string Name { get; }
    }

    /// <summary>
    /// A resolved quick-add destination. The name is re-read from the live playlist on every
    /// resolve rather than trusted from persistence, so a renamed playlist shows its current
    /// name in the menu instead of the name it had when it was chosen.
    /// </summary>
    public sealed class QuickAddTarget
    {
        public QuickAddTarget(string playlistId, string name)
        {
            PlaylistId = playlistId ?? throw new ArgumentNullException(nameof(playlistId));
            Name = name ?? string.Empty;
        }

        public string PlaylistId { get; }
        public string Name { get; }
    }

    public enum QuickAddMenuItem
    {
        /// <summary>"Quick-add to &lt;name&gt;" — only when a saved target still resolves.</summary>
        QuickAddToTarget,

        /// <summary>"Choose playlist…" — the standard picker; always offered.</summary>
        ChoosePlaylist,

        /// <summary>"Set quick-add playlist…" — only when no valid target exists.</summary>
        SetQuickAddTarget,
    }

    /// <summary>
    /// Quick-add resolution and menu shape (Player vNext spec §5.4).
    ///
    /// The spec's requirement that a deleted or disconnected target be cleared "without an
    /// error dialog" is why <see cref="Resolve"/> returns null rather than throwing or
    /// reporting: an unresolvable id is an ordinary outcome, not a failure. The caller clears
    /// the persisted id and shows the no-target menu, which is indistinguishable to the user
    /// from never having set one.
    /// </summary>
    public static class QuickAddResolver
    {
        /// <summary>
        /// Matches a persisted playlist id against the playlists currently available.
        /// Returns null when the id is absent, empty, or no longer present — the signal to
        /// clear persistence and fall back to the no-target menu.
        /// </summary>
        public static QuickAddTarget? Resolve(
            string? savedPlaylistId,
            IReadOnlyList<QuickAddPlaylist> available)
        {
            if (available == null) throw new ArgumentNullException(nameof(available));
            if (string.IsNullOrEmpty(savedPlaylistId)) return null;

            for (int i = 0; i < available.Count; i++)
            {
                if (string.Equals(available[i].PlaylistId, savedPlaylistId, StringComparison.Ordinal))
                    return new QuickAddTarget(available[i].PlaylistId, available[i].Name);
            }

            return null;
        }

        /// <summary>
        /// The submenu contents for a tap on Add. Hold-A bypasses this entirely and opens the
        /// picker directly, so the plan never has to describe that route.
        /// </summary>
        public static IReadOnlyList<QuickAddMenuItem> Plan(QuickAddTarget? resolved)
        {
            if (resolved != null)
            {
                return new[]
                {
                    QuickAddMenuItem.QuickAddToTarget,
                    QuickAddMenuItem.ChoosePlaylist,
                };
            }

            return new[]
            {
                QuickAddMenuItem.ChoosePlaylist,
                QuickAddMenuItem.SetQuickAddTarget,
            };
        }
    }
}
