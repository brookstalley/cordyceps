# Release Process

Cordyceps is distributed two ways, and a release publishes to both:

1. **GitHub** — a `Release vX.Y.Z` commit + `vX.Y.Z` tag on `main`, and a published
   **GitHub Release** (with the `.gha` attached as a downloadable asset and the CHANGELOG
   section as its notes). That asset is what the README's manual-install link resolves to,
   via `/releases/latest/download/Cordyceps.gha`. The `.gha` itself is a build output and is
   not tracked in git — `publish` compiles it from the release commit.
2. **Yak** — the [Rhino package manager](https://yak.rhino3d.com/packages/cordyceps),
   which is how Rhino's Package Manager (`_PackageManager`) finds and installs Cordyceps.

Both are driven by a single script: **`scripts/release.sh`**. Do not run the yak/gh commands
by hand — the script keeps the csproj version, the manifest version, the GitHub tag, and the
published yak package all in lockstep. The same script cuts tester builds that are not releases
(`prerelease`, below).

## Branch model (gitflow)

- **`develop`** is the integration branch and the GitHub **default branch**. Feature branches
  branch off `develop` and merge back via PRs (see `/prawduct:pr`).
- **`main`** is the **release surface** and is **strict-protected**: no direct pushes, a PR with
  the `build-test` check is required, and even the owner cannot bypass. The only things that reach
  `main` are (a) a `develop → main` release PR and (b) version **tags**.

Because `main` rejects direct pushes, a release is split in two around the release PR. The key
fact that makes this work: **branch protection guards *branches*, not *tags*** — so the publish
half can push the `vX.Y.Z` tag even though it can't push the `main` branch.

## Getting a build without releasing

Two ways to hand someone a `.gha` that is not a release — neither touches `main` or Yak:

- **CI artifact.** Every `build-test` run on `develop`/`main` (and every PR) uploads
  `Cordyceps.gha-<sha>` to its run page. Cheapest option, but artifacts expire (90 days) and the
  downloader needs a GitHub login.
- **Pre-release.** For an outside tester, publish a GitHub pre-release so the link is anonymous
  and durable:

  ```bash
  ./scripts/release.sh prerelease                       # next patch's next rc, from HEAD
  ./scripts/release.sh prerelease 2.0.0                 # next rc of 2.0.0
  git fetch && ./scripts/release.sh prerelease 2.0.0-rc.3 --commit origin/develop
  ./scripts/release.sh prerelease 2.0.0 --dry-run       # preview, no changes
  ```

### What `prerelease` does

It resolves the commit (`--commit`, default `HEAD`) and the version → checks origin's tags →
builds the `.gha` in a temporary git worktree of that commit, with `-p:Version=` → tags
`vX.Y.Z-rc.N` on the commit and **pushes only that tag** → creates a GitHub **pre-release** with
the `.gha` attached and the commit's `[Unreleased]` notes.

- **The build is exactly the commit.** Uncommitted changes are not in it, the branch you are on
  does not matter, and your local `releases/` is left alone. The commit does not need to be on a
  pushed branch: pushing the tag publishes it.
- **It is not a release.** No Yak push, no change to `main`, no tracked file edited, and never
  marked latest, so the README's `/releases/latest/download/` link is unaffected.
- **Version.** `X.Y.Z-rc.N` is used as given. `X.Y.Z` takes the next `rc.N` tagged on origin.
  With no version, the base is the next patch after that commit's csproj version, as for `prep`.
  Pass the version when the next release is a minor or major. A version already released is
  refused, because its pre-release would sort below it.
- **The csproj never holds the suffix.** `prep` and `publish` refuse one, and `increment_patch`
  would turn a stored `1.5.0-rc.1` into `1.5.0-rc.2`.
- **Re-running.** If it fails after the tag was pushed, re-run with the same version and commit
  (the failure message prints the command): it creates the Release, or replaces the asset of one
  that exists. The same version on a different commit is refused.

The tester confirms which build they are running from the MCP `initialize` response, which
reports the version and build stamp, such as `1.5.0-rc.2+build20260827180257`. The stamp comes
from the csproj's `SourceRevisionId`, and it is what tells apart two builds that share an
assembly version (both `1.5.0-rc` builds compile to `1.5.0.0`).

To withdraw a pre-release: `gh release delete vX.Y.Z-rc.N --cleanup-tag`, then
`git tag -d vX.Y.Z-rc.N`. The number is free again once both tags are gone, but testers may still
have the old file, so prefer the next one.

## Prerequisites

- **.NET 8 SDK** (`dotnet` on PATH) — `prep`, `publish` and `prerelease` all build the `.gha`.
- **Git push access** to `origin`.
- **GitHub CLI** (`gh` on PATH), authenticated — `prep` opens the release PR, and `publish` and
  `prerelease` create GitHub Releases. Run `gh auth login` once (https://cli.github.com).
- **Rhino 8 installed** — provides the `yak` CLI (`publish` only). The script locates it
  automatically (`/Applications/Rhino 8.app/Contents/Resources/bin/yak` on macOS;
  `C:\Program Files\Rhino 8\System\yak.exe` on Windows/Git Bash), or uses `yak` if on PATH.
- **Yak authentication** (`publish` only) — a token at `~/Documents/.mcneel/yak.yml` (macOS) or
  `…/Documents/.mcneel/yak.yml` / `%APPDATA%\McNeel\yak.yml` (Windows). If none is found the
  script runs `yak login` (opens a browser). Authenticate once and the token persists.

The script supports macOS and Windows (via Git Bash). Run it from the repo root.

## Before you release

1. **Land the feature work on `develop` first** — each feature merges via its own
   `feature → develop` PR (`/prawduct:pr`), which is where its review gates run. The release PR
   itself is an *integration* PR, not a feature PR, so it does **not** re-run those gates.
2. **Keep the CHANGELOG up to date.** Add user-facing notes under a top `## [Unreleased]` section
   as you go ([Keep a Changelog](https://keepachangelog.com/) convention). `prep` renames
   `## [Unreleased]` → `## [X.Y.Z] - YYYY-MM-DD` for you; if there is no `[Unreleased]` section it
   aborts (there are no notes to ship).

## Cutting a release

> **Executing a release?** Follow `.prawduct/runbooks/ship-a-release.md` — the step-by-step
> checklist, with the pre-flight checks, the post-publish verification, and the issue
> close-out that this document does not cover. Read on here for what each step does and why.

Versioning is **semver `X.Y.Z`**; a `+0.0.1` patch is the default. The csproj `<Version>` is the
source of truth — `prep` reads it and increments the last component unless you pass a version.

**Step 1 — prep (on `develop`):**

```bash
git checkout develop && git pull
./scripts/release.sh prep            # auto-increment patch (1.4.12 -> 1.4.13)
./scripts/release.sh prep 1.4.13     # or set an explicit version
./scripts/release.sh prep --dry-run  # preview, no changes
```

`prep` bumps the version, renames the CHANGELOG section, builds the `.gha` (as a smoke test —
the binary is not committed), commits `Release vX.Y.Z` on `develop`, pushes, and opens a
`develop → main` PR.

**Step 2 — merge the release PR.** Review it on GitHub and merge once `build-test` is green.
Use a **merge commit** (not squash) so `develop` and `main` stay tree-aligned (no back-merge
needed). The merge is the one and only way the release commit reaches the protected `main`.

**Step 3 — publish (on `main`):**

```bash
git checkout main && git pull        # pull the merged release commit
./scripts/release.sh publish 1.4.13  # (or omit the version to use main's csproj)
./scripts/release.sh publish --dry-run
```

`publish` builds the `.gha` and the yak package, tags `vX.Y.Z` and **pushes only the tag**,
creates the GitHub Release (attaching the `.gha`), and pushes to yak.

### What each step does, in order

**`prep`** (on `develop`): guards branch + clean tree → checks `HEAD` is `origin/develop`'s head →
resolves the version → renames `CHANGELOG [Unreleased]` → bumps `csproj` + root `manifest.yml` → `dotnet build -c Release`
(verifies the bumped version compiles; the `.gha` lands in the gitignored `releases/`) → commits
`csproj`, `manifest.yml` and `CHANGELOG.md` as `Release vX.Y.Z` → pushes `develop` → opens the
`develop → main` PR with the CHANGELOG section as the body.

**`publish`** (on `main`, after the PR merged + pulled): guards branch + clean tree →
checks `HEAD` is `origin/main`'s head → verifies `main`'s csproj is at the version → checks that
tag `vX.Y.Z` is free or already names this commit → `dotnet build -c Release` → prepares `dist/` (`.gha`, `manifest.yml`, `icon.png`) →
`yak build` → tags `vX.Y.Z` and pushes **only the tag** → `gh release create` (`.gha` + notes,
`--latest`) → `yak push`.

`prep` and `publish` fetch their branch from origin and stop unless `HEAD` is exactly its head,
printing both commits; `--dry-run` does this too. A checkout behind origin needs `git pull`. One
with commits of its own would release what was never merged (`prep` would push them to `develop`),
so the refusal lists them. Look at them first and put any worth keeping on another branch
(`git branch <name>`); only then `git reset --keep origin/<branch>`, which takes them off this one.
`git pull` alone leaves them there. `prerelease` has no such rule, because it builds whichever commit you name.

The tag check reads both origin and the local clone, and `--dry-run` runs it too. If `vX.Y.Z` names
another commit, `publish` stops before building and prints both commits: attaching this build to
that tag would release a binary that its tagged source does not produce. A leftover local tag can
be deleted (`git tag -d vX.Y.Z`). A tag on origin means the version is taken, so release the commit
as a new version.

Re-running `publish` for a version whose Release already exists is **not** a no-op: it reconciles
that Release rather than skipping it — `gh release upload --clobber` re-attaches the `.gha` and
`gh release edit --latest --draft=false` publishes it if an interrupted run left a draft and
re-marks it latest, and either failing aborts the run. Skipping would
leave a Release with no asset, and the README's manual-install link resolves to that asset.

A `publish` that stopped partway is finished by re-running it while `main` is unmoved. Once `main`
has moved, that version is not finished: the later version contains everything in it, so publish
that one. There is deliberately no flag to publish an older commit, because it would mark the older
Release latest and point the README's download link at it. The runbook's "If `publish` stopped
partway" lists what each failure leaves behind and what to do.

`publish` builds rather than reusing whatever is in `releases/`, so the binary it ships to both
GitHub and Yak is provably compiled from the commit being released, and a fresh clone of `main`
can publish.

## Testing the release script

A release cannot be taken back, so `release.sh` is tested without performing one:

```bash
bash scripts/test-release.sh            # every case
bash scripts/test-release.sh publish    # cases whose name contains "publish"
```

It is plain bash (nothing to install) and CI runs it on every `build-test`. Each case runs a copy
of the script in a throwaway copy of the repo layout, with an empty environment and a `PATH`
holding only stub `git`, `gh`, `dotnet` and `yak` and a few text utilities. A command the stubs do
not expect fails the case. The cases cover the points where a run has to stop: a failed build, no
built `.gha`, an existing Release, a failed asset upload, a failed `--latest`, a failed tag push,
a version tag that names another commit, and a checkout that is not at its origin branch's head.
For `prerelease` they also cover that the build comes from the tagged commit, that it is never marked latest, and that nothing reaches Yak, `main` or a
tracked file.

The script runs a command only when executed. Sourcing it defines its functions and does nothing
else, which is how a case can call one of them alone.

A change to `release.sh` comes with a case that fails without it. The stubs stand in for the real
tools, so they do not show that `gh` or `yak` accept the arguments they are given; only a real
release does.

## Governance bookkeeping (Prawduct)

Pending work is recorded as one fragment per scope in `.prawduct/changes/<scope>.md`. A
feature's `feature → develop` PR adds its fragment, and every file in that directory is
release-pending. `.prawduct/change-log.md` holds no pending entries; it is shipped history only,
and nothing new is added to it. When the `develop → main` release ships those fragments, cut them:

```bash
prawduct-hook cut-change-log --release vX.Y.Z --scope <scope>...           # dry run: names what ships, what stays
prawduct-hook cut-change-log --release vX.Y.Z --scope <scope>... --apply
```

Pass one `--scope` per shipping fragment (its filename stem), or write
`.prawduct/artifacts/release-plan-vX.Y.Z.md` with a `## Release classification` table and omit
`--scope`. Without either, the cut refuses with `no-release-plan`. For each shipping fragment it
writes an entry tagged `release=vX.Y.Z` into `.prawduct/change-log-archive/YYYY-MM.md`, then
removes the fragment. A fragment left out stays pending for the next release. The cut writes
nothing on any refusal. Never hand-write a `release=` tag: the cut writes it, and
`prawduct-hook check-releasability` counts only the fragments as pending, so a tag added to
`.prawduct/change-log.md` releases nothing.

Then archive the build plans this release shipped:

```bash
prawduct-hook plan-backfill --apply
```

There is no derived-view regeneration step. Build-plan `## Status` checkboxes are written by hand —
tick a box when its chunk's review passes, and nothing overwrites it. (`prawduct-hook regen-views`
still exists but is inert: it prints a deprecation warning and writes nothing.) Older change-log
entries carry a legacy `status=` key; it is no longer read by anything.

## Notes & cautions

- **A yak publish is effectively permanent.** Published versions cannot be silently replaced or
  unpublished — bump the version and publish again to ship a fix. Use `--dry-run` if unsure.
- **`publish` pushes a tag, never the `main` branch.** That is what lets a release coexist with
  strict branch protection; the release *commit* only ever reaches `main` through the merged PR.
- **Two manifests exist.** The root `manifest.yml` is the source of truth (the script edits it);
  `dist/manifest.yml` is a generated, gitignored copy. Edit only the root one.
- **`dist/` is regenerated** on every `publish` — safe to delete between releases.
