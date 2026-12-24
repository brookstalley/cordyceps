using System;
using System.Threading;
using System.Threading.Tasks;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Tests for <see cref="DocumentLock"/>: one holder at a time, a bounded <see cref="DocumentLock.TryEnter"/>
    /// and its release. What a call does when it does not get the lock in time is
    /// <see cref="BoundedUiInvoker"/>'s, tested in <c>BoundedUiInvokerTests</c>.
    /// </summary>
    public class DocumentLockTests
    {
        // Wide guard so a loaded CI box never produces a false failure; the behavior under
        // test (the acquire timeout) uses its own short, explicit value per test.
        private static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);

        [Fact]
        public async Task TryEnter_FailsWithinItsOwnTimeout_WhileHeld_AndSucceedsOnceExited()
        {
            var lk = new DocumentLock();
            Assert.True(lk.TryEnter(TimeSpan.Zero));

            // WaitAsync throws TimeoutException past the guard, so a TryEnter that never returns fails here.
            var took = await Task.Run(() => lk.TryEnter(TimeSpan.FromMilliseconds(50))).WaitAsync(Guard);
            Assert.False(took);

            lk.Exit();
            Assert.True(lk.TryEnter(TimeSpan.Zero));
            lk.Exit();
        }

        [Fact]
        public async Task TryEnter_TakesTheLock_WhenItIsExitedDuringTheWait()
        {
            var lk = new DocumentLock();
            Assert.True(lk.TryEnter(TimeSpan.Zero));
            using var waiting = new ManualResetEventSlim(false);

            var waiter = Task.Run(() => { waiting.Set(); return lk.TryEnter(Guard); });
            Assert.True(waiting.Wait(Guard), "the waiter did not start");
            lk.Exit();

            Assert.True(await waiter.WaitAsync(Guard + Guard));
            lk.Exit();
        }

        [Fact]
        public void TryEnter_WithANegativeTimeout_TriesOnceInsteadOfWaitingForever()
        {
            var lk = new DocumentLock();
            Assert.True(lk.TryEnter(TimeSpan.Zero));
            var waiter = Task.Run(() => lk.TryEnter(TimeSpan.FromMilliseconds(-5)));
            Assert.True(waiter.Wait(Guard), "a negative timeout waited");
            Assert.False(waiter.Result);
            lk.Exit();
        }
    }
}
