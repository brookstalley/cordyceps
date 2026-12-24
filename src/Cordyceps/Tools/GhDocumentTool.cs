using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Rhino;
using Rhino.Display;

#pragma warning disable CA1416

namespace Cordyceps.Tools
{
    /// <summary>
    /// Document tool - document operations, solver control, undo/redo, snapshots
    /// </summary>
    [McpServerToolType]
    public partial class GhDocumentTool
    {
        private readonly GrasshopperContext _context;

        // Snapshot storage (GHD-6M2J): bounded with oldest-first eviction — snapshots are full
        // document serializations, and with undo/redo closed to agents every agent-side restore
        // funnels through this store, so it must not grow for the life of the Rhino session. Written under ExecuteOnUiThread (snapshot/revert/delete); the list path
        // reads it off the HTTP worker thread (SnapshotStore is internally locked).
        private const int MaxSnapshots = 20;
        private static readonly SnapshotStore _snapshots = new SnapshotStore(MaxSnapshots);

        private static readonly UnifiedToolInfo ToolInfo = new UnifiedToolInfo
        {
            ToolName = "gh_document",
            Description = "Document operations, solver control, undo/redo, snapshots",
            Actions = new Dictionary<string, ActionInfo>
            {
                ["info"] = new ActionInfo
                {
                    Name = "info",
                    Description = "Get information about the current document",
                    Example = "action='info'",
                    Tips = new[]
                    {
                        "solverEnabled is this document's own solver switch (gh_document(action='solver') sets it). solutionsLocked is Grasshopper's global switch: true when the solver is locked in Grasshopper (or Rhino is mid-command), which Cordyceps never changes. A solve runs only when solverEnabled is true and solutionsLocked is false."
                    }
                },
                ["target"] = new ActionInfo
                {
                    Name = "target",
                    Description = "Pin your work to one Grasshopper document, so that a call made after the human switched tabs is refused instead of acting on another definition. Without id: show the pin, the focused document and every open document with its id",
                    Optional = new[] { "id" },
                    Example = "action='target' (list), then action='target', id='<document id>' (pin or move the pin), and action='target', id='none' when done (clear the pin you set)",
                    Tips = new[]
                    {
                        "Tools always work on the focused document. The pin never sends a call to a document that is not focused; it refuses the call, with code pin_mismatch and an error naming the pinned and the focused document and what to do.",
                        "Reply: {pinned, focused, callsAllowed, documents: [{id, name, filePath, focused, pinned}], note}. callsAllowed is there while a pin is set; note is there while calls would be refused.",
                        "id is a full document id from this list, or 'none'. You may pin a document that is not focused: calls are refused until the human focuses its tab, which no tool can do.",
                        "Refused while pinned elsewhere, reads included: every action that uses the canvas or a canvas object, and capture_viewport, which shows the focused definition's preview. Still answered: target, snapshots, capture_views, undo/redo and help here; gh_inspect connection, log, categories and docs; gh_canvas search; every rhino_* tool, since those act on the Rhino document.",
                        "The pin is shared by every client and every Cordyceps component in this Rhino. Move or clear only a pin you set; if you did not set it, ask the human first, because another client may be relying on it. It lasts until it is cleared or Rhino closes. It survives revert and a reconnect. Closing the document does not clear it: calls are refused until the file is opened again or the pin is moved or cleared.",
                        "The pin is the document's id and, if it was saved when you pinned it, its file. If the human saves the pinned document under a new name, or opens a copy or a never-saved document with the same id in its place, calls are refused until you pin it again with the same id. Your own action='save' to another path writes a copy: the open document keeps its file, and the pin still fits.",
                        "Two open documents can share an id (a Save As copy, or new documents made from a template file). An id that two open documents share cannot be pinned, and calls are refused while a copy of the pinned document is open.",
                        "Limit: a pin set on a never-saved document has no file to compare, so another document with the same id (one made from the same template) would be accepted after the pinned one is closed. Have the human save the document in Grasshopper, then pin it, when that matters."
                    }
                },
                ["save"] = new ActionInfo
                {
                    Name = "save",
                    Description = "Save document to file",
                    Required = new[] { "path" },
                    Example = "action='save', path='/path/to/file.gh'",
                    Tips = new[] { "Use .gh for binary, .ghx for XML format", "Writes a copy: the open document keeps its own file, so it still counts as unsaved in Grasshopper, and the human's next Save goes where it did before" }
                },
                ["clear"] = new ActionInfo
                {
                    Name = "clear",
                    Description = "Clear all components (except Cordyceps infrastructure)",
                    Example = "action='clear'",
                    Tips = new[]
                    {
                        "Inside a cluster editor, cluster input/output hooks are preserved (reported as preservedClusterHooks) so the cluster interface stays intact",
                        "The follow-up solve is scheduled, not waited for: the reply carries solve.state='scheduled' (or solver_disabled / solutions_locked / not_watched with solve.remedy when it could not be scheduled) and returns before the solve runs. Call action='recompute' before reading results if you need them settled",
                        "One undo step: Ctrl+Z brings the whole canvas back, wired. A clear with nothing to remove has no solve and no undo. If scheduling the solve itself failed, the reply has no solve and a warning saying so (check action='info', then recompute)",
                        "Refused before anything is removed when an object does not report itself as in this document, since its removal could not be recorded for undo"
                    }
                },
                ["solver"] = new ActionInfo
                {
                    Name = "solver",
                    Description = "Enable or disable this document's solver. Enabling solves the document and waits for it like recompute, reporting how the solve ended",
                    Required = new[] { "enabled" },
                    Optional = new[] { "timeout" },
                    NotUsed = new[] { UnusedWhen.Is("enabled", "false", "timeout") },
                    Example = "action='solver', enabled=false OR action='solver', enabled=true, timeout=120",
                    Tips = new[] {
                        "Disable before bulk operations for performance",
                        "enabled accepts true/false, 1/0, yes/no (case-insensitive); anything else is a validation error",
                        "enabled=true waits up to timeout seconds (1-300, default 30) and replies with solverEnabled=true and the same solve object and states as recompute; success is true only when solve.state is completed. The switch is on whatever the solve did: on over_budget, poll gh_inspect(action='connection') before reading results",
                        "solve.state='solutions_locked' means Grasshopper's global solver lock is on, which only a human can clear (solve.remedy says so)"
                    }
                },
                ["recompute"] = new ActionInfo
                {
                    Name = "recompute",
                    Description = "Recompute the document (cluster-safe) and wait up to timeout seconds for the solve, reporting how it ended. Rejected while a solution is already running, or while the UI thread is blocked by a modal dialog",
                    Optional = new[] { "timeout" },
                    Example = "action='recompute' OR action='recompute', timeout=120",
                    Tips = new[]
                    {
                        "timeout: whole seconds to wait, 1-300, default 30 (a whole-valued number such as 120.0 is accepted). Out of range or not a whole number is refused before anything is touched.",
                        "The reply has solve: {state, elapsedMs, solveMs, errors, warnings, remedy}, plus unreadable when some objects threw while being counted (status names them), and unread instead of errors and warnings when the solve ended but Rhino's UI thread did not take the count in time (the solve still ran: read status, do not recompute for it). elapsedMs is how long Cordyceps waited; solveMs is Grasshopper's own solve time, present when a solve ended. state is completed | aborted | over_budget | not_started | solver_disabled | solutions_locked | not_watched | document_closed; success and recomputed are true only for completed. errors/warnings count objects at that runtime-message level, as gh_inspect(action='status') does.",
                        "aborted: someone pressed Escape in Grasshopper (or asked for an abort), so outputs may be partial. A human usually does that on purpose: ask before recomputing again.",
                        "over_budget: the solve is STILL RUNNING and Cordyceps cannot cancel it. Poll gh_inspect(action='connection') until grasshopper.solving is false, then gh_inspect(action='status'). Pass a larger timeout next time.",
                        "not_started: the wait ran out with nothing solving and no solve finished, so the scheduled solve never ran (the solver was locked meanwhile, the Grasshopper editor was unavailable, or the document raises no solution events). Check gh_inspect(action='connection') and status, then retry.",
                        "solver_disabled: this document's solver is off; gh_document(action='solver', enabled=true) turns it on. solutions_locked: Grasshopper's global solver lock is on (or Rhino is mid-command); Cordyceps never changes it, so ask a human.",
                        "not_watched: Cordyceps could not watch the document's solution events (the Cordyceps component's watcher is not running), so it scheduled nothing. Make sure the Cordyceps component is on the canvas and enabled, then retry.",
                        "If a solution is already running you get success=false with solving=true and solving_since — wait for it to finish and call again, do not retry in a tight loop.",
                        "The wait holds no lock: other calls keep working while it runs, and gh_inspect(action='connection') still tells a busy solver from a modal dialog."
                    }
                },
                ["sweep"] = new ActionInfo
                {
                    Name = "sweep",
                    Description = "Try several values of one control and read the results for each, in one call: set the control, solve, read, next value. The control is always put back to what it held, and the reply says whether that happened",
                    Required = new[] { "control", "values", "read" },
                    Optional = new[] { "timeout", "allowSideEffects" },
                    Example = "action='sweep', control='Width', values='[2, 4, 8]', read='[\"Area\", {\"id\": \"abc12345\", \"param\": \"Volume\"}]', timeout=120",
                    Tips = new[]
                    {
                        "control: a slider, toggle, value list, panel or Expression component. values: 1-50, each as gh_canvas(action='set') takes it, a number in the spelling you send (1.0 is not 1 to a value list); if one is not valid, all such values are named and nothing changes. A value list is swept by item name or value.",
                        "read: 1-10 entries as in gh_inspect(action='tree') ids: an id or nickname for all outputs, or {\"id\", \"param\"} for one.",
                        "Reply: {original, ran, steps: [{value, solve, read}], restore: {state, solve}}. Each step's read lists {id, name, outputs}, with outputs as gh_inspect(action='outputs') gives them (first items only), plus message when the object has an error or warning, and solved=false with note when it did not compute. A slider that rounds adds requested and note. Component errors do not stop a sweep: see solve.errors and message.",
                        "timeout (1-300 s, default 30) covers the whole sweep. A value starts only if there is time for it and for putting the control back, judged by the slowest value so far; the rest are listed in notRun, with a suggested timeout in stopped.message.",
                        "success=true only when every value was solved and read and the control is back. Otherwise the rows that ran are still there, and stopped: {reason, message} says why: out_of_time, a solve state as in recompute (aborted, over_budget, solver_disabled, ...), not_focused, document_closed, control_changed, control_removed, canvas_changed, recomputed (something between the control and what you read went on computing after its solve, such as a trigger, a loop, a Kangaroo solver that is still running or a plugin's component that expires itself; stopped.message names it: do not rely on the rows), busy (another solve is in progress, or Rhino's UI thread did not take a value's step or its read within 30 s: stopped.message says which; a value whose read was not taken was set and solved, has unread in place of read, and is not in notRun) or failed.",
                        "restore.state: restored; pending (a solve still holds Rhino: the control goes back when it ends. Leave the control alone until gh_inspect(action='connection') says solving is false; the line in gh_inspect(action='log') that note names then says what became of it. It is tried until it has run, and first thing in the next sweep); not_restored (note says why, holds is what it holds now; unless someone else set it, put it back with gh_canvas(action='set') and original, or ask the human when note says that cannot do it); not_needed (nothing was set). A value a human or another call set during the sweep, or while the restore is pending, is kept, not overwritten. After an aborted solve the original value is solved again.",
                        "Any canvas edit during a sweep, a human's or another call's, stops it with canvas_changed, even one that only moves an object: rows from before and after it could not be compared. So does a change that leaves no undo step but recomputes something that feeds what you read: a slider being dragged, the Remote Control Panel, a Button, Rhino geometry that is referenced. So make no edits while one runs. A save or snapshot taken during a sweep holds the value being tried.",
                        "Side effects: everything downstream solves once per value, and usually once more at the end. The sweep is refused, naming them in sideEffects, if the control or anything enabled and wired downstream of it is a script, a cluster (not looked into), a component that is not Grasshopper's own, Data Output, Content Cache, Export Model Block Definition, Export Hatch Pattern, a panel streaming to a file or a recording Data Recorder. Pass allowSideEffects=true only when repeating them is harmless.",
                        "Old data: the sweep is refused, naming them in heldBack, if a Data Dam not set to Always, a Data Signal or an enabled Data Recorder lies between the control and an object in read: a row could show another value's result. allowSideEffects does not lift this. Read an object before them, or ask the human to change them. An object that gives nothing until it is enabled, triggered or clicked (a disabled one, Make2D set to manual) reads as empty at every value.",
                        "NOT detected: anything reached without a wire (a plugin that listens, a script that reads another object); objects elsewhere that were already waiting to recompute; components a later Rhino adds; Grasshopper's own components that read files or fetch images, or that remember earlier solves; a Data Dam inside a cluster; a panel that is told to stream to a file while the sweep runs; a changed input that feeds nothing you read, when it leaves no undo step; something that recomputes only after the last value was read and the control put back.",
                        "Rhino and other calls keep working between values. One sweep at a time in this Rhino: another is refused, with nothing changed, while one is running (wait for its reply) or has not yet put its control back because a solve holds Rhino (poll gh_inspect(action='connection') until solving is false, then call again: the new call puts the control back first). Also refused while a solve is running or the solver is off, inside a cluster editor, for a disabled or wired control, and for one that feeds the Cordyceps component. Records no undo step, because the control ends as it began; if it could not be put back, Ctrl+Z will not do it."
                    }
                },
                ["undo"] = new ActionInfo
                {
                    Name = "undo",
                    Description = "Not available to agents - always returns an error. Each Cordyceps edit is one Grasshopper undo step that a human undoes with Ctrl+Z; to restore state yourself, take action='snapshot' before changes and action='revert' to restore",
                    Example = "action='snapshot', name='before_changes' (instead of undo)"
                },
                ["redo"] = new ActionInfo
                {
                    Name = "redo",
                    Description = "Not available to agents - always returns an error. A human redoes an undone Cordyceps edit with Grasshopper's Redo (Ctrl+Y on Windows, Cmd+Shift+Z on macOS); to restore state yourself, use snapshots (action='snapshot'/'revert')",
                    Example = "action='revert', name='before_changes' (instead of redo)"
                },
                ["snapshot"] = new ActionInfo
                {
                    Name = "snapshot",
                    Description = "Create a named snapshot of the focused document. A snapshot belongs to the document it was taken of: revert and snapshot_delete see only the focused document's snapshots, and the same name in two documents is two snapshots. At most 20 snapshots are kept across all documents: saving a new one beyond that evicts the oldest (names evicted from this document are returned in `evicted`, any from other documents in `evictedFromOtherDocuments` as {name, document}); re-using a name in the same document replaces that snapshot",
                    Optional = new[] { "name" },
                    Example = "action='snapshot', name='before_changes'"
                },
                ["revert"] = new ActionInfo
                {
                    Name = "revert",
                    Description = "Revert the focused document to one of its named snapshots, then solve the reverted document and wait for it like recompute, reporting how the solve ended",
                    Required = new[] { "name" },
                    Optional = new[] { "timeout" },
                    Example = "action='revert', name='before_changes'",
                    Tips = new[] {
                        "Waits up to timeout seconds (1-300, default 30) and replies with revertedTo and the same solve object and states as recompute; success is true only when solve.state is completed. The revert itself has happened whatever the solve did",
                        "Not undoable with Ctrl+Z: revert installs a new document, whose undo history starts empty, so edits made before the revert can no longer be undone either",
                        "Only the focused document's snapshots: a name taken of another document is refused with an error naming that document; focus it in Grasshopper to revert it",
                        "The tab keeps its file (Grasshopper's Save writes it) and is marked modified, so closing Rhino asks to save the reverted state",
                        "Not available inside a cluster editor (nor is snapshot): return to the parent definition"
                    }
                },
                ["snapshots"] = new ActionInfo
                {
                    Name = "snapshots",
                    Description = "List every snapshot (oldest first, max 20 kept across documents), each with the document it was taken of and focused=true when that is the focused document, the only ones revert and snapshot_delete can use",
                    Example = "action='snapshots'"
                },
                ["snapshot_delete"] = new ActionInfo
                {
                    Name = "snapshot_delete",
                    Description = "Delete one of the focused document's named snapshots to free memory / make room under the 20-snapshot cap",
                    Required = new[] { "name" },
                    Example = "action='snapshot_delete', name='before_changes'"
                },
                ["help"] = new ActionInfo
                {
                    Name = "help",
                    Description = "Show this help information"
                },
                // Capture actions (from gh_capture)
                ["capture_canvas"] = new ActionInfo
                {
                    Name = "capture_canvas",
                    Description = "Capture the Grasshopper canvas to an image",
                    Optional = new[] { "path", "fit", "padding" },
                    NotUsed = new[] { UnusedWhen.Is("fit", "false", "padding") },
                    Example = "action='capture_canvas' OR action='capture_canvas', path='/tmp/canvas.png'",
                    Tips = new[] { "fit=true (default) auto-zooms to content", "Use Read tool to view captured image", "An object that threw when asked for its position does not stop the capture: unread names it, and the picture may leave it out" }
                },
                ["capture_viewport"] = new ActionInfo
                {
                    Name = "capture_viewport",
                    Description = "Capture Rhino viewport (3D geometry preview)",
                    Optional = new[] { "path", "view", "width", "height", "transparent" },
                    Example = "action='capture_viewport' OR action='capture_viewport', view='Perspective'",
                    Tips = new[] { "view: 'Perspective', 'Top', 'Front', 'Right'", "transparent only works with PNG" }
                },
                ["capture_region"] = new ActionInfo
                {
                    Name = "capture_region",
                    Description = "Capture a specific region of the canvas",
                    Required = new[] { "xMin", "yMin", "xMax", "yMax" },
                    Optional = new[] { "path" },
                    Example = "action='capture_region', xMin=0, yMin=0, xMax=500, yMax=300"
                },
                ["capture_views"] = new ActionInfo
                {
                    Name = "capture_views",
                    Description = "List available Rhino views",
                    Example = "action='capture_views'"
                }
            },
            ArgumentHints = new Dictionary<string, string> { ["id"] = DocumentTarget.MisplacedIdHint },
            Notes = new[]
            {
                "IMPORTANT: Disable solver before bulk operations with action='solver', enabled=false",
                "Re-enable solver when done with action='solver', enabled=true",
                "Capture supports .png, .jpg, .bmp formats",
                "fit and transparent take true/false, 1/0 or yes/no; anything else is an error naming the argument, and nothing is captured",
                "Undo: clear is one Grasshopper undo step a human reverts with Ctrl+Z; solver, sweep, revert and the capture actions record none. undo and redo are not callable by agents: snapshot and revert are the agent-side restore",
                LookupError.HelpNote + " In sweep, 'argument' says whether control or read was refused; read answers code 'unresolved_ids' with 'unresolved' [{index, id, error, code, candidates}]. 'id' in target is a document's, which this does not cover"
            }
        };

