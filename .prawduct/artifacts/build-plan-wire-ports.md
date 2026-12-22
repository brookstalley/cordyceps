---
artifact: build-plan
version: 2
scope: wire-ports
branch: fix/wire-ports
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/data-model.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because all three edit GhWireTool.cs and the shared port resolver in ToolHelpers.cs; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — a wire call makes only wires that can work

Branch: `fix/wire-ports` (off `develop` at 997d36b). One PR.
Critic mode: one `cumulative` review at the end (a three-chunk plan; Chunk 03 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #83, #81 and #115. #81 and #115 each left one question open.
  The answers below were inferred by the coordinator under the owner's 2026-12-22 ruling
  (`.prawduct/owner-rulings.md`), and are marked as inferences.
- **Product:** `gh_wire(action='connect')` never reports success for a wire that cannot carry data,
  and a port spec that matches nothing is an error on every object a wire or modifier call can name.
  An agent told `success` for an impossible wire keeps building on a definition that never solves,
  and finds out many calls later.
- **Constraints:** every refusal comes before the first mutation, and bulk `connect` keeps its
  per-entry results (`.prawduct/artifacts/api-contract.md`). `disconnect` and `clear` must still
  work on a wire that `connect` would now refuse, since that is how such a wire is removed.
- **Facts this plan rests on** (read in the decompiled NuGet Grasshopper 8.0.23304 and the installed
  Rhino 8 runtime, which agree, 2026-12-22; not observed live):
  1. `GH_WireInteraction` finds a wire's ends with `GH_Document.FindAttributeByGrip`, which considers
     an input only when `Attributes.HasInputGrip` and an output only when `Attributes.HasOutputGrip`.
     Both default to true. Sliders, toggles, value lists, buttons and cluster **input** hooks have no
     input grip. Cluster output hooks, Quick Graph and Pie Chart have no output grip.
  2. The same interaction refuses a wire between two ports of one top-level object. It does **not**
     refuse a longer loop: the canvas draws that one, and the solve then fails with "Recursive data
     stream found, this component depends on itself". So #115's "wires the canvas would never let a
     user draw" is true of the self-wire and not of a loop through other objects. The refusal is
     still right, because such a definition never solves, but no text may claim the canvas refuses it.
  3. `GH_Param.AddSource` ignores a null source, the param itself, and a source already present.
- **Inferences** (by the coordinator under the owner's 2026-12-22 ruling, for the boundary review to
  show the owner):
  1. *#81:* a free-floating param accepts an omitted or empty spec, `0`, or its own name or nickname,
     and refuses anything else, listing those choices. Why: everywhere else a name that matches
     nothing is an error. **Breaking**, and it reverses the server instructions' "the spec is ignored".
  2. *#115:* a param takes input when `Attributes` is null or `Attributes.HasInputGrip` is true.
     Why: the canvas uses the same test, `src/Cordyceps/Core/Canvas/CanvasReader.cs` already reads
     ports by it, and it keeps panels wireable. **Breaking.**
  3. *#115:* a param wired to itself is refused as a loop. Today it is a no-op that reports success.
  4. *#115:* `validate` gives exactly `connect`'s refusals, by running the same code.
- **Inferences made while planning and at integration** (by the coordinator, same ruling, for the same review):
  1. *A loop through several objects is refused although the canvas allows it.* Grasshopper lets a
     person draw such a loop; it just never solves. For an agent a loop is a mistake that looks like
     success. The refusal describes a loop that will not solve, and never says the canvas forbids it.
  2. *Known cost, accepted for now:* a third-party feedback component that works through a real wired
     loop (HoopSnake is the reported example, not verified) cannot have that wire made through
     `connect`. This change has no override; the person can draw that one wire by hand. The breaking
     note and the wire rows of `src/Cordyceps/Knowledge/CommonErrorsGuide.md` say so, so an agent
     that meets the refusal knows it is deliberate. The coordinator will file an issue for an opt-in.
  3. *Bulk `connect` whose entries would close a loop together:* entries are judged in order, each
     against the canvas plus the entries accepted before it. The earlier entry is wired and the later
     one refused, which is bulk `connect`'s existing per-entry contract. The reply has
     `success=false` and one result per entry, in the order sent.
  4. *A wire into a cluster's **input hook** is refused,* because the hook has no input grip. The
     cluster component's own input ports are unaffected: `GH_Cluster` is a component, so the grip
     test is never applied to it and its ports resolve like any component's.
  5. A **source** with no output grip is refused too. Why: it is the same canvas test on the other
     end, and leaving it would keep one kind of impossible wire reporting success.
  6. The loop check works on whole objects, not ports: every input of a component feeds every output.
     Why: that is how Grasshopper solves (a component collects all its inputs before computing).
- **Decisions made mid-build:**
  - (02) The refusal text for a free-floating param lists `0` and the names that resolve, and does not
    say "omit it", because `disconnect` requires both specs. Settled by "every spelling offered works"
    (`src/Cordyceps/Core/ParamSpecLookup.cs`).
  - (03) The grip is tested only on free-floating objects. A component's port is always given linked
    attributes that carry the grip for its side (`GH_ComponentParamServer.RepairParamAttributes`), so
    the test could only misreport there. It runs before the port spec is reported on, so a slider
    target answers "takes no input" at once.
  - (03) A wire that already exists and is part of a loop is refused too, though connecting it again
    would change nothing. `validate` and `connect` then need no special case, and the answer is true.
  - (03) `validate` without a target lists no output for a source that gives none, matching `connect`.
  - (03) Objects from a plugin that is not installed (`GH_PlaceholderParameter`) are also skipped by
    the canvas's grip search. They are left as they were, and reported, because #115 does not cover
    them and their behaviour was not checked.
- **Tradeoffs accepted:** the feedback-component cost in inference 2 above. Nothing in the SDK marks a
  loop as intended, so `connect` cannot tell that wire from a mistake. Revisit with the opt-in issue.
- **Not in scope:** `src/Cordyceps/Tools/Unified/GhInspectTool.Tree.cs` resolves a port with its own
  copy of the wrapper and still ignores the spec on a free-floating param. Another track owns that
  file in this wave, so it is left and reported.
- **Level:** High for the rules, which are host-free and tested. Medium for the host half until the
  live check runs, because no Rhino is available here.

## Status

- [ ] Chunk 01: one host wrapper for port specs
- [ ] Chunk 02: check the spec on free-floating params
- [ ] Chunk 03: refuse wires that cannot work

### Chunk 01: one host wrapper for port specs

Closes #83. No behaviour change.

- `src/Cordyceps/Core/ToolHelpers.cs`: `ResolveParamOnObject(obj, spec, isInput, verb, specArgName, out error)`
  carries the whole wrapper.
- `src/Cordyceps/Tools/Unified/GhWireTool.cs` and `src/Cordyceps/Tools/Unified/GhCanvasTool.Modifiers.cs`
  delegate to it. "to wire" and "to modify" are kept, and `specArgName` still reaches
  `src/Cordyceps/Core/ParamSpecLookup.cs`.

Done when: the release build is clean, `src/Cordyceps.Tests/ParamSpecLookupTests.cs` passes
unchanged, and a grep shows no second copy of the wrapper outside the tree action file.

### Chunk 02: check the spec on free-floating params

Closes #81. Breaking.

- `src/Cordyceps/Core/ParamSpecLookup.cs`: a host-free rule for the one-port case, built on the
  component rule, so an index is still only an index and case is treated the same way.
- `src/Cordyceps/Core/ToolHelpers.cs`: the wrapper calls it in place of the early return.
- Tests in `src/Cordyceps.Tests/ParamSpecLookupTests.cs`: accepted and refused specs, the message's
  choices (each one offered must resolve), blank and numeric nicknames.
- Docs: `gh_wire` help, the last sentence of "Param specs" in `src/Cordyceps/McpServer.cs`,
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`, `.prawduct/artifacts/data-model.md`.

Done when: the new tests pass, and no surface this track owns says the spec is ignored.

### Chunk 03: refuse wires that cannot work

Closes #115. Breaking.

- New `src/Cordyceps/Core/Canvas/WireRules.cs`, host-free: the upstream walk over object ids,
  counting the wires accepted earlier in the call, and the refusal texts.
- New `src/Cordyceps.Tests/WireRulesTests.cs`: self-wire, direct and long loops, a diamond that is
  not a loop, wires pending in the same call, a refused entry leaving no trace, a canvas that already
  holds a loop, a chain too long for recursion, and the texts.
- `src/Cordyceps/Tools/Unified/GhWireTool.cs`: `connect` and `validate` judge a wire through one
  method, before any edit opens.
- Docs: `gh_wire` help, `src/Cordyceps/Knowledge/CommonErrorsGuide.md`.
- Live check: written in "Held for the wave records commit" below.

Done when: the new tests pass, the build is clean, both actions reach every refusal through the one
method, and the live check is in "Held for the wave records commit".

## Held for the wave records commit

The coordinator decided on 2026-12-22 that this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`: several PRs appending to those two files at once collide at
merge, so the coordinator applies every track's entries in one records commit after the wave merges.
The entries below are this track's, to be copied as written.

### CHANGELOG entries, under `[Unreleased]`

**Changed**

- **Breaking: `gh_wire(action='connect')` refuses a wire that cannot carry data** - It reported success for a wire into an object that takes no input (slider, toggle, value list, button; a panel still takes one), out of an object that gives no output (Quick Graph, Pie Chart), and for a wire that makes an object depend on itself, directly or through others, including a parameter wired to itself. Each is now refused before anything changes, and a loop error names the objects on the loop. Grasshopper lets a person draw a loop through several objects, but it never solves. In a bulk call, entries are judged in order: of two that only loop together the first is wired and the second refused, with `success: false` and one result per entry in the order sent. Known cost: there is no override, so a third-party feedback component that works through a real wired loop (HoopSnake is the reported example, not verified) cannot have that wire made through `connect`; a person can draw that one wire by hand. `validate` gives the same refusals. `disconnect` and `clear` still remove such a wire where one exists.
- **Breaking: a port spec that matches nothing is an error on a free-floating parameter too** - `sourceParam` and `targetParam` on `gh_wire` `connect`, `disconnect` and `validate`, and `param` on `gh_canvas(action='modifier')`, were ignored when the object was a slider, panel or other placed parameter, so `targetParam='NoSuchPort'` succeeded. They now accept `0` or the parameter's own name or nickname, or no spec at all (`disconnect` still requires both), and refuse anything else, listing what is accepted.

### Operator verification entry

## VRF-NNN — wire-ports Chunks 01–03 — connect refuses wires that cannot work, and every port spec is checked

**Status:** pending
**Added:** 2026-12-22 (wire-ports, #83, #81, #115)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the port rule (`Core/ParamSpecLookup`) and the loop walk
(`Core/Canvas/WireRules`) are unit-tested host-free. What is not is the glue: that
`Attributes.HasInputGrip`/`HasOutputGrip` answer as the decompiled SDK says for real objects, that the
walk reads every wire of a live document, and that a refused call leaves the canvas and the Undo list
untouched.

**Setup:** a Number Slider named `R`, a Panel named `P`, a Circle named `C1`, an Addition named `SUM`,
a second Addition named `SUM2`, a Quick Graph named `QG`, and a Point parameter named `PT`. Nothing wired.

**Verify:**

1. **Slider as target:** `gh_wire(action='connect', sourceId='C1', sourceParam='C', targetId='R')`.
   Expect `success: false`, `Target: 'R' is a Number Slider, which takes no input wire…`,
   `availableInputs: []`, no `undo`, no wire, and no new Undo entry. The same with a Boolean Toggle, a
   Value List and a Button.
2. **Panel as target:** `connect` `C1` output `C` into `P` succeeds and the wire is visible.
3. **Source with no output:** `connect` `QG` into `P` is refused with `Source: 'QG' is a Quick Graph,
   which gives no output wire…`.
4. **Into itself:** `connect` `SUM` output `R` into `SUM` input `A` is refused with `This wire would
   feed SUM (Addition) its own output…`. The same for `PT` into `PT`.
5. **Longer loop:** `connect` `SUM` `R` → `SUM2` `A` succeeds. `connect` `SUM2` `R` → `SUM` `A` is
   refused with `This wire closes a loop: SUM (Addition) → SUM2 (Addition) → SUM (Addition)…`.
6. **Bulk loop:** disconnect the wire from step 5. Send both wires of step 5 as one `connections`
   array. Expect `success: false`, `succeeded: 1`, `failed: 1`. Entry 0 is wired; entry 1 is refused
   and says part of the loop is wired by earlier entries of this call; `results` is in the order sent. One Cmd+Z removes the one wire.
7. **validate agrees:** first `connect` `SUM` `R` → `SUM2` `A` again (step 6 undid it), so the loop in
   step 5 can form. Run `validate` with the refused arguments of steps 1, 3, 4 and 5: the same `error`
   text each time, and nothing changes. On a wire that `connect` accepts it answers `valid: true`.
8. **An existing impossible wire can be removed:** in a C# script component, or with a build older than
   this change, make a wire into `R` (`slider.AddSource(...)`). `gh_wire(action='clear', id='R')`
   removes it; make it again and `disconnect` (`targetParam='0'`) removes it.
9. **Specs on a free-floating param:** `connect` `R` → `C1` `R` with `sourceParam` `'0'`, `'R'`,
   `'Number Slider'`, and omitted: each succeeds. With `'7'` and `'NoSuchPort'`: each is refused and
   lists `Available: 0, 'Number Slider', 'R'`.
   `gh_canvas(action='modifier', id='PT', param='NoSuchPort', mapping='graft')` is refused and the
   modifier is unchanged; without `param` it works.
10. **Clusters:** in the parent definition, a wire into a cluster's input port succeeds. Inside the
    cluster editor, a wire **from** the input hook succeeds and a wire **into** the input hook is
    refused (the hook has no input grip; on the canvas nothing can be dropped on it either).
11. **Lost connections still restore:** rename an input in a `gh_script(action='set')`, then pass the
    reply's `lostConnections`, with the new name, to `connect`. A slider source reconnects.
