---
artifact: build-plan
version: 2
scope: batch
branch: feature/batch
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/nonfunctional-requirements.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because the action is glue over the request and resolver code and both rest on the edit journal; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — several canvas edits as one call, one undo step, all or nothing

Branch: `feature/batch` (off `develop` at 15857f3). One PR.
Critic mode: one `cumulative` review at the end; Chunk 03 is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing #96, #174 and the owner's ruling of 2026-12-22 that the
  coordinator uses best judgment (`.prawduct/owner-rulings.md`).
- **Product:** an agent sends the edits that build a piece of a definition as one list. All of them
  are checked before the canvas changes. If any is wrong, nothing changes and the reply names every
  bad step, in the terms the agent used, so one corrected call follows. If all are right they become
  one undo step for the human.
- **What must hold:** a batch does what the same edits would do one call at a time, because both run
  the same checks and the same apply code.
- **Out of scope:** scripts, deletes, disconnects, renames, slider ranges on an existing slider, and
  every other action. Adding an action later is a new step kind, not a new format.
- **Governing norms:** few tools, many actions: conforms (an action, one new argument, and `timeout`).
  Validate every input before the first change: conforms, with the exceptions Inference 6 lists.
  Canvas changes go through `_context.Edit`: conforms.
- **Level:** High for the request format, names, order, refusals and replies, which are host-free and
  tested. Medium for the Grasshopper side, which is compiled and read, not run. The live checks
  below would raise it.

### Facts this plan rests on

Read on 2026-12-22 in decompiled source of the referenced package (Grasshopper 8.0.23304). None was run.

1. `AddSource`, `RemoveSource`, `ReplaceSource` and a `RemoveAllSources` that removed something each
   expire the input themselves, without solving. An expired input expires its component.
2. A component built from its type has its ports, attributes and starting values before it is in a
   document. Setting its position, nickname, or a slider's range and value needs no document.
3. `GH_Document.AddObject(obj, false)` does not solve and does not change the selection. The object's
   own `AddedToDocument` runs then and may do anything, including change its ports.
4. `GH_Group.AddObject` throws when the group is in a document and the member is not, so a member
   must be added before its group.
5. A group's attributes ignore a position set on them.
6. Undoing an add saves the object with the wires on both its sides, and redoing it puts them back. So the
   wires between a batch's new objects need no record of their own, whichever was added first.

### Inferences

Each inferred by the coordinator under the owner's 2026-12-22 ruling, unless marked as the delegate's.

1. The action is `gh_canvas(action='batch')`. Why: it edits the canvas, and the norm is actions on an
   existing tool.
2. The first version covers `add`, `set`, `connect`, `move` and grouping. Not scripts, because a
   compile's outcome is known only after a solve. Not deletes, because an all-or-nothing list that also
   removes work is the most dangerous thing to get subtly wrong, and building is what the issue is about.
3. **For the owner to see: this departs from the issue.** A ref names an object created earlier in the
   same call, and is gone when the call ends. The issue asked for "session refs keyed by document
   instance". Why: a ref that outlives its call is hidden state that goes stale when a person edits the
   canvas, and the reply hands back each new object's real id, which does the same job and never lies.
4. `atomic:false` is not offered, and an argument a step does not know is refused. Why: the issue.
5. (Delegate) A step is the single action's name and arguments: `{"action": "add", "type": …}`,
   `set`, `move`, `group_create`. So grouping is `group_create`, not `group`. Why: one name per edit
   whichever way it is sent; `group` is answered with the right name. `connect` lives in `gh_wire` with
   four arguments; here it takes `from` and `to`, each by one address rule.
6. (Delegate) **What only applying can tell.** New objects are built before the edit opens, off the
   canvas, and later steps are checked against those very objects. So these alone are left to the
   rollback: Grasshopper refusing the object; an object that throws, or changes its ports, when it
   joins the document; and any object that throws while being changed. The reply then names the step.
7. (Delegate) **The address rule.** `obj.port` splits at the last dot; no dot means the first port, as
   in `gh_wire`. A nickname may itself contain a dot. The whole text and the split are both read; if
   only one names an object it is used, and if both do the address is refused as ambiguous. Why: the
   resolver's rule is that nothing is guessed. A port name with a dot in it is given by index.
8. (Delegate) A ref is 1 to 64 letters, digits, `_` or `-`, and may not look like an id. A name that is both a ref and
   another object's nickname is ambiguous and refused. An object without a ref can still be named by the
   nickname the batch gives it, as it could between two calls. Before it exists, an object is described
   by its ref or its step, never by an id, since the id dies with a refused batch.
9. (Delegate) A step that depends on a refused step is listed in `notChecked`, not judged. Why: its
   error would be about the other step.
10. (Delegate) At most 200 steps, 200,000 characters and 200 members per group, refused before the
    steps are read. Why: a call holds Rhino's UI thread while it is checked and applied. Port counts,
    which the issue also asks to bound, do not arise: no step sets one.
