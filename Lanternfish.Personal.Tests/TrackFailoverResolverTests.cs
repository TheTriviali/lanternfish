using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;
using Lanternfish.Personal;

namespace Lanternfish.Personal.Tests
{
    public class TrackFailoverResolverTests
    {
        private static TrackReference Ref(string sourceId, string trackId) =>
            new TrackReference { SourceId = sourceId, TrackId = trackId };

        [Fact]
        public async Task ResolveAsync_FirstCandidateSucceeds_StopsThere()
        {
            var candidates = new[] { Ref("a", "1"), Ref("b", "1"), Ref("c", "1") };
            var attempted = new List<string>();

            var result = await TrackFailoverResolver.ResolveAsync<string>(candidates, c =>
            {
                attempted.Add(c.SourceId);
                return Task.FromResult($"stream-from-{c.SourceId}");
            });

            Assert.True(result.Succeeded);
            Assert.Equal("a", result.Resolved!.SourceId);
            Assert.Equal("stream-from-a", result.Value);
            Assert.Single(attempted); // never tried b or c
            Assert.Empty(result.Failures);
        }

        [Fact]
        public async Task ResolveAsync_TriesInOrder_FallsBackPastFailures()
        {
            var candidates = new[] { Ref("a", "1"), Ref("b", "1"), Ref("c", "1") };
            var attempted = new List<string>();

            var result = await TrackFailoverResolver.ResolveAsync<string>(candidates, c =>
            {
                attempted.Add(c.SourceId);
                if (c.SourceId == "a") throw new InvalidOperationException("source a unreachable");
                if (c.SourceId == "b") throw new InvalidOperationException("source b unreachable");
                return Task.FromResult("stream-from-c");
            });

            Assert.True(result.Succeeded);
            Assert.Equal("c", result.Resolved!.SourceId);
            Assert.Equal(new[] { "a", "b", "c" }, attempted); // strict rank order, both failures tried first
            Assert.Equal(2, result.Failures.Count);
            Assert.Equal("a", result.Failures[0].Candidate.SourceId);
            Assert.Contains("unreachable", result.Failures[0].Error);
            Assert.Equal("b", result.Failures[1].Candidate.SourceId);
        }

        [Fact]
        public async Task ResolveAsync_AllCandidatesFail_ReportsEveryFailure_DoesNotThrow()
        {
            var candidates = new[] { Ref("a", "1"), Ref("b", "1") };

            var result = await TrackFailoverResolver.ResolveAsync<string>(candidates, c =>
                throw new InvalidOperationException($"{c.SourceId} down"));

            Assert.False(result.Succeeded);
            Assert.Null(result.Resolved);
            Assert.Equal(2, result.Failures.Count);
            Assert.Equal("a down", result.Failures[0].Error);
            Assert.Equal("b down", result.Failures[1].Error);
        }

        [Fact]
        public async Task ResolveAsync_EmptyCandidateList_FailsCleanly()
        {
            var result = await TrackFailoverResolver.ResolveAsync<string>(
                Array.Empty<TrackReference>(),
                _ => Task.FromResult("unreachable"));

            Assert.False(result.Succeeded);
            Assert.Empty(result.Failures);
        }
    }
}
