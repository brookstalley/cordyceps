---
schema: 1
type: fix
scope: canvas-bad-input
date: 2026-12-22
title: the canvas says what it did and did not do
closes: [brookstalley/cordyceps#35, brookstalley/cordyceps#105]
---
**Why:** an agent knows only what the reply says. `group_move` skipped members that did not resolve
or had no position and still answered `success: true` with a lower `movedCount`, and a slider `add`
or `config` with a `value` outside the range let Grasshopper clamp it (the canvas half of #116; the
Rhino half is separate, so #116 stays open until both land). Two pieces of code under these actions
were also written more than once: applying slider settings (#35) and walking the entries of a
many-id call (#105).

**What changed:** `SliderConfig.Plan` refuses a `value` outside the range the call leaves the slider
with, and `set` words its refusal through the same function, now in the invariant culture. A slider
whose range is already inverted is the deliberate exception: `config` still accepts a `value` for it,
and the reply gives the value the slider holds.
`Core/GroupMove` splits a group's members into those that can move and those that cannot and writes
the reply; a move that leaves none behind replies as before. An id the group lists that is no longer
on the canvas is named in `notMoved` and leaves `success` true; a member on the canvas that cannot
move makes it false. `add` and `config` share one
`ApplySliderPlan`. `IdBatch.ReportChanges` (`delete`, `preview`, `enable`) and `IdBatch.ReportMoves`
(`move`) own the per-entry loop and its result shapes; their replies are unchanged, including the two
different repeat wordings.

**Decisions** (inferred by the coordinator under the owner's 2026-12-22 ruling): `group_move` is
partial rather than all-or-nothing, and an absent member does not fail it, because Grasshopper keeps
a deleted object's id in its groups: failing on one would fail every later move of that group. This
departs from the "overall `success: false`" that #116 proposed. A slider refusal gives the effective
range, in the words `set` uses.

**Verification:** the slider rule, the group-move split and reply, and the per-entry result shapes
are unit-tested. The Grasshopper halves (applying to a slider, moving members) need a running Rhino;
their live checks are written in the build plan's "Held for the wave records commit".

## Consumer note
breaking: `gh_canvas` `add` and `config` now refuse a slider `value` outside the range the call
leaves the slider with (the `min`/`max` passed, else the slider's current bounds, 0-1 for a new
slider) with `Value V out of range [min, max]`, and change nothing. Grasshopper used to clamp it
silently. Also: `group_move` lists every id it did not move in
`notMoved: [{id, error}]`; when one of them is on the canvas it replies `success: false` with
`failedCount` and `error`, and the other members still move. The
out-of-range error of `set` now always writes numbers with a decimal point; on a host whose locale
uses a decimal comma it used to follow the locale.
