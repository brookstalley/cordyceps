---
schema: 1
type: fix
scope: live-findings
date: 2026-12-23
title: what the first live run found — calls that waited out a solve, a picture that was not one, and a harness that expected the wrong things
closes: [brookstalley/cordyceps#214, brookstalley/cordyceps#215]
---
**Why:** on 2026-12-23 the smoke harness ran against a real Rhino for the first time (macOS, Rhino 8.38).
Eleven automatic checks failed. Two were the product; nine were the harness expecting replies the product
had stopped giving, or misreading what Grasshopper does, and its fake server agreed with every one of them,
so the self-test had been passing on expectations the product did not meet.

### Chunk 01: a tool call never waits for the UI thread to repaint the component
On macOS `RhinoApp.InvokeOnUiThread` waits for the main thread (the native side posts with
`waitUntilDone:YES`; read with `otool` from the installed runtime), and the component's repaint was queued
through it before every tool ran. During a solve every call was held until the solve ended, so the liveness
probe answered late and reported nothing solving. The repaint, the heartbeat and `sweep`'s restore post now
go through `Core/CoalescingPoster.cs`: a request returns at once and repeats coalesce into at most one more
post. `.prawduct/artifacts/api-notes-rhinocommon.md` says what was read on which platform; the Windows
native side was not read.

### Chunk 02: place_image refuses a file that is not a picture
`Core/PlaceImageValidation.cs` checks the file's leading bytes before the layer is made, the picture added
or the old one deleted. `.tga` and `.pcx` have no signature worth trusting and are let through by
extension, so the action accepts what it did before for real images.

### Chunk 03: the smoke harness expects what the product and Grasshopper do
The checks and the fake server follow the product in each place the triage named, and the wording of the
queue steps they were copied from is corrected.

### Chunk 04: live proof and records
Both fixes were proven in the live Rhino on the rebuilt plugin: a tool call two seconds into a ten-second
solve answers at once and says a solve is running; a text file named `bad.png` is refused and the picture
it would have replaced stays.

## Consumer note
On macOS, a tool call made during a solve now answers at once where it used to wait for the solve to end, so
a second `recompute` that used to queue and succeed is refused as busy: poll
`gh_inspect(action='connection')` until `grasshopper.solving` is false. `place_image` refuses a file that is
not an image, which it used to accept on macOS; real PNG, JPEG, GIF, BMP, TIFF, WebP, `.tga` and `.pcx`
files are placed as before.
