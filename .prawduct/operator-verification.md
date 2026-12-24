# Operator Verification Queue

<!-- Append-only queue of pre-merge human-verification items for live-integration
     changes that automated tests can't fully cover. Each entry is a level-2 heading:
     `## VRF-<id> — <Chunk N> — <title>`; first body line is `**Status:** pending | verified | accepted`.
     operator_verification_required is false, so these do not block /pr create — they are
     an honesty/handoff record of what only a running Rhino can confirm. -->

## VRF-001 — Chunk 01 — Bounded UI-thread lock (timeout + re-entrancy guard)

**Status:** pending
**Added:** 2026-06-21 (Chunk 01, solidity-hardening Stage 1)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** The host-free timeout/release logic (`Core/DocumentLock`) is unit-tested
in CI, but the UI-thread half — `RhinoApp.InvokeRequired` re-entrancy guard and `InvokeAndWait`
marshaling under the lock — cannot run without a live Rhino. The build agent has no headless Rhino,
so this was reasoned + statically reviewed, not executed.

**Verify:**
- **Normal path unaffected:** ordinary tool calls (e.g. `gh_canvas` add/move, `rhino_scene` list)
  return identical results to before, with no added latency.
- **Wedge no longer hangs the server:** configure a Python script component with an infinite loop
  (e.g. `while True: pass`) and trigger it; while it's stuck, issue another MCP request. Expected:
  the second request returns within about 30 s with `{"success": false, "error": "Rhino did not start
  this call within 30 s: Grasshopper has been solving …"}` (a structured error; the loop runs inside a
  solve, so the solving wording), **not** an indefinite hang. Before this change every later request hung
  forever; from this entry until the bounded UI wait (VRF-051) it returned after ~120 s with "Document is
  busy…".
- **Server stays responsive after:** subsequent requests keep returning the busy error (rather than
  the connection dying); restarting Rhino clears the wedged holder.
- (Optional) Confirm no deadlock if any UI-thread-originated path calls a tool (the inline branch).

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed, part by hand normal (ordinary calls work, and how long they take). Left for a person: judge the noted times: a script has no earlier build to compare with
- by hand wedge (a wedged document answers busy, not a hang). Left for a person: it needs a wedged Rhino, which ends in a forced restart
- noted by solve-completed: gh_canvas list took 2 ms
- noted by solve-completed: rhino_scene layers took 1 ms
- noted by solve-completed: gh_canvas move took 1 ms

## VRF-002 — Chunk 02 — Server lifecycle (bind-failure surfacing, drain, teardown race)

**Status:** pending
**Added:** 2026-06-21 (Chunk 02, solidity-hardening Stage 1)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** The host-free drain logic (`Core/InFlightRequests`) is unit-tested in CI,
but the `HttpListener` bind path, the `Stop()` drain under live UI-thread marshaling, and the
`_context` teardown race only exist with a running Rhino. The build agent has no headless Rhino, so
these were reasoned + statically reviewed, not executed.

**Verify:**
- **Bind failure shows an actionable reason:** occupy port 26929 with a *non-Cordyceps* process
  (e.g. `python3 -m http.server 26929`), then place the Cordyceps component on that port. Expected:
  a red **error bubble** on the component and a **Status** output reading *"Server: FAILED TO START"*
  with the actionable message (port in use → choose a different port). Before this change it showed a
  bare "NOT RUNNING". Then free the port / change the component's port and confirm it starts cleanly.
- **Clean shutdown drains in-flight work:** issue a slow MCP request (e.g. a tool call that takes a
  few seconds) and, while it's running, remove the component (or change its port). Expected: the
  in-flight request completes normally if it finishes within the shutdown budget; the operator log
  (`gh_inspect(action='log')` before removal, or Rhino command line) shows **no `NullReferenceException`**.
- **Teardown race does not NRE:** repeat the above with a request that outlives the shutdown budget.
  Expected: the request returns a structured *"MCP server is shutting down; the request was not
  processed"* result (or completes), **never** an unhandled `NullReferenceException` in the worker.
- **No listener/port leak:** add and remove the component several times on the same port. Expected:
  each add starts cleanly with no "port in use" error attributable to a leaked prior listener.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand bind (a port in use shows a reason on the component). Left for a person: it removes, moves or duplicates the bridge the harness talks through
- by hand teardown (removing the bridge under load drains cleanly, and leaks no port). Left for a person: it removes, moves or duplicates the bridge the harness talks through

## VRF-003 — Chunk 03 — Concurrency hygiene (command counter + snapshot store)

**Status:** pending
**Added:** 2026-06-21 (Chunk 03, solidity-hardening Stage 1)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** The thread-safe counter (`Core/CommandStats`) and its lost-increment
contract are unit-tested in CI, and the snapshot store is now a `ConcurrentDictionary` (BCL-guaranteed
thread-safety). What only a live Rhino confirms is the *integration*: that `RecordCommand` is driven
from concurrent HTTP worker threads and that the off-thread `snapshots` list path coexists with an
on-UI-thread snapshot write without error. The build agent has no headless Rhino.

**Verify:**
- **Counter is exact under load:** issue many MCP requests in quick succession (ideally a few in
  parallel), then read the Cordyceps component's "Commands received" Status line (and/or the `/health`
  endpoint's `commandCount`). Expected: the count equals the number of requests actually made — no
  undercount — and "Last command" reflects a real recent call.
- **Snapshot list is stable under concurrency:** create a snapshot (`gh_document(action='snapshot')`)
  and, around the same time, list snapshots (`gh_document(action='snapshots')`). Expected: listing
  returns the current set with no exception and no corrupt/partial entry, regardless of timing.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: snapshots
- passed, part by hand counter (the command count is exact under load). Left for a person: read the component's Status line and Last command

## VRF-004 — Chunk 1 (GHC-7X4B) — Slider params applied on `add`

**Status:** pending
**Added:** 2026-06-24 (Chunk 1, slider-add-params)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** The decision logic (`Core/SliderConfig` — which settings to apply, parsed
with InvariantCulture) is unit-tested in CI, but the host glue — applying the plan to a live
`GH_NumberSlider` after `doc.AddObject` (set range, then value so it isn't clamped to the old range,
then decimals) — only runs with a real Grasshopper document. The build agent has no headless Rhino.

**Verify:**
- **Add applies all four:** `gh_canvas(action='add', type='slider', min=0, max=100, value=50, decimals=2)`.
  Expected: the new slider on the canvas reads **0–100**, value **50**, **2** decimals — in a single
  call, no follow-up `action='config'`. Before this fix it landed at the default 0–1 / 0.5.
- **Range-before-value ordering:** add a slider with `min=10, max=20, value=15`. Expected value is
  **15**, not clamped to a stale 0–1 range.
- **Non-slider refused:** `gh_canvas(action='add', type='panel', ...)` (or any non-slider) with the
  same params present is refused with `code: unused_argument`, `unused` naming each setting given,
  and an error reading `'min', 'max', 'value', 'decimals' are not used when adding 'Panel'; …`;
  no panel is added. (The settings used to be ignored; VRF-046 made them a refusal.)
- **Parity with config:** a slider added with these params matches one added plain then `action='config'`-ed
  to the same values.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: all
- not run look: slider-look: needs a person; run without --auto-only in a terminal

## VRF-005 — Chunk 2 (GHS-3W9N) — `configure` preserves wires; partial-update semantics

**Status:** verified
**Added:** 2026-06-24 (Chunk 2, configure-wire-preservation)
**Where to verify:** Rhino 8 + Grasshopper with a C#/Python script component wired on both sides, MCP client connected.

**Why this needs a human:** The LCS diff (`Core/ParamSyncPlan` — keep/remove/insert by name) is
unit-tested in CI, but the host glue — reshaping live `IGH_Param` registration from the plan, carrying
existing wires across name-matched params, collecting removed-param wires into `lostConnections`, and
applying type hints + access — only exists with a running Grasshopper document.

**Verify:** (script component with inputs **and** outputs both wired)
- **Name-matched wires survive:** `configure` a side keeping a param's name. Expected: that param's
  wire is still connected after; no silent drop. Before this fix `configure` wiped **every** wire.
- **Partial update — omit a side:** `configure` passing only `inputs` (omit `outputs`). Expected:
  outputs **and their wires** are left untouched. Before this fix configuring inputs wiped outputs.
- **Explicit clear — `[]`:** `configure` passing `outputs=[]`. Expected: outputs cleared and their
  wires returned in `lostConnections`.
- **Rename reports + reconnects:** rename an input. Expected: its old wire appears in `lostConnections`
  with a `reconnectHint`, and that hint is directly usable with `gh_wire(action='connect')` to restore it.
- **Response shape matches `set`:** `lostConnections` + `reconnectHint` look identical to what `set` returns.

**Smoke run 2026-12-23** (Cordyceps 1.5.0+build20261223145418, darwin):
- passed: all

**Verified:** 2026-12-23

## VRF-007 — janitor-2026-07-02 Chunk 03 — six HIGH bug fixes (host-bound halves)

**Status:** pending
**Added:** 2026-07-02 (janitor-2026-07-02, Chunk 03)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** five of the six fixes are document/host-bound (Grasshopper lifecycle
events, LayerTable/RenderMaterial/PictureFrame behavior) and cannot run off the UI thread in a unit
test. Only the `ScriptParamDefs.TryParse` decision (BUG 2) is host-free and CI-tested.

**Verify:**
- **Server survives document close/reopen (BUG 1):** place the component, close the `.gh` file,
  reopen the same file. Expected: no "port in use by another Cordyceps component" error — the
  server restarts cleanly on the same port. Also tab-switch between two open GH documents and back;
  the server should stop on unload and restart on return.
- **configure rejects malformed JSON before mutating (BUG 2, host glue):** wire a script component,
  then `gh_script(action='configure', inputs='[{"name":"x"')` (broken JSON). Expected:
  `success:false, "Invalid inputs JSON: …"` and ALL existing params/wires intact.
- **preview/enable per-id errors (BUG 3):** `gh_canvas(action='preview', id='<bogus-guid>',
  enabled=false)`. Expected: `success:false` with a per-id error entry, not `success:true`.
- **layer_delete of the current layer (BUG 4):** make a layer current, add objects, delete it with
  `deleteObjects=false`. Expected: objects moved to a non-descendant destination (echoed as
  `movedToLayer`), current layer reassigned, layer actually deleted. Also: deleting the only layer
  errors with no side effects.
- **material_create applies PBR (BUG 5):** `material_create name='Chrome' color='#CCCCCC'
  metallic=1 roughness=0.05`, then `material_list`. Expected: the listed material shows
  metallic≈1, roughness≈0.05 (previously silently dropped); render preview looks metallic.
- **place_image failed replace keeps the old image (BUG 6):** `place_image` once, then
  `place_image replace=true` with a corrupt/unreadable image path. Expected: error returned AND the
  original picture frame still present.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: configure, preview, material, image
- passed, part by hand current-layer (deleting the current layer moves its objects). Left for a person: deleting the only layer: needs a model with one layer
- not run material-look: metal-look: needs a person; run without --auto-only in a terminal
- by hand reopen (the server survives close, reopen and a tab switch). Left for a person: it needs two definitions and a tab switch, which stops this bridge

## VRF-008 — janitor-2026-07-02 Chunks 04/05 — MEDIUM-sweep host-bound behavior changes

**Status:** pending
**Added:** 2026-07-02 (janitor-2026-07-02, Chunks 04–05; enqueued at close-out per cumulative Critic)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** Chunks 04/05 changed dozens of host-bound behaviors that unit tests
cannot reach. The pure decision halves (bool grammar, coercion, culture parsing, id echo,
SliderConfig.ValueInvalid, place_image path rule) are CI-tested; the host glue below is not.

**Verify (spot-check at least the starred items):**
- ★ **select safety:** bare `rhino_scene(action='select')` errors telling you to pass
  `type='all'`; `type='all'` selects everything; a locked object lands in `notSelectable`.
- ★ **disconnect existence check:** `gh_wire(action='disconnect')` on a wire that doesn't exist
  returns `success:false` with `currentSources` listing the real sources; a real wire disconnects.
- ★ **cluster-safe clear:** inside a cluster editor, `gh_document(action='clear')` preserves the
  cluster input/output hooks (reports `preservedClusterHooks`).
- ★ **nested layers:** `set_layer` / `place_image` with `layer='A::B::C'` creates the hierarchy;
  an ambiguous short name errors listing candidate full paths.
- **group protection:** `group_rename`/`group_color`/`group_remove` refuse the Cordyceps
  infrastructure group; `group_add` with a typo'd groupId errors instead of creating a new group.
- **bulk expire:** delete/enable/connect over multiple targets recompute ALL touched components
  (check inside a cluster, where NewSolution(false) only processes expired objects).
- **render wait:** `rhino_render(action='render', wait=30)` on a Shaded viewport errors
  immediately (no 30s stall); on Raytraced it waits and reports passes.
- **sun mode:** after using azimuth/altitude, a lat/long/dateTime call flips back to computed
  mode (`mode:"computed"`) and visibly moves the sun.
- **light validation:** `light_add` with `spotAngle=120` errors; `light_set` with a bad color
  string errors before mutating; stale light ids appear in `notFound`.
- **bulk notFound:** `rhino_scene(action='delete', ids='[<stale-guid>]')` returns success:false
  with the id in `notFound` (same for hide/show/set_layer/set_name/set_color).
