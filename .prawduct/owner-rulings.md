# Owner Rulings

<!-- The owner's own words, each time they decided something about this product. Copy this file
     to `.prawduct/owner-rulings.md` the first time the owner rules, and commit it with the
     work it governs (methodology/building.md "When the Owner Rules").

     Why it exists: a ruling given in conversation is gone by the next session, and the harness's
     auto-memory is per account, so the next person, or the same person on another account,
     never sees it. This file is the one place a later session looks for what the owner said.

     What goes here: a decision, a correction, or a constraint or preference about the product,
     in the owner's words, with the date. Write it before replying to them, and cite it in the
     reply, so they can see it was taken down as they meant it. Your own inferences do not go
     here; they stay marked as inferred where you made them, until the owner confirms one.

     What does not: the decision's working-out. Each entry says where the decision landed (the
     plan's Goals, a norm in a `## Direction` section or `project-preferences.md`, a design
     artifact, a backlog item) and the governing text lives there. A ruling on the edge of a
     norm still goes in that norm's Rulings field as well; this entry keeps the words that
     settled it.

     A later ruling that reverses an earlier one is a new entry that says which one it replaces.
     Leave the earlier entry in place: what the owner once said, and when it changed, is the
     record.

     When work spans repos, keep the rulings in the repo that owns the decision, and have the
     other repo cite that file rather than copy it.

     Newest first. Plain prose; nothing parses this file. -->

**2026-12-24 (later the same day).** To five asks put after PRs #229, #246 and #247 merged into
`develop`, "yes to all, I will get by-hand in a bit. screen is unlocked. decisions confirmed":
(1) the 30 s bound on a call's wait for Rhino stands, with the amendment of the bounded-waits norm
from 120 s and the Breaking change it ships as; the three smaller decisions put with it in PR
#246's description stand too (30 s as the number, no `code` on the refusal, `success` kept true
with `solve.unread`). (2) Keep the bounded-waits norm now that #185, which its reason cites, is
closed. (3) The owner will run the eleven by-hand smoke checks "in a bit" and says before starting.
(4) The screen is unlocked. (5) The nine decisions listed in PR #229's description are confirmed.
Landed: the norm's entry in `.prawduct/artifacts/nonfunctional-requirements.md` § Direction (its
`Why:` and a `Re-affirmed:` line), and the Goals of `build-plan-bounded-ui-wait.md` and
`build-plan-pre-release-fixes.md`. Not covered: the `develop`→`main` release, which stays the
owner's, and #76.

