#!/bin/bash
#
# Cordyceps Release Script — gitflow two-step, plus tester builds (macOS, Windows via Git Bash)
#
# Under gitflow, `main` is strict-protected: nothing pushes to it directly. A release is
# therefore split in two around a develop->main PR (branch protection guards branches, not
# tags — so the publish half pushes only the version tag, which is allowed):
#
#   ./scripts/release.sh prep [VERSION]      # on develop: bump version + CHANGELOG, build the
#                                            #   .gha, commit "Release vX.Y.Z", push develop, and
#                                            #   open a develop->main PR. Then merge that PR.
#   ./scripts/release.sh publish [VERSION]   # on main (after the prep PR merged + pulled): build
#                                            #   the .gha and the yak package, tag vX.Y.Z, push the
#                                            #   tag, publish the GitHub Release with the .gha
#                                            #   attached, and push to yak.
#
#   ./scripts/release.sh prerelease [VERSION] [--commit REF]
#                                            # a tester build that is not a release: build the .gha
#                                            #   from REF (default HEAD), tag vX.Y.Z-rc.N on it and
#                                            #   publish a GitHub pre-release. No Yak, no change to
#                                            #   main or to any tracked file.
#
#   ./scripts/release.sh prep --dry-run      # preview any command without making changes
#   ./scripts/release.sh --help
#
# prep and publish fetch first and refuse to run unless HEAD is the head of origin's develop
# (prep) or main (publish).
#
# Full walk-through: docs/release-process.md. Don't run the yak/gh commands by hand — this
# script keeps the csproj version, manifest version, GitHub tag, and yak package in lockstep.
#
# Prerequisites:
#   prep:    dotnet CLI, git push access to origin, gh CLI (authenticated)
#   publish: dotnet CLI (it builds the .gha it ships), git push access, gh CLI (authenticated),
#            Rhino 8 (for the yak CLI), yak login
#   prerelease: dotnet CLI, git push access, gh CLI (authenticated)
#

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
CSPROJ_REL="src/Cordyceps/Cordyceps.csproj"
CSPROJ="$PROJECT_ROOT/$CSPROJ_REL"
MANIFEST="$PROJECT_ROOT/manifest.yml"
CHANGELOG="$PROJECT_ROOT/CHANGELOG.md"
README="$PROJECT_ROOT/README.md"
RELEASES_DIR="$PROJECT_ROOT/releases"
DIST_DIR="$PROJECT_ROOT/dist"
RUNBOOK=".prawduct/runbooks/ship-a-release.md"   # named in messages, relative to the repo root

# gitflow branches
INTEGRATION_BRANCH="develop"   # where prep runs and the release PR is opened from
RELEASE_BRANCH="main"          # where publish runs; strict-protected (PR + tag only)

DRY_RUN=false
SUBCOMMAND=""
NEW_VERSION=""
PRERELEASE_COMMIT=""   # prerelease --commit
PRERELEASE_TMP=""      # prerelease's build worktree and notes; removed on exit
YAK=""

# Colors for output (works in most terminals including Windows Terminal)
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m' # No Color

log_info() { echo -e "${BLUE}[INFO]${NC} $1"; }
log_success() { echo -e "${GREEN}[OK]${NC} $1"; }
log_warn() { echo -e "${YELLOW}[WARN]${NC} $1"; }
log_error() { echo -e "${RED}[ERROR]${NC} $1"; }

usage() {
    echo "Usage: $0 <prep|publish|prerelease> [VERSION] [--dry-run]"
    echo ""
    echo "Commands:"
    echo "  prep [VERSION]     On '$INTEGRATION_BRANCH': bump version + CHANGELOG, build the .gha,"
    echo "                     commit 'Release vX.Y.Z', push, and open a '$INTEGRATION_BRANCH'->'$RELEASE_BRANCH' PR."
    echo "                     Omit VERSION to auto-increment the patch (e.g. 1.4.12 -> 1.4.13)."
    echo "  publish [VERSION]  On '$RELEASE_BRANCH' (after the prep PR is merged + pulled): build the .gha"
    echo "                     and yak package, tag vX.Y.Z, push the tag, publish the GitHub Release"
    echo "                     with the .gha attached, push to yak."
    echo "                     Omit VERSION to use the version already on '$RELEASE_BRANCH' (csproj)."
    echo "  prerelease [VERSION] [--commit REF]"
    echo "                     A build for a tester, not a release: build the .gha from REF (default"
    echo "                     HEAD), tag it vX.Y.Z-rc.N and publish a GitHub pre-release. No Yak,"
    echo "                     nothing on '$RELEASE_BRANCH', no tracked file changed. VERSION is X.Y.Z-rc.N,"
    echo "                     or X.Y.Z to take its next rc; omitted, the next patch's next rc."
    echo ""
    echo "Options:"
    echo "  --dry-run          Show what would happen without making changes"
    echo "  --help, -h         Show this help"
    echo ""
    echo "Supported platforms: macOS, Windows (Git Bash). Run from the repo root."
    echo "Full process: docs/release-process.md"
}

