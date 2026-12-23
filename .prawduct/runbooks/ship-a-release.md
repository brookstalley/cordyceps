---
runbook: ship-a-release
tier: 2
owner: Cordyceps maintainer
last_verified: null
verified_by: null
triggers:
  - CHANGELOG has shippable notes under `## [Unreleased]` and you want them in users' hands
  - A reporter has verified a fix on a pre-release and is waiting for a stable build
---

# Ship a Cordyceps release

A release lands in **four places** and is only done when all four agree: the `main` branch, a
`vX.Y.Z` git tag, a GitHub Release with `Cordyceps.gha` attached, and the Yak package.
`scripts/release.sh` does all four. This runbook is the sequence around it — the checks it does not
do, and the announcing it cannot do.

## When to use this

Cutting a stable `X.Y.Z` release from `develop`.

**Not this:** giving a tester a build without releasing. That is `./scripts/release.sh prerelease`
or a CI artifact — see `docs/release-process.md` → "Getting a build without releasing". Do not run
`publish` for it; a Yak push cannot be taken back.

For what each script step does internally and why the flow is split in two, read
`docs/release-process.md`. This runbook does not restate it.

## Prerequisites

Missing any of these strands you mid-release, and `publish` is the half that strands worst.

- `dotnet`, `git` push access, and `gh` authenticated (`gh auth status`)
- **Rhino 8 installed** — it supplies the `yak` CLI at
  `/Applications/Rhino 8.app/Contents/Resources/bin/yak` (macOS)
- **Yak login** — `yak login` once; the token persists at `~/Documents/.mcneel/yak.yml`

`scripts/release.sh` checks only that the token *file exists*, not that it is still valid. An
expired token therefore passes its check and fails at `yak push` — the very last action of
`publish`, after the tag and the GitHub Release are already live. Probe it before you start:

    /Applications/Rhino\ 8.app/Contents/Resources/bin/yak owner list cordyceps

**Expected:** `brooks`. If it errors, run `yak login` before step 1.

> 🚧 **UNVERIFIED** — this command succeeds with a valid token, but it has not been observed
> failing against an expired one, so it may be a public read that proves nothing.
> Confirm the next time a token actually expires; until then treat a pass as weak evidence.

## Phase A — Pre-flight (on `develop`)

1. Get onto a clean, current `develop`:
   `git checkout develop && git pull && git status --porcelain`
   **Expected:** the `status` line prints **nothing**.
   **If it prints anything:** commit or stash first — `prep` refuses a dirty tree.

2. Run the suite and the release script's tests:
   `dotnet test src/Cordyceps.Tests/Cordyceps.Tests.csproj -c Release && bash scripts/test-release.sh`
   **Expected:** `Failed: 0` on the `dotnet` summary line, and `0 failed` on the last line.
   **If anything failed:** stop. Fix it on `develop` first — the release PR does **not** re-run
   feature review gates, so this is the last gate that catches it.

3. Check `## [Unreleased]` has no duplicate subsection headings:
   `awk '/^## \[Unreleased\]/{u=1;next} /^## \[/{u=0} u&&/^### /' CHANGELOG.md | sort | uniq -d`
   **Expected:** **no output.**
   **If a heading is listed twice:** merge those blocks now. `prep` renames the section verbatim, so
   duplicates ship into the released changelog permanently.

4. List the issues this release closes and confirm each is verified by its reporter:
   `gh issue list --state open`
   **Expected:** you can name, for each, the comment where the reporter confirmed the fix.
   Write the numbers down — step 16 needs them.
   *An issue nobody confirmed is not release-blocking, but you are about to tell its reporter it is
   fixed. Know which ones those are.*

## Phase B — Prep and merge

5. Preview the bump:
   `./scripts/release.sh prep X.Y.Z --dry-run`
   **Expected:** it reports the current version and `X.Y.Z` as the new one, and exits without
   touching anything.

