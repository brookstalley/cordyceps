---
schema: 1
type: feature
scope: sweep
date: 2026-12-22
title: an agent can step a control through values and read the results in one call
closes: [brookstalley/cordyceps#97]
---
**Why:** exploring a design took three calls per value (set, recompute, read), and an agent that
stopped halfway left the canvas on whatever value it had reached (#97).

`gh_document(action='sweep')` sets a control to each of up to 50 values, solves, reads the named
outputs, and puts the control back.

### Chunk 01: the sweep plan and its run, host-free
`Core/SweepPlan.cs` holds the argument rules, the side-effect rule, the budget, the order of a step,
the restore and the reply. It runs over a small host interface, so the promise that the control goes
back is tested for each way a sweep can end, including a throw at each stage and a UI thread that does
not answer. Values are planned and applied by `ControlChange`, the code behind `set`.

### Chunk 02: the action
`GhDocumentTool.Sweep.cs` supplies the live document. `tree`'s reading of an object's state and
messages moved to `DataTreeReader`, so both report them alike.

**Decisions** (none changes existing behaviour; the numbers are the plan's Inferences):
- (1, 2, 3) The action is `gh_document(action='sweep')`, takes at most 50 values and one total
  `timeout`, and takes the document lock per step.
- (5) Scripts, clusters and components that are not Grasshopper's own are all named as possible side
  effects, because which of them write cannot be known. `allowSideEffects=true` goes ahead. Only wires
  are followed, and the help says what is not detected.
- (6) The control is set outside `_context.Edit`, a third exception to that rule, and no undo step is
  recorded: a finished sweep has changed nothing, and an edit per value would bury the human's own steps.
- (9) The restore is queued on the UI thread. Behind an over-budget solve it is reported as `pending`
  and happens when that solve ends, if the same document is open and the control still holds the
  sweep's last value.
- (10) A value set by someone else during a sweep is kept. Any other canvas edit stops the sweep too.
- A sweep is refused while a solver switch is off: setting the control would clear the results
  downstream, and no solve would bring them back.
- (12) After an aborted solve the original value is solved again.

**Verification:** the run and the rules by unit test. The Grasshopper side is compiled and read in the
decompiled SDK, not run; the live checks are in the build plan's held records.

## Consumer note
Additive. New action and four new optional arguments on `gh_document`: `control`,
`values`, `read`, `allowSideEffects`.
