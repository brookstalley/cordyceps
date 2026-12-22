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
Critic mode: one `cumulative` review at the end (a two-chunk plan; Chunk 02 is `cumulative-final`).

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
- **Not in scope, flagged:** `publish` reuses an existing local `vX.Y.Z` tag without checking
  which commit it points at.
- **Level:** High.

## Status

- [ ] Chunk 01: sourceable script with failure-path tests
- [ ] Chunk 02: prerelease command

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

Closes #50. `Type: cumulative-final`.

- `scripts/release.sh`: `prerelease [VERSION] [--commit REF] [--dry-run]`.
- `scripts/test-release.sh`: the version forms and refusals, the build coming from the chosen
  commit, no `--latest`, no Yak, no tracked file changed, each partial failure, and the dry run.
- Docs: `docs/release-process.md`, `.prawduct/runbooks/ship-a-release.md`,
  `.prawduct/artifacts/operational-spec.md`.

Done when: the tests pass, a dry run on the real repo reports the commit and version without
changing anything, and the cumulative review passes.
