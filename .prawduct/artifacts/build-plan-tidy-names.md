---
artifact: build-plan
version: 2
scope: tidy-names
branch: chore/tidy-names
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/boundary-patterns.md]
partition: serial — every chunk renames or rewrites text that the next one reads (the forwarders' call sites move in chunk 01 and then move folder in 02; the records in 04 describe the tree after 01-03), so no two chunks could be built apart without one rebasing the other's diff
---

# Build Plan — the tidy track: one name per helper, folders that say what they hold, and the sweep's last records

Branch: `chore/tidy-names` (off `develop` at 8a2dd73). One PR. The last branch of the 2026-12-22
backlog sweep. Critic mode: one `cumulative` review at the end (Chunk 04 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #42, #43, #44 (part a), #139 and the coordinator's brief, under
  the owner's ruling of 2026-12-22 (`.prawduct/owner-rulings.md`): the owner is away and asked for best
  judgment. Every inference below is the coordinator's or this track's, not the owner's.
- **Product:** nothing a user or an agent can observe changes because of the renames. Two public names
  for one behaviour (`ToolHelpers.ErrorResponse` beside `ResponseHelpers.ErrorResponse`) mean a fix to one
  is silently not a fix to the other; a folder named `Unified` that is the only folder under `Tools/`, and
  `Knowledge/Prompts` beside the `Prompts/` code folder, send a reader to the wrong place. The agent-facing
  sentences this track corrects are read by every agent in every session and followed literally, so they
  are the part that changes behaviour, for the better. The records are read by the owner before a major
  release with many breaking changes.
- **What must hold:** the prompt templates are embedded resources loaded by name, and guard tests read
  tool source by path. A rename that half-lands must fail a test or the build, never return a
  "Template not found" text at run time. The suite and the plugin build are the proof; a live Rhino is
  asked for in the VRF entry only for loading the plugin and reading its prompts and resources.
- **Constraints:** `CLAUDE.md` is not otherwise rewritten, and gains no sentence about `sweep` in its Edit
  rule (waiting for the owner). Build plans of merged work are history: their paths are left as they were,
  unless a governance check fails on them. Commits carry no attribution (`project-preferences.md`).
- **Inferences** (the coordinator's, under the owner's ruling of 2026-12-22):
  1. *The namespace follows the folder*: `Cordyceps.Tools.Unified` becomes `Cordyceps.Tools`. Tools are
     found by attribute and named from their method, so no name an agent sees depends on it.
  2. *`Knowledge/Prompts` becomes `Knowledge/PromptTemplates`.*
  3. *#44 parts (b) and (c) are done* (PR #127, `Core/BulkOutcome.cs`, `FindOrCreateLayer` delegating to
     `ResolveLayerIndex`); to be confirmed by reading and said on the issue, so #44 closes with this PR.
- **Inferences** (this track's):
  4. *A forwarder is a `ToolHelpers` member whose whole body calls the same-named member of
     `ParseHelpers` or `ResponseHelpers`*: `TryParseGuid`, `SuccessResponse`, both `ErrorResponse`s,
     `SimpleSuccess`, `TryDeserializeList`, `TryDeserializeArray`, `TryParseGuidArray`,
     `ColorToHex(Color)`, `TryParseColor` and `TryParseBool`. `ColorToHex(Color4f)` and `TryParsePoint3d`
     convert to Rhino types and stay. Removing `ColorToHex(Color)` is checked by first marking every
     forwarder `[Obsolete(error: true)]` and building, because a `Color` call left behind could otherwise
     bind to the `Color4f` overload by conversion and round differently.
  5. *The boolean guard's source patterns follow the call sites* (`ParseHelpers.TryParseBool`,
     `ResponseHelpers.ErrorResponse`). The guard keeps every assertion; only the names it looks for change.
  6. *`LookupError.HelpNote` gains the document codes and `unused_argument`, not `unresolved_ids`.*
     `unresolved_ids` answers only a list that must resolve whole, and the three tools that take one
     (`gh_canvas`, `gh_inspect`, `gh_document`) already say so after the note; `gh_wire` and `gh_script`
     never answer it.
  7. *An object whose default-nickname check threw is refused for removal with its own wording* under the
     same code `default_nickname`, because a new code would be a contract change this track does not need.
- **Decided mid-build:**
  - #44 (b) and (c) confirmed by reading: the nine bulk actions reply through `Core/BulkOutcome.cs`, and
    `FindOrCreateLayer` in `src/Cordyceps/Tools/RhinoSceneTool.PlaceImage.cs` looks up through
    `ResolveLayerIndex` (inference 3 holds).
  - A csproj entry that still names a moved file fails the build (CS1566, seen after the `git mv`), so the
    new test is for the half the build cannot see: a registry naming a file the csproj no longer embeds.
  - The `gh://docs/common-errors` description listed "connection failed", an error that does not exist
    (working-method removed it from the guides); it now describes what the guide holds.
  - The tool classes' summaries lose "Unified" with the folder.
  - README's .NET sentence now cites McNeel's "Moving to .NET Core" guide, which says Rhino 8.20 installs and
    defaults to .NET 8 (8.12 could opt in). It no longer says 8.21 "requires .NET 8"; 8.21 stays the supported
    minimum, as README already said, since nothing here can test an older Rhino.
  - From the cumulative review (rev-20261223T060640Z-e2670ea5) and its paired native review: the refusal of an
    object whose default check threw no longer advises a rename (the check throws from the type's name or id,
    so the renamed object is refused again); `UnusedArgumentAdviceTests` holds the three `unused_argument`
    advice texts to the forms `ActionArguments` writes (R-2), and the best-practices and server texts name
    the "without" form whole; `EveryPromptTemplate_IsRead` is retired as implied (R-1); `Mismatches` matches
    names as the registries do and its ambiguity case reaches that branch (O-1); NodeRead asks the default
    only on the kept path (O-4).
- **Not in scope:** moving each tool's `ToolInfo` into `Core/` (per-action-arguments' deferred item 11);
  any behaviour change beyond the sentences named in Chunk 03.
