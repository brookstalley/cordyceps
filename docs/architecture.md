# Cordyceps architecture

How the plugin is put together. The rules that bind changes to this code are in `CLAUDE.md`; this
file describes where things live.

The specifications behind it are in `.prawduct/artifacts/`: `architecture.md` (process topology,
failure modes), `api-contract.md` (the MCP surface and its error model), `security-model.md`,
`data-model.md` and `nonfunctional-requirements.md`.

## Core components

**McpServer.cs** - HTTP server implementing MCP's Streamable HTTP transport in stateless mode.
Listens on loopback only (`localhost` and `127.0.0.1`) on a configurable port (default 26929),
handles JSON-RPC requests on `POST /mcp` with JSON responses (no SSE stream; `GET /mcp` is 405), and
answers `GET /health` from cached state.
Discovers tools via reflection using `[McpServerToolType]` and `[McpServerTool]` attributes.

**CordycepsComponent.cs** - The Grasshopper component that users drop on the canvas. Manages the
MCP server lifecycle - starts the server when placed, stops when removed. Outputs server status and
last command received. Every tool call asks for those outputs to be repainted before the tool runs,
so the request goes through `Core/CoalescingPoster.cs` and returns at once: on macOS
`RhinoApp.InvokeOnUiThread` does not return until the main thread has run the work, and a call made
during a solve would otherwise wait for the solve to end, the connection probe included. Repaints
asked for while one is queued are folded into one. Nothing on a tool call's path before the tool
itself waits for the UI thread (`.prawduct/artifacts/api-notes-rhinocommon.md`).

