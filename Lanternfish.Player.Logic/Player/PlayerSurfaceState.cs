using System;

namespace Lanternfish.Player.Logic.Player
{
    public enum PlayerMode
    {
        Main,
        // Karaoke was retired 2026-08-14 — a microphone experience needs hardware, an audio
        // route, and timed lyric data to all line up, which is out of scope. Lyrics absorbed
        // the right hero and the Y shortcut. Deliberately not left as a dead enum member: a
        // mode nothing can enter is a state the reducer still has to reason about.
        ExpandedWebLyrics,
    }

    public enum PlayerRightPanel
    {
        None,
        Queue,
        WebLyrics,
    }

    public enum PlayerTransient
    {
        None,
        // Volume was retired 2026-08-16, answering Q-EQVOL. The ribbon slot became the EQ
        // workshop, and master volume moved into that workshop as a control - Noah: "a master
        // gain on the eq also being available would be fine". Deleted rather than left
        // unreachable, same rule as Karaoke above: a transient nothing can open is still a state
        // the reducer has to reason about.
        FineSeek,
        AddPlaylist,
    }

    public enum PlayerModal
    {
        None,
        VisualizerConfig,
        // Reached from the ribbon's EQ button as of 2026-08-16. It was an unreachable member for
        // two days before that, added in anticipation by the A8 work - which is exactly the state
        // this file's own comments warn against, so do not add another one speculatively.
        Equalizer,
    }

    public enum PlayerFocusTarget
    {
        None,
        PlayPause,
        Visualizer,
        Queue,
        Lyrics,
        Equalizer,
        FineSeek,
        Add,
    }

    /// <summary>
    /// Immutable, normalized Player surface state. A non-main destination and a
    /// Main-surface panel/transient/modal can never coexist.
    /// </summary>
    public sealed class PlayerSurfaceState
    {
        public static PlayerSurfaceState Main { get; } = new PlayerSurfaceState(
            PlayerMode.Main,
            PlayerRightPanel.None,
            PlayerTransient.None,
            PlayerModal.None,
            PlayerFocusTarget.None,
            lyricsVisible: false,
            artInfoHidden: false,
            uiHidden: false);

        internal PlayerSurfaceState(
            PlayerMode mode,
            PlayerRightPanel rightPanel,
            PlayerTransient transient,
            PlayerModal modal,
            PlayerFocusTarget returnFocus,
            bool lyricsVisible,
            bool artInfoHidden,
            bool uiHidden)
        {
            if (mode != PlayerMode.Main &&
                (rightPanel != PlayerRightPanel.None ||
                 transient != PlayerTransient.None ||
                 modal != PlayerModal.None))
            {
                throw new ArgumentException("A Player destination cannot contain a Main-surface layer.");
            }

            var layerCount = 0;
            if (rightPanel != PlayerRightPanel.None) layerCount++;
            if (transient != PlayerTransient.None) layerCount++;
            if (modal != PlayerModal.None) layerCount++;
            if (layerCount > 1)
            {
                throw new ArgumentException("Only one Player panel, transient, or modal can be active.");
            }

            Mode = mode;
            RightPanel = rightPanel;
            Transient = transient;
            Modal = modal;
            ReturnFocus = returnFocus;
            LyricsVisible = lyricsVisible;
            ArtInfoHidden = artInfoHidden;
            UiHidden = uiHidden;
        }

        public PlayerMode Mode { get; }

        public PlayerRightPanel RightPanel { get; }

        public PlayerTransient Transient { get; }

        public PlayerModal Modal { get; }

        /// <summary>The ribbon control restored when the active layer/destination closes.</summary>
        public PlayerFocusTarget ReturnFocus { get; }

        /// <summary>
        /// Presentation-only toggles. They deliberately stay outside the panel/modal/back
        /// hierarchy: lyrics is paint, and a clean view restores through its own toggle, not B.
        /// </summary>
        public bool LyricsVisible { get; }

        public bool ArtInfoHidden { get; }

        public bool UiHidden { get; }

        public bool IsPlainMain =>
            Mode == PlayerMode.Main &&
            RightPanel == PlayerRightPanel.None &&
            Transient == PlayerTransient.None &&
            Modal == PlayerModal.None;
    }

    public enum PlayerSurfaceActionKind
    {
        OpenRightPanel,
        OpenTransient,
        OpenModal,
        EnterMode,
        ToggleLyricsVisible,
        ToggleArtInfoHidden,
        ToggleUiHidden,
    }