6. Run it for real:
   `./scripts/release.sh prep X.Y.Z`
   **Expected:** it ends by printing the URL of a new `develop → main` PR.
   **If the push of `develop` failed:** nothing is public. The `Release vX.Y.Z` commit exists only
   in your checkout, so a re-run is refused and lists it. If that is the only commit listed,
   `git reset --keep origin/develop` (`prep` makes it again), then repeat from step 5.
   **If `gh pr create` failed:** the commit is already pushed to `develop` — open the PR by hand
   rather than re-running `prep`, which would try to bump the version a second time.

7. Wait for the required check:
   `gh pr checks <PR#> --watch`
   **Expected:** `build-test` reports `pass`.
   **If it fails:** fix on `develop` and push; the PR updates in place.

8. Merge it — **`--merge`, never squash**, so `develop` and `main` stay tree-aligned:
   `gh pr merge <PR#> --merge`
   **Expected:** `Merged pull request #<n>`.
   **If GitHub rejects `--merge`:** stop and fix the repo setting. Do not fall back to `--squash`;
   it forks `main` from `develop` and every later release inherits the divergence.

## Phase C — Publish

9. Move to the merged release commit:
   `git checkout main && git pull && git status --porcelain`
   **Expected:** no output from `status`, and `grep '<Version>' src/Cordyceps/Cordyceps.csproj`
   shows `X.Y.Z`.

10. Preview the publish:
    `./scripts/release.sh publish X.Y.Z --dry-run`
    **Expected:** it names the tag, the commit the tag would go on, the Release, and the `.yak` it
    would push, and changes nothing.

> ⚠️ **IRREVERSIBLE — step 11 pushes to Yak.**
> A published Yak version cannot be replaced, overwritten, or unpublished. A mistake is fixed only
> by burning the version number and publishing another. The tag and the GitHub Release are both
> reversible; Yak is not.
> **Proceed only if:** steps 2 and 10 both passed on this exact commit.
> **Abort if:** the dry run named a version you did not expect. Aborting here costs nothing.

11. Publish:
    `./scripts/release.sh publish X.Y.Z`
    **Expected:** it pushes the tag, creates the Release, and reports the Yak push succeeded.
    **If it stopped partway:** see "If `publish` stopped partway" below. Usually: fix the cause and
    re-run the same command, before anything else merges to `main`. Re-running after a *successful*
    Yak push fails at Yak, which is correct and harmless.

## Phase D — Verify users can actually get it

The script reports its own success. These three check the systems it wrote to.

12. The download link in the README resolves to the new asset:
    `curl -sS -o /dev/null -w '%{http_code}\n' -L https://github.com/brookstalley/cordyceps/releases/latest/download/Cordyceps.gha`
    **Expected:** `200`.
    **If `404`:** the Release exists with no asset attached, or is not marked latest — re-run
    step 11 to reconcile it.

13. The Release carries the binary:
    `gh release view vX.Y.Z --json assets --jq '.assets[].name'`
    **Expected:** `Cordyceps.gha`.

14. Yak has the new version:
    `/Applications/Rhino\ 8.app/Contents/Resources/bin/yak search cordyceps`
    **Expected:** `cordyceps (X.Y.Z)`.
    *This is what Rhino's Package Manager serves. It can lag a few minutes.*

## Phase E — Close out

15. Cut the shipped change fragments and archive the finished plans, on a branch off `develop`
    (`git checkout develop && git pull && git checkout -b chore/records-vX.Y.Z`). The fragments
    that shipped are the ones in the tagged tree:
    `git ls-tree --name-only vX.Y.Z .prawduct/changes/`
    Pass the name of each `.md` file it lists, without `.md`, as a `--scope`:
    `prawduct-hook cut-change-log --release vX.Y.Z --scope <scope>...`
    **Expected:** a dry run naming those scopes as shipping. Then run the same command with
    `--apply`, run `prawduct-hook plan-backfill --apply`, commit, and merge the branch by PR.
    **If it prints `refused:`:** nothing was written; the message names what to fix.
    *Never write a `release=` tag by hand. See `docs/release-process.md` →
    "Governance bookkeeping (Prawduct)".*

