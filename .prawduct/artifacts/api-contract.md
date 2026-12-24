---
artifact: api-contract
version: 1
depends_on:
  - artifact: data-model
  - artifact: security-model
last_validated: 2026-11-11
---

# API Contract

The contract every Cordyceps user depends on: the MCP tools, their actions and parameters, and the
reply shape. Producers, consumers and the investigation a change owes are in
`boundary-patterns.md` → MCP Tool / Action Contract.

## Direction

The norms below bind this surface; the owner ratified them on 2026-12-23
(`.prawduct/owner-rulings.md`). Two more govern it from `project-preferences.md`: few tools, many
actions (owner, 2026-11-09), and the documentation audit. The rest of this file describes the
surface as it is.

- **Every tool reply is a JSON object with a boolean `success`; a tool failure is a normal result (`isError: true`), never thrown across the MCP boundary or turned into a JSON-RPC error, and it carries the message only, never a stack trace.**
  Why: an agent reads every reply, success or failure, through one shape, and what is meant for the maintainer goes to the debug log (`project-state.yaml` → `design_decisions.error_handling_approach`; `project-preferences.md` → Architecture Patterns).
  Status: steady-state
- **Every input is resolved and validated before the first document change: a parse failure is an error, never an empty value; an argument the action does not take is refused; and a call over several ids reports each id's result, with `success: false` when any failed.**
  Why: the 2026-07-02 janitor audit traced most of its high findings to one class of defect: calls that changed the document before finding they could not finish, read unparseable input as empty, or reported silent skips as success (`.claude/rules/learnings/core.md`).
  Status: steady-state
- **Agents do not call `gh_document undo` or `redo`; an agent restores state with `snapshot` and `revert`.**
  Why: the undo list belongs to the human (owner, 2026-11-11, made permanent on 2026-12-23 in place of "for now").
  Status: steady-state
- **A tool is not renamed or removed without an owner decision; every breaking change ships with a `**Breaking:**` entry in `CHANGELOG.md` saying what changed and what to call instead; and there is no deprecation window.**
  Why: the server, its schema and its instructions ship together in one `.gha` and clients read them live, so versioning is deferred (owner, 2026-11-11: "Deferral is OK. Our API is tightly coupled from client to server to MCP, and version mismatches are unlikely."); the CHANGELOG entry is what saved prompts and scripts have instead. The deferral's revisit trigger (§ Versioning) reopens this norm.
  Status: steady-state

## Overview & Surface Type

- **Surface:** a network service, local only: MCP over JSON-RPC 2.0, protocol version
  `2025-06-18`, Streamable HTTP in stateless mode at `POST http://127.0.0.1:<port>/mcp` (default
  port 26929). JSON responses only; no SSE stream. Also `GET /health` (status JSON) for humans and
  scripts.
- **Consumers:** external. AI agents in MCP clients (Claude Desktop, Claude Code, Cursor, VS Code)
  and developers calling the tools from their own scripts with no AI in the loop.
- **Where the contract lives:** there is no static schema file. The canonical contract is what the
  server returns at runtime: `tools/list` (built by reflection from the `[McpServerTool]` methods
  and their `[Description]`s), `initialize`'s `instructions` (`McpServer.GetServerInstructions()`),
  and each tool's `action='help'` (`ActionInfo` in the tool class). The tool names are pinned by a
  test in `Cordyceps.Tests`.

## Operations

| MCP method | Purpose |
|---|---|
| `initialize` | Server info (`name`, `version` with pre-release tag), capabilities, the server instructions |
| `tools/list`, `tools/call` | The seven tools below |
| `resources/list`, `resources/read` | `gh://docs/*` guides, `gh://patterns/*`, and generated `gh://component/{name}` docs |
| `prompts/list`, `prompts/get` | Workflow templates (`create_parametric_geometry`, `debug_data_mismatch`, `setup_script_component`, `optimize_canvas`, `plan_definition`, …) |
| `ping`, `notifications/initialized` | Protocol housekeeping |

