#!/usr/bin/env python3
"""Replay a sequence of tool calls for a small task, and count what it cost and whether it got there.

    python3 scripts/smoke/benchmark.py                              every task, with its reference calls
    python3 scripts/smoke/benchmark.py --list                       the tasks, as you would give them to an agent
    python3 scripts/smoke/benchmark.py --task rewire --calls F.json  your own calls for one task

Like run.py, it needs an open, empty Grasshopper definition that holds the Cordyceps component, and it
removes what it makes. It runs calls; it does not run an agent. To measure an agent, or a change to the
guidance, give the agent a task's text, write down the calls it made, and replay them here.

F.json is a list of calls in order: {"tool": "gh_canvas", "action": "add", "type": "Series", "x": 0,
"y": 0, "as": "series"}. "as" names the id in that reply, and "$series" stands for it in any later
argument. A batch takes no "as": the "ref" of each of its steps names what that step made, in the same
way, when the ref is a word. A later batch may give a ref again, as a batch sent again after a refusal
does, and "$ref" then stands for what the latest one made. Each other name is given once in a sequence.
The objects a task starts with have names too; --list prints them. Actions are written in lower case, and a snapshot is given a name, so that what the run made can be
known and removed.

What is counted, for the sequence only (not for the setup, the final check or the cleanup):
  calls     sent, refused ones included
  errors    answered with success: false, or with a protocol error
  waits     refused only because Grasshopper was solving, and repeated until it was not. They depend on
            the machine, so they are in no other number here. A call still refused after a minute is an error
  sent, received   characters of arguments and of replies. Not tokens: that takes a model's tokenizer
"""

import argparse
import json
import os
import re
import sys
import time
import uuid

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from client import Client, ProtocolError, TransportError  # noqa: E402
from runner import CALL_FAILED, NoOperator, Refused, Run, StopRun, Unclear, brief, preflight  # noqa: E402

EXIT_OK, EXIT_FAILED, EXIT_REFUSED = 0, 1, 2
SOLVE_WAIT = 60  # seconds a call refused because of a solve is repeated for

# What a sequence may send. The rest can write files, empty or replace the definition, move the pin, or
# change the Rhino model, and none of the tasks need that.
ALLOWED = {
    "gh_canvas": None,
    "gh_wire": None,
    "gh_script": None,
    "gh_inspect": None,
    "gh_document": {"info", "solver", "recompute", "sweep", "snapshot", "snapshots", "snapshot_delete", "help"},
}
REFUSED = {("gh_canvas", "bake")}
NAME = re.compile(r"\$([A-Za-z_]\w*)")
# The server reads an action in any case, and the checks above and Run's record of what a call made
# compare it exactly: 'Bake' would pass both, and what it made would be nobody's.
ACTION = re.compile(r"[a-z_]+")
HTTP_MARGIN = 30  # seconds a reply may take beyond the solve the call waits for

TASKS = []


class Task:
    def __init__(self, goal, name, text, setup, calls):
        self.goal, self.name, self.text, self.setup, self.calls = goal, name, text, setup, calls


def task(name, text, setup=(), calls=()):
    """Register a task. `setup` builds what it starts from, `calls` is the reference sequence, and the
    function says what is wrong with the final state: a list, empty when the task was done."""
    def register(goal):
        TASKS.append(Task(goal, name, text, list(setup), list(calls)))
        return goal
    return register


def step(tool, action, _as=None, **arguments):
    return {"tool": tool, "action": action, **arguments, **({"as": _as} if _as else {})}


def slider(name, value, y, high=20):
    return step("gh_canvas", "add", name, type="Number Slider", nickname=name.capitalize(), x=0, y=y, min=0, max=high,
                value=value, decimals=0)


def wire(source, target, port):
    return {"sourceId": source, "sourceParam": "0", "targetId": target, "targetParam": port}


class BadSequence(Exception):
    """The sequence cannot be replayed; nothing was sent."""


