---
artifact: observability-strategy
version: 1
depends_on:
  - artifact: architecture
  - artifact: security-model
  - artifact: nonfunctional-requirements
last_validated: 2026-11-11
---

# Observability Strategy

Cordyceps runs as one process on one person's machine. It has two audiences, and neither of them
is a maintainer watching a dashboard:

1. **The AI agent driving it**, which must decide its next move. Is Rhino busy? Does a human need
   to act? Which document did that call touch?
2. **The user, or a maintainer reading their bug report**, who needs to find out what went wrong
   after the fact.

The fit for that is "error logging, plus liveness state on every reply". There are no metrics or
traces, and nothing leaves the machine (`operational-spec.md` § Monitoring).

## Direction

The norm below binds this strategy; the owner ratified it on 2026-12-23 (`.prawduct/owner-rulings.md`).
The rest of this file describes the signals as they are.

- **The liveness probe (`gh_inspect(action='connection')`) and `GET /health` answer from cached state only, never touching the UI thread or the document lock; and every tool reply carries the host `status` block, failures included, added at one choke point.**
  Why: an agent has to tell a busy host from a dead one, and the probe is how it asks while the UI thread is held; a probe that waits on the thread it reports on cannot see what it exists to see.
  Status: in-transition — #223 tracks the remaining work. The macOS defect this norm was ratified against (every tool call, the probe included, waited on the UI thread before the tool ran) was fixed and merged on 2026-12-23, proven live on macOS. What remains before this is steady-state: the guard test that keeps a probe path and the pre-tool request path from marshalling (#223), and Windows, where the native side of `InvokeOnUiThread` is unread and nothing has run (VRF-049 step 2). Interim rule: new code on a probe path, or on the request path before a tool runs, reads cached state only and posts nothing to the UI thread.

## Signals

| Signal | What it carries | Where it lives | Read by |
|---|---|---|---|
| Status block on every tool reply | Focused document, UI-thread state, `solving` / `solving_since`, the solving document when it differs, `modal_inferred` | `Core/StatusEnvelope.cs` (compact form) | The agent, on every call, failures included |
| Health endpoint | Endpoint answered, tool count, command count, uptime, active document, full host status | `GET /health` (`McpServer.HandleHealthCheckAsync`); `gh_inspect(action='connection')` | Agents, scripts, a user with `curl` |
| Document pin | The pinned document, whether the focused one matches, and what to do when it does not | `grasshopper.target` in `gh_inspect(action='connection')`, only while a pin is set; each change is logged | The agent finding out why calls are refused |
| Debug log | Timestamped entries at INFO / WARN / ERROR / DEBUG | `Core/DebugLog.cs` → `Core/LogBuffer.cs`, a 500-entry in-memory ring buffer | The agent through `gh_inspect(action='log')`; the user in Rhino's command history |
| Component outputs | `About` (version, build), `Status` (listening, port, command count, URL), `LastCommand` | `CordycepsComponent` | The user, on the canvas |
| Component runtime messages | Start failures with the fix, e.g. a port conflict | `CordycepsComponent`, `McpServer.Start()` | The user |
| Build identity | Informational version with build stamp, reported in MCP `initialize` | csproj `SourceRevisionId` | Testers telling two builds apart |

**Liveness is derived, not measured directly.** The health probe never goes to the UI thread, so
it keeps answering while Rhino is wedged. "UI blocked" is inferred from UI-thread occupancy,
recorded where `GrasshopperContext` marshals calls onto that thread: `Core/BoundedUiInvoker` raises
the count on the UI thread as a call's work starts and lowers it as the work ends, so a call still
waiting its turn does not count, and one that gave up at the bound never touched it. The probe's own
requests do not count. That inference is the most safety-relevant signal: a false `modal_inferred` tells an
agent to stop and fetch a human (`Core/SolverState.cs`; learning in `.claude/rules/learnings/core.md`).

**With several bridges, a status describes the server that sent it.** Each request names its server
for as long as it runs (`SolverState.ServeRequest`), so `cordyceps.listening` and the counters are
never a neighbour's. A status must be derived on the request's own thread, not inside UI-marshaled work:
anywhere else it reports no server (`listening: false`, port 0), never another one's.

## Log levels and what reaches the user

`DebugLevel` is an input on the component (default **0**):

| Message | Level | Buffered | Written to Rhino command history |
|---|---|---|---|
| Server started / stopped, start failure | 0 | always | always |
| Errors (`DebugLog.Error`, tool exceptions with full stack, listener and request errors) | 0 | always | always |
| Each request line, the first 200 characters of every request and response body, rejected origins, oversize bodies | 1 | always | only at `DebugLevel` ≥ 1 |
| Shutdown drain details, stack trace on start failure | 1 | always | only at `DebugLevel` ≥ 1 |

Every message goes into the buffer regardless of level, so `gh_inspect(action='log')` can return
detail that the command line did not show.

