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

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`. Several PRs of one wave appending to those two files at once
collide at merge, so the coordinator applies every track's entries in one records commit after the
wave merges. #109 has no CHANGELOG entry of its own: it changes nothing a caller sees in ordinary use.

### `CHANGELOG.md`, new entries under `[Unreleased]`

**Added**

- **`gh_script` `set` and `configure` warn when C# code runs nothing** - A C# script that only defines `RunScript` compiles, and its ports even sync from the signature, but Rhino never calls the function, so the outputs stay empty with no error anywhere. Both replies now carry a `runScriptWarning` that says so and how to write the body instead. The code is still stored and `success` stays true. Only one shape is recognised, `using` lines and one `RunScript` definition with nothing else; anything less clear-cut is silent, so an absent warning is not proof that the code runs ([#53](https://github.com/brookstalley/cordyceps/issues/53)).
- **`gh_script(action='info')` reports `optional` and `modifiers`** - Each input gains `optional`, and every port gains `modifiers` (`mapping`, `simplify`, `reverse`), the same object `gh_canvas(action='info')` reports ([#49](https://github.com/brookstalley/cordyceps/issues/49)).

**Changed**

- **Breaking: `python` creates the Python 3 Script component** - `gh_canvas(action='add')` with `type='python'`, `'python script'`, `'ghpython'` or `'Python 3 Script'` created Rhino's unified `Script` component, which has no language until its code starts with `#! python 3`, so a plain Python body failed when it solved. These names now create the dedicated Python 3 Script component, which runs a plain body. Write `type='Maths/Script'` for the unified one ([#92](https://github.com/brookstalley/cordyceps/issues/92)).

**Fixed**

- **`Stream Filter` always means the built-in** - The name was pinned to a GUID that no install has, so the pin did nothing, and a plugin type of the same name made `Stream Filter` and `filter` ambiguous. It is now pinned to the GUID Grasshopper really uses ([#93](https://github.com/brookstalley/cordyceps/issues/93)).

### `CHANGELOG.md`, amendment to an existing `[Unreleased]` entry

In "**Breaking: component types and ports are resolved strictly — a near miss is an error, never a
guess**", this text is now wrong:

> a pinned GUID (`Panel`, `Number Slider`, `C# Script`, `Stream Filter`, and `Python 3 Script`, which, as before, creates Rhino's unified `Script` component rather than the dedicated Python 3 Script one; write `Maths/Python 3 Script` for that)

Replacement:

> a pinned GUID (`Panel`, `Number Slider`, `C# Script`, `Stream Filter` and `Python 3 Script`)

### `.prawduct/operator-verification.md`, amendments to VRF-018 (strict-inputs Chunk 03)

A person following the entry as it stands would record false failures.

1. **Verify item 5**, whole item. Now wrong: "`Python 3 Script`, which creates the unified **Script**
   component (c9b2d725-…, named "Script"), not the dedicated Python 3 Script (719467e6-… in this
   install) — unchanged from before this branch; `Maths/Python 3 Script` creates the dedicated one",
   and "`Stream Filter`'s pinned GUID (fb97f83d-…) is not installed in this install, so it resolves by
   the ordinary rule to eeafc956-… (Sets/Tree)". Replacement for the item:

   > 5. The pinned names create the pinned GUIDs: `Panel` (59e0b89a-…), `Number Slider` (57da07bd-…),
   >    `C# Script` (b6ba1144-…), `Python 3 Script` (719467e6-…, the dedicated component) and
   >    `Stream Filter` (eeafc956-…, Sets/Tree). `Maths/Script` creates the unified **Script** component
   >    (c9b2d725-…). A pin whose GUID is not installed falls back to the ordinary rule silently, and a
   >    pin whose GUID is installed as a differently named type creates that type silently, so check the
   >    created object's type and GUID, not only that something was created.

2. **Verify item 11.** Now wrong: "`python`, `python script`, `ghpython` → unified Script (see item 5)".
   Replacement: "`python`, `python script`, `ghpython` → Python 3 Script (see item 5)".

### `.prawduct/operator-verification.md`, new entry

## VRF-NNN — script-correctness Chunks 01–05 — names give the component they mean; a script that runs nothing says so

**Status:** pending
**Added:** 2026-12-22 (script-correctness)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on macOS and, for steps 1–2, on
Windows too (the GUIDs were read from the macOS 8.38 install and the NuGet package; no Windows install was read).

**Why this needs a human:** the name rule, the port plan and the `RunScript` check are unit-tested
host-free. That the pinned GUIDs create working components, that Rhino runs a plain body in the
dedicated Python component, and that it never calls a class-less `RunScript` were read from Rhino's
assemblies, not run. The execution of the port plan is host glue no test reaches.

**Verify:**

1. **Stream Filter:** `gh_canvas(action='add', type='filter')`; `gh_canvas(action='info')` on it gives
   component GUID `eeafc956-268e-461d-8e73-ee05c6f72c01`.
2. **Python:** `add` with `type='python'`, `'ghpython'` and `'Python 3 Script'`: each creates component GUID
   `719467e6-7cf5-4848-99b0-c5dd57e5442c`, with outputs `out`, `a`. `add` with `type='Maths/Script'` creates
   `c9b2d725-6f87-4b07-af90-bd9aefef68eb`.
3. **A plain Python body runs:** on the component from `type='python'`, `gh_script(action='set', code='a = 1 + 2')`
   with no `#!` line. No `languageWarning`, `rebuilt: true`; after `gh_document(action='recompute')`
   output `a` is 3. Then `configure` with `inputs='[{"name":"n","type":"int"}]'`,
   `outputs='[{"name":"r"}]'`, `code='r = n'`: `out` is still output 0 and `r` is output 1.
4. **The trap warns (C#):** on a fresh `type='c#'` component, `set` with
   `code='private void RunScript(object x, object y, ref object a) { a = 1; }'`. The reply has
   `success: true` and `runScriptWarning`; after a recompute `a` is empty and the component shows no
   message. If `a` is 1, the check's premise is wrong for this Rhino version: record the version.
5. **Correct scripts do not warn (C#):** no `runScriptWarning` for the source of a fresh C# Script (`get`,
   then `set` it back), for the component menu's Script Instance conversion of it (`get`, then `set` it
   back), or for `code='a = 1;'`. Each runs after a recompute.
6. **Both routes keep the built-in output and the wires:** wire a slider into `x` of a C# Script and its
   `a` into a panel. `set` a top-level script, then `configure` with `inputs='[{"name":"x"},{"name":"z"}]'`:
   the slider wire stays, `y` is replaced by `z`, `out` is still output 0. `set` a `Script_Instance`
   class whose `RunScript(object x, ref object b)` drops `z` and renames `a`: the slider wire stays,
   `out` is still output 0, and `lostConnections` names the panel wire. Cmd+Z restores each call whole.
   No call answers "ports changed while the call was running".
7. **Removal still refused by default nickname:** with one C# Script on the canvas, repeat a port-dropping
   `set` and a port-dropping `configure` with `id='C#'`: both are refused and nothing changes.
8. **info:** graft input `x` with `gh_canvas(action='modifier')`; `gh_script(action='info')` reports
   `modifiers.mapping: "graft"` and `optional` on `x`, and still `access`.
