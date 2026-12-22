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

**Decisions** (inferred by the coordinator under the owner's 2026-12-22 ruling; the reasons are in the
plan's Goals):
- Refuse a spec that does not match on a free-floating param. Detect "no input" by
  `Attributes.HasInputGrip`, and refuse a source with no output grip by the same test. Treat a param
  wired to itself as a loop. Have `validate` give `connect`'s refusals.
- #115 says the canvas would never let a user draw these wires. That is true of a missing grip and of
  an object wired to itself, but not of a loop through several objects: Grasshopper lets a person draw
  that one, and it never solves. It is still refused, because for an agent a loop is a mistake that
  looks like success. The refusal says the loop will not solve, not that the canvas forbids it.
- In a bulk call whose entries would close a loop together, the earlier entry is wired and the later one
  refused, following bulk `connect`'s per-entry contract. The reply has `success=false` and one result
  per entry, in the order sent.
- A wire into a cluster's input hook is refused, because the hook has no input grip. The cluster
  component's own input ports still take wires.

**Known cost, accepted for now:** a third-party feedback component that works through a real wired loop
(HoopSnake is the reported example, not verified) cannot have that wire made through `connect`. There
is no override in this change; an issue for an opt-in will be filed.

**Verification:** the rules are unit-tested and the Release build has no warnings. The host half needs
a running Rhino; its live check is held in the plan ("Held for the wave records commit") with the
`CHANGELOG.md` entries, for the coordinator's records commit after the wave merges.

## Consumer note
Breaking: `gh_wire(action='connect')` now refuses three kinds of wire it used to report as made: into
an object that takes no input (slider, toggle, value list, button; panels still work), out of an
object that gives no output (Quick Graph, Pie Chart), and any wire that would make an object depend
on itself, including a parameter wired to itself. The error names the loop. This is deliberate and has
no override: a third-party feedback component that needs a real wired loop (HoopSnake is the reported
example, not verified) cannot have that wire made through `connect`, but a person can draw that one
wire by hand on the canvas. `validate` gives the same refusals as `connect`. Breaking: on a free-floating parameter, `sourceParam`, `targetParam` and
`gh_canvas modifier`'s `param` are now checked: omit them, or pass `0` or the parameter's own name or
nickname. Any other value is an error; it used to be ignored.
