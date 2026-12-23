#!/bin/bash
#
# Tests for scripts/release.sh, in plain bash so they need nothing installed.
#
#   bash scripts/test-release.sh           # every case
#   bash scripts/test-release.sh publish   # cases whose name contains "publish"
#
# A release cannot be taken back, so no case can reach the real thing. Each one runs a COPY of the
# script inside a throwaway copy of the repo layout, with an empty environment and a PATH that
# holds only stub git/gh/dotnet/yak and the few text utilities the script needs. A command the
# stubs do not expect, and a command that is not on that PATH at all, both fail the case.
#
# The stubs keep their state in files under the case's stub/ directory. A case sets the state
# (release-exists, no-gha, fail, ...), runs the script, and asserts on stub/calls.

set -u

SCRIPTS_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SCRIPT_UNDER_TEST="$SCRIPTS_DIR/release.sh"

# Without this directory every path below would start at /, so stop here.
WORK="$(mktemp -d "${TMPDIR:-/tmp}/release-test.XXXXXX")" || exit 1
trap 'rm -rf "$WORK"' EXIT
BIN="$WORK/bin"
mkdir -p "$BIN"

# ----------------------------------------------------------------------------
# Sandbox: the only commands a case can run
# ----------------------------------------------------------------------------
for tool in bash sed awk grep mktemp cp rm mkdir date find head sort uname cat dirname; do
    real="$(command -v "$tool")" || { echo "test-release: '$tool' not found" >&2; exit 1; }
    ln -s "$real" "$BIN/$tool"
done

cat > "$BIN/stub-common.sh" <<'EOF'
line="${0##*/} $*"
echo "$line" >> "$STUB_DIR/calls"
violate() {
    echo "$line" >> "$STUB_DIR/violations"
    echo "stub: unexpected command: $line" >&2
    exit 99
}
# stub/fail holds command prefixes that must fail
if [[ -f "$STUB_DIR/fail" ]]; then
    while IFS= read -r prefix; do
        if [[ -n "$prefix" && "$line" == "$prefix"* ]]; then
            echo "stub: forced failure: $line" >&2
            exit 1
        fi
    done < "$STUB_DIR/fail"
fi
EOF

# Write a stub named $1, with the body read from stdin
make_stub() {
    { echo '#!/bin/bash'; cat; } > "$BIN/$1"
    command chmod +x "$BIN/$1"
}

# refs/<name> holds a commit id, commits/<id>/ that commit's files, local-tags/<name> the commit a
# tag points at, and remote-tags is what `git ls-remote --tags origin` prints. origin/<branch> is
# the head origin has; only a fetch copies it to the clone's remote-tracking ref. ancestors holds
# "<older> <newer>" pairs. `git log` lists one made-up commit for the range it is asked for.
make_stub git <<'EOF'
repo="$PWD"
if [[ "$1" == "-C" ]]; then repo="$2"; shift 2; fi
. "${0%/*}/stub-common.sh"
if [[ "$1" == "--no-pager" ]]; then shift; fi

