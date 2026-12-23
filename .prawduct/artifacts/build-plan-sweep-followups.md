---
artifact: build-plan
version: 2
scope: sweep-followups
branch: fix/sweep-followups
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/nonfunctional-requirements.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because they share the sweep's run and its tests; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — a sweep's rows are true, and its restore cannot be lost

Branch: `fix/sweep-followups` (off `develop` at 15857f3). One PR.
Critic mode: one `cumulative` review at the end; Chunk 03 is `cumulative-final`.

## Goals

- **Response taken:** proceed. The findings below come from a read-only review of the merged sweep
  (`.prawduct/artifacts/build-plan-sweep.md`) and from one failed CI run. No issue is filed for them:
  this section is their record. The coordinator uses best judgment under the owner's ruling of
  2026-12-22 (`.prawduct/owner-rulings.md`).
- **Product:** an agent reads the rows of a sweep and draws design conclusions from them with nobody
  checking. So each row is the definition's true result for that value and nothing else; the control
  ends as the sweep found it; and the reply says truthfully what happened. A row that looks right and
  is wrong is the worst outcome, worse than a refusal.
- **Out of scope:** new sweep features; the way every UI call waits (`RhinoApp.InvokeAndWait`).
- **Governing norms:** as the sweep plan records them. The sweep still departs from "a canvas change
  goes through `_context.Edit`", for the reasons in that plan's Inference 6.
- **Level:** High for the rules, which are host-free and tested. Medium for the Grasshopper side,
  which is compiled against 8.0.23304 and read in decompiled source, not run.

### Requirements

Each was checked against the code and the decompiled SDK before it was built.

1. **No row may show data that something between the control and the read object held back.**
   Confirmed: a Data Dam passes expiry on only in mode Always.
2. **An edit that records no undo step must stop the sweep too.** Confirmed for a slider drag already
   under way, the Remote Control Panel and Buttons.
3. **A lost restore must be noticed and done, and may never block later sweeps for good.** Confirmed in
   both RhinoCommon 8.0.23304 and the installed Rhino 8: `InvokeHelper.InvokeCallback` empties the
   queue, then runs what was in it in one `try`, so a callback that throws drops the ones behind it.
   How often another plugin's callback throws is not known.
4. **Time spent waiting for Rhino's UI thread is reported as time, not as a solve that never started.**
5. **A number is matched as the caller wrote it**, so `[1.0]` finds the value-list item "1.0".
6. **A sweep must not restart the solution watcher after the last Cordyceps component has gone.**
7. **A wait for a solve must never answer with an earlier solve.** Seen as one failure in thirty runs
   of `SolveWaitTests.Wait_GenerationAdvancedWhileStillSolving_IsNotDone_UntilThatSolveEnds`. Two
   windows, not one: the reader can read the record, then the flag, on either side of a solve's end;
   and `EndSolution` clears the flag before it publishes the record. Reading the record again after
   the flag would close only the first.

### Facts this plan rests on

Read on 2026-12-22 in decompiled source of the referenced package and the installed Rhino 8. None was run.

