---
schema: 1
type: feature
scope: expressions
date: 2026-12-22
title: gh_canvas reads and writes expressions, and a slider reply says what the slider holds
closes: [brookstalley/cordyceps#85, brookstalley/cordyceps#133]
---
**Why:** people write small bits of math as an Expression component's formula or as an expression on
a port. Agents could see neither, so a rebuilt definition replaced them with other components and no
longer matched the original (#85, from an outside contributor). A slider `set` replied with the
number it was sent while the slider held another (#133). A batch action and a sweep action are coming
that each set a control and put it back, and the code for that was inside one action.

### Chunk 01: one control-value helper
`Core/ControlChange` holds the rules for setting a panel, slider, toggle or value list, host-free:
read the text, change nothing when the control already holds it, return what it holds after the
write, and make a change back to the current state. `Core/GhControl` is the Grasshopper adapter.
`ActionSet` uses them; no reply changed.

### Chunk 02: a slider reply says what is stored
`set`, `config` and `add` read the slider back. `SliderConfig.AddAdjustment` writes `requested` and
`note` when the stored number is not the one asked for; the note depends on the slider's type, because
Integer, Even and Odd sliders ignore their decimal places. Grasshopper's source, in both the referenced
package and the installed Rhino, rounds to the slider's decimals and then clamps to its range. A
value that rounds to the one already held records no undo step.

### Chunk 03: expressions
`get` and `set` take an Expression component, reached by type name (`Core/ExpressionComponent`)
because its assembly is not referenced. `modifier` takes `expression`, and `modifiers` reports it. No
new undo kind: the generic record archives the port, its expression and its wires.

### Fixed in review
- `config` and `add` fit a slider's bounds and value to its new range and precision before replying;
  Grasshopper does it only at the next solve.
- A change to a port's settings expires the port, not only its component, in the edit journal. A
  component reuses the data its inputs hold, so an expression or a graft on a solved input waited for
  an upstream change.
- The argument binder reads a JSON null as an argument left out, on every tool. It was the text
  "null", which `expression` would have stored.

**Decisions**, inferred by the coordinator under the owner's 2026-12-22 ruling: the API is the one
#85 proposed; a formula on a param type without expressions is refused, naming those that have them,
while `''` there does nothing; a formula
that does not parse is not reported by the write. The delegate's own inferences: `requested` and
`note` as the shape for an adjusted value; `set` keeps `value` as text; `expression` works on outputs
too, because Grasshopper evaluates and offers it there; an `expression` of only spaces is refused; a
slider value that rounds to the one already held records no undo step, so the reply has no `undo`, as
for any other call that changes nothing; a difference within a double's rounding error
(0.30000000000000004 stored as 0.3) gets no `requested` or `note`.

**Verification:** the rules and every reply shape are unit-tested. The Grasshopper halves need a
running Rhino; their live checks are in the build plan's "Held for the wave records commit".

## Consumer note
Nothing is breaking. Who reads what:
- `set` on a slider: `value` is still text, but it is now the stored number in plain form, so `2.50`
  returns `2.5`. A caller that compared `value` with what it sent should look for `requested` instead:
  it is present, with `note`, only when the slider holds a different number.
- `config` on a slider and `add` of a slider with a `value` carry the same two fields under the same
  condition; `add` also gains `value`, a number.
- `modifiers` gains `expression` on Number, Integer, Point, Vector and Complex params: `""` means
  none, an absent field means the type cannot have one. Pass the reported text back to `modifier`.
- `modifier`: `expression=''` clears. A client that sends `""` for every unset argument would clear a
  port's expression; it should leave the argument out. On a type without expressions `''` does nothing.
- `get` on an Expression component answers `valueType: "expression"`; it was `unknown` with a null
  `value`.
- An argument sent as JSON `null` is treated as omitted by every tool; it was the text `null`, or an
  error for a number or a boolean.
