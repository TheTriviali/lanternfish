using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Core;
using Lanternfish.Core.Models;

namespace Lanternfish.Core.Library
{
    // The real (WinRT-backed) implementations of MusicLibrary's two seams. They live apart
    // from MusicLibrary.cs for one concrete reason: that file stays free of every `Windows.*`
    // reference, so the refresh state machine and the collection reconcile - the parts
    // is close to the parts of this codebase most prone to plausible-looking wrong code when rushed - can be
    // compiled and exercised in a plain console harness against fakes. Everything that
    // genuinely needs package identity or a XAML dispatcher is here, and there is
    // deliberately almost no logic in it: both classes are thin enough to review by eye,
    // which is the point of concentrating the untestable surface in one small place.

    /// <summary>
    /// Marshals onto the XAML UI thread via the CoreDispatcher captured at construction.
    ///
    /// ⚠ Capture the dispatcher on the UI thread. `Window.Current` is null on every
    /// non-UI thread, so fetching a dispatcher lazily from inside a background crawl is a
    /// null-reference bug waiting to happen - which is exactly why this takes one as a
    /// constructor argument instead of reaching for it on demand. Note that App's field
    /// initializers run BEFORE Window.Current exists, so MusicLibrary cannot be constructed
    /// there (see item 12 in CHANGELOG.md's Phase 6.5 entry): construct it from OnLaunched after the window
    /// is up, or from a page.
    /// </summary>
    public sealed class CoreDispatcherUiScheduler : IUiScheduler
    {
        private readonly CoreDispatcher _dispatcher;

        public CoreDispatcherUiScheduler(CoreDispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        public bool HasAccess => _dispatcher.HasThreadAccess;

        public async Task RunAsync(Action action)
        {
            // The TaskCompletionSource is not ceremony: awaiting RunAsync's IAsyncAction
            // alone reports only that the callback ran, and an exception thrown inside it
            // surfaces on the UI thread as an unhandled crash rather than faulting the
            // caller's await. Routing it through the TCS gives the caller the exception it
            // would have gotten had the work run inline - which is what the try/catch in
            // MusicLibrary.RefreshSourceAsync is written to expect.
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool accepted = await _dispatcher.TryRunAsync(CoreDispatcherPriority.Normal, () =>
            {
                try
                {
                    action();
                    completion.SetResult(true);
                }
                catch (Exception ex)
                {
                    completion.SetException(ex);
                }
            });
            if (!accepted) throw new OperationCanceledException("The UI dispatcher is unavailable.");
            await completion.Task;
        }
    }

    /// <summary>
    /// Pass-through to LibraryIndex's static API. Exists purely so MusicLibrary depends on
    /// an interface it can be tested against rather than on Windows.Storage directly - there
    /// is no behaviour here to get wrong, and there should never be any added.
    /// </summary>
    public sealed class LibraryIndexSnapshotStore : ILibrarySnapshotStore
    {
        public Task<LibrarySnapshot?> LoadAsync(string sourceId, CancellationToken ct = default)
            => LibraryIndex.LoadAsync(sourceId, ct);

        public Task SaveAsync(string sourceId, IReadOnlyList<Album> albums, CancellationToken ct = default)
            => LibraryIndex.SaveAsync(sourceId, albums, ct);

        public Task DeleteAsync(string sourceId)
            => LibraryIndex.DeleteAsync(sourceId);
    }
}