def check_sequence(calls, known):
    """Refuse a sequence that is malformed, or names something it may not send or never named."""
    if not isinstance(calls, list) or not calls:
        raise BadSequence("the calls must be a JSON list with at least one call")
    names, refs = set(known), set()
    for index, call in enumerate(calls):
        where = f"call {index}"
        if not isinstance(call, dict) or not all(isinstance(call.get(key), str) for key in ("tool", "action")):
            raise BadSequence(f"{where} must be an object with a 'tool' and an 'action'")
        tool, action, name = call["tool"], call["action"], call.get("as")
        if not ACTION.fullmatch(action):
            raise BadSequence(f"{where}: write the action '{action}' in lower case, as the tool's help names it")
        if tool not in ALLOWED or (tool, action) in REFUSED or ALLOWED[tool] is not None and action not in ALLOWED[tool]:
            raise BadSequence(f"{where}: {tool} {action} is not sent by the benchmark")
        if (tool, action) == ("gh_document", "snapshot") and not isinstance(call.get("name"), str):
            raise BadSequence(f"{where}: give the snapshot a name, so that the benchmark can remove it")
        if (tool, action) == ("gh_canvas", "batch"):
            if name is not None:
                raise BadSequence(f"{where}: a batch takes no 'as'; the 'ref' of each step names what it makes")
            # A ref belongs to its batch, so a later batch may use it again, as one sent again after a
            # refusal does. A ref that is not a word cannot be written as $ref, and names nothing.
            for number, ref in batch_refs(call.get("steps")):
                if isinstance(ref, str) and NAME.fullmatch(f"${ref}"):
                    if ref in names and ref not in refs:
                        raise BadSequence(f"{where}: step {number}'s ref '{ref}' is already the name of something else")
                    refs.add(ref)
                    names.add(ref)
        elif name is not None:
            if not isinstance(name, str) or not NAME.fullmatch(f"${name}"):
                raise BadSequence(f"{where}: 'as' must be a word")
            if name in names:
                raise BadSequence(f"{where}: the name '{name}' is already taken")
            names.add(name)
    return names


def batch_refs(steps):
    """(step, ref) for each step of a batch that gives a ref. Steps the server cannot read name nothing:
    the server refuses them."""
    if isinstance(steps, str):
        try:
            steps = json.loads(steps)
        except ValueError:
            return []
    if not isinstance(steps, list):
        return []
    return [(number, step["ref"]) for number, step in enumerate(steps) if isinstance(step, dict) and "ref" in step]


def http_timeout_for(arguments, least):
    """Seconds to wait for the reply to a call that may itself wait `timeout` seconds for a solve."""
    try:
        wait = float(arguments.get("timeout") or 0)
    except (TypeError, ValueError):
        return least
    return max(least, wait + HTTP_MARGIN) if 0 < wait < 3600 else least


def fill(value, ids, names):
    """`value` with every $name replaced by its id. Other text after a $ is left as it is."""
    if isinstance(value, dict):
        return {key: fill(item, ids, names) for key, item in value.items()}
    if isinstance(value, list):
        return [fill(item, ids, names) for item in value]
    if not isinstance(value, str):
        return value

    def swap(match):
        name = match.group(1)
        if name in names and name not in ids:
            raise Unclear(f"${name} has no id: the call that names it comes later, or failed")
        return ids.get(name, match.group(0))
    return NAME.sub(swap, value)


def refused_as_solving(reply):
    return bool(reply.get("solving")) and not reply.ok


class Meter:
    """The client, counting the calls of the step being replayed and not the ones Run adds around it to
    keep a run safe."""

    def __init__(self, client):
        self._client = client
        self._step = None
        self.replies = []
        self.reset()

    def __getattr__(self, name):
        return getattr(self._client, name)

    def reset(self):
        self.calls = self.errors = self.waits = self.sent = self.received = 0
        self.replies = []

    def replay(self, run, tool, action, arguments):
        self._step = (tool, action, arguments)
        try:
            return run.call(tool, action, **arguments)
        finally:
            self._step = None

    def call(self, tool, action=None, http_timeout=None, **arguments):
        if (tool, action, arguments) != self._step:
            return self._client.call(tool, action, http_timeout=http_timeout, **arguments)
        http_timeout = http_timeout or http_timeout_for(arguments, self._client.timeout)
        try:
            reply = self._client.call(tool, action, http_timeout=http_timeout, **arguments)
        except (ProtocolError, TransportError) as ex:
            self.count(action, arguments, error=isinstance(ex, ProtocolError))
            raise
        if refused_as_solving(reply):
            self.waits += 1
        else:
            self.answered(action, arguments, reply)
        return reply

    def count(self, action, arguments, error):
        self.calls += 1
        self.errors += error
        self.sent += len(json.dumps({"action": action, **arguments}, ensure_ascii=False))

    def answered(self, action, arguments, reply):
        self.count(action, arguments, error=not reply.ok and "success" in reply)  # help is plain text
        self.received += len(reply.raw)
        self.replies.append(reply)

    def gave_up(self, action, arguments, reply):
        """The last refusal of a call that was refused as solving until the deadline: an error, not a wait."""
        self.waits -= 1
        self.answered(action, arguments, reply)

    def counts(self):
        return {"calls": self.calls, "errors": self.errors, "waits": self.waits, "sent": self.sent, "received": self.received}


