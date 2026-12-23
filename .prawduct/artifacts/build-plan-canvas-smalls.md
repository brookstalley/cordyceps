---
artifact: build-plan
version: 2
scope: canvas-smalls
branch: fix/canvas-smalls
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/data-model.md, .prawduct/artifacts/observability-strategy.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because most of them edit GhCanvasTool.cs, NodeRead.cs, LookupError.cs and the common errors guide; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — what a canvas reply says matches what the call did

Branch: `fix/canvas-smalls` (off `develop` at 15857f3). Issues #164 to #173 and three unfiled items.
Critic mode: one `cumulative` review at the end; the last chunk built is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing the issues. Each says where the defect is and when it is done.
  The three unfiled items were noticed during the merge of 2026-12-22; this plan is their record.
- **Product:** the callers are AI agents acting on replies with no person watching. Nearly every item is
  one broken promise in a different place: the reply, the help or the log says something that is not
  quite true, or one odd object hides the state of all the others.
- **The unfiled items, as requirements:**
  - U1. `list` and `find` leave out objects without a word. Say what is left out.
  - U2. A `moves` entry that is not an object answers `id_required`, which sends the agent to look for
    an id. The entry's own sentence must be the answer.
  - U3. `list category=` can compare a different tab from the one it prints, when an object's type is
    not installed. Compare the one it prints.
- **Architecture:** `src/Cordyceps/Core/Canvas/NodeRead.cs` stays the one catch around a read of a canvas
  object; `src/Cordyceps/Core/Canvas/LookupError.cs` stays the one writer of an object refusal's `code`;
  the gate in `src/Cordyceps/Core/GrasshopperContext.cs` stays the one way to the focused document. New
  decisions are host-free and tested.
