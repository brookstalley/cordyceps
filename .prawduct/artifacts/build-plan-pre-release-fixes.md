---
artifact: build-plan
version: 2
scope: pre-release-fixes
branch: fix/pre-release-fixes
base: develop
working-branches: []
last_validated: 2026-12-24
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/api-contract.md, .prawduct/artifacts/data-model.md]
partition: parallel — chunks 01 to 04 own disjoint files (Rhino name lookups and the scene tool; the render settings file; the canvas tool's bake and move; the wire tool and its loop rule) and none reads another's output, so four delegates in isolated worktrees build them at once. Two lookups sit in files another chunk owns (the ground-plane material in chunk 02's file, bake's layer in chunk 03's): the coordinator moves those two onto chunk 01's resolver in chunk 05, after the merge. Shared records (the changelog, the server instructions, the errors guide, the verification queue) are the coordinator's.
---

# Build Plan — before the release: refusals that change nothing, names that mean one thing, replies that say what was done

Branch: fix/pre-release-fixes (off develop at 1ff6cfc). One PR. Critic mode: one `cumulative` review at
the end (Chunk 05 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing the backlog. Each item is filed with its site and its expected
  behaviour (#187, #184, #188, #227, #131, #218). The owner said go on 2026-12-24
  (`.prawduct/owner-rulings.md`); the work was the coordinator's proposal, and the owner goal it serves is
  the one from 2026-11-11: thousands of people rely on this, so the next major must not ship behaviour
  that contradicts the norms ratified on 2026-12-23 (validate before changing anything; a Rhino name
  resolves exactly or is refused; the reply contract).
- **Product:** an agent reads `success: false` as "nothing happened" and `success: true` as "what I asked
  for happened". Four places break that today: render settings that apply half a refused call (#187),
  `bake` that drops items and says success (#184), `objects` that answers a mistyped filter with
  everything or nothing (#188), and a material or layer name shared by two things that silently picks one
  (#227).
- **What must hold:** a refusal changes nothing in the model and leaves no undo record; every check runs
  before the first change; a name that fits two things is refused with both listed.
- **Out of scope:** #191 (a layer path like A::B), #189, #186, #219, #183 and the other Rhino items filed
  in the sweep. `environment` lookups by name are covered by the same rule only if chunk 01's delegate
  finds them a one-line move onto the resolver; otherwise it reports them and they are filed.
- **Owner's words on #131 (2026-12-24):** "yes but it must be default no and not annoying".
- **Inferences** (the coordinator's, put to the owner at the boundary). Confirmed by the owner on 2026-12-24 (`.prawduct/owner-rulings.md`, "decisions confirmed").
  1. *#131 is an argument, `allowLoop`, on `gh_wire connect`,* named after `allowSideEffects` on `sweep`.
     Without it nothing changes: a wire that closes a loop is refused, and the refusal now names the
     argument. With `allowLoop=true` the wire is made in the same call, single or bulk, and the reply
     names the loop it closed in one field; there is no second confirmation and no warning beyond that
     field. That is the reading of "not annoying": one retry, told exactly what to add.
  2. *#218: a failed call that named one object puts `error` and `code` at the top level* on every by-id
     action, as `delete` does, and keeps `results`. Additive, so not breaking.
  3. *#184: `bake` reports what it did not bake* through `Core/BulkOutcome.cs`, as the Rhino scene actions
     do, and answers `success: false` when it found items and baked none. A reply that used to say success
     and now says failure is a Breaking entry.
  4. *#227: the legacy "a number is a material index" fallback in `material_apply` is removed.* A
     material is named by name or id. Breaking entry.
  5. *#188: `objects` refuses an unknown `type` or `layer` with `select`'s wording.* Breaking entry.
- **Decided for the owner, not built here** (2026-12-24, "your call on the rest"): #196 stays as it is (a
  wrong-shaped bulk entry gets its sentence and no `code`: a code can be added at any time without
  breaking anyone, and no caller branches on it); #208 waits until after the release (CI runs the smoke
  self-test and the release-script test on every PR; whoever changes those scripts runs them by hand
  first); #216 is answered by the bounded wait in `.prawduct/artifacts/build-plan-bounded-ui-wait.md`.

- **Decided mid-build** (each the coordinator's unless it names a delegate; put to the owner at the boundary). Confirmed by the owner on 2026-12-24 (`.prawduct/owner-rulings.md`, "decisions confirmed").
  - 2026-12-24, chunk 01 (the delegate's, kept): material and environment actions take an id as well as a
    name, so two same-named materials can be told apart; the `objects` and `select` layer filter no longer
    combines every layer that shares a short name (it was documented, so it is a Breaking entry);
    `layer_create` with `parent` looks for an existing layer under that parent, and reads `color` before
    it answers `alreadyExists`; the create actions refuse a name several existing ones already share; a
    refused Rhino name carries its sentence and no `code`; environments follow the same rule.
  - 2026-12-24, chunk 02 (the delegate's, kept): one refusal names every bad value; a call that only reads
    opens no undo record; an infinite number is refused.
  - 2026-12-24, chunk 03 (the delegate's, kept): a component whose outputs hold no items still answers
    success, with `itemCount: 0` and a note; `preview` and `enable` answer a single failure with the
    object's own message.
  - 2026-12-24, chunk 04 (the delegate's, kept): a parameter wired to itself stays refused even with
    `allowLoop`, because Grasshopper ignores such a wire; a `batch` step cannot pass `allowLoop` and its
    refusal points at the single `connect` call, since the owner's words covered `connect`.
  - 2026-12-24, chunk 05: bake resolves its layer by the rule every Rhino layer name follows, so a short
    name that fits one nested layer is that layer (Breaking); after the boundary review, bake creates a
    missing `Parent::Child` path through the helper `set_layer` and `place_image` use, and removes layers
    it made when it baked nothing. When the items include geometry and Rhino refuses all of it, an undo
    record has been opened by then: accepted, and the guide says so.
  - Carried to the next branch that touches product code: bake's `ActionInfo` tip says the reply's
    `layer` is null when a new layer was named and nothing was baked; it does not yet mention the case
    where Rhino kept the layer.

## Status

- [x] Chunk 01: a Rhino name means one thing or is refused; objects refuses a filter it does not know
- [x] Chunk 02: a refused render setting changes nothing
- [x] Chunk 03: bake says what it did not bake; a failed single move reads like a failed single delete
- [x] Chunk 04: connect wires a wanted loop when asked
- [x] Chunk 05: the two seams, the records, and live proof

### Chunk 01: a Rhino name means one thing or is refused; objects refuses a filter it does not know

Closes #227 (all but the two seam sites) and #188. Delegate (Opus-class, medium effort: one host-free
resolver, then many call sites, each a claim to check against the norm).

- A host-free resolver in a new `src/Cordyceps/Core/` file, linked into
  `src/Cordyceps.Tests/Cordyceps.Tests.csproj`, that takes a wanted name and the candidates and answers
  one match, none, or a refusal listing every candidate that fits. Case per kind of name is what
  `.prawduct/artifacts/data-model.md` § Direction says, read before writing a line. Tests on it.
- `src/Cordyceps/Tools/RhinoRenderTool.Materials.cs`: every material lookup by name goes through it; the
  index fallback in `material_apply` goes.
- `src/Cordyceps/Tools/RhinoSceneTool.cs`, `src/Cordyceps/Tools/RhinoSceneTool.Layers.cs`,
  `src/Cordyceps/Tools/RhinoSceneTool.PlaceImage.cs`: every layer lookup by name goes through it; a leaf
  name that fits two layers is refused with both full paths.
- `objects` in `src/Cordyceps/Tools/RhinoSceneTool.cs` refuses an unknown `type` and an unknown `layer`
  before it lists anything, through the helper `select` uses.
- `ActionInfo` for each changed action. Not this chunk's: `src/Cordyceps/Tools/RhinoRenderTool.Settings.cs`
  and `src/Cordyceps/Tools/GhCanvasTool.cs`.

**Done when:** the plugin builds; the resolver's tests pass with the guard tests; the report lists every
by-name lookup of a layer, material or environment in the tool classes with what was done to it, from a
grep whose command is in the report.

### Chunk 02: a refused render setting changes nothing

Closes #187. Delegate (Opus-class, medium effort: the fix is mechanical, the open question is not).

- First settle the question the issue leaves open: does `rhinoDoc.RenderSettings` hand back a live object
  or a copy that must be assigned back? Read the pinned SDK (NuGet RhinoCommon 8.0.23304) and the
  installed runtime. If these four actions do not change the document at all today, that is a second
  defect: say so and fix it here.
- `src/Cordyceps/Tools/RhinoRenderTool.Settings.cs`: `sun`, `settings`, `ground` and `skylight` check
  every value before the first write and before the undo record opens. Decision logic that can be
  host-free goes in a `src/Cordyceps/Core/` file with tests. The ground-plane material lookup is moved
  ahead of the writes but keeps its present matching in one local helper, which chunk 05 replaces.

**Done when:** the plugin builds; the new tests pass with the guard tests; the report answers the
live-object question with the decompiled lines it was read from.

### Chunk 03: bake says what it did not bake; a failed single move reads like a failed single delete

Closes #184 and #218. Delegate (Sonnet-class, high effort: both follow a shape already in the code).

- `ActionBake` in `src/Cordyceps/Tools/GhCanvasTool.cs`: each item that is not baked is counted with its
  output, index, type and reason through `src/Cordyceps/Core/BulkOutcome.cs`, capped as the other bulk
  replies are; `success` is false when items were found and none was baked. The `layer` argument's lookup
  is not this chunk's.
- `ActionMove` in `src/Cordyceps/Tools/GhCanvasTool.cs`: a failed call that named one object carries
  `error` and `code` at the top level, as `src/Cordyceps/Core/IdBatch.cs` does for `delete`. Then find
  every other by-id action that answers a single failure without them, by grepping for the reply shape
  and not only for callers of one helper, and bring each into line or list it in the report.
- `ActionInfo` for `bake` and `move`.

**Done when:** the plugin builds; tests on the outcome and the single-failure shape pass with the guard
tests; the report lists every by-id action and which shape its single failure has.

### Chunk 04: connect wires a wanted loop when asked

Closes #131. Delegate (Sonnet-class, high effort).

- `src/Cordyceps/Core/Canvas/WireRules.cs`, `src/Cordyceps/Core/WirePlanner.cs` and
  `src/Cordyceps/Tools/GhWireTool.cs`: `allowLoop` as inference 1 states it. In bulk it covers the whole
  call. The refusal's sentence names the argument. The per-action argument check (`unused_argument`)
  knows the new argument on `connect` and refuses it on the other actions.
- `ActionInfo` for `connect`: the tip that says "There is no override" is rewritten.

**Done when:** the plugin builds; host-free tests show a loop refused without the argument, wired with
it, and the reply naming the loop; the guard tests pass.

### Chunk 05: the two seams, the records, and live proof

Coordinator. Critic mode: `cumulative-final`.

- Merge the four branches. Move the ground-plane material lookup in
  `src/Cordyceps/Tools/RhinoRenderTool.Settings.cs` and bake's `layer` in
  `src/Cordyceps/Tools/GhCanvasTool.cs` onto chunk 01's resolver.
- `CHANGELOG.md`, `src/Cordyceps/McpServer.cs` (`GetServerInstructions()`),
  `src/Cordyceps/Knowledge/CommonErrorsGuide.md` and any other guide a changed reply appears in, a change
  fragment under `.prawduct/changes/`, and a new entry in `.prawduct/operator-verification.md`.
- The declared suite once; rebuild; live proof of each fix on the one Rhino, when the smoke-check
  delegate has released it.

**Done when:** the suite is green on the merged tree; each of the six items is shown live or its
remaining step is in the queue with the reason.
