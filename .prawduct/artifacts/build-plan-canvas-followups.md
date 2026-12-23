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
  lives, so that help text was applied after that track merged. The document-pin track changes how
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
  Documentation audit: conforms.
- **Level:** High for the rules. The Grasshopper side is verified by reading only until the live
  check runs.

## Status

- [x] Chunk 01: the server instructions except disconnect
- [x] Chunk 02: trace refuses an unknown direction
- [x] Chunk 03: outputs says how many items are null
- [x] Chunk 04: reports leaves out Cordyceps's own scripts
- [x] Chunk 05: tree checks the port spec on a free-floating param
- [x] Chunk 06: outline names every object someone named
- [x] Chunk 07: group_remove drops a stale member
- [x] Chunk 08: connect refuses a missing plugin's placeholder
- [x] Chunk 09: an object with no output has none in the snapshot
- [x] Chunk 10: group_move moves what nested groups hold
- [x] Chunk 11: one guarded infrastructure scan, and solve counts that survive a bad object
- [x] Chunk 12: outline reports an unreadable object
- [x] Chunk 13: the live reads and name lookups survive a bad object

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

Applied. The help for `group_move` and `group_remove` is in `src/Cordyceps/Tools/Unified/GhCanvasTool.cs`,
which the expressions track owned while this branch was built. It was corrected here after that track
merged.

## Held for the wave records commit

Applied on 2026-12-22 in the records commit `records-sweep-2`: the bullets are in `CHANGELOG.md`
under `[Unreleased]`, and the live check is VRF-038 in `.prawduct/operator-verification.md`.
Corrected against the merged code: the bullet on an object that throws is merged with the
structured-name-errors and canvas-smalls ones, since `find`, `list` and `validate` no longer fail on
it; the `tree` `param` rule and the removal-by-nickname rule are folded into the existing `tree` and
naming bullets, which no release preceded; the `outline` bullets (ends, `named:`, an `unread`
counted twice) and the server-instructions one are left out, because no release had `outline` or
that sentence. Do not apply it again.
