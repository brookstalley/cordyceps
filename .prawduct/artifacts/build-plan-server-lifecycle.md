---
artifact: build-plan
version: 2
scope: server-lifecycle
branch: fix/server-lifecycle
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/data-model.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/observability-strategy.md]
partition: serial, delegated — one Opus-class delegate in an isolated worktree builds the chunks in order, because all three edit `src/Cordyceps/McpServer.cs`; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — each server reports itself, and a disposed server stays stopped

Branch: `fix/server-lifecycle` (off `develop` at 997d36b). One PR.
Critic mode: one `cumulative` review at the end (a three-chunk plan; Chunk 03 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #45 and #47 and the owner's ruling of 2026-12-22
  (`.prawduct/owner-rulings.md`: use best judgment). Each issue states its defect and fix shape.
- **Product:** an agent decides from `cordyceps.listening` and the rest of the status block whether
  to keep working or to fetch a human, so each server must describe itself. With two bridges on two
  ports, a reply says what is true of the server that sent it. A disposed server never comes back.
  An HTTP 400 means the client's message was wrong, and a server fault says it is one.
- **Must stay possible:** a later track hands a running server from one bridge component to another
  (#121). It builds on the lifecycle rules here, so the rules stay in `src/Cordyceps/Core/ServerState.cs`
  as tested predicates, and a status is tied to a server instance, never to a component or a port.
- **What was checked for #47: every path that published, cleared or read the shared slot before this
  branch** (grep over `src/` for `SolverState`, `ServerSnapshot`, `StatusInputs` and `.Derive(`):
  1. *Publishes:* `McpServer.Start` only, on the UI thread. It publishes after it sets `Running` and
     after the listen loop starts, so an early request can read "not listening", and it sets the
     start time after `Running`, so an early reader can compute an uptime from year 1.
  2. *Clears:* `McpServer.Stop`'s background teardown only, up to 4 s later, just before `Stopped`.
     Until then a stopping server is still registered and says it is not listening. A failure in
     `Start` after publishing never clears.
  3. *Reads with the caller's own counters:* `HandleHealthCheckAsync`. Already right.
  4. *Reads through the shared slot:* `McpServer.WithStatus` (every tool reply) and five tool-side
     calls: `GhInspectTool` `connection` and `status`, `tree`, `GhCanvasTool` `outline`, and
     `GhDocumentTool` `recompute`. All six run on the HTTP worker that serves the request. The five
     tool calls run before the action's `ExecuteOnUiThread`; none is inside a marshaled lambda.
  5. *Does not read it:* `CordycepsComponent` reads its own server object, and the compact status
     block carries no server fields. So the wrong signal reaches an agent through `connection` and
     through the "busy" replies, which carry the full block.
  6. *What else moves the inputs:* the counters are fields of one server (`InFlightRequests`,
     `CommandStats`, state, port). Nothing process-wide feeds them.
- **Decisions:**
  1. **The request carries its server (`AsyncLocal`), confirmed against the read sites.** An
     `AsyncLocal` flows down from the request handler through `await` and the reflection call to
     all six reads. A marshal to the UI thread does not carry it back, and nothing here needs it to:
     no read is on the UI thread, and the worker's own value is intact when the marshal returns. A
     test pins that. The explicit alternative, asking `GrasshopperContext`, needs edits in four tool
     files other tracks own, for the same answer.
  2. **It is set once, at the top of `HandleRequestAsync`**, so every endpoint is covered, not only
     tool calls.
  3. **The request's server wins even when it is stopping or stopped.** A handler that
     outlives its server reports that server as not listening. It never borrows a neighbour's state.
  4. **Outside any request there is no server to report**: `listening: false`, port 0. Nothing in
     production reads there. A guess (the newest server that is listening, say) would be a
     neighbour's answer whenever a later tool derives a status inside UI-marshaled work, which is #47
     again and invisible with one bridge. The coordinator's decision of 2026-12-22, on a warning two
     reviewers raised.
  5. **No registry of running servers.** The request scope is the only source, so `Start` and `Stop`
     have nothing to publish or withdraw. The publish and clear tests went with the methods they
     tested; the contracts that still have a subject (read back, read each time, no server) are kept,
     now against the request scope.
  6. **A disposed server refuses `Start` through `CanStart(state, disposed)`**, not through a
     `Disposed` state: `Stop`'s background teardown writes `Stopped` after `Dispose` returns and
     would overwrite it. Both arguments are required, so no caller can forget one. The refusal sets
     `StartError`, because a component shows that text and would otherwise show a bare "NOT RUNNING".
- **Inferences** (inferred by the coordinator under the owner's 2026-12-22 ruling, except where marked):
  1. `CanStart(state, disposed)` for #45. Why: see Decision 6.
  2. The current request names its server, for #47. Why: see Decision 1.
  3. The listener, request and dispatch catches are real boundaries and stay, waived with a reason.
     Why: each keeps one bad request from ending the server.
  4. The builder's: a server fault answers HTTP 500 with no body, matching the contract's other HTTP
     errors. JSON that is not a request object (an array, a number, a non-string `method`) stays 400.
  5. The builder's: JSON-RPC error codes do not change. An unknown method keeps `-32603`, which
     `api-contract.md` records; a different code is a contract change nobody asked for. So the
     `throw new Exception(...)` sites stay as they are: no catch needs to tell them apart.
- **Decisions made mid-build:**
  1. An id that cannot be written back (half a surrogate pair, `"\ud800"`) is refused with 400
     before dispatch. Until now it failed while the reply was built, after the tool had changed the
     document. Settled by the envelope's own rule: a malformed id must never destroy a reply after
     side effects.
  2. The POST handler has no `finally` that closes the response. It would send a server fault as an
     empty 200 before the request boundary could answer 500.
  3. The catch around closing an error response names three exception types in a filter, the form
     used elsewhere in the repo, instead of carrying a waiver.
  4. `Stop` closes the listener, and that drops the connection of any request still in flight: its
     client gets HTTP 200 with an empty body. Seen on macOS with the real `McpServer.cs` and stubbed
     host types, the same on `develop`. It is left alone: it is the lost reply #121 asks about, and
     changing it changes when the port is freed.
- **Out of scope:** handing a server to another component (#121), the component's own lifecycle, and
  the text of the server instructions.
- **Level:** High for the rules and the parser, which are tested without a host. Medium for the
  wiring in `McpServer`, which cannot be linked into the test project; a live check with two bridges
  would raise it, and one is under "Held for the wave records commit".

## Status

- [ ] Chunk 01: a disposed server cannot start
- [ ] Chunk 02: each request reports its own server
- [ ] Chunk 03: broad catches and the malformed-request boundary

### Chunk 01: a disposed server cannot start

Closes #45.

- `src/Cordyceps/Core/ServerState.cs`: `CanStart(state, disposed)`, false for every state once disposed.
- `src/Cordyceps.Tests/ServerStateTransitionsTests.cs`: the existing table keeps each expectation with
  `disposed: false`; a disposed server cannot start from any state, `Stopped` included.
- `src/Cordyceps/McpServer.cs`: `Start` consults it. `Dispose` marks the server disposed before it stops it.
- Docs: the server lifecycle in `.prawduct/artifacts/data-model.md`.

Done when: the table tests pass, and `Start` has no other guard.

### Chunk 02: each request reports its own server

Closes #47.

- `src/Cordyceps/Core/SolverState.cs`: a scope that names the server handling the current request, and
  the only source of server counters for `Derive()`. The shared slot and its publish and clear go.
- `src/Cordyceps.Tests/SolverStateTests.cs`: requests on two servers at once, each across an `await`; a
  marshal to a thread with no execution context; a server that stops during its request; no server
  outside a request.
- `src/Cordyceps/McpServer.cs`: open the scope in `HandleRequestAsync`; in `Start`, set the start time,
  then `Running`, then accept requests.
- Docs: `.prawduct/artifacts/data-model.md`, `.prawduct/artifacts/observability-strategy.md` and
  `docs/architecture.md` say which server a status block describes. The live check is under "Held for the wave records commit".

Done when: a status derived outside a request reports no server, and no production read depends on
which server started last.

### Chunk 03: broad catches and the malformed-request boundary

**Type:** cumulative-final

- new `src/Cordyceps/Core/JsonRpcRequest.cs`: parses a request body into method, params and id, or
  says why it is malformed. Linked into `src/Cordyceps.Tests/Cordyceps.Tests.csproj` beside the envelope.
- new `src/Cordyceps.Tests/JsonRpcRequestTests.cs`: well-formed requests, notifications, and each
  malformed shape that answered 400 before.
- `src/Cordyceps/McpServer.cs`: the POST handler answers 400 only when that parse fails. Any other
  fault reaches the request boundary, which logs it and answers 500. The listener, request and
  dispatch catches gain waivers; the catch around closing an error response names its exceptions.
- Docs: the HTTP row in `.prawduct/artifacts/api-contract.md`, and the error conventions in
  `.prawduct/artifacts/observability-strategy.md`.

Done when: every `catch (Exception` in `src/Cordyceps/McpServer.cs` carries a waiver or names its
exceptions in a filter, and the parser tests pass.

## Held for the wave records commit

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`. Several PRs of one wave appending to those two files at once
collide at merge, so the coordinator applies every track's entries in one records commit after the
wave merges. #45 has no CHANGELOG entry: the component makes a new server for each start, so no user
could reach that defect.

### `CHANGELOG.md`, under `[Unreleased]`

**Changed**

- **Breaking: a fault inside the server answers HTTP 500, not 400** - `POST /mcp` answered 400 for any failure while handling a request, the server's own included, so a client was told its message was wrong when it was not. 400 now means only that the request was malformed: not JSON, not one request object, or a `method` or `id` that cannot be read. Nothing has run when you get one. A 500 means the server failed, and the call may already have run: check the canvas before sending it again (`gh_inspect(action='log')` has the error). JSON-RPC error codes and tool failures (`isError: true`) are unchanged.

**Fixed**

- **With several Cordyceps components, each server reports itself** - Every server in the Rhino process shared one set of counters, so with two components on two ports, `gh_inspect(action='connection')` and the "busy" replies on the first port gave the second's port, uptime and command count, and `listening: false` once the second had stopped, while the first was still serving. Each reply now describes the server that sent it ([#47](https://github.com/brookstalley/cordyceps/issues/47)).
- **A request whose id cannot be echoed is refused before its tool runs** - An `id` holding half a character (`"\ud800"`) was found out only while the reply was built, so the tool changed the document and the caller got a 400. The 400 now comes first and nothing runs.

### `.prawduct/operator-verification.md`

## VRF-NNN — server-lifecycle Chunk 02 — with two bridges on two ports, each server reports itself

**Status:** pending
**Added:** 2026-12-22 (server-lifecycle)
**Where to verify:** Rhino 8 + Grasshopper, one definition holding **two Cordyceps components in the
same document**: one on 26929, one on 26930 (a second document would not do: a tab switch stops the
bridge in the tab you leave). Use `curl` or two MCP clients, one per port.

**Why this needs a human:** the per-server rule is unit-tested, and the real `McpServer.cs` was driven
over HTTP with stubbed host types. Neither covers the component starting and stopping servers inside
Rhino, or the request's server surviving a real `RhinoApp.InvokeAndWait`.

**Verify:**

1. **Both up:** `gh_inspect(action='connection')` on each port. Each reply has
   `cordyceps.listening: true` and its own `cordyceps.port`. Make three more calls on 26929 only: its
   `command_count` rises and 26930's does not.
2. **Remove the second:** delete the 26930 component by hand. At once, and again after 5 s,
   `connection` on 26929 still says `listening: true`, `port: 26929`, with its own `command_count`.
   A call to 26930 is refused.
3. **Remove the first instead:** put the second back, then delete the 26929 component. `connection`
   on 26930 says `listening: true`, `port: 26930`.
4. **Port change:** set the remaining component's port to another free port. `connection` there reports
   the new port; the old port refuses.
5. **Busy reply:** with both up, start a solve of 10 s or more, then call
   `gh_document(action='recompute')` on each port. Each busy reply's `cordyceps.port` is the port asked.
6. **After UI work:** `gh_canvas(action='outline')` on each port succeeds, and `GET /health` on each
   port reports that port under `host.cordyceps`.
