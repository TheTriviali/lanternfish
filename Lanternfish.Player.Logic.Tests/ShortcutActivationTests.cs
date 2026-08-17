using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    /// <summary>
    /// Spec §4.3. These test the STATE semantics - which surface owns input, whether the press is
    /// fresh, and where focus actually is - not any timing, because the rule deliberately has no
    /// timing. A regression that reintroduced an armed flag or a double-click window would fail
    /// <see cref="RepeatedIdenticalPressesAreIndependent"/> and
    /// <see cref="DirectionalArrivalActivatesOnTheFirstPress"/>.
    /// </summary>
    public sealed class ShortcutActivationTests
    {
        private const bool PlainMain = true;
        private const bool OwnedSurface = false;
        private const bool Fresh = true;
        private const bool Repeat = false;

        [Fact]
        public void FocusElsewhereJumpsToTheTarget()
            => Assert.Equal(
                ShortcutActivation.FocusTarget,
                ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: false));

        [Fact]
        public void SecondPressActivatesBecauseTheTargetNowOwnsFocus()
        {
            // The literal "once to jump, AND again to activate" path, as two presses.
            Assert.Equal(
                ShortcutActivation.FocusTarget,
                ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: false));
            Assert.Equal(
                ShortcutActivation.ActivateTarget,
                ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: true));
        }

        [Fact]
        public void DirectionalArrivalActivatesOnTheFirstPress()
        {
            // No shortcut press has happened yet; the user walked onto the hero with the D-pad.
            // An armed-flag implementation would answer FocusTarget here, which is the bug.
            Assert.Equal(
                ShortcutActivation.ActivateTarget,
                ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: true));
        }

        [Fact]
        public void FocusMovingAwayBetweenPressesJumpsBackRatherThanActivatingRemotely()
        {
            Assert.Equal(
                ShortcutActivation.FocusTarget,
                ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: false));
            Assert.Equal(
                ShortcutActivation.ActivateTarget,
                ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: true));

            // User presses a direction; focus leaves the hero. The next shortcut must re-jump.
            Assert.Equal(
                ShortcutActivation.FocusTarget,
                ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: false));
        }

        [Fact]
        public void RepeatedIdenticalPressesAreIndependent()
        {
            // Statelessness is the contract: identical inputs must always give identical answers,
            // so no press can be interpreted as the second half of a timed gesture.
            for (int i = 0; i < 5; i++)
            {
                Assert.Equal(
                    ShortcutActivation.FocusTarget,
                    ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: false));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnOwnedSurfaceSuppressesTheShortcutRegardlessOfFocus(bool targetOwnsFocus)
            => Assert.Equal(
                ShortcutActivation.Suppressed,
                ShortcutActivationDecider.Decide(OwnedSurface, Fresh, targetOwnsFocus));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnAutorepeatIsNeverAShortcutPress(bool targetOwnsFocus)
            => Assert.Equal(
                ShortcutActivation.Suppressed,
                ShortcutActivationDecider.Decide(PlainMain, Repeat, targetOwnsFocus));

        [Fact]
        public void AHeldTriggerOnTheFocusedHeroTogglesExactlyOnce()
        {
            // RT held down: one fresh edge, then autorepeats. Playback must not retoggle per repeat.
            Assert.Equal(
                ShortcutActivation.ActivateTarget,
                ShortcutActivationDecider.Decide(PlainMain, Fresh, targetOwnsFocus: true));
            Assert.Equal(
                ShortcutActivation.Suppressed,
                ShortcutActivationDecider.Decide(PlainMain, Repeat, targetOwnsFocus: true));
            Assert.Equal(
                ShortcutActivation.Suppressed,
                ShortcutActivationDecider.Decide(PlainMain, Repeat, targetOwnsFocus: true));
        }

        [Fact]
        public void SuppressionOutranksEverythingElse()
            => Assert.Equal(
                ShortcutActivation.Suppressed,
                ShortcutActivationDecider.Decide(OwnedSurface, Repeat, targetOwnsFocus: true));
    }
}
