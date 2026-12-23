---
schema: 1
type: feat
scope: per-action-arguments
date: 2026-12-22
title: a call uses every argument it is given, or is refused naming the ones it does not
closes: [brookstalley/cordyceps#180, brookstalley/cordyceps#114]
---
**Why:** the seven tools each take one flat list of arguments for all their actions, and an argument the
chosen action does not use was ignored under `success: true` (#114). An agent that sent `timeout` to
`save`, or `value` to `add` with a panel, was told that it had worked. A refused batch could also
blame steps that were right (#180).

### Chunk 01: a refused batch blames the right steps
A step whose action a batch does not take keeps a nickname, a numeric one included, and offers it to
later steps only when the step would have made an object: it gives a `type`, or its action is `constant` or a
misspelled `add`. Malformed `ids` text keeps the parser's detail. The reply and the help say that more
faults can exist than are listed.

### Chunk 02: the help metadata is what the code reads
Every action's declared arguments were compared with what the dispatch passes and the code reads. Four
gaps, all undeclared second names: `gh_canvas` `search` and `list` also take `type`, `gh_wire list` also takes `id`,
and `gh_wire clear` also takes `componentId`. They are declared as aliases. Nothing declared was unread.
`BuildParams` now gets each argument under its own name, and null for one that holds its default.
`ActionArgumentGuardTests` reads the tools' source and fails when help and code disagree.

### Chunk 03: an argument the call does not use is refused
**Breaking.** `ValidateAction` refuses, before anything runs, with the new code `unused_argument`, `unused`
(every name at fault) and what the action takes. The decision is host-free (`Core/ActionArguments.cs`),
and a batch step goes through it too. `help` lists the conditions under `conditions`.
`DocumentTarget.MisplacedId` is gone: the general check refuses an `id` on another `gh_document` action, with
the same advice. Its two tests, `AnIdOnAnotherAction_IsRefused_NotIgnored` and `AnIdOnTarget_OrNoId_IsFine`,
now make the same calls through `ValidateAction`; the one assertion dropped is that `id=''` is refused there,
because empty text now means "not given" everywhere.

### Chunk 04: add, move and positions say what happens
**Breaking.** Four more arguments that were ignored under `success: true` are refused before anything
changes:
- `add` given `min`, `max`, `value` or `decimals` for anything but a Number Slider: `unused_argument`,
  naming them; nothing is added. A panel, toggle or value list gets its value from `set` afterwards. In a
  batch the `add` step is refused the same way.
- `move` given a group: `wrong_kind`. Grasshopper draws a group around its members and ignores a position
  set on it, so the move answered success and moved nothing. `group_move` moves its members. The hint an
  unknown name gets no longer lists `move` among the actions that take a group's id. A batch `move` step
  is refused the same way.
- A canvas coordinate beyond what a `float` holds (±3.4E+38), which Grasshopper would have turned into
  infinity: refused, naming the argument, in `add`, `constant`, `move` (in a bulk `moves` list, only that
  entry), `group_move` (`dx`/`dy`, and their sum with any member's position, before any member moves),
  `view` (`centerX`/`centerY`), `capture_region` (each bound and the width and height), and the `add` and
  `move` steps of a batch (`Core/CanvasPosition.cs`, `GroupMove.OffsetRefusal`).
- A negative `decimals` other than -1 (on `add` or `config`) and a negative zoomable `index` other than -1:
  refused. They were read as "not given" and as "the last port" (`Core/PortIndex.cs`).
