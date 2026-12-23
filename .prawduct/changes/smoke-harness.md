---
schema: 1
type: feature
scope: smoke-harness
date: 2026-12-22
title: one command runs the live-verification queue against a running Rhino
closes: [brookstalley/cordyceps#37]
---
**Why:** 25 entries in the operator-verification queue were pending, each a list of calls to type by
hand at a running Rhino. The owner's time there is the scarce thing, so one sitting should settle as
many entries as it can (#37).

### Chunk 01: client, runner, report and self-test
`scripts/smoke/run.py` (Python standard library only) refuses a canvas that is not empty, runs each
check on its own, deletes what each made, and stops if the focused document changes. Before the two
calls that empty or replace the definition (`clear`, `revert`) it checks again that the definition is
unsaved and holds only what the run made. The result is
JSON, or paste-ready text in a terminal, with one block per queue entry. `--self-test` runs every
check against an in-process fake whose argument names are parsed from the C# tool signatures, and CI
runs it. A lost connection stops the run.

### Chunk 02: checks for the queue
`vrf_map.py` breaks every pending entry into steps. A step is covered by a check, or says why it
still needs a person, and what a check leaves out is named. Each step is reported on its own
evidence: one failure does not fail the check's other steps, a step never reached is "not run", and
an answer a person must judge is "needs a look", never "passed". Checks that need eyes set the scene and ask one question. Undo, Escape, Lock
Solver and Ctrl+G checks ask for the key press and watch for its effect.

### Chunk 03: probes for #52 and #121, and the pointer
Two probes record what the host does and judge nothing: whether compile diagnostics are readable
after a rebuild (#52), and whether `revert`'s reply arrives (#121). Neither issue is closed.

Nothing here has run against Rhino. The first live run needs a person at Rhino; its verification entry
is written in the plan, under "Held for the wave records commit".

## Consumer note
None: a developer tool. The plugin is unchanged.
