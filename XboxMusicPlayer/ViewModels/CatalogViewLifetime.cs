using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using Lanternfish.Core.Library;
using Lanternfish.Playback;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// UI-thread lifetime for page work that must stop even when Unloaded never fires.
    /// Capture Token before an await. It stays canceled across rapid hide/show cycles.
    /// The owner starts initial work. Resume only runs for a later admission, after the
    /// catalog is resident (including an empty catalog), or immediately for cache-only views.
    /// </summary>
    internal sealed class CatalogViewLifetime : IDisposable
    {
        private readonly MusicLibrary? _library;
        private readonly Action _suspend;
        private readonly Action _resume;
        private CancellationTokenSource? _active;
        private bool _disposed;

        public bool IsActive => _active != null;
        public CancellationToken Token => _active?.Token ?? new CancellationToken(canceled: true);

        public CatalogViewLifetime(MusicLibrary? library, Action suspend, Action resume)
        {
            _library = library;
            _suspend = suspend;
            _resume = resume;
            if (CanStart) _active = new CancellationTokenSource();
            AppForegroundState.Changed += OnForegroundChanged;
            if (library != null) library.PropertyChanged += OnLibraryChanged;
        }

        private bool CanStart => AppForegroundState.IsForeground && (_library == null || _library.IsIndexResident);

        private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MusicLibrary.IsIndexResident)) TryResume();
        }

        private void OnForegroundChanged(bool foreground)
        {
            if (foreground) TryResume();
            else Stop();
        }

        private void TryResume()
        {
            if (_disposed || IsActive || !CanStart) return;
            _active = new CancellationTokenSource();
            _resume();
        }

        private void Stop()
        {
            var retired = _active;
            if (retired == null) return;
            _active = null;
            try { retired.Cancel(); }
            catch (AggregateException ex) { Debug.WriteLine("[View] Cancellation failed: " + ex); }
            finally { retired.Dispose(); }
            _suspend();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            AppForegroundState.Changed -= OnForegroundChanged;
            if (_library != null) _library.PropertyChanged -= OnLibraryChanged;
            Stop();
        }
    }
}
