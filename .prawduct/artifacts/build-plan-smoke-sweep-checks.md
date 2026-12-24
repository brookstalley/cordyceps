---
artifact: build-plan
version: 2
scope: smoke-sweep-checks
branch: feature/smoke-sweep-checks
base: develop
working-branches: []
last_validated: 2026-12-24
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/test-specifications.md]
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

## Status

- [ ] Chunk 01: automatic checks for the sweep's queue entries, each seen passing in a real Grasshopper
- [ ] Chunk 02: the whole harness on the merged build, and the queue's results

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
