---
schema: 1
type: fix
scope: wire-ports
date: 2026-12-22
title: gh_wire makes only wires that can work, and checks every port spec
closes: [brookstalley/cordyceps#83, brookstalley/cordyceps#81, brookstalley/cordyceps#115]
---
**Why:** `gh_wire(action='connect')` reported success for wires that can never carry data: into a
slider or toggle, which has no input, and round a loop, which never solves (#115). It also ignored
the port spec on a free-floating parameter, so `targetParam='NoSuchPort'` succeeded there (#81). The
code that reads a port spec against a live object existed in two copies (#83). An agent told
`success` keeps building and finds out many calls later.

### Chunk 01: one host wrapper for port specs
`ToolHelpers.ResolveParamOnObject` replaces `GhWireTool.GetParameter` and
`GhCanvasTool.ResolveModifierParam`. No behaviour change. `gh_inspect tree` has a similar resolution
in `GhInspectTool.Tree.cs`. That file belonged to another track in the same wave, so it was left, and
it still ignores the spec on a free-floating parameter.

### Chunk 02: check the spec on free-floating params
**Breaking.** `ParamSpecLookup.ResolveFloating` accepts no spec, `0`, or the param's own name or
nickname, and refuses the rest with those choices. It covers `gh_wire` `connect`, `disconnect` and
`validate`, and `gh_canvas modifier`. This reverses a sentence of the server instructions, which said
the object "IS the target and the spec is ignored".

### Chunk 03: refuse wires that cannot work
**Breaking.** `connect` refuses a target with no input grip, a source with no output grip, and a wire
that would close a loop. The loop check is host-free (`Core/Canvas/WireRules.cs`, `WireRulesTests`):
it walks upstream over whole objects and counts the wires accepted earlier in the same bulk call.
`connect` and `validate` judge a wire through one method, so `validate` gives the same refusals, now
including `availableOutputs`/`availableInputs`. Everything is refused before the edit opens.
`disconnect` and `clear` do not run these checks, so a wire made by an older version can be removed.

**Found while building:** #115 says the canvas would never let a user draw these wires. The
decompiled SDK shows that is true of a missing grip and of an object wired to itself, but not of a
loop through several objects: the canvas draws that one and the solve fails. The refusal stands
because the loop never solves, and the texts do not claim the canvas refuses it.

**Decisions** (inferred by the coordinator under the owner's 2026-12-22 ruling, except the last two,
which the build delegate inferred on the same footing; the reasons are in the plan's Goals): refuse a
spec that does not match on a free-floating param; detect "no input" by `Attributes.HasInputGrip`;
treat a param wired to itself as a loop; have `validate` give `connect`'s refusals; refuse a source
with no output grip; in a bulk call, wire the entries before the one that would close the loop.

**Accepted:** a third-party feedback component meant to sit in a wired loop will have that wire
refused, and a person must draw it. Nothing in the SDK marks a loop as intended.

**Verification:** the rules are unit-tested and the Release build has no warnings. The host half needs
a running Rhino and is queued for operator verification.

## Consumer note
Breaking: `gh_wire(action='connect')` now refuses three kinds of wire it used to report as made: into
an object that takes no input (slider, toggle, value list, button; panels still work), out of an
object that gives no output (Quick Graph, Pie Chart), and any wire that would make an object depend
on itself, including a parameter wired to itself. The error names the loop. `validate` gives the same
refusals as `connect`. Breaking: on a free-floating parameter, `sourceParam`, `targetParam` and
`gh_canvas modifier`'s `param` are now checked: omit them, or pass `0` or the parameter's own name or
nickname. Any other value is an error; it used to be ignored.
