using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Lanternfish.Controls
{
    /// <summary>See this control's own XAML header - Phase G's shared three-zone status row (design/ui-plan-home.html §03/§07).</summary>
    public sealed partial class StatusRowControl : UserControl
    {
        public StatusRowControl()
        {
            this.InitializeComponent();
        }

        /// <summary>The row's left zone. Empty on Home and Search; Browse puts its subcategory tabs here.</summary>
        public object? LeftContent
        {
            get => GetValue(LeftContentProperty);
            set => SetValue(LeftContentProperty, value);
        }

        public static readonly DependencyProperty LeftContentProperty = DependencyProperty.Register(
            nameof(LeftContent), typeof(object), typeof(StatusRowControl), new PropertyMetadata(null));

        /// <summary>The crawl-progress line ("Adding MINISERVER — 1,240 albums so far…"), empty when nothing is crawling.</summary>
        public string ProgressText
        {
            get => (string)GetValue(ProgressTextProperty);
            set => SetValue(ProgressTextProperty, value);
        }

        public static readonly DependencyProperty ProgressTextProperty = DependencyProperty.Register(
            nameof(ProgressText), typeof(string), typeof(StatusRowControl), new PropertyMetadata(string.Empty));
    }
}
