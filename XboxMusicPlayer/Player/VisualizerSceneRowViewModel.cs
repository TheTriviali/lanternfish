using System.ComponentModel;
using System.Runtime.CompilerServices;
using Lanternfish.Player.Logic.Visualizer;

namespace Lanternfish.Player
{
    internal sealed class VisualizerSceneRowViewModel : INotifyPropertyChanged
    {
        private bool _isCurrent;
        private bool _isFavorite;
        private bool _isEnabled;
        private bool _isFallback;

        public VisualizerSceneRowViewModel(VisualizerScene scene)
        {
            Scene = scene;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public VisualizerScene Scene { get; }
        public string SceneId => Scene.SceneId;
        public string DisplayName => Scene.DisplayName;
        public bool IsCurrent => _isCurrent;
        public bool IsFavorite => _isFavorite;
        public bool IsEnabled => _isEnabled;
        public bool IsFallback => _isFallback;
        public double DisabledOpacity => _isEnabled ? 1.0 : 0.42;
        public double CurrentAccentOpacity => _isCurrent ? 1.0 : 0.0;

        public string MarkerText
        {
            get
            {
                string marker = _isCurrent ? "NOW" : "";
                if (_isFavorite) marker += marker.Length == 0 ? "\u2605" : "  \u2605";
                if (!_isEnabled) marker += marker.Length == 0 ? "OFF" : "  OFF";
                if (_isFallback) marker += marker.Length == 0 ? "SAFE" : "  SAFE";
                return marker;
            }
        }

        public string AccessibleName => DisplayName +
            (_isCurrent ? ", current" : string.Empty) +
            (_isFavorite ? ", favorite" : string.Empty) +
            (_isEnabled ? ", enabled" : ", disabled") +
            (_isFallback ? ", fallback" : string.Empty);

        public void Update(bool isCurrent, bool isFavorite, bool isEnabled, bool isFallback)
        {
            if (_isCurrent == isCurrent && _isFavorite == isFavorite &&
                _isEnabled == isEnabled && _isFallback == isFallback)
            {
                return;
            }

            _isCurrent = isCurrent;
            _isFavorite = isFavorite;
            _isEnabled = isEnabled;
            _isFallback = isFallback;
            OnPropertyChanged(nameof(IsCurrent));
            OnPropertyChanged(nameof(IsFavorite));
            OnPropertyChanged(nameof(IsEnabled));
            OnPropertyChanged(nameof(IsFallback));
            OnPropertyChanged(nameof(DisabledOpacity));
            OnPropertyChanged(nameof(CurrentAccentOpacity));
            OnPropertyChanged(nameof(MarkerText));
            OnPropertyChanged(nameof(AccessibleName));
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