**Error conventions.** A tool exception is caught at the tool-invocation boundary. The full
exception, type and stack, is logged at ERROR. The client gets a message-only `{success:false}`
result with the status block attached, so the agent sees a failure and the host's state together
(`McpServer.cs`, tool-invocation catch). Every broad catch in that file is a boundary, waived inline
with its reason. A malformed request is logged at ERROR and answered with HTTP 400; a fault in the
server is logged at ERROR, its stack at level 1, and answered with HTTP 500. A JSON-RPC error reply
(an unknown method, say) is logged at WARN, level 1.

A canvas object that throws while it is read costs the reply only its own part, and its exception and
stack are logged at ERROR. It is met again by every later read, so each failure is written once for as
long as its entry is in the buffer, and again after that (`LoggedFailures` in `Core/Canvas/NodeRead.cs`).
The exception is `sweep`, which logs each step's failed read of an object it was asked to read.

Every WARN and ERROR written while a request is accepted or handled in `McpServer.cs` names the
server's port, because the log is shared by all bridges in the process.

## Correlation

**None today.** Log entries carry a timestamp and level, and request warnings and errors their port. A JSON-RPC request has an `id`, but
the log lines for that request do not carry it, and a tool's ERROR entry names the tool, not the
call. With one user and calls serialized on one UI thread, timestamps usually suffice. They stop
sufficing when two MCP clients are connected at once, which is a supported setup.

## Sensitive data

What a log can contain: Grasshopper document names, file paths (in exception messages and stack
traces), component nicknames and values, and, at level 1, the first 200 characters of request and
response bodies, which can include script source and panel text.

Where it can go:
- **Rhino's command history**: local. Errors always appear there; bodies only at level 1.
- **The MCP client**, through `gh_inspect(action='log')`. That means **the user's AI provider**:
  log content becomes model input. The agent is already allowed to read the document, so this
  discloses nothing new to the agent. But a body logged from one client can be read back by a
  different client.
- **Bug reports**, when a user pastes their command history or log output.

There is no filtering or redaction. Given the security model (local only, the agent already has
full document access), that is accepted. The gap that matters is user awareness: nothing tells a
user that the log may hold script source before they paste it into a public issue.

## Instrumentation conventions

- Log through `Core.DebugLog`, never `RhinoApp.WriteLine` directly. Errors go through
  `DebugLog.Error` (level 0, always visible).
- A new reply surface carries the status block. `StatusEnvelope` is total: it must never break the
  payload it decorates.
- A new liveness input is recorded at the marshaling choke point, not at a call site. A probe path
  never enters the UI thread, and neither does the path every call takes before its tool runs: a
  probe that answers from cache is still late if the server waited for the UI thread before
  calling it. Work for the UI thread from a thread that must not wait is requested through
  `Core/CoalescingPoster` (work a later request supersedes) or `Core/BoundedUiInvoker` (a call's
  own work, through `ExecuteOnUiThread`), never by calling `RhinoApp.InvokeOnUiThread` directly,
  because on macOS that call returns only once the main thread has run the work
  (`api-notes-rhinocommon.md`).
- A call that gives up waiting for the UI thread says why, from cached status, in its
  `DocumentBusyException` (`Core/UiWaitRefusal`), and logs it at WARN with the reason, so
  `gh_inspect(action='log')` shows each refusal.
- A buffer that grows with use has a cap (the log ring buffer is 500 entries).

## Gaps

| Gap | Cost of leaving it | Cheapest fix |
|---|---|---|
| No per-call duration | A performance regression ships unnoticed, and reports carry no numbers | `elapsedMs` per tool call at level 1 (also in `nonfunctional-requirements.md`) |
| No correlation id | With several clients, log lines cannot be tied to a call | Prefix each request's log lines with its JSON-RPC `id` |
| Log lost on restart | A crash that takes Rhino down leaves no Cordyceps record | Optional rolling file log, off by default |
| No machine-readable code on a refusal that is not about a name (a port, an argument, the document pin, a busy host) | Agents branch on message text for those | The same top-level `code` beside `error` that refused names carry (`api-contract.md` → Codes) |
| No redaction notice | Users may post script source publicly | One line in the bug-report template and the README |

## Norm candidates (ruled on 2026-12-23)

The owner ruled on these on 2026-12-23; what binds is the `## Direction` section above.

1. Every tool reply carries the host status block, on failures too. — Ratified (§ Direction).
2. The liveness probe and health endpoint answer from cached state only, and never touch the UI
   thread or the document lock, and nothing on the path a request takes to reach them does either.
   — Ratified, in transition (#214) (§ Direction).
3. Errors are always logged with type and stack locally, and returned to the client as a message
   only. — The client half is ratified as the reply contract in `api-contract.md` § Direction.
4. Nothing observed leaves the machine except through the MCP client the user connected.
   — Ratified as "no outbound network connection" in `security-model.md` § Direction.