- **JSON-RPC robustness:** an MCP client sending a string or large-integer request id gets a
  correct response (previously the response was destroyed after the tool ran); `Accept: */*`
  works (curl default).

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: select, disconnect, layers, light, notfound, jsonrpc
- passed, part by hand group (a typo'd group id makes no group). Left for a person: refusing the bridge's own group: group the bridge by hand
- passed, part by hand bulk (bulk actions recompute every target). Left for a person: the same inside a cluster editor
- passed, part by hand render-shaded (wait on a Shaded view fails at once). Left for a person: wait on a Raytraced view
- by hand clear (clear keeps cluster hooks). Left for a person: it needs a cluster open in its editor, which no tool can open
- by hand sun (a dateTime call returns the sun to computed mode). Left for a person: the harness could not put the sun back

## VRF-009 — reliability Chunk 03 — Stop() drain moved off the UI thread

**Status:** pending
**Added:** 2026-07-02 (feat/reliability-follow-through, Chunk 03)
**Where to verify:** live Rhino 8 + Grasshopper with an MCP client attached.

**Why this needs a human:** the fix removes a guaranteed ~2s Rhino UI stall when server teardown
overlaps an in-flight request (the old synchronous drain waited on handlers blocked in
`RhinoApp.InvokeAndWait` on the very thread doing the waiting). UI responsiveness and the
restart-while-draining path are host behavior no unit test can observe. Supersedes the
drain/teardown bullets of VRF-002 (the lifecycle otherwise unchanged).

**Verify:**
- **Teardown under load:** issue a slow tool call (e.g. a large `gh_canvas` bake or a script
  configure), and while it is in flight delete the Cordyceps component (or close the document).
  Rhino must NOT freeze for ~2 seconds; the debug log should show "Stopping MCP server..."
  immediately and "MCP server stopped" shortly after (the drain now finishes in the background —
  a WARN "still in flight after 2s; detaching" is acceptable only for genuinely wedged work).
- **Restart while draining:** with a request in flight, change the component's port input
  (old server stops, new one starts). The new port must bind and serve immediately; the old
  server's teardown completes in the background without errors in the log.
- **Clean idle teardown:** delete the component with no requests in flight — server stops
  cleanly, port is freed (re-placing the component on the same port works).

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand teardown (teardown under load does not freeze Rhino; restart while draining). Left for a person: it removes, moves or duplicates the bridge the harness talks through

## VRF-010 — reliability Chunk 05 — undo records around mutating Rhino actions

**Status:** pending
**Added:** 2026-07-02 (feat/reliability-follow-through, Chunk 05)
**Where to verify:** live Rhino 8 + Grasshopper with an MCP client attached.

**Why this needs a human:** `RhinoDoc.BeginUndoRecord`/`EndUndoRecord` grouping is host behavior
— no unit test can observe Rhino's undo stack. The API surface was verified by reflection
(api-notes-rhinocommon.md), but the actual grouping and record naming need eyes.

**Verify:**
- **Bulk undo as one step:** create ~10 objects, `rhino_scene(action='set_layer', ids=[all], layer='X')`,
  then a single Ctrl-Z in Rhino — ALL objects return to their original layers at once. Rhino's
  undo menu shows "Cordyceps set_layer".
- **layer_delete:** delete a layer with objects (moved to another layer) — one Ctrl-Z restores
  the layer and its objects together.
- **bake:** `gh_canvas(action='bake')` on a component producing many items — one Ctrl-Z removes
  every baked object.
- **Error path:** trigger a failing mutation (e.g. `set_layer` to a bogus layer) — no dangling
  open undo record afterward (subsequent manual edits undo normally, one at a time).
- **script action untouched:** `rhino_scene(action='script', ...)` undo behavior matches the
  native command's own record (not wrapped by Cordyceps).
- **Settings/environment undo actually records:** change render settings or the environment
  (`rhino_render(action='settings'/'env_set')`) and press Ctrl-Z — confirm Rhino's undo stack
  actually records these (the wrapper is in place, but whether RenderSettings/Sun/NamedView
  changes participate in document undo is unverified). If Rhino does NOT record them, soften
  the RenderingGuide "Undo Behavior" section and the rhino_render tool note accordingly.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- undetermined set_layer (one Undo command takes back a bulk set_layer): rhino-undo: _Undo sent through RunScript did not take back set_layer; press Cmd+Z by hand to tell whether the undo record or the scripted command is at fault. Left for a person: the same with the undo key, and the Undo menu's wording
- not run layer_delete, bake: rhino-undo: the check did not reach it: undetermined: _Undo sent through RunScript did not take back set_layer; press Cmd+Z by hand to tell whether the undo record or the scripted command is at fault
- by hand error (a failed action leaves no open undo record). Left for a person: it is seen in how later edits by hand undo
- by hand script (a scripted command keeps its own undo record). Left for a person: compare by hand
- by hand settings (whether render settings take part in undo). Left for a person: the harness does not change render settings

## VRF-006 — gitflow-release-refactor — `release.sh prep`/`publish` against the real services

**Status:** pending
**Added:** 2026-06-24 (gitflow-release-refactor, Chunk 02); corrected 2026-12-22 (release-followups)
**Where to verify:** the next release, from a maintainer's machine with `gh` authenticated, push
access, Rhino 8 and a Yak login.

**What `scripts/test-release.sh` covers, and needs no release:** it runs a copy of the script with
stubbed `git`, `gh`, `dotnet` and `yak`, locally and in CI.
- `prep`: the version bump in csproj and manifest and the CHANGELOG rename; fetch, commit, push of
  `develop`, then PR, in that order; no commit after a failed build and no PR after a failed push;
  refusal when `HEAD` is not `origin/develop`'s head; a dry run changes nothing.
- `publish`: build, yak package, tag, tag push, GitHub Release, Yak push, in that order, pushing
  only the tag; refusal off `main`, on a dirty tree, when `HEAD` is not `origin/main`'s head, on a
  version mismatch, a missing tool or login, or a tag naming another commit; every stop before the
  tag; a failed tag push, Release or asset step; re-running a partial publish; a dry run builds,
  tags and publishes nothing.

**Why this still needs a human:** the stubs do not show that the real `gh` and `yak` accept the
arguments they are given, or that GitHub and Yak do what the script assumes. The head check was
also run with real `git`, but only between local repositories. Windows (Git Bash) is not covered:
CI runs the tests on Linux.

**Verify (at the next release, `X.Y.Z`):**
1. On `develop`, `./scripts/release.sh prep --dry-run`; on `main`,
   `./scripts/release.sh publish --dry-run`. Each reports its branch is at origin's head and
   changes no tracked file.
2. `prep X.Y.Z` opens the `develop` → `main` PR with the CHANGELOG notes, `build-test` runs on it,
   and it merges only after that passes.
3. On `main` after the pull, `publish X.Y.Z` pushes the `vX.Y.Z` tag on that commit
   (`git ls-remote --tags origin vX.Y.Z 'vX.Y.Z^{}'`; the `^{}` line names the commit), creates the GitHub Release with `Cordyceps.gha`, and
   pushes to Yak.
4. `/releases/latest/download/Cordyceps.gha` serves the new asset, and `yak search cordyceps`
   reports `X.Y.Z`.
5. `develop` and `main` have identical trees, so the next `prep` needs no back-merge.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand release (release.sh prep and publish). Left for a person: it is a release, not a Rhino check

## VRF-011 — issues-2026-08-21 Chunk 04 — `gh_canvas(action='modifier')` data modifiers

**Status:** pending
**Added:** 2026-08-21 (issues-2026-08-21, Chunk 04 — GitHub issue #27)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the parse/plan half (`Core/DataModifiers`) is unit-tested in CI, but the
half that matters to a user is host-bound: whether setting `IGH_Param.DataMapping`/`Simplify`/`Reverse`
actually changes downstream tree structure, and whether Grasshopper renders the modifier icon on the
port. Neither can run without a live Rhino.

**Verify:**
- **Graft changes the data, not just the flag:** place a `Move` component, feed its Geometry input a
  list of N points and its Motion input a list of M vectors. Baseline output count is
  `max(N, M)` (index-matched). Then `gh_canvas(action='modifier', id=<move>, side='input',
  param='Geometry', mapping='graft')`. Expected: output becomes N branches of M items (N×M total),
  and the graft icon renders on the Geometry port.
- **Read mode round-trips:** call `action='modifier'` with only `id`/`side`/`param` — the returned
  `mapping` string must feed straight back in as a `mapping=` argument and be accepted.
- **`info` reports it:** `gh_canvas(action='info', id=<move>)` shows `modifiers` on every param, and
  the grafted port reports `"mapping": "graft"`. This is the observability half of the issue — an
  agent could not previously detect a modifier at all.
- **Partial update leaves the rest alone:** set `simplify=true` on a param that already has
  `mapping='graft'`; confirm the graft survives (omitted fields must not reset).
- **Free-floating params:** drop a bare `Param_Point` on the canvas and set a modifier on it directly
  (no component involved) — it is its own target, a separate code path from component ports.
- **Cluster safety:** repeat the graft inside a cluster editor and confirm the cluster's input hooks
  survive (the action uses `ExpireSolution(false)`; `true` is what historically orphans clusters).

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: graft, read, info, partial, free
- not run icon: graft-icon: needs a person; run without --auto-only in a terminal
- by hand cluster (the graft inside a cluster). Left for a person: it needs a cluster open in its editor, which no tool can open

## VRF-012 — issues-2026-08-21 Chunks 02/03 — solution safety, heartbeat, connection probe

**Status:** pending
**Added:** 2026-08-21 (issues-2026-08-21, Chunks 02-03 — GitHub issues #30, #29)
**Where to verify:** Rhino 8 + Grasshopper, Cordyceps placed, an MCP client connected, and a
definition containing a deliberately slow script component (~60s per solve).

**Why this needs a human:** the state model and staleness classification are unit-tested in CI, but
every claim that matters is host-bound — whether the modal dialog still appears, whether the
heartbeat actually reflects a wedged UI thread, and whether the probe really answers while Rhino is
blocked. None of it can run without a live Rhino.

**Verify:**
- **The modal no longer appears (the core fix):** start a long solve, then issue several MCP calls
  during it (any tool — the old refresh fired on every call, not just `recompute`). Expected: no
  "The 'Cordyceps (MCP)' object expired during a solution" dialog, and the canvas keeps solving.
- **The probe answers while the UI thread is blocked:** during that same solve, call
  `gh_inspect(action='connection')`. Expected: a prompt reply with `solving: true` and a plausible
  `solving_since` — NOT a timeout. This is the whole point of the chunk; if it hangs, the path is
  marshaling somewhere it must not.
- **Busy recompute is refused, not queued:** during the solve, `gh_document(action='recompute')`
  must return `success:false` with `solving:true`, and must NOT trigger a second solve afterwards.
- **Heartbeat cadence and recovery:** with the canvas idle, `connection` should report the UI thread
  responsive. Then block the UI thread (an infinite-loop script) and confirm it flips to blocked
  within a few seconds — and, critically, that it returns to healthy after the block clears rather
  than latching (a dropped stamp must expire, not freeze the heartbeat forever).
- **Multi-document reporting:** open two definitions, put the bridge in one, start a long solve in
  the OTHER. Expected: the solve is still recorded (documents share one UI thread, so a solve in a
  bridge-less document must not read as "UI blocked, nothing solving"), and `solving_document` names
  the solving one distinctly from the document the call acted on.
- **Our own long operations must NOT read as a modal dialog:** with no solve running, issue a
  deliberately slow document-touching call (a large bake, `capture_views`, or a save of a heavy
  definition) that runs well past the staleness window. During it, call
  `gh_inspect(action='connection')` from a second client. Expected: `ui` reports blocked (honest —
  the thread really is busy) but `modal_inferred` is **false**, and the hint names a Cordyceps
  operation rather than telling the caller to fetch a human. Then confirm `recompute` is refused
  for the solving/blocked reason and NOT with a modal explanation. A `modal_inferred: true` here
  is the regression this bullet exists to catch: tool bodies run on the UI thread, so they starve
  the heartbeat exactly as a dialog does.
- **Known limitation to confirm, not a bug:** `modal_inferred` will NOT fire for the #30 dialog
  itself, because that dialog appears *inside* a solve, so the solve never ends and it classifies as
  "busy solving". Confirm the inference does fire for an ordinary modal raised outside a solve
  (e.g. a save dialog).
- **Status block on every response:** confirm each tool result carries the compact `status` object
  and that it names the document actually acted on.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: probe, busy, status-block
- passed, part by hand recovers (the heartbeat recovers after a solve). Left for a person: an endless script: it needs a wedged Rhino, which ends in a forced restart
- not run dialog: no-dialog: needs a person; run without --auto-only in a terminal
- by hand documents (a solve in another document is reported). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand own-work (a long call of ours is not read as a dialog). Left for a person: it needs a definition heavy enough to hold the UI for 5 s
- by hand modal (an ordinary dialog is inferred). Left for a person: open a Save dialog by hand and call connection
- noted by solve-busy: an outline sent 3.1s into the solve, while the UI read as responsive, answered after 12.3s with success=True

## VRF-013 — issues-2026-08-21 Chunk 05 — script source write cascade

**Status:** pending
**Added:** 2026-08-21 (issues-2026-08-21, Chunk 05 — GitHub issue #28)
**Where to verify:** Rhino 8 + Grasshopper with a stock Script component and a GhPython component.

**Why this needs a human:** the cascade's decision logic is unit-tested against fakes, but which
branch a REAL Rhino 8 script component takes is only observable live.

**Verify:**
- **Rhino 8 still uses `SetSource`:** `gh_script(action='set')` on a stock Script component, with
  DebugLevel at Info. The `WriteScriptSource: source set on X via SetSourceMethod` log line must
  name the `SetSource` path. If it names the `Code` fallback instead, the `SetSource` overload
  selection is wrong for this host and silently degraded — this is the specific risk worth checking.
- **Language directive survives:** set a Python body without a `#!` line and confirm the component
  still solves (no "Can not determine input code language").
- **Visible code input is actionable:** wire a string into a script component's code parameter so
  the code input becomes visible, then `set`. Expected: a specific error naming the visible code
  input — not an opaque `InvalidOperationException`, and no partial write.
- **`IsScriptComponent` widening did not false-positive:** confirm ordinary non-script components
  are still rejected by `gh_script` (the gate now also accepts any component with a public writable
  `string Code` property).

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: cascade, directive, gate
- by hand visible (a visible code input gives a clear error). Left for a person: show the component's code input by hand first
- noted by script-set: first writes took 0.1s (C# Script), 0.0s (Maths/Python 3 Script), 0.0s (Maths/Script)

## VRF-014 — script-recompile-on-set Chunks 01–03 — the write actually recompiles (issue #33)

**Status:** pending
**Added:** 2026-08-27 (script-recompile-on-set, shipped for verification as `v1.5.0-rc.2`)
**Where to verify:** Rhino 8 + Grasshopper, `v1.5.0-rc.2` installed, an MCP client connected.

**Why this needs a human:** the whole fix is a conversation with a live Rhino script component.
`Core/ScriptProgram` is unit-tested against fakes that reproduce the real shapes (explicit
`IScriptObject` implementation, overloaded `ReBuild`, a `Code` whose public `Text` is a container
and whose string `Text` is on `ICode`), which proves the reflection resolves — but no fake can prove
that Rhino's own `Expire()`/`ReBuild()` make the *next solve* run the new program. The build agent
has no headless Rhino; this was read out of the decompiled 8.32 assemblies and statically reasoned,
not executed. The reporter's stale program was never reproduced here.

**Verify:**
- **The reported repro, on the canvas:** fresh C# Script component → `gh_script(action='set')` with
  unmistakable output → a Panel on the output shows the new values. Ground truth on the canvas, not
  through the outputs API.
- **The response tells the truth:** that same call returns `rebuilt: true`, and `verified: true`
  when the program read back matches. A `verified: false` should come with a `runningSource` that
  differs only in the `RunScript` signature (SDK-mode C#) — anything else is a real finding.
- **Python 3 Script components** behave the same as C# ones.
- **Cluster safety (the regression risk):** set script source on a component *inside* a cluster
  editor. The cluster's input hooks must survive and the editor must stay attached — the rebuild
  hooks were chosen because they never call `ExpireSolution(true)`/`NewSolution`, which is what
  corrupted clusters before v1.4.6.
- **Latency:** `set` now compiles inline, so the first script write of a session can take
  noticeably longer. Confirm it is seconds, not minutes — a compile over ~30s would get concurrent
  requests refused with "Rhino did not start this call within 30 s: another Cordyceps operation …".
- **Version reporting (Chunk 03):** the MCP `initialize` response reports
  `1.5.0-rc.2+build<stamp>`, not `1.5.0.0`. This is what lets a tester prove which build they are on.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: csharp, truth, python, latency, version
- by hand cluster (the same inside a cluster). Left for a person: it needs a cluster open in its editor, which no tool can open
- noted by version: serverInfo.version: 1.5.0+build20261224195122
- noted by script-set: first writes took 0.1s (C# Script), 0.0s (Maths/Python 3 Script), 0.0s (Maths/Script)

## VRF-015 — param-spec Chunk 1 — an out-of-range index refuses instead of wiring the wrong port

**Status:** verified
**Added:** 2026-09-07 (param-spec, BRO-3)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** `Core/ParamSpecLookup` is unit-tested in CI, but the glue that reads
`comp.Params.Input/Output` and indexes back into the live list needs real `IGH_Param` objects, which
the test project cannot load. The behaviour that used to be wrong — the *wire actually created* —
only exists in a running document.

**Verify:**

1. Place a component with exactly two inputs whose second input's name contains a digit — a variable-
   parameter component whose ports Grasshopper auto-numbers is the natural case (a fresh Merge has
   `Data 1` and `Data 2`), or add a second input with
   `gh_canvas(action='zoomable', id='...', side='input', operation='add')`. Run step 2 before step 3:
   wiring a Merge's last input makes Grasshopper add another one.
2. `gh_wire(action='connect', sourceId=..., targetId=..., targetParam='2')`.
   Expect `success: false`, an error reading `Target: Parameter index 2 is out of range for the input
   side (0-1). Available: ...`, and **no new wire on the canvas**.
3. `gh_wire(action='connect', ..., targetParam='1')` connects to the second port (by position, not by
   the digit in its name). On a Merge this wires its last input, and Grasshopper then adds a third
   (`Data 3`) by itself, so the input side now has three ports.
4. `gh_wire(action='disconnect', ..., sourceParam='', targetParam='0')` now reports
   `Source: 'sourceParam' is required for a component — …` instead of silently disconnecting port 0.
5. `gh_canvas(action='modifier', id='...', side='input', param='<the input count now>')` (re-read the
   count with `info` first: `'3'` on a Merge after step 3, `'2'` on a component that did not grow)
   still reports the same out-of-range message it did before this change (unchanged behaviour, now
   from the shared rule). `param='2'` on a grown Merge names the real `Data 3` and succeeds.

**Smoke run 2026-12-23** (Cordyceps 1.5.0+build20261223145418, darwin):
- passed: all

**Verified:** 2026-12-23

## VRF-016 — strict-inputs Chunk 01 — every Cordyceps component is protected infrastructure

**Status:** pending
**Added:** 2026-11-09 (strict-inputs, #88)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected.

**Why this needs a human:** `Core/InfrastructureIds` is unit-tested, but the adapter that gathers
each bridge's wired neighbours through `Attributes.GetTopLevel.DocObject` needs live objects.

**Verify:**

1. Place two Cordyceps components on one canvas (the second on a different port). Wire a slider or
   panel into each, and put a group around one of them.
2. `gh_canvas(action='list')` shows neither component, neither wired neighbour, nor the group.
3. `gh_canvas(action='delete', id=<second component's id>)` is refused as protected.
4. `gh_document(action='clear')` leaves both components, their neighbours and the group in place.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand all (two bridges, their neighbours and group are protected). Left for a person: a second bridge would be protected from cleanup too

## VRF-017 — strict-inputs Chunk 02 — unknown tool arguments are an error

**Status:** pending
**Added:** 2026-11-09 (strict-inputs, #89)
**Where to verify:** any MCP client connected to a running Cordyceps.

**Why this needs a human:** `Core/ToolArgumentBinder` is unit-tested, but that a real client
receives the error as a tool result (`isError: true`) rather than a protocol failure, and still
sends its ordinary calls unchanged, only shows over a live connection.

**Verify:**

1. `gh_wire(action='list', sourceid='x')` returns `Unknown argument: 'sourceid' (did you mean
   'sourceId'?). Valid parameters: …` (singular: one unknown name) and nothing runs. With two
   unknown names, e.g. `sourceid='x', targetid='y'`, it returns `Unknown arguments: 'sourceid'
   (did you mean 'sourceId'?), 'targetid' (did you mean 'targetId'?). Valid parameters: …`.
2. An ordinary call from the client in use (Claude Code, Claude Desktop through `mcp-remote`)
   still works — the client is not adding arguments of its own that are now refused.
3. A call with no arguments object at all (`gh_inspect` with only `action`) still works.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 3
- by hand 2 (the client in use still works). Left for a person: call any tool from that client

## VRF-018 — strict-inputs Chunk 03 — component types and ports resolve strictly

**Status:** verified
**Added:** 2026-11-09 (strict-inputs, #90)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** `Core/Naming/TypeNameRule` and `Core/ParamSpecLookup` are unit-tested
against a test catalog. Which names are unique in a real install, whether the five pinned GUIDs
match the installed built-ins, and that nothing lands on the canvas after a refusal need a live host.

**Verify:**

1. `gh_canvas(action='add', type=…)` succeeds for each of: `Number Slider` (range 0..1, value 0.5),
   `slider` with `min=0, max=100, value=50`, `Panel`, `python`, `c#`, `csharp Script`, `filter`,
   `Merge` (created, not ambiguous), `Curve/Circle`, `Circle (Curve)`, `Curve/Primitive/Circle`,
   `Center Box`, `Curve/Interpolate`, `Transform/Rotate`.
2. `type='Circle'` returns `code: ambiguous_name` listing a Curve component and a Params parameter,
   each with a `use` spelling, and **nothing is added to the canvas**.
3. `type='Cull'` returns `code: unknown_type` with Cull Pattern among the suggestions; nothing added.
4. `type='Kangaroo2/Goals-Pt/Anchor'` without Kangaroo returns `code: unknown_category`. A random
   GUID returns `guid_not_installed`; a real component GUID creates it.
5. The pinned names create the pinned GUIDs: `Panel` (59e0b89a-…), `Number Slider` (57da07bd-…),
   `C# Script` (b6ba1144-…), `Python 3 Script` (719467e6-…, the dedicated component) and
   `Stream Filter` (eeafc956-…, Sets/Tree). `Maths/Script` creates the unified **Script** component
   (c9b2d725-…). A pin whose GUID is not installed falls back to the ordinary rule silently, and a
   pin whose GUID is installed as a differently named type creates that type silently, so check the
   created object's type and GUID, not only that something was created.
6. `gh_wire(action='connect')` from a slider to a Circle: `targetParam='R'`, `'radius'` and `'1'`
   connect; `'Rad'` is refused with `Did you mean 'R' …` and **no wire is created**.
7. On Cull Pattern, `targetParam='Pattern'` is refused with the suggestion `'P'`.
   `gh_canvas(action='modifier')` with a partial `param` is refused the same way.
8. `gh_inspect(action='docs', component='Curve/Circle')` works; `component='Circle'` returns the
   ambiguity payload. `gh://component/Curve/Circle` and `gh://component/Number%20Slider` render.
9. The names the corrected guide tables rely on resolve with `add`: Revolution, Cylinder, Sphere,
   Solid Union, Mirror, Scale, Range, Length, Area, Distance, Repeat Data, Boolean Toggle, Center
   Box, Cull Pattern, Merge, Addition, `Curve/Circle`, `Curve/Interpolate`, `Transform/Rotate`.
   Plain `Rotate` is ambiguous (Vector/Vector and Transform/Euclidean).
10. Adding a type whose only match is deprecated returns `deprecated: true` and a `warning`.
11. Every shorthand alias creates the type listed (check the created object's type and category,
    not only success): `c#`, `csharp`, `csharp script` → C# Script; `python`, `python script`,
    `ghpython` → Python 3 Script (see item 5); `plane`, `xyplane`, `xy` → XY Plane; `xzplane`, `xz`
    → XZ Plane; `yzplane`, `yz` → YZ Plane (all Vector/Plane); `cube` → Box (Params/Geometry);
    `rect` → Params/Rectangle; `circ` → Params/Circle; `ln` → Params/Line; `cyl` → Cylinder
    (Surface/Primitive); `pt` → Point, `crv` → Curve (Params/Geometry); `num` → Number, `int` →
    Integer, `bool` → Boolean, `str` and `string` → Text (Params/Primitive); `slider`,
    `numberslider` → Number Slider; `filter`, `streamfilter` → Stream Filter.
12. `Knowledge/Patterns/GridArray.md`: `type='Rectangular'` creates the Vector/Grid component, and
    from an XY Plane, sliders and the grid, `targetParam` values `Plane`, `Extent X`, `Extent Y`,
    `Size X`, `Size Y` (and nicknames `P`, `Ex`, `Ey`, `Sx`, `Sy`) connect; `type='Hexagonal'`
    resolves. Option B: `Series` (`Start`, `Step`, `Count`), `Cross Reference` (`A`, `B`) and
    `Construct Point` (`X`, `Y`, `Z`) resolve and those ports connect.

13. `gh_canvas(action='search')` and `add` agree on deprecation: pick a name with a deprecated twin
    (`Merge`, `Addition`, `Mirror`), search for it, and confirm every result `add` passes over is
    marked `deprecated: true` in the search results.

**Evidence gathered 2026-11-09 against the installed v1.5.0** (read-only `gh_canvas(action='search')`,
`gh_inspect(action='docs')` and `gh://component/{name}`; this proves the names exist and how many
current types carry each in this install, not that the new code resolves them — items 1-13 still
need running on a build of this branch). Search's `deprecated` flag in v1.5.0 omits the
`OBSOLETE`-class-name test that `add` uses, so these counts are upper bounds for "current".
- Exactly one current type: C# Script (b6ba1144-…, the pinned GUID), Python 3 Script
  (719467e6-…), Script (c9b2d725-…), Stream Filter (eeafc956-…), Panel, Number Slider (both the
  pinned GUIDs), XY/XZ/YZ Plane, Box, Cylinder, Point, Curve, Number, Integer, Boolean, Text,
  Revolution, Sphere, Solid Union, Mirror, Scale, Range, Length, Area, Distance, Repeat Data,
  Boolean Toggle, Center Box, Cull Pattern, Merge, Addition, Interpolate, Arc, Rectangular,
  Hexagonal, Series, Cross Reference, Construct Point, Plane Normal.
- Two current types, a component and a parameter: Rectangle, Circle, Line (hence the qualified
  `rect`/`circ`/`ln` targets). `Rotate`: two components (Vector/Vector, Transform/Euclidean).
- Not a type: `Rectangular Grid` (the component is `Rectangular`), `Hexagonal Grid`.
- Ports confirmed by name and nickname: Rectangular and Hexagonal (`Plane`, `Size X`/`Size`,
  `Extent X`, `Extent Y`), Circle (`Plane` P, `Radius` R), Cull Pattern (`Cull Pattern` P), Series,
  Cross Reference (`List (A)` A, `List (B)` B), Construct Point (`X coordinate` X …), XY Plane
  (`Origin`), Plane Normal (`Origin`, `Z-Axis`), Move (`Geometry`, `Motion`), Transform/Rotate
  (`Geometry`, `Angle`, `Plane`), Scale (`Geometry`, `Center`, `Factor`), Mirror (`Geometry`,
  `Plane`).

**Smoke run 2026-12-23** (Cordyceps 1.5.0+build20261223145418, darwin):
- passed: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13

**Verified:** 2026-12-23

## VRF-019 — canvas-read Chunks 01, 02 and 06 — canvas objects resolve by GUID, prefix or nickname; removal actions refuse default nicknames

**Status:** pending
**Added:** 2026-11-09 (canvas-read)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** `Core/Canvas/ObjectResolver` and `Core/IdBatch` are unit-tested against
host-free snapshots, but `Core/Canvas/CanvasReader` (the only code that reads a `GH_Document` into
a snapshot) and the wiring of every id site through `ToolHelpers` need live objects. Which
nicknames count as defaults (and whether a new group's name really is `Group`), how nested groups
appear in `GH_Group.ObjectIDs`, and what a locked object reports are facts of the running host.

**Canvas for the checks:** a Circle renamed `C1`, two Point parameters left at their default
nickname `Pt`, a Number Slider renamed `R`, a group `POSTS` around `C1`, a Value List, and a C#
Script component. A fresh Circle is nicknamed `Circle` or `Cir` depending on Grasshopper's Draw Full Names
display setting; both count as default, so use whichever the canvas shows wherever these steps
say `Circle`. Steps 26-32 add a Circle left at its default nickname `Circle` (the only object
carrying it) and a group made with Ctrl+G; nothing before them depends on either.

**Verify:**

1. `gh_canvas(action='info', id='R')` returns the slider; `id='<first 8 hex of its GUID>'` returns
   the same object.
2. `gh_canvas(action='info', id='Pt')` fails with
   `'Pt' is the nickname of 2 objects: … Point, … Point; name one by its id` with both ids.
   `gh_canvas(action='delete', id='Pt')` deletes nothing; its error reads
   `'Pt' is the default nickname of 2 objects: … Point, … Point. A default nickname never selects
   what this action removes; pass one of these ids`.
3. `gh_canvas(action='delete', ids='["R","nope"]')`: R is deleted, the `nope` entry carries
   `No object named 'nope'.`, overall `success` is false. (Re-create R for the later steps.)
4. `delete ids='["R","<R full GUID>"]'` deletes once; the second entry has
   `note: "same object as entry 0"` and `success: true`. (Re-create R.)
5. `gh_canvas(action='move', moves='[{"id":"R","x":0,"y":0},{"id":"bad","x":1,"y":1}]')`: R moves,
   the `bad` entry fails with `No object named 'bad'.`
6. `move` with the Cordyceps component's GUID returns `Component not found: {guid}`; no response
   in these checks contains the word `Protected`.
7. `gh_canvas(action='preview', ids='["C1"]', enabled='false')` hides C1's preview;
   `gh_canvas(action='enable', ids='["C1"]', enabled='false')` locks C1 (re-enable it after).
8. `gh_wire(action='connect', connections='[{"sourceId":"R","targetId":"C1","targetParam":"R"},{"sourceId":"x","targetId":"C1"}]')`:
   the first wire is added, the second entry reads `Source: No object named 'x'. Did you mean 'R'?` (on this canvas the
   one-letter id 'x' is within two edits of the slider `R`; `NameSuggestions.Closest` allows two
   edits for short text), `success` is false. For the no-suggestion text, use a long unlike id
   such as `no_such_object_here`: the entry then reads `Source: No object named 'no_such_object_here'.`
9. `gh_wire(action='list', componentId='nope')` is an error (it used to return an empty list).
10. `gh_wire(action='disconnect', sourceId='R', sourceParam='0', targetId='C1', targetParam='R')`
    removes the wire, resolving both ends by nickname.
11. `gh_canvas(action='group_create', name='G', ids='["R","nope"]')` creates no group; the error
    starts `Nothing was changed: 1 of 2 ids did not resolve. ids[1] 'nope': …`.
12. `gh_canvas(action='group_add', id='POSTS', ids='["R"]')` adds R to POSTS;
    `group_add id='POSTS', ids='["<POSTS full GUID>"]'` is refused with
    `… is the group itself; a group cannot contain itself`.
13. `gh_canvas(action='group_remove', id='POSTS', ids='["<a Pt GUID>"]')` returns that GUID in
    `notMembers`.
14. `gh_canvas(action='group_move', id='posts', dx=10, dy=0)` fails with
    `No group named 'posts'. Did you mean 'POSTS'?`; `id='POSTS'` moves it.
15. `gh_canvas(action='list', group='POS')` fails; `group='POSTS'` lists its members; a
    component's GUID reads `Object is not a group: …`.
16. `gh_canvas(action='info', id='POSTS')` fails with `… 'POSTS' is a group; group actions take its
    name, and delete, move, rename, info, bounds and zoom take its id (…).`
17. `group_rename`, `group_color` and `group_delete` work with `id='POSTS'` (in that order, renaming
    back before deleting). This deletes POSTS, so it comes after every other step that needs it.
18. `gh_script(action='get', id='<script nickname>')` resolves the script by nickname.
19. `gh_canvas(action='info', id='MCP')` (the bridge component is named "Cordyceps" but its
    nickname is `MCP`, and the resolver matches nicknames only) returns `No object named 'MCP'.`,
    possibly followed by `Did you mean 'C1'?` (two edits away). A leak would be any response that
    returns an object, suggests `MCP`, or says the object is protected or exists.
20. `get`, `set`, `config`, `gh_inspect(action='outputs')` and `gh_inspect(action='geometry')`
    called with a nickname return the full GUID in `id`.
21. `gh_canvas(action='config', id='<the value list>', items='null')` is an error and the list keeps
    its items.
22. (Run before step 17, while POSTS still exists.) A group's GUID on `gh_wire(action='list')`, `gh_inspect(action='outputs')` and
    `gh_canvas(action='get')` is refused (`… is a group; this action works on components and
    parameters, not groups`). `gh_canvas(action='move')` with POSTS's GUID is refused too, with
    `code: wrong_kind` and `… is a group; Grasshopper draws it around its members, so it has no
    position to set. …` in `results[0]` (a failed move reports in its entry, not in a top-level
    `error`); `group_move` moves its members (VRF-046 step 5).
    For `delete`, make a throwaway group around one Pt (`group_create name='TMP'`) and delete it by
    its GUID: the group goes. (Deleting POSTS here would leave step 17 nothing to act on.)
23. `gh_canvas(action='move', moves='[{"id":"R","x":0,"y":0},{"id":"<R short id>","x":50,"y":50}]')`:
    R moves to 0,0, the second entry fails with `same object as entry 0: give one position per
    object`, and `success` is false.
24. Give an object a date-shaped nickname (`2026-01-01T00:00:00`) and pass it in `moves`, in
    `connections` and in `outline group='["…"]'` (for a group so named): each resolves it.
25. `gh_inspect(action='disconnected')` on a component that has both a missing input and a warning
    lists the missing input, as it did before this branch.

Removal actions and default nicknames (Chunk 06). Add a Circle and leave its nickname `Circle`; it
must be the only object carrying that nickname (C1 is renamed). `<id>` below is the id the error
prints.

26. Ordinary actions still take a unique default nickname: `gh_canvas(action='info', id='Circle')`,
    `gh_canvas(action='move', moves='[{"id":"Circle","x":600,"y":0}]')` and
    `gh_wire(action='connect', sourceId='R', targetId='Circle', targetParam='R')` each act on the
    new Circle.
27. `gh_wire(action='disconnect', sourceId='R', sourceParam='0', targetId='Circle', targetParam='R')`
    removes nothing; the error reads `Target: 'Circle' is the default nickname of <id> Circle, which
    every new Circle gets, so it never selects what this action removes. Pass id '<id>', or name it
    first with gh_canvas(action='rename', id='<id>', nickname='NEW') and pass that name`. The same
    call with `targetId='<id>'` removes the wire.
28. Reconnect R to the Circle. `gh_wire(action='clear', id='Circle')` is refused with the same text
    (no `Target:` prefix) and the wire stays; `clear id='<id>'` (the 8+ hex prefix) clears it.
    Reconnect, and `clear id='<the Circle's full GUID>'` clears it too.
29. `gh_canvas(action='delete', id='Circl')` reads `No object named 'Circl'.` with no
    `Did you mean 'Circle'?`, while `info id='Circl'` does suggest `'Circle'`.
    `delete id='Circle'` deletes nothing and gives the refusal text above; `delete id='<id>'`
    deletes the Circle.
30. Add a Circle and `gh_canvas(action='rename', id='Circle', nickname='C2')` (rename is not a
    removal, so the default nickname resolves); `delete id='C2'` deletes it.
31. Add a Circle renamed `C3` and another left at `Circle`. `delete ids='["C3","Circle"]'`
    deletes C3; the `Circle` entry fails with the refusal text and overall `success` is false. (C3
    rather than C1, which VRF-020 step 11 still needs.)
32. Select the remaining Circle and the Value List and press Ctrl+G.
    `gh_canvas(action='group_list')` reports the new group's name: record it, and it should read
    `Group` (the resolver assumes exactly that). `gh_canvas(action='outline')` prints this group by
    its id, not by `Group`. `group_delete id='Group'` is refused with `'Group' is the default name of
    group <id>, which every new group gets, so it never selects what this action removes. Pass id
    '<id>', or name the group first with gh_canvas(action='group_rename', id='<id>', name='NEW') and
    pass that name`; `group_delete id='<id>'` deletes the group.

Reader facts only a live session confirms (check them while doing the outline checks in VRF-021):
- Default-nickname flags are right across installed types (judged against the proxy's
  `Desc.NickName` and the object's `Name`): a default-nicknamed object prints as its short id in
  outline, a renamed one as its nickname, and `delete` refuses the default nickname and accepts
  the renamed one.
- A group nested in a group appears as a group id inside `GH_Group.ObjectIDs`, and a group with two
  parents reads correctly.
- `Phase` and `Locked` of a locked object; which objects implement `IGH_PreviewObject.Hidden`.
- `SolutionState == GH_ProcessStep.Aborted` after an aborted solve; which of `doc.Enabled` and
  `GH_Document.EnableSolutions` each solver-off route sets (the canvas solver-lock button, and
  `gh_document(action='solver', enabled=false)`).
- `Attributes.GetTopLevel.DocObject` on a source gives the owning component, and
  `Params.Output.IndexOf(source)` the right output index (never -1 for a component-owned source).
- `GH_Group.Attributes.Bounds` gives a usable position before the canvas has painted.
- A slider's value, minimum and maximum come out as invariant text under a comma-decimal locale.
- A free-floating parameter rests at Computed after a solve.
- No parameter has `HasInputGrip` false while holding sources.
- `GH_BooleanToggle.Value` (not in the SDK XML) reads the toggle state.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31
- passed, part by hand 6 (step 6). Left for a person: move the bridge by its own GUID, which no tool reveals
- not run 32: hand-made-group: needs a person; run without --auto-only in a terminal
- by hand reader (the reader facts). Left for a person: several need a comma-decimal locale, an unpainted canvas or a debugger

## VRF-020 — canvas-read Chunk 03 — gh_inspect tree reads a data tree's shape

**Status:** pending
**Added:** 2026-11-09 (canvas-read)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** `Core/DataTrees/TreeSummary`, `TreeAlignment`, `TreeRequest` and
`TreeStatusText` are unit-tested on hand-built branches. Reading `IGH_Structure` through
`Core/DataTrees/DataTreeReader`, and whether an input's `VolatileData` holds the tree after its
modifiers, need a running solve.

**Verify:**

1. Feed a Series of 10 into a Number parameter and graft it. Series is item-access, so its list sits
   on `{0;0}`, and the graft puts each item one level below:
   `gh_inspect(action='tree', id='<param>')` shows `paths: ["{0;0;0}..{0;0;9}: 1 each"]` and the note
   `one item per branch (grafted shape)`. Flatten instead: one branch, `{0}: 10`. A Partition List
   of size 3 on the 10 items shows `perBranch: {min: 1, max: 3}`.
2. Graft input B of a component and read `tree id='<component>', side='input'`: B's tree shows the
   grafted paths, one branch per item. An input param's `VolatileData` is the tree after its own
   modifier (read in the decompiled Rhino 8 runtime; this step confirms it live).
3. Turn the solver off via `gh_document(action='solver', enabled=false)`, then via the canvas
   solver-lock button, then both: `solver` reads `off: this document's solver is disabled`,
   `off: Grasshopper's solver is disabled`, or the combined text, matching the route used.
4. `limit=100` returns exactly 100 path groups on a tree with more (the rest counted in
   `morePathGroups`); `limit=0` gives the default 20; `limit=-1` is an error for `tree` and for
   `log`, and `gh_inspect(action='log', limit=-1, clear='true')` does not clear the log.
5. Null items are counted in `nulls` and in `items`; an invalid curve is counted in `invalid`.
6. `IGH_Structure.get_Branch(int)` and `get_Path(int)` (not in the SDK XML) behave as indexers:
   paths and counts match a Panel on the same output.
7. A locked owner gives `solved: false` with the locked note; a failed owner the failed note; an
   owner expired but not yet solved the "not computed" note.
8. With several warnings on the owner, `message` shows the first as Grasshopper lists it, with
   `(+K more)`.
9. `tree id='<a group's id>'` is an error ending `is a group; tree reads components and
   parameters`; a slider's tree reads `side: "parameter"`.
10. Two inputs of one component with 3 and 12 branches: `side='input'` without `param` gives
    `inputs don't line up: A has 3 branches, B has 12 branches` once, on the first multi-branch tree.
11. `tree ids='["R","C1"]'` (the VRF-019 canvas) returns two trees; `object` is each nickname and
    `id` the full GUID.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 2, 3, 4, 9, 10, 11
- passed, part by hand 7 (a locked owner says so). Left for a person: a failed and an expired owner's notes
- not run 3-lock: lock-solver: needs a person; run without --auto-only in a terminal
- by hand 5 (null and invalid items are counted). Left for a person: feed a null and an invalid curve by hand
- by hand 6 (paths and counts match the data). Left for a person: compare one tree with a Panel by eye
- by hand 8 (several warnings show (+K more)). Left for a person: it needs a component that raises several
- noted by trees: input B's tree, read after its graft: ['{0;0;0}..{0;0;9}: 1 each'] (10 branches)

## VRF-021 — canvas-read Chunks 04 and 07 — gh_canvas outline, and status over the same objects

**Status:** pending
**Added:** 2026-11-09 (canvas-read)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** `Core/Canvas/OutlineView` is pinned by golden tests over host-free
snapshots. Whether real definitions read well, whether every printed name resolves against the
live document, and whether `status` reads parameter objects (sliders, panels, free parameters) as
outline does need real files and real runtime messages.

**Verify:**

1. `gh_canvas(action='outline')` on a real grouped definition, on a messy ungrouped one (it shows
   `networks` and `unconnected` instead of `groups`), and on a document with a cluster: each reads
   as a fair summary, and `summary` has its eight counts in order.
2. Compare the response size with `gh_canvas(action='list')` + `gh_wire(action='list')` +
   `gh_canvas(action='group_list')` on the same file, and record both numbers.
3. Every object, control and problem line starts `NAME · Type` (`COUNT · Number Slider = …`,
   `SUM · Addition [MATHS] · error: …`), and a child group's line in group detail reads
   `NAME · group · …`. Paste every printed name (the text before a line's first ` · `, `[tags]`, `→`
   destinations, the group detail `id`) into `gh_canvas(action='info', id=…)` or a `group_*`
   action, and every port token before `←` into `gh_wire(action='validate')` as `targetParam`: each
   resolves to the object or port it labels. On a scratch copy of the file, a printed name passed
   to `delete` or `group_delete` is never refused as a default name.
4. Turn the solver off both ways: counts read `N stale`, `solver` names the route, and `note` reads
   `counts are from the last solution and may be out of date`.
5. Lock a component: its counts read `disabled`, it is listed under `disabled`, and its `Phase` is
   not Computed.
6. Expire an object without solving (solver off, then change a slider), then, with the solver ON
   (while an expired object is still waiting, for example during a slow solve): does its `Phase`
   leave Computed? If it does, the summary's `not solved` count includes it and
   `gh_inspect(action='tree', id=…)` on it reads `solved: false`. (With the solver off outline
   prints `N stale` for every object, so that count cannot answer this.)
7. Hide an object's preview: `preview off` appears on its group-detail line and in `summary`.
8. Nest a group in a group: the parent's line says `contains: CHILD (n objects)` and
   `outline group='CHILD'` has a summary ending `inside PARENT`.
9. Draw a highlight group over objects already in module groups: both tags appear and each group
   line carries `shares K objects with …`.
10. Default-nickname detection across installed types (see VRF-019's reader facts).
11. Under a comma-decimal OS locale, slider values and ranges print with `.` (`0.5 (0..1)`).
12. An unwired panel shows its text (`NOTE = "read me"`); a wired panel shows none.
13. An input wired only to the Cordyceps bridge is neither listed as wired nor DISCONNECTED.
14. `gh_inspect(action='status')` lists parameter objects: give a parameter object a runtime error
    or warning (for example a free Number parameter fed a panel holding text it cannot convert) and
    it appears under `components` as `ERROR` or `WARNING`, matching outline's `problems`; a healthy
    slider and panel are listed as `OK`, never `DISCONNECTED`. Components read as they did before this
    branch, in the same `{id, name, type, status, message}` shape.
15. Hold the UI thread with a long solve (15 s or more) and call `outline` once the UI thread has
    been held for more than five seconds (`gh_inspect(action='connection')` reads `ui: blocked`):
    it returns the busy result (`success: false`, `solving: true`) at once instead of waiting. An
    `outline` sent earlier, while the UI still reads as responsive, waits at most 30 s: it answers
    when the solve ends sooner, and otherwise returns the same busy result at about 30 s; `tree` and
    `status` do the same. (`recompute` refuses as soon as any solve runs.)
16. `outline id='<a group's id>', depth=3` is an error; `outline depth=3` without `id` is an error;
    `outline id='<a group's id>'` shows that group's detail.
17. `gh_inspect(action='status', category='Params')` returns the sliders, panels and free
    parameters (and no components from other tabs).
18. On the same canvas, `status`'s `summary` error, warning and disconnected counts equal the
    error, warning and disconnected counts in outline's `summary`.
19. Phantom objects: delete a component and undo, or otherwise leave an object that
    `gh_canvas(action='list')` does not show; `status` does not list it either.
20. Rename a slider `Width (m)`: outline prints it by its short id (`<id> · Number Slider = …`),
    and `gh_canvas(action='info', id='Width (m)')` still resolves it. A slider renamed `A · B`
    prints as its id too.
21. Clear a slider's and a panel's nickname in Grasshopper (rename to nothing), then run
    `gh_inspect(action='status')`: each entry's `name` is its type name (`Number Slider`, `Panel`),
    never an empty string. Note what nickname a freshly placed slider and panel actually carry.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 4, 5, 7, 8, 9, 12, 14, 15, 16, 17, 18, 20, 21
- passed, part by hand 3 (every printed name resolves). Left for a person: repeat on a real definition, with the tags and port names on each line
- not run 4-lock: lock-solver: needs a person; run without --auto-only in a terminal
- by hand 1 (real definitions read well). Left for a person: it needs real definitions and a reader's judgment
- by hand 2 (outline's size against list). Left for a person: it needs real definitions and a reader's judgment
- by hand 6 (an expired object's phase). Left for a person: it needs a solve caught in the middle
- by hand 10 (default nicknames across installed types). Left for a person: it needs real definitions and a reader's judgment
- by hand 11 (a comma-decimal locale). Left for a person: it needs another OS locale
- by hand 13 (an input wired to the bridge). Left for a person: wire the bridge by hand
- by hand 19 (phantom objects). Left for a person: it needs an object list does not show
- noted by status: a fresh Number Slider is nicknamed ''
- noted by status: a fresh Panel is nicknamed ''
- noted by solve-busy: an outline sent 3.1s into the solve, while the UI read as responsive, answered after 12.3s with success=True

## VRF-022 — script-rebuild Chunks 01–03 — reshaping a script's ports rebuilds it; removing a port refuses a default nickname

**Status:** pending
**Added:** 2026-11-11 (script-rebuild)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the decisions are unit-tested host-free (`Core/ScriptConfigurePlan`,
`Core/PortRemoval`, `Core/ScriptSignature`, and the `ScriptProgram` vocabulary), but the rebuild is
a conversation with a live script component (`Core/ScriptComponents.RebuildForChange`), and whether
a reshaped Python or C# script really runs a program built for its new ports after a `zoomable`
call is a fact of the running host. The refusal re-resolves the id against the live document and
reads which nicknames Grasshopper treats as default for script components and Merge.

**Canvas for the checks:** a fresh C# Script, a fresh Python 3 Script and a fresh Merge, each left
at its default nickname and each the only object of its type (note the nicknames the canvas shows;
use them below as `<cs>`, `<py>` and `<merge>`). Wire a Number Slider into every input of each.
Note each component's GUID; the GUID steps re-run a refused call by id.

**Verify:**

1. **configure, parameters only, rebuilds (C#):** `gh_script(action='set', id='<cs GUID>')` with a
   body that reads `x` and writes `a`, then `gh_script(action='configure', id='<cs GUID>',
   inputs='[{"name":"x","type":"double"},{"name":"y","type":"double"},{"name":"z","type":"double"}]')`
   with no `code`. The response carries `rebuilt: true` and a `verified` (or `verificationSkipped`
   with a reason); `codeSet` is absent; a Panel on `a` shows values from the new program on the
   next solve. A follow-up `gh_script(action='get')` shows the running program's signature carries
   `z`.
2. **configure refuses a non-script component:** `configure` with `inputs` on a Merge (by GUID)
   returns `success: false` with `is not a script component` naming `gh_canvas(action='zoomable')`,
   and the Merge's ports and wires are unchanged.
3. **zoomable on a Python script rebuilds:** `gh_canvas(action='zoomable', id='<py>', operation='add')`
   adds an input and the reply carries `rebuilt` and `verified`/`verificationSkipped`. Write code
   that reads the new input (`gh_script set` by GUID) and confirm on the canvas that it runs with
   the new port; then, without writing code, `zoomable add` once more and confirm the next solve
   does not error about the program's ports.
4. **zoomable on a C# script rebuilds:** `zoomable add` with `id='<cs>'` replies with `rebuilt`;
   `gh_script(action='get')` shows the running signature includes the new input.
   `zoomable set_count` to the current count (by GUID) replies `rebuilt: false` with
   `rebuildSkipped` saying nothing changed.
5. **zoomable on Merge is unchanged:** `zoomable add` with `id='<merge>'` succeeds by the default
   nickname and the reply has the same fields as before this branch (`success`, `id`, `operation`,
   `side`, `index`, `parameterName`, `newCount`) and no `rebuilt`/`verified`/`rebuildSkipped`.
6. **Refusals — zoomable:** `zoomable operation='remove'` with `id='<merge>'` fails with an error
   starting `This call removes input '…', and every wire on it, so nothing was changed.` followed by
   the default-nickname teaching text and the id to pass; the Merge keeps every input and wire.
   The same call by GUID removes the port. `zoomable operation='set_count', count=1` by
   `<merge>` is refused the same way (naming every port past the first); by GUID it succeeds.
7. **Refusals — gh_script:** `configure` with `id='<cs>'` and `inputs` that drop `y` (or rename it)
   is refused with `This call removes input 'y', …` and the component, its ports and its wires are
   untouched (`gh_script info`). `gh_script(action='set', id='<cs>')` with code whose `RunScript`
   signature omits an input it has today is refused the same way; by GUID it applies and returns
   `lostConnections`. `configure` with `inputs='[]'` by `<cs>` is refused naming every input.
8. **Non-refusals:** by default nickname, each of these succeeds: `zoomable add` on `<merge>` and
   `<py>`; `zoomable set_count` upward on `<merge>`; `configure` on `<cs>` whose `inputs` keep every
   existing name and add one; `configure` on `<cs>` with only `code` whose signature keeps the
   ports; `set` on `<py>` (Python ports are not derived from code); `set` on `<cs>` with top-level
   statements and no `RunScript`. A `zoomable remove` with an out-of-range `index` by `<merge>`
   fails on the index (`Invalid index …`), not on the nickname.
9. **Port changes the refusal does not predict:** after step 7's `set` by GUID, and after a
   code-only `configure`, note whether Rhino itself added or removed a port while storing or
   building the source (the code-only `configure` route also calls the component's own
   `SyncParameters`). The refusal predicts only the ports Cordyceps' own sync removes; a port Rhino
   removes is outside it. Record what you see.
10. **Python in the unified Script component keeps its ports:** place the language-neutral Script
   component, give it inputs `x` and `y` with a wire into each, then `gh_script(action='set')` by
   GUID with `#! python 3` on line 1 and a `def RunScript(self, x, y):` body. The reply has no
   `lostConnections`, both inputs and both wires remain, and the same call by its default nickname
   is not refused.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 2, 3, 4, 5, 6, 7, 8, 10
- passed, part by hand 9 (ports Rhino itself changes). Left for a person: read the check's notes: they record what was seen
- noted by script-ports: inputs before that set: ['x', 'y', 'z', 'u', 'extra']; after: ['x']; outputs ['out', 'a']
- noted by script-ports: inputs after a code-only configure: ['x']

## VRF-023 — solve-policy Chunks 01–02 — recompute, solver and revert wait and report how the solve ended; clear schedules

**Status:** pending
**Added:** 2026-11-11 (solve-policy)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the decisions are unit-tested host-free (`Core/SolvePolicy`,
`Core/SolveWait`, the solve record in `Core/SolverState`), but whether they are true depends on the
running host: that `GH_Document.ScheduleSolution` fires through the document editor, that
`AbortRequested` is still set when `SolutionEnd` is raised after an Escape, that the global "Lock
Solver" switch suppresses the solution events, and that the source-object expiry inside a cluster
editor keeps the hook data. The SDK facts were read from the decompiled assembly, not run.

**Canvas for the checks:** a definition with a slow chain you can stretch (for example a Number
Slider into a C# Script whose body is `System.Threading.Thread.Sleep((int)(x * 1000)); a = x;`,
slider 0-60), plus a few ordinary components. Keep a second MCP client (or a second call in flight)
ready for the liveness checks.

**Verify:**

1. **completed:** with the slider at 1, `gh_document(action='recompute')` replies `success: true`,
   `recomputed: true`, `solve.state: "completed"`, an `elapsedMs` of about a second or more, a
   `solveMs` a little below it (Grasshopper's own time), and `errors`/`warnings` equal to the ERROR
   and WARNING counts in `gh_inspect(action='status')`'s summary.
2. **Escape reports aborted:** slider at 20, call `recompute` with `timeout=60`, then press Escape
   in Grasshopper while it solves. The reply is `success: false`, `solve.state: "aborted"` with a
   `remedy` that says a human stopped it. `gh_canvas(action='outline')` then shows
   `solver: on; the last solution was aborted`, and `gh_inspect(action='tree')` on an output
   downstream of the slow script carries `not computed: the last solution was aborted …` in its
   `note` (if the abort left it uncomputed). A following `recompute` that completes clears both.
3. **Over budget, and the probe stays live:** slider at 20, `recompute` with `timeout=3`. The reply
   comes back after about 3 s with `solve.state: "over_budget"`, no `errors`/`warnings`, and a
   remedy that says it cannot cancel. While the solve continues, `gh_inspect(action='connection')`
   answers at once with `solving: true` and no `modal_inferred`; a second `recompute` is refused
   with `solving: true`. Once the solve ends, `connection` reports idle.
4. **No lock held during the wait:** slider at 20, `recompute` with `timeout=60`; while it waits,
   `gh_inspect(action='connection')` from the second client answers at once (it never queues behind
   the recompute call).
5. **Lock solver reports locked:** turn on Grasshopper's "Lock Solver". `recompute` replies at once
   (no wait) with `solve.state: "solutions_locked"` and a remedy naming a human. `solver
   enabled=true` replies at once with `success: false`, `solverEnabled: true` and
   `solve.state: "solutions_locked"`, and
   `gh_document(action='info')` shows `solutionsLocked: true`. Unlock the solver; `info` shows
   `solutionsLocked: false`.
5a. **over_budget only while solving:** `not_started` (a scheduled solve that never ran) is hard to
   provoke by hand. Whenever a `recompute` replies `over_budget` in these checks, confirm
   `gh_inspect(action='connection')` shows `solving: true` at that moment; an idle document at the
   deadline must read `not_started`, never `over_budget`.
6. **Document solver off:** `gh_document(action='solver', enabled=false)`, then `recompute`:
   `solve.state: "solver_disabled"`, remedy naming `solver enabled=true`. Then, with the slider at
   2, `solver enabled=true` replies only after the solve, with `success: true`,
   `solve.state: "completed"` and an `elapsedMs` of about 2 s; `solver enabled=true, timeout=1`
   after `solver enabled=false` replies `over_budget` with `solverEnabled: true`.
7. **clear schedules, revert waits:** `snapshot name='v'`, then `clear`: the reply carries
   `solve: {state: "scheduled"}` and returns before the definition finishes solving. Then
   `revert name='v'` (slider at 2) replies after the reverted definition has solved, with
   `revertedTo: "v"` and `solve.state: "completed"` (the reverted document is watched although it
   never passed through the document server). Revert twice more and confirm each reply completes.
8. **Inside a cluster editor:** open a cluster whose inputs are fed from the parent, then
   `recompute`. The reply is `completed`, and the cluster's input hooks still carry the parent's
   data (no null inputs); outputs downstream of the hooks recompute.
9. **A solver-exception dialog reads as a dialog:** make the script throw
   (`throw new System.Exception("x");`), clear the ignore list, and `recompute`. While Grasshopper's
   exception dialog is open, `gh_inspect(action='connection')` answers at once and reports the
   host blocked. Record whether it says `solving: true` (the solve is still open, so the hint says
   to ask a human to check for a dialog if it persists) or `modal_inferred: true`, and confirm its
   `hint` never says a Cordyceps operation is holding the UI thread. The `recompute` call itself
   returns `over_budget` at its timeout rather than hanging.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 3, 4, 6
- passed, part by hand 5a (over_budget only while solving). Left for a person: not_started: a script cannot make a scheduled solve that never runs
- observed 7 (clear schedules, revert waits). Left for a person: read the revert probe; the rest is by hand
- not run 2: escape: needs a person; run without --auto-only in a terminal
- not run 5: lock-solver: needs a person; run without --auto-only in a terminal
- by hand 8 (inside a cluster). Left for a person: it needs a cluster open in its editor, which no tool can open
- by hand 9 (an exception dialog). Left for a person: it opens a modal dialog that only a person can close
- noted by solve-completed: gh_canvas list took 2 ms
- noted by solve-completed: rhino_scene layers took 1 ms
- noted by solve-completed: gh_canvas move took 1 ms
- noted by solve-busy: an outline sent 3.1s into the solve, while the UI read as responsive, answered after 12.3s with success=True
- noted by probe-revert: no reply after 0.04s: incomplete: status 200 with an empty body
- noted by probe-revert: the server answered /health 0.11s later
- noted by probe-revert: the slider reads 2.0 (2 in the snapshot, 7 before the revert)

## VRF-024 — edit-transaction Chunks 01–06 — every edit is one Grasshopper undo step; a failed call rolls back

**Status:** pending
**Added:** 2026-11-11 (edit-transaction)
**Where to verify:** macOS, Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected. (No Windows run is planned; record the platform in the result.)

**Why this needs a human:** the ordering rules (record before mutate, track before add, rollback
past a failed step, when a reply gains `undo`/`solve`/`warning`) are unit-tested host-free against a
fake undo sink (`EditJournalTests`, `EditScopeTests`, `EditRepliesTests`). Whether the Grasshopper
undo actions each family records actually restore it, whether Ctrl+Z and Redo replay them without
Grasshopper's "undo failed" dialog, and what pausing the solver looks like, only a running host
shows. The SDK facts were read from the decompiled 8.0.23304.9001 assembly, not run.

**Method for each family:** a full archive comparison. Before the call, note `isModified` from
`gh_document(action='info')` and the Edit menu's Undo/Redo entries, then
`gh_document(action='save', path='/tmp/vrf024-before.ghx')` (a full `GH_Archive` of the document;
it does not change `isModified`). Then make the call and confirm its reply carries
`undo: "Cordyceps: <tool> <action>"` and the Edit menu's Undo entry has that name, one entry for
the whole call. Press Cmd+Z and save `/tmp/vrf024-undone.ghx`; press Cmd+Shift+Z and save
`/tmp/vrf024-redone.ghx`. Diff `before` against `undone` (identical apart from the document header's
timestamps), and `redone` against a save taken right after the call (identical, same instance ids).
Note any Grasshopper dialog.

**Canvas for the checks:** two Number Sliders feeding a Circle (CNR) whose curve feeds a Divide
Curve and a Panel, a Boolean Toggle, a Value List with three items and the second selected, a
Merge with three wired inputs, a C# Script with inputs `x`, `y` wired from the sliders, one group
around the sliders, and one third-party plugin component wired into the chain (any installed
plugin object; name it in the result).

**Verify:**

1. **Wires:** `gh_wire connect` (one new wire and a bulk call that includes one existing wire),
   `disconnect`, and `clear` on the Circle. Each: one undo step, archives match. A `connect` of
   only existing wires and a `clear` of an unwired component return no `undo` and add no Edit-menu
   entry.
2. **Objects:** `gh_canvas add` (a slider with `min`/`max`/`value`), `constant`, `move` (bulk, one
   entry at its current position), `rename`, and `delete ids=` of the Circle and the Divide Curve.
   Cmd+Z after the delete brings back both objects and every wire, upstream (sliders → Circle) and
   downstream (Circle → Panel). Then `gh_document clear`: one Cmd+Z restores the whole canvas,
   wired; its reply carries `solve: {state: "scheduled"}`.
3. **Values and state:** `set` on the slider, the toggle (`yes`), the panel and the value list;
   `config` on the slider and on the value list (new items that keep the selected item's name);
   `preview` and `enable` (bulk, one id already in the requested state); `modifier` (graft a
   Circle input). Each is one Edit-menu entry. The value list's `set`/`config` add **no** extra
   "Select: …" entry beside Cordyceps' own. `get` on a dropdown value list with nothing selected
   reports item 0 and leaves the archive unchanged (no item becomes selected).
4. **Groups:** `group_create`, `group_add`, `group_remove`, `group_rename`, `group_color`,
   `group_move`, `group_delete`. Cmd+Z restores membership, name, colour and member positions.
5. **Ports and scripts:** `zoomable add`/`remove` on the Merge, `gh_script set` with a signature
   that adds a port, `gh_script configure` with `inputs`. Cmd+Z restores the ports, their wires and
   the script source. Record whether the script component then runs the restored source
   (`gh_script get` `sourceDiverged`, and its outputs after `recompute`), since the rebuild itself is
   not recorded.
6. **Forced rollback:** on the Merge with three wired inputs, `zoomable set_count` with `count=0`
   (pass its GUID: shrinking refuses a default nickname). Merge refuses to remove its last input
   partway, so the reply is `success: false`, `rolledBack: true`, an error starting
   `set_count could not reach 0 input parameters`. Save and diff against the save taken before:
   identical, wires included; `isModified` is what it was; the Edit menu gained no entry and its
   Redo list is unchanged. If Merge accepts `count=0`, use another component that caps or floors its
   port count and record which.
7. **Redo:** after any Cmd+Z above, Cmd+Shift+Z restores the edit with the same instance ids, and
   a following agent call clears the Redo list (as any Grasshopper edit does).
8. **Solver pause:** with a visible preview (the Circle in Rhino), run `set` on a slider ten times
   in a row. Record whether the Rhino preview flickers or blanks between calls. With the solver
   off (`gh_document(action='solver', enabled=false)`), an edit's reply carries
   `solve: {state: "solver_disabled", remedy}` and still `success: true`.
9. **Inside a cluster editor:** open a cluster whose inputs are fed from the parent; `add`, `connect`
   and `delete` inside it, then Cmd+Z each. The cluster's input hooks keep the parent's data, and
   undo works inside the editor.
10. **After an unrelated human edit:** make an agent call (`move`), then move a different object by
    hand, then Cmd+Z twice. The first undoes the human's move, the second the agent's; no dialog.
11. **Third-party object:** `delete` the plugin component, Cmd+Z, and diff its archive section.
    Record any difference (a lossy object comes back with only what it saves); record any dialog.
12. **Not recorded:** `solver`, `zoom`, `view` and `capture_canvas` add no Edit-menu entry; `bake`
    adds a Rhino undo step, not a Grasshopper one; after `revert`, the Edit menu's Undo list is
    empty.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: replies, 8-off
- passed, part by hand 6 (a forced rollback). Left for a person: the Edit menu's Redo list
- undetermined 1 (wires): undo-wires: needs a person; run without --auto-only in a terminal
- not run 2, 7: undo-wires: needs a person; run without --auto-only in a terminal
- not run 2-clear: undo-clear: needs a person; run without --auto-only in a terminal
- not run 3, 4: undo-values: needs a person; run without --auto-only in a terminal
- not run 5: undo-scripts: needs a person; run without --auto-only in a terminal
- by hand 8 (the preview does not flicker). Left for a person: watch the viewport during ten sets
- by hand 9 (inside a cluster). Left for a person: it needs a cluster open in its editor, which no tool can open
- by hand 10 (after an edit by hand). Left for a person: move an object by hand between two agent edits
- by hand 11 (a third-party object). Left for a person: it needs an installed plugin
- by hand 12 (what is not recorded). Left for a person: read the Edit menu
- by hand archive (an archive comparison). Left for a person: the harness compares what the tools report, not the .ghx archives

## VRF-025 — revert-snapshots Chunks 01–02 — a snapshot belongs to its document; revert replaces the document through the server

**Status:** pending
**Added:** 2026-11-11 (revert-snapshots)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. Use two definitions saved to
disk (A.gh and B.gh), each with a slider, a panel and **its own Cordyceps component on the same
port**. A tab switch unloads the focused document's Cordyceps component and stops its server, and the
newly focused document's component starts one; the client reconnects on its next call. So every step
below runs against the focused document's own bridge, which is also how agents use revert.

**Why this needs a human:** the store's keying is unit-tested host-free (`Core/SnapshotStore`), but
revert's document swap is host behaviour read from the decompiled SDK, not run: that
`GH_DocumentServer.AddDocument`/`RemoveDocument` around the canvas switch leave the server holding
only the reverted document, that the restored `DocumentID` keeps solve state continuous, that
`FilePath`/`IsModified` set after the swap behave as Grasshopper's own open does, and whether the
revert's reply survives its own bridge being unloaded.

**Verify:**

1. **Snapshots per document:** focus A, `snapshot name='v'`; focus B, `snapshot name='v'`. Both
   replies succeed with their own `document`; `snapshots` lists two entries named `v` with different
   `documentId`s, and only B's has `focused: true`.
2. **Refused across documents:** in B, `snapshot_delete name='v'`, then `revert name='v'`: the
   revert is refused with an error naming 'A' and saying to focus it. B's canvas is unchanged.
3. **Revert in place, and the reply:** focus A, move its slider, `revert name='v'`. Record whether
   the reply arrives. If it does: `solve.state: "completed"`, no `warning`. If it does not (a
   transport error), record the error, then call `gh_document(action='info')`: it should answer from
   the new server. Either way the slider is back, the tab is still titled A with the modified `*`,
   and the Cordyceps component on A shows no port error.
4. **Registered with the server:** after step 3, the document tabs (or `Instances.DocumentServer`
   from a C# script) list A once and still list B, not a stale copy of A.
5. **File kept:** Ctrl+S (Cmd+S) in A saves to A.gh without a Save As dialog; then closing A does
   not ask to save. Before saving, closing A does ask.
6. **Revert twice:** `revert name='v'` twice more in A; each time, record the reply as in step 3;
   the tab list still holds A once.
7. **Cluster editor:** open a cluster in A for editing; `snapshot` and `revert` each answer the
   cluster-editor error, and the editor is unchanged.
8. **Log trail:** `gh_inspect(action='log')` after step 3 shows `Revert 'v': replacing 'A' (…)`.

A lost reply in step 3 or 6 is the backlog item filed for it, not a failure of this entry; record what
the client saw.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- observed 3 (revert in place, and its reply). Left for a person: the probe records the reply on an unsaved definition; the entry asks for a saved one
- by hand rest (two saved definitions with a bridge each). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- noted by probe-revert: no reply after 0.04s: incomplete: status 200 with an empty body
- noted by probe-revert: the server answered /health 0.11s later
- noted by probe-revert: the slider reads 2.0 (2 in the snapshot, 7 before the revert)

## VRF-026 — outline-labels — outline maps printed ids back to unprinted nicknames (#110)

**Status:** verified
**Added:** 2026-12-22 (outline-labels)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. Use a canvas with a slider
nicknamed `Width (m)`, two components sharing the nickname `SUM`, and a group whose name holds ` · `.

**Why this needs a human:** the tests use a hand-built snapshot, so how a live document reports
default and blank nicknames is not exercised.

**Verify:**

1. **Every view:** run `gh_canvas(action='outline')`, then with `group=` and with `id=`. Each reply
   that prints one of those objects or the group by its id has that id in `labels`, mapped to its
   nickname, and the lines still show the id.
2. **The id works:** passing a listed id to `gh_canvas(action='info')` finds the object or group.
3. **Shared nickname:** `gh_canvas(action='info', id='SUM')` is refused and the error lists both
   components' ids, including one that `labels` did not list.
4. **Absent when empty:** on a canvas with only default nicknames and unique, printable ones,
   `labels` is absent.

**Smoke run 2026-12-23** (Cordyceps 1.5.0+build20261223145418, darwin):
- passed: 1, 2, 3, 4

**Verified:** 2026-12-23

## VRF-027 — canvas-bad-input Chunks 01–03 — slider refusal, partial group_move, one per-entry loop

**Status:** pending
**Added:** 2026-12-22 (canvas-bad-input)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on an empty definition
holding only the Cordyceps component.

**Why this needs a human:** the rules are unit-tested host-free (`Core/SliderConfig`,
`Core/GroupMove`, `Core/IdBatch`), but applying a plan to a `GH_NumberSlider`, moving a `GH_Group`'s
members and the four actions' calls into the shared loop are host code that has only been compiled.

**Verify:**

1. **Refused `add` leaves nothing:** `gh_canvas(action='add', type='slider', x=100, y=100, value='50')`
   answers `Value 50 out of range [0, 1]`; no slider appears and Cmd+Z has nothing new to undo.
2. **Accepted `add`:** the same with `min=0, max=100, value='50', decimals=2` shows a slider at 50.00
   on 0 to 100, identical to adding a plain slider and calling `config` with those four.
3. **Refused `config` leaves the slider:** on that slider, `config value='150'` and
   `set value='150'` both answer `Value 150 out of range [0, 100]`, and it still reads 50.
   `config max=200, value='150'` is accepted.
4. **An absent member:** group three sliders with `group_create` and `delete` one. `group_move` by
   `dx=100` replies `success:true`, `movedCount:2`, `notMoved` naming the deleted slider's id as no
   longer on the canvas, no `failedCount` or `error`, and an `undo` field; both sliders moved, and
   one Cmd+Z puts them back. A second Cmd+Z restores the third slider, still in the group, and
   `group_move` then replies without `notMoved`. Repeat with a slider deleted by hand.
5. **Zero offset and clean group:** with a member absent, `group_move dx=0, dy=0` lists the same
   `notMoved` with no `undo`. On a group with none absent the reply has no `notMoved`.
6. **A group inside a group:** `group_move` a group whose member is another group: the inner group's
   components move too, `movedCount` counts objects only, and `nestedGroups` holds the inner group's id.
7. **Per-entry replies:** `preview` and `enable` with `ids` holding a panel (no preview), the same
   panel again and a slider: per-id results, the repeat's error ending `which failed`,
   `changedCount` counting objects once. `delete ids=[x, x]` reports `succeeded:2` with one
   `deletedIds` entry. `move id=x x=10 y=10` replies `{success, id, x, y}`.
8. **An inverted range and a long bound:** from a C# script component set a slider's
   `Slider.Minimum` to 10 and `Slider.Maximum` to 1 (in a `ScheduleSolution` callback). Grasshopper
   raises the maximum to the minimum as it is set, so the range is never inverted when Cordyceps reads
   it: `config` reports `min` 10, `max` 10 (10.000009 before the next solve) and `value` 10, and
   `config value='3'` is refused, `Value 3 out of range [10, 10.000009]`. After a solve the slider gives
   10. On a slider given `decimals=8, max=123456789.12345678`, which it holds as 123456789.123457
   (about 15 digits in all), `config value='123456789.12345678'` is accepted, with `requested` and a
   `note`. (Smoke run 2026-12-24: the step used to say `config value='3'` succeeds; the product skips
   the range check only for a range it reads inverted, which this host never shows it.)
9. **Record, not pass or fail:** `add` a slider with `min=0, max=10, decimals=0, value='2.5'`: which
   number does it hold? The reply's `value` must be that number, with `requested: "2.5"` and a `note`.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 3, 5, 6, 7, 8, 9
- passed, part by hand 1 (a refused slider add leaves nothing). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): that Cmd+Z has nothing new to undo
- passed, part by hand 2 (an add with a range, value and decimals). Left for a person: the slider's look (50.00 on 0 to 100) is judged by eye, as 004.look
- passed, part by hand 4 (group_move names an absent member and succeeds). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): one Cmd+Z puts both back, a second restores the third; and the same with a slider deleted by hand
- noted by slider-refusals: a slider of whole numbers asked for 2.5 holds 3.0

## VRF-028 — wire-ports Chunks 01–03 — connect refuses wires that cannot work, and every port spec is checked

**Status:** pending
**Added:** 2026-12-22 (wire-ports, #83, #81, #115)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the port rule (`Core/ParamSpecLookup`) and the loop walk
(`Core/Canvas/WireRules`) are unit-tested host-free. What is not is the glue: that
`Attributes.HasInputGrip`/`HasOutputGrip` answer as the decompiled SDK says for real objects, that the
walk reads every wire of a live document, and that a refused call leaves the canvas and the Undo list
untouched.

**Setup:** a Number Slider named `R`, a Panel named `P`, a Circle named `C1`, an Addition named `SUM`,
a second Addition named `SUM2`, a Quick Graph named `QG`, and a Point parameter named `PT`. Nothing wired.

**Verify:**

1. **Slider as target:** `gh_wire(action='connect', sourceId='C1', sourceParam='C', targetId='R')`.
   Expect `success: false`, `Target: 'R' is a Number Slider, which takes no input wire…`,
   `availableInputs: []`, no `undo`, no wire, and no new Undo entry. The same with a Boolean Toggle, a
   Value List and a Button.
2. **Panel as target:** `connect` `C1` output `C` into `P` succeeds and the wire is visible.
3. **Source with no output:** `connect` `QG` into `P` is refused with `Source: 'QG' is a Quick Graph,
   which gives no output wire…`.
4. **Into itself:** `connect` `SUM` output `R` into `SUM` input `A` is refused with `This wire would
   feed SUM (Addition) its own output…`. The same for `PT` into `PT`.
5. **Longer loop:** `connect` `SUM` `R` → `SUM2` `A` succeeds. `connect` `SUM2` `R` → `SUM` `A` is
   refused with `This wire closes a loop: SUM (Addition) → SUM2 (Addition) → SUM (Addition)…`.
6. **Bulk loop:** disconnect the wire from step 5. Send both wires of step 5 as one `connections`
   array. Expect `success: false`, `succeeded: 1`, `failed: 1`. Entry 0 is wired; entry 1 is refused
   and says part of the loop is wired by earlier entries of this call; `results` is in the order sent. One Cmd+Z removes the one wire.
7. **validate agrees:** first `connect` `SUM` `R` → `SUM2` `A` again (step 6 undid it), so the loop in
   step 5 can form. Run `validate` with the refused arguments of steps 1, 3, 4 and 5: the same `error`
   text each time, and nothing changes. On a wire that `connect` accepts it answers `valid: true`.
8. **An existing impossible wire can be removed:** in a C# script component, or with a build older than
   this change, make a wire into `R` (`slider.AddSource(...)`). `gh_wire(action='clear', id='R')`
   removes it; make it again and `disconnect` (`targetParam='0'`) removes it.
9. **Specs on a free-floating param:** `connect` `R` → `C1` `R` with `sourceParam` `'0'`, `'R'`,
   `'Number Slider'`, and omitted: each succeeds. With `'7'` and `'NoSuchPort'`: each is refused and
   lists `Available: 0, 'Number Slider', 'R'`.
   `gh_canvas(action='modifier', id='PT', param='NoSuchPort', mapping='graft')` is refused and the
   modifier is unchanged; without `param` it works.
10. **Clusters:** in the parent definition, a wire into a cluster's input port succeeds. Inside the
    cluster editor, a wire **from** the input hook succeeds and a wire **into** the input hook is
    refused (the hook has no input grip; on the canvas nothing can be dropped on it either).
11. **Lost connections still restore:** rename an input in a `gh_script(action='set')`, then pass the
    reply's `lostConnections`, with the new name, to `connect`. A slider source reconnects.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 2, 3, 4, 5, 7, 8, 9, 11
- passed, part by hand 1 (a slider, toggle, value list or button takes no wire). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): that the Undo list gained nothing
- passed, part by hand 6 (a bulk call that closes a loop wires the first entry only). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): one Cmd+Z removes the one wire
- by hand 10 (cluster ports and hooks). Left for a person: it needs a cluster open in its editor, which no tool can open

## VRF-029 — script-correctness Chunks 01–05 — names give the component they mean; a script that runs nothing says so

**Status:** pending
**Added:** 2026-12-22 (script-correctness)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on macOS and, for steps 1–2, on
Windows too (the GUIDs were read from the macOS 8.38 install and the NuGet package; no Windows install was read).

**Why this needs a human:** the name rule, the port plan and the `RunScript` check are unit-tested
host-free. That the pinned GUIDs create working components, that Rhino runs a plain body in the
dedicated Python component, and that it never calls a class-less `RunScript` were read from Rhino's
assemblies, not run. The execution of the port plan is host glue no test reaches.

**Verify:**

1. **Stream Filter:** `gh_canvas(action='add', type='filter')` creates component GUID
   `eeafc956-268e-461d-8e73-ee05c6f72c01`. No tool reports a component's type GUID (`info` gives its
   type name, here `GH_StreamFilterComponent`), so read it with a C# Script that lists each object's
   `ComponentGuid`, as the smoke check `type-names` does (seen so on 2026-12-24).
2. **Python:** `add` with `type='python'`, `'ghpython'` and `'Python 3 Script'`: each creates component GUID
   `719467e6-7cf5-4848-99b0-c5dd57e5442c`, with outputs `out`, `a`. `add` with `type='Maths/Script'` creates
   `c9b2d725-6f87-4b07-af90-bd9aefef68eb`.
3. **A plain Python body runs:** on the component from `type='python'`, `gh_script(action='set', code='a = 1 + 2')`
   with no `#!` line. No `languageWarning`, `rebuilt: true`; after `gh_document(action='recompute')`
   output `a` is 3. Then `configure` with `inputs='[{"name":"n","type":"int"}]'`,
   `outputs='[{"name":"r"}]'`, `code='r = n'`: `out` is still output 0 and `r` is output 1.
4. **The trap warns (C#):** on a fresh `type='c#'` component, `set` with
   `code='private void RunScript(object x, object y, ref object a) { a = 1; }'`. The reply has
   `success: true` and `runScriptWarning`; after a recompute `a` is empty and the component shows no
   message. If `a` is 1, the check's premise is wrong for this Rhino version: record the version.
5. **Correct scripts do not warn (C#):** no `runScriptWarning` for the source of a fresh C# Script (`get`,
   then `set` it back), for the component menu's Script Instance conversion of it (`get`, then `set` it
   back), or for `code='a = 1;'`. Each runs after a recompute.
6. **Both routes keep the built-in output and the wires:** wire a slider into `x` of a C# Script and its
   `a` into a panel. `set` a top-level script, then `configure` with `inputs='[{"name":"x"},{"name":"z"}]'`:
   the slider wire stays, `y` is replaced by `z`, `out` is still output 0. `set` a `Script_Instance`
   class whose `RunScript(object x, ref object b)` drops `z` and renames `a`: the slider wire stays,
   `out` is still output 0, and `lostConnections` names the panel wire. Cmd+Z restores each call whole.
   No call answers "ports changed while the call was running".
7. **Removal still refused by default nickname:** with one C# Script on the canvas, repeat a port-dropping
   `set` and a port-dropping `configure` with `id='C#'`: both are refused and nothing changes.
8. **info:** graft input `x` with `gh_canvas(action='modifier')`; `gh_script(action='info')` reports
   `modifiers.mapping: "graft"` and `optional` on `x`, and still `access`.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- FAILED 4 (a RunScript that is never called warns): run-script-trap: KNOWN PRODUCT DIFFERENCE: runScriptWarning says no error is reported, but the component shows ERROR: "The modifier 'private' is not valid for this item [1:1]" (the queue step says: after a recompute a is empty and the component shows no message)
- passed: 1, 2, 3, 7, 8
- passed, part by hand 5 (correct scripts do not warn). Left for a person: the component menu's Script Instance conversion: no tool opens a component's menu
- passed, part by hand 6 (both routes keep the built-in output and the wires). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): Cmd+Z restores each call whole
- by hand windows (steps 1 and 2 on Windows). Left for a person: it needs a Windows install

## VRF-030 — server-lifecycle Chunk 02 — with two bridges on two ports, each server reports itself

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

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand 1 (each server reports itself). Left for a person: it needs two bridges on two ports, and the harness talks to one
- by hand 2 (removing the second leaves the first's report alone). Left for a person: it needs two bridges on two ports, and the harness talks to one
- by hand 3 (removing the first leaves the second's). Left for a person: it needs two bridges on two ports, and the harness talks to one
- by hand 4 (a port change is reported). Left for a person: it needs two bridges on two ports, and the harness talks to one
- by hand 5 (a busy reply names the port asked). Left for a person: it needs two bridges on two ports, and the harness talks to one
- by hand 6 (UI work and /health on each port). Left for a person: it needs two bridges on two ports, and the harness talks to one

## VRF-031 — inspect-readers Chunks 01–02 — the gh_inspect read actions through the shared readers

**Status:** pending
**Added:** 2026-12-22 (inspect-readers)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. To compare replies, have
two builds and run steps 1 to 4 on the same saved definition with each: "old" is a Release build of
`develop` at 50c13e9, the commit before this work, and "new" is the build under test. Do not use
v1.5.0 as "old": its `status` lists components only, so correct replies would look wrong.

**Why this needs a human:** what each reply says is unit-tested host-free (`ValuePreview`,
`StatusView`, `TraceView`), but the Grasshopper side that feeds them (`DataTreeReader.ReadValues`,
`CanvasReader`'s categories, wires, slider inputs and unreadable objects) was checked by reading only.

**Verify:**

1. **`outputs` on a grafted tree:** a Series of 12 numbers into a Number parameter with Graft on.
   `gh_inspect(action='outputs')` on the parameter matches the old reply exactly: `count: 12`,
   `branches: 12`, ten preview values in order, `truncated: true`. Repeat on a component whose output
   holds a null: the null is in `count` and not in `preview`, and the new reply adds `nulls`, which the
   old one lacks.
2. **`geometry` and `reports`:** `geometry` on a mesh, a curve and a point component, and `reports`
   with a Python script that prints several lines, match the old replies exactly.
3. **`status`:** on a definition with an error, a warning, an unwired required input, a slider, a
   panel, a group and a scribble, the reply matches the old one exactly. Then `category='Curve'`,
   `category='params'` and a third-party plugin's tab each return the same objects as before.
4. **`trace` across a diamond:** one slider into two components that both feed a third. `trace` on
   the third (upstream) and on the slider (downstream) list each object once, `count` agrees, and
   the first row for each object is the old reply's first row for it.
5. **`trace` after a reload:** wire one output to three components in an order different from the
   order they were placed. Downstream siblings come in the order the components sit in the document,
   and the reply is the same after saving and reopening.
6. **Infrastructure:** `trace` through an object wired to the Cordyceps component never lists it.
7. **A wire into a slider:** in a definition where code has fed a slider (a C# script calling
   `AddSource` on it), `trace` upstream from the slider and `gh_canvas(action='outline', id=…)` both
   show the wire.
8. **Large definition:** on 500+ objects, `status` and `trace` answer about as fast as `outline`.
   Record the times.
9. **An object that throws (only if one is at hand):** a plugin component that throws from a member
   Grasshopper itself does not call while drawing. `status` lists it as `UNREADABLE` with its error
   and reports every other object; `trace` from an object it feeds lists it with `error`, and
   `unread` names it; `outline` succeeds, lists it in `problems` as `unreadable: …` and names it in
   `unread`. A script component cannot stand in for this: its
   exceptions become ordinary runtime errors. `gh_inspect(action='log')` has the exception with its
   stack at ERROR. If there is no such component, record the step as not run.
10. **`trace` by name:** `trace` with a nickname, an 8-digit GUID prefix and a full GUID of one object
   gives the same reply; a group's GUID is refused as a group.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 7, 10
- passed, part by hand 1 (outputs on a grafted tree matches the old build). Left for a person: that the reply matches the older build's exactly: it compares replies with an older build, on the same saved definition
- passed, part by hand 4 (trace lists each object of a diamond once). Left for a person: that each object's first row is the older build's: it compares replies with an older build, on the same saved definition
- by hand 2 (geometry and reports match the old build). Left for a person: it compares replies with an older build, on the same saved definition
- by hand 3 (status matches the old build, by category too). Left for a person: it compares replies with an older build, on the same saved definition
- by hand 5 (downstream order is the document's, and survives a reload). Left for a person: it needs the definition saved and reopened
- by hand 6 (trace never lists the bridge). Left for a person: it needs an object wired to the bridge by hand
- by hand 8 (speed on 500 or more objects). Left for a person: it needs real definitions and a reader's judgment
- by hand 9 (an object that throws is listed as unreadable). Left for a person: it needs a plugin component that throws when read

## VRF-032 — rhino-bulk-actions Chunks 01–03 — bad material colors create nothing; the shared layer lookup and bulk replies

**Status:** pending
**Added:** 2026-12-22 (rhino-bulk-actions)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the color parser and the bulk replies are unit-tested host-free
(`ParseHelpers`, `Core/BulkOutcome`), but that nothing reaches the material or layer table, and that
each action feeds the reply the right counts, are facts of the running host.

**Verify** (in an empty Rhino document):

1. **instantiate refuses:** `rhino_render(action='material_instantiate', type='Metal', name='Bad', color='notacolor')`
   answers `Invalid color: notacolor`; `material_list` has no `Bad`.
2. **create refuses:** `material_create name='Bad2' color='#FF0000' emission='notacolor'` answers
   `Invalid color: notacolor (emission)`; `material_list` has no `Bad2`.
3. **Valid colors still apply:** `material_instantiate type='Plastic' name='Ok' color='#00FF00'` and
   `material_create name='Glow' color='#000000' emission='#FF0000'` each create one material with
   that color, with `notApplied: null`.
4. **Ambiguous short layer name:** create layers `A::X` and `B::X`; `rhino_scene(action='set_layer',
   ids='["<a box>"]', layer='X')` and `place_image … layer='X'` are refused listing `A::X, B::X`; no
   layer is added and the box stays where it was.
5. **Missing layer is still created:** `set_layer … layer='New::Sub'` creates both and moves the box;
   `set_layer … layer='sub'` then reuses it.
6. **Bulk replies:** with one box and one unused GUID, run `select`, `set_name`, `set_color`,
   `hide`, `show`, `set_layer`, `delete`; each changes the box,
   reports the unused GUID in `notFound` and answers `success: false`. `hide` twice on the box reports `alreadyHidden: 1`. `delete` with only the
   unused GUID answers `success: false`, "No objects were deleted: none of the given ids exist in
   the document". `select` with the ids of a locked box reports it in `notSelectable`.
7. **Lights:** add a point light; `light_set ids='["<light>"]' spotAngle=30` answers `success: false`
   with the light in `failed`; `light_delete ids='["<unused GUID>"]'` answers `success: false`.
8. **A type that takes no color:** run `material_instantiate type='<T>' name='C-<T>' color='#00FF00'`
   for every type `material_library` lists. Each material either shows the green or answers
   `notApplied: ["color"]` with a `note`. Record which types answer `notApplied`; those accept none of
   the parameter names tried. A type that answers `notApplied: null` but is not green is a failure.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 2, 3, 4, 5, 7
- passed, part by hand 6 (bulk replies with a stale id). Left for a person: select on a box locked with Rhino's Lock command, which needs a selection and a person; 008.select covers an object on a locked layer
- by hand 8 (which material types take no color). Left for a person: the materials' colors are judged by eye

## VRF-033 — release-script Chunk 02 — `release.sh prerelease` against real GitHub, and its build in Rhino

**Status:** pending
**Added:** 2026-12-22 (release-script, Chunk 02)
**Where to verify:** a maintainer's machine with `gh` authenticated and push access, then a Rhino 8 install.

**Why this needs a human:** the shell tests use stub `git`, `gh` and `dotnet`. A dry run against the
real repo and the build step alone (from a detached worktree) were run; the tag push and the GitHub
pre-release were not, because they publish. Loading the built plugin needs Rhino.

**Verify:**

1. `./scripts/release.sh prerelease X.Y.Z --dry-run` with the next release's version: it names the
   rc number after the highest on origin and the commit you expect.
2. The same without `--dry-run`: it ends with a release URL. On GitHub the release is marked
   **Pre-release**, carries `Cordyceps.gha`, and its tag points at that commit.
3. `curl -sS -I https://github.com/brookstalley/cordyceps/releases/latest/download/Cordyceps.gha`
   still redirects to the last stable version's asset.
4. `git worktree list` shows no `cordyceps-prerelease` entry, and `git status` is as it was.
5. Re-run step 2 with the full `X.Y.Z-rc.N`: it replaces the asset and the release stays a
   pre-release.
6. Download the asset into Grasshopper's Libraries folder, restart Rhino, connect an MCP client:
   the `initialize` response reports `X.Y.Z-rc.N+build…`.
7. Optional, Windows (Git Bash): step 2 builds and uploads from the temporary worktree.
8. At the next stable release, on `main` after the pull: `./scripts/release.sh publish X.Y.Z --dry-run`
   reports that tag `vX.Y.Z` is free or already at the release commit, and the real `publish` puts
   the tag on that commit (`git ls-remote --tags origin 'vX.Y.Z*'`).

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand 1 (a dry run names the next rc and its commit). Left for a person: it is a release command, not a Rhino check
- by hand 2 (a pre-release is published with its asset). Left for a person: it publishes to GitHub, or needs the build it published
- by hand 3 (the latest download link does not move). Left for a person: it publishes to GitHub, or needs the build it published
- by hand 4 (nothing is left behind). Left for a person: it publishes to GitHub, or needs the build it published
- by hand 5 (a re-run replaces the asset). Left for a person: it publishes to GitHub, or needs the build it published
- by hand 6 (the downloaded build reports its version). Left for a person: it publishes to GitHub, or needs the build it published
- by hand 7 (the same from Windows). Left for a person: it publishes to GitHub, or needs the build it published
- by hand 8 (the next stable publish checks its tag). Left for a person: it publishes to GitHub, or needs the build it published

## VRF-034 — smoke-harness Chunks 01–03 — the first live run of the smoke harness

**Status:** pending
**Added:** 2026-12-22 (smoke-harness, #37)
**Where to verify:** Rhino 8 + Grasshopper with an empty model, a new unsaved definition holding only the Cordyceps component, and no other MCP client.

**Why this needs a human:** the harness was proven only against an in-process fake whose replies were
written from the tool code. Whether its checks read a real host's replies correctly, whether its
cleanup leaves the canvas and model as they were, and what the two probes see need a running Rhino.

**Verify:**

1. `python3 scripts/smoke/run.py --auto-only` runs to the end. For each `fail`, decide whether the
   harness or the product is wrong before filing anything: this is the first time the assumed reply
   shapes meet a real host.
2. Afterwards the canvas holds only the Cordyceps component, the model has no objects, layers,
   lights or materials named `SMK_…` (show hidden objects first), the current layer is what it was, and the solver is on.
3. Put a slider on the canvas and run it again: it exits 2, says the canvas is not empty, and changes
   nothing.
4. `python3 scripts/smoke/run.py` with a person: the questions make sense, each key press is
   noticed within a second or two, and the paste text fits the queue.
5. During a run, switch to another definition: the run stops and that definition is unchanged. (A tab
   switch also stops the bridge, so a lost connection is an acceptable way to stop.) The result says
   where it stopped, and later checks read `not run`, not failed.
6. In a new, unsaved definition run `--only undo-clear` with a person, and as soon as its objects appear add a
   slider by hand: either the check ends `inconclusive` naming your slider and `clear` is not sent, or
   (if the slider came too late) one undo brings everything back.
7. Copy the output of `probe-diagnostics` into #52 and of `probe-revert` into #121.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand run (the first live run of this harness). Left for a person: it is the harness's own first run: follow the entry

## VRF-035 — rhino-validate-first Chunks 01–03 — layer refusals change nothing; refused objects are listed

**Status:** pending
**Added:** 2026-12-22 (rhino-validate-first)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the parsing, the order of the layer checks and the bulk replies are
unit-tested host-free (`Core/LayerInputs`, `Core/BulkOutcome`), but which objects Rhino refuses, that
a refused call leaves the layer table unchanged, and that the tools feed the helpers correctly are
facts of the running host.

**Verify** (in an empty Rhino document with a few boxes):

1. **layer_set refuses whole:** `layer_create name='L' color='#000000'`, then `rhino_scene(action='layer_set',
   name='L', color='#FF0000', visible='maybe')` answers `Invalid 'visible' value: 'maybe'. Use true/false, 1/0,
   or yes/no.`; `layers` shows `L` still black. Same with `locked='maybe'`, which names `locked`.
   (Whether `modified` lists `visible` on the current layer is VRF-042 step 7.)
2. **Bad path creates nothing:** `set_layer ids='["<box>"]' layer='New::'` and `place_image … layer='New::'`
   answer `Invalid layer path 'New::': empty segment`; `layers` has no `New`. `layer='New::(bad'` answers that `(bad` is not a valid layer name, and
   creates nothing; record whether Rhino's own Layers panel refuses the same name.
3. **Stale ids create nothing:** `set_layer ids='["<unused GUID>"]' layer='Ghost'` answers
   `success: false` with the id in `notFound`; `layers` has no `Ghost`. `set_layer ids='["<box>"]'
   layer='Real::Sub'` still creates both and moves the box.
4. **Locked object:** lock one box (Rhino `Lock`). With its id and a free box's id, run `set_name`,
   `set_color`, `set_layer`, `hide`, `delete` in turn (undo `delete`). Record for each whether Rhino
   refused the locked box: a refusal answers `success: false`, the free box changed, and the locked
   id in `failed`. A `success: true` must mean the locked box really changed.
   Then run `set_name`, `set_color` and `set_layer` twice on a free box with the same value: record
   whether the second call, which changes nothing, still answers `success: true`.
5. **Locked layer:** repeat step 4 with an unlocked box on a locked layer, and run `select
   type='all'`: it answers `success: true` with that box in `notSelectable`, the others selected, and
   a `note` counting it. Hide another box and repeat: it is counted too. `select ids='["<locked>"]'`
   answers `success: false`. If Rhino refused `set_layer` in step 4, run it with only the locked id
   and `layer='Fresh'`: `layers` has no `Fresh`.
6. **show:** hide a box, lock its layer, `show ids='["<box>"]'`; then `show all=true` with one other
   hidden box. `show all` counts the box it showed in `shownCount`; record whether a refusal appears in
   `failed` for the ids call, and in `skipped` with `success: true` and a `note` for `all=true`.
7. **Deleted and repeated ids:** `delete ids='["<box>","<box>"]'` answers `deletedCount: 1`,
   `success: true`. `set_name` with a deleted id and a live one answers `success: false`, renames the
   live one and lists the other in `notFound`. Running the `delete` again answers `success: false` with the id in `notFound`, not `failed`.
8. **Lights:** add a point light and a spot light. `light_set ids='["<point>"]' spotAngle=30` answers
   `success: false`, "none of the requested properties apply", and does not mention the light table.
   With both ids it answers `success: false`, `modifiedCount: 1`, `modified: ["spotAngle"]`.
   `light_delete` with both ids and a repeat answers `deletedCount: 2`.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 3, 7, 8
- passed, part by hand 2 (a bad layer path creates nothing). Left for a person: whether Rhino's own Layers panel refuses '(bad' is seen in the panel
- by hand 4 (a locked object is listed as failed). Left for a person: the entry asks for a record of what the host does; no check makes one yet
- by hand 5 (a locked layer, and select by filter). Left for a person: 008.select covers one locked id; follow the entry's step for the rest
- by hand 6 (what show does on a locked layer). Left for a person: the entry asks for a record of what the host does; no check makes one yet

## VRF-036 — document-target Chunks 01–02 — a pinned agent is refused on another definition

**Status:** pending
**Added:** 2026-12-22 (document-target)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. Use two definitions saved to
disk, A.gh and B.gh, each with a slider, a component with a visible preview, and **its own Cordyceps
component on the default port**. The client reconnects on its next call after a tab switch.

**Why this needs a human:** the rule, the replies and the source guard are tested without Rhino. That a
tab switch hands the port to the other definition's bridge, that `DocumentID` survives a revert and a
reopen, that a "Save As" copy shares it, and that `save` leaves the open document's path alone, were read from decompiled Grasshopper and not run.

**Verify:**

1. **The hazard, unpinned:** focus A, call `gh_document(action='info')`; focus B, call it again. The
   second succeeds and names B. If it fails to connect instead, record that: the silent case this pin
   is for did not occur.
2. **Pin:** focus A. `gh_document(action='target')` lists A and B with different ids, A `focused: true`,
   `pinned: null`. Then `target` with A's id: `callsAllowed: true`. `gh_canvas(action='outline')` works.
3. **Refused:** focus B. Each of these is refused with an error naming A and B, and B is unchanged:
   `gh_canvas` `outline`, `add`, `zoom`, `view`; `gh_wire` `list`; `gh_script` `get`; `gh_inspect`
   `status`; `gh_document` `info`, `save`, `clear`, `recompute`, `snapshot`, `capture_canvas`,
   `capture_region`, `capture_viewport`. No file is written by `save` or the captures.
4. **Still answered with B focused:** `gh_inspect(action='connection')` has `grasshopper.target` with
   `focused_matches: false` and a hint (allow a second after the switch); `gh_document(action='snapshots')`,
   `gh_canvas(action='search')` and `rhino_scene(action='layers')` succeed.
5. **Back to A:** focus A. The same calls work again without touching the pin, and
   `focused_matches: true`.
6. **Revert keeps the pin:** in A, `snapshot`, move the slider, `revert`. The next call is not refused.
   (The revert's own reply may be lost: #121.)
7. **Close and reopen:** close A. A call is refused with "which is not open". Open A.gh again: calls
   work with the pin untouched.
8. **A copy:** duplicate A.gh in the file manager and open the copy beside A. Calls are refused with
   "2 open documents have that id", whichever of the two is focused, and `target` with that id is
   refused, listing both names. Close the copy: calls work.
   Then close both and open only the copy: calls are refused, naming both files and the call that pins it
   again; `connection` shows `focused_matches: false`. Make that call: calls work on the copy.
   **The agent's own save:** close the copy, open and pin A, then `gh_document(action='save')` to a new
   path, then any call: it is not refused, and `info` still shows A's own `filePath`.
   **Save As:** still pinned to A, and Save As to A2.gh in Grasshopper: the next call is refused the same way, and
   `target` with the same id clears it.
   **Template:** if a Grasshopper template file is set, save and pin a document made from it, close it and
   make a new one: a call is refused with "was never saved".
9. **Cluster editor:** with A pinned, open a cluster in A for editing. If a bridge still answers, calls are
   refused and name the cluster's document. Record whether the connection drops instead.
10. **Move and clear:** `target` with B's id while A is focused answers `callsAllowed: false` with a
    `note`; focus B and calls work. `target` with `id='none'`: `pinned: null`, and calls follow the tab
    again. `gh_inspect(action='log')` shows a `Document pin:` line for each change.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand 1 (unpinned, calls follow the tab). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 2 (target lists and pins). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 3 (calls on another definition are refused). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 4 (what still answers). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 5 (focusing the pinned definition again). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 6 (revert keeps the pin). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 7 (close and reopen). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 8 (a copy, a save, a Save As and a template). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 9 (a cluster editor). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 10 (move and clear the pin). Left for a person: it needs two definitions and a tab switch, which stops this bridge

## VRF-037 — expressions Chunks 01–03 — stored slider values, Expression formulas, port expressions, their undo

**Status:** pending
**Added:** 2026-12-22 (expressions)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on an empty definition
holding only the Cordyceps component.

**Why this needs a human:** the rules and replies are unit-tested host-free (`Core/ControlChange`,
`Core/SliderConfig`, `Core/DataModifiers`, `Core/ExpressionComponent`), but the Grasshopper side has
only been compiled and read in decompiled source: `Core/GhControl`, that a slider rounds to its
decimals, that the Expression component is found by its type name, and that the generic undo record
restores a port's expression and its wires.

**Verify:**

1. **A slider rounds and says so:** `add type='slider' min=0 max=10 decimals=0 value='2.5'` replies
   `value: 3.0`, `requested: "2.5"` and a `note`, and the slider shows 3. `set value='7.7'` replies
   `value: "8"`, `requested: "7.7"` and a `note`, and the slider shows 8. `set value='4'` replies
   `value: "4"` with neither. `config value='5.6'` replies `value: 6.0` with both.
2. **Nothing changed, nothing to undo:** with the slider at 6, `set value='6.2'` replies
   `value: "6"`, `requested` and `note`, with no `undo` field. `config value='6.2'` does the same.
   Then right-click the slider, set Slider type to Integers, and `config decimals=1 value='7.4'`: the
   slider holds 7 and `note` says its type holds only whole numbers, not to raise `decimals`.
   On a new slider, `add` with `min=0 max=9.6 decimals=1 value='2.7'`, then `config decimals=0`:
   the reply gives `max: 10.0` and `value: 3.0`, and the slider shows the same after a solve.
3. **The other controls still set:** a panel, a toggle (`yes`) and a value list (an item's name in
   another case) each take `set`, reply with the text you sent, and come back with one Cmd+Z.
4. **Expression component:** `add type='Maths/Expression'` (use the spelling the error gives if it is
   refused), wire a slider at 3 into `x`. `set value='-x*2'` replies with that `value`; the component
   draws `-x*2` at a width that fits it, and after `recompute` it outputs -6. `get` replies
   `valueType: "expression"`, `value: "-x*2"`. One Cmd+Z brings back the previous formula with the
   wire still connected; Shift+Cmd+Z puts `-x*2` back.
5. **A formula that does not parse:** `set value='x*'` succeeds, and after `recompute`
   `gh_inspect(action='status')` lists the component with an error.
6. **Port expression on an input:** on a Circle component with a slider wired into `R`,
   `modifier param='R' expression='x*2'` replies `changed: ["expression"]`, `previous.expression: ""`
   and `modifiers.expression: "x*2"`; the port shows the expression tag and the radius doubles without
   touching the slider or calling `recompute`. One
   Cmd+Z removes it with the wire still connected and the radius back; redo restores both.
7. **Together with other modifiers:** on the same port, `modifier mapping='graft' expression='x+1'`
   is one undo step, and one Cmd+Z restores both. Then `expression=''` clears an expression, the tag
   goes, and `info` shows `expression: ""`.
8. **On an output and a free-floating param:** the same set, read, undo on a Number output (Addition's
   and Division's results are generic and refuse, naming `Param_GenericObject`; use Series' `S` output
   or any port whose `info` shows an `expression` field) and on a `Params/Number` object. Downstream
   values change and come back.
9. **Refused** (a Number Slider takes one: VRF-044 step 2): `modifier expression='x'` on a geometry port, on a Boolean Toggle and on the
   Expression component's `x` port is refused, naming the supported types, and changes nothing.
   `mapping='graft'` in the same refused call is not applied either. `mapping='graft' expression=''`
   on the geometry port, already solved and wired, does graft it and downstream recomputes at once, and `expression=''` alone there replies `mode: "read"`.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 2, 5, 9
- passed, part by hand 3 (panel, toggle and value list still set). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): that one Cmd+Z brings each back
- passed, part by hand 4 (an Expression component's formula). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): Cmd+Z and Shift+Cmd+Z with the wire kept; and that the component is drawn wide enough is seen by eye
- passed, part by hand 6 (a port expression on an input). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): Cmd+Z and redo with the wire kept; and the port's tag is seen by eye
- passed, part by hand 7 (an expression with other modifiers). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): that one Cmd+Z restores both; and the tag going is seen by eye
- passed, part by hand 8 (an output and a free-floating param). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): that the values come back

## VRF-038 — canvas-followups Chunks 01–13 — replies that say what was and was not done

**Status:** pending
**Added:** 2026-12-22 (canvas-followups)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a scratch definition.
Step 6 needs a definition saved with a plugin this Rhino does not have. Step 7 needs a component that
throws when read, for example a small test plugin whose component throws from its `Name` or
`RuntimeMessages` override; skip it, and say so, if there is none to hand.

**Why this needs a human:** what each reply says is unit-tested host-free, but the Grasshopper side
that feeds it was checked by reading and by decompiling the package only. No step has run in Rhino.

**Verify:**

1. Group slider A with a second group that holds slider B and panel C, and put B in the outer group
   too. `group_move` the outer group with `dx=100`: A, B and C each move by 100, `movedCount` is 3,
   `nestedGroups` holds the inner group's id, and both outlines still fit their objects. One Ctrl+Z
   puts all three back. Then wire a panel to the Cordyceps component, group that panel with a slider D,
   and nest this group in the outer one (create the outer group first): `group_move` on the outer group
   moves D, leaves the wired panel and names neither the panel nor its group.
2. Delete A by hand. `group_move` names its id in `notMoved`. `group_remove` with that full GUID
   replies `removedCount: 1` with the id in `notOnCanvas`; `group_move` then has no `notMoved`. One
   Ctrl+Z restores the membership entry. `group_remove` with a made-up GUID fails and changes nothing.
3. On a slider, `gh_inspect(action='tree', param='9')` and `param='nope'` give an error naming what is
   available; `param='0'`, its nickname, and no `param` give its tree. On a component, `param` works as
   before, for both sides.
4. `gh_inspect(action='trace', direction='sideways')` is an error. `outputs` on an output holding a null
   has `nulls`. `reports` does not list a script wired to the Cordyceps component, and does list another.
5. On a canvas without groups, wire slider → addition nicknamed `Sum (m)` → panel. `outline` lists the
   addition under `named:` by id, and `labels` has `Sum (m)`. Wire a Quick Graph to the slider: it is
   not under `ends:`. Inside a cluster editor, the Cluster Output is under `ends:` with its count.
6. Open the definition with the missing plugin. `gh_wire(action='connect')` to and from the placeholder
   is refused, naming its type; so is `validate`. `disconnect` removes a wire it already has.
7. With the throwing component on the canvas: `outline` lists it as `unreadable`, with `?` for what is
   unknown, and shows everything else; `disconnected`, `reports` and `gh_wire(action='list')` succeed,
   and name it in `unread` when they had to read it; `tree` with it and a slider in `ids` returns both
   trees when only its `Name` or `RuntimeMessages` throws (with `message` saying that its messages could
   not be read, if they threw at error or warning level), and the slider's tree and one error when what
   throws is something `tree` reads, such as an output's data; `recompute` completes with `solve.unreadable: 1`; `info` on another
   object by nickname works. If its nickname is what throws, `delete` of another object by nickname is
   refused with the id to pass, and `delete` with that id works.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 3
- passed, part by hand 1 (group_move moves nested groups). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents); that both outlines fit their objects is seen by eye; and the panel wired to the bridge: it wires an object into the bridge, whose inputs set its own port
- passed, part by hand 2 (group_remove drops a member that is gone). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): one Ctrl+Z restores the membership entry; the member is deleted by a tool call, not by hand
- passed, part by hand 4 (trace direction, outputs nulls, reports). Left for a person: that reports leaves out a script wired to the bridge: it wires an object into the bridge, whose inputs set its own port
- passed, part by hand 5 (outline names objects and leaves out Quick Graph). Left for a person: the Cluster Output under ends: it needs a cluster open in its editor, which no tool can open
- by hand 6 (a missing plugin's placeholder). Left for a person: it needs a definition saved with a plugin this Rhino lacks
- by hand 7 (one object that throws). Left for a person: it needs a plugin component that throws when read

## VRF-039 — sweep Chunks 01-02 — a sweep reads each value and puts the control back (#97)

**Status:** pending
**Added:** 2026-12-22 (sweep)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. Use a saved canvas with a
slider `W` (0 to 10, one decimal, at 3) feeding a Multiplication `M` (by 10), and a Python script `S`
that can be wired to `W` and sleeps for a time you can edit.

**Do VRF-040 step 1 first**, before any step here.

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
   a recording Data Recorder, each wired from `W` but not into `M`. Each is named. (Between `W` and `M`
   a Data Recorder is refused as `heldBack` instead: VRF-040 step 2.) `M` alone is not. Disabling `S` clears it.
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

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 5
- passed, part by hand 1 (rows and restore). Left for a person: that Grasshopper's undo list gained no step is read in its Edit menu: no tool reads the undo list
- passed, part by hand 2 (toggle, value list, panel and Expression). Left for a person: a check list with two items ticked is made in the value list's own menu, which no tool sets
- passed, part by hand 3 (side effects are named). Left for a person: the cluster, a plugin's component, Data Output, a panel streaming its contents and a recording Data Recorder: none is to hand or set by a tool
- passed, part by hand 6 (over budget, and a late restore). Left for a person: setting W to 7 the moment the solve ends needs a hand on the slider
- passed, part by hand 11 (refusals). Left for a person: it needs a cluster open in its editor, which no tool can open; and a slider wired into the bridge: the bridge cannot be named to any tool
- by hand 4 (Rhino stays usable during a sweep). Left for a person: a person orbits the view between solves
- by hand 7 (Escape aborts). Left for a person: it needs the Escape key during a solve
- by hand 8 (a hand on the control or the canvas). Left for a person: it needs a person to move the slider or wire by hand
- by hand 9 (a change of tab). Left for a person: it needs two definitions and a tab switch, which stops this bridge
- by hand 10 (closing the document). Left for a person: it closes the document the bridge is in

## VRF-040 — sweep-followups Chunks 01-03 — a sweep's rows are true, and its restore cannot be lost

**Status:** pending
**Added:** 2026-12-22 (sweep-followups)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. Use a saved canvas with a
slider `W` (0 to 10, at 3) and a slider `B` (0 to 10, at 10) feeding a Multiplication `M`, and a
Python script `S` that can be wired to `W` and sleeps for a time you can edit. Run it with the steps
of the sweep's own entry, VRF-039.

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

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 6
- passed, part by hand 1 (no false stop). Left for a person: the cluster and the plugin's component: neither is to hand
- by hand 2 (a Data Dam or Recorder is held back). Left for a person: no check covers this yet: follow the entry's step; it needs the dam's mode set by hand
- by hand 3 (edits that leave no undo step). Left for a person: it needs a person dragging, clicking and moving during the sweep
- by hand 4 (something that goes on computing). Left for a person: it needs Kangaroo and a Trigger
- by hand 5 (waiting for Rhino). Left for a person: it needs a second client
- by hand 7 (a lost restore is done). Left for a person: it needs a script that throws on Rhino's UI queue
- by hand 8 (removing the bridge). Left for a person: it removes, moves or duplicates the bridge the harness talks through

## VRF-041 — structured-name-errors Chunks 01–08 — codes and candidates on a refused name; the listings read the snapshot

**Status:** pending
**Added:** 2026-12-22 (structured-name-errors)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a definition with the
Cordyceps component and: two unrenamed Point parameters, a slider with the nickname `COUNT` wired into
an Addition, a group `POSTS` holding the slider and the Addition, and a scribble.

**Why this needs a human:** what a refusal and a listing say is unit-tested host-free. Which refusal
each tool action passes on, and how the reader fills the snapshot from live Grasshopper objects, are
host code that has only been compiled.

**Verify:**

1. **Before installing this build**, on the same definition, save the replies of `gh_canvas(action='list')`,
   `gh_canvas(action='list', category='Params')`, `gh_canvas(action='list', group='POSTS')`,
   `gh_canvas(action='find', nickname='COUNT', exact=true)`, `gh_canvas(action='group_list')`,
   `gh_wire(action='list')`, `gh_wire(action='list', id='COUNT')` and `gh_canvas(action='info', id='COUNT')`.
   Repeat them on this build:
   each is identical, apart from `status`.
2. **One name:** `gh_canvas(action='info', id='Pt')` fails with the sentence it always gave, plus
   `code: ambiguous_name` and two `candidates`. Pass one's `id` to `info`: it works.
3. **A removal:** `gh_canvas(action='delete', id='A+B')` (the Addition's nickname, never renamed) deletes nothing:
   `code: default_nickname`, one candidate.
4. **A wire's end:** `gh_wire(action='connect', sourceId='COUNT', targetId='nope')` has
   `code: unknown_object`, `argument: targetId`.
5. **Lists:** `gh_canvas(action='enable', ids='["COUNT","Pt"]', enabled=true)` succeeds for the slider and has
   the fields on the second entry. `gh_canvas(action='group_create', ids='["COUNT","Pt"]')` creates nothing and has
   `code: unresolved_ids` with one `unresolved` entry, `index: 1`.
   `gh_inspect(action='tree', ids='["COUNT","Pt"]')` returns the slider's tree and `unresolved`.
   `gh_document(action='sweep', control='nope', values='[1]', read='["COUNT"]')` has `code: unknown_object`
   and `argument: control`; with `control='COUNT'` and `read='["Pt"]'` it has `code: unresolved_ids` and
   `argument: read`. Neither changes the slider.
6. **A group where a component belongs:** `gh_canvas(action='get', id='POSTS')` and
   `gh_canvas(action='get', id='<id of POSTS>')` both have `code: wrong_kind` and `candidates: []`.
   `gh_canvas(action='info', id='POSTS')` has `code: unknown_object` and the group as its one candidate.
7. **A stale member:** delete the Addition by its id, then `group_list`: `POSTS` has the id in both
   `memberIds` and `notOnCanvas`. Undo in Grasshopper, and `notOnCanvas` is gone.
8. **An object that throws (only if one is at hand):** a plugin component that throws from a member
   Grasshopper itself does not call while drawing. A script component will not do: an exception in its
   code is an ordinary runtime error and appears in no `unread`. Put it in `POSTS`. `list`,
   `find(nickname='COUNT', exact=true)`, `group_list` and `gh_wire list` all answer with
   `success: true`. What each says depends on the member that throws: `list` has the object with null
   for it (name, nickname, position, category, message level or port count) and names it in `unread`;
   `find` names it only when its nickname throws; `gh_wire list` names it when its ports or wires
   throw, or when its name does and a listed wire ends at it; `group_list` never names the object, and
   has `POSTS` with `bounds: null`, named in `unread`, only when the position or bounds throw.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 2, 3, 4, 5, 6
- passed, part by hand 7 (a stale member). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): that an undo in Grasshopper takes notOnCanvas away
- by hand 1 (listings match the older build). Left for a person: it compares replies with an older build, on the same saved definition
- by hand 8 (an object that throws). Left for a person: it needs a plugin component that throws when read

## VRF-042 — rhino-server-smalls Chunks 01–05 — Rhino replies against what Rhino really did

**Status:** pending
**Added:** 2026-12-22 (rhino-server-smalls)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the parsing, the comparisons and every reply are unit-tested host-free
(`Core/BoolArguments`, `Core/BulkOutcome`, `Core/LayerReplies`). Which objects Rhino enumerates or
refuses, what a layer does when it is told to hide while current, and that the tools feed the helpers
correctly are facts of the running host, taken here from the SDK's documentation and decompiled code.

**Verify** (in an empty Rhino document with a few boxes):

1. **Booleans:** `layer_create name='L'`, move a box onto it, then `layer_delete name='L'
   deleteObjects='maybe'` answers `Invalid 'deleteObjects' value: 'maybe'. Use true/false, 1/0, or
   yes/no.`; the layer and the box are still there. `layer_delete name='L' deleteObjects='yes'` deletes both.
   `rhino_render(action='ground', groundEnabled='maybe')` answers the same way and changes nothing.
   `gh_document(action='capture_canvas', fit='maybe')` writes no file, and
   `gh_inspect(action='log', clear='maybe')` leaves the log as it was; both name the argument.
2. **Deleted and stale ids:** delete a box and keep its id. `bbox` with that id and a live one answers
   `success: false`, the deleted id in `notFound`, `objectCount: 1` and the box of the live one.
   `rhino_render(action='material_apply')` with the same two answers `total: 2`, `succeeded: 1`, the
   deleted id in `notFound`, and the live box has the material. Both with live ids only answer
   `success: true`. `rhino_render(action='zoom')` with the same two ids fits the view to the live box and
   answers `success: false`, `objectCount: 1`, the deleted id in `notFound`; with only the deleted id the
   view does not move.
3. **Locked object, material_apply:** lock a box and apply a material to it. Record whether Rhino
   refuses: a refusal answers `success: false` with the id in `failed`, and `success: true` must mean
   the box has the material.
4. **Lights:** `light_set intensity=0.5` with a light's id and a box's id answers `success: false`, "1 of 2
   match no light in the document (see notFound)", and the light changed.
5. **layer_delete:** put a free, a locked and a hidden box on layer `D`. `layer_delete name='D'
   deleteObjects='true'` answers `success: false`, the locked and the hidden one in `failed` with the
   reason, and the layer and all three boxes are still there. Unlock and show them, lock the layer, and
   repeat: refused again, all three in `failed`. Unlock the layer and repeat: `success: true`,
   `objectsDeleted: 3`, no layer `D`. Then put the same three kinds of box on a layer `E` and use
   `deleteObjects='false'`: record whether Rhino moves the locked and the hidden one. Any it refused is
   in `skipped` with the layer it is really on, and `success` agrees with whether `E` is gone.
   **Layers below it:** make `P`, `P::Empty` and `P::Full`, with a box on `P` and one on `P::Full`.
   `layer_delete name='P'`, with `deleteObjects` `'true'` and then `'false'`, answers `success: false` naming
   `P::Full` (1 object) and nothing has changed. Move that box to a new `P::Empty::Deep`: the same, naming
   `P::Empty::Deep`. Delete that box, lock `P::Empty`, make `P::Full`
   the current layer and run it with `'true'`: record whether Rhino deletes the locked layer; the expected
   reply is `success: true` with all three in `childLayersDeleted`, and the panel shows none. Then confirm
   the premise: with a box on a child layer, does Rhino itself refuse to delete the parent
   (`rhinoscriptsyntax.DeleteLayer('P')` answers False in a Grasshopper Python script that sets
   `scriptcontext.doc` to the Rhino document first)?
6. **place_image:** place a picture with a `name`, lock it, and place it again with `replace='true'`:
   `success: true`, `replaced: 0`, the locked one in `notReplaced`, a `note` counting it, two pictures
   in the scene. Unlock both and repeat: `replaced: 2`, `notReplaced: null`, one picture.
7. **layer_set on the current layer:** `layer_set visible='false'` on the current layer. If Rhino ignores
   it: `success: false`, `notApplied: ["visible"]`, `visible: true`, and an error naming the current
   layer. If Rhino hides it: `modified: ["visible"]`. The Layers panel must agree with the reply. Same
   with `locked='true'`, and with a color in the same call: the color is in `modified` and did change.
8. **layer_set, already so and under a hidden parent:** `layer_set visible='true'` on a visible layer
   answers `alreadySet: ["visible"]`, `modified: []`. Hide a parent layer, then `layer_set visible='true'`
   on its child, then `visible='false'`: record both replies, then show the parent. The child must be what
   the `note` of the last reply said it would be.
9. **Hidden objects:** hide one box, and put another on a hidden layer. `objects` lists both with
   `visible: false`, and the free ones with `visible: true`. `objects includeHidden='false'` lists neither.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 4, 6, 9
- passed, part by hand 1 (booleans). Left for a person: that capture_canvas wrote no file: the refusal is checked, the folder is not
- passed, part by hand 2 (deleted and stale ids). Left for a person: that the live box has the material: no tool reads an object's material
- by hand 3 (a locked object and material_apply). Left for a person: the entry asks for a record of what the host does; no check makes one yet
- by hand 5 (layer_delete). Left for a person: the entry asks for a record of what the host does; no check makes one yet; it also needs rhinoscriptsyntax
- by hand 7 (layer_set on the current layer). Left for a person: the entry asks for a record of what the host does; no check makes one yet
- by hand 8 (already so, and under a hidden parent). Left for a person: the entry asks for a record of what the host does; no check makes one yet

## VRF-043 — rhino-server-smalls Chunk 06 — the listener still accepts and stops promptly; logs name the port

**Status:** pending
**Added:** 2026-12-22 (rhino-server-smalls)
**Where to verify:** Rhino 8 + Grasshopper with two Cordyceps components on two ports.

**Why this needs a human:** the delays and the wait's response to a stop are unit-tested host-free
(`Core/AcceptBackoff`). That the loop in `McpServer.cs` uses them correctly was only read, and a
failing accept cannot be provoked on demand.

**Verify:**

1. **Port in the log:** send `curl -X POST http://127.0.0.1:<second port>/mcp -H 'Accept: application/json'
   -d 'not json'`. It answers 400, and `gh_inspect(action='log')` has `Malformed request (port <second port>)`.
2. **Stop and start:** change one component's `HttpPort` input to a free port and back several times. Each
   stop is prompt, the old port is free at once, and the server answers on the new one. The log has no `Listener error`.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1
- by hand 2 (stop and start promptly). Left for a person: it removes, moves or duplicates the bridge the harness talks through

## VRF-044 — canvas-smalls Chunks 01–11 — bake's layer, a slider's expression, and what a reply says about odd states

**Status:** pending
**Added:** 2026-12-22 (canvas-smalls)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a throwaway definition saved
to disk, holding a Circle, a Number Slider (0 to 10, one decimal) and the Cordyceps component.

**Why this needs a human:** the rules and reply shapes are tested without Rhino. What Rhino's layer table,
Grasshopper's slider and its undo do was read in the decompiled SDK and not run.

**Verify:**

1. **Bake, no layer (#164):** in Rhino, make `Walls::Inner` and set it current.
   `gh_canvas(action='bake', id='<circle>')` replies `layer: "Walls::Inner"`, and the circle is on it.
   With `layer='Baked'` (not there yet) it creates that layer and replies `Baked`. The current layer is unchanged.
2. **Slider expression (#168):** set the slider to 5.
   `gh_canvas(action='modifier', id='<slider>', expression='x*2')` succeeds with one `undo`. The slider
   shows the expression in its right-click menu and outputs 10. `get` and `config` with `decimals=1`
   reply `value` 10, `expression: "x*2"`, `sliderValue` 5; `info` has it under `modifiers`. Ctrl+Z removes
   it and the output is 5 again. Set it again, then `expression=''` clears it.
3. **A bound that rounds (#169):** `config` with `max=10.04` replies `max: 10` and no `undo`, and Ctrl+Z
   undoes the step before it. `max=12` has an `undo`, and Ctrl+Z restores 10. On a slider of type Even
   from 2 to 4, `max=2` has no `undo`, and nor has it on one of type Integer from 2 to 3.
4. **Nested groups (#171):** group the Cordyceps component alone, then group that group with the Circle.
   `group_list` shows the outer group and not the inner. Remake them in the other order, the outer group
   first: the same.
5. **Pin (#165, #173):** with a Grasshopper template file set, save and pin a document made from it, close it
   and make a new one. Any `gh_canvas` call answers `code: "pin_mismatch"`, and `error` says it was never
   saved and is most likely a new document from the same template. Clear the pin, close every document:
   if a client still answers, `gh_canvas(action='list')` has `code: "no_document"`.
6. **Save (#167):** `gh_document(action='save')` to a new path; `info` still shows the document's own
   `filePath`, and Ctrl+S writes to that file.
7. **A throwing object (#170, #172), if a plugin that throws is at hand; otherwise record it as not run:**
   `validate`, `zoom` without an `id`, and `capture_canvas` succeed and name it in `unread`. Run `find` three times: the
   log has its exception once. Clear the log and run `find` again: it is there again.
8. **Nothing focused (#166), if it can be arranged:** start a long solve, close every tab but keep the
   client connected. `gh_inspect(action='connection')` names no focused document.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1
- passed, part by hand 2 (a slider's own expression). Left for a person: the expression in the slider's right-click menu is seen by eye; and it needs the undo key, which no tool sends (gh_document undo is closed to agents): Ctrl+Z removes it
- passed, part by hand 3 (a bound that rounds). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): that Ctrl+Z undoes the step before, and restores 10
- by hand 4 (nested groups around the bridge). Left for a person: it groups the bridge, which no tool resolves (group_create answers 'Component not found' for its GUID)
- by hand 5 (pin and no document). Left for a person: it needs a template file and every document closed
- by hand 6 (save writes a copy). Left for a person: it needs Ctrl+S by hand
- by hand 7 (a throwing object and the log). Left for a person: it needs a plugin component that throws when read
- by hand 8 (nothing focused). Left for a person: it needs every tab closed during a solve

## VRF-045 — batch Chunks 01-03 — a batch is all or nothing, and matches the single actions (#96)

**Status:** pending
**Added:** 2026-12-22 (batch)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a saved canvas that has a
slider nicknamed `W` (0 to 10) feeding a Multiplication nicknamed `M`. Take a snapshot first.

**Why this needs a human:** reading the steps, the names, the limits and the replies are tested. That
Grasshopper's objects can be built, set and checked before they are in a document, that one undo step
holds a whole batch, and that the single actions still behave after sharing their code with it, are
compiled and were read in decompiled Grasshopper. None has run.

**Verify:**

1. **A batch is done:** `gh_canvas(action='batch', timeout=30, steps='[{"action":"add","type":"Number
   Slider","x":0,"y":300,"max":10,"value":4,"ref":"r"},{"action":"add","type":"Curve/Circle","x":250,"y":300,"ref":"c"},{"action":"connect","from":"r","to":"c.Radius"},{"action":"set","id":"W","value":7},{"action":"move","id":"M","x":400,"y":0},{"action":"group_create","name":"Ring","ids":["r","c"]}]')`.
   Everything is on the canvas, a circle of radius 4 shows, `W` holds 7, `results` has six entries with
   real ids, `solve.state` is `completed`.
2. **One undo step:** press Ctrl+Z once. All six changes are gone. Redo once: all are back, the wire and the group's
   members included.
3. **Redo with the target added first:** a batch that adds the circle before the slider, then connects
   them. Undo, redo: the wire is back.
4. **Nothing on a mistake:** send step 1's batch with `"type":"Circle"` and `"id":"Wx"`. `success` is
   false; `failed` has step 1 (`ambiguous_name`, with `matches`) and step 3 (`unknown_object`); `notChecked` has steps 2 and 5. The canvas is unchanged, and Grasshopper's undo list has no new
   entry.
5. **Order:** add a slider with ref `s` and `max` 10, set `s` to 8, then set `s` to 3. It holds 3. Then a
   batch that adds the same slider and sets it to 50 is refused with the range 0 to 10.
6. **A loop made by the batch alone:** add two Multiplications `a` and `b`, connect `a` to `b.A` and `b`
   to `a.A`. The second connect is refused, and nothing is added.
7. **Into an existing object:** a batch that adds a slider and connects it to `M.B`. `M` recomputes. Undo:
   the wire and the slider are gone and `M`'s other wires are intact.
8. **Without `timeout`:** the reply has `solve: {state: "scheduled"}` and comes back before a slow
   definition has solved. With the solver off, `solve.state` is `solver_disabled` and `success` is true.
9. **A busy batch:** 200 adds in one call. Note how long Rhino is held.
10. **The single actions still work**, each undone by one Ctrl+Z: `add` a slider with `max` and `value`,
    and one with `value` outside the range (refused); `move` one object, and one to where it already is
    (no `undo` in the reply); `group_create` with a colour and members; `move` that group, then the same two
    as one batch with a ref for the group: both answer alike, and both are refused with `code: "wrong_kind"` and
    the `group_move` advice, since a group has no position of its own (VRF-046 step 5; the smoke run of
    2026-12-24 saw it so, and the refusal is deliberate, `IdBatch.GroupHasNoPosition`); `gh_wire` `connect`, a connect
    that closes a loop (refused), and `validate`; `gh_document(action='recompute')` reports its solve.
11. **Deleting still works:** add and wire a component, then `delete` it. No error appears in `gh_inspect(action='log')`,
    and what it fed recomputes.
12. **Both ends wrong:** a batch with one `connect` step whose `from` names no object and whose `to` names a
    port `M` does not have. `failed` has two entries for the step, `argument` `from` (`unknown_object`)
    and `to` (with `availableInputs`). `gh_wire` `connect` with the same ends reports the source alone.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 5, 6, 8, 9, 11, 12
- passed, part by hand 1 (a batch is done). Left for a person: that the circle shows in Rhino's viewport is seen by eye (its radius is read from its output)
- passed, part by hand 3 (redo with the target added first). Left for a person: the undo and redo: it needs the undo key, which no tool sends (gh_document undo is closed to agents)
- passed, part by hand 4 (nothing on a mistake). Left for a person: that Grasshopper's undo list gained nothing is seen in its Edit menu
- passed, part by hand 7 (into an existing object). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): the undo that removes the wire and the slider
- passed, part by hand 10 (the single actions still work). Left for a person: it needs the undo key, which no tool sends (gh_document undo is closed to agents): that one Ctrl+Z undoes each
- by hand 2 (one undo step). Left for a person: it needs the undo and redo keys
- noted by batch-busy: 200 adds held the call 263 ms; the solve after them took 218 ms

## VRF-046 — per-action-arguments Chunks 01–04 — a call uses every argument it is given, or is refused

**Status:** pending
**Added:** 2026-12-22 (per-action-arguments)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a new empty definition.

**Why this needs a human:** the rule, the metadata and every refusal's wording are tested without Rhino,
and a guard test reads the tools' source to check that each action's help names what its code reads. That
the MCP layer delivers an omitted argument as its default (so it is not refused), that Grasshopper ignores a
position set on a group, and that a `float` coordinate beyond range really becomes infinity were read, not run.

**Verify:**

1. **Unused, refused:** `gh_document(action='save', path='<tmp>/a.gh', timeout=5)` is refused with
   `code: "unused_argument"`, `unused: ["timeout"]`, and no file is written. The same call without
   `timeout` saves.
2. **Defaults are not "given":** `gh_canvas(action='add', type='Panel', x=0, y=0)` succeeds (no slider
   argument is refused, although the MCP client may send their defaults). `gh_canvas(action='help')` lists
   `conditions` under `delete` (`id` not used when `ids` is given).
3. **A condition:** `gh_canvas(action='delete', id='<panel id>', ids='["<panel id>"]')` is refused naming
   `id`, and the panel is still there.
4. **Slider arguments on another type:** `gh_canvas(action='add', type='Panel', x=0, y=100, value='hi')` is
   refused naming `value`, and no second panel appears. `add` with `type='Number Slider', min=0, max=10,
   value=4` still makes a slider holding 4.
5. **A group is not moved:** put the panel in a group (`group_create`), then `gh_canvas(action='move',
   id='<group id>', x=500, y=500)`: refused with `code: "wrong_kind"` and the `group_move` advice; the
   panel has not moved. `group_move` with that id, `dx=50, dy=0` moves the panel 50 to the right.
6. **Beyond the canvas:** `gh_canvas(action='move', id='<panel id>', x=1e39, y=0)` and
   `gh_canvas(action='view', centerX=1e39)` are refused naming the argument; the panel and the view are
   where they were. `group_move` with `dx=3e38` twice: the first succeeds or is refused, and the second
   is refused naming the panel, which is still drawn and can still be zoomed to.
7. **A batch step:** `gh_canvas(action='batch', steps='[{"action":"add","type":"Panel","x":0,"y":0,"min":1}]')`
   is refused naming step 0's `min`, and nothing is added.
8. **Zoomable index:** on a Merge component, `zoomable` with `operation='add', index=-3` is refused; the
   component keeps its inputs. Leaving `index` out adds an input at the end.
9. **config, the other kind:** add a Number Slider and a Value List. `config` on the slider with
   `items='[{"name":"A","value":"1"}]'` and `config` on the value list with `min=0` are both refused with
   `unused_argument`, and neither changes.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- FAILED 6 (beyond the canvas): positions: KNOWN PRODUCT DIFFERENCE: the refusal names the panel only by its nickname, which is empty: "The offset would take '' off the canvas: its 'x' is 6E+38, which is beyond what the canvas can hold (3.4E+38 either way). Nothing was moved." (the queue step says: the second is refused naming the panel). Left for a person: that the panel far off is still drawn and can be zoomed to: zooming the canvas to x=3e38 risks Grasshopper's drawing on the only live Rhino, so a person watches it
- passed: 1, 2, 3, 4, 5, 7, 8, 9
- noted by positions: the first group_move by 3e38 succeeded

## VRF-047 — working-method Chunk 02 — the benchmark's reference calls reach their goals in a real Grasshopper

**Status:** pending
**Added:** 2026-12-22 (working-method)
**Where to verify:** Rhino 8 + Grasshopper with a new, unsaved definition holding only the Cordyceps component.

**Why this needs a human:** the runner is tested against the smoke harness's fake server, whose replies are
written by hand. Whether a real Grasshopper answers the six reference sequences the same way, and is empty
again afterwards, needs a running Rhino.

**Verify:**

1. `python3 scripts/smoke/benchmark.py --json /tmp/benchmark.json` prints six tasks, each `reached` `yes`, with
   1 error for `bad-name` and for `half-done` and 0 for the others, and exits 0. If a task is not reached,
   the line under it says why: decide whether the runner or the product is wrong.
2. The canvas holds only the Cordyceps component afterwards, and nothing is printed as `left behind`.
3. Place a slider by hand and run it again: it answers `Not run`, and the slider is untouched.
4. Optional, and what #98 still needs: give an agent the text of one task from `--list` and an empty
   definition, once with and once without `gh://docs/best-practices`, and replay the calls of each with
   `--task NAME --calls FILE`. Record both rows in #98.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 2, 3
- by hand 4 (an agent with and without the guide). Left for a person: it needs an agent and a person to compare its two runs

## VRF-048 — tidy-names Chunks 01–03 — the plugin still loads and serves its prompts, guides and tools after the renames

**Status:** pending
**Added:** 2026-12-22 (tidy-names)
**Where to verify:** Rhino 8 + Grasshopper on a new, empty definition, with the `.gha` built from `develop` after
this merge installed in place of the released one, and an MCP client connected.

**Why this needs a human:** the tool classes moved folder and namespace, the prompt templates moved folder, and
every tool now calls the parse and reply helpers directly. The build proves they compile, and a test proves that
every name the registries load is embedded from a file that exists. That the plugin loads in Rhino, that its
tools are found and named as before, and that each prompt and guide returns its own text rather than
"Template '…' not found." or "Documentation content coming soon", needs a running Rhino.

**Verify:**

1. **It loads:** place the Cordyceps component; it starts its server, and `gh_inspect(action='connection')`
   answers. `tools/list` names the same seven tools as before: `gh_canvas`, `gh_wire`, `gh_script`,
   `gh_inspect`, `gh_document`, `rhino_scene`, `rhino_render`.
2. **Prompts:** `prompts/list` names `create_parametric_geometry`, `debug_data_mismatch`,
   `setup_script_component`, `optimize_canvas` and `plan_definition`. `prompts/get` of each, with its
   arguments filled in, returns the template with those values in it, and none says "not found".
3. **Guides:** `resources/read` of `gh://docs/getting-started`, `gh://docs/best-practices`,
   `gh://docs/common-errors` and `gh://patterns/grid-array` each returns the guide's own text, not
   "Documentation content coming soon". `resources/list` describes `gh://docs/common-errors` without
   "connection failed".
4. **Replies:** a refusal and a success from a Grasshopper tool and a Rhino tool read as before:
   `gh_canvas(action='info', id='nothing-here')` answers `success: false` with `code: "unknown_object"`;
   `rhino_scene(action='layer_set', name='Default', visible='maybe')` answers the boolean error and changes
   nothing; with a light in the document (add one with `light_add` if there is none), `rhino_render(action='light_list')`
   succeeds and gives each light's `color` as `#RRGGBB`, and `material_list` gives a PBR material's `baseColor` the same way.
5. **Help text:** `gh_document(action='help')` says, under `sweep`, that a second sweep is refused while one is
   running or has not put its control back; `gh_canvas(action='help')` lists `Python 3 Script` among the
   names that always mean the built-in type, and its note on refused names lists `pin_mismatch`,
   `no_document` and `unused_argument`.
6. **A throwing object, if a plugin that throws when asked its nickname's default is at hand; otherwise record
   it as not run:** `gh_canvas(action='delete', id='<its nickname>')` is refused with `code: "default_nickname"`,
   and `error` says it threw when asked, not that every new one gets the name, and asks for its id without
   suggesting a rename.

**Hand run 2026-12-23** (Cordyceps 1.5.0+build20261223142337, darwin, by the agent through the bridge, `develop` at 0b2aa22):
- passed: 1 (the component starts its server, `connection` answers, `tools/list` names the seven tools), 2 (five prompts; each returns its template with its arguments filled in, none "not found"), 3 (the four guides return their own text; the `common-errors` listing has no "connection failed"), 4 (`unknown_object`; the boolean error with nothing changed; a light's `color` and a PBR material's `baseColor` as `#RRGGBB`), 5 (the sweep tip names the refusal of a second sweep; `Python 3 Script` and the three codes are in the `gh_canvas` help)
- not run 6: no plugin that throws when asked its nickname's default was at hand
- noted: a new point light reported color `#FFFEFF` (#219)

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 1, 2, 3, 4, 5
- by hand 6 (a throwing object). Left for a person: it needs a plugin component that throws when read

## VRF-049 — live-findings Chunks 01–02 — a tool call answers during a solve; a file that is not a picture is refused

**Status:** pending
**Added:** 2026-12-23 (live-findings)
**Where to verify:** Rhino 8 + Grasshopper on a new, empty definition in an empty model, with the `.gha` built
from this branch, and the smoke harness or an MCP client connected.

**Why this needs a human:** the stall was in how Rhino's own UI-thread queueing behaves on macOS, which no test
without Rhino can show, and the fix was read and proven on macOS only: the Windows native side of
`RhinoApp.InvokeOnUiThread` was not read, and no dialog was open during the proof. The picture check's first
guard is host-free and tested; that nothing in the model changes on a refusal needs a model.

**Verify:**

1. **A call answers during a solve:** start a solve of ten seconds or more (a script component that sleeps),
   and two seconds in call `gh_inspect(action='connection')`: it answers within a second and reports
   `grasshopper.solving: true`. A second `gh_document(action='recompute')` is refused as busy at once.
2. **The same on Windows.** Record the time the probe took.
3. **Behind a dialog:** open Rhino's Save dialog by hand and call `gh_inspect(action='connection')`: it
   answers at once and says a human is needed, and later calls keep answering.
4. **A picture that is not one:** `rhino_scene(action='place_image', path=<a text file named x.png>,
   replace='true', …)` over an existing picture of the same name is refused with "File is not a recognized
   image", the old picture is still there, and no layer was created. The same for a text file named
   `x.tga`. A real `.tga`, `.hdr` or `.exr` picture is placed.

**Hand run 2026-12-23** (Cordyceps 1.5.0+build20261223145418, darwin, by the agent through the bridge):
- passed: 1 (the probe, sent 2.0 s into a ten-second solve, answered in 0.00 s with `solving: true`; before
  the fix it took 8.3 s and said `solving: false`; smoke check `solve-busy` passes, the busy refusal included)
- passed: 4, the refusal and the kept picture (smoke check `image-replace` passes); the `.tga`, `.hdr` and
  `.exr` halves were not run
- not run: 2 (no Windows machine), 3 (no dialog was opened)

**Hand run 2026-12-23, final build** (Cordyceps 1.5.0+build20261223155038, darwin, by the agent through the bridge,
after the review's fixes):
- passed: 1 again (probe 2.0 s into the solve answered in 0.00 s with `solving: true` and a hint; smoke run 5:
  44 checks pass, none fail, nothing left behind)
- passed: 4 for the refusals: a text file named `bad.png` over an existing picture (the picture stayed), a text
  file named `notes.tga`, one named `notes.pcx`, and a QuickTime header named `clip.heic` were each refused
  with "File is not a recognized image" and no layer was made
- not run: 2 (no Windows machine), 3 (no dialog was opened), and the placing of a real `.tga`, `.hdr` or
  `.exr` picture in step 4 (none at hand; the signatures are unit-tested)

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand 1 (a call answers during a solve). Left for a person: solve-busy decides the same thing as 012.probe and 012.busy; read its result there
- by hand 2 (the same on Windows). Left for a person: it needs a Windows machine
- by hand 3 (a call answers behind a dialog). Left for a person: open a Save dialog by hand and call connection
- by hand 4 (a file that is not a picture is refused). Left for a person: image-replace decides the refusal as 007.image; the rest needs real .tga, .hdr and .exr files

## VRF-050 — pre-release-fixes Chunks 01–05 — refusals that change nothing, names that mean one thing, replies that say what was done

**Status:** pending
**Added:** 2026-12-24 (pre-release-fixes)
**Where to verify:** Rhino 8 + Grasshopper on a new, empty definition in an empty model, with the `.gha` built
from this branch, and the smoke harness or an MCP client connected.

**Why this needs a human:** the name rule, the render-settings checks, bake's outcome and the loop decision are
host-free and tested, but what they are handed is Rhino's: its layer, material and environment tables (whether it
keeps two materials of one name, whether `Materials` lists legacy materials as read), its undo list, whether every
`RenderSettings`, `GroundPlane`, `Skylight` and `Sun` setter writes through at once (read in the decompiled SDK and
runtime; the native macOS setter was not read), whether `Objects.Add*` returns an empty id for geometry it refuses on
macOS, and what `IGH_Goo.IsValid`, `IsValidWhyNot` and `TypeName` give. That Grasshopper accepts a wire that closes a
loop and reports it at the next solve was read in its source and then seen once (below); no feedback component
(HoopSnake) was tried.

**Run once by the builder (2026-12-24, macOS, Rhino 8.38, the merged `develop` build, by MCP calls with the screen
locked):** steps 2, 3, 4, 7 and 8 as written; of step 1, a made material applied twice and made again
(`alreadyExists: true`, one material listed), not the two-of-one-name cases, which need the panels; of step 5, every
refusal and that the settings read back unchanged, not the Undo list; of step 6, the numbers-only, `New::Deep`,
`Other::`, mixed-output and empty-output cases, not the Undo list, Ctrl+Z or the invalid item. All answered as written
here, after one correction: a looped component reports `Recursive data stream found, this component depends on
itself`, where step 8 and the guides named only the parameter's `Cyclical data stream detected…`. One `recompute`
sent straight after a `connect` answered `success: false` with no `solve`; its error was not captured and eight
further tries succeeded. The entry stays pending for what needs a person: the panels, the Undo list, and HoopSnake.

**Verify:**

1. **A material or environment name means one (#227):** in Rhino's Materials panel make two materials named `Twin`
   (duplicate one and rename the copy; if Rhino will not keep the name, name the copy `twin`), and in the
   Environments panel two environments named `Sky` the same way. Bake or draw a box.
   - `rhino_render(action='material_apply', ids='["<box id>"]', material='Twin')` answers `success: false`,
     `Material name 'Twin' is ambiguous: 2 materials have it: 'Twin' (id …), 'twin' (id …). Pass the id of the one
     you mean`, and the box keeps its material. The same call with `material='<one of those ids>'` succeeds, and
     `material` is that one's name.
   - `material_texture`, `material_delete name='Twin'`, `ground material='Twin'`, `env_set environment='Sky'`,
     `env_delete name='Sky'` and `skylight customEnvironment='Sky'` are each refused the same way (`Environment
     name 'Sky' is ambiguous: …` for the last three), and `material_list` and `env_list` show nothing removed.
     `material_delete name='<id>'` succeeds with `deleted: true` and that material's own `name` and `id`.
   - `material_create name='Twin'` and `env_create name='Sky', color='#87CEEB'` are refused with `… Choose a name
     no other material has` (`… environment has`), and nothing is created.
   - `material_apply material='0'`, with no material named `0`, answers `Material '0' not found`; it used to
     apply legacy material 0 when the table had one.
   - A material only the legacy table has: in Rhino's Python editor run `import Rhino, scriptcontext as sc;
     m = Rhino.DocObjects.Material(); m.Name = 'OldOnly'; sc.doc.Materials.Add(m)`. `material_apply
     ids='["<box id>"]', material='OldOnly'` succeeds with `material: "OldOnly"`, and the box's object properties
     show that material. Record whether `material_list` shows `OldOnly`.
   - A render material in use is not ambiguous with its own legacy entry: `material_create name='Painted'`, then
     `material_apply ids='["<box id>"]', material='Painted'` succeeds. Draw a second box: `material_apply
     ids='["<second box id>"]', material='Painted'` succeeds too, with `material: "Painted"`, not `Material name
     'Painted' is ambiguous: …`.
2. **A layer name means one layer (#227):** `rhino_scene` `layer_create name='A'`, `name='B'`, `name='Walls'
   parent='A'`, `name='Walls' parent='B'`, `name='C'`, `name='Only' parent='C'`; put an object on `A::Walls`.
   - `objects layer='Walls'` answers `success: false`, `Layer name 'Walls' is ambiguous: 2 layers have it. Use a
     full path: 'A::Walls', 'B::Walls'`. `objects layer='a::walls'` lists the object on `A::Walls` and nothing on
     `B::Walls`.
   - `select layer='Walls'` is refused the same way and the selection is as it was. `layer_create name='Sub',
     parent='Walls'` answers `parent: Layer name 'Walls' is ambiguous: …` and makes nothing.
   - With a component whose output is a circle on the canvas, `gh_canvas(action='bake', id='<it>', layer='Walls')`
     is refused the same way, and `layers` shows no new top-level `Walls`. `bake layer='Only'` bakes onto
     `C::Only` (the reply's `layer` is `"C::Only"`), and `layers` shows no top-level `Only`.
3. **`objects` refuses a filter it cannot read (#188):** `objects type='nosuch'` answers `Unknown type filter:
   'nosuch'. Use brep, curve, mesh, point, surface, annotation, extrusion, subd, pointcloud, hatch, light — or
   'all' to list every type`; `objects layer='NoSuchLayer'` answers `Layer 'NoSuchLayer' not found`; both
   `success: false` with no `objects`. `objects type='all'` lists everything.
4. **`layer_create` looks where it would make the layer:** with a top-level `X`, `layer_create name='X',
   parent='A'` answers `created: true` and `fullPath: "A::X"`; the same call again answers `alreadyExists: true`
   with `fullPath: "A::X"`. `layer_create name='X', color='notacolor'` answers `Invalid color: notacolor`.
5. **A refused render setting changes nothing (#187):** read `rhino_render(action='sun')` and note Rhino's Undo
   list (Edit menu).
   - `sun sunEnabled='true', azimuth=90, sunAltitude=120` answers `success: false`, `Invalid sunAltitude: 120 (must
     be -90 to 90).`; a second `sun` read shows `enabled` and `azimuth` as before, and the Undo list has no new
     `Cordyceps sun`. The read itself added no Undo entry either.
   - `sun azimuth=400, dateTime='never'` names both values in one error.
   - `settings colorTop='#FF0000', colorBottom='notacolor'` is refused and `colorTop` reads as before.
     `ground groundEnabled='true', material='NoSuch'` answers `Material 'NoSuch' not found` and `enabled` reads as
     before. `skylight skylightEnabled='true', shadowIntensity=-1` answers `Invalid shadowIntensity: -1 (must be a
     finite number >= 0).` and `enabled` reads as before.
   - `ground material='<a material's id>'` succeeds with `material` in `modified`, and the ground plane shows it in
     Rendered mode.
6. **`bake` says what it did not bake (#184):** count the layers and note the Undo list.
   - A `Maths/Addition` component with two numbers in: `bake id='<it>'` answers `success: false`, `Nothing was
     baked: none of the 1 items could be baked (see skipped)`, `itemCount: 1`, `skipped: [{output, index: 0, type, reason: "not geometry, so there is
     nothing to bake"}]` (`output` the output's nickname, `type` as Grasshopper names it), and the Undo list has no new `Cordyceps bake`. With `layer='Fresh'` it answers the same
     with `layer: null`, and `layers` has no `Fresh`. With `layer='Fresh::Sub'` it answers the same with
     `layer: null`, and `layers` has neither `Fresh` nor `Fresh::Sub`; the Undo list has no new `Cordyceps bake`.
   - With a component whose output is a circle, and no layer `New` in the model: `bake layer='New::Deep'` succeeds
     with `bakedCount: 1` and `layer: "New::Deep"`; `layers` shows a top-level `New` with `New::Deep` under it,
     and the circle is on `New::Deep`. One Ctrl+Z in Rhino removes the circle. `bake layer='Other::'` answers
     `Invalid layer path 'Other::': empty segment`, and `layers` has no `Other`.
   - An `Evaluate Curve` component with a curve and one parameter wired in: `bake` succeeds with `bakedCount: 1`, `itemCount: 3`, the point in
     `objectIds`, and the vector and the number in `skipped`, with a `note` `2 of 3 items were not baked: …`.
   - A `Maths/Addition` component with nothing wired in (its output holds no items): `bake` succeeds with `itemCount: 0` and the note
     `The component's outputs hold no items, so there was nothing to bake. …`.
   - If an invalid item can be made upstream (a degenerate curve), its `reason` starts `the geometry is not
     valid`; with only that item and `layer='Gone'`, the reply has `layer: null`, `layers` has no `Gone`; record whether
     the Undo list has a new `Cordyceps bake`. Otherwise record it as not run.
   - The case its review found untested: a bake onto a new nested path `P::Q` whose items are geometry but
     none is baked, where Rhino deletes `Q` again but keeps `P`. The reply's `layer` should then be `"P"`, the
     deepest layer made for the bake that stayed (and `"P::Q"` if both stayed), not null. This cannot be
     provoked by hand: `ActionBake` in `src/Cordyceps/Tools/GhCanvasTool.cs` creates the layers and removes
     them again inside one call on Rhino's UI thread, so nothing a person does lands between the two, and no
     way is known to make Rhino refuse to delete a fresh, empty layer it has just made. Record it as not run;
     the reply's rule was read in `ActionBake`, not seen.
7. **One failed object is at the top of the reply (#218):** `gh_canvas(action='move', id='nosuch', x=0, y=0)`
   answers `success: false`, `error: "No object named 'nosuch'."`, `code: "unknown_object"` and `candidates` at the
   top, with `total: 1` and the same in `results[0]`. `preview ids='["nosuch"]', enabled='false'` answers with that
   same `error` and `code`, not `1 of 1 id(s) failed — see results`; `enable` likewise.
8. **`connect` makes a loop when asked (#131):** add two `Maths/Addition` components `P` and `Q`, and wire `P`'s
   output into `Q`'s `A`.
   - `gh_wire(action='connect', sourceId='Q', sourceParam='R', targetId='P', targetParam='A')` answers `success:
     false`, `This wire closes a loop: …`, ending `If you want the loop, gh_wire(action='connect') makes it with
     allowLoop=true`; nothing is wired. `validate` with the same ends answers the same error.
   - The same `connect` with `allowLoop=true` succeeds, with `loop` naming both objects and ending where it
     started. After `gh_document(action='recompute')`, `gh_inspect(action='status')` shows `Recursive data
     stream found, this component depends on itself` on `P` (a loop through a parameter shows `Cyclical data stream
     detected, parameter … is recursive.` on the parameter instead), and the next calls keep answering.
   - `validate` with `allowLoop=true` is refused with `code: "unused_argument"`.
   - A Number parameter `N`: `connect sourceId='N', targetId='N', allowLoop=true` is refused, the error ending
     `Grasshopper ignores a wire from a parameter to itself, so none can be made`.
   - If HoopSnake or another feedback component is installed, the loop it needs is made with `allowLoop=true` and
     runs; otherwise record it as not run.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- passed: 2, 3, 4, 7
- passed, part by hand 6 (bake says what it did not bake). Left for a person: Rhino's Undo list is read by eye, a degenerate curve is not made, and Ctrl+Z is pressed in Rhino
- passed, part by hand 8 (connect makes a loop when asked). Left for a person: a feedback component (HoopSnake) is not installed
- by hand 1 (a material or environment name means one). Left for a person: two materials of one name are made in Rhino's Materials panel, and a legacy-only one in its Python editor
- by hand 5 (a refused render setting changes nothing). Left for a person: Rhino's Undo list is read by eye before and after

## VRF-051 — bounded-ui-wait Chunk 01 — no call waits more than 30 s for Rhino, and a call that gave up never runs later

**Status:** pending
**Added:** 2026-12-24 (bounded-ui-wait)
**Where to verify:** Rhino 8 + Grasshopper on macOS, on a new, empty definition in an empty model, with the `.gha`
built from this branch and an MCP client connected; step 1 also on a build from before it (1.5.0); step 8 on Windows.

**Why this needs a human:** the start-or-cancel decision, the shared 30 s budget and each refusal's wording are
host-free and tested, the race with real threads (`BoundedUiInvokerTests`, `UiWaitRefusalTests`). What they are
handed is Rhino's, and was read, not seen: that `InvokeHelper` drops the callbacks queued behind one that throws
(decompiled 8.0.23304 and 8.38), that on macOS the post returns once the main thread has processed it whether or
not its callback ran (`otool` on `RhCommon.framework`), and whether a dialog's modal run loop runs posted work.
The cause each refusal names comes from the live heartbeat and solve state, which only a running Rhino produces.
The Windows native side of `RhinoApp.InvokeOnUiThread` was not read. Steps 1, 2 and 4 and part of 7 were run
once by the builder on macOS, Rhino 8.38, on 2026-12-24 (what was seen is in `build-plan-bounded-ui-wait.md`, under
Live proof). Step 5 was run once the same day on the merged `develop` build with a dialog made for it (an Eto
modal dialog shown by a script, which closed itself after 45 s): `list`, `outline` and `add` each answered in under
0.1 s while it was open, `add` changed the canvas, and `modal_inferred` stayed false in all 47 one-second polls. That
is the second outcome step 5 allows on macOS (the dialog's run loop runs posted work). Rhino's own Options dialog,
opened by hand, was not tried. Steps 3, 6 and 8 have not been run live.

**Verify:**

1. **A dropped callback no longer hangs the bridge (#185):** run the lost-callback script with Rhino's
   `rhinocode`: `"/Applications/Rhino 8.app/Contents/Resources/bin/rhinocode" script scripts/smoke/repro/lost_callback.py`
   From background threads it
   posts a callback that holds Rhino's UI thread for 3 s, then one that raises, then sends `gh_document(action='info')`
   so that Cordyceps's callback is queued behind the raising one; at 50 s it sends a second `info`. It writes one
   JSON line per event to `cordyceps-lost-callback-repro.jsonl` in the temp directory (the path is in the file's `start` line and the script's `OUT`), with `health` lines at 10 s and 35 s and
   `verdict` lines at about 70 s and 180 s.
   - Before this branch: the first call never answers (no answer when the script gives up at 150 s), and the second
     fails after about 120 s with `Document is busy` or never answers; `/health` answers throughout. Restart Rhino
     afterwards.
   - On this branch: the first call fails at about 30 s with `Rhino did not start this call within 30 s: Rhino took
     the request off its queue without running it. …`, and the second succeeds at once. If the heartbeat's own stamp
     was queued behind the raising callback too, it was dropped with it; on macOS its post returns without it having
     run, which releases the heartbeat's gate (`Core/HeartbeatGate.cs`), so the next tick's stamp runs and the 35 s
     `health` line shows the UI thread responsive. A first call that says `… a dialog is almost certainly open …`, or
     a 35 s `health` line with `modal_inferred: true` and no dialog open, is a failure of that release. (On Windows a
     returned post is not known to mean the stamp was dropped, so the gate waits out its 30 s and that wording can
     still appear.) Record which wording it gave and what the `health` lines said.
   - The drop did not happen (the first call succeeds within seconds, and the `batch` lines show whether the raising
     callback ran): run it again, or raise `HOLD_S` in the script. Record how many runs it took.
2. **A call behind a long solve is refused at 30 s, and its work never runs later:** add a Python 3 Script
   component whose code is `import time` and `time.sleep(45)` on two lines, a Number Slider `S`, and note Rhino's
   Undo list. `gh_document(action='recompute', timeout=5)` answers `over_budget` while the solve goes on. At once
   send `gh_canvas(action='move', id='S', x=600, y=600)`: at about 30 s it answers `success: false` with `Rhino did
   not start this call within 30 s: Grasshopper has been solving '<the document>' for Ns, and the call waited
   behind the solve. Nothing was done, so the call is safe to repeat. …` and `status.solving: true`. Poll
   `gh_inspect(action='connection')` until `solving` is false: the solve completed (`gh_inspect(action='status')`
   reads the script as OK), `S` has not moved, and the Grasshopper Undo list has no `Cordyceps: gh_canvas move`.
3. **A read sent early in a long solve answers busy at 30 s (#216):** start the 45 s solve again
   (`recompute, timeout=1`), and within its first 5 s, while `connection` still reads `ui: responsive`, send
   `gh_canvas(action='outline')`, `gh_inspect(action='tree', id='S')` and `gh_inspect(action='status')` together.
   Each answers at about 30 s with `success: false`, `solving: true` and the hint as `error`, the same reply the same
   read gets at once when sent again at about 35 s. None says `Rhino did not start this call`.
4. **A call behind another long call is refused with the "another Cordyceps operation" wording:** save a file
   holding `import time` and `time.sleep(45)`, and send `rhino_scene(action='script', cmd='_-RunPythonScript
   "<its path>"')`. A few seconds later send `gh_document(action='info')`: at about 30 s it answers `success: false`
   with `Rhino did not start this call within 30 s: another Cordyceps operation is running on the Rhino UI thread.
   …`, and meanwhile `connection` reads `ui: blocked`, `solving: false`, no `modal_inferred`. The `script` call
   answers `success: true` after about 45 s. If the `script` call returns before the sleep ends (Rhino ran the
   script off the UI thread), record that and this step as not run. A Grasshopper script component that sleeps does
   not do for this: it runs inside a solve, so the wording is step 2's.
5. **Behind a dialog:** with no solve running, open a modal dialog in Rhino by hand (Rhino's Options, say) and leave
   it open. Within about 5 s `connection` shows `modal_inferred: true`. Then send `gh_document(action='info')`: it
   answers at about 30 s with `Rhino did not start this call within 30 s: Rhino's UI thread has not responded for
   Ns, no solve is running and Cordyceps is not using it, so a dialog is almost certainly open in Rhino and waiting
   for a human. …`, and `connection` shows `modal_inferred: true` throughout the wait. On macOS a dialog's modal run
   loop may run posted work instead: then the heartbeat stays fresh, `modal_inferred` stays false and the call
   answers at once while the dialog is open. Either is right; record which, and which dialog. Wrong: the call
   answering after much more than 30 s, or with the "another Cordyceps operation" wording. After the dialog is
   closed, the next call succeeds.
6. **`solve.unread`:** it needs a second solve to take the UI thread between the end of a recompute's solve and the
   call that counts its errors, and hold it past 30 s. No way to force that order by hand is known, so this is
   covered by unit tests only (`SolvePolicyTests` `CountAfter_*`, and `SweepPlanTests` for the sweep's two busy
   stops). If a definition at hand starts a long solve of its own right after each one ends, try `recompute` on it
   and record whether `solve.unread` appeared with `success: true`; otherwise record this step as not run.
7. **The probe answers throughout:** during each of steps 1 to 5, `gh_inspect(action='connection')` and
   `GET /health` answer within a second. Record the slowest.
8. **The same on Windows:** steps 2 to 5 on a Windows machine. Record each wording and how long each refusal took.

**Smoke run 2026-12-24** (Cordyceps 1.5.0+build20261224195122, darwin):
- by hand 1 (a dropped callback no longer hangs the bridge). Left for a person: it runs a script inside Rhino with rhinocode, on two builds, and ends in a Rhino restart on the old one
- by hand 2 (a call behind a long solve is refused at 30 s and never runs later). Left for a person: no check drives it yet; tool calls can, and Grasshopper's Undo list is read by eye
- by hand 3 (a read sent early in a long solve answers busy at 30 s). Left for a person: no check drives it yet; tool calls can, and the check is owed with the harness's next run on a build that has the change
- by hand 4 (a call behind another long call names it). Left for a person: it runs a Python file through Rhino's _-RunPythonScript, and whether that holds the UI thread is to be seen
- by hand 5 (a call behind a dialog is refused with the dialog wording). Left for a person: a person opens and closes a dialog in Rhino
- by hand 6 (solve.unread when the count is refused). Left for a person: no way is known to make a second solve take the UI thread at that moment; unit tests cover it
- by hand 7 (the probe answers throughout). Left for a person: it is timed during steps 1 to 5, which need a person
- by hand 8 (the same on Windows). Left for a person: it needs a Windows machine