        public GhDocumentTool(GrasshopperContext context)
        {
            _context = context;
        }

        [McpServerTool, Description("Document operations. Actions: info|target|save|clear|solver|recompute|sweep|undo|redo|snapshot|revert|snapshots|snapshot_delete|capture_canvas|capture_viewport|capture_region|capture_views|help")]
        public string GhDocument(
            [Description("Action to perform")] string action,
            [Description("File path for save/capture")] string path = null,
            [Description("Solver enabled state (required for solver action)")] string enabled = null,
            [Description("Snapshot name")] string name = null,
            // Capture parameters
            [Description("View name for viewport capture")] string view = null,
            [Description("Auto-fit content (true/false)")] string fit = null,
            [Description("Padding around content")] int padding = 50,
            [Description("Output width")] int width = 0,
            [Description("Output height")] int height = 0,
            [Description("Transparent background (true/false)")] string transparent = null,
            [Description("Region xMin")] double xMin = double.NaN,
            [Description("Region yMin")] double yMin = double.NaN,
            [Description("Region xMax")] double xMax = double.NaN,
            [Description("Region yMax")] double yMax = double.NaN,
            [Description("recompute, solver (enabled=true) and revert: seconds to wait for the solve, 1-300 (default 30); sweep: for the whole sweep")] string timeout = null,
            [Description("target only: full id of the open document to pin your work to, or 'none' to clear the pin (omit to list the open documents)")] string id = null,
            [Description("sweep: the slider, toggle, value list, panel or Expression to step (GUID, 8+ hex prefix, or unique nickname)")] string control = null,
            [Description("sweep: JSON array of 1-50 values to try, e.g. [1, 2.5, 4]")] string values = null,
            [Description("sweep: JSON array of 1-10 objects to read after each solve, as ids or {\"id\",\"param\"}")] string read = null,
            [Description("sweep: true to go ahead when scripts, clusters, plugins or file writers downstream would solve once per value")] string allowSideEffects = null)
        {
            if (string.Equals(action, "help", StringComparison.OrdinalIgnoreCase))
                return UnifiedToolHelpers.GenerateHelp(ToolInfo);

            var providedParams = UnifiedToolHelpers.BuildParams(
                ("path", path),
                ("enabled", enabled),
                ("name", name),
                ("view", view),
                ("fit", UnifiedToolHelpers.GivenFlag(fit, true)),
                ("padding", UnifiedToolHelpers.Given(padding, 50)),
                ("width", UnifiedToolHelpers.Given(width, 0)),
                ("height", UnifiedToolHelpers.Given(height, 0)),
                ("transparent", UnifiedToolHelpers.GivenFlag(transparent, false)),
                ("xMin", UnifiedToolHelpers.Given(xMin)),
                ("yMin", UnifiedToolHelpers.Given(yMin)),
                ("xMax", UnifiedToolHelpers.Given(xMax)),
                ("yMax", UnifiedToolHelpers.Given(yMax)),
                ("timeout", UnifiedToolHelpers.Given(timeout, "30")),
                ("id", id),
                ("control", control),
                ("values", values),
                ("read", read),
                ("allowSideEffects", UnifiedToolHelpers.GivenFlag(allowSideEffects, false))
            );

            var validationError = UnifiedToolHelpers.ValidateAction(ToolInfo, action, providedParams);
            if (validationError != null)
                return validationError;

            // Read before anything runs, so one that cannot be read refuses the call.
            var flags = new BoolArguments();
            bool fitBool = flags.Read("fit", fit) ?? true;
            bool transparentBool = flags.Read("transparent", transparent) ?? false;
            if (flags.Error != null)
                return ResponseHelpers.ErrorResponse(flags.Error);

            // Parse enabled strictly for solver ('enabled' is required for it): an unrecognized
            // string must be a validation error, not silently coerced to false.
            bool enabledBool = true;
            if (string.Equals(action, "solver", StringComparison.OrdinalIgnoreCase))
            {
                if (!ParseHelpers.TryParseBool(enabled, out enabledBool))
                    return ResponseHelpers.ErrorResponse(BoolArguments.Unreadable("enabled", enabled));
            }

            // Validated before anything touches the document: an out-of-range or non-numeric
            // timeout is refused, never clamped or defaulted.
            int timeoutSeconds = SolvePolicy.DefaultTimeoutSeconds;
            if (SolvePolicy.WaitsForSolve(action, enabledBool))
            {
                if (!SolvePolicy.TryParseTimeout(timeout, out timeoutSeconds, out var timeoutError))
                    return ResponseHelpers.ErrorResponse(timeoutError);
            }

            return action.ToLowerInvariant() switch
            {
                "info" => ActionInfo(),
                "target" => ActionTarget(id),
                "save" => ActionSave(path),
                "clear" => ActionClear(),
                "solver" => ActionSolver(enabledBool, timeoutSeconds),
                "recompute" => ActionRecompute(timeoutSeconds),
                "sweep" => ActionSweep(control, values, read, allowSideEffects, timeoutSeconds),
                "undo" => ActionUndo(),
                "redo" => ActionRedo(),
                "snapshot" => ActionSnapshot(name),
                "revert" => ActionRevert(name, timeoutSeconds),
                "snapshots" => ActionListSnapshots(),
                "snapshot_delete" => ActionSnapshotDelete(name),
                // Capture actions
                "capture_canvas" => ActionCaptureCanvas(path, fitBool, padding),
                "capture_viewport" => ActionCaptureViewport(path, view, width, height, transparentBool),
                "capture_region" => ActionCaptureRegion(path, xMin, yMin, xMax, yMax),
                "capture_views" => ActionCaptureViews(),
                _ => JsonConvert.SerializeObject(new { success = false, error = $"Unknown action: {action}" })
            };
        }

