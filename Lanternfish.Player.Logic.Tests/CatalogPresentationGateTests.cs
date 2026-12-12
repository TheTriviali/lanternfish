using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class CatalogPresentationGateTests
    {
        [Fact]
        public void ColdLaunchAllowsProgressiveForegroundUpdates()
        {
            var gate = new CatalogPresentationGate();
            Assert.True(gate.CanRefresh(true));
            Assert.False(gate.CanRefresh(false));
            Assert.False(gate.TryResume(true, true));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void NeitherVisibilityNorResidencyAloneReopensGate(bool foreground, bool resident)
        {
            var gate = new CatalogPresentationGate();
            gate.Suspend();
            Assert.False(gate.TryResume(foreground, resident));
            Assert.True(gate.WaitingForIndex);
            Assert.False(gate.CanRefresh(true));
        }

        [Fact]
        public void CompletedRestoreReopensGateExactlyOnce()
        {
            var gate = new CatalogPresentationGate();
            gate.Suspend();
            Assert.True(gate.TryResume(true, true));
            Assert.False(gate.WaitingForIndex);
            Assert.True(gate.CanRefresh(true));
            Assert.False(gate.TryResume(true, true));
        }

        [Fact]
        public void RepeatedBackgroundTransitionsKeepGateClosedUntilNewRestore()
        {
            var gate = new CatalogPresentationGate();
            for (int i = 0; i < 100; i++)
            {
                gate.Suspend();
                Assert.False(gate.TryResume(true, false));
                gate.Suspend();
                Assert.False(gate.TryResume(false, true));
                Assert.True(gate.TryResume(true, true));
                Assert.True(gate.CanRefresh(true));
            }
        }
    }
}
