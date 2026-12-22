---
schema: 1
type: chore
scope: build-hygiene
date: 2026-12-22
title: the build files stop saying things that are not so
closes: [brookstalley/cordyceps#103, brookstalley/cordyceps#40, brookstalley/cordyceps#41, brookstalley/cordyceps#39]
---
**Why:** four small things misled whoever read the build files next: a validator class with tests
and no caller, two wrong or unfounded csproj comments, an SDK pin with its reason written nowhere,
and a test stack several versions behind.

**What changed:** `Core/RequestValidator` is deleted with `RequestValidatorTests.cs`, the test
project's link to it and its mention in the tests learnings file,
whose entry is condensed to a one-line rule. The 45 removed
tests, all of that file, exercised only the removed class. The plugin csproj comments now name net8.0 and drop the MCP SDK reason (there is
no such dependency); the Rhino 8.21+ claim stays as the runtime floor. The pin's reason is written
beside the pin and under README Requirements. Test packages: `Microsoft.NET.Test.Sdk` 17.8.0 to
17.14.2, `xunit` 2.6.6 to 2.9.3, `xunit.runner.visualstudio` 2.5.6 to 2.8.2. Test parallelization
stays off.

**Decisions**, inferred by the coordinator under the owner's 2026-12-22 ruling:
- Delete `RequestValidator` rather than adopt it: nothing calls it, and routing validation through
  it would be the wider rewrite #103 scopes out.
- The Grasshopper 8.0.23304 pin (the first stable 8.x on nuget.org) is deliberate: compiling
  against the oldest 8.x stops the code using a newer API by accident. The supported runtime floor,
  Rhino 8.21, is stated separately.
- Each test package moves to the newest release of the major line it was on. That keeps xUnit v2
  and takes no major upgrade, although `Microsoft.NET.Test.Sdk` and the runner have newer majors.

**Verification:** whole test project green before and after the bump, with the same number of tests
discovered under the old and new packages; plugin Release build with no warnings.

## Consumer note
none: build files, dead code and test packages only; the plugin behaves the same and the supported Rhino version is unchanged
