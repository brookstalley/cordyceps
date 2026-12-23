using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Tests for <see cref="CoalescingPoster"/>. The transport here behaves as Rhino's
    /// <c>InvokeOnUiThread</c> does on macOS: it does not return until the work has run, and each
    /// call waits on its own gate, which a test opens only after it has asserted what must hold while
    /// the post is stuck. A request that blocked would leave its task unfinished and fail the test.
    /// </summary>
    public class CoalescingPosterTests
    {
        private static readonly TimeSpan Ample = TimeSpan.FromSeconds(5);

        /// <summary>A transport that blocks each call on a gate until the test opens it.</summary>
        private sealed class GatedTransport
        {
            private readonly BlockingCollection<ManualResetEventSlim> _entered = new BlockingCollection<ManualResetEventSlim>();
            private int _calls;

            public int Calls => Volatile.Read(ref _calls);

            /// <summary>Thrown by the transport instead of running the work, for the call it names (1-based).</summary>
            public int ThrowOnCall { get; set; }

            public void Post(Action work)
            {
                var call = Interlocked.Increment(ref _calls);
                var gate = new ManualResetEventSlim(false);
                _entered.Add(gate);
                // Bounded, so a broken poster fails the test instead of hanging the suite.
                if (!gate.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("gate never opened");
                if (call == ThrowOnCall) throw new InvalidOperationException("host refused the work");
                work();
            }

            /// <summary>Wait until the next transport call is blocked on its gate, and return the gate.</summary>
            public ManualResetEventSlim NextBlocked()
            {
                Assert.True(_entered.TryTake(out var gate, Ample), "the transport was not called");
                return gate;
            }

            /// <summary>Open each gate as its call arrives, until the poster has gone idle.</summary>
            public void RunToIdle(CoalescingPoster poster)
            {
                var deadline = DateTime.UtcNow + Ample;
                while (poster.Busy)
                {
                    Assert.True(DateTime.UtcNow < deadline, "the poster did not go idle");
                    if (_entered.TryTake(out var gate, 10)) gate.Set();
                }
            }
        }

        private static void WaitIdle(CoalescingPoster poster) =>
            Assert.True(SpinWait.SpinUntil(() => !poster.Busy, Ample), "the poster did not go idle");

        [Fact]
        public void Request_ReturnsAtOnceWhileThePostIsStillWaitingForTheUiThread()
        {
            var transport = new GatedTransport();
            var poster = new CoalescingPoster(transport.Post);
            var ran = 0;

            var first = Task.Run(() => poster.Request(() => Interlocked.Increment(ref ran)));
            Assert.True(first.Wait(Ample), "the first request waited for the transport");
            var gate = transport.NextBlocked();

            // The post is stuck, as during a solve: further requests must still return at once.
            var second = Task.Run(() => poster.Request(() => Interlocked.Increment(ref ran)));
            Assert.True(second.Wait(Ample), "a request made while a post was stuck waited for it");
            Assert.False(gate.IsSet);
            Assert.Equal(0, Volatile.Read(ref ran));
            Assert.True(poster.Busy);

            gate.Set();
            transport.RunToIdle(poster);
        }

        [Fact]
        public void RequestsWhileAPostIsStuck_CoalesceIntoOneMorePostRunningTheLatestWork()
        {
            var transport = new GatedTransport();
            var poster = new CoalescingPoster(transport.Post);
            var ran = new ConcurrentQueue<int>();

            poster.Request(() => ran.Enqueue(0));
            var gate = transport.NextBlocked();

            var requests = new List<Task>();
            for (var i = 1; i <= 20; i++)
            {
                var n = i;
                requests.Add(Task.Run(() => poster.Request(() => ran.Enqueue(n))));
            }
            Assert.True(Task.WaitAll(requests.ToArray(), Ample), "a coalesced request waited");
            // The last one to be requested is the one that must run; make it unambiguous.
            poster.Request(() => ran.Enqueue(99));
            Assert.Equal(1, transport.Calls);

            gate.Set();
            transport.RunToIdle(poster);

            Assert.Equal(2, transport.Calls);
            Assert.Equal(new[] { 0, 99 }, ran.ToArray());
        }

        [Fact]
        public void ARequestDuringTheFollowUpPost_IsPostedOnceMore()
        {
            var transport = new GatedTransport();
            var poster = new CoalescingPoster(transport.Post);
            var ran = new ConcurrentQueue<string>();

            poster.Request(() => ran.Enqueue("a"));
            var first = transport.NextBlocked();
            poster.Request(() => ran.Enqueue("b"));

            first.Set();
            var second = transport.NextBlocked();
            Assert.Equal(new[] { "a" }, ran.ToArray());

            // The follow-up is stuck now; one more request is owed one more post.
            var late = Task.Run(() => poster.Request(() => ran.Enqueue("c")));
            Assert.True(late.Wait(Ample), "a request during the follow-up post waited");
            Assert.False(second.IsSet);

            second.Set();
            transport.RunToIdle(poster);

            Assert.Equal(3, transport.Calls);
            Assert.Equal(new[] { "a", "b", "c" }, ran.ToArray());
        }

        [Fact]
        public void ARequestAfterThePosterWentIdle_StartsANewPost()
        {
            var transport = new GatedTransport();
            var poster = new CoalescingPoster(transport.Post);
            var ran = 0;

            poster.Request(() => Interlocked.Increment(ref ran));
            transport.RunToIdle(poster);
            poster.Request(() => Interlocked.Increment(ref ran));
            transport.RunToIdle(poster);

            Assert.Equal(2, transport.Calls);
            Assert.Equal(2, Volatile.Read(ref ran));
        }

        [Fact]
        public void ATransportThatThrows_IsReportedAndDoesNotStopLaterPosts()
        {
            var transport = new GatedTransport { ThrowOnCall = 1 };
            var faults = new ConcurrentQueue<Exception>();
            var poster = new CoalescingPoster(transport.Post, faults.Enqueue);
            var ran = new ConcurrentQueue<string>();

            poster.Request(() => ran.Enqueue("refused"));
            var first = transport.NextBlocked();
            poster.Request(() => ran.Enqueue("after"));
            first.Set();
            transport.RunToIdle(poster);

            Assert.Single(faults);
            Assert.IsType<InvalidOperationException>(faults.ToArray()[0]);
            Assert.Equal(new[] { "after" }, ran.ToArray());

            poster.Request(() => ran.Enqueue("later"));
            transport.RunToIdle(poster);
            Assert.Equal(new[] { "after", "later" }, ran.ToArray());
        }

        [Fact]
        public void ARefusal_GoesToTheRequestsOwnHandler_FromTheBackgroundThread()
        {
            var transport = new GatedTransport { ThrowOnCall = 1 };
            var faults = new ConcurrentQueue<Exception>();
            var refusals = new ConcurrentQueue<Exception>();
            var poster = new CoalescingPoster(transport.Post, faults.Enqueue);
            var ran = 0;
            var caller = Environment.CurrentManagedThreadId;
            var refusedOn = 0;

            poster.Request(() => Interlocked.Increment(ref ran), ex => { refusedOn = Environment.CurrentManagedThreadId; refusals.Enqueue(ex); });
            // Still undecided while the transport is stuck: the request has long since returned.
            var gate = transport.NextBlocked();
            Assert.Empty(refusals);
            gate.Set();
            transport.RunToIdle(poster);

            Assert.Single(refusals);
            Assert.IsType<InvalidOperationException>(refusals.ToArray()[0]);
            Assert.NotEqual(caller, refusedOn);
            Assert.Empty(faults);
            Assert.Equal(0, Volatile.Read(ref ran));
        }

        [Fact]
        public void ARequestThatArrivesWhileTheRunnerRefuses_GetsARoundOfItsOwn()
        {
            CoalescingPoster poster = null;
            var starts = 0;
            var refused = new ConcurrentQueue<string>();
            var ran = new ConcurrentQueue<string>();
            poster = new CoalescingPoster(
                work => work(),
                startBackground: loop =>
                {
                    if (++starts == 1)
                    {
                        // Another request lands between the claim and the refusal.
                        poster.Request(() => ran.Enqueue("b"), _ => refused.Enqueue("b"));
                        throw new NotSupportedException("shutting down");
                    }
                    Task.Run(loop);
                });

            poster.Request(() => ran.Enqueue("a"), _ => refused.Enqueue("a"));
            WaitIdle(poster);

            Assert.Equal(new[] { "a" }, refused.ToArray());
            Assert.Equal(new[] { "b" }, ran.ToArray());
            Assert.Equal(2, starts);
        }

        [Fact]
        public void WorkThatThrows_IsReportedInsideTheTransportAndDoesNotStopLaterPosts()
        {
            var faults = new ConcurrentQueue<Exception>();
            var transportSawAThrow = false;
            void Transport(Action work)
            {
                try { work(); }
                catch (Exception) { transportSawAThrow = true; }
            }
            var poster = new CoalescingPoster(Transport, faults.Enqueue);
            var ran = 0;

            poster.Request(() => throw new FormatException("bad repaint"));
            WaitIdle(poster);
            poster.Request(() => Interlocked.Increment(ref ran));
            WaitIdle(poster);

            // Caught before it reaches the host's queue, where it would drop the work behind it.
            Assert.False(transportSawAThrow);
            Assert.Single(faults);
            Assert.IsType<FormatException>(faults.ToArray()[0]);
            Assert.Equal(1, Volatile.Read(ref ran));
        }

        [Fact]
        public void ABackgroundRunnerThatRefuses_LeavesThePosterIdleAndTheCallerUntouched()
        {
            var faults = new ConcurrentQueue<Exception>();
            var refuse = true;
            var ran = 0;
            var poster = new CoalescingPoster(
                work => work(),
                faults.Enqueue,
                loop => { if (refuse) throw new NotSupportedException("shutting down"); Task.Run(loop); });

            poster.Request(() => Interlocked.Increment(ref ran));
            Assert.False(poster.Busy);
            Assert.Single(faults);

            refuse = false;
            poster.Request(() => Interlocked.Increment(ref ran));
            WaitIdle(poster);
            Assert.Equal(1, Volatile.Read(ref ran));
        }

        [Fact]
        public void AFaultHandlerThatThrows_DoesNotStopLaterPosts()
        {
            var ran = 0;
            var poster = new CoalescingPoster(work => work(), _ => throw new InvalidOperationException("handler broke"));

            poster.Request(() => throw new FormatException("bad repaint"));
            WaitIdle(poster);
            poster.Request(() => Interlocked.Increment(ref ran));
            WaitIdle(poster);

            Assert.Equal(1, Volatile.Read(ref ran));
        }
    }
}