# Find Yak CLI dynamically
find_yak() {
    # Check if already in PATH
    if command -v yak &> /dev/null; then
        YAK="yak"
        return 0
    fi

    local yak_paths=()

    case "$(uname -s)" in
        Darwin*)
            PLATFORM="mac"
            # Search for Rhino installations on macOS
            yak_paths=(
                "/Applications/Rhino 8.app/Contents/Resources/bin/yak"
                "/Applications/Rhino 7.app/Contents/Resources/bin/yak"
                "$HOME/Applications/Rhino 8.app/Contents/Resources/bin/yak"
            )
            # Also search with mdfind (Spotlight)
            local spotlight_yak
            spotlight_yak=$(mdfind -name "yak" 2>/dev/null | grep -i "rhino" | grep "/bin/yak$" | head -1)
            if [[ -n "$spotlight_yak" ]]; then
                yak_paths+=("$spotlight_yak")
            fi
            ;;
        MINGW*|MSYS*|CYGWIN*)
            PLATFORM="windows"
            # Search for Rhino installations on Windows (Git Bash paths)
            yak_paths=(
                "/c/Program Files/Rhino 8/System/yak.exe"
                "/c/Program Files/Rhino 7/System/yak.exe"
                "/c/Program Files (x86)/Rhino 8/System/yak.exe"
            )
            # Try using PROGRAMFILES env var
            if [[ -n "$PROGRAMFILES" ]]; then
                # Convert Windows path to Unix-style for Git Bash
                local pf_unix
                pf_unix=$(cygpath -u "$PROGRAMFILES" 2>/dev/null || echo "$PROGRAMFILES")
                yak_paths+=("$pf_unix/Rhino 8/System/yak.exe")
            fi
            ;;
        *)
            PLATFORM="unknown"
            ;;
    esac

    # Try each path
    for path in "${yak_paths[@]}"; do
        if [[ -f "$path" ]]; then
            YAK="$path"
            return 0
        fi
    done

    return 1
}

# Check if logged into Yak, login if needed
ensure_yak_login() {
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would check Yak login status"
        return 0
    fi

    log_info "Checking Yak authentication..."

    local token_found=false

    # Check for token file based on platform
    case "$PLATFORM" in
        mac)
            if [[ -f "$HOME/Documents/.mcneel/yak.yml" ]] || [[ -f "$HOME/.mcneel/yak.yml" ]]; then
                token_found=true
            fi
            ;;
        windows)
            local docs_path
            docs_path=$(cygpath -u "$USERPROFILE/Documents" 2>/dev/null || echo "$USERPROFILE/Documents")
            local appdata_path
            appdata_path=$(cygpath -u "$APPDATA" 2>/dev/null || echo "$APPDATA")
            if [[ -f "$docs_path/.mcneel/yak.yml" ]] || [[ -f "$appdata_path/McNeel/yak.yml" ]]; then
                token_found=true
            fi
            ;;
    esac

    if [[ "$token_found" == true ]]; then
        log_success "Yak authentication found"
        return 0
    fi

    # No token found, prompt for login
    log_warn "Yak authentication not found. Running 'yak login'..."
    log_info "A browser window will open for authentication."
    echo ""

    "$YAK" login

    if [[ $? -eq 0 ]]; then
        log_success "Yak login successful"
    else
        log_error "Yak login failed"
        exit 1
    fi
}

# Verify the GitHub CLI is installed and authenticated (used to open PRs and create the Release)
ensure_gh() {
    if ! command -v gh &> /dev/null; then
        log_error "GitHub CLI ('gh') not found - it opens the release PR and creates the GitHub Release."
        log_error "Install it (https://cli.github.com) and run 'gh auth login', then retry."
        exit 1
    fi

    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would verify 'gh' authentication"
        return 0
    fi

    if ! gh auth status &> /dev/null; then
        log_error "GitHub CLI is not authenticated. Run 'gh auth login', then retry."
        exit 1
    fi

    log_success "GitHub CLI authenticated"
}

# Verify dotnet is available (both halves build the .gha)
ensure_dotnet() {
    if ! command -v dotnet &> /dev/null; then
        log_error "dotnet CLI not found. Install .NET SDK."
        exit 1
    fi
}

# Require the current git branch to equal the expected one
require_branch() {
    local expected="$1"
    local current
    current=$(git -C "$PROJECT_ROOT" rev-parse --abbrev-ref HEAD)
    if [[ "$current" != "$expected" ]]; then
        log_error "This command must run on '$expected', but you are on '$current'."
        log_error "Run: git checkout $expected"
        exit 1
    fi
    log_success "On branch '$expected'"
}

# Require a clean working tree (no uncommitted changes)
require_clean_tree() {
    if [[ -n "$(git -C "$PROJECT_ROOT" status --porcelain)" ]]; then
        log_error "Working tree is not clean - commit or stash changes before releasing."
        git -C "$PROJECT_ROOT" status --short
        exit 1
    fi
    log_success "Working tree clean"
}

