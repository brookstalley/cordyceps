---
artifact: build-plan
version: 2
scope: document-target
branch: feature/document-target
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/data-model.md]
partition: serial, delegated — one Opus-class delegate in an isolated worktree builds the chunks in order, because both edit `src/Cordyceps/Tools/Unified/GhDocumentTool.cs` and the new pin rule; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — pin an agent's work to one Grasshopper document

Branch: `feature/document-target` (off `develop` at 50c13e9). One PR.
Critic mode: one `cumulative` review at the end (a two-chunk plan; Chunk 02 is `cumulative-final`).

## Goals

- **Response taken:** proceed with inferences written down, citing #46 and the owner's ruling of
  2026-12-22 (`.prawduct/owner-rulings.md`: use best judgment). The issue leaves its contract open.
- **Product:** an agent that has said which definition it is working on never edits or reads
  another one by accident. When a person focuses a different tab, the agent's next call is refused
  and the error says what happened and what to do.
- **The fork the owner will be shown** (inferred by the coordinator under the owner's 2026-12-22
  ruling). Should the bridge follow the focused tab, or stay with one definition? The owner has not
  chosen. This plan builds the smallest change that forecloses neither: an opt-in pin that only
  *refuses*. Without a pin, every tool behaves as it did. Tab-following stays the default, and
  anchoring to the bridge's own document (option (b) in the issue) can still be added on top.
  **Where the owner is shown it:** in the PR's description, under "Open for the owner", with what
  each answer would change; the coordinator also puts it in the report on the wave. Merging does not
  settle it. If the owner chooses to follow the tab, nothing changes. If the owner chooses to stay
  with one definition, a bridge would pin its own document by default, using the rule built here.
- **Out of scope:** redirecting a call to a document that is not focused (fact 2 below says why it
  could not work); the server's stop and handover on a tab switch (#121, held for its live check),
  so the lifecycle code in `src/Cordyceps/CordycepsComponent.cs` and `src/Cordyceps/McpServer.cs`
  is untouched (the component's heartbeat also caches the focused document's file, for Decision 2); a per-call document argument (option (c)).
- **Level:** Medium. The rule is host-free and tested. What a tab switch does in a running Rhino is
  read from decompiled code and is held as a live check.

### Facts this plan rests on

Read on 2026-12-22 in this repo and in decompiled Grasshopper: the referenced NuGet package
(8.0.23304) and the installed Rhino 8. Both agree on every point below. Nothing was run live.

1. **The issue's account has changed, as the triage said.** The canvas's `Document` setter sets the
   old document's context to `Unloaded`, which calls `DocumentContextChanged` on every object in it.
   `CordycepsComponent.DocumentContextChanged` answers `Unloaded` with `ReleaseServer`. So with one
   bridge, a tab switch stops the server and the agent loses its connection: not silent.
2. **The same setter disables the document being left** (`Enabled = false`), so editing an unfocused
   document would not solve. This is why a pin refuses and never redirects.
3. **The silent case is real.** The setter unloads the old document before it loads and solves the
   new one. If the new one holds a bridge on the same port (26929 is the default), the port is free by
   the time that bridge solves, and it starts a server there. The transport is stateless
   HTTP, so the agent's next call succeeds against the other definition. `status.document` changes
   in the reply, and nothing else says so. The same happens when the focused document is closed and
   Grasshopper moves to another tab.
4. **`DocumentID` is saved in the file and restored on read.** It survives a `revert` and closing
   and reopening a saved definition. It is not unique among open documents: a "Save As" copy keeps it, and so does every new document
   made from a Grasshopper template file. Hence Decision 5.
5. **A cluster editor is its own document** with its own id, registered in the document server.

### Decisions

Each is inferred by the coordinator or, where marked *builder*, by the delegate, under the owner's
2026-12-22 ruling.

1. **One action, `gh_document(action='target')`.** Without `id` it reads: the pin, the focused
   document, and every open document with its id. With `id` set to an open document's full id it
   sets or moves the pin. With `id='none'` it clears it. *Builder:* there is no "pin whatever is
   focused" form, because the focus can change between the agent's last read and that call, which is
   the accident the pin exists to stop.