- **Decisions the coordinator made** (inferred by the coordinator under the owner's 2026-12-22 ruling in
  `.prawduct/owner-rulings.md`; not the owner's words):
  1. A malformed `moves` entry has no code, exactly as a malformed `connections` entry has none, which an
     existing test pins. Why: a code marks a situation an agent recovers from by a different next call,
     and a malformed entry is a mistake in the request that its sentence explains. Whether malformed
     entries get a code product-wide is open, and belongs with the per-step errors of `batch` (#96).
  2. #166 changes two assignments in `src/Cordyceps/Core/SolverState.cs`, a file another delegate is
     editing, and nothing else there. Its tests are in a file of their own.
  3. #173 changes the type taken at the two gate calls in
     `src/Cordyceps/Tools/Unified/GhDocumentTool.Sweep.cs`, in a commit of their own, and nothing else
     there. Why: a second gate that answers in text only, kept for one caller, is the drift this plan removes.
- **Inferences made by the build delegate** under the same ruling, for the owner or the review to correct:
  4. #168: `modifier` reads and writes a slider's expression. Why: Grasshopper exposes it as a plain
     property that the slider's saved state includes, so undo covers it, and support is smaller than
     a refusal that explains itself. `get` and `config` keep reporting the result as `value`, and add
     `expression` and `sliderValue` when the slider has one, so the two numbers can be told apart.
  5. #171: a group is hidden when it lists Cordyceps's component or an object wired to it. A group that
     only holds such a group is not. Why: the outer group is the person's own, `group_move` already
     treats a hidden group inside a visible one that way, and nothing Cordyceps owns becomes reachable
     through it, because every action leaves infrastructure out of a group's members.
  6. #170: `isClean` is null, not true, when no overlap was found but some object's bounds could not be
     read. Why: a null is how the listings say "not known", and true would be a claim nobody checked.
  7. #172: once per object and place it throws from, for as long as that entry is still in the log. Why:
     the log holds 500 entries and can be cleared, and a failure logged once for all time could then
     never be diagnosed.
  8. #173: two codes, `pin_mismatch` for every refusal by the pin and `no_document` when no document or
     canvas is open. Why: one next step each. They carry no `candidates`: they are not about a name.
- **Out of scope:** the `batch` action and the sweep, which other delegates are building,
  except as decided above; codes for any other refusal (a busy host, an argument); how `bake` creates a layer that is missing.
- **Decisions made mid-build:** chunks 06 and 07 share one commit, because both change the same lines of
  `config`. A failure is logged again once its entry has left the log, by the observability goal that a
  failure can be diagnosed. Hidden objects are named in `unread`, as `group_list` already did.
- **Norm dispositions:** few tools, many actions: conforms (no new action). UI-thread access: conforms.
  `success` JSON, nothing thrown across the boundary: conforms. Documentation audit: conforms.
- **Level:** High for the rules, which are host-free and tested. The Grasshopper side is verified by
  reading the decompiled SDK only, until the live checks run.

## Status

- [ ] Chunk 01: validate, zoom and capture survive one bad object
- [ ] Chunk 02: a failing object is logged in full once
- [ ] Chunk 03: the document gate's refusals say what happened, as data
- [ ] Chunk 04: nothing focused is reported as nothing focused
- [ ] Chunk 05: a group is hidden by what it lists, not by its place
- [ ] Chunk 06: a slider's own expression
- [ ] Chunk 07: a bound that rounds to the one held changes nothing
- [ ] Chunk 08: bake uses the current layer, and says which
- [ ] Chunk 09: list and find say what they leave out
- [ ] Chunk 10: a malformed moves entry answers for itself
- [ ] Chunk 11: what saving does to the document's path

### Chunk 01: validate, zoom and capture survive one bad object

Closes #170.

- Today: one object that throws when asked for its bounds or name fails the whole call.
- Should: the object is named in `unread` with its error, and the rest are processed.
- new `src/Cordyceps/Core/Canvas/LayoutView.cs`: the overlaps and the extent, host-free, over bounds the
  tools read through `UnreadObjects`. `src/Cordyceps/Tools/Unified/GhCanvasTool.cs`,
  `src/Cordyceps/Tools/Unified/GhDocumentTool.Capture.cs`.

Done when: the replies are tested with a bounds and with a name that threw, and when nothing could be read.

### Chunk 02: a failing object is logged in full once

Closes #172.

- Today: every lookup by name writes the exception and stack of each object whose nickname throws.
- `src/Cordyceps/Core/Canvas/NodeRead.cs`, `src/Cordyceps/Core/LogBuffer.cs`, `src/Cordyceps/Core/ToolHelpers.cs`.

Done when: tested that a repeat is not logged, that another failure of the same object is, and that a
failure whose entry has left the log is logged again.

### Chunk 03: the document gate's refusals say what happened, as data

Closes #165 and #173.

- `src/Cordyceps/Core/DocumentPin.cs`: a never-saved document is not called one saved under a new name.
- The gate returns a `LookupError` where it returned a string, so every caller passes the code on.
- `.prawduct/artifacts/api-contract.md` and `src/Cordyceps/Knowledge/CommonErrorsGuide.md` list the codes.

Done when: the refusal's JSON is tested, and a test fails if either document lacks a code.

### Chunk 04: nothing focused is reported as nothing focused

Closes #166. `src/Cordyceps/Core/SolverState.cs`, two assignments.

Done when: tested after a heartbeat that saw no document, and after the focused one closed.

### Chunk 05: a group is hidden by what it lists, not by its place

Closes #171. `src/Cordyceps/Core/InfrastructureIds.cs`.

Done when: tested in both orders.

### Chunk 06: a slider's own expression

Closes #168.

- new `src/Cordyceps/Core/ParamExpression.cs`: the one place that knows which parameters have an
  expression. `src/Cordyceps/Tools/Unified/GhCanvasTool.Modifiers.cs`, `src/Cordyceps/Core/ToolHelpers.cs`,
  `src/Cordyceps/Tools/Unified/GhCanvasTool.Values.cs`, `src/Cordyceps/Core/SliderConfig.cs`.

Done when: the added fields are tested present and absent; the write is a live check.

### Chunk 07: a bound that rounds to the one held changes nothing

Closes #169. `src/Cordyceps/Core/SliderConfig.cs`, `src/Cordyceps/Core/GhControl.cs`,
`src/Cordyceps/Tools/Unified/GhCanvasTool.Values.cs`.

Done when: tested that repeating each setting changes nothing, and that each real change is seen.

### Chunk 08: bake uses the current layer, and says which

Closes #164. `src/Cordyceps/Tools/Unified/GhCanvasTool.cs`.

Done when: it builds, and the live check is written. It is all host calls.

### Chunk 09: list and find say what they leave out

U1 and U3. `src/Cordyceps/Core/Canvas/CanvasReader.cs`, `src/Cordyceps/Core/Canvas/CanvasSnapshot.cs`,
`src/Cordyceps/Core/Canvas/ListView.cs`.

Done when: both replies are tested with such an object, and the filter with a type that is not installed.

### Chunk 10: a malformed moves entry answers for itself

U2. `src/Cordyceps/Core/BulkEntries.cs`, `src/Cordyceps/Core/IdBatch.cs`,
`src/Cordyceps/Tools/Unified/GhCanvasTool.cs`.

Done when: the exact JSON is tested beside an entry that has no id, which still answers `id_required`.

### Chunk 11: what saving does to the document's path

Type: cumulative-final

Closes #167. Comments only: `src/Cordyceps/Core/GhArchiveSave.cs`, `src/Cordyceps.Tests/GhArchiveSaveTests.cs`.

Done when: they say what the decompiled `GH_Archive.WriteToFile` does.

## Held for the wave records commit

The coordinator decided on 2026-12-22 that a wave's plans hold their `CHANGELOG.md` and
`.prawduct/operator-verification.md` text here instead of writing it, because several pull requests
appending to those two files collide at every merge; one records commit adds them after the wave.

### CHANGELOG, under Added

- **A call refused because of the document has a `code`** - A refusal by the document pin replies `code: "pin_mismatch"`, and a call made with no Grasshopper document or canvas open `code: "no_document"`, beside the same `error` sentence as before. Neither has `candidates`. Both are in the common errors guide ([#173](https://github.com/brookstalley/cordyceps/issues/173)).
- **`gh_canvas(action='modifier')` reads, sets and clears a Number Slider's own expression** - It used to answer that a slider does not support one, while `get` returned the expression's result. `info` shows it among the slider's `modifiers`, and `get` and `config` add `expression` and `sliderValue` (the number the slider is set to) when there is one; `value` is still the result ([#168](https://github.com/brookstalley/cordyceps/issues/168)).
- **`gh_canvas` `list` and `find` say what they leave out** - An object the document holds but does not show on the canvas, which an undo can leave behind, is named in `unread`. The help now says that Cordyceps's own component, what is wired to it and the groups listing them are never listed.

### CHANGELOG, under Changed

- **Breaking: `bake` without `layer` uses the current layer** - It used the first layer in the Rhino document and answered `layer: "Default"` whatever that layer was called. `layer` in the reply is now the full path of the layer used, and a named layer that Rhino cannot create is an error with nothing baked ([#164](https://github.com/brookstalley/cordyceps/issues/164)).
- **Breaking: `validate`'s `isClean` can be null** - It is null when no overlap was found but some object's bounds could not be read. Null means not known, which is not the same as clean. A `name` in `overlaps` is null when the object threw when asked for it ([#170](https://github.com/brookstalley/cordyceps/issues/170)).
- **Breaking: a `moves` entry that is not an object has no `code`** - It answered `id_required`, which is about a missing id. It now answers `Invalid entry: moves[i] must be an object …` alone, as a malformed `connections` entry does.
- **Breaking: `list category=` compares the `category` it prints** - An object whose own type is not installed is printed under the tab of an installed type with the same name, but was compared by the tab it gives itself (`Params` for a parameter). It is now found by the tab it is printed under, and no longer by the other.
- **Breaking: `modifier` with `expression=''` on a Number Slider clears its expression** - It did nothing there, because sliders were taken to have none ([#168](https://github.com/brookstalley/cordyceps/issues/168)).

### CHANGELOG, under Fixed

- **One object that throws no longer fails `validate`, `zoom` or `capture_canvas`** - The others are processed and the object is named in `unread` with its error. `zoom` also no longer fails on an object that has no place on the canvas ([#170](https://github.com/brookstalley/cordyceps/issues/170)).
- **The log holds a failing object's exception once** - Every lookup by name wrote it again, stack and all, and pushed other entries out. It is written again once its entry has left the log ([#172](https://github.com/brookstalley/cordyceps/issues/172)).
- **A pin refusal no longer says a never-saved document may be the pinned one saved under a new name** - It is most likely a new document made from the same template, and the refusal says so ([#165](https://github.com/brookstalley/cordyceps/issues/165)).
- **With no document focused, the status no longer names the solving document as focused** ([#166](https://github.com/brookstalley/cordyceps/issues/166)).
- **A group around the group that holds Cordyceps's component is always listed** - Whether it was depended on the order of the groups in the document ([#171](https://github.com/brookstalley/cordyceps/issues/171)).
- **`config` with a bound that rounds to the one the slider has records no undo step** ([#169](https://github.com/brookstalley/cordyceps/issues/169)).
- **`gh_document(action='save')`'s help says it writes a copy** - The open document keeps its own file ([#167](https://github.com/brookstalley/cordyceps/issues/167)).

### Operator verification

## VRF-NNN — canvas-smalls Chunks 01–11 — bake's layer, a slider's expression, and what a reply says about odd states

**Status:** pending
**Added:** 2026-12-22 (canvas-smalls)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a throwaway definition saved
to disk, holding a Circle, a Number Slider (0 to 10, one decimal) and the Cordyceps component.

**Why this needs a human:** the rules and reply shapes are tested without Rhino. What Rhino's layer table,
Grasshopper's slider and its undo do was read in the decompiled SDK and not run.

**Verify:**

1. **Bake, no layer (#164):** in Rhino, make `Walls::Inner` and set it current.
   `gh_canvas(action='bake', id='<circle>')` replies `layer: "Walls::Inner"`, and the circle is on it.
   With `layer='Baked'` (not there yet) it creates that layer and replies `Baked`. The current layer is unchanged.
2. **Slider expression (#168):** set the slider to 5.
   `gh_canvas(action='modifier', id='<slider>', expression='x*2')` succeeds with one `undo`. The slider
   shows the expression in its right-click menu and outputs 10. `get` and `config` with `decimals=1`
   reply `value` 10, `expression: "x*2"`, `sliderValue` 5; `info` has it under `modifiers`. Ctrl+Z removes
   it and the output is 5 again. Set it again, then `expression=''` clears it.
3. **A bound that rounds (#169):** `config` with `max=10.04` replies `max: 10` and no `undo`, and Ctrl+Z
   undoes the step before it. `max=12` has an `undo`, and Ctrl+Z restores 10. On a slider of type Even
   from 2 to 4, `max=2` has no `undo`, and nor has it on one of type Integer from 2 to 3.
4. **Nested groups (#171):** group the Cordyceps component alone, then group that group with the Circle.
   `group_list` shows the outer group and not the inner. Remake them in the other order, the outer group
   first: the same.
5. **Pin (#165, #173):** with a Grasshopper template file set, save and pin a document made from it, close it
   and make a new one. Any `gh_canvas` call answers `code: "pin_mismatch"`, and `error` says it was never
   saved and is most likely a new document from the same template. Clear the pin, close every document:
   if a client still answers, `gh_canvas(action='list')` has `code: "no_document"`.
6. **Save (#167):** `gh_document(action='save')` to a new path; `info` still shows the document's own
   `filePath`, and Ctrl+S writes to that file.
7. **A throwing object (#170, #172), if a plugin that throws is at hand; otherwise record it as not run:**
   `validate`, `zoom` and `capture_canvas` succeed and name it in `unread`. Run `find` three times: the
   log has its exception once. Clear the log and run `find` again: it is there again.
8. **Nothing focused (#166), if it can be arranged:** start a long solve, close every tab but keep the
   client connected. `gh_inspect(action='connection')` names no focused document.
