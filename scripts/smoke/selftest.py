"""The harness's own tests: run.py --self-test, or python3 selftest.py [Class.test]. No Rhino."""

import contextlib
import io
import json
import sys
import time
import types
import unittest
import unittest.mock

sys.dont_write_bytecode = True

import fake_server
import report
import run
import vrf_map
from client import Client, ProtocolError, TransportError, parse_tool_result
from runner import (CHECKS, FAIL, LOOK, NOT_RUN, OBSERVED, PASS, SKIP, STEP_FAILED, STEP_LOOK, STEP_NOT_RUN, STEP_OBSERVED,
                    STEP_OPEN, STEP_PASSED, UNCLEAR, Context, Operator)

PACE = 0.1  # the slowest solve still leaves a loaded machine a second for the calls made during it


def new_fake(*faults):
    return fake_server.Fake(faults, pace=PACE)


class Hands:
    """Plays the operator: gives one answer to every question, and does to the fake what an
    instruction asks for."""

    present = True

    def __init__(self, fake, answer="yes"):
        self.fake, self.answer = fake, answer

    def ask(self, lines):
        return self.answer, ""

    def tell(self, text):
        if "(redoes" in text:
            self.fake.redo()
        elif "ONCE" in text:
            self.fake.undo()
        elif "hold Escape" in text:
            deadline = time.monotonic() + 30
            while self.fake.solving_since is None:
                if time.monotonic() > deadline:
                    raise AssertionError("no solve started for Escape to stop")
                time.sleep(0.001)
            self.fake.escape.set()
        elif "Lock Solver" in text:
            self.fake.locked = "ON" in text or self.fake.keep_locked
        elif "Ctrl+G" in text:
            self.fake.group_by_hand()


class Harness(unittest.TestCase):
    def go(self, *arguments, fake=None, answer="yes", person=True):
        """Run the harness against a fake; returns (exit code, result or None, stderr, fake)."""
        fake = fake or new_fake()
        server = fake_server.start(fake)
        out, err = io.StringIO(), io.StringIO()
        # The run reports on every entry the map knows, whatever the queue says today: an entry the
        # owner marks verified leaves the real queue, and must not change what these tests see.
        # Coverage holds the map to the real queue.
        everything = {number: f"entry {number}" for number in vrf_map.STEPS}
        try:
            with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err), \
                    unittest.mock.patch.object(vrf_map, "pending", lambda text=None: everything):
                code = run.main(["--port", str(server.server_address[1]), *arguments],
                                operator=Hands(fake, answer) if person else None, pace=PACE)
        finally:
            server.shutdown()
            server.server_close()
        return code, json.loads(out.getvalue()) if out.getvalue() else None, err.getvalue(), fake

    def status(self, result, name):
        return next(c for c in result["checks"] if c["check"] == name)["status"]

    def steps(self, result, name):
        """{step: state} of one check."""
        return {k: v["state"] for k, v in next(c for c in result["checks"] if c["check"] == name)["steps"].items()}

    def after(self, fake, matches, change):
        """Hand each reply `matches` picks out to `change`, which returns the one to send instead."""
        real = fake.handle

        def handle(tool, a):
            reply = real(tool, a)
            return change(reply) if matches(tool, a) else reply
        fake.handle = handle


# The known product differences: {check: the steps its ctx.differs covers}. The fake answers them as the
# live host does today, so these checks fail on them alone, and the run lists them; that is the run doing
# its job, not a broken check. When the product is fixed, make the fake answer the intended way and take
# the entry out: the check then passes and the run says the mark can come off.
KNOWN_DIFFERENCES = {"run-script-trap": ["029.4"], "positions": ["046.6"], "layer-delete-kept": ["042.5"]}


def failures(entry):
    return [line for line in entry["detail"] if line not in entry.get("notes", [])]


def known_only(entry):
    """A check that failed on known product differences and nothing else."""
    found = failures(entry)
    return entry["status"] == FAIL and found and all(line.startswith("KNOWN PRODUCT DIFFERENCE") for line in found)


