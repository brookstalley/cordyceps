---
schema: 1
type: feature
scope: working-method
date: 2026-12-22
title: the guides teach an agent how to work, and a runner counts what a task costs
---
**Why:** the guides said what each action does and little about the order to work in, what to read in a
reply, or when to stop. Some of what they did say was false. Part of #98, which stays open: its token and
turn numbers need a live Rhino and a model.

### Chunk 01: the working method in the guides and prompts
`gh://docs/best-practices` is rewritten as the method: look, plan, change, verify, recover, stop, each with
its call and the reply fields to read. `gh://docs/getting-started` carries the short form. Repeats of other
guides are now pointers. Removed as false: connect fails silently, a "Connection failed" error, and
switching the solver off to free a frozen canvas. Three prompts asked for an argument their text never used;
a test now fails when one does. The server instructions name the guide.

### Chunk 02: the benchmark runner
`scripts/smoke/benchmark.py` replays a sequence of calls for each of six tasks, and counts calls, errors and
characters and whether the final state was reached. It uses the smoke harness's client, its refusal of a
canvas that is not empty, and its cleanup. Its tests run in the harness's self-test, which CI runs. The
`build` reference is one batch, as the guide teaches, and a batch step's `ref` names its object for the
later calls; a batch sent again after a refusal may give the same refs. A sequence that writes an action in capitals or a snapshot without a name is refused before
anything is sent, because the run could not remove what it made; Ctrl+C still removes it.

### Decisions
- The method and its ideas come from Hyperceps by Yibin Yang (MIT), credited in the guide. The text is new,
  and that author's house conventions are left out.
- No hint in replies after repeated single-step calls: `batch` (#96) removes the reason for one.
- Calls refused because Grasshopper was solving are reported apart, because they depend on the machine.
- Characters are counted, not tokens, which take a model's tokenizer.

### Verification
Every call written in the guides and prompts was checked by script against the tool signatures, and each
argument against the action it is given to. The replies and error codes they describe were read in
the source. That agents follow the method, and that the runner works against a real Grasshopper, is not
verified.

## Consumer note
`gh://docs/best-practices` has new content at the same address, and the prompts ask for the same arguments.