# Stop unless commit $2 is the head of origin's branch $1, fetched now. A checkout behind origin
# lacks what was merged, and one with commits of its own holds what was never on origin.
require_origin_head() {
    local branch="$1" commit="$2"
    local tracking="refs/remotes/origin/$branch" head

    # The refspec is spelled out so the tracking ref moves even in a single-branch clone.
    if ! git -C "$PROJECT_ROOT" fetch --quiet --no-tags origin "+refs/heads/$branch:$tracking"; then
        log_error "Could not fetch $branch from origin."
        exit 1
    fi
    head=$(git -C "$PROJECT_ROOT" rev-parse --verify --quiet "$tracking^{commit}")
    if [[ "$commit" == "$head" ]]; then
        log_success "$branch is at origin/$branch ($commit)"
        return 0
    fi

    log_error "Local $branch is at $commit, but origin/$branch is at $head."
    if git -C "$PROJECT_ROOT" merge-base --is-ancestor "$commit" "$head"; then
        log_error "This checkout is behind origin/$branch. Run: git pull"
        if [[ "$branch" == "$RELEASE_BRANCH" ]]; then
            log_error "If you are retrying a publish that stopped partway, $branch has moved past that version:"
            log_error "after the pull, publish the version $branch now holds. Details: $RUNBOOK, 'If this doesn't work'."
        fi
    else
        log_error "This checkout has commits that origin/$branch does not:"
        git -C "$PROJECT_ROOT" --no-pager log --oneline "$tracking..$commit"
        log_error "Look at them before anything else: they may be work that exists nowhere else."
        log_error "To keep them, put them on a branch of their own: git branch <name>"
        log_error "Only once they are kept, or you know they are not needed, move $branch back to origin:"
        log_error "  git reset --keep origin/$branch   (it takes those commits off $branch)"
    fi
    exit 1
}

# Read <Version> from a csproj file, or stdin (portable across BSD/GNU sed)
version_from_csproj() {
    sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' "$@"
}

get_current_version() {
    version_from_csproj "$CSPROJ"
}

# Increment patch version (last number) - portable implementation
increment_patch() {
    local version="$1"
    local prefix="${version%.*}"
    local last="${version##*.}"
    local new_last=$((last + 1))
    echo "${prefix}.${new_last}"
}

# Validate version format (digits and dots)
validate_version() {
    local version="$1"
    if [[ ! "$version" =~ ^[0-9]+(\.[0-9]+)*$ ]]; then
        log_error "Invalid version format: $version"
        log_error "Expected format: X.Y.Z or X.Y.Z.W (e.g., 1.0.1 or 1.0.0.5)"
        exit 1
    fi
}

# Portable sed in-place edit (handles BSD vs GNU sed differences)
sed_inplace() {
    local pattern="$1"
    local file="$2"

    if [[ "$PLATFORM" == "mac" ]]; then
        sed -i '' "$pattern" "$file"
    else
        sed -i "$pattern" "$file"
    fi
}

# Rename CHANGELOG's top "## [Unreleased]" section to "## [version] - DATE" (prep). If the
# version section already exists, leave it. If neither exists, abort - there are no notes.
rename_changelog_unreleased() {
    local version="$1"
    local today
    today=$(date +%Y-%m-%d)

    if grep -q "## \[$version\]" "$CHANGELOG"; then
        log_success "CHANGELOG.md already has a section for $version"
        return 0
    fi

    if ! grep -q "## \[Unreleased\]" "$CHANGELOG"; then
        log_error "CHANGELOG.md has neither a [Unreleased] nor a [$version] section."
        log_error "Add your notes under '## [Unreleased]' first (Keep a Changelog convention)."
        exit 1
    fi

    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would rename CHANGELOG '## [Unreleased]' -> '## [$version] - $today'"
    else
        sed_inplace "s|## \[Unreleased\]|## [$version] - $today|" "$CHANGELOG"
        log_success "Renamed CHANGELOG '## [Unreleased]' -> '## [$version] - $today'"
    fi
}

# Check CHANGELOG has an entry for version (publish-side guard)
check_changelog() {
    local version="$1"
    log_info "Checking CHANGELOG.md for version $version..."

    if grep -q "## \[$version\]" "$CHANGELOG"; then
        log_success "CHANGELOG.md has entry for $version"
        return 0
    else
        log_error "CHANGELOG.md missing entry for version $version"
        log_error "Expected a '## [$version]' section (the prep step adds it)."
        exit 1
    fi
}

# Check README for potential issues
check_readme() {
    local version="$1"
    log_info "Checking README.md..."

    local issues=0

    # Check for hardcoded old versions (common patterns)
    if grep -qE "version.*[0-9]+\.[0-9]+\.[0-9]+" "$README" 2>/dev/null; then
        local found_versions
        found_versions=$(grep -oE "[0-9]+\.[0-9]+\.[0-9]+" "$README" | sort -u | head -5)
        if [[ -n "$found_versions" ]]; then
            log_warn "README contains version numbers - verify they're correct:"
            echo "$found_versions" | while read v; do echo "  - $v"; done
        fi
    fi

    # Check download link points at the published release asset
    if ! grep -q "releases/latest/download/Cordyceps.gha" "$README"; then
        log_warn "README may be missing the download link to the latest release asset"
        issues=$((issues + 1))
    fi

    if [[ $issues -eq 0 ]]; then
        log_success "README.md looks good"
    fi
}

# Update version in csproj
update_csproj_version() {
    local version="$1"
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would update $CSPROJ to version $version"
    else
        sed_inplace "s|<Version>[^<]*</Version>|<Version>$version</Version>|" "$CSPROJ"
        log_success "Updated csproj to version $version"
    fi
}

# Update version in the Yak manifest (copied into dist/ by prepare_dist)
update_manifest_version() {
    local version="$1"
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would update $MANIFEST to version $version"
    else
        sed_inplace "s|^version: .*|version: $version|" "$MANIFEST"
        log_success "Updated manifest to version $version"
    fi
}

# Build the GHA
build_gha() {
    log_info "Building Cordyceps..."
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would run: dotnet build -c Release"
    else
        dotnet build -c Release "$CSPROJ"
        log_success "Build completed"
    fi
}

