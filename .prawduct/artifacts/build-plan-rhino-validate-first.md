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
  2. The reply is `success: false` when any object was refused. Why: a partly done call that reads
     as success leaves the agent believing a change happened. Breaking.
  3. Every existing field name is kept; only what names the refused objects is added, the same way
     in every action.
  4. (Builder.) The added field is `failed`, the name `light_set` already uses, holding
     `"<id>: Rhino refused the change"`. `select` keeps `notSelectable` with bare ids, since the
     field name already gives the reason and callers read the ids from it.
  5. (Builder.) `hide selected=true` and `show all=true` take no ids but still act on each object, so
     they list refused ones in `failed` too. They gain no other field.
  6. (Builder.) A partly refused reply keeps the fields a success carries (`layer`, `name`, `color`,
     `modified`, the already-count), because part of the call was done and the agent needs them.
  7. (Builder.) The nine bulk actions act once per distinct id, as `delete`, `preview` and `enable`
     do on the canvas. Why: a second delete of the same object would otherwise read as a refusal.
     A deleted object is reported in `notFound`, for the same reason.
  8. (Builder.) A light none of the requested properties apply to counts as failed, as it did when
     it was the only light, so it now makes the whole `light_set` `success: false`.
  9. (Builder.) `set_layer` with an empty id list creates no layer and answers as before with
     `layer: null` when the layer does not exist.
  10. (Builder.) When Rhino refuses a segment of a new layer path part way, the segments this call
      created are removed again.
  11. (Builder, assumed foreign surface.) `ModifyAttributes`, `Hide`, `Show`, `Delete`, `Select`,
      `LightTable.Modify` and `LightTable.Delete` answer `false` for an object they did not change.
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
  was created when a later segment is refused).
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

- **Breaking: a Rhino bulk action that Rhino partly refuses answers `success: false`** - `set_layer`, `set_name`, `set_color`, `hide`, `show`, `delete` (`rhino_scene`) and `light_delete` (`rhino_render`) reported only a count, so a call that left a locked object unchanged read as success. They now list those objects in a new `failed` array (`<id>: Rhino refused the change`), as do `hide selected=true` and `show all=true`, and `select` and `light_set` keep `notSelectable` and `failed`. Any entry makes the reply `success: false` with an `error`; the other objects stay changed, so read the list and retry only those ids. A `failed` entry for a light the table refused now carries that reason after the id ([#130](https://github.com/brookstalley/cordyceps/issues/130)).
- **Breaking: `light_set` fails when a light takes none of the given properties** - `spotAngle` over a spot and a point light answered `success: true` with the point light in `failed`; it is now `success: false`, and `modified` names only what some light accepted.
- **Breaking: a repeated id in a Rhino bulk action counts once** - The second attempt on one object could read as a refusal, so the counts and `notFound` no longer include repeats. A deleted object is reported in `notFound`.

### CHANGELOG, under Fixed

- **Refused layer calls change nothing** - `layer_set` recoloured the layer and then refused a bad `visible` or `locked`; a path such as `New::` created `New` and then refused; `set_layer` with only stale ids created the missing layer. All three now check everything first. `set_layer` with an empty `ids` list creates no layer either ([#128](https://github.com/brookstalley/cordyceps/issues/128)).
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
   still black. Same with `locked='maybe'`.
2. **Bad path creates nothing:** `set_layer ids='["<box>"]' layer='New::'` and `place_image … layer='New::'`
   answer `Invalid layer path 'New::': empty segment`; `layers` has no `New`.
3. **Stale ids create nothing:** `set_layer ids='["<unused GUID>"]' layer='Ghost'` answers
   `success: false` with the id in `notFound`; `layers` has no `Ghost`. `set_layer ids='["<box>"]'
   layer='Real::Sub'` still creates both and moves the box.
4. **Locked object:** lock one box (Rhino `Lock`). With its id and a free box's id, run `set_name`,
   `set_color`, `set_layer`, `hide`, `delete` in turn (undo `delete`). Record for each whether Rhino
   refused the locked box: a refusal answers `success: false`, the free box changed, and the locked
   id in `failed`. A `success: true` must mean the locked box really changed.
5. **Locked layer:** repeat step 4 with an unlocked box on a locked layer, and run `select
   type='all'`: it answers `success: false` with that box in `notSelectable`, the others selected.
6. **show:** hide a box, lock its layer, `show ids='["<box>"]'`; then `show all=true` with one other
   hidden box. Record whether `show all` reports the box it showed in `shownCount` (it enumerates the
   object table, which may leave hidden objects out) and whether a refusal appears in `failed`.
7. **Deleted and repeated ids:** `delete ids='["<box>","<box>"]'` answers `deletedCount: 1`,
   `success: true`; running it again answers `success: false` with the id in `notFound`, not `failed`.
8. **Lights:** add a point light and a spot light. `light_set ids='["<point>"]' spotAngle=30` answers
   `success: false`, "none of the requested properties apply", and does not mention the light table.
   With both ids it answers `success: false`, `modifiedCount: 1`, `modified: ["spotAngle"]`.
   `light_delete` with both ids and a repeat answers `deletedCount: 2`.
