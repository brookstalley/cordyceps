---
artifact: build-plan
version: 2
scope: per-action-arguments
branch: feature/per-action-arguments
base: develop
working-branches: []
last_validated: 2026-12-22
depends_on: []
governed_by: [.prawduct/artifacts/project-preferences.md, .prawduct/artifacts/boundary-patterns.md, .prawduct/artifacts/api-contract.md]
partition: serial, delegated — one Opus-class delegate in an isolated worktree builds the chunks in order, because every chunk edits the canvas tool's metadata and the batch files; the coordinator owns integration, the combined run, the review and the records
---

# Build Plan — a call uses every argument it was given, or is refused

Branch: `feature/per-action-arguments` (off `develop` at cdb8642). One PR.
Critic mode: one `cumulative` review at the end (Chunk 04 is `cumulative-final`).

## Goals

- **Response taken:** proceed, citing #180 and #114 and the owner's ruling of 2026-12-22 on the
  backlog sweep (`.prawduct/owner-rulings.md`).
- **Product:** the callers are agents that act on the reply. An argument that is ignored under
  `success: true` tells an agent that something happened which did not. After this work each of the
  seven tools either uses every argument a call gives, or refuses the call before anything changes,
  naming each argument it does not use and listing those the action takes. An action's help metadata
  becomes the contract that enforces this, so it has to be true, and a guard keeps it true.
- **Architecture:** one check, in `UnifiedToolHelpers.ValidateAction`, for all tools. A batch step
  goes through the same check. The code that decides is host-free and tested; the tools only say
  what was given.
- **Constraints:** strict argument names shipped as a breaking change with no lenient mode, on the
  owner's decision of 2026-11-09, because agents read the current help in every session. This check
  belongs to the same major release. Nothing here can be run in Grasshopper or Rhino.
- **Inferences**, each inferred by the coordinator under the owner's 2026-12-22 ruling unless it says
  otherwise. None is the owner's own ruling:
  1. *The refusal is breaking and ships with strict-inputs' release.* Flagged for the owner.
  2. *An argument left at its default does not count as given.* A tool method cannot tell an omitted
     argument from one sent with its default, so both have to be treated alike.
  3. *JSON `null` counts as omitted*, as it already does everywhere.
  4. *Empty text counts as not given* when the action does not take the argument. It still satisfies
     a required argument, as today, because `''` is a real value for some: it clears a script, a
     panel or an expression.
- **Decisions made by the delegate**, for the review to judge:
  5. *Booleans follow the same rule through their documented default.* `false` sent for a flag whose
     default is `false` asks for what would happen anyway, so it does not count as given. A boolean
     for which leaving it out means "leave this as it is" (`enabled`, `visible`, `locked`, `simplify`,
     `sunEnabled` and the like) has no default, so an explicit `false` is a request to turn something
     off and counts.
  6. *A new code, `unused_argument`.* The refusal of an undeclared name has no code, so there is none
     to reuse, and the next step differs: the name is right, and it is the action, or the call it is
     sent with, that is wrong.
  7. *An argument that another argument of the same call overrides is refused too* (`id` beside
     `ids`, `timeout` beside `solver enabled=false`). The goal says a call uses every argument it was
     given; a list of names per action cannot say this, so the metadata carries these conditions as well and
     the help prints them. Only conditions the call alone decides are included, except where the
     brief asks for one that depends on the object (`add`).
- **Decisions made at integration**, after the cumulative review:
  8. *`config` refuses the other kind of control's settings* (Chunk 03's delegate wrote it, for the same
     reason `add` refuses slider settings on another type). Kept, and recorded as breaking.
  9. *The whole-number class is closed, not only `decimals` and `index`.* Every int argument whose code read
     a value below its bound as "not given" or clamped it now refuses it (`Core/WholeArguments.cs`):
     `limit` (search, rhino objects), `width`/`height` (capture_viewport), `wait`/`timeout` (render).
  10. *A batch step's name that is no argument at all keeps the code-less, value-blind refusal.*
     `unused_argument`'s advice ("send it again without it") would lose what a misspelt name meant to set.
  11. *Deferred:* moving each tool's `ToolInfo` into a host-free `Core/` file, so the guard reads the real
     metadata instead of re-parsing C# source (`ToolSource`). The review found the source parser covers only
     part of the metadata's forms. It is a refactor of all seven tool classes and does not change behaviour,
     so it is not done on this breaking branch; it is for a backlog item.
