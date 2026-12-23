---
artifact: build-plan
version: 2
scope: sweep
branch: feature/sweep
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/nonfunctional-requirements.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because the action is glue over the plan the first chunk builds; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — step a control through values and read the results in one call

Branch: `feature/sweep` (off `develop` at 0ace621). One PR.
Critic mode: one `cumulative` review at the end; Chunk 02 is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing #97 and the owner's ruling of 2026-12-22 that the coordinator
  uses best judgment (`.prawduct/owner-rulings.md`).
- **Product:** an agent exploring a design names a control, a list of values and what to read, and
  gets one row per value from one call. The control is put back however the call ends, and the reply
  says whether it was. Rhino and other calls keep working between steps.
- **Out of scope:** a batch of edits (#96); cancelling a running solve, which Cordyceps does not do
  (the solve-policy plan); sweeping two controls together; generating values from a range.
- **Governing norms:** few tools, many actions: conforms (an action, four new optional arguments).
  Validate every input before the first change: conforms. **Departs** from "a canvas change goes
  through `_context.Edit`"; see Inference 6.
- **Level:** High for the plan, the order of steps, the budget and the replies, which are host-free
  and tested. Medium for the Grasshopper side, which is compiled and read, not run.

### Facts this plan rests on

Read on 2026-12-22 in decompiled source of the referenced package (Grasshopper 8.0.23304) and the
installed Rhino 8. None was run.

1. Setting a slider, toggle, panel, value list or Expression formula through `GhControl` starts no
   solve, pushes no undo record and does not mark the document modified.
2. Switching the canvas to another tab disables the document being left, so a solve scheduled on it
   raises its events and computes nothing. Coming back enables it and solves whatever is expired.
   So a control can be put back in a tab that is not focused, and its results follow when the tab
   is focused again.
3. A tab switch also stops the Cordyceps server in the tab being left, and with the last bridge gone
   the solution watcher forgets every document. A wait then ends as "document closed" although the
   document is open. The sweep must look at the document itself before it says why it stopped.
4. A solve that is still running holds the UI thread, so anything that waits for that thread waits
   for the solve. `RhinoApp.InvokeOnUiThread` queues work without waiting.
5. `GH_AssemblyInfo.IsCoreLibrary` says whether a component comes from one of Grasshopper's own
   libraries. It is true of the script components' library. `GH_Document.FindAllDownstreamObjects`
   follows wires, and nothing else.
6. In the installed Rhino's own libraries, these act on the world when they solve: Data Output
   (writes a file), Content Cache (adds to, changes or deletes from the Rhino document), Export
   Model Block Definition and Export Hatch Pattern (write a file when their Export input is true),
   and a Panel with Stream Contents on (writes a file). A Data Recorder that is recording keeps
   every step's data, which putting the control back does not remove. Found by searching each
   library's source for file, network, process and Rhino-document writes, then reading each hit.
   Other hits run only on a bake, a menu or a click.

### Inferences

Each inferred by the coordinator under the owner's 2026-12-22 ruling, unless marked as the delegate's.

1. The action is `gh_document(action='sweep')`. Why: it is `recompute` with a control, and its
   timeout and solve states are the same.
2. At most 50 values, and one total `timeout` in the existing 1-300 second range. Why: a bound a
   caller already knows.
3. The document lock is taken per step. Why: the issue asks for it, and the liveness probe and other
   calls must keep answering.
4. The control is put back on every exit path and the reply says whether it was.
5. **For the owner to see. What needs `allowSideEffects=true`:** (rule chosen by the delegate) the
   sweep is refused, naming the objects, when the control or anything wired downstream of it is
   (a) a script component, which can do anything; (b) a cluster, whose contents are not looked at;
   (c) from a library that is not Grasshopper's own, or not known; (d) one of the four components in
   fact 6; (e) a Panel streaming to a file; (f) a recording Data Recorder. A disabled object is left
   out, since it does not solve. Why: only (d) to (f) can be recognised as acting on the world.
   Guessing which scripts or plugins write would miss some silently, so all of them are named and
   the caller decides. The cost is one more call on definitions that use plugins or scripts.
   **Not detected**, and said so in the help: anything reached without a wire (a plugin that
   listens, a script that reads another object); a Grasshopper component added by a later Rhino
   that writes; objects elsewhere that were already waiting to recompute; Grasshopper's own
   components that only read files or fetch images, or that keep state between solves (Kangaroo).
   A control that feeds the Cordyceps component itself is refused outright: stepping it would
   restart the server answering the call.
6. (Delegate) **No undo step.** A call that changes nothing records none, and a completed sweep has
   changed nothing. An edit is one UI call, so one edit for the sweep would hold Rhino and the
   document lock through every solve, and one per value would leave up to 51 useless steps, each
   clearing the human's redo list. So the sweep sets the control directly rather than through
   `_context.Edit`, and puts it back itself after a throw. **For the owner to see:** this is a third
   exception to the edit rule in `CLAUDE.md`. What is lost: a control that could not be put back has
   no undo step (the reply gives the original value to set); undoing a change someone made to the
   control during the sweep brings back the value being tried; a file saved during the sweep holds
   that value. The document is not marked modified, so closing Rhino mid-sweep leaves the saved file
   as it was. A person's Undo after a sweep undoes their own last action, as if there had been none.
7. (Delegate) `read` is required and takes the form of `gh_inspect(action='tree')`'s `ids`, at most 10
   entries. Each row reports them as `gh_inspect(action='outputs')` does, plus `tree`'s `message`,
   `solved` and `note` when the object has an error or did not compute. Why: no new format, and an
   empty result needs its reason beside it.
8. (Delegate) A step starts only when twice the longest step so far still fits in the budget: once
   for the step and once for the solve that puts the control back. The first step always starts. Why:
   starting a step that cannot finish leaves a solve nobody waits for.
9. (Delegate, tightened at integration) The restore is queued on the UI thread rather than waited for
   without limit. If the thread is still held by an over-budget solve, the reply says `pending`: the
   control goes back when that solve ends. Why: waiting would break the timeout, and giving up would
   break Inference 4. It is safe to run late because it decides when it runs: it puts the value back
   only if this same document is open, holds this same control, and the control still holds the value
   the sweep set last. In a value list whose items were edited meanwhile, the original item is found
   again by name and value; if it is gone, the reply says so and asks for the human. If it is reached in the middle of a solve (a dialog keeps Rhino answering), it
   looks again each time Rhino is idle until the solve has ended or the document is closed. If the solve never ends the reply has already said `pending`, further
   sweeps are refused with that reason, and the log gets the line that the reply names only once it is done.
10. (Delegate) If a person or another call changes the control during the sweep, the sweep stops and
    keeps their value, and the reply says so and what it is. Why: its later rows would be labelled
    with the wrong value, and putting ours back would undo their edit. (Integration) Any other canvas
    edit stops it too, as `canvas_changed`, and the control is put back. An edit is noticed by the
    newest record in Grasshopper's undo list, which Cordyceps edits and a person's edits both add to.
    Why: rows from either side of an edit would be compared as if they differed only in the value,
    and an edit can wire in something the side-effect check never saw. The cost is that moving an
    object also stops it. Not noticed: a change to Rhino geometry the definition references.
11. (Delegate) If the focus moves or the document closes, the sweep stops. The control is put back
    whenever the document is still open, focused or not. Why: it is the document the sweep changed,
    which is the one the pin protects.
12. (Delegate) After an aborted solve the original value is solved too. Why: without it the canvas
    stays half computed. The original value is what the document held before, so it is the least
    surprising solve to run.
13. (Delegate) One sweep at a time in a Rhino process, counted until its control is back. Why: a
    second sweep would take the first one's value for the original.
14. (Delegate) A wired panel and a disabled control are refused. Why: setting either changes no
    result, so every row would be the same.
15. (Delegate) A sweep is refused inside a cluster editor, as `snapshot` and `revert` are. Why: leaving
    the editor mid-sweep closes the edited document and hands its state to the cluster, so the
    control could not be put back.
16. (Integration) A sweep is refused while either solver switch is off, before the control is set.
    Why: setting it clears every result downstream, and no solve would bring them back.
- **Tradeoff accepted:** the timeout bounds the waits for solves. A step's short UI call can still wait
  behind something else on Rhino's UI thread, as every other call does.

## Verification

The step order, budget, stop reasons, restore and reply run host-free against a fake Grasshopper,
including a throw at each stage and a UI thread that never answers. The side-effect rule is
tested on facts; that Grasshopper supplies those facts is not. The live checks are held in "Held for
the wave records commit".

## Held for the wave records commit

The coordinator decided on 2026-12-22 that this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because parallel pull requests that append to them collide; it
applies the text below in one records commit after the wave.

**CHANGELOG, under Added.** Superseded: apply the sweep bullet held in
`.prawduct/artifacts/build-plan-sweep-followups.md` instead of this one.

- **`gh_document(action='sweep')`: try several values of one control in one call** - Sets a slider, toggle, value list, panel or Expression component to each of up to 50 `values`, solves, and returns one row per value with the solve's outcome and the outputs named in `read`. The control is then put back to what it held, however the sweep ended, and `restore.state` says so (`restored`, `pending`, `not_restored`, `not_needed`). `timeout` (1-300 s, default 30) covers the whole sweep; values there was no time for are listed in `notRun`. An aborted or over-budget solve, a change of tab or any canvas edit made meanwhile stops the sweep, and `stopped` says why; a value someone else set on the control is kept. Rhino and other calls keep working between values. When a script, a cluster, a component that is not Grasshopper's own, or one that writes files or Rhino objects is wired downstream, the sweep is refused and names them, unless `allowSideEffects=true`. The check follows wires only; the action's help lists what it cannot see. A sweep records no undo step (#97)

**Operator verification:**

## VRF-NNN — sweep Chunks 01-02 — a sweep reads each value and puts the control back (#97)

**Status:** pending
**Added:** 2026-12-22 (sweep)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. Use a saved canvas with a
slider `W` (0 to 10, one decimal, at 3) feeding a Multiplication `M` (by 10), and a Python script `S`
that can be wired to `W` and sleeps for a time you can edit.

**Why this needs a human:** the tests run the sweep against a fake Grasshopper. Setting a live
control, solving it, reading it, putting it back from Rhino's message queue, and recognising scripts,
clusters and plugins are compiled but have never run.

**Verify:**

1. **Rows and restore:** `sweep control='W' values='[1, 2.26, 5]' read='["M"]'` returns three rows
   reading 10, 23 and 50. The second has `value: "2.3"`, `requested` and `note`.
   `restore.state` is `restored`, `W` shows 3, `M` shows 30, and Grasshopper's undo list has no new step.
2. **Other controls:** sweep a toggle, a value list by item name, an unwired panel, and an Expression
   formula. Each is put back; a check list with two items ticked has both ticked again.
3. **Named side effects:** wire `S` to `W`. The sweep is refused and `sideEffects` lists `S`; `W` did not
   move. Repeat with a cluster, a plugin's component, Data Output, a panel with Stream Contents on and
   a recording Data Recorder. Each is named. `M` alone is not. Disabling `S` clears it.
4. **Rhino stays usable:** with `S` sleeping 1 s, sweep ten values with `allowSideEffects=true
   timeout=60`. Rhino can be orbited between solves, and `gh_inspect(action='connection')` answers.
5. **Out of time:** the same with `timeout=5`: `stopped.reason` is `out_of_time`, `notRun` lists the
   rest, `W` is back at 3.
6. **Over budget:** `S` sleeping 10 s, `timeout=3`: the reply has `over_budget` and
   `restore.state: "pending"`. When the solve ends, `W` goes back to 3 by itself. A second sweep
   sent before that is refused, and `gh_inspect(action='log')` then has the line that
   `restore.note` names.
   Repeat, and set `W` to 7 by hand the moment the solve ends or send `gh_canvas(action='set')`
   during it: 7 stays.
7. **Escape:** press Escape during a step: `stopped.reason` is `aborted` and `W` is back.
8. **Moving `W` by hand** during a sweep: `control_changed`, `restore.holds` is your value, and it
   stays. Then sweep again and connect a wire elsewhere, by hand and by `gh_wire`: `canvas_changed`,
   and `W` is back at 3. A sweep nobody disturbs never reports `canvas_changed`.
9. **Change tab** during a sweep. Record whether the reply arrives. Return to the tab: `W` is at 3 and
   `M` shows 30.
10. **Close the document** during a sweep: no error dialog in Rhino. With `S` showing a message box
    and `timeout=3`: the reply is `pending`, no "expired during a solution" dialog appears, and `W` is
    back at 3 after the box is closed and the solve ends.
11. **Refusals:** a slider wired to the Cordyceps component's inputs is not found or is refused, a
    sweep inside a cluster editor is refused, and a disabled slider is refused. With the solver
    off (`gh_document(action='solver', enabled=false)`), the sweep is refused and `M` keeps its value.

## Status

- [ ] Chunk 01: the sweep plan and its run, host-free
- [ ] Chunk 02: the action

### Chunk 01: the sweep plan and its run, host-free

- new `src/Cordyceps/Core/SweepPlan.cs`: read the values, plan each step with `ControlChange`, the
  side-effect rule, the budget, the run (set, wait, read, restore) over a small host interface, and
  the reply. Tests in new `src/Cordyceps.Tests/SweepPlanTests.cs`.
- `src/Cordyceps/Core/DataTrees/TreeRequest.cs`: the parser of `ids` takes the argument's name, so
  `read` is parsed by the same code.
- `src/Cordyceps/Core/SolvePolicy.cs`: `sweep` waits for its solves, so it reads `timeout`.

Done when: a test restores the control on each exit path (completed, aborted, over budget, out of
time, focus moved, document closed, control changed, a throw at each stage), and the reply is pinned.

### Chunk 02: the action

Type: cumulative-final
**Foreign API:** Grasshopper SDK

Closes #97.

0. verify-api: done, see "Facts this plan rests on".

- new `src/Cordyceps/Tools/Unified/GhDocumentTool.Sweep.cs`: the Grasshopper side of the run.
- `src/Cordyceps/Tools/Unified/GhDocumentTool.cs`: metadata, parameters, dispatch.
- `src/Cordyceps/Core/GrasshopperContext.cs`: whether a document is still open.
- `src/Cordyceps/Core/DataTrees/DataTreeReader.cs`: the owner's state and message, moved from
  `src/Cordyceps/Tools/Unified/GhInspectTool.Tree.cs` so both use one copy.
- Docs: help metadata, one line of the server instructions, `src/Cordyceps/Knowledge/GettingStartedGuide.md`,
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`, `README.md`, `docs/architecture.md`,
  `.prawduct/artifacts/api-contract.md`.

Done when: the plugin builds without new warnings, the guard tests pass, the live checks are written
in "Held for the wave records commit", and the cumulative review passes.
