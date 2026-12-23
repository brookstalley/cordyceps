---
artifact: build-plan
version: 2
scope: rhino-server-smalls
branch: fix/rhino-server-smalls
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/observability-strategy.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because Chunks 01 to 05 share the two Rhino tool classes and the bulk-reply helper; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — Rhino replies say what was and was not done; three small server fixes

Branch: `fix/rhino-server-smalls` (off `develop` at 57ec060). One PR.
Critic mode: one `cumulative` review at the end; Chunk 07 is `cumulative-final`.

## Goals

- **Response taken:** proceed, citing #153 to #163 and the owner's ruling of 2026-12-22 to use best
  judgment. The issues are the spec; there was no separate triage.
- **Product:** a reply tells the calling agent truthfully what was and was not done. The agent acts
  on replies with nobody watching, so a reply that is slightly wrong sends it on in the wrong
  direction. An argument the tool cannot read is an error that names it, never a default.
- **Architecture:** the bulk replies stay in one shape, `src/Cordyceps/Core/BulkOutcome.cs`. The
  accepted boolean spellings are written once, in a host-free `Core` file both sides can use.
- **Out of scope:** the Grasshopper tool classes and `ToolHelpers.cs` beyond their boolean
  arguments, `ObjectResolver.cs` and `GetServerInstructions()` (other tracks); what
  `McpServer.Stop()` does to connections (#121).
- **Inferences** (made by the builder under the owner's 2026-12-22 ruling, for the boundary review
  to show the owner, unless marked as the coordinator's):
  1. (Coordinator.) Unreadable boolean text is an error naming the argument and the accepted
     spellings. The spellings are those the strict parser already took: true/false, 1/0, yes/no,
     case ignored, surrounding spaces ignored. Why: they are what the canvas tools already print.
  2. An empty string counts as "not given", as JSON `null` does. Why: every optional colour, name
     and boolean in these tools already reads it so, and it states no wish the call could go
     against. Text of only spaces is unreadable, and refused.
  3. Every unreadable boolean in a call is named in one error, before the action runs, including one
     the chosen action does not take. Why: the caller fixes them all at once, and garbage is never
     evidence of what was meant.
  4. (Coordinator.) The three Grasshopper arguments that used the lenient parser (`fit` and
     `transparent` of `gh_document`, `clear` of `gh_inspect`) refuse unreadable text too, and the
     lenient parser is gone. Why: #156 asks it of every boolean argument, and a parser that turns a
     typo into a default would be called again. What it read, true/false and 1/0, reads the same.
  5. `material_apply` keeps `total`, `succeeded` and `material`; `failed` becomes the list of ids and
     `notFound` is added. Why: only the field that was wrong changes type. Breaking.
  6. `bbox` given ids of which some name nothing answers `success: false` with `notFound` and still
     gives the box of the rest. Why: the contract says a per-id action fails when any id failed, and
     a box that silently covers fewer objects than asked is the defect. Breaking. (Coordinator.)
     `rhino_render zoom` with `ids` had the same silent skip and follows the same rule: the view is
     fitted to the objects found, and the call fails when any id was not one of them. Breaking.
  7. (Coordinator.) A call fails on what the caller named, and `layer_delete` names the layer; the
     objects on it are a consequence, like the matches of a filter. So the call succeeds when the
     layer went, and an object Rhino refused is in `skipped` with where it is now, counted in `note`.
     But with `deleteObjects=true` the refusals are known beforehand (fact 4), so an object Rhino
     would keep refuses the whole call before anything changes, named in `failed` with the reason.
     Why: deleting the layer and leaving some of its objects elsewhere is not what was asked. A move
     is not refused beforehand, because nothing documents which moves Rhino refuses. Both lists hold
     at most 50, with the full count in the text. What would keep the layer itself is checked first, over
     every layer below it, whatever `deleteObjects` says: a layer below that holds an object, or a
     linked model, refuses the call by name (fact 4). Empty layers below go with it, as Rhino
     documents, and are listed. A locked empty one is not refused: nothing documents that it matters.
     Breaking.
  8. `place_image` with `replace=true` names the old pictures by name, not id, so one Rhino will not
     delete is skipped, listed in `notReplaced`, counted in `note`, and the call succeeds, as the
     other calls made by filter do.
  9. `layer_set` compares the layer before and after. `modified` holds what changed, `alreadySet` what
     already had the requested value, `notApplied` what Rhino ignored; any `notApplied` makes the
     reply `success: false`. It does not refuse to hide the current layer beforehand, because what
     Rhino does then is documented for `LayerTable.Modify` and not for the property setter used here.
     Under a hidden or locked parent, `note` adds what the layer will be once the parent is shown or
     unlocked (`GetPersistentVisibility`, `GetPersistentLocking`), because the parent hides that now.
  10. `objects` reads hidden objects only when `includeHidden` is true. Why: the hidden enumeration
      also returns objects on hidden layers, which `includeHidden=false` leaves out today.
  11. The first accept failure is retried at once and only consecutive ones wait, doubling from
      100 ms to 5 s. Why: one transient failure must not delay the next client.
  12. Every warning and error written while a request is handled names the port, not only the three
      entries #162 names. Why: the reader's question is the same for each of them.
- **Facts this plan rests on** (verify-api: RhinoCommon 8.0.23304.9001, the referenced package, XML
  docs and decompiled code; the installed 8.38.26343 agrees where checked):
  1. `ObjectTable.FindId`: "Deleted objects cannot be found by id." So a deleted object did not reach
     `bbox` (#153) or `material_apply` (#157) if the documentation holds: it was skipped as a missing
     id is. What is wrong there is that the skip was silent. It is the only lookup by id in both
     actions, and the lookup they now share also checks `IsDeleted`. `objects` enumerates with
     `DeletedObjects` unset and checks it too.
  2. `ObjectTable.GetEnumerator()` uses a default `ObjectEnumeratorSettings`, whose state is
     `normal_or_locked_objects`. Hidden objects, and objects on hidden layers, are never returned, so
     #155 is real.
  3. The `Layer` setters copy the layer, change the copy and commit it. When Rhino refuses the commit
     the copy is kept, so reading the same `Layer` back gives the requested value. The reply must read
     the layer from the table again (#154), and each setting needs a fresh `Layer`, or a refused one
     is committed again with the next.
  4. `ObjectTable.Delete(obj, quiet)` passes `ignoreModes: false`, documented as "objects that are
     locked, hidden, or on locked or hidden layers are not deleted". `RhinoObject.IsDeletable` and
     `IsReference` name the other objects that cannot be deleted. `ModifyAttributes` documents no such
     rule. `LayerTable.Delete` is documented to fail for the
     current layer and for one with active geometry on it. For layers below it, the documentation of
     `rhinoscriptsyntax.DeleteLayer`, which makes the same call, says: "Any layers that are children of
     the specified layer will also be removed if they are also empty." `Layer.GetChildren(true)` is
     documented to return layers at every depth; `IsChildOf` has no documentation, so it is not used.
  5. `LightTable.FindId` returns null for a deleted light and for an object that is not a light.
- **Level:** High for the decisions and replies; Medium for what Rhino refuses in practice, which only
  a live run shows.

## Status

- [x] Chunk 01: refuse a boolean argument that cannot be read
- [x] Chunk 02: material_apply, bbox and the light actions report ids truthfully
- [x] Chunk 03: layer_delete and place_image name what Rhino refused
- [x] Chunk 04: layer_set reports what the layer really became
- [x] Chunk 05: objects lists hidden objects
- [x] Chunk 06: back off on repeated accept failures and name the port in request logs
- [x] Chunk 07: the testing guide says what a missing parameter returns

### Chunk 01: refuse a boolean argument that cannot be read

#156. Depends on nothing.

- new `src/Cordyceps/Core/BoolArguments.cs`, host-free, linked and tested: the accepted spellings, one
  parse, and a reader that collects every unreadable argument of a call.
- `src/Cordyceps/Core/ParseHelpers.cs`: the strict parser uses those spellings.
- `src/Cordyceps/Core/LayerInputs.cs`, `src/Cordyceps/Tools/Unified/RhinoSceneTool.cs`,
  `src/Cordyceps/Tools/Unified/RhinoRenderTool.cs`,
  `src/Cordyceps/Tools/Unified/RhinoRenderTool.Settings.cs` and
  `src/Cordyceps/Tools/Unified/RhinoRenderTool.Lights.cs`: every boolean argument is read through it
  before the action runs.
- `src/Cordyceps/Tools/Unified/GhDocumentTool.cs` (`fit`, `transparent`) and
  `src/Cordyceps/Tools/Unified/GhInspectTool.cs` (`clear`): the same. The lenient parser is removed.
- The other error texts that list the spellings take them from the same constant.

Done when: the tests and the Release build pass, a test over the tools' source shows every boolean
argument read strictly and refused before the action runs, finding the arguments by the calls that read them, and the live check is written under "Held for
the wave records commit".

### Chunk 02: material_apply, bbox and the light actions report ids truthfully

#157, #153, #160, and `rhino_render zoom`, which the boundary review found with the same defect. After Chunk 01. **Foreign API:** RhinoCommon.

- `src/Cordyceps/Core/BulkOutcome.cs`: `material_apply`, `bbox` and `zoom` as bulk actions, and a light action
  says an id matches no light.
- `src/Cordyceps/Tools/Unified/RhinoRenderTool.Materials.cs` and
  `src/Cordyceps/Tools/Unified/RhinoSceneTool.cs`: both run through it.

Done when:

0. verify-api: facts 1 and 5 are read in the referenced package.
1. The pinned replies and the Release build pass and the live check is written under "Held for the
   wave records commit".

### Chunk 03: layer_delete and place_image name what Rhino refused

#158, #159. After Chunk 02. **Foreign API:** RhinoCommon.

- `src/Cordyceps/Core/BulkOutcome.cs`: the capped list and the counts are readable, so a reply that is
  not a plain bulk reply can use them.
- new `src/Cordyceps/Core/LayerReplies.cs`, host-free, linked and tested: what keeps a layer
  or an object from being deleted, and the `layer_delete` replies.
- `src/Cordyceps/Tools/Unified/RhinoSceneTool.Layers.cs` and
  `src/Cordyceps/Tools/Unified/RhinoSceneTool.PlaceImage.cs`; the old pictures are chosen before the
  new one is added.

Done when:

0. verify-api: fact 4 is read in the referenced package.
1. As Chunk 02.

### Chunk 04: layer_set reports what the layer really became

#154. After Chunk 03. **Foreign API:** RhinoCommon.

- `src/Cordyceps/Core/LayerReplies.cs`: the comparison of requested, before and after.
- `src/Cordyceps/Tools/Unified/RhinoSceneTool.Layers.cs`: one fresh layer per setting, then a read back.

Done when:

0. verify-api: fact 3 is read in the decompiled package.
1. As Chunk 02.

### Chunk 05: objects lists hidden objects

#155. After Chunk 01. **Foreign API:** RhinoCommon.

- `src/Cordyceps/Tools/Unified/RhinoSceneTool.cs`.

Done when:

0. verify-api: fact 2 is read in the decompiled package.
1. The Release build passes and the live check is written under "Held for the wave records commit".
   No host-free test can show which objects Rhino enumerates.

### Chunk 06: back off on repeated accept failures and name the port in request logs

#161, #162. Depends on nothing.

- new `src/Cordyceps/Core/AcceptBackoff.cs`, host-free, linked and tested: the delay for the n-th
  consecutive failure, and a wait that a stop ends at once.
- `src/Cordyceps/McpServer.cs`: the listener loop and the request log entries. `Stop()` is unchanged.

Done when: the tests and the Release build pass.

### Chunk 07: the testing guide says what a missing parameter returns

#163. **Type:** cumulative-final.

- `src/Cordyceps/Knowledge/McpTestingGuide.md`: only an unknown tool or an unknown method is a protocol
  error; a missing or wrong argument is a tool result.

Done when: the guide agrees with `src/Cordyceps/McpServer.cs` and
`src/Cordyceps/Core/ToolArgumentBinder.cs`, and the cumulative review passes.

## Held for the wave records commit

Applied on 2026-12-22 in the records commit `records-sweep-2`: the bullets are in `CHANGELOG.md`
under `[Unreleased]`, the live checks are VRF-042 and VRF-043 in
`.prawduct/operator-verification.md`, and VRF-035 step 1 is amended as written here. Corrected
against the merged code: the booleans bullet says which arguments are read before the action runs
(`gh_document`'s `enabled` and `allowSideEffects` are read only by their actions); `place_image`
names old objects of that name, which need not be pictures; the light-error bullet is folded into
the existing bulk-action bullet, because no release had the text it replaced. Do not apply it again.
