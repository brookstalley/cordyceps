# Project Preferences

Developer preferences for how code is written in this project. Captured during discovery, updated as preferences evolve. Every session should read this before writing code.

## Language & Runtime

- **Language**: C#
- **Version**: .NET 8.0; targets Rhino 8.21+ / Grasshopper 8 (outputs a `.gha` plugin)
- **Package manager**: NuGet (via `dotnet` / MSBuild)

## Code Style

- **Naming**: PascalCase for types/methods/public members, camelCase for locals/params, `_camelCase` for private fields (standard C# conventions). MCP tool method names are auto-converted to snake_case for the tool name (`GhCanvas` → `gh_canvas`).
- **Formatting**: default C#/.NET conventions (4-space indent); no enforced formatter configured
- **Linting**: none beyond the C# compiler / built-in analyzers
- **Type annotations**: explicit C# types; nullable reference types not enabled project-wide
- **Imports**: `using` directives at top of file

## Testing

- **Framework**: xUnit (`src/Cordyceps.Tests/`, net8.0)
- **Style**: `[Fact]` / `[Theory]` with `[InlineData]` for table-driven cases; descriptive method names
- **Coverage expectations**: host-independent logic (type marshaling, conversions, schema mapping) is unit-tested; document-touching behavior is verified live in Rhino — the Grasshopper host cannot be exercised off the UI thread in a unit test
- **Testing strategies**: table-driven via `[Theory]`/`[InlineData]`; no property-based testing
- **Test location**: separate project `src/Cordyceps.Tests/`
- **Parallelization**: disabled — `src/Cordyceps.Tests/AssemblyInfo.cs` sets
  `[assembly: CollectionBehavior(DisableTestParallelization = true)]`. Several tests assert
  timing/concurrency contracts and contend for the 2-core CI runner's thread pool under
  parallel collections, which flaked `build-test` — the required check for strict `main`
  protection. The suite is sub-second, so serial costs ~nothing. Make any new timing test
  deterministic before re-enabling.

## Architecture Patterns

- **Data modeling**: anonymous objects serialized with Newtonsoft.Json; every tool method returns a JSON string with a `success` field
- **Error handling**: catch at the tool boundary and return `{ success: false, error }` JSON rather than throwing across the MCP boundary; runtime issues surface via `gh_inspect`
- **Async**: synchronous tool methods; all document work is marshaled onto the Rhino UI thread via `GrasshopperContext.ExecuteOnUiThread()`
- **File organization**: layer/area folders — `Core/`, `Tools/`, `Resources/`, `Prompts/`, `Knowledge/`
- **Tool surface — few tools, many actions** (norm; owner, 2026-11-09): a new capability is a new `action` on one of the existing tools, not a new top-level tool. Every tool's schema is sent to the model on every request, so each added tool is a standing cost, while an action costs nothing until it is used. Adding a top-level tool is an owner decision recorded here. Applies to all new work; the existing seven tools already conform.

## Tooling

- **Key libraries**: Newtonsoft.Json (SDK-compatible JSON serialization); Grasshopper 8 SDK / RhinoCommon (host APIs); System.Text.Json used only in type-conversion code and tests
- **Dev commands**:
  - Build (Release required — Debug is blocked): `dotnet build src/Cordyceps/Cordyceps.csproj -c Release`
  - Test: `testament run --json` (the whole suite; `project-state.yaml` `test_command` is `testament run --junit-xml {junit_xml}`, which `prawduct-hook test-evidence record` runs). Without testament, and what CI runs: `dotnet test src/Cordyceps.Tests/Cordyceps.Tests.csproj -c Release`
  - Publish: `yak build` / `yak push` from `dist/` (see CLAUDE.md → Publishing)

## Workflow

- **Branching**: feature-branches (default: feature-branches — create a branch for medium+ work, direct commits to protected branches only for trivial fixes; set to "direct" for solo projects where committing to main is OK)
- **Protected branches**: main (branches that should not receive direct commits unless branching is "direct")
- **PR creation**: wait_for_user (default: wait_for_user — only create PRs when explicitly asked; set to "automatic" to create PRs after Critic review passes)
- **PR merge**: automatic (default: wait_for_user — present the PR for user review before merging; set to "automatic" to merge after CI passes and review is clean). Feature→`develop` PRs merge without a second ask once CI is green and the PR review carries no blocking findings. Scope limit: this does **not** touch the `develop`→`main` release, which stays a manual, owner-run promotion (`scripts/release.sh`), and a blocking finding still stops the merge.
- **Commit attribution**: none (default: none — no `Co-Authored-By`, `Signed-off-by`, or "Generated with …" trailers on commits or PR bodies; set to "co-authored" to add a Claude `Co-Authored-By` trailer)

---

**What belongs here**: How you want code written. Conventions, tools, style preferences, workflow preferences.

**What doesn't belong here**: What to build (product-brief), system design (data-model, architecture), performance targets (nonfunctional-requirements), or deployment (operational-spec).
- **Stats contribution**: always (owner, 2026-10-16: "it's our own system and we need the data" — standing consent for `prawduct-hook contribute` to send anonymous governance stats without asking; `prawduct-hook contribute` previews exactly what is sent)

## Enforcement

Each preference above should be enforced by one of three mechanisms — assign the mechanism when you add the preference so it doesn't quietly become aspirational.

| Mechanism | Where it lives | What it catches | Trade-off |
|---|---|---|---|
| **Linter** | Project's configured linter (ruff, eslint, swiftlint, etc.) | Mechanical style/naming rules | Best tool when configured. If no linter, preferences in this category fall through to Critic. |
| **Test** | `tests/preferences/test_*.py` (or equivalent) | Structural rules with named exceptions (AST checks, config-presence checks) | Bakes the rule into CI; refuses to be silent. Cost: re-validate when the rule's shape changes. |
| **Critic** | `/critic` review (Goal 4: Project Preferences) | Judgment-required rules (semantic naming, "appropriate" anything, what counts as a "boundary") | No false-confidence test. Cost: requires reviewer per chunk; misses violations between reviews. |

The norm index: the owner ratified the norm registry on 2026-12-23 (`.prawduct/owner-rulings.md`).
A row that says "norm lives in" points at the `## Direction` entry that states the norm in full.

| Preference | Mechanism | Enforcement artifact | Audit home | Why |
|---|---|---|---|---|
| Documentation audit on every change — server instructions, `action='help'` metadata, gh:// resources, prompt templates, and CHANGELOG kept in sync (CLAUDE.md) | Critic | `/critic` (Goal 4: Project Preferences) — verifies user-facing docs were updated; the tests `src/Cordyceps.Tests/EmbeddedResourceTests.cs`, `ActionArgumentGuardTests.cs` and `LookupErrorTests.cs` hold the embedded guides, the help and the error codes to the code | janitor; the named tests in `build-test` | Agents know only what the server tells them; an undocumented feature does not exist to them (`project-state.yaml` → `technical_decisions`, 2026-06-20) |
| Host objects only on the Rhino UI thread — norm lives in `architecture.md` § Direction | Critic | `/critic` — judgment-required; verifies UI-thread marshaling at boundaries | janitor | See the Direction entry |
| Reply contract (`success`, failures as results, message only) — norm lives in `api-contract.md` § Direction | Critic | `/critic` — semantic; verifies the response contract | janitor | See the Direction entry |
| Release configuration required for builds (Debug blocked) | Build target | `src/Cordyceps/Cordyceps.csproj` (Debug build fails) | every build | Not recorded |
| C# naming conventions (PascalCase types/methods, `_camelCase` private fields) | Critic | `/critic` — no analyzer configured, so semantic check | janitor | Standard C#/.NET conventions (§ Code Style) |
| New capabilities are actions on the existing tools; a new top-level tool is an owner decision | Critic | `/critic` — judgment-required; a diff that adds a `[McpServerToolType]` class needs a recorded owner decision. Incidentally, `ToolSource.All()` (`src/Cordyceps.Tests/ToolSource.cs`) throws unless `Tools/` holds seven tools, which fails every guard test that reads it | janitor; `build-test` | Every tool's schema is sent on every request; an action costs nothing until used (owner, 2026-11-09) |
| Canvas changes through `_context.Edit` — norm lives in `architecture.md` § Direction | Critic | `/critic` — no test finds a canvas change made outside `Edit` | janitor | See the Direction entry |
| Host-free decision logic, with tests — norm lives in `architecture.md` § Direction | Critic | `/critic` — judgment-required: what counts as decision logic | janitor | See the Direction entry |
| Validate before any change — norm lives in `api-contract.md` § Direction | Test + Critic | `src/Cordyceps.Tests/BooleanArgumentGuardTests.cs`, `ActionArgumentGuardTests.cs`, `UnusedArgumentAdviceTests.cs` (strict booleans, undeclared and unused arguments); `/critic` for validate-before-mutate and per-id results | `build-test`; janitor | See the Direction entry |
| Agents do not call undo or redo — norm lives in `api-contract.md` § Direction | Critic | `/critic` | janitor | See the Direction entry |
| Breaking changes and no deprecation window — norm lives in `api-contract.md` § Direction | Critic | `/critic` — a breaking change needs its `**Breaking:**` CHANGELOG entry | janitor | See the Direction entry |
| Names resolve to one thing or refuse — norm lives in `data-model.md` § Direction | Test + Critic | `src/Cordyceps.Tests/TypeNameRuleTests.cs`, `ObjectResolverTests.cs`, `LookupErrorTests.cs`, `ParamSpecLookupTests.cs` (Grasshopper names); `src/Cordyceps.Tests/RhinoNamesTests.cs` (Rhino layer, material and environment names, every by-name lookup of which goes through `src/Cordyceps/Core/RhinoNames.cs`); `/critic` for a lookup that bypasses it | `build-test`; janitor | See the Direction entry |
| Liveness from cached state; status on every reply — norm lives in `observability-strategy.md` § Direction (in transition, #223) | Critic | `/critic`; `src/Cordyceps.Tests/StatusEnvelopeTests.cs` holds the status block's totality. No test holds that a probe path never marshals to the UI thread | janitor | See the Direction entry |
| Loopback only, browser origin checked, no outbound connections — norm lives in `security-model.md` § Direction | Critic | `/critic` — no test scans the listener binding or outbound network use | janitor | See the Direction entry |
| No caller waits without a bound — norm lives in `nonfunctional-requirements.md` § Direction | Test | `src/Cordyceps.Tests/DocumentLockTests.cs`, `SolvePolicyTests.cs`, `SolveWaitTests.cs` | `build-test` | See the Direction entry |
| In-memory caps — norm lives in `nonfunctional-requirements.md` § Direction | Test + Critic | `src/Cordyceps.Tests/SnapshotStoreTests.cs`, `LogBufferTests.cs`; `/critic` for the request-body cap and any new store | `build-test`; janitor | See the Direction entry |
| macOS gates a release, Windows recorded as unverified — norm lives in `operational-spec.md` § Direction | Critic | `/critic` at the `develop → main` release PR; the release runbook has no platform line yet | janitor | See the Direction entry |
| Releases only through `scripts/release.sh` — norm lives in `operational-spec.md` § Direction | Test | `scripts/test-release.sh` in `build-test` (`.github/workflows/dotnet-ci.yml`); `releases/` in `.gitignore`; branch protection on `main` | `build-test` | See the Direction entry |
| Test parallelization stays off until the timing tests are deterministic | Config | `[assembly: CollectionBehavior(DisableTestParallelization = true)]` in `src/Cordyceps.Tests/AssemblyInfo.cs` | janitor | Timing tests contend for the 2-core CI runner's thread pool and flaked `build-test`, the required check for `main` (§ Testing) |

**Rule for adding a new preference:** assign a mechanism. If the preference can be expressed as "every file/function/config matches pattern X with named exceptions" → write a test. If a linter rule already exists for it → configure the linter. If it requires understanding intent → assign to Critic. Never leave a preference unassigned.

**False-confidence guardrail:** if a generated test would pass on conforming code but couldn't reliably catch a real violation (e.g., greppy heuristics for semantic rules), prefer Critic over a weak test. A green test that doesn't actually check the rule is worse than no test.
