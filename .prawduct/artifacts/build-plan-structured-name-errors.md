---
artifact: build-plan
version: 2
scope: structured-name-errors
branch: feature/structured-name-errors
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/data-model.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because every chunk edits the resolver's callers in ToolHelpers.cs and the Gh tool files; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — a refused name says what it could have meant, as data

Branch: `feature/structured-name-errors` (off `develop` at 2e72501). Two parts, in order: #101
(Chunks 01-03), then the second half of #99 (Chunks 04-08).
Critic mode: one `cumulative` review at the end; the last chunk built is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing #101 and #99. Both say what success is and what is out of scope.
- **Product:** the callers are AI agents, and they recover from a failed call by reading the reply.
  The resolver already knows whether a name matched nothing or several objects, and which. That
  goes into the reply as fields beside the sentence, which stays word for word. `batch` (#96) depends on it:
  a batch can only say which step failed, and why, if a single call already does.
- **The bar is consistency:** every place an object or group name is resolved gives the same fields
  with the same meaning, each entry of a per-id reply included.
- **Architecture:** the resolver decides the code and the candidates where it decides the text, so the
  three cannot disagree. One type carries them to the reply and one method writes them. Tool files
  only pass it on. Views are host-free projections of `src/Cordyceps/Core/Canvas/CanvasSnapshot.cs`.
- **What replies emit today** (grep for `code` at 2e72501): only
  `src/Cordyceps/Core/Naming/TypeNameRule.cs` writes one (`ambiguous_name`, `unknown_type`,
  `unknown_category`, `guid_not_installed`, `type_required`, `not_instantiated`). The document pin's
  refusal and the refusal of a doubtful nickname are sentences without a code.
- **Inferences** (inferred by the coordinator under the owner's 2026-12-22 ruling,
  `.prawduct/owner-rulings.md`; none is the owner's words):
  1. Codes reuse the spelling `add` uses for component types: `ambiguous_name`. New ones are
     `unknown_object` and `default_nickname`. Why: one vocabulary for the whole product.
  2. In a per-id reply the fields go on each entry. Why: entries fail for different reasons.
- **Inferences made by the build delegate** under the same ruling, for the owner or the review to correct:
  3. Four more codes, because the resolver refuses for more reasons than three: `uncertain_nickname`
     (a call that removes something was given a nickname while another object's cannot be read),
     `wrong_kind` (a group where the action takes objects, or the reverse), `id_required` (empty text,
     after `type_required`), and `unresolved_ids` (Inference 7).
  4. `ambiguous_name` also covers a shared GUID prefix, and text that is one object's nickname and
     another's prefix. Why: the caller's next step is the same, to pass one candidate's id. Several
     objects sharing a default nickname, in a call that removes something, are `default_nickname`,
     as the sentence says: renaming all but one would not make that name work.
  5. A candidate is `{id, nickname, type}`. `id` is the full GUID, though the sentence prints a short
     one. Why: a full GUID cannot become ambiguous before the next call, and it is the form every
     other reply uses, so it can be compared. `nickname` is null when the object threw when asked,
     which is the only honest thing to say of it; `type` is the type's name (`Number Slider`, `Group`).
  6. Every candidate is one the refused action would accept: an action that takes no groups offers
     none, and a group action offers only groups. Why: a candidate is there to be passed back. So
     `candidates` can hold fewer objects than the sentence names, or none. For `unknown_object` it
     holds the objects with the suggested name, a group carrying that exact name where the action
     takes groups, and objects whose nickname could not be read. For `uncertain_nickname` the one
     object known to carry the name comes first, then those that may. At most 10 are listed, as in the
     sentence, and `candidatesOmitted` counts the rest.
  7. A call that resolves a list and does nothing unless all of it resolves (`group_create`,
     `group_add`, `group_remove`, `outline group=[…]`) answers `code: unresolved_ids` with
     `unresolved: [{index, id, error, code, candidates}]`. `tree`, whose `errors` are sentences, gains the
     same `unresolved`. Why: one code cannot describe several failures.
  8. `code` classifies the `error` beside it. A reply whose top-level `error` only counts failed
     entries (`preview`, `enable`), or that has none (`delete ids`, `move`), has codes on its entries only.
  9. `gh_wire` adds `argument` (`sourceId` or `targetId`). Why: it is the one tool that takes two
     object names in one call or entry, and the candidates are no use without knowing which to replace.
- **Tradeoff accepted:** a type error lists `matches` or `suggestions`, each with a `use` spelling, and
  an object error lists `candidates`, each with an `id`. They share codes, not lists, because a type is
  passed back as a spelling and an object as an id. Revisit if a caller has to handle both blindly.
- **Out of scope:** the rules of resolution (#101 says so); codes for refusals that are not about the
  name of a canvas object: ports, component capabilities, the document pin, invalid arguments. The
  document tool resolves no object names. New fields or formats for the listing actions (#99 says so),
  except what the three defects below need. `find` and `validate` unless the move makes them nearly free.
- **Norm dispositions:** few tools, many actions: conforms (no new action). UI-thread access: conforms
  (no new entry point). `success` JSON, nothing thrown across the boundary: conforms. Documentation
  audit: conforms.
- **Level:** High for the rules, which are host-free and tested. The Grasshopper side is verified by
  reading only until the live check runs.

## Status

- [ ] Chunk 01: a refused name carries a code and candidates
- [ ] Chunk 02: entries of a list carry them too
- [ ] Chunk 03: one written vocabulary, and three help texts that were short
- [ ] Chunk 04: gh_wire list reads the snapshot
- [ ] Chunk 05: gh_wire list says when it left out a wire
- [ ] Chunk 06: group_list reads the snapshot
- [ ] Chunk 07: group_list names stale members
- [ ] Chunk 08: list and find read the snapshot

### Chunk 01: a refused name carries a code and candidates

Part of #101.

- Today: a name that matches nothing or several objects comes back as a sentence.
- Should: the same sentence, with `code` and `candidates` (Inferences 1, 3-6, 9), for every action
  that takes one object or group, the refusal of a call that would remove ports included.
- new `src/Cordyceps/Core/Canvas/LookupError.cs`: the message, code and candidates, and how they are
  written. `src/Cordyceps/Core/Canvas/ObjectResolver.cs` decides them.
  `src/Cordyceps/Core/ToolHelpers.cs` returns that type where it returned a string, so the compiler
  finds every caller. `src/Cordyceps/Core/ResponseHelpers.cs` writes the reply.
  `src/Cordyceps/Core/Canvas/TraceView.cs`, `src/Cordyceps/Core/Canvas/OutlineRequest.cs` and the Gh
  tool files pass it on.

Done when: each way the resolver fails has a test of its code and candidates, in both scopes and
intents where they differ; each full message pinned before this chunk is unchanged; no caller turns
the type back into a string and answers with that alone (grep in the report).

### Chunk 02: entries of a list carry them too

Closes #101's bulk half.

- Today: `results` entries, member arrays, `outline group=[…]` and `tree` carry sentences.
- Should: Inferences 2, 7 and 8. An entry that failed for another reason gains nothing.
- `src/Cordyceps/Core/IdBatch.cs`, `src/Cordyceps/Core/GroupRemove.cs`,
  `src/Cordyceps/Core/BulkEntries.cs`, `src/Cordyceps/Core/Canvas/OutlineRequest.cs`,
  `src/Cordyceps/Tools/Unified/GhInspectTool.Tree.cs`, `src/Cordyceps/Tools/Unified/GhWireTool.cs`.
- `src/Cordyceps/Core/BulkOutcome.cs` is not changed: its actions take Rhino object GUIDs only, so an id
  either exists or is in `notFound`, and there is never a candidate to offer.

Done when: the exact JSON of an entry is tested with and without the fields, for each entry shape.

### Chunk 03: one written vocabulary, and three help texts that were short

Completes #101.

- `.prawduct/artifacts/api-contract.md` holds the table of every code and the shape of a candidate, and
  no longer says there are no codes for names; its Inputs section says that JSON `null` counts as
  omitted. `src/Cordyceps/Knowledge/CommonErrorsGuide.md` gives each code, its cause and its fix. The
  help of the three tools that take object names, and one line of the server instructions, point there.
- The `delete` help and the server instructions name the refusal of a doubtful nickname. The
  `group_move` help says that Cordyceps's own objects are not named.

Done when: a test fails if a code any reply can emit is missing from the contract or the guide.

### Chunk 04: gh_wire list reads the snapshot

Part of #99.

- `src/Cordyceps/Core/Canvas/CanvasSnapshot.cs` gains a third detail, `Listing`, between `Names` and
  `Full`, and `src/Cordyceps/Core/Canvas/CanvasReader.cs` reads it. It guards each part of an object
  separately. Why not `Full`: there, one member that throws costs an object everything, wires
  included, and `gh_wire list` today loses only the wire or the name that threw. `Full` also reads
  values, messages and data counts that no listing prints.
- new `src/Cordyceps/Core/Canvas/WireListView.cs` is the reply, host-free. It changes in one case: a
  wire into an object the document holds but does not show (no attributes) is not listed, as `list`
  does not list that object.

Done when: the reply for components, parameter objects, a filter and an unreadable object is pinned as
exact JSON, matching what the code it replaces wrote.

### Chunk 05: gh_wire list says when it left out a wire

- Today: a wire whose source has no owner is skipped without a word.
- Should: `unread` says how many wires were left out, into which object, and why. That includes a wire
  whose source is not an output of its owner, which was listed as if it were sound.

Done when: tested with and without such a wire, and beside an object that threw.

### Chunk 06: group_list reads the snapshot

- new `src/Cordyceps/Core/Canvas/GroupListView.cs`. The snapshot gains a group's colour, bounds and
  listed ids. The reply does not change.
- Today a member that throws when its bounds are asked for fails the whole call. The group is now
  listed with `bounds` null and named in `unread`.

Done when: the reply is pinned as exact JSON, and tested for a group whose bounds threw.

### Chunk 07: group_list names stale members

- Today: `memberIds` mixes ids that are on the canvas with ids that are not.
- Should: a group that lists any has `notOnCanvas`, the name `group_remove` gives them. `memberIds` and
  `memberCount` stay as they are.

Done when: tested with and without a stale id.

### Chunk 08: list and find read the snapshot

- new `src/Cordyceps/Core/Canvas/ListView.cs`. The snapshot gains the .NET type name, the tab and panel
  as `list` prints them, port and recipient counts, and document order across objects and groups. The
  reply does not change.
- Today an object that throws fails the whole call. It is now listed with null for what it did not
  give, and named in `unread`. Under a filter it is kept when what the filter compares is unknown, as
  `status` does.
- `find` prints the same entries, so it moves with it. An object whose nickname threw is named in
  `unread`, not among the matches. `validate` compares positions and sizes, shares nothing here, and
  still fails whole.

Done when: the reply for each kind of object, and each filter, is pinned as exact JSON, and tested for an
object that threw.

## Decided while building

- The plan had a ninth chunk for the object that throws. The guard is in the read, so neither move could
  land without it; it is part of Chunks 06 and 08, each with its own tests.
- `list` compared its `category` filter with a different category than it prints, when an object's type
  is not installed. That is kept as it was (`ListedType.FilterCategory`) because #99 says the replies do not change.
