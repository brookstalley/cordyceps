using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Unit tests for <see cref="SolverState"/> — the cached liveness state that lets an MCP caller
    /// tell a busy solver from a dead bridge without ever marshaling to the Rhino UI thread.
    ///
    /// <para>The clock is injected in every test so staleness is exact rather than timing-dependent
    /// (the suite disables parallelization precisely because wall-clock tests flake).</para>
    /// </summary>
    public class SolverStateTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 8, 21, 12, 0, 0, DateTimeKind.Utc);
        private static readonly TimeSpan Stale = TimeSpan.FromSeconds(5);

        /// <summary>A clock the test advances by hand.</summary>
        private sealed class FakeClock
        {
            public DateTime Now = T0;
            public DateTime Read() => Now;
            public void Advance(TimeSpan by) => Now += by;
        }

        private static SolverState NewState(FakeClock clock) =>
            new SolverState(clock.Read, Stale);

        // ---------------------------------------------------------------- solve transitions

        [Fact]
        public void NewState_IsIdle_WithNoHeartbeat()
        {
            var state = NewState(new FakeClock());

            Assert.False(state.AnySolving);
            Assert.Equal(0, state.SolvingCount);
            Assert.Null(state.ActiveSolve);
            Assert.Null(state.LastHeartbeatUtc);
            Assert.Null(state.ActiveDocument);
        }

        [Fact]
        public void BeginSolution_MarksThatDocumentSolving()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "wall-study.gh");

            Assert.True(state.AnySolving);
            Assert.True(state.IsSolving(doc));
            Assert.False(state.IsSolving(Guid.NewGuid()));
            Assert.Equal("wall-study.gh", state.ActiveSolve.DocumentName);
            Assert.Equal(T0, state.ActiveSolve.StartedUtc);
        }

        [Fact]
        public void EndSolution_ClearsThatDocument()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc);

            Assert.False(state.AnySolving);
            Assert.False(state.IsSolving(doc));
            Assert.Null(state.ActiveSolve);
        }

        [Fact]
        public void EndSolution_ForUnknownDocument_IsNoOp()
        {
            // A missed SolutionStart must not make the matching SolutionEnd throw on the UI thread.
            var state = NewState(new FakeClock());

            state.EndSolution(Guid.NewGuid());

            Assert.False(state.AnySolving);
        }

        [Fact]
        public void EndSolution_Twice_IsNoOp()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc);
            state.EndSolution(doc);

            Assert.False(state.AnySolving);
        }

        [Fact]
        public void BeginSolution_Reentrant_KeepsOriginalStartTime()
        {
            // solving_since must report how long the caller has been waiting, so a re-raised or
            // nested start event must not restart the clock.
            var clock = new FakeClock();
            var state = NewState(clock);
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            clock.Advance(TimeSpan.FromSeconds(30));
            state.BeginSolution(doc, "a.gh");

            Assert.Equal(T0, state.ActiveSolve.StartedUtc);
        }

        [Fact]
        public void BeginSolution_Reentrant_WithNullName_KeepsKnownName()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "named.gh");
            state.BeginSolution(doc, null);

            Assert.Equal("named.gh", state.ActiveSolve.DocumentName);
        }

        [Fact]
        public void ActiveSolve_WithTwoDocuments_ReportsTheEarliestStarted()
        {
            // The caller has been waiting longest on the oldest solve, so that is the one to name.
            var clock = new FakeClock();
            var state = NewState(clock);
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();

            state.BeginSolution(first, "first.gh");
            clock.Advance(TimeSpan.FromSeconds(10));
            state.BeginSolution(second, "second.gh");

            Assert.Equal(2, state.SolvingCount);
            Assert.Equal("first.gh", state.ActiveSolve.DocumentName);

            state.EndSolution(first);
            Assert.Equal("second.gh", state.ActiveSolve.DocumentName);
        }

        [Fact]
        public void ForgetDocument_ClearsSolveAndCachedIdentity()
        {
            // A document closed mid-solve never raises SolutionEnd; without this it would read as
            // solving forever.
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.Heartbeat(doc, "closing.gh");
            state.BeginSolution(doc, "closing.gh");
            state.ForgetDocument(doc);

            Assert.False(state.AnySolving);
            Assert.Null(state.ActiveDocument);
        }

        [Fact]
        public void ForgetDocument_LeavesADifferentDocumentsIdentityAlone()
        {
            var state = NewState(new FakeClock());
            var kept = Guid.NewGuid();

            state.Heartbeat(kept, "kept.gh");
            state.ForgetDocument(Guid.NewGuid());

            Assert.Equal("kept.gh", state.ActiveDocument.DocumentName);
        }

        // ---------------------------------------------------------------- the last-solve record

        [Fact]
        public void LastSolve_BeforeAnyEnd_IsNull_AndNotAborted()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");

            Assert.Null(state.LastSolve(doc));
            Assert.False(state.LastSolutionAborted(doc));
        }

        [Fact]
        public void EndSolution_AdvancesTheGenerationOncePerEnd()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            clock.Advance(TimeSpan.FromSeconds(2));
            state.EndSolution(doc, TimeSpan.FromSeconds(2));
            Assert.Equal(1, state.LastSolve(doc).Generation);
            Assert.Equal(TimeSpan.FromSeconds(2), state.LastSolve(doc).Span);

            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc);
            Assert.Equal(2, state.LastSolve(doc).Generation);
            Assert.Null(state.LastSolve(doc).Span);
        }

        [Fact]
        public void EndSolution_WithoutASeenStart_StillAdvancesTheGeneration()
        {
            // Grasshopper raised the end, so a solve finished; a waiter must not miss it because the
            // start went unrecorded.
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.EndSolution(doc);

            Assert.Equal(1, state.LastSolve(doc).Generation);
            Assert.False(state.IsSolving(doc));
        }

        [Fact]
        public void NestedBeginEnd_KeepsTheStartTime_AndOnlyTheOutermostEndCounts()
        {
            // A solution started inside another deepens the solve; the inner end must neither
            // clear "solving" nor publish a generation a waiter could take for the outer solve.
            var clock = new FakeClock();
            var state = NewState(clock);
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            clock.Advance(TimeSpan.FromSeconds(5));
            state.BeginSolution(doc, "a.gh");
            Assert.Equal(T0, state.ActiveSolve.StartedUtc);
            Assert.Equal(2, state.ActiveSolve.Depth);

            state.EndSolution(doc, TimeSpan.FromSeconds(1), aborted: true);
            Assert.True(state.IsSolving(doc));
            Assert.Equal(1, state.ActiveSolve.Depth);
            Assert.Equal(T0, state.ActiveSolve.StartedUtc);
            Assert.Null(state.LastSolve(doc));

            state.EndSolution(doc, TimeSpan.FromSeconds(6), aborted: false);
            Assert.False(state.IsSolving(doc));
            Assert.Equal(1, state.LastSolve(doc).Generation);
            // The record describes the outermost solve, not the inner one.
            Assert.Equal(TimeSpan.FromSeconds(6), state.LastSolve(doc).Span);
            Assert.False(state.LastSolve(doc).Aborted);
        }

        [Fact]
        public void NestedSolve_DoesNotAnswerATicket_UntilTheOutermostEnd()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();
            var ticket = state.TakeTicket(doc);

            state.BeginSolution(doc, "a.gh");
            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc);
            Assert.False(SolveWait.IsAnswered(ticket, state.Observe(doc)));

            state.EndSolution(doc);
            Assert.True(SolveWait.IsAnswered(ticket, state.Observe(doc)));
        }

        [Fact]
        public void ExtraEndAfterTheDepthReachesZero_IsAnUnmatchedEnd_AndStillCounts()
        {
            // An end with no open start is a solve whose start went unseen (the watcher attached
            // mid-solve); it never drives the depth negative or leaves the document solving.
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc);
            state.EndSolution(doc);
            Assert.False(state.IsSolving(doc));
            Assert.Equal(2, state.LastSolve(doc).Generation);

            // A later solve starts from depth one again: a single end finishes it.
            state.BeginSolution(doc, "a.gh");
            Assert.Equal(1, state.ActiveSolve.Depth);
            state.EndSolution(doc);
            Assert.False(state.IsSolving(doc));
            Assert.Equal(3, state.LastSolve(doc).Generation);
        }

        [Fact]
        public void ForgetDocument_MidNestedSolve_ClearsTheWholeDepth()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            state.BeginSolution(doc, "a.gh");
            state.ForgetDocument(doc);

            Assert.False(state.IsSolving(doc));
            state.BeginSolution(doc, "a.gh");
            Assert.Equal(1, state.ActiveSolve.Depth);
        }

        [Fact]
        public void AbortedFlag_RoundTrips_AndTheNextSolveReplacesIt()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc, TimeSpan.FromSeconds(1), aborted: true);
            Assert.True(state.LastSolve(doc).Aborted);
            Assert.True(state.LastSolutionAborted(doc));

            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc, TimeSpan.FromSeconds(1), aborted: false);
            Assert.False(state.LastSolutionAborted(doc));
        }

        [Fact]
        public void AbortedFlag_IsPerDocument()
        {
            var state = NewState(new FakeClock());
            var aborted = Guid.NewGuid();
            var finished = Guid.NewGuid();

            state.EndSolution(aborted, aborted: true);
            state.EndSolution(finished);

            Assert.True(state.LastSolutionAborted(aborted));
            Assert.False(state.LastSolutionAborted(finished));
        }

        [Fact]
        public void ForgetDocument_ClearsTheRecord_AndObserveReportsUntracked()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.EndSolution(doc, aborted: true);
            state.ForgetDocument(doc);

            Assert.Null(state.LastSolve(doc));
            Assert.False(state.LastSolutionAborted(doc));
            Assert.False(state.Observe(doc).Tracked);
        }

        [Fact]
        public void TakeTicket_StartsTracking_AtTheCurrentGeneration()
        {
            var state = NewState(new FakeClock());
            var fresh = Guid.NewGuid();
            var solvedTwice = Guid.NewGuid();
            state.EndSolution(solvedTwice);
            state.EndSolution(solvedTwice);

            var freshTicket = state.TakeTicket(fresh);
            var solvedTicket = state.TakeTicket(solvedTwice);

            Assert.Equal(fresh, freshTicket.DocumentId);
            Assert.Equal(0, freshTicket.Generation);
            Assert.True(state.Observe(fresh).Tracked);
            Assert.Equal(2, solvedTicket.Generation);
        }

        [Fact]
        public void TakeTicket_WhileSolving_IsNotAnsweredByTheSolveAlreadyRunning()
        {
            // The running solve began before the expiry the ticket stands for; only the solve after
            // it answers.
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.BeginSolution(doc, "a.gh");
            var ticket = state.TakeTicket(doc);
            state.EndSolution(doc);

            Assert.False(SolveWait.IsAnswered(ticket, state.Observe(doc)));

            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc);

            Assert.True(SolveWait.IsAnswered(ticket, state.Observe(doc)));
        }

        [Fact]
        public void Observe_ReportsRecordAndSolvingTogether()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();
            state.EndSolution(doc);
            state.BeginSolution(doc, "a.gh");

            var reading = state.Observe(doc);

            Assert.True(reading.Tracked);
            Assert.Equal(1, reading.Record.Generation);
            Assert.True(reading.Solving);
        }

        /// <summary>
        /// Runs another thread's work at a chosen point: the n-th time the state looks a document up.
        /// Every access to the shared state starts by hashing the document's id, so counting those
        /// visits each point where another thread could step in.
        /// </summary>
        private sealed class Interleaver : IEqualityComparer<Guid>
        {
            private Action _work;
            private int _countdown;

            /// <summary>Run <paramref name="work"/> at the <paramref name="n"/>-th lookup from now, counted from 1.</summary>
            public void At(int n, Action work)
            {
                _countdown = n;
                _work = work;
            }

            /// <summary>The work has not run: there were fewer lookups than asked for.</summary>
            public bool Waiting => _work != null;

            public bool Equals(Guid x, Guid y) => x == y;

            public int GetHashCode(Guid id)
            {
                if (_work != null && --_countdown == 0)
                {
                    var work = _work;
                    _work = null;
                    work();
                }
                return id.GetHashCode();
            }
        }

        /// <summary>A document that has finished one solve and is in the middle of its second.</summary>
        private static (SolverState State, Interleaver Threads, Guid Doc) InItsSecondSolve()
        {
            var threads = new Interleaver();
            var state = new SolverState(documentIds: threads);
            var doc = Guid.NewGuid();
            state.BeginSolution(doc, "a.gh");
            state.EndSolution(doc);
            state.BeginSolution(doc, "a.gh");
            return (state, threads, doc);
        }

        // "Generation 1, not solving" was never true once the second solve began. A waiter that reads
        // it takes the first solve's outcome for the second's.
        private static void AssertBeforeOrAfterTheSecondSolveEnded(SolveObservation reading, int point) =>
            Assert.True(reading.Record.Generation == (reading.Solving ? 1 : 2),
                $"stepping in at lookup {point}: generation {reading.Record.Generation}, solving {reading.Solving}");

        [Fact]
        public void Observe_ASolveEndingAtAnyPointOfTheReading_IsSeenWholeOrNotAtAll()
        {
            int point = 0;
            while (true)
            {
                var (state, threads, doc) = InItsSecondSolve();
                threads.At(++point, () => state.EndSolution(doc));
                var reading = state.Observe(doc);
                if (threads.Waiting) break;
                AssertBeforeOrAfterTheSecondSolveEnded(reading, point);
            }
            Assert.True(point > 1, "no lookup was interrupted, so nothing was tested");
        }

        [Fact]
        public void EndSolution_ReadAtAnyPointOfTheUpdate_IsSeenWholeOrNotAtAll()
        {
            int point = 0;
            while (true)
            {
                var (state, threads, doc) = InItsSecondSolve();
                SolveObservation reading = null;
                threads.At(++point, () => reading = state.Observe(doc));
                state.EndSolution(doc);
                if (threads.Waiting) break;
                AssertBeforeOrAfterTheSecondSolveEnded(reading, point);
            }
            Assert.True(point > 1, "no lookup was interrupted, so nothing was tested");
        }

        // ---------------------------------------------------------------- heartbeat staleness

        [Fact]
        public void Classify_WithNoStamp_IsUnknown()
        {
            Assert.Equal(UiLiveness.Unknown, SolverState.Classify(null, T0, Stale));
        }

        [Fact]
        public void Classify_JustStamped_IsResponsive()
        {
            Assert.Equal(UiLiveness.Responsive, SolverState.Classify(T0, T0, Stale));
        }

        [Fact]
        public void Classify_ExactlyAtTheWindow_IsStillResponsive()
        {
            // The boundary is exclusive: "not older than the window" counts as fresh.
            Assert.Equal(UiLiveness.Responsive, SolverState.Classify(T0, T0 + Stale, Stale));
        }

        [Fact]
        public void Classify_PastTheWindow_IsBlocked()
        {
            Assert.Equal(UiLiveness.Blocked,
                SolverState.Classify(T0, T0 + Stale + TimeSpan.FromMilliseconds(1), Stale));
        }

        [Fact]
        public void Classify_StampFromTheFuture_IsResponsive()
        {
            // A clock adjustment must not read as a wildly blocked UI.
            Assert.Equal(UiLiveness.Responsive, SolverState.Classify(T0 + TimeSpan.FromMinutes(1), T0, Stale));
        }

        [Fact]
        public void Heartbeat_StampsTheInjectedClock()
        {
            var clock = new FakeClock();
            var state = NewState(clock);

            clock.Advance(TimeSpan.FromSeconds(7));
            state.Heartbeat();

            Assert.Equal(T0 + TimeSpan.FromSeconds(7), state.LastHeartbeatUtc);
        }

        [Fact]
        public void Heartbeat_WithDocument_CachesIdentityForTheOffThreadReader()
        {
            var state = NewState(new FakeClock());
            var doc = Guid.NewGuid();

            state.Heartbeat(doc, "focused.gh", "/work/focused.gh");

            Assert.Equal("/work/focused.gh", state.Derive(new StatusInputs()).DocumentPath);
            Assert.Equal(doc, state.ActiveDocument.DocumentId);
            Assert.Equal("focused.gh", state.ActiveDocument.DocumentName);
            Assert.Equal(T0, state.LastHeartbeatUtc);
        }

        // ---------------------------------------------------------------- modal inference table

        // The whole point of the heartbeat: heartbeat x solve determines whether an agent should
        // wait or fetch a human. Exhaustive over {Unknown, Responsive, Blocked} x {idle, solving}.

        [Fact]
        public void Derive_Unknown_Idle_IsNotModalAndNotHealthy()
        {
            var state = NewState(new FakeClock());

            var status = state.Derive(new StatusInputs());

            Assert.Equal(UiLiveness.Unknown, status.Ui);
            Assert.False(status.ModalInferred);
            Assert.False(status.Solving);
            Assert.False(status.IsHealthy);
            Assert.Null(status.HeartbeatAgeMs);
            Assert.Contains("unknown", status.Hint, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Derive_Unknown_Solving_IsNotModal()
        {
            // Never having heard from the UI thread is not evidence of a dialog.
            var state = NewState(new FakeClock());
            state.BeginSolution(Guid.NewGuid(), "a.gh");

            var status = state.Derive(new StatusInputs());

            Assert.Equal(UiLiveness.Unknown, status.Ui);
            Assert.False(status.ModalInferred);
            Assert.True(status.Solving);
        }

        [Fact]
        public void Derive_Responsive_Idle_IsHealthy()
        {
            var state = NewState(new FakeClock());
            state.Heartbeat();

            var status = state.Derive(new StatusInputs());

            Assert.Equal(UiLiveness.Responsive, status.Ui);
            Assert.False(status.ModalInferred);
            Assert.False(status.Solving);
            Assert.True(status.IsHealthy);
            Assert.Equal(0, status.HeartbeatAgeMs);
            Assert.Contains("Healthy", status.Hint);
        }

        [Fact]
        public void Derive_Responsive_Solving_SaysABusyRefusalIsExpected_AndWhenReadsAreRefused()
        {
            var clock = new FakeClock();
            // Not the default, so the hint is seen to name this state's own threshold.
            var state = new SolverState(clock.Read, TimeSpan.FromSeconds(7));
            state.Heartbeat();
            state.BeginSolution(Guid.NewGuid(), "quick.gh");
            clock.Advance(TimeSpan.FromSeconds(1));

            var status = state.Derive(new StatusInputs());
            Assert.Equal(UiLiveness.Responsive, status.Ui);
            var hint = status.Hint;

            // The window before the heartbeat goes stale: a recompute refused now must not read as a tool error.
            Assert.Contains("'quick.gh'", hint);
            Assert.Contains("refused as busy now is expected, not a tool error", hint);
            Assert.Contains("Poll gh_inspect(action='connection') until solving is false", hint);
            Assert.Contains("(outline, tree, status)", hint);
            Assert.Contains("held for 7s", hint);
            Assert.DoesNotContain("Healthy", hint);
        }

        [Fact]
        public void BuildHint_Responsive_Solving_NamesTheDefaultThreshold_WhenGivenNone()
        {
            var hint = SolverState.BuildHint(new HostStatus { Ui = UiLiveness.Responsive, Solving = true });
            Assert.Contains("held for 5s", hint);
        }

        [Fact]
        public void Derive_Responsive_Solving_IsBusyButNotBlocked()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();
            state.BeginSolution(Guid.NewGuid(), "quick.gh");
            clock.Advance(TimeSpan.FromSeconds(1));

            var status = state.Derive(new StatusInputs());

            Assert.Equal(UiLiveness.Responsive, status.Ui);
            Assert.False(status.ModalInferred);
            Assert.True(status.Solving);
            Assert.False(status.IsHealthy);
            Assert.Contains("solving", status.Hint, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("quick.gh", status.SolvingDocumentName);
        }

        [Fact]
        public void Derive_Blocked_Solving_SaysBusyWait_NotModal()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();
            state.BeginSolution(Guid.NewGuid(), "heavy.gh");
            clock.Advance(TimeSpan.FromMinutes(3));

            var status = state.Derive(new StatusInputs());

            Assert.Equal(UiLiveness.Blocked, status.Ui);
            Assert.False(status.ModalInferred);
            Assert.True(status.Solving);
            Assert.Equal(T0, status.SolvingSince);
            Assert.Contains("Wait and retry", status.Hint);
            Assert.Contains("heavy.gh", status.Hint);
        }

        [Fact]
        public void Derive_Blocked_Idle_InfersAModalNeedingAHuman()
        {
            // The key inference: nothing else holds the UI thread this long, and only a human can
            // clear a modal dialog.
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();
            clock.Advance(TimeSpan.FromSeconds(30));

            var status = state.Derive(new StatusInputs());

            Assert.Equal(UiLiveness.Blocked, status.Ui);
            Assert.True(status.ModalInferred);
            Assert.False(status.Solving);
            Assert.False(status.IsHealthy);
            Assert.Equal(30000, status.HeartbeatAgeMs);
            Assert.Contains("modal dialog", status.Hint);
            Assert.Contains("human", status.Hint);
        }

        /// <summary>
        /// A long Cordyceps operation must NOT be reported as a modal dialog.
        ///
        /// <para>Tool bodies run on the Rhino UI thread, so a large bake, a viewport capture or a
        /// big save starves the heartbeat in exactly the same way a dialog does. Reporting a dialog
        /// here is not a cosmetic slip: the hint tells the caller to stop and fetch a human, and
        /// both the status action and recompute refuse while it stands — so a healthy session doing
        /// exactly what it was asked would be told to halt and wait for someone who is not coming.
        /// </para>
        /// </summary>
        [Fact]
        public void Derive_OwnUiWork_IsNotMistakenForAModalDialog()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();

            state.BeginUiWork();
            clock.Advance(TimeSpan.FromSeconds(30));

            var status = state.Derive(new StatusInputs());

            // The UI thread genuinely is not responding — that part is honest.
            Assert.Equal(UiLiveness.Blocked, status.Ui);
            Assert.True(status.UiWorkInProgress);
            // But the cause is known, so no human is summoned.
            Assert.False(status.ModalInferred);
            Assert.DoesNotContain("modal dialog", status.Hint);
            Assert.Contains("Cordyceps operation", status.Hint);
        }

        /// <summary>
        /// Our own work holding the UI thread past the bound may be a dialog Grasshopper raised
        /// inside it (an "undo failed" assert during a rollback), which modal inference cannot see
        /// while we hold the thread. The hint says so, and still does not claim a modal.
        /// </summary>
        [Fact]
        public void Derive_OwnUiWork_PastTheBound_SaysADialogMayBeWaitingForAHuman()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();

            state.BeginUiWork();
            clock.Advance(SolverState.UiWorkDialogSuspectedAfter + TimeSpan.FromSeconds(1));

            var status = state.Derive(new StatusInputs());

            Assert.True(status.UiWorkInProgress);
            Assert.False(status.ModalInferred);
            Assert.Contains("dialog may be open", status.Hint);
            Assert.Contains("human", status.Hint);
            Assert.DoesNotContain("Wait for it to finish", status.Hint);
        }

        /// <summary>At the bound itself the hold is still read as our own work.</summary>
        [Fact]
        public void Derive_OwnUiWork_AtTheBound_IsStillOurOwnWork()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();

            state.BeginUiWork();
            clock.Advance(SolverState.UiWorkDialogSuspectedAfter);

            var status = state.Derive(new StatusInputs());

            Assert.Contains("Wait for it to finish", status.Hint);
            Assert.DoesNotContain("dialog", status.Hint);
        }

        /// <summary>
        /// A call that has only just begun, queued behind a dialog that has held the UI thread for
        /// minutes: the bound is the thread's silence, not the call's age, so the hint names the
        /// dialog at once instead of telling the caller to wait out another minute.
        /// </summary>
        [Fact]
        public void Derive_OwnUiWork_QueuedBehindALongSilence_SaysADialogMayBeWaiting()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();
            clock.Advance(TimeSpan.FromMinutes(5));

            state.BeginUiWork();
            clock.Advance(TimeSpan.FromSeconds(1));

            var status = state.Derive(new StatusInputs());

            Assert.False(status.ModalInferred);
            Assert.Contains("dialog may be open", status.Hint);
        }

        /// <summary>Once our own work finishes, a still-stale heartbeat does mean a dialog again.</summary>
        [Fact]
        public void Derive_ModalInference_ResumesAfterOwnUiWorkEnds()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();

            state.BeginUiWork();
            clock.Advance(TimeSpan.FromSeconds(30));
            Assert.False(state.Derive(new StatusInputs()).ModalInferred);

            state.EndUiWork();

            Assert.True(state.Derive(new StatusInputs()).ModalInferred);
        }

        /// <summary>
        /// Concurrent handlers each marshal independently, so the counter is a depth: the FIRST to
        /// finish must not clear the flag while the second is still holding the UI thread.
        /// </summary>
        [Fact]
        public void Derive_UiWork_NestsByDepth()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();
            clock.Advance(TimeSpan.FromSeconds(30));

            state.BeginUiWork();
            state.BeginUiWork();
            state.EndUiWork();

            Assert.True(state.Derive(new StatusInputs()).UiWorkInProgress);
            Assert.False(state.Derive(new StatusInputs()).ModalInferred);

            state.EndUiWork();

            Assert.False(state.Derive(new StatusInputs()).UiWorkInProgress);
            Assert.True(state.Derive(new StatusInputs()).ModalInferred);
        }

        /// <summary>
        /// An unbalanced EndUiWork must not drive the depth negative — a negative depth would take
        /// several later BeginUiWork calls just to climb back to zero, silently suppressing modal
        /// inference for the rest of the session.
        /// </summary>
        [Fact]
        public void Derive_UnbalancedEndUiWork_DoesNotGoNegative()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();
            clock.Advance(TimeSpan.FromSeconds(30));

            state.EndUiWork();
            state.EndUiWork();

            state.BeginUiWork();
            Assert.True(state.Derive(new StatusInputs()).UiWorkInProgress);

            state.EndUiWork();
            Assert.False(state.Derive(new StatusInputs()).UiWorkInProgress);
            Assert.True(state.Derive(new StatusInputs()).ModalInferred);
        }

        /// <summary>A running solve still explains a blocked UI, with or without our own work.</summary>
        [Fact]
        public void Derive_SolvingStillSuppressesModalInference_EvenWithOwnUiWork()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();
            state.BeginSolution(Guid.NewGuid(), "wall-study.gh");

            state.BeginUiWork();
            clock.Advance(TimeSpan.FromSeconds(30));

            var status = state.Derive(new StatusInputs());

            Assert.True(status.Solving);
            Assert.False(status.ModalInferred);
        }

        [Fact]
        public void Derive_ModalInference_ClearsWhenTheUiRecovers()
        {
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat();
            clock.Advance(TimeSpan.FromSeconds(30));
            Assert.True(state.Derive(new StatusInputs()).ModalInferred);

            state.Heartbeat();

            Assert.False(state.Derive(new StatusInputs()).ModalInferred);
        }

        // ---------------------------------------------------------------- derived payload

        [Fact]
        public void Derive_ReportsTheFocusedAndSolvingDocumentsSeparately()
        {
            // Several definitions share one UI thread: a solve in a file the agent is not touching
            // still blocks it, and naming the wrong file would send it looking in the wrong place.
            var state = NewState(new FakeClock());
            var focused = Guid.NewGuid();
            var solving = Guid.NewGuid();

            state.Heartbeat(focused, "focused.gh");
            state.BeginSolution(solving, "solving.gh");

            var status = state.Derive(new StatusInputs());

            Assert.Equal("focused.gh", status.DocumentName);
            Assert.Equal(focused, status.DocumentId);
            Assert.Equal("solving.gh", status.SolvingDocumentName);
            Assert.Equal(solving, status.SolvingDocumentId);
        }

        [Fact]
        public void Derive_BeforeAnyHeartbeat_FallsBackToTheSolvingDocumentName()
        {
            // The name must never be blank when something is known.
            var state = NewState(new FakeClock());
            var solving = Guid.NewGuid();

            state.BeginSolution(solving, "solving.gh");

            var status = state.Derive(new StatusInputs());

            Assert.Equal("solving.gh", status.DocumentName);
            Assert.Equal(solving, status.DocumentId);
        }

        [Fact]
        public void Derive_WhenIdle_HasNoSolvingDocument()
        {
            var state = NewState(new FakeClock());
            state.Heartbeat(Guid.NewGuid(), "focused.gh");

            var status = state.Derive(new StatusInputs());

            Assert.Null(status.SolvingDocumentName);
            Assert.Null(status.SolvingDocumentId);
        }

        [Fact]
        public void Derive_ASolveInAnUnfocusedDocument_StillReadsAsBusy_NotAsAModal()
        {
            // The regression that motivates watching every open document rather than only the
            // bridge's own: an unrecorded solve elsewhere would look like a modal dialog and send
            // an agent to fetch a human for nothing.
            var clock = new FakeClock();
            var state = NewState(clock);
            state.Heartbeat(Guid.NewGuid(), "focused.gh");
            state.BeginSolution(Guid.NewGuid(), "other.gh");
            clock.Advance(TimeSpan.FromMinutes(2));

            var status = state.Derive(new StatusInputs());

            Assert.Equal(UiLiveness.Blocked, status.Ui);
            Assert.True(status.Solving);
            Assert.False(status.ModalInferred);
            Assert.Contains("other.gh", status.Hint);
        }

        [Fact]
        public void Derive_WhenIdle_ReportsTheFocusedDocument()
        {
            var state = NewState(new FakeClock());
            var focused = Guid.NewGuid();

            state.Heartbeat(focused, "focused.gh");

            var status = state.Derive(new StatusInputs());

            Assert.Equal("focused.gh", status.DocumentName);
            Assert.Equal(focused, status.DocumentId);
        }

        [Fact]
        public void Derive_CarriesTheServerCountersThrough()
        {
            var state = NewState(new FakeClock());

            var status = state.Derive(new StatusInputs
            {
                ServerListening = true,
                Port = 26929,
                InFlightRequests = 3,
                UptimeSeconds = 1234,
                CommandCount = 42,
            });

            Assert.True(status.RhinoAlive);
            Assert.True(status.ServerListening);
            Assert.Equal(26929, status.Port);
            Assert.Equal(3, status.InFlightRequests);
            Assert.Equal(1234, status.UptimeSeconds);
            Assert.Equal(42, status.CommandCount);
        }

        [Fact]
        public void Derive_WithNullInputs_DoesNotThrow()
        {
            var state = NewState(new FakeClock());

            var status = state.Derive(null);

            Assert.False(status.ServerListening);
            Assert.NotNull(status.Hint);
        }

        // ---------------------------------------------------------------- server snapshot

        [Fact]
        public void Derive_OutsideARequest_ReportsNoServer()
        {
            // No server to report, whatever is running: not a crash, and not a guess.
            var state = NewState(new FakeClock());

            Assert.False(state.ServerSnapshot().ServerListening);
            Assert.Equal(0, state.ServerSnapshot().Port);

            var status = state.Derive();
            Assert.False(status.ServerListening);
            Assert.Equal(0, status.Port);
        }

        [Fact]
        public void ServeRequest_IsReadBackByTheNoArgDerive()
        {
            var state = NewState(new FakeClock());
            using var serving = state.ServeRequest(() => new StatusInputs
            {
                ServerListening = true,
                Port = 26929,
                InFlightRequests = 2,
                CommandCount = 11,
            });

            var status = state.Derive();

            Assert.True(status.ServerListening);
            Assert.Equal(26929, status.Port);
            Assert.Equal(2, status.InFlightRequests);
            Assert.Equal(11, status.CommandCount);
        }

        [Fact]
        public void ServeRequest_IsReadEachTime_NotCached()
        {
            // A request that outlives its server's stop reports the server as it is now.
            var state = NewState(new FakeClock());
            var listening = true;
            using var serving = state.ServeRequest(() => new StatusInputs { ServerListening = listening, Port = 26929 });

            Assert.True(state.Derive().ServerListening);
            listening = false;
            Assert.False(state.Derive().ServerListening);
            Assert.Equal(26929, state.Derive().Port);
        }

        [Fact]
        public void ServeRequest_EndsWithItsScope()
        {
            var state = NewState(new FakeClock());

            using (state.ServeRequest(Server(26929)))
            {
                using (state.ServeRequest(Server(26930)))
                    Assert.Equal(26930, state.Derive().Port);
                Assert.Equal(26929, state.Derive().Port);
            }

            Assert.False(state.Derive().ServerListening);
            Assert.Equal(0, state.Derive().Port);
        }

        [Fact]
        public async Task ServeRequest_ConcurrentRequestsOnTwoServers_EachReportItsOwn()
        {
            // Both requests are inside their scope at once, and each reads again after an await
            // that resumes on whatever pool thread is free.
            var state = new SolverState();
            var bothInside = new CountdownEvent(2);
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<(int before, int after)> Handle(Func<StatusInputs> server)
            {
                using (state.ServeRequest(server))
                {
                    var before = state.Derive().Port;
                    bothInside.Signal();
                    await resume.Task.ConfigureAwait(false);
                    return (before, state.Derive().Port);
                }
            }

            var onFirst = Task.Run(() => Handle(Server(26929)));
            var onSecond = Task.Run(() => Handle(Server(26930)));
            Assert.True(bothInside.Wait(TimeSpan.FromSeconds(30)));
            // Neither request's server is visible from outside them.
            Assert.False(state.Derive().ServerListening);
            resume.SetResult();

            Assert.Equal((26929, 26929), await onFirst.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal((26930, 26930), await onSecond.WaitAsync(TimeSpan.FromSeconds(30)));
        }

        [Fact]
        public void ServeRequest_SurvivesAMarshalToAThreadThatDoesNotSeeIt()
        {
            // The host marshal: the worker blocks while another thread, which does not carry the
            // request, runs the work. A status derived there by mistake reports no server, which
            // shows with a single bridge; the worker still reports its own.
            var state = new SolverState();

            using (state.ServeRequest(Server(26929)))
            {
                HostStatus seenInside = null;
                var ui = new Thread(() => seenInside = state.Derive());
                ui.UnsafeStart(); // no execution context, like a message posted to the UI thread
                Assert.True(ui.Join(TimeSpan.FromSeconds(30)));

                Assert.False(seenInside.ServerListening);
                Assert.Equal(0, seenInside.Port);
                Assert.Equal(26929, state.Derive().Port);
            }
        }

        /// <summary>The counters of a listening server on <paramref name="port"/>.</summary>
        private static Func<StatusInputs> Server(int port)
            => () => new StatusInputs { ServerListening = true, Port = port };

        // ---------------------------------------------------------------- concurrency

        [Fact]
        public async Task BeginEnd_ConcurrentAcrossTwoDocuments_LeavesConsistentState()
        {
            // The UI thread writes solve state while HTTP worker threads read it; two documents
            // solving at once must not corrupt each other's record.
            var state = new SolverState();
            var docA = Guid.NewGuid();
            var docB = Guid.NewGuid();
            const int Iterations = 2000;
            var readErrors = 0;

            using (var start = new ManualResetEventSlim(false))
            {
                var writerA = Task.Run(() =>
                {
                    start.Wait();
                    for (int i = 0; i < Iterations; i++)
                    {
                        state.BeginSolution(docA, "a.gh");
                        state.EndSolution(docA);
                    }
                });

                var writerB = Task.Run(() =>
                {
                    start.Wait();
                    for (int i = 0; i < Iterations; i++)
                    {
                        state.BeginSolution(docB, "b.gh");
                        state.EndSolution(docB);
                    }
                });

                var reader = Task.Run(() =>
                {
                    start.Wait();
                    for (int i = 0; i < Iterations; i++)
                    {
                        // A reader must never see a torn record or throw while writers churn.
                        var solve = state.ActiveSolve;
                        if (solve != null && solve.DocumentId != docA && solve.DocumentId != docB)
                            Interlocked.Increment(ref readErrors);
                        state.Derive(new StatusInputs());
                    }
                });

                start.Set();
                await Task.WhenAll(writerA, writerB, reader).WaitAsync(TimeSpan.FromSeconds(30));
            }

            Assert.Equal(0, readErrors);
            Assert.False(state.AnySolving);
            Assert.Equal(0, state.SolvingCount);
        }

        [Fact]
        public void EndSolution_OnOneDocument_LeavesTheOtherSolving()
        {
            var state = new SolverState();
            var docA = Guid.NewGuid();
            var docB = Guid.NewGuid();

            state.BeginSolution(docA, "a.gh");
            state.BeginSolution(docB, "b.gh");
            state.EndSolution(docA);

            Assert.False(state.IsSolving(docA));
            Assert.True(state.IsSolving(docB));
            Assert.True(state.AnySolving);
        }

        [Fact]
        public void Heartbeat_ConcurrentStamps_AlwaysReadBackAsAValidStamp()
        {
            var state = new SolverState();
            var stamps = new List<DateTime>();

            Parallel.For(0, 500, _ =>
            {
                state.Heartbeat(Guid.NewGuid(), "doc.gh");
                var read = state.LastHeartbeatUtc;
                Assert.NotNull(read);
                lock (stamps) stamps.Add(read.Value);
            });

            // Every observed stamp is a real UTC instant, never a torn half-write.
            Assert.All(stamps, s => Assert.Equal(DateTimeKind.Utc, s.Kind));
            Assert.All(stamps, s => Assert.True(s > new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.Equal(500, stamps.Count);
        }

        [Fact]
        public void Shared_IsASingleInstance()
        {
            // The solution events, the heartbeat tick and every reader must see one Rhino process.
            Assert.Same(SolverState.Shared, SolverState.Shared);
            Assert.Equal(SolverState.DefaultHeartbeatStaleAfter, SolverState.Shared.HeartbeatStaleAfter);
        }
    }
}
