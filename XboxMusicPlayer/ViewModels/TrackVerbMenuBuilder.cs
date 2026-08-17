using System;
using System.Collections.Generic;

namespace Lanternfish.ViewModels
{
    /// <summary>The actions every individual track exposes, independent of the list that showed it.</summary>
    public sealed class TrackVerbActions
    {
        public Action PlayNow { get; init; } = null!;
        public Action PlayNext { get; init; } = null!;
        public Action AddToQueue { get; init; } = null!;
        public bool IsLikedAtOpen { get; init; }
        public Action ToggleLike { get; init; } = null!;
        public Action AddToPlaylist { get; init; } = null!;
        public Action? GoToAlbum { get; init; }
        public Action? GoToArtist { get; init; }
        /// <summary>Null on Track Info itself, preventing a self-referential menu entry.</summary>
        public Action? TrackInformation { get; init; }
    }

    public static class TrackVerbMenuBuilder
    {
        /// <summary>
        /// Builds the stable track-scoped portion of a menu. Like's label is an open-time
        /// snapshot; the supplied delegate must still act against live personal state.
        /// </summary>
        public static List<ContextMenuItem> Build(TrackVerbActions actions)
        {
            var items = new List<ContextMenuItem>
            {
                new ContextMenuItem("Play now", actions.PlayNow),
                new ContextMenuItem("Play next", actions.PlayNext),
                new ContextMenuItem("Add to queue", actions.AddToQueue),
                new ContextMenuItem(actions.IsLikedAtOpen ? "Unlike" : "Like", actions.ToggleLike),
                new ContextMenuItem("Add to playlist…", actions.AddToPlaylist),
            };

            if (actions.GoToAlbum != null) items.Add(new ContextMenuItem("Go to album", actions.GoToAlbum));
            if (actions.GoToArtist != null) items.Add(new ContextMenuItem("Go to artist", actions.GoToArtist));
            if (actions.TrackInformation != null) items.Add(new ContextMenuItem("Track information", actions.TrackInformation));
            return items;
        }
    }
}
