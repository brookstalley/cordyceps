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

- [ ] Chunk 01: refuse a boolean argument that cannot be read
- [ ] Chunk 02: material_apply, bbox and the light actions report ids truthfully
- [ ] Chunk 03: layer_delete and place_image name what Rhino refused
- [ ] Chunk 04: layer_set reports what the layer really became
- [ ] Chunk 05: objects lists hidden objects
- [ ] Chunk 06: back off on repeated accept failures and name the port in request logs
- [ ] Chunk 07: the testing guide says what a missing parameter returns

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

The coordinator decided on 2026-12-22 that `CHANGELOG.md` and `.prawduct/operator-verification.md` are
written in one records commit per wave, because several PRs appending to the same place collide at merge.
The text below is applied there. Each chunk adds its own as it is built.

### Amended step for VRF-035 in `.prawduct/operator-verification.md`

Step 1 of VRF-035 quotes an error text this plan changed, and its question about `modified` is asked by
step 7 of the first entry below. It is replaced with:

1. **layer_set refuses whole:** `layer_create name='L' color='#000000'`, then `rhino_scene(action='layer_set',
   name='L', color='#FF0000', visible='maybe')` answers `Invalid 'visible' value: 'maybe'. Use true/false, 1/0,
   or yes/no.`; `layers` shows `L` still black. Same with `locked='maybe'`, which names `locked`.

### CHANGELOG, under `[Unreleased]`

**Changed**

