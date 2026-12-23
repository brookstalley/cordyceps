---
schema: 1
type: fix
scope: rhino-server-smalls
date: 2026-12-22
title: Rhino replies say what was and was not done; the listener backs off and request logs name their port
closes: [brookstalley/cordyceps#153, brookstalley/cordyceps#154, brookstalley/cordyceps#155, brookstalley/cordyceps#156, brookstalley/cordyceps#157, brookstalley/cordyceps#158, brookstalley/cordyceps#159, brookstalley/cordyceps#160, brookstalley/cordyceps#161, brookstalley/cordyceps#162, brookstalley/cordyceps#163]
---
**Why:** an agent acts on a tool's reply with nobody watching. Several Rhino replies were wrong in
small ways: an unreadable boolean became the default, skipped ids and refused objects went unsaid, and
`layer_set` claimed changes Rhino had ignored. Each sends the agent on in the wrong direction. Three
small server items came along: a listener that retried without pause, request errors that did not say
which of several servers they came from, and a testing guide that was wrong about bad arguments.

### Chunk 01: refuse a boolean argument that cannot be read (#156)
**Breaking.** `Core/BoolArguments.cs` holds the accepted spellings and one reader, which names every
unreadable boolean of a call in one error. `rhino_scene`, `rhino_render`, `gh_document` (`fit`,
`transparent`) and `gh_inspect` (`clear`) read their booleans through it before the action runs. The strict
`TryParseBool` forwards to it with the same spellings, and every error that lists the spellings takes them
from it. The lenient `ParseBool` has no caller left and is removed; what it read, true/false and 1/0, reads
the same.

### Chunk 02: material_apply, bbox and the light actions report ids truthfully (#157, #153, #160)
**Breaking.** `material_apply`, `bbox` and `rhino_render zoom` with `ids` answer through
`Core/BulkOutcome.cs`, like their siblings; `zoom` is in no issue, and skipped ids the way `bbox` did. A
light action says an id matches no light, since the id may name an object that is not one. #153 and
#157 suspected that deleted objects were measured or counted as changed. `ObjectTable.FindId` is
documented not to find deleted objects, so by the documentation they were skipped, as stale ids were;
the defect was the silence. Both actions now also check for a deleted object themselves.

### Chunk 03: layer_delete and place_image name what Rhino refused (#158, #159)
**Breaking** for `layer_delete`. `Core/LayerReplies.cs` decides what keeps an object from being deleted
and composes the replies: with `deleteObjects=true` such an object refuses the call before anything
changes, and otherwise the call succeeds when the layer went. A layer below it that holds objects, or a
linked model, refuses the call first, because Rhino would keep the layer after its objects had gone. Empty
layers below go with it and are now listed. `place_image` picks the old
pictures before it adds the new one and still deletes them after.

### Chunk 04: layer_set reports what the layer really became (#154)
**Breaking.** The reply compares the layer before and after, both read from the document's table,
because a RhinoCommon `Layer` keeps a value that Rhino refused and reads it back as if applied. Under a
hidden or locked parent, `note` says what the layer will be once the parent no longer decides it.

### Chunk 05: objects lists hidden objects (#155)
RhinoCommon's default enumeration never returns hidden objects or objects on hidden layers, so
`includeHidden`, true by default, had no effect.

### Chunk 06: back off on repeated accept failures; name the port (#161, #162)
`Core/AcceptBackoff.cs` decides the delay and holds a wait that a stop ends at once.
`McpServer.Stop()` is unchanged. Every warning and error written while a request is accepted or
handled names the port.

### Chunk 07: the testing guide says what a missing parameter returns (#163)
Documentation only.

**Tests:** new `BoolArgumentsTests`, `LayerRepliesTests` and `AcceptBackoffTests`, and
`BooleanArgumentGuardTests`, which reads the tools' source because no test can call them; `BulkOutcomeTests`
gains the new actions. Two contracts changed on purpose. In `LayerInputsTests`, `1` for `locked` is now
accepted, so the refusal case uses `2`, and the error texts are the new ones. In `BulkOutcomeTests`, the
partial-failure text of `light_set` and `light_delete` is the new one. `ParseBool_Lenient` went with the
parser it tested; `BoolArgumentsTests` holds what that parser read to the same results.

**Decisions** (inferred by the builder under the owner's 2026-12-22 ruling, except those marked as the
coordinator's; the reasons are in the plan's Goals):
- (Coordinator.) Unreadable boolean text is an error in every tool, and the spellings are the ones the strict parser already took.
- An empty string means "not given", as `null` does; text of only spaces is unreadable.
- An unreadable boolean refuses the call even when the chosen action does not take it.
- `material_apply` keeps `total`, `succeeded` and `material`; only `failed` changes type.
- `bbox` with some bad ids fails and still gives the box of the rest. (Coordinator.) `zoom` follows it.
- (Coordinator.) `layer_delete` succeeds when the layer went, because the layer is what the caller named; an
  object Rhino refused is listed with where it is now. With `deleteObjects=true` the documentation says
  which objects Rhino keeps, so one of those refuses the call before anything changes, and so does a
  layer below that holds objects, whatever `deleteObjects` says.
- `place_image` succeeds when an old picture stays, because the caller named it by name, not id.
- `layer_set` tries to hide or lock the current layer and reports the result, rather than refusing
  first: what Rhino does there is documented for another call, not for the setter used here.
- The first accept failure is retried at once; later ones wait 100 ms, doubling to 5 s.

**Verification:** the decisions and replies are unit-tested and the Release build has no warnings. How
the tools feed those helpers, what Rhino refuses, #155 as a whole and the listener loop itself were only
read, against the documentation and decompiled code of the referenced RhinoCommon. The live checks and the
`CHANGELOG.md` text are held in the plan ("Held for the wave records commit") for the coordinator.

## Consumer note
Those marked breaking were inferred as such by the builder, not ruled by the owner.
- Breaking: every boolean argument of `rhino_scene` and `rhino_render`, `fit` and `transparent` of
  `gh_document` and `clear` of `gh_inspect` must be `true`/`false`, `1`/`0` or
  `yes`/`no`. Anything else is an error and nothing changes; leave the argument out for the default.
- Breaking: `material_apply` `failed` is a list or null, not a number. Count its entries, and read
  `notFound` for ids that name nothing. `material` is absent when nothing was changed.
- Breaking: `bbox` answers `success: false` when any id was not measured. The box is still there and covers
  `objectCount` objects: drop the ids in `notFound` and `failed`, or use the box knowingly.
- Breaking: `rhino_render zoom` with `ids` answers `success: false` when any id could not be used. The view is
  still fitted to the others; drop the ids in `notFound` and `failed`.
- Breaking: `layer_delete` changes nothing when a layer below the named one holds objects. Empty or delete the
  layers the `error` names first. `childLayersDeleted` lists the empty ones that went.
- Breaking: `layer_delete deleteObjects=true` deletes nothing when Rhino would keep any object on the layer.
  It used to delete the others. Unlock or show the objects in `failed`, then repeat.
- `layer_delete` adds `skipped` and `note`: objects Rhino refused while the call ran, with where each is now.
- Breaking: `layer_set` `modified` holds only what changed. Read `alreadySet` and `notApplied` for the
  rest; `notApplied` makes the reply `success: false`.
- Breaking: the partial-failure text of `light_set` and `light_delete` changed. Match on `notFound`.
- `objects` can return more than before: hidden objects have `visible: false`. Pass
  `includeHidden='false'` to leave them out.
- `place_image` adds `notReplaced`; a non-null value means old pictures are still in the scene.
- The text of request warnings and errors in the log now contains `(port N)`.
