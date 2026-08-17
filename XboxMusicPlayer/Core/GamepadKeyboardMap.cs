using Windows.System;

namespace Lanternfish.Core
{
    /// <summary>
    /// Silent keyboard fallback for every gamepad accelerator this app hand-wires via
    /// VirtualKey.Gamepad* in a page's KeyDown handler (CLAUDE.md's "Gamepad map"). Noah's
    /// ask (2026-08-07): testing shouldn't require a physical controller plugged in. G1 later
    /// made the visible hint set switchable; this remains the single source of truth for both
    /// the real keyboard behavior and the preferred key label shown for each gamepad binding.
    ///
    /// A (open/play) and B (back) are NOT remapped here because they already work from a
    /// physical keyboard for free, via two different existing mechanisms: A is
    /// GridView/ListView's built-in "Enter/Space triggers ItemClick same as gamepad A"
    /// behavior (platform-native - this app never wrote that); B already mirrors Escape at
    /// the App level (App.xaml.cs's CoreWindow.KeyDown). Mapping Enter to GamepadA here too is
    /// still worthwhile for the one page that hand-wires A itself for a non-list action
    /// (NowPlayingPage's Play/Pause toggle) - confirmed inert everywhere else, since no other
    /// page's KeyDown switch has a GamepadA case for it to match.
    ///
    /// Call Normalize(e.Key) at the top of a page's KeyDown handler and switch on the result
    /// instead of the raw e.Key - every existing `case VirtualKey.GamepadX:` etc. then matches
    /// the mapped keyboard key too, with a one-line change per handler. This only affects what
    /// the page's own switch matches against - it does not alter e.Key on the routed event
    /// itself, so the platform's own independent keyboard-arrow/D-pad focus-navigation is
    /// completely unaffected by this mapping.
    /// </summary>
    public static class GamepadKeyboardMap
    {
        public static VirtualKey Normalize(VirtualKey key) => key switch
        {
            VirtualKey.Enter => VirtualKey.GamepadA,
            VirtualKey.Space => VirtualKey.GamepadA, // extra A alternate, Noah's ask 2026-08-07
            VirtualKey.A => VirtualKey.GamepadA, // literal "A" key, same ask
            VirtualKey.B => VirtualKey.GamepadB, // literal "B" key - Escape already covers B via
                                                      // App.xaml.cs's CoreWindow-level handler; this
                                                      // only matters to a page's own KeyDown switch,
                                                      // which today has no GamepadB case to match (see
                                                      // class doc), kept for symmetry with the others
            VirtualKey.X => VirtualKey.GamepadX,
            VirtualKey.Y => VirtualKey.GamepadY,
            // NOT VirtualKey.Tab (2026-08-16, Noah's catch): Tab is XAML's own forward-focus-
            // navigation key. A page's KeyDown handler runs on the routed BUBBLING event, but
            // Tab's focus-advance is driven by the platform's separate keyboard-navigation
            // engine, which doesn't respect this handler's e.Handled = true the way XYFocus
            // arrow-key handling does - so mapping Tab here doesn't cleanly replace the
            // platform's own behavior, it competes with it. "V" (View) is a real mnemonic and
            // isn't claimed by anything else in this map.
            VirtualKey.V => VirtualKey.GamepadView,
            VirtualKey.Application => VirtualKey.GamepadMenu, // the keyboard's real "context menu" key
            VirtualKey.Home => VirtualKey.GamepadMenu, // extra Menu alternate, Noah's ask 2026-08-07
            VirtualKey.Q => VirtualKey.GamepadLeftShoulder,
            VirtualKey.E => VirtualKey.GamepadRightShoulder,
            VirtualKey.R => VirtualKey.GamepadRightTrigger, // Player Play/Pause focus shortcut
            VirtualKey.T => VirtualKey.GamepadLeftTrigger, // Home's Settings shortcut, added 2026-08-15
            VirtualKey.LeftShift => VirtualKey.GamepadLeftShoulder, // extra LB alternate
            VirtualKey.RightShift => VirtualKey.GamepadRightShoulder, // extra RB alternate
            VirtualKey.Left => VirtualKey.GamepadDPadLeft,
            VirtualKey.Right => VirtualKey.GamepadDPadRight,
            VirtualKey.Up => VirtualKey.GamepadDPadUp,
            VirtualKey.Down => VirtualKey.GamepadDPadDown,
            VirtualKey.PageUp => VirtualKey.GamepadRightThumbstickUp,
            VirtualKey.PageDown => VirtualKey.GamepadRightThumbstickDown,
            // RS click - the Player's Hide UI toggle (2026-08-17). "H" is a real mnemonic and is
            // claimed by nothing else in this map. Note this is the stick BUTTON, distinct from
            // the PageUp/PageDown stick DIRECTIONS above, which scroll the lyrics overlay.
            VirtualKey.H => VirtualKey.GamepadRightThumbstickButton,
            _ => key,
        };

        public static string PreferredLabel(VirtualKey gamepadKey) => gamepadKey switch
        {
            VirtualKey.GamepadA => "Enter",
            VirtualKey.GamepadB => "Esc",
            VirtualKey.GamepadX => "X",
            VirtualKey.GamepadY => "Y",
            VirtualKey.GamepadView => "V",
            VirtualKey.GamepadMenu => "Menu",
            VirtualKey.GamepadLeftShoulder => "Q",
            VirtualKey.GamepadRightShoulder => "E",
            VirtualKey.GamepadRightTrigger => "R",
            VirtualKey.GamepadLeftTrigger => "T",
            VirtualKey.GamepadDPadLeft => "←",
            VirtualKey.GamepadDPadRight => "→",
            VirtualKey.GamepadDPadUp => "↑",
            VirtualKey.GamepadDPadDown => "↓",
            VirtualKey.GamepadRightThumbstickUp => "PgUp",
            VirtualKey.GamepadRightThumbstickDown => "PgDn",
            VirtualKey.GamepadRightThumbstickButton => "H",
            _ => "?",
        };
    }
}
