---
schema: 1
type: governance
scope: records-sweep-1
date: 2026-12-22
title: the changelog and the verification queue catch up with the sweep's first eleven tracks
---
**Why:** eleven tracks of the 2026-12-22 backlog sweep merged with their `CHANGELOG.md` bullets and
operator-verification entries held in their build plans, so that their PRs would not collide on those two
files. Until they were applied, `develop` carried breaking changes the changelog did not mention and live
checks nobody was queued to run.

**What changed:**
- `CHANGELOG.md` `[Unreleased]` has every held bullet but one. Left out: the `outline` "wire into a
  slider" fix, because no release had that defect. The slider range refusal is merged into the existing
  slider bullet, and the strict-names bullet no longer says `Python 3 Script` creates the unified component.
- `.prawduct/operator-verification.md` gains VRF-027 to VRF-036. VRF-006 is replaced, and VRF-018 items 5
  and 11 name the components the pins create now.
- Held texts were corrected against the merged code: a bulk Rhino call with one stale id
  answers `success: false` (VRF-032 step 6); `target` with a shared id lists names, not files (VRF-036
  step 8); a bad base color on `material_create` keeps its older error text (CHANGELOG); and a slider reply
  gives the fitted range and the stored value since the `expressions` track (VRF-027 steps 8 and 9). The `canvas-followups` track changed what VRF-027 step 6
  and VRF-031 steps 1 and 9 should see, so those steps say what the replies give now.
- `scripts/smoke/vrf_map.py` lists the new entries' steps. No check covers them yet, so every one is marked
  as left for a person.
- Each plan's held section, and the one in the `release-followups` fragment, now says it was applied.
- `docs/testing.md` and `project-preferences.md` name the declared test command, `testament run`.
- `.testament.toml` no longer passes `--no-restore`. The local fallback skips `[setup]`, so with the flag it
  failed in a worktree that was never restored. Without it, a pool run and a local fallback in such a
  worktree both passed the whole suite. testament serves none of this suite's results from its cache, so nothing is lost there.

Not included: the entries of the `expressions` and `canvas-followups` tracks, which merged while this
was being written. They are still held in those plans, for the next records commit.

## Consumer note
none: records only; each track's own fragment holds its note
