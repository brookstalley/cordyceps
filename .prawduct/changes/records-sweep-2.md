---
schema: 1
type: governance
scope: records-sweep-2
date: 2026-12-22
title: the changelog and the verification queue catch up with eight more tracks of the sweep
---
**Why:** eight more tracks of the 2026-12-22 backlog sweep (expressions, canvas-followups, sweep,
sweep-followups, structured-name-errors, rhino-server-smalls, canvas-smalls, batch) merged with their
`CHANGELOG.md` bullets and operator-verification entries held in their build plans. Until they were
applied, `develop` carried breaking changes the changelog did not mention and live checks nobody was
queued to run.

**What changed:**
- `CHANGELOG.md` `[Unreleased]` gains 7 Added, 19 Changed (16 of them Breaking) and 11 Fixed bullets,
  and three bullets of the first records commit take in what these tracks changed: the `tree` bullet
  (`param` on a placed parameter), the naming bullet (a removal while a nickname cannot be read), and
  the Rhino bulk-action bullet (the light actions' error).
- Every bullet was checked against the code on `develop`. Where two tracks describe one behaviour there
  is one bullet: expressions with the slider's own expression; the two no-undo rounding rules; the
  object that throws (canvas-followups, structured-name-errors, canvas-smalls), which also drops the
  held claim that `find`, `list` and `validate` still fail on one; what the listings leave out; the
  name codes with the document codes. The sweep bullet is sweep-followups', as that plan says.
- Left out, because no release had what they changed: canvas-followups' `outline` bullets and its
  server-instructions fix, sweep-followups' wait that answered with an earlier solve, canvas-smalls'
  `moves` entry `code`, `expression=''` on a slider and the pin's never-saved wording, and #174.
- Other corrections: `read` takes at most 10 objects and an enabled Data Recorder is `heldBack`;
  booleans are read before the action only for the arguments named; `zoom` survives a throwing object
  only without an `id`; `bake` creates a missing top-level layer; a batch's `ref`, `connect` addresses
  and `failed` entries are described as the code has them. "With nothing focused, the status names
  none" is marked Breaking.
- `.prawduct/operator-verification.md` gains VRF-037 to VRF-045. VRF-035 step 1 is replaced as
  rhino-server-smalls wrote it. VRF-037 step 9 tries a Boolean Toggle where it tried a slider, VRF-039
  says to do VRF-040 step 1 first and where its Data Recorder is wired, and VRF-044 step 7 names `zoom`
  without an `id`.
- `scripts/smoke/vrf_map.py` lists the new entries' steps; no check covers them yet.
- Each plan's held section now says it was applied, and its `## Status` boxes are ticked.

Not included: tracks P, Q and R, which are not merged.

## Consumer note
none: records only; each track's own fragment holds its note