2. **The pin is process-wide, and it is the document's id and file.** (Inferred by the coordinator on
   2026-12-22 under the owner's ruling of that date. It replaces "keyed by document id": with the id
   alone, a copy opened after the pinned document was closed matched silently, which is the failure #46
   is about.) The focused document matches when its id is the pinned one and, where the pin has a file
   path, its path is that one too. (Coordinator, 2026-12-22, after the cumulative review: a focused
   document with no path is refused when the pin has one. "Compare only where both have a path" would
   have silently accepted a new document made from the same template as the pinned, closed one.) Otherwise the call is refused with both files named, and `target`
   with the same id pins the new file. The rule errs towards a refusal the agent can clear in one call.
   - *Revert* keeps the pin: it gives the new document the old one's path.
   - *A Save As by the human* is refused until the agent pins again. The error says so.
   - *The agent's own `save`* keeps the pin with no change to it. `GH_Archive.WriteToFile` writes the
     file and remembers the path on the archive only (read in the decompiled GH_IO), so the open document
     keeps its path. Moving the pin to the saved path would refuse every later call.
   - **Known hole:** a pin set on a never-saved document has no path to compare, so another document
     with that id (one made from the same template) would match once the pinned one is closed. The help
     says so.

   It survives a bridge restart, a `revert` and a disconnect, and applies to every client and every
   bridge in this Rhino. It ends when it is cleared or Rhino closes.
3. **A document may be pinned while another is focused.** The reply says calls are refused until it
   is focused. *Builder:* refusing here would stop an agent from saying which definition it means
   at the moment it finds the wrong one focused.
4. **Closing the pinned document does not clear the pin.** Clearing it would send the next call to
   whatever Grasshopper focused instead. The refusal says the document is not open, and offers
   reopening the file (same id), moving the pin, or clearing it.
   `target` itself is never refused, so the agent is never stranded.
5. ***Builder:* two open documents with the pinned id refuse every call.** `target` takes an id,
   which cannot say which one is meant (fact 4), and guessing is the failure this plan removes. The error says to close one
   or to move or clear the pin. Setting a pin to such an id is refused too.
6. **Reads are refused as well as edits.** An agent that reads the wrong definition plans edits from it.
7. ***Builder:* `id` on any other `gh_document` action is refused.** Before this plan `id` was an
   unknown argument and so an error. Once the tool has the parameter, `revert` with an `id` would
   otherwise ignore it and act on the focused document while looking as if it had been told which.
8. **The decision does not take the action as an input.** *Builder, differs from the brief:* the
   answer is the same for every action that asks. What varies is which paths ask, and that is the
   table below, held by a test over the source.

### Every path from a tool to a document or the canvas

Found by grepping `src/Cordyceps` for `Instances.ActiveCanvas`, `DocumentServer`, `DocumentEditor`,
`ActiveCanvas.Document`, `GetActiveDocument`, `OnPingDocument` and `RunScript`, then listing which of
those each action method uses.

**The choke point.** `GrasshopperContext` becomes the only way for a tool to get the focused document
or the canvas, and it asks the pin first. A test reads the source and fails on any other use.

| Path | Who uses it | Covered by |
|---|---|---|
| `ToolHelpers.TryGetActiveDocument`, directly or through the `TryGetUnprotected…` lookups | every `gh_wire` and `gh_script` action; every `gh_canvas` action except `search`, `zoom` and `view`; `gh_inspect` `status`, `outputs`, `trace`, `disconnected`, `geometry`, `tree`, `reports`; `gh_document` `info`, `save`, `clear`, `solver`, `recompute`, `snapshot`, `revert`, `snapshot_delete` | the gate, inside the helper |
| `Instances.ActiveCanvas` read directly | `gh_canvas` `zoom` and `view`; `gh_document` `capture_canvas`, `capture_region` and `revert` | changed to ask the gate for the canvas |
| The canvas after a capture has pumped window messages (`Application.DoEvents`) | `capture_canvas`, `capture_region` | the pin is asked again before the image is returned, because a tab click can land in between |
| Rhino's viewport, which shows the focused definition's preview | `gh_document(action='capture_viewport')` | asks the gate: the action is documented as the picture of the definition's geometry |
| `Instances.DocumentServer` in `revert` | `revert` | reached only after the gate |
| The focused document, only to mark it in a list | `gh_document` `snapshots` and `target` | exempt: they report across documents and act on none |
| `Instances.ActiveCanvas?.Invalidate()` | repaint after an edit | reached only after the gate |
| `SolveCoordinator.FindDocument` | counting errors after a wait, by the id of the document already solved | follows the gate; reads by id |
| `SolutionWatcher`, the component's heartbeat, `RefreshComponent` | Cordyceps' own bookkeeping | exempt: no tool's work. `RefreshComponent` re-solves the bridge component itself on every call, refused ones included, as before |
| No document at all | `gh_inspect` `connection`, `log`, `categories`, `docs`; `gh_canvas(action='search')`; `gh_document` `capture_views`, `undo`, `redo`; `help`; `resources/*`, `prompts/*` | nothing to cover; `connection` reports the pin |

