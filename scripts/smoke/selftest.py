"""The harness's own tests: run.py --self-test, or python3 selftest.py [Class.test]. No Rhino."""

import contextlib
import io
import json
import sys
import time
import unittest

sys.dont_write_bytecode = True

import fake_server
import report
import run
import vrf_map
from client import Client, ProtocolError, TransportError, parse_tool_result
from runner import CHECKS, FAIL, OBSERVED, PASS, SKIP, UNCLEAR, Operator

PACE = 0.05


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
            while self.fake.solving_since is None:
                time.sleep(0.001)
            self.fake.escape.set()
        elif "Lock Solver" in text:
            self.fake.locked = "ON" in text
        elif "Ctrl+G" in text:
            self.fake.group_by_hand()


class Harness(unittest.TestCase):
    def go(self, *arguments, fake=None, answer="yes", person=True):
        """Run the harness against a fake; returns (exit code, result or None, stderr, fake)."""
        fake = fake or new_fake()
        server = fake_server.start(fake)
        out, err = io.StringIO(), io.StringIO()
        try:
            with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
                code = run.main(["--port", str(server.server_address[1]), *arguments],
                                operator=Hands(fake, answer) if person else None, pace=PACE)
        finally:
            server.shutdown()
            server.server_close()
        return code, json.loads(out.getvalue()) if out.getvalue() else None, err.getvalue(), fake

    def status(self, result, name):
        return next(c for c in result["checks"] if c["check"] == name)["status"]


class WholeRun(Harness):
    def test_every_check_passes_and_nothing_is_left(self):
        code, result, _, fake = self.go()
        self.assertEqual([], [(c["check"], c["detail"]) for c in result["checks"] if c["status"] not in (PASS, OBSERVED)])
        self.assertEqual((0, True, []), (code, result["ok"], result["leftovers"]))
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
        self.assertEqual([], [(c["check"], c["detail"]) for c in result["checks"] if c["status"] == FAIL])
        self.assertEqual(0, code)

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

    def test_a_model_with_objects_skips_the_rhino_checks(self):
        fake = new_fake()
        fake.draw("Default")
        _, result, _, fake = self.go("--only", "stale-ids", fake=fake)
        self.assertEqual(SKIP, self.status(result, "stale-ids"))
        self.assertEqual(1, len(fake.rhino["objects"]))


class Faults(Harness):
    def test_each_planted_fault_fails_its_check_and_only_that_one(self):
        for fault, name in (("slider-value", "slider-add"), ("partial-ports", "port-index"), ("silent-ids", "preview-ids"),
                            ("default-removes", "default-nicknames"), ("partial-resets", "modifiers"), ("no-rollback", "rollback"),
                            ("drops-wires", "configure-wires"), ("stale-program", "script-set"), ("lost-count", "command-counter")):
            with self.subTest(fault):
                code, result, _, fake = self.go("--only", name, "--only", "version", fake=new_fake(fault))
                self.assertEqual((1, FAIL), (code, self.status(result, name)))
                self.assertEqual(PASS, self.status(result, "version"))
                self.assertEqual({}, fake.objects, "a failed check must still be cleaned up")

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
        self.assertEqual(SKIP, self.status(result, "rollback"))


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

    def test_a_step_is_settled_only_by_passes_with_nothing_left(self):
        passed, failed, skipped, observed = ({"status": s} for s in (PASS, FAIL, SKIP, OBSERVED))
        for checks, rest, state in (([], "why", "by hand"), ([passed], None, "passed"), ([passed], "more", "passed, part by hand"),
                                    ([passed, failed], None, "failed"), ([passed, skipped], None, "open"),
                                    ([observed], "more", "observed")):
            self.assertEqual(state, report.step_state(checks, rest))

    def test_the_report_names_failures_leftovers_and_unknown_entries(self):
        results = [{"check": "slider-add", "title": "t", "kind": "auto", "covers": ["004.all"], "issues": [], "status": FAIL,
                    "detail": ["value 15 was clamped"], "seconds": 1}]
        built = report.build({"server": "Cordyceps 1", "platform": "darwin"}, results, ["a slider"], "2026-01-02T00:00:00",
                             {"004": "Sliders", "999": "New"})
        self.assertEqual((False, ["VRF-999"]), (built["ok"], built["unknownEntries"]))
        text = report.paste(built)
        for part in ("LEFT BEHIND: a slider", "### VRF-004 — Sliders", "FAILED all", "value 15 was clamped", "VRF-999"):
            self.assertIn(part, text)


def main():
    suite = unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
    return 0 if unittest.TextTestRunner(verbosity=1).run(suite).wasSuccessful() else 1


if __name__ == "__main__":
    unittest.main()