# Prepare dist directory for Yak
prepare_dist() {
    log_info "Preparing distribution directory..."
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would create $DIST_DIR with GHA, manifest, and icon"
    else
        if [[ ! -f "$RELEASES_DIR/Cordyceps.gha" ]]; then
            log_error "No built plugin at $RELEASES_DIR/Cordyceps.gha"
            log_error "The build reported success but produced no .gha there - check the csproj"
            log_error "CopyToReleases target. (The file is a build output, not tracked in git.)"
            exit 1
        fi
        rm -rf "$DIST_DIR"
        mkdir -p "$DIST_DIR"
        cp "$RELEASES_DIR/Cordyceps.gha" "$DIST_DIR/"
        cp "$MANIFEST" "$DIST_DIR/"
        cp "$PROJECT_ROOT/src/Cordyceps/Resources/CordycepsIcon.png" "$DIST_DIR/icon.png"
        log_success "Distribution directory prepared"
    fi
}

# Build Yak package
build_yak() {
    local version="$1"
    log_info "Building Yak package..."
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would run: yak build --platform any --version $version"
    else
        local original_dir="$(pwd)"
        cd "$DIST_DIR"
        "$YAK" build --platform any --version "$version"
        cd "$original_dir"
        log_success "Yak package built"
    fi
}

# Commit the version bump on the integration branch (prep)
commit_release() {
    local version="$1"
    log_info "Committing release bump..."
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would commit version bump as 'Release v$version' on $INTEGRATION_BRANCH"
        return 0
    fi

    # Only the bumped sources ride to main via the PR. The .gha is a build output, not a tracked
    # file: publish rebuilds it and attaches it to the GitHub Release, which is where the README
    # download points. CHANGELOG was renamed by rename_changelog_unreleased.
    git -C "$PROJECT_ROOT" add "$CSPROJ" "$MANIFEST" "$CHANGELOG"
    git -C "$PROJECT_ROOT" commit -m "Release v$version"
    log_success "Committed 'Release v$version'"
}

# Push the integration branch (prep)
push_integration_branch() {
    log_info "Pushing $INTEGRATION_BRANCH..."
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would push $INTEGRATION_BRANCH to origin"
    else
        git -C "$PROJECT_ROOT" push origin "$INTEGRATION_BRANCH"
        log_success "Pushed $INTEGRATION_BRANCH"
    fi
}

# Extract a CHANGELOG section body (everything under "## [version]" up to the next
# "## [" heading), dropping the heading line and any leading blank lines. Portable awk:
# index(...)==1 is a literal anchored match, so the bracketed version needs no escaping.
extract_changelog_notes() {
    local version="$1"
    awk -v ver="## [$version]" '
        index($0, ver) == 1 { f = 1; next }
        f && index($0, "## [") == 1 { exit }
        f { if (!started && $0 == "") next; started = 1; print }
    ' "$CHANGELOG"
}

# Open the develop->main release PR (prep). A release PR is an integration PR, not a feature
# PR, so it does not go through /prawduct:pr's feature gates (each feature was already reviewed
# on its own feature->develop PR). It does run CI (build-test) as a required check on main.
open_release_pr() {
    local version="$1"
    log_info "Opening $INTEGRATION_BRANCH -> $RELEASE_BRANCH release PR..."

    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would open PR $INTEGRATION_BRANCH -> $RELEASE_BRANCH titled 'Release v$version'"
        return 0
    fi

    # Re-use the existing PR if one is already open for this branch.
    local existing
    existing=$(gh pr list --head "$INTEGRATION_BRANCH" --base "$RELEASE_BRANCH" --state open \
        --json url --jq '.[0].url' 2>/dev/null || true)
    if [[ -n "$existing" ]]; then
        log_warn "A $INTEGRATION_BRANCH -> $RELEASE_BRANCH PR is already open: $existing"
        log_info "Merge it, then run: $0 publish $version"
        return 0
    fi

    local notes_file
    notes_file=$(mktemp)
    {
        echo "Release **v$version**."
        echo ""
        extract_changelog_notes "$version"
    } > "$notes_file"

    local pr_url
    if ! pr_url=$(gh pr create --base "$RELEASE_BRANCH" --head "$INTEGRATION_BRANCH" \
        --title "Release v$version" --body-file "$notes_file"); then
        rm -f "$notes_file"
        log_error "gh pr create failed - open the $INTEGRATION_BRANCH -> $RELEASE_BRANCH PR manually."
        exit 1
    fi
    rm -f "$notes_file"
    log_success "Release PR opened: $pr_url"
}

# Print the tags on origin as `git ls-remote` lists them. A failed lookup is an error: read as "no
# tags" it would let a run reuse a version that is already taken.
read_origin_tags() {
    if ! git -C "$PROJECT_ROOT" ls-remote --tags origin; then
        log_error "Could not read the tags on origin." >&2
        exit 1
    fi
}

# The commit tag $2 points at, given `git ls-remote --tags` output in $1; empty if there is none.
# An annotated tag is listed twice, and the "^{}" line is the one naming the commit.
remote_tag_commit() {
    awk -v tag="refs/tags/$2" '
        $2 == tag { direct = $1 }
        $2 == tag "^{}" { peeled = $1 }
        END { print (peeled != "" ? peeled : direct) }
    ' <<< "$1"
}

# The commit local tag $1 points at; empty if there is none
local_tag_commit() {
    git -C "$PROJECT_ROOT" rev-parse --verify --quiet "refs/tags/$1^{commit}" || true
}

