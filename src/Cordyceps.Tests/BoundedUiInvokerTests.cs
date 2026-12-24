using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Tests for <see cref="BoundedUiInvoker"/>, with real threads: a fake UI thread that runs
    /// callbacks in order and, like Rhino's <c>InvokeOnUiThread</c> on macOS, does not let the post
    /// return until the callback has run; a transport that drops the callback, as Rhino does when a
    /// callback queued ahead of it throws; and one that runs each callback after a delay of its own.
    /// </summary>
    public class BoundedUiInvokerTests
    {
        private static readonly TimeSpan Ample = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan Bound = TimeSpan.FromMilliseconds(150);

        /// <summary>
        /// One thread that runs what is posted to it, in order. <see cref="PostAndWait"/> is the
        /// macOS transport: it returns only once the callback has run.
        /// </summary>
        private sealed class FakeUiThread : IDisposable
        {
            private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
            private int _inTransport;
            private int _mostInTransport;
            private int _posts;

            public FakeUiThread()
            {
                new Thread(() =>
                {
                    foreach (var callback in _queue.GetConsumingEnumerable())
                        callback();
                }) { IsBackground = true, Name = "fake UI thread" }.Start();
            }

            /// <summary>What a callback let escape into the transport. Must stay null.</summary>
            public Exception Escaped { get; private set; }

            public int Posts => Volatile.Read(ref _posts);

            /// <summary>The most transport calls ever in progress at once.</summary>
            public int MostInTransport => Volatile.Read(ref _mostInTransport);

            public void PostAndWait(Action callback)
            {
                Interlocked.Increment(ref _posts);
                var inside = Interlocked.Increment(ref _inTransport);
                int most;
                while (inside > (most = Volatile.Read(ref _mostInTransport))
                       && Interlocked.CompareExchange(ref _mostInTransport, inside, most) != most) { }
                try
                {
                    using var ran = new ManualResetEventSlim(false);
                    _queue.Add(() =>
                    {
                        try { callback(); }
                        catch (Exception ex) { Escaped = ex; }
                        finally { ran.Set(); }
                    });
                    if (!ran.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("the fake UI thread never ran the callback");
                }
                finally
                {
                    Interlocked.Decrement(ref _inTransport);
                }
            }

            /// <summary>Hold the UI thread, as a solve or a dialog does, until the returned gate opens.</summary>
            public ManualResetEventSlim Hold()
            {
                var gate = new ManualResetEventSlim(false);
                using var holding = new ManualResetEventSlim(false);
                _queue.Add(() => { holding.Set(); gate.Wait(TimeSpan.FromSeconds(30)); });
                Assert.True(holding.Wait(Ample), "the fake UI thread did not start holding");
                return gate;
            }

            /// <summary>
            /// Queue a hold behind whatever is queued now, without waiting for it to start: from a
            /// callback, it holds the UI thread from the moment that callback ends.
            /// </summary>
            public ManualResetEventSlim HoldNext()
            {
                var gate = new ManualResetEventSlim(false);
                _queue.Add(() => gate.Wait(TimeSpan.FromSeconds(30)));
                return gate;
            }

            /// <summary>Wait until everything posted so far has run.</summary>
            public void Drain()
            {
                using var drained = new ManualResetEventSlim(false);
                _queue.Add(drained.Set);
                Assert.True(drained.Wait(Ample), "the fake UI thread did not drain");
            }

            public void Dispose() => _queue.CompleteAdding();
        }

        private static BoundedUiInvoker Invoker(Action<Action> transport, SolverState uiWork = null, Func<HostStatus> status = null, TimeSpan? bound = null) =>
            new BoundedUiInvoker(new DocumentLock(), transport, uiWork, status, bound ?? Bound);

        private static void WaitIdle(BoundedUiInvoker invoker) =>
            Assert.True(SpinWait.SpinUntil(() => !invoker.Busy, Ample), "the post loop did not go idle");

        [Fact]
        public void Run_ReturnsTheWorksResult_FromTheUiThread()
        {
            using var ui = new FakeUiThread();
            var invoker = Invoker(ui.PostAndWait);
            int? ranOn = null;

            var result = invoker.Run(() => { ranOn = Environment.CurrentManagedThreadId; return 42; });

            Assert.Equal(42, result);
            Assert.NotEqual(Environment.CurrentManagedThreadId, ranOn);
            Assert.Null(ui.Escaped);
        }

        [Fact]
        public void WorkThatThrows_IsRethrownToTheCaller_AndNeverEscapesIntoTheTransport()
        {
            using var ui = new FakeUiThread();
            var invoker = Invoker(ui.PostAndWait);

            var ex = Assert.Throws<InvalidOperationException>(() => invoker.Run<int>(() => throw new InvalidOperationException("the work failed")));

            Assert.Equal("the work failed", ex.Message);
            Assert.Null(ui.Escaped);
            Assert.Equal(7, invoker.Run(() => 7));
        }

        [Fact]
        public void ATransportThatDropsTheWork_RefusesAtTheBound_AndTheNextCallSucceeds()
        {
            using var ui = new FakeUiThread();
            Action dropped = null;
            var dropping = true;
            var invoker = Invoker(callback =>
            {
                if (Volatile.Read(ref dropping)) { Interlocked.Exchange(ref dropped, callback); return; }
                ui.PostAndWait(callback);
            });
            var ran = 0;

            var clock = Stopwatch.StartNew();
            var refusal = Assert.Throws<DocumentBusyException>(() => invoker.Run(() => Interlocked.Increment(ref ran)));
            var took = clock.Elapsed;

            Assert.Equal(UiWaitReason.NotRun, refusal.Reason);
            Assert.Contains("took the request off its queue without running it", refusal.Message);
            Assert.InRange(took, Bound - TimeSpan.FromMilliseconds(20), Ample);
            Assert.NotNull(Volatile.Read(ref dropped));

            // The lock was released: the next call is not refused, and runs.
            Volatile.Write(ref dropping, false);
            Assert.Equal(1, invoker.Run(() => Interlocked.Increment(ref ran)));

            // The dropped callback arriving after all does nothing.
            Volatile.Read(ref dropped)();
            Assert.Equal(1, Volatile.Read(ref ran));
        }

        [Fact]
        public void ACallQueuedBehindAHeldUiThread_IsRefusedAtTheBound_WhileThePostIsStillWaiting_AndNeverRunsLater()
        {
            using var ui = new FakeUiThread();
            var state = new SolverState();
            var solving = new HostStatus { Ui = UiLiveness.Blocked, Solving = true, SolvingDocumentName = "heavy.gh", SolvingSince = DateTime.UtcNow.AddSeconds(-40) };
            var invoker = Invoker(ui.PostAndWait, state, () => solving);
            var gate = ui.Hold();
            var ran = 0;

            var refusal = Assert.Throws<DocumentBusyException>(() => invoker.Run(() => Interlocked.Increment(ref ran)));

            // The caller came back while the post was still blocked in the transport.
            Assert.Equal(1, invoker.PostsInFlight);
            Assert.Equal(UiWaitReason.Solving, refusal.Reason);
            Assert.Contains("'heavy.gh'", refusal.Message);
            Assert.False(state.UiWorkInProgress);

            gate.Set();
            ui.Drain();
            WaitIdle(invoker);
            Assert.Equal(0, Volatile.Read(ref ran));
            Assert.False(state.UiWorkInProgress);
            Assert.Null(ui.Escaped);
        }

        [Fact]
        public void CallsMadeWhileTheUiThreadIsHeld_ShareOnePostingThread_AndTheCancelledOnesAreNeverPosted()
        {
            using var ui = new FakeUiThread();
            var invoker = Invoker(ui.PostAndWait);
            var gate = ui.Hold();
            var ran = 0;

            for (int i = 0; i < 5; i++)
                Assert.Throws<DocumentBusyException>(() => invoker.Run(() => Interlocked.Increment(ref ran)));
            Assert.Equal(1, invoker.PostsInFlight);

            gate.Set();
            ui.Drain();
            WaitIdle(invoker);

            Assert.Equal(1, ui.MostInTransport);
            Assert.Equal(1, ui.Posts);
            Assert.Equal(0, Volatile.Read(ref ran));
            Assert.Equal(3, invoker.Run(() => 3));
        }

        [Fact]
        public void WorkThatHasStarted_IsWaitedFor_PastTheBound()
        {
            using var ui = new FakeUiThread();
            var invoker = Invoker(ui.PostAndWait);

            var clock = Stopwatch.StartNew();
            var result = invoker.Run(() => { Thread.Sleep(Bound + Bound + Bound); return "finished"; });

            Assert.Equal("finished", result);
            Assert.True(clock.Elapsed >= Bound + Bound + Bound);
        }

        [Fact]
        public void UiWork_IsCountedOnlyWhileTheWorkRuns_NotWhileTheCallWaitsItsTurn()
        {
            using var ui = new FakeUiThread();
            var state = new SolverState();
            var invoker = Invoker(ui.PostAndWait, state, bound: Ample);
            var gate = ui.Hold();
            bool? countedInside = null;

            var call = Task.Run(() => invoker.Run(() => { countedInside = state.UiWorkInProgress; return 0; }));
            Assert.True(SpinWait.SpinUntil(() => invoker.PostsInFlight == 1, Ample), "the call was not posted");
            Assert.False(state.UiWorkInProgress);
            Assert.False(call.IsCompleted);

            gate.Set();
            Assert.True(call.Wait(Ample), "the call did not finish once the UI thread was free");
            Assert.True(countedInside);
            Assert.False(state.UiWorkInProgress);
        }

        [Fact]
        public void ATransportThatThrows_RefusesAtOnce_AndReleasesTheLock()
        {
            using var ui = new FakeUiThread();
            var refusing = true;
            var invoker = Invoker(callback =>
            {
                if (Volatile.Read(ref refusing)) throw new InvalidOperationException("Rhino is closing");
                ui.PostAndWait(callback);
            }, bound: Ample);
            var ran = 0;

            var clock = Stopwatch.StartNew();
            var refusal = Assert.Throws<DocumentBusyException>(() => invoker.Run(() => Interlocked.Increment(ref ran)));

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "a refused post was waited out instead of answered");
            Assert.Equal(UiWaitReason.Refused, refusal.Reason);
            Assert.Contains("Rhino is closing", refusal.Message);
            Assert.Equal(0, Volatile.Read(ref ran));

            Volatile.Write(ref refusing, false);
            Assert.Equal(1, invoker.Run(() => Interlocked.Increment(ref ran)));
        }

        [Fact]
        public void ABackgroundRunnerThatRefuses_RefusesTheCall_AndALaterCallStillPosts()
        {
            using var ui = new FakeUiThread();
            var refuse = true;
            var invoker = new BoundedUiInvoker(new DocumentLock(), ui.PostAndWait, null, null, Ample, null,
                loop =>
                {
                    if (Volatile.Read(ref refuse)) throw new InvalidOperationException("no threads");
                    ThreadPool.QueueUserWorkItem(_ => loop());
                });

            var refusal = Assert.Throws<DocumentBusyException>(() => invoker.Run(() => 0));
            Assert.Equal(UiWaitReason.Refused, refusal.Reason);
            Assert.False(invoker.Busy);

            Volatile.Write(ref refuse, false);
            Assert.Equal(5, invoker.Run(() => 5));
        }

        [Fact]
        public void ACallThatNeverGetsTheLock_IsRefusedAtTheBound()
        {
            using var ui = new FakeUiThread();
            var state = new SolverState();
            var invoker = Invoker(ui.PostAndWait, state, () => state.Derive(new StatusInputs()));
            using var release = new ManualResetEventSlim(false);
            using var running = new ManualResetEventSlim(false);

            var holder = Task.Run(() => invoker.Run(() => { running.Set(); release.Wait(Ample); return 0; }));
            try
            {
                Assert.True(running.Wait(Ample), "the first call's work did not start");

                var clock = Stopwatch.StartNew();
                var refusal = Assert.Throws<DocumentBusyException>(() => invoker.Run(() => 1));
                var took = clock.Elapsed;

                Assert.Equal(UiWaitReason.OwnWork, refusal.Reason);
                Assert.InRange(took, Bound - TimeSpan.FromMilliseconds(20), Bound * 4);
            }
            finally
            {
                release.Set();
                Assert.True(holder.Wait(Ample));
            }
        }

        /// <summary>
        /// The wait for the lock and the wait for the start share one bound, so a call that waited
        /// for the lock has only what is left of it to wait for its start. Call A's work holds the
        /// lock and, as it ends, leaves the UI thread held. Call B waits for the lock, gets it half
        /// way through its bound, and posts behind the held UI thread. One budget refuses B one bound
        /// after it began; a budget for each wait would refuse it one and a half bounds after.
        /// </summary>
        [Fact]
        public void TheLockWaitAndTheStartWait_ShareOneBound()
        {
            // Long, so that thread wake-ups on a loaded machine are small beside the half bound that
            // tells one budget from two.
            var bound = TimeSpan.FromSeconds(3);
            using var ui = new FakeUiThread();
            var invoker = Invoker(ui.PostAndWait, bound: bound);
            using var runningA = new ManualResetEventSlim(false);
            using var releaseA = new ManualResetEventSlim(false);
            using var startingB = new ManualResetEventSlim(false);
            ManualResetEventSlim held = null;
            long startedB = 0;
            var ranB = 0;

            var a = Task.Run(() => invoker.Run(() =>
            {
                runningA.Set();
                releaseA.Wait(Ample);
                // Queued behind A's own callback, ahead of B's, which is posted only once A lets go of the lock.
                held = ui.HoldNext();
                return 0;
            }));
            Task<(bool Refused, TimeSpan Took)> b = null;
            try
            {
                Assert.True(runningA.Wait(Ample), "the first call's work did not start");
                b = Task.Run(() =>
                {
                    Volatile.Write(ref startedB, Stopwatch.GetTimestamp());
                    startingB.Set();
                    try
                    {
                        invoker.Run(() => Interlocked.Increment(ref ranB));
                        return (false, Stopwatch.GetElapsedTime(startedB));
                    }
                    catch (DocumentBusyException)
                    {
                        return (true, Stopwatch.GetElapsedTime(startedB));
                    }
                });
                Assert.True(startingB.Wait(Ample), "the second call did not start");

                Thread.Sleep(bound / 2);
                var lockFreedAt = Stopwatch.GetElapsedTime(Volatile.Read(ref startedB));
                releaseA.Set();
                Assert.True(a.Wait(Ample), "the first call did not end");
                Assert.True(b.Wait(bound + bound + Ample), "the second call did not end");
                var (refused, took) = b.Result;

                // Otherwise B never waited for the lock, or got it too late to have a budget left: nothing was tested.
                Assert.True(lockFreedAt < bound * 0.9, $"the lock came free {lockFreedAt} into the second call's {bound}");
                Assert.Equal(2, ui.Posts);
                Assert.True(refused, "the second call ran although the UI thread was held");
                Assert.InRange(took, bound - TimeSpan.FromMilliseconds(20), bound * 1.3);
            }
            finally
            {
                releaseA.Set();
                a.Wait(Ample);
                Volatile.Read(ref held)?.Set();
                b?.Wait(bound + bound + Ample);
            }

            ui.Drain();
            WaitIdle(invoker);
            Assert.Equal(0, Volatile.Read(ref ranB));
            Assert.Null(ui.Escaped);
        }

        /// <summary>
        /// The start-or-cancel decision under a real race: each callback runs on its own thread after
        /// a delay of its own, some well before the bound, some well after, many within a millisecond
        /// of it. For every call exactly one of "the work ran and the call returned its result" and
        /// "the call was refused and the work never ran, even once its callback arrived" holds.
        /// </summary>
        [Fact]
        public void StartAndCancel_RacingAtTheBound_AlwaysEndInExactlyOneOutcome()
        {
            const int calls = 400;
            var bound = TimeSpan.FromMilliseconds(10);
            var state = new SolverState();
            var random = new Random(185);
            var delays = new int[calls];
            for (int i = 0; i < calls; i++)
                delays[i] = i % 2 == 0 ? random.Next(0, 21) : random.Next(9, 12);

            // A call cancelled before the loop reached it is never posted, so only posted callbacks arrive.
            var posted = 0;
            var arrived = 0;
            var next = -1;
            var invoker = new BoundedUiInvoker(new DocumentLock(), callback =>
            {
                var delay = delays[Interlocked.Increment(ref next) % calls];
                Interlocked.Increment(ref posted);
                new Thread(() =>
                {
                    Thread.Sleep(delay);
                    callback();
                    Interlocked.Increment(ref arrived);
                }) { IsBackground = true }.Start();
            }, state, null, bound);

            var ran = new int[calls];
            var returned = new bool[calls];
            var refused = new bool[calls];
            for (int i = 0; i < calls; i++)
            {
                var call = i;
                try
                {
                    returned[call] = invoker.Run(() => { Interlocked.Increment(ref ran[call]); return call; }) == call;
                }
                catch (DocumentBusyException)
                {
                    refused[call] = true;
                }
            }

            WaitIdle(invoker);
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref arrived) == Volatile.Read(ref posted), Ample), "not every posted callback arrived");
            int ranCount = 0, refusedCount = 0;
            for (int i = 0; i < calls; i++)
            {
                Assert.True(returned[i] ^ refused[i], $"call {i} both returned and was refused, or neither");
                Assert.Equal(returned[i] ? 1 : 0, ran[i]);
                if (returned[i]) ranCount++; else refusedCount++;
            }
            Assert.False(state.UiWorkInProgress);

            // Both sides of the race were exercised, or the test proved nothing.
            Assert.True(ranCount > 0, "no call ran");
            Assert.True(refusedCount > 0, "no call was refused");
        }

        [Fact]
        public void TheDefaultBound_IsPastTheHeartbeatsStaleWindow_AndUnderAClientsMinute()
        {
            Assert.Equal(TimeSpan.FromSeconds(30), BoundedUiInvoker.DefaultStartBound);
            Assert.True(BoundedUiInvoker.DefaultStartBound > SolverState.DefaultHeartbeatStaleAfter + SolverState.DefaultHeartbeatStaleAfter);
            Assert.True(BoundedUiInvoker.DefaultStartBound < TimeSpan.FromSeconds(60));
        }
    }
}
