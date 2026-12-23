---
schema: 1
type: feature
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
- A whole number below what its argument can mean: a negative `decimals` other than -1 (on `add` or
  `config`), a negative zoomable `index` other than -1, `gh_canvas search` and `rhino_scene objects`
  `limit` below 1, `capture_viewport` `width`/`height` below 0, `rhino_render render` `wait` below 0 and
  `timeout` below 1. They were read as "not given" (the last port, the default limit, the viewport's size, no
  wait) or clamped (`Core/WholeArguments.cs`). A `timeout` above about 24 days no longer overflows to none.

### Also refused, and the batch's unknown names
- `config` given the settings of the other kind of control (`items` on a slider, `min`/`max`/`value`/`decimals`
  on a value list) is refused with `unused_argument`. This came in with Chunk 03 and is breaking like the rest.
- In a batch, a step's name that is no argument of `gh_canvas` or of any step (a misspelling such as
  `nicknam`) is refused whatever its value and with no `code`, as a single call refuses it; only a real
  argument the step does not take gets `unused_argument`, and only when it gives something.
- A number given to an action is compared as written under any Rhino locale.

## Consumer note
Breaking, for any client that sends arguments an action does not use: such a call now fails with
`code: "unused_argument"` and `unused: [...]` instead of succeeding, and nothing runs. The same holds for
`add` with slider settings on another type, `config` with the other kind of control's settings, a batch
step, and whole numbers below what their argument can mean. `move` given a group fails with
`wrong_kind`; a canvas coordinate beyond ±3.4E+38 is refused wherever one is taken. Drop the argument, or
send the call the reply names. `action='help'` lists each action's `required`, `optional` and `conditions`.
