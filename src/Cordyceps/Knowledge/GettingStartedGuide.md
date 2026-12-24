# Grasshopper via Cordyceps

Visual dataflow graph for parametric 3D. Components on canvas connect via wires. Data flows left-to-right.

## Tools (7 total)

Use `action='help'` on any tool for parameters.

**Grasshopper:**
- `gh_canvas` — several edits in one call (`batch`), components, values, groups, outline, bake, zoomable params, data modifiers, expressions
- `gh_wire` — connect, disconnect, list, clear, validate
- `gh_document` — save, clear, solver, sweep a control, snapshots, capture, pin to one document (`target`)
- `gh_script` — get/set script code, configure params
- `gh_inspect` — status, outputs, tree, trace, disconnected

**Rhino:**
- `rhino_scene` — objects, layers, selection, visibility
- `rhino_render` — display, camera, materials, environments, render

## Orient First

On a definition you did not build, start with one call:

```
gh_canvas(action='outline')
```

It returns the groups and how data flows between them, the controls and their values, item
counts, and problems (by the `status` rule, capped at 10). Every object, control and problem line starts with a name you can
pass back as an id. Then `outline` with `group='NAME'` or `id='NAME'` for detail. See
`gh://docs/canvas-outline`. Outline is for orientation; `gh_inspect(action='status')` reads the same objects (components and
parameter objects such as sliders and panels) and lists every error, warning and disconnected input.

## Workflow

Work one block at a time (one stage of the definition, with a result you can check):

1. **Look** once with `outline`, and only at the parts the task touches.
2. **Plan** the block, and how its lists meet (`gh://docs/data-trees`).
3. **Change** it with as few calls as fit: one `batch` (below) or a list form, not one call per wire.
4. **Verify**: read the whole reply (`success: true` can still list what was left out), let it solve, then
   check for new errors and the item count you planned.
5. **Recover** by the reply's `code` and `candidates`. Never resend a refused call unchanged, unless the
   host was only busy.
6. **Stop** when the result is right, or when only a person can go on: a dialog, a locked solver, a pin
   you did not set.

`gh://docs/best-practices` has the call for each step and what each reply field asks of you. Read it before
you build or change more than one or two objects. Building with single calls looks like this:

```
gh_document(action='solver', enabled=false)
gh_canvas(action='add', type='...', x=..., y=...)
gh_wire(action='connect', connections='[{"sourceId":"id1","sourceParam":"0","targetId":"id2","targetParam":"R"}]')
gh_document(action='solver', enabled=true)
gh_inspect(action='status')
```

Turning the solver on solves the definition and waits for it: read `solve.state` in its reply.
`completed` means the `status` that follows is current; `over_budget` means the solve is still
running, so poll `gh_inspect(action='connection')` until `solving` is false before reading `status`.

## Several Edits In One Call

`batch` builds a piece of a definition in one call instead of one call per object, value and wire:

```
gh_canvas(action='batch', timeout=30, steps='[
  {"action": "add", "type": "Number Slider", "x": 0, "y": 0, "max": 10, "value": 4, "ref": "r"},
  {"action": "add", "type": "Curve/Circle", "x": 250, "y": 0, "ref": "c"},
  {"action": "connect", "from": "r", "to": "c.Radius"},
  {"action": "group_create", "name": "Ring", "ids": ["r", "c"]}
]')
```

- **Steps:** `add`, `set`, `move` and `group_create` take the arguments of the single actions. `connect`
  takes `from` and `to`, each `OBJECT.PORT`, or `OBJECT` alone for its first port. Other changes are
  their own calls. At most 200 steps.
- **Refs:** `ref` names a new object for the later steps of the same call, and is gone after it. `results`
  gives every new object's real id.
- **All or nothing:** every step is checked before the canvas changes. If one cannot be done, nothing is
  changed: `failed` lists the faults that were found, each with its `step` (from 0), `argument` and
  `error`, and `notChecked` lists the steps that could not be judged because of them. Correct them and send
  the whole batch again. There can be more faults than are listed, so the next reply may name another. A
  batch that is done is one undo step.
- **The solve:** the canvas is solved once, at the end. Pass `timeout` to wait for it and read
  `solve.state`; without it the reply comes back before the solve. There is no need to switch the solver
  off first.

## Values

