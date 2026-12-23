"""Checks where a person presses a key and the script watches for its effect."""

import concurrent.futures
import sys
import time

from checks_canvas import digest, lines_of, placed, shows_stale
from checks_script import port, slow_chain
from runner import StopRun, Unclear, check

UNDO, REDO = ("Cmd+Z", "Cmd+Shift+Z") if sys.platform == "darwin" else ("Ctrl+Z", "Ctrl+Y")


def undo_chain(ctx, key, edits, redo=None, more=False):
    """Make each edit of a queue step, then have the operator undo and redo them one at a time.
    After every key press the canvas must equal the state recorded at that point. `redo` names the
    step the redos decide, when it is another one."""
    ctx.at(key)
    states = [digest(ctx)]
    for label, tool, action, arguments in edits:
        reply = ctx.ok(ctx.call(tool, action, **arguments), label)
        ctx.expect(reply.get("undo") == f"Cordyceps: {tool} {action}", f"{label}: undo is {reply.get('undo')!r}")
        states.append(digest(ctx))
        # Otherwise its undo could not be seen either, and the operator would wait for nothing.
        ctx.need(states[-1] != states[-2], f"{label}: the edit changed nothing the tools report")
    labels = [e[0] for e in edits]
    ctx.run.operator.tell(f"Click on an empty part of the Grasshopper canvas first. {len(edits)} undos follow, one at a time.")
    for i in range(len(edits) - 1, -1, -1):
        step(ctx, f"Press {UNDO} ONCE (undoes: {labels[i]})", states[i + 1], states[i], f"undoing {labels[i]}")
    ctx.ask("Did Grasshopper stay free of any 'undo failed' dialog, and does the Edit menu's Redo list name each step "
            "'Cordyceps: …', once per edit and with nothing between them?")
    if redo:
        ctx.at(redo, more=more)
    for i in range(len(edits)):
        step(ctx, f"Press {REDO} ONCE (redoes: {labels[i]})", states[i], states[i + 1], f"redoing {labels[i]}")


def step(ctx, instruction, now, wanted, what):
    seen = []

    def moved():
        seen[:] = [digest(ctx)]
        return seen[0] != now
    ctx.wait_for(instruction, moved)
    if seen[0] != wanted:
        # The canvas may have been read between two parts of one undo.
        seen[0] = digest(ctx)
    ctx.need(seen[0] == wanted, f"{what} gave another canvas: {difference(wanted, seen[0])}")


def difference(wanted, got):
    for part in ("wires", "groups", "flags"):
        if wanted[part] != got[part]:
            return f"{part}: expected {wanted[part]}, got {got[part]}"
    for key in sorted(set(wanted["objects"]) | set(got["objects"])):
        a, b = wanted["objects"].get(key), got["objects"].get(key)
        if a != b:
            return f"object {key}: expected {a}, got {b}"
    return "no difference (it settled after the check looked)"


def scene(ctx):
    a, b, circle = ctx.add("slider", "A"), ctx.add("slider", "B"), ctx.add("Curve/Circle", "C")
    panel = ctx.add("Panel", "P")
    ctx.connect(a, circle, "R")
    ctx.connect(circle, panel)
    return a, b, circle, panel


@check("undo-wires", "wires and objects: one undo and one redo per call", ["024.1", "024.2", "024.7"], kind="guided", needs=["empty"])
def undo_wires(ctx):
    a, b, circle, _ = scene(ctx)
    add = ctx.add("Addition")
    first = {"sourceId": a, "sourceParam": "0", "targetId": add, "targetParam": "A"}
    second = {"sourceId": b, "sourceParam": "0", "targetId": add, "targetParam": "B"}
    undo_chain(ctx, "024.1", [
        ("connect one wire", "gh_wire", "connect", first),
        ("connect two, one of them there already", "gh_wire", "connect", {"connections": [first, second]}),
        ("disconnect", "gh_wire", "disconnect", second),
        ("clear the circle", "gh_wire", "clear", {"id": circle}),
    ], redo="024.7", more=True)
    ctx.at()
    ctx.connect(a, circle, "R")
    undo_chain(ctx, "024.2", [
        ("add a slider", "gh_canvas", "add", {"type": "slider", "x": 0, "y": 400, "min": 0, "max": 9, "value": 3}),
        ("add a constant", "gh_canvas", "constant", {"value": "text", "x": 0, "y": 500}),
        ("move two, one to where it is", "gh_canvas", "move", {"moves": [
            {"id": a, "x": -300, "y": 0}, dict(zip(("id", "x", "y"), (b, *placed(ctx, b))))]}),
        ("rename", "gh_canvas", "rename", {"id": b, "nickname": ctx.n("B2")}),
        ("delete the wired circle", "gh_canvas", "delete", {"ids": [circle, add]}),
    ], redo="024.7")


