using System;

namespace Lanternfish.ViewModels
{
    /// <summary>
    /// One row of Controls/ContextMenuControl.xaml (design/ui-plan-context-menu.html,
    /// 2026-08-05). Plain class, not ObservableObject - unlike QueueRowViewModel's rows,
    /// nothing about a menu item changes after it's built; the whole list is rebuilt fresh
    /// each time the menu opens (see ContextMenuControl.Show), so there's no in-place state
    /// to react to.
    /// </summary>
    public sealed class ContextMenuItem
    {
        public string Label { get; }
        private readonly Action? _invoke;
        private readonly bool _isSection;

        /// <param name="isEnabled">
        /// False renders the row dimmed and skips it in the focus order. Player vNext §7.2
        /// requires impossible queue actions to be DISABLED rather than to silently do
        /// nothing, and it matters that the row still appears: the menu keeps one stable
        /// shape from row to row, so "Move up" does not jump position depending on which
        /// track is focused. Every pre-existing caller omits this and is unaffected.
        /// </param>
        public ContextMenuItem(string label, Action invoke, bool isEnabled = true)
        {
            Label = label;
            _invoke = invoke;
            IsEnabled = isEnabled;
        }

        private ContextMenuItem(string label)
        {
            Label = label;
            _isSection = true;
            IsEnabled = false;
        }

        /// <summary>False for a disabled action and for a <see cref="Section"/> caption.</summary>
        public bool IsEnabled { get; }

        /// <summary>
        /// Bound directly by the item template. A plain property rather than a
        /// BoolToOpacity converter deliberately: a converter would have to be registered in
        /// the shared Palette.xaml for one row style, and this item is already a view-model
        /// for exactly one control.
        /// </summary>
        public double LabelOpacity => IsEnabled ? 1.0 : 0.35;

        /// <summary>
        /// Phase G (design/ui-plan-home.html §04, mockup G-4) - a non-invokable divider plus
        /// caption, so one Menu press can offer the focused ITEM's actions and the SHELF's
        /// actions without a mode toggle: "the menu opens with the focused item's actions and a
        /// Shelf ▸ section beneath them, rather than a mode toggle - one press, no ambiguity
        /// about which scope you are in."
        ///
        /// A row rather than a separate collection because the menu is a single ListView and
        /// gamepad Up/Down is the platform's own focus navigation through it - splitting the
        /// list in two would mean hand-wiring focus across the boundary. ContextMenuControl
        /// makes these containers non-focusable so Down skips straight over them.
        /// </summary>
        public static ContextMenuItem Section(string caption) => new ContextMenuItem(caption);

        /// <summary>True for a <see cref="Section"/> row: a caption, never a command.</summary>
        public bool IsSection => _isSection;

        /// <summary>
        /// True only for a row that can actually be activated. Focus and click both gate on
        /// this, so a disabled row cannot become the "pressed A and nothing happened" case.
        /// </summary>
        public bool IsInvokable => !_isSection && IsEnabled && _invoke != null;

        public void Invoke()
        {
            if (!IsInvokable) return;
            _invoke?.Invoke();
        }
    }
}
