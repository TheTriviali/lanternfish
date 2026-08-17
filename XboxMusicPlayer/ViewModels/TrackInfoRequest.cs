using System;
using System.Collections.Generic;
using Lanternfish.Core.Models;

namespace Lanternfish.ViewModels
{
    /// <summary>Navigation payload for the read-only Track Info Frame destination.</summary>
    public sealed class TrackInfoRequest
    {
        public TrackInfoRequest(Track primary, IReadOnlyList<Track>? candidates = null)
        {
            Primary = primary ?? throw new ArgumentNullException(nameof(primary));
            Candidates = candidates != null && candidates.Count > 0 ? candidates : new[] { primary };
        }

        public Track Primary { get; }
        public IReadOnlyList<Track> Candidates { get; }

        public Core.Library.TrackMergeResult ToMergeResult()
            => new Core.Library.TrackMergeResult { Primary = Primary, Candidates = Candidates };

        /// <summary>
        /// Personal-library rows carry durable references rather than live Track objects. Build
        /// an intentionally sparse snapshot from facts already on that row; do not resolve a
        /// source merely to decorate Track Info.
        /// </summary>
        public static TrackInfoRequest FromReferences(
            string title, string artist, string album, TimeSpan duration,
            IReadOnlyList<Lanternfish.Personal.TrackReference> references)
        {
            var candidates = new List<Track>();
            foreach (var reference in references)
            {
                candidates.Add(new Track
                {
                    Id = reference.TrackId,
                    SourceId = reference.SourceId,
                    Title = title ?? string.Empty,
                    Artist = artist ?? string.Empty,
                    Album = album ?? string.Empty,
                    Duration = duration,
                });
            }

            var primary = candidates.Count > 0 ? candidates[0] : new Track
            {
                Title = title ?? string.Empty, Artist = artist ?? string.Empty,
                Album = album ?? string.Empty, Duration = duration,
            };
            return new TrackInfoRequest(primary, candidates);
        }
    }
}