- **Level:** high for the renames (the compiler and the guards see them); medium for the records, because
  each bullet is a claim about code that only a live Rhino exercises.

## Verification strategy

The build of the plugin proves the tool classes compile; the suite proves the guards still find what
they read. The forwarders' removal is shown by `grep` returning nothing. A new test reads the csproj
and the two registries and fails when a name they load has no embedded file. Each CHANGELOG bullet is
checked against the code after the renames. What only a live Rhino can show is the VRF entry for this
track: the plugin loads, lists its prompts and resources, and returns their text.

## Status

- [ ] Chunk 01: one name for each parse and reply helper
- [ ] Chunk 02: folders that say what they hold
- [ ] Chunk 03: sentences agents read, and small tidies
- [ ] Chunk 04: the sweep's last records

### Chunk 01: one name for each parse and reply helper

Type: trivial
**Trivial because:** every call site of a forwarder is renamed to the member it forwarded to, whose body
it was; the forwarders are then deleted, and the compiler refuses any call left behind.

#44 part (a). Every call of the forwarders of inference 4 in `src/Cordyceps/` moves to `Core/ParseHelpers`
or `Core/ResponseHelpers`, and the forwarders are deleted from `src/Cordyceps/Core/ToolHelpers.cs`.
`src/Cordyceps.Tests/BooleanArgumentGuardTests.cs` looks for the new names (inference 5). The comments
that say `ToolHelpers` keeps forwarders (`src/Cordyceps.Tests/ParseHelpersTests.cs`,
`src/Cordyceps.Tests/ResponseHelpersTests.cs`), `docs/architecture.md` and the example in `CLAUDE.md`
follow.

**Done when:** the plugin builds with the forwarders marked obsolete-as-error and then deleted; `grep` for
the forwarders' names after `ToolHelpers.` in `src/` returns nothing; the boolean guard passes and still
fails on a planted read without a refusal.

### Chunk 02: folders that say what they hold

Type: cleanup

#42 and #43, each `git mv` in a commit of its own, then the content that names the paths.