**2026-12-24.** To three asks, "1 yes go. 2. Will get later today 3. 76 defer, 131 yes but it must
be default no and not annoying, your call on the rest": (1) go on the pre-release work, delegated,
with PRs into `develop` merged once reviewed and green: automatic smoke checks for VRF-027 to 048
run live (#221), #185 in the same live session, a catch-up review of the merges since v1.5.0 that
no boundary review covers, and a fix batch for #187, #184, #188 and #227; (2) the eleven by-hand
smoke checks the owner will run later the same day, so they are done before the release; (3) #76
(net48 / Rhino 7) is deferred; #131 (letting `connect` wire a wanted feedback loop) is wanted, off
unless the caller asks for it, and "not annoying"; #196, #208, #216 and #218 are the agent's to
decide by inference, each recorded where it lands. Not covered: the `develop`→`main` release
itself. Landed: #76 and #131 on their issues; the rest in the build plans this work opens.

**2026-12-23 (later still).** To three asks, "1. yes 2. yes 3. skip for now": (1) open PRs into
`develop` for `fix/live-findings` and `chore/post-sweep-records`, the fix branch first; (2) mark
VRF-005, VRF-015, VRF-018 and VRF-026 verified, every step of each having passed live in the smoke
runs on macOS; (3) the eleven by-hand smoke checks are skipped for now, so they stay owed. Landed:
the four entries marked with `prawduct-hook verify-operator-verification` on `fix/live-findings`.

**2026-12-23 (later).** On the eighteen candidate norms put to them (seven as one bulk confirm, eleven
as forks each with a recommendation), the owner answered: "1. Confirmed all, including
recommendations". So: the seven declared norms are ratified as written (host objects only on the UI
thread; canvas changes through `_context.Edit` with `solver`, `revert` and `sweep` as recorded
exceptions; the reply contract; bounded waits; few tools, many actions; the documentation audit;
releases only through `scripts/release.sh`). And on the forks, each as recommended: macOS live checks
gate a release and Windows is recorded as unverified (this replaces the two-platform gate in the NFR
and operational spec, in line with 2026-11-11 "we can't test on windows, and cannot block the
release"); the shared-machine risk is accepted for a single-user tool and documented, with loopback
only and no outbound connections ratified; liveness from cached state is ratified as in transition,
tracked by #214; agents do not call undo or redo, permanently, because the undo list belongs to the
human (this replaces "for now" of 2026-11-11); validate before changing anything is ratified; exact
name matching extends to Rhino layer and material names; breaking changes get a `Breaking:` entry and
no deprecation window; the host-free rule is stated as a property of the file, not of the `Core/`
folder; caps on growth are scoped to in-memory stores; "keeps nothing between sessions" stays a
description, not a norm; serial tests become a preference row. Landed: `## Direction` sections in the
artifacts each norm governs, the Enforcement table in `project-preferences.md`, and
`norm_registry_ratified` in `project-state.yaml`.

**2026-12-23.** Asked five things after the backlog sweep, the owner answered: "Yes to all,
confirmed on pr". The five, as put to them: (1) build `develop`, restart the Rhino open on this
Mac to load the build, and run the smoke harness against it; (2) whether the sweep's merges of
feature PRs into `develop` were covered by the 2026-12-22 instruction, which "confirmed on pr"
answers: they were, and this settles the open part of the entry below; (3) add `sweep` to
`CLAUDE.md` as a third exception to the `_context.Edit` rule, with the sentence "So does
`sweep`, which sets its control once per value and puts it back itself (why:
`docs/architecture.md`)."; (4) go on norm ratification, which discharges the "Ratify norms
later, but yes" of 2026-11-11; (5) go on drafting the learnings compaction, the proposed drops
to come back for approval. Landed: `CLAUDE.md` (3); the rest is work, not text. Not asked and
not covered: the `develop`→`main` release, #76, and approval of any particular dropped rule.

**2026-12-22.** On the open backlog and the items left open by earlier sessions: "please orient
and get substantially all backlog and open items using subagents, as many as will be efficient.
Use prawduct delegation protocol and keep your context light. I'll be away so I need you to
proceed autonomously. Use best judgment and only stop for something truly irreversible and
expensive to get wrong. Subagents can be any model, any effort, as appropriate". The agent's
reading (its own, not the owner's words): this covers opening and merging feature PRs into
`develop` and deciding requirements-stage items by inference, each inference written in its
build plan's Goals; it does not cover the `develop`→`main` release, the net48 offer (#76) or
norm ratification, which stay with the owner.

**2026-11-11 (later still).** On filing the global-snapshot defect and fixing it together with #113:
"Yes file and fix". Landed in `.prawduct/artifacts/build-plan-revert-snapshots.md` § Goals. On
refreshing the CI `claude-review` token (`CLAUDE_CODE_OAUTH_TOKEN`): "Yes but I can't today" —
owner's to do; the failing check is known and not required.

**2026-11-11 (later).** On landing `docs/strategy-artifacts`: "yes commit, but I think we can
include preferences? PR and merge." The owner's pre-existing "Stats contribution" line in
`project-preferences.md` rides this branch. On `operational-spec.md` and
`observability-strategy.md`: "Yes draft the documents" (real drafts, not not-relevant records;
this answers the open item in the strategy-artifacts entry below). On norm ratification: "Ratify
norms later, but yes" — deferred, not declined.

**2026-11-11.** On the doctor health check's repairs (tripwire hook, anchor move to `AGENTS.md`,
gitignore line, plan status import with block removal, notes-transport config): "Yes all five
repairs".

**2026-11-11.** API versioning: "Deferral is OK. Our API is tightly coupled from client to server
to MCP, and version mismatches are unlikely." Landed in `project-state.yaml`
`design_decisions.api_versioning_approach`.

**2026-11-11.** Strategy artifacts: "We really need at least those three [api-contract,
architecture, security-model]. Also data model and NFR. This project started ad hoc and now
thousands of people rely on it. We need to get buttoned up." Landed as real (not stub) artifacts
under `.prawduct/artifacts/`. Not yet ruled: `operational-spec.md`, `observability-strategy.md`.

