using System;
using System.Diagnostics;
using System.Threading;

namespace Lanternfish.Player.Logic.Player
{
    /// <summary>
    /// Cancel invokes registered callbacks synchronously. A failing callback must
    /// not abort background cleanup. Ownership and synchronization stay with callers.
    /// </summary>
    public static class CancellationCleanup
    {
        public static void Cancel(CancellationTokenSource source)
        {
            try { source.Cancel(); }
            catch (AggregateException ex)
            {
                // Source error messages can include authenticated URIs.
                Debug.WriteLine("[Cancellation] Failed callbacks: " + ex.InnerExceptions.Count);
            }
        }

        public static void CancelAndDispose(CancellationTokenSource? source)
        {
            if (source == null) return;
            try { Cancel(source); }
            finally { source.Dispose(); }
        }
    }
}
