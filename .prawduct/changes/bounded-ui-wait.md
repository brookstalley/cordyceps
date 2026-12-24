---
schema: 1
type: fix
scope: bounded-ui-wait
date: 2026-12-24
title: a call waits for Rhino only so long — a dropped callback costs one call, and a read behind a long solve says so
closes: [brookstalley/cordyceps#185, brookstalley/cordyceps#216]
---
**Why:** every tool call handed its work to Rhino's UI thread with `RhinoApp.InvokeAndWait` and waited
without limit, holding the document lock. Rhino runs the callbacks queued on that thread in one `try`, so a
callback that throws, any plugin's, drops the ones behind it (#185: read in decompiled RhinoCommon, not
reproduced): the call whose work was dropped hung for ever, and every later call failed after the lock's
120 s until Rhino was restarted. A read sent in the first seconds of a long solve waited the whole solve out
(#216, seen live). The bounded-waits norm ratified on 2026-12-23 was unmet at the one place every call passes.
The owner said go on #185 on 2026-12-24 (`.prawduct/owner-rulings.md`) and left #216 to the coordinator.

### Chunk 01: the wait for the UI thread is bounded, and a late callback does nothing
`Core/BoundedUiInvoker.cs` (host-free, its race tested with real threads) runs each call's work: one budget,
`DefaultStartBound`, for the document lock (`DocumentLock.TryEnter`) and for Rhino to start the work, and no
limit once the work has started. The work's wrapper and the caller each try one compare-and-exchange, so a
callback Rhino runs after the caller gave up returns without doing anything. One background loop posts the
items in order with `RhinoApp.InvokeOnUiThread` and skips the cancelled ones, so no request thread waits
inside the host (#214 stays fixed). The in-flight count the liveness inference reads is raised on the UI
thread only while the work runs, so a call waiting behind a dialog no longer hides it. A call that gives up
throws `DocumentBusyException` with a `UiWaitReason` and a message from `Core/UiWaitRefusal.cs` that names the
cause from the cached status and says nothing was done. `outline`, `tree` and `status` answer through
`GrasshopperContext.ReadOrBusy`, which gives the existing busy reply when the status shows the UI thread
held, at once or at the bound. An action whose work ran before a refused follow-up trip says what ran:
`SolvePolicy.CountAfter` gives `solve.unread` in place of the counts and keeps `success`, and a sweep stops
as `busy` (`SweepPlan.StepNotTaken`, `ReadNotTaken`). The refusal carries no `code`: `api-contract.md` leaves
codes for a busy host undecided, and the status block is what a client branches on.

### Chunk 02: live proof and records
The changelog, the server instructions, the common-errors, best-practices and getting-started guides, the
connection hints in `Core/SolverState.cs`, `sweep`'s and `bake`'s help, `QuotedRefusalTests` (the guide and
the instructions quote the refusals as `UiWaitRefusal` builds them), the architecture, API, operational and
security notes, and the live proof queued as VRF-051, with VRF-001, VRF-014 and VRF-021 corrected.

## Consumer note
Breaking: a call whose work Rhino has not started within 30 s, the wait for another call to let go of the
document included, fails with `Rhino did not start this call within 30 s: …` (or `Rhino refused to queue this
call's work: …`), having done nothing; it used to wait for ever for the UI thread, and up to 120 s for the
document lock. A call that waited out a long solve or another long call and then succeeded is now refused;
send it again once `gh_inspect(action='connection')` shows the UI thread free. `Document is busy: …` is no
longer returned. Fixed: a call whose callback Rhino dropped no longer hangs the bridge (#185), and `outline`,
`tree` and `status` sent early in a long solve answer busy at 30 s instead of waiting the solve out (#216).
Additive: `solve.unread` on `recompute`, `solver`, `revert`, `batch` and `sweep` rows when a solve ended but
its errors and warnings could not be counted, and a sweep's `busy` stop that says whether the value was set.