# Print the commit $1 names, or fail
resolve() {
    case "$1" in
        refs/tags/*) cat "$STUB_DIR/local-tags/${1#refs/tags/}" 2>/dev/null ;;
        *)
            if [[ -f "$STUB_DIR/refs/$1" ]]; then cat "$STUB_DIR/refs/$1"
            elif [[ -d "$STUB_DIR/commits/$1" ]]; then echo "$1"
            else return 1
            fi
            ;;
    esac
}

case "$1" in
    rev-parse)
        case "$*" in
            "rev-parse --abbrev-ref HEAD") cat "$STUB_DIR/branch" ;;
            "rev-parse --verify --quiet "*"^{commit}") resolve "${4%'^{commit}'}" || exit 1 ;;
            *) violate ;;
        esac
        ;;
    status) [[ ! -f "$STUB_DIR/dirty" ]] || cat "$STUB_DIR/dirty" ;;
    show) cat "$STUB_DIR/commits/${2%%:*}/${2#*:}" ;;
    fetch)
        branch="${!#}"
        branch="${branch##*refs/remotes/origin/}"
        [[ "$*" == "fetch --quiet --no-tags origin +refs/heads/$branch:refs/remotes/origin/$branch" ]] \
            || violate
        cp "$STUB_DIR/origin/$branch" "$STUB_DIR/refs/refs/remotes/origin/$branch"
        ;;
    merge-base)
        [[ $# -eq 4 && "$2" == "--is-ancestor" ]] || violate
        grep -qxF -- "$3 $4" "$STUB_DIR/ancestors" || exit 1
        ;;
    log)
        [[ $# -eq 3 && "$2" == "--oneline" && "$3" == refs/remotes/origin/*..* ]] || violate
        echo "abc1234 Unmerged work"
        ;;
    ls-remote)
        [[ "$*" == "ls-remote --tags origin" ]] || violate
        [[ ! -f "$STUB_DIR/remote-tags" ]] || cat "$STUB_DIR/remote-tags"
        ;;
    worktree)
        case "$2 $3" in
            "add --detach") mkdir -p "$4" && cp -R "$STUB_DIR/commits/$5/." "$4" ;;
            "remove --force") rm -rf "$4" ;;
            *) violate ;;
        esac
        ;;
    tag)
        case "$2" in
            -a) if [[ $# -ge 6 ]]; then commit="$6"; else commit="$(cat "$STUB_DIR/refs/HEAD")"; fi
                echo "$commit" > "$STUB_DIR/local-tags/$3" ;;
            -d) rm -f "$STUB_DIR/local-tags/$3" ;;
            *) violate ;;
        esac
        ;;
    add|commit) ;;
    push)
        # The integration branch or one version tag, never main, another ref or a forced push
        case "$*" in
            *" "*" "*" "*) violate ;;
            "push origin develop"|"push origin refs/tags/v"*) ;;
            *) violate ;;
        esac
        ;;
    *) violate ;;
esac
EOF

make_stub gh <<'EOF'
. "${0%/*}/stub-common.sh"
case "$1 ${2:-}" in
    "auth status") ;;
    "release view") [[ -f "$STUB_DIR/release-exists" ]] || exit 1 ;;
    "release edit") ;;
    "release upload"|"release create"|"pr create")
        while [[ $# -gt 0 ]]; do
            case "$1" in
                --notes-file|--body-file) cp "$2" "$STUB_DIR/notes" ;;
                *"#Cordyceps.gha") cp "${1%#*}" "$STUB_DIR/asset" ;;
            esac
            shift
        done
        if [[ "$line" == "gh release create"* ]]; then : > "$STUB_DIR/release-exists"; fi
        echo "https://example.invalid/pull/1"
        ;;
    "pr list") ;;
    *) violate ;;
esac
EOF

make_stub dotnet <<'EOF'
. "${0%/*}/stub-common.sh"
[[ "$1" == "build" ]] || violate
project=""
for arg in "$@"; do
    case "$arg" in *.csproj) project="$arg" ;; esac
done
[[ -n "$project" ]] || violate
if [[ ! -f "$STUB_DIR/no-gha" ]]; then
    out="${project%/src/Cordyceps/Cordyceps.csproj}/releases"
    mkdir -p "$out"
    { echo "built by: $*"; cat "$project"; } > "$out/Cordyceps.gha"
fi
EOF

make_stub yak <<'EOF'
. "${0%/*}/stub-common.sh"
case "$1" in
    build) : > cordyceps-test-any.yak ;;
    push|login) ;;
    *) violate ;;
esac
EOF

# Anything that could reach a network or the desktop is a tripwire
for tool in curl wget ssh scp nc nuget mdfind open xdg-open; do
    make_stub "$tool" <<'EOF'
. "${0%/*}/stub-common.sh"
violate
EOF
done

# The script looks for an installed yak at a fixed path when none is on PATH, so a stub that failed
# to be written must stop the run rather than leave a gap.
for tool in git gh dotnet yak mdfind; do
    [[ -x "$BIN/$tool" ]] || { echo "test-release: no stub for '$tool'" >&2; exit 1; }
done

# ----------------------------------------------------------------------------
# Fixture and runners
# ----------------------------------------------------------------------------
HEAD_COMMIT="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
FEATURE_COMMIT="bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"   # the ref "feature", at version 2.0.0
OTHER_COMMIT="dddddddddddddddddddddddddddddddddddddddd"     # where origin's branch is when not at HEAD

CASE=""      # the current case's directory
REPO=""      # the throwaway repo inside it
STATUS=0     # exit status of the last run
FAILED=0     # set by any assertion in the current case

new_fixture() {
    CASE="$WORK/$1"
    REPO="$CASE/repo"
    mkdir -p "$REPO/scripts" "$REPO/src/Cordyceps/Resources" "$CASE/stub" "$CASE/tmp" \
        "$CASE/home/Documents/.mcneel"
    cp "$SCRIPT_UNDER_TEST" "$REPO/scripts/release.sh"
    printf '<Project>\n  <Version>1.2.3</Version>\n</Project>\n' > "$REPO/src/Cordyceps/Cordyceps.csproj"
    printf 'name: cordyceps\nversion: 1.2.3\n' > "$REPO/manifest.yml"
    cat > "$REPO/CHANGELOG.md" <<'EOF'
# Changelog

## [Unreleased]

- A change that has not shipped

## [1.2.3] - 2026-01-01

- The change that shipped in 1.2.3
EOF
    echo "https://example.invalid/releases/latest/download/Cordyceps.gha" > "$REPO/README.md"
    echo "icon" > "$REPO/src/Cordyceps/Resources/CordycepsIcon.png"
    echo "token: fake" > "$CASE/home/Documents/.mcneel/yak.yml"
    echo "main" > "$CASE/stub/branch"
    : > "$CASE/stub/calls"

    mkdir -p "$CASE/stub/refs/refs/remotes/origin" "$CASE/stub/local-tags" "$CASE/stub/origin"
    : > "$CASE/stub/ancestors"
    local branch
    for branch in main develop; do
        echo "$HEAD_COMMIT" > "$CASE/stub/origin/$branch"
        echo "$HEAD_COMMIT" > "$CASE/stub/refs/refs/remotes/origin/$branch"
    done
    echo "$HEAD_COMMIT" > "$CASE/stub/refs/HEAD"
    echo "$FEATURE_COMMIT" > "$CASE/stub/refs/feature"
    add_commit "$HEAD_COMMIT" 1.2.3
    add_commit "$FEATURE_COMMIT" 2.0.0
    cp -R "$REPO" "$CASE/repo.orig"
}

# A commit's files: the repo as it stands, at version $2
add_commit() {
    local tree="$CASE/stub/commits/$1"
    mkdir -p "$tree/src/Cordyceps"
    printf '<Project>\n  <Version>%s</Version>\n</Project>\n' "$2" > "$tree/src/Cordyceps/Cordyceps.csproj"
    cp "$REPO/CHANGELOG.md" "$tree/CHANGELOG.md"
}

# A tag on origin, as ls-remote lists a lightweight one
remote_tag() { printf '%s\trefs/tags/%s\n' "$2" "$1" >> "$CASE/stub/remote-tags"; }

# Move origin's branch $1 off HEAD. $2 is where HEAD then stands: behind, ahead or diverged. The
# remote-tracking ref stays where it was, as in a clone that has not fetched.
origin_moves() {
    echo "$OTHER_COMMIT" > "$CASE/stub/origin/$1"
    case "$2" in
        behind) echo "$HEAD_COMMIT $OTHER_COMMIT" > "$CASE/stub/ancestors" ;;
        ahead) echo "$OTHER_COMMIT $HEAD_COMMIT" > "$CASE/stub/ancestors" ;;
        diverged) : ;;
        *) flunk "origin_moves: no relation '$2'" ;;
    esac
}

# Run a command inside the sandbox, from the throwaway repo
sandboxed() {
    (cd "$REPO" && env -i HOME="$CASE/home" PATH="$BIN" TMPDIR="$CASE/tmp" STUB_DIR="$CASE/stub" "$@") \
        > "$CASE/out" 2>&1
    STATUS=$?
}

# Run the script the way a person does
release() {
    sandboxed "$BIN/bash" "$REPO/scripts/release.sh" "$@"
}

# Source the script, then run one of its functions or any other command
sourced() {
    sandboxed "$BIN/bash" -c 'source "$1"; shift; "$@"' sourced "$REPO/scripts/release.sh" "$@"
}

# Make every command starting with $1 fail
fail_on() { echo "$1" >> "$CASE/stub/fail"; }

# ----------------------------------------------------------------------------
# Assertions
# ----------------------------------------------------------------------------
flunk() {
    FAILED=1
    echo "    $1"
}

assert_succeeded() { [[ $STATUS -eq 0 ]] || flunk "expected success, got exit $STATUS"; }
assert_refused() { [[ $STATUS -ne 0 ]] || flunk "expected failure, got exit 0"; }
assert_output() { grep -qF -- "$1" "$CASE/out" || flunk "output lacks: $1"; }
assert_called() { grep -qF -- "$1" "$CASE/stub/calls" || flunk "never ran: $1"; }
assert_not_called() {
    if grep -qF -- "$1" "$CASE/stub/calls"; then flunk "ran, and must not have: $1"; fi
}
assert_file_contains() { grep -qF -- "$2" "$1" 2>/dev/null || flunk "${1#"$CASE"/} lacks: $2"; }

# The first call matching $1 comes before the first call matching $2
assert_order() {
    local first second
    first=$(grep -nF -- "$1" "$CASE/stub/calls" | head -1)
    second=$(grep -nF -- "$2" "$CASE/stub/calls" | head -1)
    if [[ -z "$first" || -z "$second" || "${first%%:*}" -ge "${second%%:*}" ]]; then
        flunk "expected '$1' before '$2'"
    fi
}

assert_count() {
    local found
    found=$(grep -cF -- "$1" "$CASE/stub/calls")
    [[ "$found" -eq "$2" ]] || flunk "ran '$1' $found times, expected $2"
}

# --latest=false is fine; a bare --latest would move the README's download link
assert_never_marked_latest() {
    if grep -qE -- '--latest( |$)' "$CASE/stub/calls"; then flunk "a release was marked latest"; fi
}

assert_repo_untouched() {
    diff -r "$CASE/repo.orig" "$REPO" > /dev/null || flunk "the repo's files changed"
}

assert_no_build_worktree_left() {
    [[ -z "$(find "$CASE/tmp" -name 'cordyceps-prerelease.*')" ]] || flunk "a build worktree was left behind"
}

# Nothing that another person could see happened
assert_nothing_published() {
    assert_not_called "git push"
    assert_not_called "gh release create"
    assert_not_called "gh release upload"
    assert_not_called "gh release edit"
    assert_not_called "gh pr create"
    assert_not_called "yak push"
}

# ----------------------------------------------------------------------------
# The sandbox itself
# ----------------------------------------------------------------------------
test_sandbox_resolves_every_release_tool_to_a_stub() {
    local tool
    for tool in git gh dotnet yak curl; do
        sourced command -v "$tool"
        assert_output "$BIN/$tool"
    done
}

test_sandbox_records_an_unexpected_command() {
    local unexpected
    for unexpected in "git fetch origin" "git fetch origin main:main" "git push" "git push origin main" \
        "git push origin --tags" \
        "git push --force origin develop" "git push origin develop --force" "git tag -f v1.2.3" \
        "gh release delete v1.2.3" "gh api user" "yak yank cordyceps" "curl https://example.invalid"; do
        sourced $unexpected
        assert_refused
        assert_file_contains "$CASE/stub/violations" "$unexpected"
        rm -f "$CASE/stub/violations"   # expected here, and the runner would fail the case on it
    done
}

# ----------------------------------------------------------------------------
# Sourcing and the command line
# ----------------------------------------------------------------------------
test_sourcing_runs_nothing() {
    sourced true
    assert_succeeded
    [[ ! -s "$CASE/out" ]] || flunk "sourcing printed something"
    [[ ! -s "$CASE/stub/calls" ]] || flunk "sourcing ran a command"
}

test_args_no_command_is_refused() {
    release
    assert_refused
    assert_output "Missing command"
    assert_nothing_published
}

test_args_a_second_command_is_refused() {
    release prep publish
    assert_refused
    assert_output "Only one command"
    assert_nothing_published
    assert_not_called "dotnet"
}

test_args_unknown_option_is_refused() {
    release publish --dryrun
    assert_refused
    assert_output "Unknown option: --dryrun"
    assert_nothing_published
    assert_not_called "dotnet"
}

# ----------------------------------------------------------------------------
# publish
# ----------------------------------------------------------------------------
test_publish_releases_in_order() {
    release publish
    assert_succeeded
    assert_order "dotnet build" "yak build"
    assert_order "yak build" "git tag -a v1.2.3"
    assert_called "git tag -a v1.2.3 -m Release v1.2.3 $HEAD_COMMIT"
    assert_count "git push" 1
    assert_order "git push origin refs/tags/v1.2.3" "gh release create v1.2.3"
    assert_order "gh release create v1.2.3" "yak push"
    assert_called "releases/Cordyceps.gha#Cordyceps.gha"
    assert_called "--latest"
    assert_file_contains "$CASE/stub/notes" "The change that shipped in 1.2.3"
}

test_publish_at_origin_main_fetches_before_building() {
    release publish
    assert_succeeded
    assert_output "main is at origin/main ($HEAD_COMMIT)"
    assert_order "git fetch --quiet --no-tags origin +refs/heads/main:" "dotnet build"
}

# publish from a checkout where HEAD stands $1 relative to origin/main, and check it goes no further
refused_off_origin_main() {
    origin_moves main "$1"
    local option
    for option in "" --dry-run; do
        release publish $option
        assert_refused
        assert_output "Local main is at $HEAD_COMMIT, but origin/main is at $OTHER_COMMIT."
    done
    assert_not_called "dotnet build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_behind_origin_main_is_refused() {
    refused_off_origin_main behind
    assert_output "behind origin/main. Run: git pull"
    # a retry of a partial publish is told which version to release instead
    assert_output "publish the version main now holds"
    assert_output ".prawduct/runbooks/ship-a-release.md"
    [[ -f "$SCRIPTS_DIR/../.prawduct/runbooks/ship-a-release.md" ]] || flunk "the runbook named is missing"
    # a stale checkout is reported as such, not as the version mismatch it also causes
    release publish 1.2.4
    assert_output "behind origin/main. Run: git pull"
}

# A publish stopped at Yak, then main moved to a later release: the old version is refused with the
# way forward, and the later one publishes.
test_publish_after_a_failed_yak_push_main_moves_on() {
    fail_on "yak push"
    release publish
    assert_refused
    : > "$CASE/stub/fail"
    remote_tag v1.2.3 "$HEAD_COMMIT"

    origin_moves main behind
    release publish 1.2.3
    assert_refused
    assert_output "publish the version main now holds"

    # git pull
    echo "$OTHER_COMMIT" > "$CASE/stub/refs/HEAD"
    sed 's/1\.2\.3/1.2.4/' "$CASE/repo.orig/src/Cordyceps/Cordyceps.csproj" \
        > "$REPO/src/Cordyceps/Cordyceps.csproj"
    printf '\n## [1.2.4] - 2026-01-02\n\n- The next change\n' >> "$REPO/CHANGELOG.md"
    rm -f "$CASE/stub/release-exists"

    release publish 1.2.3
    assert_refused
    assert_output "publish 1.2.4 instead"

    : > "$CASE/stub/calls"
    release publish
    assert_succeeded
    assert_called "git push origin refs/tags/v1.2.4"
    assert_called "gh release create v1.2.4"
    assert_called "yak push"
}

# The refusal names the commits HEAD has beyond origin's branch $1, before it mentions the reset
assert_names_the_extra_commits() {
    assert_called "git --no-pager log --oneline refs/remotes/origin/$1..$HEAD_COMMIT"
    assert_output "abc1234 Unmerged work"
    local listed reset
    listed=$(grep -nF "abc1234 Unmerged work" "$CASE/out" | head -1)
    reset=$(grep -nF "git reset --keep origin/$1" "$CASE/out" | head -1)
    [[ -n "$reset" && "${listed%%:*}" -lt "${reset%%:*}" ]] || flunk "the reset is not after the commits"
    assert_output "Look at them before anything else"
    assert_output "git branch <name>"
}

test_publish_ahead_of_origin_main_is_refused() {
    refused_off_origin_main ahead
    assert_names_the_extra_commits main
}

test_publish_diverged_from_origin_main_is_refused() {
    refused_off_origin_main diverged
    assert_names_the_extra_commits main
}

test_publish_unfetchable_origin_main_stops_it() {
    fail_on "git fetch"
    release publish
    assert_refused
    assert_output "Could not fetch main from origin"
    assert_not_called "dotnet build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_dry_run_changes_nothing() {
    release publish --dry-run
    assert_succeeded
    assert_nothing_published
    assert_not_called "git tag"
    assert_not_called "dotnet build"
    assert_not_called "yak build"
    [[ ! -e "$REPO/dist" ]] || flunk "dry run created dist/"
}

test_publish_off_main_is_refused() {
    echo "develop" > "$CASE/stub/branch"
    release publish
    assert_refused
    assert_not_called "dotnet build"
    assert_nothing_published
}

test_publish_dirty_tree_is_refused() {
    echo " M README.md" > "$CASE/stub/dirty"
    release publish
    assert_refused
    assert_not_called "dotnet build"
    assert_nothing_published
}

test_publish_without_a_changelog_entry_is_refused() {
    echo "# Changelog" > "$REPO/CHANGELOG.md"
    release publish
    assert_refused
    assert_not_called "dotnet build"
    assert_nothing_published
}

test_publish_of_a_version_main_is_not_at_is_refused() {
    release publish 1.2.4
    assert_refused
    assert_output "Requested 1.2.4 but main csproj is at 1.2.3"
    assert_not_called "dotnet build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_without_a_tool_it_needs_is_refused() {
    local tool
    for tool in dotnet gh; do
        # hides $tool from the script's own lookup; the stub stays first on PATH
        sourced eval 'command() { [[ "$*" != "-v '$tool'" ]] && builtin command "$@"; }; main publish'
        assert_refused
        assert_output "not found"
    done
    # A run without yak on PATH would find an installed one at its fixed path, so the lookup is replaced.
    sourced eval 'find_yak() { return 1; }; main publish'
    assert_refused
    assert_output "Yak CLI not found"
    assert_not_called "dotnet build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_without_github_login_is_refused() {
    fail_on "gh auth status"
    release publish
    assert_refused
    assert_output "GitHub CLI is not authenticated"
    assert_not_called "dotnet build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_failed_yak_login_publishes_nothing() {
    rm "$CASE/home/Documents/.mcneel/yak.yml"
    fail_on "yak login"
    release publish
    assert_refused
    assert_called "yak login"
    assert_not_called "dotnet build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_failed_yak_build_publishes_nothing() {
    fail_on "yak build"
    release publish
    assert_refused
    assert_called "yak build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_failed_build_publishes_nothing() {
    fail_on "dotnet build"
    release publish
    assert_refused
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_without_a_built_gha_publishes_nothing() {
    : > "$CASE/stub/no-gha"
    release publish
    assert_refused
    assert_output "No built plugin"
    assert_not_called "yak build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_local_tag_on_another_commit_is_refused() {
    echo "$FEATURE_COMMIT" > "$CASE/stub/local-tags/v1.2.3"
    local option
    for option in "" --dry-run; do
        release publish $option
        assert_refused
        assert_output "Local tag v1.2.3 already points at $FEATURE_COMMIT, not $HEAD_COMMIT"
        assert_output "git tag -d v1.2.3"
    done
    assert_not_called "dotnet build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_origin_tag_on_another_commit_is_refused() {
    # an annotated tag: the first line names the tag object, the second the commit
    remote_tag v1.2.3 "cccccccccccccccccccccccccccccccccccccccc"
    remote_tag "v1.2.3^{}" "$FEATURE_COMMIT"
    echo "$HEAD_COMMIT" > "$CASE/stub/local-tags/v1.2.3"
    release publish
    assert_refused
    assert_output "Tag v1.2.3 on origin already points at $FEATURE_COMMIT, not $HEAD_COMMIT"
    assert_output "release this commit as a new version"
    assert_not_called "dotnet build"
    assert_not_called "git tag"
    assert_nothing_published
}

test_publish_local_tag_on_this_commit_is_pushed_and_released() {
    echo "$HEAD_COMMIT" > "$CASE/stub/local-tags/v1.2.3"
    release publish
    assert_succeeded
    assert_not_called "git tag"
    assert_order "git push origin refs/tags/v1.2.3" "gh release create v1.2.3"
    assert_called "yak push"
}

test_publish_origin_tag_on_this_commit_is_released() {
    # as in a clone that never fetched the tag
    remote_tag v1.2.3 "cccccccccccccccccccccccccccccccccccccccc"
    remote_tag "v1.2.3^{}" "$HEAD_COMMIT"
    release publish
    assert_succeeded
    assert_not_called "git tag"
    assert_not_called "git push"
    assert_called "gh release create v1.2.3"
    assert_called "yak push"
}

test_publish_unreadable_origin_tags_stop_it() {
    fail_on "git ls-remote"
    release publish
    assert_refused
    assert_output "Could not read the tags on origin"
    assert_not_called "dotnet build"
    assert_nothing_published
}

test_publish_failed_tag_push_creates_no_release() {
    fail_on "git push"
    release publish
    assert_refused
    assert_called "git tag -d v1.2.3"
    [[ ! -e "$CASE/stub/local-tags/v1.2.3" ]] || flunk "the local tag survived"
    assert_not_called "gh release create"
    assert_not_called "yak push"
}

test_publish_failed_release_create_does_not_push_to_yak() {
    fail_on "gh release create"
    release publish
    assert_refused
    assert_output "gh release create failed"
    assert_not_called "yak push"
}

test_publish_existing_release_gets_the_asset_and_latest() {
    : > "$CASE/stub/release-exists"
    release publish
    assert_succeeded
    assert_not_called "gh release create"
    assert_called "gh release upload v1.2.3"
    assert_called "--clobber"
    assert_order "gh release upload v1.2.3" "gh release edit v1.2.3 --latest"
    assert_order "gh release edit v1.2.3 --latest" "yak push"
    assert_called "--draft=false"   # an upload interrupted midway leaves the Release a draft
}

test_publish_failed_asset_upload_stops() {
    : > "$CASE/stub/release-exists"
    fail_on "gh release upload"
    release publish
    assert_refused
    assert_output "Could not attach Cordyceps.gha"
    assert_not_called "gh release edit"
    assert_not_called "yak push"
}

test_publish_failed_latest_flag_stops() {
    : > "$CASE/stub/release-exists"
    fail_on "gh release edit"
    release publish
    assert_refused
    assert_output "Could not mark Release v1.2.3 as latest"
    assert_not_called "yak push"
}

test_publish_rerun_after_a_failed_yak_push_finishes() {
    fail_on "yak push"
    release publish
    assert_refused
    rm -f "$CASE/stub/fail"
    : > "$CASE/stub/calls"
    release publish
    assert_succeeded
    assert_not_called "git tag"
    assert_called "gh release upload v1.2.3"
    assert_called "yak push"
}

# ----------------------------------------------------------------------------
# prep
# ----------------------------------------------------------------------------
test_prep_bumps_commits_and_opens_the_release_pr() {
    echo "develop" > "$CASE/stub/branch"
    release prep
    assert_succeeded
    assert_file_contains "$REPO/src/Cordyceps/Cordyceps.csproj" "<Version>1.2.4</Version>"
    assert_file_contains "$REPO/manifest.yml" "version: 1.2.4"
    assert_file_contains "$REPO/CHANGELOG.md" "## [1.2.4] - "
    assert_order "git fetch --quiet --no-tags origin +refs/heads/develop:" "git commit"
    assert_order "git commit" "git push origin develop"
    assert_order "git push origin develop" "gh pr create --base main --head develop"
    assert_not_called "yak"
    assert_not_called "gh release"
}

# prep from a checkout where HEAD stands $1 relative to origin/develop, and check it goes no further
refused_off_origin_develop() {
    echo "develop" > "$CASE/stub/branch"
    origin_moves develop "$1"
    local option
    for option in "" --dry-run; do
        release prep $option
        assert_refused
        assert_output "Local develop is at $HEAD_COMMIT, but origin/develop is at $OTHER_COMMIT."
    done
    assert_not_called "dotnet build"
    assert_not_called "git commit"
    assert_nothing_published
    assert_repo_untouched
}

test_prep_behind_origin_develop_is_refused() {
    refused_off_origin_develop behind
    assert_output "behind origin/develop. Run: git pull"
}

test_prep_ahead_of_origin_develop_is_refused() {
    refused_off_origin_develop ahead
    assert_names_the_extra_commits develop
}

test_prep_diverged_from_origin_develop_is_refused() {
    refused_off_origin_develop diverged
    assert_names_the_extra_commits develop
}

test_prep_unfetchable_origin_develop_stops_it() {
    echo "develop" > "$CASE/stub/branch"
    fail_on "git fetch"
    release prep
    assert_refused
    assert_output "Could not fetch develop from origin"
    assert_not_called "git commit"
    assert_nothing_published
    assert_repo_untouched
}

test_prep_dry_run_changes_nothing() {
    echo "develop" > "$CASE/stub/branch"
    release prep --dry-run
    assert_succeeded
    assert_output "develop is at origin/develop ($HEAD_COMMIT)"
    assert_not_called "dotnet build"
    assert_not_called "git commit"
    assert_nothing_published
    assert_repo_untouched
}

test_prep_failed_build_commits_nothing() {
    echo "develop" > "$CASE/stub/branch"
    fail_on "dotnet build"
    release prep
    assert_refused
    assert_not_called "git commit"
    assert_nothing_published
}

test_prep_failed_push_opens_no_pr() {
    echo "develop" > "$CASE/stub/branch"
    fail_on "git push"
    release prep
    assert_refused
    assert_not_called "gh pr create"
}

# ----------------------------------------------------------------------------
# prerelease
# ----------------------------------------------------------------------------
test_prerelease_publishes_an_rc_of_the_next_patch() {
    release prerelease
    assert_succeeded
    assert_called "dotnet build -c Release -p:Version=1.2.4-rc.1 "
    assert_called "git tag -a v1.2.4-rc.1 -m Pre-release v1.2.4-rc.1 $HEAD_COMMIT"
    assert_count "git push" 1
    assert_called "git push origin refs/tags/v1.2.4-rc.1"
    assert_called "gh release create v1.2.4-rc.1 "
    assert_called "--verify-tag --prerelease --latest=false"
    assert_never_marked_latest
    assert_order "dotnet build" "git tag"
    assert_order "git push" "gh release create"
    assert_not_called "yak"
    assert_not_called "git add"
    assert_not_called "git commit"
    assert_file_contains "$CASE/stub/notes" "$HEAD_COMMIT"
    assert_file_contains "$CASE/stub/notes" "A change that has not shipped"
    if grep -qF "shipped in 1.2.3" "$CASE/stub/notes"; then flunk "notes repeat a released section"; fi
    assert_repo_untouched
    assert_no_build_worktree_left
}

test_prerelease_builds_the_commit_it_tags() {
    release prerelease --commit feature
    assert_succeeded
    assert_called "git worktree add --detach"
    assert_called "git tag -a v2.0.1-rc.1 -m Pre-release v2.0.1-rc.1 $FEATURE_COMMIT"
    assert_file_contains "$CASE/stub/asset" "<Version>2.0.0</Version>"
    assert_file_contains "$CASE/stub/asset" "-p:Version=2.0.1-rc.1"
    assert_repo_untouched
}

test_prerelease_takes_the_next_free_rc_number() {
    remote_tag v1.2.4-rc.1 "$FEATURE_COMMIT"
    remote_tag v1.2.4-rc.10 "$FEATURE_COMMIT"
    remote_tag "v1.2.4-rc.10^{}" "$FEATURE_COMMIT"
    remote_tag v1.2.4-rc.2 "$FEATURE_COMMIT"
    remote_tag v1.2.40-rc.30 "$FEATURE_COMMIT"
    remote_tag v1.3.0-rc.50 "$FEATURE_COMMIT"
    release prerelease
    assert_succeeded
    assert_called "gh release create v1.2.4-rc.11 "
}

test_prerelease_takes_the_next_rc_of_a_given_version() {
    remote_tag v2.0.0-rc.1 "$FEATURE_COMMIT"
    release prerelease 2.0.0
    assert_succeeded
    assert_called "gh release create v2.0.0-rc.2 "
}

test_prerelease_uses_a_full_version_as_given() {
    release prerelease 2.0.0-rc.7
    assert_succeeded
    assert_called "gh release create v2.0.0-rc.7 "
}

test_prerelease_refuses_other_version_forms() {
    local version
    for version in 1.2 1.2.3-beta.1 1.2.3-rc 1.2.3-rc.0 1.2.3-rc.01 v1.2.3-rc.1 "1.2.3-rc.1 x"; do
        release prerelease "$version"
        assert_refused
        assert_output "Invalid pre-release version"
    done
    [[ ! -s "$CASE/stub/calls" ]] || flunk "ran a command for a version it refused"
}

test_prerelease_suffix_never_reaches_prep_or_publish() {
    release publish 1.2.3-rc.1
    assert_refused
    assert_output "Invalid version format"
    echo "develop" > "$CASE/stub/branch"
    release prep 1.2.4-rc.1
    assert_refused
    assert_output "Invalid version format"
    assert_not_called "dotnet build"
    assert_nothing_published
    assert_repo_untouched
}

test_prerelease_of_a_released_version_is_refused() {
    remote_tag v1.2.4 "$FEATURE_COMMIT"
    local version
    for version in "" 1.2.4 1.2.4-rc.1; do
        release prerelease $version
        assert_refused
        assert_output "v1.2.4 is already released"
    done
    assert_not_called "dotnet build"
    assert_nothing_published
}

test_prerelease_unknown_commit_is_refused() {
    release prerelease --commit nope
    assert_refused
    assert_output "Not a commit: nope"
    assert_not_called "dotnet build"
    assert_nothing_published
}

test_args_commit_needs_a_value() {
    release prerelease --commit
    assert_refused
    assert_output "--commit needs"
    release prerelease --commit --dry-run
    assert_refused
    assert_output "--commit needs"
    [[ ! -s "$CASE/stub/calls" ]] || flunk "ran a command"
}

test_args_commit_belongs_to_prerelease() {
    release publish --commit feature
    assert_refused
    assert_output "applies only to prerelease"
    [[ ! -s "$CASE/stub/calls" ]] || flunk "ran a command"
}

test_prerelease_unreadable_origin_tags_stop_it() {
    fail_on "git ls-remote"
    release prerelease
    assert_refused
    assert_output "Could not read the tags on origin"
    assert_not_called "dotnet build"
    assert_nothing_published
}

test_prerelease_failed_build_publishes_nothing() {
    fail_on "dotnet build"
    release prerelease
    assert_refused
    assert_not_called "git tag"
    assert_nothing_published
    assert_no_build_worktree_left
}

test_prerelease_without_a_built_gha_publishes_nothing() {
    # even when the commit carries an old one
    mkdir -p "$CASE/stub/commits/$HEAD_COMMIT/releases"
    echo "stale" > "$CASE/stub/commits/$HEAD_COMMIT/releases/Cordyceps.gha"
    : > "$CASE/stub/no-gha"
    release prerelease
    assert_refused
    assert_output "produced no releases/Cordyceps.gha"
    assert_not_called "git tag"
    assert_nothing_published
    assert_no_build_worktree_left
}

test_prerelease_failed_tag_push_leaves_no_local_tag() {
    fail_on "git push"
    release prerelease
    assert_refused
    assert_called "git tag -d v1.2.4-rc.1"
    [[ ! -e "$CASE/stub/local-tags/v1.2.4-rc.1" ]] || flunk "the local tag survived"
    assert_not_called "gh release create"
    assert_no_build_worktree_left
}

test_prerelease_tag_on_another_commit_is_refused() {
    remote_tag v1.2.4-rc.1 "$FEATURE_COMMIT"
    release prerelease 1.2.4-rc.1
    assert_refused
    assert_output "already points at $FEATURE_COMMIT"
    rm -f "$CASE/stub/remote-tags"
    echo "$FEATURE_COMMIT" > "$CASE/stub/local-tags/v1.2.4-rc.1"
    release prerelease 1.2.4-rc.1
    assert_refused
    assert_output "already points at $FEATURE_COMMIT"
    assert_output "git tag -d v1.2.4-rc.1"
    assert_not_called "dotnet build"
    assert_nothing_published
}

test_prerelease_failed_release_create_is_finished_by_rerunning() {
    fail_on "gh release create"
    release prerelease
    assert_refused
    assert_output "prerelease 1.2.4-rc.1 --commit $HEAD_COMMIT"
    rm -f "$CASE/stub/fail"
    : > "$CASE/stub/calls"
    # origin now has the tag, as an annotated one
    remote_tag v1.2.4-rc.1 "cccccccccccccccccccccccccccccccccccccccc"
    remote_tag "v1.2.4-rc.1^{}" "$HEAD_COMMIT"
    release prerelease 1.2.4-rc.1 --commit "$HEAD_COMMIT"
    assert_succeeded
    assert_not_called "git tag"
    assert_not_called "git push"
    assert_called "gh release create v1.2.4-rc.1 "
}

test_prerelease_rerun_replaces_the_asset_and_stays_a_prerelease() {
    remote_tag v1.2.4-rc.1 "$HEAD_COMMIT"
    : > "$CASE/stub/release-exists"
    release prerelease 1.2.4-rc.1
    assert_succeeded
    assert_not_called "gh release create"
    assert_called "gh release upload v1.2.4-rc.1 "
    assert_called "--clobber"
    assert_called "gh release edit v1.2.4-rc.1 --draft=false --prerelease"
    assert_never_marked_latest
}

test_prerelease_failed_asset_upload_stops() {
    remote_tag v1.2.4-rc.1 "$HEAD_COMMIT"
    : > "$CASE/stub/release-exists"
    fail_on "gh release upload"
    release prerelease 1.2.4-rc.1
    assert_refused
    assert_output "Could not finish the pre-release"
    assert_not_called "gh release edit"
    assert_no_build_worktree_left
}

test_prerelease_dry_run_changes_nothing() {
    release prerelease --dry-run
    assert_succeeded
    assert_output "v1.2.4-rc.1"
    assert_output "$HEAD_COMMIT"
    assert_not_called "dotnet build"
    assert_not_called "git worktree"
    assert_not_called "git tag"
    assert_nothing_published
    assert_repo_untouched
}

# ----------------------------------------------------------------------------
# Runner
# ----------------------------------------------------------------------------
filter="${1:-}"
ran=0
failures=0

for name in $(declare -F | awk '$3 ~ /^test_/ { print $3 }'); do
    case "$name" in *"$filter"*) ;; *) continue ;; esac
    new_fixture "$name"
    FAILED=0
    "$name"
    if [[ -s "$CASE/stub/violations" ]]; then
        flunk "unexpected command(s): $(cat "$CASE/stub/violations")"
    fi
    if grep -q "command not found" "$CASE/out" 2>/dev/null; then
        flunk "a command outside the sandbox was attempted: $(grep "command not found" "$CASE/out")"
    fi
    ran=$((ran + 1))
    if [[ $FAILED -eq 0 ]]; then
        echo "ok   $name"
    else
        failures=$((failures + 1))
        echo "FAIL $name"
        sed 's/^/    | /' "$CASE/out"
    fi
done

echo ""
if [[ $ran -eq 0 ]]; then
    echo "No test matched '$filter'" >&2
    exit 1
fi
echo "$ran run, $failures failed"
[[ $failures -eq 0 ]]