class WholeRun(Harness):
    def test_every_check_passes_and_nothing_is_left(self):
        code, result, _, fake = self.go()
        self.assertEqual([], [(c["check"], c["detail"]) for c in result["checks"]
                              if c["status"] not in (PASS, OBSERVED) and not known_only(c)])
        self.assertEqual(KNOWN_DIFFERENCES, {c["check"]: sorted(s for d in c["productDifferences"] for s in d["covers"])
                                             for c in result["checks"] if known_only(c)})
        self.assertEqual(sorted(KNOWN_DIFFERENCES.items()),
                         sorted((d["check"], d["covers"]) for d in result["productDifferences"]))
        ok = not KNOWN_DIFFERENCES
        self.assertEqual((run.EXIT_OK if ok else run.EXIT_FAILED, ok, []), (code, result["ok"], result["leftovers"]))
        # A picture's render material is made by Rhino, named in no reply, and still removed.
        self.assertEqual({}, fake.materials)
        # A step a check claims and never makes an expectation about would read "not run" here.
        known = {s for steps in KNOWN_DIFFERENCES.values() for s in steps}
        self.assertEqual({}, {k: v for c in result["checks"] for k, v in c["steps"].items()
                              if v["state"] not in (STEP_PASSED, STEP_OBSERVED) and k not in known})
        self.assertEqual(({}, {}, {}), (fake.objects, fake.groups, fake.snapshots))
        self.assertEqual(({}, {}, {}), (fake.rhino["objects"], fake.lights, fake.materials))
        self.assertEqual((["Default"], "Default"), (fake.rhino["layers"], fake.rhino["current"]))
        self.assertTrue(fake.solver_on)
        self.assertIn("VRF-005", report.paste(result).split("Every step passed: ")[1].splitlines()[0])

    def test_on_a_canvas_with_work_it_keeps_the_work_and_never_replaces_the_document(self):
        fake = new_fake()
        mine = fake_server.Obj(fake_server.KINDS[0], 0, 0)
        mine.nick = "MINE"
        fake.objects[mine.id] = mine
        fake.solve_now()
        before = fake.state((fake.objects, fake.groups))
        code, result, _, fake = self.go("--allow-nonempty", fake=fake)
        self.assertEqual(before, fake.state((fake.objects, fake.groups)))
        actions = {(t, a.get("action")) for t, a in fake.calls}
        self.assertFalse({("gh_document", x) for x in ("save", "revert", "clear", "undo", "redo")} & actions)
        self.assertEqual(SKIP, self.status(result, "probe-revert"))
        self.assertEqual([], [(c["check"], c["detail"]) for c in result["checks"] if c["status"] == FAIL and not known_only(c)])
        self.assertEqual(run.EXIT_FAILED if KNOWN_DIFFERENCES else run.EXIT_OK, code)

    def test_a_check_that_may_run_beside_work_reads_only_its_own(self):
        # An operator's wired pair and printing script on the canvas, and a selected point in the model.
        fake = new_fake()
        add = lambda **a: fake.handle("gh_canvas", {"action": "add", "x": 0, "y": 0, **a})["id"]  # noqa: E731
        pair = add(type="slider", nickname="THEIRS"), add(type="Addition", nickname="THEIRS_SUM", y=100)
        fake.handle("gh_wire", {"action": "connect", "sourceId": pair[0], "targetId": pair[1], "targetParam": "A"})
        talker = add(type="python", nickname="THEIRS_TALK", y=200)
        fake.handle("gh_script", {"action": "set", "id": talker, "code": 'print("theirs")\na = 1'})
        point = fake.draw("Default")
        fake.rhino["objects"][point]["selected"] = True
        fake.solve_now()
        chosen = ("wire-refusals", "wire-specs", "reader-replies", "one-layer-name")
        _, result, _, fake = self.go("--allow-nonempty", "--allow-rhino-objects", "--auto-only",
                                     *[x for c in chosen for x in ("--only", c)], fake=fake)
        self.assertEqual({c: PASS for c in chosen}, {c["check"]: c["status"] for c in result["checks"]})
        self.assertTrue(fake.rhino["objects"][point]["selected"])

    def test_without_a_person_the_visual_and_key_checks_are_skipped_not_passed(self):
        _, result, _, _ = self.go("--auto-only", "--only", "graft-icon", "--only", "escape", person=False)
        self.assertEqual([SKIP, SKIP], [c["status"] for c in result["checks"]])


