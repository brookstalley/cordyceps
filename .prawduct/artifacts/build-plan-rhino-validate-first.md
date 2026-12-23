---
artifact: build-plan
version: 2
scope: rhino-validate-first
branch: fix/rhino-validate-first
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Sonnet delegate in an isolated worktree builds the chunks in order, because Chunks 02 and 03 both edit the bulk-reply helper and the light actions; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — Rhino actions validate first and say what Rhino refused

Branch: `fix/rhino-validate-first` (off `develop` at 903297e). One PR.
Critic mode: one `cumulative` review at the end; Chunk 03 is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing #128, #129, #130 and the owner's ruling of 2026-12-22 to use
  best judgment.
- **Product:** an agent is never left working on a Rhino document it did not ask for, or believing a
  change happened that did not. Every input is resolved and validated before the first mutation, a
  per-id loop says which ids failed with overall `success: false`, and an error says what went wrong.
- **Out of scope:** the Grasshopper tool files, `McpServer.cs` and `ToolHelpers.cs` (other tracks);
  `material_apply`, which is not among the actions #130 names; a refusal inside `layer_delete` or
  `place_image replace`, neither of which takes an id list.
- **Inferences** (inferred by the coordinator under the owner's 2026-12-22 ruling unless marked as
  the builder's):
  1. An object Rhino refused is reported as a missing id is, through `Core/BulkOutcome.cs`, with a
     reason saying Rhino refused the change. Why: it is the bookkeeping the product already has.
  2. Failure is about what the caller named. When the caller names ids, an id Rhino refuses makes the
     reply `success: false`, with the id listed and the reason. Why: a partly done call that reads as
     success leaves the agent believing a change happened. Breaking. When the caller names a filter or
     a class (`select` by `type` or `layer`, `hide selected=true`, `show all=true`), a refused object
     is not one the caller asked for by name, and Rhino's own Select All skips such objects: the call
     succeeds, and the reply says how many matches were skipped and why. (Coordinator's inference
     under the owner's 2026-12-22 ruling in `.prawduct/owner-rulings.md`.) It holds when every match
     was skipped, as it does when nothing matched. An id that names nothing was also named by the
     caller, so it fails the call too, as `api-contract.md` already promised ("`success:false` overall
     when any id failed"); before, a partly stale call read as success. (Integrator's application of
     the ruling, from review finding R-1.) Breaking.
  3. Every existing field name is kept; only what names the refused objects is added, the same way
     in every action.
  4. (Builder.) The added field is `failed`, the name `light_set` already uses, holding
     `"<id>: Rhino refused the change"`. `select` keeps `notSelectable` with bare ids, since the
     field name already gives the reason and callers read the ids from it.
  5. (Integrator.) The skipped objects of a filter or class call are in `notSelectable` for `select`,
     as before, and in `skipped` for `hide selected=true` and `show all=true`; a `note` carries the
     count and the reason. At most 50 ids are listed, since a filter can match a whole document.
     `failed` is not used, since the call did not fail. Hidden matches of
     `select` are now looked at and reported, and `show all=true` asks for hidden objects explicitly,
     because the default enumeration is documented to leave them out.
  6. (Builder.) A partly refused reply keeps the fields a success carries (`layer`, `name`, `color`,
     `modified`, the already-count), because part of the call was done and the agent needs them.
  7. (Builder.) The nine bulk actions act once per distinct id, as `delete`, `preview` and `enable`
     do on the canvas. Why: a second delete of the same object would otherwise read as a refusal.
     A deleted object is reported in `notFound`, for the same reason.
  8. (Builder.) A light none of the requested properties apply to counts as failed, as it did when
     it was the only light, so it now makes the whole `light_set` `success: false`.
  9. (Builder.) `set_layer` with an empty id list creates no layer and answers as before with
     `layer: null` when the layer does not exist.
  10. (Builder, widened by the integrator.) What can be known beforehand is refused before the first
      layer is created, the name of every new segment included. What only Rhino can answer (creating
      a segment, changing the objects in `set_layer`, adding the picture in `place_image`) can still
      fail after that, and then the layers this call created are removed again, also when a placed picture could not be put
      on the new layer.
  11. (Builder, assumed foreign surface.) `ModifyAttributes`, `Hide`, `Show`, `Delete`, `Select`,
      `LightTable.Modify` and `LightTable.Delete` answer `false` for an object they did not change,
      and `ModelComponent.IsValidComponentName` accepts the names the layer table accepts.
      Read from the RhinoCommon 8.0.23304 XML docs; not probed, since no Rhino is available.
- **Level:** High for the decisions; Medium for which objects Rhino refuses in practice, which only
  a live run shows.

## Status

- [ ] Chunk 01: validate every layer input before the first mutation
- [ ] Chunk 02: light_set says why no light changed
- [ ] Chunk 03: list the objects Rhino refused

### Chunk 01: validate every layer input before the first mutation

#128. Depends on nothing.

- new `src/Cordyceps/Core/LayerInputs.cs`, host-free, linked into the test project, with tests:
  `layer_set` values parsed as one, and the find-or-create of a layer path with its order (lookup,
  then every segment, then whether there is anything to move, then creation, with removal of what
  was created when Rhino refuses something later).
- `src/Cordyceps/Tools/Unified/RhinoSceneTool.Layers.cs`: `layer_set` parses before it changes.
- `src/Cordyceps/Tools/Unified/RhinoSceneTool.PlaceImage.cs`: `FindOrCreateLayer` uses it.
- `src/Cordyceps/Tools/Unified/RhinoSceneTool.cs`: `set_layer` creates no layer unless an id names
  an object; `ActionInfo` tips.

Done when: the tests and the Release build pass and the live check is written under "Held for the
wave records commit".

### Chunk 02: light_set says why no light changed

#129. Depends on nothing.

- `src/Cordyceps/Core/BulkOutcome.cs`: a light no requested property applies to is recorded apart
  from one the light table refused, and the error says which happened.
- `src/Cordyceps/Tools/Unified/RhinoRenderTool.Lights.cs`: `light_set` records it so.

Done when: the pinned replies for both cases and the Release build pass.

### Chunk 03: list the objects Rhino refused

#130. After Chunk 02. **Type:** cumulative-final. **Foreign API:** RhinoCommon.

- `src/Cordyceps/Core/BulkOutcome.cs`: one loop that acts once per distinct id and classifies each
  as done, already, missing, refused or not applicable, and the replies that follow from it.
- `src/Cordyceps/Tools/Unified/RhinoSceneTool.cs` and
  `src/Cordyceps/Tools/Unified/RhinoRenderTool.Lights.cs`: every bulk action runs through it.
- `src/Cordyceps/Tools/Unified/RhinoRenderTool.cs`: the light tips.
- `src/Cordyceps/Knowledge/CommonErrorsGuide.md` and
  `src/Cordyceps/Knowledge/RenderingGuide.md`: what a refused object looks like in a reply.

Done when:

0. verify-api: the members in inference 11 are read in the referenced package's XML docs.
1. The tests and the Release build pass, the live check is written under "Held for the wave records
   commit", and the cumulative review passes.

## Held for the wave records commit

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because several pull requests appending to those two files at
once collide at merge; the coordinator applies the entries below in one records commit after the
wave merges, before any release.

### CHANGELOG, under Changed

- **Breaking: a Rhino bulk action that Rhino partly refuses answers `success: false`** - `set_layer`, `set_name`, `set_color`, `hide`, `show`, `delete` (`rhino_scene`) and `light_delete` (`rhino_render`) reported only a count, so a call that left a locked object unchanged read as success. They now list those objects in a new `failed` array (`<id>: Rhino refused the change`), and `select ids=…` and `light_set` keep `notSelectable` and `failed`. Any entry makes the reply `success: false` with an `error`; the other objects stay changed, so read the list and retry only those ids. ([#130](https://github.com/brookstalley/cordyceps/issues/130)).
- **Breaking: a Rhino bulk action fails when any given id names nothing** - A call with one good id and one stale id answered `success: true` with the stale one in `notFound`. It is now `success: false` with an `error` for `select`, `set_layer`, `set_name`, `set_color`, `hide`, `show`, `delete`, `light_set` and `light_delete`; the objects that exist stay changed ([#130](https://github.com/brookstalley/cordyceps/issues/130)).
- **Breaking: a `failed` entry of `light_set` carries a reason after the id** - An entry for a light the light table refused was the bare id and is now `<id>: Rhino refused the change`; read the id as the text before the first colon ([#130](https://github.com/brookstalley/cordyceps/issues/130)).
- **Breaking: Rhino calls that name no ids say what they skipped** - `select` by `type` or `layer`, `hide selected=true` and `show all=true` succeed when Rhino refuses some of the matching objects (locked or hidden), including when it refuses all of them, which `select` used to report as `success: false`. A new `note` says how many were skipped and why, and the ids are in `notSelectable` (`select`, which now includes hidden matches) or the new `skipped` (`hide`, `show`), at most 50 of them ([#130](https://github.com/brookstalley/cordyceps/issues/130)).
- **Breaking: `light_set` fails when a light takes none of the given properties** - `spotAngle` over a spot and a point light answered `success: true` with the point light in `failed`; it is now `success: false`, and `modified` names only what some light accepted.
- **Breaking: a repeated id in a Rhino bulk action counts once** - The second attempt on one object could read as a refusal, so the counts and `notFound` no longer include repeats. A deleted object is reported in `notFound`.

### CHANGELOG, under Fixed

- **Refused layer calls change nothing** - `layer_set` recoloured the layer and then refused a bad `visible` or `locked`; a path such as `New::` created `New` and then refused; `set_layer` with only stale ids created the missing layer. All three now check everything first, layer names included, and a layer created for objects or a picture that Rhino then refuses is removed again. When `place_image` cannot move the picture to its layer, `layer` names the one it is on. `set_layer` with an empty `ids` list creates no layer either ([#128](https://github.com/brookstalley/cordyceps/issues/128)).
- **`light_set` says why no light changed** - When no given property applied to the light type, the error said the light table had rejected every change. It now says the properties do not apply ([#129](https://github.com/brookstalley/cordyceps/issues/129)).

### Operator verification

## VRF-NNN — rhino-validate-first Chunks 01–03 — layer refusals change nothing; refused objects are listed

**Status:** pending
**Added:** 2026-12-22 (rhino-validate-first)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the parsing, the order of the layer checks and the bulk replies are
unit-tested host-free (`Core/LayerInputs`, `Core/BulkOutcome`), but which objects Rhino refuses, that
a refused call leaves the layer table unchanged, and that the tools feed the helpers correctly are
facts of the running host.

**Verify** (in an empty Rhino document with a few boxes):

1. **layer_set refuses whole:** `layer_create name='L' color='#000000'`, then `rhino_scene(action='layer_set',
   name='L', color='#FF0000', visible='maybe')` answers `Invalid visible: maybe`; `layers` shows `L`
   still black. Same with `locked='maybe'`. Then `layer_set visible='false'` on the current layer:
   record whether `modified` lists `visible` although `layers` still shows it visible.
2. **Bad path creates nothing:** `set_layer ids='["<box>"]' layer='New::'` and `place_image … layer='New::'`
   answer `Invalid layer path 'New::': empty segment`; `layers` has no `New`. `layer='New::(bad'` answers that `(bad` is not a valid layer name, and
   creates nothing; record whether Rhino's own Layers panel refuses the same name.
3. **Stale ids create nothing:** `set_layer ids='["<unused GUID>"]' layer='Ghost'` answers
   `success: false` with the id in `notFound`; `layers` has no `Ghost`. `set_layer ids='["<box>"]'
   layer='Real::Sub'` still creates both and moves the box.
4. **Locked object:** lock one box (Rhino `Lock`). With its id and a free box's id, run `set_name`,
   `set_color`, `set_layer`, `hide`, `delete` in turn (undo `delete`). Record for each whether Rhino
   refused the locked box: a refusal answers `success: false`, the free box changed, and the locked
   id in `failed`. A `success: true` must mean the locked box really changed.
   Then run `set_name`, `set_color` and `set_layer` twice on a free box with the same value: record
   whether the second call, which changes nothing, still answers `success: true`.
5. **Locked layer:** repeat step 4 with an unlocked box on a locked layer, and run `select
   type='all'`: it answers `success: true` with that box in `notSelectable`, the others selected, and
   a `note` counting it. Hide another box and repeat: it is counted too. `select ids='["<locked>"]'`
   answers `success: false`. If Rhino refused `set_layer` in step 4, run it with only the locked id
   and `layer='Fresh'`: `layers` has no `Fresh`.
6. **show:** hide a box, lock its layer, `show ids='["<box>"]'`; then `show all=true` with one other
   hidden box. `show all` counts the box it showed in `shownCount`; record whether a refusal appears in
   `failed` for the ids call, and in `skipped` with `success: true` and a `note` for `all=true`.
7. **Deleted and repeated ids:** `delete ids='["<box>","<box>"]'` answers `deletedCount: 1`,
   `success: true`. `set_name` with a deleted id and a live one answers `success: false`, renames the
   live one and lists the other in `notFound`. Running the `delete` again answers `success: false` with the id in `notFound`, not `failed`.
8. **Lights:** add a point light and a spot light. `light_set ids='["<point>"]' spotAngle=30` answers
   `success: false`, "none of the requested properties apply", and does not mention the light table.
   With both ids it answers `success: false`, `modifiedCount: 1`, `modified: ["spotAngle"]`.
   `light_delete` with both ids and a repeat answers `deletedCount: 2`.