- **Not in scope:** checking every batch step for every fault at once (#180's scope-out); a code for
  undeclared argument names; host-dependent leftovers that the reply already tells the caller about.
- **Level:** high for the check; medium for the audit, because the tools cannot be loaded in a test. The
  guard reads their source instead, and says what it cannot see.

## Verification strategy

The decision code is unit-tested. A guard test reads the seven tools' source and compares, per
action, what the help declares with what the dispatch passes and the action's code uses; it also
reads every example call in the help, the server instructions, the guides and the prompts, and checks
its arguments against the metadata. What only a running Rhino can show is in the held entry below.

## Status

- [x] Chunk 01: a refused batch blames the right steps
- [x] Chunk 02: the help metadata is what the code reads
- [x] Chunk 03: an argument the call does not use is refused
- [x] Chunk 04: add, move and positions say what happens

### Chunk 01: a refused batch blames the right steps

#180. In `src/Cordyceps/Core/Batch/BatchRequest.cs`, a step whose action a batch does not take keeps a
numeric nickname, and keeps a nickname at all only when the step would have made an object. Malformed `ids`
text keeps the parser's detail. The reply's sentence (`src/Cordyceps/Core/Batch/BatchReply.cs`), the
comment on `src/Cordyceps/Core/Batch/BatchCheck.cs` and the tip in
`src/Cordyceps/Tools/Unified/GhCanvasTool.cs` claim only what is true.

**Done when:** both reproductions in the issue give the expected result in
`src/Cordyceps.Tests/BatchCheckTests.cs`, and the ids detail and the sentence are tested.

### Chunk 02: the help metadata is what the code reads

The first half of #114. Compare, for every action of the seven tools, what `ActionInfo` declares, what
`BuildParams` passes and what the code reads. Correct the differences. Pass each argument under its own name, and as
null when it holds its default. Add the guard as new `src/Cordyceps.Tests/ActionArgumentGuardTests.cs`.

**Done when:** the guard passes on the corrected metadata, and fails on a planted difference of each kind.

### Chunk 03: an argument the call does not use is refused

The second half of #114. `ValidateAction` in `src/Cordyceps/Core/UnifiedToolHelpers.cs` refuses, with code
`unused_argument`. Batch steps go through the same check. The conditions of decision 7. The contract, the errors guide, the
server instructions and the help say so. Every example call that would be refused is corrected, except in
the files the documentation branch owns, which the delegate's report lists.

**Done when:** `save` with `timeout` is refused naming `timeout`; every tool calls the check; the guard reads the example
calls; the change fragment lists each refusal as breaking.

### Chunk 04: add, move and positions say what happens

Type: cumulative-final

`add` refuses `value`, `min`, `max` and `decimals` for an object that is not a slider. `move` refuses a
group. A position that Grasshopper cannot hold is refused wherever one is taken. Batch gets all three
through the shared code. Finish the change fragment and the text under "Held for the wave records commit".

**Done when:** the rules are unit-tested, the plugin builds without new warnings, and the held section is complete.

## Held for the wave records commit

Applied on 2026-12-22 in the records commit of `tidy-names` (`.prawduct/artifacts/build-plan-tidy-names.md`
Chunk 04): the Changed bullet is in `CHANGELOG.md` under `[Unreleased]`, beside the strict argument names
bullet, and the live check is VRF-046 in `.prawduct/operator-verification.md`. Corrected against the merged
code: the batch's misspelt-name sentence moved to the `batch` bullet, with the rest of how a step is held to
the rule, because no release had a batch, and so did not go in a Breaking bullet; the sentence that
`gh_document`'s own refusal of an `id` is replaced is left out, because `target` never shipped; the bullet says
`error` has a sentence for each argument. The Fixed bullet (#180) is left out: no release had a batch. Do not
apply it again.