16. Close each issue from step 4, naming the release:
    `gh issue close <N> --comment "Shipped in vX.Y.Z: <link>"`
    **Expected:** `gh issue list --state open` no longer shows them.
    *Reporters who verified a pre-release are waiting on exactly this; several may have rolled back
    to the last stable build until they see it.*

17. If any change in this release still needs a human in a live Rhino, append it to
    `.prawduct/operator-verification.md` as a `## VRF-<id>` entry with `**Status:** pending`.

## Done when

`yak search cordyceps` reports `X.Y.Z`, the `curl` in step 12 returns `200`, and
`gh issue list --state open` shows nothing that this release fixed.

## If this doesn't work

- **`prep` aborts with "CHANGELOG.md has neither a [Unreleased] nor a [X.Y.Z] section"** — there are
  no notes to ship. Write them under `## [Unreleased]` and re-run.
- **`prep` or `publish` aborts with "Local <branch> is at ..., but origin/<branch> is at ..."** —
  `git pull` if it says your checkout is behind (on a retry of `publish`, read "If `publish` stopped
  partway" first). If it lists commits of your own, look at each one: they may exist nowhere else.
  Put any worth keeping on another branch (`git branch <name>`). Only then
  `git reset --keep origin/<branch>`, which takes them off this branch, and re-run.
- **`publish` aborts with "Requested X.Y.Z but main csproj is at ..."** — if `main` is at an older
  version, the release PR is not merged: return to step 8. If it is at a newer one, `main` has moved
  past X.Y.Z: publish the newer version, from step 9.
- **`publish` aborts with "Local tag vX.Y.Z already points at ..."** — your clone has a leftover tag
  on another commit. Check that `git rev-parse HEAD` is the merged release commit; if it is, run
  `git tag -d vX.Y.Z` and re-run step 11.
- **`publish` aborts with "Tag vX.Y.Z on origin already points at ..."** — that version was already
  tagged from another commit, for example because `main` gained commits, without a new version,
  after a `publish` that stopped partway. Do not move or delete the tag: release what is on `main`
  as a new version, from step 1.
- **Anything else, or the version is already burned on Yak** — stop and pick it up with a fresh
  version number. There is no rush that justifies improvising here; nothing is on fire.

### If `publish` stopped partway

`publish` works in this order: build and package, push the tag, create the GitHub Release, push to
Yak. Find the last thing that happened:

| It stopped at | What exists | While `main` has not moved |
|---|---|---|
| Any check, the build, or `yak build` | Nothing public | Fix the cause, re-run step 11 |
| The tag push | Normally nothing public; the script removes the local tag it made | Re-run step 11. If the tag did reach origin, the re-run finds it there and continues |
| The GitHub Release | The tag; perhaps a draft Release, or one without its `.gha` | Re-run step 11: it creates or repairs the Release, then pushes to Yak |
| The Yak push | The tag and the Release. GitHub users have the version, the Package Manager does not | Check step 14 first: if Yak already lists `X.Y.Z`, the push did land and you are done. Otherwise fix the cause (usually `yak login`), re-run step 11 and re-check step 14 |

Finish before anything else merges to `main`, because `publish` releases only `origin/main`'s head.

**If `main` has moved**, the re-run is refused. Do not go back to the old commit, and do not move or
delete a pushed tag. Run `git checkout main && git pull`, then
`grep '<Version>' src/Cordyceps/Cordyceps.csproj`:

- **It shows a later version** (another release PR merged): publish that version, from step 10. It
  contains everything in `X.Y.Z`, so `X.Y.Z` never reaching Yak costs users nothing.
- **It still shows `X.Y.Z` and the tag is on origin** (`git ls-remote --tags origin vX.Y.Z`
  prints it): the number is taken. Release what is on `main` as a new version, from step 1.
- **It still shows `X.Y.Z` and that prints nothing:** nothing was published. Continue from step 10;
  the release now includes the commits `main` gained.

A version left unfinished keeps its tag, and its Release if it has one. Say so in the later
version's Release notes if anyone was told to expect it.