class Look:
    """What a goal may ask about the canvas, and the replies the sequence got."""

    def __init__(self, run, ids, replies):
        self.run, self.ids, self.replies = run, ids, replies

    def ask(self, tool, action, **arguments):
        reply = self.run.call(tool, action, **arguments)
        if not reply.ok:
            raise Unclear(f"could not read the final state: {tool} {action} answered {brief(reply)}")
        return reply

    def objects(self, name=None):
        found = self.ask("gh_canvas", "list")["components"]
        return [o for o in found if name in (None, o["name"])]

    def components(self, name):
        return [o for o in self.objects(name) if o["role"] == "component"]

    def value(self, id_):
        return float(self.ask("gh_canvas", "get", id=id_)["value"])

    def items(self, id_):
        """The number of items on the object's first output."""
        outputs = self.ask("gh_inspect", "outputs", id=id_)["outputs"]
        return outputs[0]["count"] if outputs else 0

    def sources(self, id_, port):
        """The ids wired into one input."""
        found = self.ask("gh_wire", "list", id=id_)["connections"]
        return [w["source"]["componentId"] for w in found
                if w["target"]["componentId"] == id_ and w["target"]["param"] == port]

    def counts_shown(self, id_):
        """Every item count of the object that a reply to the sequence showed."""
        found = set()

        def walk(node):
            if isinstance(node, dict):
                if node.get("id") == id_:
                    found.update(o["count"] for o in node.get("outputs") or [] if isinstance(o, dict) and "count" in o)
                    found.update([node["items"]] if isinstance(node.get("items"), int) else [])
                for item in node.values():
                    walk(item)
            elif isinstance(node, list):
                for item in node:
                    walk(item)
        walk(self.replies)
        return found


# ---- the tasks ----

@task("build", "Make a row of points along X. One slider sets how many there are (5) and another the space between them "
               "(3). Put what you made in a group.",
      calls=[  # as gh://docs/best-practices builds: one batch that waits for its solve, then the item count
          step("gh_canvas", "batch", timeout=30, steps=[
              {"action": "add", "type": "Number Slider", "x": 0, "y": 0, "min": 0, "max": 20, "value": 5, "decimals": 0, "ref": "count"},
              {"action": "add", "type": "Number Slider", "x": 0, "y": 70, "min": 0, "max": 20, "value": 3, "decimals": 0, "ref": "space"},
              {"action": "add", "type": "Series", "x": 300, "y": 0, "ref": "series"},
              {"action": "add", "type": "Construct Point", "x": 450, "y": 0, "ref": "points"},
              {"action": "connect", "from": "space", "to": "series.Step"},
              {"action": "connect", "from": "count", "to": "series.Count"},
              {"action": "connect", "from": "series", "to": "points.X coordinate"},
              {"action": "group_create", "name": "Row of points", "ids": ["count", "space", "series", "points"]},
          ]),
          step("gh_inspect", "tree", id="$points"),
      ])
def build(look):
    wrong = []
    points = look.components("Construct Point")
    if [look.items(o["id"]) for o in points] != [5]:
        wrong.append("there is not exactly one Construct Point, giving 5 points")
    used = {look.value(o["id"]) for o in look.objects("Number Slider") if o["recipientCount"]}
    if not {5.0, 3.0} <= used:
        wrong.append(f"no wired sliders hold 5 and 3; the wired ones hold {sorted(used)}")
    if not look.ask("gh_canvas", "group_list")["groups"]:
        wrong.append("there is no group")
    return wrong


