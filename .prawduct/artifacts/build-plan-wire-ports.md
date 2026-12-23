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

- [x] Chunk 01: one host wrapper for port specs
- [x] Chunk 02: check the spec on free-floating params
- [x] Chunk 03: refuse wires that cannot work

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

Applied on 2026-12-22 in the records commit `records-sweep-1`: the bullets are in `CHANGELOG.md` under `[Unreleased]`,
and the live check is VRF-028 in `.prawduct/operator-verification.md`. Do not apply it again.
