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
is narrower. The corrected entry replaced VRF-006
in the queue in the records commit (`records-sweep-1`), with the CHANGELOG bullet.

**4. `CLAUDE.md` printed a `cut-change-log` command that refuses.** Without `--scope` or a release
plan the tool stops with `no-release-plan`, and this repo keeps no release plans. The line now has
`--scope <scope>... --apply`. `docs/release-process.md` already had it.

## Consumer note
For maintainers: `prep` and `publish` now need a checkout at exactly origin's head. No change to
the plugin.