1. `ExpireSolution` on any object raises `SolutionExpired` on the top-level object. A slider's own
   change, the Remote Control Panel, a Button, a trigger's targets, a component that reschedules
   itself (Kangaroo's solvers, Smooth Numbers) and a changed Rhino object that a parameter references
   all go through it. The document's own handler runs first and solves inside it, on the UI thread, so
   by the next UI call the sweep's handler has run.
2. Ticking a panel's Stream Contents expires nothing and records no undo step.
   `GH_Document.ExpireSolution()`, behind a full recompute, raises no event either; it changes no input.
3. A disabled object's data is cleared when it expires, so it reads as empty, never as old.
   Make2D set to manual does the same.
4. A Data Recorder gives what it has recorded: with recording off, old data; with it on, every value so
   far. A disabled one gives nothing.
5. The hidden Data Signal component keeps its outputs unless its signal is a pass-through. That setting
   is in a library the plugin does not reference.
6. `RhinoApp.Idle` runs each handler in its own `try`, so it does not lose the others.
7. An object expires what follows it before it raises `SolutionExpired` itself, so the events of a chain
   arrive from its far end back to the object where it began. The last one names the cause.

### Inferences

Each inferred by the coordinator under the owner's 2026-12-22 ruling, unless marked as the delegate's.

1. (1) A sweep is refused when a Data Dam that is not set to Always lies between the control and an
   object in `read`; `heldBack` names it. (Delegate) So are a Data Signal, whatever its setting, and an
   enabled Data Recorder, recording or not. `allowSideEffects` does not lift this: it says repeating is
   harmless, and cannot make a row true. One that leads to nothing in `read` is no obstacle. Why
   refuse rather than note it per row: a note beside plausible numbers is easily missed, and the
   caller can read the object before the dam instead.
2. (2, delegate) The signal is `SolutionExpired`, on every object that feeds something in `read`, the
   control included, outside the sweep's own changes. On an object the control does not feed it stops
   the sweep as `canvas_changed`. A slider that feeds nothing in `read` does not stop it unless its
   change records an undo step. Nor does one behind a Data Dam that holds data back: it reaches nothing
   that is read until the dam lets it through, and the dam then raises the signal itself.
3. (1 and 2, delegate) On the control or an object it feeds, the same signal stops the sweep with a new
   reason, `recomputed`. Why: something computed on after the solve that was read (a trigger, a loop, a
   solver that converges over many solves), so a row can hold a passing state. It covers Kangaroo and
   Smooth Numbers, which the help only warned about. The row before the stop may be affected too, and
   the message says so. Cost: a definition with such an object cannot be swept to the end; a plugin's
   component that expires itself after every solve has the same effect. The message names the object
   where the recompute began (fact 7), and the help says to look for it there. What tells it from the
   sweep's own solve is not timing: the sweep's changes raise their events inside one marked call on the
   UI thread, and every other event counts. Timing decides only whether a recompute after the last row
   comes before the restore looks, about a tenth of a second later; the help says a later one is not seen.
   When it is noticed only then, it replaces `out_of_time`, is added to any other reason, and is said with
   a pending restore too, because the rows are what it makes doubtful. Not where a person's own act
   accounts for the signal, because each of these expires what follows it and the two cannot be told
   apart: a changed input, a canvas edit, the control removed or set by someone else.
4. (3, delegate) The restore is asked for again after 1 s, then at growing gaps up to 30 s, until it
   has run once. A new sweep first performs a restore that is still waiting, so a lost one cannot
   refuse it. Both keep the safety rule: the same document is open and the control holds the value
   the sweep set last.
5. (4, delegate) The time left is checked again inside the UI call that would set the control. A value
   needs at least 0.25 s, because a solve is scheduled 10 ms ahead and must then get its turn. Work that
   gets in between the two (another call's bake) is `out_of_time` as well: when no solve began and the UI
   thread is held at that moment, by a call's work or two missed heartbeats, that is the reason given.
6. (6, delegate) The watcher is asked for once, before anything is set. A restore after the last
   Cordyceps component has gone still schedules its solve, and reports it as `scheduled`.
7. (7, delegate) A document's running solve and last finished solve are one immutable record, swapped
   whole. Why not a re-read and retry: see requirement 7.
8. (1, delegate, mid-build) What gives nothing until it is enabled, triggered or clicked (a disabled
   object, a trigger that locks its targets, Make2D set to manual) is not refused. Why: it reads as
   empty, which is the definition's true result, and the help says so.
9. (2, delegate, mid-build) The help said a change to referenced Rhino geometry is not noticed. It
   expires the parameter that holds it, so now it is.
- **Stated in the help as not noticed:** a panel told to stream to a file during the sweep; a dam inside a
  cluster; what is reached without a wire; a changed input that feeds nothing in `read` and records no undo
  step; what recomputes only after the control is back.
- **The Cordyceps component** expires itself after every call. It is watched only when it feeds something in
  `read`; then what is read does change with each call, and the sweep stops naming it.
- **Tradeoff accepted:** Grasshopper raises the expiry signal for some changes that alter nothing (a
  slider moved and moved back). The sweep stops anyway.

## Verification

Every rule and the run are tested host-free. That Grasshopper raises the signal, and only then, is read,
not run: a component that expires itself after every solve for no reason would stop each sweep that
reads through it. The live checks are in the held section.

## Held for the wave records commit

The coordinator decided on 2026-12-22 that this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because parallel pull requests that append to them collide; it
applies the text below in one records commit after the wave.

**CHANGELOG, under Added.** This REPLACES the sweep bullet held in
`.prawduct/artifacts/build-plan-sweep.md`, which this branch makes inaccurate. Apply this one only:

- **`gh_document(action='sweep')`: try several values of one control in one call** - Sets a slider, toggle, value list, panel or Expression component to each of up to 50 `values`, solves, and returns one row per value with the solve's outcome and the outputs named in `read`. The control is then put back to what it held, however the sweep ended, and `restore.state` says so (`restored`, `pending`, `not_restored`, `not_needed`). `timeout` (1-300 s, default 30) covers the whole sweep; values there was no time for are listed in `notRun`. An aborted or over-budget solve or a change of tab stops the sweep, and `stopped` says why; a value someone else set on the control is kept. Any canvas edit stops it too (`canvas_changed`), and so does a change that leaves no undo step to something that feeds what is read, such as a slider being dragged or the Remote Control Panel. Something that goes on computing after its solve, such as a trigger or a running Kangaroo solver, stops it as `recomputed`, and `stopped.message` names the object. Rhino and other calls keep working between values. When a script, a cluster, a component that is not Grasshopper's own, or one that writes files or Rhino objects is wired downstream, the sweep is refused and names them, unless `allowSideEffects=true`. When a Data Dam not set to Always, a Data Signal or a Data Recorder lies between the control and what is read, the sweep is refused and `heldBack` names it, because a row could show another value's result. The checks follow wires only; the action's help lists what they cannot see. A sweep records no undo step (#97)

**CHANGELOG, under Fixed:**

- **A call that waits for a solve no longer reports an earlier one** - When one solve was followed at once by another, and that one ended just as Cordyceps looked, `recompute`, `solver` or `revert` could answer with the outcome of the first, such as `completed` when the second was aborted

**Operator verification.** Added beside the sweep's own entry, whose steps all still hold. Do step 1 here
before anything else in either entry:

## VRF-NNN — sweep-followups Chunks 01-03 — a sweep's rows are true, and its restore cannot be lost

**Status:** pending
**Added:** 2026-12-22 (sweep-followups)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. Use a saved canvas with a
slider `W` (0 to 10, at 3) and a slider `B` (0 to 10, at 10) feeding a Multiplication `M`, and a
Python script `S` that can be wired to `W` and sleeps for a time you can edit. Run it with the steps
of the sweep's own entry.

**Why this needs a human:** the rules are tested against a fake Grasshopper. That the real one says
when an object expires, for these edits and not for the sweep's own, was read in decompiled source.

**Verify:**

1. **No false stop (do this first):** sweep `W` over five values reading `M`, then with a script, a cluster and a
   plugin's component in between (`allowSideEffects=true`). None stops with `canvas_changed` or
   `recomputed`. A component that expires itself after every solve would make the sweep useless for
   definitions that hold it; if one stops, note the object that `stopped.message` names.
2. **Data Dam:** put a Data Dam set to Never between `W` and `M`. The sweep reading `M` is refused and
   `heldBack` names the dam; so it is at 1 second, and with `allowSideEffects=true`. Set to Always, it
   runs. Reading an object before the dam runs too. Repeat with a Data Recorder, on and off.
3. **Edits without an undo step:** with `S` on `W` sleeping 1 s and `allowSideEffects=true`, sweep ten
   values reading `M`. During it, in turn: keep dragging `B`, having begun before the call; change `B`
   in the Remote Control Panel; press a Button wired into `M`; move a Rhino object that feeds what is
   read. Each stops with `canvas_changed`, `stopped.message` names the object that was changed and not one
   it feeds, and `W` is back at 3. A slider behind a Data Dam set to Never, feeding `M` beside `W`, can be
   dragged without stopping the sweep only if the drag began before it (a drag records an undo step).
4. **Something that goes on computing:** read a Panel after a Kangaroo solver that `W` feeds, and then `M`
   with a Trigger on it at 500 ms, over enough values to last several seconds. Each stops with
   `recomputed`, and the message names the solver (not the Panel) and `M`. Sweep the first with one value
   only: it still says `recomputed`.
5. **Waiting for Rhino:** start a long bake or capture from another client, and at once a sweep with
   `timeout=2`: `stopped.reason` is `out_of_time`, not `not_started`. The same when the bake is sent just
   after the sweep.
6. **Spelling:** a value list with items "1.0" and "2.0", `values='[1.0, 2.0]'`: both run.
7. **A lost restore:** `S` sleeping 10 s, `timeout=3`. While it solves, have a script on another thread
   call `RhinoApp.InvokeOnUiThread` with a function that throws, before the reply arrives. The reply is
   `pending`; within half a minute of the solve's end `W` is at 3 and the log has the named line. Repeat
   and sweep again as soon as `solving` is false: it is let in, and `original` is 3.
8. **Removing the bridge:** delete the Cordyceps component during a sweep. `W` goes back to 3 and `M`
   shows 30. Undo the deletion: calls work again.

## Status

- [ ] Chunk 01: a wait never answers with an earlier solve
- [ ] Chunk 02: a sweep refuses or stops rather than give an untrue row
- [ ] Chunk 03: a restore cannot be lost

### Chunk 01: a wait never answers with an earlier solve

Requirement 7.

- `src/Cordyceps/Core/SolverState.cs`: one record per document. Tests in `src/Cordyceps.Tests/SolverStateTests.cs`.

Done when: a test that puts a solve's end at each point where a reading touches the shared state, and a
reading at each point where a solve's end does, fails on the old code and passes on the new.

### Chunk 02: a sweep refuses or stops rather than give an untrue row

**Foreign API:** Grasshopper SDK

Requirements 1, 2, 4 and 5.

0. verify-api: done, see "Facts this plan rests on".

- new `src/Cordyceps/Core/SweepWatch.cs`: what holds data back, what lies between the control and the
  reads, and what recomputed without the sweep asking. Tests in new `src/Cordyceps.Tests/SweepWatchTests.cs`.
- `src/Cordyceps/Core/SweepPlan.cs`, `src/Cordyceps/Tools/Unified/GhDocumentTool.Sweep.cs`.

Done when: each rule has a test, and the sweep's own changes are shown not to trip the signal.

### Chunk 03: a restore cannot be lost

Type: cumulative-final
**Foreign API:** RhinoCommon

Requirements 3 and 6.

0. verify-api: done, see requirement 3 and fact 6.

- `src/Cordyceps/Core/SweepPlan.cs`: the retry, and the gate that performs a waiting restore.
- `src/Cordyceps/Core/SolveCoordinator.cs`, `src/Cordyceps/Core/SolutionWatcher.cs`: scheduling without
  starting the watcher.
- Docs: help metadata, `src/Cordyceps/Knowledge/GettingStartedGuide.md`,
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`, `docs/architecture.md`.

Done when: a test loses the queued restore and sees it done by the retry, and another by the next sweep;
the guard tests pass; the changelog text and live checks are in "Held for the wave records commit"; and
the cumulative review passes.
