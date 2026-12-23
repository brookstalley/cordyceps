---
schema: 1
type: chore
scope: post-sweep-records
date: 2026-12-23
title: the records after the backlog sweep — ratified norms, one-line learnings, the owner's rulings, and sweep in CLAUDE.md
closes: []
---
**Why:** the 2026-12-22 backlog sweep left four records owed: the norm registry had never been ratified
(advisory `norm-lifecycle-norm-registry-unratified`), the learnings corpus was over its limit and frozen,
`CLAUDE.md` named `solver` and `revert` as the calls that change the canvas outside `Edit` and not `sweep`,
and the owner's answers of 2026-12-23 were not written down.

**What changed:**
- Seventeen norms ratified by the owner on 2026-12-23: fourteen `## Direction` entries across seven
  artifacts and three preferences rows, with the Enforcement table extended by `Audit home` and `Why`.
  `norm_registry_ratified` is set. Four mechanisms the norms name and nothing builds yet are filed as
  #222 to #225.
- The Liveness norm is in transition. Its tracker was #214, which merged the same day; it now names #223
  (the guard test) and Windows (VRF-049 step 2) as what remains. That re-pointing is the agent's, not a
  ruling: moving the norm to steady-state stays the owner's.
- The naming norm states case per kind of name (object and group nicknames match with case; types,
  layers and materials ignore it), and is in transition for Rhino layer and material names, which
  can still pick one of several (#227). The boundary review found the first wording false of the code.
- The README gains a Security note: loopback only, no login, not for a shared machine. The owner
  accepted that risk "and documented" on 2026-12-23; the wording of the note is the agent's.
- The learnings corpus compacted to one-line rules, nothing dropped; two waiting rules added.
- `CLAUDE.md`: `sweep` named beside `solver` and `revert`; the host-free bullet says a host-free file,
  since not every `Core/` file is one.
- `.prawduct/owner-rulings.md`: three entries for 2026-12-23.

## Consumer note
none: no tool, argument, reply, prompt, guide or resource changes. The README's new Security note tells a
person installing the plugin that the local port has no login and is not for a shared machine.
