---
artifact: data-model
version: 1
depends_on:
  - artifact: project-state
last_validated: 2026-11-11
---

# Data Model

Cordyceps has **no database and no persisted format of its own.** The data it works on — Grasshopper
definitions and the Rhino model — belongs to the host and the human, and is saved by them. What
Cordyceps owns is a small amount of process-lifetime state that dies with Rhino, plus the
identifiers it uses to name host objects on the wire. Those identifiers are the part of this model
that consumers depend on, so they get the most care below.

## Direction

The norm below binds this model; the owner ratified it on 2026-12-23 (`.prawduct/owner-rulings.md`).
Its case clause and its status line are the agent's wording, written after the boundary review
held the first wording against the code; the rule the owner ratified, exact or refused and never a
guess, extended to Rhino layer and material names, is unchanged.
The rest of this file describes the model as it is.

- **A name given for an object, group, port, component type, Rhino layer or Rhino material resolves to exactly one thing or the call refuses it, listing what it could have meant; it never resolves by a partial or fuzzy match, and it never picks one of several. Whether case counts is fixed per kind of name: an object or group nickname matches exactly, case included; a component-type name matches with case ignored; a port name matches exactly, and with case ignored only when that leaves one port; a Rhino layer or material name matches with case ignored. Grasshopper object, group and component-type names resolve only in `src/Cordyceps/Core/Canvas/ObjectResolver.cs` and `src/Cordyceps/Core/Naming/TypeNameRule.cs`.**
  Why: a guess acts on the wrong object without saying so, and the server has grown stricter, refusing what it used to guess at (`api-contract.md` § Deprecation & Compatibility); one resolver per kind of name keeps the rule in one place (`CLAUDE.md` → Rules for code changes). A refused object, group or type name carries a stable `code` and `candidates` (`api-contract.md` → Codes).
  Status: steady-state. Every lookup of a Rhino layer, material or environment by name in the tool classes goes through `src/Cordyceps/Core/RhinoNames.cs`, and no call reads a name as an index. A material name is looked for among render materials first and in the legacy table only when no render material fits; the two are never pooled, because a render material in use has a same-named legacy entry and pooling would make its name fit two. A refused Rhino name is told apart by its sentence, which lists every candidate; it carries no `code` or `candidates` field.

## Entities

### Host-owned (read and changed, never stored by Cordyceps)

| Entity | Owner | How Cordyceps names it on the wire |
|---|---|---|
| Grasshopper document (`GH_Document`) | Grasshopper / the human | Implicitly: the **focused canvas tab**. Every reply's `status.document` names the `.gh` file the call acted on. Only `gh_document(action='target')` takes a document by id (`DocumentID`), to pin work to it |
| Canvas object (component, parameter, slider, panel, scribble…) | Grasshopper | GUID, 8+ hex GUID prefix, or unique case-sensitive nickname; inside one `batch` call, a ref too. One resolver: `Core/Canvas/ObjectResolver.cs` |
| Group | Grasshopper | Exact name, GUID or prefix, in the Groups scope only (a group name is never an object id) |
| Port (component input/output) | the component | 0-based index, or exact name or nickname (case ignored only when that leaves one match). A free-floating parameter is its own single port: no spec, `0`, or its own name or nickname, and nothing else. `Core/ParamSpecLookup.cs` |
| Component type | installed plugins | Exact name (case ignored), `Category/Name`, `Category/Subcategory/Name`, `Name (Category)`, GUID, or a pinned alias. Never a partial match. `Core/Naming/TypeNameRule.cs` |
| Undo record | Grasshopper's undo stack | Named `Cordyceps: <tool> <action>`, returned as the reply's `undo` field |
| Rhino object, layer, material, light, named view, environment | RhinoDoc | GUID for objects; names (full path `Parent::Child` for layers) for the rest |

### Cordyceps-owned, process lifetime

