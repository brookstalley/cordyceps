---
schema: 1
type: feature
scope: batch
date: 2026-12-22
title: an agent can make a list of edits in one call, checked together and undone together
closes: [brookstalley/cordyceps#96, brookstalley/cordyceps#174]
---
**Why:** building a small definition took one call per object, value and wire. A mistake halfway left a
partial canvas, and a human beside the agent had one undo step per call to press through (#96).

`gh_canvas(action='batch', steps='[…]')` takes up to 200 `add`, `set`, `connect`, `move` and
`group_create` steps. Every step is checked before the canvas changes. Either all are done, as one
undo step, or none is and the reply names the faults found, by step, and the steps it could not judge.

### Chunk 01: an edit forgets the ports of an object that is gone
An edit that recorded a port and then removed its object, or rolled back adding it, would still have
expired the port (#174). No action combines the two, so no user met it. The edit journal now keeps each
waiting object with its owner and drops both together. The comment on wire
changes says what expires the input: Grasshopper does.

### Chunk 02: the batch request, its names and its replies, host-free
`Core/Batch/` reads the steps, holds the limits and the `OBJECT.PORT` rule, adds the objects a batch will
create to what `ObjectResolver` sees, decides whether the batch may be applied, and writes the replies. The resolver learned a third way to name an
object, a ref, and refuses a name that is a ref and a nickname at once.

### Chunk 03: the action
`GhCanvasTool.Batch.cs` builds each new object off the canvas, as `add` does, and checks later steps
against it. Each step is checked and applied by the code of its single action. What that needed was moved,
not copied: adding, moving and grouping within `GhCanvasTool`; judging and making a wire from
`GhWireTool` to `Core/WirePlanner.cs`; waiting for a solve from `GhDocumentTool` to `SolveCoordinator`.

**Decisions** (the numbers are the plan's Inferences):
- **(3) For the owner to see: refs live for one call.** The issue asked for refs kept per document. A ref
  that outlives its call goes stale when a person edits the canvas, and `results` gives every new object's
  real id. The help says so.
- (2) No scripts, whose outcome is known only after a solve, and no deletes.
- (4) There is no `atomic:false`, and an argument a step does not have is refused.
- (5) A step has the single action's name and arguments, so grouping is `group_create`. `connect` takes
  `from` and `to`.
- (6) Three things can show only while a batch is applied: Grasshopper refusing an object, an object
  changing its ports as it is added, and a plugin throwing. They roll the whole batch back.
- (7) `OBJECT.PORT` splits at the last dot, and is refused when it can be read two ways.
- (9) A step that uses an object a refused step would have created is listed in `notChecked`.
- (10) 200 steps, 200,000 characters, 200 ids per group. A bound on port counts does not arise, because no
  step sets one.
- (11) The call does not wait for the solve unless `timeout` is passed, and `success` speaks for the
  edits alone.

**Verification:** the journal, the request, the names and addresses, and the replies by unit test. The
Grasshopper side, including the pieces moved out of the single actions, is compiled and read in the
decompiled SDK, not run; the live checks are in the build plan's held records.

## Consumer note
Additive. New action `batch` and two new optional arguments on `gh_canvas`: `steps` and `timeout`. In a
batch's refusal a candidate can have `id: null` with `step` and `ref`, when it is an object the batch
itself creates; no other reply has this. No existing action's reply changes.
