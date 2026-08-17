using System;
using System.ComponentModel;

namespace Lanternfish.Player
{
    /// <summary>
    /// One rendered line in the Player's lyric overlay (P5 - see design/player-vnext-spec.md
    /// §8.6). Deliberately tiny: the overlay is paint-only, so a row has no commands, no
    /// focus state, and nothing to dispose.
    ///
    /// <para>
    /// <see cref="Start"/> is null for an unsynced document, which is exactly what makes the
    /// two cases one code path: the follow logic simply never finds an active line, the
    /// column stays where the user left it, and the right-stick scroll is the only thing
    /// moving it.
    /// </para>
    /// </summary>
    internal sealed class LyricLineRowViewModel : INotifyPropertyChanged
    {
        private bool _isActive;

        public LyricLineRowViewModel(string text, TimeSpan? start)
        {
            Text = text;
            Start = start;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Text { get; }

        /// <summary>Null when the source document carried no timing for this line.</summary>
        public TimeSpan? Start { get; }

        /// <summary>The line playback is currently on. At most one row has this set.</summary>
        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive == value) return;
                _isActive = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
            }
        }
    }
}
