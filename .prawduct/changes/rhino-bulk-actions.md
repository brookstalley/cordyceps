---
schema: 1
type: fix
scope: rhino-bulk-actions
date: 2026-12-22
title: a bad material color is refused before anything is created; one layer lookup and one bulk-reply helper
closes: []
---
**Why:** `rhino_render material_instantiate` dropped a color that did not parse and created the
material anyway, and `material_create` created the material and listed a bad `emission` in
`notApplied` (the Rhino half of #116). Separately, `place_image` and `set_layer` repeated the layer
lookup of `layer_set`, and nine bulk id actions each repeated the same not-found bookkeeping (#44 b
and c). #116 and #44 stay open for their other halves.

### Chunk 01: refuse a bad material color before creating
Both actions parse their optional colors with `ParseHelpers.TryParseOptionalColor` before anything
is looked up or created. `material_instantiate` answers "Invalid color: X"; `material_create`
answers "Invalid color: X (emission)" for a bad emission and keeps its existing "Invalid color
format: X" for the base color. A valid color that the created material accepts under none of the
known parameter names is now reported by `material_instantiate` as `notApplied: ["color"]` with a
`note`, instead of a plain success (host-free `Core/MaterialColor.cs`, tested). The old fallback,
which set the color on a detached copy, is gone. Making such a type take the color needs a live
check of its parameter names.

### Chunk 02: one layer lookup
`FindOrCreateLayer` asks `ResolveLayerIndex`, which now reports "ambiguous" apart from "not found",
and creates the layer only on "not found". No behavior change.

### Chunk 03: one bulk-outcome helper
New host-free `Core/BulkOutcome.cs` holds each action's field names and error wording and the rule
for when a call failed. Its tests write the replies out whole. No reply changed: the new code was
also compared, outside the suite, with the replaced blocks over every mix of up to three ids'
outcomes.

**Decisions** (inferred by the coordinator under the owner's 2026-12-22 ruling): a bad color is
refused even when a material of that name already exists, because every input is validated before
the first mutation; a bad `emission` is refused as the base color already is. The "(emission)"
suffix is the builder's choice, because `material_create` takes two colors.

## Consumer note
breaking: `rhino_render material_instantiate` with a color that does not parse, and
`material_create` with an `emission` that does not parse, are now errors and create nothing.
Before, both succeeded without that color. `material_instantiate` replies gain `notApplied` and `note`.
