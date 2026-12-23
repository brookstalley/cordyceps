---
paths:
  - "src/Cordyceps.Tests/**"
  - "src/Cordyceps/Core/**"
---
# Learnings — tests

- A `Core/` file linked into `Cordyceps.Tests` stays host-free: `DebugLog` uses `RhinoApp`, so it won't compile there. To de-silence a `catch`, narrow it to the expected exception types (e.g. `FormatException`), so unexpected errors surface.
- Test parallelization is off on purpose (`AssemblyInfo.cs`): timing tests share the 2-core CI runner's thread pool and flaked the required `build-test` check. Make timing tests deterministic before turning it back on.
- A test named for a race, snapshot or ordering contract must run real concurrency: a background task plus a `TaskCompletionSource` that stays open through the assertion. An already-completed task passes vacuously.
