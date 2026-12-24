using System;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Tests for <see cref="UiWaitRefusal"/>: which cause a call refused at the bound reports, from
    /// the cached status, and that each reply says nothing was done and what to do next.
    /// </summary>
    public class UiWaitRefusalTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

        [Fact]
        public void DuringASolve_SaysWhichDocumentHasBeenSolvingForHowLong_AndToPollTheProbe()
        {
            var status = new HostStatus { Ui = UiLiveness.Blocked, Solving = true, SolvingDocumentName = "heavy.gh", SolvingSince = Now.AddSeconds(-42) };

            var refusal = UiWaitRefusal.NotStarted(status, Now, Bound, handedBack: false);

            Assert.Equal(UiWaitReason.Solving, refusal.Reason);
            Assert.StartsWith("Rhino did not start this call within 30 s", refusal.Message);
            Assert.Contains("'heavy.gh' for 42s", refusal.Message);
            Assert.Contains("Nothing was done", refusal.Message);
            Assert.Contains("gh_inspect(action='connection') until solving is false", refusal.Message);
        }

        [Fact]
        public void DuringASolve_StillSaysSolving_WhenTheHeartbeatIsNotStaleYet()
        {
            var status = new HostStatus { Ui = UiLiveness.Responsive, Solving = true };

            var refusal = UiWaitRefusal.NotStarted(status, Now, Bound, handedBack: true);

            Assert.Equal(UiWaitReason.Solving, refusal.Reason);
            Assert.Contains("solving a document", refusal.Message);
        }

        [Fact]
        public void WhileOurOwnWorkRuns_SaysToWait_AndWhenOnlyARestartHelps()
        {
            var status = new HostStatus { Ui = UiLiveness.Blocked, UiWorkInProgress = true, HeartbeatAgeMs = 31000 };

            var refusal = UiWaitRefusal.NotStarted(status, Now, Bound, handedBack: false);

            Assert.Equal(UiWaitReason.OwnWork, refusal.Reason);
            Assert.Contains("another Cordyceps operation", refusal.Message);
            Assert.Contains("restarting Rhino", refusal.Message);
            Assert.Contains("Nothing was done", refusal.Message);
        }

        [Fact]
        public void WhenADialogIsInferred_SaysToFetchAHuman_AndNotToRetry()
        {
            var status = new HostStatus { Ui = UiLiveness.Blocked, ModalInferred = true, HeartbeatAgeMs = 95000 };

            var refusal = UiWaitRefusal.NotStarted(status, Now, Bound, handedBack: false);

            Assert.Equal(UiWaitReason.Dialog, refusal.Reason);
            Assert.Contains("1.6 min", refusal.Message);
            Assert.Contains("dialog", refusal.Message);
            Assert.Contains("human", refusal.Message);
            Assert.Contains("calling again will not help", refusal.Message);
            Assert.Contains("Nothing was done", refusal.Message);
        }

        [Fact]
        public void WhenTheUiThreadIsResponding_SaysRhinoDidNotRunIt_AndToCallAgain()
        {
            var status = new HostStatus { Ui = UiLiveness.Responsive, HeartbeatAgeMs = 400 };

            var refusal = UiWaitRefusal.NotStarted(status, Now, Bound, handedBack: false);

            Assert.Equal(UiWaitReason.NotRun, refusal.Reason);
            Assert.Contains("its UI thread is responding, but it did not run the request", refusal.Message);
            Assert.Contains("Call again", refusal.Message);
            Assert.Contains("gh_inspect(action='log')", refusal.Message);
            Assert.DoesNotContain("not known", refusal.Message);
        }

        [Fact]
        public void WhenRhinoHandedTheRequestBack_SaysItWasTakenOffTheQueueWithoutRunning()
        {
            var status = new HostStatus { Ui = UiLiveness.Responsive };

            var refusal = UiWaitRefusal.NotStarted(status, Now, Bound, handedBack: true);

            Assert.Equal(UiWaitReason.NotRun, refusal.Reason);
            Assert.Contains("took the request off its queue without running it", refusal.Message);
        }

        [Fact]
        public void WithNoHeartbeatOrNoStatus_SaysResponsivenessIsNotKnown()
        {
            foreach (var status in new[] { new HostStatus { Ui = UiLiveness.Unknown }, null })
            {
                var refusal = UiWaitRefusal.NotStarted(status, Now, Bound, handedBack: false);

                Assert.Equal(UiWaitReason.NotRun, refusal.Reason);
                Assert.Contains("is not known", refusal.Message);
                Assert.Contains("Nothing was done", refusal.Message);
            }
        }

        [Fact]
        public void ABoundUnderTenSeconds_IsWrittenWithItsFraction()
        {
            var refusal = UiWaitRefusal.NotStarted(null, Now, TimeSpan.FromMilliseconds(1500), handedBack: false);
            Assert.StartsWith("Rhino did not start this call within 1.5 s", refusal.Message);
        }

        [Fact]
        public void ARefusedPost_NamesTheCause_AndSaysRhinoMayBeClosing()
        {
            var refusal = UiWaitRefusal.Refused(new InvalidOperationException("the main frame is gone"));

            Assert.Equal(UiWaitReason.Refused, refusal.Reason);
            Assert.Contains("the main frame is gone", refusal.Message);
            Assert.Contains("Rhino may be closing", refusal.Message);
            Assert.Contains("Nothing was done", refusal.Message);
        }

        [Theory]
        [InlineData(UiLiveness.Blocked, true)]
        [InlineData(UiLiveness.Responsive, false)]
        [InlineData(UiLiveness.Unknown, false)]
        public void AReaderAnswersBusy_ExactlyWhenTheUiThreadIsHeld(UiLiveness ui, bool busy)
        {
            Assert.Equal(busy, UiWaitRefusal.ReaderAnswersBusy(new HostStatus { Ui = ui }));
        }

        [Fact]
        public void AReaderWithNoStatus_DoesNotAnswerBusy()
        {
            Assert.False(UiWaitRefusal.ReaderAnswersBusy(null));
        }

        [Fact]
        public void TheLockTimeoutRefusal_KeepsItsReason()
        {
            Assert.Equal(UiWaitReason.LockHeld, new DocumentBusyException(TimeSpan.FromSeconds(30)).Reason);
        }

        [Theory]
        [InlineData(UiWaitReason.Solving, "solve")]
        [InlineData(UiWaitReason.OwnWork, "another Cordyceps operation")]
        [InlineData(UiWaitReason.Dialog, "dialog")]
        [InlineData(UiWaitReason.NotRun, "did not run the request")]
        [InlineData(UiWaitReason.Refused, "refused")]
        [InlineData(UiWaitReason.LockHeld, "held the document")]
        public void TheCauseOfAFollowUpRefusal_NamesItsReason_AndNeverSaysNothingWasDone(string reason, string phrase)
        {
            var cause = UiWaitRefusal.Cause(new DocumentBusyException(reason, "Nothing was done, so the call is safe to repeat."));
            Assert.Contains(phrase, cause);
            Assert.DoesNotContain("Nothing was done", cause);
        }

    }
}
