---
schema: 1
type: fix
scope: canvas-smalls
date: 2026-12-22
title: canvas replies, help and logs say what the call did
closes: [brookstalley/cordyceps#164, brookstalley/cordyceps#165, brookstalley/cordyceps#166, brookstalley/cordyceps#167, brookstalley/cordyceps#168, brookstalley/cordyceps#169, brookstalley/cordyceps#170, brookstalley/cordyceps#171, brookstalley/cordyceps#172, brookstalley/cordyceps#173]
---
**Why:** an agent acts on a reply with no person watching. In thirteen small places the reply, the help
or the log said something not quite true, or one odd object hid the state of all the others. Ten are
issues; three were noticed while the wave of 2026-12-22 was merged, and the plan is their record.

### Chunk 01: validate, zoom and capture survive one bad object
**Breaking.** An object that threw when asked for its bounds or name failed the whole call. The others are now
processed and it is named in `unread` (`Core/Canvas/LayoutView.cs`, `LayoutViewTests`). `isClean` is
null when no overlap was found but some bounds could not be read. `zoom` also fell over an object
with no canvas attributes, because it alone walked the raw document; it now reads what the canvas shows.

### Chunk 02: a failing object is logged in full once
Every lookup by name wrote the exception and stack of each object whose nickname throws. A failure is
now written once for as long as its entry is in the log (`LoggedFailures`), and again after that, so
the log can always explain it. A failure is an object, an exception type and the place it was thrown.

### Chunk 03: the document gate's refusals say what happened, as data
The gate returned a string, so no caller could add a code. It returns a `LookupError`, and the reply
has `code`: `pin_mismatch` or `no_document`. A never-saved document in the pinned one's place is
described as a new one from the same template, not as one saved under a new name. A test fails when
either code is missing from the contract, the errors guide or the server instructions.

### Chunk 04: nothing focused is reported as nothing focused
The solving document stood in for the focused one whenever the focused name was null. It does so now
only before the first heartbeat, when nothing else is known.

### Chunk 05: a group is hidden by what it lists, not by its place
Whether a group around a hidden group was hidden depended on which came first in the document. A group
is hidden when it lists Cordyceps's component or an object wired to it. A group around that one is a
person's own and stays visible.

### Chunk 06: a slider's own expression
`modifier` said a slider cannot have an expression, while `get` returned the result of one. Grasshopper
gives sliders the property outside its expression-parameter interface; `Core/ParamExpression.cs` is now
the one place that knows both. `get` and `config` add `expression` and `sliderValue`.
**Breaking.** `expression=''` on a slider did nothing; it now clears the slider's expression, as on any
other param that has one. The refusal on other types names the slider among those that take a formula.

### Chunk 07: a bound that rounds to the one held changes nothing
`config` compared a bound as asked with the bound held, so `max=10.04` on a slider with one decimal
recorded an undo step that did nothing. It now compares what the slider would hold.

### Chunk 08: bake uses the current layer, and says which
**Breaking.** Without `layer`, `bake` used the first layer of the table and answered `Default` whatever
that layer was called. A layer Rhino could not create went on as layer -1; it is now an error.

### Chunk 09: list and find say what they leave out
Objects the document holds but does not show are named in `unread`, as `group_list` does. The help says
that Cordyceps's own objects are left out.
**Breaking: a requirement changed.** `list category=` compares the tab it prints. The old rule, which was
deliberate, never compared a tab taken from an installed type that only shares the object's name, so such
an object was printed under one tab and found under another. The new rule is tested for every source the
printed tab can come from (`List_ComparesTheTabItPrints_WhereverThatComesFrom`).
Removed with the old rule: `ListedType.FilterCategory`, and the `, filter X` half of the expected
text in `ListedType_TakesTheInstalledType_ThenOneOfTheSameName_ThenTheObjectsOwnWord` and
`ListedType_OfAParameterObject_FallsBackToParams_WhateverItSaysOfItself`. The half about what is printed
is unchanged.

### Chunk 10: a malformed moves entry answers for itself
An entry of `moves` that is not an object was looked up first, and answered `id_required`. It now
answers with its own sentence and no code, exactly as in `connections`.

### Chunk 11: what saving does to the document's path
Comments and help only. `save` writes a copy; the open document keeps its own path.

**Decisions** (the first two inferred by the coordinator under the owner's 2026-12-22 ruling, the rest
made by the build delegate under the same ruling; reasons in the plan's Goals): malformed entries have no
code; the two-line exception for `SolverState.cs`; sliders are supported by `modifier` rather than
refused; an outer group is visible; `isClean` can be null; the log repeats a failure once its entry is
gone; two document codes, without `candidates`.

**Verification:** the rules are unit-tested and the Release build has no warnings. The Grasshopper and
Rhino halves were read in the decompiled SDK, not run; the live check is held in the plan ("Held for the
wave records commit") with the `CHANGELOG.md` entries.

## Consumer note
Breaking: `gh_canvas(action='bake')` without `layer` puts objects on the Rhino document's current layer,
not on the first layer, and `layer` in the reply is the full path of the layer used. A layer that cannot
be created is an error. Breaking: `gh_canvas(action='validate')` `isClean` can be null, when an object's
bounds could not be read; that means not known, not clean. A `name` in `overlaps` can be null too. `validate`, `zoom` and `capture_canvas` can have `unread`.
Breaking: `gh_canvas(action='list', category=…)` compares the `category` it prints; an object whose type is
not installed could match another tab before. A refusal by the document pin has `code: "pin_mismatch"`, and
one because no document or canvas is open `code: "no_document"`; neither has `candidates`. Breaking: an entry of
`moves` that is not an object no longer has `code: "id_required"` or `candidates`. `gh_canvas(action='modifier')`
reads and sets a Number Slider's expression (breaking: `expression=''` there did nothing and now clears it), `info` shows it, and `get` and `config` add `expression` and
`sliderValue` on a slider that has one. `config` returns no `undo` when every setting rounds to the one
held. `list` and `find` can have `unread` naming objects that are in the document but not on the canvas.
With no document focused, the status block has no document while another one solves. A group that
holds only a group with Cordyceps's component in it is always listed.
