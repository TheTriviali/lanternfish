using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lanternfish.Player.Logic.Library;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class PagedDirectoryWalkTests
    {
        private sealed class Folder
        {
            public List<Folder> Children { get; } = new();
            public List<string> Files { get; } = new();
            public bool UnreadableFiles { get; set; }
        }

        private static Task<IReadOnlyList<T>> Page<T>(IEnumerable<T> items, uint offset, uint size)
            => Task.FromResult<IReadOnlyList<T>>(items.Skip((int)offset).Take((int)size).ToArray());

        private static Task<IReadOnlyList<Folder>> Folders(Folder f, uint offset, uint size)
            => Page(f.Children, offset, size);

        private static Task<IReadOnlyList<string>> Files(Folder f, uint offset, uint size)
            => f.UnreadableFiles ? Task.FromException<IReadOnlyList<string>>(new UnauthorizedAccessException())
                : Page(f.Files, offset, size);

        [Fact]
        public async Task PagesAndVisitsInDepthFirstOrderWithGlobalMatchLimit()
        {
            var root = new Folder();
            var first = new Folder();
            var child = new Folder();
            var second = new Folder();
            root.Children.AddRange(new[] { first, second });
            first.Files.AddRange(new[] { "skip.txt", "a.mp3", "b.mp3", "skip.dat", "c.mp3" });
            first.Children.Add(child);
            child.Files.Add("d.mp3");
            second.Files.Add("e.mp3");
            var visited = new List<string>();
            int requests = 0;
            int count = await PagedDirectoryWalk.VisitAsync(root, 4, 12, 2, Folders,
                (f, o, n) => { Assert.Equal(2u, n); requests++; return Files(f, o, n); },
                file => file.EndsWith(".mp3", StringComparison.Ordinal),
                file => { visited.Add(file); return Task.CompletedTask; }, CancellationToken.None);
            Assert.Equal(4, count);
            Assert.Equal(new[] { "a.mp3", "b.mp3", "c.mp3", "d.mp3" }, visited);
            Assert.Equal(4, requests);
        }

        [Fact]
        public async Task ProbeStopsAfterFirstMatchingFileWithoutFetchingRemainingPages()
        {
            var root = new Folder();
            var drive = new Folder();
            root.Children.Add(drive);
            drive.Files.AddRange(Enumerable.Range(0, 10000).Select(i => i + ".mp3"));
            int requests = 0;
            int count = await PagedDirectoryWalk.VisitAsync(root, 1, 12, 128, Folders,
                (f, o, n) => { requests++; Assert.Equal(0u, o); return Files(f, o, n); },
                _ => true, _ => Task.CompletedTask, CancellationToken.None);
            Assert.Equal(1, count);
            Assert.Equal(1, requests);
        }

        [Fact]
        public async Task UnreadableFilesStillAllowChildFoldersAndSiblingDevices()
        {
            var root = new Folder();
            var unreadable = new Folder { UnreadableFiles = true };
            var child = new Folder();
            var sibling = new Folder();
            root.Children.AddRange(new[] { unreadable, sibling });
            unreadable.Children.Add(child);
            child.Files.Add("child.mp3");
            sibling.Files.Add("sibling.mp3");
            var visited = new List<string>();
            await PagedDirectoryWalk.VisitAsync(root, 20, 12, 1, Folders, Files, _ => true,
                file => { visited.Add(file); return Task.CompletedTask; }, CancellationToken.None);
            Assert.Equal(new[] { "child.mp3", "sibling.mp3" }, visited);
        }

        [Fact]
        public async Task DepthLimitDoesNotFetchForbiddenChildPages()
        {
            var root = new Folder();
            var drive = new Folder();
            var child = new Folder();
            root.Children.Add(drive);
            drive.Children.Add(child);
            drive.Files.Add("root.mp3");
            child.Files.Add("child.mp3");
            var visited = new List<string>();
            await PagedDirectoryWalk.VisitAsync(root, 20, 0, 4,
                (f, o, n) => { Assert.Same(root, f); return Folders(f, o, n); }, Files, _ => true,
                f => { visited.Add(f); return Task.CompletedTask; }, CancellationToken.None);
            Assert.Equal(new[] { "root.mp3" }, visited);
        }

        [Fact]
        public async Task CancellationDuringNonCancelablePagePreventsVisitingAnyFiles()
        {
            var root = new Folder();
            var drive = new Folder();
            root.Children.Add(drive);
            using var ct = new CancellationTokenSource();
            var pending = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
            int visits = 0;
            var scan = PagedDirectoryWalk.VisitAsync(root, 10, 12, 4, Folders,
                (_, _, _) => pending.Task, _ => true,
                _ => { visits++; return Task.CompletedTask; }, ct.Token);
            ct.Cancel();
            pending.SetResult(new[] { "old.mp3" });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
            Assert.Equal(0, visits);
        }

        [Fact]
        public async Task VisitorExceptionIsNotMistakenForAnUnreadableDirectory()
        {
            var root = new Folder();
            var drive = new Folder();
            root.Children.Add(drive);
            drive.Files.Add("audio.mp3");
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                PagedDirectoryWalk.VisitAsync(root, 10, 12, 4, Folders, Files, _ => true,
                    _ => throw new InvalidOperationException("visit failure"), CancellationToken.None));
        }
    }
}
