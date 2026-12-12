using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Lanternfish.Player.Logic.Library
{
    /// <summary>
    /// Walk a virtual device root in shallow pages, visiting matching files as
    /// they are discovered. Only the current page at each depth is retained.
    /// </summary>
    public static class PagedDirectoryWalk
    {
        public static async Task<int> VisitAsync<TFolder, TFile>(
            TFolder root, int maxFiles, int maxDepth, uint pageSize,
            Func<TFolder, uint, uint, Task<IReadOnlyList<TFolder>>> getFolders,
            Func<TFolder, uint, uint, Task<IReadOnlyList<TFile>>> getFiles,
            Func<TFile, bool> matches, Func<TFile, Task> visit, CancellationToken ct)
        {
            if (maxFiles < 0) throw new ArgumentOutOfRangeException(nameof(maxFiles));
            if (maxDepth < 0) throw new ArgumentOutOfRangeException(nameof(maxDepth));
            if (pageSize == 0 || pageSize > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(pageSize));
            ct.ThrowIfCancellationRequested();
            if (maxFiles == 0) return 0;

            int found = 0;
            async Task<bool> WalkAsync(TFolder folder, int depth)
            {
                if (found >= maxFiles) return false;
                ct.ThrowIfCancellationRequested();
                bool more = await VisitPagesAsync(
                    (offset, size) => getFiles(folder, offset, size), pageSize,
                    async file =>
                    {
                        if (!matches(file)) return true;
                        found++;
                        await visit(file);
                        return found < maxFiles;
                    }, ct);
                if (!more || depth >= maxDepth) return more;
                return await VisitPagesAsync(
                    (offset, size) => getFolders(folder, offset, size), pageSize,
                    child => WalkAsync(child, depth + 1), ct);
            }

            await VisitPagesAsync((offset, size) => getFolders(root, offset, size), pageSize,
                device => WalkAsync(device, 0), ct);
            return found;
        }

        private static async Task<bool> VisitPagesAsync<T>(
            Func<uint, uint, Task<IReadOnlyList<T>>> fetch, uint pageSize,
            Func<T, Task<bool>> visit, CancellationToken ct)
        {
            uint offset = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                IReadOnlyList<T> page;
                try { page = await fetch(offset, pageSize); }
                catch
                {
                    ct.ThrowIfCancellationRequested();
                    // An inaccessible directory does not prevent visiting its
                    // siblings, or visiting child folders after a file-list failure.
                    return true;
                }
                ct.ThrowIfCancellationRequested();
                foreach (var item in page)
                {
                    ct.ThrowIfCancellationRequested();
                    bool more = await visit(item);
                    ct.ThrowIfCancellationRequested();
                    if (!more) return false;
                }
                if ((uint)page.Count < pageSize) return true;
                offset = checked(offset + (uint)page.Count);
            }
        }
    }
}
