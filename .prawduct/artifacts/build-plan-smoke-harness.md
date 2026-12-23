---
artifact: build-plan
version: 2
scope: smoke-harness
branch: feature/smoke-harness
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/security-model.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because every chunk edits the one check registry and its fake server under scripts/smoke; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — one command that burns down the live-verification queue

Branch: `feature/smoke-harness` (off `develop` at 997d36b). One PR.
Critic mode: one `cumulative` review at the end (Chunk 03 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #37 and the owner's ruling of 2026-12-22
  (`.prawduct/owner-rulings.md`): the owner is away and asked for best judgment.
- **Product:** the scarce thing is the owner's time at a running Rhino. 25 entries in
  `.prawduct/operator-verification.md` are pending, each a list of calls typed by hand. The operator
  opens an empty definition with the bridge, runs one command, and gets a result per queue step
  that can be pasted into the queue.
- **Design, from the queue backwards:** every pending entry is broken into steps in one map. A step
  is settled by named checks, or says why it still needs a person. A visual step has the script set
  the scene and ask one question; a keyboard step (undo, Escape, Lock Solver) has the script do
  everything except the key press.
- **Constraints:** Python standard library only; not part of the xUnit suite (#37's triage). It
  refuses a canvas that is not empty unless a flag says otherwise. It never closes or saves over a
  document. It deletes what it created. One failing check never hides another.
- **Tradeoff accepted:** the harness is proven only against an in-process fake server, whose
  replies are written from the tool code. Nothing in this plan ran against Rhino. A reply that the
  real host words differently shows up as a failed check on the first live run and must be read as
  "harness or product", not as a product bug.
- **Inferences** (inferred by the coordinator under the owner's 2026-12-22 ruling):
  1. It lives in `scripts/smoke/`, in Python. Why: the server is stateless JSON-RPC over HTTP, so no
     client package is needed, and macOS developers already have Python 3.
  2. The machine-readable result is JSON on stdout, and the operator pastes the summary into the
     queue. Why: the queue is hand-kept prose; a script that edited it would race the coordinator.
- **Inferences** (the delegate's, for the review to see):
  3. When stdout is a terminal the JSON goes to a file and the paste-ready summary is what the
     screen shows. Why: a page of JSON would bury the thing the operator needs.
  4. Rhino-side checks run only when the Rhino document has no objects, or with their own flag. Why:
     the empty-canvas rule protects the definition but says nothing about an open model.
  5. The #121 revert probe runs only on a canvas that was empty and has never been saved to a file.
     Why: revert replaces the whole document, so it may only touch one made for the run.
  6. The probes report what they saw and never pass or fail. Why: they inform #52 and #121, whose
     answers are decisions.
- **What the result JSON answers** (its consumers are the operator pasting into the queue, the
  coordinator updating entries, and an agent reading a run it did not watch): which build and
  platform ran? Did it run to the end, and is anything left behind? For each queue entry, which
  steps passed, failed, were not decided, or still need a person, and why? What did a failed check
  expect and get? What did the probes see? Which pending entries does the harness not know?
- **Not in scope:** steps that need a wedged or restarted Rhino, a second bridge, a cluster editor
  or a third-party plugin. The map names each with its reason.
- **Level:** Medium. The reply shapes are known from the code; the host's behaviour is not. The
  cheapest step that raises it is the first live run.

## Status

- [ ] Chunk 01: client, runner, report and self-test
- [ ] Chunk 02: checks for the queue
- [ ] Chunk 03: probes for #52 and #121, and the pointer

### Chunk 01: client, runner, report and self-test

- `scripts/smoke/run.py`: the command: arguments, preflight, exit codes.
- `scripts/smoke/client.py`: JSON-RPC over HTTP on loopback, and telling a transport loss from a
  tool error.
- `scripts/smoke/runner.py`: check registry, per-check isolation, created-object tracking, cleanup,
  and the guard that stops when the focused document changes.
- `scripts/smoke/vrf_map.py`: every pending entry's steps.
- `scripts/smoke/report.py`: JSON and paste text.
- `scripts/smoke/fake_server.py` and `scripts/smoke/selftest.py`: `--self-test`.

Done when: `--self-test` passes, and proves that a non-empty canvas is refused, a failure is
isolated, cleanup removes only what the run made, `clear` and `revert` are not sent to a definition
that holds anything else or was saved, and every pending queue entry is in the map.

As built: this chunk and Chunk 02 landed in one commit, because the entry point imports every check
file (`scripts/smoke/probes.py` included) and the self-test runs all of them. The self-tests were
written after the code they test, not alongside it.

### Chunk 02: checks for the queue

- `scripts/smoke/checks_canvas.py`, `scripts/smoke/checks_script.py`,
  `scripts/smoke/checks_rhino.py`, `scripts/smoke/checks_guided.py`.

Done when: every check passes against the fake, and a fake with a planted fault fails the check that
should catch it. It landed in the same commit as Chunk 01; see there.

### Chunk 03: probes for #52 and #121, and the pointer

- **Type:** cumulative-final
- `scripts/smoke/probes.py`: whether compile diagnostics are readable after a rebuild that was never
  solved, and after a solve; whether the revert reply arrives and how long the server is away.
- `scripts/smoke/README.md`: the operator's page. `docs/testing.md`: the pointer.

Done when: both probes report an observation on a fake that answers and one that loses the reply, and
the first live run is written under "Held for the wave records commit".

After the review, by the coordinator's direction: each step is judged by the expectations about it, a
lost bridge stops the run, hidden and locked objects count as objects, every step the map called
covered was audited against the queue's text, and `.github/workflows/dotnet-ci.yml` runs the self-test.
That file is outside this plan's first list.

## Held for the wave records commit

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because several pull requests appending to those two files at
once collide at merge; the coordinator applies the entries below in one records commit after the
wave merges, before any release.

**To the coordinator: every entry that commit appends to the queue, this one and the other tracks',
must be added to `STEPS` in `scripts/smoke/vrf_map.py` in the same commit.** Otherwise
`python3 scripts/smoke/run.py --self-test` fails; it prints the line each missing entry needs. For the
entry below:

```python
    "NNN": [("run", "the first live run of this harness", "it is the harness's own first run: follow the entry")],
```

### CHANGELOG, under Added

- **One command runs the live checks against a running Rhino (for contributors)** - `python3 scripts/smoke/run.py` works through the operator-verification queue against an open, empty Grasshopper definition: it runs the automatic checks, asks for the key presses and looks that need a person, removes what it made, and prints a result per queue entry. `--self-test` tests the harness without Rhino. The plugin is unchanged. See `scripts/smoke/README.md`.

### Operator-verification entry

## VRF-NNN — smoke-harness Chunks 01–03 — the first live run of the smoke harness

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