**Tools.** Each tool is one method taking an `action` and dispatching on it; `action='help'` on any
tool returns its per-action metadata. The current action lists are in the server instructions and
each tool's `[Description]`, and are not repeated here so they cannot drift:

| Tool | Domain | Mutates? |
|---|---|---|
| `gh_canvas` | Components, values, groups, layout, ports, bake | Yes (one undo step per call); reads: `find`, `search`, `list`, `outline`, `info`, `bounds`, `validate`, `get` |
| `gh_wire` | Wires | `connect`, `disconnect`, `clear`; reads: `list`, `validate` |
| `gh_script` | C# and Python 3 script components | `set`, `configure` (rebuild and report); reads: `get`, `info` |
| `gh_document` | Save, clear, solver, recompute, sweep, snapshots, captures, document pin | `target` (sets or clears the pin, which makes other calls refuse; changes no document), `clear`, `revert` (replaces the document), `save` (writes a file), `solver`, `sweep` (sets a control and puts it back; no undo step; `restore.state` says whether it did); `undo`/`redo` are refused for agents |
| `gh_inspect` | Status, data flow, trees, log, liveness | Read-only. `connection` never touches the UI thread |
| `rhino_scene` | Rhino objects, layers, images, command scripts | Yes (Rhino's own undo, not Cordyceps') |
| `rhino_render` | Display, camera, views, lights, materials, environments | Yes |

Idempotence: reads are safe to repeat. Edits are not idempotent in general (`add` adds another),
with documented exceptions (`place_image replace=true`; a `gh_script set` of unchanged code records
nothing).

## Inputs & Outputs

**Inputs.** Every parameter is a primitive (string, integer, number, boolean). Collections are
passed as a **JSON array inside a string** (`ids='["a1b2c3d4","Slider"]'`). Argument names are
exact and case-sensitive; an argument the tool does not declare is refused before the tool runs,
naming the closest real one (`Core/ToolArgumentBinder.cs`). An argument sent as JSON `null` counts as
omitted.

