# Learnings — core

**Apply a rule below where it bears on the decision in front of you, and cite it where it changed what you did.**

Each rule is one line of at most 250 characters. This file is capped, so a new rule is paid for by merging or retiring one.


## Rules
- Freeze the tree once the Critic is dispatched: the review certifies that commit. Keep scrubbing, but hold what you find and land it in the one disposition commit that answers the findings.
- When a failed parse switches strategy instead of erroring, ask what else the parser rejects (`int.TryParse` fails on overflow too). Decide from the spec's shape (`ParamSpecLookup.IsAsciiInteger`) and pin invariant culture.
- Build-plan `## Status` boxes are hand-ticked (`regen-views` is inert): tick each after its chunk's review passes; on a `cumulative-final` plan hold the last until that review passes. A box is only as true as whoever last touched it.
- `.prawduct/.test-evidence.json` is written only by `prawduct-hook test-evidence record`; never hand-edit it. `--from-junit` is refused here because `test_command:` is declared. Every C# file under `changes_unjudged` is expected.
- When a defect lives in a shared helper, trace by the behaviour, not only the helper's callers: grep for the symptom, since a path may reimplement it (`gh://component/{name}` built its own proxy and had the same defect).
- Build-plan chunks are `### Chunk NN: title` in the heading and the `## Status` line (colon after the number); backticked paths are repo-root-relative, with no backticked slash non-paths, or `verify-chunk-refs` cannot match them.
- Validate every input and pick every destination before the first document change. A parse failure is an error, never an empty collection. A per-id loop returns per-id results and `success=false` when any id failed.
- Grep before you offer the owner a choice or plan a new action: each option is a claim about the codebase. Confirm the name is free and list every surface that must name it (`GetServerInstructions()`, `ActionInfo`, the pipe-list, README).
- For an inferred signal, list every code path that can move its inputs, not only the read path: tool calls on the UI thread starved the liveness heartbeat. Measure at the choke point (`GrasshopperContext` marshaling), not by request count.
- Tell a worktree subagent why a constraint exists, so it can depart from it correctly. Commit the build plan before dispatching (agents read HEAD) and keep shared files (`CHANGELOG.md`, `McpServer.cs`) with the coordinator.
- `Knowledge/*.md` and `GetServerInstructions()` are judgeable: agents act on them. Where one restates what the code does, hold the sentence to the code with a test, as the `unused_argument` advice is.
- When reading Grasshopper's behaviour from decompiled source, decompile the SDK the csproj references (NuGet 8.0.23304) as well as the installed runtime: the pin is what compiles, the runtime is what runs.
