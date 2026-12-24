---
schema: 1
type: chore
scope: smoke-sweep-checks
date: 2026-12-24
title: the live-check harness drives what the sweep and the pre-release fixes changed, each check seen passing in a real Grasshopper
closes: [brookstalley/cordyceps#221]
---
**Why:** the release norm asks for macOS live checks before a release, and the queue entries for everything
the sweep changed (VRF-027 to VRF-048) were steps a person ran by hand. The first live run of the harness had
failed eleven checks, nine of them the harness's own guesses, with a fake server written from the same guesses,
so its self-test passed. The owner said go on 2026-12-24 (`.prawduct/owner-rulings.md`).

### Chunk 01: automatic checks for the sweep's queue entries, each seen passing in a real Grasshopper
`scripts/smoke/checks_replies.py` (new) holds a check for each step of VRF-027, 028, 029, 031, 032, 035, 037 to
048 and VRF-050 that a tool call can drive. Each was run against the live Rhino before it was committed, the
fake server (`scripts/smoke/fake_server.py`) answers as the host answered, and each was seen to fail with its
expectation put back wrong. `scripts/smoke/vrf_map.py` gives, for every step left to a person, the reason (the
Undo list, the panels, a second bridge, real GitHub, a feedback plugin). `ctx.differs` in
`scripts/smoke/runner.py` marks an expectation the queue states and the host does not meet: it fails, and the
run lists it apart as a known product difference. Two are marked and filed: the script-trap warning that
says no error is reported when one is (#243), and `group_move` naming an unnamed object as `''` (#244); a third,
`layer_delete` answering failure for a layer with child layers that it deleted, was found by a check added for
the boundary review and is fixed on the branch that follows this one. The
runner also tracks the layers a bake makes under a run's own names, so a run that stops leaves none behind.

Queue steps the live run showed to be wrong were reworded where the product is right: a slider's inverted range
(VRF-037), Stream Filter's GUID (no tool reports it), the port that takes an expression (VRF-037 step 8),
`groundEnabled` (VRF-042), and a group in a `moves` entry (refused, `wrong_kind`).

### Chunk 02: the whole harness on the merged build, and the queue's results
Run once, whole, against the build of `develop` with PRs #229, #246 and #247. The owner's confirmations of
2026-12-24 ride this branch: the 30 s bound stands, the bounded-waits norm is re-affirmed, and the decisions of
the two pre-release plans are confirmed.

## Consumer note
No change to the plugin. For whoever releases: `python3 scripts/smoke/run.py --auto-only` now covers the
sweep's and the pre-release fixes' queue entries, and prints which steps still need a person and why.
