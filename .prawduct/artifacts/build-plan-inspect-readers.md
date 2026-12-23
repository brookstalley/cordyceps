---
artifact: build-plan
version: 2
scope: inspect-readers
branch: fix/inspect-readers
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/data-model.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because both edit GhInspectTool.cs; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — the read actions see the canvas through one reader

Branch: `fix/inspect-readers` (off `develop` at 997d36b). One PR.
Critic mode: one `cumulative` review at the end (a two-chunk plan; Chunk 02 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #100 and the first half of #99, both deferred by
  `.prawduct/artifacts/build-plan-canvas-read.md`. The owner is away; inferences below are the
  coordinator's or the delegate's under the owner's 2026-12-22 ruling
  (`.prawduct/owner-rulings.md`), not the owner's words.
- **Product:** two read actions never describe the same object differently. `outputs`, `geometry`
  and `reports` read values through the reader `tree` uses. `status` and `trace` read the snapshot
  `outline` uses. `trace` lists each object once.
- **Architecture:** decisions and reply shapes go in host-free files with tests; the Grasshopper
  side only copies values out. The snapshot gains what these two actions need and nothing else,
  because the second half of #99 extends it again.
- **Constraint:** replies stay as they are, except the `trace` duplicate and the consequences of
  one shared reader listed under Inferences 3 to 6, 8 and 9. Each goes in the change fragment.
- **Facts this plan rests on** (decompiled from the referenced Grasshopper 8.0.23304 package):
  1. `GH_Structure.AllData(true)` walks branches in path order, items in list order, and leaves out
     nulls. `VolatileDataCount` counts nulls. So `outputs`' `count` can exceed what it can preview.
  2. `Recipients` is appended to as wires are made. When a file is opened it is rebuilt by walking
     the receiving parameters in document order.
- **Inferences** (all the coordinator's under the owner's 2026-12-22 ruling: 1, 2, 8 and 9 its own;
  3 to 7 proposed by the delegate, with 4, 5 and 6 accepted by name and 3 and 7 left standing):
  1. `geometry` and `reports` move to the shared value reader too, because the issue asks for one
     reader of tree data to remain.
  2. The response shapes of `status` and `trace` do not change except for the duplicate.
  3. The row `trace` keeps for a repeated object is the first one the old walk printed, so a reply
     is the old reply with later repeats removed. `depth` is therefore along that first path, not
     always the shortest. Keeping the walk order leaves every other reply alone. A start object
     that a wiring loop reaches again is still listed, once, because that row is what shows the loop.
  4. Downstream siblings on one output come in document order, not the order they were wired.
     The snapshot records a wire once, on the receiving input, and a second list of recipients
     could disagree with it. Fact 2: reopening the file gave document order already. Nothing
     documented promised wiring order (checked: the help metadata, `src/Cordyceps/Knowledge/`, the
     server instructions, `api-contract.md`), so the `trace` help now states the order.
  5. A wire whose other end cannot be placed on the canvas is not in the snapshot. `trace` then
     carries `unread`, the field and wording `outline` uses, only when there is such a wire,
     because the snapshot's rule is that every view that prints wiring says so. #99 says replies
     do not change; a field that appears only on failure breaks no caller that works today, and
     leaving a wire out silently is the defect this product keeps fixing.
  6. A parameter with a wire into it has an input, even when it draws no input grip. Older wiring
     calls could feed a slider, `trace` showed that wire, and the snapshot dropped it. `outline`
     will now show it too, which is a visible change to `outline`.
  7. `disconnected`, and the document walk in `reports`, stay as they are. `disconnected` already
     uses the shared health rule and would need two more snapshot fields (the .NET type name and
     each port's type name). `reports` needs the live parameter to read its text, and it does not
     filter infrastructure.
  8. One object that throws while being read does not fail `status` or `trace`: an agent runs
     `status` to find out what is broken, so a third-party component that throws must not hide the
     health of the rest. The object is listed with its error (`status` `UNREADABLE` with
     `summary.unreadable`; an `error` field in `trace`) and the reply carries `unread`. These
     appear only on such a failure. `success` stays true, because the read itself was answered.
     This holds for every member the two actions read, the name included, and an object that throws
     when asked about a wire costs that wire, not the health of the object at the other end. The
     object's id is the one member not guarded. An object whose health was readable but which threw
     from some other member also shows as `UNREADABLE`: the reply says it could not be read, which
     is true, and keeping half of a failed read is not worth its rules.
  9. A trace that stopped at its depth limit says so in `depthLimit`, only when something is
     missing because of it. The limit itself is unchanged.
- **#100 closes although `bake` still calls `AllData`:** `bake` in
  `src/Cordyceps/Tools/Unified/GhCanvasTool.cs` converts items into Rhino objects. It does not
  describe a tree to the caller, so it is not a second reader of the kind #100 is about, and there
  is no second description for it to disagree with. Do not reopen #100 for it.
- **Tradeoffs accepted:**
  - `status` and `trace` now read the whole canvas in full detail, as `outline` does.
  - `outline` still fails, naming the object, when one throws. Its reply format has no place for an
    unreadable object, and another track is changing that format. A caller that hits this has
    `status`, which lists the object.
- **Out of scope:** `list`, `group_list` and `gh_wire list` (#99 stays open for them); `bake`; new
  formats, and new fields other than those in Inferences 5, 8 and 9.
- **Decisions made mid-build:**
  - A start object the snapshot does not hold is an error, not an empty trace. Only an object with
    no attributes, or one from another document, can be in that state. Settled by the Product goal
    of canvas-read: a result never says less than is true.
  - `trace` finds its start in the snapshot it walks (`ObjectResolver`, as `outline id=` does)
    instead of through `ToolHelpers`, whose lookup asks every component its name unguarded. Same
    rule and messages, one read instead of two. An id of an object Grasshopper holds but the canvas
    does not show is now `Component not found`, as in every other listing.
  - `src/Cordyceps/Core/ToolHelpers.cs` belongs to another track in this wave, so its infrastructure
    scan is wrapped, not changed: when it throws, `CanvasReader` gathers the same inputs with each
    object guarded and applies the same `InfrastructureIds.Compute`. Moving the guard into
    `ToolHelpers.GetCordycepsInfrastructureIds` later would remove that second scan and protect
    every other action too.
- **Level:** High for the rules. The host side is verified by reading only until the live check runs.

## Status

- [x] Chunk 01: one reader of port values
- [x] Chunk 02: status and trace on the snapshot

### Chunk 01: one reader of port values

Closes #100.

- `src/Cordyceps/Core/DataTrees/DataTreeReader.cs`: read a parameter's values (counts, and its
  items lazily in tree order).
- new `src/Cordyceps/Core/DataTrees/ValuePreview.cs`: host-free. Leaves out nulls, caps the
  preview, says when it is truncated, and builds the `outputs` and `geometry` entries and the
  `reports` text.
- `src/Cordyceps/Tools/Unified/GhInspectTool.cs`: `outputs`, `geometry` and `reports` use them.
- Tests: the cap, truncation counted over all items, nulls, laziness, and the exact JSON of each entry.

Done when: the tests pass, and no `AllData` call remains in the inspect tool.

### Chunk 02: status and trace on the snapshot

First half of #99.

- **Type:** cumulative-final
- `src/Cordyceps/Core/Canvas/CanvasSnapshot.cs`: a node's ribbon category; the wires into and out
  of a node; when a parameter object has an input.
- `src/Cordyceps/Core/Canvas/CanvasReader.cs`: fill them.
- new `src/Cordyceps/Core/Canvas/NodeRead.cs`: host-free. One object's failed read becomes an
  unreadable node, or an error naming it for a caller that does not report such nodes. The
  exceptions themselves are logged at ERROR, once per read, with type and stack.
- new `src/Cordyceps/Core/Canvas/StatusView.cs` and new `src/Cordyceps/Core/Canvas/TraceView.cs`:
  host-free projections holding the reply shapes and the walk.
- `src/Cordyceps/Tools/Unified/GhInspectTool.cs`: both actions become a read plus a projection.
- Docs: the `trace` tip in `ActionInfo`, and the reader paragraphs in `docs/architecture.md` and
  `.prawduct/artifacts/data-model.md`.
- Tests: exact reply JSON, the category filter, a diamond, a loop, the depth limit, infrastructure,
  port order, `unread`, an object that throws (on the canvas, on the path, as the start), the start by name.

Done when: the tests pass, neither action walks the document itself, and the live check is written
under "Held for the wave records commit".

## Held for the wave records commit

Applied on 2026-12-22 in the records commit `records-sweep-1`: the bullets are in `CHANGELOG.md` under `[Unreleased]`,
and the live check is VRF-031 in `.prawduct/operator-verification.md`. Do not apply it again.