**The Rhino tools are exempt** (`rhino_scene`, `rhino_render`). They act on the Rhino document, which a
Grasshopper tab switch does not change, so refusing them would block work that is on target. Two edges
are documented rather than guarded: a Rhino picture shows the preview of whichever definition is
focused, and `rhino_scene(action='script')` can run any Rhino command, Grasshopper's included.
`gh_canvas(action='bake')` writes to Rhino but reads a Grasshopper object, so it is covered.

## Status

- [ ] Chunk 01: one gate to the focused document
- [ ] Chunk 02: set, read and report the pin

### Chunk 01: one gate to the focused document

Part of #46.

**Foreign API:** Grasshopper `GH_Canvas`, `GH_DocumentServer`, `GH_Document`

- new `src/Cordyceps/Core/DocumentPin.cs`: the pin, and the rule (pinned document, focused document, open
  documents → allow, or a refusal message). Host-free.
- new `src/Cordyceps.Tests/DocumentPinTests.cs`: no pin allows everything; match; mismatch; nothing
  focused; pinned document closed; two open documents with the pinned id; the message's remedies.
- `src/Cordyceps/Core/GrasshopperContext.cs`: hands out the focused document and the canvas, after
  asking the pin. `src/Cordyceps/Core/ToolHelpers.cs` `TryGetActiveDocument` forwards to it.
- `src/Cordyceps/Tools/Unified/GhCanvasTool.cs` (`zoom`, `view`),
  `src/Cordyceps/Tools/Unified/GhDocumentTool.Capture.cs` and
  `src/Cordyceps/Tools/Unified/GhDocumentTool.cs` (`revert`, `snapshots`): use the gate.
- new `src/Cordyceps.Tests/DocumentGateGuardTests.cs`: reads the source and fails when a file reaches
  the canvas or the document server outside the gate and a list of named exceptions.

Done when: 0. verify-api: the facts above are read in both Grasshopper assemblies (done). 1. The rule's
tests pass. 2. The guard passes, and fails when a direct read is put back. 3. With no pin set, no path
asks for the list of open documents or changes its answer.

### Chunk 02: set, read and report the pin

**Type:** cumulative-final
**Exposed API:** `gh_document` (new action and parameter), `gh_inspect` (new field in `connection`)

Closes #46.

- `src/Cordyceps/Core/DocumentPin.cs`: reads the `id` argument against the open documents, and builds
  the replies. `src/Cordyceps/Tools/Unified/GhDocumentTool.cs`: the `target` action, the `id` parameter
  and its refusal on other actions.
- `src/Cordyceps/Core/StatusEnvelope.cs` and `src/Cordyceps/Tools/Unified/GhInspectTool.cs`:
  `connection` adds `grasshopper.target` while a pin is set: the pinned document, `focused_matches`
  and a hint. It still reads cached state only.
- Tests: set, move, clear, read, unparseable and unknown ids, an id two documents share, a failed set
  leaving the pin as it was, and the probe field.
- Docs: the `gh_document` and `connection` help, `GetServerInstructions()` in
  `src/Cordyceps/McpServer.cs`, `src/Cordyceps/Knowledge/GettingStartedGuide.md`,
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md`, `README.md`, `docs/architecture.md`,
  `.prawduct/artifacts/api-contract.md`, `.prawduct/artifacts/architecture.md`,
  `.prawduct/artifacts/data-model.md`, `.prawduct/artifacts/observability-strategy.md`,
  `.prawduct/changes/document-target.md`.

Done when: the tests pass, every surface that says tools follow the focused tab also names the pin,
and the live check is written under "Held for the wave records commit".

## Held for the wave records commit

Coordinator's decision of 2026-12-22: this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`. Several PRs of one wave appending to those two files at once
collide at merge, so the coordinator applies every track's entries in one records commit after the
wave merges.

### `CHANGELOG.md`, under `[Unreleased]`

**Added**