| Entity | Fields | Bound | Lives in |
|---|---|---|---|
| **Snapshot** | key (`documentId`, `name`): the document's Grasshopper `DocumentID` and a string; `documentName` (display name when taken), `data` (binary `GH_Archive` of a whole document), `createdAtUtc`, `sizeBytes` | 20 across all documents, oldest evicted first whichever document holds it; evictions reported in the reply and the log | `Core/SnapshotStore.cs`, one static store per Rhino process |
| **Document pin** | `id` (the document's `DocumentID`), `name` and `filePath` when pinned | 0 or 1 per Rhino process, shared by every client and server | `Core/DocumentPin.cs` |
| **Log entry** | `timestamp`, `level` (INFO/WARN/ERROR/DEBUG), `message` | 500, ring buffer | `Core/LogBuffer.cs` via `Core/DebugLog.cs` |
| **Document solve state** | `documentId`, `documentName`, solving since, depth, last finished solve, aborted | one per watched document | `Core/SolverState.cs` |
| **Server state** | `ServerState` (Stopped / Starting / Running / Stopping / Failed), port, start error, command count, last command, in-flight count | one per server (per port) | `McpServer.cs`, `Core/ServerState.cs` |
| **Edit transaction journal** | ordered recorded undo actions, added/removed objects | one per call; discarded at commit or rollback | `Core/Edits/` |

### Cordyceps-written files

| File | Where | Lifetime |
|---|---|---|
| Canvas and viewport captures (`.png`, `.jpg`, `.bmp`) | The caller's `path`, or `<temp>/Cordyceps/<prefix>_<timestamp>.<ext>` | **Never deleted by Cordyceps**; temp captures accumulate until the OS clears the temp directory |
| Saved definitions (`gh_document save`) | The caller's `path` | The user's file from then on |

## Relationships

- A Grasshopper document has many canvas objects; a group has many member objects, and an object
  may be in several groups. A component has ordered input and output ports.
- A snapshot is a copy of **one** document's content and belongs to that document: the store is
  keyed by (document id, name). A reverted document keeps its id, because `GH_Document.Read`
  restores `DocumentID` from the archive, so it still owns its snapshots after any number of reverts.
- An edit transaction produces at most one undo record, on the document it changed.
- A server is owned by exactly one `Cordyceps` component; one server per port.
- A status block's server fields (`listening`, port, uptime, counters) describe the server that is
  answering the request, however many are running. The Rhino and Grasshopper fields are process-wide.

## State Machines

### Server lifecycle (`Core/ServerStateTransitions.cs`)

- `Stopped → Starting` on start; `Starting → Running` once the listener is bound; `Starting →
  Failed` on a bind or discovery error (with `StartError`).
- `Running → Stopping` on stop (port is freed before `Stop()` returns); `Stopping → Stopped` when
  in-flight handlers drain or after 2 s.
- `Failed` and `Stopped` may start again, unless the server has been disposed. A disposed server
  never starts, whatever its state: disposal is a flag beside the state, because the background
  teardown still writes `Stopped` after `Dispose()` returns.

### Edit transaction (`Core/Edits/EditScope.cs`, `EditJournal.cs`)

- open (solver paused) → body runs, recording each change before making it → **commit** (one undo
  record pushed, solver restored, one solve scheduled) or **rollback** (recorded actions undone
  newest first; failures reported in `rollbackFailures`).
- A nested `Edit` joins the outer transaction rather than opening a second one.

### Solve (as reported in `solve.state`, `Core/SolvePolicy.cs`)

`completed | aborted | over_budget | not_started | solver_disabled | solutions_locked | not_watched |
document_closed`, plus `scheduled` for a solve an edit or `clear` started without waiting.

## Constraints

- **Ids resolve exactly or not at all.** A name that fits two things acts on nothing and the error
  lists the candidates, also as data (`api-contract.md` → Codes). Removal actions never resolve a default nickname or the default group
  name `Group`.
- **Validate, then mutate.** Every input is resolved and validated before the first change; a parse
  failure is an error, never an empty collection (`.claude/rules/learnings/core.md`).
- **Snapshot names are unique per document.** Saving an existing name in the same document
  replaces it; the same name in another document is a different snapshot.
- **A snapshot goes back only into its own document.** `revert` and `snapshot_delete` see only the
  focused document's snapshots; a name held only by other documents is refused, naming them (#120).
  Two tabs can share a `DocumentID` (a "Save As" copy keeps it), and then a snapshot of one can be
  reverted into the other; both are the same definition's lineage, so that is accepted.
- **A pin refuses, never redirects.** While a document is pinned, a call that uses a Grasshopper
  document runs only when the focused document has the pinned id, is the pinned file when the pin
  has one, and no other open document shares the id. Closing the pinned document keeps the pin; only `target` moves or clears it (#46).
- **Snapshots do not survive Rhino.** They are memory-only; a crash or restart loses all 20.

## Access Paths

Only two entities grow:

| Entity | Volume | Read | Found by |
|---|---|---|---|
| Snapshot | ≤ 20 per process; each is a whole document (can be MBs) | `revert`, `snapshots` | Dictionary by (document id, name); listing returns metadata only (`name`, `document`, `documentId`, `focused`, `sizeBytes`, `createdAtUtc`), never `data` |
| Log entry | ≤ 500 | `gh_inspect(action='log')` | Ring buffer scan, newest last |

Heavy field: `Snapshot.data`. The store has a count cap, not a byte cap, so 20 snapshots of a large
definition can hold a lot of memory. A byte cap was considered and deferred (project-state,
2026-07-02: "revisit if document sizes make 20 snapshots too heavy").

Canvas reads (`outline`, `gh_inspect` `status` and `trace`, `gh_canvas` `list`, `find` and
`group_list`, `gh_wire list`) and lookups by name read the whole
document once per call into a `CanvasSnapshot` (`Core/Canvas/CanvasReader.cs`) and work from that.
`outline`, `status` and `trace` read at `Full` detail, where a node whose read threw holds only its
identity and `ReadError`; all three keep such nodes and report them. The four listings read at
`Listing` detail, where each part of an object is read on its own: a part that threw is null in the
reply and the object is named in `unread` (`UnreadObjects` in `Core/Canvas/NodeRead.cs`).
`gh_inspect` `disconnected` and `reports`, `gh_canvas` `validate` and `zoom`, and `gh_document
capture_canvas` walk the document themselves and name such an object in `unread` too.

## Norm candidates (ruled on 2026-12-23)

The owner ruled on these on 2026-12-23; what binds is the `## Direction` section above.

1. Cordyceps keeps no persisted format of its own; anything that must outlive Rhino is saved by
   the human or by the host's own file format. — Not a norm, by the owner's choice: it stays a
   description of the code.
2. Object, group, port and type names resolve exactly or fail with candidates — never a guess.
   — Ratified, extended to Rhino layer and material names (§ Direction).
