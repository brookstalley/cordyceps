<!-- The working method is adapted from Hyperceps (https://github.com/yang-yibinn/hyperceps) by Yibin Yang, MIT License. -->
# Best Practices: How to Work

Look, plan, change, verify, recover, and know when to stop. `action='help'` on each tool says what an
action does. This guide says which to call, in what order, and what to read in the reply.

## 1. Look

1. `gh_canvas(action='outline')`, once. Then `group='["A", "B"]'` or `id='NAME'` for only the parts the
   task touches. The name at the start of each line can be passed back (`gh://docs/canvas-outline`).
2. Read three things in that reply:
   - `status.document`: is it the definition you were asked about?
   - `solver`: if it is off, a person may have done that on purpose, so ask before you turn it on. If it is
     locked, only a person can unlock it.
   - the error and warning counts in `summary`: remember them, so you can tell old problems from yours.
3. If several definitions are open, or nobody is watching, pin yours: `gh_document(action='target')` lists
   them, and `id='<document id>'` pins one (`gh://docs/getting-started`, "Staying on one document").

Outline again only when somebody else may have changed the canvas. Your own replies already hold the ids
of what you made.

## 2. Plan

- **Work in blocks.** A block is one stage with one result you can check: its inputs, its components and
  one group. Finish and verify a block before you start the next.
- **Decide how lists meet before you wire them.** Item by item, or every A with every B? The second
  needs a graft on one input (`gh://docs/data-trees`, "When to Graft").
- **Look up what you are unsure of.** `gh_canvas(action='search', query='...')` finds a type, and
  `gh_inspect(action='docs', component='Curve/Circle')` lists its ports before it is on the canvas.
- **Take a snapshot before you rework something that exists**: `gh_document(action='snapshot', name='...')`.

## 3. Change

| You need | Call |
|---|---|
| One change | The single action |
| To add, set, wire, move or group several things | `gh_canvas(action='batch', steps='[...]')`: checked together, then done as one undo step or not at all (`gh://docs/getting-started`, "Several Edits In One Call") |
| Many of one kind | The list form: `gh_wire(action='connect', connections='[...]')`, `gh_canvas(action='move', moves='[...]')`, `gh_canvas(action='delete', ids='[...]')` |
| Results at several values of one control | `gh_document(action='sweep', control='...', values='[...]', read='[...]')`, not a `set` for each value |
| Many separate edits on a slow definition | `gh_document(action='solver', enabled=false)`, the edits, then `enabled=true`. Otherwise each edit starts its own solve |

- Keep the `id` each reply gives and use it from then on.
- Label with groups (`gh_canvas(action='group_create', name='Radius controls', ids='[...]')`). Do not
  rename components: a person looks for them by their usual names.
- You need not call `gh_wire(action='validate')` first. `connect` makes the same checks and refuses a
  wire it cannot make, with the reason.

## 4. Verify

**Read the whole reply.** `success: true` does not mean everything you asked for happened.

| Field | Means | Do |
|---|---|---|
| `results` with failed entries | The other entries were done | Correct and resend only the failed ones |
| `requested` and `note` | A slider holds a different number from the one you sent | Use `value` |
| `notMoved`, `skipped`, `notSelectable`, `notReplaced`, `notMembers` | These were left out, sometimes with `success: true` | Decide whether they matter, and say so if they do. Do not repeat a `group_move`: it would move the ones that did move again |
| `unread` | Some objects could not be read, so the answer may be short | Do not conclude that something is absent |
| `more`, `truncated: true`, `morePathGroups`, or `totalMatches` above `count` | The list was cut | Do not count its lines. Ask `outline` for one `group` or `id`; use the `count` that `outputs` gives; pass a larger `limit` to `tree`, `search` or `rhino_scene(action='objects')` |
| `lostConnections` | A script's ports changed and these wires were cut | Correct the names of renamed ports, then pass it to `gh_wire(action='connect', connections='...')` |
| `warning` | The edit was made, but something about it needs attention | Read it. If a step after the edit failed: `gh_document(action='info')`, then `recompute` |

**Then check the block.**

1. **Has it solved?** An edit replies before its solve has run. `gh_document(action='recompute')` solves
   everything and waits: go on when `solve.state` is `completed`. `solver` with `enabled=true`, and a batch
   given a `timeout`, have already waited. Before that, a missing error means nothing.
2. **Is anything newly broken?** Compare `solve.errors` and `solve.warnings` with the counts you started
   from. If they rose, `gh_inspect(action='status')` names every object with a problem.
3. **Is it right?** `gh_inspect(action='tree', id='...')` on the block's result: is the number of items the
   one you planned? `solved: false` means it is not a result yet. Use `action='outputs'` when the values
   themselves matter, and `gh_document(action='capture_viewport')` when the shape does.

When those three agree, stop checking. Another outline or status tells you nothing new.

**An object in error** is usually fed the wrong thing. Go upstream from it:
`gh_inspect(action='tree', id='...', side='input')` shows what each input receives, and
`gh_canvas(action='outline', id='...')` shows where it comes from. Fix the first object that is wrong, not
the last.

## 5. Recover

A call refused for a bad name or argument changed nothing (in a list form, nothing for that entry). Correct
it before you send it again: the same call gets the same answer, unless the host was busy. Branch on
`code`. In a list it is on each failed entry of `results`, or in `unresolved`; in a batch, on each entry of
`failed`.

| `code` | Do |
|---|---|
| `ambiguous_name`, `default_nickname`, `uncertain_nickname` | Pass the `id` of the one you mean from `candidates` (for a component type, the `use` from `matches`). If you cannot tell which, look with `outline`; do not take the first. In a batch, a candidate with `id: null` is one the batch creates: use its `ref` |
| `unknown_object`, `wrong_kind` | `candidates` are only near misses. Use one if it is what you meant, else find the object with `outline` |
| `unknown_type`, `unknown_category` | Pass a `use` from `suggestions`, else `gh_canvas(action='search')` |
| `guid_not_installed`, `not_instantiated` | Do not retry. The plugin is missing or failed: use another type, or tell the person |
| `id_required`, `type_required` | Send the argument that was missing |
| `unused_argument` | Nothing was run. Do what the sentence in `error` for each name in `unused` asks, as below |
| `unresolved_ids` | Correct every entry in `unresolved` and resend the whole list |
| `pin_mismatch` | Do not resend it: the answer stays the same until the focus or the pin changes. If you set the pin and the focused definition is the one to work on, pin that one. If you set it and it is not, ask the person to focus the pinned one. If you did not set the pin, ask before you move it |
| `no_document` | Ask the person to open a Grasshopper definition |

**`unused_argument`**: `error` has a sentence for each name in `unused`, here called Y. Except for two names
of one argument, another value of Y does not help: what can change is whether Y is sent, and in some
forms whether Z is sent or its value.

- **"has no argument 'Y'. It takes …"**: if `error` adds a hint, in brackets after Y or as a sentence
  after "It takes …", do what it says first. If Y is a misspelling of one it takes, correct it. Otherwise
  drop it, and if you meant Y for another action (`action='help'` lists what each takes), make that call
  once this one has succeeded.
- **"'Y' is not used when 'Z' is given"**: whatever their values, one of the two goes. Send only the one
  you meant. If you meant Y as one more entry of Z's list (`ids`, `moves`, `connections`), add it there
  instead.
- **"'Y' is not used when Z='…'"**: with Z at that value, Y does nothing. If you meant what Y does, keep
  Y and send Z with a value that uses it (the action's `conditions` in `help` list the values that rule
  Y out); do not leave Z out, as it may be required, and know that its new value changes what the call
  does. Otherwise drop Y.
- **"'Y' is not used unless Z='…'"** or **"'Y' is not used without 'Z'"**: Y works only beside Z, at that value where one
  is named. If you meant what Y does, send Z as the sentence names it; otherwise drop Y.
- **"'Y' is another name for 'Z'"**: send one of them.
- **Any other sentence** (the form a batch step takes, or what a kind of object does not use) says what to
  do: do it. A panel, toggle or value list is added without a value, then given one with `set`.

**Without a `code`**, the `error` says what to do:

- **A port, or an argument name the tool does not have**: it lists the valid ones. Correct the name; do not
  drop it, or what it was meant to set is lost.
- **`success: false` with `solving: true` beside it**: the call was not run. Wait: poll
  `gh_inspect(action='connection')` until `grasshopper.solving` is false, then resend. "Rhino did not start
  this call within 30 s: …" was not run either: do what the rest of it says, then resend. A reply with
  `solve.unread` did solve: read `status` instead of solving again.
- **`solve.remedy`**: an edit that carries it was made, so do not send the edit again. Do what the remedy
  says, but do not turn on a solver that a person switched off. For `over_budget`, wait as above, then read
  the results.
- **A refused batch**: correct every entry in `failed` and resend the whole batch. Steps in `notChecked`
  were not judged and may have faults of their own, and one fault can hide another, so the next reply may
  name more (`gh://docs/common-errors`, "A batch that was refused").
- **`rolledBack: true`**: the canvas is as it was. Fix the cause the error names. If a batch step failed this
  way, leave it out and make it with its own call.
- **`rolledBack: false`**: stop editing. Check the objects in `rollbackFailures` and tell the person, because
  Ctrl+Z does not cover that call.
- **No reply, or HTTP 500**: the call may have run. Look at the canvas before you send an edit again, or
  you may make it twice.

If two different corrections fail at the same step, read `action='help'` before a third. More errors:
`gh://docs/common-errors`.

## 6. Stop and Ask

Only a person can settle these:

| You see | Ask them to |
|---|---|
| `modal_inferred: true`, or a `hint` that says a dialog may be open | Look for a dialog in Rhino and close it. Until then send only `gh_inspect(action='connection')` |
| `solve.state: "solutions_locked"` | Switch off Lock Solver, unless a Rhino command is running: then wait for it to end |
| `solve.state: "aborted"` | Say whether to solve again. Usually somebody pressed Escape |
| A sweep refused with `sideEffects` you cannot judge | Say whether repeating them is harmless |

Ask as well before you:

- **`revert`** when somebody else has worked since the snapshot. It replaces the whole definition, so their
  changes go too, and it empties the undo history.
- **`clear`, or delete what you did not make**, unless that is the task.
- **`save`**, unless you were asked to. It replaces a file already at `path`.

You cannot undo. A person can, with Ctrl+Z in Grasshopper: tell them the step named in `undo`.

**Before you stop, leave the canvas whole**: no half-wired block, the solver as you found it, and the pin
cleared if you set it. If you bake only to look, bake onto a layer that did not exist before, under a name
no layer has as a full path or a short name (`rhino_scene(action='layers')` lists them;
`gh_canvas(action='bake', id='...', layer='NEW NAME')` makes it; a short name that one nested layer has
is that layer).
Then `rhino_scene(action='layer_delete', name='NEW NAME', deleteObjects=true)` removes what you baked; on a
layer already in use it would delete the person's objects too. Last, say what is done, what is not, and
exactly what you need from them.
