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
     `wrong_kind` (a group where the action takes only components and parameters, or an object where it
     takes a group, whether the text is a name or an id, because the next step is the same),
     `id_required` (empty text, after `type_required`), and `unresolved_ids` (Inference 7).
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
     `group_add`, `group_remove`, `outline group=[…]`, `sweep read=[…]`) answers `code: unresolved_ids` with
     `unresolved: [{index, id, error, code, candidates}]`. `tree`, whose `errors` are sentences, gains the
     same `unresolved`. Why: one code cannot describe several failures.
  8. `code` classifies the `error` beside it. A reply whose top-level `error` only counts failed
     entries (`preview`, `enable`), or that has none (`delete ids`, `move`), has codes on its entries only.
  9. `gh_wire` adds `argument` (`sourceId` or `targetId`), and `gh_document sweep` too (`control` or
     `read`). Why: they are the tools that take object names in two arguments of one call or entry, and the candidates are no use without knowing which to replace.
- **Tradeoff accepted:** a type error lists `matches` or `suggestions`, each with a `use` spelling, and
  an object error lists `candidates`, each with an `id`. They share codes, not lists, because a type is
  passed back as a spelling and an object as an id. Revisit if a caller has to handle both blindly.
- **Out of scope:** the rules of resolution (#101 says so); codes for refusals that are not about the
  name of a canvas object: ports, component capabilities, the document pin, invalid arguments. The
  document tool resolves object names only in `sweep`, which merged while this was in review and has the
  fields; its other actions take a document's id. New fields or formats for the listing actions (#99 says so),
  except what the three defects below need. `validate`, which still fails whole on an object that throws.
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
exact JSON, matching what the code it replaces wrote; a wire into such an object is counted in `unread`.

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

Type: cumulative-final

Closes #99.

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
- A document can hold an object it does not show (no attributes, or not reporting itself as in the
  document; an undo can leave one). It can be a person's object, not only Cordyceps's own. `list` and
  `find` already left those out. `group_list` and `gh_wire list` showed them and now do not, because the
  snapshot does not, so both say so in `unread`: the wires into each, and each group, by id.
- `info` takes an object's tab and panel from the same rule as `list` and `find` (`ListedType.Of`), where
  it had a second copy of it. Its reply does not change.
- `preview` and `enable`, given neither `id` nor `ids`, answer `id_required` as `delete` does. An
  argument an action always needs, left out altogether, is refused before any lookup with `required` and
  no code: that is an argument error, the same for every parameter.
- `gh_wire list` named a source that threw by the source port's id. It now counts it with the wires it
  could not trace and gives the object the wire goes into, because that is the one a caller can look at.
- `group_move`, given no id, and `delete`, given neither `id` nor `ids`, answer `id_required`. The
  refusals of `move` and `connect` that ask for one of two forms of call have no code: what is missing
  may not be a name.

## Held for the wave records commit

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because several PRs appending to those two files at once
collide at merge; the coordinator applies the entries below in one records commit after the wave
merges.

### For `CHANGELOG.md`, under `[Unreleased]`

Added:

- **A refused object name says what it could have meant, as data** - Beside the unchanged `error` sentence, a name or id that does not resolve now replies `code` (`ambiguous_name`, `unknown_object`, `default_nickname`, `uncertain_nickname`, `wrong_kind`, `id_required`) and `candidates: [{id, nickname, type}]`, the objects the action would accept instead, best first, at most 10 (`candidatesOmitted` counts the rest). `gh_wire` adds `argument` to say which end was refused, and `gh_document sweep` to say whether `control` or `read` was. In a per-id reply the fields are on each failed entry. A list that must resolve whole (`group_create`, `group_add`, `group_remove`, `outline group=[…]`, `sweep read=[…]`) answers `unresolved_ids` with `unresolved: [{index, id, error, code, candidates}]`, and `gh_inspect tree` has the same `unresolved` beside its `errors`. Every code is in the common errors guide ([#101](https://github.com/brookstalley/cordyceps/issues/101)).
- **`group_list` says which members are gone** - Grasshopper keeps a deleted object's id in its group. A group that lists any now has `notOnCanvas`, as `group_remove` calls them; `memberIds` and `memberCount` are unchanged ([#99](https://github.com/brookstalley/cordyceps/issues/99)).

Changed:

- **Breaking: `gh_canvas` `list`, `find` and `group_list` no longer fail when one object throws** - They answer for everything else and name the object in `unread`. In `list` and `find` its entry has null for what it did not give, and `list` keeps it under a filter it cannot be judged by; in `group_list` its group has null `bounds`. A caller that read every field as present must allow for null when `unread` is there ([#99](https://github.com/brookstalley/cordyceps/issues/99)).

- **Breaking: `gh_wire list` and `group_list` no longer list what is not on the canvas** - A wire from something that is no longer an output of its owner, a wire to or from an object the document holds but does not show, and a group it does not show (an undo can leave either) were listed as if they were sound. They are now left out, as `list` always left out such objects, and `unread` names each one ([#99](https://github.com/brookstalley/cordyceps/issues/99)).

Fixed:

- **`gh_wire list` says when it leaves out a wire** - A wire whose source has no owner was skipped without a word. `unread` now counts such wires and gives the object each goes into and why ([#99](https://github.com/brookstalley/cordyceps/issues/99)).

### For `.prawduct/operator-verification.md`

## VRF-NNN — structured-name-errors Chunks 01–08 — codes and candidates on a refused name; the listings read the snapshot

**Status:** pending
**Added:** 2026-12-22 (structured-name-errors)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a definition with the
Cordyceps component and: two unrenamed Point parameters, a slider with the nickname `COUNT` wired into
an Addition, a group `POSTS` holding the slider and the Addition, and a scribble.

**Why this needs a human:** what a refusal and a listing say is unit-tested host-free. Which refusal
each tool action passes on, and how the reader fills the snapshot from live Grasshopper objects, are
host code that has only been compiled.

**Verify:**

1. **Before installing this build**, on the same definition, save the replies of `gh_canvas(action='list')`,
   `gh_canvas(action='list', category='Params')`, `gh_canvas(action='list', group='POSTS')`,
   `gh_canvas(action='find', nickname='COUNT', exact=true)`, `gh_canvas(action='group_list')`,
   `gh_wire(action='list')`, `gh_wire(action='list', id='COUNT')` and `gh_canvas(action='info', id='COUNT')`.
   Repeat them on this build:
   each is identical, apart from `status`.
2. **One name:** `gh_canvas(action='info', id='Pt')` fails with the sentence it always gave, plus
   `code: ambiguous_name` and two `candidates`. Pass one's `id` to `info`: it works.
3. **A removal:** `gh_canvas(action='delete', id='A+B')` (the Addition's nickname, never renamed) deletes nothing:
   `code: default_nickname`, one candidate.
4. **A wire's end:** `gh_wire(action='connect', sourceId='COUNT', targetId='nope')` has
   `code: unknown_object`, `argument: targetId`.
5. **Lists:** `gh_canvas(action='enable', ids='["COUNT","Pt"]', enabled=true)` succeeds for the slider and has
   the fields on the second entry. `gh_canvas(action='group_create', ids='["COUNT","Pt"]')` creates nothing and has
   `code: unresolved_ids` with one `unresolved` entry, `index: 1`.
   `gh_inspect(action='tree', ids='["COUNT","Pt"]')` returns the slider's tree and `unresolved`.
   `gh_document(action='sweep', control='nope', values='[1]', read='["COUNT"]')` has `code: unknown_object`
   and `argument: control`; with `control='COUNT'` and `read='["Pt"]'` it has `code: unresolved_ids` and
   `argument: read`. Neither changes the slider.
6. **A group where a component belongs:** `gh_canvas(action='get', id='POSTS')` and
   `gh_canvas(action='get', id='<id of POSTS>')` both have `code: wrong_kind` and `candidates: []`.
   `gh_canvas(action='info', id='POSTS')` has `code: unknown_object` and the group as its one candidate.
7. **A stale member:** delete the Addition by its id, then `group_list`: `POSTS` has the id in both
   `memberIds` and `notOnCanvas`. Undo in Grasshopper, and `notOnCanvas` is gone.
8. **An object that throws (only if one is at hand):** a plugin component that throws from a member
   Grasshopper itself does not call while drawing. A script component will not do: an exception in its
   code is an ordinary runtime error and appears in no `unread`. Put it in `POSTS`. `list`,
   `find(nickname='COUNT', exact=true)`, `group_list` and `gh_wire list` all answer with
   `success: true`. What each says depends on the member that throws: `list` has the object with null
   for it (name, nickname, position, category, message level or port count) and names it in `unread`;
   `find` names it only when its nickname throws; `gh_wire list` names it when its ports or wires
   throw, or when its name does and a listed wire ends at it; `group_list` never names the object, and
   has `POSTS` with `bounds: null`, named in `unread`, only when the position or bounds throw.
