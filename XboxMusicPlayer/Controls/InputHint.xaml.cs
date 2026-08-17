using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Lanternfish.Controls
{
    public sealed partial class InputHint : UserControl
    {
        public static readonly DependencyProperty ButtonProperty = DependencyProperty.Register(
            nameof(Button), typeof(InputButton), typeof(InputHint),
            new PropertyMetadata(InputButton.A, OnVisualPropertyChanged));

        public static readonly DependencyProperty SecondaryButtonProperty = DependencyProperty.Register(
            nameof(SecondaryButton), typeof(InputButton), typeof(InputHint),
            new PropertyMetadata(InputButton.A, OnVisualPropertyChanged));

        public static readonly DependencyProperty ShowSecondaryProperty = DependencyProperty.Register(
            nameof(ShowSecondary), typeof(bool), typeof(InputHint),
            new PropertyMetadata(false, OnVisualPropertyChanged));

        public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
            nameof(Label), typeof(string), typeof(InputHint),
            new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

        public InputButton Button
        {
            get => (InputButton)GetValue(ButtonProperty);
            set => SetValue(ButtonProperty, value);
        }

        public InputButton SecondaryButton
        {
            get => (InputButton)GetValue(SecondaryButtonProperty);
            set => SetValue(SecondaryButtonProperty, value);
        }

        public bool ShowSecondary
        {
            get => (bool)GetValue(ShowSecondaryProperty);
            set => SetValue(ShowSecondaryProperty, value);
        }

        public string Label
        {
            get => (string)GetValue(LabelProperty);
            set => SetValue(LabelProperty, value);
        }

        public InputHint()
        {
            InitializeComponent();
            UpdateVisual();
        }

        private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
            => ((InputHint)d).UpdateVisual();

        private void UpdateVisual()
        {
            if (PrimaryGlyph == null) return;
            PrimaryGlyph.Button = Button;
            LabelText.Text = Label ?? string.Empty;
            bool hasSecondary = ShowSecondary;
            SeparatorText.Visibility = hasSecondary ? Visibility.Visible : Visibility.Collapsed;
            SecondaryGlyph.Visibility = hasSecondary ? Visibility.Visible : Visibility.Collapsed;
            if (hasSecondary) SecondaryGlyph.Button = SecondaryButton;
        }
    }
}
