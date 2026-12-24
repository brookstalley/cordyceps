using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Unit tests for <c>gh_document(action='sweep')</c>: what it accepts, what it refuses to repeat
    /// without the caller's word, and the run itself against a fake Grasshopper. The promise under
    /// test is that the control is put back however the run ends, and that the reply says so.
    /// </summary>
    public class SweepPlanTests
    {
        #region Fakes

        private sealed class FakeControl : IControl
        {
            private ControlState _state;

            public FakeControl(ControlKind kind, ControlState state)
            {
                Kind = kind;
                _state = state;
            }

            public ControlKind Kind { get; }
            public decimal Minimum { get; set; }
            public decimal Maximum { get; set; } = 10m;
            public int Decimals { get; set; } = SliderConfig.MaxDecimals;
            public SliderPrecision Precision => new SliderPrecision(SliderNumbers.Decimal, Decimals);
            public IReadOnlyList<(string Name, string Value)> Items { get; set; }

            /// <summary>Called before each write, which it can fail.</summary>
            public Action<ControlState> OnWrite { get; set; }
            public Action Written { get; set; } = () => { };

            public ControlState Read() => _state;

            public ControlState Fit(ControlState state) => Kind == ControlKind.Slider
                ? ControlState.OfNumber(Math.Min(Maximum, Math.Max(Minimum, Math.Round(state.Number, Decimals, MidpointRounding.AwayFromZero))))
                : state;

            public void Write(ControlState state)
            {
                OnWrite?.Invoke(state);
                _state = Fit(state);
                Written();
            }
        }

        /// <summary>
        /// A definition whose one result is ten times its slider, computed only by a solve. Time
        /// moves only while a solve is waited for.
        /// </summary>
        private sealed class FakeHost : ISweepHost
        {
            private bool _onUi;
            private bool _expired;

            public FakeHost(FakeControl control)
            {
                Slider = control;
                control.Written = ControlExpired;
            }

            // Grasshopper says so for the sweep's own changes too, which must not stop it.
            private void ControlExpired() => Watch.Expired("Width", swept: true);

            public SweepWatch Watch { get; } = new SweepWatch();

            public FakeControl Slider { get; }
            public IControl Control => Slider;
            public SweepView View { get; set; } = new SweepView();
            public TimeSpan Clock { get; set; }
            public TimeSpan SolveTime { get; set; } = TimeSpan.FromSeconds(1);
            public decimal Result { get; private set; } = -1m;
            public List<string> Trace { get; } = new List<string>();
            public List<TimeSpan> Budgets { get; } = new List<TimeSpan>();

            /// <summary>How solve number n (from 1) ends, or null to complete.</summary>
            public Func<int, SolveOutcome> Ends { get; set; } = _ => null;
            public Func<int, SolveOutcome> Refuses { get; set; } = _ => null;
            public Action<int> DuringSolve { get; set; } = _ => { };
            public Action BeforeUiCall { get; set; } = () => { };
            public Action OnRead { get; set; } = () => { };
            public Action OnExpire { get; set; } = () => { };
            public Action<Action> Poster { get; set; }
            public int Solves { get; private set; }

            public void OnUiThread(Action work)
            {
                BeforeUiCall();
                RunOnUi(work);
            }

            public void WhenIdle(Action work)
            {
                Assert.True(_onUi);
                _idle.Enqueue(work);
            }

            private readonly Queue<Action> _idle = new Queue<Action>();

            /// <summary>Rhino is idle once: what waits for that runs, and what it queues waits for the next time.</summary>
            public void Idle() => RunOnUi(_idle.Dequeue());

            public bool WaitsForIdle => _idle.Count > 0;

            /// <summary>What was asked for later, with its delay. Runs only when a test says so.</summary>
            public Queue<(TimeSpan Delay, Action Work)> Later { get; } = new Queue<(TimeSpan, Action)>();

            public void After(TimeSpan delay, Action work) => Later.Enqueue((delay, work));

            public bool UiHeld { get; set; }

            public int UnwatchedSolves { get; private set; }

            public void SolveUnwatched()
            {
                Assert.True(_onUi);
                UnwatchedSolves++;
            }

            /// <summary>Something else that runs on Rhino's UI thread, such as the start of another sweep.</summary>
            public void OnUi(Action work) => RunOnUi(work);

            /// <summary>
            /// Like <see cref="Poster"/>, and also handed the refusal callback, for a host that refuses
            /// the work later, from another thread, as the real one does.
            /// </summary>
            public Action<Action, Action<Exception>> RefusingPoster { get; set; }

            /// <summary>Every work posted, in order.</summary>
            public List<Action> Posted { get; } = new List<Action>();

            // The real host refuses through the callback, never by throwing out of Post; a Poster
            // that throws stands for that.
            public void Post(Action work, Action<Exception> refused)
            {
                Posted.Add(work);
                if (RefusingPoster != null) RefusingPoster(() => RunOnUi(work), refused);
                else if (Poster == null) RunOnUi(work);
                else
                {
                    try
                    {
                        Poster(() => RunOnUi(work));
                    }
                    catch (Exception ex) when (!(ex is Xunit.Sdk.XunitException))
                    {
                        refused(ex);
                    }
                }
            }

            private void RunOnUi(Action work)
            {
                Assert.False(_onUi, "UI calls must not nest");
                _onUi = true;
                try { work(); }
                finally { _onUi = false; }
            }

            public SweepView Look()
            {
                Assert.True(_onUi);
                return View;
            }

            public void Expire()
            {
                Assert.True(_onUi);
                OnExpire();
                ControlExpired();
                _expired = true;
            }

            public SweepSolve Solve()
            {
                Assert.True(_onUi);
                int n = ++Solves;
                Trace.Add($"solve {SliderConfig.NumberText(Slider.Read().Number)}");
                var refused = Refuses(n);
                if (refused != null) return SweepSolve.RefusedWith(refused);
                return SweepSolve.Scheduled(budget =>
                {
                    Assert.False(_onUi, "a solve must be waited for off the UI thread");
                    Budgets.Add(budget);
                    DuringSolve(n);
                    Clock += SolveTime;
                    var ends = Ends(n);
                    if (ends != null) return ends;
                    if (_expired) Result = Slider.Read().Number * 10m;
                    _expired = false;
                    return Completed();
                });
            }

            public JArray Read()
            {
                Assert.True(_onUi);
                OnRead();
                return new JArray(new JObject { ["result"] = SliderConfig.NumberText(Result) });
            }

            public List<string> Logged { get; } = new List<string>();

            public void Log(string message) => Logged.Add(message);

            public List<string> Errors { get; } = new List<string>();

            public void LogError(string message) => Errors.Add(message);
        }

        private static SolveOutcome Completed() => new SolveOutcome(SolveState.Completed, 1000, 900, 0, 0);

        private static FakeControl Slider(decimal value) => new FakeControl(ControlKind.Slider, ControlState.OfNumber(value));

        private static FakeControl ValueList(params int[] selected) =>
            new FakeControl(ControlKind.ValueList, ControlState.OfSelection(selected)) { Items = new[] { ("Low", "1"), ("Mid", "2"), ("High", "3") } };

        private sealed class Sweep
        {
            public Sweep(FakeHost host, int timeout, TimeSpan? patience, params string[] values)
                : this(host, timeout, patience, null, values)
            {
            }

            public Sweep(FakeHost host, int timeout, TimeSpan? patience, SweepGate gate, string[] values)
            {
                if (gate != null) host.OnUi(() => Assert.True(gate.TryEnter("Width", out _)));
                Assert.True(SweepPlan.TryPlan(host.Control, values, out var steps, out var error), error);
                Result = new SweepRun(host, ControlChange.ToCurrent(host.Control), host.View.LastEdit, steps, TimeSpan.FromSeconds(timeout),
                    () => { Settled++; gate?.Leave(); }, () => host.Clock, patience, gate == null ? null : gate.Restoring).Run();
                Reply = JObject.Parse(Result.Reply("the-id", "Number Slider"));
            }

            public SweepResult Result { get; }
            public JObject Reply { get; }
            public int Settled { get; private set; }

            public string Restore => (string)Reply["restore"]["state"];
            public string Stopped => (string)Reply["stopped"]?["reason"];
            public string[] NotRun => Reply["notRun"]?.Select(t => (string)t).ToArray();
        }

        private static Sweep Run(FakeHost host, params string[] values) => new Sweep(host, 300, null, values);

        private static void AssertBackAt(decimal original, FakeHost host, Sweep sweep)
        {
            Assert.Equal(original, host.Slider.Read().Number);
            Assert.Equal("restored", sweep.Restore);
            Assert.Equal(1, sweep.Settled);
        }

        #endregion

        #region Reading the arguments

        [Fact]
        public void Values_AreReadAsTheTextSetTakes()
        {
            Assert.True(SweepPlan.TryParseValues("[1, 2.5, \"High\", true, false, \"2026-01-01T00:00:00\"]", out var values, out var error), error);
            Assert.Equal(new[] { "1", "2.5", "High", "true", "false", "2026-01-01T00:00:00" }, values);
        }

        [Fact]
        public void ANumber_KeepsTheCallersSpelling()
        {
            var json = "[1.0,2.50 , -3,\n  1e2,\r\n4.0\t,\"6.0\", 7.10]";
            Assert.True(SweepPlan.TryParseValues(json, out var values, out var error), error);
            Assert.Equal(new[] { "1.0", "2.50", "-3", "1e2", "4.0", "6.0", "7.10" }, values);
        }

        [Fact]
        public void ANumber_FindsTheValueListItemItSpells()
        {
            var control = new FakeControl(ControlKind.ValueList, ControlState.OfSelection(new int[0])) { Items = new[] { ("1", "a"), ("1.0", "b") } };
            Assert.True(SweepPlan.TryParseValues("[1.0, 1]", out var values, out _));
            Assert.True(SweepPlan.TryPlan(control, values, out var steps, out var error), error);
            Assert.Equal(new[] { 1, 0 }, steps.Select(s => Assert.Single(s.Change.Target.Selected)));
        }

        [Theory]
        [InlineData(null, "not valid JSON")]
        [InlineData("[1, 2", "not valid JSON")]
        [InlineData("[1] [2]", "not valid JSON")]
        [InlineData("5", "must be a JSON array")]
        [InlineData("{\"from\": 1}", "must be a JSON array")]
        [InlineData("[]", "must hold 1-50 values (got 0)")]
        [InlineData("[1, null]", "values[1] must be a number, a string or true/false")]
        [InlineData("[[1]]", "values[0] must be")]
        [InlineData("[{\"v\": 1}]", "values[0] must be")]
        public void Values_ThatCannotBeRead_AreRefused(string json, string expected)
        {
            Assert.False(SweepPlan.TryParseValues(json, out var values, out var error));
            Assert.Null(values);
            Assert.Contains(expected, error);
        }

        [Fact]
        public void Values_AreAtMostFifty()
        {
            string Json(int n) => new JArray(Enumerable.Range(0, n)).ToString();
            Assert.True(SweepPlan.TryParseValues(Json(50), out _, out _));
            Assert.False(SweepPlan.TryParseValues(Json(51), out _, out var error));
            Assert.Contains("got 51", error);
        }

        [Fact]
        public void Read_TakesTheEntriesOfTree_AndNamesItsOwnArgument()
        {
            Assert.True(SweepPlan.TryParseReads("[\"abc\", {\"id\": \"def\", \"param\": \"Area\"}]", out var targets, out var error), error);
            Assert.Equal(new[] { "read[0]", "read[1]" }, targets.Select(t => t.Label));
            Assert.Equal(new[] { "abc", "def" }, targets.Select(t => t.Id));
            Assert.Equal("Area", targets[1].Param);

            Assert.False(SweepPlan.TryParseReads("[]", out _, out error));
            Assert.Equal("'read' must hold 1-10 entries (got 0)", error);
            Assert.False(SweepPlan.TryParseReads("[\"ok\", 5]", out _, out error));
            Assert.StartsWith("read[1]:", error);
        }

        [Fact]
        public void Plan_NamesEveryValueTheControlCannotTake_AndChangesNothing()
        {
            var control = Slider(3m);
            control.OnWrite = _ => Assert.Fail("planning must not write");
            Assert.False(SweepPlan.TryPlan(control, new[] { "1", "wide", "2", "99" }, out var steps, out var error));
            Assert.Null(steps);
            Assert.StartsWith("Nothing was changed. values[1]:", error);
            Assert.Contains("values[3]:", error);
            Assert.DoesNotContain("values[0]", error);
        }

        [Fact]
        public void AControlThatCannotBeSwept_IsRefusedWithTheReason()
        {
            Assert.Null(SweepPlan.ControlRefusal("W", inClusterEditor: false, disabled: false, wired: false));
            Assert.Contains("cluster editor", SweepPlan.ControlRefusal("W", inClusterEditor: true, disabled: false, wired: false));
            Assert.Contains("'W' is disabled", SweepPlan.ControlRefusal("W", inClusterEditor: false, disabled: true, wired: false));
            Assert.Contains("'W' takes its value from a wire", SweepPlan.ControlRefusal("W", inClusterEditor: false, disabled: false, wired: true));
        }

        [Fact]
        public void UnfedNote_NamesWhatTheControlDoesNotFeed()
        {
            Assert.Null(SweepPlan.UnfedNote(new string[0]));
            Assert.EndsWith(": Area, Mass.", SweepPlan.UnfedNote(new[] { "Area", "Mass" }));
        }

        [Fact]
        public void ValueText_SaysWhatEachKindHolds()
        {
            Assert.Equal("2.5", SweepPlan.ValueText(Slider(2.50m), ControlState.OfNumber(2.50m)));
            Assert.Equal("true", SweepPlan.ValueText(new FakeControl(ControlKind.Toggle, ControlState.OfToggle(true)), ControlState.OfToggle(true)));
            Assert.Equal("Low, High", SweepPlan.ValueText(ValueList(0, 2), ControlState.OfSelection(new[] { 0, 2 })));
            Assert.Equal("(none)", SweepPlan.ValueText(ValueList(), ControlState.OfSelection(new int[0])));
            Assert.Equal("x*2", SweepPlan.ValueText(new FakeControl(ControlKind.Expression, ControlState.OfText("x*2")), ControlState.OfText("x*2")));
        }

        #endregion

        #region Side effects

        private static SweepObject Own(string name = "Addition", Guid type = default) =>
            new SweepObject { Id = Guid.NewGuid(), Name = name, TypeId = type, IsOwnLibrary = true };

        [Fact]
        public void Why_IsNullForGrasshoppersOwnComponents() => Assert.Null(SweepEffects.Why(Own()));

        [Theory]
        [InlineData("dcd23728-8e0e-4241-94b3-7cc3985031dd", "writes a data file")]
        [InlineData("1fae4c7a-d84a-4f04-8400-179e13193381", "Rhino document")]
        [InlineData("72030d3d-12fc-4f1f-8565-c924781eef67", "Export input")]
        [InlineData("c20abb6a-c8da-48ae-9ed8-285bc09e00ff", "Export input")]
        public void Why_NamesGrasshoppersOwnWriters(string type, string expected) =>
            Assert.Contains(expected, SweepEffects.Why(Own(type: new Guid(type))));

        [Fact]
        public void Why_NamesWhateverCouldHideAnAct()
        {
            Assert.Contains("script", SweepEffects.Why(new SweepObject { IsOwnLibrary = true, IsScript = true }));
            Assert.Contains("cluster", SweepEffects.Why(new SweepObject { IsOwnLibrary = true, IsCluster = true }));
            Assert.Contains("streams", SweepEffects.Why(new SweepObject { IsOwnLibrary = true, StreamsToFile = true }));
            Assert.Contains("recording", SweepEffects.Why(new SweepObject { IsOwnLibrary = true, Records = true }));
            Assert.Contains("not one of Grasshopper's own", SweepEffects.Why(new SweepObject()));
        }

        [Fact]
        public void Why_LeavesOutADisabledObject_BecauseItDoesNotSolve() =>
            Assert.Null(SweepEffects.Why(new SweepObject { Disabled = true, IsScript = true }));

        [Fact]
        public void Refusal_NamesTheObjects_UntilTheCallerAllowsThem()
        {
            var script = new SweepObject { Id = Guid.NewGuid(), Name = "Send", IsOwnLibrary = true, IsScript = true };
            var solved = new[] { Own(), script };

            var refusal = JObject.Parse(SweepEffects.Refusal(solved, allowed: false, values: 4));
            Assert.False((bool)refusal["success"]);
            Assert.StartsWith("Nothing was changed.", (string)refusal["error"]);
            Assert.Contains("once per value (4)", (string)refusal["error"]);
            Assert.Contains("allowSideEffects=true", (string)refusal["error"]);
            var named = Assert.Single(refusal["sideEffects"]);
            Assert.Equal(script.Id.ToString(), (string)named["id"]);
            Assert.Equal("Send", (string)named["name"]);

            Assert.Null(SweepEffects.Refusal(solved, allowed: true, values: 4));
            Assert.Null(SweepEffects.Refusal(new[] { Own() }, allowed: false, values: 4));
        }

        [Fact]
        public void Refusal_OfTheBridge_CannotBeAllowed()
        {
            var bridge = new[] { new SweepObject { Name = "Cordyceps", IsBridge = true } };
            Assert.Contains("restart the server", (string)JObject.Parse(SweepEffects.Refusal(bridge, allowed: true, values: 1))["error"]);
        }

        #endregion

        #region One at a time

        [Fact]
        public void Gate_LetsOneSweepIn_UntilItLeaves()
        {
            var gate = new SweepGate();
            Assert.True(gate.TryEnter("Width", out var error));
            Assert.Null(error);
            Assert.False(gate.TryEnter("Height", out error));
            Assert.Contains("'Width'", error);
            gate.Leave();
            Assert.True(gate.TryEnter("Height", out _));
        }

        #endregion

        #region A sweep that runs to its end

        [Fact]
        public void EveryValue_GetsARowFromItsOwnSolve_AndTheControlGoesBack()
        {
            var host = new FakeHost(Slider(3m));
            var sweep = Run(host, "1", "2", "5");

            Assert.True(sweep.Result.Success);
            Assert.Equal(new[] { "1", "2", "5" }, sweep.Reply["steps"].Select(s => (string)s["value"]));
            Assert.Equal(new[] { "10", "20", "50" }, sweep.Reply["steps"].Select(s => (string)s["read"][0]["result"]));
            Assert.All(sweep.Reply["steps"], s => Assert.Equal("completed", (string)s["solve"]["state"]));
            AssertBackAt(3m, host, sweep);
            Assert.Equal(new[] { "solve 1", "solve 2", "solve 5", "solve 3" }, host.Trace);
            Assert.Equal(30m, host.Result);
        }

        [Fact]
        public void Reply_OfACompleteSweep_HasTheseFields()
        {
            var reply = Run(new FakeHost(Slider(3m)), "1").Reply;
            Assert.Equal(new[] { "success", "id", "type", "original", "ran", "steps", "restore" }, reply.Properties().Select(p => p.Name));
            Assert.Equal(new[] { "value", "solve", "read" }, ((JObject)reply["steps"][0]).Properties().Select(p => p.Name));
            Assert.Equal("3", (string)reply["original"]);
            Assert.Equal(1, (int)reply["ran"]);
            Assert.Equal("completed", (string)reply["restore"]["solve"]["state"]);
        }

        [Fact]
        public void Reply_CarriesWhatTheCallerAllowed_AndTheNote()
        {
            var effects = new JArray(new JObject { ["name"] = "Send" });
            var reply = JObject.Parse(Run(new FakeHost(Slider(3m)), "1").Result.Reply("i", "t", effects, "Panel is not downstream"));
            Assert.Equal("Send", (string)reply["sideEffects"][0]["name"]);
            Assert.Equal("Panel is not downstream", (string)reply["note"]);
        }

        [Fact]
        public void ARoundedValue_IsReportedAsSetReportsIt()
        {
            var control = Slider(3m);
            control.Decimals = 1;
            var row = Run(new FakeHost(control), "1.26").Reply["steps"][0];
            Assert.Equal("1.3", (string)row["value"]);
            Assert.Equal("1.26", (string)row["requested"]);
            Assert.NotNull(row["note"]);
        }

        [Fact]
        public void AValueTheControlAlreadyHolds_IsStillSolved()
        {
            // Result starts stale, so a row read without a solve would show it.
            var host = new FakeHost(Slider(3m));
            Assert.Equal("30", (string)Run(host, "3").Reply["steps"][0]["read"][0]["result"]);
        }

        [Fact]
        public void EndingOnTheOriginalValue_NeedsNoFurtherSolve()
        {
            var host = new FakeHost(Slider(3m));
            var sweep = Run(host, "1", "3");
            AssertBackAt(3m, host, sweep);
            Assert.Equal(2, host.Solves);
            Assert.Null(sweep.Reply["restore"]["solve"]);
        }

        [Fact]
        public void AMultipleSelection_IsPutBackWhole()
        {
            var control = ValueList(0, 2);
            var host = new FakeHost(control);
            var sweep = Run(host, "Mid");
            Assert.Equal(new[] { 0, 2 }, control.Read().Selected);
            Assert.Equal("Low, High", (string)sweep.Reply["original"]);
        }

        [Fact]
        public void ComponentErrorsInACompletedSolve_AreResults_NotAStop()
        {
            var host = new FakeHost(Slider(3m)) { Ends = n => n == 1 ? new SolveOutcome(SolveState.Completed, 5, 5, errors: 2) : null };
            var sweep = Run(host, "1", "2");
            Assert.True(sweep.Result.Success);
            Assert.Equal(2, (int)sweep.Reply["steps"][0]["solve"]["errors"]);
        }

        #endregion

        #region Budget

        [Fact]
        public void AStep_StartsOnlyWithRoomForItselfAndTheRestore()
        {
            // 1 s a step, 3 s in all: after two steps 1 s is left, which is not two more solves.
            var host = new FakeHost(Slider(3m));
            var sweep = new Sweep(host, 3, null, "1", "2", "4", "5");
            Assert.Equal("out_of_time", sweep.Stopped);
            Assert.Equal(2, sweep.Result.Rows.Count);
            Assert.Equal(new[] { "4", "5" }, sweep.NotRun);
            Assert.False(sweep.Result.Success);
            Assert.Contains("timeout=4", (string)sweep.Reply["stopped"]["message"]);
            AssertBackAt(3m, host, sweep);
            Assert.Equal("completed", (string)sweep.Reply["restore"]["solve"]["state"]);
        }

        [Fact]
        public void EachWait_GetsWhatIsLeftOfTheOneBudget()
        {
            var host = new FakeHost(Slider(3m));
            _ = new Sweep(host, 10, null, "1", "2");
            Assert.Equal(new[] { 10d, 9d, 8d }, host.Budgets.Select(b => b.TotalSeconds));
        }

        [Fact]
        public void WhenNoTimeoutIsLongEnough_FewerValuesAreAdvised()
        {
            var host = new FakeHost(Slider(3m)) { SolveTime = TimeSpan.FromSeconds(60) };
            var sweep = new Sweep(host, 100, null, Enumerable.Repeat("1", 9).ToArray());
            Assert.Contains("about 4 at a time with timeout=300", (string)sweep.Reply["stopped"]["message"]);
        }

        [Fact]
        public void AStepThatWaitedForItsTurnPastTheBudget_IsOutOfTime_AndSetsNothing()
        {
            // The second step's UI call is held up behind other work for the rest of the time.
            var host = new FakeHost(Slider(3m));
            int calls = 0;
            host.BeforeUiCall = () => { if (++calls == 3) host.Clock += TimeSpan.FromSeconds(60); };
            var sweep = new Sweep(host, 30, null, "1", "2");
            Assert.Equal("out_of_time", sweep.Stopped);
            Assert.Equal(new[] { "2" }, sweep.NotRun);
            Assert.StartsWith("Rhino was busy", (string)sweep.Reply["stopped"]["message"]);
            Assert.DoesNotContain("solve 2", host.Trace);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void AFirstStepThatWaitedPastTheBudget_IsOutOfTime_AndTouchesNothing()
        {
            var host = new FakeHost(Slider(3m));
            host.Slider.OnWrite = _ => Assert.Fail("nothing may be written");
            host.BeforeUiCall = () => host.Clock += TimeSpan.FromSeconds(29.9);
            var sweep = new Sweep(host, 30, null, "1");
            Assert.Equal("out_of_time", sweep.Stopped);
            Assert.Equal("not_needed", sweep.Restore);
            Assert.Contains("before the first value", (string)sweep.Reply["stopped"]["message"]);
        }

        #endregion

        #region Every other way to end puts the control back

        [Theory]
        [InlineData(SolveState.Aborted, "aborted")]
        [InlineData(SolveState.OverBudget, "over_budget")]
        [InlineData(SolveState.NotStarted, "not_started")]
        public void ASolveThatDoesNotComplete_StopsTheSweep(SolveState state, string name)
        {
            var host = new FakeHost(Slider(3m)) { Ends = n => n == 2 ? new SolveOutcome(state, 1000) : null };
            var sweep = Run(host, "1", "2", "4");
            Assert.Equal(name, sweep.Stopped);
            Assert.Equal(new[] { "4" }, sweep.NotRun);
            Assert.Equal(name, (string)sweep.Reply["steps"][1]["solve"]["state"]);
            Assert.Null(sweep.Reply["steps"][1]["read"]);
            Assert.False(sweep.Result.Success);
            Assert.EndsWith("The control is back at '3'.", (string)sweep.Reply["error"]);
            AssertBackAt(3m, host, sweep);
            Assert.Equal(30m, host.Result);
        }

        [Fact]
        public void ARefusedSolve_StopsTheSweep_AndTheReplyWarnsThatTheCanvasIsStale()
        {
            var host = new FakeHost(Slider(3m)) { Refuses = _ => new SolveOutcome(SolveState.SolutionsLocked) };
            var sweep = Run(host, "1", "2");
            Assert.Equal("solutions_locked", sweep.Stopped);
            AssertBackAt(3m, host, sweep);
            Assert.Contains("solutions_locked", (string)sweep.Reply["warning"]);
        }

        [Fact]
        public void AThrowAtAnyStage_StillPutsTheControlBack()
        {
            var stages = new Dictionary<string, Action<FakeHost>>
            {
                ["ui call"] = h => { int n = 0; h.BeforeUiCall = () => { if (++n == 3) throw new TimeoutException("boom"); }; },
                ["write"] = h => { int n = 0; h.Slider.OnWrite = _ => { if (++n == 2) throw new InvalidOperationException("boom"); }; },
                ["expire"] = h => { int n = 0; h.OnExpire = () => { if (++n == 2) throw new InvalidOperationException("boom"); }; },
                ["wait"] = h => h.DuringSolve = n => { if (n == 2) throw new InvalidOperationException("boom"); },
                ["read"] = h => { int n = 0; h.OnRead = () => { if (++n == 2) throw new InvalidOperationException("boom"); }; }
            };
            foreach (var stage in stages)
            {
                var host = new FakeHost(Slider(3m));
                stage.Value(host);
                var sweep = Run(host, "1", "2", "4");
                Assert.True(sweep.Stopped == "failed", stage.Key);
                Assert.Contains("boom", (string)sweep.Reply["error"]);
                Assert.Equal("10", (string)sweep.Reply["steps"][0]["read"][0]["result"]);
                AssertBackAt(3m, host, sweep);
            }
        }

        [Fact]
        public void AFocusChange_StopsTheSweep_AndStillPutsTheControlBack()
        {
            var host = new FakeHost(Slider(3m));
            host.DuringSolve = n => { if (n == 2) host.View = new SweepView { FocusError = "Tab B is focused.", SolverOn = false }; };
            host.Ends = n => n == 2 ? new SolveOutcome(SolveState.Completed, 5) : null;
            var sweep = Run(host, "1", "2", "4");

            Assert.Equal("not_focused", sweep.Stopped);
            Assert.Contains("Tab B is focused.", (string)sweep.Reply["error"]);
            // The solve of a tab that is switched off computes nothing, so it is not called completed.
            Assert.Null(sweep.Reply["steps"][1]["solve"]);
            Assert.Null(sweep.Reply["steps"][1]["read"]);
            Assert.NotNull(sweep.Reply["steps"][1]["unread"]);
            AssertBackAt(3m, host, sweep);
            Assert.Equal(2, host.Solves);
            Assert.Contains("focused again", (string)sweep.Reply["restore"]["note"]);
        }

        [Fact]
        public void AWaitThatEndedAsClosed_IsBlamedOnTheTabSwitch_WhenTheDocumentIsOpen()
        {
            var host = new FakeHost(Slider(3m)) { Ends = _ => new SolveOutcome(SolveState.DocumentClosed) };
            host.DuringSolve = _ => host.View = new SweepView { FocusError = "Tab B is focused.", SolverOn = false };
            var sweep = Run(host, "1");
            Assert.Equal("not_focused", sweep.Stopped);
            Assert.Null(sweep.Reply["steps"][0]["solve"]);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void ASolverSwitchedOffDuringAStep_IsReportedAsThat()
        {
            var host = new FakeHost(Slider(3m)) { Ends = n => n == 1 ? new SolveOutcome(SolveState.Completed, 5) : null };
            host.DuringSolve = _ => host.View = new SweepView { SolverOn = false };
            var sweep = Run(host, "1", "2");
            Assert.Equal("solver_disabled", sweep.Stopped);
            Assert.Equal("solver_disabled", (string)sweep.Reply["steps"][0]["solve"]["state"]);
            Assert.Null(sweep.Reply["steps"][0]["read"]);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void AClosedDocument_LeavesNothingToPutBack_AndTheReplyKeepsTheOriginal()
        {
            var host = new FakeHost(Slider(3m)) { Ends = _ => new SolveOutcome(SolveState.DocumentClosed) };
            host.DuringSolve = _ => host.View = new SweepView { Open = false };
            var sweep = Run(host, "1", "2");
            Assert.Equal("document_closed", sweep.Stopped);
            Assert.Equal("not_restored", sweep.Restore);
            Assert.Contains("held '3' before the sweep", (string)sweep.Reply["error"]);
            Assert.Equal("3", (string)sweep.Reply["original"]);
            Assert.Equal(1, sweep.Settled);
        }

        [Fact]
        public void ARemovedControl_IsSaid()
        {
            var host = new FakeHost(Slider(3m));
            host.DuringSolve = _ => host.View = new SweepView { HasControl = false };
            var sweep = Run(host, "1", "2");
            Assert.Equal("control_removed", sweep.Stopped);
            Assert.Equal("not_restored", sweep.Restore);
        }

        [Fact]
        public void AValueSomeoneElseSet_StopsTheSweep_AndIsKept()
        {
            var host = new FakeHost(Slider(3m));
            host.DuringSolve = n => { if (n == 1) host.Slider.Write(ControlState.OfNumber(8m)); };
            var sweep = Run(host, "1", "2");
            Assert.Equal("control_changed", sweep.Stopped);
            Assert.Null(sweep.Reply["steps"][0]["read"]);
            Assert.Equal("not_restored", sweep.Restore);
            Assert.Equal(8m, host.Slider.Read().Number);
            Assert.Contains("set it to '8'", (string)sweep.Reply["restore"]["note"]);
            Assert.Equal("8", (string)sweep.Reply["restore"]["holds"]);
        }

        [Fact]
        public void AnEditElsewhereOnTheCanvas_StopsTheSweep_AndItsRowIsNotRead()
        {
            var host = new FakeHost(Slider(3m));
            host.DuringSolve = n => { if (n == 2) host.View = new SweepView { LastEdit = Guid.NewGuid(), LastEditName = "Cordyceps: gh_wire connect" }; };
            var sweep = Run(host, "1", "2", "4");
            Assert.Equal("canvas_changed", sweep.Stopped);
            Assert.Contains("'Cordyceps: gh_wire connect'", (string)sweep.Reply["stopped"]["message"]);
            Assert.NotNull(sweep.Reply["steps"][0]["read"]);
            Assert.Null(sweep.Reply["steps"][1]["read"]);
            Assert.NotNull(sweep.Reply["steps"][1]["unread"]);
            Assert.Equal(new[] { "4" }, sweep.NotRun);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void AnInputChangedWithoutAnUndoStep_StopsTheSweep_AndItsRowIsNotRead()
        {
            // Another slider's drag already under way, the Remote Control Panel, a Button.
            var host = new FakeHost(Slider(3m));
            host.DuringSolve = n => { if (n == 2) host.Watch.Expired("Depth", swept: false); };
            var sweep = Run(host, "1", "2", "4");
            Assert.Equal("canvas_changed", sweep.Stopped);
            Assert.StartsWith("'Depth' feeds what is being read", (string)sweep.Reply["stopped"]["message"]);
            Assert.NotNull(sweep.Reply["steps"][0]["read"]);
            Assert.Null(sweep.Reply["steps"][1]["read"]);
            Assert.NotNull(sweep.Reply["steps"][1]["unread"]);
            Assert.Equal(new[] { "4" }, sweep.NotRun);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void SomethingThatRecomputesAfterItsSolve_StopsTheSweep()
        {
            // A trigger, a loop, or a solver that works on over several solves.
            var host = new FakeHost(Slider(3m));
            host.DuringSolve = n => { if (n == 1) host.Watch.Expired("Solver", swept: true); };
            var sweep = Run(host, "1", "2");
            Assert.Equal("recomputed", sweep.Stopped);
            Assert.Null(sweep.Reply["steps"][0]["read"]);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void SomethingThatRecomputesAfterTheLastRow_IsStillSaid()
        {
            // Every value was read, so only the look before the restore can notice it.
            var host = new FakeHost(Slider(3m));
            host.Poster = work => { host.Watch.Expired("Solver", swept: true); work(); };
            var sweep = Run(host, "1", "2");
            Assert.Equal("recomputed", sweep.Stopped);
            Assert.False(sweep.Result.Success);
            Assert.Contains("the last one with results included", (string)sweep.Reply["error"]);
            Assert.Null(sweep.NotRun);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void ARecomputeNoticedWhenTheTimeIsUp_IsSaid_RatherThanOutOfTime()
        {
            // Only the restore looks after the last row, and "out of time" alone would tell the
            // caller to keep that row and go on with the rest.
            var host = new FakeHost(Slider(3m)) { SolveTime = TimeSpan.FromSeconds(10) };
            host.Poster = work => { host.Watch.Expired("Solver", swept: true); work(); };
            var sweep = new Sweep(host, 25, null, "1", "2");
            Assert.Equal("recomputed", sweep.Stopped);
            Assert.StartsWith("'Solver' recomputed", (string)sweep.Reply["stopped"]["message"]);
            Assert.Equal(new[] { "2" }, sweep.NotRun);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void ARecomputeThatKeepsTheRestoreWaiting_IsSaid()
        {
            // The solver's next solve holds Rhino, so the restore cannot look yet.
            var host = new FakeHost(Slider(3m));
            host.Poster = _ => host.Watch.Expired("Solver", swept: true);
            var sweep = new Sweep(host, 1, TimeSpan.FromMilliseconds(20), "1");
            Assert.Equal("pending", sweep.Restore);
            Assert.Equal("recomputed", sweep.Stopped);
        }

        [Theory]
        [InlineData(SolveState.Aborted, "aborted")]
        [InlineData(SolveState.OverBudget, "over_budget")]
        public void ARecomputeDuringASolveThatFails_IsSaid_ForTheRowsBeforeIt(SolveState ends, string reason)
        {
            var host = new FakeHost(Slider(3m)) { Ends = n => n == 2 ? new SolveOutcome(ends) : null };
            host.DuringSolve = n => { if (n == 2) host.Watch.Expired("Solver", swept: true); };
            var sweep = Run(host, "1", "2");
            Assert.Equal(reason, sweep.Stopped);
            Assert.Contains("Also, 'Solver' recomputed", (string)sweep.Reply["stopped"]["message"]);
        }

        [Fact]
        public void ARecompute_WithNoRowRead_IsNotSaid()
        {
            var host = new FakeHost(Slider(3m)) { Ends = n => n == 1 ? new SolveOutcome(SolveState.Aborted) : null };
            host.DuringSolve = n => { if (n == 1) host.Watch.Expired("Solver", swept: true); };
            Assert.DoesNotContain("Solver", (string)Run(host, "1", "2").Reply["stopped"]["message"]);
        }

        [Fact]
        public void ARecompute_IsSaidBesideAnotherReason_ButNotBesideAnEdit()
        {
            string Message(SweepView view, out string reason)
            {
                var host = new FakeHost(Slider(3m));
                int calls = 0;
                host.BeforeUiCall = () => { if (++calls == 3) { host.View = view; host.Watch.Expired("Solver", swept: true); } };
                var sweep = Run(host, "1", "2");
                reason = sweep.Stopped;
                return (string)sweep.Reply["stopped"]["message"];
            }

            Assert.Contains("Also, 'Solver' recomputed", Message(new SweepView { FocusError = "Another tab." }, out var reason));
            Assert.Equal("not_focused", reason);
            Assert.DoesNotContain("Solver", Message(new SweepView { LastEdit = Guid.NewGuid() }, out reason));
            Assert.Equal("canvas_changed", reason);
        }

        // Depth feeds the object that is read, as the control does, so Grasshopper names that one first.
        private static void DepthChanges(FakeHost host)
        {
            host.Watch.Expired("Area", swept: true);
            host.Watch.Expired("Depth", swept: false);
        }

        [Fact]
        public void AnInputChangedAfterTheLastRow_SpoilsNoRow()
        {
            var host = new FakeHost(Slider(3m));
            host.Poster = work => { DepthChanges(host); work(); };
            Assert.True(Run(host, "1", "2").Result.Success);
        }

        [Fact]
        public void AnInputChangedDuringASolveThatFails_IsNotCalledARecompute()
        {
            var host = new FakeHost(Slider(3m)) { Ends = n => n == 2 ? new SolveOutcome(SolveState.Aborted) : null };
            host.DuringSolve = n => { if (n == 2) DepthChanges(host); };
            var sweep = Run(host, "1", "2");
            Assert.Equal("aborted", sweep.Stopped);
            Assert.DoesNotContain("recomputed", (string)sweep.Reply["stopped"]["message"]);
        }

        [Fact]
        public void AnEditAfterTheLastRow_SpoilsNoRow()
        {
            // A wire connected to what is read expires it.
            var host = new FakeHost(Slider(3m));
            host.Poster = work =>
            {
                host.View = new SweepView { LastEdit = Guid.NewGuid() };
                host.Watch.Expired("Area", swept: true);
                work();
            };
            Assert.True(Run(host, "1", "2").Result.Success);
        }

        [Fact]
        public void ARecompute_IsSaid_WhenTheDocumentWasThenClosed()
        {
            var host = new FakeHost(Slider(3m));
            int calls = 0;
            host.BeforeUiCall = () => { if (++calls == 3) { host.View = new SweepView { Open = false }; host.Watch.Expired("Solver", swept: true); } };
            var sweep = Run(host, "1", "2");
            Assert.Equal("document_closed", sweep.Stopped);
            Assert.Contains("Also, 'Solver' recomputed", (string)sweep.Reply["stopped"]["message"]);
        }

        [Fact]
        public void TheControlRemovedOrSet_ExpiresWhatFollows_AndIsNotCalledARecompute()
        {
            foreach (var removed in new[] { true, false })
            {
                var host = new FakeHost(Slider(3m));
                int calls = 0;
                host.BeforeUiCall = () =>
                {
                    if (++calls != 3) return;
                    if (removed) host.View = new SweepView { HasControl = false };
                    else host.Slider.Write(ControlState.OfNumber(8m));
                    host.Watch.Expired("Width", swept: true);
                };
                var sweep = Run(host, "1", "2");
                Assert.Equal(removed ? "control_removed" : "control_changed", sweep.Stopped);
                Assert.DoesNotContain("recomputed", (string)sweep.Reply["stopped"]["message"]);
            }
        }

        [Fact]
        public void ASolveHeldUpBehindOtherWork_IsOutOfTime_NotASolveThatNeverStarts()
        {
            // Another call's bake got in between the control being set and the solve that was scheduled.
            var host = new FakeHost(Slider(3m)) { UiHeld = true, Ends = n => n == 1 ? new SolveOutcome(SolveState.NotStarted) : null };
            var sweep = Run(host, "1", "2");
            Assert.Equal("out_of_time", sweep.Stopped);
            Assert.StartsWith("Rhino was busy", (string)sweep.Reply["stopped"]["message"]);
            var row = sweep.Reply["steps"][0];
            Assert.Null(row["solve"]);
            Assert.NotNull(row["unread"]);
            Assert.Equal(new[] { "2" }, sweep.NotRun);
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void AnEditBetweenPlanningAndTheFirstValue_StopsTheSweep_BeforeItSetsAnything()
        {
            // The side-effect check looked at the canvas as it was before that edit.
            var host = new FakeHost(Slider(3m));
            host.BeforeUiCall = () => host.View = new SweepView { LastEdit = Guid.NewGuid() };
            host.Slider.OnWrite = _ => Assert.Fail("nothing may be written");
            var sweep = Run(host, "1");
            Assert.Equal("canvas_changed", sweep.Stopped);
            Assert.Equal("not_needed", sweep.Restore);
        }

        [Fact]
        public void AValueSomeoneElseSet_AfterAWriteThatThrew_IsKept()
        {
            var host = new FakeHost(Slider(3m));
            int writes = 0;
            host.Slider.OnWrite = _ => { if (++writes == 2) throw new InvalidOperationException("boom"); };
            host.Poster = work => { host.Slider.Write(ControlState.OfNumber(8m)); work(); };
            var sweep = Run(host, "1", "2");
            Assert.Equal("failed", sweep.Stopped);
            Assert.Equal("not_restored", sweep.Restore);
            Assert.Equal(8m, host.Slider.Read().Number);
        }

        [Fact]
        public void AFailedRestoreOfASelectionSetCannotMake_SendsTheCallerToTheHuman()
        {
            var control = ValueList(0, 2);
            int writes = 0;
            control.OnWrite = _ => { if (++writes == 2) throw new InvalidOperationException("jammed"); };
            var note = (string)Run(new FakeHost(control), "Mid").Reply["restore"]["note"];
            Assert.Contains("ask the human", note);
            Assert.DoesNotContain("with original", note);
        }

        [Fact]
        public void CanSet_IsFalse_WhenSetWouldSelectAnotherItem()
        {
            // set takes the first item whose name or value matches, so "2" selects item 0.
            var control = new FakeControl(ControlKind.ValueList, ControlState.OfSelection(new[] { 1 })) { Items = new[] { ("1", "2"), ("2", "3") } };
            Assert.False(SweepPlan.CanSet(control, control.Read(), "2"));
            Assert.True(SweepPlan.CanSet(control, ControlState.OfSelection(new[] { 0 }), "1"));
            Assert.True(SweepPlan.CanSet(Slider(3m), ControlState.OfNumber(3m), "3"));
        }

        [Fact]
        public void AnItemAddedToTheValueList_StopsTheSweep_AndTheOriginalItemIsSelectedAgain()
        {
            var control = ValueList(0);
            var host = new FakeHost(control);
            host.DuringSolve = n =>
            {
                if (n != 1) return;
                control.Items = new[] { ("New", "0"), ("Low", "1"), ("Mid", "2"), ("High", "3") };
                control.Write(ControlState.OfSelection(new[] { 3 }));
            };
            var sweep = Run(host, "High", "Mid");
            Assert.Equal("canvas_changed", sweep.Stopped);
            Assert.Equal("restored", sweep.Restore);
            Assert.Equal(new[] { 1 }, control.Read().Selected);
        }

        [Fact]
        public void AnotherItemChosenWhileTheItemsChange_IsKept()
        {
            var control = ValueList(0);
            var host = new FakeHost(control);
            host.DuringSolve = _ =>
            {
                control.Items = new[] { ("Low", "1"), ("High", "3"), ("Top", "4") };
                control.Write(ControlState.OfSelection(new[] { 2 }));
            };
            var sweep = Run(host, "High");
            Assert.Equal("control_changed", sweep.Stopped);
            Assert.Equal("Top", (string)sweep.Reply["restore"]["holds"]);
            Assert.Equal(new[] { 2 }, control.Read().Selected);
        }

        [Fact]
        public void AValueListWhoseItemsWereReplaced_IsNotCalledRestored()
        {
            // The sweep tries High (index 2). Someone then removes the first two items, so High is
            // index 0, which is where the original, Low, was.
            var control = ValueList(0);
            var host = new FakeHost(control);
            host.DuringSolve = n =>
            {
                if (n != 1) return;
                control.Items = new[] { ("High", "3"), ("Top", "4") };
                control.Write(ControlState.OfSelection(new[] { 0 }));
            };
            var sweep = Run(host, "High", "Mid");
            Assert.Equal("canvas_changed", sweep.Stopped);
            Assert.Equal("not_restored", sweep.Restore);
            Assert.Contains("ask the human", (string)sweep.Reply["restore"]["note"]);
            Assert.Equal("Low", (string)sweep.Reply["original"]);
            Assert.Equal("High", (string)sweep.Reply["restore"]["holds"]);
            Assert.Equal(new[] { 0 }, control.Read().Selected);
        }

        [Fact]
        public void ASolverSwitchedOffBetweenSteps_StopsBeforeTheNextValueIsSet()
        {
            // Setting a control clears the results downstream, and no solve would bring them back.
            var host = new FakeHost(Slider(3m));
            host.OnRead = () => host.View = new SweepView { SolutionsOn = false };
            var sweep = Run(host, "1", "2");
            Assert.Equal("solutions_locked", sweep.Stopped);
            Assert.Single(sweep.Result.Rows);
            Assert.Equal(new[] { "2" }, sweep.NotRun);
            Assert.DoesNotContain("solve 2", host.Trace);
        }

        [Fact]
        public void SolverRefusal_SaysNothingWasChanged_AndHowToTurnItOn()
        {
            Assert.Null(SweepPlan.SolverRefusal(null, documentEnabled: true));
            var reply = JObject.Parse(SweepPlan.SolverRefusal(SolveState.SolverDisabled, documentEnabled: false));
            Assert.False((bool)reply["success"]);
            Assert.StartsWith("Nothing was changed.", (string)reply["error"]);
            Assert.Equal("solver_disabled", (string)reply["solve"]["state"]);
            Assert.NotNull(reply["solve"]["remedy"]);
        }

        [Fact]
        public void ASolveInProgress_StopsTheSweep_BeforeItSetsAnything()
        {
            // Setting an object in the middle of a solve makes Grasshopper show an error dialog.
            var host = new FakeHost(Slider(3m)) { View = new SweepView { Solving = true } };
            host.Slider.OnWrite = _ => Assert.Fail("nothing may be written");
            var sweep = Run(host, "1");
            Assert.Equal("busy", sweep.Stopped);
            Assert.Equal("not_needed", sweep.Restore);
        }

        /// <summary>An over-budget solve behind a dialog, which lets queued work run in the middle of it.</summary>
        private static (FakeHost Host, Sweep Sweep) OverBudgetBehindADialog()
        {
            var host = new FakeHost(Slider(3m)) { Ends = n => n == 1 ? new SolveOutcome(SolveState.OverBudget, 1000) : null };
            host.DuringSolve = n => { if (n == 1) host.View = new SweepView { Solving = true }; };
            return (host, new Sweep(host, 1, TimeSpan.FromMilliseconds(20), "1", "2"));
        }

        /// <summary>The name the pending note gives this sweep's log line.</summary>
        private static string Token(Sweep sweep)
        {
            var match = System.Text.RegularExpressions.Regex.Match((string)sweep.Reply["restore"]["note"], "'Sweep restore ([0-9a-f]{8})'");
            Assert.True(match.Success);
            return match.Groups[1].Value;
        }

        [Fact]
        public void EachSweep_NamesItsOwnLogLine() =>
            Assert.NotEqual(Token(OverBudgetBehindADialog().Sweep), Token(OverBudgetBehindADialog().Sweep));

        [Fact]
        public void ARestoreReachedInTheMiddleOfASolve_LooksAgainUntilItHasEnded()
        {
            var (host, sweep) = OverBudgetBehindADialog();
            host.Idle();
            host.Idle();
            Assert.Equal("pending", sweep.Restore);
            Assert.Equal(1m, host.Slider.Read().Number);
            Assert.Equal(0, sweep.Settled);

            host.View = new SweepView();
            host.Idle();
            Assert.Equal(3m, host.Slider.Read().Number);
            Assert.Equal(1, sweep.Settled);
            Assert.False(host.WaitsForIdle);
        }

        /// <summary>
        /// A sweep whose queued restore Rhino dropped, as it does when another callback in the same
        /// batch throws. What is queued after that arrives.
        /// </summary>
        private static (FakeHost Host, Sweep Sweep) LostRestore(SweepGate gate = null)
        {
            var host = new FakeHost(Slider(3m));
            host.Poster = _ => { };
            var sweep = new Sweep(host, 1, TimeSpan.FromMilliseconds(20), gate, new[] { "1" });
            Assert.Equal("pending", sweep.Restore);
            Assert.Equal(1m, host.Slider.Read().Number);
            host.Poster = null;
            return (host, sweep);
        }

        [Fact]
        public void ALostRestore_IsAskedForAgain_AndThenLeftAlone()
        {
            var (host, sweep) = LostRestore();
            var (delay, again) = host.Later.Dequeue();
            Assert.Equal(SweepRun.FirstRetry, delay);
            again();
            Assert.Equal(3m, host.Slider.Read().Number);
            Assert.Equal(1, sweep.Settled);
            Assert.Contains(host.Logged, m => m.StartsWith($"Sweep restore {Token(sweep)}: restored"));

            // The try after that finds it done, sets nothing and ends the chain.
            host.Slider.Write(ControlState.OfNumber(8m));
            host.Later.Dequeue().Work();
            Assert.Equal(8m, host.Slider.Read().Number);
            Assert.Equal(1, sweep.Settled);
            Assert.Empty(host.Later);
        }

        [Fact]
        public void ARestoreThatKeepsGettingLost_IsTriedForever_AtGrowingGaps()
        {
            var (host, _) = LostRestore();
            int tries = 0;
            host.Poster = _ => { if (++tries == 2) throw new InvalidOperationException("closing"); };
            var gaps = new List<double>();
            for (int i = 0; i < 8; i++)
            {
                var (delay, again) = host.Later.Dequeue();
                gaps.Add(delay.TotalSeconds);
                again();
            }
            Assert.Equal(new[] { 1d, 2, 4, 8, 16, 30, 30, 30 }, gaps);
            Assert.Equal(8, tries);
            Assert.Contains(host.Errors, m => m.Contains("could not be queued again"));
        }

        [Fact]
        public void ARefusalThatArrivesFromAnotherThread_AnswersNotRestoredAtOnce_AndOpensTheGate()
        {
            var gate = new SweepGate();
            var host = new FakeHost(Slider(3m));
            // Rhino refuses the work later, on the poster's thread, as the real host does when closing.
            host.RefusingPoster = (_, refused) => Task.Run(() =>
            {
                Thread.Sleep(50);
                refused(new InvalidOperationException("closing"));
            });

            var clock = System.Diagnostics.Stopwatch.StartNew();
            var sweep = new Sweep(host, 1, TimeSpan.FromSeconds(30), gate, new[] { "1" });
            clock.Stop();

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"the refusal was answered after {clock.Elapsed}, not at once");
            Assert.Equal("not_restored", sweep.Restore);
            var note = (string)sweep.Reply["restore"]["note"];
            Assert.Contains("Rhino did not accept the work of putting it back: closing", note);
            Assert.Contains("gh_canvas(action='set') with original", note);
            Assert.Equal(1m, host.Slider.Read().Number);
            Assert.Equal(1, sweep.Settled);
            Assert.Contains(host.Errors, m => m.Contains("could not be queued"));
            // This reply names no log line, having said what happened; the log says it too.
            Assert.Contains(host.Logged, m => System.Text.RegularExpressions.Regex.IsMatch(m, "^Sweep restore [0-9a-f]{8}: not_restored"));
            host.OnUi(() => Assert.True(gate.TryEnter("Height", out var error), error));

            // The retry chain ends at its first try, posting nothing more.
            int posted = host.Posted.Count;
            host.Later.Dequeue().Work();
            Assert.Empty(host.Later);
            Assert.Equal(posted, host.Posted.Count);
            Assert.Equal(1, sweep.Settled);
        }

        [Fact]
        public void ARefusalThatArrivesAfterThePendingReply_StillSettlesAndSaysSoInTheLog()
        {
            var gate = new SweepGate();
            var host = new FakeHost(Slider(3m));
            Action<Exception> refuse = null;
            host.RefusingPoster = (_, refused) => refuse = refused;
            var sweep = new Sweep(host, 1, TimeSpan.FromMilliseconds(20), gate, new[] { "1" });
            Assert.Equal("pending", sweep.Restore);
            Assert.Equal(0, sweep.Settled);

            var late = Task.Run(() => refuse(new InvalidOperationException("closing")));
            Assert.True(late.Wait(TimeSpan.FromSeconds(5)));

            Assert.Equal(1, sweep.Settled);
            Assert.Contains(host.Logged, m => m.StartsWith($"Sweep restore {Token(sweep)}: not_restored"));
            host.OnUi(() => Assert.True(gate.TryEnter("Height", out var error), error));
            host.Later.Dequeue().Work();
            Assert.Empty(host.Later);
        }

        [Fact]
        public void TheRunPostsOnlyItsRestoreAttempt_SoAHostThatKeepsOnlyTheLatestPostLosesNothing()
        {
            var (host, _) = LostRestore();
            host.Poster = _ => { };
            for (int i = 0; i < 3; i++)
                host.Later.Dequeue().Work();

            Assert.True(host.Posted.Count >= 4);
            Assert.All(host.Posted, work => Assert.Equal(host.Posted[0], work));
        }

        [Fact]
        public void ALostRestore_KeepsAValueSetMeanwhile()
        {
            var (host, sweep) = LostRestore();
            host.Slider.Write(ControlState.OfNumber(8m));
            host.Later.Dequeue().Work();
            Assert.Equal(8m, host.Slider.Read().Number);
            Assert.Contains(host.Logged, m => m.StartsWith($"Sweep restore {Token(sweep)}: not_restored"));
        }

        [Fact]
        public void TheNextSweep_DoesALostRestoreFirst_AndIsLetIn()
        {
            var gate = new SweepGate();
            var (host, sweep) = LostRestore(gate);
            host.OnUi(() =>
            {
                Assert.True(gate.TryEnter("Height", out var error), error);
                // Before the new sweep reads what its control holds.
                Assert.Equal(3m, host.Slider.Read().Number);
            });
            Assert.Equal(1, sweep.Settled);

            // The dropped try arriving after all, or the timer's, must not let a third sweep in.
            host.Later.Dequeue().Work();
            Assert.Equal(1, sweep.Settled);
            host.OnUi(() => Assert.False(gate.TryEnter("Depth", out _)));
        }

        [Fact]
        public void TriesThatWereOnlyLate_ArrivingTogether_DoItOnce_AndLeaveALaterSweepAlone()
        {
            // An over-budget solve holds Rhino, so the first try and the timer's queue up behind it.
            var gate = new SweepGate();
            var late = new List<Action>();
            var host = new FakeHost(Slider(3m)) { Poster = late.Add };
            var sweep = new Sweep(host, 1, TimeSpan.FromMilliseconds(20), gate, new[] { "1" });
            Assert.Equal("pending", sweep.Restore);
            host.Later.Dequeue().Work();
            Assert.Equal(2, late.Count);

            late[0]();
            Assert.Equal(3m, host.Slider.Read().Number);
            int solves = host.Solves;

            // Another sweep is in, and trying a value of its own, when the second one arrives.
            host.OnUi(() => Assert.True(gate.TryEnter("Width", out _)));
            host.Slider.Write(ControlState.OfNumber(1m));
            late[1]();
            Assert.Equal(1m, host.Slider.Read().Number);
            Assert.Equal(solves, host.Solves);
            Assert.Equal(1, sweep.Settled);
            host.OnUi(() => Assert.False(gate.TryEnter("Depth", out _)));
        }

        [Fact]
        public void TheNextSweep_IsRefused_WhileASolveKeepsTheRestoreWaiting()
        {
            var gate = new SweepGate();
            var (host, _) = LostRestore(gate);
            host.View = new SweepView { Solving = true };
            host.OnUi(() =>
            {
                Assert.False(gate.TryEnter("Height", out var error));
                Assert.Contains("'Width' has not put its control back yet", error);
                Assert.Contains("the new call puts it back first", error);
            });
            Assert.Equal(1m, host.Slider.Read().Number);

            host.View = new SweepView();
            host.OnUi(() => Assert.True(gate.TryEnter("Height", out _)));
            Assert.Equal(3m, host.Slider.Read().Number);
        }

        [Fact]
        public void TriesInTheMiddleOfASolve_WaitForIdleOnce()
        {
            var (host, sweep) = OverBudgetBehindADialog();
            host.Later.Dequeue().Work();
            host.Later.Dequeue().Work();
            host.View = new SweepView();
            host.Idle();
            Assert.False(host.WaitsForIdle);
            Assert.Equal(3m, host.Slider.Read().Number);
            Assert.Equal(1, sweep.Settled);
        }

        [Fact]
        public void WithNobodyToWatchTheLastSolve_TheOriginalValueIsStillSolved()
        {
            // The last Cordyceps component was removed after the last value was read.
            var host = new FakeHost(Slider(3m)) { Refuses = n => n == 2 ? new SolveOutcome(SolveState.NotWatched) : null };
            var sweep = Run(host, "1");
            AssertBackAt(3m, host, sweep);
            Assert.Equal(1, host.UnwatchedSolves);
            Assert.Equal("scheduled", (string)sweep.Reply["restore"]["solve"]["state"]);
            Assert.NotNull(sweep.Reply["warning"]);
        }

        [Fact]
        public void APendingRestore_KeepsAValueSetMeanwhile()
        {
            var (host, sweep) = OverBudgetBehindADialog();
            host.View = new SweepView();
            host.Slider.Write(ControlState.OfNumber(8m));
            host.Idle();
            Assert.Equal(8m, host.Slider.Read().Number);
            Assert.Equal(1, sweep.Settled);
            Assert.Contains(host.Logged, m => m.StartsWith($"Sweep restore {Token(sweep)}: not_restored") && m.Contains("'8'"));
        }

        [Fact]
        public void APendingRestore_LeavesAClosedDocumentAlone()
        {
            var (host, sweep) = OverBudgetBehindADialog();
            host.View = new SweepView { Open = false };
            host.Slider.OnWrite = _ => Assert.Fail("a closed document must not be written to");
            host.Idle();
            Assert.Equal(1, sweep.Settled);
            Assert.Contains(host.Logged, m => m.StartsWith($"Sweep restore {Token(sweep)}: not_restored"));
        }

        [Fact]
        public void ASweepStoppedBeforeItsFirstValue_TouchesNothing()
        {
            var host = new FakeHost(Slider(3m)) { View = new SweepView { FocusError = "Tab B is focused." } };
            host.Slider.OnWrite = _ => Assert.Fail("nothing may be written");
            var sweep = Run(host, "1");
            Assert.Equal("not_focused", sweep.Stopped);
            Assert.Equal("not_needed", sweep.Restore);
            Assert.False(sweep.Result.Success);
            Assert.Equal(1, sweep.Settled);
        }

        [Fact]
        public void ARangeThatNoLongerHoldsTheOriginal_IsNotCalledRestored()
        {
            var host = new FakeHost(Slider(3m));
            host.DuringSolve = _ => host.Slider.Minimum = 5m;
            var sweep = Run(host, "6");
            // The slider clamps 3 to 5, which is what it would make of the original, but not the original.
            Assert.Equal(5m, host.Slider.Read().Number);
            Assert.Equal("not_restored", sweep.Restore);
            Assert.Contains("now holds '5'", (string)sweep.Reply["restore"]["note"]);
            Assert.Equal("5", (string)sweep.Reply["restore"]["holds"]);
            Assert.Equal(50m, host.Result);
        }

        [Fact]
        public void AFailedRestore_IsReported_NotThrown()
        {
            var host = new FakeHost(Slider(3m));
            int writes = 0;
            host.Slider.OnWrite = _ => { if (++writes == 2) throw new InvalidOperationException("jammed"); };
            var sweep = Run(host, "1");
            Assert.False(sweep.Result.Success);
            Assert.Equal("not_restored", sweep.Restore);
            Assert.Contains("jammed", (string)sweep.Reply["error"]);
            Assert.Contains("gh_canvas(action='set') with original", (string)sweep.Reply["restore"]["note"]);
            Assert.Equal("1", (string)sweep.Reply["restore"]["holds"]);
            Assert.Contains(host.Errors, m => m.Contains("jammed"));
            Assert.Equal(1, sweep.Settled);

            host = new FakeHost(Slider(3m)) { Poster = _ => throw new InvalidOperationException("closing") };
            sweep = Run(host, "1");
            Assert.Equal("not_restored", sweep.Restore);
            Assert.Equal(1, sweep.Settled);
        }

        [Fact]
        public async Task ABusyUiThread_LeavesTheRestorePending_AndItHappensWhenTheThreadIsFree()
        {
            using var free = new ManualResetEventSlim();
            var ran = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var host = new FakeHost(Slider(3m)) { Ends = n => n == 1 ? new SolveOutcome(SolveState.OverBudget, 1000) : null };
            host.Poster = work => Task.Run(() =>
            {
                free.Wait();
                work();
                ran.SetResult(true);
            });

            host.SolveTime = TimeSpan.FromSeconds(10);
            var sweep = new Sweep(host, 10, TimeSpan.FromMilliseconds(50), "1", "2");

            // The thread is still held here, so the reply was made without the restore.
            Assert.Equal("pending", sweep.Restore);
            Assert.Equal("over_budget", sweep.Stopped);
            Assert.Equal(1m, host.Slider.Read().Number);
            Assert.Equal(0, sweep.Settled);

            free.Set();
            await ran.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(3m, host.Slider.Read().Number);
            Assert.Equal(1, sweep.Settled);
        }

        #endregion

        #region A trip to the UI thread that is refused

        private static Action RefuseUiCall(int which)
        {
            var calls = 0;
            return () =>
            {
                if (++calls == which)
                    throw UiWaitRefusal.NotStarted(new HostStatus { Ui = UiLiveness.Blocked, ModalInferred = true, HeartbeatAgeMs = 31000 },
                        DateTime.UtcNow, TimeSpan.FromSeconds(30), handedBack: false);
            };
        }

        /// <summary>
        /// The <c>stopped.message</c> of a sweep of 1, 2 and 5 whose trip to the UI thread number
        /// <paramref name="refused"/> is refused: 2 is the read after '1', 3 the step for '2'. For
        /// <see cref="QuotedRefusalTests"/>, which holds it to the guide.
        /// </summary>
        internal static string BusyStop(int refused)
        {
            var sweep = Run(new FakeHost(Slider(3m)) { BeforeUiCall = RefuseUiCall(refused) }, "1", "2", "5");
            Assert.Equal(SweepStop.Busy, sweep.Stopped);
            return (string)sweep.Reply["stopped"]["message"];
        }

        [Fact]
        public void TheReadAfterAValue_RefusedAsBusy_EndsTheSweepAsBusy_WithoutSayingNothingWasDone()
        {
            var host = new FakeHost(Slider(3m)) { BeforeUiCall = RefuseUiCall(2) };

            var sweep = Run(host, "1", "2");

            Assert.Equal(SweepStop.Busy, sweep.Stopped);
            var row = sweep.Reply["steps"][0];
            Assert.Equal("1", (string)row["value"]);
            Assert.Equal("completed", (string)row["solve"]["state"]);
            Assert.Null(row["read"]);
            Assert.StartsWith("The results were not read: Rhino did not take the read in time (", (string)row["unread"]);
            Assert.Equal(new[] { "2" }, sweep.NotRun);
            Assert.DoesNotContain("Nothing was done", sweep.Reply.ToString());
            AssertBackAt(3m, host, sweep);
        }

        [Fact]
        public void TheStepForALaterValue_RefusedAsBusy_KeepsTheRowsThatRan_AndSaysThatValueWasNotSet()
        {
            var host = new FakeHost(Slider(3m)) { BeforeUiCall = RefuseUiCall(3) };

            var sweep = Run(host, "1", "2", "5");

            Assert.Equal(SweepStop.Busy, sweep.Stopped);
            Assert.Single(sweep.Reply["steps"]);
            Assert.Equal("10", (string)sweep.Reply["steps"][0]["read"][0]["result"]);
            Assert.Contains("the step for '2'", (string)sweep.Reply["stopped"]["message"]);
            Assert.Contains("that value was not set", (string)sweep.Reply["stopped"]["message"]);
            Assert.Equal(new[] { "2", "5" }, sweep.NotRun);
            Assert.DoesNotContain("Nothing was done", sweep.Reply.ToString());
            AssertBackAt(3m, host, sweep);
        }

        #endregion

    }
}