**Core/GrasshopperContext.cs** - Thread-safe wrapper for Grasshopper document access. All
Grasshopper operations must run on the UI thread; this class provides `ExecuteOnUiThread()` methods
that marshal calls correctly, and `Edit(doc, name, tx => …)`, the one entry point for a call that
changes a document's canvas content: its objects, wires and values. Reads use bare
`ExecuteOnUiThread`, and so, by design, do two document-level changes that are not canvas content:
the solver switch (`gh_document solver`, a switch like Grasshopper's own Lock Solver; `Edit` saves
`Document.Enabled` and restores it at commit, so a toggle made inside an edit would be silently
undone) and document replacement (`revert`, which installs a new document whose undo stack starts
empty). A third is canvas content: `gh_document sweep` sets its control outside `Edit`. An edit
is one UI call, and a whole sweep in one UI call would hold Rhino and the document lock through every
solve; an edit per value would leave up to 51 undo steps that together change nothing, each clearing
the human's redo list. The sweep puts the control back itself, after a throw as after any other end
(`Core/SweepPlan.cs`), and stops when the undo list shows that anyone else edited the canvas. Some
changes leave no undo step, so it also listens to Grasshopper's `SolutionExpired` on the control and on
everything that feeds what is read, as far as a Data Dam that holds data back, outside its own changes
(`Core/SweepWatch.cs`). The same signal shows
results that go on changing after their solve. An object that would show another value's result, such as
a Data Dam that does not pass data on, is refused before the sweep starts: an agent reads the rows with
nobody checking, so a wrong one is worse than none. The restore runs from Rhino's UI queue, which drops
what is queued behind a callback that throws, so it is queued again until it has run, and the next sweep
tries it first. What setting the control outside `Edit` costs: a control that could not be put back has no undo step, only the value in the reply; undoing a
change someone made to that control during the sweep brings back the value being tried, not the
original; and a file saved during a sweep holds the value being tried. The sweep does not mark the
document modified, so closing Rhino during one leaves the saved file as it was.
It is also the only way a tool gets the focused document or the canvas: `TryGetActiveDocument` and
`TryGetActiveCanvas` first ask the document pin (`Core/DocumentPin.cs`, set by `gh_document target`),
and `DocumentGateGuardTests` fails on a direct read.
`ExecuteOnUiThread` hands the work to host-free `Core/BoundedUiInvoker.cs`, under the document lock
(`Core/DocumentLock.cs`). A call waits at most 30 s (`BoundedUiInvoker.DefaultStartBound`), the wait for
the lock included, for Rhino to start its work, and without limit for started work to end. The work's
wrapper and the giving-up caller each try one compare-and-exchange, so a call either did its work or
failed with `DocumentBusyException` having done nothing, and a callback Rhino runs after the caller
gave up does nothing. Rhino can drop a queued callback (`InvokeHelper` runs its queue in one `try`), so
without the bound a dropped one would hang its call and every call behind it. The post is made with
`RhinoApp.InvokeOnUiThread` by one background loop, never by the request thread, because on macOS it does
not return until the main thread has run it; the request thread waits on the item's own signal. The
refusal's reason (`UiWaitReason`) and wording come from the cached status in `Core/UiWaitRefusal.cs`,
and when that status shows the UI thread held, `outline`, `tree` and `status` answer with the same busy
reply they give at once when it is already held (`GrasshopperContext.ReadOrBusy`). A refusal says
nothing was done, so an action whose work has run and that then needs one more UI call (counting a
solve's errors in `Core/SolveCoordinator.cs`, a sweep's read) catches it and says what ran instead
(`SolvePolicy.CountAfter`, `solve.unread`; `SweepPlan`'s busy stops). The
"UI work in flight" count that the liveness inference reads is raised only while the work runs, on the
UI thread, so a call waiting its turn behind a dialog does not hide the dialog, and a cancelled call
never raised it.

**Core/Edits/** - The edit layer: every Cordyceps call that changes a Grasshopper document's canvas
content runs as one `EditTransaction`, so it is one Grasshopper undo step a human can Ctrl+Z, and a call that
throws partway is rolled back. The body records each change before making it (`tx.Record*`, the
per-kind Grasshopper undo actions in `UndoEvents.cs`) and adds or removes objects through
`tx.AddObject`/`tx.RemoveObject`. While it runs, the document's solver is paused. On commit the
transaction pushes one `GH_UndoRecord` named `Cordyceps: <tool> <action>` and hands the changed
objects to `SolveCoordinator` for one scheduled solve; on a throw it undoes the recorded actions
newest first and reports any it could not. The ordering rules (record before mutate, track before
add, one record per change and object, rollback past a failed step) live host-free in
`EditJournal.cs`; joining a nested edit, refused versus unexpected rollback, and when a reply gains
`undo`, `solve` or `warning` are decided host-free in `EditScope.cs`; the reply shapes are in
`EditReplies.cs`. All three are linked into the tests.

**Core/ControlChange.cs** + **Core/GhControl.cs** - How `set` changes a control (panel, slider,
toggle, value list, Expression component). `add` and `config` set a slider together with its range,
through `SliderConfig.Plan`; `SliderConfig.Changes` says whether a `config` would change anything.
`ParamExpression.cs` knows which parameters have an expression of their own, for `modifier`, `get` and `config`.
`ControlChange` holds the rules host-free: read text as a
value for the control, change nothing when it already holds it, read back what it holds after the
write, and make a change back to the current state for a caller that must restore it. `GhControl` is
the Grasshopper adapter and decides nothing. `ExpressionComponent.cs` reaches the Expression
component by type name, because its assembly is not referenced.

**Core/Naming/TypeNameRule.cs** + **Core/ComponentRegistry.cs** - The rule that turns a
component-type name into one type (GUID, exact aliases such as "python", pinned built-ins, exact
name or `Category/Name`; never a partial match) lives host-free in `Core/Naming/TypeNameRule.cs`,
with "did you mean" helpers in `Core/Naming/NameSuggestions.cs`. `ComponentRegistry` is only the
Grasshopper adapter: it builds the installed-type catalog the rule reads, creates the resolved
type, and runs `search`.

**Core/Canvas/** - The host-free canvas model. `CanvasReader.cs` is the only Grasshopper adapter:
it reads the document once into a `CanvasSnapshot` that outline, `gh_inspect` `status` and `trace`,
`gh_canvas` `list`, `find` and `group_list`, `gh_wire list` and the id lookups read. Those replies are
host-free projections of it (`OutlineView.cs`, `StatusView.cs`, `TraceView.cs`, `ListView.cs`,
`GroupListView.cs`, `WireListView.cs`), so they cannot describe one object differently.
`LayoutView.cs` decides `gh_canvas` `validate` and `zoom` and `gh_document capture_canvas` from names
and bounds the tools read themselves, not from the snapshot. An object that
throws while being read (`NodeRead.cs`) is reported on its own by the views that ask the
reader to keep it (`keepUnreadable`), and its exception goes to the log. The listings read at
`Listing` detail, which loses only the part of an object that threw.
`ObjectResolver.cs` is the one resolver for object and group ids (GUID, 8+ hex prefix, unique
case-sensitive nickname; group names in the Groups scope; inside a batch, a ref too). It also decides the `code` and
`candidates` of a refusal, which `LookupError.cs` carries to the reply. `WireRules.cs` decides whether a wire
would close a loop or end at a missing plugin's placeholder, and in what order its two ends are judged, and `WireLoopPolicy` there whether a loop is made when `connect` is given `allowLoop`; `Core/WirePlanner.cs` is its Grasshopper
side and the one judgement of a wire, for `gh_wire` `connect` and `validate` and a batch's `connect`. `Core/DataTrees/` holds the
`gh_inspect(action='tree')` summaries and, in `ValuePreview.cs`, what `outputs`, `geometry` and
`reports` show of a port's values; `DataTreeReader.cs` is the Grasshopper side of both.

**Core/Batch/** - The host-free half of `gh_canvas batch`: `BatchRequest.cs` reads the steps and
holds the limits, `BatchAddress.cs` reads `OBJECT.PORT`, `BatchIndex.cs` adds the objects the batch will
create to what the resolver sees and says which steps depend on a refused one, `BatchCheck.cs`
decides whether the batch may be applied, and `BatchReply.cs` writes the replies. `Tools/GhCanvasTool.Batch.cs` checks every step before it opens the one
edit. It builds each new object off the canvas, as `add` does, and checks later steps against that
object, so nothing predicts what a component will look like. Each step is checked and applied by
the code of its single action. A new kind of step needs the same: share the single action's check
and apply, never write a second one. What only applying can show (Grasshopper refusing an object, one
that changes its ports as it is added, a plugin that throws) is left to the rollback.

**Core/UnifiedToolHelpers.cs** - Shared utilities for the unified tool architecture including
action dispatch, help generation, and standardized response formatting. `ValidateAction` holds every
call to what its action's `ActionInfo` declares; `Core/ActionArguments.cs` decides which arguments the
call would not use, for the seven tools and for a batch's steps, and `Core/ControlArguments.cs` does so
where that depends on the object. `Core/CanvasPosition.cs` refuses a canvas coordinate that a `float`
cannot hold, wherever a call takes one. `ActionArgumentGuardTests` reads the tools' source and fails when an
action's metadata and its code disagree.

**Core/ToolHelpers.cs** - Shared document/component utilities used across every tool:
active-document and component resolution, protected/infrastructure-id checks,
component-info builders, and the conversions to and from Rhino types. The host-free parsers
(GUIDs, JSON lists, colours, booleans) are `Core/ParseHelpers.cs`, and the reply shapes
(`SuccessResponse`, `ErrorResponse`) are `Core/ResponseHelpers.cs`; tools call those directly.

**Core/SolveCoordinator.cs** - The one place Cordyceps starts a Grasshopper solve, including the
solve an edit schedules when it commits. It expires
(cluster-safe) and calls `ScheduleSolution` inside a short UI call, never `NewSolution`, so no call
holds the document lock while Grasshopper solves. A caller that needs the outcome waits off the UI
thread on a ticket (document id + solve generation) through host-free `Core/SolveWait.cs`;
host-free `Core/SolvePolicy.cs` maps the solver switches and the wait outcome to the reported
`solve.state` and its remedy. Per-document solve state (solving, last finished solve, aborted) is
kept by `Core/SolverState.cs`, fed from Grasshopper's solution events by `Core/SolutionWatcher.cs`, which also watches a scheduled
document the document server does not know (one put on the canvas directly rather than through
the server; snapshot revert registers its document, so it is not one), bounded by host-free
`Core/WatchAdoption.cs`. A request also names
the server handling it to `Core/SolverState.cs`, so with two bridges on two ports each reply reports its own.

**Core/DebugLog.cs** - Centralized logging with Info, Warn, Error, Debug levels. Logs are
retrievable via `gh_inspect(action='log')`.

## Tool classes (`Tools/`)

Each tool class is marked with `[McpServerToolType]` and contains a single method marked with
`[McpServerTool]`. The method name is converted to snake_case for the MCP tool name (e.g.,
`GhCanvas` -> `gh_canvas`). Each tool uses an `action` parameter to dispatch to different
operations.

Grasshopper tools:
- **GhCanvasTool** (`gh_canvas`) - Several edits at once (batch); components, values, groups: add, delete, move, find, search,
  list, outline (compact read of the whole definition), bake, get/set values, group management,
  zoomable parameter management, per-parameter data modifiers (flatten/graft/simplify/reverse) and
  expressions, Expression component formulas
- **GhWireTool** (`gh_wire`) - Connect/disconnect components, bulk wiring, validate connections
- **GhDocumentTool** (`gh_document`) - Save, clear documents; snapshots; solver control; sweep a
  control through values (the run is host-free, in `Core/SweepPlan.cs`); capture
  canvas/viewport; pin work to one document (`target`)
- **GhScriptTool** (`gh_script`) - Configure C#/Python script components
- **GhInspectTool** (`gh_inspect`) - Non-blocking connection/liveness probe, component status,
  data-tree shape (`tree`), trace data flow, retrieve debug output

Rhino tools:
- **RhinoSceneTool** (`rhino_scene`) - Object management, selection, layers (full CRUD),
  visibility
- **RhinoRenderTool** (`rhino_render`) - Display modes, camera and named views, render settings,
  materials, environments, lights, ground plane, sun and skylight

Rhino layer, material and environment names resolve in host-free `Core/RhinoNames.cs`, through
`RhinoSceneTool.FindLayer` and `RhinoRenderTool.FindRenderMaterial` / `FindEnvironment`: change name
resolution there, not at a call site. The layer an action puts objects on and creates when it is missing
(`bake`, `set_layer`, `place_image`) is found or made, segment by segment, by `LayerTarget` in host-free
`Core/LayerInputs.cs`, which also removes the layers a call made when nothing lands on them. The arguments of `sun`, `settings`, `ground` and `skylight` are
read and checked in host-free `Core/RenderSettingsInputs.cs` before anything is written, and `bake`'s
reply is decided in `Core/BakeOutcome.cs`.

## The user-facing documentation system

AI agents discover Cordyceps through layers, all user-facing (the audit that keeps them in sync is
in `CLAUDE.md`):

- **`McpServer.cs` `GetServerInstructions()`** - the first thing agents see on MCP initialize.
  Lists all tools with their actions, key points, and resource links.
- **`Knowledge/`** - Markdown guides served as MCP resources (`gh://docs/*`, `gh://patterns/*`):
  getting started, data trees, type system, best practices, component patterns, canvas layout,
  geometry orientation, rendering, common errors, MCP testing.
- **Tool help metadata (`ActionInfo`)** - each tool class defines a `UnifiedToolInfo` with
  per-action metadata (description, required/optional params, example, tips), served by
  `action='help'`.
- **`Resources/ResourceRegistry.cs`** - maps `gh://` URIs to Knowledge/ files and provides dynamic
  `gh://component/{name}` documentation.
- **`Prompts/PromptRegistry.cs`** - workflow templates for multi-step operations (parametric
  geometry, debugging, script setup, optimization, planning).
