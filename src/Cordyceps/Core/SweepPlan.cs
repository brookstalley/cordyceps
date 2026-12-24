using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.DataTrees;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>One value of a sweep: the caller's text and the validated change it means.</summary>
    public sealed class SweepStep
    {
        public SweepStep(string requested, ControlChange change)
        {
            Requested = requested;
            Change = change ?? throw new ArgumentNullException(nameof(change));
        }

        public string Requested { get; }
        public ControlChange Change { get; }
    }

    /// <summary>
    /// Reads and validates the arguments of <c>gh_document(action='sweep')</c>. Everything here
    /// happens before the control is touched, so a refused call has changed nothing.
    /// </summary>
    public static class SweepPlan
    {
        public const int MaxValues = 50;

        /// <summary>Lower than <c>tree</c>'s limit, because every entry is reported once per value.</summary>
        public const int MaxReads = 10;

        /// <summary>
        /// Read <c>values</c>, a JSON array of numbers, strings and booleans, as the text
        /// <c>gh_canvas(action='set')</c> would take for each.
        /// </summary>
        public static bool TryParseValues(string json, out IReadOnlyList<string> values, out string error)
        {
            values = null;
            error = null;

            JToken root;
            try
            {
                root = ParseHelpers.ParseJsonKeepingText(json ?? string.Empty);
            }
            catch (JsonException ex)
            {
                error = $"'values' is not valid JSON: {ex.Message}";
                return false;
            }

            if (!(root is JArray array))
            {
                error = "'values' must be a JSON array, e.g. [1, 2.5, 4] or [\"Low\", \"High\"]";
                return false;
            }
            if (array.Count == 0 || array.Count > MaxValues)
            {
                error = $"'values' must hold 1-{Text(MaxValues)} values (got {Text(array.Count)})"
                    + (array.Count == 0 ? "" : "; sweep the rest in another call");
                return false;
            }

            var lines = json.Replace("\r\n", "\n").Split('\n', '\r');
            var texts = new List<string>(array.Count);
            for (int i = 0; i < array.Count; i++)
            {
                switch (array[i].Type)
                {
                    case JTokenType.String:
                        texts.Add((string)array[i]);
                        break;
                    case JTokenType.Integer:
                    case JTokenType.Float:
                        texts.Add(Written(array[i], lines));
                        break;
                    case JTokenType.Boolean:
                        // JSON's own spelling, which is what the caller wrote.
                        texts.Add((bool)array[i] ? "true" : "false");
                        break;
                    default:
                        error = $"values[{Text(i)}] must be a number, a string or true/false";
                        return false;
                }
            }
            values = texts;
            return true;
        }

        // A number as the caller wrote it. Its value alone would turn 1.0 into "1", which names another
        // item of a value list, or none. The parser keeps where the number ends, not its text.
        private static string Written(JToken number, string[] lines)
        {
            var at = (IJsonLineInfo)number;
            var line = lines[at.LineNumber - 1];
            int start = at.LinePosition;
            while (start > 0 && (char.IsLetterOrDigit(line[start - 1]) || line[start - 1] is '.' or '+' or '-'))
                start--;
            return line.Substring(start, at.LinePosition - start);
        }

        /// <summary>
        /// Read <c>read</c>: the entries of <c>gh_inspect(action='tree')</c>'s <c>ids</c>, fewer of them.
        /// </summary>
        public static bool TryParseReads(string json, out IReadOnlyList<TreeTarget> targets, out string error) =>
            TreeRequestParser.TryParseList(json, "read", MaxReads, out targets, out error);

        /// <summary>
        /// Plan every value against <paramref name="control"/>, or name every one it cannot take.
        /// </summary>
        public static bool TryPlan(IControl control, IReadOnlyList<string> values, out IReadOnlyList<SweepStep> steps, out string error)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            var planned = new List<SweepStep>();
            var errors = new List<string>();
            for (int i = 0; i < values.Count; i++)
            {
                if (ControlChange.TryPlan(control, values[i], out var change, out var refused))
                    planned.Add(new SweepStep(values[i], change));
                else
                    errors.Add($"values[{Text(i)}]: {refused}");
            }

            steps = errors.Count == 0 ? planned : null;
            error = errors.Count == 0 ? null : $"Nothing was changed. {string.Join("; ", errors)}";
            return errors.Count == 0;
        }

        /// <summary>
        /// What <paramref name="control"/> holds in <paramref name="state"/>, as text; a value list's
        /// items by name. <see cref="CanSet"/> says whether <c>set</c> makes the same of it. It can differ from what
        /// <c>get</c> reports, which names one item and applies a slider's own expression.
        /// </summary>
        public static string ValueText(IControl control, ControlState state)
        {
            switch (control.Kind)
            {
                case ControlKind.Slider: return SliderConfig.NumberText(state.Number);
                case ControlKind.Toggle: return state.On ? "true" : "false";
                case ControlKind.ValueList when state.Selected.Count == 0: return "(none)";
                case ControlKind.ValueList:
                    return string.Join(", ", state.Selected.Where(i => i < control.Items.Count).Select(i => control.Items[i].Name));
                default: return state.Text;
            }
        }

        /// <summary>
        /// Whether <c>set</c> with <paramref name="text"/> makes the control hold
        /// <paramref name="state"/>. In a value list it selects exactly one item, the first whose name
        /// or value matches, which need not be the one meant.
        /// </summary>
        public static bool CanSet(IControl control, ControlState state, string text) =>
            ControlChange.TryPlan(control, text, out var change, out _) && change.Target.Equals(state);

        /// <summary>
        /// The selection <paramref name="state"/> of a value list holding <paramref name="before"/>, as
        /// it is written now that it holds <paramref name="after"/>: a selection is kept by position,
        /// which an edit of the items moves. Null when a selected item is not there exactly once.
        /// Other controls' states do not depend on items and come back as they are.
        /// </summary>
        public static ControlState Follow(ControlState state, IReadOnlyList<(string Name, string Value)> before, IReadOnlyList<(string Name, string Value)> after)
        {
            if (state?.Selected == null || before.SequenceEqual(after)) return state;
            var moved = new List<int>();
            foreach (var index in state.Selected)
            {
                var places = Enumerable.Range(0, after.Count).Where(i => after[i].Equals(before[index])).ToList();
                if (places.Count != 1) return null;
                moved.Add(places[0]);
            }
            return ControlState.OfSelection(moved);
        }

        /// <summary>
        /// The reply refusing a sweep because a solver switch is off, or null when a solve can run. Asked
        /// before the control is touched: setting it clears every result downstream, and with no
        /// solve to follow they would stay empty even after it is put back.
        /// </summary>
        public static string SolverRefusal(SolveState? refusal, bool documentEnabled)
        {
            if (refusal == null) return null;
            return new JObject
            {
                ["success"] = false,
                ["error"] = $"Nothing was changed. A sweep solves once per value, and no solve can run now ({SolvePolicy.Name(refusal.Value)}); solve.remedy says what to do.",
                ["solve"] = new SolveOutcome(refusal.Value, elapsedMs: 0, documentEnabled: documentEnabled).ToField()
            }.ToString(Formatting.None);
        }

        /// <summary>
        /// Why this control cannot be swept, or null. Each is a case where the sweep would return
        /// rows that mean nothing, or could not keep its promise to put the control back.
        /// </summary>
        public static string ControlRefusal(string name, bool inClusterEditor, bool disabled, bool wired)
        {
            // The edited document closes with the cluster editor, which then takes over whatever the
            // control holds at that moment.
            if (inClusterEditor)
                return "Nothing was changed. sweep is not available inside a cluster editor, because leaving the editor during a sweep would keep a swept value. Return to the parent definition.";
            if (disabled)
                return $"Nothing was changed. '{name}' is disabled, so it passes nothing on whatever it is set to. Enable it first: gh_canvas(action='enable', enabled=true).";
            if (wired)
                return $"Nothing was changed. '{name}' takes its value from a wire, so setting it has no effect. Sweep the control at the start of that wire instead.";
            return null;
        }

        /// <summary>The note for objects read that the control does not feed, or null when there are none.</summary>
        public static string UnfedNote(IReadOnlyCollection<string> names) => names.Count == 0
            ? null
            : $"Not downstream of the control by wires, so the sweep is not expected to change it: {string.Join(", ", names)}.";

        /// <summary>
        /// Whether <paramref name="status"/> shows the UI thread held: by a call's own work, or by
        /// something that let two of its one-second heartbeats pass.
        /// </summary>
        public static bool UiHeld(HostStatus status) => status.UiWorkInProgress || status.HeartbeatAgeMs > 2000;

        internal static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>What is known about one object that solves at every step: the control, or one downstream of it.</summary>
    public sealed class SweepObject
    {
        public Guid Id { get; init; }
        public string Name { get; init; }

        /// <summary>Grasshopper's id for the kind of component.</summary>
        public Guid TypeId { get; init; }

        /// <summary>Disabled objects do not solve.</summary>
        public bool Disabled { get; init; }

        /// <summary>The Cordyceps component itself.</summary>
        public bool IsBridge { get; init; }

        public bool IsScript { get; init; }
        public bool IsCluster { get; init; }

        /// <summary>From one of the libraries Grasshopper counts as its own. False when that is not known.</summary>
        public bool IsOwnLibrary { get; init; }

        /// <summary>A panel set to stream its contents to a file.</summary>
        public bool StreamsToFile { get; init; }

        public bool IsRecorder { get; init; }

        /// <summary>A Data Recorder that is recording.</summary>
        public bool Records { get; init; }

        /// <summary>A Data Dam in any mode but Always.</summary>
        public bool DamHolds { get; init; }
    }

    /// <summary>
    /// Which objects a sweep must not solve repeatedly without the caller's word. Few components can
    /// be recognised as acting on the world, so whatever could hide such an act (a script, a cluster,
    /// another developer's component) is named too, rather than guessed about. What this cannot see
    /// is in the action's help, and must stay there: a silent miss would be read as "safe".
    /// </summary>
    public static class SweepEffects
    {
        /// <summary>
        /// Components of Grasshopper's own that act on the world when they solve, by type id.
        /// Found by reading the libraries installed with Rhino 8; a later Rhino can add others.
        /// </summary>
        private static readonly Dictionary<Guid, string> Writers = new Dictionary<Guid, string>
        {
            [new Guid("dcd23728-8e0e-4241-94b3-7cc3985031dd")] = "writes a data file (Data Output)",
            [new Guid("1fae4c7a-d84a-4f04-8400-179e13193381")] = "adds, changes or deletes objects in the Rhino document (Content Cache)",
            [new Guid("72030d3d-12fc-4f1f-8565-c924781eef67")] = "writes a file when its Export input is true (Export Model Block Definition)",
            [new Guid("c20abb6a-c8da-48ae-9ed8-285bc09e00ff")] = "writes a file when its Export input is true (Export Hatch Pattern)",
        };

        /// <summary>Why solving <paramref name="obj"/> once per value may do something lasting, or null.</summary>
        public static string Why(SweepObject obj)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            if (obj.Disabled) return null;
            if (Writers.TryGetValue(obj.TypeId, out var writes)) return writes;
            if (obj.StreamsToFile) return "a panel that streams its contents to a file";
            if (obj.Records) return "a Data Recorder that is recording: it keeps every step's data after the control is put back";
            if (obj.IsScript) return "a script, which can do anything";
            if (obj.IsCluster) return "a cluster, whose contents were not checked";
            if (!obj.IsOwnLibrary) return "not one of Grasshopper's own components, so what it does is not known";
            return null;
        }

        /// <summary>
        /// The objects among <paramref name="solved"/> with a <see cref="Why"/>, as the reply's
        /// <c>sideEffects</c>, in the order given.
        /// </summary>
        public static JArray Find(IEnumerable<SweepObject> solved) => Name(solved, Why);

        /// <summary>The objects <paramref name="why"/> has a reason for, as a reply names them.</summary>
        internal static JArray Name(IEnumerable<SweepObject> objects, Func<SweepObject, string> why) =>
            new JArray(objects.Select(o => (Object: o, Why: why(o))).Where(x => x.Why != null).Select(x => new JObject
            {
                ["id"] = x.Object.Id.ToString(),
                ["name"] = x.Object.Name,
                ["why"] = x.Why
            }));

        /// <summary>
        /// The reply refusing the sweep before anything runs, or null when it may go ahead. Feeding
        /// the Cordyceps component is refused whatever the caller allows: each step would re-solve the
        /// component that is serving this call.
        /// </summary>
        public static string Refusal(IReadOnlyList<SweepObject> solved, bool allowed, int values)
        {
            if (solved.Any(o => o.IsBridge && !o.Disabled))
                return ResponseHelpers.ErrorResponse("Nothing was changed. This control feeds the Cordyceps component, so sweeping it would restart the server that is answering this call.");

            var found = Find(solved);
            if (found.Count == 0 || allowed) return null;
            return new JObject
            {
                ["success"] = false,
                ["error"] = $"Nothing was changed. The {SweepPlan.Text(found.Count)} object(s) in sideEffects would solve once per value ({SweepPlan.Text(values)}) and usually once more when the control is put back. "
                    + "Each may write files, change the Rhino document, send requests or keep data every time it solves. "
                    + "If repeating that is harmless here, call again with allowSideEffects=true; if you cannot tell, ask the human, or disable those objects first (gh_canvas(action='enable', enabled=false)).",
                ["sideEffects"] = found
            }.ToString(Formatting.None);
        }
    }

    /// <summary>
    /// One sweep at a time in this Rhino. A second one started before the first has put its control
    /// back would take the first one's value for the original and restore that.
    /// </summary>
    public sealed class SweepGate
    {
        public static readonly SweepGate Shared = new SweepGate();

        private string _running;
        private Action _putBack;

        /// <summary>
        /// True when the caller may sweep and must call <see cref="Leave"/>; otherwise why not. A
        /// restore that is still waiting is tried here first, so one that Rhino dropped cannot keep
        /// every later sweep out. UI thread only.
        /// </summary>
        public bool TryEnter(string control, out string error)
        {
            Volatile.Read(ref _putBack)?.Invoke();
            var other = Interlocked.CompareExchange(ref _running, control ?? string.Empty, null);
            error = other == null ? null
                : Volatile.Read(ref _putBack) == null
                    ? $"Nothing was changed. A sweep of '{other}' is still running. Wait for its reply, then call again."
                    : $"Nothing was changed. A sweep of '{other}' has not put its control back yet, because Grasshopper is in the middle of a solve. "
                      + "Poll gh_inspect(action='connection') until solving is false, then call again: the new call puts it back first.";
            return other == null;
        }

        /// <summary>
        /// The sweep that is in has set its last value, and <paramref name="putBack"/> puts its control
        /// back if it can do so now. It may be called more than once, on the UI thread.
        /// </summary>
        public void Restoring(Action putBack) => Volatile.Write(ref _putBack, putBack);

        public void Leave()
        {
            Volatile.Write(ref _putBack, null);
            Interlocked.Exchange(ref _running, null);
        }
    }

    /// <summary>A solve the host was asked for: refused at once, or one to wait for.</summary>
    public sealed class SweepSolve
    {
        private SweepSolve(SolveOutcome refused, Func<TimeSpan, SolveOutcome> wait)
        {
            Refused = refused;
            Wait = wait;
        }

        public static SweepSolve RefusedWith(SolveOutcome outcome) => new SweepSolve(outcome ?? throw new ArgumentNullException(nameof(outcome)), null);
        public static SweepSolve Scheduled(Func<TimeSpan, SolveOutcome> wait) => new SweepSolve(null, wait ?? throw new ArgumentNullException(nameof(wait)));

        /// <summary>Set when no solve was scheduled.</summary>
        public SolveOutcome Refused { get; }

        /// <summary>Waits for the solve within a budget, off the UI thread and holding no lock.</summary>
        public Func<TimeSpan, SolveOutcome> Wait { get; }
    }

    /// <summary>Where the swept document and control stand, looked at afresh in each UI call.</summary>
    public sealed class SweepView
    {
        /// <summary>The document the sweep started on is still open, focused or not.</summary>
        public bool Open { get; init; } = true;

        /// <summary>Why a call may not work on that document now (another tab is focused, or the pin refuses); null when it may.</summary>
        public string FocusError { get; init; }

        /// <summary>The control is still in the document.</summary>
        public bool HasControl { get; init; } = true;

        /// <summary>The document's own solver switch.</summary>
        public bool SolverOn { get; init; } = true;

        /// <summary>Grasshopper's global solver switch.</summary>
        public bool SolutionsOn { get; init; } = true;

        /// <summary>
        /// The document is solving right now. The UI thread can be asked for work then, because a
        /// dialog shown by a component keeps answering it, but an object must not be changed:
        /// Grasshopper answers that with an error dialog of its own.
        /// </summary>
        public bool Solving { get; init; }

        /// <summary>
        /// The newest undo record's id; empty when there is none. A canvas edit, a person's or a
        /// call's, adds one, and undoing one uncovers another, so a different id means the canvas was
        /// edited. Some edits add none; <see cref="ISweepHost.Watch"/> sees those.
        /// </summary>
        public Guid LastEdit { get; init; }

        /// <summary>That record's name, as Grasshopper's undo list shows it.</summary>
        public string LastEditName { get; init; }
    }

    /// <summary>
    /// Grasshopper as <see cref="SweepRun"/> needs it. The members say which thread they are called
    /// on; none of them decides anything.
    /// </summary>
    public interface ISweepHost
    {
        /// <summary>The control as the latest <see cref="Look"/> found it, a value list's items included.</summary>
        IControl Control { get; }

        /// <summary>
        /// What has recomputed since the sweep was planned, among the control and everything that feeds
        /// what is read.
        /// </summary>
        SweepWatch Watch { get; }

        /// <summary>Run <paramref name="work"/> on the UI thread under the document lock, and wait for it.</summary>
        void OnUiThread(Action work);

        /// <summary>
        /// Ask for <paramref name="work"/> to run on the UI thread, and return without waiting; never
        /// throws. Rhino can drop it: it runs what is queued as one batch, and a callback that throws,
        /// anyone's, loses the ones behind it. If Rhino refuses it (it is closing),
        /// <paramref name="refused"/> is told instead, on any thread, possibly before this returns.
        ///
        /// <para>Not a queue: while one post is in flight (on macOS, until the UI thread has run it),
        /// only the most recent work and its <paramref name="refused"/> are kept for the post after
        /// it. That loses nothing only because the run posts one work, its restore attempt, which
        /// is safe to run again; a second kind of work posted here could replace the first.</para>
        /// </summary>
        void Post(Action work, Action<Exception> refused);

        /// <summary>Run <paramref name="work"/> once <paramref name="delay"/> has passed, off the UI thread.</summary>
        void After(TimeSpan delay, Action work);

        /// <summary>
        /// Run <paramref name="work"/> on the UI thread the next time Rhino is idle, never before
        /// this returns. UI thread only. A solve can still be running then.
        /// </summary>
        void WhenIdle(Action work);

        /// <summary>
        /// Something other than a solve keeps Rhino's UI thread from its queue now, so a scheduled solve
        /// cannot begin. Any thread.
        /// </summary>
        bool UiHeld { get; }

        /// <summary>UI thread only.</summary>
        SweepView Look();

        /// <summary>Mark the control, and so everything downstream, to be recomputed. UI thread only.</summary>
        void Expire();

        /// <summary>
        /// Schedule a solve of what is expired. Refused as <see cref="SolveState.NotWatched"/> when
        /// nothing listens for its end any more. UI thread only.
        /// </summary>
        SweepSolve Solve();

        /// <summary>
        /// Schedule a solve that nobody will be told the end of, for when the last Cordyceps component
        /// is gone and the canvas must still not be left with empty results. UI thread only.
        /// </summary>
        void SolveUnwatched();

        /// <summary>The objects the caller asked to read, as they are now. UI thread only.</summary>
        JArray Read();

        void Log(string message);

        /// <summary>Record a failure where the human sees it too.</summary>
        void LogError(string message);
    }

    /// <summary>Why a sweep ended before its last value.</summary>
    public sealed class SweepStop
    {
        public SweepStop(string reason, string message)
        {
            Reason = reason;
            Message = message;
        }

        /// <summary>A stable word: one of the constants here, or a solve state's name.</summary>
        public string Reason { get; }
        public string Message { get; }

        public const string OutOfTime = "out_of_time";
        public const string NotFocused = "not_focused";
        public const string DocumentClosed = "document_closed";
        public const string ControlChanged = "control_changed";
        public const string ControlRemoved = "control_removed";
        public const string CanvasChanged = "canvas_changed";
        public const string Recomputed = "recomputed";
        public const string Busy = "busy";
        public const string Failed = "failed";
    }

    /// <summary>One value that was set, and what came of it.</summary>
    public sealed class SweepRow
    {
        public SweepRow(SweepStep step, ControlState held)
        {
            Step = step;
            Held = held;
        }

        public SweepStep Step { get; }

        /// <summary>What the control held, which for a slider can differ from what was asked.</summary>
        public ControlState Held { get; }

        /// <summary>How the solve ended; null when that is not known.</summary>
        public SolveOutcome Solve { get; set; }

        /// <summary>Null when the results were not read.</summary>
        public JArray Read { get; set; }

        /// <summary>Why the results were not read, when the solve does not say it.</summary>
        public string Unread { get; set; }

        /// <summary>The value fields are those of <c>gh_canvas(action='set')</c>, written by the same code.</summary>
        public JObject ToJson()
        {
            var row = new JObject();
            foreach (var field in Step.Change.Reply(null, null, Step.Requested, Held))
                if (field.Key == "value" || field.Key == "requested" || field.Key == "note")
                    row[field.Key] = JToken.FromObject(field.Value);
            if (Solve != null) row["solve"] = Solve.ToField();
            if (Read != null) row["read"] = Read;
            if (Unread != null) row["unread"] = Unread;
            return row;
        }
    }

    /// <summary>What became of the control at the end.</summary>
    public enum SweepRestoreState
    {
        /// <summary>The sweep stopped before it set the control.</summary>
        NotNeeded,

        /// <summary>The control holds what it held before the sweep.</summary>
        Restored,

        /// <summary>The UI thread is still busy; the control goes back as soon as it is free.</summary>
        Pending,

        /// <summary>The control does not hold what it held before, and nothing more will be done.</summary>
        NotRestored
    }

    /// <summary>The end of a sweep as the control sees it.</summary>
    public sealed class SweepRestore
    {
        public SweepRestore(SweepRestoreState state, string note = null, SweepSolve scheduled = null, SweepView view = null)
        {
            State = state;
            Note = note;
            Scheduled = scheduled;
            View = view;
        }

        public SweepRestoreState State { get; }
        public string Note { get; }

        /// <summary>The solve of the original value, before it was waited for.</summary>
        internal SweepSolve Scheduled { get; }

        /// <summary>What the restore found; null when it did not get to look.</summary>
        internal SweepView View { get; }

        /// <summary>What the control holds instead of its old value; null when it is back or that is not known.</summary>
        public string Holds { get; init; }

        /// <summary>How the solve of the original value ended; null when none was needed or possible.</summary>
        public SolveOutcome Solve { get; set; }

        public static string Name(SweepRestoreState state)
        {
            switch (state)
            {
                case SweepRestoreState.NotNeeded: return "not_needed";
                case SweepRestoreState.Restored: return "restored";
                case SweepRestoreState.Pending: return "pending";
                case SweepRestoreState.NotRestored: return "not_restored";
                default: throw new ArgumentOutOfRangeException(nameof(state), state, null);
            }
        }

        public JObject ToJson()
        {
            var json = new JObject { ["state"] = Name(State) };
            if (Holds != null) json["holds"] = Holds;
            if (Note != null) json["note"] = Note;
            if (Solve != null) json["solve"] = Solve.ToField();
            return json;
        }
    }

    /// <summary>
    /// Runs a planned sweep: for each value, set the control and schedule a solve in one short UI
    /// call, wait for the solve holding nothing, and read the results in another. Then put the control
    /// back, whatever happened. One instance runs once, on a thread that is not the UI thread.
    ///
    /// <para>The document lock is taken for each UI call and never across a wait, so other calls run
    /// between steps. That also lets them, or a person, change what the sweep is working on, so
    /// every UI call looks at the document and the control again before it does anything.</para>
    /// </summary>
    public sealed class SweepRun
    {
        /// <summary>
        /// The least time given to the UI thread to put the control back. The budget can be spent by
        /// then, and a free thread answers in far less.
        /// </summary>
        public static readonly TimeSpan RestorePatience = TimeSpan.FromSeconds(2);

        /// <summary>
        /// The least time a value is started with. Its solve is scheduled a moment ahead and must then
        /// get its turn; with less, it would be reported as a solve that never started.
        /// </summary>
        public static readonly TimeSpan LeastStep = TimeSpan.FromMilliseconds(250);

        /// <summary>When the restore is first asked for again; each gap after that is twice as long.</summary>
        public static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(1);

        /// <summary>The longest gap between two tries at the restore.</summary>
        public static readonly TimeSpan LongestRetry = TimeSpan.FromSeconds(30);

        private readonly ISweepHost _host;
        private readonly ControlChange _original;
        private readonly IReadOnlyList<SweepStep> _steps;
        private readonly TimeSpan _timeout;
        private readonly Action _settled;
        private readonly Action<Action> _restoring;
        private readonly Func<TimeSpan> _elapsed;
        private readonly TimeSpan _patience;

        private readonly List<SweepRow> _rows = new List<SweepRow>();
        private TimeSpan _longest;
        private bool _touched;

        // What the control holds if nobody else changed it. Null when a write threw and the control
        // could not be read either: then whatever it holds is taken for ours, and put back.
        private ControlState _held;

        // The newest undo record when the sweep was planned. The sweep adds none.
        private readonly Guid _lastEdit;

        // Names this sweep in the log, where an earlier one can have left the same words.
        private readonly string _token = Guid.NewGuid().ToString("N").Substring(0, 8);

        // Taken at the start, when the original's indices still mean the original's items.
        private readonly string _originalText;
        private readonly IReadOnlyList<(string Name, string Value)> _originalItems;

        // The canvas shows _held, solved.
        private bool _solved;

        // The restore has run, or never will. Set on the UI thread, except when it could not be queued.
        // 1 once the restore is decided: put back, failed, or refused. Claimed once, by whichever
        // of the UI-thread attempt and a refusal from Rhino's queue comes first.
        private int _restoreClaim;

        private bool _restoreRan => Volatile.Read(ref _restoreClaim) != 0;

        private bool ClaimRestore() => Interlocked.CompareExchange(ref _restoreClaim, 1, 0) == 0;

        // Something the control feeds recomputed after results were read, as the restore found it.
        private SweepStop _unsettled;

        private bool AnyRead => _rows.Any(r => r.Read != null);

        /// <param name="host">Grasshopper.</param>
        /// <param name="original">The control as it was, taken in the UI call that planned <paramref name="steps"/>.</param>
        /// <param name="lastEdit"><see cref="SweepView.LastEdit"/> in that same call, so that an edit made before the first step is noticed too.</param>
        /// <param name="steps">The planned values.</param>
        /// <param name="timeout">The budget for the whole sweep, the last solve included.</param>
        /// <param name="settled">Called once, when the sweep will not touch the control again; that can be after <see cref="Run"/> returns.</param>
        /// <param name="elapsed">Time since the sweep began; defaults to a stopwatch.</param>
        /// <param name="patience">Defaults to <see cref="RestorePatience"/>.</param>
        /// <param name="restoring">Given the restore before it is queued, for someone else to try it too: <see cref="SweepGate.Restoring"/>.</param>
        public SweepRun(ISweepHost host, ControlChange original, Guid lastEdit, IReadOnlyList<SweepStep> steps, TimeSpan timeout,
            Action settled, Func<TimeSpan> elapsed = null, TimeSpan? patience = null, Action<Action> restoring = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _original = original ?? throw new ArgumentNullException(nameof(original));
            _steps = steps ?? throw new ArgumentNullException(nameof(steps));
            _settled = settled ?? throw new ArgumentNullException(nameof(settled));
            _restoring = restoring ?? (_ => { });
            _timeout = timeout;
            _patience = patience ?? RestorePatience;
            if (elapsed == null)
            {
                var watch = Stopwatch.StartNew();
                elapsed = () => watch.Elapsed;
            }
            _elapsed = elapsed;
            _held = original.Target;
            _lastEdit = lastEdit;
            _originalText = SweepPlan.ValueText(host.Control, original.Target);
            _originalItems = ItemsOf(host.Control);
        }

        private TimeSpan Remaining => _timeout - _elapsed();

        private static IReadOnlyList<(string Name, string Value)> ItemsOf(IControl control) =>
            control.Kind == ControlKind.ValueList ? control.Items.ToList() : new List<(string Name, string Value)>();

        // A state the sweep knows, as the control's items stand now; null when it no longer can be.
        private ControlState Now(ControlState state) => SweepPlan.Follow(state, _originalItems, ItemsOf(_host.Control));

        public SweepResult Run()
        {
            SweepStop stop;
            try
            {
                stop = RunSteps();
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- the control must be put back whatever a step threw (a busy document, a component's own failure), and the caller must still get the rows that ran
            {
                _host.LogError($"Sweep step failed: {ex}");
                stop = new SweepStop(SweepStop.Failed, $"a step failed: {ex.Message}");
            }

            var restore = Restore();
            stop = Doubt(Explain(stop, restore.View), restore);
            if (stop != null || restore.State != SweepRestoreState.Restored)
                _host.Log($"Sweep ended after {_rows.Count} of {_steps.Count} values ({stop?.Reason ?? "all ran"}); control {SweepRestore.Name(restore.State)}, original value '{_originalText}'");
            return new SweepResult(_originalText, _steps, _rows, stop, restore);
        }

        private SweepStop RunSteps()
        {
            foreach (var step in _steps)
            {
                if (!TimeForAStep)
                    return OutOfTimeStop(waited: false);

                var began = _elapsed();
                SweepStop blocked = null;
                SweepSolve solve = null;
                try
                {
                    _host.OnUiThread(() =>
                    {
                        var now = _host.Look();
                        blocked = Blocked(now) ?? SwitchedOff(now, step);
                        // Asked again, because this call may have waited for its turn behind other work.
                        if (blocked == null && !TimeForAStep) blocked = OutOfTimeStop(waited: true);
                        if (blocked != null) return;
                        _touched = true;
                        _solved = false;
                        _host.Watch.Own(() =>
                        {
                            try
                            {
                                _held = step.Change.Apply(() => { });
                            }
                            catch
                            {
                                _held = NodeRead.Try(() => _host.Control.Read(), _ => null);
                                throw;
                            }
                            // Every step solves, even one that asks for the value already held, so that no
                            // row reports results left by some earlier solve.
                            _host.Expire();
                        });
                        solve = _host.Solve();
                    });
                }
                catch (DocumentBusyException busy)
                {
                    return StepNotTaken(step, busy);
                }
                if (blocked != null) return blocked;

                var row = new SweepRow(step, _held);
                _rows.Add(row);
                row.Solve = solve.Refused ?? solve.Wait(Remaining);
                if (row.Solve.State == SolveState.NotStarted && _host.UiHeld)
                {
                    row.Solve = null;
                    row.Unread = "The results were not read: Rhino was busy with other work, so the solve had not begun when the time was used up.";
                    return new SweepStop(SweepStop.OutOfTime, $"Rhino was busy with other work until the time was used up, so the solve for '{step.Requested}' had not begun. "
                        + "Call again when Rhino is free (gh_inspect(action='connection')), or pass a larger timeout.");
                }
                if (row.Solve.State != SolveState.Completed)
                    return SolveStop(row);

                SweepView view = null;
                try
                {
                    _host.OnUiThread(() =>
                    {
                        view = _host.Look();
                        blocked = Blocked(view);
                        if (blocked == null && !SolvedNothing(row, view))
                            row.Read = _host.Read();
                    });
                }
                catch (DocumentBusyException busy)
                {
                    return ReadNotTaken(row, busy);
                }
                if (SolvedNothing(row, view))
                {
                    row.Solve = blocked == null ? new SolveOutcome(SolveState.SolverDisabled, row.Solve.ElapsedMs, documentEnabled: false) : null;
                    blocked ??= SolveStop(row);
                }
                if (blocked != null)
                {
                    row.Unread = $"The results were not read: {blocked.Message}";
                    return blocked;
                }

                _solved = true;
                var took = _elapsed() - began;
                if (took > _longest) _longest = took;
            }
            return null;
        }

        // Room for one more step and for the solve that follows the restore, each as long as the
        // longest so far. The first step has nothing to go by, so any useful time will do.
        private bool TimeForAStep => Remaining >= LeastStep && Remaining >= _longest + _longest;

        // A document switched off meanwhile still ends its solves, having computed nothing, and
        // Grasshopper then times none.
        private static bool SolvedNothing(SweepRow row, SweepView view) => !view.SolverOn && row.Solve?.SolveMs == null;

        // Before the control is touched, for the reason SweepPlan.SolverRefusal gives.
        private static SweepStop SwitchedOff(SweepView view, SweepStep step)
        {
            var refusal = SolvePolicy.Refusal(view.SolverOn, view.SolutionsOn);
            if (refusal == null) return null;
            var name = SolvePolicy.Name(refusal.Value);
            return new SweepStop(name, $"no solve could run any more ({name}), so '{step.Requested}' was not set. {SolvePolicy.Remedy(refusal.Value, view.SolverOn)}");
        }

        /// <summary>Why the sweep may not go on with what it finds; null when it may. UI thread only.</summary>
        private SweepStop Blocked(SweepView view)
        {
            var gone = Gone(view);
            if (gone != null) return gone;
            if (view.Solving) return new SweepStop(SweepStop.Busy, "Grasshopper is in the middle of another solve, probably behind a dialog a component is showing.");
            var now = _host.Control.Read();
            if (!now.Equals(Now(_held)))
                return new SweepStop(SweepStop.ControlChanged, $"someone set the control to '{SweepPlan.ValueText(_host.Control, now)}' while the sweep was running.");
            if (!ItemsOf(_host.Control).SequenceEqual(_originalItems))
                return new SweepStop(SweepStop.CanvasChanged, "someone changed the value list's items while the sweep was running.");
            if (view.LastEdit != _lastEdit)
                return new SweepStop(SweepStop.CanvasChanged, "someone edited the canvas while the sweep was running"
                    + (string.IsNullOrEmpty(view.LastEditName) ? "" : $" (the newest step in the undo list is now '{view.LastEditName}')")
                    + ", so rows from before and after it could not be compared.");
            if (_host.Watch.Input is { } input)
                return new SweepStop(SweepStop.CanvasChanged, $"'{input}' feeds what is being read, and something other than the sweep changed or recomputed it, so rows from before and after that could not be compared.");
            return Unsettled();
        }

        private SweepStop Unsettled() => _host.Watch.Swept is { } name
            ? new SweepStop(SweepStop.Recomputed, $"'{name}' recomputed after a solve had ended, without the sweep asking. A trigger, a loop or a solver that works on over several solves does that, and so can a person. "
                + "A row can then hold a passing result, the last one with results included, so do not rely on these rows. Read something that does not depend on it, or have it switched off first.")
            : null;

        // Null too when a person's edit accounts for it: an edit, the removal of the control and a value
        // set on it all expire what follows. The two cannot be told apart, and the edit is the likelier.
        // A closed document has no edit to ask about, and closing it expires nothing.
        private SweepStop Unsettled(SweepView view)
        {
            var edited = view.Open && (view.LastEdit != _lastEdit || !view.HasControl
                || (_held != null && !_host.Control.Read().Equals(Now(_held))));
            return edited ? null : Unsettled();
        }

        /// <summary>
        /// The stop, once something that recomputed after results were read is counted in. It
        /// makes the rows themselves doubtful, so it is said instead of "out of time", which invites the
        /// caller to use them and go on, and beside any other reason. A person's edit is a reason already.
        /// </summary>
        private SweepStop Doubt(SweepStop stop, SweepRestore restore)
        {
            if (!AnyRead) return stop;
            // A restore that is still waiting has not looked: what keeps it waiting can be that very solve.
            var unsettled = restore.View == null ? Unsettled() : _unsettled;
            if (unsettled == null) return stop;
            switch (stop?.Reason)
            {
                case null:
                case SweepStop.OutOfTime:
                    return unsettled;
                case SweepStop.Recomputed:
                case SweepStop.CanvasChanged:
                case SweepStop.ControlChanged:
                case SweepStop.ControlRemoved:
                    return stop;
                default:
                    return new SweepStop(stop.Reason, $"{stop.Message} Also, {unsettled.Message}");
            }
        }

        private static SweepStop Gone(SweepView view)
        {
            if (!view.Open) return new SweepStop(SweepStop.DocumentClosed, "the document was closed or replaced.");
            if (!view.HasControl) return new SweepStop(SweepStop.ControlRemoved, "the control was removed from the canvas.");
            if (view.FocusError != null) return new SweepStop(SweepStop.NotFocused, $"the document is no longer the one calls may work on. {view.FocusError}");
            return null;
        }

        private static SweepStop SolveStop(SweepRow row)
        {
            var name = SolvePolicy.Name(row.Solve.State);
            return new SweepStop(name, $"the solve for '{row.Step.Requested}' did not complete ({name}); its solve.remedy says what to do.");
        }

        // A trip to the UI thread refused (DocumentBusyException) ends the sweep as busy, in words of
        // its own: the refusal's message says nothing was done, which is false once a value was set.
        private SweepStop StepNotTaken(SweepStep step, DocumentBusyException busy) =>
            new SweepStop(SweepStop.Busy,
                $"Rhino did not take the step for '{step.Requested}' in time ({UiWaitRefusal.Cause(busy)}), so that value was not set. "
                + "Call again with the values in notRun when gh_inspect(action='connection') shows Rhino free.");

        private SweepStop ReadNotTaken(SweepRow row, DocumentBusyException busy)
        {
            var cause = UiWaitRefusal.Cause(busy);
            row.Unread = $"The results were not read: Rhino did not take the read in time ({cause}). The value was set and its solve ran.";
            return new SweepStop(SweepStop.Busy,
                $"Rhino did not take the read after '{row.Step.Requested}' in time ({cause}). "
                + "Call again with the values in notRun, and that one, when gh_inspect(action='connection') shows Rhino free.");
        }

        /// <param name="waited">The time went while the sweep waited for its turn on Rhino's UI thread.</param>
        private SweepStop OutOfTimeStop(bool waited)
        {
            var busy = waited ? "Rhino was busy with other work, and " : "";
            if (_rows.Count == 0)
                return new SweepStop(SweepStop.OutOfTime, busy + "the time was used up before the first value could be set. Call again when Rhino is free (gh_inspect(action='connection')), or pass a larger timeout.");

            var left = _steps.Count - _rows.Count;
            var each = Math.Max(_longest.TotalSeconds, 0.001);
            var needed = Math.Ceiling(each * (left + 1)) + 1;
            var advice = needed <= SolvePolicy.MaxTimeoutSeconds
                ? $"pass timeout={needed.ToString("0", CultureInfo.InvariantCulture)} or more"
                : $"pass about {Math.Max(1, Math.Floor(SolvePolicy.MaxTimeoutSeconds / each) - 1).ToString("0", CultureInfo.InvariantCulture)} at a time with timeout={SweepPlan.Text(SolvePolicy.MaxTimeoutSeconds)}";
            return new SweepStop(SweepStop.OutOfTime,
                $"{busy}the time left did not cover another value and putting the control back (a value took up to {each.ToString("0.0##", CultureInfo.InvariantCulture)} s). To run the values in notRun, {advice}.");
        }

        /// <summary>
        /// A tab switch can end a wait as "closed" or "not started", because the bridge and its watch
        /// on the document stop with the tab. What the restore found says which it was.
        /// </summary>
        private SweepStop Explain(SweepStop stop, SweepView view)
        {
            if (stop == null || view == null || _rows.Count == 0) return stop;
            var row = _rows[_rows.Count - 1];
            if (row.Solve == null || stop.Reason != SolvePolicy.Name(row.Solve.State)) return stop;

            var state = row.Solve.State;
            if (state != SolveState.DocumentClosed && state != SolveState.NotStarted && state != SolveState.SolverDisabled) return stop;

            var found = Gone(view);
            if (found == null && state == SolveState.DocumentClosed)
                found = new SweepStop(SweepStop.Failed, "Cordyceps stopped receiving the document's solve events, so how the solve ended is not known. Check that the Cordyceps component is on the canvas and enabled.");
            if (found == null || found.Reason == stop.Reason) return stop;

            row.Solve = null;
            row.Unread = $"The results were not read: {found.Message}";
            return found;
        }

        /// <summary>
        /// Put the control back. The work is queued rather than waited for without limit: an
        /// over-budget solve still holds the UI thread, and the queued work runs when it ends, after
        /// this call has answered. It looks at the document and the control when it runs, not when it
        /// is queued, so a value set meanwhile is kept and no other document is touched.
        ///
        /// <para>Rhino can drop queued work, so it is asked for again until it has run, and a later
        /// sweep tries it too. Whoever comes first does it; the others then find it done. Rhino
        /// refusing the first post (it is closing) also decides it: the answer is not restored, at
        /// once rather than after the patience, and the gate opens.</para>
        /// </summary>
        private SweepRestore Restore()
        {
            if (!_touched)
            {
                _settled();
                return new SweepRestore(SweepRestoreState.NotNeeded);
            }

            var done = new TaskCompletionSource<SweepRestore>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool waitsForIdle = false;
            void Finish(SweepRestore result)
            {
                _settled();
                _host.Log($"Sweep restore {_token}: {SweepRestore.Name(result.State)} ('{_originalText}'){(result.Note == null ? "" : $", {result.Note}")}");
                done.TrySetResult(result);
            }

            void Attempt()
            {
                if (_restoreRan) return;
                SweepRestore result;
                bool claimed = false;
                try
                {
                    // Reached through a dialog in the middle of a solve: look again later. Asked
                    // again rather than told by an event, because a document closed mid-solve
                    // raises none, and the end of a solve nested in another is not the end.
                    if (_host.Look().Solving)
                    {
                        if (waitsForIdle) return;
                        waitsForIdle = true;
                        _host.WhenIdle(() =>
                        {
                            waitsForIdle = false;
                            Attempt();
                        });
                        return;
                    }
                    if (!(claimed = ClaimRestore())) return;
                    result = PutBack();
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- runs from Rhino's message queue, where a throw would reach Rhino itself; the failure is logged and answered instead
                {
                    if (!claimed && !ClaimRestore()) return;
                    _host.LogError($"Sweep restore failed: {ex}");
                    result = NotRestored($"putting it back failed: {ex.Message} {SetBack}", holds: NodeRead.Try(() => _host.Control.Read(), _ => null));
                }
                Finish(result);
            }

            // Rhino refused the first post: nothing will put the control back, so the run answers
            // now with what the agent must do, and the gate opens for the next sweep. Any thread:
            // the reply reads only the control as the last look found it.
            void Refused(Exception ex)
            {
                if (!ClaimRestore()) return;
                _host.LogError($"Sweep restore could not be queued: {ex}");
                Finish(NotRestored($"Rhino did not accept the work of putting it back: {ex.Message} {SetBack}"));
            }

            // A retry refused: the reply has usually gone already, saying the restore is pending, and
            // the next try follows either way.
            void RefusedAgain(Exception ex) => _host.LogError($"Sweep restore {_token} could not be queued again: {ex}");

            void TryAgainIn(TimeSpan gap) => _host.After(gap, () =>
            {
                if (_restoreRan) return;
                try
                {
                    _host.Post(Attempt, RefusedAgain);
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- runs on a timer, where a throw would be lost; the next try follows either way
                {
                    RefusedAgain(ex);
                }
                TryAgainIn(gap + gap < LongestRetry ? gap + gap : LongestRetry);
            });

            _restoring(Attempt);
            try
            {
                _host.Post(Attempt, Refused);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- a host that refuses by throwing rather than through the callback is answered the same way
            {
                Refused(ex);
            }

            // A refusal claimed the restore already, so the first try ends the chain.
            TryAgainIn(FirstRetry);
            var patience = Remaining > _patience ? Remaining : _patience;
            if (!done.Task.Wait(patience))
                return new SweepRestore(SweepRestoreState.Pending,
                    $"Rhino is still busy, usually with the solve, so the control has not been put back yet. That happens when Rhino is free, unless someone sets the control first. Do not change the control before then: poll gh_inspect(action='connection') until solving is false, then read the line 'Sweep restore {_token}' in gh_inspect(action='log'), which says what became of it. Until that line is there, it has not happened. "
                    + $"It is tried again at least every {LongestRetry.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s, and first thing in the next sweep. If the line is still missing a minute after solving turned false, Rhino is not answering: ask the human to look at it.");

            var restore = done.Task.Result;
            restore.Solve = WaitForOriginal(restore.Scheduled);
            return restore;
        }

        private SolveOutcome WaitForOriginal(SweepSolve scheduled)
        {
            if (scheduled == null) return null;
            if (scheduled.Refused != null) return scheduled.Refused;
            var left = Remaining;
            if (left <= TimeSpan.Zero) return new SolveOutcome(SolveState.Scheduled);
            try
            {
                return scheduled.Wait(left);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- the control is already back, so a failed wait must not lose the rows; the solve is reported as scheduled, which is all that is known
            {
                _host.LogError($"Sweep: waiting for the original value's solve failed: {ex}");
                return new SolveOutcome(SolveState.Scheduled);
            }
        }

        // UI thread only.
        private SweepRestore PutBack()
        {
            var view = _host.Look();
            // Before anything returns, and before the control is set.
            if (AnyRead) _unsettled = Unsettled(view);
            if (!view.Open)
                return NotRestored("the document was closed or replaced, so there was nothing to put back. If it was saved meanwhile, the file can hold a swept value.", view);
            if (!view.HasControl)
                return NotRestored("the control was removed from the canvas. If the human undoes that, it comes back with a swept value.", view);

            var control = _host.Control;
            var now = control.Read();
            var original = Now(_original.Target);
            var away = !now.Equals(original);
            if (away && _held != null && !now.Equals(Now(_held)))
                return NotRestored($"someone set it to '{SweepPlan.ValueText(control, now)}' during the sweep, and that was kept.", view, now);

            if (original == null)
                return NotRestored($"someone changed the value list's items during the sweep, and what it held is not among them exactly once. '{SweepPlan.ValueText(control, now)}' is only what the sweep was trying. {SetBack}", view, now);

            // The last value was the original one and is solved: the canvas is as it was.
            if (!away && _solved)
                return new SweepRestore(SweepRestoreState.Restored, view: view);

            // Compared with the original itself, not with what the control would make of it: a range
            // changed meanwhile clamps the original to another value, which is not "restored".
            ControlState held = null;
            _host.Watch.Own(() => held = ControlChange.To(control, original).Apply(() => { }));
            var state = held.Equals(original) ? SweepRestoreState.Restored : SweepRestoreState.NotRestored;
            var note = state == SweepRestoreState.Restored
                ? null
                : $"The control held '{_originalText}' before the sweep and now holds '{SweepPlan.ValueText(control, held)}', the nearest its settings allow.";

            SweepSolve solve = null;
            try
            {
                _host.Watch.Own(_host.Expire);
                if (view.FocusError == null)
                {
                    solve = _host.Solve();
                    if (solve.Refused?.State == SolveState.NotWatched)
                    {
                        _host.SolveUnwatched();
                        solve = SweepSolve.RefusedWith(new SolveOutcome(SolveState.Scheduled));
                    }
                }
                else
                    note = Join(note, "Its results can still be those of a swept value: the document is not the one calls may work on now, so it was not solved. It recomputes when its tab is focused again, or with its next solve.");
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- the control is back; a failure to start its solve is reported beside that, not instead of it
            {
                _host.LogError($"Sweep: the control is back, but its solve could not be started: {ex}");
                note = Join(note, $"Its solve could not be started ({ex.Message}); run gh_document(action='recompute').");
            }
            return new SweepRestore(state, note, solve, view)
            {
                Holds = state == SweepRestoreState.Restored ? null : SweepPlan.ValueText(control, held)
            };
        }

        private static string Join(string first, string second) => first == null ? second : $"{first} {second}";

        private string SetBack => Now(_original.Target) is { } original && SweepPlan.CanSet(_host.Control, original, _originalText)
            ? "To put it back, use gh_canvas(action='set') with original as the value."
            : "gh_canvas(action='set') cannot put it back, so ask the human to.";

        private SweepRestore NotRestored(string why, SweepView view = null, ControlState holds = null) =>
            new SweepRestore(SweepRestoreState.NotRestored, $"The control held '{_originalText}' before the sweep and was not put back: {why}", view: view)
            {
                Holds = holds == null ? null : SweepPlan.ValueText(_host.Control, holds)
            };
    }

    /// <summary>What a sweep did, and the reply that says so.</summary>
    public sealed class SweepResult
    {
        private readonly string _original;
        private readonly IReadOnlyList<SweepStep> _steps;

        public SweepResult(string original, IReadOnlyList<SweepStep> steps, IReadOnlyList<SweepRow> rows, SweepStop stop, SweepRestore restore)
        {
            _original = original;
            _steps = steps;
            Rows = rows;
            Stop = stop;
            Restore = restore;
        }

        public IReadOnlyList<SweepRow> Rows { get; }

        /// <summary>Null when every value ran.</summary>
        public SweepStop Stop { get; }

        public SweepRestore Restore { get; }

        /// <summary>Every value ran and was read, and the control is back.</summary>
        public bool Success => Stop == null
            && (Restore.State == SweepRestoreState.Restored || Restore.State == SweepRestoreState.NotNeeded);

        /// <summary>The reply of <c>gh_document(action='sweep')</c>.</summary>
        /// <param name="id">The control's full id.</param>
        /// <param name="type">The control's type name.</param>
        /// <param name="sideEffects">The objects the caller allowed; left out when empty.</param>
        /// <param name="note">Something about the request itself worth saying, or null.</param>
        public string Reply(string id, string type, JArray sideEffects = null, string note = null)
        {
            var reply = new JObject { ["success"] = Success };
            if (!Success) reply["error"] = Error();
            reply["id"] = id;
            reply["type"] = type;
            reply["original"] = _original;
            reply["ran"] = Rows.Count;
            reply["steps"] = new JArray(Rows.Select(r => r.ToJson()));
            if (Rows.Count < _steps.Count)
                reply["notRun"] = new JArray(_steps.Skip(Rows.Count).Select(s => s.Requested));
            if (Stop != null)
                reply["stopped"] = new JObject { ["reason"] = Stop.Reason, ["message"] = Stop.Message };
            reply["restore"] = Restore.ToJson();
            if (Restore.State == SweepRestoreState.Restored && Restore.Solve != null && Restore.Solve.State != SolveState.Completed)
                reply["warning"] = $"The control is back, but the solve of its original value is {SolvePolicy.Name(Restore.Solve.State)}, so results on the canvas may still be from a swept value. See restore.solve; recompute before reading them.";
            if (sideEffects != null && sideEffects.Count > 0) reply["sideEffects"] = sideEffects;
            if (note != null) reply["note"] = note;
            return reply.ToString(Formatting.None);
        }

        private string Error()
        {
            var ran = Stop == null
                ? "Every value ran."
                : $"The sweep stopped after setting {SweepPlan.Text(Rows.Count)} of {SweepPlan.Text(_steps.Count)} values: {Stop.Message}";
            switch (Restore.State)
            {
                case SweepRestoreState.Restored: return $"{ran} The control is back at '{_original}'.";
                case SweepRestoreState.NotNeeded: return $"{ran} The sweep had not changed the control.";
                default: return $"{ran} {Restore.Note}";
            }
        }
    }
}
