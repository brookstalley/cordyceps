using System;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Tests for <see cref="HeartbeatGate"/>, on an injected clock. The stamp each test posts is the
    /// heartbeat's: it releases the gate when it runs, as <c>CordycepsComponent.StampOnUiThread</c> does.
    /// </summary>
    public class HeartbeatGateTests
    {
        private static readonly TimeSpan Expiry = TimeSpan.FromSeconds(30);

        private long _now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc).Ticks;

        private HeartbeatGate Gate(bool returnedPostWasProcessed) =>
            new HeartbeatGate(Expiry, returnedPostWasProcessed, () => _now);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStampThatRan_ReleasesTheGate(bool returnedPostWasProcessed)
        {
            var gate = Gate(returnedPostWasProcessed);
            Assert.True(gate.TryClaim());
            Assert.False(gate.TryClaim());

            var ran = false;
            gate.Carry(work => work())(() => { ran = true; gate.Release(); });

            Assert.True(ran);
            Assert.True(gate.TryClaim());
        }

        [Fact]
        public void APostThatReturnedWithoutRunningTheStamp_WhereThatMeansItWasDropped_ReleasesTheGate()
        {
            var gate = Gate(returnedPostWasProcessed: true);
            Assert.True(gate.TryClaim());

            // Rhino took the stamp off its queue and dropped it: the post returns, the stamp never runs.
            gate.Carry(work => { })(gate.Release);

            Assert.True(gate.TryClaim());
        }

        [Fact]
        public void APostThatReturnedWithoutRunningTheStamp_WhereItMayStillRun_KeepsTheGate_UntilTheStampRuns()
        {
            var gate = Gate(returnedPostWasProcessed: false);
            Assert.True(gate.TryClaim());
            Action late = null;

            // The post returns at once and the stamp runs later, behind a UI thread that is held.
            gate.Carry(work => late = work)(gate.Release);

            Assert.False(gate.TryClaim());
            _now += Expiry.Ticks - 1;
            Assert.False(gate.TryClaim());
            late();
            Assert.True(gate.TryClaim());
        }

        [Fact]
        public void APostThatReturnedWithoutRunningTheStamp_WhereItMayStillRun_KeepsTheGate_UntilTheClaimExpires()
        {
            var gate = Gate(returnedPostWasProcessed: false);
            Assert.True(gate.TryClaim());

            gate.Carry(work => { })(gate.Release);

            Assert.False(gate.TryClaim());
            _now += Expiry.Ticks;
            Assert.True(gate.TryClaim());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void APostThatThrew_ReleasesTheGate_ThroughThePostersRefusal(bool returnedPostWasProcessed)
        {
            var gate = Gate(returnedPostWasProcessed);
            Exception refusal = null;
            var poster = new CoalescingPoster(gate.Carry(work => throw new InvalidOperationException("Rhino is closing")),
                startBackground: loop => loop());
            Assert.True(gate.TryClaim());

            // As CordycepsComponent.StampRefused does.
            poster.Request(gate.Release, ex => { refusal = ex; gate.Release(); });

            Assert.Equal("Rhino is closing", refusal?.Message);
            Assert.True(gate.TryClaim());
        }
    }
}
