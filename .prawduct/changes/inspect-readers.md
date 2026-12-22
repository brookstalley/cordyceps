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

### Chunk 02: status and trace on the snapshot
`status` and `trace` are now host-free projections of the canvas snapshot (`Core/Canvas/StatusView`,
`Core/Canvas/TraceView`). The snapshot gains each object's ribbon category and its wires by port.
`status` replies are unchanged. `list`, `group_list` and `gh_wire list` still walk the document, so
#99 stays open.

Tests pin the exact JSON of each reply. The Grasshopper side (`CanvasReader`, `DataTreeReader`) was
checked by reading only; a live check is queued.

## Consumer note
`gh_inspect(action='trace')` lists each object once. Before, an object reached by several paths was
listed once per path, so `count` can now be lower. The row kept is the first one the walk reaches, and
its `depth` and `via` describe that path. The fields are the same. Also in `trace`: downstream
objects on one output come in document order rather than the order they were wired; `unread` appears,
as in `outline`, when some wires could not be read. `outline` and `trace` both show a wire that code
made into a slider, toggle or value list; `outline` used to leave it out.