- **`gh_document(action='target')`: pin an agent's work to one definition** - Tools work on whichever canvas tab is focused, so after a tab switch an agent's next call could edit another definition, with only `status.document` to show it. `target` lists the open documents with their ids; `id='<document id>'` pins one, `id='none'` clears it. While another document is focused, every call that reads or changes a Grasshopper document is refused, and the error names both documents and says what to do. The pin never sends a call to an unfocused tab, which Grasshopper would not solve. It is shared by every client in that Rhino, so a client that did not set it is told to ask before moving or clearing it. It survives `revert` and a reconnect, and stays set when the document is closed. A copy of the pinned definition is refused too, although it has the same id: the pin compares the file as well, so after a human's Save As the agent pins the document again. A document pinned before it was ever saved has no file to compare. The `rhino_*` tools are not affected. `gh_inspect(action='connection')` shows the pin as `grasshopper.target`. Nothing changes until a pin is set ([#46](https://github.com/brookstalley/cordyceps/issues/46)).

### `.prawduct/operator-verification.md`

## VRF-NNN — document-target Chunks 01–02 — a pinned agent is refused on another definition

**Status:** pending
**Added:** 2026-12-22 (document-target)
**Where to verify:** Rhino 8 + Grasshopper with an MCP client connected. Use two definitions saved to
disk, A.gh and B.gh, each with a slider, a component with a visible preview, and **its own Cordyceps
component on the default port**. The client reconnects on its next call after a tab switch.

**Why this needs a human:** the rule, the replies and the source guard are tested without Rhino. That a
tab switch hands the port to the other definition's bridge, that `DocumentID` survives a revert and a
reopen, and that a "Save As" copy shares it, and that `save` leaves the open document's path alone, were read from decompiled Grasshopper and not run.

**Verify:**

1. **The hazard, unpinned:** focus A, call `gh_document(action='info')`; focus B, call it again. The
   second succeeds and names B. If it fails to connect instead, record that: the silent case this pin
   is for did not occur.
2. **Pin:** focus A. `gh_document(action='target')` lists A and B with different ids, A `focused: true`,
   `pinned: null`. Then `target` with A's id: `callsAllowed: true`. `gh_canvas(action='outline')` works.
3. **Refused:** focus B. Each of these is refused with an error naming A and B, and B is unchanged:
   `gh_canvas` `outline`, `add`, `zoom`, `view`; `gh_wire` `list`; `gh_script` `get`; `gh_inspect`
   `status`; `gh_document` `info`, `save`, `clear`, `recompute`, `snapshot`, `capture_canvas`,
   `capture_region`, `capture_viewport`. No file is written by `save` or the captures.
4. **Still answered with B focused:** `gh_inspect(action='connection')` has `grasshopper.target` with
   `focused_matches: false` and a hint (allow a second after the switch); `gh_document(action='snapshots')`,
   `gh_canvas(action='search')` and `rhino_scene(action='layers')` succeed.
5. **Back to A:** focus A. The same calls work again without touching the pin, and
   `focused_matches: true`.
6. **Revert keeps the pin:** in A, `snapshot`, move the slider, `revert`. The next call is not refused.
   (The revert's own reply may be lost: #121.)
7. **Close and reopen:** close A. A call is refused with "which is not open". Open A.gh again: calls
   work with the pin untouched.
8. **A copy:** duplicate A.gh in the file manager and open the copy beside A. Calls are refused with
   "2 open documents have that id", whichever of the two is focused, and `target` with that id is
   refused, listing both files. Close the copy: calls work.
   Then close both and open only the copy: calls are refused, naming both files and the call that pins it
   again; `connection` shows `focused_matches: false`. Make that call: calls work on the copy.
   **The agent's own save:** close the copy, open and pin A, then `gh_document(action='save')` to a new
   path, then any call: it is not refused, and `info` still shows A's own `filePath`.
   **Save As:** still pinned to A, and Save As to A2.gh in Grasshopper: the next call is refused the same way, and
   `target` with the same id clears it.
   **Template:** if a Grasshopper template file is set, save and pin a document made from it, close it and
   make a new one: a call is refused with "was never saved".
9. **Cluster editor:** with A pinned, open a cluster in A for editing. If a bridge still answers, calls are
   refused and name the cluster's document. Record whether the connection drops instead.
10. **Move and clear:** `target` with B's id while A is focused answers `callsAllowed: false` with a
    `note`; focus B and calls work. `target` with `id='none'`: `pinned: null`, and calls follow the tab
    again. `gh_inspect(action='log')` shows a `Document pin:` line for each change.
