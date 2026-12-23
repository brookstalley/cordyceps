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
the run would be refused again, so the message says to save them and
`git reset --keep origin/<branch>`. One consequence: after a `publish` that failed at Yak, if
`main` has since gained commits, the old checkout can no longer finish it. Release what is on
`main` as a new version, which the tag check already asked of a pulled checkout.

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

## Consumer note
For maintainers: `prep` and `publish` now need a checkout at exactly origin's head. No change to
the plugin.
