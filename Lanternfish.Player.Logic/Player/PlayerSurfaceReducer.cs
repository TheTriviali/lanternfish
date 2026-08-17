using System;

namespace Lanternfish.Player.Logic.Player
{
    public static class PlayerSurfaceReducer
    {
        public static PlayerSurfaceState Reduce(
            PlayerSurfaceState state,
            PlayerSurfaceAction action)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (action == null) throw new ArgumentNullException(nameof(action));

            switch (action.Kind)
            {
                case PlayerSurfaceActionKind.OpenRightPanel:
                    return MainSurface(
                        state,
                        action.RightPanel,
                        PlayerTransient.None,
                        PlayerModal.None,
                        action.Origin);

                case PlayerSurfaceActionKind.OpenTransient:
                    return MainSurface(
                        state,
                        PlayerRightPanel.None,
                        action.Transient,
                        PlayerModal.None,
                        action.Origin);

                case PlayerSurfaceActionKind.OpenModal:
                    return MainSurface(
                        state,
                        PlayerRightPanel.None,
                        PlayerTransient.None,
                        action.Modal,
                        action.Origin);

                case PlayerSurfaceActionKind.EnterMode:
                    return new PlayerSurfaceState(
                        action.Mode,
                        PlayerRightPanel.None,
                        PlayerTransient.None,
                        PlayerModal.None,
                        action.Origin,
                        state.LyricsVisible,
                        state.ArtInfoHidden,
                        state.UiHidden);

                case PlayerSurfaceActionKind.ToggleLyricsVisible:
                    return WithPresentation(state, lyricsVisible: !state.LyricsVisible);

                case PlayerSurfaceActionKind.ToggleArtInfoHidden:
                    return WithPresentation(state, artInfoHidden: !state.ArtInfoHidden);

                case PlayerSurfaceActionKind.ToggleUiHidden:
                    return WithPresentation(state, uiHidden: !state.UiHidden);

                default:
                    throw new ArgumentOutOfRangeException(nameof(action));
            }
        }

        /// <summary>
        /// Reduces one B press. Platform-owned overlays/history are returned as
        /// instructions while Player-owned layers produce the next immutable state.
        /// </summary>
        public static PlayerBackResult ReduceBack(
            PlayerSurfaceState state,
            PlayerBackContext? context = null)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            context = context ?? new PlayerBackContext();

            if (context.HasPlatformOverlay)
            {
                return new PlayerBackResult(
                    state,
                    PlayerBackAction.ClosePlatformOverlay,
                    PlayerFocusTarget.None);
            }

            if (state.Modal != PlayerModal.None)
            {
                return CloseToMain(state, PlayerBackAction.CloseModal);
            }

            if (state.Transient != PlayerTransient.None)
            {
                return CloseToMain(state, PlayerBackAction.CloseTransient);
            }

            var isWebLyrics =
                state.RightPanel == PlayerRightPanel.WebLyrics ||
                state.Mode == PlayerMode.ExpandedWebLyrics;

            if (isWebLyrics && context.CanNavigateWebHistory)
            {
                return new PlayerBackResult(
                    state,
                    PlayerBackAction.NavigateWebHistory,
                    PlayerFocusTarget.None);
            }

            if (state.RightPanel == PlayerRightPanel.WebLyrics)
            {
                return new PlayerBackResult(
                    MainSurface(
                        state,
                        PlayerRightPanel.None,
                        PlayerTransient.None,
                        PlayerModal.None,
                        PlayerFocusTarget.Lyrics,
                        lyricsVisible: true),
                    PlayerBackAction.ReturnWebLyricsToLyrics,
                    PlayerFocusTarget.Lyrics);
            }

            if (state.RightPanel != PlayerRightPanel.None)
            {
                return CloseToMain(state, PlayerBackAction.CloseRightPanel);
            }

            if (state.Mode != PlayerMode.Main)
            {
                // Expanded Web Lyrics follows the destination contract: at its entry
                // page it returns directly to Main with Lyrics focused.
                var focus = state.Mode == PlayerMode.ExpandedWebLyrics
                    ? PlayerFocusTarget.Lyrics
                    : state.ReturnFocus;
                return new PlayerBackResult(
                    MainSurface(
                        state,
                        PlayerRightPanel.None,
                        PlayerTransient.None,
                        PlayerModal.None,
                        PlayerFocusTarget.None),
                    PlayerBackAction.ExitDestination,
                    focus);
            }

            return new PlayerBackResult(
                state,
                PlayerBackAction.DelegateToFrame,
                PlayerFocusTarget.None);
        }

        private static PlayerBackResult CloseToMain(
            PlayerSurfaceState state,
            PlayerBackAction action)
        {
            return new PlayerBackResult(
                MainSurface(
                    state,
                    PlayerRightPanel.None,
                    PlayerTransient.None,
                    PlayerModal.None,
                    PlayerFocusTarget.None),
                action,
                state.ReturnFocus);
        }

        private static PlayerSurfaceState MainSurface(
            PlayerSurfaceState state,
            PlayerRightPanel rightPanel,
            PlayerTransient transient,
            PlayerModal modal,
            PlayerFocusTarget returnFocus,
            bool? lyricsVisible = null)
        {
            return new PlayerSurfaceState(
                PlayerMode.Main,
                rightPanel,
                transient,
                modal,
                returnFocus,
                lyricsVisible ?? state.LyricsVisible,
                state.ArtInfoHidden,
                state.UiHidden);
        }

        private static PlayerSurfaceState WithPresentation(
            PlayerSurfaceState state,
            bool? lyricsVisible = null,
            bool? artInfoHidden = null,
            bool? uiHidden = null)
        {
            return new PlayerSurfaceState(
                state.Mode,
                state.RightPanel,
                state.Transient,
                state.Modal,
                state.ReturnFocus,
                lyricsVisible ?? state.LyricsVisible,
                artInfoHidden ?? state.ArtInfoHidden,
                uiHidden ?? state.UiHidden);
        }
    }
}