    public sealed class PlayerSurfaceAction
    {
        private PlayerSurfaceAction(
            PlayerSurfaceActionKind kind,
            PlayerRightPanel rightPanel,
            PlayerTransient transient,
            PlayerModal modal,
            PlayerMode mode,
            PlayerFocusTarget origin)
        {
            Kind = kind;
            RightPanel = rightPanel;
            Transient = transient;
            Modal = modal;
            Mode = mode;
            Origin = origin;
        }

        public PlayerSurfaceActionKind Kind { get; }
        public PlayerRightPanel RightPanel { get; }
        public PlayerTransient Transient { get; }
        public PlayerModal Modal { get; }
        public PlayerMode Mode { get; }
        public PlayerFocusTarget Origin { get; }

        public static PlayerSurfaceAction OpenRightPanel(
            PlayerRightPanel panel,
            PlayerFocusTarget origin)
        {
            if (panel == PlayerRightPanel.None) throw new ArgumentOutOfRangeException(nameof(panel));
            return new PlayerSurfaceAction(
                PlayerSurfaceActionKind.OpenRightPanel,
                panel,
                PlayerTransient.None,
                PlayerModal.None,
                PlayerMode.Main,
                origin);
        }

        public static PlayerSurfaceAction OpenTransient(
            PlayerTransient transient,
            PlayerFocusTarget origin)
        {
            if (transient == PlayerTransient.None) throw new ArgumentOutOfRangeException(nameof(transient));
            return new PlayerSurfaceAction(
                PlayerSurfaceActionKind.OpenTransient,
                PlayerRightPanel.None,
                transient,
                PlayerModal.None,
                PlayerMode.Main,
                origin);
        }

        public static PlayerSurfaceAction OpenModal(
            PlayerModal modal,
            PlayerFocusTarget origin)
        {
            if (modal == PlayerModal.None) throw new ArgumentOutOfRangeException(nameof(modal));
            return new PlayerSurfaceAction(
                PlayerSurfaceActionKind.OpenModal,
                PlayerRightPanel.None,
                PlayerTransient.None,
                modal,
                PlayerMode.Main,
                origin);
        }

        public static PlayerSurfaceAction EnterMode(
            PlayerMode mode,
            PlayerFocusTarget origin)
        {
            if (mode == PlayerMode.Main) throw new ArgumentOutOfRangeException(nameof(mode));
            return new PlayerSurfaceAction(
                PlayerSurfaceActionKind.EnterMode,
                PlayerRightPanel.None,
                PlayerTransient.None,
                PlayerModal.None,
                mode,
                origin);
        }

        public static PlayerSurfaceAction ToggleLyricsVisible()
            => new PlayerSurfaceAction(
                PlayerSurfaceActionKind.ToggleLyricsVisible,
                PlayerRightPanel.None,
                PlayerTransient.None,
                PlayerModal.None,
                PlayerMode.Main,
                PlayerFocusTarget.None);

        public static PlayerSurfaceAction ToggleArtInfoHidden()
            => new PlayerSurfaceAction(
                PlayerSurfaceActionKind.ToggleArtInfoHidden,
                PlayerRightPanel.None,
                PlayerTransient.None,
                PlayerModal.None,
                PlayerMode.Main,
                PlayerFocusTarget.None);

        public static PlayerSurfaceAction ToggleUiHidden()
            => new PlayerSurfaceAction(
                PlayerSurfaceActionKind.ToggleUiHidden,
                PlayerRightPanel.None,
                PlayerTransient.None,
                PlayerModal.None,
                PlayerMode.Main,
                PlayerFocusTarget.None);
    }

    public sealed class PlayerBackContext
    {
        public PlayerBackContext(bool hasPlatformOverlay = false, bool canNavigateWebHistory = false)
        {
            HasPlatformOverlay = hasPlatformOverlay;
            CanNavigateWebHistory = canNavigateWebHistory;
        }

        public bool HasPlatformOverlay { get; }
        public bool CanNavigateWebHistory { get; }
    }

    public enum PlayerBackAction
    {
        ClosePlatformOverlay,
        CloseModal,
        CloseTransient,
        NavigateWebHistory,
        ReturnWebLyricsToLyrics,
        CloseRightPanel,
        ExitDestination,
        DelegateToFrame,
    }

    public sealed class PlayerBackResult
    {
        internal PlayerBackResult(
            PlayerSurfaceState state,
            PlayerBackAction action,
            PlayerFocusTarget focusTarget)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
            Action = action;
            FocusTarget = focusTarget;
        }

        public PlayerSurfaceState State { get; }
        public PlayerBackAction Action { get; }
        public PlayerFocusTarget FocusTarget { get; }
    }
}