- `gh_canvas(action='set', id='...', value='...')` — slider/panel/toggle/value list (a toggle takes true/false, 1/0 or yes/no)
- `gh_canvas(action='set', id='...', value='-x*2')` — an Expression component's formula; `action='get'` reads it
- `gh_canvas(action='config', id='...', min=..., max=...)` — slider range
- `gh_canvas(action='config', id='...', items='[{"name":"A","value":"1"}]')` — value-list items (one bad item refuses the whole list)

A slider rounds to its decimal places, or to a whole, even or odd number if that is its slider type.
`set`, `config` and a slider `add` with a value reply with the number it holds; when that is not the one you sent, `requested` and `note` say so, and `note` says why.

## Trying Several Values

To see how results change with one control, sweep it instead of calling `set`, `recompute` and
`outputs` for each value:

```
gh_document(action='sweep', control='Width', values='[2, 4, 8]', read='["Area"]', timeout=60)
```

Each value is set, solved and read, and `steps` has one row per value: `value`, `solve`, and `read`
with the outputs you named. The control then goes back to what it held; check `restore.state`.
`success` is false when any value did not run. The rows that did run are still there, `stopped` says
why it ended, and `notRun` lists the rest.

Make no edits while a sweep runs: any canvas edit stops it (`canvas_changed`), and a save or snapshot
taken meanwhile holds the value being tried. It also stops (`recomputed`) when something it reads
through goes on computing after its solve, such as a trigger or a running Kangaroo solver; do not rely
on those rows.

`timeout` covers the whole sweep, so allow for the number of values plus one solve to put the
control back.

Everything downstream solves once per value. When that includes a script, a cluster, a plugin's
component or something that writes files, the sweep is refused and `sideEffects` names them. Pass
`allowSideEffects=true` only if repeating them is harmless; ask the human when you cannot tell. The
check follows wires only: `gh_document(action='help')` lists what it cannot see.

A Data Dam that is not set to Always, or a Data Recorder, keeps earlier data. When one lies between the
control and an object in `read`, the sweep is refused and `heldBack` names it. Read an object before it.

## Scripts

**Updating script code**: `gh_script(action='set')` preserves connections for params whose names survive unchanged. If params are renamed or removed, the response includes `lostConnections` — an array directly usable with `gh_wire(action='connect')` to restore wiring.

**Configuring params**: `gh_script(action='configure')` preserves wires the same way — params matching by name keep their connections, and removed/renamed params come back in `lostConnections`. It's a partial update: omit a side (don't pass `inputs` or `outputs`) to leave it untouched, or pass `[]` to explicitly clear that side. So configuring only `inputs` no longer wipes your outputs. A parameter-only `configure` still rebuilds the component's program — the build reads the parameters to shape the program's ports — and every `configure` response says whether that happened, via `rebuilt`/`rebuildSkipped`.

**Removing a port is destructive**: a `set` or `configure` that drops or renames an existing port cuts that port's wires, so it never selects the component by its default nickname, even a unique one. Pass the id the error prints. Calls that only add or keep ports are unaffected.

## Groups

- `gh_canvas(action='group_create', name='...', ids='[...]', color='#FF6B6B')`
- `gh_canvas(action='group_list')`

## Variable Parameters (ZUI)

- `gh_canvas(action='zoomable', id='...', operation='add', side='input')` — append a param (optional `index` for position)
- `gh_canvas(action='zoomable', id='...', operation='remove', side='input', index=2)` — remove a param
- `gh_canvas(action='zoomable', id='...', operation='set_count', side='input', count=4)` — set total param count

Operations: `add`, `remove`, `set_count`. Params: `side` ('input'/'output', default 'input'), `index`, `count`. Use `gh_canvas(action='info')` to list current params.

`remove`, and a `set_count` below the current count, cut the wires on the ports they remove, so they never select the component by a default nickname (`Merge`), even a unique one; `add` and a growing `set_count` still accept it. A `set_count` the component refuses partway rolls
back (`rolledBack: true`) and leaves the component unchanged.

On a C# or Python script component, `zoomable` rebuilds the program after reshaping its ports (the program is compiled against them) and the reply carries `rebuilt`/`verified` exactly as `gh_script(action='configure')` does.

## Data Modifiers (Flatten / Graft / Simplify / Reverse / Expression)

The per-port right-click options, on any component parameter or free-floating param:

