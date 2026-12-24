---
artifact: build-plan
version: 2
scope: bounded-ui-wait
branch: fix/bounded-ui-wait
base: develop
working-branches: []
last_validated: 2026-12-24
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/nonfunctional-requirements.md, .prawduct/artifacts/observability-strategy.md, .prawduct/artifacts/api-notes-rhinocommon.md]
partition: serial — one delegate builds chunk 01 in an isolated worktree (a single change at the one place every call crosses to the UI thread; splitting it would put two writers in one file), and chunk 02 is the coordinator's because it needs the one Rhino on this machine
---

# Build Plan — a call waits for Rhino only so long: a lost callback costs one call, and a read behind a long solve says so

Branch: fix/bounded-ui-wait (off develop at 1ff6cfc). One PR. Critic mode: one `cumulative` review at the
end (Chunk 02 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #185 and #216. The owner said go on #185 on 2026-12-24
  (`.prawduct/owner-rulings.md`) and left #216 to the coordinator. The owner goal it serves: the bounded
  waits norm ratified on 2026-12-23, which this code does not yet meet at the one place every call passes.
- **Product:** today a tool call hands its work to Rhino's UI thread and waits without limit, holding
  the document lock. If Rhino never runs the work (#185: read from decompiled RhinoCommon, never
  reproduced), that call hangs for ever and every later call fails after the lock's 120 s. And a read
  that arrives in the first seconds of a long solve waits the whole solve out (#216, seen live).
- **What must hold:**
  - A call waits a bounded time for Rhino to *start* its work. When the bound passes, the call fails with
    a reply that says which it was (a solve has been running for so long; Rhino appears to be showing a
    dialog; Rhino did not run the request), the lock is released, the in-flight count used by the
    liveness inference is put right, and the work will not run later.
  - Work that has started is never abandoned: once the UI thread is running it, the call waits for it.
    So a call either did its work and says so, or did nothing and says so. Never "timed out, and then it
    happened anyway".
  - Nothing here may bring back #214: no request thread may block in a host call that waits on the UI
    thread without a bound. On macOS `RhinoApp.InvokeOnUiThread` itself waits
    (`.prawduct/artifacts/api-notes-rhinocommon.md`).
  - The liveness probe keeps answering from cached state and never marshals.
- **Inferences** (the coordinator's, put to the owner at the boundary). Confirmed by the owner on 2026-12-24 (`.prawduct/owner-rulings.md`, "decisions confirmed").
  1. *One bound for every call, 30 seconds, unless the delegate finds a reason for another number.* It
     must be well over the 5 s after which the heartbeat counts as stale and under the 60 s many MCP
     clients give a tool call. A call that used to wait out a two-minute solve and succeed is now refused
     as busy after the bound: a Breaking entry. `recompute` and `sweep` already refuse at once during a
     solve and keep doing so; an explicit `timeout` argument on an action keeps its meaning.
  2. *#216 needs no rule of its own.* A read early in a long solve waits up to the bound and then answers
     busy, with the same reply the readers give today once the heartbeat is stale.
  3. *The mechanism is the delegate's to choose after reading the host,* and the coordinator's sketch is
     a hypothesis, not an instruction: post the work from a thread that is allowed to block, wait on a
     completion signal of our own with the bound, and decide "started or cancelled" with one atomic
     exchange so a late callback finds itself cancelled and does nothing. That would also stop using
     `RhinoApp.InvokeAndWait`, whose done flag is static and shared with every other plugin.
- **Decided mid-build** (the coordinator's and the delegate's, put to the owner at the boundary). Confirmed by the owner on 2026-12-24 (`.prawduct/owner-rulings.md`, "decisions confirmed"). The owner did not veto the norm amendment below: "yes to all".
  - [DECISION: the ratified bounded-waits norm in `nonfunctional-requirements.md` § Direction is amended: a call waits at most 30 s, the wait for another call's document work included, for Rhino to start its work, where it said a call waiting for another call's work fails after 120 s | the norm's why is that one stuck operation wedged every later request; the old sentence bounded only the wait for the lock, and the wait for the UI thread itself, where #185 wedges, had no bound, so the amendment extends the norm to the place its why was unmet. 30 s is over the 5 s at which the heartbeat is stale, so a refusal can name its cause, and under the 60 s many MCP clients allow a tool call, so the agent hears the refusal and not its client's timeout. One budget, because two would add up past that | user can veto/override]
  - The refusal carries no `code`. `api-contract.md` says codes for a busy host are undecided; the status block beside the error (`solving`, `solving_since`, `status`) is what a client branches on.
  - A tool that did its work and then needs a second trip to the UI thread does not answer "nothing was done" when that trip is refused. `recompute`, `solver`, `revert` and a batch with `timeout` answer `success: true` with the solve's state and `solve.unread` in place of the counts; a sweep stops as busy and keeps its rows. `success` stays true because the solve did end; a top-level `warning` was the alternative.
  - A read (`outline`, `tree`, `status`) sent while the status already shows the UI thread held answers busy at once, as before; one sent earlier waits up to the bound and then gives that same reply.
  - A follow-up trip refused for a reason other than a busy host still fails the whole call, as it did before this branch.
- **Not known:** whether the lost callback can be made to happen on demand. Chunk 01 writes the script
  that tries; chunk 02 runs it on the build before the fix and on the build after.

## Live proof (2026-12-24, macOS, Rhino 8.38, the build of this branch)

Run by the coordinator, on a machine whose load average was between 30 and 380 from other work, so every
duration below is an upper bound and the last items could not be run at all.

- **The lost callback (#185) is real and is fixed.** `scripts/smoke/repro/lost_callback.py` on the build before
  this branch: the first call had no answer after 150 s, the second failed after 120 s with `Document is busy`,
  and `/health` said healthy throughout. On this branch: the first call failed after 31.4 s with `Rhino did not
  start this call within 30 s: Rhino took the request off its queue without running it. …`, the second succeeded
  in 0.07 s. The first run in a newly started Rhino missed the drop (the first tool call reached the queue too
  late) and both calls succeeded.
- **Behind a 45 s solve.** Sent 3 s into the solve: `outline` answered after 30.2 s with the readers' busy reply
  (`solving: true`); `list` and `move` were refused after 30.2 s with `… Grasshopper has been solving 'unnamed' for
  33.2s, and the call waited behind the solve. Nothing was done …`. After the solve the slider had not moved, and
  the next call took 0.06 s. `connection`, polled once a second for 50 s, never took more than 0.55 s.
- **Behind a 10 s solve** (the VRF-049 probe): `connection` 2 s in answered at once with `solving: true`; a `list`
  sent then waited 8.3 s and succeeded.
- **Behind another call's work.** `rhino_scene(action='script')` running a Python script that sleeps 40 s; a `list`
  sent 3 s in was refused after 31.2 s with `… another Cordyceps operation is running on the Rhino UI thread. …`;
  the first call succeeded and the next call answered at once.
- **Latency, 150 `list` calls back to back on an empty canvas.** This branch, load about 30: medians 6 to 24 ms,
  90th percentile 90 to 278 ms. The build before it, load 40 to 60: medians 1 to 13 ms, 90th percentile 2 to
  120 ms. So the hand-off costs something a loaded machine shows; it was not measured on an idle one. With a
  script component that sleeps 10 s on the canvas, both builds showed calls of 5 to 17 s and a UI thread that
  read as blocked while nothing was asked of it: something re-solves that script; not this branch's.
- **Not run:** behind a dialog (Rhino's script interface timed out with the screen locked and the machine loaded,
  so no dialog could be opened); `solve.unread`; Windows; an idle-machine latency figure.
- **From PR #229, on this build, by tool calls** (VRF-050): an ambiguous layer name is refused by `objects`,
  `select` and `layer_create parent=`; `objects` refuses an unknown `type` and an unknown `layer`; `layer_create`
  under a parent creates and then answers `alreadyExists`, and reads `color` first; a refused `sun` (one bad value,
  and two named in one error) and a refused `settings` left the values as they were; `ground material='NoSuch'`
  answered `Material 'NoSuch' not found`. The run stopped there: the machine's load reached 380 and Rhino stopped
  answering `/health`. Materials, bake, the single failures and the loop were not reached.

## Status

- [x] Chunk 01: the wait for the UI thread is bounded, and a late callback does nothing
- [x] Chunk 02: live proof and records

### Chunk 01: the wait for the UI thread is bounded, and a late callback does nothing

Closes #185 and #216. Delegate (Opus-class, high effort: a threading change on the path every call takes).

- Read first, in both the pinned SDK (NuGet RhinoCommon 8.0.23304) and the installed runtime
  (`/Applications/Rhino 8.app`): how `InvokeAndWait`, `InvokeOnUiThread` and the callback queue behave
  when a queued callback throws, on macOS as well as in managed code. Correct
  `.prawduct/artifacts/api-notes-rhinocommon.md` where it is wrong or silent, saying which platform each
  fact was read on.
- `src/Cordyceps/Core/GrasshopperContext.cs` (both `ExecuteOnUiThread` overloads) and
  `src/Cordyceps/Core/DocumentLock.cs`: the bounded wait as Goals states it. The decision logic (start or
  cancel, what the refusal says from the solver state) is a host-free file in `src/Cordyceps/Core/`,
  linked into `src/Cordyceps.Tests/Cordyceps.Tests.csproj`, with tests that run real concurrency: a
  transport that never runs the work; one that runs it after the bound; one that runs it just as the
  bound passes, many times over, where exactly one of "ran" and "cancelled" is ever observed.
- `src/Cordyceps/Core/SolverState.cs`: the in-flight count is right after a cancelled wait.
- Every Cordyceps callback handed to the UI thread catches what it can throw, so Cordyceps cannot be the
  one that drops its neighbours (`StampHeartbeat` in `src/Cordyceps/CordycepsComponent.cs`, the posts in
  `src/Cordyceps/Tools/GhDocumentTool.Sweep.cs`, and any other a grep finds).
- The readers that answer busy today (`src/Cordyceps/Tools/GhCanvasTool.Outline.cs`,
  `src/Cordyceps/Tools/GhInspectTool.Tree.cs`, `src/Cordyceps/Tools/GhInspectTool.cs`) give the same reply
  when the bound passes during a solve.
- `docs/architecture.md`, `.prawduct/artifacts/observability-strategy.md` and
  `.prawduct/artifacts/nonfunctional-requirements.md` where they describe the wait.
- A script for chunk 02, in the delegate's scratch directory and named in its report, that tries to make
  Rhino lose a callback while a Cordyceps call is queued behind it.

**Done when:** the plugin builds; the new tests and the tests of every changed `Core/` file pass with
the guard tests; the report lists every site that hands work to the UI thread with its verdict, and says
what the reply is in each of the three refusal cases.

### Chunk 02: live proof and records

Coordinator. Critic mode: `cumulative-final`.

- On the build before the fix: run the lost-callback script and record what happens. Merge; the declared
  suite once; rebuild; restart Rhino on the build; run the script again; start a solve longer than the
  bound and send `outline` three seconds in; re-run the timing probe from VRF-049 (a call two seconds
  into a ten-second solve still answers at once).
- `CHANGELOG.md`, `src/Cordyceps/McpServer.cs` (`GetServerInstructions()`),
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`, a change fragment under `.prawduct/changes/`, and a new
  entry in `.prawduct/operator-verification.md`; VRF-021 step 15's wording.

**Done when:** a lost callback, if it can be made to happen, costs one call and the next call succeeds;
a read behind a long solve answers busy at the bound; the VRF-049 probe still passes.
