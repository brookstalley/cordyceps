---
schema: 1
type: fix
scope: pre-release-fixes
date: 2026-12-24
title: before the release — refusals that change nothing, names that mean one thing, replies that say what was done
closes: [brookstalley/cordyceps#227, brookstalley/cordyceps#188, brookstalley/cordyceps#187, brookstalley/cordyceps#184, brookstalley/cordyceps#218, brookstalley/cordyceps#131]
---
**Why:** an agent reads `success: false` as "nothing happened" and `success: true` as "what I asked for
happened". Before the next major, four places broke that against the norms ratified on 2026-12-23: render
settings that applied half of a refused call (#187), `bake` that dropped items and said success (#184),
`objects` that answered a filter it could not read with everything or nothing (#188), and a Rhino material
or layer name two things share that silently picked one (#227). The owner said go on 2026-12-24
(`.prawduct/owner-rulings.md`); #131 and #218 came with it, #131 on the owner's words "yes but it must be
default no and not annoying".

### Chunk 01: a Rhino name means one thing or is refused; objects refuses a filter it does not know
`Core/RhinoNames.cs` is the one rule for Rhino layer, material and environment names: a layer by full path,
else a short name only one layer has; a material or environment by id, else a name only one has; case ignored;
a name that fits several is refused with every one listed (full paths; name and id). Every by-name lookup in
`rhino_scene` and `rhino_render` goes through it, the legacy "a number is a material index" fallback in
`material_apply` is gone, and the create actions refuse a name several already share. `objects` reads its
`type` and `layer` filters with `select`'s helper before it lists anything. `layer_create` looks for an
existing layer at the full path it would make, and reads `color` before it answers that the layer exists.
The refusals carry no `code`: adding one is additive and can wait for an `api-contract.md` row.

### Chunk 02: a refused render setting changes nothing
`rhinoDoc.RenderSettings`, `GroundPlane`, `Skylight` and `Sun` write through to the document on every
property set (decompiled SDK 8.0.23304 and the 8.38 runtime agree; the native macOS setter was not read), so
`sun`, `settings`, `ground` and `skylight` were never a no-op: they applied the values ahead of a bad one.
`Core/RenderSettingsInputs.cs` now reads and checks every value first, naming each bad one in a single
refusal; the named ground material or skylight environment is found before the undo record opens; a call
that only reads opens none.

### Chunk 03: bake says what it did not bake; a failed single move reads like a failed single delete
`Core/BakeOutcome.cs` counts each item of the outputs as baked or skipped with `{output, index, type,
reason}`, capped as the other skip lists are (`BulkOutcome.CapNote`), and fails the call when items were
found and none was baked. `IdBatch.AddSingleFailure` puts a single failure's `error`, and a refused name's
`code` and `candidates`, at the top of `move`, `preview` and `enable` replies, as `delete` already did.

### Chunk 04: connect wires a wanted loop when asked
`WireLoopPolicy` in `Core/Canvas/WireRules.cs` decides: without `allowLoop` a wire that closes a loop is
refused, and the refusal names the argument; with it the wire is made and the reply's `loop` names the loop.
A parameter wired to itself stays refused, because Grasshopper's `AddSource` ignores it. A batch step cannot
pass `allowLoop`: its `connect` takes only `from` and `to`, and the owner's words covered `connect`.

### Chunk 05: the two seams, the records, and live proof
`bake`'s `layer`, the ground material and the skylight environment moved onto the one rule after the merge.
`bake`'s `layer` then went through `LayerTarget` (`Core/LayerInputs.cs`), as `set_layer` and `place_image`
do: the path is checked before anything changes, and a missing `Parent::Child` path is created segment by
segment once there is geometry to bake. `bake` with no geometry among its items opens no undo record and
makes no layer, and the layers it made that received nothing are removed through `LayerTarget.Discard`,
with `layer: null` in the reply unless Rhino kept the layer. The records (changelog, server
instructions, guides, `api-contract.md`) were brought into line, and the live proof is queued as VRF-050.

## Consumer note
Breaking: a Rhino material, environment or layer name that two things share is refused, listing each, where
the first match (or, for the `objects` and `select` layer filter, all of them) was used; pass a full path or
an id. `material_apply material='3'` no longer means legacy material index 3. `objects` refuses an unknown
`type` or `layer` instead of listing everything or nothing. `layer_create` refuses a bad `color` even when
the layer exists, and with `parent` makes the layer under it where it used to answer `alreadyExists` for a
top-level layer of that name. `bake` answers `success: false` when it baked none of the items it found, and
lists what it skipped; `bake layer=` makes a missing `Parent::Child` path, where it was refused. Additive: `gh_wire connect allowLoop=true` makes a wire that closes a loop; a
`gh_canvas` call that names one object and fails has its `error` and `code` at the top of the reply.
