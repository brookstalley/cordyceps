---
schema: 1
type: fix
scope: canvas-followups
date: 2026-12-22
title: canvas replies say what was and was not done, and one odd object does not hide the rest
closes: [brookstalley/cordyceps#132, brookstalley/cordyceps#134, brookstalley/cordyceps#135, brookstalley/cordyceps#136]
---
**Why:** building the other tracks of this wave turned up replies that claimed more than was done, and
calls that one bad object could fail. This branch fixes those. #137 (the `trace` depth limit is
silent) was already fixed by `depthLimit`, so nothing was built for it.

### Chunk 01: the server instructions except disconnect
The sentence on free-floating params told callers to omit the port spec, which `gh_wire` `disconnect`
does not allow.

### Chunk 02: trace refuses an unknown direction
Only `upstream` and `downstream` are accepted. The test row in
`Direction_IsCaseInsensitive_AndEchoedLowerCase` that pinned `sideways` as upstream is gone: the
requirement is reversed, and `AnUnknownDirection_IsRefused_NotReadAsUpstream` pins the refusal.

### Chunk 03: outputs says how many items are null
`nulls` appears when there are any. The exact-JSON test of an entry holding a null gained the field.

### Chunk 04: reports leaves out Cordyceps's own scripts

### Chunk 05: tree checks the port spec on a free-floating param
Both branches of `tree` resolve a spec through `ToolHelpers.ResolveParamOnObject`; its own copy is gone.

### Chunk 06: outline names every object someone named
An object whose nickname cannot be printed or is shared is listed by its handle, so `labels` has it.

### Chunk 07: group_remove drops a stale member
The host-free `Core/GroupRemove` decides what each entry names. Only a member's full GUID selects one
whose object is gone.

### Chunk 08: connect refuses a missing plugin's placeholder
Grasshopper's marker interface is internal, so it is recognised by name (`Core/Canvas/WireRules`).

### Chunk 09: an object with no output has none in the snapshot
Decided by the output grip, as the input side already was. A cluster output hook keeps its output,
because it stands for what the cluster gives out.

### Chunk 10: group_move moves what nested groups hold
A nested group has no position of its own, so its contents move, each object once. A nested group
hidden because it holds one of Cordyceps's own objects is not named, but the person's objects in it move.

### Chunk 11: one guarded infrastructure scan, and solve counts that survive a bad object
`ToolHelpers.GetCordycepsInfrastructureIds` is the guarded scan and the only one. The solve counts come
from the snapshot `status` reads.

### Chunk 12: outline reports an unreadable object

### Chunk 13: the live reads and name lookups survive a bad object
`tree`, `disconnected`, `reports` and `gh_wire list` guard each object. `gh_canvas` `find`, `list` and
`validate` still read each object unguarded; they are outside this branch.

### Verification
The rules and the host-free reply shapes are unit-tested. The Grasshopper side, with the replies built
in the tool classes (`disconnected`, `reports`, `gh_wire list`, `tree`'s per-target error), was checked by reading and
against the decompiled package only; the live check is in the build plan's "Held for the wave records
commit". The help for `group_remove` and `group_move` is in a file another branch owns; its new text is
in the plan's "Held for integration".

## Consumer note
Breaking (the number is the Inference in the build plan that decided it):

- (1, 2) `group_move` moves the objects inside nested groups. `movedCount` counts objects only, and
  `nestedGroups` lists the groups inside. Cordyceps's own objects are not moved or counted.
- (6) `gh_wire` `connect` and `validate` refuse the placeholder of a missing plugin's object.
- (4) `gh_inspect` `trace` refuses a `direction` other than `upstream` or `downstream`.
- `gh_inspect` `tree` refuses a `param` that is not a slider's, panel's or placed parameter's own.
- `gh_inspect` `reports` leaves out scripts wired to the Cordyceps component.
- (9) While an object's nickname cannot be read, a call that removes something takes ids, not nicknames.
  Reads and edits still take the nickname.
- (10) An object that cannot say whether its nickname is its type's default is treated as if it is:
  `outline` prints its id, and a call that removes something refuses that nickname.
- (7) `gh_canvas` `outline` no longer lists an object without an output grip (a Quick Graph) under
  `ends:`; it is only counted.
- (8) `outline`, `disconnected`, `reports`, `gh_wire list`, `recompute`, `solver`, `revert` and lookups
  by name or prefix succeed where one object that throws used to fail them, and name or count that
  object. A caller that read success as "everything was read" must look at `unread`, `unreadable`
  or `solve.unreadable`. `tree` still fails for that target, and now returns the other trees.

Additions that change nothing a caller could read before: (3) `group_remove` accepts the full GUID of
a stale member, which it used to refuse; (5) `outputs` gains `nulls`, with `count` unchanged.

New, and present only when they apply: `nulls` in `outputs`, `notOnCanvas` in `group_remove`,
`nestedGroups` in `group_move`, `solve.unreadable`, `unread` in `disconnected`, `reports` and
`gh_wire list`, and a ninth summary count, `N unreadable`, in `outline`. A name in `gh_wire list` is
null when its object would not give it.

The choices behind these were inferred by the coordinator under the owner's 2026-12-22 ruling and are
listed as Inferences in the build plan.
