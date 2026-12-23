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

Applied on 2026-12-22 in the records commit `records-sweep-1`: the bullets are in `CHANGELOG.md` under `[Unreleased]`,
and the live check is VRF-032 in `.prawduct/operator-verification.md`. Do not apply it again.
