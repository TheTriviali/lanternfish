using System.Threading;

namespace Lanternfish.Player.Logic.Player
{
    /// <summary>
    /// Keep the last usable presentation while the resident catalog is retired.
    /// Only the UI thread changes the gate; event producers may read it from other threads.
    /// </summary>
    public sealed class CatalogPresentationGate
    {
        private int _waitingForIndex;

        public bool WaitingForIndex => Volatile.Read(ref _waitingForIndex) != 0;

        public void Suspend() => Volatile.Write(ref _waitingForIndex, 1);

        public bool CanRefresh(bool foreground) => foreground && !WaitingForIndex;

        // A higher memory limit or foreground event alone is not a completed restore.
        public bool TryResume(bool foreground, bool indexResident)
        {
            if (!foreground || !indexResident) return false;
            return Interlocked.Exchange(ref _waitingForIndex, 0) != 0;
        }
    }
}