# Stop unless tag $1 is absent or already points at commit $2, both on origin (commit $3) and
# locally (commit $4). A binary attached to a tag naming another commit is not built from the
# source that tag shows. $5 says what to do when the tag on origin is the one in the way.
require_tag_free_or_at() {
    local tag="$1" commit="$2" remote_commit="$3" local_commit="$4" origin_advice="$5"

    if [[ -n "$remote_commit" && "$remote_commit" != "$commit" ]]; then
        log_error "Tag $tag on origin already points at $remote_commit, not $commit."
        log_error "$origin_advice"
        exit 1
    fi
    if [[ -n "$local_commit" && "$local_commit" != "$commit" ]]; then
        log_error "Local tag $tag already points at $local_commit, not $commit."
        log_error "It is not what origin has. If it is a leftover, delete it: git tag -d $tag"
        exit 1
    fi
}

# Put tag $1 on commit $2 with message $3 and push that tag alone (branch protection allows tag
# pushes). $4 is the commit origin's tag already points at (empty when origin has none), $5 the
# local tag's; require_tag_free_or_at has checked both.
push_version_tag() {
    local tag="$1" commit="$2" message="$3" remote_commit="$4" local_commit="$5"

    if [[ -n "$remote_commit" ]]; then
        log_info "Tag $tag is already on origin at this commit"
        return 0
    fi

    local created=false
    if [[ -z "$local_commit" ]]; then
        git -C "$PROJECT_ROOT" tag -a "$tag" -m "$message" "$commit"
        created=true
    fi

    if ! git -C "$PROJECT_ROOT" push origin "refs/tags/$tag"; then
        # Leave nothing behind that would block, or be mistaken for, a later attempt.
        if [[ "$created" == true ]]; then
            git -C "$PROJECT_ROOT" tag -d "$tag"
        fi
        log_error "Could not push tag $tag. Nothing was published."
        exit 1
    fi
    log_success "Tag $tag pushed"
}

# Create the GitHub Release from the pushed tag, attaching the .gha and CHANGELOG notes
create_github_release() {
    local version="$1"
    log_info "Creating GitHub Release v$version..."

    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would create GitHub Release v$version with releases/Cordyceps.gha attached"
        return 0
    fi

    # A tag can be pushed without a Release object; re-running must not hard-fail. But skipping
    # outright would leave a Release with no .gha, and the README's manual-install link resolves
    # to that asset - a missing one is a 404 for every user, not a cosmetic gap. So reconcile the
    # existing Release instead of returning blind.
    if gh release view "v$version" &> /dev/null; then
        log_warn "GitHub Release v$version already exists - reconciling asset and latest flag"
        if ! gh release upload "v$version" "$RELEASES_DIR/Cordyceps.gha#Cordyceps.gha" --clobber; then
            log_error "Could not attach Cordyceps.gha to the existing Release v$version."
            log_error "The README download link resolves to that asset - attach it manually."
            exit 1
        fi
        # gh creates a Release as a draft until its asset is up, so an interrupted run leaves one.
        if ! gh release edit "v$version" --latest --draft=false; then
            log_error "Could not mark Release v$version as latest."
            log_error "/releases/latest/download/Cordyceps.gha serves whichever Release is latest."
            exit 1
        fi
        log_success "GitHub Release v$version reconciled (asset attached, marked latest)"
        return 0
    fi

    local notes_file
    notes_file=$(mktemp)
    extract_changelog_notes "$version" > "$notes_file"

    if [[ ! -s "$notes_file" ]]; then
        rm -f "$notes_file"
        log_error "Could not extract CHANGELOG notes for $version (empty section?)"
        exit 1
    fi

    # Tested condition: failure is handled here (not via set -e), so cleanup always runs.
    if ! gh release create "v$version" \
        "$RELEASES_DIR/Cordyceps.gha#Cordyceps.gha" \
        --title "v$version" \
        --notes-file "$notes_file" \
        --latest; then
        rm -f "$notes_file"
        log_error "gh release create failed for v$version (the tag was pushed; create the Release manually or re-run)"
        exit 1
    fi

    rm -f "$notes_file"
    log_success "GitHub Release v$version published"
}

# Push to Yak
yak_push() {
    local version="$1"
    log_info "Pushing to Yak package manager..."

    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would run: yak push cordyceps-$version-any.yak"
        return
    fi

    local yak_file
    yak_file=$(find "$DIST_DIR" -name "*.yak" 2>/dev/null | head -1)

    if [[ -z "$yak_file" ]]; then
        log_error "No .yak file found in $DIST_DIR"
        exit 1
    fi

    log_info "Pushing $yak_file..."
    "$YAK" push "$yak_file"
    log_success "Published to Yak package manager"
}