11. (Delegate) **The solve.** One solve is scheduled, after the last change. By default the reply says
    `solve: {state: "scheduled"}` and does not wait. Why: the owner confirmed on 2026-11-11 that
    edits never wait for their solve. The coordinator asked for the solve's outcome in the reply, so an
    explicit `timeout` waits for it and reports it. The canvas edit is what `success` speaks for, so
    a solve that did not complete leaves it true: `false` always means nothing was changed.
12. (Delegate) `step` in replies counts from 0. Why: every list index in Cordyceps' replies does.
- **Tradeoff accepted:** the type catalogue and each new object are built on the UI thread, so a large
  batch holds it for longer than one `add`, and for less than the calls it replaces.

## Verification

The journal fix, the request format, limits, addresses, refs, names, loops across steps and every reply
shape run host-free. That Grasshopper's objects behave off the canvas as Facts 2 and 3 say is read, not
run. The live checks are held in "Held for the wave records commit".

## Held for the wave records commit

The coordinator decided on 2026-12-22 that this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because parallel pull requests that append to them collide; it
applies the text below in one records commit after the wave.

**CHANGELOG, under Added:**

- **`gh_canvas(action='batch')`: several edits in one call, all or nothing** - Takes `steps`, a JSON array of up to 200 `add`, `set`, `connect`, `move` and `group_create` edits with the arguments of the single actions. A `ref` on a new object names it for the later steps of the same call, and `connect` takes `from` and `to` as `OBJECT.PORT`. Every step is checked before the canvas changes, by the code the single actions use. If any cannot be done, nothing is changed: `failed` lists the faults found, each with its `step`, `argument` and `error`, and `notChecked` lists the steps that depended on a refused one. Otherwise the whole batch is one undo step, and `results` has each step's reply with the new objects' real ids. The canvas is solved once at the end; pass `timeout` to wait for it. Refs last for one call only. Scripts and deletes are not batch steps. (#96)

#174 gets no CHANGELOG entry: no action combines the changes that would have shown it.

**Operator verification:**

## VRF-NNN — batch Chunks 01-03 — a batch is all or nothing, and matches the single actions (#96)

**Status:** pending
**Added:** 2026-12-22 (batch)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a saved canvas that has a
slider nicknamed `W` (0 to 10) feeding a Multiplication nicknamed `M`. Take a snapshot first.

**Why this needs a human:** reading the steps, the names, the limits and the replies are tested. That
Grasshopper's objects can be built, set and checked before they are in a document, that one undo step
holds a whole batch, and that the single actions still behave after sharing their code with it, are
compiled and were read in decompiled Grasshopper. None has run.

**Verify:**

1. **A batch is done:** `gh_canvas(action='batch', timeout=30, steps='[{"action":"add","type":"Number
   Slider","x":0,"y":300,"max":10,"value":4,"ref":"r"},{"action":"add","type":"Curve/Circle","x":250,"y":300,"ref":"c"},{"action":"connect","from":"r","to":"c.Radius"},{"action":"set","id":"W","value":7},{"action":"move","id":"M","x":400,"y":0},{"action":"group_create","name":"Ring","ids":["r","c"]}]')`.
   Everything is on the canvas, a circle of radius 4 shows, `W` holds 7, `results` has six entries with
   real ids, `solve.state` is `completed`.
2. **One undo step:** press Ctrl+Z once. All six changes are gone. Redo once: all are back, the wire and the group's
   members included.
3. **Redo with the target added first:** a batch that adds the circle before the slider, then connects
   them. Undo, redo: the wire is back.
4. **Nothing on a mistake:** send step 1's batch with `"type":"Circle"` and `"id":"Wx"`. `success` is
   false; `failed` has step 1 (`ambiguous_name`, with `matches`) and step 3 (`unknown_object`); `notChecked` has steps 2 and 5. The canvas is unchanged, and Grasshopper's undo list has no new
   entry.
5. **Order:** add a slider with ref `s` and `max` 10, set `s` to 8, then set `s` to 3. It holds 3. Then a
   batch that adds the same slider and sets it to 50 is refused with the range 0 to 10.
6. **A loop made by the batch alone:** add two Multiplications `a` and `b`, connect `a` to `b.A` and `b`
   to `a.A`. The second connect is refused, and nothing is added.
7. **Into an existing object:** a batch that adds a slider and connects it to `M.B`. `M` recomputes. Undo:
   the wire and the slider are gone and `M`'s other wires are intact.
8. **Without `timeout`:** the reply has `solve: {state: "scheduled"}` and comes back before a slow
   definition has solved. With the solver off, `solve.state` is `solver_disabled` and `success` is true.
9. **A busy batch:** 200 adds in one call. Note how long Rhino is held.
10. **The single actions still work**, each undone by one Ctrl+Z: `add` a slider with `max` and `value`,
    and one with `value` outside the range (refused); `move` one object, and one to where it already is
    (no `undo` in the reply); `group_create` with a colour and members; `move` that group, then the same two
    as one batch with a ref for the group (both answer alike, neither is refused); `gh_wire` `connect`, a connect
    that closes a loop (refused), and `validate`; `gh_document(action='recompute')` reports its solve.
11. **Deleting still works:** add and wire a component, then `delete` it. No error appears in `gh_inspect(action='log')`,
    and what it fed recomputes.
12. **Both ends wrong:** a batch with one `connect` step whose `from` names no object and whose `to` names a
    port `M` does not have. `failed` has two entries for the step, `argument` `from` (`unknown_object`)
    and `to` (with `availableInputs`). `gh_wire` `connect` with the same ends reports the source alone.

## Status

- [ ] Chunk 01: an edit forgets the ports of an object that is gone
- [ ] Chunk 02: the batch request, its names and its replies, host-free
- [ ] Chunk 03: the action

### Chunk 01: an edit forgets the ports of an object that is gone

**Foreign API:** Grasshopper SDK

Closes #174.

0. verify-api: done, see Fact 1.

- `src/Cordyceps/Core/Edits/EditJournal.cs`: each object waiting to be expired is kept with the object
  that owns it, as it was when recorded. Removing an object, or rolling back the edit that added it,
  drops its ports too. The comment on what a wire change expires says what Fact 1 found.
- `src/Cordyceps.Tests/EditJournalTests.cs`, `src/Cordyceps.Tests/EditFakes.cs`.

Done when: tests that fail on the old journal show no port of a removed or rolled-back object is
expired, at commit or after a rollback.

### Chunk 02: the batch request, its names and its replies, host-free

- new `src/Cordyceps/Core/Batch/BatchRequest.cs`: the limits, the step kinds and their arguments, and
  every error found by reading alone.
- new `src/Cordyceps/Core/Batch/BatchAddress.cs`: the address rule.
- new `src/Cordyceps/Core/Batch/BatchIndex.cs`: the canvas as it will be, with the batch's new objects
  and refs in it.
- new `src/Cordyceps/Core/Batch/BatchCheck.cs`: the loop over the steps. It decides which are judged, which
  are set aside, and whether anything may be applied.
- new `src/Cordyceps/Core/Batch/BatchReply.cs`: refusal, success and rolled-back replies.
- `src/Cordyceps/Core/Canvas/ObjectResolver.cs`: the ref reading, and names for objects that do not
  exist yet. `src/Cordyceps/Core/Canvas/LookupError.cs`: such an object as a candidate.
- tests in new `src/Cordyceps.Tests/BatchRequestTests.cs`, `src/Cordyceps.Tests/BatchIndexTests.cs`,
  `src/Cordyceps.Tests/BatchCheckTests.cs`, `src/Cordyceps.Tests/BatchReplyTests.cs`.

Done when: each contract change of #96 has a test, and the reply shapes are pinned.

### Chunk 03: the action

Type: cumulative-final
**Foreign API:** Grasshopper SDK

Closes #96.

0. verify-api: done, see "Facts this plan rests on".

- new `src/Cordyceps/Tools/Unified/GhCanvasTool.Batch.cs`: check every step, then apply them in one edit.
- shared pieces taken out of the single actions, which call them: building and adding an object, moving,
  creating a group (`src/Cordyceps/Tools/Unified/GhCanvasTool.cs`,
  `src/Cordyceps/Tools/Unified/GhCanvasTool.Groups.cs`), and judging and making a wire
  (`src/Cordyceps/Tools/Unified/GhWireTool.cs` to new `src/Cordyceps/Core/WirePlanner.cs`, with the order
  its ends are judged in `src/Cordyceps/Core/Canvas/WireRules.cs`).
- `src/Cordyceps/Core/ToolHelpers.cs`: the per-call lookup can hold objects not yet in the document.
- `src/Cordyceps/Core/SliderConfig.cs` says which argument a refusal is about;
  `src/Cordyceps/Core/ComponentRegistry.cs` can create from a type catalogue already built.
- waiting for an edit's own solve: `src/Cordyceps/Core/Edits/EditTransaction.cs`,
  `src/Cordyceps/Core/SolveCoordinator.cs`, `src/Cordyceps/Tools/Unified/GhDocumentTool.cs`.
- Docs: help metadata, one line of the server instructions, `src/Cordyceps/Knowledge/GettingStartedGuide.md`,
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`, `src/Cordyceps/Knowledge/BestPracticesGuide.md`,
  `src/Cordyceps/Knowledge/CanvasLayoutGuide.md`,
  `src/Cordyceps/Knowledge/Prompts/CreateParametricGeometry.md`, `README.md`, `docs/architecture.md`,
  `.prawduct/artifacts/api-contract.md`, `.prawduct/artifacts/nonfunctional-requirements.md`.

Done when: the plugin builds without new warnings, the guard tests pass, the records are written in
"Held for the wave records commit", and the cumulative review passes.
