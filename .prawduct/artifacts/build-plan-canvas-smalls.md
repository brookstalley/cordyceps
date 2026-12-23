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

- [x] Chunk 01: validate, zoom and capture survive one bad object
- [x] Chunk 02: a failing object is logged in full once
- [x] Chunk 03: the document gate's refusals say what happened, as data
- [x] Chunk 04: nothing focused is reported as nothing focused
- [x] Chunk 05: a group is hidden by what it lists, not by its place
- [x] Chunk 06: a slider's own expression
- [x] Chunk 07: a bound that rounds to the one held changes nothing
- [x] Chunk 08: bake uses the current layer, and says which
- [x] Chunk 09: list and find say what they leave out
- [x] Chunk 10: a malformed moves entry answers for itself
- [x] Chunk 11: what saving does to the document's path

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

Applied on 2026-12-22 in the records commit `records-sweep-2`: the bullets are in `CHANGELOG.md`
under `[Unreleased]`, and the live check is VRF-044 in `.prawduct/operator-verification.md`.
Corrected against the merged code: "with nothing focused, the status names no document" is marked
Breaking, under Changed; the slider-expression, rounding-bound, `list`/`find` `unread`,
document-code and throwing-object bullets are merged with the tracks that describe the same
behaviour; `zoom` survives a throwing object only without an `id` (bullet and step 7); `bake`
creates a missing top-level layer and refuses a nested path it cannot create. Left out, because no
release had what they changed: the `moves` entry's `code`, `expression=''` on a slider, and the
pin's never-saved wording. Do not apply it again.
