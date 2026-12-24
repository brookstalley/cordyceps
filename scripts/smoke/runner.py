"""Runs checks against a bridge: one failure never hides another, and what the run made is removed.

A check is a function taking a Context. It records failures with ctx.expect and keeps going, or
stops itself with ctx.need when what follows would be meaningless. A check that covers several queue
steps says with ctx.at which one the next expectations decide, so each step is reported on its own
evidence.
"""

import json
import os
import sys
import time
import traceback

from client import ProtocolError, TransportError

CHECKS = []

PASS, FAIL, SKIP, UNCLEAR, OBSERVED = "pass", "fail", "skipped", "inconclusive", "observed"
LOOK = "needs a look"  # nothing failed, but the evidence has to be judged by a person
NOT_RUN = "not run"    # the run stopped before this check

# What a check's evidence says about one queue step it covers.
STEP_PASSED, STEP_FAILED, STEP_OBSERVED = "passed", "failed", "observed"
STEP_LOOK, STEP_OPEN, STEP_NOT_RUN = LOOK, "undetermined", NOT_RUN

# auto: the script decides. eyes: a person answers one question. guided: a person presses a key and
# the script decides. probe: reports what happened and judges nothing.
KINDS = ("auto", "eyes", "guided", "probe")


class Check:
    def __init__(self, func, name, title, covers, kind, needs, issues):
        self.func, self.name, self.title, self.covers = func, name, title, tuple(covers)
        self.kind, self.needs, self.issues = kind, frozenset(needs), tuple(issues)


def check(name, title, covers=(), kind="auto", needs=(), issues=()):
    """Register a check. `needs`: 'empty' (a canvas that started empty), 'fresh' (empty and never
    saved to a file), 'rhino' (a Rhino document the run may add to), 'rhino-empty' (one that started
    with no objects)."""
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


class Evidence:
    """What a check has recorded about one step."""

    def __init__(self):
        self.count, self.finished = 0, False
        self.failed, self.open, self.look = [], [], []

    def outcome(self, not_reached, probe):
        if self.failed:
            return {"state": STEP_OPEN if probe else STEP_FAILED, "why": self.failed}
        if self.open:
            return {"state": STEP_OPEN, "why": self.open}
        if self.look:
            return {"state": STEP_LOOK, "why": self.look}
        if self.finished and self.count:
            return {"state": STEP_OBSERVED if probe else STEP_PASSED, "why": []}
        if self.count:
            return {"state": STEP_OPEN, "why": [f"only part of it was done: {not_reached}"]}
        return {"state": STEP_NOT_RUN, "why": [f"the check did not reach it: {not_reached}"]}


# A call with no usable answer: none arrived, it was not MCP, or it lacks the fields read from it.
CALL_FAILED = (TransportError, ProtocolError, LookupError, TypeError, AttributeError, ValueError)


