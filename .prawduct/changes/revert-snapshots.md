---
schema: 1
type: fix
scope: revert-snapshots
date: 2026-11-11
title: a snapshot belongs to its document, and revert replaces the document through Grasshopper's server
closes: [brookstalley/cordyceps#120, brookstalley/cordyceps#113]
---
**Why:** `gh_document` snapshots were one process-wide store keyed by name, so `revert` could put
definition A's snapshot into definition B's tab (#120). And `revert` assigned the canvas's document
directly, so Grasshopper's document server never saw the reverted document, and the tab lost its
file and its modified flag (#113).

### Chunk 01: snapshots per document
`Core/SnapshotStore.cs` keys snapshots by (Grasshopper `DocumentID`, name). `GH_Document.Read`
restores the id, so a document keeps its snapshots across reverts. `revert` and `snapshot_delete`
use only the focused document's snapshots. A name held by other documents is refused, and the error
names them. The 20-snapshot cap still spans all documents. Store tests were carried over to the
keyed signature with every assertion kept, and new tests cover keying, cross-document eviction,
lookups and same-named documents.

### Chunk 02: revert through the document server
Revert decodes the snapshot first. Then it adds the new document to the server, switches the canvas,
removes the old document, restores `FilePath` and marks the document modified. Each step is guarded
and logged. `snapshot` and `revert` refuse inside a cluster editor. VRF-025 queues the live checks.

### Review
The cumulative review found 0 blocking findings and 8 warnings. R-2 to R-7 were fixed and verified.
R-1 (the swap is host-coupled and untestable here) and R-8 (a "Save As" copy shares a DocumentID)
were accepted. The review also found that an agent nearly always reverts the bridge's own document,
whose reply may be lost; that is filed as #121 and was not changed here.

## Consumer note
`gh_document` snapshots now belong to the document they were taken of. `revert` and
`snapshot_delete` refuse a snapshot taken of another document and name that document. A reverted
definition keeps its file, is marked modified, and stays registered with Grasshopper. Breaking: the
`info` field `snapshotCount` and the `snapshot` field `evicted` now cover only the focused document, and
`snapshot`/`revert` are refused inside a cluster editor.