class Refusals(Harness):
    def refuse(self, fake):
        code, result, err, fake = self.go(fake=fake)
        self.assertEqual((2, None), (code, result))
        reads = {("gh_inspect", "connection"), ("gh_document", "info"), ("gh_canvas", "list"), ("gh_canvas", "group_list")}
        self.assertEqual(set(), {(t, a.get("action")) for t, a in fake.calls} - reads)
        return err

    def test_a_canvas_with_an_object_is_refused_before_anything_changes(self):
        fake = new_fake()
        obj = fake_server.Obj(fake_server.KINDS[0], 0, 0)
        fake.objects[obj.id] = obj
        self.assertIn("is not empty", self.refuse(fake))

    def test_a_locked_solver_is_refused(self):
        fake = new_fake()
        fake.locked = True
        self.assertIn("solver is off or locked", self.refuse(fake))

    def test_no_focused_document_is_refused(self):
        fake = new_fake()
        fake.document["id"] = None
        self.assertIn("does not report a focused", self.refuse(fake))

    def test_no_server_is_refused(self):
        server = fake_server.start(new_fake())
        port = server.server_address[1]
        server.shutdown()
        server.server_close()
        with contextlib.redirect_stderr(io.StringIO()) as err:
            self.assertEqual(2, run.main(["--port", str(port), "--auto-only"]))
        self.assertIn("refused", err.getvalue())

    def test_a_model_that_holds_anything_skips_the_rhino_checks(self):
        def on_a_hidden_layer(fake):
            fake.rhino["layers"].append("Away")
            fake.hidden_layers.add("Away")
            fake.draw("Away")
        for what, put in (("shown", lambda f: f.draw("Default")), ("hidden", lambda f: f.draw("Default", visible=False)),
                          ("locked", lambda f: (f.draw("Default"), f.locked_layers.add("Default"))),
                          ("on a hidden layer", on_a_hidden_layer),
                          ("light", lambda f: f.lights.update(L={"id": "L", "name": None, "intensity": 1.0}))):
            with self.subTest(what):
                fake = new_fake()
                put(fake)
                before = json.dumps([fake.rhino, fake.lights])
                _, result, _, fake = self.go("--only", "stale-ids", "--only", "rhino-undo", fake=fake)
                self.assertEqual((SKIP, SKIP), (self.status(result, "stale-ids"), self.status(result, "rhino-undo")))
                self.assertEqual(before, json.dumps([fake.rhino, fake.lights]))

    def test_a_reply_preflight_cannot_read_is_a_refusal_not_a_traceback(self):
        for tool, action in (("gh_inspect", "connection"), ("gh_document", "info"), ("gh_canvas", "list"),
                             ("gh_canvas", "group_list"), ("rhino_scene", "objects"), ("rhino_scene", "layers"),
                             ("rhino_render", "light_list")):
            with self.subTest(action):
                fake = new_fake()
                self.after(fake, lambda t, a: (t, a.get("action")) == (tool, action), lambda reply: {"success": True, "odd": 1})
                code, result, err, fake = self.go(fake=fake)
                self.assertEqual((2, None), (code, result))
                self.assertIn("Not run: cannot tell what is open", err)
                self.assertFalse(fake.modified)

    def test_a_json_file_that_cannot_be_written_is_refused_before_the_run(self):
        code, result, err, fake = self.go("--json", "/no/such/folder/out.json", "--only", "slider-add")
        self.assertEqual((2, None, False), (code, result, fake.modified))
        self.assertIn("cannot write --json", err)


