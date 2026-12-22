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
creates one, and removes what it created if Rhino refuses a later segment. `set_layer` creates a
missing layer only when some id names an object.

### Chunk 02: light_set says why no light changed
A light no given property applies to is counted apart from one the light table refused, and the
error says which happened.

### Chunk 03: list the objects Rhino refused
`Core/BulkOutcome.cs` runs the loop for every bulk action: once per distinct id, each classified as
done, already as requested, missing, refused or not applicable. A light's properties are listed in
`modified` only when a light accepted them.

**Tests:** the pinned replies in `BulkOutcomeTests` are rewritten for the new contract.
`Refused_InAnActionThatListsNone_Throws` is removed with the code it tested: every action now has a
list for refused objects, and there is no `Refused` method to misuse.

**Decisions** (inferred by the coordinator under the owner's 2026-12-22 ruling unless marked as the
builder's): an object Rhino refused is reported as a missing id is, through the shared helper, and
makes the reply `success: false`; existing field names are kept. The builder's: the added list is
`failed`, as `light_set` already had; `select` keeps bare ids in `notSelectable`; `hide
selected=true` and `show all=true` list refusals too; a partly refused reply keeps the fields a
success carries; a repeated id is acted on once; a deleted object is `notFound`; a light that takes
none of the properties fails the call.

## Consumer note
Applies to `rhino_scene` `select`, `set_layer`, `set_name`, `set_color`, `hide`, `show`, `delete` and
`rhino_render` `light_set`, `light_delete`.

breaking (inferred, coordinator): when Rhino refuses any object, `success` is now `false`, with an
`error`, although the other objects were changed. A caller that reads `success: false` as "nothing
happened" should read the count field and the list instead, and retry only the listed ids.
`select` with a filter (`type='all'` included) is affected when it matches locked objects or objects
on locked layers.

breaking (inferred, builder): `light_set` with some lights that take none of the given properties
(`spotAngle` over a spot and a point light) is now `success: false`; it was `true` with those lights
in `failed`.

breaking (inferred, builder): a `failed` entry for a light the table refused was the bare id and is
now `<id>: Rhino refused the change`. Read the id as the text before the first colon.

breaking (inferred, builder): a repeated id counts once: `renamedCount` and the other counts no
longer include the repeat, `notFound` does not list it twice, and a repeat in `hide`/`show` no longer
adds to `alreadyHidden`/`alreadyVisible`.

Added: `failed` (null when empty) on `set_layer`, `set_name`, `set_color`, `hide`, `show`, `delete`
and `light_delete`, and an `error` on any partly refused reply. `set_layer` with an empty `ids` list
no longer creates a missing layer and answers `layer: null`.
