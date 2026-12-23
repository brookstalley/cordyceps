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

- [ ] Chunk 01: one control-value helper
- [ ] Chunk 02: a slider reply says what is stored
- [ ] Chunk 03: expressions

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

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because several PRs appending to those two files at once
collide at merge; the coordinator applies the entries below in one records commit after the wave
merges.

### For `CHANGELOG.md`, under `[Unreleased]`

Added:

- **`gh_canvas` reads and writes expressions** - `get` and `set` now work on an Expression component: `value` is its formula (`-x*2`), and `get` answers `valueType: "expression"` where it used to answer `unknown`. `modifier` takes `expression`, a formula of `x` applied to each value of a port or free-floating param, as in Grasshopper's right-click Expression; `expression=''` clears it, unlike the other modifier arguments, where an empty string means "not given". `modifiers` in `info` and `modifier` gains `expression` (`""` when there is none) on Number, Integer, Point, Vector and Complex params. Any other type has no such field and refuses a formula, naming the types that work; `''` does nothing there. A formula is stored as given and parsed when solved, so check `gh_inspect(action='status')` after writing one. Each write is one undo step.
- **A slider `add` with a `value` replies `value`** - It is the number the slider holds.

Changed:

- **A slider value that rounds to the one already held records no undo step** - `set` or `config` with 2.7 on a slider at 3 with 0 decimals used to record an empty step.

Fixed:

- **A slider reply gives the number the slider holds, not the one asked for** - `set` answered with the text it was sent, so 2.7 on a slider with 0 decimals read as 2.7 while the slider held 3. `value` is now what the slider holds, still as text (so `2.50` comes back as `2.5`). When it is not the number you sent, `set`, `config` and `add` also reply `requested` (your text) and `note` (why, and what can be done about it on that slider). `success` stays true.
- **`config` and `add` report the slider as it will be after the solve** - A slider fits its bounds and value to its range and decimals only when it solves, so the reply could give numbers that were about to change: `decimals=0` on a slider at 2.7 replied 2.7 and then became 3, and `min=5` on a slider at 2 replied 2. They are now fitted at once.
- **`gh_canvas(action='modifier')` on an input takes effect at once** - The component recomputed with the data its input had already collected, so a flatten, graft, simplify, reverse or expression set on an input that had solved could wait until something upstream changed.
- **An argument sent as `null` counts as left out, on every tool** - It was read as the text `null`, so `value: null` could write "null" into a panel, and a number sent as null was an error.

### For `.prawduct/operator-verification.md`

## VRF-NNN — expressions Chunks 01–03 — stored slider values, Expression formulas, port expressions, their undo

**Status:** pending
**Added:** 2026-12-22 (expressions)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on an empty definition
holding only the Cordyceps component.

**Why this needs a human:** the rules and replies are unit-tested host-free (`Core/ControlChange`,
`Core/SliderConfig`, `Core/DataModifiers`, `Core/ExpressionComponent`), but the Grasshopper side has
only been compiled and read in decompiled source: `Core/GhControl`, that a slider rounds to its
decimals, that the Expression component is found by its type name, and that the generic undo record
restores a port's expression and its wires.

**Verify:**

1. **A slider rounds and says so:** `add type='slider' min=0 max=10 decimals=0 value='2.5'` replies
   `value: 3.0`, `requested: "2.5"` and a `note`, and the slider shows 3. `set value='7.7'` replies
   `value: "8"`, `requested: "7.7"` and a `note`, and the slider shows 8. `set value='4'` replies
   `value: "4"` with neither. `config value='5.6'` replies `value: 6.0` with both.
2. **Nothing changed, nothing to undo:** with the slider at 6, `set value='6.2'` replies
   `value: "6"`, `requested` and `note`, with no `undo` field. `config value='6.2'` does the same.
   Then right-click the slider, set Slider type to Integers, and `config decimals=1 value='7.4'`: the
   slider holds 7 and `note` says its type holds only whole numbers, not to raise `decimals`.
   On a new slider, `add` with `min=0 max=9.6 decimals=1 value='2.7'`, then `config decimals=0`:
   the reply gives `max: 10.0` and `value: 3.0`, and the slider shows the same after a solve.
3. **The other controls still set:** a panel, a toggle (`yes`) and a value list (an item's name in
   another case) each take `set`, reply with the text you sent, and come back with one Cmd+Z.
4. **Expression component:** `add type='Maths/Expression'` (use the spelling the error gives if it is
   refused), wire a slider at 3 into `x`. `set value='-x*2'` replies with that `value`; the component
   draws `-x*2` at a width that fits it, and after `recompute` it outputs -6. `get` replies
   `valueType: "expression"`, `value: "-x*2"`. One Cmd+Z brings back the previous formula with the
   wire still connected; Shift+Cmd+Z puts `-x*2` back.
5. **A formula that does not parse:** `set value='x*'` succeeds, and after `recompute`
   `gh_inspect(action='status')` lists the component with an error.
6. **Port expression on an input:** on a Circle component with a slider wired into `R`,
   `modifier param='R' expression='x*2'` replies `changed: ["expression"]`, `previous.expression: ""`
   and `modifiers.expression: "x*2"`; the port shows the expression tag and the radius doubles without
   touching the slider or calling `recompute`. One
   Cmd+Z removes it with the wire still connected and the radius back; redo restores both.
7. **Together with other modifiers:** on the same port, `modifier mapping='graft' expression='x+1'`
   is one undo step, and one Cmd+Z restores both. Then `expression=''` clears an expression, the tag
   goes, and `info` shows `expression: ""`.
8. **On an output and a free-floating param:** the same set, read, undo on a Number output (Addition's
   result may be generic and refuse; use Division's or any port whose `info` shows an `expression`
   field) and on a `Params/Number` object. Downstream values change and come back.
9. **Refused:** `modifier expression='x'` on a geometry port, on a Number Slider and on the
   Expression component's `x` port is refused, naming the supported types, and changes nothing.
   `mapping='graft'` in the same refused call is not applied either. `mapping='graft' expression=''`
   on the geometry port, already solved and wired, does graft it and downstream recomputes at once, and `expression=''` alone there replies `mode: "read"`.