- `gh_canvas(action='modifier', id='...', side='input', param='B', mapping='graft')` — graft one input
- `gh_canvas(action='modifier', id='...', side='output', param='0', simplify=true)` — simplify an output
- `gh_canvas(action='modifier', id='...', side='input', param='B')` — READ the current state
- `gh_canvas(action='modifier', id='...', side='input', param='B', mapping='none', simplify=false, reverse=false)` — clear
- `gh_canvas(action='modifier', id='...', side='input', param='R', expression='x*2')` — a formula applied to each value; `expression=''` clears it

`mapping`: `none` | `flatten` | `graft`. `simplify`/`reverse`: true/false. Partial update — whatever you
omit stays as it is, and passing none of them reads instead of writing. `param` takes an exact name
or nickname, or a 0-based index, and is unnecessary for a free-floating param. `gh_canvas(action='info')` reports
`modifiers` for every param, so state round-trips.

`expression` works on Number Slider, Number, Integer, Point, Vector and Complex params, where `x` is the value. Their
`modifiers` always have an `expression` field (`''` when there is none); other params have no such field, and
a formula on one is refused (`''` does nothing there). A formula is parsed when the param is next solved, so check `gh_inspect(action='status')`
after writing one.

## Capture

- `gh_document(action='capture_canvas')` — GH canvas
- `gh_document(action='capture_viewport')` — Rhino 3D view

## Materials

- `rhino_render(action='material_library')` — list types
- `rhino_render(action='material_instantiate', type='Metal', name='Gold', color='#FFD700')`
- `rhino_render(action='material_apply', ids='[...]', material='...')`

## Object Types

| Role | Description |
|------|-------------|
| component | Processing node with I/O (usually what you want) |
| parameter | Data container (Params category) |
| input | Interactive control (Params/Input) |

## Names Are Exact

Names that select one thing are never guessed. A near miss is an error that tells you how to fix
the call, and nothing is created or wired.

