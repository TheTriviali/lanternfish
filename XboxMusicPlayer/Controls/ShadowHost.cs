using System;
using System.Numerics;
using Windows.UI;
using Windows.UI.Composition;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Hosting;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace Lanternfish.Controls
{
    /// <summary>
    /// Draws a composition drop shadow behind its single child.
    ///
    /// This exists for surfaces that sit directly over the running visualizer, where a
    /// translucent panel is the point and a solid plate would defeat it. Text over live
    /// video needs a real shadow to stay readable; a darker background is the thing we're
    /// deliberately giving up.
    ///
    /// The shadow is drawn into a private carrier <see cref="Border"/> that is inserted as
    /// child 0 in the constructor, so XAML-declared content always lands above it. For a
    /// <see cref="TextBlock"/>/<see cref="Shape"/>/<see cref="Image"/> the shadow is masked
    /// by the child's own alpha, which is what makes it a text halo rather than a grey box;
    /// anything else gets an unmasked rectangular shadow, which is correct for the panels
    /// and rounded borders this is also used on.
    ///
    /// ⚠ The alpha mask is a snapshot, not a live brush — it must be re-acquired whenever the
    /// child's rendered shape changes. Size changes and (for a TextBlock) Text changes are
    /// both subscribed; anything else that repaints the child without changing either needs
    /// an explicit <see cref="Invalidate"/>.
    /// </summary>
    public sealed class ShadowHost : Grid
    {
        private readonly Border _carrier = new Border();
        private FrameworkElement? _target;
        private SpriteVisual? _sprite;
        private DropShadow? _shadow;
        private long _textToken = -1;

        public ShadowHost()
        {
            // Child 0 = the shadow carrier. Grid paints children in order, so everything
            // added by XAML afterwards draws on top of the shadow.
            _carrier.IsHitTestVisible = false;
            Children.Add(_carrier);

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        public static readonly DependencyProperty BlurRadiusProperty = DependencyProperty.Register(
            nameof(BlurRadius), typeof(double), typeof(ShadowHost),
            new PropertyMetadata(12.0, OnShadowPropertyChanged));

        public double BlurRadius
        {
            get => (double)GetValue(BlurRadiusProperty);
            set => SetValue(BlurRadiusProperty, value);
        }

        public static readonly DependencyProperty ShadowOpacityProperty = DependencyProperty.Register(
            nameof(ShadowOpacity), typeof(double), typeof(ShadowHost),
            new PropertyMetadata(0.9, OnShadowPropertyChanged));

        public double ShadowOpacity
        {
            get => (double)GetValue(ShadowOpacityProperty);
            set => SetValue(ShadowOpacityProperty, value);
        }

        public static readonly DependencyProperty OffsetXProperty = DependencyProperty.Register(
            nameof(OffsetX), typeof(double), typeof(ShadowHost),
            new PropertyMetadata(0.0, OnShadowPropertyChanged));

        public double OffsetX
        {
            get => (double)GetValue(OffsetXProperty);
            set => SetValue(OffsetXProperty, value);
        }

        public static readonly DependencyProperty OffsetYProperty = DependencyProperty.Register(
            nameof(OffsetY), typeof(double), typeof(ShadowHost),
            new PropertyMetadata(1.0, OnShadowPropertyChanged));

        public double OffsetY
        {
            get => (double)GetValue(OffsetYProperty);
            set => SetValue(OffsetYProperty, value);
        }

        public static readonly DependencyProperty ShadowColorProperty = DependencyProperty.Register(
            nameof(ShadowColor), typeof(Color), typeof(ShadowHost),
            new PropertyMetadata(Colors.Black, OnShadowPropertyChanged));

        public Color ShadowColor
        {
            get => (Color)GetValue(ShadowColorProperty);
            set => SetValue(ShadowColorProperty, value);
        }

        private static void OnShadowPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
            => ((ShadowHost)d).ApplyShadowProperties();

        /// <summary>Re-reads the child's size and alpha mask.</summary>
        public void Invalidate() => Sync();

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AttachTarget();
            EnsureVisual();
            Sync();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            DetachTarget();

            // Drop the child visual before the tree goes away; a virtualized list realizes
            // and recycles these containers repeatedly.
            ElementCompositionPreview.SetElementChildVisual(_carrier, null);
            _shadow?.Dispose();
            _shadow = null;
            _sprite?.Dispose();
            _sprite = null;
        }

        private void AttachTarget()
        {
            var found = FindTarget();
            if (ReferenceEquals(found, _target)) return;

            DetachTarget();
            _target = found;
            if (_target == null) return;

            _target.SizeChanged += OnTargetSizeChanged;
            if (_target is TextBlock)
            {
                _textToken = _target.RegisterPropertyChangedCallback(TextBlock.TextProperty, OnTargetTextChanged);
            }
        }

        private void DetachTarget()
        {
            if (_target == null) return;
            _target.SizeChanged -= OnTargetSizeChanged;
            if (_textToken != -1)
            {
                _target.UnregisterPropertyChangedCallback(TextBlock.TextProperty, _textToken);
                _textToken = -1;
            }

            _target = null;
        }

        private FrameworkElement? FindTarget()
        {
            for (int i = 0; i < Children.Count; i++)
            {
                if (ReferenceEquals(Children[i], _carrier)) continue;
                if (Children[i] is FrameworkElement element) return element;
            }

            return null;
        }

        private void OnTargetSizeChanged(object sender, SizeChangedEventArgs e) => Sync();

        private void OnTargetTextChanged(DependencyObject sender, DependencyProperty dp) => Sync();

        private void EnsureVisual()
        {
            if (_sprite != null) return;

            var compositor = ElementCompositionPreview.GetElementVisual(_carrier).Compositor;
            _shadow = compositor.CreateDropShadow();
            _sprite = compositor.CreateSpriteVisual();
            _sprite.Shadow = _shadow;
            ElementCompositionPreview.SetElementChildVisual(_carrier, _sprite);
            ApplyShadowProperties();
        }

        private void ApplyShadowProperties()
        {
            if (_shadow == null) return;
            _shadow.BlurRadius = (float)BlurRadius;
            _shadow.Opacity = (float)ShadowOpacity;
            _shadow.Offset = new Vector3((float)OffsetX, (float)OffsetY, 0f);
            _shadow.Color = ShadowColor;
        }

        private void Sync()
        {
            if (_sprite == null || _shadow == null) return;

            var target = _target;
            if (target == null || target.ActualWidth <= 0 || target.ActualHeight <= 0)
            {
                _sprite.Size = Vector2.Zero;
                return;
            }

            _sprite.Size = new Vector2((float)target.ActualWidth, (float)target.ActualHeight);

            // The child may be aligned inside this host (Right/Center/margins), so the shadow
            // is positioned from the real transform rather than assuming it fills the cell.
            try
            {
                var origin = target.TransformToVisual(_carrier).TransformPoint(new Windows.Foundation.Point(0, 0));
                _sprite.Offset = new Vector3((float)origin.X, (float)origin.Y, 0f);
            }
            catch (Exception)
            {
                // TransformToVisual throws if the two elements are not currently in the same
                // visual tree, which happens transiently while a container is recycled.
                _sprite.Offset = Vector3.Zero;
            }

            _shadow.Mask = TryGetAlphaMask(target);
        }

        private static CompositionBrush? TryGetAlphaMask(FrameworkElement target)
        {
            // Only these three expose an alpha mask. Everything else falls back to an
            // unmasked rectangular shadow, which is what a panel wants anyway.
            if (target is TextBlock textBlock) return textBlock.GetAlphaMask();
            if (target is Shape shape) return shape.GetAlphaMask();
            if (target is Image image) return image.GetAlphaMask();
            return null;
        }
    }
}
