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
  one shared reader listed under Inferences 3 to 5. Each goes in the change fragment.
- **Facts this plan rests on** (decompiled from the referenced Grasshopper 8.0.23304 package):
  1. `GH_Structure.AllData(true)` walks branches in path order, items in list order, and leaves out
     nulls. `VolatileDataCount` counts nulls. So `outputs`' `count` can exceed what it can preview.
  2. `Recipients` is appended to as wires are made. When a file is opened it is rebuilt by walking
     the receiving parameters in document order.
- **Inferences** (inferred by the coordinator under the owner's 2026-12-22 ruling: 1 and 2;
  by the delegate, for the coordinator to confirm: 3 to 7):
  1. `geometry` and `reports` move to the shared value reader too, because the issue asks for one
     reader of tree data to remain.
  2. The response shapes of `status` and `trace` do not change except for the duplicate.
  3. The row `trace` keeps for a repeated object is the first one the old walk printed, so a reply
     is the old reply with later repeats removed. `depth` is therefore along that first path, not
     always the shortest. Keeping the walk order leaves every other reply alone. A start object
     that a wiring loop reaches again is still listed, once, because that row is what shows the loop.
  4. Downstream siblings on one output come in document order, not the order they were wired.
     The snapshot records a wire once, on the receiving input, and a second list of recipients
     could disagree with it. Fact 2: reopening the file gave document order already.
  5. A wire whose other end cannot be placed on the canvas is not in the snapshot. `trace` then
     carries `unread`, the field and wording `outline` uses, only when there is such a wire,
     because the snapshot's rule is that every view that prints wiring says so.
  6. A parameter with a wire into it has an input, even when it draws no input grip. Older wiring
     calls could feed a slider, `trace` showed that wire, and the snapshot dropped it. `outline`
     will now show it too.
  7. `disconnected`, and the document walk in `reports`, stay as they are. `disconnected` already
     uses the shared health rule and would need two more snapshot fields (the .NET type name and
     each port's type name). `reports` needs the live parameter to read its text, and it does not
     filter infrastructure.
- **Tradeoff accepted:** `status` and `trace` now read the whole canvas in full detail, as `outline`
  does, so an object that throws while being read fails the call with an error naming it. Before,
  `trace` read only the objects on its path. Revisit if a real plugin component does this.
- **Out of scope:** `list`, `group_list` and `gh_wire list` (#99 stays open for them); `bake` in
  `src/Cordyceps/Tools/Unified/GhCanvasTool.cs`, which also reads tree data but is another
  track's file; new fields or formats.
- **Decisions made mid-build:**
  - A start object the snapshot does not hold is an error, not an empty trace. Only an object with
    no attributes, or one from another document, can be in that state. Settled by the Product goal
    of canvas-read: a result never says less than is true.
- **Level:** High for the rules. The host side is verified by reading only until the live check runs.

## Status

- [ ] Chunk 01: one reader of port values
- [ ] Chunk 02: status and trace on the snapshot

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
- new `src/Cordyceps/Core/Canvas/StatusView.cs` and new `src/Cordyceps/Core/Canvas/TraceView.cs`:
  host-free projections holding the reply shapes and the walk.
- `src/Cordyceps/Tools/Unified/GhInspectTool.cs`: both actions become a read plus a projection.
- Docs: the `trace` tip in `ActionInfo`, and the reader paragraphs in `docs/architecture.md` and
  `.prawduct/artifacts/data-model.md`.
- Tests: exact reply JSON, the category filter, a diamond, a loop, the depth limit, infrastructure,
  port order, `unread`.

Done when: the tests pass, and neither action walks the document itself.
