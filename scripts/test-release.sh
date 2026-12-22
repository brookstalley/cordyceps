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

WORK="$(mktemp -d "${TMPDIR:-/tmp}/release-test.XXXXXX")"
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

make_stub git <<'EOF'
if [[ "$1" == "-C" ]]; then shift 2; fi
. "${0%/*}/stub-common.sh"
case "$1" in
    rev-parse)
        case "$*" in
            "rev-parse --abbrev-ref HEAD") cat "$STUB_DIR/branch" ;;
            "rev-parse v"*) [[ -f "$STUB_DIR/local-tag" ]] && cat "$STUB_DIR/local-tag" || exit 128 ;;
            *) violate ;;
        esac
        ;;
    status) [[ ! -f "$STUB_DIR/dirty" ]] || cat "$STUB_DIR/dirty" ;;
    tag) echo "0000000000000000000000000000000000000001" > "$STUB_DIR/local-tag" ;;
    add|commit) ;;
    push) [[ "$2" == "origin" ]] || violate ;;
    *) violate ;;
esac
EOF

make_stub gh <<'EOF'
. "${0%/*}/stub-common.sh"
case "$1 ${2:-}" in
    "auth status") ;;
    "release view") [[ -f "$STUB_DIR/release-exists" ]] || exit 1 ;;
    "release upload"|"release edit") ;;
    "release create"|"pr create")
        while [[ $# -gt 0 ]]; do
            if [[ "$1" == "--notes-file" || "$1" == "--body-file" ]]; then cp "$2" "$STUB_DIR/notes"; fi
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
    echo "built by: $*" > "$out/Cordyceps.gha"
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

# ----------------------------------------------------------------------------
# Fixture and runners
# ----------------------------------------------------------------------------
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
    sourced git fetch origin
    assert_refused
    assert_file_contains "$CASE/stub/violations" "git fetch origin"
    rm -f "$CASE/stub/violations"   # expected here, and the runner would fail the case on it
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
    assert_order "dotnet build" "git tag -a v1.2.3"
    assert_order "git push origin v1.2.3" "gh release create v1.2.3"
    assert_order "gh release create v1.2.3" "yak push"
    assert_called "releases/Cordyceps.gha#Cordyceps.gha"
    assert_called "--latest"
    assert_file_contains "$CASE/stub/notes" "The change that shipped in 1.2.3"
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

test_publish_failed_tag_push_creates_no_release() {
    fail_on "git push"
    release publish
    assert_refused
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
    assert_order "git commit" "git push origin develop"
    assert_order "git push origin develop" "gh pr create --base main --head develop"
    assert_not_called "yak"
    assert_not_called "gh release"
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
