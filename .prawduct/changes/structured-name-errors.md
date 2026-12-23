---
schema: 1
type: feature
scope: structured-name-errors
date: 2026-12-22
title: a refused object name carries a code and candidates, and the listings survive one bad object
closes: [brookstalley/cordyceps#101, brookstalley/cordyceps#99]
---
**Why:** an agent recovers from a failed call by reading the reply. The resolver knew what a refused
name could have meant and put it only in a sentence, which `batch` (#96) cannot build on. The three
listings that still walked the document could fail whole on one object, or leave a wire out silently.

### Chunk 01: a refused name carries a code and candidates
`ObjectResolver` decides the code and the candidates where it decides the sentence, and `LookupError`
carries them to the reply. The helpers in `ToolHelpers` return it instead of a string, so the compiler
found every caller. Sentences are unchanged. `gh_wire` adds `argument`.

### Chunk 02: entries of a list carry them too
Failed entries of `delete`, `move`, `preview`, `enable` and bulk `connect` have the fields. The lists that must
resolve whole answer `unresolved_ids` with `unresolved`, `gh_document sweep`'s `read` included; `tree` gains the same `unresolved`. Two
exact-JSON expectations gained the fields: that is the requirement, and every other assertion stands.

### Chunk 03: one written vocabulary, and three help texts that were short
A test fails when a code is missing from the API contract or the common errors guide, or is written by
a third file. The help for `delete` and `group_move`, the server instructions and the contract's Inputs
section say what they left out.

### Chunk 04: gh_wire list reads the snapshot
The snapshot gains a `Listing` detail that reads each part of an object on its own.

### Chunk 05: gh_wire list says when it left out a wire
A wire that cannot be placed between two objects on the canvas is counted in `unread`, with the object
it goes into and why.

### Chunk 06: group_list reads the snapshot
A group the document holds but does not show is named in `unread` instead of being listed.

### Chunk 07: group_list names stale members

### Chunk 08: list and find read the snapshot
`find` was not asked for; it prints the same entries as `list`, so leaving it would have kept a second
copy of them. `validate` still fails whole on an object that throws.

### Verification
Build with no warnings, and the tests of the classes touched. The host-side code (which refusal each
action passes on, and the reader that fills the snapshot) was compiled and checked by reading only; the
live check is in the build plan's "Held for the wave records commit". It compares the listing replies
before and after.

## Consumer note
Breaking (inferred by the build delegate under the owner's 2026-12-22 ruling; reasons in the build plan):

- `gh_canvas` `list`, `find` and `group_list` succeed where one object that throws used to fail them.
  Read `unread`: an entry it names can have null for `name`, `nickname`, `x`, `y`, `category`,
  `subcategory`, `role`, the counts, `runtimeMessageLevel`, or a group's `bounds`.
- `gh_wire list` no longer lists a wire whose source is not an output of its owner, or a wire to or from
  an object the document holds but does not show; `group_list` no longer lists a group it does not
  show. `unread` counts the wires, with the object each goes into, and names the groups.

New, on a failure: `code`, `candidates`, `candidatesOmitted`, `argument`, `unresolved`. The reader is
the agent that sent the name, and `batch` once it exists. New, on a success and only when it applies:
`unread` in `list`, `find` and `group_list`, and `notOnCanvas` in a group of `group_list`.