        private string ActionInfo()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var infraIds = ToolHelpers.GetCordycepsInfrastructureIds(doc);
                // Use GetActiveObjects to filter out phantom/orphaned objects for accurate counts
                var userObjects = ToolHelpers.GetActiveObjects(doc, infraIds).ToList();

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    displayName = doc.DisplayName,
                    filePath = doc.FilePath,
                    isModified = doc.IsModified,
                    solverEnabled = doc.Enabled,
                    // The global switch is separate from the document's own, and only a human can
                    // clear it, so it is reported beside it rather than folded into one flag.
                    solutionsLocked = !GH_Document.EnableSolutions,
                    objectCount = userObjects.Count,
                    componentCount = userObjects.Count(o => o is IGH_Component),
                    parameterCount = userObjects.Count(o => o is IGH_Param && !(o is IGH_Component)),
                    groupCount = userObjects.Count(o => o is Grasshopper.Kernel.Special.GH_Group),
                    // This document's snapshots: the only ones revert can use here.
                    snapshotCount = _snapshots.NamesFor(doc.DocumentID).Count
                });
            });
        }

        /// <summary>
        /// Read, set, move or clear the document pin (rules: <see cref="DocumentTarget"/>). The pin
        /// never refuses this action: it is the way out of one.
        /// </summary>
        private string ActionTarget(string id)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var open = _context.OpenDocuments(out var focused);
                var before = DocumentPin.Shared.Current;

                var error = DocumentTarget.Apply(DocumentPin.Shared, id, open);
                if (error != null)
                    return ResponseHelpers.ErrorResponse(error);

                // Every client in this Rhino shares the pin, so a change is logged for whoever
                // later wonders why calls are refused.
                var pinned = DocumentPin.Shared.Current;
                if (pinned?.Id != before?.Id || pinned?.FilePath != before?.FilePath)
                    DebugLog.WriteLine($"Document pin: {before?.ToString() ?? "none"} {before?.FilePath} -> {pinned?.ToString() ?? "none"} {pinned?.FilePath}", "INFO", 0);

                return DocumentTarget.Reply(pinned, focused, open);
            });
        }

        private string ActionSave(string path)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                if (string.IsNullOrEmpty(path))
                    return ResponseHelpers.ErrorResponse("File path is required");

                if (!GhArchiveSave.TryGetFormat(path, out var format))
                    return ResponseHelpers.ErrorResponse("File must have .gh or .ghx extension");

                try
                {
                    var archive = new GH_IO.Serialization.GH_Archive();
                    if (!archive.AppendObject(doc, "Definition"))
                        return ResponseHelpers.ErrorResponse("Failed to serialize document");

                    var (overwrite, rememberPath) = GhArchiveSave.WriteFlags;
                    if (!archive.WriteToFile(path, overwrite, rememberPath))
                        return ResponseHelpers.ErrorResponse("Failed to write file");

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        path,
                        format
                    });
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- file-write boundary: GH_IO serialization and the file system throw assorted types (IO, access, path), and each must reach the caller as a save error rather than a protocol fault
                {
                    return ResponseHelpers.ErrorResponse($"Save failed: {ex.Message}");
                }
            });
        }

        private string ActionClear()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var infraIds = ToolHelpers.GetCordycepsInfrastructureIds(doc);

                // Inside a cluster editor, doc.Objects includes the cluster's input/output hooks.
                // They are not Cordyceps infrastructure but deleting them destroys the cluster's
                // interface — exclude them and report the exclusion.
                HashSet<Guid> hookIds = null;
                if (doc.Owner != null)
                {
                    hookIds = new HashSet<Guid>(doc.ClusterInputHooks().Select(h => h.InstanceGuid));
                    foreach (var hook in doc.ClusterOutputHooks())
                        hookIds.Add(hook.InstanceGuid);
                }

                var toRemove = doc.Objects
                    .Where(o => !ToolHelpers.IsCordycepsInfrastructure(o, infraIds)
                                && (hookIds == null || !hookIds.Contains(o.InstanceGuid)))
                    .ToList();

                int count = toRemove.Count;

                string Reply()
                {
                    if (hookIds != null)
                    {
                        return JsonConvert.SerializeObject(new
                        {
                            success = true,
                            removedCount = count,
                            preservedClusterHooks = hookIds.Count,
                            note = "Inside a cluster editor: cluster input/output hooks were preserved to keep the cluster interface intact"
                        });
                    }

                    return JsonConvert.SerializeObject(new { success = true, removedCount = count });
                }

                // Nothing to remove changes nothing: no undo step and no solve.
                if (count == 0)
                    return Reply();

                // A removal is recorded against this document, so an object that does not report
                // itself as in it (an orphan) cannot be recorded; it is refused before anything is
                // removed rather than discovered partway through.
                var orphans = toRemove.Where(o => !EditTransaction.CanRemove(doc, o)).ToList();
                if (orphans.Count > 0)
                    return ResponseHelpers.ErrorResponse(
                        $"Nothing was cleared: {orphans.Count} object(s) on the canvas do not report themselves as in this document, so their removal cannot be recorded for undo: " +
                        string.Join(", ", orphans.Take(5).Select(o => $"'{o.NickName}' ({o.InstanceGuid})")) +
                        (orphans.Count > 5 ? ", ..." : ""));

                // One undo step: each removal records the object's wires and then the object, so
                // Ctrl+Z brings the whole canvas back, wired. The commit schedules one solve rather
                // than solving here, which would hold the document lock for the whole solve. clear
                // used to solve before replying, so its reply names the scheduled solve as well as
                // a refused one.
                return _context.Edit(doc, EditReplies.RecordName("gh_document", "clear"), tx =>
                {
                    foreach (var obj in toRemove)
                        tx.RemoveObject(obj);
                    return Reply();
                }, reportScheduledSolve: true);
            });
        }

        private string ActionSolver(bool enabled, int timeoutSeconds)
        {
            SolveScheduling scheduling = null;
            var early = _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                doc.Enabled = enabled;

                if (!enabled)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        solverEnabled = false
                    });
                }

                // Changes made while the solver was off already expired what they touched (and
                // cascaded downstream). On a main canvas everything is recomputed; in a cluster
                // editor only those expired objects, so the input hooks keep the data the parent
                // cluster gave them.
                scheduling = SolveCoordinator.Schedule(doc, expireAll: doc.Owner == null);
                return null;
            });
            if (early != null)
                return early;

            // Waits like recompute, so a caller that reads results after turning the solver on
            // reads a solved document.
            return SolvePolicy.WaitedReply(AwaitSolve(scheduling, timeoutSeconds),
                new JObject { ["solverEnabled"] = true });
        }

        private string ActionRecompute(int timeoutSeconds)
        {
            // Refuse rather than queue while a solution is already running, or while the UI thread
            // is stuck behind a dialog: a recompute queued behind an unknown solve could not say
            // which solve its answer describes. The result names the running document and when it
            // started so the caller can decide how long to wait.
            var liveness = SolverState.Shared.Derive();
            if (liveness.Solving || liveness.ModalInferred)
                return StatusEnvelope.BusyResult(liveness);

            SolveScheduling scheduling = null;
            var failure = _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                scheduling = SolveCoordinator.Schedule(doc, expireAll: true);
                return null;
            });
            if (failure != null)
                return failure;

            return SolvePolicy.RecomputeReply(AwaitSolve(scheduling, timeoutSeconds));
        }

        /// <summary>
        /// The wait every solve-waiting action shares (recompute, solver on, revert, each step of a sweep). Called after
        /// the short UI call that scheduled the solve has returned, so the document lock and the
        /// UI-work bracket are released while Grasshopper solves: this thread waits holding
        /// nothing, then makes one more short UI call to count what the solve left behind.
        /// </summary>
        private SolveOutcome AwaitSolve(SolveScheduling scheduling, int timeoutSeconds) =>
            AwaitSolve(scheduling, TimeSpan.FromSeconds(timeoutSeconds));

        private SolveOutcome AwaitSolve(SolveScheduling scheduling, TimeSpan budget) =>
            SolveCoordinator.Await(_context, scheduling, budget);

        private string ActionUndo()
        {
            // Agents do not perform undo: running Grasshopper's undo from an HTTP call interacts
            // with the UI thread in ways that dispose the response before it is sent. Every edit
            // still records one undo step for the human's Ctrl+Z, and snapshots are the agent-side
            // restore.
            return ResponseHelpers.ErrorResponse("Undo is not available to agents. Each Cordyceps call that changes the canvas is one Grasshopper undo step, which a human undoes with Ctrl+Z (Cmd+Z on macOS) in Grasshopper. To restore state yourself, use snapshots: gh_document(action='snapshot', name='...') before changes, gh_document(action='revert', name='...') to restore.");
        }

        private string ActionRedo()
        {
            // Redo is closed to agents for the same reason as undo — see ActionUndo.
            return ResponseHelpers.ErrorResponse("Redo is not available to agents. A human redoes an undone Cordyceps call with Grasshopper's Redo (Ctrl+Y on Windows, Cmd+Shift+Z on macOS). To restore state yourself, use snapshots (action='snapshot'/'revert').");
        }

        private string ActionSnapshot(string name)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                // A cluster editor's document belongs to its cluster, which revert cannot
                // replace, so a snapshot taken there could never be used.
                if (doc.Owner != null)
                    return ResponseHelpers.ErrorResponse(ClusterEditorRefusal("snapshot"));

                var snapshotName = name ?? $"snapshot_{DateTime.Now:yyyyMMdd_HHmmss}";

                try
                {
                    var archive = new GH_IO.Serialization.GH_Archive();
                    if (!archive.AppendObject(doc, "Definition"))
                        return ResponseHelpers.ErrorResponse("Failed to serialize document");

                    var data = archive.Serialize_Binary();
                    if (data == null || data.Length == 0)
                        return ResponseHelpers.ErrorResponse("Failed to serialize document to binary");

                    var evictedAll = _snapshots.Save(doc.DocumentID, SnapshotDocumentName(doc), snapshotName, data);

                    // Eviction destroys a full document backup; the agent sees it in the
                    // response, but log it too so an operator debugging a later "Snapshot not
                    // found" has a trail via gh_inspect(action='log').
                    if (evictedAll.Count > 0)
                        DebugLog.WriteLine($"Snapshot cap ({_snapshots.MaxSnapshots}) reached: evicted {string.Join(", ", evictedAll.Select(e => $"{e.Name} ({e.DocumentName})"))}", "INFO", 0);

                    var split = SnapshotStore.SplitEvictions(evictedAll, doc.DocumentID);
                    var elsewhere = split.FromOtherDocuments
                        .Select(e => new JObject { ["name"] = e.Name, ["document"] = e.DocumentName })
                        .ToList();

                    var reply = new JObject
                    {
                        ["success"] = true,
                        ["name"] = snapshotName,
                        ["document"] = SnapshotDocumentName(doc),
                        ["sizeBytes"] = data.Length,
                        ["totalSnapshots"] = _snapshots.Count,
                        ["maxSnapshots"] = _snapshots.MaxSnapshots,
                        ["evicted"] = new JArray(split.FromThisDocument),
                    };
                    if (elsewhere.Count > 0)
                        reply["evictedFromOtherDocuments"] = new JArray(elsewhere);
                    return reply.ToString(Formatting.None);
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- serialization boundary: GH_IO throws assorted types on objects it cannot write, and the store is untouched until serialization succeeds, so any failure is a clean refusal
                {
                    return ResponseHelpers.ErrorResponse($"Snapshot failed: {ex.Message}");
                }
            });
        }

        private string ActionRevert(string name, int timeoutSeconds)
        {
            SolveScheduling scheduling = null;
            var warnings = new List<string>();
            var early = _context.ExecuteOnUiThread(() =>
            {
                if (string.IsNullOrEmpty(name))
                    return ResponseHelpers.ErrorResponse("Snapshot name is required");

                // Without a canvas there is nothing to install the reverted document into —
                // fail up front instead of deserializing and silently reporting success.
                if (!_context.TryGetActiveCanvas(out var canvas, out var canvasError))
                    return ResponseHelpers.ErrorResponse(canvasError);

                // Revert replaces the focused tab, so only a snapshot taken of that document may
                // go into it; another document's snapshot would overwrite this one's work.
                if (!ToolHelpers.TryGetActiveDocument(_context, out var current, out var docError))
                    return ResponseHelpers.ErrorResponse(docError);
                if (current.Owner != null)
                    return ResponseHelpers.ErrorResponse(ClusterEditorRefusal("revert"));
                if (!_snapshots.TryGet(current.DocumentID, name, out var data))
                    return ResponseHelpers.ErrorResponse(_snapshots.DescribeMiss(current.DocumentID, SnapshotDocumentName(current), name));

                // Everything that can fail without changing anything happens first: the snapshot
                // is decoded into a document that nothing knows about yet.
                GH_Document newDoc;
                try
                {
                    var archive = new GH_IO.Serialization.GH_Archive();
                    if (!archive.Deserialize_Binary(data))
                        return ResponseHelpers.ErrorResponse("Failed to deserialize snapshot");

                    newDoc = new GH_Document();
                    if (!archive.ExtractObject(newDoc, "Definition"))
                        return ResponseHelpers.ErrorResponse("Failed to extract document from snapshot");
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- decode boundary: GH_IO throws assorted types on a corrupt or foreign archive, and nothing has changed yet, so any failure is a clean refusal
                {
                    return ResponseHelpers.ErrorResponse($"Revert failed: {ex.Message}");
                }

                var server = Instances.DocumentServer;
                if (server == null)
                    return ResponseHelpers.ErrorResponse("Grasshopper's document server is not available");

                // Replace the tab through the document server, the way Grasshopper opens and
                // closes documents, so the server and its event subscribers see the live document
                // and not the one it replaced. The order is forced: the new document is added
                // before the canvas switch (which promotes it in the server) and before the old one
                // is removed (removing the canvas's own document makes the canvas jump to another
                // tab); its file path is set only after the old document is gone (the server
                // refuses a second document with the same path).
                var filePath = current.FilePath;
                var oldName = SnapshotDocumentName(current);
                DebugLog.WriteLine($"Revert '{name}': replacing '{oldName}' ({current.DocumentID}) through the document server", "INFO", 1);

                // Each step runs other code (the server's and canvas's event subscribers, every
                // object's context change, a solve), so each is guarded and logged. Up to the canvas
                // switch a failure is undone and refused; after it the revert has happened, and a
                // later failure is reported beside it as a warning instead of being lost.
                try
                {
                    // AddDocument reports nothing (newer Rhino builds skip a document whose path
                    // is already registered), so membership is checked rather than assumed. The
                    // new document has no path yet, so only a fault would leave it out.
                    server.AddDocument(newDoc);
                    if (!server.Contains(newDoc))
                    {
                        newDoc.Dispose();
                        return ResponseHelpers.ErrorResponse("Revert failed: Grasshopper's document server refused the reverted document; nothing was changed");
                    }
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- host boundary: DocumentAdded runs every subscriber's handler, any of which can throw; nothing is on the canvas yet, so the add is undone and refused
                {
                    DebugLog.Error($"Revert '{name}': adding the reverted document failed: {ex}");
                    TryRemove(server, newDoc);
                    return ResponseHelpers.ErrorResponse($"Revert failed while registering the reverted document; nothing was changed: {ex.Message}");
                }

                try
                {
                    canvas.Document = newDoc;
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- host boundary: the canvas switch fires context events on every object in both documents and starts a solve; whether it took is read back from the canvas, not inferred from the throw
                {
                    DebugLog.Error($"Revert '{name}': switching the canvas threw: {ex}");
                    if (!ReferenceEquals(canvas.Document, newDoc))
                    {
                        TryRemove(server, newDoc);
                        return ResponseHelpers.ErrorResponse($"Revert failed while switching the canvas; '{oldName}' was not replaced: {ex.Message}");
                    }
                    warnings.Add($"The canvas switch reported an error after the reverted document was installed: {ex.Message}");
                }

                try
                {
                    server.RemoveDocument(current);
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- host boundary: RemoveDocument raises DocumentRemoved to every subscriber and disposes the document; the revert has already happened, so a failure is reported, not thrown
                {
                    DebugLog.Error($"Revert '{name}': closing the replaced document failed: {ex}");
                    warnings.Add($"The replaced document could not be closed and may still be listed beside the reverted one (both with id {current.DocumentID}): {ex.Message}");
                }

                // The tab keeps the file it was opened from, so save writes it; and the revert is
                // a change relative to that file, so closing Rhino still asks to save it.
                newDoc.FilePath = filePath;
                newDoc.IsModified = true;

                // Schedule a full solve; the wait happens below, outside this UI call and the
                // document lock.
                scheduling = SolveCoordinator.Schedule(newDoc, expireAll: true);
                return null;
            });
            if (early != null)
                return early;

            // Waits like recompute, so a caller that reads results after reverting reads the
            // reverted definition solved.
            var extra = new JObject { ["revertedTo"] = name };
            if (warnings.Count > 0)
                extra["warning"] = string.Join(" ", warnings);
            return SolvePolicy.WaitedReply(AwaitSolve(scheduling, timeoutSeconds), extra);
        }

        /// <summary>Undo an AddDocument during a failed revert, logging rather than throwing.</summary>
        private static void TryRemove(GH_DocumentServer server, GH_Document document)
        {
            try
            {
                if (server.Contains(document))
                    server.RemoveDocument(document);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- cleanup after a failure already being reported: a second failure is logged so it cannot replace the first error
            {
                DebugLog.Error($"Revert cleanup: removing the reverted document failed: {ex}");
            }
        }

        private string ActionListSnapshots()
        {
            // The focused document decides which snapshots revert can use, so it is read on the
            // UI thread; with no document open every snapshot is listed as not focused.
            return _context.ExecuteOnUiThread(() =>
            {
                // The list spans documents and changes none, so a pin does not refuse it.
                Guid? focusedId = _context.FocusedDocumentIgnoringPin()?.DocumentID;

                var snapshots = _snapshots.ListFor(focusedId).Select(s => new
                {
                    name = s.Name,
                    document = s.DocumentName,
                    // Display names are not unique; the id tells two same-named documents apart.
                    documentId = s.DocumentId,
                    focused = s.Focused,
                    sizeBytes = s.SizeBytes,
                    createdAtUtc = s.CreatedAtUtc
                }).ToList();

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    count = snapshots.Count,
                    maxSnapshots = _snapshots.MaxSnapshots,
                    snapshots
                });
            });
        }

        private static string SnapshotDocumentName(GH_Document doc) => SnapshotStore.NormalizeDocumentName(doc.DisplayName);

        /// <summary>
        /// Why snapshot and revert refuse inside a cluster editor. The edited document is owned by
        /// its cluster, which reads changes back from that document; a revert installs a new
        /// document the cluster does not own, so the cluster would silently stop receiving edits.
        /// </summary>
        private static string ClusterEditorRefusal(string action) =>
            $"{action} is not available inside a cluster editor: the edited document belongs to its cluster, "
            + "and a reverted document would no longer update it. Return to the parent definition and "
            + $"{action} there.";

        private string ActionSnapshotDelete(string name)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (string.IsNullOrEmpty(name))
                    return ResponseHelpers.ErrorResponse("Snapshot name is required");

                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var docError))
                    return ResponseHelpers.ErrorResponse(docError);

                // A missing name is an error, never silent success — the caller's mental model
                // of the store would otherwise drift. Only the focused document's snapshots can
                // be deleted, matching revert.
                if (!_snapshots.Remove(doc.DocumentID, name))
                    return ResponseHelpers.ErrorResponse(_snapshots.DescribeMiss(doc.DocumentID, SnapshotDocumentName(doc), name));

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    deleted = name,
                    totalSnapshots = _snapshots.Count
                });
            });
        }

        // Capture actions and helper methods are in GhDocumentTool.Capture.cs
    }
}
