---
artifact: build-plan
version: 2
scope: live-findings
branch: fix/live-findings
base: develop
working-branches: []
last_validated: 2026-12-23
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/observability-strategy.md]
partition: parallel — chunks 01, 02 and 03 own disjoint files (the server's refresh path; the picture check; the smoke harness and the queue's wording) and none reads another's output, so three delegates in isolated worktrees build them at once and the coordinator integrates; chunk 04 is the coordinator's, after the merge, because it needs the one Rhino on this machine
---

# Build Plan — what the first live run found: calls that wait out a solve, a picture that is not one, and a harness that expected the wrong things

Branch: `fix/live-findings` (off `develop` at 0b2aa22). One PR. Critic mode: one `cumulative` review at
the end (Chunk 04 is `cumulative-final`).

## Goals

- **Response taken:** proceed. Both defects have a live repro and define their own success; the harness
  failures were each traced to a line (`.git/prawduct/smoke/smoke-run1.json`, and the triage in the
  2026-12-23 handoff notes). The owner approved the live run on 2026-12-23 (`.prawduct/owner-rulings.md`);
  fixing what it found is the coordinator's reading of "there is no pre-existing exception", not a ruling.
- **Product:** an agent must be able to tell a busy Rhino from a dead one. On macOS today it cannot:
  during a solve every `tools/call` is held until the solve ends, so `gh_inspect(action='connection')`
  answers late and says nothing is solving, and the refusal of a second `recompute` is never reached
  (#214). And `place_image` must not swap a good picture for a file that is not a picture (#215).
- **What must hold:** nothing on the path of a tool call may wait for the UI thread before the tool
  itself decides to. The component's on-canvas refresh is cosmetic: losing one is fine, delaying a reply
  for one is not. `/health` and `tools/list` already answer during a solve and must keep doing so.
- **Constraints:** no new tool, action or argument. Commits carry no attribution
  (`project-preferences.md`). `CHANGELOG.md` and `.prawduct/operator-verification.md` statuses are the
  coordinator's; chunk 03 may correct the wording of queue steps the triage showed to be wrong.
- **Inferences** (the coordinator's):
  1. *The stall is `RecordCommand` → `CordycepsComponent.RefreshComponent()` → `RhinoApp.InvokeOnUiThread`
     waiting on macOS.* Read from code and timing, not proven: chunk 01 proves or replaces it first, by
     decompiling the macOS RhinoCommon in `/Applications/Rhino 8.app` as well as the pinned SDK.
  2. *A refresh may be dropped or coalesced.* It repaints a counter on the component.
  3. *A picture is recognised by its leading bytes* (PNG, JPEG, BMP, TIFF, GIF, and whatever else Rhino's
     `AddPictureFrame` is documented to take); a file that matches none is refused before anything changes.
     The check does not decode the image, so a truncated but well-headed file can still pass.
  4. *The harness follows the product* in all ten places the triage named; no product reply changes to
     suit a check.
- **Decided mid-build:**
  - 2026-12-23, chunk 02 (the coordinator's): `.tga` and `.pcx` files skip the leading-bytes check.
    Rhino's picture frames take both and neither has a signature worth trusting, so refusing them
    would narrow the action, which nobody asked for. Rhino's own answer is their only guard. WebP is
    recognised as well, the delegate's addition.
  - 2026-12-23, after the boundary review (the coordinator's): the line above is reversed in part. A text
    file named `.tga` or `.pcx` still replaced a good picture, so both are checked by header (PCX by its
    first three bytes under any extension, TGA by its header fields under `.tga`), and HDR, EXR, PSD,
    BigTIFF, JPEG 2000, HEIC and DDS are recognised by content, because the rendering guide says Rhino
    takes HDR and EXR and refusing a real image is the narrowing the first decision meant to avoid.
  - 2026-12-23 (the coordinator's): a refused sweep restore must still answer `not_restored` and leave the
    gate; the first version of chunk 01 lost that by posting through the poster, which never throws.

## Status

- [ ] Chunk 01: a tool call never waits for the UI thread to repaint the component
- [ ] Chunk 02: place_image refuses a file that is not a picture
- [ ] Chunk 03: the smoke harness expects what the product and Grasshopper do
- [ ] Chunk 04: live proof and records

### Chunk 01: a tool call never waits for the UI thread to repaint the component

Closes #214. Delegate (Opus-class, high effort: it is a threading change on the path every call takes).

- Prove inference 1 first: read how `RhinoApp.InvokeOnUiThread` is implemented in the macOS runtime
  (`/Applications/Rhino 8.app`) and in the pinned SDK (NuGet Grasshopper/RhinoCommon 8.0.23304), and
  correct `.prawduct/artifacts/api-notes-rhinocommon.md`, which calls it fire-and-forget without saying
  on which platform that was read.
- `src/Cordyceps/McpServer.cs` (`RecordCommand`, called from `HandleToolCallAsync` before the tool) and
  `src/Cordyceps/CordycepsComponent.cs` (`RefreshComponent`): the request thread never calls into
  `RhinoApp`. The refresh goes through a host-free single-flight poster in a new
  `src/Cordyceps/Core/` file, linked into `src/Cordyceps.Tests/Cordyceps.Tests.csproj`, with tests that
  run real concurrency: a request made while one post is outstanding returns at once and is coalesced
  into at most one further post; a post that throws does not stop later ones.
- Every other `RhinoApp.InvokeOnUiThread` call a request thread can reach is examined the same way
  (`src/Cordyceps/Tools/GhDocumentTool.Sweep.cs` and `src/Cordyceps/Core/GrasshopperContext.cs`): for each, say in the report whether a request thread can block in it and what was done.
- `docs/architecture.md` and `.prawduct/artifacts/observability-strategy.md` say what the probe may
  touch; correct them where this changes it.

**Done when:** the plugin builds (`dotnet build src/Cordyceps/Cordyceps.csproj -c Release`); the new
tests and the tests of any changed `Core/` file pass; the report lists every `InvokeOnUiThread` site
with its verdict. Live proof is Chunk 04's.

### Chunk 02: place_image refuses a file that is not a picture

Closes #215. Delegate (Sonnet-class, medium effort: a small, fully specified check).

- `src/Cordyceps/Core/PlaceImageValidation.cs`: a host-free check of the file's leading bytes, with
  tests in `src/Cordyceps.Tests/` for each accepted format, a text file, an empty file, a file shorter
  than a signature, and an unreadable path. A refusal names the file and what was expected, and nothing
  in the model has changed when it is returned.
- `src/Cordyceps/Tools/RhinoSceneTool.PlaceImage.cs`: the check runs before the add and before any
  delete of the picture being replaced. Its `ActionInfo` tip and
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md` say what is refused.

**Done when:** the plugin builds; the new tests pass. Live proof is Chunk 04's.

### Chunk 03: the smoke harness expects what the product and Grasshopper do

Delegate (Opus-class, medium effort: the fake server must be made to answer as the product does, which
means reading the product).

- `scripts/smoke/checks_canvas.py`, `scripts/smoke/checks_rhino.py`, `scripts/smoke/checks_script.py`:
  the ten corrections in the triage (slider-add, select, groups, bridge-hidden, outline, port-index,
  bulk-recompute, disconnected, trees, script-ports), and solve-busy's wording and step marking.
  `bridge-hidden` also tries the bridge's own id, which it never did.
- `scripts/smoke/fake_server.py` answers as the product does in each of those places, so the self-test
  can no longer pass on an expectation the product does not meet; `scripts/smoke/selftest.py` and
  `scripts/smoke/vrf_map.py` follow.
- The run counts render materials a check leaves behind (`place_image` makes one per picture) as
  leftovers, or removes them.
- `.prawduct/operator-verification.md`: the wording of the steps the triage showed to be wrong (VRF-004
  "Non-slider unaffected", VRF-015 steps 1, 3 and 5, VRF-019 step 22, VRF-020 steps 1 and 2). Statuses
  are not touched.

**Done when:** `python3 scripts/smoke/run.py --self-test` passes, and fails if any one corrected
expectation is put back (shown for at least three of them).

### Chunk 04: live proof and records

Coordinator. Critic mode: `cumulative-final`.

- Merge the three delegate branches; run the declared suite once; rebuild; restart Rhino on the build;
  run `python3 scripts/smoke/run.py --auto-only` and the timing probe for #214.
- `CHANGELOG.md` `[Unreleased]`; `.prawduct/operator-verification.md` results for the steps the run
  settled; a change fragment under `.prawduct/changes/`.

**Done when:** the smoke run's automatic checks pass or each remaining one is explained; a tool call
sent two seconds into a ten-second solve answers within a second and says a solve is running.