@check("undo-values", "values, state and groups: one undo and one redo per call", ["024.3", "024.4"], kind="guided", needs=["empty"])
def undo_values(ctx):
    a, b, circle, _ = scene(ctx)
    toggle, values, memo, other = ctx.add("Boolean Toggle"), ctx.add("Value List"), ctx.add("Panel"), ctx.add("Curve/Circle")
    for action in ("preview", "enable"):
        ctx.ok(ctx.canvas(action, id=other, enabled="false"), action)
    group, renamed = ctx.n("G"), ctx.n("G2")
    both = {"ids": [circle, other], "enabled": "false"}  # the second is in that state already
    undo_chain(ctx, "024.3", [
        ("set the slider", "gh_canvas", "set", {"id": a, "value": "0.75"}),
        ("set the toggle", "gh_canvas", "set", {"id": toggle, "value": "yes"}),
        ("set the panel", "gh_canvas", "set", {"id": memo, "value": "new text"}),
        ("set the value list", "gh_canvas", "set", {"id": values, "value": "Two"}),
        ("configure the slider", "gh_canvas", "config", {"id": b, "min": 0, "max": 50, "value": 25}),
        ("configure the value list", "gh_canvas", "config", {"id": values, "items": [
            {"name": "Six", "value": "6"}, {"name": "Seven", "value": "7"}]}),
        ("hide the circle's preview", "gh_canvas", "preview", both),
        ("disable the circle", "gh_canvas", "enable", both),
        ("graft the radius", "gh_canvas", "modifier", {"id": circle, "side": "input", "param": "R", "mapping": "graft"}),
    ])
    undo_chain(ctx, "024.4", [
        ("group", "gh_canvas", "group_create", {"name": group, "ids": [a, b]}),
        ("add to the group", "gh_canvas", "group_add", {"id": group, "ids": [circle]}),
        ("take one out of the group", "gh_canvas", "group_remove", {"id": group, "ids": [b]}),
        ("rename the group", "gh_canvas", "group_rename", {"id": group, "name": renamed}),
        ("colour the group", "gh_canvas", "group_color", {"id": renamed, "color": "#CC3300"}),
        ("move the group", "gh_canvas", "group_move", {"id": renamed, "dx": 60, "dy": 30}),
        ("delete the group", "gh_canvas", "group_delete", {"id": renamed}),
    ])


@check("undo-scripts", "ports and scripts: one undo and one redo per call", ["024.5"], kind="guided", needs=["empty"])
def undo_scripts(ctx):
    a, _, _, _ = scene(ctx)
    merge, script = ctx.add("Merge"), ctx.add("C# Script")
    ctx.connect(a, merge)
    ctx.connect(a, script, "x")
    wider = "private void RunScript(double x, double y, double w, ref object a)\n{\n  a = x;\n}"
    undo_chain(ctx, "024.5", [
        ("add a Merge input", "gh_canvas", "zoomable", {"id": merge, "side": "input", "operation": "add"}),
        ("remove a wired Merge input", "gh_canvas", "zoomable", {"id": merge, "side": "input", "operation": "remove", "index": 0}),
        ("write code with another input", "gh_script", "set", {"id": script, "code": wider}),
        ("configure the script's inputs", "gh_script", "configure", {"id": script, "inputs": [port(n) for n in "xywz"]}),
    ])
    source = ctx.ok(ctx.script("get", id=script), "get")
    ctx.solve()
    ctx.note(f"after undo and redo the script reports sourceDiverged={source.get('sourceDiverged')}, and gives "
             f"{ctx.outputs(script, 'a')['preview']}")


@check("undo-clear", "one undo restores a cleared canvas, wired", ["024.2-clear"], kind="guided", needs=["fresh"])
def undo_clear(ctx):
    scene(ctx)
    before = digest(ctx)
    ctx.run.need_sole_owner("clear")
    cleared = ctx.ok(ctx.doc("clear"), "clear")
    ctx.expect((cleared.get("solve") or {}).get("state") == "scheduled", f"clear's solve: {cleared.get('solve')}")
    empty = digest(ctx)
    ctx.expect(not empty["objects"], "clear left objects")
    step(ctx, f"Click the Grasshopper canvas and press {UNDO} ONCE", empty, before, "undoing clear")