- The tool classes in the Tools/Unified folder move to `src/Cordyceps/Tools/`; their namespace becomes
  `Cordyceps.Tools`. Following: `src/Cordyceps.Tests/ToolSource.cs`,
  `src/Cordyceps.Tests/DocumentGateGuardTests.cs`, `docs/architecture.md`, `scripts/smoke/fake_server.py`,
  `.prawduct/artifacts/project-preferences.md`, `.prawduct/artifacts/boundary-patterns.md`,
  `.prawduct/artifacts/architecture.md`.
- The Knowledge/Prompts folder moves to new `src/Cordyceps/Knowledge/PromptTemplates/`. Following:
  `src/Cordyceps/Cordyceps.csproj`, `src/Cordyceps/Prompts/PromptRegistry.cs`,
  `src/Cordyceps.Tests/PromptArgumentsTests.cs`, and any doc that names the folder.
- new `src/Cordyceps.Tests/EmbeddedResourceTests.cs`: every name `PromptRegistry` and `ResourceRegistry`
  load is an `EmbeddedResource` of the csproj whose file exists, and every embedded markdown file is
  loaded by one of them.
- `RepoRoot()`, copied into four test files, is `ToolSource.RepoRoot()` in all of them.

**Done when:** the plugin builds; the suite passes; the new test fails when a registry names a template
the csproj does not embed, and when the csproj embeds one no registry loads.

### Chunk 03: sentences agents read, and small tidies

- `src/Cordyceps/McpServer.cs` (server instructions) and `src/Cordyceps/Knowledge/CommonErrorsGuide.md`
  give the `unused_argument` advice per form of the refusal, as `src/Cordyceps/Knowledge/BestPracticesGuide.md`
  does and as `src/Cordyceps/Core/ActionArguments.cs` words them: no form is answered by "send it again
  without it".
- `src/Cordyceps/Core/Canvas/LookupError.cs` `HelpNote` (inference 6), with a test.
- `src/Cordyceps/Tools/GhDocumentTool.cs`: the sweep help names the refusal of a second sweep while one is
  running or has not put its control back.
- `src/Cordyceps/Tools/GhCanvasTool.cs`: the `add` tip lists `Python 3 Script` among the names that always
  mean the built-in type.
- `src/Cordyceps/Core/Canvas/ObjectResolver.cs`: the `default_nickname` refusal of an object whose default
  check threw does not say "which every new X gets" (inference 7), with
  `src/Cordyceps/Core/Canvas/CanvasSnapshot.cs` and `src/Cordyceps/Core/Canvas/NodeRead.cs` carrying
  that it threw, and tests.
- `src/Cordyceps/Core/NoChange.cs`: the header says what `set`, `config` and `modifier` do.
- #139: `CLAUDE.md` and `README.md` state the supported minimum (Rhino 8.21) and the compile pin
  (Grasshopper 8.0.23304 from NuGet) apart; README's .NET sentence claims only what McNeel's
  "Moving to .NET Core" guide says.
- The analyzer warnings in `src/Cordyceps.Tests/SnapshotStoreTests.cs` and
  `src/Cordyceps.Tests/ToolArgumentBinderTests.cs`.

**Done when:** the plugin builds; the tests of the changed `Core/` files pass; the test project builds
without the two warnings.

### Chunk 04: the sweep's last records

Type: cumulative-final

The records of tracks P (`.prawduct/artifacts/build-plan-per-action-arguments.md`, PR #198),
Q (`.prawduct/artifacts/build-plan-working-method.md`, PR #199) and this one, as records commit 2
(PR #197) applied its tracks': CHANGELOG bullets under `## [Unreleased]`, each checked against the code
after Chunks 01-03; VRF entries from VRF-046 in `.prawduct/operator-verification.md`, each listed in
`scripts/smoke/vrf_map.py`; each plan's held section replaced by a note that it was applied; the
`## Status` boxes of P's and Q's plans and of records commit 1's plans ticked; new
`.prawduct/changes/tidy-names.md`.

**Done when:** `python3 scripts/smoke/run.py --self-test` passes; every bullet has been read against the
code; the held sections say they were applied.

## Held for the wave records commit

Applied in Chunk 04 of this plan, which is the records commit.
