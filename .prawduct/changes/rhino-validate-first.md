---
schema: 1
type: fix
scope: rhino-validate-first
date: 2026-12-22
title: Rhino actions validate every input first and say what Rhino refused
closes: [brookstalley/cordyceps#128, brookstalley/cordyceps#129, brookstalley/cordyceps#130]
---
**Why:** three layer paths changed the document and then refused (#128); `light_set` blamed the light
table when no given property applied to the light's type (#129); and seven bulk actions said nothing
about objects Rhino refused, so a partly refused call read as success (#130).

### Chunk 01: validate every layer input before the first mutation
`layer_set` parses `color`, `visible` and `locked` before applying any (`Core/LayerInputs.cs`,
tested). The find-or-create behind `set_layer` and `place_image` checks every path segment before it
creates one, the name of each new segment included. `set_layer` creates a missing layer only when some
id names an object. If Rhino then refuses a segment, every object or the picture, the layers the call
created are removed.

### Chunk 02: light_set says why no light changed
A light no given property applies to is counted apart from one the light table refused, and the
error says which happened.

### Chunk 03: list the objects Rhino refused
`Core/BulkOutcome.cs` runs the loop for every bulk action: once per distinct id, each classified as
done, already as requested, missing, refused or not applicable. Failure is about what the caller
named: a refused id or one that names nothing fails the call, while `select` by filter, `hide selected=true` and
`show all=true` skip refused objects, succeed, and say so in `note`. Those two read hidden objects
explicitly, which the default enumeration is documented to leave out. A light's properties are listed in
`modified` only when a light accepted them.

**Tests:** the pinned replies in `BulkOutcomeTests` are rewritten for the new contract.
`Refused_InAnActionThatListsNone_Throws` is removed with the code it tested: every action now has a
list for refused objects, and there is no `Refused` method to misuse.

**Decisions** (inferred by the coordinator under the owner's 2026-12-22 ruling unless marked as the
builder's): an object Rhino refused is reported as a missing id is, through the shared helper, and
makes the reply `success: false` when the caller named it by id, and is skipped and reported when the
caller named a filter or a class; existing field names are kept. The builder's: the added list is
`failed`, as `light_set` already had; `select` keeps bare ids in `notSelectable`; a partly refused reply keeps the fields a
success carries; a repeated id is acted on once; a deleted object is `notFound`; a light that takes
none of the properties fails the call. The integrator's: `hide selected=true` and `show all=true`
list what they skipped in `skipped`, at most 50 ids of a filter or class call are listed, a filter call that skipped every match still
succeeds, and an id that names nothing fails the call, as the API contract already said.

## Consumer note
Applies to `rhino_scene` `select`, `set_layer`, `set_name`, `set_color`, `hide`, `show`, `delete` and
`rhino_render` `light_set`, `light_delete`.

breaking (inferred, coordinator): when Rhino refuses any object named by id, `success` is now `false`, with an
`error`, although the other objects were changed. A caller that reads `success: false` as "nothing
happened" should read the count field and the list instead, and retry only the listed ids.

breaking (inferred, integrator): a call in which some ids name nothing is now `success: false` with an
`error`; it was `true` with those ids in `notFound`. The objects that exist are still changed.

breaking (inferred, coordinator): `select` by `type` or `layer` is now `success: true` when every match
is locked or hidden; it was `false`. Read `selectedCount` and `note`. Its `notSelectable` now includes
hidden matches, which were left out silently, and holds at most 50 ids.

breaking (inferred, builder): `light_set` with some lights that take none of the given properties
(`spotAngle` over a spot and a point light) is now `success: false`; it was `true` with those lights
in `failed`.

breaking (inferred, builder): a `failed` entry for a light the table refused was the bare id and is
now `<id>: Rhino refused the change`. Read the id as the text before the first colon.

breaking (inferred, builder): a repeated id counts once: `renamedCount` and the other counts no
longer include the repeat, `notFound` does not list it twice, and a repeat in `hide`/`show` no longer
adds to `alreadyHidden`/`alreadyVisible`.

Added: `note` (null when nothing was skipped) on `select` by filter, and `note` and `skipped` on
`hide selected=true` and `show all=true`. `failed` (null when empty) on `set_layer`, `set_name`, `set_color`, `hide`, `show`, `delete`
and `light_delete`, and an `error` on any partly refused reply. `set_layer` with an empty `ids` list
no longer creates a missing layer and answers `layer: null`.
