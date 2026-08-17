using System;
using System.Collections.Generic;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Lanternfish.Controls
{
    /// <summary>
    /// Lays Home's shelves out TWO PER ROW instead of one full-width shelf per row.
    ///
    /// Noah, 2026-08-09: *"since i only have 1 recently played its a little sparse, maybe we
    /// should divide the recently played row in half and add another category so even in this
    /// state the user has some more options at a glance."* The visible band on Home fits exactly
    /// one shelf block plus the next label peeking, so the only way to show a second category
    /// without stealing height from the feature card is to split the row.
    ///
    /// ⚠ WHY THIS IS A CUSTOM PANEL RATHER THAN A VariableSizedWrapGrid, and it is the whole
    /// reason this file exists: **an empty shelf on Home is COLLAPSED, not removed from the bound
    /// collection.** That is a deliberate, documented rule (see ShelfViewModel's header) - shelves
    /// fill in one after another as a crawl publishes, so removing and re-inserting rows would
    /// destroy containers, and the player's gamepad focus with them, about once a second. Every
    /// stock wrapping panel assigns cells by child INDEX, so a collapsed child still consumes its
    /// cell and leaves a hole. This panel assigns cells by VISIBLE ORDER instead, so the rule and
    /// the layout stop fighting each other.
    ///
    /// "Visible" is read off the child's measured height rather than its Visibility: the children
    /// here are the ItemsControl's ContentPresenters, and it is the ShelfControl *inside* each one
    /// that collapses. A presenter wrapping a collapsed shelf measures to zero, which is exactly
    /// the signal wanted and does not require reaching into the visual tree to find out.
    ///
    /// Column width is derived from the panel's own width, never hardcoded, and ShelfControl's
    /// strip stretches to whatever column it is given - so the shelf geometry has ONE source of
    /// truth. On Home that works out to (864 - 96) / 2 = 384 per column: three 120-epx slots,
    /// then the same deliberate 24-epx next-tile peek that the full-width shelf uses.
    /// </summary>
    public sealed class ShelfWrapPanel : Panel
    {
        /// <summary>
        /// The gap between the two columns. Deliberately larger than the 24 epx gutter BETWEEN
        /// TILES inside a shelf: at ten feet two adjacent strips separated by a tile-sized gap
        /// read as one long row of mixed content, which is the opposite of the point. 96 also
        /// leaves each 384-epx strip with three full 120-epx slots and a 24-epx scroll peek;
        /// the former 48-epx gap made the fourth tile appear half-clipped.
        /// </summary>
        public double ColumnGap { get; set; } = 96;

        /// <summary>Vertical gap between rows of shelves. Zero because ShelfControl already carries its own 16 epx bottom margin - the inter-block gap that the original single-column stack relied on.</summary>
        public double RowGap { get; set; } = 0;

        private const int Columns = 2;

        /// <summary>
        /// 2026-08-16 render feedback (Noah): "From your library is only taking up half the
        /// screen and there's nothing where Recently played used to be." A row that ends up with
        /// only ONE visible shelf - because it's the trailing odd one, or because it's the ONLY
        /// visible shelf at all (Recently played hidden below its 3-tile floor, nothing eligible
        /// to promote as filler) - used to still measure/arrange at the fixed half-column width,
        /// leaving a visibly empty second column beside it rather than the lone shelf filling the
        /// row. Both passes now determine the VISIBLE set first (a collapsed ShelfControl still
        /// measures to zero height at any width, so this is safe to check at half width), then a
        /// row with exactly one member spans the panel's full width instead.
        ///
        /// This is a pure layout fix, not a change to WHICH shelves show or WHEN filler promotes -
        /// see HomeViewModel.Rebuild for that logic. The genuinely-empty-history case (nothing to
        /// promote at all, so Home has only "From your library" or even that alone) is still open
        /// as a product question, not solved by this panel spanning what IS visible wider.
        /// </summary>
        protected override Size MeasureOverride(Size availableSize)
        {
            double panelWidth = availableSize.Width;
            if (double.IsInfinity(panelWidth) || panelWidth <= 0) panelWidth = 864; // Home's safe box, and the only host

            double columnWidth = (panelWidth - ColumnGap * (Columns - 1)) / Columns;
            var halfSize = new Size(columnWidth, double.PositiveInfinity);
            var fullSize = new Size(panelWidth, double.PositiveInfinity);

            // Pass 1: measure at half width purely to learn which children are visible - row
            // grouping (and therefore whether a child ends up ALONE in its row) isn't known until
            // every child has been seen.
            var visible = new List<UIElement>();
            foreach (var child in Children)
            {
                child.Measure(halfSize);
                if (child.DesiredSize.Height > 0) visible.Add(child);
            }

            double total = 0;
            for (int i = 0; i < visible.Count; i += Columns)
            {
                int inRow = Math.Min(Columns, visible.Count - i);
                double rowHeight = 0;
                for (int j = 0; j < inRow; j++)
                {
                    var child = visible[i + j];
                    if (inRow == 1) child.Measure(fullSize); // re-measure the lone child at full width
                    rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                }
                total += rowHeight;
                if (i + Columns < visible.Count) total += RowGap;
            }

            return new Size(panelWidth, total);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double columnWidth = (finalSize.Width - ColumnGap * (Columns - 1)) / Columns;

            var visible = new List<UIElement>();
            foreach (var child in Children)
            {
                if (child.DesiredSize.Height <= 0)
                {
                    // Still has to be arranged, or it keeps its previous slot on screen.
                    child.Arrange(new Rect(0, 0, 0, 0));
                    continue;
                }
                visible.Add(child);
            }

            double y = 0;
            for (int i = 0; i < visible.Count; i += Columns)
            {
                int inRow = Math.Min(Columns, visible.Count - i);
                double rowHeight = 0;
                for (int j = 0; j < inRow; j++) rowHeight = Math.Max(rowHeight, visible[i + j].DesiredSize.Height);

                if (inRow == 1)
                {
                    visible[i].Arrange(new Rect(0, y, finalSize.Width, rowHeight));
                }
                else
                {
                    for (int j = 0; j < inRow; j++)
                    {
                        double x = j * (columnWidth + ColumnGap);
                        visible[i + j].Arrange(new Rect(x, y, columnWidth, rowHeight));
                    }
                }
                y += rowHeight;
                if (i + Columns < visible.Count) y += RowGap; // same "no gap after the last row" rule MeasureOverride's total uses
            }

            return new Size(finalSize.Width, Math.Max(y, finalSize.Height));
        }
    }
}