class Faults(Harness):
    def test_each_planted_fault_fails_its_check_and_only_that_one(self):
        for fault, name in (("slider-value", "slider-add"), ("partial-ports", "port-index"), ("silent-ids", "preview-ids"),
                            ("default-removes", "default-nicknames"), ("partial-resets", "modifiers"), ("no-rollback", "rollback"),
                            ("drops-wires", "configure-wires"), ("stale-program", "script-set"), ("lost-count", "command-counter"),
                            ("bridge-moves", "bridge-hidden")):
            with self.subTest(fault):
                code, result, _, fake = self.go("--only", name, "--only", "version", fake=new_fake(fault))
                self.assertEqual((1, FAIL), (code, self.status(result, name)))
                self.assertEqual(PASS, self.status(result, "version"))
                self.assertEqual({}, fake.objects, "a failed check must still be cleaned up")

    def test_a_probe_held_until_the_solve_ends_fails_and_leaves_what_needs_a_running_solve_undecided(self):
        _, result, _, fake = self.go("--only", "solve-busy", fake=new_fake("held-probe"))
        steps = self.steps(result, "solve-busy")
        self.assertEqual(FAIL, self.status(result, "solve-busy"))
        self.assertEqual((STEP_FAILED, STEP_FAILED), (steps["012.probe"], steps["023.5a"]))
        self.assertEqual({STEP_OPEN}, {steps[k] for k in ("012.busy", "021.15", "023.3")})
        self.assertFalse([a for t, a in fake.calls if a.get("action") == "outline"], "outline was sent with no solve to meet")
        self.assertEqual({}, fake.objects)

    def test_a_scripted_undo_that_does_nothing_is_undecided_not_failed(self):
        _, result, _, fake = self.go("--only", "rhino-undo", fake=new_fake("no-rhino-undo"))
        self.assertEqual(UNCLEAR, self.status(result, "rhino-undo"))
        self.assertEqual({}, fake.rhino["objects"])

    def test_a_no_from_the_operator_fails_the_check(self):
        _, result, _, _ = self.go("--only", "graft-icon", answer="no")
        self.assertEqual(FAIL, self.status(result, "graft-icon"))

    def test_a_changed_document_stops_the_run_and_nothing_more_is_sent_to_it(self):
        fake, switched = new_fake(), []
        real = fake.handle

        def switch(tool, a):
            reply = real(tool, a)
            if a.get("action") == "add" and not switched:
                switched.append(len(fake.calls))
                fake.document = {"id": "other", "name": "Someone's work"}
            return reply
        fake.handle = switch
        code, result, _, fake = self.go("--only", "slider-add", "--only", "rollback", fake=fake)
        self.assertEqual(1, code)
        self.assertIn("Someone's work", result["stopped"])
        self.assertEqual({("gh_inspect", "connection")}, {(t, a.get("action")) for t, a in fake.calls[switched[0]:]})
        self.assertTrue(any("not removed" in text for text in result["leftovers"]))
        self.assertEqual(NOT_RUN, self.status(result, "rollback"))

    def test_a_lost_bridge_stops_the_run_and_nothing_untried_reads_as_a_result(self):
        fake, seen = new_fake(), []
        real = fake.handle

        def handle(tool, a):
            if (tool, a.get("action")) == ("gh_canvas", "enable"):
                seen.append(a)
                fake.close()
            return real(tool, a)
        fake.handle = handle
        code, result, err, fake = self.go("--only", "slider-add", "--only", "resolve", "--only", "rollback", fake=fake)
        self.assertEqual((1, 1), (code, len(seen)))
        self.assertIn("connection to the bridge was lost", result["stopped"])
        self.assertIn("during the check resolve", result["stopped"])
        self.assertEqual((PASS, UNCLEAR, NOT_RUN), tuple(self.status(result, n) for n in ("slider-add", "resolve", "rollback")))
        steps = self.steps(result, "resolve")
        self.assertEqual({"019.1": STEP_PASSED, "019.23": STEP_PASSED, "019.7": STEP_OPEN, "019.8": STEP_NOT_RUN, "019.24": STEP_NOT_RUN},
                         {k: steps[k] for k in ("019.1", "019.23", "019.7", "019.8", "019.24")})
        self.assertEqual({"024.6": STEP_NOT_RUN}, self.steps(result, "rollback"))
        self.assertTrue(result["leftovers"], "what the run made is still there")
        self.assertIn("connection to the bridge was lost", err)
        text = report.paste(result)
        self.assertNotIn("FAILED ", text.replace(report.MEANING, ""))
        for part in ("STOPPED EARLY: the connection to the bridge was lost", '"not run" means it was never tried',
                     '"undetermined" means', "not run 8,", "undetermined 7 "):
            self.assertIn(part, text)

    def test_a_connection_that_breaks_and_comes_back_decides_nothing_and_the_run_goes_on(self):
        fake, broken = new_fake(), []
        real = fake.handle

        def handle(tool, a):
            if a.get("action") == "enable" and not broken:
                broken.append(a)
                fake.drop_next_reply = True
            return real(tool, a)
        fake.handle = handle
        code, result, _, fake = self.go("--only", "resolve", "--only", "version", fake=fake)
        self.assertEqual((0, UNCLEAR, PASS), (code, self.status(result, "resolve"), self.status(result, "version")))
        self.assertEqual((STEP_OPEN, STEP_NOT_RUN), tuple(self.steps(result, "resolve")[k] for k in ("019.7", "019.8")))
        self.assertEqual({}, fake.objects)

    def test_a_rhino_that_stays_blocked_stops_the_run(self):
        def dialog(fake):
            fake.modal = True
        for words, reply, change in (("dialog open", None, dialog),
                                     ("did not start a call in time", {"success": False, "error": "Rhino did not start this call within 30 s: another Cordyceps operation is running on the Rhino UI thread."}, lambda f: None)):
            with self.subTest(words):
                fake = new_fake()
                self.after(fake, lambda t, a: a.get("action") == "config", lambda r: change(fake) or reply or r)
                code, result, _, _ = self.go("--only", "slider-add", "--only", "rollback", fake=fake)
                self.assertEqual((1, UNCLEAR, NOT_RUN), (code, self.status(result, "slider-add"), self.status(result, "rollback")))
                self.assertIn(words, result["stopped"])

    def test_a_call_that_gets_no_answer_in_time_stops_the_run(self):
        fake = new_fake()
        self.after(fake, lambda t, a: a.get("action") == "config", lambda reply: time.sleep(2) or reply)
        with unittest.mock.patch.object(Client.__init__, "__defaults__", ("127.0.0.1", 1)):
            code, result, _, _ = self.go("--only", "slider-add", "--only", "rollback", fake=fake)
        self.assertEqual((1, UNCLEAR, NOT_RUN), (code, self.status(result, "slider-add"), self.status(result, "rollback")))
        self.assertIn("did not answer a call in time", result["stopped"])

    def test_a_solver_the_operator_leaves_locked_stops_the_run(self):
        fake = new_fake()
        fake.keep_locked = True
        code, result, _, _ = self.go("--only", "lock-solver", "--only", "probe-diagnostics", fake=fake)
        self.assertEqual((1, NOT_RUN), (code, self.status(result, "probe-diagnostics")))
        self.assertIn("Lock Solver was left on", result["stopped"])

    def test_one_failed_expectation_fails_its_own_step_and_no_other(self):
        fake = new_fake()
        self.after(fake, lambda t, a: a.get("action") == "disconnect", lambda reply: {**reply, "success": False, "error": "no"})
        _, result, _, _ = self.go("--only", "resolve", fake=fake)
        steps = self.steps(result, "resolve")
        self.assertEqual(FAIL, self.status(result, "resolve"))
        self.assertEqual((["019.10"], ["019.18", "019.20", "019.21", "019.24"]),
                         tuple(sorted(k for k, v in steps.items() if v == s) for s in (STEP_FAILED, STEP_NOT_RUN)))
        self.assertEqual({STEP_PASSED}, {steps[k] for k in ("019.1", "019.3", "019.4", "019.5", "019.7", "019.8", "019.9", "019.23")})
        block = report.paste(result).split("### VRF-019")[1].split("###")[0]
        self.assertIn("FAILED 10 (", block)
        self.assertIn("not run 18, 20, 21, 24: resolve: the check did not reach it", block)

    def test_a_failure_two_steps_share_leaves_both_undetermined(self):
        fake = new_fake()
        self.after(fake, lambda t, a: a.get("action") == "snapshots", lambda reply: {**reply, "success": False, "error": "no"})
        _, result, _, _ = self.go("--only", "snapshot-listing", "--only", "probe-revert", fake=fake)
        self.assertEqual({"003.snapshots": STEP_FAILED}, self.steps(result, "snapshot-listing"))
        self.assertEqual({"023.7": STEP_OPEN, "025.3": STEP_OPEN}, self.steps(result, "probe-revert"))

    def test_a_pass_that_a_person_must_still_judge_is_not_called_passed(self):
        fake = new_fake()
        self.after(fake, lambda t, a: (t, a.get("action")) == ("gh_script", "set"),
                   lambda reply: {**reply, "verified": False, "runningSource": "void RunScript(object q)"})
        code, result, _, _ = self.go("--only", "script-set", fake=fake)
        self.assertEqual((0, LOOK), (code, self.status(result, "script-set")))
        steps = self.steps(result, "script-set")
        self.assertEqual((STEP_LOOK, STEP_PASSED), (steps["014.truth"], steps["014.csharp"]))
        block = report.paste(result).split("### VRF-014")[1].split("###")[0]
        self.assertIn("needs a look truth", block)
        self.assertIn("void RunScript(object q)", block)
        self.assertIn("noted by script-set: first writes took", block)
        self.assertNotIn("truth", block.split("passed: ")[1].splitlines()[0])


