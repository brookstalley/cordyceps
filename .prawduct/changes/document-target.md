---
schema: 1
type: feature
scope: document-target
date: 2026-12-22
title: an agent can pin its work to one Grasshopper document and is refused when another is focused
closes: [brookstalley/cordyceps#46]
---
**Why:** every tool acts on the focused canvas tab. When a person switched tabs, an agent's next call
could land on another definition, and nothing but `status.document` in the reply showed it (#46).
Since the issue was written, a tab switch stops the bridge in the tab being left, so with one bridge
the client loses its connection. The silent case left is two definitions that each hold a bridge on the
same port, which the default port makes likely.

`gh_document(action='target')` pins work to one open document by its id. While another document is
focused, a call that uses a Grasshopper document is refused, with an error naming both documents and
the ways out. It never redirects: Grasshopper disables a document that is not on the canvas. Without a
pin nothing changes.

### Chunk 01: one gate to the focused document
New host-free `Core/DocumentPin` holds the pin and the rule. `GrasshopperContext` is now the only way a
tool reaches the focused document or the canvas, and it asks the rule first. `zoom`, `view`,
`capture_canvas`, `capture_region` and `revert` read the canvas directly before. The two canvas
captures ask again before returning the image, because they let window messages run. `capture_viewport`
asks too. `DocumentGateGuardTests` reads the plugin's source and fails on a direct use of the canvas or
the document server. The build plan lists every path and how it is covered.

### Chunk 02: set, read and report the pin
The `target` action, the `id` parameter, and `grasshopper.target` in `gh_inspect(action='connection')`.

Inferred by the coordinator under the owner's 2026-12-22 ruling, and **a fork the owner will be shown**:
whether the bridge should follow tabs or stay with one definition is not decided here. A pin that only
refuses forecloses neither. The question is put to the owner in the PR's description.

Inferred while building, under the same ruling:
- Reads are refused as well as edits.
- The pin is the document's id and its file (coordinator, 2026-12-22, replacing "id alone"). A copy opened
  in place of the pinned document has the same id and would have matched silently. A never-saved document
  with that id is refused too when the pin has a file. The price is that a
  human's Save As is refused until the agent pins the id again. The test
  `PinnedDocument_IsMatchedByIdAlone_SoARenameOrARevertKeepsIt` held the old contract and is replaced by
  tests of this one: a revert keeps the pin, the same id in another file is refused with the call that
  pins it again. The agent's own `save` leaves the document's path alone, so it needs no pin change.
- **Known hole:** a pin set on a never-saved document has no file to compare, so another document with
  its id (made from the same template) would match once the pinned one is closed.
- Closing the pinned document keeps the pin, so the next call does not land on the tab Grasshopper
  moved to. The error says to reopen the file, or to move or clear the pin.
- Two open documents that share the pinned id refuse every call. Copies made with "Save As", and new
  documents made from a template file, share an id.
- There is no "pin the focused document" form: the focus could change just before the call.
- `id` on any other `gh_document` action is an error. It was an unknown argument before, so this keeps
  it refused rather than silently ignored.
- The Rhino tools are exempt, because they act on the Rhino document. `capture_viewport` is not: it is
  documented as the picture of the definition's geometry.

**Verification:** the rule, the action's replies and the probe field are unit-tested. What a tab switch,
a close and a revert do in a running Rhino was read from decompiled Grasshopper, not run. The live
check is held in the build plan for the wave's records commit.

## Consumer note
Additive, not breaking. `gh_document` gains the action `target` and the parameter `id`, which only
`target` takes. Its reply is `{success, pinned, focused, callsAllowed, documents, note}`: agents read
`documents` for the ids and `callsAllowed` for whether their calls would run.
`gh_inspect(action='connection')` gains `grasshopper.target` (`{name, id, file_path, focused_matches, hint}`; `focused_matches` is null while the UI thread is blocked) only while a pin
is set. While a pin is set, any call that uses a Grasshopper document can answer `success: false` with
"This call was not run. Cordyceps is pinned to …". The pin is shared by every client in that Rhino, so a
client that never set one can meet this. The refusal, the probe's hint, the help and the guides tell it to ask
the human before moving or clearing a pin it did not set.