class Context:
    """What one check sees: tool calls that are tracked for cleanup, and ways to record evidence."""

    def __init__(self, run, covers=()):
        self.run = run
        self.client = run.client
        self.failures, self.notes, self.known = [], [], []
        self.looks, self.undetermined = False, False
        self._row = 0
        self.steps = {key: Evidence() for key in covers}
        # A check of one step needs no ctx.at: everything it does is about that step.
        self._now, self._more = tuple(covers) if len(covers) == 1 else (), False

    # ---- evidence ----

    def at(self, *keys, more=False):
        """The expectations from here to the next `at` decide these steps, and no others. With
        several, a failure cannot be pinned on one, so it leaves them all undetermined. A step is
        finished when it is left, unless `more` says the check comes back to it."""
        for key in self._now:
            if key not in keys and not self._more:
                self.steps[key].finished = True
        for key in keys:
            if self.steps[key].finished:
                raise ValueError(f"step {key} was already finished; its earlier part needs more=True")
        self._now, self._more = keys, more

    def expect(self, condition, message):
        for key in self._now:
            self.steps[key].count += 1
        if not condition:
            self.failures.append(message)
            for key in self._now:
                if len(self._now) == 1:
                    self.steps[key].failed.append(message)
                else:
                    self.steps[key].open.append(f"the check failed on something this step shares with others: {message}")
        return bool(condition)

    def differs(self, condition, message, step):
        """An expectation the queue step states and the host was seen not to meet, where reading the
        product says the step is right. It fails like any other, and the run lists it apart as a
        known product difference, so it is neither hidden nor taken for a harness mistake. `step`
        quotes what the queue says should happen. When the host meets it, the note says the
        difference is gone, so the mark can be taken off."""
        if condition:
            self.notes.append(f"the known product difference is gone, so its mark can come off: {message}")
            return self.expect(True, message)
        self.known.append({"what": message, "step": step, "covers": list(self._now)})
        return self.expect(False, f"KNOWN PRODUCT DIFFERENCE: {message} (the queue step says: {step})")

    def look(self, text):
        """The step is not settled by this run: a person must judge what is described."""
        self.looks = True
        self.notes.append(f"NEEDS A LOOK: {text}")
        for key in self._now:
            self.steps[key].look.append(text)

    def unsure(self, text):
        """The step's evidence decides nothing, and the check goes on."""
        self.undetermined = True
        self.notes.append(f"undetermined: {text}")
        for key in self._now:
            self.steps[key].open.append(text)

    def outcomes(self, ended, probe=False):
        """{step: {state, why}}. `ended`: the check ran to its last line."""
        if ended:
            self.at()
        why = (self.failures + self.notes + ["the check ended before it"])[0]
        return {key: found.outcome(why, probe) for key, found in self.steps.items()}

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

    def settle(self):
        """Wait for the solve an edit scheduled. recompute expires every object, so only this can
        show that the edit itself reached the objects it touched."""
        self.sleep(1)
        self.need(self.run.wait_idle(), "the solve an edit scheduled did not end")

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
        self.made = set()  # every canvas id this run created, kept after cleanup
        self.rhino_was_empty = False
        self.marker = None  # the layer that identifies the Rhino model, while it is there
        self.leftovers = []
        self.facts = {}

    # ---- calls ----

    def focused(self):
        """The focused document's {id, name}. The id comes from a heartbeat, so it is null for a
        moment after the server starts. A dialog holds Rhino's UI, and every call after it would
        wait 30 s and be refused, so one that stays open ends the run."""
        start = time.monotonic()
        while True:
            reply = self.client.call("gh_inspect", "connection")
            document, dialog = reply["grasshopper"]["document"], reply["rhino"]["modal_inferred"]
            waited = time.monotonic() - start
            if dialog and waited > 30 * self.pace:
                raise StopRun("Rhino seems to have a dialog open; close it and run again")
            if not dialog and (document["id"] or waited > 10 * self.pace):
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
            if tool.startswith("rhino_") or (tool, action) == ("gh_canvas", "bake"):
                self.guard_model()
        # Remembered before sending: if the reply is lost, the change may still have been made.
        if (tool, action) == ("gh_document", "solver") and arguments.get("enabled") == "false":
            self.solver_off = True
        elif (tool, action) == ("gh_document", "snapshot"):
            self.snapshots.append(arguments["name"])
        claim = self.picture_material(arguments) if (tool, action) == ("rhino_scene", "place_image") else None
        try:
            reply = self.client.call(tool, action, **arguments)
        finally:
            if claim:
                claim()
        # These three refuse at once while any solve runs, and every edit schedules a short one.
        deadline = time.monotonic() + 30
        while action in ("outline", "status", "tree") and reply.get("solving") and not reply.ok \
                and time.monotonic() < deadline:
            time.sleep(0.2 * self.pace)
            reply = self.client.call(tool, action, **arguments)
        if not reply.ok and reply.error.startswith("Rhino did not start this call within"):
            raise StopRun(f"Rhino did not start a call in time, so every call after it would wait too: {reply.error}")
        self.track(tool, action, arguments, reply)
        return reply

    def picture_material(self, arguments):
        """Rhino gives each picture a render material named after its file, and the reply does not name
        it. So the materials are listed before and after, and a new one named after this file is the
        run's to remove, if the file's name carries the run's tag. Read from the model, not guessed:
        one that appears under another name is not claimed. Returns what to call once the picture has
        been asked for; a listing that fails claims nothing and never stops the picture being placed."""
        stem = os.path.splitext(os.path.basename(arguments["path"]))[0].lower()
        if self.tag.lower() not in stem:
            return None

        def materials():
            return {m["name"] for m in self.client.call("rhino_render", "material_list")["materials"]}
        try:
            before = materials()
        except CALL_FAILED:
            return None  # no listing to compare with: nothing is claimed that was not seen

        def claim():
            try:
                self.materials += sorted(n for n in materials() - before if n.lower().startswith(stem) and n not in self.materials)
            except CALL_FAILED:
                pass  # as above
        return claim

    def guard_model(self):
        """Rhino tools act on whichever model is active, and no reply names it. So the first change
        adds an empty layer with this run's tag, and nothing is changed or removed in a model that
        lacks it: an id "not found" there would not mean the object is gone."""
        if self.marker is None:
            if self.rhino_was_empty and rhino_contents(self.client):
                raise Unclear("the Rhino model is no longer the empty one it was at the start, so nothing was added to it")
            self.marker = f"SMK_model_{self.tag}"
            reply = self.client.call("rhino_scene", "layer_create", name=self.marker)
            if not reply.ok:
                self.marker = None
                raise Unclear(f"could not mark the Rhino model: {brief(reply)}")
        elif self.marker not in {entry["fullPath"] for entry in self.client.call("rhino_scene", "layers")["layers"]}:
            raise StopRun(f"the active Rhino model lacks this run's layer {self.marker}, so it is another model; "
                          "nothing more was sent")

    def need_sole_model_owner(self, what):
        """Call right before a command that acts on whatever the model's last change was."""
        self.guard()
        self.guard_model()
        theirs = [text for id_, text in rhino_contents(self.client).items() if id_ not in self.rhino_ids + self.light_ids]
        if theirs:
            raise Unclear(f"{what} was not sent: the model holds objects this run did not make: {', '.join(theirs)}")

    def track(self, tool, action, arguments, reply):
        """Remember what a call made. Read from the reply, so an object made by a call whose reply
        was lost shows up as a leftover rather than being guessed at."""
        key = (tool, action)
        if key == ("gh_document", "solver") and "solverEnabled" in reply:
            self.solver_off = reply["solverEnabled"] is False
        if not reply.ok:
            return
        if key in {("gh_canvas", "add"), ("gh_canvas", "constant"), ("gh_canvas", "group_create")}:
            self.own(reply["id"])
        elif key == ("gh_canvas", "bake"):
            self.rhino_ids += reply["objectIds"]
            # A bake onto a path that is not there makes each missing layer of it. Those named for this run are its own.
            parts = (reply.get("layer") or "").split("::")
            for depth in range(1, len(parts) + 1):
                path = "::".join(parts[:depth])
                if parts[depth - 1].startswith("SMK_") and parts[depth - 1].endswith(f"_{self.tag}") and path not in self.layers + [self.marker]:
                    self.layers.append(path)
        elif key == ("rhino_scene", "place_image"):
            self.rhino_ids.append(reply["objectId"])
        elif key == ("rhino_render", "light_add"):
            self.light_ids.append(reply["id"])
        elif key in {("rhino_render", "material_create"), ("rhino_render", "material_instantiate")} and reply.get("created"):
            self.materials.append(reply["name"])
        elif key == ("rhino_scene", "layer_create") and reply.get("created"):
            self.layers.append(reply["fullPath"])

    # ---- ownership ----

    def own(self, id_):
        self.canvas_ids.append(id_)
        self.made.add(id_)

    def on_canvas(self):
        """{id: name} of everything on the focused canvas, groups included."""
        call = self.client.call
        now = {c["id"]: c["name"] for c in call("gh_canvas", "list")["components"]}
        now.update({g["id"]: f"group {g['name']}" for g in call("gh_canvas", "group_list")["groups"]})
        return now

    def need_sole_owner(self, what):
        """Call right before replacing or emptying the document. Preflight saw an empty, unsaved
        definition, but the operator may have saved it or drawn in it since. An object of this run's
        must be there too: it proves this is that definition."""
        self.guard()
        path = self.client.call("gh_document", "info")["filePath"]
        now = self.on_canvas()
        theirs = [f"{name} {id_}" for id_, name in now.items() if id_ not in self.made]
        if path:
            raise Unclear(f"{what} was not sent: the definition is now saved as {path}")
        if theirs:
            raise Unclear(f"{what} was not sent: the canvas holds objects this run did not make: {', '.join(theirs)}")
        if not now:
            raise Unclear(f"{what} was not sent: nothing on the canvas shows it is the definition this run began in")

    # ---- cleanup ----

    def wait_idle(self, seconds=60):
        deadline = time.monotonic() + seconds * self.pace
        while time.monotonic() < deadline:
            if not self.client.call("gh_inspect", "connection")["grasshopper"]["solving"]:
                return True
            time.sleep(self.poll)
        return False

    def cleanup(self):
        """Remove what the run made, by id or by its tagged name. Returns what went wrong. Whatever
        was not removed stays on the lists, so the next cleanup tries it again."""
        problems = []

        def done(what, action):
            """`action` returns the reason it failed, or None."""
            try:
                why = action()
            except CALL_FAILED as ex:
                why = f"{type(ex).__name__}: {ex}"
            if why:
                problems.append(f"{what}: {why}")
            return not why

        done("waiting for the solver", lambda: None if self.wait_idle() else "a solve is still running")
        self.guard()
        if self.solver_off:
            done("turning the solver back on", self._solver_on)
        if self.canvas_ids and done("canvas objects", self._clean_canvas):
            self.canvas_ids = []
        self.snapshots = [n for n in self.snapshots
                          if not done(f"snapshot {n}", lambda: self._by_name("gh_document", "snapshot_delete", n))]
        if self.rhino_ids or self.light_ids or self.materials or self.layers:
            self.guard_model()
        if self.rhino_ids and done("Rhino objects", lambda: self._by_ids("rhino_scene", "delete", self.rhino_ids)):
            self.rhino_ids = []
        if self.light_ids and done("lights", lambda: self._by_ids("rhino_render", "light_delete", self.light_ids)):
            self.light_ids = []
        self.materials = [n for n in self.materials
                          if not done(f"material {n}", lambda: self._by_name("rhino_render", "material_delete", n))]
        self.layers = [p for p in sorted(self.layers, key=lambda p: -p.count("::"))
                       if not done(f"layer {p}", lambda: self._by_name("rhino_scene", "layer_delete", p, deleteObjects="false"))]
        return problems

    def _solver_on(self):
        reply = self.client.call("gh_document", "solver", enabled="true")
        self.track("gh_document", "solver", {}, reply)  # a solve that did not complete still turned it on
        return brief(reply) if self.solver_off else None

    def _clean_canvas(self):
        doomed = sorted((set(self.canvas_ids) - self.baseline) & set(self.on_canvas()))
        reply = self.client.call("gh_canvas", "delete", ids=doomed) if doomed else None
        return brief(reply) if doomed and not reply.ok else None

    def _by_ids(self, tool, action, ids):
        """An id a check already deleted comes back in notFound, which is what is wanted."""
        reply = self.client.call(tool, action, ids=ids)
        missing = set(reply.get("notFound") or [])
        # A missing id fails the call although the others were deleted, so the counts decide.
        return None if reply.get("deletedCount", 0) + len(missing) >= len(set(ids)) else brief(reply)

    def _by_name(self, tool, action, name, **arguments):
        reply = self.client.call(tool, action, name=name, **arguments)
        return None if reply.ok or "not found" in reply.error else brief(reply)

    def remaining(self):
        """What the run made and has not seen removed."""
        found = [f"{kind} {name}" for kind, names in (
            ("canvas object", self.canvas_ids), ("Rhino object", self.rhino_ids), ("light", self.light_ids),
            ("snapshot", self.snapshots), ("material", self.materials), ("layer", self.layers + ([self.marker] if self.marker else []))) for name in names]
        return [f"made by this run and not removed, or not known to be: {text}" for text in found] \
            + (["the document's solver was turned off and not back on"] if self.solver_off else [])

    def finish(self, stopped):
        """One more try at what earlier cleanups could not remove, then record what is left."""
        problems = []
        if self.remaining() and not stopped:
            try:
                problems = self.cleanup()
                if self.marker:
                    self.guard_model()
                    why = self._by_name("rhino_scene", "layer_delete", self.marker, deleteObjects="false")
                    self.marker = self.marker if why else None
                    problems += [f"layer {self.marker}: {why}"] if why else []
            except (StopRun, *CALL_FAILED) as ex:
                problems = [f"the last cleanup: {ex}"]
        left = self.remaining()
        self.leftovers += left + (problems if left else [])

    def strays(self):
        """Objects there now that were neither there at the start nor made and listed by this run.
        They are named and left alone: a person may have added them during the run."""
        try:
            self.guard()
            found = [f"{name} {id_} (not there at the start)" for id_, name in self.on_canvas().items()
                     if id_ not in self.baseline and id_ not in self.canvas_ids]
            if self.rhino_was_empty:
                found += [f"Rhino {what} (not there at the start)" for id_, what in rhino_contents(self.client).items()
                          if id_ not in self.rhino_ids and id_ not in self.light_ids]
            info = self.client.call("gh_document", "info")
            if info["solutionsLocked"]:
                found.append("Grasshopper's Lock Solver is on, and was off at the start")
            return found
        except (StopRun, *CALL_FAILED) as ex:
            return [f"could not look for strays: {ex}"]

    # ---- checks ----

    def lost(self, ex):
        """The StopRun for a bridge that is gone or a Rhino that does not answer, or None when the
        run can go on. Closing the definition or switching tabs stops the server; a revert restarts
        it, which takes a moment."""
        if ex.kind == "timeout":  # /health answers off the UI thread, so it cannot say Rhino is free
            return StopRun(f"Rhino did not answer a call in time, so it is stuck or a dialog is open ({ex})")
        if self.client.wait_until_up(15 * self.pace) is None:
            return StopRun(f"the connection to the bridge was lost ({ex})")
        return None

    @staticmethod
    def unreached(one, status, why):
        """The result of a check that never started."""
        return {"check": one.name, "title": one.title, "kind": one.kind, "covers": list(one.covers),
                "issues": list(one.issues), "status": status, "detail": why, "seconds": 0,
                "steps": {key: {"state": STEP_NOT_RUN, "why": why} for key in one.covers}}

    def execute(self, one, granted):
        """Run one check and clean up after it; returns its result."""
        missing = one.needs - granted
        if missing:
            reasons = {"rhino": "the Rhino model has, or may have, objects already (pass --allow-rhino-objects)",
                       "rhino-empty": "it sends Undo to Rhino, so it needs a model that started empty",
                       "empty": "the canvas was not empty at the start",
                       "fresh": "the definition was not an empty, never-saved one"}
            return self.unreached(one, SKIP, [reasons[m] for m in sorted(missing)])
        if one.kind in ("eyes", "guided") and not self.operator.present:
            return self.unreached(one, SKIP, ["needs a person; run without --auto-only in a terminal"])

        ctx = Context(self, one.covers)
        start = time.monotonic()
        ended, unclear, stop = False, False, None
        try:
            one.func(ctx)
            ended = True
        except StopCheck:
            pass
        except Unclear as ex:
            ctx.unsure(str(ex))
        except (StopRun, KeyboardInterrupt) as ex:
            stop = ex
        except TransportError as ex:
            stop = self.lost(ex)
            if stop:
                pass
            elif ex.kind == "http":
                ctx.expect(False, f"the server is up, but this call got no proper answer: {ex}")
            else:
                ctx.unsure(f"the connection broke during a call, and the server answers again: {ex}")
        except ProtocolError as ex:
            ctx.expect(False, f"the call was answered with an error, not a result: {ex}")
        except Exception as ex:  # prawduct:allow prawduct/broad-except -- one check's mistake, or a reply it did not expect, must not stop the rest
            where = traceback.extract_tb(ex.__traceback__)[-1]
            ctx.expect(False, f"{type(ex).__name__}: {ex} ({os.path.basename(where.filename)}:{where.lineno}): "
                              "either the reply's shape is not what the harness assumes, or the harness has a bug")
        if stop:
            unclear = True
            ctx.unsure(f"the run stopped here: {str(stop) or 'interrupted by the operator'}")
        steps = ctx.outcomes(ended, one.kind == "probe")
        states = {found["state"] for found in steps.values()}

        if not isinstance(stop, StopRun):
            try:
                problems = self.cleanup()
            except (StopRun, KeyboardInterrupt) as ex:
                stop, problems = ex, [str(ex) or "interrupted"]
            except CALL_FAILED as ex:
                problems = [f"{type(ex).__name__}: {ex}"]
                stop = stop or isinstance(ex, TransportError) and self.lost(ex) or None
            for text in problems:
                ctx.note(f"cleanup: {text}")

        if ctx.failures:
            status = UNCLEAR if one.kind == "probe" else FAIL
        elif unclear or ctx.undetermined or states & {STEP_OPEN, STEP_NOT_RUN}:
            status = UNCLEAR
        elif ctx.looks:
            status = LOOK
        else:
            status = OBSERVED if one.kind == "probe" else PASS
        result = {**self.unreached(one, status, ctx.failures + ctx.notes), "steps": steps, "notes": ctx.notes,
                  "seconds": round(time.monotonic() - start, 1)}
        if ctx.known:
            result["productDifferences"] = ctx.known
        if stop:
            result["stopped"] = f"{str(stop) or 'interrupted by the operator'}, during the check {one.name}"
        return result

    def run_all(self, checks, granted):
        results, stopped = [], None
        for index, one in enumerate(checks):
            if stopped:
                results.append(self.unreached(one, NOT_RUN, [f"the run stopped earlier: {stopped}"]))
                continue
            self.log(f"[{index + 1}/{len(checks)}] {one.name}: {one.title}")
            result = self.execute(one, granted)
            results.append(result)
            self.log(f"        {result['status']}" + "".join(f"\n          - {d}" for d in result["detail"]))
            stopped = result.get("stopped")
        if stopped:
            self.log(f"STOPPED: {stopped}. {sum(r['status'] == NOT_RUN for r in results)} checks were not run.")
        self.finish(bool(stopped))
        return results


