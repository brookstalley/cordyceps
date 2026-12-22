---
artifact: build-plan
version: 2
scope: release-script
branch: feature/release-script
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/operational-spec.md]
partition: serial, delegated — one Sonnet delegate in an isolated worktree builds the chunks in order, because both change `scripts/release.sh` and share one test file; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — a regression guard for the release script, and a pre-release command

Branch: `feature/release-script` (off `develop`). One PR.
Critic mode: one `cumulative` review at the end (Chunk 03 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #51 and #50 and the owner's ruling of 2026-12-22
  (`.prawduct/owner-rulings.md`, use best judgment while away).
- **Product:** `scripts/release.sh` publishes to a registry that cannot take a version back, so its
  failure paths are proven by a test that costs nothing to run, and a tester build is one command
  that cannot touch `main`, Yak or the tracked version.
- **Constraints:** the tests cannot reach the network or publish anything, whatever the script
  does. `bats` and `shellcheck` are not available, so the tests are plain bash, and they run under
  bash 3.2 (macOS) and on the Linux CI runner. Nothing runs `prep`, `publish` or `prerelease` for
  real while building this.
- **Decisions** (each inferred by the coordinator under the owner's 2026-12-22 ruling):
  1. **A pre-release does not write its version to the csproj.** It passes `-p:Version` at build
     time. Why: a stored suffix would be mangled by `increment_patch` and would have to be undone.
  2. **A pre-release is a `vX.Y.Z-rc.N` tag on the chosen commit**, marked pre-release and never
     latest. Why: a GitHub Release needs a tag, and the README's download link follows "latest".
  3. **Pre-release versions have their own validator.** `validate_version` stays strict and
     `increment_patch` is untouched. Why: the guards on the irreversible path do not loosen.
  4. **No Yak push and no change to `main`.**
- **Inferences** (mine, for the boundary review to show the owner):
  1. The binary is built in a temporary detached git worktree of the chosen commit. Why: `publish`
     already guarantees the released binary comes from the released commit; this gives the same
     guarantee for any commit without checking it out or overwriting the local `releases/`.
  2. The version may be omitted (next patch of that commit's csproj, next free `rc.N`, the same
     default `prep` uses), given as `X.Y.Z`, or given in full.
  3. A version whose stable tag already exists is refused, because its pre-release would sort
     below the release.
  4. Re-running with the same version and commit finishes a partly published pre-release, as
     re-running `publish` does. The same version on another commit is refused.
  5. The command line refuses a second subcommand and an unknown option. Why: `prep publish`
     silently ran `publish`.
- **Added by the coordinator, 2026-12-22:** `publish` refuses a version tag that names another
  commit (Chunk 03). The delegate found the gap and flagged it; it is on the irreversible path this
  plan exists to guard.
- **Level:** High.

## Status

- [ ] Chunk 01: sourceable script with failure-path tests
- [ ] Chunk 02: prerelease command
- [ ] Chunk 03: publish checks which commit its tag names

### Chunk 01: sourceable script with failure-path tests

Closes #51.

- `scripts/release.sh`: argument parsing and dispatch move into a function that runs only when the
  script is executed, so sourcing it defines functions and does nothing else.
- new `scripts/test-release.sh`: each case runs in a throwaway copy of the repo layout, with stub
  `git`, `gh`, `dotnet` and `yak`, on a `PATH` that holds nothing else able to reach the network.
  An unexpected command fails the case. Covers no built `.gha`, an existing Release, a failed
  upload, a failed `--latest`, and the other points where `publish` must stop before an
  irreversible step.
- `.github/workflows/dotnet-ci.yml`: one step runs it.
- Docs: `docs/release-process.md` and `.prawduct/runbooks/ship-a-release.md`.

Done when: the script's syntax check and the new tests pass, and breaking a guard in the script
makes a test fail.

### Chunk 02: prerelease command

Closes #50.

- `scripts/release.sh`: `prerelease [VERSION] [--commit REF] [--dry-run]`.
- `scripts/test-release.sh`: the version forms and refusals, the build coming from the chosen
  commit, no `--latest`, no Yak, no tracked file changed, each partial failure, and the dry run.
- Docs: `docs/release-process.md`, `.prawduct/runbooks/ship-a-release.md`,
  `.prawduct/artifacts/operational-spec.md`.

Done when: the tests pass, a dry run on the real repo reports the commit and version without
changing anything, and the live check is in "Held for the wave records commit".

### Chunk 03: publish checks which commit its tag names

The coordinator's addition of 2026-12-22. `Type: cumulative-final`.

Why: `publish` reused an existing local `vX.Y.Z` tag without looking at its commit. A leftover tag,
or a re-run after `main` moved without a version bump, would attach a binary built from `HEAD` to a
tag naming another commit, and push that binary to Yak, where it cannot be replaced.

- `scripts/release.sh`: before building, `publish` reads the tag on origin and in the local clone. It
  refuses when either names a commit other than `HEAD`, printing both commits; when one already
  names `HEAD` it continues, so a failed run can still be finished by re-running. `--dry-run` checks
  too. `publish` and `prerelease` share the check and the tag push, so a tag this run created is
  removed again when its push fails.
- `scripts/test-release.sh`: the local and origin tag, each on this commit and on another; an
  unreadable origin. The stub `git` accepts only the pushes the script is meant to make, so a push
  of `main` or a forced push fails the case.
- Docs: `docs/release-process.md`, `.prawduct/runbooks/ship-a-release.md`, and the publishing block
  of `CLAUDE.md` (which also gains `prerelease`).

Done when: the tests pass, removing either half of the check fails a case, and the cumulative review
passes.

## Held for the wave records commit

The coordinator decided on 2026-12-22 that this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`: several PRs appending to those two files at once collide at
merge, so the coordinator applies every track's entries in one records commit after the wave merges.
The entries below are this track's, to be copied as written.

### CHANGELOG entries, under `[Unreleased]`

**Added**

- **`release.sh prerelease` cuts a tester build** - For maintainers: `./scripts/release.sh prerelease [VERSION] [--commit REF]` builds the `.gha` from any commit in a temporary worktree, tags `vX.Y.Z-rc.N` on it and publishes a GitHub pre-release with the plugin attached. It never pushes to Yak, touches `main`, edits a tracked file or becomes the "latest" release, so the README download link stays on the last stable version. The version may be left out (the next patch's next rc), given as `X.Y.Z`, or given in full; one that is already released is refused.

**Fixed**

- **`release.sh publish` refuses a version tag that names another commit** - It reused an existing local `vX.Y.Z` tag without checking it, so a leftover tag could have attached the new binary to a tag showing different source. It now checks the tag on origin and locally before building, and stops with both commits named. Re-running to finish a failed publish of the same commit still works.
- **Re-running `release.sh publish` publishes a Release left as a draft** - GitHub's CLI holds a new Release as a draft until its asset is up, so a run interrupted there left one that a re-run marked latest but did not publish.
- **`release.sh` refuses a second command and names an unknown option** - `prep publish` used to run `publish`. A mistyped option such as `--dryrun` was read as a version number and refused as a malformed one; the error now says the option is unknown.

### Operator verification entry

## VRF-NNN — release-script Chunk 02 — `release.sh prerelease` against real GitHub, and its build in Rhino

**Status:** pending
**Added:** 2026-12-22 (release-script, Chunk 02)
**Where to verify:** a maintainer's machine with `gh` authenticated and push access, then a Rhino 8 install.

**Why this needs a human:** the shell tests use stub `git`, `gh` and `dotnet`. A dry run against the
real repo and the build step alone (from a detached worktree) were run; the tag push and the GitHub
pre-release were not, because they publish. Loading the built plugin needs Rhino.

**Verify:**

1. `./scripts/release.sh prerelease X.Y.Z --dry-run` with the next release's version: it names the
   rc number after the highest on origin and the commit you expect.
2. The same without `--dry-run`: it ends with a release URL. On GitHub the release is marked
   **Pre-release**, carries `Cordyceps.gha`, and its tag points at that commit.
3. `curl -sS -I https://github.com/brookstalley/cordyceps/releases/latest/download/Cordyceps.gha`
   still redirects to the last stable version's asset.
4. `git worktree list` shows no `cordyceps-prerelease` entry, and `git status` is as it was.
5. Re-run step 2 with the full `X.Y.Z-rc.N`: it replaces the asset and the release stays a
   pre-release.
6. Download the asset into Grasshopper's Libraries folder, restart Rhino, connect an MCP client:
   the `initialize` response reports `X.Y.Z-rc.N+build…`.
7. Optional, Windows (Git Bash): step 2 builds and uploads from the temporary worktree.
8. At the next stable release, on `main` after the pull: `./scripts/release.sh publish X.Y.Z --dry-run`
   reports that tag `vX.Y.Z` is free or already at the release commit, and the real `publish` puts
   the tag on that commit (`git ls-remote --tags origin vX.Y.Z*`).
