---
artifact: build-plan
version: 2
scope: rhino-bulk-actions
branch: fix/rhino-bulk-actions
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Sonnet delegate in an isolated worktree builds the chunks in order, because Chunks 02 and 03 both edit the Rhino scene tool files; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — Rhino material colors, one layer lookup, one bulk-outcome helper

Branch: `fix/rhino-bulk-actions` (off `develop` at 997d36b). One PR.
Critic mode: one `cumulative` review at the end; Chunk 03 is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing #116 (Rhino half) and #44 (b) and (c), and the owner's ruling
  of 2026-12-22 to use best judgment.
- **Product:** an agent never ends up with a Rhino document it did not ask for because a color was
  dropped or refused too late, and the two pieces of logic that have drifted or can drift exist once.
- **Out of scope:** the canvas half of #116 and part (a) of #44 belong to other tracks, so both
  issues stay open. `layer_create` and `layer_set` already refuse a bad color.
- **Inferences** (inferred by the coordinator under the owner's 2026-12-22 ruling unless marked as
  the builder's):
  1. `material_instantiate` with a color that does not parse is refused before anything is created,
     including when a material of that name already exists. Why: every input is validated before
     the first mutation, and `material_create` already checks its base color before that lookup.
  2. `material_create` refuses an `emission` color that does not parse instead of creating the
     material and listing it in `notApplied`. Why: the base color in the same action is already
     refused. Breaking, listed for the next major release.
  3. (Builder.) The refusal is the shared "Invalid color: X" wording; the `emission` one adds
     "(emission)", because `material_create` takes two colors.
  4. (Coordinator, 2026-12-22, answering the review.) A valid color that `material_instantiate`
     cannot set on the material it creates is reported as `notApplied: ["color"]` with a `note`, as
     `material_create` does, not refused. Why: the reply must say what was not done; which types
     accept no color can only be learned live, so making the write work is left open.
  5. `select`, `set_layer`, `set_name`, `set_color`, `hide`, `show`, `delete`, `light_set` and
     `light_delete` keep their response field names, field order and wording exactly. Why: agents
     read them.
- **Level:** High for the decisions; the Rhino calls themselves can only be confirmed live.

## Status

- [ ] Chunk 01: refuse a bad material color before creating
- [ ] Chunk 02: one layer lookup
- [ ] Chunk 03: one bulk-outcome helper

### Chunk 01: refuse a bad material color before creating

Part of #116.

- `src/Cordyceps/Tools/Unified/RhinoRenderTool.Materials.cs`: `material_instantiate` and
  `material_create` parse their optional colors with `ParseHelpers.TryParseOptionalColor` before
  anything is created.
- new `src/Cordyceps/Core/MaterialColor.cs`, host-free, with tests: tries the color parameter names
  and says when none was accepted, so the reply can report the color as not applied.
- `src/Cordyceps/Tools/Unified/RhinoRenderTool.cs`: the `ActionInfo` tips of the two actions.
- `src/Cordyceps/Knowledge/CommonErrorsGuide.md`: a row for the refusal and one for `notApplied`;
  `src/Cordyceps/Knowledge/RenderingGuide.md`: what `notApplied` means.

Done when: the Release build is clean and the live check is written under "Held for the wave
records commit".

### Chunk 02: one layer lookup

#44 (c). Depends on nothing.

- `src/Cordyceps/Tools/Unified/RhinoSceneTool.Layers.cs`: `ResolveLayerIndex` says whether a
  failure is "ambiguous" or "not found".
- `src/Cordyceps/Tools/Unified/RhinoSceneTool.PlaceImage.cs`: `FindOrCreateLayer` delegates its
  lookup to it and creates only on "not found".

Done when: the Release build is clean and the two ambiguity messages come from one place.

### Chunk 03: one bulk-outcome helper

#44 (b). **Type:** cumulative-final

- new `src/Cordyceps/Core/BulkOutcome.cs`, host-free, linked into the test project, with tests that
  pin the nine actions' replies as they are today.
- `src/Cordyceps/Tools/Unified/RhinoSceneTool.cs` and
  `src/Cordyceps/Tools/Unified/RhinoRenderTool.Lights.cs`: the nine actions use it.

Done when: the pinned replies and the Release build pass, and the cumulative review passes.

## Held for the wave records commit

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because several pull requests appending to those two files at
once collide at merge; the coordinator applies the entries below in one records commit after the
wave merges, before any release.

### CHANGELOG, under Changed

- **Breaking: `rhino_render` `material_instantiate` and `material_create` refuse a color that does not parse** - `material_instantiate` ignored a `color` it could not read and created the material without it; `material_create` created the material and listed a bad `emission` in `notApplied`. Both now answer `Invalid color: X` (`Invalid color: X (emission)` for the emission) and create nothing, even when a material of that name already exists. Pass hex `#RRGGBB`, `R,G,B` or a color name, or leave the optional color out ([#116](https://github.com/brookstalley/cordyceps/issues/116)).

### CHANGELOG, under Fixed

- **`material_instantiate` says when a material type did not take the color** - A valid `color` that the built-in type accepts under none of the parameter names Cordyceps tries was dropped and the reply was a plain success. The reply now carries `notApplied: ["color"]` and a `note`; both are null when the color was applied or none was given. Use `material_create` for a material of that color.

### Operator verification

## VRF-NNN — rhino-bulk-actions Chunks 01–03 — bad material colors create nothing; the shared layer lookup and bulk replies

**Status:** pending
**Added:** 2026-12-22 (rhino-bulk-actions)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the color parser and the bulk replies are unit-tested host-free
(`ParseHelpers`, `Core/BulkOutcome`), but that nothing reaches the material or layer table, and that
each action feeds the reply the right counts, are facts of the running host.

**Verify** (in an empty Rhino document):

1. **instantiate refuses:** `rhino_render(action='material_instantiate', type='Metal', name='Bad', color='notacolor')`
   answers `Invalid color: notacolor`; `material_list` has no `Bad`.
2. **create refuses:** `material_create name='Bad2' color='#FF0000' emission='notacolor'` answers
   `Invalid color: notacolor (emission)`; `material_list` has no `Bad2`.
3. **Valid colors still apply:** `material_instantiate type='Plastic' name='Ok' color='#00FF00'` and
   `material_create name='Glow' color='#000000' emission='#FF0000'` each create one material with
   that color, with `notApplied: null`.
4. **Ambiguous short layer name:** create layers `A::X` and `B::X`; `rhino_scene(action='set_layer',
   ids='["<a box>"]', layer='X')` and `place_image … layer='X'` are refused listing `A::X, B::X`; no
   layer is added and the box stays where it was.
5. **Missing layer is still created:** `set_layer … layer='New::Sub'` creates both and moves the box;
   `set_layer … layer='sub'` then reuses it.
6. **Bulk replies:** with one box and one unused GUID, run `select`, `set_name`, `set_color`,
   `hide`, `show`, `set_layer`, `delete`; each reports the unused GUID in `notFound` with
   `success: true`. `hide` twice on the box reports `alreadyHidden: 1`. `delete` with only the
   unused GUID answers `success: false`, "No objects were deleted: none of the given ids exist in
   the document". `select` with the ids of a locked box reports it in `notSelectable`.
7. **Lights:** add a point light; `light_set ids='["<light>"]' spotAngle=30` answers `success: false`
   with the light in `failed`; `light_delete ids='["<unused GUID>"]'` answers `success: false`.
8. **A type that takes no color:** run `material_instantiate type='<T>' name='C-<T>' color='#00FF00'`
   for every type `material_library` lists. Each material either shows the green or answers
   `notApplied: ["color"]` with a `note`. Record which types answer `notApplied`; those accept none of
   the parameter names tried. A type that answers `notApplied: null` but is not green is a failure.
