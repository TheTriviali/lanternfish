using System;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace Lanternfish.Core
{
    /// <summary>
    /// Phase I (design/ui-plan-home-i.html, "The shelf's right edge") - the trailing edge of a
    /// horizontal tile strip falls off gradually instead of ending on a hard vertical cut. The
    /// 24 epx sliver of the eighth tile stays, because at ten feet it is the only thing that
    /// says the row scrolls (there is no scrollbar); what changes is that it now fades.
    ///
    /// ⚠ THIS IS A DELIBERATE DEVIATION FROM THE SPEC'S NAMED MECHANISM, and the reason is an
    /// API fact rather than a preference — read this before "fixing" it back.
    ///
    /// The spec calls for a real <c>CompositionMaskBrush</c> on the strip's visual, explicitly
    /// NOT the usual trick of laying a background-coloured gradient rectangle over the edge.
    /// That rejection is correct and still binding: Home puts a blurred art bed and a spectrum
    /// BEHIND the shelves, so a solid #07100C ramp would paint a visible dark smear across both.
    ///
    /// But there is no way to hang an opacity mask on a XAML element's own visual.
    /// <c>Windows.UI.Composition.Visual</c> has no <c>OpacityMask</c> (checked against the SDK's
    /// metadata, not from memory: Opacity, Clip, CompositeMode - and nothing else that masks).
    /// <c>CompositionMaskBrush</c> needs a Source brush, and the only way to turn live XAML
    /// content into one is <c>CompositionVisualSurface</c>, which means capturing the ListView
    /// and painting the capture instead of the real control - so the real control has to be
    /// hidden, and a hidden ListView is not focusable or hit-testable. On a gamepad-first screen
    /// whose entire job is focusing tiles, that trade is not worth a smoother gradient.
    ///
    /// So the fade is applied as REAL ALPHA on the containers themselves: it dims the tiles, it
    /// paints nothing, and the bed and spectrum behind the strip are untouched - which is the
    /// property the spec's "must be a mask" instruction exists to protect. What is lost is
    /// sub-tile smoothness: the ramp is sampled once per tile rather than continuously across
    /// the art. Over the last two tiles that reads as a graded falloff (~0.88 then ~0.25) rather
    /// than a dimmed sliver stuck onto a sharp edge, which was the spec's actual complaint.
    ///
    /// ================= THE RAMP =================
    /// The spec's ramp is the last 72 epx (792 -> 864 on an 864 epx strip). Sampling that per tile
    /// at each tile's CENTRE would put the seventh tile's centre (768) before the ramp even starts
    /// and the eighth's (888) past its end - a hard 1.0 / 0.0 split, i.e. exactly the sliced look
    /// being removed. So the ramp is widened by half a tile pitch (60) at each end and sampled at
    /// centres. On a full-width 864 strip:
    ///
    ///     ramp start 792 - 60 = 732        ramp end 864 + 60 = 924
    ///     tile 6 centre 648 -> 1.00
    ///     tile 7 centre 768 -> 0.81
    ///     tile 8 centre 888 -> 0.19   (the sliver)
    ///
    /// Measured back from the strip's trailing edge in absolute epx, so a half-width shelf fades
    /// over the same physical distance rather than a proportionally longer one.
    ///
    /// ⚠ Focus wins, always. A focused container is forced fully opaque - the spec's own rule
    /// ("this never dims what you're looking at"), and per-container alpha can honour it exactly,
    /// where a geometric mask could not.
    /// </summary>
    public static class StripEdgeFade
    {
        /// <summary>The spec's ramp length in epx: 792 -> 864 on an 864 epx strip.</summary>
        private const double SpecRampLength = 72;

        /// <summary>
        /// Half a tile pitch, in epx - how far the ramp is widened at each end so that sampling
        /// at tile centres still lands inside it. Derived from the shared 120 epx slot in
        /// Styles/SharedTemplates.xaml's ShelfStripItemsPanel; if that pitch changes, this is the
        /// number that changes with it.
        /// </summary>
        private const double HalfPitch = 60;

        // ⚠ ABSOLUTE epx, not fractions of the strip's width (changed 2026-08-09). Home now lays
        // shelves out two per row, so strips come in more than one width - and a ramp expressed as
        // a fraction would fall off over 90 epx on a 408 strip and 72 on an 864 one, i.e. the same
        // shelf treatment would visibly differ depending on how many columns it happened to be in.
        // A fade is a fixed physical distance at ten feet or it is nothing.

        /// <summary>
        /// Wires the fade to a strip's lifetime. Recomputed on load, on resize, and on every
        /// scroll - a tile's opacity is a function of where it currently sits, so anything that
        /// moves it has to re-run this.
        ///
        /// ⚠ Deliberately NOT driven from <c>ContainerContentChanging</c> alone. That fires on
        /// realize/recycle/rebind and never again, so a container that simply MOVED (which is
        /// what scrolling is) would keep a stale opacity - the same trap
        /// Controls/JumpBarControl.xaml.cs documents for per-item container state, in its other
        /// form.
        /// </summary>
        public static void Attach(ListView strip)
        {
            strip.Loaded += (_, __) =>
            {
                Apply(strip);
                var scroller = FindDescendant<ScrollViewer>(strip);
                if (scroller != null) scroller.ViewChanged += (___, ____) => Apply(strip);
            };
            strip.SizeChanged += (_, __) => Apply(strip);
            strip.GotFocus += (_, __) => Apply(strip);
            strip.LostFocus += (_, __) => Apply(strip);

            // A container realized mid-scroll starts at the panel's default opacity, which for
            // one frame is wrong. Cheap to re-run; this is at most a dozen containers.
            strip.ContainerContentChanging += (_, __) => Apply(strip);
        }

        /// <summary>Recomputes every realized container's opacity. Safe to call before layout - a zero-width strip is a no-op.</summary>
        public static void Apply(ListView strip)
        {
            double width = strip.ActualWidth;
            if (width <= 0) return;

            double rampStart = width - SpecRampLength - HalfPitch;
            double rampEnd = width + HalfPitch;
            double rampLength = rampEnd - rampStart;
            if (rampLength <= 0) return;

            var focused = FocusManager.GetFocusedElement() as DependencyObject;

            for (int i = 0; i < strip.Items.Count; i++)
            {
                if (strip.ContainerFromIndex(i) is not ListViewItem container) continue; // virtualized away
                if (container.ActualWidth <= 0) continue;

                double centre;
                try
                {
                    var transform = container.TransformToVisual(strip);
                    centre = transform.TransformPoint(new Point(container.ActualWidth / 2, 0)).X;
                }
                catch (Exception)
                {
                    // TransformToVisual throws if the container has been unparented between the
                    // ContainerFromIndex call above and here (recycling races a scroll). Skipping
                    // one container for one frame is the correct handling - it is about to be
                    // re-realized and this method re-run.
                    continue;
                }

                double opacity = centre <= rampStart
                    ? 1.0
                    : Math.Max(0.0, 1.0 - (centre - rampStart) / rampLength);

                // The focused tile is never dimmed, no matter where it sits.
                if (focused != null && IsSelfOrAncestor(container, focused)) opacity = 1.0;

                container.Opacity = opacity;
            }
        }

        private static bool IsSelfOrAncestor(DependencyObject ancestor, DependencyObject? candidate)
        {
            var current = candidate;
            while (current != null)
            {
                if (ReferenceEquals(current, ancestor)) return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T match) return match;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var found = FindDescendant<T>(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }
    }
}