# ----------------------------------------------------------------------------
# prep: on develop, bump + CHANGELOG + build + commit + push + open release PR
# ----------------------------------------------------------------------------
do_prep() {
    echo ""
    echo "=========================================="
    echo "    Cordyceps Release - PREP"
    echo "=========================================="
    echo ""

    require_branch "$INTEGRATION_BRANCH"
    require_clean_tree
    ensure_dotnet
    ensure_gh   # opens the PR

    local commit
    commit=$(git -C "$PROJECT_ROOT" rev-parse --verify --quiet "HEAD^{commit}")
    require_origin_head "$INTEGRATION_BRANCH" "$commit"

    CURRENT_VERSION=$(get_current_version)
    log_info "Current version: $CURRENT_VERSION"

    if [[ -z "$NEW_VERSION" ]]; then
        NEW_VERSION=$(increment_patch "$CURRENT_VERSION")
        log_info "Auto-incrementing to: $NEW_VERSION"
    else
        validate_version "$NEW_VERSION"
        log_info "Setting version to: $NEW_VERSION"
    fi

    if [[ "$NEW_VERSION" == "$CURRENT_VERSION" ]]; then
        log_error "New version must differ from current version ($CURRENT_VERSION)"
        exit 1
    fi

    echo ""
    log_info "Running pre-flight checks..."
    # rename_changelog_unreleased already aborts when there are no notes (neither a
    # [version] nor an [Unreleased] section), so a separate check_changelog here would be
    # redundant in the real path and wrong under --dry-run (the rename only logs, so the
    # [version] section wouldn't exist yet). publish keeps its check_changelog.
    rename_changelog_unreleased "$NEW_VERSION"
    check_readme "$NEW_VERSION"
    echo ""

    if [[ "$DRY_RUN" == true ]]; then
        log_warn "DRY RUN MODE - No changes will be made"
        echo ""
    fi

    update_csproj_version "$NEW_VERSION"
    update_manifest_version "$NEW_VERSION"
    build_gha
    commit_release "$NEW_VERSION"
    push_integration_branch
    open_release_pr "$NEW_VERSION"

    echo ""
    echo "=========================================="
    if [[ "$DRY_RUN" == true ]]; then
        log_success "Dry run (prep) completed - no changes made"
    else
        log_success "Prep for v$NEW_VERSION completed!"
        echo ""
        echo "  Next: review + merge the release PR (CI 'build-test' must pass), then run:"
        echo "    $0 publish $NEW_VERSION"
    fi
    echo "=========================================="
    echo ""
}

# ----------------------------------------------------------------------------
# publish: on main (after the prep PR merged), build yak + tag + GH Release + yak push
# ----------------------------------------------------------------------------
do_publish() {
    echo ""
    echo "=========================================="
    echo "    Cordyceps Release - PUBLISH"
    echo "=========================================="
    echo ""

    # Find Yak CLI (publish needs it)
    if ! find_yak; then
        log_error "Yak CLI not found. Make sure Rhino 8 is installed."
        case "$(uname -s)" in
            Darwin*) log_error "Expected at: /Applications/Rhino 8.app/Contents/Resources/bin/yak" ;;
            MINGW*|MSYS*|CYGWIN*) log_error "Expected at: C:\\Program Files\\Rhino 8\\System\\yak.exe" ;;
        esac
        exit 1
    fi
    log_info "Platform: $PLATFORM"
    log_info "Yak CLI: $YAK"

    require_branch "$RELEASE_BRANCH"
    require_clean_tree
    # The commit is fixed here, so the tag names the commit the build started from.
    local commit
    commit=$(git -C "$PROJECT_ROOT" rev-parse --verify --quiet "HEAD^{commit}")
    require_origin_head "$RELEASE_BRANCH" "$commit"
    ensure_dotnet   # publish builds the .gha it ships
    ensure_gh
    ensure_yak_login

    # Version comes from main (the prep PR already bumped it); an explicit arg must match.
    CURRENT_VERSION=$(get_current_version)
    if [[ -z "$NEW_VERSION" ]]; then
        NEW_VERSION="$CURRENT_VERSION"
        log_info "Publishing version from $RELEASE_BRANCH csproj: $NEW_VERSION"
    else
        validate_version "$NEW_VERSION"
        if [[ "$NEW_VERSION" != "$CURRENT_VERSION" ]]; then
            log_error "Requested $NEW_VERSION but $RELEASE_BRANCH csproj is at $CURRENT_VERSION."
            log_error "If $NEW_VERSION is the newer one, its release PR ($INTEGRATION_BRANCH -> $RELEASE_BRANCH) has not merged."
            log_error "If $CURRENT_VERSION is the newer one, $RELEASE_BRANCH has moved past $NEW_VERSION: publish $CURRENT_VERSION instead."
            exit 1
        fi
    fi

    echo ""
    log_info "Running pre-flight checks..."
    check_changelog "$NEW_VERSION"

    # The tag may exist from an earlier run on this same commit, never for another one.
    local tags remote_commit local_commit
    tags=$(read_origin_tags)
    remote_commit=$(remote_tag_commit "$tags" "v$NEW_VERSION")
    local_commit=$(local_tag_commit "v$NEW_VERSION")
    require_tag_free_or_at "v$NEW_VERSION" "$commit" "$remote_commit" "$local_commit" \
        "That version is taken. Do not move the tag: release this commit as a new version (prep)."
    log_success "Tag v$NEW_VERSION is free or already at $commit"
    echo ""

    if [[ "$DRY_RUN" == true ]]; then
        log_warn "DRY RUN MODE - No changes will be made"
        echo ""
    fi

    # Build here, not just in prep: the .gha is not tracked, so what lands in the Yak package and
    # the GitHub Release must be compiled from the commit being released rather than whatever a
    # local build happened to leave in releases/ (on a fresh clone, nothing at all).
    build_gha
    prepare_dist
    build_yak "$NEW_VERSION"
    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would tag v$NEW_VERSION on $commit and push the tag (not the branch)"
    else
        push_version_tag "v$NEW_VERSION" "$commit" "Release v$NEW_VERSION" \
            "$remote_commit" "$local_commit"
    fi
    create_github_release "$NEW_VERSION"
    yak_push "$NEW_VERSION"

    echo ""
    echo "=========================================="
    if [[ "$DRY_RUN" == true ]]; then
        log_success "Dry run (publish) completed - no changes made"
    else
        log_success "Release v$NEW_VERSION published!"
        echo ""
        echo "  GitHub: https://github.com/brookstalley/cordyceps/releases/tag/v$NEW_VERSION"
        echo "  Yak:    https://yak.rhino3d.com/packages/cordyceps"
    fi
    echo "=========================================="
    echo ""
}