class Safety(Harness):
    """What stands between a run and work that is not its own."""

    def before(self, fake, action, change):
        """Make `change` the first time the harness sends `action`, before the fake handles it."""
        real, done = fake.handle, []

        def handle(tool, a):
            if a.get("action") == action and not done:
                done.append(action)
                change()
            return real(tool, a)
        fake.handle = handle

    def sent(self, fake, action):
        return [a for t, a in fake.calls if t == "gh_document" and a.get("action") == action]

    def test_work_added_during_the_run_blocks_clear_and_revert(self):
        for name, action, trigger in (("undo-clear", "clear", "add"), ("probe-revert", "revert", "snapshot")):
            with self.subTest(name):
                fake = new_fake()
                theirs = fake_server.Obj(fake_server.KINDS[0], 0, 0)
                self.before(fake, trigger, lambda: fake.objects.update({theirs.id: theirs}))
                code, result, _, fake = self.go("--only", name, fake=fake)
                self.assertEqual((UNCLEAR, []), (self.status(result, name), self.sent(fake, action)))
                self.assertIn(theirs.id, " ".join(result["checks"][0]["detail"]))
                self.assertEqual([theirs.id], list(fake.objects))
                self.assertEqual(1, code, "an object nobody accounts for is reported")

    def test_a_definition_saved_during_the_run_is_not_cleared_or_reverted(self):
        for name, action in (("undo-clear", "clear"), ("probe-revert", "revert")):
            with self.subTest(name):
                fake = new_fake()
                self.before(fake, "add", lambda: setattr(fake, "path", "/work/tower.gh"))
                _, result, _, fake = self.go("--only", name, fake=fake)
                self.assertEqual((UNCLEAR, []), (self.status(result, name), self.sent(fake, action)))
                self.assertIn("/work/tower.gh", " ".join(result["checks"][0]["detail"]))

    def test_a_stopped_run_lists_everything_it_leaves(self):
        fake = new_fake()

        def switch():
            fake.document = {"id": "other", "name": "Someone's work"}
        real = fake.handle

        def handle(tool, a):
            reply = real(tool, a)
            if (a.get("action"), a.get("enabled")) == ("solver", "false"):
                switch()
            return reply
        fake.handle = handle
        _, result, _, fake = self.go("--only", "solve-completed", fake=fake)
        left = " ".join(result["leftovers"])
        self.assertIn("canvas object", left)
        self.assertIn("solver was turned off", left)
        self.assertFalse(fake.solver_on)

    def test_a_cleanup_call_that_fails_once_is_tried_again(self):
        fake = new_fake()

        def fail():
            raise LookupError("the server is restarting")
        self.before(fake, "delete", fail)
        self.before(fake, "snapshot_delete", fail)
        code, result, _, fake = self.go("--only", "probe-revert", fake=fake)
        self.assertEqual((0, []), (code, result["leftovers"]))
        self.assertEqual(({}, {}), (fake.objects, fake.snapshots))
        self.assertIn("restarting", " ".join(result["checks"][0]["detail"]))

    def test_a_cleanup_that_never_works_is_reported_and_the_next_check_still_runs(self):
        fake = new_fake()
        real = fake.handle
        fake.handle = lambda tool, a: {} if a.get("action") in ("delete", "solver") and a.get("enabled") != "false" else real(tool, a)
        code, result, _, fake = self.go("--only", "slider-add", "--only", "version", fake=fake)
        self.assertEqual((1, PASS, PASS), (code, self.status(result, "slider-add"), self.status(result, "version")))
        for id_ in fake.objects:
            self.assertIn(id_, " ".join(result["leftovers"]))

    def test_a_change_whose_reply_is_lost_is_still_undone(self):
        for action, check in (("solver", "solve-completed"), ("snapshot", "probe-revert")):
            with self.subTest(action):
                fake, lost = new_fake(), []
                real = fake.handle

                def handle(tool, a):
                    reply = real(tool, a)
                    if a.get("action") == action and not lost:
                        lost.append(fake.solver_on)
                        raise LookupError("lost")
                    return reply
                fake.handle = handle
                _, result, _, fake = self.go("--only", check, fake=fake)
                self.assertEqual(1, len(lost))
                self.assertEqual((True, {}, {}, []), (fake.solver_on, fake.snapshots, fake.objects, result["leftovers"]))

    def test_a_hidden_object_drawn_during_the_run_is_reported_and_left(self):
        fake = new_fake()
        self.before(fake, "layer_create", lambda: fake.draw("Default", visible=False))
        code, result, _, fake = self.go("--only", "stale-ids", fake=fake)
        self.assertEqual((1, 1), (code, len(fake.rhino["objects"])))
        self.assertIn(next(iter(fake.rhino["objects"])), " ".join(result["leftovers"]))

    def test_an_object_rhino_refused_to_delete_is_reported(self):
        fake, kept = new_fake(), {}
        fake.draw("Default")  # the model is not the run's alone, so nothing else would report it
        real = fake.handle

        def handle(tool, a):
            if (tool, a.get("action")) == ("rhino_scene", "delete") and "ids" in a:
                ids = [i for i in json.loads(a["ids"]) if i in fake.rhino["objects"]]
                if len(ids) > 1:
                    kept.setdefault(ids[0], fake.rhino["objects"][ids[0]])
            reply = real(tool, a)
            back = {i: o for i, o in kept.items() if i not in fake.rhino["objects"]}
            fake.rhino["objects"].update(back)
            if back:
                reply["deletedCount"] -= len(back)
                reply.update(success=False, error="Not every object was deleted", failed=list(back))
            return reply
        fake.handle = handle
        code, result, _, fake = self.go("--only", "select", "--allow-rhino-objects", fake=fake)
        self.assertEqual((1, PASS, 1), (code, self.status(result, "select"), len(kept)))
        self.assertIn(next(iter(kept)), " ".join(result["leftovers"]))

    def test_a_skipped_object_listed_on_a_layer_it_is_not_on_fails_the_check(self):
        # layer_delete lists what it could not move as "<id>: on layer '<path>'". The check has to read that shape:
        # read as anything else, no entry is looked at and a reply naming the wrong layer passes.
        _, result, _, _ = self.go("--only", "layer-delete-kept", fake=new_fake("misplaced-skip"))
        told = " ".join(next(c for c in result["checks"] if c["check"] == "layer-delete-kept")["detail"])
        self.assertIn("layer_delete deleteObjects='false':", told)
        self.assertIn("SMK_nowhere", told)
        _, clean, _, _ = self.go("--only", "layer-delete-kept")
        self.assertNotIn("layer_delete deleteObjects='false':",
                         " ".join(next(c for c in clean["checks"] if c["check"] == "layer-delete-kept")["detail"]))

    def test_a_check_that_forgets_what_it_deleted_keeps_an_earlier_leftover(self):
        # select leaves an object Rhino refused to delete on the run's list; a later check that deletes its own
        # objects must take only those off it, or the run reports nothing left while the object is still there.
        for later, beside in (("rhino-booleans", True), ("picture-replace", False)):
            with self.subTest(later):
                fake, kept = new_fake(), {}
                if beside:  # with someone else's object in the model, no stray scan would name it either
                    fake.draw("Default")
                real = fake.handle

                def handle(tool, a, fake=fake, kept=kept, real=real):
                    if (tool, a.get("action")) == ("rhino_scene", "delete") and "ids" in a and not kept:
                        ids = [i for i in json.loads(a["ids"]) if i in fake.rhino["objects"]]
                        if len(ids) > 1:
                            kept[ids[0]] = fake.rhino["objects"][ids[0]]
                    reply = real(tool, a)
                    back = {i: o for i, o in kept.items() if i not in fake.rhino["objects"]}
                    fake.rhino["objects"].update(back)
                    if back:
                        reply["deletedCount"] -= len(back)
                        reply.update(success=False, error="Not every object was deleted", failed=list(back))
                    return reply
                fake.handle = handle
                _, result, _, fake = self.go("--only", "select", "--only", later, "--auto-only",
                                             *(["--allow-rhino-objects"] if beside else []), fake=fake)
                self.assertEqual((PASS, PASS, 1), (self.status(result, "select"), self.status(result, later), len(kept)))
                self.assertIn(f"made by this run and not removed, or not known to be: Rhino object {next(iter(kept))}",
                              result["leftovers"])

    def test_another_rhino_model_is_never_touched(self):
        fake, other = new_fake(), {"objects": {}, "layers": ["Default"], "current": "Default"}

        def switch(reply):
            fake.first, fake.rhino = fake.rhino, other
            fake.theirs = fake.draw("Default")
            return reply
        self.after(fake, lambda t, a: a.get("action") == "bake" and fake.rhino is not other, switch)
        code, result, _, fake = self.go("--only", "nested-layers", "--only", "rhino-undo", fake=fake)
        self.assertEqual((1, NOT_RUN), (code, self.status(result, "rhino-undo")))
        self.assertIn("another model", result["stopped"])
        self.assertEqual(([fake.theirs], ["Default"]), (list(other["objects"]), other["layers"]))
        left = " ".join(result["leftovers"])
        for id_ in fake.first["objects"]:
            self.assertIn(id_, left)
        self.assertIn("SMK_model_", left)

    def test_undo_is_not_sent_once_someone_else_has_drawn(self):
        fake = new_fake()
        self.before(fake, "set_layer", lambda: fake.draw("Default"))
        _, result, _, fake = self.go("--only", "rhino-undo", fake=fake)
        self.assertEqual(UNCLEAR, self.status(result, "rhino-undo"))
        self.assertIn("Undo was not sent", " ".join(result["checks"][0]["detail"]))
        self.assertNotIn("_Undo", [a.get("cmd") for _, a in fake.calls])
        self.assertEqual(1, len(fake.rhino["objects"]))

    def test_a_solver_left_locked_is_reported(self):
        fake = new_fake()
        self.after(fake, lambda t, a: a.get("action") == "health" or (t, a.get("action")) == ("gh_canvas", "delete"),
                   lambda reply: setattr(fake, "locked", True) or reply)
        code, result, _, _ = self.go("--only", "slider-add", fake=fake)
        self.assertEqual(1, code)
        self.assertIn("Lock Solver is on", " ".join(result["leftovers"]))

    def test_a_model_with_objects_never_gets_a_scripted_undo(self):
        fake = new_fake()
        fake.draw("Default")
        _, result, _, fake = self.go("--only", "rhino-undo", "--allow-rhino-objects", fake=fake)
        self.assertEqual(SKIP, self.status(result, "rhino-undo"))
        self.assertEqual(1, len(fake.rhino["objects"]))


