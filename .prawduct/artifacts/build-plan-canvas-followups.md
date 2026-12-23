---
artifact: build-plan
version: 2
scope: canvas-followups
branch: fix/canvas-followups
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/data-model.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because most of them edit GhInspectTool.cs or the canvas reader; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — a reply says what was and was not done

Branch: `fix/canvas-followups` (off `develop` at 6a59371). One PR.
Critic mode: one `cumulative` review at the end; Chunk 13 is `cumulative-final`.

## Goals

- **Response taken:** proceed. The work is the defects that the build delegates and reviewers of
  2026-12-22 noticed outside their own tracks. Four are filed (#132, #134, #135, #136). The rest
  exist only in the coordinator's brief, so each chunk below is their requirements record: what
  happens today, what should happen, how it is proven. Each was confirmed in the code at 6a59371
  before it was planned.
- **Product:** a reply says what was and was not done, and one odd object does not hide the state of
  everything else.
- **Architecture:** decisions and reply shapes go in host-free files with tests. There is one rule
  for each thing: port specs in `src/Cordyceps/Core/ParamSpecLookup.cs`, unreadable objects in
  `src/Cordyceps/Core/Canvas/NodeRead.cs`, infrastructure in `ToolHelpers.GetCordycepsInfrastructureIds`.
- **Constraint:** two tracks are in flight beside this one. The expressions track owns
  `src/Cordyceps/Tools/Unified/GhCanvasTool.cs`, where the help for `group_remove` and `group_move`
  lives, so that help text is held under "Held for integration". The document-pin track changes how
  the focused document is reached; nothing here reads it directly.
- **Already done, not rebuilt:** #137. `trace` replies with `depthLimit` when its limit kept
  something out (`src/Cordyceps/Core/Canvas/TraceView.cs`, tests `DepthLimit_IsSaidOnlyWhenItKeptSomethingOut`
  and `DepthLimit_NamesTenObjects_AndCountsTheRest`), and the `trace` help states the limit. That is
  what #137 asks for.
- **Facts this plan rests on** (decompiled from the referenced Grasshopper 8.0.23304 package):
  1. A group's `Pivot` setter does nothing, and its bounds are computed from its members. Setting the
     pivot of a nested group, which `group_move` does today, moves nothing.
  2. A missing plugin's object is a `GH_PlaceholderComponent` or `GH_PlaceholderParameter`. Both are
     internal and implement the internal interface `IGH_PlaceholderObject`, so they can only be
     recognised by name. They have no solve code, and saving writes back the data they were read
     from, so a wire made into one is also lost on save.
  3. `GH_Group.RemoveObject(Guid)` removes the id from the list without looking the object up.
- **Inferences** (all inferred by the coordinator under the owner's 2026-12-22 ruling,
  `.prawduct/owner-rulings.md`; none is the owner's words):
  1. `group_move` moves everything in the group, through nested groups, each object once. A nested
     group is named in `nestedGroups` and is not counted, because it has no position of its own.
     Why: `outline` already counts a nested group's objects as members of the outer one, and
     Grasshopper itself offers `ObjectsRecursive` for this. The alternative, naming nested groups in
     `notMoved`, would leave the caller to move each one and move shared members twice.
  2. `group_move` neither moves, counts nor lists Cordyceps's own objects. Why: `group_list` leaves
     them out of a group's members without comment, and every lookup treats them as absent. A nested
     group is hidden with them when it holds one, but a person's objects in it are not Cordyceps's
     own, so those move and are counted (settled in review).
  3. `group_remove` takes a stale id only as the full GUID, which is how `group_list` and
     `group_move` print it. A prefix or a name is still read as naming an object. Why: this removes
     a membership that undo would restore, so it should happen only when asked for exactly.
  4. `trace` refuses an unknown `direction`, a blank one included, as `tree` does for `side`.
  5. `outputs` keeps `count` as it is and adds `nulls` when there are any. Why: `tree` counts nulls
     in `items` and reports `nulls` the same way, so changing `count` would make the two disagree.
  6. `connect` and `validate` refuse a placeholder at either end; `disconnect` and `clear` do not.
     Why: that is the existing split for wires that cannot work.
  7. A parameter that draws no output grip has no output in the snapshot, unless something is wired
     from it. This mirrors the rule for inputs. `outline` then no longer lists such an object under
     `ends`, as it never listed a component without outputs. A cluster output hook draws no output
     grip either, but keeps its output: it is where the cluster's data leaves (settled in review).
  8. An object that threw is reported on its own, `success` stays true, and the new fields appear
     only when there is such an object, as `status` and `trace` already do. The exception is `tree`, where
     the caller named the object: that target gets an error and `success` is false, as for any other
     target `tree` cannot read.
  9. When some object's nickname cannot be read, a name still resolves for a read or an edit, but
     not for a call that removes something: that one asks for the id. Why: the unread object may
     carry the same name, and the product's rule is that a doubtful name never picks a delete.
  10. An unreadable object whose nickname may or may not be its type's default counts as default. Why:
     the same rule as 9; `outline` then prints its id.
- **Decided while building:** the note that an unread object may carry a name that matched nothing,
  written for `trace`, moved into the resolver, so every lookup gives it. A parameter object's port is
  read once for both its sides, because reading it twice counted a wire that could not be placed twice.
- **Out of scope:** `find`, `list` and `validate` for objects that throw while they are being
  described (`src/Cordyceps/Tools/Unified/GhCanvasTool.cs`); the shared scan stops failing under them, but
  their own reads stay unguarded. The second half of #99.
- **Norm dispositions:** few tools, many actions: conforms (no new action). UI-thread access:
  conforms (no new entry point). `success` JSON, nothing thrown across the boundary: conforms.
  Documentation audit: conforms, with the held help text as the recorded exception.
- **Level:** High for the rules. The Grasshopper side is verified by reading only until the live
  check runs.

## Status

- [ ] Chunk 01: the server instructions except disconnect
- [ ] Chunk 02: trace refuses an unknown direction
- [ ] Chunk 03: outputs says how many items are null
- [ ] Chunk 04: reports leaves out Cordyceps's own scripts
- [ ] Chunk 05: tree checks the port spec on a free-floating param
- [ ] Chunk 06: outline names every object someone named
- [ ] Chunk 07: group_remove drops a stale member
- [ ] Chunk 08: connect refuses a missing plugin's placeholder
- [ ] Chunk 09: an object with no output has none in the snapshot
- [ ] Chunk 10: group_move moves what nested groups hold
- [ ] Chunk 11: one guarded infrastructure scan, and solve counts that survive a bad object
- [ ] Chunk 12: outline reports an unreadable object
- [ ] Chunk 13: the live reads and name lookups survive a bad object

### Chunk 01: the server instructions except disconnect

- Today: the server instructions say to omit the spec for a free-floating param, but `gh_wire`
  `disconnect` requires both specs. They also do not list `tree` among the actions that refuse a
  wrong one (true after Chunk 05).
- Should: the one sentence excepts `disconnect` and names `tree`.
- `src/Cordyceps/McpServer.cs`: that sentence only.

Done when: the sentence is true of all four actions. Proven by reading; it is text.

### Chunk 02: trace refuses an unknown direction

- Today: `gh_inspect(action='trace', direction='sideways')` walks upstream and echoes `sideways`.
- Should: anything but `upstream` or `downstream` (case ignored) is an error naming both, before the
  canvas is read. Omitted still means upstream. **Breaking.**
- `src/Cordyceps/Core/Canvas/TraceView.cs`: the rule. `src/Cordyceps/Tools/Unified/GhInspectTool.cs`:
  ask it first; the help.

Done when: host-free tests cover each spelling. The existing test row that pinned `sideways` as
upstream becomes a refusal, because it pinned the defect.

### Chunk 03: outputs says how many items are null

- Today: `gh_inspect(action='outputs')` can say `count: 3` over a `preview` of two, with
  `truncated: false`.
- Should: the entry has `nulls: 1` when there are nulls, and is unchanged when there are none.
- `src/Cordyceps/Core/DataTrees/ValuePreview.cs`; the help in `src/Cordyceps/Tools/Unified/GhInspectTool.cs`.

Done when: the exact JSON of an entry with and without nulls is tested.

### Chunk 04: reports leaves out Cordyceps's own scripts

- Today: `gh_inspect(action='reports')` lists a script component wired to the Cordyceps bridge, which
  every other listing hides.
- Should: it is left out, as `disconnected` does. **Breaking** for a caller that read it there.
- `src/Cordyceps/Tools/Unified/GhInspectTool.cs`.

Done when: the action filters by the shared infrastructure ids. The filter is one host call over ids
that `InfrastructureIdsTests` covers, so its proof is the live check.

### Chunk 05: tree checks the port spec on a free-floating param

Closes #135.

- Today: `tree` reads a slider or a placed parameter whatever `param` says.
- Should: `0`, its own name or nickname, or no `param`; anything else is that target's error, in the
  words `gh_wire` uses. **Breaking.**
- `src/Cordyceps/Tools/Unified/GhInspectTool.Tree.cs`: both branches go through
  `ToolHelpers.ResolveParamOnObject`, so no copy of the resolution remains there. The help.

Done when: the file no longer calls `ParamSpecLookup` itself. The rule is covered by
`src/Cordyceps.Tests/ParamSpecLookupTests.cs`; the wiring is a live check.

### Chunk 06: outline names every object someone named

Closes #134.

- Today: on a canvas without groups, an object in the middle of a network is listed under `named:`
  only when its nickname can be printed. One nicknamed `Width (m)`, or sharing its nickname, is
  nowhere in the overview, and so not in `labels`.
- Should: it is listed by its handle and type, so `labels` carries its nickname. An object with a
  default or blank nickname is still only counted.
- `src/Cordyceps/Core/Canvas/OutlineView.cs`; `src/Cordyceps/Knowledge/CanvasOutlineGuide.md`.

Done when: `src/Cordyceps.Tests/CanvasOutlineTests.cs` covers both cases and the blank one.

### Chunk 07: group_remove drops a stale member

Closes #132.

- Today: Grasshopper keeps a deleted object's id in its groups, so that undo restores the
  membership. `group_move` reports such an id, but `group_remove` refuses it, because every entry
  must resolve to an object.
- Should: an entry that is the full GUID of a listed member with no object on the canvas is removed.
  It is in `removedIds`, and in `notOnCanvas` as well, because the caller gave up what undo would
  restore. A GUID that is neither an object nor a member still fails the call, and so does one of
  Cordyceps's own.
- new `src/Cordyceps/Core/GroupRemove.cs`: which entries resolve, and what leaves.
  `src/Cordyceps/Tools/Unified/GhCanvasTool.Groups.cs`: use it.
- `src/Cordyceps/Knowledge/CommonErrorsGuide.md`: the `notMoved` row says to delete and recreate the group.

Done when: host-free tests cover each kind of entry, alone and mixed.

### Chunk 08: connect refuses a missing plugin's placeholder

- Today: `connect` wires to and from the placeholder that stands in for a missing plugin's object and
  reports success. It never computes, so no data can pass.
- Should: `connect` and `validate` refuse it at either end, naming the type and what to do.
  **Breaking.** `disconnect` and `clear` still work on one.
- `src/Cordyceps/Core/Canvas/WireRules.cs`: recognise the type by its interface's name, and the words.
  `src/Cordyceps/Tools/Unified/GhWireTool.cs`: ask before the grips. The help and
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`.

Done when: host-free tests cover recognition and both refusals.

### Chunk 09: an object with no output has none in the snapshot

- Today: `CanvasReader` gives every parameter object an output, including ones that draw no output
  grip (Quick Graph, Pie Chart), so `outline` prints an item count for an output nobody can wire from.
- Should: no output, unless something is wired from it anyway.
- `src/Cordyceps/Core/Canvas/CanvasSnapshot.cs`: the rule. `src/Cordyceps/Core/Canvas/CanvasReader.cs`: ask it.

Done when: the rule is tested host-free, and `outline` of a node without outputs is tested.

### Chunk 10: group_move moves what nested groups hold

- Today: a member that is a group is counted in `movedCount`, and neither it nor its contents move.
  A nested group of Cordyceps's own is counted too.
- Should: Inferences 1 and 2. A stale id found in a nested group is in `notMoved`, naming that group.
  **Breaking:** more moves, and `movedCount` counts objects only.
- `src/Cordyceps/Core/GroupMove.cs`; `src/Cordyceps/Tools/Unified/GhCanvasTool.Groups.cs`;
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`.

Done when: host-free tests cover nesting, an object in two groups, a cycle, a stale id in a nested
group and an infrastructure member, and the replies pinned today are unchanged.

### Chunk 11: one guarded infrastructure scan, and solve counts that survive a bad object

First part of #136.

- Today: `ToolHelpers.GetCordycepsInfrastructureIds` asks every component its name, so one that
  throws fails every action that calls it; `CanvasReader` carries a second, guarded copy.
  `SolveCoordinator.CountRuntimeMessages` reads each object unguarded, so a `recompute` whose solve
  completed can answer with an exception.
- Should: the shared scan is the guarded one, and there is one. `recompute`, `solver` and `revert`
  count over the snapshot `status` reads, and `solve.unreadable` appears when some objects threw.
- `src/Cordyceps/Core/ToolHelpers.cs`, `src/Cordyceps/Core/Canvas/CanvasReader.cs`,
  `src/Cordyceps/Core/SolveCoordinator.cs`, `src/Cordyceps/Core/Canvas/ObjectHealth.cs`,
  `src/Cordyceps/Core/SolvePolicy.cs`, and the line in
  `src/Cordyceps/Tools/Unified/GhDocumentTool.cs` that passes the counts on.

Done when: the counts and the `solve` field are tested host-free, and `CanvasReader` has no scan of its own.

### Chunk 12: outline reports an unreadable object

Second part of #136.

- Today: `outline` fails, naming the object.
- Should: it reports everything else. The object is in `problems` as `unreadable: MSG`, counted in
  the summary, and named in `unread` because the wires into it are unknown. It is never called
  unconnected, solved or an end.
- `src/Cordyceps/Core/Canvas/OutlineView.cs`, `src/Cordyceps/Core/Canvas/NodeRead.cs`,
  `src/Cordyceps/Core/Canvas/ObjectResolver.cs`, `src/Cordyceps/Tools/Unified/GhCanvasTool.Outline.cs`,
  `src/Cordyceps/Knowledge/CanvasOutlineGuide.md`.

Done when: all three views are tested over a snapshot with such a node, and every golden reply is unchanged.

### Chunk 13: the live reads and name lookups survive a bad object

Closes #136.

- **Type:** cumulative-final
- Today: `tree` over many objects fails whole when one throws, `disconnected`, `reports` and
  `gh_wire list` fail when any does, and a lookup by nickname or id prefix fails when any object on
  the canvas cannot be read.
- Should: `tree` gives that target's error and the other trees. The three listings carry `unread`
  naming the objects they could not describe. A lookup finds every object it can; Inference 9 says
  what a removal does.
- `src/Cordyceps/Core/Canvas/CanvasReader.cs`, `src/Cordyceps/Core/Canvas/NodeRead.cs`,
  `src/Cordyceps/Core/ToolHelpers.cs`, `src/Cordyceps/Tools/Unified/GhInspectTool.cs`,
  `src/Cordyceps/Tools/Unified/GhInspectTool.Tree.cs`, `src/Cordyceps/Tools/Unified/GhWireTool.cs`,
  and the documents that say which actions fail on such an object.

Done when: the lookup rule and the `unread` text are tested host-free, and the live check is written
under "Held for the wave records commit".

## Held for integration

`src/Cordyceps/Tools/Unified/GhCanvasTool.cs` belongs to the expressions track, so these lines of help
are for the coordinator to apply there at the merge. Until then the help for `group_remove` and
`group_move` describes the old behaviour.

- `group_move`, Description: `Move every object in a group by an offset, those in nested groups included`.
- `group_move`, second tip: replace its first two sentences ("movedCount counts the members with a
  position on the canvas. Any other id the group lists is named in notMoved [{id, error}].") with:
  `movedCount counts the objects moved, each once, those inside nested groups included; nestedGroups lists the ids of those groups (absent when there are none). Any id left behind is named in notMoved [{id, error}], which says when a nested group is the one listing it.`
- `group_remove`, one more tip: `A member whose object is no longer on the canvas (group_move names it in notMoved) is removed by its full GUID, not by a prefix or a name. The reply lists it in notOnCanvas as well as removedIds; undoing the delete then no longer puts the object back in the group.`

## Held for the wave records commit

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`. Several PRs of one wave appending to those two files at once
collide at merge, so the coordinator applies every track's entries in one records commit after the
wave merges.

### `CHANGELOG.md`, under `[Unreleased]`

**Added**

- **`gh_canvas(action='group_remove')` drops a member whose object is gone** - Grasshopper keeps a deleted object's id in its groups so that undoing the delete restores the membership, and `group_move` names such an id in `notMoved`. Pass that full GUID to `group_remove` to drop it; the reply lists it in `notOnCanvas` as well as `removedIds`. Undoing the delete then no longer puts the object back in the group ([#132](https://github.com/brookstalley/cordyceps/issues/132)).

**Changed**

- **Breaking: `gh_canvas(action='group_move')` moves what nested groups hold** - A group inside the moved group was counted in `movedCount`, but nothing in it moved. Its objects now move with the rest, each once however many groups hold it. `movedCount` counts objects only, and `nestedGroups` lists the ids of the groups inside. Cordyceps's own objects are neither moved nor counted, but a person's objects in the same nested group are.
- **Breaking: `gh_wire` `connect` and `validate` refuse a missing plugin's placeholder** - Grasshopper shows a stand-in for an object whose plugin is not loaded. It never computes, so a wire to or from it carries no data, and `connect` reported success. `disconnect` and `clear` still work on one.
- **Breaking: `gh_inspect(action='trace')` refuses an unknown `direction`** - Anything but `upstream` or `downstream` was read as upstream and echoed back. Case is still ignored, and leaving it out still means upstream.
- **Breaking: `gh_inspect(action='tree')` checks `param` on a slider, panel or other placed parameter** - It was ignored. Now `0`, the object's own name or nickname, or no `param` is accepted, and anything else is an error, as in `gh_wire` ([#135](https://github.com/brookstalley/cordyceps/issues/135)).
- **Breaking: `gh_inspect(action='reports')` leaves out scripts wired to the Cordyceps component** - Every other listing already did.
- **Breaking: a call that removes something may ask for an id where it took a nickname** - Only while some object on the canvas throws when asked its own nickname, because that object may carry the same one. The error says so and prints the id to pass. Reads and edits still take the nickname. An object that throws when asked whether its nickname is its type's default is treated as if it is, so that nickname does not select it for removal either, and `outline` prints its id.
- **Breaking: `gh_canvas(action='outline')` no longer calls a Quick Graph an end** - Objects with no output to wire from were listed under `ends:` with an item count. They are now only counted. Inside a cluster, a Cluster Output is still an end.
- **`gh_inspect(action='outputs')` says how many items are null** - `count` includes nulls and `preview` leaves them out, so the two could disagree without a word. `nulls` is there when there are any.

**Fixed**

- **Breaking: one object that throws no longer fails `outline`, `disconnected`, `reports`, `gh_wire list`, `tree`, `recompute`, `solver`, `revert` or a lookup by name** - A success no longer means that every object was read: look at `unread`, `unreadable` and `solve.unreadable`. `gh_canvas(action='outline')` failed whole; it now lists the object in `problems` as `unreadable: MSG`, counts it in the summary and names it in `unread`. `gh_inspect` `disconnected` and `reports` and `gh_wire(action='list')` answer for every other object and name it in `unread`. `gh_inspect(action='tree')` gives that one target an error and returns the other trees. `recompute`, `solver` and `revert` still report a finished solve, with `solve.unreadable` when some objects are in neither count. Lookups by nickname or id prefix find every other object. `gh_canvas` `find`, `list` and `validate` still fail on such an object. None of these fields appear when everything can be read ([#136](https://github.com/brookstalley/cordyceps/issues/136)).
- **`gh_canvas(action='outline')` lists every object somebody named on a canvas without groups** - One in the middle of a network whose nickname cannot be printed (`Width (m)`) or is shared was only counted. It is now under `named:` by its id and type, and `labels` gives its nickname ([#134](https://github.com/brookstalley/cordyceps/issues/134)).
- **`gh_canvas(action='outline')` counts an unreadable wire into a parameter object once** - It was counted twice in `unread`.
- **The server instructions no longer say `gh_wire(action='disconnect')` may leave out a port spec** - It needs both.

### `.prawduct/operator-verification.md`

## VRF-NNN — canvas-followups Chunks 01–13 — replies that say what was and was not done

**Status:** pending
**Added:** 2026-12-22 (canvas-followups)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected, on a scratch definition.
Step 6 needs a definition saved with a plugin this Rhino does not have. Step 7 needs a component that
throws when read, for example a small test plugin whose component throws from its `Name` or
`RuntimeMessages` override; skip it, and say so, if there is none to hand.

**Why this needs a human:** what each reply says is unit-tested host-free, but the Grasshopper side
that feeds it was checked by reading and by decompiling the package only. No step has run in Rhino.

**Verify:**

1. Group slider A with a second group that holds slider B and panel C, and put B in the outer group
   too. `group_move` the outer group with `dx=100`: A, B and C each move by 100, `movedCount` is 3,
   `nestedGroups` holds the inner group's id, and both outlines still fit their objects. One Ctrl+Z
   puts all three back. Then wire a panel to the Cordyceps component, group that panel with a slider D,
   and nest this group in the outer one (create the outer group first): `group_move` on the outer group
   moves D, leaves the wired panel and names neither the panel nor its group.
2. Delete A by hand. `group_move` names its id in `notMoved`. `group_remove` with that full GUID
   replies `removedCount: 1` with the id in `notOnCanvas`; `group_move` then has no `notMoved`. One
   Ctrl+Z restores the membership entry. `group_remove` with a made-up GUID fails and changes nothing.
3. On a slider, `gh_inspect(action='tree', param='9')` and `param='nope'` give an error naming what is
   available; `param='0'`, its nickname, and no `param` give its tree. On a component, `param` works as
   before, for both sides.
4. `gh_inspect(action='trace', direction='sideways')` is an error. `outputs` on an output holding a null
   has `nulls`. `reports` does not list a script wired to the Cordyceps component, and does list another.
5. On a canvas without groups, wire slider → addition nicknamed `Sum (m)` → panel. `outline` lists the
   addition under `named:` by id, and `labels` has `Sum (m)`. Wire a Quick Graph to the slider: it is
   not under `ends:`. Inside a cluster editor, the Cluster Output is under `ends:` with its count.
6. Open the definition with the missing plugin. `gh_wire(action='connect')` to and from the placeholder
   is refused, naming its type; so is `validate`. `disconnect` removes a wire it already has.
7. With the throwing component on the canvas: `outline` lists it as `unreadable`, with `?` for what is
   unknown, and shows everything else; `disconnected`, `reports` and `gh_wire(action='list')` succeed,
   and name it in `unread` when they had to read it; `tree` with it and a slider in `ids` returns both
   trees when only its `Name` or `RuntimeMessages` throws (with `message` saying that its messages could
   not be read, if they threw at error or warning level), and the slider's tree and one error when what
   throws is something `tree` reads, such as an output's data; `recompute` completes with `solve.unreadable: 1`; `info` on another
   object by nickname works. If its nickname is what throws, `delete` of another object by nickname is
   refused with the id to pass, and `delete` with that id works.
