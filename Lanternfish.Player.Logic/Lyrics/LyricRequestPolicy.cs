using System;
using System.Collections.Generic;
using System.Threading;

namespace Lanternfish.Player.Logic.Lyrics
{
    /// <summary>
    /// Pure scheduling policy for P4. The production resource audit deliberately leaves
    /// next-track prefetch disabled until a real playback-preparation measurement proves
    /// that lyric I/O does not contend with MediaPlaybackList.
    /// </summary>
    public static class LyricRequestPolicy
    {
        public static IReadOnlyList<T> BuildPrefetchPlan<T>(
            IReadOnlyList<T> queue,
            int currentIndex,
            bool allowNextTracks)
        {
            if (queue == null) throw new ArgumentNullException(nameof(queue));
            var result = new List<T>(allowNextTracks ? 3 : 1);
            if (currentIndex < 0 || currentIndex >= queue.Count) return result;

            result.Add(queue[currentIndex]);
            if (!allowNextTracks) return result;
            for (var i = currentIndex + 1; i < queue.Count && result.Count < 3; i++)
            {
                result.Add(queue[i]);
            }

            return result;
        }
    }

    /// <summary>Latest-request-wins generation shared by the UWP cancellation adapter.</summary>
    public sealed class LatestLyricRequestGate
    {
        private long _generation;

        public long Begin() => Interlocked.Increment(ref _generation);

        public bool IsCurrent(long generation) => Interlocked.Read(ref _generation) == generation;

        public void Invalidate() => Interlocked.Increment(ref _generation);
    }
}
