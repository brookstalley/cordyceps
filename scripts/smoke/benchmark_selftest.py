"""The benchmark's own tests, against the fake server: part of run.py --self-test, or run this file."""

import contextlib
import io
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import benchmark  # noqa: E402
import fake_server  # noqa: E402

PACE = 0.1


class Fake(fake_server.Fake):
    """The shared fake, with the two actions a sequence may send that it does not answer."""

    def gh_document__sweep(self, a):
        control, reads = self.find(a["control"]), json.loads(a["read"])
        held, steps = control.value, []
        for value in json.loads(a["values"]):
            with self.ui:
                control.value = float(value)
                self.solve_now()
            steps.append({"value": value, "solve": {"state": "completed"},
                          "read": [{k: v for k, v in self.gh_inspect__outputs({"id": id_}).items() if k != "success"} for id_ in reads]})
        with self.ui:
            control.value = 0.0 if "sweep-keeps" in self.faults else held
            self.solve_now()
        return {"success": True, "original": held, "ran": len(steps), "steps": steps, "restore": {"state": "restored"}}

    def gh_canvas__batch(self, a):
        """Only steps that take no ref: enough to show that what a batch makes is counted and removed."""
        results = []
        for index, step in enumerate(json.loads(a["steps"])):
            arguments = {k: json.dumps(v) if isinstance(v, list) else v for k, v in step.items() if k != "action"}
            reply = getattr(self, f"gh_canvas__{step['action']}")(arguments)
            results.append({"step": index, "action": step["action"], **{k: v for k, v in reply.items() if k != "success"}})
        return {"success": True, "results": results, "undo": "Cordyceps: gh_canvas batch", "solve": {"state": "scheduled"}}