@task("rewire", "The radius of the circle comes from the slider Width. Take it from the slider Height instead.",
      setup=[slider("width", 4, 0), slider("height", 9, 70),
             step("gh_canvas", "add", "ring", type="Curve/Circle", nickname="Ring", x=300, y=0),
             step("gh_wire", "connect", **wire("$width", "$ring", "Radius"))],
      calls=[
          step("gh_canvas", "outline"),
          step("gh_wire", "disconnect", **wire("$width", "$ring", "Radius")),
          step("gh_wire", "connect", **wire("$height", "$ring", "Radius")),
          step("gh_document", "recompute"),
      ])
def rewire(look):
    return [] if look.sources(look.ids["ring"], "Radius") == [look.ids["height"]] \
        else ["the circle's radius is not fed by Height alone"]


@task("explore", "How many numbers does Numbers give when the slider Count is 2, 4 and 8? Leave Count as you found it.",
      setup=[slider("count", 5, 0),
             step("gh_canvas", "add", "numbers", type="Series", nickname="Numbers", x=300, y=0),
             step("gh_wire", "connect", **wire("$count", "$numbers", "Count"))],
      calls=[step("gh_document", "sweep", control="$count", values=[2, 4, 8], read=["$numbers"])])
def explore(look):
    wrong = []
    missing = {2, 4, 8} - look.counts_shown(look.ids["numbers"])
    if missing:
        wrong.append(f"no reply showed Numbers giving {', '.join(map(str, sorted(missing)))} items")
    if look.value(look.ids["count"]) != 5:
        wrong.append("Count no longer holds 5")
    return wrong


# The reference meets the refusal an agent is likely to: a component and a parameter are both called Circle.
@task("bad-name", "Add a circle, and take its radius from the slider Radius.",
      setup=[slider("radius", 4, 0)],
      calls=[
          step("gh_canvas", "add", type="Circle", x=300, y=0),
          step("gh_canvas", "add", "circle", type="Curve/Circle", x=300, y=0),
          step("gh_wire", "connect", **wire("$radius", "$circle", "Radius")),
          step("gh_document", "recompute"),
      ])
def bad_name(look):
    circles = look.components("Circle")
    if len(look.objects("Circle")) != 1 or len(circles) != 1:
        return ["there is not exactly one circle component"]
    return [] if look.sources(circles[0]["id"], "Radius") == [look.ids["radius"]] else ["its radius is not fed by Radius alone"]


# The reference names one port wrongly, so half of its list is done and only the other half is sent again.
@task("half-done", "Wire the sliders First and Second into the inputs A and B of Sum.",
      setup=[slider("first", 1, 0), slider("second", 2, 70),
             step("gh_canvas", "add", "sum", type="Addition", nickname="Sum", x=300, y=0)],
      calls=[
          step("gh_wire", "connect", connections=[wire("$first", "$sum", "A"), wire("$second", "$sum", "Second")]),
          step("gh_wire", "connect", connections=[wire("$second", "$sum", "B")]),
          step("gh_document", "recompute"),
      ])
def half_done(look):
    return [f"input {port} is not fed by {name.capitalize()} alone" for port, name in (("A", "first"), ("B", "second"))
            if look.sources(look.ids["sum"], port) != [look.ids[name]]]


@task("repair", "Shift has a warning and gives nothing. Find out why, and make it move every point of Row.",
      setup=[slider("count", 4, 0),
             step("gh_canvas", "add", "series", type="Series", x=200, y=0),
             step("gh_canvas", "add", "row", type="Construct Point", nickname="Row", x=350, y=0),
             step("gh_canvas", "add", "shift", type="Move", nickname="Shift", x=500, y=0),
             step("gh_wire", "connect", connections=[wire("$count", "$series", "Count"), wire("$series", "$row", "X coordinate")])],
      calls=[
          step("gh_inspect", "status"),
          step("gh_inspect", "tree", id="$shift", side="input"),
          step("gh_wire", "connect", **wire("$row", "$shift", "Geometry")),
          step("gh_document", "recompute"),
          step("gh_inspect", "tree", id="$shift"),
      ])
