---
schema: 1
type: fix
scope: loop-error-wording
date: 2026-12-24
title: the loop error is quoted as Grasshopper gives it, for a component and for a parameter
closes: []
---
**Why:** the loop work (#131) quoted Grasshopper's error for a wire loop from its source, where the parameter's
message was read: `Cyclical data stream detected, parameter X is recursive.` Run live on the merged build, a loop
of two components reports `Recursive data stream found, this component depends on itself` on the first component
reached a second time; only a loop that is entered at a parameter gives the quoted text. An agent looking its
error up in the common-errors guide would not have found the component's.

The refusal built in `Core/Canvas/WireRules.cs`, the `connect` tip in `Tools/GhWireTool.cs`, the server
instructions, three rows of `Knowledge/CommonErrorsGuide.md`, the unreleased changelog entry and VRF-050 step 8
now name both. VRF-050 also records what the builder ran live of its eight steps and what is left for a person.

## Consumer note
Fixed (unreleased wording only): the loop refusal now reads `… Grasshopper fails an object that depends on itself
when it solves, with a recursive or cyclical data stream error. …`, and the guides quote both of Grasshopper's
messages: `Recursive data stream found, this component depends on itself` on a component and `Cyclical data stream
detected, parameter X is recursive.` on a parameter.
