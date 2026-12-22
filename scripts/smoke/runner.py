"""Runs checks against a bridge: one failure never hides another, and what the run made is removed.

A check is a function taking a Context. It records failures with ctx.expect and keeps going, or
stops itself with ctx.need when what follows would be meaningless.
"""

import json
import os
import sys
import time
import traceback

from client import ProtocolError, TransportError

CHECKS = []

PASS, FAIL, SKIP, UNCLEAR, OBSERVED = "pass", "fail", "skipped", "inconclusive", "observed"

# auto: the script decides. eyes: a person answers one question. guided: a person presses a key and
# the script decides. probe: reports what happened and judges nothing.
KINDS = ("auto", "eyes", "guided", "probe")


class Check:
    def __init__(self, func, name, title, covers, kind, needs, issues):
        self.func, self.name, self.title, self.covers = func, name, title, tuple(covers)
        self.kind, self.needs, self.issues = kind, frozenset(needs), tuple(issues)


def check(name, title, covers=(), kind="auto", needs=(), issues=()):
    """Register a check. `needs`: 'empty' (a canvas that started empty), 'rhino' (a Rhino document
    the run may add to), 'fresh' (empty and never saved to a file)."""
    assert kind in KINDS

    def register(func):
        CHECKS.append(Check(func, name, title, covers, kind, needs, issues))
        return func
    return register


class StopCheck(Exception):
    """This check cannot go on; the next one can."""


class Unclear(Exception):
    """The check ran but its evidence decides nothing."""


class StopRun(Exception):
    """Nothing further may touch the document."""