def repair(look):
    wrong = [] if look.sources(look.ids["shift"], "Geometry") == [look.ids["row"]] else ["Shift's geometry is not fed by Row alone"]
    if look.items(look.ids["shift"]) != 4:
        wrong.append("Shift does not give 4 items")
    return wrong


# ---- running ----

def until_answered(run, ask):
    """The reply to `ask()`, repeated while it is refused because of a solve. Every call schedules a short
    one, and a recompute or a sweep is refused while any runs."""
    deadline = time.monotonic() + SOLVE_WAIT * run.pace
    reply = ask()
    while refused_as_solving(reply) and time.monotonic() < deadline:
        time.sleep(0.2 * run.pace)
        reply = ask()
    return reply


def send(run, call, ids, names):
    """One call of a setup or a sequence; keeps the id it names."""
    arguments = {key: fill(value, ids, names) for key, value in call.items() if key not in ("tool", "action", "as")}
    reply = until_answered(run, lambda: run.client.replay(run, call["tool"], call["action"], arguments))
    if refused_as_solving(reply):
        run.client.gave_up(call["action"], arguments, reply)
    if (call["tool"], call["action"]) == ("gh_canvas", "batch") and reply.ok:
        for entry in reply["results"]:  # Run does not know batch, and would leave what it made
            if entry.get("action") in ("add", "group_create"):
                run.own(entry["id"])
            if entry.get("ref") in names and isinstance(entry.get("id"), str):
                ids[entry["ref"]] = entry["id"]
    if call.get("as") and reply.ok and isinstance(reply.get("id"), str):
        ids[call["as"]] = reply["id"]
    return reply


def final_state(run, one, ids, replies):
    """What is wrong with the canvas the sequence left behind."""
    look = Look(run, ids, replies)
    if not look.ask("gh_document", "info")["solverEnabled"]:
        return ["the solver was left off"]
    reply = until_answered(run, lambda: run.call("gh_document", "recompute"))
    solve = reply.get("solve") or {}
    if solve.get("state") != "completed":
        raise Unclear(f"the final solve did not complete: {solve or brief(reply)}")
    left = [f"the canvas has {solve[kind]} {kind}" for kind in ("errors", "warnings") if solve.get(kind)]
    return left + one.goal(look)


def clean_up_before_leaving(run):
    """Remove what was made, as far as it can be, when a task ends early. After Ctrl+C, what stays is
    printed as left behind when the run ends; a stopped run does not try again."""
    try:
        run.cleanup()
    except (StopRun, *CALL_FAILED):
        pass


def play(run, one, calls):
    """Set up, replay, look, clean up. Returns the result; raises StopRun when the run cannot go on."""
    meter = run.client
    ids = {}
    result = {"task": one.name, "reached": None, "wrong": [], "failedCalls": []}
    try:
        names = check_sequence(calls, {call["as"] for call in one.setup if "as" in call})
        for call in one.setup:
            reply = send(run, call, ids, names)
            if not reply.ok:
                raise Unclear(f"the setup failed: {brief(reply)}")
        run.wait_idle()
        meter.reset()
        try:
            for index, call in enumerate(calls):
                try:
                    reply = send(run, call, ids, names)
                except ProtocolError as ex:
                    result["failedCalls"].append({"call": index, "error": str(ex)})
                    continue
                if not reply.ok and "success" in reply:
                    result["failedCalls"].append({"call": index, "error": reply.error})
        finally:
            result.update(meter.counts())
            replies = meter.replies
        run.wait_idle()
        result["wrong"] = final_state(run, one, ids, replies)
        result["reached"] = not result["wrong"]
    except Unclear as ex:
        result["wrong"] = [str(ex)]
    except TransportError as ex:
        raise StopRun(f"a call got no proper answer during {one.name}, and may have run: {ex}") from ex
    except (ProtocolError, LookupError, TypeError, ValueError) as ex:
        result["wrong"] = [f"a reply was not what the benchmark expects ({type(ex).__name__}: {ex})"]
    except StopRun:
        raise
    except BaseException:  # prawduct:allow prawduct/broad-except -- re-raised: Ctrl+C, or the benchmark's own fault, first removes what the task made
        clean_up_before_leaving(run)
        raise
    try:
        problems = run.cleanup()
        extra = set(run.on_canvas()) - run.baseline
    except CALL_FAILED as ex:
        raise StopRun(f"could not clean up after {one.name}: {ex}") from ex
    if problems or extra:  # the next task counts what is on the canvas
        raise StopRun(f"the canvas is not empty again after {one.name}: {'; '.join(problems) or f'{len(extra)} objects remain'}")
    return result