# ----------------------------------------------------------------------------
# prerelease: a tester build of any commit; touches neither main, Yak nor a tracked file
# ----------------------------------------------------------------------------

# Pre-release versions are checked here rather than by widening validate_version, so a suffix can
# never reach prep or publish.
is_version_base() {
    [[ "$1" =~ ^[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?$ ]]
}

is_prerelease_version() {
    [[ "$1" =~ ^[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?-rc\.[1-9][0-9]*$ ]]
}

# One more than the highest rc number tagged for base version $2 in ls-remote output $1
next_rc_number() {
    awk -v prefix="refs/tags/v$2-rc." '
        index($2, prefix) == 1 {
            n = substr($2, length(prefix) + 1)
            if (n ~ /^[0-9]+$/ && n + 0 > max) max = n + 0
        }
        END { print max + 1 }
    ' <<< "$1"
}

# Turn NEW_VERSION (empty, X.Y.Z or X.Y.Z-rc.N) into a full X.Y.Z-rc.N for commit $2
resolve_prerelease_version() {
    local tags="$1" commit="$2"
    local base

    if is_prerelease_version "$NEW_VERSION"; then
        base="${NEW_VERSION%-rc.*}"
    else
        base="$NEW_VERSION"
        if [[ -z "$base" ]]; then
            local current
            current=$(git -C "$PROJECT_ROOT" show "$commit:$CSPROJ_REL" | version_from_csproj)
            if ! is_version_base "$current"; then
                log_error "Could not read an X.Y.Z version from $CSPROJ_REL at $commit (got '$current')."
                log_error "Pass the version: $0 prerelease X.Y.Z-rc.N"
                exit 1
            fi
            base=$(increment_patch "$current")
        fi
        NEW_VERSION="$base-rc.$(next_rc_number "$tags" "$base")"
    fi

    if [[ -n "$(remote_tag_commit "$tags" "v$base")" ]]; then
        log_error "v$base is already released, so a pre-release of it would sort below the release."
        log_error "Pass a later version: $0 prerelease X.Y.Z"
        exit 1
    fi
}

cleanup_prerelease() {
    [[ -n "$PRERELEASE_TMP" ]] || return 0
    if [[ -d "$PRERELEASE_TMP/tree" ]] \
        && ! git -C "$PROJECT_ROOT" worktree remove --force "$PRERELEASE_TMP/tree"; then
        log_warn "Could not remove the build worktree: git worktree remove --force $PRERELEASE_TMP/tree"
        return 0
    fi
    rm -rf "$PRERELEASE_TMP"
}

# Build the .gha from a clean checkout of $1, stamped with version $2. A separate worktree means
# the binary holds exactly that commit, and the local releases/ is left alone.
build_prerelease() {
    local commit="$1" version="$2"

    PRERELEASE_TMP=$(mktemp -d "${TMPDIR:-/tmp}/cordyceps-prerelease.XXXXXX")
    # The status is saved and re-raised so cleanup cannot turn a failure into success.
    trap 'status=$?; cleanup_prerelease; exit $status' EXIT

    local tree="$PRERELEASE_TMP/tree"
    git -C "$PROJECT_ROOT" worktree add --detach "$tree" "$commit"

    # A commit that tracked a built .gha must not pass it off as this build's output.
    rm -f "$tree/releases/Cordyceps.gha"

    log_info "Building $version..."
    dotnet build -c Release -p:Version="$version" "$tree/$CSPROJ_REL"

    if [[ ! -f "$tree/releases/Cordyceps.gha" ]]; then
        log_error "The build reported success but produced no releases/Cordyceps.gha."
        exit 1
    fi
    log_success "Build completed"
}

# Publish (or finish publishing) the pre-release for tag v$1, built in PRERELEASE_TMP from $2.
# Never marked latest: the README's download link serves whichever Release is latest.
create_github_prerelease() {
    local version="$1" commit="$2"
    local tree="$PRERELEASE_TMP/tree"
    local asset="$tree/releases/Cordyceps.gha#Cordyceps.gha"
    local retry="$0 prerelease $version --commit $commit"

    if gh release view "v$version" &> /dev/null; then
        log_warn "Pre-release v$version already exists - replacing its asset"
        if ! gh release upload "v$version" "$asset" --clobber \
            || ! gh release edit "v$version" --draft=false --prerelease; then
            log_error "Could not finish the pre-release. Retry with: $retry"
            exit 1
        fi
        return 0
    fi

    local notes_file="$PRERELEASE_TMP/notes.md"
    {
        echo "A build for testing, not a release. Built from $commit."
        echo ""
        echo "The server reports version \`$version\` in its MCP \`initialize\` response."
        echo ""
        CHANGELOG="$tree/CHANGELOG.md" extract_changelog_notes "Unreleased"
    } > "$notes_file"

    if ! gh release create "v$version" "$asset" \
        --verify-tag \
        --prerelease \
        --latest=false \
        --title "v$version" \
        --notes-file "$notes_file"; then
        log_error "gh release create failed. Tag v$version is on origin; finish with: $retry"
        exit 1
    fi
}

do_prerelease() {
    echo ""
    echo "=========================================="
    echo "    Cordyceps Release - PRERELEASE"
    echo "=========================================="
    echo ""

    if [[ -n "$NEW_VERSION" ]] && ! is_version_base "$NEW_VERSION" \
        && ! is_prerelease_version "$NEW_VERSION"; then
        log_error "Invalid pre-release version: $NEW_VERSION"
        log_error "Expected X.Y.Z-rc.N (e.g. 1.6.0-rc.1), or X.Y.Z to take its next rc number."
        exit 1
    fi

    ensure_dotnet
    ensure_gh

    local ref="${PRERELEASE_COMMIT:-HEAD}"
    local commit
    if ! commit=$(git -C "$PROJECT_ROOT" rev-parse --verify --quiet "$ref^{commit}"); then
        log_error "Not a commit: $ref"
        exit 1
    fi

    local tags
    tags=$(read_origin_tags)

    resolve_prerelease_version "$tags" "$commit"

    # The tag may exist from an earlier attempt at this same build, never for another commit.
    local remote_commit local_commit
    remote_commit=$(remote_tag_commit "$tags" "v$NEW_VERSION")
    local_commit=$(local_tag_commit "v$NEW_VERSION")
    require_tag_free_or_at "v$NEW_VERSION" "$commit" "$remote_commit" "$local_commit" \
        "Pass another rc number."

    log_info "Pre-release: v$NEW_VERSION"
    log_info "Commit:      $commit ($ref)"
    if [[ -n "$(git -C "$PROJECT_ROOT" status --porcelain)" ]]; then
        log_warn "Uncommitted changes are not part of this build; it is built from the commit."
    fi
    echo ""

    if [[ "$DRY_RUN" == true ]]; then
        log_info "[DRY-RUN] Would build the .gha from that commit with -p:Version=$NEW_VERSION"
        log_info "[DRY-RUN] Would tag v$NEW_VERSION on it and push only that tag"
        log_info "[DRY-RUN] Would publish a GitHub pre-release with Cordyceps.gha attached"
        log_success "Dry run (prerelease) completed - no changes made"
        return 0
    fi

    build_prerelease "$commit" "$NEW_VERSION"
    push_version_tag "v$NEW_VERSION" "$commit" "Pre-release v$NEW_VERSION" \
        "$remote_commit" "$local_commit"
    create_github_prerelease "$NEW_VERSION" "$commit"

    echo ""
    log_success "Pre-release v$NEW_VERSION published"
    echo ""
    echo "  https://github.com/brookstalley/cordyceps/releases/tag/v$NEW_VERSION"
    echo ""
}

# Parse arguments (<subcommand> [VERSION] [--dry-run]) and run the command
main() {
    while [[ $# -gt 0 ]]; do
        case $1 in
            --dry-run)
                DRY_RUN=true
                shift
                ;;
            --help|-h)
                usage
                exit 0
                ;;
            --commit)
                if [[ $# -lt 2 || -z "$2" || "$2" == -* ]]; then
                    log_error "--commit needs a commit, branch or tag"
                    exit 1
                fi
                PRERELEASE_COMMIT="$2"
                shift 2
                ;;
            prep|publish|prerelease)
                # A second command must not silently replace the first: publish is irreversible.
                if [[ -n "$SUBCOMMAND" ]]; then
                    log_error "Only one command is allowed, got '$SUBCOMMAND' and '$1'"
                    usage
                    exit 1
                fi
                SUBCOMMAND="$1"
                shift
                ;;
            -*)
                log_error "Unknown option: $1"
                usage
                exit 1
                ;;
            *)
                if [[ -z "$NEW_VERSION" ]]; then
                    NEW_VERSION="$1"
                else
                    log_error "Unexpected argument: $1"
                    usage
                    exit 1
                fi
                shift
                ;;
        esac
    done

    if [[ -n "$PRERELEASE_COMMIT" && "$SUBCOMMAND" != "prerelease" ]]; then
        log_error "--commit applies only to prerelease"
        exit 1
    fi

    # Default PLATFORM for sed_inplace when publish's find_yak hasn't run (prep path)
    case "$(uname -s)" in
        Darwin*) PLATFORM="${PLATFORM:-mac}" ;;
        MINGW*|MSYS*|CYGWIN*) PLATFORM="${PLATFORM:-windows}" ;;
        *) PLATFORM="${PLATFORM:-unknown}" ;;
    esac

    # Prerequisites common to every command
    if [[ ! -f "$CSPROJ" ]]; then
        log_error "Cannot find $CSPROJ"
        exit 1
    fi

    case "$SUBCOMMAND" in
        prep) do_prep ;;
        publish) do_publish ;;
        prerelease) do_prerelease ;;
        "")
            log_error "Missing command. Expected 'prep', 'publish' or 'prerelease'."
            echo ""
            usage
            exit 1
            ;;
        *)
            log_error "Unknown command: $SUBCOMMAND"
            usage
            exit 1
            ;;
    esac
}

# Sourcing the script (scripts/test-release.sh does) defines its functions and runs nothing.
if [[ "${BASH_SOURCE[0]}" == "$0" ]]; then
    main "$@"
fi
