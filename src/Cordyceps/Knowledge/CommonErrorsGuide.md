# Common Errors

## Component Errors

| Error | Cause | Fix |
|-------|-------|-----|
| "Component not found: {guid}" | No object has that full GUID (or it is Cordyceps' own bridge, which reads the same) | `gh_canvas(action='outline')` or `gh_canvas(action='list')` (optionally with `typeFilter`/`group`), or `gh_canvas(action='find', nickname='...')` — find matches default nicknames like 'Circle'; no need to rename components |
| "No component type is named 'X'…" (`code: "unknown_type"`) | Names are matched exactly (case ignored), never partially — `Cull` no longer creates Cull Pattern. Nothing was created | Pick from `suggestions` and pass its `use` value as `type`, or `gh_canvas(action='search', query='...')` |
| "'X' matches N component types…" (`code: "ambiguous_name"`) | Several installed types share the name — often a component and a parameter (`Circle`, `Line`), or two plugins. Nothing was created | Pass the `use` value of the one you mean from `matches` (e.g. `Curve/Circle`, `Params/Circle`), or its GUID |
| "No installed category is named 'X'…" (`code: "unknown_category"`) | The `Category/...` part names a ribbon tab that isn't installed | Check the spelling against `gh_inspect(action='categories')`; the plugin may not be loaded |
| "No installed component type has the GUID …" (`code: "guid_not_installed"`) | The plugin providing it isn't loaded | Install/load the plugin, or find an installed equivalent with `search` |
| An empty type (`code: "type_required"`), or a type that was found but not created (`code: "not_instantiated"`) | No `type` was given; or Grasshopper could not create an object of the type, usually because its plugin failed | Pass a type; or try the type by hand in Grasshopper, and check `gh_inspect(action='log')` |
| Response has `deprecated: true` and a `warning` | The only type with that name is deprecated, so it was used | Usually fine; to use the replacement, add `upgradeTo` / `upgradeToGuid` instead |
| `gh_inspect(action='status')` lists an object as `UNREADABLE`, `gh_canvas(action='outline')` lists one as `unreadable: …`, or a reply has `unread` | An object on the canvas (usually from a third-party plugin) threw while it was being read; `message` in `status`, `error` in `trace`, has what it said. Its health and what feeds it are unknown. `status` and `outline` still report every other object in full, except that `outline` leaves out the wires into that object, so what feeds it may be shown as unconnected or as an end. A `trace` is **not** complete: it leaves out the wires into that object, so upstream it stops there, and downstream it misses that object and everything only it leads to. `unread` in `trace` also counts wires that could not be placed. `gh_inspect` `disconnected` and `reports`, and `gh_wire(action='list')`, list everything else and name such objects in `unread`; `tree` gives that one target an error. `gh_canvas` `list` and `find` list the object itself too, with null for what it did not give, and name it in `unread`; `find` cannot match one whose nickname threw, so it only names it. `group_list` gives null `bounds` to a group holding an object whose position threw. `gh_canvas` `validate` compares every other object, and its `isClean` is null when it found no overlap but could not check them all; `zoom` and `gh_document(action='capture_canvas')` fit every other object, so the view or picture may leave that one out. `zoom` given that object's `id` fails, with the plugin's own error text. `gh_inspect(action='log')` has the full exception, written once while it stays in the log, so look at the earlier entries too | Look at that object in Grasshopper: update or replace it. Do not read `isClean: null` as clean. Do not take a short `trace` as proof that nothing depends on an object. |
| `gh_wire(action='list')` has `unread` starting "N wire(s) could not be placed between two objects on the canvas" | A wire's source has no owner, or is no longer an output of its owner, or one end is an object the document holds but does not show (each can be left behind by an undo or a script). The wire is not in `connections`, and the text gives the object it goes into and why | Look at that input in Grasshopper and reconnect it. `gh_wire(action='clear', id='...')` removes every wire into the object |
| `gh_canvas(action='group_list')` has `unread` starting "N group(s) are held by the document but not shown on the canvas" | An undo or a script left a group in the document without putting it on the canvas. It is not in `groups`; the text gives its id | Usually nothing: it draws nothing and holds no data. `gh_canvas(action='group_delete', id='<full id>')` removes it only if it still reports itself as in the document; otherwise the call is refused and changes nothing |
| `gh_canvas` `list` or `find` has `unread` starting "N object(s) are held by the document but not shown on the canvas" | An undo or a script left objects in the document without putting them on the canvas. They are not in `components`, and `find` did not look at their nicknames; the text gives their ids | Usually nothing: they are not part of the visible definition. If the definition looks incomplete, ask the human to save it and open it again. Cordyceps's own component, what is wired to it and the groups listing them are left out too, always and without mention |
| A `trace` reply has `depthLimit` | The trace stopped 51 wires from its start and there is more beyond | Run `trace` again from the objects it names |

## Object Name Errors

Every parameter that takes a canvas object accepts its full GUID, an 8+ hex GUID prefix, or its
unique nickname (exact, case-sensitive, never trimmed). Group actions (`group_*`, `list group=`,
`outline group=`) take a group's exact name, GUID or prefix. Nothing is guessed: each error below
acted on nothing. The actions that remove something (`delete`, `group_delete`,
`gh_wire disconnect` and `gh_wire clear`) also refuse a default nickname and the default group
name `Group`, even when only one object carries it. So does a call that removes an existing port,
because that cuts the port's wires: `gh_canvas zoomable` with `operation='remove'` or a `set_count`
below the current count, and `gh_script set`/`configure` when the new `RunScript` signature or
`inputs`/`outputs` drop or rename a port. The same actions accept a unique default nickname when
they only add or keep ports; every other action accepts them.

The reply says the same as data, so you do not have to read it out of the sentence:

```json
{ "success": false, "error": "'Pt' is the nickname of 2 objects: …", "code": "ambiguous_name",
  "candidates": [ { "id": "1a2b3c4d-…", "nickname": "Pt", "type": "Point" }, … ] }
```

| `code` | What happened | What to do |
|--------|---------------|------------|
| `ambiguous_name` | The text fits several objects | Pick one of `candidates` and pass its `id` |
| `unknown_object` | No object has that name or id | `candidates` holds near misses, if any, and first a group of exactly that name when the action takes groups by id (`delete`, `rename`, `info`, `bounds`, `zoom`, `outline`). Check one is what you meant before you pass its `id`; otherwise use `outline` or `find` |
| `default_nickname` | You named what a call removes by a name every new object gets | Pass the `id` of the one you mean from `candidates` |
| `uncertain_nickname` | You named what a call removes by nickname, and another object's nickname cannot be read | The first of `candidates` is the one known to have the name; pass its `id`. Those with `nickname: null` could not be read |
| `wrong_kind` | The name or id is a group's, and the action takes only components and parameters; or it is an object's, and the action takes a group | Use an action that takes that kind, or name an object of the other kind. `candidates` holds near misses of the kind it takes, if any |
| `id_required` | The id was empty, or neither `id` nor `ids` was given | Pass one. (A call that leaves out an argument its action always needs is refused earlier, with `required` and no `code`) |
| `unresolved_ids` | Some ids of a list that is all-or-nothing (`group_create`, `group_add`, `group_remove`, `outline group=[…]`, `sweep read=[…]`, and `group_create` in a `batch`) did not resolve | Fix each entry in `unresolved` (`{index, id, error, code, candidates}`) and resend the whole list. `outline` given a single group answers with that group's own code instead |
| `pin_mismatch` | Work is pinned to a document (`gh_document(action='target')`), and the focused one is not it, or another open document has its id. Nothing was run. No `candidates` | Do not retry as is: it answers the same until the focus or the pin changes. `error` says what to ask the human, or how to move the pin; its wordings are under Other Errors |
| `no_document` | No Grasshopper document, or no canvas, is open. No `candidates` | Ask the human to open Grasshopper and a definition |
| `unused_argument` | The call gave an argument that would have done nothing: the action does not take it, or something else in the call or the kind of object rules it out. Nothing was run. No `candidates`; `unused` names each, and `error` has one sentence per form of the refusal | Do what the sentence for each form asks (its forms are under Other Errors below). Do not just resend without the argument: a misspelt name is corrected, and of two arguments that rule each other out you keep the one you meant |

Each candidate is an object the action accepts, and `candidates` is `[]` when there is none to offer.
At most 10 are listed, and `candidatesOmitted` counts the rest. `gh_wire` adds `argument` (`sourceId`
or `targetId`), and `sweep` too (`control` or `read`), to say which was refused. Each entry of a `batch`'s `failed` has it as well. When one call takes several ids and does what it can
(`delete`, `move`, `preview`, `enable`, bulk `connect`), look in each failed entry of `results`;
`gh_inspect tree` lists them in `unresolved`. A `delete`, `move`, `preview` or `enable` that names one
object and fails also has that entry's `error`, and `code` and `candidates` for a refused name, at the
top of the reply. An error with no `code` is not about an object's name, an unused argument or which document is open.

| Error | Cause | Fix |
|-------|-------|-----|
| "'X' is the nickname of N objects: 1a2b3c4d Point, 5e6f7a8b Point; name one by its id" | Several objects carry that nickname (default nicknames like `Pt` or `Circle` included, except on the removal actions, which give the refusal below) | Pass one of the listed ids. `gh_canvas(action='outline')` prints each object by a name that resolves |
| "'Circle' is the default nickname of abcdef01 Circle, which every new Circle gets, so it never selects what this action removes. Pass id 'abcdef01', or name it first with gh_canvas(action='rename', id='abcdef01', nickname='NEW') and pass that name" | `delete`, `gh_wire disconnect` or `gh_wire clear` was given the nickname every new object of that type gets. It would remove whichever such object happens to be alone, so it is refused even when unique (on `gh_wire` the text starts `Source:`, `Target:` or nothing for `clear`) | Pass the id the error prints, or rename the object as shown and pass the new name. In `delete ids=[…]` only that entry fails; the others are deleted |
| "This call removes input 'D1', and every wire on it, so nothing was changed. 'Merge' is the default nickname of 1a2b3c4d Merge, which every new Merge gets, so it never selects what this action removes. Pass id '1a2b3c4d', …" | A call that removes an existing port named its component by a default nickname: `gh_canvas zoomable` `remove`, a `set_count` below the current count, or `gh_script set`/`configure` whose new signature or `inputs`/`outputs` drop or rename a port (a rename is a removal plus an addition). Removing a port cuts its wires, so it is refused like `delete`. Nothing was changed | Pass the id the error prints, or rename the component and pass the new name. The same call that only adds or keeps ports (`add`, a `set_count` upward, a configure that keeps every existing name) still accepts a unique default nickname |
| "'Pt' is the default nickname of 2 objects: 1a2b3c4d Point, 5e6f7a8b Point. A default nickname never selects what this action removes; pass one of these ids" | The same refusal when several objects carry the default nickname | Pass the id of the one you mean |
| "'Group' is the default name of group 1a2b3c4d, which every new group gets, so it never selects what this action removes. Pass id '1a2b3c4d', or name the group first with gh_canvas(action='group_rename', id='1a2b3c4d', name='NEW') and pass that name" | `group_delete` was given the default group name (with several such groups: `'Group' is the default name of N groups: …. A default group name never selects what this action removes; pass one of these ids`) | Pass the id the error prints, or rename the group as shown |
| "'X' is the name of N groups: …; name one by its id" | Several groups share the name | Pass one of the listed group ids |
| "GUID prefix 'X' matches N objects: …; give more characters" | The prefix is shared | Add characters, or use one of the listed ids |
| "'X' names two objects: nickname → …; GUID prefix → …. Use a longer GUID prefix" | The text is one object's nickname and the start of another object's GUID | Use a longer prefix or the full GUID of the one you mean |
| "No object named 'X'." (optionally "Did you mean 'Y'?") | No object carries that nickname, in that case. Matching is case-sensitive and the text is not trimmed (`' COUNT'` is not `COUNT`) | Use the suggested spelling, or find the object with `outline` or `find` |
| "… A GUID prefix needs at least 8 hex digits." | A short hex text such as `3f2a` was read as a nickname and matched nothing | Give 8 or more hex digits of the GUID |
| "… 'X' is a group; group actions take its name, and delete, rename, info, bounds and zoom take its id (…)." | A group's name was passed to an object action (`info`, `delete`, `gh_wire`, …) | Use a `group_*` action with that name, or pass the group id the message gives to one of the actions it lists |
| "'X' is the nickname of …, but N object(s) could not be read and may carry it too…" | A call that removes something named an object by nickname while another object's nickname cannot be read (it throws). Reads and edits still take the nickname | Pass the id the error prints. The listed objects are the ones to update or replace |
| "'X' (GUID) is a group; this action works on components and parameters, not groups" | A group's id was passed to an action that reads or changes one component or parameter (`get`, `set`, `config`, `bake`, `gh_wire`, `gh_script`, `gh_inspect outputs`/`geometry`/`trace`/`tree`, …) | Pass a member of the group instead; `gh_canvas(action='outline', group='X')` lists them |
| "'X' (…) is a group; Grasshopper draws it around its members, so it has no position to set. …" (`move`, `code: "wrong_kind"`) | A group was given to `move`. It used to answer success and move nothing | `gh_canvas(action='group_move', id='…', dx=…, dy=…)` moves its members |
| "'x' is 1E+39, which is beyond what the canvas can hold …" | A canvas coordinate too large for Grasshopper, which would have put the object at infinity. Nothing was changed; in a bulk `move` only that entry was refused | Send the position you meant |
| "The offset would take 'X' off the canvas: its 'x' is …" (`group_move`) | `dx`/`dy` added to that member's position is beyond what the canvas can hold. No member was moved | Send a smaller offset |
| "'index' must be 0 or more; got N. …" (`zoomable`), or "'limit' must be 1 or more …" (`gh_canvas search`, `rhino_scene objects`), "'width'"/"'height'" (`capture_viewport`), "'wait'"/"'timeout'" (`rhino_render render`) | A whole number below what the argument can mean. Each used to be read as left out (the last port, the default limit, the viewport's size, no wait) or clamped, under `success: true`. Nothing was run | Pass a number in range, or leave the argument out for what the error says it does |
| "'value' is not used when adding 'Panel' …" (`code: "unused_argument"`) | `add` takes `min`, `max`, `value` and `decimals` for a Number Slider only. They used to be ignored. Nothing was added | Add the object, then give a panel, toggle or value list its value with `action='set'` |
| An entry with "same object as entry 0: give one position per object" | Two entries of `moves` named the same object | The first entry moved it; send one position per object |
| "No group named 'X'. … 'X' is an object's nickname, not a group." | An object's nickname was passed where a group is expected | Pass a group's name or id; `group_list` and `outline` list them |
| "Object is not a group: X" | A group action, `list group=` or `outline group=` was given the id of something that is not a group | Pass the group's id or name |
| "Group not found: X" | No group has that full GUID | Check with `group_list` |
| `group_move` replies `success: true` with `notMoved: [{id, error}]` | The group, or a group nested in it (the entry says which), lists an object that is no longer on the canvas; Grasshopper keeps a deleted object's id in its group so that undoing the delete restores the membership. Every member that exists was moved, those inside nested groups included | Nothing to fix. To drop the id for good, pass it, as the full GUID printed here, to `group_remove` on the group that lists it; the reply lists it in `notOnCanvas`. Undoing the delete then no longer puts the object back in the group |
| A group in `group_list` has `notOnCanvas: [id]` | The same: those of its `memberIds` have no object any more. `memberCount` counts them | As above |
| `group_move` replies `success: false` with `notMoved` and `failedCount` | A member that is on the canvas has no canvas attributes, so it has no position to set. `movedCount` counts the members the offset did apply to | Do not repeat a move that moved some: they would move again. The `error` says whether any did |
| "Invalid color: X" from `group_create`, `group_add` or `group_color` | The `color` is not hex `#RRGGBB`, `R,G,B` or a color name. The call was refused before anything changed; `group_create` and `group_add` used to ignore such a color and succeed without it | Pass a color in one of those forms, or omit `color` on `group_create`/`group_add` |
| `material_instantiate` succeeds with `notApplied: ["color"]` | That built-in type did not accept the color. The material was created without it | `material_delete` it and use `material_create` with the color, or keep it uncolored |
| "Nothing was changed: 1 of 2 ids did not resolve. ids[1] 'nope': No object named 'nope'." | A member array (`group_create`, `group_add`, `group_remove` `ids`) had an entry that did not resolve. These calls are all-or-nothing: no group is created or changed | Fix the named entries and resend |
| "Nothing was changed: ids[0] 'X' is the group itself; a group cannot contain itself" | `group_add` was asked to add a group to itself | Remove that entry |
| An entry with `note: "same object as entry 0"` | Two entries of `ids` in `delete`, `preview` or `enable` named the same object | Not an error: the object was acted on once. If entry 0 failed, the repeat fails with `same object as entry 0, which …` |
| `notes: ["ids[1]: same object as entry 0"]` at the top of the response | A member array (`group_create`, `group_add`, `group_remove`) named the same object twice | Not an error: the object was used once |

`delete`, `move`, `preview`, `enable` and bulk `gh_wire connect` resolve every entry before
changing anything, then act on the entries that resolved and report each failure per entry
(overall `success: false`); given one object, all but bulk `connect` put that failure at the top of the
reply too. `gh_wire(action='list')` with an id that names nothing is an error, not
an empty list.

## Connection Errors

| Error | Cause | Fix |
|-------|-------|-----|
| "Source/Target: Parameter 'X' not found on the input/output side of 'C'…" (`gh_canvas modifier` returns it without the prefix) | The name isn't a port's exact name or nickname. Partial names are never matched (`Pattern` does not reach Cull Pattern's `Cull Pattern` input) | Use the port the error suggests ("Did you mean 'P' (1 P (Cull Pattern))?") or any name/nickname from "Available", or a 0-based index. `gh_canvas(action='info', id='...')` lists every port |
| "Source/Target: Parameter 'X' is ambiguous on the … side of 'C'…" | Two ports share that name or nickname (or match it when case is ignored) | Pass the 0-based index the error lists, or the exact case |
| "Source/Target: Parameter index N is out of range" | The port does not exist — commonly a variable-parameter component whose input count has not been raised yet | The error names the valid range. Add the port first (`gh_canvas(action='zoomable', id='...', side='input', operation='add')`), then wire. An index is never rescued as a name match, so re-sending the same number will not connect. |
| "Source/Target: Parameter 'X' not found on 'C', a free-floating parameter that is its own single port. Available: 0, …" (or "Parameter index N is out of range for 'C', …"; `gh_canvas modifier` returns either without the prefix, and `gh_inspect tree` with `id:` or `ids[i]:`) | The object is a slider, panel or other placed parameter, not a component, so it has no ports to choose between. The spec is checked, not ignored | Pass `0` or one of the names under "Available". `gh_wire connect`/`validate`, `gh_canvas modifier` and `gh_inspect tree` also accept no spec at all. If you expected a component's port, check the id |
| "Target: 'X' is a Number Slider, which takes no input wire…" | The target is a control (slider, toggle, value list, button) or another object with no input grip. `connect` used to report success here. A panel does take input | Wire from it instead, or set its value with `gh_canvas(action='set')`. "Source: … gives no output wire" is the same refusal for a source such as a Quick Graph: wire from what feeds it. An old wire like this can still be removed with `gh_wire disconnect` or `clear` |
| "Source/Target: 'X' is a placeholder for 'T', an object whose plugin is not loaded…" | The file was saved with a plugin this Rhino does not have, so Grasshopper shows a stand-in that never computes. `connect` used to report success here, and saving the file then dropped a wire made into it | Ask the person to install the plugin and reopen the file, or replace the object with an installed component. Its existing wires can still be removed with `gh_wire disconnect` or `clear` |
| "This wire closes a loop: A → B → A…" / "This wire would feed A its own output…" | The target already feeds the source, so the objects would depend on each other. Grasshopper accepts such a wire, but at its next solve it reports "Cyclical data stream detected, parameter X is recursive." and fails there. Nothing was wired | Wire from an object that is not downstream of the target, or break the listed path with `gh_wire disconnect`. When the error says part of the loop is wired by earlier entries of the same bulk call, those entries were made and only this one was refused (the reply has `success=false` and one result per entry, in the order sent); check which wire you meant. If the loop is wanted, for a feedback component that works through one (HoopSnake is the reported example, not verified), send the same call with `allowLoop=true`, as in `gh_wire(action='connect', allowLoop=true)` with your ends: the wire is made and the reply's `loop` names it. A wire from a parameter to itself cannot be made, with `allowLoop` or without, because Grasshopper ignores it |
| `success: true` with `loop: "A → B → A"` from `gh_wire connect` | `allowLoop=true` was given and the wire closed that loop | Expected. Check `gh_inspect(action='status')` after the next solve: unless a component in the loop is built to run in one, the loop reports the cyclical data stream error |
| "Type mismatch" | Incompatible types | `gh_wire(action='validate', ...)` first; add conversion component |

## Data Tree Errors

| Symptom | Cause | Fix |
|---------|-------|-----|
| N×M expected, got max(N,M) | Both inputs flat | Graft one input: `gh_canvas(action='modifier', id='...', param='B', mapping='graft')` |
| Unexpected combinations | Mismatched structures | Align with Graft/Flatten; read current state with `gh_canvas(action='info')` → `modifiers` |
| Wrong item count | Access mode mismatch | Check Item vs List mode |
| Branch counts don't match what you expect | Inputs arrive with different structures | `gh_inspect(action='tree', id='...', side='input')` shows every input's paths and notes `inputs don't line up: …` |
| A count reads `0 stale` (outline) or a tree has `solved: false` | The solver is off, or the object has not computed in the current solution, so the number may be from an earlier solution | Read the `solver` field and the tree's `note`. Turn the solver on (`gh_document(action='solver', enabled=true)`) or recompute before trusting the count. `disabled` means the object is locked |

See `gh://docs/data-trees` for details.

## Is It Busy, Or Is It Dead?

Every tool response carries a compact `status` block:

```json
"status": {"document": "wall-study.gh", "ui": "responsive", "solving": false}
```

When something is off it also carries `solving_since`, `modal_inferred`, `solving_document`, and a
`hint`. `document` is the `.gh` file the call acted on — tools follow whichever canvas tab the human
focused, so check it if results look like they belong to another file. `solving_document` appears
only when a *different* open definition is the one holding the solver: all open definitions share
the single Rhino UI thread, so a heavy solve in a file you are not touching still blocks you.
To have calls refused after a tab switch instead of following it, pin the document with
`gh_document(action='target')`.

If a call is slow, times out, or returns nothing at all, call `gh_inspect(action='connection')`.
It answers from cached state and never touches the Grasshopper document, so it replies even when
every other call is stuck.

| What you see | What it means | What to do |
|---|---|---|
| `ui: "responsive"`, `solving: true` | A solve is running and has held the UI thread for less than 5 s | A busy refusal of `recompute` or `sweep` is expected, not a tool error: poll `connection` until `solving` is false, then call again. Reads such as `outline`, `tree` and `status` wait for the solve until the UI thread has been held 5 s, and are refused as busy after that |
| `ui: "responsive"`, `solving: false` | The host is fine | Treat any error as a real tool error, not a host problem |
| `ui: "blocked"`, `solving: true` | Grasshopper is mid-solve and holding the UI thread | **Wait.** Heavy solves take minutes. Re-probe with `connection`; do not retry in a tight loop |
| `modal_inferred: true` | The UI thread is stuck with nothing solving — a modal dialog is open in Rhino | **Only a human can clear it.** Stop retrying and tell the user to check Rhino for a dialog |
| `ui: "blocked"`, `solving: false`, no `modal_inferred`, hint "A Cordyceps operation…" | A Cordyceps call holds the UI thread (a bake, capture or save), which also keeps `modal_inferred` from seeing a dialog | **Wait.** Once the thread has been silent for more than a minute the hint says a dialog may be open; then ask a human to check Rhino |
| `ui: "unknown"` | No heartbeat recorded yet (the component was just placed) | Retry in a second |
| `grasshopper.target` with `focused_matches: false` | Work is pinned to a document that is not the focused one, so calls that use a Grasshopper document are refused. The host may be fine | See the "Cordyceps is pinned to" rows under [Other Errors](#other-errors) |

`gh_document(action='recompute')` refuses while a solution is running — or while a modal dialog holds the UI thread — rather than queueing or
blocking, and returns `success: false` with `solving: true` and `solving_since`. That is not a
failure to fix — it means "already working, come back". `gh_inspect(action='status')` answers the
same way instead of hanging when the UI thread is not responding.

When it does run, `recompute` schedules the solve and waits for it (up to `timeout` seconds, 1-300,
default 30) without holding the document, so other calls and the `connection` probe keep answering
while Grasshopper solves. `solver` with `enabled=true` and `revert` wait the same way. The reply
carries `solve.state`; see [How a solve ended](#how-a-solve-ended).

The `GET /health` endpoint carries the same three-layer picture under `host`, for a caller outside
the MCP protocol.

## Solver Errors

| Error | Cause | Fix |
|-------|-------|-----|
| "Cyclical data stream detected, parameter X is recursive." on a component or parameter | A wire loop: drawn by a person, or made with `gh_wire connect allowLoop=true`. Grasshopper fails the solve where it meets the loop | `gh_wire(action='disconnect', ...)` one wire of the loop, unless the loop is wanted and a component in it is built to run in one |
| Nothing recomputes; `recompute` replies `solve.state: "solver_disabled"`, or `gh_document(action='info')` shows `solverEnabled: false` | The document's solver was turned off and not turned back on | `gh_document(action='solver', enabled=true)` |
| `solve.state: "solutions_locked"`, or `info` shows `solutionsLocked: true` | Grasshopper's global solver lock is on | Only a human can unlock it; see the table below |

### How a solve ended

`gh_document(action='recompute')`, `gh_document(action='solver', enabled=true)` and
`gh_document(action='revert')` wait for their solve and report
`solve: {state, elapsedMs, solveMs, errors, warnings, remedy}`. `elapsedMs` is how long Cordyceps
waited; `solveMs` is Grasshopper's own solve time, present when a solve ended. `success` (and
`recomputed` for recompute) is true only for `completed`; every other state comes with
`solve.remedy` saying what to do. For `solver` and `revert` the switch or the revert has happened
either way; only the solve's outcome differs.

| `solve.state` | What happened | What to do |
|---|---|---|
| `completed` | The solve finished. `errors`/`warnings` count objects at that level, as `gh_inspect(action='status')` does | Read `status` for details when either is non-zero. `unreadable: N`, when it is there, is how many objects threw while being counted, so they are in neither number; `status` names them |
| `aborted` | The solve was stopped before it finished: someone pressed **Escape** in Grasshopper, or an abort was requested. Outputs may be partial or stale | A human usually stops a solve on purpose. Ask before recomputing again; `outline` shows `the last solution was aborted` and `tree` notes which owners it did not reach |
| `over_budget` | The wait ran out while the solve was **still running**. Cordyceps cannot cancel a solve | Poll `gh_inspect(action='connection')` until `solving` is false, then `gh_inspect(action='status')`. `recompute` is refused while it runs. Pass a larger `timeout` (up to 300) next time |
| `solver_disabled` | This document's own solver is off, so nothing was computed | `gh_document(action='solver', enabled=true)` — Cordyceps can flip this switch, and so can the human |
| `solutions_locked` | Grasshopper's **global** solver switch is off — the "Lock Solver" toggle, or Rhino is mid-command — so no document solves | Cordyceps never changes the global lock: ask a human to unlock it. If Rhino was only busy with a command, retry once it is idle |
| `not_started` | The wait ran out with nothing solving and no solve finished: the scheduled solve never ran. The solver was locked meanwhile, the Grasshopper editor window was not available to start it, or the document raises no solution events | Check `gh_inspect(action='connection')` and `gh_inspect(action='status')`, then retry `recompute` |
| `not_watched` | Cordyceps could not watch the document's solution events — the Cordyceps component's solution watcher is not running — so it could not have told when a solve ended, and scheduled none | Make sure the Cordyceps component is on the canvas and enabled, then retry |
| `document_closed` | The document closed before the solve finished | The outcome is unknown; reopen it and recompute if you still need it |

`clear` only schedules its solve and returns before it runs, with `solve.state: "scheduled"` (or
`solver_disabled` / `solutions_locked` / `not_watched` with a `remedy`). Call `recompute` before
reading results after a `clear`.

### A sweep that stopped or was refused

`gh_document(action='sweep')` keeps the rows that ran. `stopped.reason` is one of the solve states
above or one of these, and `restore.state` says what became of the control:

| What you see | What it means | What to do |
|---|---|---|
| "The N object(s) in sideEffects would solve once per value …" | Something downstream may act each time it solves: a script, a cluster, a plugin's component, a file writer, a recording Data Recorder. Nothing was changed | Pass `allowSideEffects=true` if repeating that is harmless; otherwise disable those objects first, or ask the human |
| "The N object(s) in heldBack lie between the control and an object in read …" | A Data Dam that is not set to Always, a Data Signal or a Data Recorder keeps earlier data, so a row could show another value's result. Nothing was changed, and `allowSideEffects` does not lift it | Read an object before it, or ask the human to set the dam to Always or bypass the object |
| `stopped.reason: "out_of_time"` | The time left did not cover another value and putting the control back, or Rhino was busy with other work until it was used up. The values in `notRun` were not tried | Sweep `notRun` with the `timeout` that `stopped.message` suggests. When it says Rhino was busy, call again once Rhino is free, and add the last value in `steps` if it has `unread` in place of `read`: it is not in `notRun` |
| `stopped.reason: "not_focused"` or `"document_closed"` | The human changed tabs or closed the document during the sweep. If this also stopped the Cordyceps component, the reply may never arrive | Ask the human to focus the document, then check the control with `gh_canvas(action='get')` |
| `stopped.reason: "control_changed"`, `restore.state: "not_restored"` | The human or another call set the control during the sweep. Their value was kept | Do not set it back without asking. `original` is what it held before |
| `stopped.reason: "canvas_changed"` | The human or another call edited the canvas during the sweep, even if only by moving an object, or something that feeds what you read changed (a slider being dragged, the Remote Control Panel, a Button, referenced Rhino geometry). The control is put back unless `restore.state` says otherwise | Make no edits while a sweep runs. Sweep again; the earlier rows are from before the edit |
| `stopped.reason: "recomputed"` | The control, or something it feeds, recomputed after its solve without the sweep asking: a trigger, a loop, a solver that works on over several solves (Kangaroo, Smooth Numbers), or a plugin's component that expires itself. A row can hold a passing result | Do not rely on the rows. Read something that does not depend on the object `stopped.message` names, or ask the human to switch it off, and sweep again |
| `stopped.reason: "busy"` | Another solve was in progress, probably behind a dialog a component is showing | Ask the human to look at Rhino, then check `restore.state` |
| "… no solve can run now (solver_disabled)" or `(solutions_locked)` | The solver is off. A sweep would clear the results downstream and could not recompute them. Nothing was changed | Do what `solve.remedy` says, then sweep again |
| `stopped.reason: "failed"` | A step threw, or the solve's end could not be seen; the message has the cause | Check `restore.state`, then `gh_inspect(action='log')` |
| `restore.state: "pending"` | An over-budget solve still holds Rhino. The control goes back when it ends, unless someone sets it first. It is tried until it has run, and first thing in the next sweep | Leave the control alone. Poll `gh_inspect(action='connection')` until `solving` is false, then read the line in `gh_inspect(action='log')` that `restore.note` names (each sweep has its own): it says what became of the control. Do not judge by `gh_canvas(action='get')`, which names one item of a list and applies a slider's own expression. If the line is still missing a minute after `solving` turned false, ask the human to look at Rhino |
| `restore.state: "not_restored"` | The control does not hold its old value; `restore.note` says why and `restore.holds` what it holds now | `gh_canvas(action='set', value=…)` with `original`, unless someone else set it. When `restore.note` says `set` cannot do it (several items of a value list, none, or one that shares its name), ask the human |
| `restore.state: "restored"` with a `warning` | The control is back, but its solve did not complete, so the canvas may show results of a swept value | `gh_document(action='recompute')` before reading |
| "A sweep of 'X' is still running …" | One sweep at a time | Wait for its reply |
| "A sweep of 'X' has not put its control back yet …" | Its reply was `pending`, and Grasshopper is still in the middle of a solve | Poll `gh_inspect(action='connection')` until `solving` is false, then sweep again: the new call puts that control back first |
| "'X' is disabled …" / "'X' takes its value from a wire …" / "This control feeds the Cordyceps component …" | Sweeping it would change nothing, or would restart the server | Sweep another control |

## Cluster Editor Errors

| Error | Cause | Fix |
|-------|-------|-----|
| All cluster inputs null after recompute | Native F5/recompute destroys input hooks | Use `gh_document(action='recompute')` instead — it is cluster-safe |
| Cluster inputs lost after re-enabling solver | `NewSolution(true)` expires input hooks | Use `gh_document(action='solver', enabled=true)` — it is cluster-safe |
| "snapshot is not available inside a cluster editor" / "revert is not available inside a cluster editor" | The edited document belongs to its cluster; a reverted document would stop updating it | Return to the parent definition and snapshot or revert there |

**CRITICAL:** When working inside a cluster editor, NEVER use Grasshopper's native F5/recompute button — it will destroy all cluster input data (all inputs become null). This is a Grasshopper architectural limitation. Always use `gh_document(action='recompute')` which is cluster-safe. If inputs are lost, close and reopen the cluster editor to recover.

## Script Errors

| Error | Cause | Fix |
|-------|-------|-----|
| "Compilation failed" | Syntax error | `gh_inspect(action='reports')` for details |
| "Type not found" | Missing import | C#: `using Rhino.Geometry;` / Python: `import Rhino.Geometry as rg` |
| Connections lost after `gh_script set` | Param renamed or removed | Check `lostConnections` in response, re-wire with `gh_wire(action='connect')` |
| "Can not determine input code language" | Directive-less body set on a bare unified **Script** component, which has no language until one is given | `gh_script(set)` preserves an existing directive automatically; for a bare Script component with no language yet it now returns a `languageWarning` in the response. Start your `code` with `#! python 3` (or `// #! csharp`) as line 1 and call `set` again — this also recovers a component already in this state. (The dedicated `C# Script` / `Python 3 Script` components carry a concrete language and don't need a directive.) |
| "Cannot set source on 'X': the component's code input parameter is visible" | The component exposes its code as a wired input parameter, so its source is driven by that wire and cannot be assigned directly | Disconnect and remove the component's code input parameter, then retry `gh_script(action='set')` — or feed the code through that parameter with `gh_wire` instead. Nothing was written; the component is unchanged. |
| "Cannot set source on 'X': no writable source member was found" | The component has neither a `SetSource(string)` method nor a writable `Code` property — it is probably not a script component, or its script API is one Cordyceps cannot write to | Confirm the target with `gh_script(action='info')`; the response's `componentType` names what was actually resolved. Reading source may still work even when writing does not. |
| `set` or `configure` returns `success:false`, `rolledBack:true` and "Failed to set script code: …" | The source write failed, or a port sync the component refused. The whole call is rolled back, ports included, so a `configure` never leaves new ports around old code | Nothing changed. Fix the cause the error names and send the call again. |
| `configure` returns `success:false`, "No configuration applied: …", `parametersApplied:false` and a `parametersError` (plus `codeSet:false` when you passed `code`) | The component cannot vary its parameters, so the call was refused whole before anything changed: the code was not written either, and there is no `undo` | The `inputs`/`outputs` echoed in the response are the component's **unchanged** surface, so do not wire to a port you assumed this call created. To set only the source, call again without `inputs`/`outputs`; to reshape ports, use a component that supports variable parameters (the dedicated `C# Script` / `Python 3 Script` components do). |
| Code was set, no error anywhere, and the component keeps producing its old results | Storing source is not the same as recompiling. Rhino builds a program from the script and keeps running that one, so a component whose source was replaced goes on executing the previous build until something invalidates it | `set`/`configure` ask for the rebuild themselves and report it: `rebuilt:true` means the new program is what the next solve runs. `rebuilt:false` always arrives with the reason beside it, and the reason is what tells you which case you have. `rebuildFailed` means a hook threw and the component is probably *still running the old program*: the string names the exception, and `gh_inspect(action='log')` carries the probe trace. `rebuildSkipped` is not a fault — read its string: *no rebuild hooks* means the component recompiles from its own source member, so expire it (change an input, or `gh_document(action='recompute')`) and re-check; *changed neither the component's parameters nor its source* means the call was a no-op and there was no stale program to replace, so recomputing chases nothing. Re-sending code the component already stores writes nothing and records no undo step, but still rebuilds (`rebuilt:true`), so it is the way to force a recompile. |
| A script component's ports were reshaped and it still runs against its old ports | The build reads the component's parameters to shape the program's inputs and outputs, so a program compiled against the ports you just replaced is stale until it is rebuilt | `gh_script(action='configure')` rebuilds whenever it changed anything, parameters included, and `gh_canvas(action='zoomable')` rebuilds a C# or Python script component after `add`, `remove` or `set_count`; both report it the same way `set` does. With no code written, `verified`/`sourceDiverged` compares the running program against the source already stored on the component, so `verified:false` on a C# SDK-mode script is the usual signature rewrite, not a fault. A reply with no `rebuilt` field at all comes from a component that is not a script (Merge, Entwine), which has no program to rebuild. |
| `configure` (or a `zoomable set_count` already at its count) returns `rebuilt:false` with `rebuildSkipped` saying nothing changed | The call reached the component but changed nothing — no `code` and no `inputs`/`outputs`, or `inputs`/`outputs` on a component that cannot vary its parameters, which refuses the whole call | Nothing is wrong with the component; there was no stale program to replace. Check `success`: a `success:false` here comes with `error` and `parametersError` naming the change the component could not accept. Confirm the target is a script component with `gh_script(action='info')`. |
| `set` succeeded but nothing new appears on the outputs | The source compiles into a program that is running, but it failed to build, or it runs and produces nothing | A rebuild does not report compile errors — they surface on the component itself. Run `gh_inspect(action='status')` for the component's error/warning messages and `gh_inspect(action='reports')` for script output. |
| `verified` (on `set`/`configure`/`zoomable`) or `sourceDiverged` (on `get`) is missing entirely | The running program could not be read at all — most often because the component has never built — or there was nothing to compare it against | Not a silent match: `verificationSkipped` (on `set`/`configure`/`zoomable`) or `runningSourceUnavailable` (on `get`) carries the reason, and the probe trace is in `gh_inspect(action='log')`. Never read an absent `verified`/`sourceDiverged` as agreement. |
| `get` reports `sourceDiverged:true` | The stored source and the running program are not identical | Usually expected, not a fault: Rhino rewrites the `RunScript` signature of SDK-mode C# scripts while building them. `runningSource` in the response is what actually executes — compare against that, not against `source`. |
| `set`/`configure` returns a `runScriptWarning`, or outputs stay null with `verified:true` and no error, warning or runtime message anywhere | The code *defines* a `RunScript` function but never calls it, and has no top-level statements. The write and rebuild were sound — it compiles, and the component even syncs its output ports from the signature — but nothing in the program ever executes | Write the body as top-level statements (`a = ...;`), which is what a script component runs; the ports stay as they are. On C#, `set` and `configure` return a `runScriptWarning` when the code is only `using` lines and a `RunScript` definition. They stay silent about anything less clear-cut, so check for a missing call yourself when the outputs are null and there is no warning. `verified:true` is truthful here and *cannot* catch this: the stored and running text are identical. Python 3 gets no `runScriptWarning`, but Rhino rewrites its signature to `def RunScript(self, x, y)`, so the reply has `verified:false` and `get` reports `sourceDiverged:true`. |

## Edits, Undo and Rollback

Every Cordyceps call that changes the Grasshopper canvas is one Grasshopper undo step. A human
beside you presses Ctrl+Z (Cmd+Z on macOS) in Grasshopper and gets the canvas back as it was before
your last call, and Redo (Ctrl+Y on Windows, Cmd+Shift+Z on macOS) puts it back. The reply's `undo`
field names the step as it appears in Grasshopper's undo list (`"Cordyceps: gh_canvas delete"`); it
is absent when the call changed nothing. `gh_document` `undo`/`redo` stay unavailable to agents:
take `gh_document(action='snapshot')` before a risky change and `revert` to restore. Not recorded:
`solver` (a switch), `sweep` (it puts the control back; when `restore.state` is `not_restored`, Ctrl+Z undoes the human's own last step instead), `revert` (it installs a new document whose undo history starts empty), `bake`
(Rhino's own undo covers it), and `zoom`, `view` and the capture actions (view only).

Per-id actions (`delete`, `move`, `preview`, `enable`, bulk `connect`) keep their per-id results:
an id refused at validation is reported and never touched, and the ids that succeed are one undo
step. For `delete` that includes an object that does not report itself as in this document, whose
removal cannot be recorded for undo. The group member arrays (`group_create`, `group_add`,
`group_remove` `ids`) are all-or-nothing instead: one entry that does not resolve fails the call
and nothing is changed. `gh_document clear` takes no ids, and refuses the whole call when any
object on the canvas does not report itself as in this document. An unexpected failure while
applying rolls back the whole call and answers with the rollback reply below instead.

`gh_canvas(action='batch')` is all-or-nothing over its whole list: any step that cannot be done stops all
of them, before the canvas changes.

While a call applies its changes, Cordyceps turns the document's solver off and back on, so the
document raises two `EnabledChanged` events per call; a plugin that listens to them sees each call.

| What you see | What it means | What to do |
|---|---|---|
| `success:false`, `rolledBack:true`, error ending "Nothing was changed: every change this call had made was rolled back." | The call failed partway, and everything it had changed was undone | Nothing to clean up. Fix the cause the error names and retry |
| `rolledBack:false` with `rollbackFailures: [{step, kind, id, error}]`, error "The rollback did not complete: N of M change(s) could not be undone" | Some changes could not be undone; each one is listed with the object `id` and the kind of change | Check the listed objects on the canvas (`gh_canvas(action='info', id=...)`). Ctrl+Z does not cover this call. Revert to a snapshot if you took one |
| `rolledBack:true` and `rollbackFailures` whose `step` is `restore`, `expire`, `schedule` or `afterRollback` | The content was restored, but a step after the undo failed (restoring the solver switch, marking objects for recompute, scheduling the solve, redrawing) | Results may be stale: check `gh_document(action='info')` for the solver switch, then `gh_document(action='recompute')` |
| "… failed: recording it for undo failed (…)" | The change could not be pushed as an undo record, so it was rolled back rather than left on the canvas without one | Retry. If it repeats, read `gh_inspect(action='log')` |
| `success:true` with a `warning` "The edit was made and Ctrl+Z undoes it, but … failed" | The edit happened and is undoable, but a step after it (restoring the solver switch, expiring, scheduling the solve) failed | Check `gh_document(action='info')`, then `gh_document(action='recompute')` |
| An edit's reply carries `solve: {state: "solver_disabled", remedy}` (or `solutions_locked` / `not_watched`) | The edit was made; the solve it asked for was refused by a solver switch. Expected while you have the solver off for bulk work | Not an error. Turn the solver back on (`gh_document(action='solver', enabled=true)`) when the bulk work is done |
| Your call hangs, and `connection` shows `ui: "blocked"`, `solving: false` and no `modal_inferred`, with a hint that a dialog may be open (after a minute) | A modal Grasshopper "undo failed" dialog opened during a rollback: Grasshopper restored an object from its saved state, the restore threw, and it showed a dialog instead of reporting it to Cordyceps. The rollback runs inside your call, which holds the UI thread, so `modal_inferred` cannot turn true; for its first minute the hint reads as Cordyceps' own work | Ask a human to check Rhino for a dialog and dismiss it; your call then returns. Afterwards check the object on the canvas |
| A modal "undo failed" dialog after a human's Ctrl+Z; `connection` shows `modal_inferred:true` | The same restore failure, raised outside any Cordyceps call | Only a human can dismiss it. Afterwards check the object on the canvas |
| A plugin's object comes back different after Ctrl+Z or a rollback | Slider, toggle, panel and value-list values, group membership and colour, and port or script changes are restored from the object's saved state. A third-party object that does not save all of its state comes back with only what it saves | Check that object and set it up again |
| A Relay's wires are gone after `delete` | Deleting a Relay drops its wires; Grasshopper's own Delete reconnects the relay's source to its targets, Cordyceps' does not | Reconnect with `gh_wire(action='connect')`, or Ctrl+Z the delete |
| "Invalid toggle value: 'x'. Use true/false, 1/0, or yes/no." | `set` on a Boolean Toggle reads only those words (case ignored). It used to read every other word, `yes` included, as false | Pass one of them |
| "Configuring a value list needs 'items' …" | `config` on a value list was called without `items` | Pass `items='[{"name":"A","value":"1"}]'` |
| "'items' must be a JSON array of {name, value} objects …", "'items' is empty …", "Item N has an unknown key 'X' …", "Item N has a 'name' that is Null …" | One item is malformed, so the whole list was refused before it was touched. Only the keys `name` and `value` are allowed (a missing one defaults to `Item` / `0`), and each must be text, a number or a boolean | Fix the item the error names. The list is unchanged |
| "Value V out of range [MIN, MAX]" from `set`, or from a slider `add` or `config` | The value is outside the slider's range; on `add` and `config` that is the range the call leaves the slider with (the `min`/`max` passed, else its current bounds, 0-1 for a new slider). Grasshopper would store a different number, so `add` and `config` no longer clamp it | Pass a value in the range, or on `add`/`config` pass `min`/`max` that contain it. Nothing was changed |
| `success:true` with `requested` and `note` "Requested 2.7, but the slider holds 3: …" from `set`, `config` or a slider `add` | The value was accepted, but a slider rounds to its decimal places, or to a whole, even or odd number if that is its slider type. `value` is what it holds now | Use the stored number, or do what `note` says: it advises only what works on that slider. A whole, even or odd slider ignores `decimals`, and its type can be changed only by a person in Grasshopper (right-click, Slider type) |
| "'P' (Param_…) does not support an expression, so nothing was changed. …" | `modifier` was given a formula as `expression` for a param whose type has none. Only Number Slider, Number, Integer, Point, Vector and Complex params do; an Expression component's own ports do not | Put the math in an Expression component wired before the port. For an Expression component's formula use `gh_canvas(action='set', id='...', value='-x*2')` |
| "Expression generated an error …" on a component or param after `set` or `modifier expression=` | The formula was stored but does not evaluate: a typo, a variable that is not an input's name, or a value of the wrong type. The write itself succeeds, because Grasshopper parses a formula only when it solves | Read it back (`action='get'`, or `modifiers.expression` in `action='info'`), fix it and set it again. A port expression knows only `x` |
| "min must be a finite number within ±7.92E+028 (a slider holds a decimal); got …" (or `max`, `value`) | A slider `add` or `config` value that is infinite, or too large for a slider to hold | Pass a smaller number. Nothing was changed |
| "decimals must be 0 to 8; got N. …" | Grasshopper keeps at most 8 decimal places on a slider; a larger request would silently become 8. A negative number other than -1 (which means left out) used to be ignored | Pass 0-8. Nothing was changed |
| "min (X) is greater than max (Y) …", "min (X) is greater than the slider's max (Y); pass max as well …", "max (Y) is less than the slider's min (X) …" | The range would be inverted. A lone `min` or `max` is checked against the slider's other bound: its current one on `config`, the default 0-1 on `add` | Pass both `min` and `max` to move the range (`min` equal to `max` is allowed). Nothing was changed |
| "set_count could not reach N input parameters: Cannot add parameter at index K (it had reached M). Nothing was changed: …" | The component refused a port partway through `zoomable set_count`, so the call rolled back | The component has a limit; pick a count it accepts, or reshape one port at a time with `add`/`remove` to find it |
| "Nothing was cleared: N object(s) on the canvas do not report themselves as in this document …" | `gh_document clear` found objects that have lost their link to the document, whose removal cannot be recorded for undo, so it removed nothing | Rare. Save and reopen the definition, or delete the listed objects by hand in Grasshopper, then clear again |

### A batch that was refused

`gh_canvas(action='batch')` with `success: false` changed nothing (unless `rolledBack` is `false`, above).
`failed` has one entry per fault, so one step can be there twice. Correct every entry and send the whole
batch again, not only the corrected steps. There can be more faults than are listed: one fault in a
step can hide another in it, and a refused wire can hide a loop that a later wire would close. So the next
reply may name another. `step` counts from 0.

| What you see | What it means | What to do |
|---|---|---|
| `failed: [{step, action, argument, error, code, candidates}]` | The single action would have refused that step for the same reason, in the same words | Fix `argument` as you would for the single action. A candidate with `id: null` is an object this batch creates: use its `ref`, or give that step one |
| `notChecked: [{step, action, dependsOn}]` | The step uses an object that a failed step would have created, so it was not judged | Fix the steps in `dependsOn`. This one may still have a fault of its own |
| "'X' is the ref of step N, which comes later …" | A step can use only what earlier steps create | Move the step that creates it before this one |
| "'X' is the ref of the … that step N creates, and also names …" (`ambiguous_name`) | A ref is the same as an object's nickname | Choose another ref |
| "'A.B' is an object's name, and is also port 'B' of 'A' …" (`ambiguous_name`) | A nickname with a dot in it makes the address fit two ways | Name the object by its id or ref |
| "This wire closes a loop … (part of it is wired by earlier entries of this call)" | The steps together make an object depend on itself | Remove one wire of the loop. If the loop is wanted, make that wire after the batch with `gh_wire connect` and `allowLoop=true`, which a batch step does not take |
| "'delete' is not a batch step …" | A batch takes `add`, `set`, `connect`, `move` and `group_create` | Make that change with its own call |
| "'steps' is not valid JSON: … LineNumber: L \| BytePositionInLine: P", or "'steps' has N steps; a batch takes at most 200 …" | The list itself was refused and no step was read | Correct the text at that place (lines count from 0), or send several batches |
| `rolledBack: true` with `failed` naming one step | Every check passed, but that step failed while it was applied. Everything was undone | Leave that step out, and make it with its own call to see what it does |

## Type Marshaling

Numeric parameters (e.g., `x`, `y`, `lens`, `wait`, `timeout`, `azimuth`) accept both JSON numbers (`300`) and string-encoded numbers (`"300"`). The server coerces automatically. If you see "Cannot convert String to int/double", the value is not a valid number.

## Other Errors

| Error | Cause | Fix |
|-------|-------|-----|
| "Unknown argument: 'x' (did you mean 'y'?). Valid parameters: …" (one wrong name) or "Unknown arguments: 'x' (did you mean 'y'?), 'z'. Valid parameters: …" (several) | An argument name is not a parameter of that tool. Names are exact and case-sensitive (`sourceid` is not `sourceId`). Nothing was run | Every unknown name is listed in one response with the closest valid parameter where one is near; fix the names and resend. When `arguments` is not a JSON object the error is "Invalid arguments: 'arguments' must be a JSON object…" instead |
| "'save' has no argument 'timeout'. It takes path. Nothing was run." (`code: "unused_argument"`) | The tool has that argument, and this action does not use it. It used to be ignored | If `error` adds a hint (in brackets after the name, or a sentence after "It takes …"), do that first. If the name misspells one the action takes, correct it. Otherwise drop it, and if you meant it for another action (`action='help'` lists what each takes), make that call once this one has succeeded. An argument sent with its documented default, `null` or empty text is not counted as given |
| "'id' is not used when 'ids' is given." and the like (`code: "unused_argument"`) | Two arguments of the call exclude each other, whatever their values. `help` lists these under the action's `conditions` | Send only the one you meant. If you meant the first as one more entry of the list (`ids`, `moves`, `connections`), add it there |
| "'timeout' is not used when enabled='false'." and the like (`code: "unused_argument"`) | With the other argument at that value, this one does nothing | If you meant what it does, keep it and send the other argument with a value that uses it (the action's `conditions` in `help` list the values that rule it out). Do not leave the other one out, as it may be required, and know that its new value changes what the call does. Otherwise drop the first |
| "'count' is not used unless operation='set_count'." or "'sourceParam' is not used without 'targetId'." (`code: "unused_argument"`) | The argument works only beside the other one, at that value where one is named | If you meant what it does, send the other argument as the sentence names it; otherwise drop the first |
| "'X' is another name for 'Y', and the call gives them different values." (`code: "unused_argument"`) | Both names of one argument were given, with different values | Send one of them |
| "'items' is not used on a slider …" / "'min' is not used on a value list …" (`config`) | `min`, `max`, `value` and `decimals` configure a slider, `items` a value list. Nothing was changed | Pass the settings of that kind of object. `action='set'` chooses an item of a value list |
| "Component not found" / "No object named …" for the Cordyceps component | Cordyceps' own bridge component and the objects wired to it are hidden from every tool | Work with other components |
| "No active Grasshopper document" or "… canvas" (`code: "no_document"`), "No active Rhino document" | GH/Rhino not ready | Ensure document open, `gh_document(action='info')` |
| "This call was not run. Cordyceps is pinned to 'A' (…), and the focused Grasshopper document is 'B' (…)" | Work is pinned to A (`gh_document(action='target')`), and the human focused another tab or opened a cluster editor. Nothing was read or changed | Ask the human to focus A. If you set the pin, you may move it (`id='<B's id>'`) when B is what you should be working on, or clear it with `id='none'`. If you did not, another client may be relying on it: ask the human first |
| "… pinned to 'A' (…), which is not open …" | The pinned document was closed. The pin is kept, so that your next call does not land on whatever tab Grasshopper moved to | Ask the human to open the file again (it keeps its id, so the pin fits at once), or move or clear the pin if you set it (ask first if you did not). An unsaved document that was closed is gone |
| "… The open document 'B' has the pinned id but is another file …" (or "… but was never saved, so it is not the pinned file …") | Another file: the human saved the pinned document under a new name, or opened a copy of it in its place. Never saved: most likely a new document made from the same template. All of them have the same id | If you set the pin and B is the document to work on, pin it again with the same id: `gh_document(action='target', id='<id>')`. If you are not sure it is, ask the human. |
| "… pinned to 'A' (…), but N open documents have that id" | A copy of A is open too. A "Save As" copy keeps the id, and so do new documents made from a Grasshopper template file | Ask the human to close the copy, or move or clear the pin if you set it (ask first if you did not) |
| "'id' is only for action='target'" (`gh_document`) | An `id` was given to another `gh_document` action, which always works on the focused document. Nothing was run | Drop `id`. To be sure which document is meant, pin it first |
| "Snapshot 'v' was taken of 'A', not of 'B'" (`revert`, `snapshot_delete`) | A snapshot belongs to the document it was taken of, and a different document has focus | Ask the human to focus that document in Grasshopper, or take a snapshot of the focused one. `gh_document(action='snapshots')` shows each snapshot's `document` and `focused` |
| "Snapshot not found: v. Snapshots of 'B': …" | No document holds that name (typo, deleted, or evicted under the 20-snapshot cap) | Use a name from the list; snapshot names are case-sensitive |
| "Layer 'A::B' does not exist and Rhino could not create it, so nothing was baked. …" | No layer has that full path or short name, so `bake` made it as a new top-level layer by the text alone, and Rhino refused that name; a path to a nested layer is the likeliest | Create it with `rhino_scene(action='layer_create', name='B', parent='A')`, each level in turn, then bake again with the full path |
| "Component has no bakeable outputs" | The object is not a component (a slider, panel or free-floating parameter), or it has no outputs | Bake a component whose outputs hold geometry |
| "Nothing was baked: none of the N items could be baked (see skipped)" from `gh_canvas bake` | The outputs held N items and none became a Rhino object. Each entry of `skipped` is `{output, index, type, reason}`, the reason one of "not geometry, so there is nothing to bake", "the geometry is not valid" (with why, when Grasshopper says), "the geometry cannot be converted to a Rhino object" and "Rhino refused to add it". Nothing is left behind: with no geometry among the items the call changed nothing, and a layer it made for the bake was deleted again (`layer` is null) | Bake a component that outputs geometry, or the one that feeds this one; fix an invalid item upstream |
| `success: true` from `bake` with `skipped` and a `note` "N of M items were not baked …" | Some items were baked and some were not. `bakedCount` and `objectIds` are the ones baked, `itemCount` how many items there were; at most 50 are in `skipped` | Read `skipped` for what was left out and why |
| `success: true` from `bake` with `itemCount: 0` | The outputs hold no items, so there was nothing to bake | Check the component with `gh_inspect(action='status')`; it may have failed or have no input |
| "Layer name 'X' is ambiguous: N layers have it. Use a full path: 'A::X', 'B::X'" (`rhino_scene` `objects`, `select`, `set_layer`, `layer_set`, `layer_delete`, `place_image`; `layer_create`, which puts `parent: ` in front; `gh_canvas bake`) | Several layers have that short name under different parents. A layer is named by its full path or by a short name only one layer has, case ignored. Nothing was changed | Pass the full path of the one you mean |
| "Layer 'X' fits N layers whose full paths differ only by case: …. Rename one of them in Rhino" | Two layers have the same full path but for case, and names are compared ignoring case | Rename one in Rhino, then call again |
| "Layer 'X' not found" from `objects`, `select`, `layer_set` or `layer_delete`, or "Parent layer 'X' not found" from `layer_create` | No layer has that full path or short name. `objects` used to answer `count: 0` | `rhino_scene(action='layers')` lists them |
| "Unknown type filter: 'X'. Use brep, curve, mesh, …" from `objects` or `select` | The type is not one of the listed names. `objects` used to list every object. Nothing was listed or selected | Use one of them, or `'all'` |
| "Material name 'X' is ambiguous: N materials have it: 'X' (id …), 'x' (id …). Pass the id of the one you mean" (or "Environment name …") from `material_apply`, `material_texture`, `material_delete`, `ground`, `env_set`, `env_delete` or `skylight` | Several materials (environments) share the name, case ignored. Nothing was changed | Pass one `id` from the message, or from `material_list` / `env_list` |
| "Material name 'X' is ambiguous: … Choose a name no other material has" from `material_create` or `material_instantiate` (`env_create`: "Environment name …") | Several existing materials (environments) already share the name, so the call cannot say which one already exists. Nothing was created. A name one has answers `alreadyExists: true` instead | Use another name, or act on one of the existing ones by id |
| "Material 'X' not found" / "Environment 'X' not found" from `rhino_render` | No material (environment) has that id or name. A number is a name, never an index into the material table. Nothing was changed | Check with `material_list` / `env_list` and pass a name or id from there |
| "Invalid azimuth: 400 (must be 0 to 360)." and the like, from `rhino_render` `sun`, `settings`, `ground` or `skylight` | Every bad value of the call is named in the one error, with what it takes: `azimuth` 0 to 360, `sunAltitude` and `latitude` -90 to 90, `longitude` -180 to 180, `intensity` and `shadowIntensity` a finite number >= 0, `groundAltitude` a finite number, `dateTime` ISO 8601, a colour `#RRGGBB`, `R,G,B` or a name, `style` `solid`, `gradient` or `environment`. Nothing was changed, and no undo record was left | Fix every value named and send the whole call again |
| "Render timed out" | Slow render | Increase timeout or reduce complexity |
| "Invalid color: X" from `rhino_render material_instantiate`, or "Invalid color format: X" / "Invalid color: X (emission)" from `material_create` | The `color` or `emission` is not hex `#RRGGBB`, `R,G,B` or a color name. No material was created | Pass a color in one of those forms, or omit the optional one |
| "Not every object was …: Rhino refused the change for N of M (see failed)" from `rhino_scene` or `rhino_render` (`material_apply` begins "The material was not applied to every object: "), or "… (see notSelectable)" from `select` | Rhino did not change those objects, most often because they or their layer are locked. `success` is false although the other objects **were** changed; `failed` entries read `<id>: Rhino refused the change`, and `notSelectable` holds bare ids | Do not repeat the whole call blindly. Unlock the objects or their layers (`layers`, `layer_set locked='false'`), then retry only the listed ids |
| "…: N of M do not exist in the document (see notFound)" from the same actions, `material_apply`, `bbox` and `zoom` | Those ids name nothing: deleted, or from another document. The other objects **were** changed (for `bbox` and `zoom`: the box or view covers only them) | Get current ids (`objects`, `light_list`); do not repeat the call for the ids that worked |
| "Layer 'L' was not deleted and nothing was changed: Rhino would not delete N of the M objects on it (see failed). …" from `layer_delete deleteObjects=true` | Rhino keeps objects that are locked, hidden, or on a locked or hidden layer. Deleting only the others is not what was asked, so nothing was deleted. `failed` lists up to 50 with the reason for each | Unlock and show them or the layer (`layer_set locked='false' visible='true'`, `show`), then repeat the call |
| "Layer 'L' was not deleted and nothing was changed: layers below it have objects on them: 'L::A' (3 objects). …" from `layer_delete` | Rhino removes empty child layers with their parent, and keeps the parent while any layer below it, at any depth, holds an object | Delete the named layers first, deepest first, or move their objects (`set_layer`), then repeat the call |
| `note`: "Rhino refused to move (or delete) N of M objects on the layer; skipped says where each is now" from `layer_delete` | Rhino refused some objects while the call ran. `success` says whether the layer went; up to 50 of the objects are in `skipped`, each with the layer it is on now. While objects remain on a layer, Rhino keeps it | Read `skipped`. If the layer is still there, unlock or show those objects and repeat the call |
| `note`: "N of M earlier objects with this name were not replaced …" from `place_image replace=true` | The new picture was placed, and old ones Rhino would not delete are still there with it. Up to 50 ids are in `notReplaced` | Unlock or show those objects, then `delete` them by id. |
| "Not every light was …: N of M match no light in the document (see notFound)" from `light_set` or `light_delete` | Those ids are deleted lights, or objects that are not lights. The other lights **were** changed | Take ids from `light_list` |
| `note`: "N of M matching objects were skipped: they are locked or hidden" (`select` by `type`/`layer`), or "… selected objects …" / "… hidden objects were skipped …" (`hide selected=true`, `show all=true`) | Not an error: the call did everything Rhino allows. Up to 50 of the skipped ids are in `notSelectable` (`select`) or `skipped` | Nothing, unless you need those objects: unlock or show them, then repeat the call |
| "No lights were modified: none of the requested properties apply to the matching lights' types (see failed)" | The properties given do not exist on that kind of light (`spotAngle` on a point or directional light). The light table was not asked | Use `light_list` for each light's `lightType` and pass properties it has |
| "File is not a recognized image: <path>" or "Image file is empty: <path>" (`place_image`) | The file's first bytes are not those of an image format Cordyceps recognises (such as PNG, JPEG, TIFF, BMP, GIF, WebP, HDR, EXR, TGA or PCX), or the file is empty. A TGA is recognised only under a `.tga` name. Nothing was changed: no layer was created and, with `replace=true`, the old picture is kept | Pass a real image file |
| "Image file could not be read: <path>" (`place_image`) | The file exists but could not be opened (permissions, in use). Nothing changed | Fix the file's permissions, then retry |
| "Invalid layer path 'X': empty segment" (`set_layer`, `place_image`) | A path such as `New::` or `A::::B` has a blank part. No layer was created | Pass `Parent::Child` with every part named |
| "Invalid layer path 'X': 'Y' is not a valid layer name" (`set_layer`, `place_image`) | Rhino does not accept that part as the name of a new layer. No layer was created | Use a plain name for that part, without leading brackets |
| "Invalid color: X" from `layer_set` | The color does not parse. The layer was not changed, including by the other values in the call | Pass a color as hex, `R,G,B` or a name |
| "Rhino did not apply visible to layer 'L': it is the current layer, which Rhino does not hide or lock. …" (or "its parent layer is hidden", "… locked") from `layer_set` | Rhino ignored the settings listed in `notApplied`; `color`, `visible` and `locked` in the reply are what the layer has now. Settings in `modified` **were** changed | For the current layer, make another one current first (`rhino_scene(action='script', cmd='_-Layer _Current "Other" _Enter')`). For a child layer, show or unlock the parent. Then repeat only what is in `notApplied` |
| "Invalid 'deleteObjects' value: 'X'. Use true/false, 1/0, or yes/no." (any boolean argument of `rhino_scene` or `rhino_render`, `fit` and `transparent` of `gh_document`, `clear` of `gh_inspect`; several bad ones are named together) | The text is not a boolean Cordyceps reads. Nothing was run, so nothing changed | Pass one of those words (case ignored), or leave the argument out for its default |
| "Document is busy: another operation held the ... document lock for more than N seconds" | A prior request is running a long operation, or the Rhino UI thread is wedged (e.g. an infinite-loop script component) | Wait and retry; if it persists, a script component is likely stuck — fix or remove it, and restart Rhino if needed. Operations are serialized on the single Rhino UI thread, so only one runs at a time. |
| "MCP server is shutting down; the request was not processed" | The Cordyceps component was removed (or its port changed) while this request was in flight | Transient — the server stopped. Re-place the component (or restore its port) and reconnect, then retry. |
| HTTP 500 with no body | The server failed while handling the request. The call may already have run | Do not just resend it: an edit could be made twice. Check the canvas first (`gh_canvas(action='outline')`), and read the error in `gh_inspect(action='log')` |
| HTTP 400 with no body | The request itself was malformed: not JSON, not one request object (batches are not supported), or a `method` or `id` that cannot be read. Nothing ran | Fix the message and send it again. This comes from the MCP client, not from a tool's arguments |