**2026-11-11 (transaction wave, PRs).** "yes please PR and merge once ready" — open the
solve-policy PR, then the edit-transaction PR, each merged (merge commit) once `build-test` passes
and review coverage holds. (The prawduct plugin retired the separate PR reviewer during this
session; the cumulative Critic is now the PR boundary's one reviewer.)

**2026-11-11 (transaction wave, later).** On the inferences in both plans, put as two numbered
lists (solve-policy: schedule rather than solve inside the call; `recompute`/`solver`/`revert` wait
up to `timeout` and fail unless the solve completed; no agent cancel. Edit-transaction: per-id
successes commit as one undo step and an unexpected failure rolls back the whole call; the solver
paused during each edit; whole-object undo where no dedicated event exists, with lossy third-party
objects accepted; `delete`/`group_delete`/`clear` schedule one solve and return before it runs;
`solver`, `revert`, `bake` and the view actions not recorded; edits never wait for their solve;
the `undo` field is the Grasshopper undo-list name): "yes all confirmed". Landed in the Goals of
`.prawduct/artifacts/build-plan-solve-policy.md` (Inferences 1-4) and
`.prawduct/artifacts/build-plan-edit-transaction.md` (Inferences 1-6), now owner-confirmed.

**2026-11-11 (transaction wave).** On #91's Windows spike: "yes we can't test on windows, and
cannot block the release. Please get to as high confidence as you can, but we will not block on
that." On agent-callable `gh_document undo`/`redo`: "yes leave undo/redo off for agents for now."
On moving `.prawduct/change-log.md` onto change fragments: "yes move to fragments." Landed in #91
(the Windows acceptance box becomes non-blocking) and in the edit-transaction plan's Goals once
drafted. The fragment move needed no work: c5710df had already moved every pending entry, and
`prawduct-hook migrate-change-log` (dry run, 2026-11-11) reports nothing to do; `change-log.md`
holds shipped history only.

**2026-11-11 (later).** On the script-rebuild plan's inferences: "agreed" — `zoomable` on a
script component rebuilds and reports rather than refusing (#84), and the default-nickname refusal
applies only when a call would actually remove a port, a rename counting as a removal. On
`group_remove`: "agreed" — it stays outside the destructive rule. Replaces the open part of the
#107 entry below. Landed in `.prawduct/artifacts/build-plan-script-rebuild.md` § Goals.

**2026-11-11 (later).** On outline dropping unprintable or shared nicknames: "yes file" — a
`labels` map in the outline response (handle → nickname, only for objects whose nickname was not
printed). Landed as a backlog item.

**2026-11-11 (later).** "PR and merge both" (`chore/records-catchup`, then `feature/script-rebuild`)
and "delete both" (the `fix/configure-rebuild-decision` branch and its worktree, now that its code
is merged).

**2026-11-11.** On #107 (removing a port with a default-nicknamed id): "yes I think that's
destructive." Landed in `.prawduct/artifacts/build-plan-script-rebuild.md` § Goals and #107.
The question as put also named `group_remove`; the agent recommended leaving that one out
(nothing is lost, `group_add` reverses it) and asked the owner to confirm.

**2026-11-11.** On outline printing a nickname such as `Width (m)` as its id: "I think that's
acceptable." The agent raised one concern: the name then appears nowhere in outline. The owner
has not answered that yet.

**2026-11-11.** On tree labelling by nickname while outline prints a short id: "tree vs outline
seems a bit weird. Does this need more thought?" Open; the agent's reading is in the handoff notes.

**2026-11-11.** "yes trim if possible" (CLAUDE.md, which is over the ~150-line guideline).

**2026-11-11.** Release timing: release the next major "after transaction wave", not before it.

**2026-11-11.** "yes mark released and be sure we're on the latest prawduct (should be serving
from ../prawduct-live ) and using changelog fragments." Landed: the 13 shipped-but-untagged
fragments cut to the releases that carried them (v1.4.10, v1.4.11, v1.4.12, v1.5.0); the
prawduct-live checkout was advanced to origin/develop.

**2026-11-11.** On the orphaned `fix/configure-rebuild-decision` branch: "we should take that old
branch, be sure it's still valid and needed, and include it." Landed in
`.prawduct/artifacts/build-plan-script-rebuild.md`.
