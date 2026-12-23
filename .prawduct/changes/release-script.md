---
schema: 1
type: feature
scope: release-script
date: 2026-12-22
title: The release script has tests, cuts tester pre-releases, and checks its version tag
closes: [brookstalley/cordyceps#51, brookstalley/cordyceps#50]
---
**Why:** `scripts/release.sh` publishes to a registry that cannot take a version back, and it had
no tests, so each fix to it was proven by a real release or by a throwaway harness. Handing a
tester a build was a hand-typed `dotnet build -p:Version=` and `gh release create`.

**What changed:** The script's argument handling and dispatch are a `main` function that runs only
when the script is executed. New `scripts/test-release.sh` (plain bash, run by one CI step) runs
a copy of the script in a throwaway repo layout with stubbed `git`, `gh`, `dotnet` and `yak` and a
`PATH` that holds nothing else able to reach the network; it covers the points where a release
must stop. New `release.sh prerelease [VERSION] [--commit REF] [--dry-run]` builds the `.gha` from
a temporary worktree of the commit, tags `vX.Y.Z-rc.N` on it, pushes only that tag and creates a
GitHub pre-release, never marked latest. A second subcommand or an unknown option is now refused
(`prep publish` used to run `publish`). `publish` now checks, before building, which
commit an existing `vX.Y.Z` tag names on origin and locally, and refuses one that is not the commit
being published; it used to reuse a local tag unchecked. Re-running it also publishes a Release that
an interrupted run left as a draft. The runbook said re-running `publish` after a failed Yak
push would stop at the tag step; it does not, and the runbook now says to re-run it.

**Decisions** (inferred by the coordinator under the owner's 2026-12-22 ruling): a pre-release
passes its version at build time and never writes it to the csproj, because `increment_patch`
would mangle a stored suffix; it gets a real `-rc.N` tag, because a GitHub Release needs one and
the README link follows "latest"; its version has its own validator, so `validate_version` stays
strict on the irreversible path; no Yak push and no change to `main`. The delegate's own
inferences (the temporary worktree, the three version forms, refusing an already released version,
finishing a partial run on re-run) are in the build plan's Goals.

**Verification:** `bash -n` and `bash scripts/test-release.sh`; the guards were each removed in a
scratch copy to confirm a case fails. Against the real repo, `prerelease --dry-run` resolved
origin's tags, and the build step alone produced a `.gha` from a detached worktree stamped
`1.5.1-rc.1+build…`. No tag, push, Release or Yak call was made. The tests also pass with
the network and the real `git`, `gh`, `dotnet` and `yak` denied by the OS, and leave nothing in the
repo. The live check of a real pre-release is in the build plan's "Held for the wave records
commit".

## Consumer note
New `./scripts/release.sh prerelease` for maintainers. No change to the plugin.
