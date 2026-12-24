# API Notes — RhinoCommon (verify-api)

## Undo records (verify-api, reliability Chunk 05, 2026-07-02)

Verified against `RhinoCommon 8.0.23304.9001` (net48, MetadataLoadContext reflection on
`Rhino.RhinoDoc`):

- **`uint BeginUndoRecord(string description)`** — returns the new record's serial number,
  or **0 when recording is already active** (nested call, or recording disabled): only the
  outermost record counts. A wrapper must therefore only call `EndUndoRecord` when its own
  `Begin` returned non-zero — that also makes nesting (wrapper inside wrapper, or a native
  command's own record) safe.
- **`bool EndUndoRecord(uint undoRecordSerialNumber)`** — closes the record opened with that
  serial.
- Related surface (not used): `UndoRecordingEnabled` / `UndoRecordingIsActive` properties,
  `ClearUndoRecords(...)`, `AddCustomUndoEvent(...)`.

# API Notes — RhinoCommon threading surface (verify-api, Chunk 01)

Signatures verified against `RhinoCommon 8.0.23304.9001` (net48 ref assembly) via
`System.Reflection.MetadataLoadContext` reflection on `Rhino.RhinoApp`, 2026-06-21. Behaviour
(what waits, on which platform) read by decompiling and disassembling, as described under
`InvokeOnUiThread` below.

## Findings

- **`void RhinoApp.InvokeAndWait(Action action)`** — the ONLY overload. No timeout
  parameter, no `CancellationToken`. The UI-thread invocation **cannot be natively
  bounded or cancelled.** A wedged UI thread (e.g. an infinite-loop script component)
  blocks `InvokeAndWait` indefinitely, and there is no supported way to abort the
  running UI work.
- **`bool RhinoApp.InvokeRequired`** (property) — EXISTS. `true` when the caller is NOT
  on the main/UI thread (an invoke is required). Used as the re-entrancy guard:
  `!InvokeRequired` ⇒ already on the UI thread ⇒ run the action inline (no re-marshal).
- **`void RhinoApp.InvokeOnUiThread(Delegate method, object[] args)`** — **not
  fire-and-forget on macOS: it returns only once the main thread has run the work.** From the
  UI thread it runs the work inline. From any other thread the managed side
  (`InvokeHelper.Invoke`, identical in the pinned SDK and the shipped Rhino) adds the work to a
  static queue and calls the native `CRhMainFrame_Invoke`. Everything after that is native and
  platform-specific:
  - *macOS (Rhino 8.38, `RhCommon.framework`, arm64):* `CRhMainFrame_Invoke` calls
    `+[MRunOnMainThread start:]`, which runs the callback inline when `[NSThread isMainThread]`
    and otherwise sends `performSelectorOnMainThread:withObject:waitUntilDone:` with
    `waitUntilDone = YES`. The caller is blocked until the main run loop gets to it, which during
    a Grasshopper solve is when the solve ends. Per Apple's documentation that selector queues on
    the common run-loop modes (modal panels included); what happens behind a particular Rhino
    dialog has not been observed.
  - *Windows:* not read. The pinned NuGet package holds only managed assemblies, and the native
    `rhcommon_c.dll` is not on this machine, so "returns without waiting" there is unverified.

  So a thread that must not wait (the request path before a tool decides to use the UI thread,
  the cached-only probe, a retry timer) must not call it directly: `Core/CoalescingPoster`
  makes the call on one background thread and folds repeats into one post.
  Not guaranteed to run: `InvokeHelper.InvokeCallback` empties the queue and runs what was in it in one
  `try`, so a callback that throws, anyone's, drops the ones queued behind it.
- **How a callback is lost** (read 2026-12-24 in both the pinned 8.0.23304 and the shipped 8.38
  `RhinoCommon.dll`; the two `InvokeHelper`s differ only in a `RiskyAction` line number). Each
  `InvokeHelper.Invoke` adds its callback to the one static list under a lock and then makes its own
  native request (`CRhMainFrame_Invoke(InvokeCallback)`). Each `InvokeCallback` takes the WHOLE list,
  clears it, and runs the copy in one `try` whose `catch` only calls `HostUtils.ExceptionReport` (a
  debug string and the `OnExceptionReport` event; no dialog). So when several callbacks pile up while
  the UI thread is busy, the first native request to run takes all of them, and one that throws ends
  the loop: the ones after it are gone, and the native requests that follow find an empty list.
  - *macOS (8.38, read with `otool -arch arm64` on `RhCommon.framework`):* the native request itself is
    not lost: `+[MRunOnMainThread start:]` posts it with `waitUntilDone:YES`, so the posting thread
    returns once the main run loop has processed it, whether or not its callback ran. A post that
    returns while its callback has not started is therefore a dropped callback, unless the callback was
    taken by an earlier batch that is still running (a dialog opened inside an earlier callback runs a
    modal run loop, which also processes posts; per Apple's documentation the selector is queued on the
    common modes). The poster cannot tell those apart, so it waits for its bound either way.
  - `RhinoApp.InvokeAndWait` then polls the static `m_done` for ever: its `ActionWrapper` never ran.
  - *Windows:* the managed side is the same; what `CRhMainFrame_Invoke` does natively was not read.
- **`RhinoApp.Idle`** — the pinned 8.0.23304 raises every handler inside one `try`
  (`m_idle_occured(null, EventArgs.Empty)`), so a handler that throws stops the handlers after it; 8.38
  raises each one in its own `try` (`SafeInvoke`, or a per-handler loop when tracing). Either way the
  throw reaches only Rhino's debug output.
- **`void RhinoApp.InvokeAndWait(Action action)`** (implementation) — calls `InvokeOnUiThread`
  and then polls a **static** `m_done` flag every 100 ms (`m_ex` carries a thrown exception).
  On macOS the wait has already happened inside `InvokeOnUiThread`. The flags are shared by every
  caller in the process, so two concurrent callers can see each other's completion; Cordyceps
  serializes its own calls behind the document lock, but another plugin's are not.
- **`RhinoApp.WriteLine` on macOS** — takes a managed lock, then native `CRhinoApp::Print`, which
  posts the status-bar text with `waitUntilDone = NO` and passes the line to the command-history
  panel through a named callback into managed Rhino UI code whose threading was not read.
  `DebugLog` emits only messages at or below the component's debug level (errors always).
- **`void RhinoApp.Wait()`** — parameterless message-pump; no timeout. Not useful for a
  bounded wait.

How this was read (2026-12-23): `ilspycmd` 11.0 (already in `~/.dotnet/tools`) on
`/Applications/Rhino 8.app/Contents/Frameworks/RhCore.framework/Versions/A/Resources/RhinoCommon.dll`
and on the NuGet `rhinocommon/8.0.23304.9001/lib/net48/RhinoCommon.dll` (`Rhino.RhinoApp`,
`Rhino.InvokeHelper`, the `DllImport` of `CRhMainFrame_Invoke` from `rhcommon_c`); then
`otool -tV` and `otool -ov` on `Frameworks/RhCommon.framework/Versions/A/RhCommon` for
`_CRhMainFrame_Invoke`, `_CRhMainFrame_InvokeRequired` and `+[MRunOnMainThread start:]`.

## Design consequence

Cordyceps does not call `InvokeAndWait`. `Core/BoundedUiInvoker` (host-free, tested with real threads)
posts each call's work with `InvokeOnUiThread` from one background loop, so the request thread never
waits inside the host, and waits on a signal of its own:

- **The bound is on the start.** A call waits at most `BoundedUiInvoker.DefaultStartBound` (30 s) for the
  document lock and for Rhino to start its work, one budget for both. Past it the call fails with
  `DocumentBusyException`, whose reason (one of `UiWaitReason`) and
  message come from the cached status (`Core/UiWaitRefusal`). Work that has started is waited for
  however long it runs: it cannot be aborted, and abandoning it would report "failed" for an edit that
  then happens.
- **One decision.** The work's wrapper and the caller each try one compare-and-exchange on the item's
  state (pending to started, pending to cancelled). A callback Rhino runs late finds it cancelled and
  returns without doing anything, so a refused call did nothing and is safe to repeat.
- **What a lost callback costs:** that one call, at the bound. The lock is released and the in-flight
  count was never raised (it counts only work that has started, on the UI thread). The posting loop
  is not stuck by a dropped callback on macOS (its native request still completes); while the UI
  thread is wedged it is the one thread that waits, and calls cancelled meanwhile are skipped, never
  posted.
- **Re-entrancy guard:** if `!RhinoApp.InvokeRequired`, run the action inline WITHOUT the lock or the
  poster — on the UI thread we already have exclusive UI access, and posting would wait for itself.
- **Residual:** work that has started and never ends still holds the UI thread, and a Cordyceps call's
  own such work (an infinite-loop script run by `rhino_scene script`) also holds the lock, until Rhino is
  restarted. Every other call is refused at the bound: with `own_work`, which says only a restart clears
  it, when the stuck work is a Cordyceps call's; with `solving` when it is a Grasshopper solve (a script
  component stuck in a loop), whose message says to wait for `solving` to turn false.

The decision logic is host-free and unit-tested; only the `InvokeRequired`/`InvokeOnUiThread` wiring
in `GrasshopperContext` is host-coupled, and is proven only by a live run in Rhino.
