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

- [x] Chunk 01: validate every layer input before the first mutation
- [x] Chunk 02: light_set says why no light changed
- [x] Chunk 03: list the objects Rhino refused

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

Applied on 2026-12-22 in the records commit `records-sweep-1`: the bullets are in `CHANGELOG.md` under `[Unreleased]`,
and the live check is VRF-035 in `.prawduct/operator-verification.md`. Do not apply it again.