class Benchmark(unittest.TestCase):
    def go(self, *arguments, calls=None, fake=None):
        """(exit code, {task: result}, printed text, fake) of one run."""
        fake = fake or Fake(pace=PACE)
        server = fake_server.start(fake)
        out, err = io.StringIO(), io.StringIO()
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "result.json")
            arguments = ["--port", str(server.server_address[1]), "--json", path, *arguments]
            if calls is not None:
                own = os.path.join(folder, "calls.json")
                with open(own, "w", encoding="utf-8") as file:
                    json.dump(calls, file)
                arguments += ["--calls", own]
            try:
                with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
                    code = benchmark.main(arguments, pace=PACE)
            finally:
                server.shutdown()
                server.server_close()
            text = ""
            if os.path.exists(path):
                with open(path, encoding="utf-8") as file:
                    text = file.read()
        results = {r["task"]: r for r in json.loads(text)["results"]} if text else {}
        return code, results, out.getvalue() + err.getvalue(), fake

    def test_every_reference_sequence_reaches_its_goal_and_leaves_nothing(self):
        code, results, text, fake = self.go()
        self.assertEqual({one.name for one in benchmark.TASKS}, set(results), text)
        for one in benchmark.TASKS:
            with self.subTest(one.name):
                result = results[one.name]
                self.assertEqual([], result["wrong"])
                self.assertTrue(result["reached"])
                self.assertEqual(len(one.calls), result["calls"])
        self.assertEqual({"bad-name": 1, "half-done": 1}, {n: r["errors"] for n, r in results.items() if r["errors"]})
        self.assertEqual(0, code, text)
        self.assertEqual(({}, {}), (fake.objects, fake.groups))

    def test_no_goal_is_met_before_the_work_is_done(self):
        """A goal the starting canvas already meets would call any sequence a success."""
        for one in benchmark.TASKS:
            with self.subTest(one.name):
                code, results, text, _ = self.go("--task", one.name, calls=[benchmark.step("gh_canvas", "list")])
                self.assertIs(False, results[one.name]["reached"], text)
                self.assertEqual(1, code)

    def test_the_counts_are_of_the_sequence_alone(self):
        calls = [benchmark.step("gh_canvas", "list"), benchmark.step("gh_canvas", "get", id="Nobody")]
        _, results, _, fake = self.go("--task", "rewire", calls=calls)
        result = results["rewire"]
        self.assertEqual((2, 1, 0), (result["calls"], result["errors"], result["waits"]))
        self.assertEqual(len('{"action": "list"}') + len('{"action": "get", "id": "Nobody"}'), result["sent"])
        self.assertEqual(1, result["failedCalls"][0]["call"])
        self.assertGreater(len(fake.calls), 2)

    def test_a_call_answered_with_a_protocol_error_counts_as_one(self):
        _, results, _, _ = self.go("--task", "rewire", calls=[benchmark.step("gh_canvas", "validate")])
        self.assertEqual((1, 1), (results["rewire"]["calls"], results["rewire"]["errors"]))

    def test_a_busy_canvas_is_a_wait_and_not_an_error(self):
        class Busy(Fake):
            left = 0

            def gh_canvas__outline(self, a):
                if self.left:
                    self.left -= 1
                    raise fake_server.Refusal("Grasshopper is solving; try again when it ends", solving=True)
                return super().gh_canvas__outline(a)
        fake = Busy(pace=PACE)
        fake.left = 2
        _, results, _, _ = self.go("--task", "rewire", calls=[benchmark.step("gh_canvas", "outline")], fake=fake)
        result = results["rewire"]
        self.assertEqual((1, 0, 2), (result["calls"], result["errors"], result["waits"]))

    def test_a_recompute_or_a_sweep_refused_while_solving_is_sent_again_until_it_is_answered(self):
        class Busy(Fake):
            left = 0

            def refuse(self):
                if self.left:
                    self.left -= 1
                    raise fake_server.Refusal("A solution is already running", solving=True)

            def gh_document__recompute(self, a):
                self.refuse()
                return super().gh_document__recompute(a)

            def gh_document__sweep(self, a):
                self.refuse()
                return super().gh_document__sweep(a)
        for name in ("rewire", "explore"):
            with self.subTest(name):
                _, calm, _, _ = self.go("--task", name)
                fake = Busy(pace=PACE)
                fake.left = 2
                code, results, text, _ = self.go("--task", name, fake=fake)
                self.assertEqual({**calm[name], "waits": 2, "received": results[name]["received"]}, results[name], text)
                self.assertEqual(0, code)

    def test_the_final_solve_waits_for_a_solve_that_is_running(self):
        class Busy(Fake):
            left = 2

            def gh_document__recompute(self, a):
                if self.left:
                    self.left -= 1
                    raise fake_server.Refusal("A solution is already running", solving=True)
                return super().gh_document__recompute(a)
        code, results, text, fake = self.go("--task", "explore", fake=Busy(pace=PACE))  # sends no recompute itself
        self.assertEqual((True, 0, 0), (results["explore"]["reached"], results["explore"]["waits"], fake.left), text)
        self.assertEqual(0, code)

    def test_a_call_refused_as_solving_to_the_end_is_an_error(self):
        class Stuck(Fake):
            def gh_document__sweep(self, a):
                raise fake_server.Refusal("A solution is already running", solving=True)
        with mock.patch.object(benchmark, "SOLVE_WAIT", 1):
            _, results, _, _ = self.go("--task", "explore", fake=Stuck(pace=PACE))
        result = results["explore"]
        self.assertEqual((1, 1, False), (result["calls"], result["errors"], result["reached"]))
        self.assertGreater(result["waits"], 0)
        self.assertGreater(result["sent"], 0)

    def test_a_solver_left_off_is_not_the_goal(self):
        build = next(one for one in benchmark.TASKS if one.name == "build")
        calls = [c for c in build.calls if (c["action"], c.get("enabled")) != ("solver", "true")]
        code, results, _, fake = self.go("--task", "build", calls=calls)
        self.assertEqual(["the solver was left off"], results["build"]["wrong"])
        self.assertEqual(1, code)
        self.assertTrue(fake.solver_on)

    def test_a_control_that_was_not_put_back_is_not_the_goal(self):
        _, results, _, _ = self.go("--task", "explore", fake=Fake(["sweep-keeps"], pace=PACE))
        self.assertEqual(["Count no longer holds 5"], results["explore"]["wrong"])

    def test_setting_the_control_by_hand_also_counts_and_costs_more(self):
        calls = []
        for value in (2, 4, 8, 5):
            calls += [benchmark.step("gh_canvas", "set", id="$count", value=str(value)),
                      benchmark.step("gh_inspect", "outputs", id="$numbers")]
        _, results, text, _ = self.go("--task", "explore", calls=calls)
        self.assertTrue(results["explore"]["reached"], text)
        self.assertEqual(8, results["explore"]["calls"])

    def test_what_a_batch_makes_is_one_call_and_is_removed(self):
        steps = [{"action": "add", "type": "Series", "x": 0, "y": 0}, {"action": "group_create", "name": "Row", "ids": []}]
        code, results, text, fake = self.go("--task", "rewire", calls=[benchmark.step("gh_canvas", "batch", steps=steps)])
        self.assertEqual((1, 0), (results["rewire"]["calls"], results["rewire"]["errors"]), text)
        self.assertEqual(["the circle's radius is not fed by Height alone"], results["rewire"]["wrong"])
        self.assertEqual(({}, {}), (fake.objects, fake.groups))
        self.assertNotIn("STOPPED", text)

    def test_a_name_whose_call_failed_stops_the_sequence_with_the_reason(self):
        calls = [benchmark.step("gh_canvas", "add", "circle", type="Circle", x=0, y=0),
                 benchmark.step("gh_canvas", "get", id="$circle")]
        _, results, _, _ = self.go("--task", "bad-name", calls=calls)
        self.assertIsNone(results["bad-name"]["reached"])
        self.assertIn("$circle has no id", results["bad-name"]["wrong"][0])
        self.assertEqual(1, results["bad-name"]["calls"])

    def test_a_sequence_it_may_not_send_is_refused_before_anything_is(self):
        refused = [
            [], {}, [{"tool": "gh_canvas"}],
            [benchmark.step("gh_document", "clear")], [benchmark.step("gh_document", "save", path="x.gh")],
            [benchmark.step("gh_document", "revert", name="x")], [benchmark.step("gh_canvas", "bake", id="$ring")],
            [benchmark.step("rhino_scene", "delete", ids=["x"])],
            [benchmark.step("gh_canvas", "add", "ring", type="Series", x=0, y=0)],
        ]
        for calls in refused:
            with self.subTest(calls):
                code, _, text, fake = self.go("--task", "rewire", calls=calls)
                self.assertEqual(2, code)
                self.assertIn("Not run", text)
                self.assertEqual([], fake.calls)

    def test_a_canvas_with_objects_is_refused(self):
        fake = Fake(pace=PACE)
        theirs = fake_server.Obj(fake.kind("Series"), 0, 0)
        fake.objects[theirs.id] = theirs
        code, _, text, _ = self.go(fake=fake)
        self.assertEqual(2, code)
        self.assertIn("is not empty", text)
        self.assertEqual([theirs.id], list(fake.objects))

    def test_only_known_names_are_replaced(self):
        ids, names = {"a": "ID"}, {"a", "b"}
        self.assertEqual({"x": ["ID", '["ID"]', '$"{a}" $other', 3]},
                         benchmark.fill({"x": ["$a", '["$a"]', '$"{a}" $other', 3]}, ids, names))
        with self.assertRaises(benchmark.Unclear):
            benchmark.fill("$b", ids, names)


if __name__ == "__main__":
    unittest.main()