def describe():
    for one in TASKS:
        starts = ", ".join(f"${c['as']}" for c in one.setup if "as" in c)
        print(f"{one.name}\n  {one.text}\n  starts with: {starts or 'an empty canvas'}\n")


def table(results):
    lines = [f"{'task':<12}{'reached':<9}{'calls':>6}{'errors':>8}{'waits':>7}{'sent':>8}{'received':>10}"]
    for r in results:
        reached = {True: "yes", False: "no", None: "unknown"}[r["reached"]]
        lines.append(f"{r['task']:<12}{reached:<9}" + "".join(
            f"{r.get(key, '-'):>{width}}" for key, width in (("calls", 6), ("errors", 8), ("waits", 7), ("sent", 8), ("received", 10))))
        lines += [f"    {text}" for text in r["wrong"]]
    return "\n".join(lines)


def parse(argv):
    parser = argparse.ArgumentParser(description="Replay tool calls for small tasks and count what they cost.",
                                     epilog="See the top of this file for the format of a calls file and what is counted.")
    parser.add_argument("--port", type=int, default=26929, help="the bridge's port (default 26929)")
    parser.add_argument("--task", metavar="NAME", action="append", help="only this task; repeatable")
    parser.add_argument("--calls", metavar="FILE", help="replay the calls in FILE instead of the reference; needs one --task")
    parser.add_argument("--json", metavar="FILE", help="also write the results to FILE")
    parser.add_argument("--list", action="store_true", help="print the tasks and exit")
    return parser.parse_args(argv)


def main(argv=None, pace=1.0):
    options = parse(argv)
    if options.list:
        describe()
        return EXIT_OK
    unknown = set(options.task or []) - {one.name for one in TASKS}
    chosen = [one for one in TASKS if not options.task or one.name in options.task]
    own = None
    try:
        if unknown:
            raise BadSequence(f"no task named {', '.join(sorted(unknown))}; see --list")
        if options.calls:
            if len(chosen) != 1:
                raise BadSequence("--calls needs exactly one --task")
            with open(options.calls, encoding="utf-8") as file:
                own = json.load(file)
            check_sequence(own, {call["as"] for call in chosen[0].setup if "as" in call})
        if options.json:
            open(options.json, "w", encoding="utf-8").close()  # better now than after the run
    except (BadSequence, OSError, ValueError) as ex:
        print(f"Not run: {ex}", file=sys.stderr)
        return EXIT_REFUSED

    run = Run(Meter(Client(options.port)), NoOperator(), uuid.uuid4().hex[:6], None, poll=0.4 * pace, pace=pace)
    try:
        preflight(run)
    except (Refused, StopRun, *CALL_FAILED) as ex:
        print(f"Not run: {ex}", file=sys.stderr)
        return EXIT_REFUSED

    results, stopped = [], None
    for one in chosen:
        try:
            results.append(play(run, one, own or one.calls))
        except (StopRun, KeyboardInterrupt) as ex:
            stopped = str(ex) or "interrupted"
            break
    run.finish(bool(stopped))
    leftovers = run.leftovers + run.strays()
    print(table(results))
    for text in ([f"STOPPED: {stopped}"] if stopped else []) + [f"left behind: {text}" for text in leftovers]:
        print(text)
    if options.json:
        with open(options.json, "w", encoding="utf-8") as file:
            json.dump({"server": run.facts, "calls": options.calls or "reference", "results": results, "stopped": stopped,
                       "leftovers": leftovers}, file, indent=2)
            file.write("\n")
    return EXIT_OK if not stopped and not leftovers and all(r["reached"] for r in results) else EXIT_FAILED


if __name__ == "__main__":
    sys.exit(main())
