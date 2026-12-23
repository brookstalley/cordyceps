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
- **Out of scope:** the Grasshopper tool classes, `ToolHelpers.cs`, `ObjectResolver.cs` and
  `GetServerInstructions()` (other tracks); what `McpServer.Stop()` does to connections (#121). The
  Grasshopper callers of the lenient parser are listed under Chunk 01 for a later track, so #156
  is closed here for the Rhino tools only.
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
  4. The lenient parser (unreadable text takes the default) is left as it is, with its tests, for the
     three Grasshopper arguments that still use it. Why: it is their contract until they convert.
  5. `material_apply` keeps `total`, `succeeded` and `material`; `failed` becomes the list of ids and
     `notFound` is added. Why: only the field that was wrong changes type. Breaking.
  6. `bbox` given ids of which some name nothing answers `success: false` with `notFound` and still
     gives the box of the rest. Why: the contract says a per-id action fails when any id failed, and
     a box that silently covers fewer objects than asked is the defect. Breaking.
  7. `layer_delete` names a layer, not objects, so at most 50 refused objects are listed, in `failed`.
     The call fails when any object was refused, also if the layer itself went. Why: the caller asked
     for the objects to be deleted or moved too, so "done" would be untrue.
  8. `place_image` with `replace=true` names the old pictures by name, not id, so one Rhino will not
     delete is skipped, listed in `notReplaced`, counted in `note`, and the call succeeds, as the
     other calls made by filter do.
  9. `layer_set` compares the layer before and after. `modified` holds what changed, `alreadySet` what
     already had the requested value, `notApplied` what Rhino ignored; any `notApplied` makes the
     reply `success: false`. It does not refuse to hide the current layer beforehand, because what
     Rhino does then is documented for `LayerTable.Modify` and not for the property setter used here.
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
     id is. What is wrong there is that the skip was silent. The lookup keeps its `IsDeleted` check.
  2. `ObjectTable.GetEnumerator()` uses a default `ObjectEnumeratorSettings`, whose state is
     `normal_or_locked_objects`. Hidden objects, and objects on hidden layers, are never returned, so
     #155 is real.
  3. The `Layer` setters copy the layer, change the copy and commit it. When Rhino refuses the commit
     the copy is kept, so reading the same `Layer` back gives the requested value. The reply must read
     the layer from the table again (#154), and each setting needs a fresh `Layer`, or a refused one
     is committed again with the next.
  4. `ObjectTable.Delete(obj, quiet)` does not delete objects that are locked, hidden, or on a locked
     or hidden layer (the documentation of `ignoreModes`).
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
- Left for a later track, all in files this one may not edit: `fit` (`capture_canvas`) and
  `transparent` (`capture_viewport`) in `src/Cordyceps/Tools/Unified/GhDocumentTool.cs`, and `clear`
  (`log`) in `src/Cordyceps/Tools/Unified/GhInspectTool.cs`.

Done when: the tests and the Release build pass, no Rhino tool file calls the lenient parser or
`bool.TryParse`, and the live check is written under "Held for the wave records commit".

### Chunk 02: material_apply, bbox and the light actions report ids truthfully

#157, #153, #160. After Chunk 01. **Foreign API:** RhinoCommon.

- `src/Cordyceps/Core/BulkOutcome.cs`: `material_apply` and `bbox` as bulk actions, and a light action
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
- new `src/Cordyceps/Core/LayerReplies.cs`, host-free, linked and tested: the `layer_delete` reply.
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

VRF-035 step 1 also needs amending there: `visible='maybe'` now answers `Invalid 'visible' value: 'maybe'. Use
true/false, 1/0, or yes/no.`, and its question about `modified` is answered by the first entry below.

### CHANGELOG, under `[Unreleased]`

**Changed**

- **Breaking: a Rhino boolean argument that cannot be read is an error** - `rhino_scene` and `rhino_render` read `maybe`, `on` or a typo as the argument's default, so `layer_delete deleteObjects='maybe'` went ahead with a value nobody chose. Every boolean argument of both tools now takes `true`/`false`, `1`/`0` or `yes`/`no` (any case); anything else answers `Invalid 'deleteObjects' value: 'maybe'. Use true/false, 1/0, or yes/no.` and nothing changes. `yes` and `no` now mean what they say where they used to give the default, and `layer_set` takes them and `1`/`0`, which it refused. An empty string or `null` still means "not given" ([#156](https://github.com/brookstalley/cordyceps/issues/156)).
- **Breaking: `material_apply` lists ids instead of counting failures** - `failed` was a number. It is now the list of objects Rhino refused to change (`<id>: Rhino refused the change`), null when there are none, and ids that name nothing are in the new `notFound`. A failed call also carries an `error`, `material` is left out when nothing was changed, and a repeated id counts once in `total` and `succeeded` ([#157](https://github.com/brookstalley/cordyceps/issues/157)).
- **Breaking: `bbox` fails when it could not measure every id** - Ids that name nothing were skipped without a word, so the box could cover fewer objects than asked. They are now in `notFound`, objects with no valid box are in `failed`, and either makes the reply `success: false` with an `error`; `min`, `max`, `center` and `size` still describe the `objectCount` objects that were measured. An empty `ids` list is an error ([#153](https://github.com/brookstalley/cordyceps/issues/153)).
- **Breaking: `layer_delete` fails when an object on the layer was left behind** - Objects Rhino would not delete or move (locked, hidden, or on such a layer) were only missing from the count. Up to 50 are now listed in `failed`, the `error` says how many there were, and the reply is `success: false` even when the layer itself went; `layerDeleted` says whether it did ([#158](https://github.com/brookstalley/cordyceps/issues/158)).
- **Breaking: `layer_set` reports what the layer became** - `modified` listed every setting given, also one Rhino ignored, such as hiding the current layer. It now lists only what changed. `alreadySet` lists what already had that value, and `notApplied` what Rhino ignored, which makes the reply `success: false` with an `error`. `color`, `visible` and `locked` are read back from the document ([#154](https://github.com/brookstalley/cordyceps/issues/154)).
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
2. **Deleted and stale ids:** delete a box and keep its id. `bbox` with that id and a live one answers
   `success: false`, the deleted id in `notFound`, `objectCount: 1` and the box of the live one.
   `rhino_render(action='material_apply')` with the same two answers `total: 2`, `succeeded: 1`, the
   deleted id in `notFound`, and the live box has the material. Both with live ids only answer
   `success: true`.
3. **Locked object, material_apply:** lock a box and apply a material to it. Record whether Rhino
   refuses: a refusal answers `success: false` with the id in `failed`, and `success: true` must mean
   the box has the material.
4. **Lights:** `light_set intensity=0.5` with a light's id and a box's id answers `success: false`, "1 of 2
   match no light in the document (see notFound)", and the light changed.
5. **layer_delete:** put a free, a locked and a hidden box on layer `D`. `layer_delete name='D'
   deleteObjects='true'`: `objectsDeleted: 1`, both others in `failed`, `success: false`. Record
   `layerDeleted` and what became of the two boxes. Repeat on a layer `E` with `deleteObjects='false'`:
   record whether Rhino moves the locked and the hidden one; any it refused is in `failed`.
6. **place_image:** place a picture with a `name`, lock it, and place it again with `replace='true'`:
   `success: true`, `replaced: 0`, the locked one in `notReplaced`, a `note` counting it, two pictures
   in the scene. Unlock both and repeat: `replaced: 2`, `notReplaced: null`, one picture.
7. **layer_set on the current layer:** `layer_set visible='false'` on the current layer. If Rhino ignores
   it: `success: false`, `notApplied: ["visible"]`, `visible: true`, and an error naming the current
   layer. If Rhino hides it: `modified: ["visible"]`. The Layers panel must agree with the reply. Same
   with `locked='true'`, and with a color in the same call: the color is in `modified` and did change.
8. **layer_set, already so and under a hidden parent:** `layer_set visible='true'` on a visible layer
   answers `alreadySet: ["visible"]`, `modified: []`. Hide a parent layer, then `layer_set visible='true'`
   on its child: record the reply and whether the panel agrees.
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
