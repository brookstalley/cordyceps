---
schema: 1
type: fix
scope: release-followups
date: 2026-12-22
title: release.sh refuses a checkout that is not at origin's head, and the release records agree
---
**Why:** The review of the release-script change noticed three things and left them. No issue
records them, so this fragment does.

**1. `publish` never compared local `main` with `origin/main`.** It checked the branch name and a
clean tree without contacting origin's `main`, so a stale or diverged checkout would build, tag and
push to Yak something other than what was merged. `prep` had the same gap against
`origin/develop`: behind, it built and committed a release on old source before its push was
rejected; ahead, it pushed local commits that no PR had carried into `develop` and the release PR.
Both now fetch the branch and refuse, before building or writing anything, unless `HEAD` is exactly
its head, naming both commits. `--dry-run` checks too. `prerelease` is unchanged: it builds the
commit it is given, which by design need not be on origin.

**Decisions** (inferred by the coordinator under the owner's 2026-12-22 ruling): the advice is
`git pull` only for a checkout that is behind. With commits of its own, `git pull` keeps them and
the run would be refused again, so the refusal lists them, says to look
at them and keep any worth keeping, and only then gives `git reset --keep origin/<branch>`.

**Partial publishes.** The check means a `publish` that stopped after its tag was pushed can be
finished only while `main` is unmoved. That is not a dead end: a later release contains everything in
the unfinished one, so the way forward is to publish the version `main` now holds, or a new one if
the version did not change. No override flag was added: publishing the older commit afterwards would
mark its Release latest and point the README's download link at it. The refusals say which version to
publish, and the runbook's "If `publish` stopped partway" gives the state and the recovery for each
stopping point.

**Verification:** `bash -n scripts/release.sh` and `bash scripts/test-release.sh`; the new cases
failed against the unchanged script. The new function was also run with real `git` between two
local repositories, including a single-branch clone. `prep` and `publish` were not run for real.

**2. The runbook's step 15 contradicted `docs/release-process.md` on `release=` tags.** The step
said to add `release=vX.Y.Z` by hand to untagged entries in `.prawduct/change-log.md`; the doc said
to run `prawduct-hook cut-change-log` and never to hand-write the tag. The doc is right. Prawduct's
cut and `check-releasability` take the pending set from `.prawduct/changes/` fragments alone, the
cut writes `release=` into the archive entry it creates, and an untagged entry left in
`change-log.md` refuses both. Following the old step would have left every fragment pending. Step 15
now runs the cut. A dry run here (`--release v1.5.1 --scope release-script`) named that fragment as
shipping and wrote nothing. The doc's reason for the hand-tagging rule was reworded to match.

**3. VRF-006 still called the release script untestable.** `scripts/test-release.sh` has covered
its guards, ordering and stop points since the release-script change; what only a real release shows
is narrower. The corrected entry is below.

**4. `CLAUDE.md` printed a `cut-change-log` command that refuses.** Without `--scope` or a release
plan the tool stops with `no-release-plan`, and this repo keeps no release plans. The line now has
`--scope <scope>... --apply`. `docs/release-process.md` already had it.

### Held for the wave records commit

The coordinator decided on 2026-12-22 that this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because several PRs appending to them collide at merge.

#### CHANGELOG entry, under `[Unreleased]`

**Fixed**

- **`release.sh prep` and `publish` refuse a checkout that is not at origin's head** - For maintainers: `publish` never compared local `main` with `origin/main`, so a stale or diverged checkout could have been built, tagged and pushed to Yak. Both commands now fetch and stop, naming both commits, unless `HEAD` is exactly the head of `origin/main` (`publish`) or `origin/develop` (`prep`).

#### Operator verification: replaces the VRF-006 entry in full

(Its heading becomes `##` in that file; a fragment may not hold one.)

#### VRF-006 — gitflow-release-refactor — `release.sh prep`/`publish` against the real services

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

## Consumer note
For maintainers: `prep` and `publish` now need a checkout at exactly origin's head. No change to
the plugin.