class Context:
    """What one check sees: tool calls that are tracked for cleanup, and ways to record evidence."""

    def __init__(self, run):
        self.run = run
        self.client = run.client
        self.failures, self.notes = [], []
        self._row = 0

    # ---- evidence ----

    def expect(self, condition, message):
        if not condition:
            self.failures.append(message)
        return bool(condition)

    def need(self, condition, message):
        if not self.expect(condition, message):
            raise StopCheck()

    def ok(self, reply, what):
        """The call succeeded, or this check stops."""
        self.need(reply.ok, f"{what}: expected success, got {brief(reply)}")
        return reply

    def refused(self, reply, *fragments, what="the call"):
        """The tool refused, MCP flagged it, and the error says what it should."""
        if not self.expect(reply.get("success") is False, f"{what}: expected a refusal, got {brief(reply)}"):
            return reply
        self.expect(reply.is_error, f"{what}: refused, but the reply's isError is not true")
        for fragment in fragments:
            self.expect(fragment in reply.error, f"{what}: the error lacks {fragment!r}: {reply.error[:300]!r}")
        return reply

    def note(self, text):
        self.notes.append(text)

    # ---- calls ----

    def n(self, name):
        """A nickname no other object carries, and which cannot be read as a GUID prefix."""
        return f"SMK_{name}_{self.run.tag}"

    def call(self, tool, action=None, **arguments):
        return self.run.call(tool, action, **arguments)

    def canvas(self, action, **a):
        return self.call("gh_canvas", action, **a)

    def wire(self, action, **a):
        return self.call("gh_wire", action, **a)

    def script(self, action, **a):
        return self.call("gh_script", action, **a)

    def doc(self, action, **a):
        return self.call("gh_document", action, **a)

    def inspect(self, action, **a):
        return self.call("gh_inspect", action, **a)

    def scene(self, action, **a):
        return self.call("rhino_scene", action, **a)

    def render(self, action, **a):
        return self.call("rhino_render", action, **a)

    def add(self, type_, name=None, **settings):
        """Add an object in the next free slot; returns its id."""
        self._row += 1
        x, y = 200 * ((self._row - 1) % 6), 120 * ((self._row - 1) // 6)
        reply = self.canvas("add", type=type_, x=x, y=y, nickname=self.n(name) if name else None, **settings)
        return self.ok(reply, f"add {type_}")["id"]

    def connect(self, source, target, port="0", source_port="0"):
        reply = self.wire("connect", sourceId=source, sourceParam=source_port, targetId=target, targetParam=port)
        return self.ok(reply, f"connect to port {port}")

    def objects(self):
        return self.ok(self.canvas("list"), "list")["components"]

    def solve(self, timeout=60):
        """recompute, retried while the solve that every call's status refresh schedules is running."""
        deadline = time.monotonic() + 20
        while True:
            reply = self.doc("recompute", timeout=timeout)
            if reply.ok or not reply.get("solving") or time.monotonic() > deadline:
                return self.ok(reply, "recompute")
            self.sleep(0.2)

    def sleep(self, seconds):
        time.sleep(seconds * self.run.pace)

    def outputs(self, id_, name=None):
        """One output of an object (the first when unnamed), as gh_inspect outputs reports it."""
        found = self.ok(self.inspect("outputs", id=id_), "outputs")["outputs"]
        match = [o for o in found if name is None or o["name"] == name]
        self.need(match, f"no output {name!r}; there are {[o['name'] for o in found]}")
        return match[0]

    def ports(self, id_, side="inputs"):
        return self.ok(self.canvas("info", id=id_), "info")[side]

    def health_of(self, id_):
        """An object's status entry: {status, message}."""
        for entry in self.ok(self.inspect("status"), "status")["components"]:
            if entry["id"] == id_:
                return entry
        self.need(False, f"status does not list {id_}")

    # ---- the operator ----

    def ask(self, *look_at):
        """Show the scene's one question. Raises unless the answer is yes."""
        answer, comment = self.run.operator.ask(look_at)
        if comment:
            self.note(f"operator: {comment}")
        if answer == "skip":
            raise Unclear("the operator skipped the question")
        self.expect(answer == "yes", f"the operator answered no: {look_at[-1]}")

    def wait_for(self, instruction, reached, seconds=120):
        """Ask for a key press and watch for its effect, so nobody has to report it."""
        self.run.operator.tell(instruction)
        deadline = time.monotonic() + seconds * self.run.pace
        while time.monotonic() < deadline:
            if reached():
                return
            time.sleep(self.run.poll)
        raise Unclear(f"nothing changed within {seconds}s of being asked to: {instruction}")


def brief(reply):
    return json.dumps({k: v for k, v in reply.items() if k != "status"})[:400]


class Operator:
    """The person at Rhino, spoken to on stderr so stdout stays machine-readable."""

    present = True

    def tell(self, text):
        print(f"\n  >> {text}", file=sys.stderr, flush=True)

    def ask(self, lines):
        for line in lines:
            self.tell(line)
        while True:
            print("     [y]es, [n]o or [s]kip, then an optional comment: ", end="", file=sys.stderr, flush=True)
            line = sys.stdin.readline()
            if not line:
                return "skip", "no answer (end of input)"
            word, _, comment = line.strip().partition(" ")
            answer = {"y": "yes", "n": "no", "s": "skip"}.get(word[:1].lower())
            if answer:
                return answer, comment.strip()


class NoOperator:
    present = False


# Calls that cannot change a document, so they need no look at which document is focused.
READS = {
    "gh_canvas": {"find", "search", "list", "outline", "info", "bounds", "validate", "get", "group_list", "help"},
    "gh_wire": {"list", "validate", "help"},
    "gh_document": {"info", "snapshots", "help"},
    "gh_script": {"get", "info", "help"},
    "gh_inspect": None,
    "rhino_scene": {"objects", "bbox", "layers", "help"},
    "rhino_render": {"modes", "material_list", "light_list", "help"},
}


def is_read(tool, action, arguments):
    reads = READS.get(tool, set())
    if reads is None:
        return True
    if (tool, action) == ("gh_canvas", "modifier"):
        return not {"mapping", "simplify", "reverse"} & set(arguments)
    return action in reads


class Run:
    def __init__(self, client, operator, tag, workdir, log=None, poll=0.4, pace=1.0):
        self.client, self.operator, self.tag, self.workdir = client, operator, tag, workdir
        self.pace = pace  # below 1 only against the fake server, whose clock runs that much faster
        self.log = log or (lambda text: print(text, file=sys.stderr, flush=True))
        self.poll = poll
        self.canvas_ids, self.rhino_ids, self.light_ids = [], [], []
        self.layers, self.materials, self.snapshots = [], [], []
        self.solver_off = False
        self.document = None  # {id, name} of the focused document, once preflight has read it
        self.baseline = set()
        self.leftovers = []
        self.facts = {}

    # ---- calls ----

    def focused(self):
        """The focused document's {id, name}. The id comes from a heartbeat, so it is null for a
        moment after the server starts."""
        deadline = time.monotonic() + 10 * self.pace
        while True:
            document = self.client.call("gh_inspect", "connection")["grasshopper"]["document"]
            if document["id"] or time.monotonic() > deadline:
                return document
            time.sleep(self.poll)

    def guard(self):
        """Tools act on whichever tab is focused. If the operator moved to another definition, stop
        before the next change lands in it."""
        now = self.focused()
        if self.document and now["id"] != self.document["id"]:
            raise StopRun(f"the focused document changed from {self.document['name']!r} to {now['name']!r}; "
                          "nothing more was sent")

    def call(self, tool, action=None, **arguments):
        if not is_read(tool, action, arguments):
            self.guard()
        reply = self.client.call(tool, action, **arguments)
        # These three refuse at once while any solve runs, and every edit schedules a short one.
        deadline = time.monotonic() + 30
        while action in ("outline", "status", "tree") and reply.get("solving") and not reply.ok \
                and time.monotonic() < deadline:
            time.sleep(0.2 * self.pace)
            reply = self.client.call(tool, action, **arguments)
        self.track(tool, action, arguments, reply)
        return reply

    def track(self, tool, action, arguments, reply):
        """Remember what a call made. Read from the reply, so an object made by a call whose reply
        was lost shows up as a leftover rather than being guessed at."""
        if not reply.ok:
            return
        key = (tool, action)
        if key in {("gh_canvas", "add"), ("gh_canvas", "constant"), ("gh_canvas", "group_create")}:
            self.canvas_ids.append(reply["id"])
        elif key == ("gh_canvas", "bake"):
            self.rhino_ids += reply["objectIds"]
        elif key == ("gh_document", "snapshot"):
            self.snapshots.append(reply["name"])
        elif key == ("gh_document", "snapshot_delete"):
            self.snapshots = [s for s in self.snapshots if s != reply["deleted"]]
        elif key == ("gh_document", "solver"):
            self.solver_off = reply["solverEnabled"] is False
        elif key == ("rhino_scene", "place_image"):
            self.rhino_ids.append(reply["objectId"])
        elif key == ("rhino_render", "light_add"):
            self.light_ids.append(reply["id"])
        elif key == ("rhino_render", "material_create") and reply.get("created"):
            self.materials.append(reply["name"])
        elif key == ("rhino_scene", "layer_create") and reply.get("created"):
            self.layers.append(reply["fullPath"])

    # ---- cleanup ----

    def _try(self, what, action):
        try:
            return action()
        except (TransportError, ProtocolError, KeyError) as ex:
            self.leftovers.append(f"{what}: {ex}")
            return None

    def wait_idle(self, seconds=60):
        deadline = time.monotonic() + seconds * self.pace
        while time.monotonic() < deadline:
            if not self.client.call("gh_inspect", "connection")["grasshopper"]["solving"]:
                return True
            time.sleep(self.poll)
        return False

    def cleanup(self):
        """Remove what the finished check made, by id. Only ids this run created are ever deleted."""
        self._try("waiting for the solver", self.wait_idle)
        self.guard()
        call = self.client.call
        if self.solver_off:
            self._try("turning the solver back on", lambda: call("gh_document", "solver", enabled="true"))
            self.solver_off = False
        if self.canvas_ids:
            self._try("deleting canvas objects", self._clean_canvas)
        for name in list(self.snapshots):
            self._try(f"snapshot {name}", lambda n=name: call("gh_document", "snapshot_delete", name=n))
        for ids, tool, action in ((self.rhino_ids, "rhino_scene", "delete"),
                                  (self.light_ids, "rhino_render", "light_delete")):
            if ids:
                # An id a check already deleted comes back in notFound, which is what is wanted.
                self._try(f"{tool} {action}", lambda t=tool, a=action, i=ids: call(t, a, ids=i))
        for name in self.materials:
            self._try(f"material {name}", lambda n=name: call("rhino_render", "material_delete", name=n))
        for path in sorted(self.layers, key=lambda p: -p.count("::")):
            self._try(f"layer {path}", lambda p=path: self._clean_layer(p))
        self.canvas_ids, self.rhino_ids, self.light_ids = [], [], []
        self.layers, self.materials, self.snapshots = [], [], []

    def _clean_canvas(self):
        call = self.client.call
        mine = set(self.canvas_ids) - self.baseline
        present = {c["id"] for c in call("gh_canvas", "list")["components"]}
        present |= {g["id"] for g in call("gh_canvas", "group_list")["groups"]}
        doomed = sorted(mine & present)
        if not doomed:
            return
        reply = call("gh_canvas", "delete", ids=doomed)
        if not reply.ok:
            self.leftovers.append(f"canvas objects not deleted: {brief(reply)}")

    def _clean_layer(self, path):
        reply = self.client.call("rhino_scene", "layer_delete", name=path, deleteObjects="false")
        if not reply.ok and "not found" not in reply.error:
            self.leftovers.append(f"layer {path}: {reply.error}")

    def strays(self):
        """Objects on the canvas now that were neither there at the start nor removed. They are
        named and left alone: a person may have added them during the run."""
        try:
            self.guard()
            call = self.client.call
            now = {c["id"]: c["name"] for c in call("gh_canvas", "list")["components"]}
            now.update({g["id"]: f"group {g['name']}" for g in call("gh_canvas", "group_list")["groups"]})
        except (TransportError, ProtocolError, StopRun) as ex:
            return [f"could not look for strays: {ex}"]
        return [f"{name} {id_} (not there at the start)" for id_, name in now.items() if id_ not in self.baseline]

    # ---- checks ----

    def execute(self, one, granted):
        """Run one check and clean up after it; returns its result."""
        result = {"check": one.name, "title": one.title, "kind": one.kind,
                  "covers": list(one.covers), "issues": list(one.issues)}
        missing = one.needs - granted
        if missing:
            reasons = {"rhino": "the Rhino document already has objects (pass --allow-rhino-objects)",
                       "empty": "the canvas was not empty at the start",
                       "fresh": "the definition was not an empty, never-saved one"}
            return {**result, "status": SKIP, "detail": [reasons[m] for m in sorted(missing)], "seconds": 0}
        if one.kind in ("eyes", "guided") and not self.operator.present:
            return {**result, "status": SKIP, "detail": ["needs a person; run without --auto-only in a terminal"],
                    "seconds": 0}

        ctx = Context(self)
        start = time.monotonic()
        status = None
        stop = None
        try:
            one.func(ctx)
        except StopCheck:
            pass
        except Unclear as ex:
            ctx.note(str(ex))
            status = UNCLEAR
        except (StopRun, KeyboardInterrupt) as ex:
            stop = ex
            ctx.note(str(ex) or "interrupted")
            status = UNCLEAR
        except (TransportError, ProtocolError) as ex:
            ctx.failures.append(f"the call did not complete: {ex}")
        except Exception as ex:  # a check's own mistake, or a reply shape it did not expect
            where = traceback.extract_tb(ex.__traceback__)[-1]
            ctx.failures.append(f"{type(ex).__name__}: {ex} ({os.path.basename(where.filename)}:{where.lineno}): "
                                "either the reply's shape is not what the harness assumes, or the harness has a bug")
        if ctx.failures:
            status = UNCLEAR if one.kind == "probe" else FAIL
        elif status is None:
            status = OBSERVED if one.kind == "probe" else PASS

        if not isinstance(stop, StopRun):
            before = len(self.leftovers)
            try:
                self.cleanup()
            except StopRun as ex:
                stop = ex
            except (TransportError, ProtocolError) as ex:
                self.leftovers.append(f"after {one.name}: {ex}")
            for text in self.leftovers[before:]:
                ctx.note(f"not cleaned up: {text}")
        if isinstance(stop, StopRun):
            self.leftovers += [f"made by this run and not removed: {i}" for i in self.canvas_ids + self.rhino_ids]
        result.update(status=status, detail=ctx.failures + ctx.notes, seconds=round(time.monotonic() - start, 1))
        if stop:
            result["stopped"] = str(stop) or "interrupted by the operator"
        return result

    def run_all(self, checks, granted):
        results = []
        for index, one in enumerate(checks):
            self.log(f"[{index + 1}/{len(checks)}] {one.name}: {one.title}")
            result = self.execute(one, granted)
            results.append(result)
            self.log(f"        {result['status']}" + "".join(f"\n          - {d}" for d in result["detail"]))
            if result.get("stopped"):
                for later in checks[index + 1:]:
                    results.append({"check": later.name, "title": later.title, "kind": later.kind,
                                    "covers": list(later.covers), "issues": list(later.issues), "status": SKIP,
                                    "detail": [f"the run stopped earlier: {result['stopped']}"], "seconds": 0})
                break
        return results


class Refused(Exception):
    """Preflight found a reason not to run; nothing was changed."""


def preflight(run, allow_nonempty=False, allow_rhino_objects=False):
    """Read-only. Refuses, or returns what the run is allowed to assume."""
    document = run.focused()
    if not document["id"]:
        raise Refused("the bridge does not report a focused Grasshopper document; open the empty "
                      "definition that holds the Cordyceps component")
    info = run.client.call("gh_document", "info")
    if not info.ok:
        raise Refused(f"gh_document info failed: {info.error}")
    objects = run.client.call("gh_canvas", "list")["components"]
    groups = run.client.call("gh_canvas", "group_list")["groups"]
    empty = not info["objectCount"] and not objects and not groups
    if not empty and not allow_nonempty:
        raise Refused(f"the canvas of {info['displayName']!r} is not empty ({info['objectCount']} objects besides the "
                      "bridge). Open a new definition with only the Cordyceps component, or pass --allow-nonempty")
    if info["solutionsLocked"] or not info["solverEnabled"]:
        raise Refused("the solver is off or locked; turn it on in Grasshopper first")

    run.document = document
    run.baseline = {o["id"] for o in objects} | {g["id"] for g in groups}
    granted = set()
    if empty:
        granted.add("empty")
        if not info["filePath"]:
            granted.add("fresh")
    rhino = run.client.call("rhino_scene", "objects", limit=1)
    if rhino.ok and (rhino["count"] == 0 or allow_rhino_objects):
        granted.add("rhino")
    server = run.client.rpc("initialize", {})["result"]["serverInfo"]
    run.facts = {"server": f"{server['name']} {server['version']}", "document": info["displayName"],
                 "platform": sys.platform, "canvasStartedEmpty": empty}
    return granted
