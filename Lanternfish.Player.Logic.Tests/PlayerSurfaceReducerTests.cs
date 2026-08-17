using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class PlayerSurfaceReducerTests
    {
        [Fact]
        public void OpeningModalReplacesPanelAndRestoresModalTrigger()
        {
            var queue = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.OpenRightPanel(PlayerRightPanel.Queue, PlayerFocusTarget.Queue));

            var modal = PlayerSurfaceReducer.Reduce(
                queue,
                PlayerSurfaceAction.OpenModal(PlayerModal.VisualizerConfig, PlayerFocusTarget.Visualizer));

            Assert.Equal(PlayerRightPanel.None, modal.RightPanel);
            Assert.Equal(PlayerTransient.None, modal.Transient);
            Assert.Equal(PlayerModal.VisualizerConfig, modal.Modal);

            var back = PlayerSurfaceReducer.ReduceBack(modal);
            Assert.Equal(PlayerBackAction.CloseModal, back.Action);
            Assert.True(back.State.IsPlainMain);
            Assert.Equal(PlayerFocusTarget.Visualizer, back.FocusTarget);
        }

        [Fact]
        public void OpeningTransientReplacesCurrentPanel()
        {
            var queue = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.OpenRightPanel(PlayerRightPanel.Queue, PlayerFocusTarget.Queue));
            var fineSeek = PlayerSurfaceReducer.Reduce(
                queue,
                PlayerSurfaceAction.OpenTransient(PlayerTransient.FineSeek, PlayerFocusTarget.FineSeek));

            Assert.Equal(PlayerRightPanel.None, fineSeek.RightPanel);
            Assert.Equal(PlayerTransient.FineSeek, fineSeek.Transient);
            Assert.Equal(PlayerModal.None, fineSeek.Modal);
        }

        [Fact]
        public void EnteringDestinationClearsEveryMainSurfaceLayer()
        {
            var transient = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.OpenTransient(PlayerTransient.AddPlaylist, PlayerFocusTarget.Add));
            var destination = PlayerSurfaceReducer.Reduce(
                transient,
                PlayerSurfaceAction.EnterMode(PlayerMode.ExpandedWebLyrics, PlayerFocusTarget.Lyrics));

            Assert.Equal(PlayerMode.ExpandedWebLyrics, destination.Mode);
            Assert.Equal(PlayerRightPanel.None, destination.RightPanel);
            Assert.Equal(PlayerTransient.None, destination.Transient);
            Assert.Equal(PlayerModal.None, destination.Modal);
        }

        [Fact]
        public void BackClosesExactlyOnePlatformLayerBeforePlayerState()
        {
            var queue = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.OpenRightPanel(PlayerRightPanel.Queue, PlayerFocusTarget.Queue));

            var back = PlayerSurfaceReducer.ReduceBack(queue, new PlayerBackContext(hasPlatformOverlay: true));

            Assert.Equal(PlayerBackAction.ClosePlatformOverlay, back.Action);
            Assert.Same(queue, back.State);
        }

        [Fact]
        public void WebPanelBackUsesHistoryThenReturnsToLyricsThenClosesPanel()
        {
            var web = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.OpenRightPanel(PlayerRightPanel.WebLyrics, PlayerFocusTarget.Lyrics));

            var history = PlayerSurfaceReducer.ReduceBack(web, new PlayerBackContext(canNavigateWebHistory: true));
            Assert.Equal(PlayerBackAction.NavigateWebHistory, history.Action);
            Assert.Same(web, history.State);

            var toLyrics = PlayerSurfaceReducer.ReduceBack(web);
            Assert.Equal(PlayerBackAction.ReturnWebLyricsToLyrics, toLyrics.Action);
            Assert.Equal(PlayerRightPanel.None, toLyrics.State.RightPanel);
            Assert.True(toLyrics.State.LyricsVisible);

            var close = PlayerSurfaceReducer.ReduceBack(toLyrics.State);
            Assert.Equal(PlayerBackAction.DelegateToFrame, close.Action);
            Assert.Same(toLyrics.State, close.State);
        }

        [Fact]
        public void ExpandedWebLyricsBackReturnsDirectlyToMain()
        {
            var expanded = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.EnterMode(PlayerMode.ExpandedWebLyrics, PlayerFocusTarget.Lyrics));

            var back = PlayerSurfaceReducer.ReduceBack(expanded);

            Assert.Equal(PlayerBackAction.ExitDestination, back.Action);
            Assert.True(back.State.IsPlainMain);
            Assert.Equal(PlayerFocusTarget.Lyrics, back.FocusTarget);
        }

        [Fact]
        public void ExpandedWebLyricsDestinationBackAlwaysExitsInOnePress()
        {
            var destination = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.EnterMode(PlayerMode.ExpandedWebLyrics, PlayerFocusTarget.Lyrics));

            var back = PlayerSurfaceReducer.ReduceBack(destination);

            Assert.Equal(PlayerBackAction.ExitDestination, back.Action);
            Assert.True(back.State.IsPlainMain);
            Assert.Equal(PlayerFocusTarget.Lyrics, back.FocusTarget);
        }

        [Fact]
        public void PresentationTogglesAreIndependentAndBackDoesNotClearThem()
        {
            var state = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.ToggleLyricsVisible());
            state = PlayerSurfaceReducer.Reduce(state, PlayerSurfaceAction.ToggleArtInfoHidden());
            state = PlayerSurfaceReducer.Reduce(state, PlayerSurfaceAction.ToggleUiHidden());

            Assert.True(state.LyricsVisible);
            Assert.True(state.ArtInfoHidden);
            Assert.True(state.UiHidden);

            var queue = PlayerSurfaceReducer.Reduce(
                state,
                PlayerSurfaceAction.OpenRightPanel(PlayerRightPanel.Queue, PlayerFocusTarget.Queue));
            var back = PlayerSurfaceReducer.ReduceBack(queue);

            Assert.Equal(PlayerBackAction.CloseRightPanel, back.Action);
            Assert.True(back.State.LyricsVisible);
            Assert.True(back.State.ArtInfoHidden);
            Assert.True(back.State.UiHidden);
        }

        [Fact]
        public void VisibleLyricsDoesNotCreateABackLayer()
        {
            var lyrics = PlayerSurfaceReducer.Reduce(
                PlayerSurfaceState.Main,
                PlayerSurfaceAction.ToggleLyricsVisible());

            var back = PlayerSurfaceReducer.ReduceBack(lyrics);

            Assert.Equal(PlayerBackAction.DelegateToFrame, back.Action);
            Assert.Same(lyrics, back.State);
        }

        [Fact]
        public void PlainMainDelegatesToFrameExactlyOnce()
        {
            var back = PlayerSurfaceReducer.ReduceBack(PlayerSurfaceState.Main);

            Assert.Equal(PlayerBackAction.DelegateToFrame, back.Action);
            Assert.Same(PlayerSurfaceState.Main, back.State);
        }
    }
}
