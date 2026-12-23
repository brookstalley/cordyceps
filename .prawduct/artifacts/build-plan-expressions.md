---
artifact: build-plan
version: 2
scope: expressions
branch: feature/expressions
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because all three edit GhCanvasTool and its partials; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — set a control and say what it holds, and read and write expressions

Branch: `feature/expressions` (off `develop` at e984eac). One PR.
Critic mode: one `cumulative` review at the end; Chunk 03 is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing #85 and #133 and the owner's ruling of 2026-12-22 that the
  coordinator uses best judgment (`.prawduct/owner-rulings.md`).
- **Product:** an agent rebuilding or editing a real definition can read and write the small formulas
  people put on Expression components and on ports (#85), and the reply to a slider `set` says what
  the slider holds, not what was asked for (#133). Two later actions, a batch of edits and a
  parameter sweep, each need to set a control and put it back; one helper keeps them from drifting.
- **Constraints:**
  - Chunk 01 changes no reply.
  - Document access is another track's: no edit near `TryGetActiveDocument`, and the document is
    reached only through `GrasshopperContext`.
  - No Rhino is available. Host halves are compiled, read and queued for a person.
- **Governing norms:** few tools, many actions: conforms (no new action; one optional argument).
  Tool methods return `success` JSON: conforms. Validate every input before the first mutation, and
  change the canvas only inside `_context.Edit`: conforms.
- **Out of scope, flagged:** whether a formula parses (the solve reports it on the component;
  `gh_inspect(action='status')` reads it); a Number Slider's own expression, which Grasshopper holds
  outside the interface ports use; showing expressions in `outline`; the Graph Mapper.

### The control helper, and why it serves both callers

`IControl` is what the rule needs from a control: read its state, write a state, and say what a
write would leave (`Read`, `Write`, `Fit`). `ControlChange` is one validated change to one control. It has two makers and one
act:

- `ControlChange.TryPlan(control, text, …)` parses and validates text and changes nothing.
- `ControlChange.ToCurrent(control)` is a change back to what the control holds now.
- `Apply(beforeWrite)` compares the target with what the control holds at that moment, runs
  `beforeWrite` and writes only when they differ, and returns the state read back.

*Batch* plans every entry first, reports all errors together, then applies each inside one edit with
`beforeWrite` recording the object. The comparison happens at apply, not at plan, so two entries for
one control behave as written. *Sweep* takes `ToCurrent` before its first step and applies it in a
`finally`; its `beforeWrite` expires the control instead of recording, if that is what its undo
design needs. The restore is an ordinary change, so there is one write path. The target is the whole
state, so a check list with several items selected comes back whole. The state read back tells a
sweep when Grasshopper would not take the original back exactly.

The rule is host-free and tested through a fake. The Grasshopper adapter holds no decisions.

### Facts this plan rests on

Read in decompiled source of both the referenced package (Grasshopper 8.0.23304) and the installed
Rhino 8, 2026-12-22. None was run.

1. `GH_SliderBase.Value` calls `FixValue`, which rounds with `ProcessNumber` (by the slider's
   accuracy and decimal places, halves away from zero) and then clamps to the range. So a slider
   with 0 decimals set to 2.7 holds 3. The live check stays queued.
2. `IGH_ExpressionParameter.Expression` is public and settable in both, implemented by the Number,
   Integer, Point, Vector and Complex parameters. Grasshopper clears it by storing null.
3. Grasshopper evaluates a port's expression in `PostProcessData`, which runs for outputs as well as
   inputs, and its menu offers the expression on both.
4. **A generic record covers a port expression, so no new edit kind is needed.** It archives the
   port: `Write` stores the expression only when there is one, and `Read` sets it to null first, so
   undo restores both "had one" and "had none". The action finds the port by id
   (`FindObject(id, topLevelOnly: false)`) and restores its wires. The data-modifier record does not
   hold the expression. Grasshopper has a dedicated `GH_ExpressionUndoAction`; using it would add a
   kind for no difference in what undo restores.
5. `Component_Expression.Expression` is public and settable in the installed `MathComponents.gha`.
   That assembly is not in the referenced package, so it was checked only there. The component
   archives its formula, so a generic record covers it.

### Inferences

Each inferred by the coordinator under the owner's 2026-12-22 ruling, unless marked as the delegate's.

1. Build the API the contributor proposed in #85: `get`/`set` for the formula, `expression` on
   `modifier` with `''` clearing it, and `modifiers.expression` in `info`. Why: it follows the
   existing value and modifier actions.
2. A parameter that has no expression refuses a formula and names the types that do. Why: a
   silent no-op would read as done.
3. The Expression component is found by its full type name and its property by reflection. Why: its
   assembly is not referenced, and script components are reached the same way.
4. No report of whether a formula parses. Why: the request calls it optional.
5. (Delegate) When a slider stores a different number, `value` is the stored one and two fields
   appear: `requested`, the caller's text, and `note`, a sentence saying why. `success` stays true.
   Both are absent otherwise. Why: replies already use `note` for a request carried out differently
   from how it was asked (`material_instantiate`). `warning` is taken: an edit uses it for a step
   that failed after the change. `config` gets the same two fields, because one function writes them.
6. (Delegate) `set` keeps `value` as text for a slider. Why: every kind of control answers `set` with
   text today, and a type change would break a script for no gain. `add` and `config` use a number,
   as `config` already does.
7. (Delegate) `expression` works on outputs too, although #85 asks for inputs. Why: fact 3. Refusing
   it would let `info` report an expression that `modifier` cannot change.
8. (Delegate) `modifiers.expression` is `""` on a port that can have an expression and has none, and
   absent on one that cannot. Why: what `info` reports can be passed back, and absence says the type
   does not support it.
9. (Delegate) An `expression` of only spaces is refused. Why: Grasshopper would store and evaluate
   it, and it could mean "clear" or "not given".
- **Tradeoff accepted:** for the other modifier arguments an empty string means "not given", because
  some clients send `""` for an unset argument. Such a client would clear a port's expression. The
  request asks for this meaning; the reply's `changed` and `previous` show it, and it is one undo step.
  On a param type without expressions, `''` does nothing: such a client can still set that param's
  other modifiers, and only a formula is refused.
- **Decisions made mid-build:**
  1. `IControl` also answers what a write would leave (`Fit`), using Grasshopper's own public
     `ProcessNumber`. A value that rounds to the number already held then records nothing, on `set`
     and `config`. Settled by the rule that `undo` means the canvas changed. The reply never uses
     this prediction; it reads the slider.
  2. A request is compared with the stored number as doubles, the rule the range check already uses,
     so a long bound passed back is not reported as adjusted. A difference within a double's rounding
     error (1e-15 of the number) is not reported either: a client that computes 0.1 + 0.2 sends
     0.30000000000000004, and a slider holding 0.3 has done what it asked.
  3. A modifier call that changes the expression records the port's archive alone, even when it also
     changes the mapping, simplify or reverse: the archive holds all four, so one record restores them.
  4. The refusal gives the param's class name, not its type name: a Number Slider's type name is
     "Number", which would read as refusing a supported type.
  5. The note on an adjusted slider value depends on the slider's type, which Grasshopper's public
     `Type` gives: an Integer, Even or Odd slider ignores its decimal places, so advising more of
     them there would send an agent round in a loop.
  6. `config` asks `ControlChange.Changes` whether its value would change anything, so `set` and
     `config` cannot come to differ on it.
  7. `config` and `add` fit the slider's bounds and value to its new range and precision at once.
     Grasshopper's setters do not; the next solve does (`CollectVolatileData_Custom` calls `FixDomain`
     and `FixValue`), after the reply was read. Read in both SDK sources.
  8. A change to a port's own settings expires the port as well as its component. Grasshopper's
     component keeps the data its inputs have collected, so an expression (or a graft) set on an input
     that had already solved would not have been applied until something upstream changed. The data
     modifiers had the same gap since they moved to `_context.Edit`, so the fix is in the journal, for both.
  9. A JSON null argument counts as left out, in the shared argument binder. It arrived as the text
     "null", which `expression`, being free text, would have stored as a formula.
- **Level:** High for the rules and replies; Medium for the host halves until the queued live check.

## Verification

Parsing, comparison, apply-and-restore order, and reply shapes are unit-tested host-free; replies are
pinned as literal JSON. `ActionSet` itself cannot run in the test project, so its texts were copied
from the code into the tests before the move. The live checks are held in
"Held for the wave records commit".

## Status

- [x] Chunk 01: one control-value helper
- [x] Chunk 02: a slider reply says what is stored
- [x] Chunk 03: expressions

### Chunk 01: one control-value helper

- new `src/Cordyceps/Core/ControlChange.cs`: `ControlState`, `IControl`, `ControlChange` and the `set`
  reply, host-free. Tests in new `src/Cordyceps.Tests/ControlChangeTests.cs`.
- new `src/Cordyceps/Core/GhControl.cs`: the Grasshopper adapter for panel, slider, toggle and value
  list.
- `src/Cordyceps/Core/SliderConfig.cs`: the parse and range check `set` uses, beside the plan's.
- `src/Cordyceps/Tools/Unified/GhCanvasTool.Values.cs` `ActionSet` uses them.

Done when: `ActionSet` parses, compares and writes nothing itself; every error text and reply of
`set` is pinned and unchanged; a test restores a control after a throw.

### Chunk 02: a slider reply says what is stored

Closes #133.

- `src/Cordyceps/Core/SliderConfig.cs`: the `requested` and `note` fields.
- `set`, `config` (`src/Cordyceps/Tools/Unified/GhCanvasTool.Values.cs`) and `add`
  (`src/Cordyceps/Tools/Unified/GhCanvasTool.cs`) report the stored value; `add` gains `value` for a
  slider given one. A value that rounds to what the slider holds records no undo step.
- Docs: `ActionInfo` for the three, `src/Cordyceps/Knowledge/CommonErrorsGuide.md`,
  `src/Cordyceps/Knowledge/GettingStartedGuide.md`, `.prawduct/artifacts/api-contract.md`.

Done when: the new tests pass and the live check is written in "Held for the wave records commit".

### Chunk 03: expressions

Type: cumulative-final
**Foreign API:** Grasshopper SDK

Closes #85.

0. verify-api: done, see "Facts this plan rests on".

- new `src/Cordyceps/Core/ExpressionComponent.cs`: recognise the component and read or write its
  formula. Tests in new `src/Cordyceps.Tests/ExpressionComponentTests.cs`.
- `src/Cordyceps/Core/GhControl.cs`: the Expression component is one more control, so `set` and both
  later callers get it.
- `src/Cordyceps/Core/DataModifiers.cs`: plan and report `expression`. `BuildModifierInfo` in
  `src/Cordyceps/Core/ToolHelpers.cs` and `ActionModifier` in
  `src/Cordyceps/Tools/Unified/GhCanvasTool.Modifiers.cs` use it.
- Docs: `ActionInfo` for `get`, `set`, `modifier` and `info`; the guides that teach values and
  modifiers; `README.md`; `docs/architecture.md`.

Done when: the new tests pass, the live checks are written in "Held for the wave records commit", and
the cumulative review passes.

## Held for the wave records commit

Applied on 2026-12-22 in the records commit `records-sweep-2`: the bullets are in `CHANGELOG.md`
under `[Unreleased]`, and the live check is VRF-037 in `.prawduct/operator-verification.md`.
Corrected against the merged code: the expressions bullet names the Number Slider among the types
that take one (canvas-smalls gave sliders theirs) and folds in that track's slider fields; the undo
bullet is one with canvas-smalls' rounding bound; the `modifier` fix says the input takes effect in
the solve the call schedules; step 9 tries a Boolean Toggle where it tried a slider. Do not apply it
again.