class Refused(Exception):
    """Preflight found a reason not to run; nothing was changed."""


def rhino_contents(client):
    """{id: description} of what the Rhino model holds, hidden and locked objects and lights included.
    An object on a hidden layer may be missing from the listing, so each layer that is hidden or
    counts objects of its own is an entry too when nothing listed accounts for it."""
    listed = client.call("rhino_scene", "objects", limit=100000, includeHidden="true")["objects"]
    found = {o["id"]: f"{o['type']} {o['id']}" for o in listed}
    found.update({light["id"]: f"light {light['id']}" for light in client.call("rhino_render", "light_list")["lights"]})
    on_layers = {o["layer"] for o in listed}
    for layer in client.call("rhino_scene", "layers")["layers"]:
        if layer["name"] not in on_layers and (layer["objectCount"] or not layer["visible"]):
            found[f"layer {layer['fullPath']}"] = f"layer {layer['fullPath']}, which may hold hidden objects"
    return found


def preflight(run, allow_nonempty=False, allow_rhino_objects=False):
    """Read-only. Refuses, or returns what the run is allowed to assume. An answer it cannot read is
    a refusal too: it must know what it may touch."""
    try:
        return inspect(run, allow_nonempty, allow_rhino_objects)
    except (LookupError, TypeError, AttributeError, ValueError) as ex:
        raise Refused(f"cannot tell what is open: a reply was not what the harness expects ({type(ex).__name__}: {ex})") from ex


def inspect(run, allow_nonempty, allow_rhino_objects):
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
    run.rhino_was_empty = not rhino_contents(run.client)
    if run.rhino_was_empty:
        granted |= {"rhino", "rhino-empty"}
    elif allow_rhino_objects:
        granted.add("rhino")
    server = run.client.rpc("initialize", {})["result"]["serverInfo"]
    run.facts = {"server": f"{server['name']} {server['version']}", "document": info["displayName"],
                 "platform": sys.platform, "canvasStartedEmpty": empty}
    return granted
