---
schema: 1
type: chore
scope: tidy-names
date: 2026-12-22
title: one name per helper, folders that say what they hold, true sentences for agents, and the sweep's last records
closes: [brookstalley/cordyceps#42, brookstalley/cordyceps#43, brookstalley/cordyceps#44, brookstalley/cordyceps#139]
---
**Why:** the last branch of the 2026-12-22 backlog sweep. Two public names for one behaviour (a
`ToolHelpers` forwarder beside the `ParseHelpers` or `ResponseHelpers` member it called) meant a fix to one
was silently not a fix to the other. `Tools/Unified` was the only folder under `Tools/`, and
`Knowledge/Prompts` read like the `Prompts/` code folder. A few sentences agents read every session had
gone wrong as the sweep's tracks merged, and three tracks' records were still held in their plans.

### Chunk 01: one name for each parse and reply helper
The eleven forwarders are gone (#44 part a; parts b and c shipped in PR #127). Every call site names
`ParseHelpers` or `ResponseHelpers`. Each forwarder was first marked obsolete as an error and the plugin
built, so that no `System.Drawing.Color` call could bind to the `Color4f` overload that stays. The
boolean-argument guard looks for the new names and keeps every assertion.

### Chunk 02: folders that say what they hold
`src/Cordyceps/Tools/Unified/` is now `src/Cordyceps/Tools/`, with the namespace `Cordyceps.Tools` (#42);
tools are found by attribute and named from their method, so no tool name changes.
`Knowledge/Prompts` is now `Knowledge/PromptTemplates` (#43). A csproj entry naming a moved file fails the
build; the new `EmbeddedResourceTests` covers the other half, a registry that names a file the csproj no
longer embeds, which would be served as "Template '…' not found." at run time. `RepoRoot()` is one helper
in the tests, `DataModifiersTests`' inline walk included; `PromptArgumentsTests.EveryPromptTemplate_IsRead`
is gone, since `EmbeddedResourceTests` implies it.

### Chunk 03: sentences agents read, and small tidies
- `unused_argument` advice in the server instructions and the common errors guide follows each form of the
  refusal, as the best-practices guide does, instead of "send it again without them". The new
  `UnusedArgumentAdviceTests` makes each form with `ActionArguments` and holds all three places to its words,
  and a new `UnusedWhen` form fails it until it is listed.
- `LookupError.HelpNote` names the document codes and `unused_argument`.
- The sweep help names the refusal of a second sweep; the `add` tip lists `Python 3 Script` among the names
  that always mean the built-in type; the common-errors resource description no longer names an error that
  does not exist.
- An object whose default-nickname check threw is refused for removal without the claim that every new one
  gets the name (`ObjectEntry.DefaultNickNameUnread`), and is told to pass its id: the check reads the type,
  not the nickname, so a rename would be refused the same way.
- `NoChange`'s header says what `set`, `config` and `modifier` do; README and `CLAUDE.md` state the supported
  Rhino and the compile pin apart, and the .NET sentence cites McNeel (#139); three analyzer warnings in the
  tests are fixed.

### Chunk 04: the sweep's last records
`CHANGELOG.md` `[Unreleased]` gains 2 Added, 2 Changed (1 of them Breaking) and 4 Fixed bullets for
per-action-arguments, working-method and this branch, and the `batch` bullet says how a step is held to the
argument rule. Left out, because no release had a batch: per-action-arguments' Fixed bullet (#180), its
sentence on a batch step's misspelt name (moved to the `batch` bullet), and the replaced `gh_document` `id`
refusal (`target` is unreleased). `.prawduct/operator-verification.md` gains VRF-046 to VRF-048, each listed
in `scripts/smoke/vrf_map.py`. The `## Status` boxes of per-action-arguments and of the ten plans of the
first records commit are ticked; the held sections say they were applied.

## Consumer note
none: the renames change no tool, argument, reply, prompt or resource name; the README and resource-description
fixes are in `CHANGELOG.md`
