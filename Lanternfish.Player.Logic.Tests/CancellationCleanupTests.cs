using System;
using System.Threading;
using Lanternfish.Player.Logic.Player;
using Xunit;

namespace Lanternfish.Player.Logic.Tests
{
    public sealed class CancellationCleanupTests
    {
        [Fact]
        public void CancelAllowsOtherHandlersAndLeavesDisposalToTheDrainingOperation()
        {
            using var source = new CancellationTokenSource();
            int calls = 0;
            source.Token.Register(() => calls++);
            source.Token.Register(() => throw new InvalidOperationException());
            CancellationCleanup.Cancel(source);
            CancellationCleanup.Cancel(source);
            Assert.True(source.Token.IsCancellationRequested);
            Assert.Equal(1, calls);
        }

        [Fact]
        public void OwnedSourceIsDisposedEvenWhenHandlersFail()
        {
            var source = new CancellationTokenSource();
            var token = source.Token;
            token.Register(() => throw new InvalidOperationException());
            CancellationCleanup.CancelAndDispose(source);
            Assert.True(token.IsCancellationRequested);
            Assert.Throws<ObjectDisposedException>(() => source.Token);
            CancellationCleanup.CancelAndDispose(null);
        }
    }
}
