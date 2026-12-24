---
schema: 1
type: fix
scope: layer-delete-children-reply
date: 2026-12-24
title: layer_delete reports a layer with layers below it as deleted, as Rhino left it
closes: []
---
**Why:** the smoke check for VRF-042 step 5, run live on macOS for the first time on 2026-12-24, deleted a layer
that had child layers. Rhino deleted the layer, the child layers and the objects, and `layer_delete` answered
`success: false`, `layerDeleted: false`, `the layer table rejected the delete`. An agent told that would try
again, or report a failure to its user, about a delete that cannot be taken back by trying again. A layer with
no child layers answered correctly.

`ActionLayerDelete` in `src/Cordyceps/Tools/RhinoSceneTool.Layers.cs` took the return value of the layer
table's delete call as the outcome. On this host that call answers false for a layer with layers below it and
deletes them all the same. The outcome is now `LayerReplies.LayerIsGone` (`src/Cordyceps/Core/LayerReplies.cs`,
host-free, tested): Rhino's answer, or the table showing the layer deleted after the call. The "why it was not
deleted" branch is unchanged and is reached only when the layer is still there.

The smoke check `layer-delete-kept` had marked the reply as a known product difference; the mark is off, the
fake server answers as the fixed build does, and the check passed live on the fixed build.

## Consumer note
Fixed: `rhino_scene(action='layer_delete')` on a layer that has child layers now answers `success: true`,
`layerDeleted: true` with the child layers in `childLayersDeleted` when Rhino deleted them. It answered
`success: false` with `the layer table rejected the delete` although the layers and objects were gone.