@check("escape", "Escape during a solve reports aborted", ["023.2"], kind="guided")
def escape(ctx):
    slider, slow = slow_chain(ctx, 20)
    with concurrent.futures.ThreadPoolExecutor(1) as pool:
        waiting = pool.submit(ctx.client.call, "gh_document", "solver", enabled="true", timeout=60)
        ctx.run.operator.tell("A 20 second solve has started. Click the Grasshopper canvas and hold Escape until it stops.")
        reply = waiting.result()
    ctx.run.track("gh_document", "solver", {}, reply)
    if reply["solve"]["state"] == "completed":
        raise Unclear("the solve ran to its end, so Escape was not seen")
    ctx.expect(reply.get("success") is False and reply["solve"]["state"] == "aborted"
               and "human" in reply["solve"].get("remedy", ""), f"after Escape: {reply['solve']}")

    def says():
        note = ctx.ok(ctx.inspect("tree", id=slow, side="output"), "tree")["trees"][-1].get("note") or ""
        return ctx.ok(ctx.canvas("outline"), "outline").get("solver", ""), note
    solver, note = says()
    ctx.expect("the last solution was aborted" in solver, f"outline's solver after an abort: {solver!r}")
    if "aborted" not in note:
        ctx.unsure(f"the script's tree does not mention the abort (note: {note!r}); it may have been computed before it")
    ctx.ok(ctx.canvas("set", id=slider, value="0"), "set the delay back")
    ctx.solve()
    ctx.expect(not any("aborted" in text for text in says()), f"a completed recompute did not clear the abort: {says()}")


@check("lock-solver", "Grasshopper's Lock Solver is reported as locked", ["023.5", "020.3-lock", "021.4-lock"], kind="guided")
def lock_solver(ctx):
    add = ctx.add("Addition")
    ctx.connect(ctx.add("slider"), add, "A")

    def locked():
        return ctx.ok(ctx.doc("info"), "info")["solutionsLocked"]
    ctx.at("023.5", more=True)
    ctx.wait_for("In Grasshopper's Solution menu, turn ON 'Lock Solver'", locked)
    finished = False
    try:
        start = time.monotonic()
        reply = ctx.doc("recompute")
        ctx.expect(time.monotonic() - start < 5, "recompute waited although the solver is locked")
        ctx.expect(reply["solve"]["state"] == "solutions_locked" and "human" in reply["solve"].get("remedy", ""),
                   f"recompute: {reply['solve']}")
        on = ctx.doc("solver", enabled="true")
        ctx.expect(on.get("success") is False and on["solverEnabled"] is True and on["solve"]["state"] == "solutions_locked",
                   f"solver enabled=true: {on.raw[:200]}")
        reason = "off: Grasshopper's solver is disabled"
        ctx.at("020.3-lock")
        tree = ctx.inspect("tree", id=add, side="output")
        ctx.expect(tree.get("solver") == reason, f"tree's solver: {tree.get('solver')!r}")
        ctx.at("021.4-lock")
        outline = ctx.ok(ctx.canvas("outline"), "outline")
        ctx.expect(shows_stale(outline) and outline["solver"] == reason
                   and outline.get("note") == "counts are from the last solution and may be out of date", f"{outline.raw[:300]}")
        finished = True
    finally:
        if finished:
            ctx.at("023.5")
        try:
            ctx.wait_for("Now turn 'Lock Solver' OFF again", lambda: not locked())
        except Unclear as ex:
            raise StopRun("Grasshopper's Lock Solver was left on, and nothing after this can solve") from ex
    ctx.expect(not locked(), "info still says solutionsLocked")


@check("hand-made-group", "a group made with Ctrl+G is named Group and is protected", ["019.32"], kind="guided", needs=["empty"])
def hand_made_group(ctx):
    ctx.add("Curve/Circle")
    ctx.add("Value List")

    def groups():
        return ctx.ok(ctx.canvas("group_list"), "group_list")["groups"]
    before = {g["id"] for g in groups()}

    def found():
        return [g for g in groups() if g["id"] not in before]
    ctx.wait_for("Select everything except the Cordyceps component on the canvas and press Ctrl+G (Cmd+G)", found)
    made = found()[0]
    ctx.run.own(made["id"])
    ctx.note(f"the new group is named {made['name']!r}")
    ctx.expect(made["name"] == "Group", "Grasshopper's default group name is not 'Group'")
    lines = lines_of(ctx.ok(ctx.canvas("outline"), "outline").get("groups"))
    ctx.expect(any(t.startswith(made["id"][:8]) for t in lines), f"outline does not print the group by its id: {lines}")
    ctx.refused(ctx.canvas("group_delete", id="Group"), "'Group' is the default name of group", f"Pass id '{made['id'][:8]}")
    ctx.ok(ctx.canvas("group_delete", id=made["id"]), "group_delete by id")