**Canvas objects** (`id`, `ids`, `sourceId`, `targetId`, `moves`, `connections`, on every tool; the
one exception is `gh_document`, whose `id` is a document's full id):

- The full GUID, as returned by `add`
- An 8+ hex-digit GUID prefix: `id='3f2a91c0'` (the short ids `outline` prints)
- The object's nickname, exact and case-sensitive, when exactly one object carries it. Default
  nicknames such as `Circle` count too, so they work while only one Circle is on the canvas,
  except on the actions that remove something: `delete`, `group_delete`, `gh_wire disconnect` and
  `gh_wire clear` refuse a default nickname (and the default group name `Group`) even when it is
  unique, and so does any call that removes an existing port (`zoomable` remove or a shrinking
  `set_count`; `gh_script set`/`configure` dropping or renaming a port). The error prints the id to
  pass, or rename the object first and pass the new name

A nickname two objects share acts on nothing: the error lists both ids
(`'Pt' is the nickname of 2 objects: 1a2b3c4d Point, 5e6f7a8b Point; name one by its id`). A near miss gets `Did you mean`.
The reply has the same as data: `code` and `candidates`, each with the `id` to pass (see
`gh://docs/common-errors`).
On `group_*` actions and `group=`, `id` names a **group** by its exact name, GUID or prefix; a group's
name does not work as an object id elsewhere (the error says so and gives the group's id).

**Component types** (`gh_canvas(action='add', type=...)`, `gh_inspect(action='docs')`,
`gh://component/{name}`):

- The exact name, case ignored: `type='Number Slider'`, `type='merge'`
- Narrowed by category: `type='Curve/Circle'`, `type='Curve/Primitive/Circle'`, or `type='Circle (Curve)'`
- A GUID, always exact
- A few exact whole-name shorthands: `python`, `c#`, `slider`, `plane` (XY Plane), `filter` (Stream Filter), plus the parameter shorthands `pt`, `crv`, `ln`, `circ`, `rect`, `num`, `int`, `bool`, `str`, … (`ln` is `Params/Line`)

Many names are both a component and a parameter: plain `Circle` or `Line` is **ambiguous**. The
error (`code: "ambiguous_name"`) lists every match with its category, role, plugin and GUID, plus a
`use` spelling for each — pass that back. An unknown or partial name (`code: "unknown_type"`)
returns `suggestions`, each with a `use` spelling; `Cull` does not create Cull Pattern. A deprecated
type is used only when it is the only one with that name, and the response says so. To browse,
use `gh_canvas(action='search', query='...')`, which does match partially.

**Ports** (`sourceParam`, `targetParam`, `param`): a 0-based index, or the port's exact name or
nickname (`targetParam='R'` or `'Radius'`). Case is ignored only when that leaves one match.
On a Circle, `'Rad'` is refused with "Did you mean 'R' (1 R (Radius))?" and the full port list for
that side.
`sourceParam` is always an output and `targetParam` always an input.

## Layout

Avoid backwards wires. Stack inputs vertically at x=50 (70px vertical gaps). Processing columns at x=300, 450, 600... (150px horizontal gaps).
Use `gh_canvas(action='validate')` for overlaps. See `gh://docs/canvas-layout`.

## Busy vs. dead

Every tool response carries a compact `status` block — `{document, ui, solving}` — telling you which
`.gh` file the call acted on and whether the host is healthy. If a call is slow or silent, call
`gh_inspect(action='connection')`: it reads cached state and never touches the document, so it answers
even when everything else is stuck. `ui: "blocked"` with `solving: true` means **wait**;
`modal_inferred: true` means a dialog is open in Rhino and **only a human can clear it**.

`gh_document(action='recompute')` refuses (with `solving: true`) while a solution is already
running, rather than queueing silently. Otherwise it waits for the solve (up to `timeout` seconds,
default 30) and reports how it ended in `solve.state` (`completed`, `aborted`, `over_budget`, ...).
`solver` with `enabled=true` and `revert` wait and report the same way; `clear` only schedules its
solve. Any call whose work Rhino has not started within 30 s fails with "Rhino did not start this
call within 30 s: …", which says why; nothing was done, so it is safe to repeat. See
`gh://docs/common-errors`.

## Staying on one document

Tools work on whichever canvas tab the human has focused. If they switch tabs, your next call can land
on another definition; only `status.document` in the reply shows it. When several definitions are open,
or you will work unattended, pin yours first:

1. `gh_document(action='target')` lists the open documents with their ids and says which is focused.
2. `gh_document(action='target', id='<document id>')` pins one. While another document is focused,
   every call that would read or change a Grasshopper document is refused, and the error names both
   documents and says what to do.
3. `gh_document(action='target', id='none')` clears the pin. Do this when you finish, if you set it.

Every client in this Rhino shares the one pin. If you did not set it, another client may be relying on it:
ask the human before you move or clear it.

The pin refuses; it never sends a call to a tab that is not focused, because Grasshopper does not solve
those. It survives `revert` and a reconnect, and closing the document does not clear it. It is the
document's id and file: after a human's Save As, or with a copy opened in its place, calls are refused
until you pin the same id again. The one gap: a document
pinned before it was ever saved has no file to compare. Have the
human save it in Grasshopper first, then pin it; your own `gh_document(action='save')` writes a copy and
does not give the open document a file. The `rhino_*`
tools are not refused, since they act on the Rhino document; a Rhino picture still shows the preview of
whichever definition is focused. `gh_inspect(action='connection')` always answers, and shows the pin as
`grasshopper.target`.

If the connection drops instead, the human probably switched to a tab with no Cordyceps component: the
component stops serving when its tab loses focus.

## Undo and failed calls

Every call that changes the canvas, except `sweep`, `solver` and `revert`, is one Grasshopper undo step: a human presses Ctrl+Z in
Grasshopper and gets the canvas back as it was before that call. The reply's `undo` field names the
step (`"Cordyceps: gh_wire connect"`) and is absent when nothing changed. A call that fails partway
rolls back: `success: false`, `rolledBack: true`, and the canvas is unchanged. You cannot call undo
yourself (`gh_document` `undo`/`redo` return an error): take `gh_document(action='snapshot')` before
a risky change and `revert` to restore. While the solver is off, an edit's reply carries
`solve.state: "solver_disabled"`; that is expected, not a failure.

## Clusters

When the cluster editor is open, `gh_document(action='recompute')` and `gh_document(action='solver', enabled=true)` are safe to use — they preserve cluster input data. Grasshopper's native recompute (F5) is NOT safe inside the cluster editor — it will null out all cluster inputs.

## Resources

- `gh://docs/best-practices` — how to work: look, plan, change, verify, recover, stop
- `gh://docs/canvas-outline` — reading `gh_canvas(action='outline')`
- `gh://docs/data-trees` — essential for list/tree ops; `gh_inspect(action='tree')`
- `gh://docs/common-errors` — error→fix reference
- `gh://docs/rendering` — bake→materials→viewport→capture
- `gh://component/{name}` — component I/O docs (`{name}` is written as for `add`, e.g. `gh://component/Curve/Circle`)
- `gh://patterns/*` — linear-array, grid-array
