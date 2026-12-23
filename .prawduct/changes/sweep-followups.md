---
schema: 1
type: fix
scope: sweep-followups
date: 2026-12-22
title: a sweep's rows are true or refused, its restore cannot be lost, and a wait never answers with an earlier solve
---
**Why:** a review of the merged sweep found rows that could look right and be wrong, and a way for the
control to stay on a trial value with every later sweep refused. A failed CI run exposed a wait that
could report the wrong solve. An agent acts on both with nobody checking.

### Chunk 01: a wait never answers with an earlier solve
This is a product fix, not a test fix; the test that failed in CI is unchanged and was right. A
document's running solve and its last finished one were two entries in `Core/SolverState.cs`, written and
read one after the other. A solve ending between a waiter's two reads, or a read between the two writes,
showed the previous solve's record beside "not solving". When one solve had started another, the waiter
then reported the first one's outcome. They are now one value, swapped whole. Every
caller that waits for a solve benefits: `recompute`, `solver`, `revert` and `sweep`. Two tests step in at
every access to the shared state; both failed on the old code. For them, `SolverState` takes an optional
comparer of document ids, which the host leaves out.

### Chunk 02: a sweep refuses or stops rather than give an untrue row
New `Core/SweepWatch.cs`. A Data Dam not set to Always, a Data Signal or an enabled Data Recorder between
the control and what is read is refused. The sweep listens to Grasshopper's `SolutionExpired` on the
control and everything that feeds what is read, outside its own changes, which shows edits that leave no
undo step and results that go on changing. The stop names the object where the recompute began. One noticed
only after the last row is said even when the time is up or the restore is still waiting, unless a person's
own edit accounts for it. What lies behind a holding dam is not listened to. The budget is checked again
once a step has its turn on the UI thread, and a solve that other work kept from beginning is `out_of_time`.
A number in `values` keeps the caller's spelling.

### Chunk 03: a restore cannot be lost
Rhino runs queued callbacks as one batch and drops the rest when one throws. The restore is queued again
until it has run, and the next sweep tries it first, under the same safety rule. The sweep no longer
starts the solution watcher after it has begun, so removing the last Cordyceps component mid-sweep leaves
no handlers behind.

**Decisions** (inferred by the coordinator or the delegate under the owner's 2026-12-22 ruling; the
numbers are the plan's Inferences):
- (1) What holds old data back is refused, not noted beside the row, and `allowSideEffects` does not lift it.
- (2) A changed input stops the sweep only when it feeds what is read, or records an undo step.
- (3) Something that recomputes after its solve stops the sweep, so a definition read through a running
  Kangaroo solver or a trigger can no longer be swept to the end. Its rows were passing states.
- (4) The restore is tried after 1 s, then at growing gaps up to 30 s.

**Verification:** the rules and the run by unit test. The Grasshopper and RhinoCommon behaviour was read
in decompiled source, not run; the live checks are in the build plan's held records.

## Consumer note
Not breaking: `sweep` has not been released. For readers of its reply:
- `stopped.reason` has a new value, `recomputed`: do not rely on the rows. `stopped.message` names the
  object. The message carries the same warning beside another reason, except where a person's own edit
  accounts for it (`canvas_changed`, `control_changed`, `control_removed`). It can come with every value
  run, and `success` is then false.
- `stopped.reason: "canvas_changed"` now also covers changes that leave no undo step.
- A refusal can carry `heldBack: [{id, name, why}]`: read an object before those named.
- `requested`, and `value` for a panel or value list, show a number as it was sent (`1.0`, not `1`).
- The reply shapes of `recompute`, `solver` and `revert` are unchanged.
