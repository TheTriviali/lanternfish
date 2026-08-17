using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Lanternfish.Controls
{
    /// <summary>
    /// See this control's own XAML header - Phase I's single bottom panel (Now Playing plus the
    /// hint bar in one rounded surface), and the vertical arithmetic that shrank the content band
    /// from 358 to 340 app-wide.
    /// </summary>
    public sealed partial class BottomChromeControl : UserControl
    {
        public BottomChromeControl()
        {
            this.InitializeComponent();
        }

        /// <summary>
        /// The hosting page's hint bar, dropped into the panel's second row.
        ///
        /// Assigned to the presenter from the property's changed callback rather than bound with
        /// {Binding}/{x:Bind}: the value is a live UIElement built by the page's own XAML, so
        /// there is nothing to observe and nothing to convert - a binding here would only add a
        /// second place for the DataContext to be wrong.
        /// </summary>
        public object? Hints
        {
            get => GetValue(HintsProperty);
            set => SetValue(HintsProperty, value);
        }

        public static readonly DependencyProperty HintsProperty = DependencyProperty.Register(
            nameof(Hints), typeof(object), typeof(BottomChromeControl),
            new PropertyMetadata(null, OnHintsChanged));

        private static void OnHintsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
            => ((BottomChromeControl)d).HintsHost.Content = e.NewValue;
    }
}
