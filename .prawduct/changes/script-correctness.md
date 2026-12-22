---
schema: 1
type: fix
scope: script-correctness
date: 2026-12-22
title: a plain name gives the component it means, and a script that runs nothing says so
closes: [brookstalley/cordyceps#93, brookstalley/cordyceps#92, brookstalley/cordyceps#109, brookstalley/cordyceps#49, brookstalley/cordyceps#53]
---
**Why:** `Stream Filter` was pinned to a GUID that no install has (#93), `python` created a Script
component with no language, so a plain Python body failed at solve time (#92), and a C# script that
only defines `RunScript` reported success and ran nothing (#53). The two `gh_script` routes each
worked out for themselves which ports a call removes (#109), and `gh_script info` left out two
fields that every other component reports (#49).

### Chunk 01: Stream Filter names the built-in
The pin is `eeafc956-268e-461d-8e73-ee05c6f72c01`, read from the referenced Grasshopper 8.0.23304
package and from Rhino 8.38. The old GUID is in neither. A new test fails for any pin that is not a
current type of the stock catalog; the old test could not, because a dead pin falls through to
the ordinary rule and still resolves.

### Chunk 02: python creates the Python 3 Script component
`python`, `python script`, `ghpython` and `Python 3 Script` are pinned to
`719467e6-7cf5-4848-99b0-c5dd57e5442c`, the GUID that `Python3Component` is constructed with in Rhino
8.38. The unified component is `Maths/Script`. That GUID was confirmed in Rhino 8.38 only. On an install
without it the ordinary name rule decides, so a `Python 3 Script` under another GUID is still found,
and an install with none answers `unknown_type`. Two tests pinned the old mapping and now pin the new
one: `Resolve_Python_IsPinnedToTheUnifiedScriptComponent` became
`Resolve_Python_IsTheDedicatedPython3Component`, which also takes over the one case of
`Resolve_TheDedicatedPythonComponent_IsReachedByCategory`, and the `python` rows of `AliasMeans`
name the dedicated component.

### Chunk 03: one port plan for set and configure
`Core/ScriptPortPlan.cs` decides the route, each side's sync past the built-in output, the ports
removed, and whether anything changes. The removal check, the no-change check, the sync and
`configure`'s reply all read that one value, and `configure` asks for its rebuild in one place. If the
ports are no longer the ones the plan was computed from when the sync runs, the call rolls back
through the edit transaction (`success: false`, `rolledBack: true`) instead of removing ports nobody
was asked about. No other behaviour changes, and the existing
script tests pass unedited.

### Chunk 04: script info reports optional and modifiers
`gh_script info` adds `optional` to each input and `modifiers` to every port, from the helper
`gh_canvas info` uses.

### Chunk 05: warn when RunScript is never called
`Core/RunScriptCheck.cs` recognises one shape: `using` lines, one `RunScript` definition, and nothing
else. `set` and `configure` then return `runScriptWarning`. Rhino 8.38 calls `RunScript` itself only
when the source has a `Script_Instance : GH_ScriptInstance` class, so any `class` is silent, as is
Python, any other top-level code, and any text the reader cannot read for certain.

## Consumer note
Breaking: `gh_canvas(action='add', type='python')`, and `python script`, `ghpython` and
`Python 3 Script`, now create the dedicated Python 3 Script component, which runs a plain Python body
with no `#! python 3` line. They used to create Rhino's unified Script component, which has no
language until its code starts with one; write `type='Maths/Script'` for that one. `Stream Filter`
always means the built-in, even when a plugin ships a type of the same name. `gh_script`
`set`/`configure` return a `runScriptWarning` when C# code only defines `RunScript` and so would run
nothing. `gh_script info` reports `optional` for each input and `modifiers` for every port.