- **Breaking: a boolean argument that cannot be read is an error** - `rhino_scene` (except `layer_set`), `gh_document` (`fit`, `transparent`) and `gh_inspect` (`clear`) read `maybe`, `on` or a typo as the argument's default, so `layer_delete deleteObjects='maybe'` went ahead with a value nobody chose. Every boolean argument of these tools and of `rhino_render` now takes `true`/`false`, `1`/`0` or `yes`/`no` (any case); anything else answers `Invalid 'deleteObjects' value: 'maybe'. Use true/false, 1/0, or yes/no.` and nothing changes. `yes` and `no` now mean what they say where they used to give the default, and `layer_set` and the `rhino_render` actions `settings`, `ground`, `sun` and `skylight` take them and `1`/`0`, which they refused. Those four already refused other text, but could set the values before it first; now nothing is set, and the error text is the one above. An unreadable boolean refuses the call even when the chosen action does not use it. An empty string or `null` still means "not given" ([#156](https://github.com/brookstalley/cordyceps/issues/156)).
- **Breaking: `material_apply` lists ids instead of counting failures** - `failed` was a number. It is now the list of objects Rhino refused to change (`<id>: Rhino refused the change`), null when there are none, and ids that name nothing are in the new `notFound`. A failed call also carries an `error`, `material` is left out when nothing was changed, and a repeated id counts once in `total` and `succeeded` ([#157](https://github.com/brookstalley/cordyceps/issues/157)).
- **Breaking: `bbox` fails when it could not measure every id** - Ids that name nothing were skipped without a word, so the box could cover fewer objects than asked. They are now in `notFound`, objects with no valid box are in `failed`, and either makes the reply `success: false` with an `error`; `min`, `max`, `center` and `size` still describe the `objectCount` objects that were measured. An empty `ids` list is an error ([#153](https://github.com/brookstalley/cordyceps/issues/153)).
- **Breaking: `rhino_render zoom` with `ids` fails when it could not use every id** - Ids that name nothing were skipped and the reply was `success: true`, so a capture could be missing objects the agent believed it had framed. They are now in `notFound`, objects with no valid box are in `failed`, and either makes the reply `success: false` with an `error`. The view is still fitted to the `objectCount` objects found; when there are none it is not changed. An empty `ids` list is an error.
- **Breaking: `layer_delete` is refused when a layer below it holds objects** - Rhino keeps such a layer, but its own objects had been deleted or moved by the time it said so. The call now changes nothing and names the layers in the way, with how many objects each holds. Empty layers below still go with it, and are listed in the new `childLayersDeleted` ([#158](https://github.com/brookstalley/cordyceps/issues/158)).
- **Breaking: `layer_delete deleteObjects=true` is refused when an object on the layer cannot be deleted** - It deleted the objects it could, left the locked and hidden ones, and did not say which. When Rhino would keep any object on the layer (locked, hidden, or on a locked or hidden layer), the call is now refused before anything changes, with up to 50 of them in `failed` and the reason for each. Unlock and show them, then repeat ([#158](https://github.com/brookstalley/cordyceps/issues/158)).
- **`layer_delete` says where an object it could not move is** - Objects Rhino refused were only missing from the count. `success` still means the layer went; up to 50 refused objects are now in `skipped`, each with the layer it is on, and `note` counts them ([#158](https://github.com/brookstalley/cordyceps/issues/158)).
- **Breaking: `layer_set` reports what the layer became** - `modified` listed every setting given, also one Rhino ignored, such as hiding the current layer. It now lists only what changed. `alreadySet` lists what already had that value, and `notApplied` what Rhino ignored, which makes the reply `success: false` with an `error`. `color`, `visible` and `locked` are read back from the document. Under a hidden or locked parent layer, the new `note` says what the layer will be once the parent is shown or unlocked ([#154](https://github.com/brookstalley/cordyceps/issues/154)).
- **Breaking: `light_set` and `light_delete` say an id matches no light** - When some ids were wrong the error said they "do not exist in the document", which is untrue of an object that is not a light. It now says "N of M match no light in the document (see notFound)" ([#160](https://github.com/brookstalley/cordyceps/issues/160)).

**Fixed**

- **`objects` lists hidden objects** - `includeHidden` is true by default, but hidden objects never appeared. They are now listed with `visible: false`, and so are objects on hidden layers. A listing can therefore be longer than before; pass `includeHidden='false'` for the old result ([#155](https://github.com/brookstalley/cordyceps/issues/155)).
- **`place_image replace=true` names the old pictures it could not delete** - A locked or hidden picture stayed in the scene beside the new one with nothing said. Up to 50 are now in `notReplaced`, and `note` counts them. The call still succeeds, because the new picture was placed ([#159](https://github.com/brookstalley/cordyceps/issues/159)).
- **A server that cannot accept connections no longer spins** - Repeated failures retried without pause, using a full core and flooding the log. The first failure is still retried at once; after that the server waits 100 ms, doubling up to 5 s, until a connection works ([#161](https://github.com/brookstalley/cordyceps/issues/161)).
- **Request warnings and errors in the log name their port** - With several Cordyceps components sharing one log, a request error did not say which server it came from ([#162](https://github.com/brookstalley/cordyceps/issues/162)).
- **The MCP testing guide says what a bad argument returns** - It called a missing required parameter a JSON-RPC protocol error. That, an unknown argument and an unreadable value are tool results with `isError: true`; only a request that reaches no tool is a protocol error ([#163](https://github.com/brookstalley/cordyceps/issues/163)).

### Entries for `.prawduct/operator-verification.md`

#### VRF-NNN — rhino-server-smalls Chunks 01–05 — Rhino replies against what Rhino really did

**Status:** pending
**Added:** 2026-12-22 (rhino-server-smalls)
**Where to verify:** Rhino 8 + Grasshopper with the Cordyceps component placed and an MCP client connected.

**Why this needs a human:** the parsing, the comparisons and every reply are unit-tested host-free
(`Core/BoolArguments`, `Core/BulkOutcome`, `Core/LayerReplies`). Which objects Rhino enumerates or
refuses, what a layer does when it is told to hide while current, and that the tools feed the helpers
correctly are facts of the running host, taken here from the SDK's documentation and decompiled code.

**Verify** (in an empty Rhino document with a few boxes):

1. **Booleans:** `layer_create name='L'`, move a box onto it, then `layer_delete name='L'
   deleteObjects='maybe'` answers `Invalid 'deleteObjects' value: 'maybe'. Use true/false, 1/0, or
   yes/no.`; the layer and the box are still there. `layer_delete name='L' deleteObjects='yes'` deletes both.
   `rhino_render(action='ground', enabled='maybe')` answers the same way and changes nothing.
   `gh_document(action='capture_canvas', fit='maybe')` writes no file, and
   `gh_inspect(action='log', clear='maybe')` leaves the log as it was; both name the argument.
2. **Deleted and stale ids:** delete a box and keep its id. `bbox` with that id and a live one answers
   `success: false`, the deleted id in `notFound`, `objectCount: 1` and the box of the live one.
   `rhino_render(action='material_apply')` with the same two answers `total: 2`, `succeeded: 1`, the
   deleted id in `notFound`, and the live box has the material. Both with live ids only answer
   `success: true`. `rhino_render(action='zoom')` with the same two ids fits the view to the live box and
   answers `success: false`, `objectCount: 1`, the deleted id in `notFound`; with only the deleted id the
   view does not move.
3. **Locked object, material_apply:** lock a box and apply a material to it. Record whether Rhino
   refuses: a refusal answers `success: false` with the id in `failed`, and `success: true` must mean
   the box has the material.
4. **Lights:** `light_set intensity=0.5` with a light's id and a box's id answers `success: false`, "1 of 2
   match no light in the document (see notFound)", and the light changed.
5. **layer_delete:** put a free, a locked and a hidden box on layer `D`. `layer_delete name='D'
   deleteObjects='true'` answers `success: false`, the locked and the hidden one in `failed` with the
   reason, and the layer and all three boxes are still there. Unlock and show them, lock the layer, and
   repeat: refused again, all three in `failed`. Unlock the layer and repeat: `success: true`,
   `objectsDeleted: 3`, no layer `D`. Then put the same three kinds of box on a layer `E` and use
   `deleteObjects='false'`: record whether Rhino moves the locked and the hidden one. Any it refused is
   in `skipped` with the layer it is really on, and `success` agrees with whether `E` is gone.
   **Layers below it:** make `P`, `P::Empty` and `P::Full`, with a box on `P` and one on `P::Full`.
   `layer_delete name='P'`, with `deleteObjects` `'true'` and then `'false'`, answers `success: false` naming
   `P::Full` (1 object) and nothing has changed. Move that box to a new `P::Empty::Deep`: the same, naming
   `P::Empty::Deep`. Delete that box, lock `P::Empty`, make `P::Full`
   the current layer and run it with `'true'`: record whether Rhino deletes the locked layer; the expected
   reply is `success: true` with all three in `childLayersDeleted`, and the panel shows none. Then confirm
   the premise by hand: with a box on a child layer, does Rhino itself refuse to delete the parent
   (`rhinoscriptsyntax.DeleteLayer('P')` in a script answers False)?
6. **place_image:** place a picture with a `name`, lock it, and place it again with `replace='true'`:
   `success: true`, `replaced: 0`, the locked one in `notReplaced`, a `note` counting it, two pictures
   in the scene. Unlock both and repeat: `replaced: 2`, `notReplaced: null`, one picture.
7. **layer_set on the current layer:** `layer_set visible='false'` on the current layer. If Rhino ignores
   it: `success: false`, `notApplied: ["visible"]`, `visible: true`, and an error naming the current
   layer. If Rhino hides it: `modified: ["visible"]`. The Layers panel must agree with the reply. Same
   with `locked='true'`, and with a color in the same call: the color is in `modified` and did change.
8. **layer_set, already so and under a hidden parent:** `layer_set visible='true'` on a visible layer
   answers `alreadySet: ["visible"]`, `modified: []`. Hide a parent layer, then `layer_set visible='true'`
   on its child, then `visible='false'`: record both replies, then show the parent. The child must be what
   the `note` of the last reply said it would be.
9. **Hidden objects:** hide one box, and put another on a hidden layer. `objects` lists both with
   `visible: false`, and the free ones with `visible: true`. `objects includeHidden='false'` lists neither.

#### VRF-NNN — rhino-server-smalls Chunk 06 — the listener still accepts and stops promptly; logs name the port

**Status:** pending
**Added:** 2026-12-22 (rhino-server-smalls)
**Where to verify:** Rhino 8 + Grasshopper with two Cordyceps components on two ports.

**Why this needs a human:** the delays and the wait's response to a stop are unit-tested host-free
(`Core/AcceptBackoff`). That the loop in `McpServer.cs` uses them correctly was only read, and a
failing accept cannot be provoked on demand.

**Verify:**

1. **Port in the log:** send `curl -X POST http://127.0.0.1:<second port>/mcp -H 'Accept: application/json'
   -d 'not json'`. It answers 400, and `gh_inspect(action='log')` has `Malformed request (port <second port>)`.
2. **Stop and start:** change one component's `HttpPort` input to a free port and back several times. Each
   stop is prompt, the old port is free at once, and the server answers on the new one. The log has no `Listener error`.