class Probes(Harness):
    def test_a_revert_reply_that_arrives_and_one_that_is_lost(self):
        for faults, words in (((), "the reply arrived"), (("lost-revert",), "no reply after")):
            with self.subTest(words):
                code, result, _, fake = self.go("--only", "probe-revert", fake=new_fake(*faults))
                detail = " ".join(result["checks"][0]["detail"])
                self.assertEqual((0, OBSERVED), (code, self.status(result, "probe-revert")))
                self.assertIn(words, detail)
                self.assertIn("the slider reads 2", detail)
                self.assertEqual(({}, {}), (fake.objects, fake.snapshots))

    def test_the_diagnostics_probe_reports_each_state(self):
        _, result, _, _ = self.go("--only", "probe-diagnostics")
        self.assertEqual(OBSERVED, self.status(result, "probe-diagnostics"))
        detail = " ".join(result["checks"][0]["detail"])
        for part in ("never solved: TryGetCode: True", "after a solve", "good code, rebuilt, not solved"):
            self.assertIn(part, detail)


class Coverage(unittest.TestCase):
    def test_every_pending_entry_is_in_the_map(self):
        gap = vrf_map.unmapped(vrf_map.pending())
        self.assertIsNone(gap, gap)

    def test_a_missing_entry_is_told_what_to_add_and_where(self):
        gap = vrf_map.unmapped({"004": "Sliders", "998": "A new one"})
        for part in ("VRF-998", "STEPS", "scripts/smoke/vrf_map.py", '"998": [("1", "A new one"', "checks_*.py"):
            self.assertIn(part, gap)
        self.assertNotIn("004", gap)
        self.assertIsNone(vrf_map.unmapped({"004": "Sliders"}))

    def test_every_step_has_a_check_or_a_reason_and_every_cover_names_a_step(self):
        steps = {f"{n}.{key}": rest for n, found in vrf_map.STEPS.items() for key, _, rest in found}
        covered = {c for one in CHECKS for c in one.covers}
        self.assertEqual(set(), covered - set(steps))
        self.assertEqual([], [s for s, rest in steps.items() if s not in covered and not rest])
        self.assertEqual(len(CHECKS), len({c.name for c in CHECKS}))

    def test_only_pending_entries_are_read_from_the_queue(self):
        text = "## VRF-001 — One\n\n**Status:** verified\n\n## VRF-002 — Two\n\n**Status:** pending\n"
        self.assertEqual({"002": "Two"}, vrf_map.pending(text))


