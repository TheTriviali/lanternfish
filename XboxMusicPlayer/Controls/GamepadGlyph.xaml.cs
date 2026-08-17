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
        /// <summary>The right stick CLICK (RS), not a direction. Player's Hide UI toggle.</summary>
        RightStickButton,
    }

    public sealed partial class GamepadGlyph : UserControl
    {
        public static readonly DependencyProperty ButtonProperty = DependencyProperty.Register(
            nameof(Button), typeof(InputButton), typeof(GamepadGlyph),
            new PropertyMetadata(InputButton.A, OnButtonChanged));

        /// <summary>
        /// Suppresses this control's OWN plate - the border and background it normally draws
        /// behind the letters - leaving just the label.
        ///
        /// Added 2026-08-17 from Noah's hardware photo of the Player's LB/RB scene steppers, which
        /// rendered as a box inside a box: NowPlayingPage's BumperButtonStyle already draws a
        /// bumper-shaped plate (BumperPlate), and dropping a GamepadGlyph inside it added the
        /// glyph's own 22x13 outlined ShoulderGlyph on top of that plate.
        ///
        /// ⚠ Opt-in, and it must stay opt-in. Every OTHER site in the app puts this glyph on bare
        /// chrome where its plate is exactly what makes it legible - see HomePlayerDockControl's
        /// RT badge, whose own comment forbids fixing contrast by editing this control. This
        /// property is for the narrow case where the CALLER already supplies the plate.
        /// </summary>
        public static readonly DependencyProperty ShowPlateProperty = DependencyProperty.Register(
            nameof(ShowPlate), typeof(bool), typeof(GamepadGlyph),
            new PropertyMetadata(true, OnButtonChanged));

        private bool _subscribed;

        public InputButton Button
        {
            get => (InputButton)GetValue(ButtonProperty);
            set => SetValue(ButtonProperty, value);
        }

        /// <summary>False to draw the label without this control's own border/background. See <see cref="ShowPlateProperty"/>.</summary>
        public bool ShowPlate
        {
            get => (bool)GetValue(ShowPlateProperty);
            set => SetValue(ShowPlateProperty, value);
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
                // RS uses the lettered plate rather than the StickGlyph ellipse deliberately: the
                // ellipse means "push the stick this way" (RightStickUp/Down, which scroll the
                // lyrics overlay), and a CLICK is a different gesture that must not look like a
                // direction. A two-letter plate is also legible at ten feet, which a 12 epx circle
                // containing text is not.
                case InputButton.RightStickButton:
                    Width = 22;
                    ShoulderText.Text = Button == InputButton.LeftShoulder ? "LB" :
                        Button == InputButton.RightShoulder ? "RB" :
                        Button == InputButton.RightTrigger ? "RT" :
                        Button == InputButton.RightStickButton ? "RS" : "LT";
                    ShoulderGlyph.Visibility = Visibility.Visible;
                    // Chromeless: the caller draws the plate (see ShowPlateProperty). Only the
                    // shoulder/trigger form is handled - it is the only one whose plate is a plain
                    // Border. The others build their shape out of Paths and Ellipses that ARE the
                    // glyph, so there is nothing separable to strip.
                    ShoulderGlyph.BorderThickness = ShowPlate ? new Thickness(1) : new Thickness(0);
                    // Resources here is this UserControl's OWN dictionary, which is where
                    // ShoulderPlateFill is declared - not the app-wide one, so the
                    // Application.Current.Resources rule in CLAUDE.md does not apply.
                    ShoulderGlyph.Background = ShowPlate ? (Brush)Resources["ShoulderPlateFill"] : null;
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
            InputButton.RightStickButton => VirtualKey.GamepadRightThumbstickButton,
            _ => VirtualKey.None,
        };
    }
}
