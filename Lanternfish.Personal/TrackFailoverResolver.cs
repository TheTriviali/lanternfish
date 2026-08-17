using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Lanternfish.Personal
{
    /// <summary>One candidate's failure reason - kept so a caller can report "tried 3 sources, all unavailable" instead of one opaque error.</summary>
    public readonly struct TrackFailoverFailure
    {
        public TrackFailoverFailure(TrackReference candidate, string error)
        {
            Candidate = candidate;
            Error = error;
        }

        public TrackReference Candidate { get; }
        public string Error { get; }
    }

    /// <summary>The outcome of trying a candidate list in order. Resolved/Value are both null together on total failure - check Resolved, not Value's default, since T may itself be a value type in future callers.</summary>
    public sealed class TrackFailoverResult<T>
    {
        public TrackReference? Resolved { get; init; }
        public T? Value { get; init; }
        public IReadOnlyList<TrackFailoverFailure> Failures { get; init; } = Array.Empty<TrackFailoverFailure>();

        public bool Succeeded => Resolved != null;
    }

    /// <summary>
    /// Pure candidate-list walker - no WinRT, no knowledge of IMusicSource. The caller
    /// supplies tryResolve (in the UWP project: look up the candidate's SourceId in
    /// PlaybackEngine's registered sources, then call source.ResolveStreamUriAsync), and
    /// this class just tries candidates strictly in rank order and stops at the first
    /// success. Used for both halves of track-level failover per COMBINED-PLAN's Phase B:
    /// build-time (TryBuildItemAsync resolving a queue entry before playback starts) and
    /// runtime (PlaybackEngine's MediaFailed handler retrying the remaining candidates for
    /// whatever was just playing).
    /// </summary>
    public static class TrackFailoverResolver
    {
        public static async Task<TrackFailoverResult<T>> ResolveAsync<T>(
            IReadOnlyList<TrackReference> candidates,
            Func<TrackReference, Task<T>> tryResolve)
        {
            var failures = new List<TrackFailoverFailure>();

            foreach (var candidate in candidates)
            {
                try
                {
                    var value = await tryResolve(candidate).ConfigureAwait(false);
                    return new TrackFailoverResult<T> { Resolved = candidate, Value = value, Failures = failures };
                }
                catch (Exception ex)
                {
                    failures.Add(new TrackFailoverFailure(candidate, ex.Message));
                }
            }

            return new TrackFailoverResult<T> { Resolved = null, Value = default, Failures = failures };
        }
    }
}
