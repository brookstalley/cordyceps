---
artifact: build-plan
version: 2
scope: revert-snapshots
branch: fix/revert-snapshots
base: develop
working-branches: []
last_validated: 2026-11-11
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/data-model.md, .prawduct/artifacts/api-contract.md]
partition: serial, not delegated — two small chunks in one tool file and one Core store; the main agent builds both
---

# Build Plan — a snapshot belongs to its document, and revert replaces the document properly

Branch: `fix/revert-snapshots` (off `develop` at c178d73). One PR.
Critic mode: one `cumulative` review at the end (a two-chunk plan; Chunk 02 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #120 and #113 and the owner's ruling of 2026-11-11 ("Yes
  file and fix", `.prawduct/owner-rulings.md`). Both are bugs with a repro, so each defines its own success.
- **Product:** `revert` puts a snapshot back only into the document it was taken of (by
  Grasshopper's document id; see Inference 1 for the one way two tabs share an id), and
  a reverted definition behaves like any other open one. It stays registered with Grasshopper's
  document server, it keeps the file it was opened from, and closing Rhino still asks to save it.
- **Facts this plan rests on** (read in the decompiled Grasshopper SDK shipped with the installed
  Rhino 8, 2026-11-11):
  1. `GH_Document.Read` restores `DocumentID` from the archive's header. A snapshot's extracted
     document therefore carries the snapshotted document's id, so "the same document" survives any
     number of reverts.
  2. `GH_Document.Read` does not set `FilePath`. Today's revert leaves the tab with no file, so
     Grasshopper's next Save asks for a path as if the definition were new.
  3. `GH_DocumentServer.AddDocument` refuses a document whose `FilePath` equals a registered
     document's. `RemoveDocument` calls the owner's `DocumentClosed`, disables the document, sets
     its context to `Close`, raises `DocumentRemoved` and disposes the document. When the removed
     document is the canvas's, the canvas loads `NextAvailableDocument()`.
  4. The `GH_Canvas.Document` setter unloads the old document (context `Unloaded`), promotes the
     new one in the server, sets its context to `Loaded`, and calls `NewSolution(false)` itself.
  5. `GH_Document.IsModified` has a public setter.
- **Decisions:**
  1. **Snapshots are keyed by (document id, name).** `snapshot`, `revert` and `snapshot_delete`
     act on the focused document's snapshots. A name held only by other documents is refused,
     and the error names them. The same name in two documents is two snapshots. The cap stays
     20 across the process, because it bounds memory, not names. Eviction is oldest first across
     documents. The reply's `evicted` keeps listing names evicted from this document, and a new
     `evictedFromOtherDocuments: [{name, document}]` appears only when the eviction reached
     another document.
  2. **`snapshots` lists every snapshot** and adds `document` (the name when it was taken) and
     `focused` (true for the focused document's), so an agent sees what it can revert without a
     second call. Listing now reads the focused document on the UI thread.
  3. **Revert replaces through the server.** Add the new document first, so the canvas switch
     promotes a registered document. Then switch the canvas, remove the old document, give the new
     one the old `FilePath`, and mark it modified. Removing before the switch would make the canvas
     jump to another tab. Setting the path before the old document is gone would make
     `AddDocument` refuse it.
  4. **The revert marks the document modified.** The snapshot may differ from the file on disk, and
     an unmodified flag would let Rhino close without asking to save the reverted state.
  5. **No snapshot or revert inside a cluster editor** (decided mid-build). The edited document is
     owned by its cluster (`GH_Document.Owner`), which reads edits back from that document. A
     reverted document is not owned, so the cluster would silently stop receiving changes, which
     today's revert already does. Moving ownership over is not something this plan can verify
     without a live host, so both actions refuse before changing anything and tell the agent to
     work in the parent definition.
- **Inferences** (mine, for the boundary review to show the owner):
  1. Two tabs with the same `DocumentID` are possible: a "Save As" copy keeps the id, and so does
     opening it beside the original. A snapshot of one can then be reverted into the other. Both
     are the same definition's lineage, so this is accepted and documented, not guarded against.
  2. Snapshots are not migrated. They are in memory only, so a plugin update starts with none.
- **Not in scope, flagged — and the common case, not an edge** (corrected after the cumulative
  review): a tab switch unloads the document holding the Cordyceps component, which stops its
  server (`CordycepsComponent.DocumentContextChanged`), so an agent can only work while the bridge's
  own document is focused, and nearly every revert reverts the bridge's document. The canvas switch
  unloads that bridge and the snapshot's copy starts a new server on the same port. Whether the
  revert's own reply survives is unverified live (VRF-023 step 7 and VRF-025 are pending); this plan
  does not change that path, which behaved the same before it. It is filed as its own backlog item
  to be settled by the live check, because fixing it blind means changing the bridge's lifecycle
  (handing the running server to the new component) with nothing able to verify it here.

## Status

- [ ] Chunk 01: snapshots per document
- [ ] Chunk 02: revert through the document server

### Chunk 01: snapshots per document

Closes #120.

- `src/Cordyceps/Core/SnapshotStore.cs`: key by (document id, name). Entries carry the document's
  id and display name. `Save` reports evictions with their document. `TryGet` and `Remove` take
  the document id. `List` returns each snapshot's document. A host-free lookup answers "found",
  "not found", or "held only by these other documents" for a (document, name) pair.
- `src/Cordyceps.Tests/`: tests for keying, cross-document eviction, the lookup's three answers,
  and an unchanged same-name refresh.
- `src/Cordyceps/Tools/Unified/GhDocumentTool.cs`: `snapshot`, `revert`, `snapshot_delete` and
  `snapshots` use the focused document. Errors name the document that holds the name.
- Docs: `ActionInfo` for the four actions, the `src/Cordyceps/Knowledge/` guides that teach snapshots,
  `CHANGELOG.md`, `.prawduct/artifacts/data-model.md` and `.prawduct/artifacts/api-contract.md`
  (snapshot identity), and the "global snapshots" gap in `.prawduct/artifacts/operational-spec.md`
  and `.prawduct/artifacts/nonfunctional-requirements.md`.

Done when: the suite is green, the new tests fail against the old store, and every surface that
teaches snapshots describes them as per document.

### Chunk 02: revert through the document server

Closes #113.

- `src/Cordyceps/Tools/Unified/GhDocumentTool.cs` `ActionRevert`: validate and extract first, then
  add, switch, remove, restore the path, mark modified, schedule. Keep `SolutionWatcher.EnsureWatched`
  as a harmless guard. Its comment now says the document is registered.
- `src/Cordyceps/Core/SolutionWatcher.cs`: update the `EnsureWatched` comment, which names revert
  as the path that bypasses the server.
- `.prawduct/operator-verification.md`: a new VRF entry. The server lists the reverted document and
  not the old one. The tab keeps its file, and Grasshopper's Save writes it without asking for a path. Closing asks to
  save. Solves are watched. Revert twice. Snapshot and revert refuse inside a cluster editor. Revert with the Cordyceps component inside
  the reverted document, and record whether the reply arrives.
- Docs: `ActionInfo` revert notes (file kept, marked modified), `CHANGELOG.md`, and
  `.prawduct/artifacts/data-model.md` if it describes the revert path.

Done when: the suite is green, the VRF entry is queued, and the cumulative review passes.
