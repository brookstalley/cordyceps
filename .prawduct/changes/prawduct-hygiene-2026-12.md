---
schema: 1
type: governance
scope: prawduct-hygiene-2026-12
date: 2026-12-22
title: clear three Prawduct advisories (session-file ignores, tripwire hook, testament evidence)
---
**Why:** three Prawduct advisories were open against this repo, each a small edit to a committed file.

**What changed:**
- `.gitignore` covers four more Prawduct session files (`.native-reviews/`, `*.prawduct.tmp`,
  `.session-activity.json`, `.turn-anchor.json`). No existing rule changed and no tracked file is
  ignored.
- `.claude/settings.json` carries the current unloaded-plugin tripwire hook, written by
  `prawduct-hook install-tripwire --apply`. It now also warns when the plugin is installed but
  switched off in settings. Every other key is unchanged.
- `.prawduct/project-state.yaml` declares `test_command: testament run --junit-xml {junit_xml}`, so
  recording evidence uses the testament run instead of a second local `dotnet test`. The first
  record through it passed 1431 tests, the same total as the last local record. It took 192 s on a
  busy pool, against 2 s of test time locally.
  Two limits: recording now needs the `testament` CLI, and when no coordinator answers, the local
  fallback errors in a worktree that was never restored, because `.testament.toml` passes
  `--no-restore`. Run `dotnet restore src/Cordyceps.Tests/Cordyceps.Tests.csproj` first there.

No plugin code changed, so `CHANGELOG.md` is untouched.

## Consumer note
none: repo-internal governance bookkeeping; nothing changes for plugin users
