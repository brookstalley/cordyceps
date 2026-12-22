---
artifact: build-plan
version: 2
scope: canvas-bad-input
branch: fix/canvas-bad-input
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Sonnet delegate in an isolated worktree builds the chunks in order, because all three edit GhCanvasTool and its partials; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — the canvas says what it did and did not do

Branch: `fix/canvas-bad-input` (off `develop` at 997d36b). One PR.
Critic mode: one `cumulative` review at the end; Chunk 03 is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing #35, #116 (its canvas half) and #105, and the owner's ruling of
  2026-12-22 that the coordinator uses best judgment (`.prawduct/owner-rulings.md`).
- **Product:** an AI agent drives the canvas through these actions and knows only what the reply
  says. A group move that leaves members behind, or a slider that holds a different value from the
  one asked for, must not read as done.
- **Constraints:**
  - The two refactors (#35, #105) change no reply. The `delete` repeat text ("which was not
    deleted") and the `preview` and `enable` text ("which failed") stay different.
  - Rows of `src/Cordyceps/Tools/Unified/GhCanvasTool.cs` that other tracks own (the `python`
    shorthand tip and the `param:` tip of `modifier`) stay as they are.
  - The Rhino half of #116 is another track's. Group colours are already refused.
- **Governing norms:** few tools, many actions: conforms (no new action). Tool methods return
  `success` JSON: conforms. Validate every input before the first mutation: conforms.
- **Inferences**, each inferred by the coordinator under the owner's 2026-12-22 ruling:
  1. `group_move` moves what it can and lists every other id in `notMoved` with a reason. An id with
     no object on the canvas leaves `success` true; only a member that is on the canvas and could
     not be moved makes it false. This replaces, on 2026-12-22, the first inference that any
     unmoved member makes `success` false, and departs from the "overall `success: false`" #116
     proposed. Why: the caller named a group, not its ids, and Grasshopper keeps a deleted object's
     id in its groups, so that undoing the delete restores the membership
     (`GH_Document.RemoveObjects` only expires the groups' caches; read in decompiled source, not
     on a live Rhino). Failing on such an id would fail every later move of that group, with nothing
     the caller could do. Naming it still ends the silence #116 is about. Nothing is pruned.
  2. A slider `value` outside the effective range is refused on `add` and `config`, in the words
     `set` uses, which gives the range. Why: `set` already refuses it, and a silent clamp leaves the
     agent believing in a value the slider does not hold. This is a breaking change.
- **Decisions made mid-build:**
  1. Deliberate exception to inference 2: `config` does not refuse a `value` on a slider whose
     range is already inverted (only possible when no bound is passed). No value lies inside such a
     range, so the check would refuse every one for a fault the canvas already held. Grasshopper
     stores the maximum, and the reply's `value` says so. Settled by the existing contract test that
     such a call is accepted. `set` refuses every value on such a slider, as it did before.
     A value is compared with the bounds as doubles, by one rule for all three actions, so a
     slider's current bound with more digits than a double-to-decimal conversion keeps is accepted
     when passed back. Known gap: a `min` or `max` of more than 15 significant digits passed in the
     same call as an equal `value` is rounded first, so that `value` can be refused.
  2. `set` and the slider plan share one out-of-range message, formatted in the invariant culture.
     Settled by the learnings rule on machine-facing text.
  3. A `group_move` that leaves no listed id behind keeps its reply as it was. `notMoved` appears
     only when one was left behind, and `failedCount` and `error` only when `success` is false.
- **Level:** High. No live Rhino, so the host half is verified by reading and queued for a person.

## Verification

Host-free rules are unit-tested. Reply shapes are pinned as literal JSON. The Grasshopper halves
(the slider apply, the member moves) need a running Rhino; their live checks are held in
"Held for the wave records commit" below.

## Status

- [ ] Chunk 01: one slider-apply path
- [ ] Chunk 02: refuse or report instead of silently dropping
- [ ] Chunk 03: one per-entry loop

### Chunk 01: one slider-apply path

Closes #35.

- `src/Cordyceps/Tools/Unified/GhCanvasTool.Values.cs`: one host-side helper applies a
  `SliderConfigPlan` to a slider: minimum, maximum, decimals, then value.
- `src/Cordyceps/Tools/Unified/GhCanvasTool.cs` `ActionAdd` and `ActionConfig` call it.

Done when: neither action sets a slider property itself, and no reply changes.

### Chunk 02: refuse or report instead of silently dropping

Closes the canvas half of #116.

- `src/Cordyceps/Core/SliderConfig.cs`: the plan refuses a `value` outside the effective range.
  `set` words its refusal through the same function.
- new `src/Cordyceps/Core/GroupMove.cs`: split a group's member ids into those that can move and
  those that cannot, each with a reason, and write the reply. Tests in new
  `src/Cordyceps.Tests/GroupMoveTests.cs`.
- `src/Cordyceps/Tools/Unified/GhCanvasTool.Groups.cs` `ActionGroupMove` uses it.
- Docs: `ActionInfo` for `add`, `config` and `group_move`; slider and group rows in
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`.

Done when: the new tests pass, the `add` tip no longer says a value is clamped, and the live checks
are written in "Held for the wave records commit".

### Chunk 03: one per-entry loop

Type: cumulative-final

Closes #105.

- `src/Cordyceps/Core/IdBatch.cs`: one host-free loop (unresolved, repeat, act) and the per-entry
  result shapes. Tests in `src/Cordyceps.Tests/IdBatchTests.cs` pin each shape as literal JSON,
  including both repeat wordings and the success-first order of `move`.
- `delete` and `move` in `src/Cordyceps/Tools/Unified/GhCanvasTool.cs`, `preview` and `enable` in
  `src/Cordyceps/Tools/Unified/GhCanvasTool.Values.cs` call it.

Done when: none of the four keeps its own loop, the pinned shapes pass, and the cumulative review
passes.

## Held for the wave records commit

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because several PRs appending to those two files at once
collide at merge; the coordinator applies the entries below in one records commit after the wave
merges.

### For `CHANGELOG.md`, under `[Unreleased]`

Changed:

- **Breaking: slider `add` and `config` refuse a `value` outside the range** - Grasshopper clamped such a value silently, so the slider held a number nobody asked for while the call reported success. Both now answer `Value V out of range [min, max]`, as `set` does, and change nothing (`add` adds nothing). The range is the one the call leaves the slider with: the `min`/`max` passed, else its current bounds, 0-1 for a new slider. Pass `min`/`max` that contain the value to move the range in the same call. A slider whose range is already inverted still accepts a `value` on `config`; the reply's `value` is what it holds.
- **Breaking: `group_move` names the members it did not move, and fails when one of them is on the canvas** - It skipped such members and still reported plain success. Every id it did not move is now in `notMoved: [{id, error}]`. An id no longer on the canvas (Grasshopper keeps a deleted object's id in its group) leaves `success` true. A member that is on the canvas but has no canvas attributes makes it `false`, with `failedCount` and an `error`; the other members still move, as one undo step, so do not repeat the call. A move that leaves nothing behind replies as before.
- **`set`'s out-of-range error always uses a decimal point** - `Value 2.5 out of range [0.25, 1.5]` used to follow the host's locale, so a decimal-comma system wrote `2,5`.

### For `.prawduct/operator-verification.md`

## VRF-NNN — canvas-bad-input Chunks 01–03 — slider refusal, partial group_move, one per-entry loop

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
6. **Record, not pass or fail:** `group_move` a group whose member is another group: do the inner
   group's components move? (`movedCount` counts the inner group today.)
7. **Per-entry replies:** `preview` and `enable` with `ids` holding a panel (no preview), the same
   panel again and a slider: per-id results, the repeat's error ending `which failed`,
   `changedCount` counting objects once. `delete ids=[x, x]` reports `succeeded:2` with one
   `deletedIds` entry. `move id=x x=10 y=10` replies `{success, id, x, y}`.
8. **An inverted range and a long bound:** from a C# script component set a slider's
   `Slider.Minimum` to 10 and `Slider.Maximum` to 1. `config value='3'` succeeds and its reply's
   `value` is 1, the number the slider shows. On a slider whose maximum is 123456789.12345678,
   `config value='123456789.12345678'` is accepted.
9. **Record, not pass or fail:** `add` a slider with `min=0, max=10, decimals=0, value='2.5'`: which
   number does it hold? The reply carries no value today.
