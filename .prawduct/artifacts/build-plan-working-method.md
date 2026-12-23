---
artifact: build-plan
version: 2
scope: working-method
branch: docs/working-method
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Opus delegate in an isolated worktree builds the chunks in order, because the benchmark's tasks follow the method the guides teach; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — how an agent should work, written where agents read it

Branch: `docs/working-method` (off `develop` at e4b4b74). One PR.
Critic mode: one `cumulative` review at the end (Chunk 02 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #98 and the owner's ruling of 2026-12-22
  (`.prawduct/owner-rulings.md`): the owner is away and asked for best judgment.
- **Product:** the guides say what each action does and little about how to work. An agent that knows
  the order (look, plan, change, verify, recover, stop), the call for each step and the reply fields
  to read should spend fewer round trips, leave fewer half-built canvases and draw fewer wrong
  conclusions. The measure is that behaviour, not the amount of text.
- **What must hold:** every action, argument, field and code the guidance names exists in the tool
  source, because an agent acts on it literally. Guidance that repeats the help or another guide is a
  pointer instead.
- **This plan covers part of #98.** The issue stays open: its last acceptance box needs token and
  turn numbers from a live Rhino and a model.
- **Inferences** (inferred by the coordinator under the owner's 2026-12-22 ruling):
  1. Only general method steps are taken from Hyperceps, none of its author's conventions
     (capitalised nicknames, group names in capitals, one colour per block, plugin-specific rules).
     Why: the issue asks for this, and those are one office's house style.
  2. No nudge after repeated single-step calls. Why: `batch` (#96) removes the reason for one, and a
     hint in replies costs every session tokens. The guidance says which call fits which size of
     change instead.
  3. The benchmark is a runner without numbers. Why: numbers need a live Rhino and a model.
- **Inferences** (the delegate's, for the review to see):
  4. The method replaces the body of `src/Cordyceps/Knowledge/BestPracticesGuide.md` rather than
     becoming another guide. Why: that guide already tried to be this, half of it repeated other
     guides, and a second one would leave an agent to choose. Its address does not change.
  5. The getting-started guide carries a short form of the method. Why: it is the one guide the
     server instructions tell every agent to read.
  6. The issue cites a review report that is not in this repository. The method was read from the
     public Hyperceps repository (commit 7ef312e) and written afresh for Cordyceps' own actions.
  7. The benchmark counts characters sent and received, never tokens. Why: characters are exact
     and need no model; a token count made here would be a guess presented as a measurement.
- **Decided mid-build:** Chunk 02 was to add only new files. CI reaches a test only through the
  harness's self-test, so the coordinator allowed two edits to existing files, the self-test's loader and
  the README; the harness's checks, its map and its fake server stay as they are.
- **Decided at integration** (after the cumulative review): the `build` reference is one
  `gh_canvas(action='batch')` with a `timeout`, then its item count, because that is how the guide says to
  build; a batch step's `ref` names what it made for the later calls of a sequence, so a guided agent's
  calls can be replayed as recorded. A ref belongs to its batch, as on the server: a later batch, such as
  one sent again after a refusal, may give it again, and a ref that is not a word names nothing. A sequence is refused, before anything is sent, for an action not in
  lower case or a snapshot without a name; Ctrl+C removes what the task made; a call given a long
  `timeout` gets longer than that for its reply.
- **#96:** passages about `gh_canvas(action='batch')` were written from its branch before it merged, and
  checked again against `develop` after it did.
- **Level:** Medium. That the statements are true of the code is checked; that agents follow them is
  not. The cheapest step that raises it is one live run of each benchmark task by an agent.

## Status

- [x] Chunk 01: the working method in the guides and prompts
- [x] Chunk 02: the benchmark runner

### Chunk 01: the working method in the guides and prompts

- `src/Cordyceps/Knowledge/BestPracticesGuide.md`: the method, with false statements and repeats of
  other guides removed.
- `src/Cordyceps/Knowledge/GettingStartedGuide.md`: its short form, and a pointer.
- `src/Cordyceps/Knowledge/Prompts/CreateParametricGeometry.md`,
  `src/Cordyceps/Knowledge/Prompts/DebugDataMismatch.md`,
  `src/Cordyceps/Knowledge/Prompts/OptimizeCanvas.md`,
  `src/Cordyceps/Knowledge/Prompts/PlanDefinition.md`,
  `src/Cordyceps/Knowledge/Prompts/SetupScriptComponent.md`: the same order of work, and every
  argument a prompt declares is used by its text.
- `src/Cordyceps/Resources/ResourceRegistry.cs`: the guide's title and description.
- `src/Cordyceps/McpServer.cs`: one line in the server instructions naming the guide, and in
  `src/Cordyceps.Tests/LookupErrorTests.cs` a test of it.
- `README.md`: the method in the credit to Hyperceps.
- new `src/Cordyceps.Tests/PromptArgumentsTests.cs`: a prompt that ignores an argument it declares fails.

Done when: every call written in the guides and prompts names a real action and real arguments
(checked by script against the tool signatures), the plugin builds, and the guard
tests pass.

### Chunk 02: the benchmark runner

Type: cumulative-final

- new `scripts/smoke/benchmark.py`: the tasks, the replay of a sequence of calls, and the counts.
- new `scripts/smoke/benchmark_selftest.py`: the runner's own tests, against the harness's fake server with the
  two actions it does not answer (`sweep`, `batch`) added in this file, so the shared fake is unchanged.
- `scripts/smoke/selftest.py`: the self-test loads those tests too.
- `scripts/smoke/README.md`: a short section on the benchmark.

Done when: each task's reference sequence reaches its final state against the fake server, a sequence
that does not is reported as not reaching it, errors and round trips are counted exactly, what a run
made is removed, and the tests run in the self-test CI already runs.

## Held for the wave records commit

The coordinator decided on 2026-12-22 that this branch does not edit `CHANGELOG.md` or
`.prawduct/operator-verification.md`, because parallel pull requests that append to them collide; it
applies the text below in one records commit after the wave.

### CHANGELOG, under `[Unreleased]`

**Added**

- **A working method for agents** - `gh://docs/best-practices` now says how to work, in order: look, plan, change, verify, recover, and when to stop and ask a person. Each step names the call to use and the reply fields to read, such as `results`, `notMoved`, `unread` and `requested`, and what to do for each error `code`. `gh://docs/getting-started` carries the short form, and the server instructions name the guide. Adapted from the working method in [Hyperceps](https://github.com/yang-yibinn/hyperceps) by Yibin Yang (MIT) ([#98](https://github.com/brookstalley/cordyceps/issues/98)).
- **A benchmark runner (for contributors)** - `python3 scripts/smoke/benchmark.py` replays a sequence of tool calls for each of six small tasks against a running Rhino, and prints the calls, errors and characters it took and whether the canvas ended as asked. `--list` prints the tasks to give an agent; `--task NAME --calls FILE` replays the calls it made. No results are published with it ([#98](https://github.com/brookstalley/cordyceps/issues/98)).

**Changed**

- **Prompts follow the same method** - `optimize_canvas` compares `solve.solveMs` before and after a change, `create_parametric_geometry` sets a slider's range and value in the call that adds it, `setup_script_component` sets ports and code in one call, and those that build or repair check the item count as well as the errors.

**Fixed**

- **False advice in the best-practices guide** - It said a failed connection does not error, so every wire should be validated first; `gh_wire(action='connect')` refuses a wire it cannot make and says why. It listed a "Connection failed" error that does not exist, and advised switching the solver off to free a frozen canvas, a call that has to wait for the frozen canvas itself.
- **Prompts use every argument they ask for** - `create_parametric_geometry` ignored `parameter_count`, `debug_data_mismatch` ignored `component_id`, and `setup_script_component` ignored `purpose`.
- **`debug_data_mismatch` names Shift Paths correctly** - It said Shift Path, which `gh_canvas(action='add')` refuses.

### Entry for `.prawduct/operator-verification.md`

#### VRF-NNN — working-method Chunk 02 — the benchmark's reference calls reach their goals in a real Grasshopper

**Status:** pending
**Added:** 2026-12-22 (working-method)
**Where to verify:** Rhino 8 + Grasshopper with a new, unsaved definition holding only the Cordyceps component.

**Why this needs a human:** the runner is tested against the smoke harness's fake server, whose replies are
written by hand. Whether a real Grasshopper answers the six reference sequences the same way, and is empty
again afterwards, needs a running Rhino.

**Verify:**

1. `python3 scripts/smoke/benchmark.py --json /tmp/benchmark.json` prints six tasks, each `reached` `yes`, with
   1 error for `bad-name` and for `half-done` and 0 for the others, and exits 0. If a task is not reached,
   the line under it says why: decide whether the runner or the product is wrong.
2. The canvas holds only the Cordyceps component afterwards, and nothing is printed as `left behind`.
3. Place a slider by hand and run it again: it answers `Not run`, and the slider is untouched.
4. Optional, and what #98 still needs: give an agent the text of one task from `--list` and an empty
   definition, once with and once without `gh://docs/best-practices`, and replay the calls of each with
   `--task NAME --calls FILE`. Record both rows in #98.