**A call uses every argument it is given, or is refused** with `unused_argument` before anything runs
(`Core/ActionArguments.cs`). An action takes the arguments its help lists as `required` and `optional`;
`conditions` says when another argument of the same call rules one out (`id` beside `ids`), and which
argument is another name for which. Not given, and so never refused: `null`, empty text, and a value equal
to the argument's documented default, because a tool cannot tell that from an argument left out. A boolean
without a default (leaving it out means "leave this as it is") counts whenever it is sent. `action='help'`
is not checked. So making an action stop taking an argument is breaking, and so is giving an argument a
default that was not there. A whole number below what its argument can mean is refused, not read as left
out or clamped (`Core/WholeArguments.cs`). What depends on the object is refused by the action, before it changes
anything, with the same code: `add` given `min`, `max`, `value` or `decimals` for anything but a Number
Slider, `config` given the settings of the other kind of control (`Core/ControlArguments.cs`). Under the
same rule `move` refuses a group (`wrong_kind`: it has no position of its own; `group_move` moves its
members), and a canvas coordinate Grasshopper cannot hold (beyond ±3.4E+38, where a `float` becomes
infinite) is refused wherever one is taken: `add`, `constant`, `move`, `group_move` (the offset, and its
sum with each member's position), `view`, `capture_region`, and batch steps (`Core/CanvasPosition.cs`).

Names of canvas objects, groups,
ports and component types follow `data-model.md` → Entities: exact match or a refusal with
candidates, never a guess. Rhino layer, material and environment names follow `data-model.md` →
Direction (`Core/RhinoNames.cs`): a layer by full path or a short name only one layer has, a material
or environment by id or a name only one has, case ignored; a name several share is refused with every
one it fits listed in the sentence (full paths; name and id), and with no `code`.

**Outputs.** A `tools/call` result is one text content item holding a JSON object:

```json
{ "success": true, "...action fields...": "...",
  "undo": "Cordyceps: gh_canvas add",
  "status": { "document": "bridge.gh", "ui": "responsive", "solving": false } }
```

- `success` (boolean) is always present. MCP `isError` is set exactly when `success` is `false`.
- `undo` names the Grasshopper undo step a canvas-changing call recorded; absent when nothing
  changed.
- `solve` appears on calls that wait for, or were refused, a solve:
  `{state, elapsedMs, solveMs, errors, warnings, remedy}`, plus `unreadable` when some objects threw
  while they were counted.
- `status` is added to **every** reply, failures included, by one choke point
  (`McpServer.WithStatus`): `document`, `ui`, `solving`, plus `solving_since`, `modal_inferred`,
  `solving_document`, `hint` when something is off.
- When a slider keeps a different number from the one requested (it rounds to its decimal places,
  or to a whole, even or odd number by its type),
  `gh_canvas` `set`, `config` and `add` reply `value` as stored, plus `requested` (the caller's
  text) and `note`. `success` stays true; both are absent when the slider holds the request.
  On a slider with its own expression, `config`'s `value` is the expression's result, as `get`'s is,
  and both add `expression` and `sliderValue`, the number the slider holds; `requested` and `note`
  compare the request with that number.
- Per-id actions return per-id results, and `success:false` overall when any id failed. A
  `gh_canvas` `delete`, `move`, `preview` or `enable` that named one object and failed also has that
  entry's `error`, and a refused name's `code` and `candidates`, at the top.
- `gh_wire connect` given `allowLoop=true` makes a wire that closes a loop, and its reply then has
  `loop`, a sentence naming the loop; without the argument the wire is refused, and `loop` is never
  present.
- There is no pagination. Long listings are capped where they are (`outline` problems at 10,
  `tree` at 50 ids per call); `status` is not capped.

## Error Model

Recorded in `project-state.yaml` → `design_decisions.api_error_model_approach`. As built:

| Layer | When | Shape |
|---|---|---|
| HTTP | Bad origin (403), wrong `Accept` (406), no `Content-Length` (411), body > 10 MB (413), malformed request: not JSON, not one request object, or a `method` or id that cannot be read (400), wrong method on `/mcp` (405), a fault in the server itself (500) | Status code, no body |
| JSON-RPC error | Unknown method, or `tools/call` naming a tool that does not exist | `{"error": {"code": -32603, "message": "..."}}` |
| Tool failure | Anything that goes wrong for a known tool: bad arguments, refusals, host errors, exceptions | A normal result with `isError: true` and `{"success": false, "error": "<sentence>", ...}` |

Tool failures are never thrown across the boundary (`project-preferences.md` → Architecture
Patterns). Exceptions become `{success:false, error: <message>}` with the message only; the stack
trace goes to the debug log, never the reply.

Structured failure fields that clients can rely on: `code` and what comes with it (below) on a
refused name, and on a call refused because of the document; `rolledBack` (boolean) and `rollbackFailures`
(`[{step, kind, id, error}]`) on a failed edit; `notFound` and `failed` (`notSelectable` for
`select`) arrays on bulk Rhino actions given ids, `bbox`, `zoom` and `material_apply` included; `notSelectable` or `skipped`, with a `note` and
`success: true`, on those given a filter or a class (at most 50 ids listed); `notReplaced`, with a
`note` and `success: true`, on `place_image replace=true`; `failed` (at most 50 ids, each with
the reason) with `success: false` on a `layer_delete deleteObjects=true` refused before it changed
anything, and `skipped` (at most 50 ids, each with where the object is now) with a `note` on a
`layer_delete` that ran and could not delete or move every object, whose `success` says whether the layer went; `notApplied` (names of settings) with
`success: false` on a `layer_set` Rhino ignored part of; `skipped` (`[{output, index, type, reason}]`,
at most 50) with `itemCount` and a `note` on a `bake` that left items out, `success: false` with an
`error` when the outputs held items and none was baked;
per-id result entries on bulk canvas actions; `notMoved`
(`[{id, error}]`) on a `group_move` that left a listed id behind, with `success` still true when
that id is no longer on the canvas; `notOnCanvas` (array of ids) on a `group_remove` that dropped a
member whose object is gone, and on a group in `group_list` that lists one; `solve.state` and `solve.remedy`.

### Codes

`error` is a sentence for the agent to read, and its wording may improve. `code` is the part to branch
on: a value never changes meaning. This table is every code a tool reply can carry; the JSON-RPC
`error.code` above is a number and unrelated.

| `code` | Means | Beside it |
|---|---|---|
| `ambiguous_name` | The text fits several objects, groups or component types. For an object: a shared nickname, a shared GUID prefix, or one object's nickname that is another's prefix | object or group: `candidates`; type: `matches`, `matchCount` |
| `unknown_object` | No object has that name or id, or no group where the action takes a group | `candidates`: near misses, a group of that exact name where the action takes groups, and objects whose nickname could not be read |
| `default_nickname` | A call that removes something was given a name every new object gets | `candidates`: every object carrying it |
| `uncertain_nickname` | A call that removes something was given a nickname while another object's cannot be read, so it may not be the only one | `candidates`: the object known to carry it, then those that may |
| `wrong_kind` | The name or id is a group's where the action takes only components and parameters, or an object's where it takes a group | `candidates`: near misses of the kind it takes, often none |
| `id_required` | Empty text where an id belongs, or neither of `id` and `ids`. A required argument left out altogether is an argument error: no `code`, and `required` lists what the action needs | `candidates`, empty |
| `unresolved_ids` | Ids of a list that must resolve whole did not, and the call did nothing. `outline` given a single group answers with that group's own code instead | `unresolved`: `[{index, id, error, code, candidates}]` |
| `unknown_type` | No component type has that name | `suggestions`, when there are any |
| `unknown_category` | The category part of a type name is not installed | `suggestions`, when there are any |
| `guid_not_installed` | No installed component type has that GUID | nothing |
| `type_required` | No type was given | nothing |
| `not_instantiated` | The type resolved but Grasshopper did not create it | nothing |
| `pin_mismatch` | Work is pinned to a document and the focused one is not it, or another open document shares its id. The call did nothing, and answers the same until the focus or the pin changes | nothing |
| `no_document` | Grasshopper has no document open, or no canvas | nothing |
| `unused_argument` | The call gave arguments it would not have used: the action does not take them, or another argument or the kind of object rules them out. The call did nothing. An argument no action of the tool has is refused earlier, with no `code` | `unused`: their names; from a single call refused for its arguments alone also `required`, `optional`, `example` |

- A **candidate** is `{id, nickname, type}`: the full GUID to pass back, the nickname (or a group's
  name), and the type's name (`Group` for a group). `nickname` or `type` is null when the object threw
  when asked for it. Every candidate is one the refused action accepts, so the list can hold fewer
  than the sentence names. It is always there beside an object's code, `[]` when there is nothing to
  offer, except beside `unresolved_ids`. At most 10 are listed; `candidatesOmitted` counts the rest.
- `gh_wire` and `gh_document sweep` take object names in two arguments, so a refusal adds `argument`:
  `sourceId` or `targetId`, `control` or `read`. So does each entry of a batch's `failed`.
- In a batch a candidate can be an object the batch itself creates. It has no id yet, so `id` is null
  and `step` and `ref` say which it is.
- `code` belongs to the `error` beside it. In a per-id reply it is on each failed entry. At the top it
  is there only when the call named one object (`delete`, `move`, `preview`, `enable`), beside that
  entry's own `error`; with several, the top `error` (when there is one) only counts the failures. `gh_inspect tree`, whose `errors`
  are sentences, has `unresolved` for the names it could not resolve.
- A type is passed back as a spelling and an object as an id, so `matches` and `suggestions` carry
  `use` and `candidates` carry `id`.
- A failure with no `code` is about neither a canvas object's, group's or type's name, the document nor an
  unused argument: a port, a value, a busy host, or a Rhino layer, material or environment name, whose
  refusal lists its candidates in the sentence.
  Those are sentences only. Whether they get codes too is undecided.
- An object of Cordyceps's own reads as `unknown_object`, like any id that names nothing.

The values live in `src/Cordyceps/Core/Canvas/LookupError.cs` (`LookupCode`, `DocumentCode`,
`ArgumentCode`) and
`src/Cordyceps/Core/Naming/TypeNameRule.cs`; a test fails when one is missing from this table or from
the common errors guide.

### Batch

`gh_canvas batch` takes `steps`, a JSON array of single edits, and is all or nothing.

- **A step** is `{"action": …}` with the arguments of that single action, converted and checked as a
  call's are; a repeated argument is refused, and one the step does not take is refused with `unused_argument` when it gives something. A name that is no argument of `gh_canvas` or of any step is refused whatever its value, with no `code`, as a single call refuses it. `connect` is the exception: `from` and `to`,
  each `OBJECT.PORT`. Adding a kind of step or an optional argument is non-breaking.
- **`ref`** names an object for later steps of the same call and is not kept after it. Real ids come back
  in `results`.
- **`success: false`** means the canvas is unchanged, unless `rolledBack` is `false`. A refused batch has
  `total`, `failed` (`[{step, action, ref, argument, error, …}]`, one entry per fault found, with the single
  action's own `code`, `candidates` and other fields; from the 51st entry on, only `error` and `code`) and
  `notChecked` (`[{step, action, ref, dependsOn}]`). There can be more faults than
  are listed: one fault in a step can hide another in it, and a refused wire can hide a loop that a later
  wire would close. A batch that rolled back has the edit fields and, when
  a step threw, `failed` with that step.
- **`success: true`** means every step was done, whatever the solve did: `total`, `results`
  (`[{step, action, ref, …}]`, each with the single action's reply fields), `undo`, `solve`. `solve.state` is
  `scheduled` unless the call passed `timeout`. As for a single call, `undo` and `solve` are absent when no
  step changed anything.
- `step` and `dependsOn` count from 0. `ref` is absent when the step has none.
- Limits: 200 steps, 200,000 characters, 200 ids per group. A list over a limit, or one that is not a JSON
  array of steps, is refused whole with `error` alone. A call refused because of the document has its
  `code` (`pin_mismatch`, `no_document`) and no `failed`.

## Versioning

**Deferred (owner, 2026-11-11):** *"Deferral is OK. Our API is tightly coupled from client to server
to MCP, and version mismatches are unlikely."* Mirrored in `project-state.yaml` →
`design_decisions.api_versioning_approach`.

- **Mechanism today:** none on the wire. The surface is versioned only through the package (semver
  `X.Y.Z` on the `.gha`, reported as `serverInfo.version` on `initialize`). The schema, the
  instructions and the server always ship together in one `.gha`, and clients re-read them on
  every connect, so a client never calls a schema older than the server it is talking to.
- **Where skew still bites:** saved agent prompts, scripts written against an older release, and a
  model's memory of a tool surface it saw in training or in an earlier session.
- **Revisit trigger:** the first rename or removal of a tool, action or parameter that existing
  prompts or saved scripts would call; or the first consumer that pins a recorded schema instead of
  reading it live.

## Deprecation & Compatibility

What the project actually does, from the CHANGELOG:

- New capability is **a new action on an existing tool**, never a new tool, unless the owner rules
  otherwise (`project-preferences.md`, owner norm 2026-11-09). Adding an action or an optional
  parameter is non-breaking.
- **Breaking changes ship in ordinary releases**, including patch and minor versions, each flagged
  `**Breaking:**` in `CHANGELOG.md` with what changed and what to call instead (each release's
  `### Changed` section lists them). There is no deprecation window and no in-band
  deprecation warning.
- Most breaking changes so far made the server **stricter** (refuse what it used to guess at),
  which breaks callers that relied on the guess, not callers using the documented form.
- `Core/DeprecationRegistry.cs` tracks deprecated **Grasshopper components** (`IGH_UpgradeObject`),
  so `search` and `add` can steer agents to the replacement. It is not a deprecation mechanism for
  Cordyceps' own tools or actions.

Retention: none — breaking changes ship in any release, each flagged `**Breaking:**` in CHANGELOG.md.

## Surface Inventory & Stability Tiers

The tool level is the declared surface; actions and parameters within each tool are listed live by
`action='help'`. The `stable` tier means a tool is not renamed or removed without an owner decision
and a `**Breaking:**` entry; with `Retention: none` above, it does not promise a deprecation window.

- `gh_canvas` — stable
- `gh_wire` — stable
- `gh_script` — stable
- `gh_document` — stable
- `gh_inspect` — stable
- `rhino_scene` — stable
- `rhino_render` — stable

Not a public contract: the text of `error` messages, the exact wording of `hint` and `remedy`, the
`/health` JSON (a debugging aid), and the debug log format.

## Conventions

- Tool names are snake_case, derived from the method name (`GhCanvas` → `gh_canvas`,
  `Core/McpNaming.cs`). Action names are lower snake_case. Parameter names are camelCase.
- Ids are Grasshopper GUIDs (or 8+ hex prefixes, or unique nicknames), opaque to the caller.
- Canvas coordinates are Grasshopper canvas pixels; geometry uses Rhino model units.
- Timeouts are seconds (`timeout`); reported durations are milliseconds (`elapsedMs`, `solveMs`).
- An omitted optional parameter takes its declared default, and an argument sent as JSON `null`
  counts as omitted; a missing required one is refused
  (`Missing required parameter: <name>`). An empty string for an optional argument also counts as
  omitted in the Rhino tools.
- A boolean argument takes true/false, 1/0 or yes/no, case ignored (`Core/BoolArguments.cs`); other
  text is refused, naming the argument, before anything changes.
- On output, optional fields are omitted when they do not apply.

## Security

Authentication and trust are in `security-model.md`. At this boundary specifically: arguments are
validated before any change (`.claude/rules/learnings/core.md`, validate-then-mutate); undeclared
arguments are refused; request bodies are capped at 10 MB; error replies carry the message only,
never a stack trace. Two actions execute code by design (`gh_script set`/`configure`,
`rhino_scene script`); the security model explains why that is acceptable and where it is not.

## Conditional Patterns

- **Long-running work:** a solve is started and waited for with a caller-chosen `timeout`
  (1–300 s). Past it, the reply says `over_budget` and the solve keeps running; the caller polls
  `gh_inspect(action='connection')` until `solving` is false. Nothing is held open longer.
- **Concurrency:** calls may arrive concurrently; document work is serialized on the Rhino UI
  thread, and a call whose work has not started within 30 s (the wait for the document lock
  included) gets a busy error, having done nothing; work that has started is waited for until it
  ends. The error has no `code`: the status block is what a client branches on. There are no conditional
  writes (no ETag); a human editing the same canvas is the expected concurrent writer.
- **Correlation:** the JSON-RPC `id` is echoed exactly (including `"id": null`). No separate request
  id.

## Norm candidates (ruled on 2026-12-23)

The owner ruled on these on 2026-12-23; what binds is the `## Direction` section above.

1. Every tool reply is a JSON object with a boolean `success`, and every reply carries `status`.
   — The `success` half is ratified as the reply contract (§ Direction); the `status` half in
   `observability-strategy.md` § Direction.
2. Tool failures are results, never protocol errors; the reply never carries a stack trace.
   — Ratified as part of the reply contract (§ Direction).
3. A change to a tool, action, parameter or reply field updates the server instructions,
   `action='help'`, the knowledge guides and the CHANGELOG in the same change (already a
   preference row: the Documentation Audit). — Ratified; it lives in `project-preferences.md`
   → Enforcement.
