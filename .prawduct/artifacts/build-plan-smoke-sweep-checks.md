---
artifact: build-plan
version: 2
scope: smoke-sweep-checks
branch: feature/smoke-sweep-checks
base: develop
working-branches: []
last_validated: 2026-12-24
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/operational-spec.md]
partition: serial — one delegate builds chunk 01 in an isolated worktree and holds the one Rhino on this machine while it does (two check writers would share the fake server, the step map and a single live canvas, where one's cleanup deletes the other's objects); chunk 02 is the coordinator's, after the other two branches of this cycle have merged
---

# Build Plan — the smoke harness checks the December sweep in a real Grasshopper, from replies it has seen

Branch: feature/smoke-sweep-checks (off develop at 1ff6cfc). One PR. Critic mode: one `cumulative` review
at the end (Chunk 02 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #221. The owner said go on 2026-12-24 (`.prawduct/owner-rulings.md`).
  The owner goal it serves: the ratified release norm (macOS live checks gate a release) cannot be met
  for the next major while the queue entries for everything the sweep changed, VRF-027 to VRF-048, have
  steps a person must run by hand; the first live run found two real defects that no test had.
- **Product:** `python3 scripts/smoke/run.py --auto-only` drives every step of VRF-027 to VRF-048 that a
  tool call can drive, and says plainly which steps still need a person and why.
- **What must hold:**
  - *An expectation is a reply the host gave, not a reading of the code.* Each new check is run against
    the live Rhino before it is committed, and the fake server answers as the host answered. The first
    live run failed eleven checks and nine were the harness's own guesses, with a fake written from the
    same guesses, so the self-test passed.
  - *The harness follows the product.* Where the host's reply differs from what a queue step says, the
    check is not bent to pass and the product is not changed here: the difference is reported with the
    call, the reply and the step, and the coordinator decides whether it is a stale step or a defect.
  - A run leaves the canvas and the model as it found them.
  - A step stays by hand only for a reason a reader can check (it needs a person's eyes or hands, a
    second machine or platform, real GitHub, a restart of Rhino). The reason is in the step map.
- **Out of scope:** changing product code; queue statuses (the owner's and the coordinator's); VRF-033
  (real GitHub) and VRF-030's second bridge unless it can be done without disturbing the first.
- **Inference** (the coordinator's): the entries are taken in order of what an agent would be hurt by
  most, not by number: replies and refusals on the canvas and wire actions first (VRF-027, 028, 038, 041,
  044, 045, 046), then scripts and readers (029, 031, 037), then sweep (039, 040), then the Rhino side
  (032, 035, 042), then the rest. If the work has to stop early, what is done is whole.

## Live run on the merged build (2026-12-24, Chunk 02)

Build `1.5.0+build20261224195122`, from `develop` with PRs #229, #246 and #247, macOS, Rhino 8.38.

- **The whole automatic run, in the harness's own empty model:** 108 checks passed, 2 failed, 1 was
  undetermined, 2 are probes that only observe, 11 need a person. Nothing was left behind and the run did
  not stop early. Its per-entry results are under each entry of `.prawduct/operator-verification.md`.
- **The two failures are the marked product differences**, both filed: `run-script-trap` (VRF-029 step 4,
  #243) and `positions` (VRF-046 step 6, #244). They fail until the product is fixed, and say so.
- **The undetermined one is `rhino-undo`** (VRF-010): `_Undo` sent through a scripted command did not take
  back `set_layer`. It was undetermined the same way before this work, and is filed (#217).
- **No entry has every step passed by the run alone:** each of VRF-027 to VRF-050 keeps at least one step for
  a person, and `scripts/smoke/vrf_map.py` gives the reason for each.
- **Two checks failed once each in earlier whole runs, and why:** `slider-bound-rounds` read a slider before
  the solution its script had scheduled had ended (the harness's race; it and `slider-rounding` now wait for
  that solution, and it passed three times alone and in both later runs); `sweep-controls` met a 33 s stall
  of Rhino's UI thread, passed in the other whole runs and four times alone.
- **The stalls are the machine's, not the plugin's.** Three stack samples of Rhino taken while its heartbeat
  was stale show the main thread in AppKit and Rhino's own drawing (a text field update on a timer, a Core
  Animation commit, the viewport's Metal lighting set), with the machine's load average between 40 and 700
  on 10 cores from other projects' builds. Cordyceps said so each time: "no solution is running, and
  Cordyceps is not doing anything". A whole run started on a starved machine stopped itself at
  `sweep-over-budget` with "Rhino seems to have a dialog open", which is the false inference #237 tracks.
- **After the boundary review**, five checks were added for six steps that only need tool calls (035.4, 035.6,
  042.3, 042.5, 042.7, 042.8), each run live. One found a product defect: `layer_delete` on a layer with child
  layers deletes them all and answers `success: false`. It is marked with `ctx.differs` here and fixed on
  `fix/layer-delete-children-reply`, which follows this branch. The whole run was not repeated with the five.
- **A first pair of whole runs skipped the 25 Rhino-side checks** because the coordinator opened a model the
  harness does not count as empty; the run reported above used the harness's own.

## Status

- [x] Chunk 01: automatic checks for the sweep's queue entries, each seen passing in a real Grasshopper
- [x] Chunk 02: the whole harness on the merged build, and the queue's results

### Chunk 01: automatic checks for the sweep's queue entries, each seen passing in a real Grasshopper

Closes #221. Delegate (Opus-class, high effort: about 190 steps, each needing the product read and the
host asked).

- `scripts/smoke/vrf_map.py`: each step of VRF-027 to VRF-048 is mapped to a check or keeps a by-hand
  reason that meets the rule in Goals.
- New checks in `scripts/smoke/checks_canvas.py`, `scripts/smoke/checks_rhino.py`,
  `scripts/smoke/checks_script.py`, or new files beside them where one would grow past reading;
  `scripts/smoke/runner.py` where registration needs it.
- `scripts/smoke/fake_server.py` and `scripts/smoke/selftest.py`: the fake answers as the host did, and
  the self-test fails when an expectation is put back to a wrong one.
- `scripts/smoke/README.md`: how to bring up a Rhino for the harness without a person (the recipe is in
  the brief; it is written down nowhere durable yet).
- `.prawduct/operator-verification.md`: wording of a step the host showed to be wrong, each with the
  reply that shows it. Statuses are not touched.

**Done when:** `python3 scripts/smoke/run.py --self-test` passes; a live `--auto-only` run passes every
new check or the report explains each that does not; the report gives, per queue entry, the steps now
automatic, the steps still by hand with reasons, and every difference between host and queue.

### Chunk 02: the whole harness on the merged build, and the queue's results

Coordinator. Critic mode: `cumulative-final`.

- After the other two branches of this cycle are on develop: merge develop in, rebuild, restart Rhino on
  the build, run the whole harness, and bring the checks and the fake into line where those branches
  changed a reply.
- Results under each entry in `.prawduct/operator-verification.md`; a change fragment under
  `.prawduct/changes/`; `CHANGELOG.md` only if something user-visible changed.

**Done when:** the automatic run on the merged build passes or each remaining check is explained, and
the queue says which entries have every step passed live.
