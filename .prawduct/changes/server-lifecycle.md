---
schema: 1
type: fix
scope: server-lifecycle
date: 2026-12-22
title: each server reports itself, a disposed server stays stopped, and a server fault is not a client error
closes: [brookstalley/cordyceps#45, brookstalley/cordyceps#47]
---
**Why:** `SolverState` held one counter source for every server. With two bridges on two ports, the
second replaced the first's, so `gh_inspect(action='connection')` and the "busy" replies on the first
port described the second. When the second stopped, the first reported `listening: false` while
serving (#47). A disposed `McpServer` ends in `Stopped`, so `Start()` would have brought it back
(#45). And the POST handler answered HTTP 400 for any fault, its own included.

### Chunk 01: a disposed server cannot start
`ServerStateTransitions.CanStart` takes a required `disposed` argument and is false for every state
once it is set. A `Disposed` state would not hold: the background teardown writes `Stopped` after
`Dispose()` returns. The refusal sets `StartError`. The existing transition table keeps every
expectation, now called with `disposed: false`, and a disposed table joins it.

### Chunk 02: each request reports its own server
`SolverState` keeps one source per server, matched by instance, because a stopping server and its
replacement share a port. `McpServer.HandleRequestAsync` names its server for the length of the
request (`ServeRequest`, an `AsyncLocal`), and every status derived in that request uses it, even
when that server is stopping. Outside a request, the newest server that is listening answers. `Start`
sets the start time, the `Running` state and the source before it accepts a request, and withdraws
the source when it fails. The existing publish and clear tests are unchanged.

### Chunk 03: broad catches and the malformed-request boundary
New host-free `Core/JsonRpcRequest` reads everything the client could have got wrong before dispatch.
HTTP 400 now means that parse failed. Any other fault reaches the request boundary, which logs it and
answers 500. An id that cannot be written back is refused before the tool runs; it used to lose the
reply after the tool had run. The listener, request and dispatch catches are waived with reasons, and
the catch around closing an error response names its exceptions. A failed JSON-RPC method is now
logged (WARN, level 1).

**Verification:** the rules and the parser are unit-tested, and seven of the new `SolverState` tests
fail against a single slot. The real `McpServer.cs`, compiled with stubbed host types, was driven over
HTTP on two ports: it shows the #45 and #47 defects on `develop` and none on this branch. That harness
is not in the repo. The live check in Rhino is held in
the build plan for the wave's records commit.

## Consumer note
With several Cordyceps components on different ports, each server's `connection`, busy replies and
status describe that server. Two HTTP answers change: a fault inside the server now answers 500 (it
was 400), so 400 means only that the request itself was malformed; and a request whose id cannot be
written back (half a surrogate pair) is refused before its tool runs, where the tool used to run and
the caller then got the 400. JSON-RPC error codes are unchanged.