class Pieces(unittest.TestCase):
    def test_structures_are_sent_as_json_text_and_none_is_left_out(self):
        sent = []
        client = Client(1)
        client._http = lambda *a: sent.append(json.loads(a[2])) or {"result": {"content": [{"text": '{"success":true}'}]}}
        client.call("gh_canvas", "delete", ids=["a"], id=None, http_timeout=3)
        self.assertEqual({"name": "gh_canvas", "arguments": {"action": "delete", "ids": '["a"]'}}, sent[0]["params"])

    def test_replies(self):
        def envelope(text, error=False):
            return {"result": {"content": [{"type": "text", "text": text}], "isError": error}}
        refused = parse_tool_result(envelope('{"success": false, "error": "no"}', True))
        self.assertEqual((False, True, "no"), (refused.ok, refused.is_error, refused.error))
        self.assertEqual("plain", parse_tool_result(envelope("plain"))["text"])
        for bad in ({"error": {"code": -32603, "message": "x"}}, {"result": {}}, {}):
            with self.assertRaises(ProtocolError):
                parse_tool_result(bad)

    def test_the_client_only_talks_to_this_machine(self):
        with self.assertRaises(ValueError):
            Client(26929, host="example.com")

    def test_a_status_other_than_200_is_a_transport_loss(self):
        server = fake_server.start(new_fake())
        with self.assertRaises(TransportError) as caught:
            Client(server.server_address[1])._http("GET", "/nothing")
        self.assertEqual("http", caught.exception.kind)
        server.shutdown()
        server.server_close()

    def test_operator_answers(self):
        real = sys.stdin
        try:
            with contextlib.redirect_stderr(io.StringIO()):
                for typed, wanted in (("what\ny looks right\n", ("yes", "looks right")), ("N\n", ("no", "")),
                                      ("", ("skip", "no answer (end of input)"))):
                    sys.stdin = io.StringIO(typed)
                    self.assertEqual(wanted, Operator().ask(["look"]))
        finally:
            sys.stdin = real

    def test_a_failure_is_charged_to_the_step_it_decides_and_a_shared_one_to_neither(self):
        ctx = Context(types.SimpleNamespace(client=None), ("1", "2", "3", "4"))
        ctx.at("1", more=True)
        ctx.expect(True, "")
        ctx.at("2", "3")
        ctx.expect(False, "shared")
        ctx.at("1")
        ctx.expect(False, "alone")
        with self.assertRaises(ValueError):
            ctx.at("2")
        self.assertEqual([STEP_FAILED, STEP_OPEN, STEP_OPEN, STEP_NOT_RUN], [s["state"] for s in ctx.outcomes(True).values()])

    def test_a_step_is_settled_only_by_passes_with_nothing_left(self):
        for states, rest, state in (([], "why", "by hand"), ([STEP_PASSED], None, "passed"), ([STEP_PASSED], "more", "passed, part by hand"),
                                    ([STEP_PASSED, STEP_FAILED], None, "failed"), ([STEP_PASSED, STEP_NOT_RUN], None, "undetermined"),
                                    ([STEP_NOT_RUN], None, "not run"), ([STEP_PASSED, STEP_LOOK], None, "needs a look"),
                                    ([STEP_OBSERVED], "more", "observed")):
            self.assertEqual(state, report.step_state(states, rest))

    def test_a_step_whose_check_was_not_chosen_is_not_run_rather_than_by_hand(self):
        steps = {s["step"]: s["state"] for s in report.build({}, [], [], "2026-01-02", {"014": "T"})["vrf"][0]["steps"]}
        self.assertEqual((STEP_NOT_RUN, "by hand"), (steps["csharp"], steps["cluster"]))

    def test_the_report_names_failures_leftovers_and_unknown_entries(self):
        results = [{"check": "slider-add", "title": "t", "kind": "auto", "covers": ["004.all"], "issues": [], "status": FAIL,
                    "detail": ["value 15 was clamped"], "seconds": 1,
                    "steps": {"004.all": {"state": STEP_FAILED, "why": ["value 15 was clamped"]}}}]
        built = report.build({"server": "Cordyceps 1", "platform": "darwin"}, results, ["a slider"], "2026-01-02T00:00:00",
                             {"004": "Sliders", "999": "New"})
        self.assertEqual((False, ["VRF-999"]), (built["ok"], built["unknownEntries"]))
        text = report.paste(built)
        for part in ("LEFT BEHIND: a slider", "### VRF-004 — Sliders", "FAILED all", "value 15 was clamped", "VRF-999"):
            self.assertIn(part, text)


def main():
    import benchmark_selftest
    suite = unittest.TestSuite(map(unittest.defaultTestLoader.loadTestsFromModule, (sys.modules[__name__], benchmark_selftest)))
    return 0 if unittest.TextTestRunner(verbosity=1).run(suite).wasSuccessful() else 1


if __name__ == "__main__":
    unittest.main()
