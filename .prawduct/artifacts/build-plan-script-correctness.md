---
artifact: build-plan
version: 2
scope: script-correctness
branch: feature/script-correctness
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because three of the five issues edit `GhScriptTool.cs` and two edit `TypeNameRule.cs`; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — a plain name gives the component it means, and a script never looks healthy while running nothing

Branch: `feature/script-correctness` (off `develop` at 997d36b). One PR.
Critic mode: one `cumulative` review at the end (the last chunk is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #93, #92, #109, #49 and #53 and the owner's 2026-12-22 ruling
  (`.prawduct/owner-rulings.md`: the backlog sweep runs on best judgment). Each issue states its own
  success. Every answer below marked *Inferred* was inferred by the coordinator under the owner's
  2026-12-22 ruling; none is the owner's own words.
- **Product:** an agent that asks for a component by a plain name gets the component that name
  means, and a script component that will run nothing says so in the reply that wrote it. Today
  `Stream Filter` is pinned to a GUID no install has, `python` creates a Script component with no
  language, and a C# script that only defines `RunScript` reports success.
- **Architecture:** what a `gh_script` call will do to a component's ports is decided once, in a
  host-free `Core/` value. The removal check, the no-change check, the sync and the reply all read
  that value, so they cannot disagree.
- **Facts this plan rests on** (read 2026-12-22 from the assemblies' metadata and IL: the
  referenced NuGet Grasshopper 8.0.23304.9001, and the installed macOS Rhino 8.38.26343.13002):
  1. `GH_StreamFilterComponent` returns `eeafc956-268e-461d-8e73-ee05c6f72c01` in both. Its obsolete
     twin is `3e5582a1-901a-4f7c-b58d-f5d7e3166124` in both. The pinned `fb97f83d-…` occurs in no
     assembly of either.
  2. `RhinoCodePluginGH.Components.Python3Component` is named `Python 3 Script` (Maths/Script) and is
     constructed with `GH_ArchiveIO.GH1ScriptComponentPython3`, which is
     `719467e6-7cf5-4848-99b0-c5dd57e5442c`. The same class holds `c9b2d725-…` for the unified
     Script component and `b6ba1144-…` for C# Script. The NuGet package does not ship the script
     components, so this one is confirmed against the installed Rhino only.
  3. `Python3Component` shares its base with `CSharpComponent`: the built-in `out` is output 0, and
     its language is fixed, so a plain body needs no directive.
  4. Rhino runs a C# `RunScript` for the caller only when the source contains the text
     `public class Script_Instance : GH_ScriptInstance` (`GH_CSScriptTransformer.InstanceFinder`).
     Without that class the source runs as top-level statements, and a `RunScript` in it is an
     ordinary function nobody calls, whatever its modifiers.
  5. `SetSource` replaces the script and its parameter converters. It adds and removes no port.
- **Decisions:**
  1. **`Stream Filter` is repinned to `eeafc956-…`** (#93). *Inferred:* one GUID per name is enough,
     because the oldest SDK the project builds against and the current Rhino agree. A running
     Windows install is unchecked; a pin that is not installed is skipped, so the name still
     resolves there by the ordinary rule.
  2. **`Python 3 Script` is pinned to the dedicated component** (#92), not to the unified Script with
     an injected directive. *Inferred,* because the name then matches what the caller gets, a plain
     body works as documented, and it avoids the unified component's language handling, which
     `docs/upstream-rhino-scriptcomponent-languagespec.md` records as unreliable. The unified
     component stays reachable as `Maths/Script`. This is a breaking change to what `python` creates.
  3. **One port plan for both `gh_script` routes** (#109). No user-visible change. The plan is
     computed before the edit opens and executed as it stands. If the component's ports are not the
     ones it was computed from by then, the call rolls back: removing a port the caller was never
     asked about is the regression this exists to prevent.
  4. **`gh_script info` gains `optional` (inputs) and `modifiers` (both sides)** (#49), from the
     helper `gh_canvas info` uses. *Inferred:* the local lists stay, because the shared list builder
     has no `access`, which script callers need.
  5. **A never-called `RunScript` is a warning field, never an error** (#53), `runScriptWarning`, on
     `set` and `configure` replies whose call passed code. *Inferred:* C# only, because Python
     already shows as `sourceDiverged`. The rule is narrow by choice: a false warning on a correct
     script costs more than a missed one, so anything not confidently parsed is silent.
- **Not in scope:** reading a compile outcome (#52), and any change to `zoomable`, which another
  track owns.
- **Verification:** host-free tests for every decision. What only a running Rhino can show is in
  the live check under "Held for the wave records commit".
- **Level:** High. The facts were read first-hand and the riskiest rule fails silent.

## Status

- [ ] Chunk 01: Stream Filter names the built-in
- [ ] Chunk 02: python creates the Python 3 Script component
- [ ] Chunk 03: one port plan for set and configure
- [ ] Chunk 04: script info reports optional and modifiers
- [ ] Chunk 05: warn when RunScript is never called

### Chunk 01: Stream Filter names the built-in

Closes #93.

- `src/Cordyceps/Core/Naming/TypeNameRule.cs`: the pin.
- `src/Cordyceps.Tests/TypeNameRuleTests.cs`: every pin's GUID is in the stock catalog and is a
  current type, so a pin that protects nothing fails; a plugin twin of `Stream Filter` does not make
  the name ambiguous.

Done when: the new tests fail against the old pin and pass with the new one.

### Chunk 02: python creates the Python 3 Script component

Closes #92. Breaking.

- `src/Cordyceps/Core/Naming/TypeNameRule.cs`: the pin and the doc comment on `Pinned`.
- `src/Cordyceps.Tests/TypeNameRuleTests.cs`: `python`, its aliases and `Python 3 Script` resolve to the
  dedicated component; the unified one is reached by its own name, Script, in the Maths category.
  Where the pinned GUID is not installed, the ordinary name rule decides: a `Python 3 Script` under
  another GUID is used, and with none the name is `unknown_type`, never the unified one.
- Docs: the Python tip in `src/Cordyceps/Tools/Unified/GhCanvasTool.cs`, the Python sentence in
  `src/Cordyceps/McpServer.cs`, `src/Cordyceps/Knowledge/Prompts/SetupScriptComponent.md`,
  `src/Cordyceps/Knowledge/ComponentPatternsGuide.md`.

Done when: no agent-facing surface says `python` creates the unified component.

### Chunk 03: one port plan for set and configure

Closes #109.

- New `src/Cordyceps/Core/ScriptPortPlan.cs`: the route (source, parameters, refused, none), each
  side's sync past the built-in output, the ports removed, and whether the call changes nothing.
- New `src/Cordyceps.Tests/ScriptPortPlanTests.cs`: the route choice, the output-0 rule on both
  routes, and that the removal is exactly what the sides remove.
- `src/Cordyceps/Tools/Unified/GhScriptTool.cs`: one adapter builds the plan; the checks read it, one
  method executes it, and `configure`'s reply is derived from it with one rebuild call.

Done when: the existing script tests pass with their assertions unchanged, and no rule about output 0
remains in the tool.

### Chunk 04: script info reports optional and modifiers

Closes #49.

- `src/Cordyceps/Tools/Unified/GhScriptTool.cs` `ActionInfo`, and its help entry.

Done when: a script's parameters carry every field `gh_canvas info` reports, and still `access`.

### Chunk 05: warn when RunScript is never called

Closes #53.

**Type:** cumulative-final

- New `src/Cordyceps/Core/RunScriptCheck.cs` and new `src/Cordyceps.Tests/RunScriptCheckTests.cs`. Must
  not warn: Rhino's default C# template, its Script Instance templates, a script that calls
  its `RunScript`, any other top-level code, Python, and text the scanner cannot read.
- `src/Cordyceps/Tools/Unified/GhScriptTool.cs`: `runScriptWarning` on `set` and `configure`.
- Docs: `gh_script` help, the script rows of `src/Cordyceps/Knowledge/CommonErrorsGuide.md`,
  `src/Cordyceps/Knowledge/Prompts/SetupScriptComponent.md`.

Done when: the trap warns in both forms agents write it, every must-not-warn case is silent, and the
cumulative review passes.

## Held for the wave records commit

Applied on 2026-12-22 in the records commit `records-sweep-1`: the bullets are in `CHANGELOG.md` under `[Unreleased]`,
and the live check is VRF-029 in `.prawduct/operator-verification.md`. Do not apply it again.
