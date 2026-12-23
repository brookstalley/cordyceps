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

Because `InvokeAndWait` can't be timed out, the timeout is applied to the **document
mutex acquire**, not the UI work:

- A bounded `SemaphoreSlim.Wait(timeout)` (pure .NET) means that when one operation holds
  the document lock too long, **other** requests fail fast with a structured
  `DocumentBusyException` instead of blocking forever. The server stays responsive
  (returns errors) rather than becoming a black hole for every request.
- **Re-entrancy guard:** if `!RhinoApp.InvokeRequired`, run the action inline WITHOUT
  acquiring the lock — on the UI thread we already have exclusive UI access (single
  thread), and acquiring the lock there could deadlock against a worker thread blocked in
  `InvokeAndWait`.
- **Residual (documented, not fixed here):** a genuinely wedged UI thread still holds the
  lock until Rhino is restarted; the holder's own call cannot be aborted. The win is that
  every *other* request now fails fast and clearly instead of hanging. Forcible abort of
  UI work is not supported by RhinoCommon.

The timeout/release logic is host-free (`SemaphoreSlim` only) and is extracted into
`Core/DocumentLock` so it can be unit-tested in CI; only the `InvokeRequired`/
`InvokeAndWait` marshaling stays host-coupled and is verified live in Rhino.
