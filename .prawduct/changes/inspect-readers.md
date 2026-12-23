---
schema: 1
type: fix
scope: inspect-readers
date: 2026-12-22
title: the gh_inspect read actions share one canvas reader, and trace lists each object once
closes: [brookstalley/cordyceps#100]
---
**Why:** several `gh_inspect` actions still read the canvas on their own beside the shared readers
that `outline` and `tree` use, so two actions could describe one object differently (#100, first half
of #99). `trace` had such a walk, and it listed an object once for every path that reached it.

### Chunk 01: one reader of port values
`outputs`, `geometry` and `reports` read values through `Core/DataTrees/DataTreeReader`. The host-free
`Core/DataTrees/ValuePreview` decides what is shown and builds the reply entries. Replies are unchanged.
`gh_canvas` `bake` still walks the data itself: it converts items into Rhino objects and does not
describe a tree, so it is not a second reader of the kind #100 is about.

### Chunk 02: status and trace on the snapshot
`status` and `trace` are now host-free projections of the canvas snapshot (`Core/Canvas/StatusView`,
`Core/Canvas/TraceView`). The snapshot gains each object's ribbon category and its wires by port.
`status` replies are unchanged unless an object cannot be read. `list`, `group_list` and `gh_wire list` still walk the document, so
#99 stays open.

An object that throws while being read is now reported on its own (`Core/Canvas/NodeRead`), so one bad
third-party component does not hide every other object from `status` and `trace`. The exception is
logged at ERROR with its stack. `outline` still fails, naming it. The infrastructure scan in
`ToolHelpers` is wrapped rather than changed, and `trace` finds its start in the snapshot it walks.

Tests pin the exact JSON of each reply. The Grasshopper side (`CanvasReader`, `DataTreeReader`) was
checked by reading only; the live check is in the build plan's "Held for the wave records commit".

## Consumer note
`gh_inspect(action='trace')` lists each object once. Before, an object reached by several paths was
listed once per path, so `count` can now be lower. The row kept is the first one the walk reaches, and
its `depth` and `via` describe that path. The fields are the same. Also in `trace`: downstream
objects on one output come in document order rather than the order they were wired, and the help says
so; `unread` appears when some wires or objects could not be read.

`gh_canvas(action='outline')` now shows a wire that code made into a slider, toggle or value list, as
`trace` always did. It used to leave the wire out.

An object that throws while being read no longer fails `status`: it is listed with
`status: "UNREADABLE"` and the error as its `message`, `summary.unreadable` counts such objects, and
`unread` says so. In `trace` it has an `error` field, `unread` names it, and an upstream walk stops
there (a downstream one misses it) because what feeds it is unknown. `success` stays true. None of
these appear otherwise.

`trace` always stopped 51 wires from its start without saying so. `depthLimit` now appears when that
left something out, and names the objects to trace from next.
