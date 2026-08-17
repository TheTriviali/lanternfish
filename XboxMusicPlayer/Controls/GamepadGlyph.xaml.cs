using System;
using Lanternfish.Core;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Lanternfish.Controls
{
    public enum InputButton
    {
        A,
        B,
        X,
        Y,
        LeftShoulder,
        RightShoulder,
        RightTrigger,
        LeftTrigger,
        DPadLeft,
        DPadRight,
        DPadUp,
        DPadDown,
        View,
        Menu,
        RightStickUp,
        RightStickDown,
    }

    public sealed partial class GamepadGlyph : UserControl
    {
        public static readonly DependencyProperty ButtonProperty = DependencyProperty.Register(
            nameof(Button), typeof(InputButton), typeof(GamepadGlyph),
            new PropertyMetadata(InputButton.A, OnButtonChanged));

        private bool _subscribed;

        public InputButton Button
        {
            get => (InputButton)GetValue(ButtonProperty);
            set => SetValue(ButtonProperty, value);
        }

        public GamepadGlyph()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            UpdateVisual();
        }

        private static void OnButtonChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
            => ((GamepadGlyph)d).UpdateVisual();

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_subscribed)
            {
                InputGlyphSettings.ModeChanged += OnModeChanged;
                _subscribed = true;
            }
            UpdateVisual();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (!_subscribed) return;
            InputGlyphSettings.ModeChanged -= OnModeChanged;
            _subscribed = false;
        }

        private void OnModeChanged(object? sender, EventArgs e) => UpdateVisual();

        private void UpdateVisual()
        {
            if (GlyphRoot == null) return;

            FaceGlyph.Visibility = Visibility.Collapsed;
            KeycapGlyph.Visibility = Visibility.Collapsed;
            ShoulderGlyph.Visibility = Visibility.Collapsed;
            DPadGlyph.Visibility = Visibility.Collapsed;
            ViewGlyph.Visibility = Visibility.Collapsed;
            MenuGlyph.Visibility = Visibility.Collapsed;
            StickGlyph.Visibility = Visibility.Collapsed;
            Width = 15;

            if (InputGlyphSettings.Mode == InputGlyphMode.Keyboard)
            {
                string label = GamepadKeyboardMap.PreferredLabel(ToVirtualKey(Button));
                KeycapText.Text = label;
                KeycapGlyph.MinWidth = label.Length >= 5 ? 31 : label.Length >= 3 ? 24 : 17;
                Width = KeycapGlyph.MinWidth;
                KeycapGlyph.Visibility = Visibility.Visible;
                return;
            }

            switch (Button)
            {
                case InputButton.A:
                case InputButton.B:
                case InputButton.X:
                case InputButton.Y:
                    FaceText.Text = Button.ToString();
                    FaceGlyph.Background = (Brush)Application.Current.Resources[$"Xbox{Button}ButtonBrush"];
                    FaceGlyph.Visibility = Visibility.Visible;
                    break;
                case InputButton.LeftShoulder:
                case InputButton.RightShoulder:
                case InputButton.RightTrigger:
                case InputButton.LeftTrigger:
                    Width = 22;
                    ShoulderText.Text = Button == InputButton.LeftShoulder ? "LB" :
                        Button == InputButton.RightShoulder ? "RB" :
                        Button == InputButton.RightTrigger ? "RT" : "LT";
                    ShoulderGlyph.Visibility = Visibility.Visible;
                    break;
                case InputButton.DPadLeft:
                case InputButton.DPadRight:
                case InputButton.DPadUp:
                case InputButton.DPadDown:
                    DPadText.Text = Button == InputButton.DPadLeft ? "←" :
                        Button == InputButton.DPadRight ? "→" :
                        Button == InputButton.DPadUp ? "↑" : "↓";
                    DPadGlyph.Visibility = Visibility.Visible;
                    break;
                case InputButton.View:
                    ViewGlyph.Visibility = Visibility.Visible;
                    break;
                case InputButton.Menu:
                    MenuGlyph.Visibility = Visibility.Visible;
                    break;
                case InputButton.RightStickUp:
                case InputButton.RightStickDown:
                    StickText.Text = Button == InputButton.RightStickUp ? "↑" : "↓";
                    StickGlyph.Visibility = Visibility.Visible;
                    break;
            }
        }

        private static VirtualKey ToVirtualKey(InputButton button) => button switch
        {
            InputButton.A => VirtualKey.GamepadA,
            InputButton.B => VirtualKey.GamepadB,
            InputButton.X => VirtualKey.GamepadX,
            InputButton.Y => VirtualKey.GamepadY,
            InputButton.LeftShoulder => VirtualKey.GamepadLeftShoulder,
            InputButton.RightShoulder => VirtualKey.GamepadRightShoulder,
            InputButton.RightTrigger => VirtualKey.GamepadRightTrigger,
            InputButton.LeftTrigger => VirtualKey.GamepadLeftTrigger,
            InputButton.DPadLeft => VirtualKey.GamepadDPadLeft,
            InputButton.DPadRight => VirtualKey.GamepadDPadRight,
            InputButton.DPadUp => VirtualKey.GamepadDPadUp,
            InputButton.DPadDown => VirtualKey.GamepadDPadDown,
            InputButton.View => VirtualKey.GamepadView,
            InputButton.Menu => VirtualKey.GamepadMenu,
            InputButton.RightStickUp => VirtualKey.GamepadRightThumbstickUp,
            InputButton.RightStickDown => VirtualKey.GamepadRightThumbstickDown,
            _ => VirtualKey.None,
        };
    }
}
