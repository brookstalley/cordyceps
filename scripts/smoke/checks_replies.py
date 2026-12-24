"""Checks of the December sweep's replies (VRF-027 onward): what a call says it did and did not do.

Every expectation here is a reply a live Grasshopper gave (Rhino 8, macOS), not a reading of the
code. Where the host and a queue step disagree and the product is at fault, the check expects what
the step says with ctx.differs, so the run lists it as a known product difference.
"""

import json
import os
import re
import time
import uuid

from runner import Unclear, check


def sliders(ctx, count, name):
    return [ctx.add("slider", f"{name}{k}") for k in range(count)]


def x_of(ctx, id_):
    return ctx.ok(ctx.canvas("info", id=id_), "info")["x"]


# A slider's bounds set from a script, as a person would set them in its dialog. It runs once, in a
# scheduled solution, where an object may be changed without Grasshopper's "expired during a
# solution" dialog.
INVERT = """var doc = Grasshopper.Instances.ActiveCanvas.Document;
var s = doc.FindObject(new System.Guid("%s"), false) as Grasshopper.Kernel.Special.GH_NumberSlider;
doc.ScheduleSolution(5, d => { s.Slider.Minimum = 10; s.Slider.Maximum = 1; s.ExpireSolution(false); });
a = "scheduled";"""


@check("slider-refusals", "a slider value it cannot hold is refused, or held and said so",
       ["027.1", "027.2", "027.3", "027.8", "027.9"])
def slider_refusals(ctx):
    ctx.at("027.1")
    before = len(ctx.objects())
    ctx.refused(ctx.canvas("add", type="slider", x=100, y=100, value="50"), "Value 50 out of range [0, 1]")
    ctx.expect(len(ctx.objects()) == before, "the refused add left a slider")

    ctx.at("027.2")
    wanted = {"min": 0, "max": 100, "value": "50", "decimals": 2}
    made = ctx.ok(ctx.canvas("add", type="slider", x=100, y=100, **wanted), "add with all four")
    ctx.expect(made.get("value") == 50 and made.get("undo"), f"add with all four: {made.raw[:300]}")
    plain = ctx.add("slider")
    configured = ctx.ok(ctx.canvas("config", id=plain, **wanted), "config with all four")
    added = ctx.ok(ctx.canvas("config", id=made["id"]), "config read")
    fields = ("min", "max", "value", "decimals")
    ctx.expect({k: added[k] for k in fields} == {k: configured[k] for k in fields} == {"min": 0, "max": 100, "value": 50, "decimals": 2},
               f"added {added.raw[:200]} against configured {configured.raw[:200]}")

    ctx.at("027.3")
    slider = made["id"]
    for action in ("config", "set"):
        ctx.refused(ctx.canvas(action, id=slider, value="150"), "Value 150 out of range [0, 100]", what=f"{action} value=150")
    ctx.expect(ctx.canvas("get", id=slider).get("value") == 50, "a refused value moved the slider")
    wider = ctx.ok(ctx.canvas("config", id=slider, max=200, value="150"), "config max=200 value=150")
    ctx.expect((wider["max"], wider["value"]) == (200, 150), f"config max=200 value=150: {wider.raw[:200]}")

    ctx.at("027.9")
    held = ctx.ok(ctx.canvas("add", type="slider", x=0, y=300, min=0, max=10, decimals=0, value="2.5"), "add value 2.5")
    ctx.expect(held.get("value") == 3 and held.get("requested") == "2.5" and "holds 3" in (held.get("note") or ""),
               f"add value 2.5 on whole numbers: {held.raw[:300]}")
    ctx.note(f"a slider of whole numbers asked for 2.5 holds {held.get('value')}")

    ctx.at("027.8")
    # Grasshopper keeps a slider's range in order as its bounds are set, so the range is never
    # inverted when config reads it: the maximum is raised to just above the minimum.
    turned = ctx.add("slider", "INV")
    script = ctx.add("C# Script")
    ctx.ok(ctx.script("set", id=script, code=INVERT % turned), "set the script that inverts the range")
    ctx.solve()
    ctx.settle()
    ctx.ok(ctx.canvas("delete", id=script), "delete the script")
    now = ctx.ok(ctx.canvas("config", id=turned), "config read")
    if now["min"] != 10:
        raise Unclear(f"the script did not set the slider's bounds: {now.raw[:200]}")
    ctx.expect(10 <= now["max"] < 10.001 and now["value"] == 10, f"after min=10, max=1: {now.raw[:200]}")
    ctx.refused(ctx.canvas("config", id=turned, value="3"), "Value 3 out of range [10, ", what="config value=3")
    ctx.solve()
    shown = ctx.outputs(turned)["preview"]
    ctx.expect([float(v) for v in shown] == [10], f"the slider gives {shown} after a solve")
    long = ctx.add("slider")
    bound = ctx.ok(ctx.canvas("config", id=long, decimals=8, max=123456789.12345678), "config the long bound")
    ctx.expect(bound["max"] == 123456789.123457, f"the long bound is held as {bound.raw[:200]}")
    took = ctx.ok(ctx.canvas("config", id=long, value="123456789.12345678"), "config value at the long bound")
    ctx.expect(took["value"] == bound["max"] and took.get("requested") == "123456789.12345678" and took.get("note"),
               f"the long value: {took.raw[:300]}")


@check("group-move-absent", "group_move moves what is there, names what is not, and counts objects only",
       ["027.4", "027.5", "027.6"])
def group_move_absent(ctx):
    ctx.at("027.4")
    three = sliders(ctx, 3, "GM")
    group = ctx.ok(ctx.canvas("group_create", name=ctx.n("GM"), ids=three), "group_create")["id"]
    ctx.ok(ctx.canvas("delete", id=three[2]), "delete one member")
    start = [x_of(ctx, i) for i in three[:2]]
    moved = ctx.ok(ctx.canvas("group_move", id=group, dx=100, dy=0), "group_move")
    absent = [{"id": three[2], "error": "No longer on the canvas, though the group still lists it"}]
    ctx.expect(moved.get("movedCount") == 2 and moved.get("notMoved") == absent, f"group_move: {moved.raw[:400]}")
    ctx.expect(moved.get("undo") and "failedCount" not in moved and not moved.get("error"), f"group_move: {moved.raw[:400]}")
    ctx.expect([x_of(ctx, i) for i in three[:2]] == [x + 100 for x in start], "the two members did not move by 100")
    listed = next(g for g in ctx.ok(ctx.canvas("group_list"), "group_list")["groups"] if g["id"] == group)
    ctx.expect(three[2] in listed["memberIds"] and listed.get("notOnCanvas") == [three[2]], f"group_list: {listed}")

    ctx.at("027.5")
    still = ctx.ok(ctx.canvas("group_move", id=group, dx=0, dy=0), "group_move by nothing")
    ctx.expect(still.get("notMoved") == absent and "undo" not in still, f"a zero offset: {still.raw[:400]}")
    clean = ctx.ok(ctx.canvas("group_create", name=ctx.n("GC"), ids=[three[0]]), "group_create")["id"]
    reply = ctx.ok(ctx.canvas("group_move", id=clean, dx=10, dy=0), "group_move a whole group")
    ctx.expect("notMoved" not in reply and reply.get("movedCount") == 1, f"a whole group: {reply.raw[:300]}")

    ctx.at("027.6")
    panel, slider = ctx.add("Panel", "GP"), ctx.add("slider", "GS")
    inner = ctx.ok(ctx.canvas("group_create", name=ctx.n("GI"), ids=[panel]), "the inner group")["id"]
    outer = ctx.ok(ctx.canvas("group_create", name=ctx.n("GO"), ids=[inner, slider]), "the outer group")["id"]
    start = [x_of(ctx, i) for i in (panel, slider)]
    nested = ctx.ok(ctx.canvas("group_move", id=outer, dx=100, dy=0), "group_move the outer group")
    ctx.expect(nested.get("movedCount") == 2 and nested.get("nestedGroups") == [inner], f"nested: {nested.raw[:300]}")
    ctx.expect([x_of(ctx, i) for i in (panel, slider)] == [x + 100 for x in start], "the inner group's panel did not move")


@check("per-entry", "preview, enable, delete and move answer per entry", ["027.7"])
def per_entry(ctx):
    panel, slider = ctx.add("Panel", "PE"), ctx.add("slider", "PS")
    shown = ctx.canvas("preview", ids=[panel, panel, slider], enabled="false")
    ctx.refused(shown, what="preview of a panel, again and a slider")
    entries = shown.get("results") or []
    ctx.expect(len(entries) == 3 and entries[1].get("error") == "same object as entry 0, which failed"
               and entries[1].get("note") == "same object as entry 0", f"preview: {shown.raw[:500]}")
    ctx.expect("does not support preview" in (entries[0].get("error") or "") and shown.get("changedCount") == 0,
               f"preview: {shown.raw[:500]}")
    off = ctx.ok(ctx.canvas("enable", ids=[panel, panel, slider], enabled="false"), "enable=false")
    ctx.expect(off.get("changedCount") == 2 and len(off["results"]) == 3 and off["results"][1].get("note") == "same object as entry 0",
               f"enable: {off.raw[:400]}")
    ctx.ok(ctx.canvas("enable", ids=[panel, slider], enabled="true"), "enable=true")
    one = ctx.ok(ctx.canvas("move", id=slider, x=10, y=10), "move one")
    ctx.expect({k: one.get(k) for k in ("success", "id", "x", "y")} == {"success": True, "id": slider, "x": 10, "y": 10}
               and "results" not in one, f"move: {one.raw[:200]}")
    twice = ctx.ok(ctx.canvas("delete", ids=[slider, slider]), "delete one object twice")
    ctx.expect(twice.get("succeeded") == 2 and twice.get("deletedIds") == [slider], f"delete twice: {twice.raw[:300]}")


# ---- wires that cannot work (VRF-028) ----

# A wire made by code, as a script or an older build could: Grasshopper itself never refuses it.
FEED = """var doc = Grasshopper.Instances.ActiveCanvas.Document;
var t = doc.FindObject(new System.Guid("%s"), false) as Grasshopper.Kernel.IGH_Param;
var f = doc.FindObject(new System.Guid("%s"), false) as Grasshopper.Kernel.IGH_Param;
doc.ScheduleSolution(5, d => { t.AddSource(f); t.ExpireSolution(false); });
a = "fed";"""


def feed_by_script(ctx, target, source):
    """Wire `source` into `target` from a script, then remove the script."""
    script = ctx.add("C# Script")
    ctx.ok(ctx.script("set", id=script, code=FEED % (target, source)), "set the script that makes the wire")
    ctx.solve()
    ctx.settle()
    ctx.ok(ctx.canvas("delete", id=script), "delete the script")
    if not ctx.ok(ctx.canvas("info", id=target), "info").get("sourceCount"):
        raise Unclear("the script did not make the wire")


def wires(ctx):
    return ctx.ok(ctx.wire("list"), "wire list")["count"]


@check("wire-refusals", "connect and validate refuse a wire that cannot work, and change nothing",
       ["028.1", "028.2", "028.3", "028.4", "028.5", "028.6", "028.7"])
def wire_refusals(ctx):
    n = ctx.n
    r, p, c1 = ctx.add("slider", "R"), ctx.add("Panel", "P"), ctx.add("Curve/Circle", "C1")
    total, total2 = ctx.add("Addition", "SUM"), ctx.add("Addition", "SUM2")
    ctx.add("Quick Graph", "QG")
    ctx.add("Params/Point", "PT")
    refusals = {}

    ctx.at("028.1")
    before = wires(ctx)  # the canvas may hold an operator's own wires
    for type_, word in (("slider", "Number Slider"), ("Boolean Toggle", "Boolean Toggle"), ("Value List", "Value List"),
                        ("Button", "Button")):
        target = n("R") if type_ == "slider" else ctx.n(type_.split()[0])
        if type_ != "slider":
            ctx.add(type_, type_.split()[0])
        args = {"sourceId": n("C1"), "sourceParam": "C", "targetId": target}
        reply = ctx.wire("connect", **args)
        ctx.refused(reply, f"Target: '{target}' is a {word}, which takes no input wire", what=f"a wire into a {word}")
        ctx.expect(reply.get("availableInputs") == [] and "undo" not in reply, f"a wire into a {word}: {reply.raw[:300]}")
        refusals.setdefault("1", (args, reply.error))
    ctx.expect(wires(ctx) == before, "a refused wire was made")

    ctx.at("028.2")
    ctx.ok(ctx.wire("connect", sourceId=n("C1"), sourceParam="C", targetId=n("P")), "a wire into a panel")
    ctx.expect(ctx.ok(ctx.canvas("info", id=p), "info")["sourceCount"] == 1, "the panel has no wire")

    ctx.at("028.3")
    args = {"sourceId": n("QG"), "targetId": n("P")}
    reply = ctx.wire("connect", **args)
    ctx.refused(reply, f"Source: '{n('QG')}' is a Quick Graph, which gives no output wire")
    ctx.expect(reply.get("availableOutputs") == [], f"from a Quick Graph: {reply.raw[:300]}")
    refusals["3"] = (args, reply.error)

    ctx.at("028.4")
    args = {"sourceId": n("SUM"), "sourceParam": "R", "targetId": n("SUM"), "targetParam": "A"}
    reply = ctx.wire("connect", **args)
    ctx.refused(reply, f"This wire would feed {n('SUM')} (Addition) its own output")
    refusals["4"] = (args, reply.error)
    ctx.refused(ctx.wire("connect", sourceId=n("PT"), targetId=n("PT")), f"This wire would feed {n('PT')} (Point) its own output",
                what="a parameter into itself")

    ctx.at("028.5")
    forward = {"sourceId": n("SUM"), "sourceParam": "R", "targetId": n("SUM2"), "targetParam": "A"}
    back = {"sourceId": n("SUM2"), "sourceParam": "R", "targetId": n("SUM"), "targetParam": "A"}
    ctx.ok(ctx.wire("connect", **forward), "SUM into SUM2")
    loop = f"This wire closes a loop: {n('SUM')} (Addition) → {n('SUM2')} (Addition) → {n('SUM')} (Addition)"
    reply = ctx.wire("connect", **back)
    ctx.refused(reply, loop, what="the wire that closes the loop")
    # Every loop refusal ends by offering the wire with allowLoop.
    ctx.expect(reply.error.endswith("If you want the loop, gh_wire(action='connect') makes it with allowLoop=true"),
               f"the loop refusal's end: {reply.error!r}")
    refusals["5"] = (back, reply.error)

    ctx.at("028.6")
    ctx.ok(ctx.wire("disconnect", **forward), "disconnect")
    both = ctx.wire("connect", connections=[forward, back])
    ctx.refused(both, what="both wires of a loop in one call")
    entries = both.get("results") or [{}, {}]
    ctx.expect((both.get("succeeded"), both.get("failed"), entries[0].get("success")) == (1, 1, True)
               and entries[0]["target"]["id"] == total2, f"a loop in one call: {both.raw[:500]}")
    ctx.expect(loop + " (part of it is wired by earlier entries of this call)" in (entries[1].get("error") or "")
               and both.get("undo"), f"the loop's entry: {both.raw[:500]}")
    ctx.expect(ctx.ok(ctx.canvas("info", id=total2), "info")["inputs"][0]["sourceCount"] == 1, "entry 0 was not wired")

    ctx.at("028.7")
    before = wires(ctx)
    for step, (args, error) in sorted(refusals.items()):
        said = ctx.wire("validate", **args)
        ctx.refused(said, what=f"validate step {step}'s wire")
        ctx.expect(said.error == error, f"validate step {step}: {said.error!r}, connect said {error!r}")
    good = ctx.ok(ctx.wire("validate", sourceId=r, targetId=c1, targetParam="R"), "validate a good wire")
    ctx.expect(good.get("valid") is True, f"validate a good wire: {good.raw[:200]}")
    ctx.expect(wires(ctx) == before, "validate changed the wires")


@check("wire-specs", "a wire made by code can be removed; a free parameter's port specs; lost wires reconnect",
       ["028.8", "028.9", "028.11", "031.7"])
def wire_specs(ctx):
    n = ctx.n
    r, source, c1 = ctx.add("slider", "R"), ctx.add("slider", "SRC"), ctx.add("Curve/Circle", "C1")
    pt = ctx.add("Params/Point", "PT")

    ctx.at("028.8", more=True)
    before = wires(ctx)  # the canvas may hold an operator's own wires
    feed_by_script(ctx, r, source)
    ctx.at("031.7")
    up = ctx.ok(ctx.inspect("trace", id=r, direction="upstream"), "trace upstream from the slider")
    ctx.expect([t["id"] for t in up["trace"]] == [source], f"trace from the fed slider: {up.raw[:300]}")
    around = ctx.ok(ctx.canvas("outline", id=r), "outline around the slider")
    ctx.expect(any(line.startswith(n("R")) and f"← {n('SRC')}" in line for line in around["objects"]),
               f"outline around the fed slider: {around.raw[:300]}")
    ctx.at("028.8")
    ctx.ok(ctx.wire("clear", id=n("R")), "clear the slider")
    ctx.expect(wires(ctx) == before, "clear left the wire into the slider")
    feed_by_script(ctx, r, source)
    ctx.ok(ctx.wire("disconnect", sourceId=source, sourceParam="0", targetId=n("R"), targetParam="0"), "disconnect it")
    ctx.expect(wires(ctx) == before, "disconnect left the wire into the slider")

    ctx.at("028.9")
    for spec in ("0", n("R"), "Number Slider", None):
        ctx.ok(ctx.wire("connect", sourceId=n("R"), sourceParam=spec, targetId=n("C1"), targetParam="R"), f"sourceParam {spec!r}")
        ctx.expect(ctx.ports(c1)[1]["sourceCount"] == 1, f"sourceParam {spec!r} made no wire")
        ctx.ok(ctx.wire("clear", id=c1), "clear")
    for spec in ("7", "NoSuchPort"):
        reply = ctx.wire("connect", sourceId=n("R"), sourceParam=spec, targetId=n("C1"), targetParam="R")
        ctx.refused(reply, "a free-floating parameter that is its own single port", f"Available: 0, 'Number Slider', '{n('R')}'",
                    what=f"sourceParam {spec!r}")
    ctx.refused(ctx.canvas("modifier", id=n("PT"), param="NoSuchPort", mapping="graft"),
                f"Parameter 'NoSuchPort' not found on '{n('PT')}', a free-floating parameter", what="modifier with param=NoSuchPort")
    ctx.expect(ctx.ok(ctx.canvas("info", id=pt), "info")["modifiers"]["mapping"] == "none", "the refused modifier changed it")
    ctx.ok(ctx.canvas("modifier", id=n("PT"), mapping="graft"), "modifier without param")
    ctx.expect(ctx.ok(ctx.canvas("info", id=pt), "info")["modifiers"]["mapping"] == "graft", "the modifier did not apply")

    ctx.at("028.11")
    script = ctx.add("C# Script")
    ctx.connect(source, script, "x")
    renamed = ctx.ok(ctx.script("set", id=script, code="private void RunScript(object q, object y, ref object a)\n{\n  a = q;\n}"),
                     "set, renaming x to q")
    lost = renamed.get("lostConnections") or []
    ctx.need(len(lost) == 1 and lost[0].get("targetParam") == "x", f"the rename's lostConnections: {renamed.raw[:400]}")
    ctx.ok(ctx.wire("connect", connections=[{**lost[0], "targetParam": "q"}]), "reconnect with the new name")
    ctx.expect(ctx.ports(script)[0]["sourceCount"] == 1, "the slider is not wired into q")


# ---- replies that say what was and was not done (VRF-038) ----

@check("group-nested", "group_move counts nested members once; group_remove takes out an absent member",
       ["038.1", "038.2"])
def group_nested(ctx):
    ctx.at("038.1")
    a, b, c = ctx.add("slider", "A"), ctx.add("slider", "B"), ctx.add("Panel", "C")
    inner = ctx.ok(ctx.canvas("group_create", name=ctx.n("IN"), ids=[b, c]), "the inner group")["id"]
    outer = ctx.ok(ctx.canvas("group_create", name=ctx.n("OUT"), ids=[a, inner, b]), "the outer group")["id"]
    start = [x_of(ctx, i) for i in (a, b, c)]
    moved = ctx.ok(ctx.canvas("group_move", id=outer, dx=100, dy=0), "group_move the outer group")
    ctx.expect(moved.get("movedCount") == 3 and moved.get("nestedGroups") == [inner] and moved.get("undo"),
               f"group_move: {moved.raw[:300]}")
    ctx.expect([x_of(ctx, i) for i in (a, b, c)] == [x + 100 for x in start], "A, B and C did not each move by 100")

    ctx.at("038.2")
    ctx.ok(ctx.canvas("delete", id=a), "delete A")
    absent = ctx.ok(ctx.canvas("group_move", id=outer, dx=10, dy=0), "group_move with A gone")
    ctx.expect([m["id"] for m in absent.get("notMoved") or []] == [a], f"group_move with A gone: {absent.raw[:300]}")
    out = ctx.ok(ctx.canvas("group_remove", id=outer, ids=[a]), "group_remove A by its GUID")
    ctx.expect(out.get("removedCount") == 1 and out.get("notOnCanvas") == [a] and out.get("undo"), f"group_remove: {out.raw[:300]}")
    ctx.expect("notMoved" not in ctx.ok(ctx.canvas("group_move", id=outer, dx=10, dy=0), "group_move again"),
               "group_move still names A")
    members = next(g for g in ctx.canvas("group_list")["groups"] if g["id"] == outer)["memberIds"]
    made_up = str(uuid.uuid4())
    bad = ctx.canvas("group_remove", id=outer, ids=[made_up])
    ctx.refused(bad, f"Nothing was changed: 1 of 1 ids did not resolve. ids[0] '{made_up}'", what="group_remove a made-up GUID")
    ctx.expect(bad.get("code") == "unresolved_ids" and (bad.get("unresolved") or [{}])[0].get("code") == "unknown_object",
               f"group_remove a made-up GUID: {bad.raw[:300]}")
    ctx.expect(next(g for g in ctx.canvas("group_list")["groups"] if g["id"] == outer)["memberIds"] == members,
               "the refused group_remove changed the group")


@check("tree-params", "tree checks param on a slider as on a component", ["038.3"])
def tree_params(ctx):
    slider, add = ctx.add("slider", "B"), ctx.add("Addition", "ADD")
    ctx.connect(slider, add, "A")
    ctx.solve()
    for spec, words in (("9", "Parameter index 9 is out of range for"), ("nope", "Parameter 'nope' not found on")):
        reply = ctx.inspect("tree", id=slider, param=spec)
        ctx.refused(reply, what=f"tree param={spec!r} on a slider")
        said = " ".join(reply.get("errors") or [])
        ctx.expect(words in said and f"Available: 0, 'Number Slider', '{ctx.n('B')}'" in said, f"tree param={spec!r}: {reply.raw[:300]}")
    for spec in ("0", ctx.n("B"), None):
        trees = ctx.ok(ctx.inspect("tree", id=slider, param=spec), f"tree param={spec!r}")["trees"]
        ctx.expect(len(trees) == 1 and trees[0]["side"] == "parameter" and trees[0]["id"] == slider, f"tree param={spec!r}: {trees}")
    for side, spec, port in (("input", "A", "A"), ("output", "R", "R (Result)")):
        trees = ctx.ok(ctx.inspect("tree", id=add, side=side, param=spec), f"tree {side} {spec}")["trees"]
        ctx.expect([t["port"] for t in trees] == [port], f"tree {side} param={spec!r}: {trees}")
    wide = ctx.inspect("tree", id=add, side="input", param="9")
    ctx.refused(wide, what="tree input param=9 on a component")
    ctx.expect("Parameter index 9 is out of range for the input side (0-1)" in " ".join(wide.get("errors") or []),
               f"tree input param=9: {wide.raw[:300]}")


@check("reader-replies", "trace's direction is checked; outputs counts nulls; reports lists scripts", ["038.4"])
def reader_replies(ctx):
    add = ctx.add("Addition")
    ctx.refused(ctx.inspect("trace", id=add, direction="sideways"), "direction must be 'upstream' or 'downstream' (got 'sideways')")
    script = ctx.add("C# Script", "NUL")
    ctx.ok(ctx.script("set", id=script, code="a = null;"), "set a script that gives a null")
    # Body-only C# has no Print, so the report comes from Python, whose print goes to out.
    talker = ctx.add("python", "TALK")
    ctx.ok(ctx.script("set", id=talker, code='print("smoke report")\na = 1'), "set a script that prints")
    ctx.solve()
    out = ctx.outputs(script, "a")
    ctx.expect(out.get("count") == 1 and out.get("nulls") == 1 and out.get("preview") == [], f"a null output: {out}")
    # Only this check's components: an operator's own script may print too.
    listed = [r for r in ctx.ok(ctx.inspect("reports"), "reports")["reports"] if r["componentId"] in (add, script, talker)]
    ctx.expect([(r["componentId"], r["param"], r["report"]) for r in listed] == [(talker, "out", "smoke report")],
               f"reports: {listed}")


@check("outline-named", "outline names a nickname it cannot print by id, and leaves a Quick Graph out of ends", ["038.5"],
       needs=["empty"])
def outline_named(ctx):
    slider, add, panel = ctx.add("slider"), ctx.add("Addition"), ctx.add("Panel")
    nick = f"Sum (m) {ctx.run.tag}"
    ctx.ok(ctx.canvas("rename", id=add, nickname=nick), "rename the addition")
    ctx.connect(slider, add, "A")
    ctx.connect(add, panel, "0", "R")
    ctx.solve()
    top = ctx.ok(ctx.canvas("outline"), "outline")
    network = " ".join(top.get("networks") or [])
    ctx.expect(f"named: {add[:8]} Addition" in network and (top.get("labels") or {}).get(add[:8]) == nick,
               f"outline: {top.raw[:500]}")
    ctx.expect(f"ends: {panel[:8]} Panel (1)" in network, f"the network's ends: {network}")
    graph = ctx.add("Quick Graph")
    ctx.connect(slider, graph)
    ctx.solve()
    again = " ".join(ctx.ok(ctx.canvas("outline"), "outline")["networks"])
    ctx.expect(graph[:8] not in again.split("ends:")[-1], f"the Quick Graph is under ends: {again}")


# ---- codes and candidates on a refused name (VRF-041) ----

@check("name-errors", "a refused name has a code and candidates, on every route that resolves one",
       ["041.2", "041.3", "041.4", "041.5", "041.6", "041.7"], needs=["empty"])
def name_errors(ctx):
    # Two unrenamed points share the default nickname 'Pt', and an unrenamed Addition is 'A+B'.
    points = [ctx.add("Params/Point"), ctx.add("Params/Point")]
    count, add = ctx.add("slider", "COUNT"), ctx.add("Addition")
    ctx.connect(count, add, "A")
    # Not SMK_POSTS_…: one so like the slider's SMK_COUNT_… draws a "Did you mean" and a second candidate.
    group = f"posts{ctx.run.tag}"
    posts = ctx.ok(ctx.canvas("group_create", name=group, ids=[count, add]), "group_create")["id"]
    pt = ctx.ok(ctx.canvas("info", id=points[0]), "info")["nickname"]
    plus = ctx.ok(ctx.canvas("info", id=add), "info")["nickname"]
    shared = f"'{pt}' is the nickname of 2 objects: {points[0][:8]} Point, {points[1][:8]} Point; name one by its id"

    def candidates(reply):
        return sorted(c["id"] for c in reply.get("candidates") or [])

    ctx.at("041.2")
    one = ctx.canvas("info", id=pt)
    ctx.refused(one, shared, what="info by a shared default nickname")
    ctx.expect(one.get("code") == "ambiguous_name" and candidates(one) == sorted(points), f"info {pt!r}: {one.raw[:400]}")
    ctx.expect(ctx.canvas("info", id=one["candidates"][0]["id"]).ok, "a candidate's id does not resolve")

    ctx.at("041.3")
    gone = ctx.canvas("delete", id=plus)
    ctx.refused(gone, f"'{plus}' is the default nickname of {add[:8]} Addition", what="delete by the Addition's default nickname")
    ctx.expect(gone.get("code") == "default_nickname" and candidates(gone) == [add], f"delete {plus!r}: {gone.raw[:400]}")
    ctx.expect(add in {o["id"] for o in ctx.objects()}, "the refused delete removed the Addition")

    ctx.at("041.4")
    end = ctx.wire("connect", sourceId=ctx.n("COUNT"), targetId="nope")
    ctx.refused(end, "Target: No object named 'nope'.", what="connect to a name that is not there")
    ctx.expect((end.get("code"), end.get("argument"), end.get("candidates")) == ("unknown_object", "targetId", []), f"connect: {end.raw[:300]}")

    ctx.at("041.5")
    both = ctx.canvas("enable", ids=[ctx.n("COUNT"), pt], enabled="true")
    ctx.refused(both, what="enable COUNT and the shared name")
    second = (both.get("results") or [{}, {}])[1]
    ctx.expect(both["results"][0]["success"] and second.get("code") == "ambiguous_name" and len(second.get("candidates") or []) == 2,
               f"enable: {both.raw[:500]}")
    before = ctx.ok(ctx.canvas("group_list"), "group_list")["count"]
    made = ctx.canvas("group_create", name=ctx.n("X"), ids=[ctx.n("COUNT"), pt])
    ctx.refused(made, "Nothing was changed: 1 of 2 ids did not resolve. ids[1]", what="group_create with the shared name")
    ctx.expect(made.get("code") == "unresolved_ids" and [u["index"] for u in made.get("unresolved") or []] == [1],
               f"group_create: {made.raw[:400]}")
    ctx.expect(ctx.canvas("group_list")["count"] == before, "the refused group_create made a group")
    trees = ctx.inspect("tree", ids=[ctx.n("COUNT"), pt])
    ctx.expect([t["id"] for t in trees.get("trees") or []] == [count] and [u["index"] for u in trees.get("unresolved") or []] == [1]
               and (trees.get("errors") or [""])[0].startswith("ids[1]: "), f"tree: {trees.raw[:500]}")
    value = ctx.canvas("get", id=count)["value"]
    nobody = ctx.doc("sweep", control="nope", values=[1], read=[ctx.n("COUNT")])
    ctx.refused(nobody, "control: No object named 'nope'.", what="sweep a control that is not there")
    ctx.expect((nobody.get("code"), nobody.get("argument")) == ("unknown_object", "control"), f"sweep: {nobody.raw[:300]}")
    unread = ctx.doc("sweep", control=ctx.n("COUNT"), values=[1], read=[pt])
    ctx.refused(unread, "Nothing was changed. read[0]: " + shared, what="sweep reading the shared name")
    ctx.expect((unread.get("code"), unread.get("argument")) == ("unresolved_ids", "read"), f"sweep: {unread.raw[:300]}")
    ctx.expect(ctx.canvas("get", id=count)["value"] == value, "a refused sweep moved the slider")

    ctx.at("041.6")
    for spec, words in ((group, f"No object named '{group}'. '{group}' is a group; group actions take its name"),
                        (posts, "is a group; this action works on components and parameters, not groups")):
        got = ctx.canvas("get", id=spec)
        ctx.refused(got, words, what=f"get {spec}")
        ctx.expect((got.get("code"), got.get("candidates")) == ("wrong_kind", []), f"get {spec}: {got.raw[:300]}")
    info = ctx.canvas("info", id=group)
    ctx.refused(info, what="info by the group's name")
    ctx.expect(info.get("code") == "unknown_object" and candidates(info) == [posts], f"info by the group's name: {info.raw[:300]}")

    ctx.at("041.7")
    ctx.ok(ctx.canvas("delete", id=add), "delete the Addition by its id")
    listed = next(g for g in ctx.ok(ctx.canvas("group_list"), "group_list")["groups"] if g["id"] == posts)
    ctx.expect(add in listed["memberIds"] and listed.get("notOnCanvas") == [add], f"group_list: {listed}")


# ---- bake's layer, a slider's expression, a bound that rounds (VRF-044) ----

@check("bake-current-layer", "bake with no layer uses Rhino's current layer, and one named creates it", ["044.1"],
       needs=["rhino"])
def bake_current_layer(ctx):
    circle = ctx.add("Curve/Circle")
    ctx.solve()
    # A bake with no layer says which layer is current, so it can be put back.
    old = ctx.ok(ctx.canvas("bake", id=circle), "bake with no layer")["layer"]
    walls = ctx.ok(ctx.scene("layer_create", name=ctx.n("Walls")), "layer_create")["fullPath"]
    inner = ctx.ok(ctx.scene("layer_create", name=ctx.n("Inner"), parent=walls), "layer_create")["fullPath"]
    baked = ctx.n("Baked")
    try:
        ctx.ok(ctx.scene("script", cmd=f'_-Layer _Current "{inner}" _Enter'), "make the inner layer current")
        first = ctx.ok(ctx.canvas("bake", id=circle), "bake with no layer")
        ctx.expect(first["layer"] == inner and first["bakedCount"] == 1, f"bake with no layer: {first.raw[:300]}")
        on = {o["id"]: o["layer"] for o in ctx.ok(ctx.scene("objects"), "objects")["objects"]}
        ctx.expect(on.get(first["objectIds"][0]) == ctx.n("Inner"), f"the circle is on {on.get(first['objectIds'][0])!r}")
        named = ctx.canvas("bake", id=circle, layer=baked)
        if named.ok:
            ctx.run.layers.append(baked)
        ctx.ok(named, "bake to a layer that is not there yet")
        ctx.expect(named.get("layer") == baked and baked in {e["fullPath"] for e in ctx.scene("layers")["layers"]},
                   f"bake layer={baked}: {named.raw[:300]}")
        ctx.expect(ctx.ok(ctx.canvas("bake", id=circle), "bake with no layer")["layer"] == inner,
                   "baking to a named layer changed the current layer")
    finally:
        ctx.ok(ctx.scene("script", cmd=f'_-Layer _Current "{old}" _Enter'), "put the current layer back")
    ctx.expect(ctx.ok(ctx.canvas("bake", id=circle), "bake with no layer")["layer"] == old, "the current layer was not put back")


@check("slider-expression", "a slider's own expression is set, read back and cleared", ["044.2"])
def slider_expression(ctx):
    slider = ctx.add("slider", "S", min=0, max=10, decimals=1)
    ctx.ok(ctx.canvas("set", id=slider, value="5"), "set the slider to 5")
    made = ctx.ok(ctx.canvas("modifier", id=slider, expression="x*2"), "modifier expression='x*2'")
    ctx.expect(made.get("changed") == ["expression"] and made.get("undo") == "Cordyceps: gh_canvas modifier",
               f"modifier: {made.raw[:300]}")
    ctx.solve()
    ctx.expect(ctx.outputs(slider, "Number Slider").get("preview") == ["10"], "the slider does not output 10")
    for action, extra in (("get", {}), ("config", {"decimals": 1})):
        reply = ctx.ok(ctx.canvas(action, id=slider, **extra), action)
        ctx.expect((reply.get("value"), reply.get("expression"), reply.get("sliderValue")) == (10, "x*2", 5),
                   f"{action}: {reply.raw[:300]}")
    info = ctx.ok(ctx.canvas("info", id=slider), "info")
    ctx.expect((info.get("modifiers") or {}).get("expression") == "x*2", f"info: {info.raw[:400]}")
    ctx.ok(ctx.canvas("modifier", id=slider, expression=""), "modifier expression=''")
    got = ctx.ok(ctx.canvas("get", id=slider), "get")
    ctx.expect(got.get("value") == 5 and "expression" not in got and "sliderValue" not in got, f"get after clearing: {got.raw[:300]}")


# Body-only C#: no tool sets a slider's type (config says so), so a script does, after the solution.
KIND = """
var s = (Grasshopper.Kernel.Special.GH_NumberSlider)Grasshopper.Instances.ActiveCanvas.Document.FindObject(new System.Guid("{target}"), true);
Grasshopper.Instances.ActiveCanvas.Document.ScheduleSolution(5, d => {{
  s.Slider.Type = Grasshopper.GUI.Base.GH_SliderAccuracy.{kind}; s.Slider.Minimum = {low}; s.Slider.Maximum = {high}; s.Slider.Value = {low};
  s.ExpireSolution(false); }});
a = 1;
"""


@check("slider-bound-rounds", "a bound that rounds to what the slider holds changes nothing and has no undo", ["044.3"])
def slider_bound_rounds(ctx):
    slider = ctx.add("slider", "S", min=0, max=10, decimals=1)
    same = ctx.ok(ctx.canvas("config", id=slider, max=10.04), "config max=10.04")
    ctx.expect(same.get("max") == 10 and "undo" not in same, f"config max=10.04: {same.raw[:300]}")
    up = ctx.ok(ctx.canvas("config", id=slider, max=12), "config max=12")
    ctx.expect(up.get("max") == 12 and up.get("undo"), f"config max=12: {up.raw[:300]}")
    for kind, high, word in (("Even", 4, "even"), ("Integer", 3, "whole")):
        typed = ctx.add("slider", kind)
        script = ctx.add("C# Script")
        ctx.ok(ctx.script("set", id=script, code=KIND.format(target=typed, kind=kind, low=2, high=high)), f"make a slider of type {kind}")
        ctx.solve()
        ctx.settle()  # the script changes the slider in a solution it schedules, which ends after the solve that ran it
        held = ctx.ok(ctx.canvas("config", id=typed), "config")
        ctx.need((held.get("min"), held.get("max")) == (2, high), f"the script did not set the {kind} slider: {held.raw[:300]}")
        kept = ctx.ok(ctx.canvas("config", id=typed, max=2), f"config max=2 on a {kind} slider")
        ctx.expect(kept.get("max") == high and "undo" not in kept, f"config max=2 on a {kind} slider: {kept.raw[:300]}")
        odd = ctx.ok(ctx.canvas("config", id=typed, value=3 if kind == "Even" else 2.5), f"config an odd value on a {kind} slider")
        ctx.expect(f"holds only {word} numbers" in (odd.get("note") or ""), f"the {kind} slider's note: {odd.raw[:400]}")


# ---- a batch is all or nothing, and matches the single actions (VRF-045) ----

def batch(ctx, steps, **more):
    """gh_canvas batch; what it made is the run's to remove."""
    reply = ctx.canvas("batch", steps=steps, **more)
    for entry in reply.get("results") or [] if reply.ok else []:
        if entry["action"] in ("add", "group_create"):
            ctx.run.own(entry["id"])
    return reply


def w_and_m(ctx):
    """The entry's canvas: a slider W (0 to 10) feeding a Multiplication M."""
    w, m = ctx.add("slider", "W", min=0, max=10), ctx.add("Multiplication", "M")
    ctx.connect(w, m, "A")
    return w, m


def unchanged(ctx, before, what):
    now = ({o["id"] for o in ctx.objects()}, ctx.canvas("group_list")["count"])
    ctx.expect(now == before, f"{what} changed the canvas")


@check("batch-done", "a batch adds, wires, sets, moves and groups in one call", ["045.1", "045.3"])
def batch_done(ctx):
    ctx.at("045.1")
    w, m = w_and_m(ctx)
    ring = ctx.n("Ring")
    done = batch(ctx, [
        {"action": "add", "type": "Number Slider", "x": 0, "y": 300, "max": 10, "value": 4, "ref": "r"},
        {"action": "add", "type": "Curve/Circle", "x": 250, "y": 300, "ref": "c"},
        {"action": "connect", "from": "r", "to": "c.Radius"},
        {"action": "set", "id": ctx.n("W"), "value": 7},
        {"action": "move", "id": ctx.n("M"), "x": 400, "y": 0},
        {"action": "group_create", "name": ring, "ids": ["r", "c"]}], timeout=30)
    ctx.ok(done, "the batch")
    results = done.get("results") or []
    ctx.expect([(e["step"], e["action"]) for e in results] == list(enumerate(["add", "add", "connect", "set", "move", "group_create"])),
               f"results: {done.raw[:600]}")
    ctx.expect((done.get("solve") or {}).get("state") == "completed" and done.get("undo") == "Cordyceps: gh_canvas batch",
               f"the batch's solve and undo: {done.get('solve')}, {done.get('undo')}")
    if len(results) == 6:
        slider, circle, group = results[0]["id"], results[1]["id"], results[5]["id"]
        ids = {o["id"] for o in ctx.objects()}
        ctx.expect({slider, circle} <= ids and results[3]["id"] == w and results[4]["id"] == m, f"the results' ids: {results}")
        ctx.expect(results[0].get("value") == 4, f"the slider's result: {results[0]}")
        ctx.expect(ctx.outputs(circle).get("preview") == ["Circle(R:4.00 mm)"], "the circle's radius is not 4")
        ctx.expect(ctx.canvas("get", id=w).get("value") == 7, "W does not hold 7")
        ctx.expect(ctx.canvas("info", id=m).get("x") == 400, "M did not move to x=400")
        listed = next((g for g in ctx.canvas("group_list")["groups"] if g["id"] == group), {})
        ctx.expect(listed.get("name") == ring and sorted(listed.get("memberIds") or []) == sorted([slider, circle]), f"the group: {listed}")
        wired = {(c["source"]["componentId"], c["target"]["componentId"], c["target"]["param"])
                 for c in ctx.wire("list")["connections"]}
        ctx.expect((slider, circle, "Radius") in wired, f"the batch's wire: {wired}")

    ctx.at("045.3")
    first = batch(ctx, [{"action": "add", "type": "Curve/Circle", "x": 600, "y": 300, "ref": "c"},
                        {"action": "add", "type": "Number Slider", "x": 400, "y": 300, "ref": "r"},
                        {"action": "connect", "from": "r", "to": "c.Radius"}])
    ctx.ok(first, "a batch that adds the target first")
    made = [e.get("id") for e in first.get("results") or []]
    wired = {(c["source"]["componentId"], c["target"]["componentId"]) for c in ctx.wire("list")["connections"]}
    ctx.expect(len(made) == 3 and (made[1], made[0]) in wired, f"the wire into the circle added first: {first.raw[:400]}")


@check("batch-nothing", "a batch with mistakes changes nothing and lists every fault", ["045.4"])
def batch_nothing(ctx):
    w_and_m(ctx)
    before = ({o["id"] for o in ctx.objects()}, ctx.canvas("group_list")["count"])
    wrong = ctx.n("W") + "x"
    bad = batch(ctx, [
        {"action": "add", "type": "Number Slider", "x": 0, "y": 300, "max": 10, "value": 4, "ref": "r"},
        {"action": "add", "type": "Circle", "x": 250, "y": 300, "ref": "c"},
        {"action": "connect", "from": "r", "to": "c.Radius"},
        {"action": "set", "id": wrong, "value": 7},
        {"action": "move", "id": ctx.n("M"), "x": 400, "y": 0},
        {"action": "group_create", "name": ctx.n("Ring"), "ids": ["r", "c"]}], timeout=30)
    ctx.refused(bad, "Nothing was changed: 2 of 6 step(s) cannot be done (failed). 2 more step(s) were not checked",
                what="a batch with two mistakes")
    failed = bad.get("failed") or []
    ctx.expect([(f["step"], f.get("argument"), f.get("code")) for f in failed] == [(1, "type", "ambiguous_name"), (3, "id", "unknown_object")],
               f"failed: {bad.raw[:800]}")
    if failed:
        ctx.expect([x["use"] for x in failed[0].get("matches") or []] == ["Curve/Circle", "Params/Circle"], f"the matches: {failed[0]}")
    ctx.expect(bad.get("notChecked") == [{"step": 2, "action": "connect", "dependsOn": [1]},
                                         {"step": 5, "action": "group_create", "dependsOn": [1]}], f"notChecked: {bad.get('notChecked')}")
    ctx.expect("undo" not in bad, "the refused batch names an undo step")
    unchanged(ctx, before, "the refused batch")


@check("batch-order", "a batch's steps run in order, and a later one is checked against the earlier", ["045.5", "045.6"])
def batch_order(ctx):
    ctx.at("045.5")
    done = batch(ctx, [{"action": "add", "type": "Number Slider", "x": 0, "y": 500, "max": 10, "ref": "s"},
                       {"action": "set", "id": "s", "value": 8}, {"action": "set", "id": "s", "value": 3}])
    ctx.ok(done, "add, set 8, set 3")
    if done.ok:
        ctx.expect(ctx.canvas("get", id=done["results"][0]["id"]).get("value") == 3, "the slider does not hold 3")
    before = ({o["id"] for o in ctx.objects()}, ctx.canvas("group_list")["count"])
    over = batch(ctx, [{"action": "add", "type": "Number Slider", "x": 0, "y": 600, "max": 10, "ref": "s"},
                       {"action": "set", "id": "s", "value": 50}])
    ctx.refused(over, "Nothing was changed: 1 of 2 step(s) cannot be done (failed).", what="a set beyond the slider the batch adds")
    ctx.expect([(f["step"], f.get("argument"), f["error"]) for f in over.get("failed") or []] == [(1, "value", "Value 50 out of range [0, 10]")],
               f"failed: {over.raw[:400]}")
    unchanged(ctx, before, "the refused batch")

    ctx.at("045.6")
    loop = batch(ctx, [{"action": "add", "type": "Multiplication", "x": 0, "y": 700, "ref": "a"},
                       {"action": "add", "type": "Multiplication", "x": 200, "y": 700, "ref": "b"},
                       {"action": "connect", "from": "a", "to": "b.A"}, {"action": "connect", "from": "b", "to": "a.A"}])
    ctx.refused(loop, "Nothing was changed: 1 of 4 step(s) cannot be done (failed).", what="a loop the batch makes")
    failed = loop.get("failed") or [{}]
    ctx.expect(len(failed) == 1 and failed[0].get("step") == 3 and "argument" not in failed[0] and failed[0].get("error", "").startswith(
        "This wire closes a loop: a (Multiplication) → b (Multiplication) → a (Multiplication) (part of it is wired by earlier entries of this call)"),
        f"failed: {loop.raw[:500]}")
    unchanged(ctx, before, "the refused loop")


@check("batch-existing", "a batch wires a new object into one already there", ["045.7"])
def batch_existing(ctx):
    w, m = w_and_m(ctx)
    done = batch(ctx, [{"action": "add", "type": "Number Slider", "x": 0, "y": 800, "ref": "q"},
                       {"action": "connect", "from": "q", "to": ctx.n("M") + ".B"}], timeout=30)
    ctx.ok(done, "add a slider and wire it to M.B")
    ctx.expect((done.get("solve") or {}).get("state") == "completed", f"the batch's solve: {done.get('solve')}")
    wires = {(c["source"]["componentId"], c["target"]["param"]) for c in ctx.wire("list", id=m)["connections"]}
    q = (done.get("results") or [{}])[0].get("id")
    ctx.expect(wires == {(w, "A"), (q, "B")}, f"M's wires: {wires}")
    ctx.expect(ctx.outputs(m).get("preview") == ["0.25"], "M did not recompute to 0.5 × 0.5")


@check("batch-scheduled", "a batch without timeout returns before the solve; with the solver off it says so", ["045.8"])
def batch_scheduled(ctx):
    slider = ctx.add("slider", "D", min=0, max=60, value=0, decimals=0)
    slow = ctx.add("C# Script")
    ctx.ok(ctx.script("set", id=slow, code="System.Threading.Thread.Sleep((int)(System.Convert.ToDouble(x) * 1000)); a = x;"),
           "set the slow script")
    ctx.connect(slider, slow, "x")
    ctx.solve()
    start = time.monotonic()
    quick = batch(ctx, [{"action": "set", "id": slider, "value": 3}])
    took = time.monotonic() - start
    ctx.ok(quick, "a batch with no timeout")
    ctx.expect((quick.get("solve") or {}).get("state") == "scheduled", f"the batch's solve: {quick.get('solve')}")
    # The solve's state decides the step; how long the reply took is only noted, since a loaded host stalls.
    ctx.note(f"the batch answered in {took:.2f} s, beside the 3 s solve it scheduled")
    ctx.settle()
    ctx.expect(ctx.outputs(slow, "a").get("preview") == ["3"], "the scheduled solve did not run")
    ctx.ok(ctx.canvas("set", id=slider, value="0"), "put the delay back")
    ctx.solve()
    ctx.ok(ctx.doc("solver", enabled="false"), "solver off")
    try:
        off = batch(ctx, [{"action": "add", "type": "Panel", "x": 0, "y": 900}])
        ctx.ok(off, "a batch with the solver off")
        ctx.expect((off.get("solve") or {}).get("state") == "solver_disabled", f"the batch's solve: {off.get('solve')}")
    finally:
        ctx.ok(ctx.doc("solver", enabled="true"), "solver on")


@check("batch-busy", "a batch of 200 adds, and how long it holds Rhino", ["045.9"])
def batch_busy(ctx):
    steps = [{"action": "add", "type": "Panel", "x": 200 * (i % 20), "y": 2000 + 150 * (i // 20)} for i in range(200)]
    start = time.monotonic()
    done = batch(ctx, steps, timeout=60)
    took = time.monotonic() - start
    ctx.ok(done, "200 adds")
    ctx.expect(len(done.get("results") or []) == 200, f"{len(done.get('results') or [])} results, not 200")
    ctx.note(f"200 adds held the call {took * 1000:.0f} ms; the solve after them took {(done.get('solve') or {}).get('elapsedMs')} ms")


@check("single-actions", "the single actions still answer as before, beside the batch", ["045.10"])
def single_actions(ctx):
    slider = ctx.add("slider", "S", max=10, value=4)
    ctx.expect(ctx.canvas("get", id=slider).get("value") == 4, "the slider does not hold 4")
    ctx.refused(ctx.canvas("add", type="slider", x=0, y=900, max=10, value=50), "Value 50 out of range [0, 10]",
                what="add with a value beyond its range")
    panel = ctx.add("Panel")
    where = ctx.ok(ctx.canvas("info", id=panel), "info")
    same = ctx.ok(ctx.canvas("move", id=panel, x=where["x"], y=where["y"]), "move to where it is")
    ctx.expect("undo" not in same, f"a move to where it is: {same.raw[:200]}")
    moved = ctx.ok(ctx.canvas("move", id=panel, x=where["x"] + 10, y=where["y"]), "move")
    ctx.expect(moved.get("undo") == "Cordyceps: gh_canvas move" and moved.get("x") == where["x"] + 10, f"move: {moved.raw[:200]}")
    made = ctx.ok(ctx.canvas("group_create", name=ctx.n("G"), ids=[panel], color="#ff0000"), "group_create with a colour")
    ctx.expect(made.get("color") == "#FF0000" and made.get("memberIds") == [panel], f"group_create: {made.raw[:300]}")
    # A group's move is refused on purpose: a group has no position of its own (VRF-046 step 5).
    alone = ctx.canvas("move", id=made["id"], x=100, y=100)
    ctx.refused(alone, what="move a group")
    entry = (alone.get("results") or [{}])[0]
    ctx.expect(entry.get("code") == "wrong_kind" and "Move the members with gh_canvas(action='group_move'" in entry.get("error", ""),
               f"move a group: {alone.raw[:400]}")
    together = batch(ctx, [{"action": "group_create", "name": ctx.n("G2"), "ids": [panel], "color": "#0000ff", "ref": "g"},
                           {"action": "move", "id": "g", "x": 10, "y": 0}])
    ctx.refused(together, what="group_create and move it, in a batch")
    failed = together.get("failed") or [{}]
    ctx.expect([(f.get("step"), f.get("argument"), f.get("code")) for f in failed] == [(1, "id", "wrong_kind")]
               and failed[0].get("error", "").startswith(f"'{ctx.n('G2')}' (g) is a group; Grasshopper draws it around its members"),
               f"the batch: {together.raw[:500]}")
    a, b = ctx.add("Addition", "A1"), ctx.add("Addition", "A2")
    ctx.connect(a, b, "A", "R")
    ctx.refused(ctx.wire("connect", sourceId=b, targetId=a, sourceParam="R", targetParam="A"), "This wire closes a loop",
                what="a connect that closes a loop")
    ctx.expect(ctx.ok(ctx.wire("validate", sourceId=slider, targetId=a, targetParam="B"), "validate").get("valid") is True,
               "validate refused a good wire")
    ctx.expect((ctx.solve().get("solve") or {}).get("state") == "completed", "recompute does not report its solve")


@check("delete-wired", "deleting a wired component leaves no error, and what it fed recomputes", ["045.11"], needs=["empty"])
def delete_wired(ctx):
    slider, times, panel = ctx.add("slider"), ctx.add("Multiplication"), ctx.add("Panel")
    ctx.connect(slider, times, "A")
    ctx.connect(times, panel, "0", "R")
    ctx.solve()
    ctx.expect(ctx.outputs(panel).get("preview") == ["0.5"], "the panel does not show what the multiplication gives")
    errors = lambda: [e for e in ctx.ok(ctx.inspect("log"), "log")["entries"] if e["level"] == "ERROR"]
    known = len(errors())
    ctx.ok(ctx.canvas("delete", id=times), "delete the multiplication")
    ctx.settle()
    ctx.expect(len(errors()) == known, f"the delete logged an error: {errors()[known:]}")
    ctx.expect(ctx.outputs(panel).get("preview") == ["Double click to edit panel content…"], "the panel did not recompute")


@check("batch-both-ends", "a connect step with both ends wrong names both; gh_wire names the source", ["045.12"])
def batch_both_ends(ctx):
    w_and_m(ctx)
    both = batch(ctx, [{"action": "connect", "from": "nobody", "to": ctx.n("M") + ".Zed"}])
    ctx.refused(both, what="a connect step with both ends wrong")
    failed = both.get("failed") or []
    ctx.expect([(f["step"], f.get("argument"), f.get("code")) for f in failed] == [(0, "from", "unknown_object"), (0, "to", None)],
               f"failed: {both.raw[:600]}")
    if len(failed) == 2:
        ctx.expect(failed[0]["error"] == "Source: No object named 'nobody'." and failed[1].get("availableInputs") == ["A", "B"]
                   and failed[1]["error"].startswith(f"Target: Parameter 'Zed' not found on the input side of '{ctx.n('M')}'"),
                   f"failed: {failed}")
    one = ctx.wire("connect", sourceId="nobody", targetId=ctx.n("M"), targetParam="Zed")
    ctx.refused(one, "Source: No object named 'nobody'.", what="gh_wire connect with both ends wrong")
    ctx.expect(one.get("argument") == "sourceId" and "Target" not in one.error, f"gh_wire connect: {one.raw[:300]}")


# ---- a call uses every argument it is given, or is refused (VRF-046) ----

@check("save-unused", "save refuses a timeout it would not use, and without it writes a copy", ["046.1"], needs=["empty"])
def save_unused(ctx):
    # Only on a canvas that started empty: a run never saves someone's work, even as a copy.
    path = os.path.join(ctx.run.workdir, f"{ctx.n('save')}.gh")
    before = ctx.ok(ctx.doc("info"), "info")
    timed = ctx.doc("save", path=path, timeout=5)
    ctx.refused(timed, "'save' has no argument 'timeout'. It takes path. Nothing was run.", what="save with a timeout")
    ctx.expect((timed.get("code"), timed.get("unused")) == ("unused_argument", ["timeout"]), f"save: {timed.raw[:300]}")
    ctx.expect(not os.path.exists(path), "the refused save wrote the file")
    try:
        ctx.ok(ctx.doc("save", path=path), "save")
        ctx.expect(os.path.exists(path), "save wrote no file")
    finally:
        if os.path.exists(path):
            os.remove(path)
    after = ctx.ok(ctx.doc("info"), "info")
    ctx.expect((after.get("filePath"), after.get("displayName")) == (before.get("filePath"), before.get("displayName")),
               f"save changed the document's own file: {after.get('filePath')!r}")


@check("unused-arguments", "an argument a call would not use is refused, and nothing is done",
       ["046.2", "046.3", "046.4", "046.7", "046.9"])
def unused_arguments(ctx):
    ctx.at("046.2")
    panel = ctx.add("Panel")
    delete = (ctx.canvas("help").get("actions") or {}).get("delete") or {}  # help has no success field
    ctx.expect(delete.get("conditions") == ["id: not used when 'ids' is given"], f"delete's help: {delete}")

    ctx.at("046.3")
    both = ctx.canvas("delete", id=panel, ids=[panel])
    ctx.refused(both, "'id' is not used when 'ids' is given. Nothing was run.", what="delete with id and ids")
    ctx.expect((both.get("code"), both.get("unused")) == ("unused_argument", ["id"]), f"delete: {both.raw[:300]}")
    ctx.expect(panel in {o["id"] for o in ctx.objects()}, "the refused delete removed the panel")

    ctx.at("046.4")
    count = len(ctx.objects())
    valued = ctx.canvas("add", type="Panel", x=0, y=100, value="hi")
    ctx.refused(valued, "'value' is not used when adding 'Panel'; add takes min, max, value, decimals for a Number Slider only.",
                what="add a panel with a value")
    ctx.expect((valued.get("code"), valued.get("unused")) == ("unused_argument", ["value"]), f"add: {valued.raw[:300]}")
    ctx.expect(len(ctx.objects()) == count, "the refused add made a panel")
    slider = ctx.add("Number Slider", "S", min=0, max=10, value=4)
    ctx.expect(ctx.canvas("get", id=slider).get("value") == 4, "the slider does not hold 4")

    ctx.at("046.7")
    count = len(ctx.objects())
    step = ctx.canvas("batch", steps=[{"action": "add", "type": "Panel", "x": 0, "y": 0, "min": 1}])
    ctx.refused(step, "Nothing was changed: 1 of 1 step(s) cannot be done (failed).", what="a batch step with min on a panel")
    ctx.expect([(f["step"], f.get("argument"), f.get("code"), f.get("unused")) for f in step.get("failed") or []]
               == [(0, "min", "unused_argument", ["min"])], f"the batch: {step.raw[:400]}")
    ctx.expect(len(ctx.objects()) == count, "the refused batch added something")

    ctx.at("046.9")
    values = ctx.add("Value List", "V")
    held = (ctx.canvas("config", id=slider).raw, ctx.canvas("get", id=values).raw)
    items = ctx.canvas("config", id=slider, items=[{"name": "A", "value": "1"}])
    ctx.refused(items, "'items' is not used on a slider; it configures a value list.", what="config items on a slider")
    low = ctx.canvas("config", id=values, min=0)
    ctx.refused(low, "'min' is not used on a value list; config takes them for a slider.", what="config min on a value list")
    ctx.expect((items.get("unused"), low.get("unused")) == (["items"], ["min"]) and items.get("code") == low.get("code") == "unused_argument",
               f"config: {items.raw[:200]} / {low.raw[:200]}")
    ctx.expect((ctx.canvas("config", id=slider).raw, ctx.canvas("get", id=values).raw) == held, "a refused config changed one")


@check("positions", "a group has no position, and a position beyond the canvas is refused", ["046.5", "046.6"])
def positions(ctx):
    ctx.at("046.5")
    panel = ctx.add("Panel")  # no nickname, as the entry's panel
    group = ctx.ok(ctx.canvas("group_create", name=ctx.n("G"), ids=[panel]), "group_create")["id"]
    start = ctx.ok(ctx.canvas("info", id=panel), "info")
    x, y = start["x"], start["y"]
    moved = ctx.canvas("move", id=group, x=500, y=500)
    ctx.refused(moved, what="move a group")
    entry = (moved.get("results") or [{}])[0]
    ctx.expect(entry.get("code") == "wrong_kind" and "Move the members with gh_canvas(action='group_move'" in entry.get("error", ""),
               f"move a group: {moved.raw[:400]}")
    # A single failed id also puts its error and code at the top of the reply.
    ctx.expect(moved.get("code") == "wrong_kind" and moved.get("error") == entry.get("error"), f"move a group, the top: {moved.raw[:300]}")
    ctx.expect(x_of(ctx, panel) == x, "the refused move moved the panel")
    ctx.ok(ctx.canvas("group_move", id=group, dx=50, dy=0), "group_move")
    ctx.expect(x_of(ctx, panel) == x + 50, "group_move did not move the panel 50 to the right")

    ctx.at("046.6")
    view = ctx.ok(ctx.canvas("view"), "view")
    far = ctx.canvas("move", id=panel, x=1e39, y=0)
    ctx.refused(far, "'x' is 1E+39, which is beyond what the canvas can hold (3.4E+38 either way)", what="move to x=1e39")
    off = ctx.canvas("view", centerX=1e39)
    ctx.refused(off, "'centerX' is 1E+39, which is beyond what the canvas can hold (3.4E+38 either way)", what="view centerX=1e39")
    ctx.expect(x_of(ctx, panel) == x + 50, "the refused move moved the panel")
    now = ctx.ok(ctx.canvas("view"), "view")
    ctx.expect((now["centerX"], now["centerY"], now["zoom"]) == (view["centerX"], view["centerY"], view["zoom"]), "the refused view moved it")
    try:
        first = ctx.canvas("group_move", id=group, dx=3e38, dy=0)
        ctx.note(f"the first group_move by 3e38 {'succeeded' if first.ok else 'was refused: ' + first.error}")
        second = ctx.canvas("group_move", id=group, dx=3e38, dy=0)
        ctx.refused(second, "off the canvas: its 'x' is 6E+38, which is beyond what the canvas can hold (3.4E+38 either way). Nothing was moved.",
                    what="a second group_move by 3e38")
        ctx.differs(panel[:8] in second.error, f"the refusal names the panel only by its nickname, which is empty: {second.error!r}",
                    "the second is refused naming the panel")
    finally:
        ctx.ok(ctx.canvas("move", id=panel, x=x, y=y), "move the panel back")


@check("zoomable-index", "zoomable refuses a negative index and adds at the end without one", ["046.8"])
def zoomable_index(ctx):
    merge = ctx.add("Merge")
    before = [p["name"] for p in ctx.ports(merge)]
    ctx.refused(ctx.canvas("zoomable", id=merge, side="input", operation="add", index=-3),
                "'index' must be 0 or more; got -3. Leave it out for the last position.", what="zoomable index=-3")
    ctx.expect([p["name"] for p in ctx.ports(merge)] == before == ["Data 1", "Data 2"], "the refused zoomable changed the inputs")
    added = ctx.ok(ctx.canvas("zoomable", id=merge, side="input", operation="add"), "zoomable add")
    ctx.expect((added.get("index"), added.get("parameterName"), added.get("newCount")) == (2, "Data 3", 3), f"zoomable: {added.raw[:300]}")


# ---- names give the component they mean; a script that runs nothing says so (VRF-029) ----

# Body-only C#: each object's instance and type GUIDs. No tool reports an object's type GUID.
TYPE_IDS = """
var ids = new System.Collections.Generic.List<string>();
foreach (var o in Grasshopper.Instances.ActiveCanvas.Document.Objects) ids.Add(o.InstanceGuid + " " + o.ComponentGuid);
a = ids;
"""


def type_ids(ctx):
    """{instance id: type GUID} of what is on the canvas, read by a script."""
    reader = ctx.add("C# Script", "IDS")
    ctx.ok(ctx.script("set", id=reader, code=TYPE_IDS), "set the GUID reader")
    ctx.solve()
    return dict(line.split(" ") for line in ctx.outputs(reader, "a")["preview"])


@check("type-names", "filter and the python names create the components they mean", ["029.1", "029.2"], needs=["empty"])
def type_names(ctx):
    made = {spelling: ctx.add(spelling) for spelling in ("filter", "python", "ghpython", "Python 3 Script", "Maths/Script")}
    ctx.at("029.1")
    found = type_ids(ctx)
    ctx.expect(found.get(made["filter"]) == "eeafc956-268e-461d-8e73-ee05c6f72c01", f"filter made {found.get(made['filter'])}")
    ctx.at("029.2")
    for spelling in ("python", "ghpython", "Python 3 Script"):
        outputs = [p["name"] for p in ctx.ports(made[spelling], "outputs")]
        ctx.expect(found.get(made[spelling]) == "719467e6-7cf5-4848-99b0-c5dd57e5442c" and outputs == ["out", "a"],
                   f"{spelling!r} made {found.get(made[spelling])} with outputs {outputs}")
    ctx.expect(found.get(made["Maths/Script"]) == "c9b2d725-6f87-4b07-af90-bd9aefef68eb", f"Maths/Script made {found.get(made['Maths/Script'])}")


@check("python-body", "a plain Python body runs, and configure keeps out first", ["029.3"])
def python_body(ctx):
    py = ctx.add("python")
    set_ = ctx.ok(ctx.script("set", id=py, code="a = 1 + 2"), "set a plain Python body")
    ctx.expect(set_.get("rebuilt") is True and "languageWarning" not in set_, f"set: {set_.raw[:300]}")
    ctx.solve()
    ctx.expect(ctx.outputs(py, "a").get("preview") == ["3"], "a is not 3")
    ctx.ok(ctx.script("configure", id=py, inputs=[{"name": "n", "type": "int"}], outputs=[{"name": "r"}], code="r = n"), "configure")
    ctx.expect([p["name"] for p in ctx.ports(py, "outputs")] == ["out", "r"], "out is not output 0 with r after it")


@check("run-script-trap", "a C# RunScript that is never called warns; correct scripts do not", ["029.4", "029.5"])
def run_script_trap(ctx):
    ctx.at("029.4")
    for code, compiles in (("void RunScript(object x, object y, ref object a) { a = 1; }", True),
                           ("private void RunScript(object x, object y, ref object a) { a = 1; }", False)):
        trap = ctx.add("c#")
        told = ctx.ok(ctx.script("set", id=trap, code=code), "set a RunScript that is never called")
        ctx.expect(told.get("runScriptWarning", "").startswith("This code only defines RunScript and never calls it"), f"set: {told.raw[:300]}")
        ctx.solve()
        a = ctx.outputs(trap, "a")
        ctx.expect(a.get("preview") == [] and a.get("count") == a.get("nulls", 0), f"a is not empty: {a}")
        health = ctx.health_of(trap)
        if compiles:
            ctx.expect((health["status"], health["message"]) == ("OK", ""), f"the component shows {health}")
        else:
            # The entry's own code: a top-level local function cannot be private, so it does not compile,
            # and the warning's "no error is reported" is not so.
            ctx.differs(health["status"] == "OK" or "no error is reported" not in told["runScriptWarning"],
                        f"runScriptWarning says no error is reported, but the component shows {health['status']}: {health['message']!r}",
                        "after a recompute a is empty and the component shows no message")

    ctx.at("029.5")
    fresh = ctx.add("c#")
    template = ctx.ok(ctx.script("get", id=fresh), "get a fresh C# Script")["source"]
    for code, what in ((template, "its own template"), ("a = 1;", "a = 1;")):
        back = ctx.ok(ctx.script("set", id=fresh, code=code), f"set {what}")
        ctx.expect("runScriptWarning" not in back, f"set {what} warns: {back.get('runScriptWarning')}")
        ctx.solve()
        ctx.expect(ctx.health_of(fresh)["status"] == "OK", f"{what} does not run")
    ctx.expect(ctx.outputs(fresh, "a").get("preview") == ["1"], "a = 1; did not run")


INSTANCE = """using System;
using Grasshopper.Kernel;
public class Script_Instance : GH_ScriptInstance
{
  private void RunScript(object x, ref object b)
  {
    b = x;
  }
}
"""


@check("script-routes", "set and configure keep the built-in output and the wires", ["029.6"])
def script_routes(ctx):
    slider, script, panel = ctx.add("slider"), ctx.add("C# Script", "SC"), ctx.add("Panel")
    ctx.connect(slider, script, "x")
    ctx.connect(script, panel, "0", "a")

    def wired():
        return {(c["source"]["componentId"], c["source"]["param"], c["target"]["componentId"], c["target"]["param"])
                for c in ctx.wire("list")["connections"]}
    ctx.ok(ctx.script("set", id=script, code="a = x;"), "set a top-level script")
    shaped = ctx.ok(ctx.script("configure", id=script, inputs=[{"name": "x"}, {"name": "z"}]), "configure x, z")
    ctx.expect([p["name"] for p in ctx.ports(script)] == ["x", "z"] and ctx.ports(script, "outputs")[0]["name"] == "out",
               f"configure: {shaped.raw[:300]}")
    ctx.expect((slider, "Number Slider", script, "x") in wired(), "configure dropped the slider's wire")
    classed = ctx.ok(ctx.script("set", id=script, code=INSTANCE), "set a Script_Instance class")
    ctx.expect([p["name"] for p in ctx.ports(script, "outputs")] == ["out", "b"], "out is not output 0 with b after it")
    ctx.expect((slider, "Number Slider", script, "x") in wired(), "the class dropped the slider's wire")
    lost = classed.get("lostConnections") or []
    ctx.expect([(w["sourceParam"], w["targetId"], w["side"]) for w in lost] == [("a", panel, "output")], f"lostConnections: {lost}")
    ctx.expect("ports changed while the call was running" not in shaped.raw + classed.raw, "a call says the ports changed under it")


@check("script-default-nickname", "a port-dropping set or configure by default nickname is refused", ["029.7"], needs=["empty"])
def script_default_nickname(ctx):
    script = ctx.add("C# Script")  # the only one, so 'C#' names it
    ctx.ok(ctx.script("set", id="C#", code="int q = 1;"), "set by default nickname, dropping nothing")
    before = ctx.ok(ctx.script("info", id=script), "info").raw
    for action, args, gone in (("set", {"code": "void RunScript(object x, ref object b) { }"}, "input 'y' and output 'a', and every wire on them"),
                               ("configure", {"inputs": [{"name": "x"}]}, "input 'y', and every wire on it")):
        reply = ctx.script(action, id="C#", **args)
        ctx.refused(reply, f"This call removes {gone}, so nothing was changed. 'C#' is the default nickname of {script[:8]} C# Script",
                    what=f"a port-dropping {action} by default nickname")
        ctx.expect(reply.get("code") == "default_nickname", f"{action}: {reply.raw[:300]}")
    ctx.expect(ctx.script("info", id=script).raw == before, "a refused call changed the script")


@check("script-info", "gh_script info reports modifiers, optional and access", ["029.8"])
def script_info(ctx):
    script = ctx.add("C# Script")
    ctx.ok(ctx.canvas("modifier", id=script, side="input", param="x", mapping="graft"), "graft x")
    x = ctx.ok(ctx.script("info", id=script), "gh_script info")["inputs"][0]
    ctx.expect((x["name"], x["modifiers"]["mapping"], x.get("optional"), x.get("access")) == ("x", "graft", True, "item"), f"x: {x}")


# ---- the gh_inspect readers (VRF-031) ----

@check("grafted-outputs", "outputs on a grafted tree counts every branch and previews the first ten", ["031.1"])
def grafted_outputs(ctx):
    count, series, number = ctx.add("slider", "N", min=0, max=20, value=12, decimals=0), ctx.add("Series"), ctx.add("Params/Number", "NUM")
    ctx.connect(count, series, "C")
    ctx.connect(series, number, "0", "0")
    ctx.ok(ctx.canvas("modifier", id=number, mapping="graft"), "graft the parameter")
    ctx.solve()
    out = ctx.outputs(number)
    ctx.expect((out.get("count"), out.get("branches"), out.get("preview"), out.get("truncated"))
               == (12, 12, [str(n) for n in range(10)], True), f"outputs: {out}")
    script = ctx.add("C# Script")
    ctx.ok(ctx.script("set", id=script, code="a = null;"), "a script whose output holds a null")
    ctx.solve()
    held = ctx.outputs(script, "a")
    ctx.expect((held.get("count"), held.get("nulls"), held.get("preview")) == (1, 1, []), f"a null output: {held}")


@check("trace-diamond", "trace lists each object of a diamond once, by any name for the start", ["031.4", "031.10"])
def trace_diamond(ctx):
    ctx.at("031.4")
    slider = ctx.add("slider", "D")
    left, right, end = ctx.add("Addition", "L"), ctx.add("Addition", "R2"), ctx.add("Addition", "E")
    for source, target, port in ((slider, left, "A"), (slider, right, "A"), (left, end, "A"), (right, end, "B")):
        ctx.connect(source, target, port)
    ctx.solve()
    for start, direction, others in ((end, "upstream", {slider, left, right}), (slider, "downstream", {left, right, end})):
        found = ctx.ok(ctx.inspect("trace", id=start, direction=direction), f"trace {direction}")
        ids = [row["id"] for row in found.get("trace") or []]
        ctx.expect(sorted(ids) == sorted(others) and found.get("count") == len(ids), f"trace {direction}: {found.raw[:600]}")

    ctx.at("031.10")
    def body(reply):
        return {k: v for k, v in reply.items() if k not in ("status", "host_status")}
    replies = [body(ctx.ok(ctx.inspect("trace", id=spec, direction="upstream"), f"trace {spec}")) for spec in (ctx.n("E"), end[:8], end)]
    ctx.expect(replies[0] == replies[1] == replies[2], "trace by nickname, prefix and GUID differ")
    group = ctx.ok(ctx.canvas("group_create", name=ctx.n("G"), ids=[left]), "group_create")["id"]
    refused = ctx.inspect("trace", id=group)
    ctx.refused(refused, f"'{ctx.n('G')}' ({group}) is a group; this action works on components and parameters, not groups",
                what="trace a group")
    ctx.expect(refused.get("code") == "wrong_kind", f"trace a group: {refused.raw[:300]}")


# ---- stored slider values, Expression formulas and port expressions (VRF-037) ----

ROUNDED = "a slider keeps only what its range and precision allow"


def rounded(ctx, reply, value, requested, what):
    """A reply that held another number than was asked: value, requested and the note."""
    ctx.expect(reply.get("value") == value and reply.get("requested") == requested and ROUNDED in (reply.get("note") or ""),
               f"{what}: {reply.raw[:400]}")


@check("slider-rounds", "a slider rounds what it cannot hold and says so; a value it already holds records nothing",
       ["037.1", "037.2"])
def slider_rounds(ctx):
    ctx.at("037.1")
    added = ctx.ok(ctx.canvas("add", type="slider", x=0, y=2000, nickname=ctx.n("S"), min=0, max=10, decimals=0, value="2.5"),
                   "add value='2.5'")
    slider = added["id"]
    rounded(ctx, added, 3.0, "2.5", "add value='2.5' on whole numbers")
    rounded(ctx, ctx.ok(ctx.canvas("set", id=slider, value="7.7"), "set 7.7"), "8", "7.7", "set value='7.7'")
    exact = ctx.ok(ctx.canvas("set", id=slider, value="4"), "set 4")
    ctx.expect(exact.get("value") == "4" and "requested" not in exact and "note" not in exact, f"set value='4': {exact.raw[:300]}")
    rounded(ctx, ctx.ok(ctx.canvas("config", id=slider, value="5.6"), "config 5.6"), 6.0, "5.6", "config value='5.6'")

    ctx.at("037.2")
    for action, value in (("set", "6"), ("config", 6.0)):
        same = ctx.ok(ctx.canvas(action, id=slider, value="6.2"), f"{action} 6.2")
        rounded(ctx, same, value, "6.2", f"{action} value='6.2' at 6")
        ctx.expect("undo" not in same, f"{action} value='6.2' at 6 recorded an undo step: {same.raw[:300]}")
    whole = ctx.add("slider", "W", min=0, max=10, decimals=0)
    script = ctx.add("C# Script")
    ctx.ok(ctx.script("set", id=script, code=KIND.format(target=whole, kind="Integer", low=0, high=10)), "make the slider whole numbers")
    ctx.solve()
    ctx.settle()  # the script changes the slider in a solution it schedules, which ends after the solve that ran it
    ctx.need(ctx.ok(ctx.canvas("config", id=whole), "config")["value"] == 0, "the script did not set the slider")
    typed = ctx.ok(ctx.canvas("config", id=whole, decimals=1, value="7.4"), "config decimals=1 value='7.4'")
    ctx.expect(typed.get("value") == 7 and "holds only whole numbers, whatever its decimals" in (typed.get("note") or ""),
               f"config decimals=1 value='7.4' on whole numbers: {typed.raw[:400]}")
    fine = ctx.add("slider", "F", min=0, max=9.6, decimals=1, value="2.7")
    coarse = ctx.ok(ctx.canvas("config", id=fine, decimals=0), "config decimals=0")
    ctx.expect((coarse.get("max"), coarse.get("value")) == (10, 3), f"config decimals=0: {coarse.raw[:300]}")
    ctx.solve()
    after = ctx.ok(ctx.canvas("config", id=fine), "config after a solve")
    ctx.expect((after.get("max"), after.get("value")) == (10, 3), f"after a solve: {after.raw[:300]}")


@check("control-sets", "a panel, a toggle and a value list take set and reply with the text sent", ["037.3"])
def control_sets(ctx):
    for type_, sent, held in (("Panel", "hello", "hello"), ("Boolean Toggle", "yes", None), ("Value List", "two", "Two")):
        control = ctx.add(type_, type_.split()[-1])
        reply = ctx.ok(ctx.canvas("set", id=control, value=sent), f"set the {type_}")
        ctx.expect(reply.get("value") == sent and reply.get("type") == type_, f"set the {type_}: {reply.raw[:300]}")
        if held:
            got = ctx.ok(ctx.canvas("get", id=control), f"get the {type_}")
            ctx.expect(got.get("value") == held, f"get the {type_}: {got.raw[:300]}")


@check("expression-component", "the Expression component takes a formula by set, and one that does not parse is an error",
       ["037.4", "037.5"])
def expression_component(ctx):
    ctx.at("037.4")
    formula = ctx.add("Maths/Expression", "E")
    ctx.connect(ctx.add("slider", "X", min=0, max=10, value=3, decimals=0), formula, "x")
    told = ctx.ok(ctx.canvas("set", id=formula, value="-x*2"), "set value='-x*2'")
    ctx.expect(told.get("value") == "-x*2" and told.get("type") == "Expression", f"set: {told.raw[:300]}")
    ctx.solve()
    ctx.expect(ctx.outputs(formula).get("preview") == ["-6"], f"the formula's result: {ctx.outputs(formula)}")
    got = ctx.ok(ctx.canvas("get", id=formula), "get")
    ctx.expect((got.get("valueType"), got.get("value")) == ("expression", "-x*2"), f"get: {got.raw[:300]}")

    ctx.at("037.5")
    ctx.ok(ctx.canvas("set", id=formula, value="x*"), "set value='x*'")
    ctx.solve()
    health = ctx.health_of(formula)
    ctx.expect(health.get("status") == "ERROR" and "Invalid expression" in (health.get("message") or ""),
               f"a formula that does not parse: {health}")


@check("port-expressions", "a port expression changes what flows, with other modifiers, on inputs, outputs and parameters",
       ["037.6", "037.7", "037.8"])
def port_expressions(ctx):
    ctx.at("037.6")
    circle = ctx.add("Curve/Circle", "C")
    ctx.connect(ctx.add("slider", "R", min=0, max=10, value=2, decimals=0), circle, "R")
    ctx.solve()
    ctx.need(ctx.outputs(circle).get("preview") == ["Circle(R:2.00 mm)"], f"the circle before: {ctx.outputs(circle)}")
    made = ctx.ok(ctx.canvas("modifier", id=circle, param="R", expression="x*2"), "modifier expression='x*2'")
    ctx.expect(made.get("changed") == ["expression"] and (made.get("previous") or {}).get("expression") == ""
               and (made.get("modifiers") or {}).get("expression") == "x*2", f"modifier: {made.raw[:400]}")
    ctx.settle()  # no recompute: the edit's own solve doubles the radius
    ctx.expect(ctx.outputs(circle).get("preview") == ["Circle(R:4.00 mm)"], f"the radius did not double: {ctx.outputs(circle)}")

    ctx.at("037.7")
    both = ctx.ok(ctx.canvas("modifier", id=circle, param="R", mapping="graft", expression="x+1"), "graft and x+1")
    ctx.expect(both.get("changed") == ["mapping", "expression"] and both.get("undo"), f"graft and x+1 in one call: {both.raw[:400]}")
    ctx.ok(ctx.canvas("modifier", id=circle, param="R", expression=""), "expression=''")
    radius = ctx.ok(ctx.canvas("info", id=circle), "info")["inputs"][1]
    ctx.expect(radius["modifiers"].get("expression") == "" and radius["modifiers"].get("mapping") == "graft",
               f"info after clearing: {radius}")

    ctx.at("037.8")
    # Division's Result is generic, as Addition's is, and takes no expression; Series' output holds numbers.
    division = ctx.add("Division", "D")
    ctx.refused(ctx.canvas("modifier", id=division, side="output", param="R", expression="x*10"),
                "'Result' (Param_GenericObject) does not support an expression", what="Division's generic Result")
    series = ctx.add("Series", "SER")
    ctx.ok(ctx.canvas("modifier", id=series, side="output", param="S", expression="x*10"), "Series' output x*10")
    ctx.settle()
    ctx.expect(ctx.outputs(series).get("preview") == [str(n) for n in range(0, 100, 10)], f"Series' output: {ctx.outputs(series)}")
    number = ctx.add("Params/Number", "NUM")
    ctx.connect(ctx.add("slider", "N", min=0, max=10, value=2, decimals=0), number)
    ctx.solve()
    ctx.need(ctx.outputs(number).get("preview") == ["2"], f"the parameter before: {ctx.outputs(number)}")
    free = ctx.ok(ctx.canvas("modifier", id=number, expression="x+1"), "the parameter's x+1")
    ctx.expect(free.get("changed") == ["expression"] and "side" not in free, f"a parameter's modifier: {free.raw[:300]}")
    ctx.settle()
    ctx.expect(ctx.outputs(number).get("preview") == ["3"], f"the parameter after: {ctx.outputs(number)}")


@check("expression-refused", "an expression on a port that holds no numbers is refused and changes nothing", ["037.9"])
def expression_refused(ctx):
    circle = ctx.add("Curve/Circle", "C")
    curve = ctx.add("Params/Curve", "CRV")
    ctx.connect(circle, curve)
    toggle, formula = ctx.add("Boolean Toggle", "T"), ctx.add("Maths/Expression", "E")
    supported = "Supported parameter types: Number Slider, Number, Integer, Point, Vector and Complex."
    ctx.refused(ctx.canvas("modifier", id=circle, side="output", param="C", mapping="graft", expression="x"),
                "'Circle' (Param_Circle) does not support an expression", supported, what="a geometry output")
    ctx.refused(ctx.canvas("modifier", id=toggle, expression="x"), "'Boolean Toggle' (GH_BooleanToggle)", supported, what="a toggle")
    ctx.refused(ctx.canvas("modifier", id=formula, param="x", expression="x"), "'x' (VariantParameter)", supported,
                "To set the Expression component's own formula, use action='set' with value.", what="the Expression's x")
    output = ctx.ok(ctx.canvas("info", id=circle), "info")["outputs"][0]
    ctx.expect(output["modifiers"]["mapping"] == "none", f"the refused call grafted the output: {output}")
    ctx.solve()
    ctx.need(ctx.ok(ctx.inspect("tree", id=curve), "tree")["trees"][0]["paths"] == ["{0}: 1"], "the curve before grafting")
    grafted = ctx.ok(ctx.canvas("modifier", id=circle, side="output", param="C", mapping="graft", expression=""), "graft, expression=''")
    ctx.expect(grafted.get("changed") == ["mapping"] and grafted.get("mode") == "write", f"graft with expression='': {grafted.raw[:400]}")
    ctx.settle()
    tree = ctx.ok(ctx.inspect("tree", id=curve), "tree")["trees"][0]
    ctx.expect(tree.get("paths") == ["{0;0}: 1"], f"downstream did not recompute at once: {tree}")
    read = ctx.ok(ctx.canvas("modifier", id=circle, side="output", param="C", expression=""), "expression='' alone")
    ctx.expect(read.get("mode") == "read" and "undo" not in read, f"expression='' alone: {read.raw[:300]}")


# ---- a sweep reads each value and puts the control back (VRF-039, VRF-040) ----

def sweep(ctx, **args):
    """gh_document sweep, sent again while it is refused as busy: as ctx.solve does for recompute, since
    the solve a call's status refresh schedules can still be running (refused so, the sweep did nothing)."""
    deadline = time.monotonic() + 20
    while True:
        reply = ctx.doc("sweep", **args)
        if reply.ok or not reply.get("solving") or time.monotonic() > deadline:
            return reply
        ctx.sleep(0.2)

def sweep_canvas(ctx):
    """The entry's canvas: a slider W (0 to 10, one decimal, at 3) times a slider at 10, in M."""
    w, m = ctx.add("slider", "W", min=0, max=10, decimals=1, value=3), ctx.add("Multiplication", "M")
    ctx.connect(w, m, "A")
    ctx.connect(ctx.add("slider", "TEN", min=0, max=10, decimals=0, value=10), m, "B")
    return w, m


def previews(reply):
    return [row["read"][0]["outputs"][0]["preview"] for row in reply.get("steps") or [] if row.get("read")]


def sleeper(ctx, w, ms):
    """A C# script S fed by W that sleeps for ms on each solve."""
    script = ctx.add("C# Script", "S")
    ctx.ok(ctx.script("set", id=script, code=f"System.Threading.Thread.Sleep({ms}); a = x;"), "the sleeping script")
    ctx.connect(w, script, "x")
    ctx.settle()
    return script


def back_at(ctx, control, value, what):
    got = ctx.ok(ctx.canvas("get", id=control), "get")
    ctx.expect(got.get("value") == value, f"{what}: the control holds {got.get('value')!r}, not {value!r}")


@check("sweep-rows", "a sweep returns a row per value, says what a slider rounded, and puts the control back", ["039.1"])
def sweep_rows(ctx):
    w, m = sweep_canvas(ctx)
    ctx.settle()
    swept = ctx.ok(sweep(ctx, control=w, values=[1, 2.26, 5], read=[m]), "sweep")
    ctx.expect(previews(swept) == [["10"], ["23"], ["50"]], f"rows: {previews(swept)}")
    second = (swept.get("steps") or [{}, {}])[1]
    ctx.expect((second.get("value"), second.get("requested")) == ("2.3", "2.26") and ROUNDED in (second.get("note") or ""),
               f"the rounded row: {second}")
    ctx.expect((swept.get("restore") or {}).get("state") == "restored" and swept.get("original") == "3", f"restore: {swept.raw[-300:]}")
    back_at(ctx, w, 3, "after the sweep")
    ctx.expect(ctx.outputs(m).get("preview") == ["30"], f"M after the sweep: {ctx.outputs(m)}")


@check("sweep-controls", "a toggle, a value list by name, a panel and an Expression formula sweep and are put back", ["039.2"])
def sweep_controls(ctx):
    toggle, values = ctx.add("Boolean Toggle", "T"), ctx.add("Value List", "L")
    panel, formula = ctx.add("Panel", "P"), ctx.add("Maths/Expression", "E")
    ctx.ok(ctx.canvas("set", id=panel, value="orig"), "set the panel")
    ctx.ok(ctx.canvas("set", id=values, value="Three"), "choose the value list's third item")
    ctx.ok(ctx.canvas("set", id=formula, value="x+1"), "set the formula")
    ctx.connect(ctx.add("slider", "X", min=0, max=10, value=3, decimals=0), formula, "x")
    for control, sent, rows, held in ((toggle, [True, False], [["True"], ["False"]], False),
                                      (values, ["Two", "one"], [["2"], ["1"]], "Three"),
                                      (panel, ["a", "b"], [["a"], ["b"]], "orig"),
                                      (formula, ["x*2", "x*3"], [["6"], ["9"]], "x+1")):
        ctx.settle()
        swept = ctx.ok(sweep(ctx, control=control, values=sent, read=[control]), f"sweep {sent}")
        ctx.expect(previews(swept) == rows and (swept.get("restore") or {}).get("state") == "restored",
                   f"sweep {sent}: {previews(swept)}, {swept.get('restore')}")
        back_at(ctx, control, held, f"sweep {sent}")


@check("sweep-side-effects", "a script downstream of the control refuses the sweep until it is disabled", ["039.3"])
def sweep_side_effects(ctx):
    w, m = sweep_canvas(ctx)
    script = sleeper(ctx, w, 0)
    refused = sweep(ctx, control=w, values=[1, 2], read=[m])
    ctx.refused(refused, "Nothing was changed. The 1 object(s) in sideEffects would solve once per value (2)", "allowSideEffects=true")
    ctx.expect([(e.get("id"), e.get("why")) for e in refused.get("sideEffects") or []] == [(script, "a script, which can do anything")],
               f"sideEffects: {refused.raw[-300:]}")
    back_at(ctx, w, 3, "the refused sweep")
    ctx.ok(ctx.canvas("enable", id=script, enabled="false"), "disable S")
    ctx.settle()
    ctx.ok(sweep(ctx, control=w, values=[1], read=[m]), "the sweep with S disabled")


@check("sweep-out-of-time", "a sweep that has no time for the next value stops, lists the rest and puts the control back",
       ["039.5"])
def sweep_out_of_time(ctx):
    w, m = sweep_canvas(ctx)
    sleeper(ctx, w, 1000)
    values = list(range(1, 11))
    swept = sweep(ctx, control=w, values=values, read=[m], allowSideEffects="true", timeout=5)
    ctx.refused(swept, "The sweep stopped after setting", "The control is back at '3'", what="a sweep of ten 1 s solves in 5 s")
    ran = swept.get("ran") or 0
    ctx.expect((swept.get("stopped") or {}).get("reason") == "out_of_time" and 0 < ran < 10
               and swept.get("notRun") == [str(v) for v in values[ran:]], f"out of time: {swept.raw[:200]} … {swept.raw[-500:]}")
    ctx.expect((swept.get("restore") or {}).get("state") == "restored", f"restore: {swept.get('restore')}")
    ctx.settle()
    back_at(ctx, w, 3, "after running out of time")


@check("sweep-over-budget", "a solve longer than the sweep's time leaves the restore pending, and it is done when the solve ends",
       ["039.6"])
def sweep_over_budget(ctx):
    w, m = sweep_canvas(ctx)
    sleeper(ctx, w, 10000)
    swept = sweep(ctx, control=w, values=[1, 2], read=[m], allowSideEffects="true", timeout=3)
    second = ctx.doc("sweep", control=w, values=[1], read=[m], allowSideEffects="true")
    ctx.refused(swept, "did not complete (over_budget)", what="a 10 s solve in a 3 s sweep")
    restore = swept.get("restore") or {}
    tag = re.search(r"'(Sweep restore [0-9a-f]{8})'", restore.get("note") or "")
    ctx.expect((swept.get("stopped") or {}).get("reason") == "over_budget" and restore.get("state") == "pending" and tag,
               f"over budget: {swept.raw[-700:]}")
    ctx.refused(second, "Grasshopper is solving", what="a second sweep before the restore")
    ctx.settle()
    back_at(ctx, w, 3, "once the solve ended")
    if tag:
        wanted = f"{tag.group(1)}: restored ('3')"
        log = ctx.ok(ctx.inspect("log", limit=500), "log")
        ctx.expect(any(e.get("message") == wanted for e in log.get("entries") or []), f"the log has no line {wanted!r}")
    ctx.ok(ctx.script("set", id=ctx.n("S"), code="a = x;"), "S no longer sleeps")
    ctx.settle()


@check("sweep-refusals", "a disabled control, or a document whose solver is off, refuses the sweep", ["039.11"])
def sweep_refusals(ctx):
    w, m = sweep_canvas(ctx)
    off = ctx.add("slider", "OFF", min=0, max=10, value=1, decimals=0)
    ctx.ok(ctx.canvas("enable", id=off, enabled="false"), "disable the slider")
    ctx.settle()
    ctx.refused(sweep(ctx, control=off, values=[1, 2], read=[m]),
                f"Nothing was changed. '{ctx.n('OFF')}' is disabled, so it passes nothing on whatever it is set to.",
                what="a disabled control")
    ctx.ok(ctx.doc("solver", enabled="false"), "solver off")
    try:
        stopped = sweep(ctx, control=w, values=[1, 2], read=[m])
        ctx.refused(stopped, "A sweep solves once per value, and no solve can run now (solver_disabled)", what="the solver off")
        ctx.expect((stopped.get("solve") or {}).get("state") == "solver_disabled", f"solver off: {stopped.raw[:300]}")
        ctx.expect(ctx.outputs(m).get("preview") == ["30"], f"M with the solver off: {ctx.outputs(m)}")
    finally:
        ctx.ok(ctx.doc("solver", enabled="true"), "solver on")


@check("sweep-followups", "a script between control and reading does not stop a sweep; a value list matches as written",
       ["040.1", "040.6"])
def sweep_followups(ctx):
    ctx.at("040.1")
    w, m = ctx.add("slider", "W", min=0, max=10, decimals=1, value=3), ctx.add("Multiplication", "M")
    script = sleeper(ctx, w, 0)
    ctx.connect(w, m, "A")
    ctx.connect(script, m, "B", "a")
    ctx.settle()
    swept = ctx.ok(sweep(ctx, control=w, values=[1, 2, 3, 4, 5], read=[m], allowSideEffects="true"), "sweep through S")
    ctx.expect(swept.get("ran") == 5 and "stopped" not in swept and previews(swept) == [["1"], ["4"], ["9"], ["16"], ["25"]],
               f"through a script: {previews(swept)}, {swept.get('stopped')}")
    ctx.at("040.6")
    spelled = ctx.add("Value List", "V")
    ctx.ok(ctx.canvas("config", id=spelled, items='[{"name":"1.0","value":"1"},{"name":"2.0","value":"2"}]'), "items 1.0 and 2.0")
    ctx.settle()
    both = ctx.ok(sweep(ctx, control=spelled, values=[1.0, 2.0], read=[spelled]), "sweep [1.0, 2.0]")
    ctx.expect([row.get("value") for row in both.get("steps") or []] == ["1.0", "2.0"] and previews(both) == [["1"], ["2"]],
               f"a value list spelled 1.0: {both.raw[:600]}")


# ---- Rhino: bad input creates nothing, and bulk replies list what they could not do (VRF-032, VRF-035) ----

def materials(ctx):
    return {m["name"]: m for m in ctx.ok(ctx.render("material_list"), "material_list")["materials"]}


def forget(ctx, gone):
    """Ids a check deleted itself, so the run does not try to remove them again."""
    ctx.run.rhino_ids = [i for i in ctx.run.rhino_ids if i not in gone]


@check("material-colors", "a bad material color creates nothing; good ones apply", ["032.1", "032.2", "032.3"], needs=["rhino"])
def material_colors(ctx):
    ctx.at("032.1")
    ctx.refused(ctx.render("material_instantiate", type="Metal", name=ctx.n("Bad"), color="notacolor"), "Invalid color: notacolor")
    ctx.expect(ctx.n("Bad") not in materials(ctx), "a refused material_instantiate made a material")
    ctx.at("032.2")
    ctx.refused(ctx.render("material_create", name=ctx.n("Bad2"), color="#FF0000", emission="notacolor"),
                "Invalid color: notacolor (emission)")
    ctx.expect(ctx.n("Bad2") not in materials(ctx), "a refused material_create made a material")
    ctx.at("032.3")
    made = ctx.ok(ctx.render("material_instantiate", type="Plastic", name=ctx.n("Ok"), color="#00FF00"), "material_instantiate")
    glow = ctx.ok(ctx.render("material_create", name=ctx.n("Glow"), color="#000000", emission="#FF0000"), "material_create")
    ctx.expect("notApplied" in made and made["notApplied"] is None and "notApplied" in glow and glow["notApplied"] is None,
               f"notApplied: {made.raw[:300]} / {glow.raw[:300]}")
    listed = materials(ctx)
    ctx.expect([listed.get(n, {}).get("baseColor") for n in (ctx.n("Ok"), ctx.n("Glow"))] == ["#00FF00", "#000000"],
               f"the materials' colors: {[listed.get(n) for n in (ctx.n('Ok'), ctx.n('Glow'))]}")


@check("ambiguous-layer", "a short layer name two layers share is refused by set_layer and place_image, moving nothing",
       ["032.4"], needs=["rhino"])
def ambiguous_layer(ctx):
    from checks_rhino import PNG, bake_points, layer, layers, rhino_objects
    leaf = ctx.n("X")
    paths = [layer(ctx, leaf, layer(ctx, ctx.n(top))) for top in ("A", "B")]
    ids = bake_points(ctx, layer(ctx, ctx.n("HOME")))
    table, where = set(layers(ctx)), {i: o["layer"] for i, o in rhino_objects(ctx).items() if i in ids}
    said = "Layer name '{}' is ambiguous: 2 layers have it. Use a full path: '{}', '{}'".format(leaf, *paths)
    ctx.refused(ctx.scene("set_layer", ids=ids[:1], layer=leaf), said, what="set_layer")
    picture = os.path.join(ctx.run.workdir, f"{ctx.n('amb')}.png")
    with open(picture, "wb") as file:
        file.write(PNG)
    ctx.refused(ctx.scene("place_image", path=picture, x=0, y=0, z=0, width=1, height=1, layer=leaf), said, what="place_image")
    ctx.expect(set(layers(ctx)) == table, "a refused call changed the layer table")
    ctx.expect({i: o["layer"] for i, o in rhino_objects(ctx).items() if i in ids} == where, "a refused set_layer moved an object")


@check("layer-refusals", "layer_set and set_layer refuse bad input whole, and a missing layer is made, then reused",
       ["032.5", "035.1", "035.2", "035.3"], needs=["rhino"])
def layer_refusals(ctx):
    from checks_rhino import PNG, bake_points, layer, layers, rhino_objects
    ctx.at("035.1")
    plain = layer(ctx, ctx.n("L"))
    ctx.ok(ctx.scene("layer_set", name=plain, color="#000000"), "layer_set black")
    for key in ("visible", "locked"):
        ctx.refused(ctx.scene("layer_set", name=plain, color="#FF0000", **{key: "maybe"}),
                    f"Invalid '{key}' value: 'maybe'. Use true/false, 1/0, or yes/no.")
    ctx.expect(layers(ctx)[plain].get("color") == "#000000", f"a refused layer_set changed the color: {layers(ctx)[plain]}")
    ctx.at("035.2")
    point = bake_points(ctx, plain)[0]
    fresh = ctx.n("New")
    picture = os.path.join(ctx.run.workdir, f"{ctx.n('lay')}.png")
    with open(picture, "wb") as file:
        file.write(PNG)
    for call in (lambda p: ctx.scene("set_layer", ids=[point], layer=p),
                 lambda p: ctx.scene("place_image", path=picture, x=0, y=0, z=0, width=1, height=1, layer=p)):
        ctx.refused(call(f"{fresh}::"), f"Invalid layer path '{fresh}::': empty segment")
    ctx.refused(ctx.scene("set_layer", ids=[point], layer=f"{fresh}::(bad"), "'(bad' is not a valid layer name")
    ctx.expect(fresh not in layers(ctx), "a refused path made a layer")
    ctx.at("035.3")
    stale, ghost = str(uuid.uuid4()), ctx.n("Ghost")
    nobody = ctx.scene("set_layer", ids=[stale], layer=ghost)
    ctx.refused(nobody, "No objects were moved: none of the given ids exist in the document")
    ctx.expect(nobody.get("notFound") == [stale] and ghost not in layers(ctx), f"stale ids: {nobody.raw[:300]}")
    ctx.at("032.5")
    deep = f"{fresh}::{ctx.n('Sub')}"
    ctx.run.layers += [fresh, deep]
    moved = ctx.ok(ctx.scene("set_layer", ids=[point], layer=deep), "set_layer to a new path")
    ctx.expect(moved.get("layer") == deep and {fresh, deep} <= set(layers(ctx)), f"set_layer: {moved.raw[:300]}")
    again = ctx.ok(ctx.scene("set_layer", ids=[point], layer=ctx.n("Sub").lower()), "set_layer by the short name in lower case")
    ctx.expect(again.get("layer") == deep and rhino_objects(ctx)[point]["layer"] == ctx.n("Sub"), f"reused: {again.raw[:300]}")


@check("bulk-replies", "each bulk action changes the object it has and lists the id that is gone", ["032.6"], needs=["rhino"])
def bulk_replies(ctx):
    from checks_rhino import bake_points, layer
    home = layer(ctx, ctx.n("BULK"))
    point, stale = bake_points(ctx, home)[0], str(uuid.uuid4())
    for action, count, extra in (("select", "selectedCount", {}), ("set_name", "renamedCount", {"name": ctx.n("nm")}),
                                 ("set_color", "coloredCount", {"color": "#FF0000"}), ("hide", "hiddenCount", {}),
                                 ("show", "shownCount", {}), ("set_layer", "movedCount", {"layer": home})):
        reply = ctx.scene(action, ids=[point, stale], **extra)
        ctx.refused(reply, "1 of 2 do not exist in the document (see notFound)", what=action)
        ctx.expect(reply.get(count) == 1 and reply.get("notFound") == [stale], f"{action}: {reply.raw[:300]}")
    ctx.ok(ctx.scene("deselect"), "deselect")
    ctx.ok(ctx.scene("hide", ids=[point]), "hide")
    twice = ctx.ok(ctx.scene("hide", ids=[point]), "hide again")
    ctx.expect((twice.get("hiddenCount"), twice.get("alreadyHidden")) == (0, 1), f"hide twice: {twice.raw[:300]}")
    ctx.ok(ctx.scene("show", ids=[point]), "show")
    nobody = ctx.scene("delete", ids=[stale])
    ctx.refused(nobody, "No objects were deleted: none of the given ids exist in the document")
    gone = ctx.scene("delete", ids=[point, stale])
    ctx.refused(gone, "1 of 2 do not exist in the document (see notFound)", what="delete")
    ctx.expect(gone.get("deletedCount") == 1, f"delete: {gone.raw[:300]}")
    forget(ctx, [point])


@check("deleted-ids", "a repeated id is deleted once; a deleted id is notFound, beside a live one", ["035.7"], needs=["rhino"])
def deleted_ids(ctx):
    from checks_rhino import bake_points, layer
    first, second = bake_points(ctx, layer(ctx, ctx.n("DEL")))[:2]
    once = ctx.ok(ctx.scene("delete", ids=[first, first]), "delete one id twice")
    ctx.expect(once.get("deletedCount") == 1, f"delete twice: {once.raw[:300]}")
    forget(ctx, [first])
    named = ctx.scene("set_name", ids=[first, second], name=ctx.n("z"))
    ctx.refused(named, "1 of 2 do not exist in the document (see notFound)", what="set_name with a deleted id")
    ctx.expect(named.get("renamedCount") == 1 and named.get("notFound") == [first], f"set_name: {named.raw[:300]}")
    again = ctx.scene("delete", ids=[first])
    ctx.refused(again, "No objects were deleted", what="deleting it again")
    ctx.expect(again.get("notFound") == [first] and not again.get("failed"), f"delete again: {again.raw[:300]}")


@check("light-replies", "light_set says a property does not apply to a light; light_delete counts each light once",
       ["032.7", "035.8"], needs=["rhino"])
def light_replies(ctx):
    point = ctx.ok(ctx.render("light_add", type="point", location="0,0,10", name=ctx.n("LP")), "a point light")["id"]
    spot = ctx.ok(ctx.render("light_add", type="spot", location="0,0,10", target="0,0,0", name=ctx.n("LS")), "a spot light")["id"]
    ctx.at("032.7")
    alone = ctx.render("light_set", ids=[point], spotAngle=30)
    ctx.refused(alone, "none of the requested properties apply", what="a spot angle on a point light")
    ctx.expect(any(point in f for f in alone.get("failed") or []), f"light_set: {alone.raw[:400]}")
    ctx.refused(ctx.render("light_delete", ids=[str(uuid.uuid4())]), "No lights were deleted: none of the given ids match lights")
    ctx.at("035.8")
    ctx.expect("light table" not in alone.raw, f"light_set names the light table: {alone.raw[:400]}")
    both = ctx.render("light_set", ids=[point, spot], spotAngle=30)
    ctx.refused(both, "none of the requested properties apply to 1 of 2", what="a spot angle on both")
    ctx.expect((both.get("modifiedCount"), both.get("modified")) == (1, ["spotAngle"]), f"light_set both: {both.raw[:400]}")
    gone = ctx.ok(ctx.render("light_delete", ids=[point, spot, point]), "light_delete with a repeat")
    ctx.expect(gone.get("deletedCount") == 2, f"light_delete: {gone.raw[:300]}")
    ctx.run.light_ids = [i for i in ctx.run.light_ids if i not in (point, spot)]


# ---- Rhino replies against what Rhino did (VRF-042), and the listener's log (VRF-043) ----

@check("rhino-booleans", "a flag that is not true or false is refused, naming it, and changes nothing", ["042.1"], needs=["rhino"])
def rhino_booleans(ctx):
    from checks_rhino import bake_points, layer, layers, rhino_objects
    home = layer(ctx, ctx.n("L"))
    points = bake_points(ctx, home)
    point = points[0]
    ctx.refused(ctx.scene("layer_delete", name=home, deleteObjects="maybe"),
                "Invalid 'deleteObjects' value: 'maybe'. Use true/false, 1/0, or yes/no.")
    ctx.expect(home in layers(ctx) and point in rhino_objects(ctx), "a refused layer_delete changed the model")
    gone = ctx.ok(ctx.scene("layer_delete", name=home, deleteObjects="yes"), "layer_delete deleteObjects='yes'")
    ctx.expect(gone.get("objectsDeleted") == 10 and home not in layers(ctx) and point not in rhino_objects(ctx), f"layer_delete: {gone.raw[:300]}")
    forget(ctx, [i for i in points if i not in rhino_objects(ctx)])
    ctx.run.layers = [p for p in ctx.run.layers if p != home]
    ctx.refused(ctx.render("ground", groundEnabled="maybe"), "Invalid 'groundEnabled' value: 'maybe'.")
    ctx.refused(ctx.doc("capture_canvas", fit="maybe"), "Invalid 'fit' value: 'maybe'.")
    before = ctx.ok(ctx.inspect("log", limit=1), "log")["total"]
    ctx.refused(ctx.inspect("log", clear="maybe"), "Invalid 'clear' value: 'maybe'.")
    ctx.expect(ctx.ok(ctx.inspect("log", limit=1), "log")["total"] >= before, "a refused clear='maybe' cleared the log")


@check("rhino-stale-ids", "bbox, material_apply and zoom act on the ids that exist and list the deleted one", ["042.2"],
       needs=["rhino"])
def rhino_stale_ids(ctx):
    from checks_rhino import bake_points, layer
    dead, live = bake_points(ctx, layer(ctx, ctx.n("BOX")))[:2]
    ctx.ok(ctx.scene("delete", ids=[dead]), "delete one")
    forget(ctx, [dead])
    mixed = ctx.scene("bbox", ids=[dead, live])
    ctx.refused(mixed, "Not every object was measured: 1 of 2 do not exist in the document (see notFound)", what="bbox")
    alone = ctx.ok(ctx.scene("bbox", ids=[live]), "bbox of the live one")
    ctx.expect(mixed.get("notFound") == [dead] and mixed.get("objectCount") == 1
               and (mixed.get("min"), mixed.get("max")) == (alone.get("min"), alone.get("max")), f"bbox: {mixed.raw[:400]}")
    paint = ctx.n("M")
    ctx.ok(ctx.render("material_create", name=paint, color="#FF0000"), "material_create")
    applied = ctx.render("material_apply", ids=[dead, live], material=paint)
    ctx.refused(applied, "The material was not applied to every object: 1 of 2 do not exist", what="material_apply")
    ctx.expect((applied.get("total"), applied.get("succeeded"), applied.get("notFound")) == (2, 1, [dead]),
               f"material_apply: {applied.raw[:300]}")
    ctx.ok(ctx.render("material_apply", ids=[live], material=paint), "material_apply to the live one")
    fitted = ctx.render("zoom", ids=[dead, live])
    ctx.refused(fitted, "The view was not fitted to every object: 1 of 2 do not exist", what="zoom")
    camera = ctx.ok(ctx.render("camera"), "camera")
    ctx.expect(fitted.get("objectCount") == 1 and fitted.get("notFound") == [dead] and camera.get("target") == fitted.get("target"),
               f"zoom: {fitted.raw[:300]}; camera {camera.get('target')}")
    ctx.refused(ctx.render("zoom", ids=[dead]), "The view was not changed: none of the given ids exist in the document")
    after = ctx.ok(ctx.render("camera"), "camera")
    ctx.expect((after.get("location"), after.get("target")) == (camera.get("location"), camera.get("target")),
               "a zoom on a deleted id moved the view")


@check("light-not-a-light", "light_set with a light and an object changes the light and lists the object", ["042.4"],
       needs=["rhino"])
def light_not_a_light(ctx):
    from checks_rhino import bake_points, layer
    point = bake_points(ctx, layer(ctx, ctx.n("LIT")))[0]
    light = ctx.ok(ctx.render("light_add", type="point", location="0,0,10", name=ctx.n("L")), "light_add")["id"]
    reply = ctx.render("light_set", ids=[light, point], intensity=0.5)
    ctx.refused(reply, "Not every light was modified: 1 of 2 match no light in the document (see notFound)")
    held = {i["id"]: i["intensity"] for i in ctx.ok(ctx.render("light_list"), "light_list")["lights"]}
    ctx.expect(reply.get("notFound") == [point] and held.get(light) == 0.5, f"light_set: {reply.raw[:300]}; intensity {held.get(light)}")


@check("picture-replace", "replace keeps a locked picture and says so, and replaces both once it is unlocked", ["042.6"],
       needs=["rhino", "rhino-empty"])
def picture_replace(ctx):
    from checks_rhino import PNG, layer, rhino_objects
    home, name = layer(ctx, ctx.n("PICS")), ctx.n("PIC")
    picture = os.path.join(ctx.run.workdir, f"{ctx.n('pic')}.png")
    with open(picture, "wb") as file:
        file.write(PNG)
    where = {"path": picture, "x": 0, "y": 0, "z": 0, "width": 1, "height": 1, "layer": home, "name": name}
    first = ctx.ok(ctx.scene("place_image", **where), "place_image")["objectId"]
    ctx.ok(ctx.scene("deselect"), "deselect")
    ctx.ok(ctx.scene("select", ids=[first]), "select it")
    ctx.ok(ctx.scene("script", cmd="_Lock"), "lock it")  # the model holds nothing else, so _Unlock below touches only ours
    try:
        kept = ctx.ok(ctx.scene("place_image", replace="true", **where), "place_image replace on a locked one")
        placed = [first, kept.get("objectId")]
        named = [i for i, o in rhino_objects(ctx).items() if o.get("name") == name]
        ctx.expect((kept.get("replaced"), kept.get("notReplaced")) == (0, [first]) and len(named) == 2
                   and "1 of 1 earlier objects with this name were not replaced" in (kept.get("note") or ""), f"replace: {kept.raw[:500]}")
    finally:
        ctx.ok(ctx.scene("script", cmd="_Unlock"), "unlock")
    both = ctx.ok(ctx.scene("place_image", replace="true", **where), "place_image replace on both")
    named = [i for i, o in rhino_objects(ctx).items() if o.get("name") == name]
    ctx.expect((both.get("replaced"), both.get("notReplaced")) == (2, None) and named == [both.get("objectId")],
               f"replace both: {both.raw[:400]}; named {named}")
    forget(ctx, [i for i in placed if i not in named])


@check("hidden-objects", "objects lists a hidden object and one on a hidden layer as not visible, only with includeHidden",
       ["042.9"], needs=["rhino"])
def hidden_objects(ctx):
    from checks_rhino import bake_points, layer
    shown_on, hidden_on = layer(ctx, ctx.n("SEEN")), layer(ctx, ctx.n("UNSEEN"))
    hidden, free = bake_points(ctx, shown_on)[:2]
    under = bake_points(ctx, hidden_on)[0]
    ctx.ok(ctx.scene("hide", ids=[hidden]), "hide one")
    ctx.ok(ctx.scene("layer_set", name=hidden_on, visible="false"), "hide a layer")
    try:
        every = {o["id"]: o for o in ctx.ok(ctx.scene("objects", limit=100000, includeHidden="true"), "objects")["objects"]}
        ctx.expect([every.get(i, {}).get("visible") for i in (hidden, under, free)] == [False, False, True],
                   f"includeHidden='true': {[every.get(i) for i in (hidden, under, free)]}")
        seen = {o["id"] for o in ctx.ok(ctx.scene("objects", limit=100000, includeHidden="false"), "objects")["objects"]}
        ctx.expect(hidden not in seen and under not in seen and free in seen, "includeHidden='false' listed a hidden object")
    finally:
        ctx.ok(ctx.scene("layer_set", name=hidden_on, visible="true"), "show the layer")
        ctx.ok(ctx.scene("show", ids=[hidden]), "show the object")  # Rhino will not delete a hidden one


@check("malformed-request", "a body that is not JSON answers 400 and the log names the port", ["043.1"])
def malformed_request(ctx):
    import http.client
    client = ctx.run.client
    conn = http.client.HTTPConnection(client.host, client.port, timeout=30)
    try:
        conn.request("POST", "/mcp", b"not json", {"Accept": "application/json", "Content-Type": "application/json"})
        status = conn.getresponse().status
    finally:
        conn.close()
    ctx.expect(status == 400, f"a body that is not JSON answered {status}")
    log = ctx.ok(ctx.inspect("log", limit=200), "log")["entries"]
    ctx.expect(any(e["message"].startswith(f"Malformed request (port {client.port}): ") for e in log),
               f"the log has no 'Malformed request (port {client.port})' line")


# ---- after the renames, the plugin serves its tools, prompts, guides and help (VRF-048) ----

SEVEN = ["gh_canvas", "gh_document", "gh_inspect", "gh_script", "gh_wire", "rhino_render", "rhino_scene"]
PROMPT_ARGS = {"create_parametric_geometry": {"geometry_type": "zzspiral", "parameter_count": "7"},
               "debug_data_mismatch": {"component_id": "zzcomp"}, "setup_script_component": {"language": "python", "purpose": "zzpurpose"},
               "optimize_canvas": {}, "plan_definition": {"goal": "zzgoal"}}
# Each guide's opening, as the live host returned it.
GUIDE_OPENINGS = {"gh://docs/getting-started": "# Grasshopper via Cordyceps", "gh://docs/best-practices": "<!-- The working method",
                  "gh://docs/common-errors": "# Common Errors", "gh://patterns/grid-array": "# Grid Array"}


@check("renamed-plugin", "the plugin names its seven tools and five prompts, and serves each guide's own text", ["048.1", "048.2", "048.3"])
def renamed_plugin(ctx):
    client = ctx.run.client
    ctx.at("048.1")
    ctx.ok(ctx.inspect("connection"), "connection")
    tools = sorted(t["name"] for t in client.rpc("tools/list")["result"]["tools"])
    ctx.expect(tools == SEVEN, f"tools/list: {tools}")
    ctx.at("048.2")
    listed = {p["name"]: [a["name"] for a in p.get("arguments") or []] for p in client.rpc("prompts/list")["result"]["prompts"]}
    ctx.expect({n: sorted(a) for n, a in listed.items()} == {n: sorted(a) for n, a in PROMPT_ARGS.items()}, f"prompts/list: {listed}")
    for name, given in PROMPT_ARGS.items():
        got = client.rpc("prompts/get", {"name": name, "arguments": given})
        text = " ".join(m["content"]["text"] for m in (got.get("result") or {}).get("messages") or [])
        ctx.expect(text and all(v in text for v in given.values()) and "not found" not in text.lower(),
                   f"prompts/get {name}: {json.dumps(got)[:300]}")
    ctx.at("048.3")
    for uri, opening in GUIDE_OPENINGS.items():
        text = client.rpc("resources/read", {"uri": uri})["result"]["contents"][0]["text"]
        ctx.expect(text.startswith(opening) and "Documentation content coming soon" not in text, f"{uri}: {text[:120]!r}")
    about = {r["uri"]: r.get("description") or "" for r in client.rpc("resources/list")["result"]["resources"]}
    ctx.expect(about.get("gh://docs/common-errors") and "connection failed" not in about["gh://docs/common-errors"],
               f"resources/list describes common-errors as {about.get('gh://docs/common-errors')!r}")


@check("renamed-replies", "a Grasshopper and a Rhino refusal, colours as #RRGGBB, and the help text read as before",
       ["048.4", "048.5"], needs=["rhino"])
def renamed_replies(ctx):
    ctx.at("048.4")
    missing = ctx.canvas("info", id="nothing-here")
    ctx.refused(missing, "No object named 'nothing-here'.")
    ctx.expect(missing.get("code") == "unknown_object", f"info: {missing.raw[:200]}")
    ctx.refused(ctx.scene("layer_set", name="Default", visible="maybe"), "Invalid 'visible' value: 'maybe'. Use true/false, 1/0, or yes/no.")
    default = next((entry for entry in ctx.ok(ctx.scene("layers"), "layers")["layers"] if entry["fullPath"] == "Default"), {})
    ctx.expect(default.get("visible") is True, f"the refused layer_set changed Default: {default}")
    light = ctx.ok(ctx.render("light_add", type="point", location="0,0,10", name=ctx.n("L")), "light_add")["id"]
    colour = next(i for i in ctx.ok(ctx.render("light_list"), "light_list")["lights"] if i["id"] == light)["color"]
    ctx.expect(re.fullmatch(r"#[0-9A-F]{6}", colour), f"a light's color is {colour!r}")
    paint = ctx.n("PBR")
    ctx.ok(ctx.render("material_create", name=paint, color="#12AB34"), "material_create")
    base = materials(ctx).get(paint, {}).get("baseColor")
    ctx.expect(base == "#12AB34", f"a PBR material's baseColor is {base!r}")
    ctx.at("048.5")
    sweep_help = json.dumps(ctx.doc("help").get("actions", {}).get("sweep"))
    ctx.expect("One sweep at a time in this Rhino: another is refused, with nothing changed, while one is running" in sweep_help
               and "or has not yet put its control back" in sweep_help, f"gh_document help, sweep: {sweep_help[:300]}")
    canvas_help = ctx.canvas("help").raw
    for said in ("'Python 3 Script' and 'Stream Filter' always mean the built-in Grasshopper type",
                 "answers 'code' pin_mismatch or no_document, and one given an argument it does not use unused_argument"):
        ctx.expect(said in canvas_help, f"gh_canvas help lacks {said!r}")


# ---- names that mean one thing, refusals that change nothing (VRF-050) ----

@check("one-layer-name", "a layer name two layers share is refused by objects, select, layer_create and bake",
       ["050.2"], needs=["rhino"])
def one_layer_name(ctx):
    from checks_rhino import bake_points, layer, layers
    walls, only = ctx.n("Walls"), ctx.n("Only")
    a, b = layer(ctx, ctx.n("A")), layer(ctx, ctx.n("B"))
    paths = [layer(ctx, walls, a), layer(ctx, walls, b)]
    home = layer(ctx, only, layer(ctx, ctx.n("C")))
    point = bake_points(ctx, paths[0])[0]
    said = "Layer name '{}' is ambiguous: 2 layers have it. Use a full path: '{}', '{}'".format(walls, *paths)
    ctx.refused(ctx.scene("objects", layer=walls), said, what="objects")
    listed = ctx.ok(ctx.scene("objects", layer=paths[0].lower(), limit=100000), "objects by the full path in lower case")["objects"]
    ctx.expect(point in [o["id"] for o in listed] and all(o["layer"] == walls for o in listed), f"objects on {paths[0]}: {listed[:2]}")
    def chosen():  # the whole model's selection, compared with itself: an operator may have selected something
        return {o["id"] for o in ctx.ok(ctx.scene("objects", limit=100000, includeHidden="true"), "objects")["objects"] if o.get("selected")}
    held = chosen()
    ctx.refused(ctx.scene("select", layer=walls), said, what="select")
    ctx.expect(chosen() == held, f"a refused select changed the selection: {sorted(chosen() ^ held)}")
    ctx.refused(ctx.scene("layer_create", name=ctx.n("Sub"), parent=walls), "parent: " + said, what="layer_create under it")
    circle = ctx.add("Curve/Circle", "CIRC")
    ctx.solve()
    before = set(layers(ctx))
    ctx.refused(ctx.canvas("bake", id=circle, layer=walls), said, what="bake")
    ctx.expect(set(layers(ctx)) == before, "a refused bake made a layer")
    baked = ctx.ok(ctx.canvas("bake", id=circle, layer=only), "bake onto a short name")
    ctx.expect(baked.get("layer") == home and only not in layers(ctx), f"bake layer={only!r}: {baked.raw[:300]}")


@check("objects-filters", "objects refuses a type or layer it cannot read; layer_create looks where it would make the layer",
       ["050.3", "050.4"], needs=["rhino"])
def objects_filters(ctx):
    from checks_rhino import layer
    ctx.at("050.3")
    nosuch = ctx.scene("objects", type="nosuch")
    ctx.refused(nosuch, "Unknown type filter: 'nosuch'. Use brep, curve, mesh, point, surface, annotation, extrusion, subd, "
                        "pointcloud, hatch, light — or 'all' to list every type")
    missing = ctx.scene("objects", layer=ctx.n("NoSuchLayer"))
    ctx.refused(missing, f"Layer '{ctx.n('NoSuchLayer')}' not found")
    ctx.expect("objects" not in nosuch and "objects" not in missing, "a refused objects call listed objects")
    ctx.ok(ctx.scene("objects", type="all"), "objects type='all'")
    ctx.at("050.4")
    name, parent = ctx.n("X"), layer(ctx, ctx.n("PA"))
    layer(ctx, name)
    under = ctx.ok(ctx.scene("layer_create", name=name, parent=parent), "layer_create under a parent")
    ctx.expect(under.get("created") is True and under.get("fullPath") == f"{parent}::{name}", f"layer_create: {under.raw[:300]}")
    again = ctx.ok(ctx.scene("layer_create", name=name, parent=parent), "the same layer_create again")
    ctx.expect(again.get("alreadyExists") is True and again.get("fullPath") == f"{parent}::{name}", f"again: {again.raw[:300]}")
    ctx.refused(ctx.scene("layer_create", name=ctx.n("Y"), color="notacolor"), "Invalid color: notacolor")


@check("one-failed-id", "one failed id on move, preview or enable is at the top of the reply", ["050.7"])
def one_failed_id(ctx):
    moved = ctx.canvas("move", id="nosuch", x=0, y=0)
    ctx.refused(moved, "No object named 'nosuch'.", what="move")
    entry = (moved.get("results") or [{}])[0]
    ctx.expect((moved.get("code"), moved.get("total"), "candidates" in moved) == ("unknown_object", 1, True)
               and (entry.get("error"), entry.get("code")) == ("No object named 'nosuch'.", "unknown_object"), f"move: {moved.raw[:400]}")
    for action in ("preview", "enable"):
        reply = ctx.canvas(action, ids=["nosuch"], enabled="false")
        ctx.refused(reply, "No object named 'nosuch'.", what=action)
        ctx.expect(reply.get("code") == "unknown_object" and "see results" not in reply.error, f"{action}: {reply.raw[:300]}")


@check("loop-when-asked", "connect makes a loop with allowLoop, Grasshopper reports it, and a parameter cannot feed itself",
       ["050.8"])
def loop_when_asked(ctx):
    p, q = ctx.add("Addition", "P"), ctx.add("Addition", "Q")
    ctx.connect(p, q, "A")
    back = {"sourceId": q, "sourceParam": "R", "targetId": p, "targetParam": "A"}
    offer = "If you want the loop, gh_wire(action='connect') makes it with allowLoop=true"
    refused = ctx.wire("connect", **back)
    ctx.refused(refused, "This wire closes a loop:")
    ctx.expect(refused.error.endswith(offer), f"the refusal's end: {refused.error!r}")
    ctx.refused(ctx.wire("validate", **back), "This wire closes a loop:", what="validate")
    made = ctx.ok(ctx.wire("connect", allowLoop="true", **back), "connect with allowLoop")
    names = f"{ctx.n('P')} (Addition) → {ctx.n('Q')} (Addition) → {ctx.n('P')} (Addition)"
    ctx.expect(made.get("loop") == names, f"loop: {made.get('loop')!r}")
    ctx.solve()
    health = ctx.health_of(p)
    ctx.expect((health.get("status"), health.get("message")) == ("ERROR", "Recursive data stream found, this component depends on itself"),
               f"P after a solve: {health}")
    unused = ctx.wire("validate", allowLoop="true", **back)
    ctx.refused(unused, "'validate' has no argument 'allowLoop'")
    ctx.expect(unused.get("code") == "unused_argument", f"validate allowLoop: {unused.raw[:300]}")
    number = ctx.add("Params/Number", "N")
    itself = ctx.wire("connect", sourceId=number, targetId=number, allowLoop="true")
    ctx.refused(itself, "This wire would feed")
    ctx.expect(itself.error.endswith("Grasshopper ignores a wire from a parameter to itself, so none can be made"), f"{itself.error!r}")
    ctx.ok(ctx.inspect("connection"), "the next call")


# ---- the benchmark's reference calls in a real Grasshopper (VRF-047) ----

@check("benchmark-reference", "the benchmark's six reference sequences reach their goals and leave nothing, and a canvas that is not "
       "empty is not run", ["047.1", "047.2", "047.3"], needs=["empty"])
def benchmark_reference(ctx):
    import contextlib
    import io

    import benchmark

    def play(*more):
        said = io.StringIO()
        path = os.path.join(ctx.run.workdir, f"{ctx.n('bench')}.json")
        with contextlib.redirect_stdout(said), contextlib.redirect_stderr(said):
            code = benchmark.main(["--port", str(ctx.run.client.port), "--json", path, *more], pace=ctx.run.pace)
        return code, said.getvalue(), path

    ctx.at("047.1")
    code, said, path = play()
    with open(path, encoding="utf-8") as file:
        ran = json.load(file)
    errors = {r["task"]: (r["reached"], r["errors"]) for r in ran["results"]}
    wanted = {name: (True, 1 if name in ("bad-name", "half-done") else 0)
              for name in ("build", "rewire", "explore", "bad-name", "half-done", "repair")}
    failed = {r["task"]: r["failedCalls"] for r in ran["results"] if errors[r["task"]] != wanted.get(r["task"])}
    ctx.expect(code == benchmark.EXIT_OK and errors == wanted, f"the benchmark answered {code}: {errors}; failed calls {failed}")
    ctx.at("047.2")
    ctx.expect(not ran["leftovers"] and "left behind" not in said and not ctx.objects(), f"left behind: {ran['leftovers']}")
    ctx.at("047.3")
    slider = ctx.add("slider", "HANDS", min=0, max=10, value=4)
    code, said, _ = play()
    ctx.expect(code == benchmark.EXIT_REFUSED and "Not run: the canvas of" in said and "is not empty" in said, f"{code}: {said[-300:]}")
    ctx.expect(ctx.ok(ctx.canvas("get", id=slider), "get")["value"] == 4, "the benchmark moved the slider")


@check("bake-skips", "bake says what it did not bake, makes no layer for nothing, and makes a new nested path",
       ["050.6"], needs=["rhino"])
def bake_skips(ctx):
    from checks_rhino import layers, rhino_objects
    plus = ctx.add("Maths/Addition", "PLUS")
    ctx.connect(ctx.add("slider", "A", min=0, max=10, value=2), plus, "A")
    ctx.connect(ctx.add("slider", "B", min=0, max=10, value=3), plus, "B")
    ctx.solve()
    fresh = ctx.n("Fresh")
    skipped = [{"output": "R", "index": 0, "type": "Integer", "reason": "not geometry, so there is nothing to bake"}]
    for where in (None, fresh, f"{fresh}::Sub"):
        reply = ctx.canvas("bake", id=plus, layer=where)
        ctx.refused(reply, "Nothing was baked: none of the 1 items could be baked (see skipped)", what=f"bake layer={where!r}")
        ctx.expect((reply.get("itemCount"), reply.get("bakedCount"), reply.get("skipped")) == (1, 0, skipped)
                   and (where is None or reply.get("layer") is None), f"bake layer={where!r}: {reply.raw[:500]}")
    ctx.expect(not [p for p in layers(ctx) if p.split("::")[0] == fresh], f"a bake that baked nothing made {fresh}")
    circle = ctx.add("Curve/Circle", "CIRC")
    ctx.solve()
    deep = f"{ctx.n('New')}::{ctx.n('Deep')}"  # named for the run, so the run removes both layers
    made = ctx.ok(ctx.canvas("bake", id=circle, layer=deep), f"bake layer={deep!r}")
    objects = rhino_objects(ctx)
    ctx.expect((made.get("bakedCount"), made.get("layer")) == (1, deep) and {ctx.n("New"), deep} <= set(layers(ctx))
               and [objects[i]["type"] for i in made["objectIds"]] == ["Curve"], f"bake onto a new path: {made.raw[:400]}")
    other = ctx.n("Other")
    ctx.refused(ctx.canvas("bake", id=circle, layer=f"{other}::"), f"Invalid layer path '{other}::': empty segment")
    ctx.expect(other not in layers(ctx), f"a refused bake made {other}")
    evaluate = ctx.add("Curve/Analysis/Evaluate Curve", "EV")
    ctx.connect(circle, evaluate, "C")
    ctx.connect(ctx.add("slider", "T", min=0, max=1, decimals=2, value=0.5), evaluate, "t")
    ctx.solve()
    some = ctx.ok(ctx.canvas("bake", id=evaluate), "bake Evaluate Curve")
    ctx.expect((some.get("bakedCount"), some.get("itemCount"), len(some.get("objectIds") or [])) == (1, 3, 1)
               and [(s["output"], s["type"]) for s in some.get("skipped") or []] == [("T", "Vector"), ("A", "Number")]
               and some.get("note") == "2 of 3 items were not baked: see skipped for each one's reason", f"{some.raw[:600]}")
    empty = ctx.add("Maths/Addition", "EMPTY")
    ctx.solve()
    none = ctx.ok(ctx.canvas("bake", id=empty), "bake an empty output")
    ctx.expect(none.get("itemCount") == 0 and (none.get("note") or "").startswith(
        "The component's outputs hold no items, so there was nothing to bake."), f"{none.raw[:400]}")


# ---- Rhino: what a locked object, a locked layer and the current layer let a call do (VRF-035, VRF-042) ----

def lock_objects(ctx, ids):
    """Rhino's Lock on these objects alone: it locks what is selected. _Unlock later unlocks every locked
    object, so a check that locks needs a model that started empty."""
    ctx.ok(ctx.scene("deselect"), "deselect")
    ctx.ok(ctx.scene("select", ids=ids), "select what to lock")
    ctx.ok(ctx.scene("script", cmd="_Lock"), "lock it")


def attributes(ctx, reader, id_):
    """(render material or 'none', object colour, locked) as RhinoCommon reads an object: no tool reports the first two."""
    code = (f'var o = Rhino.RhinoDoc.ActiveDoc.Objects.FindId(new System.Guid("{id_}")); '
            'a = (o.RenderMaterial == null ? "none" : o.RenderMaterial.Name) + "|" '
            '+ System.Drawing.ColorTranslator.ToHtml(o.Attributes.ObjectColor) + "|" + o.IsLocked;')
    ctx.ok(ctx.script("set", id=reader, code=code), "set the attribute reader")
    ctx.solve()
    shown = ctx.outputs(reader, "a").get("preview") or []
    ctx.need(len(shown) == 1 and shown[0].count("|") == 2, f"the attribute reader gave {shown}")
    material, colour, locked = shown[0].split("|")
    return material, colour, locked == "True"


def failed_ids(reply):
    return [entry.split(":")[0] for entry in reply.get("failed") or []]


def on_locked(ctx, what, reply, locked, free, changed):
    """A call on a locked and a free object. Refused, the locked one is in failed and the free one changed;
    answered success, the locked one really changed too. Returns which, for the record."""
    if reply.ok:
        ctx.expect(changed(locked) and changed(free), f"{what} answered success but did not change both: {reply.raw[:300]}")
        return f"{what} changed it"
    ctx.expect(failed_ids(reply) == [locked] and changed(free) and not changed(locked), f"{what} refused: {reply.raw[:400]}")
    return f"{what} was refused ({reply.error})"


def current_layer(ctx):
    """Rhino's current layer: where a bake with no layer puts its objects."""
    circle = ctx.add("Curve/Circle", "CUR")
    ctx.solve()
    return ctx.ok(ctx.canvas("bake", id=circle), "bake onto the current layer")["layer"]


def brief(reply):
    keys = ("success", "modified", "alreadySet", "notApplied", "note", "error")
    return ", ".join(f"{k}={reply.get(k)!r}" for k in keys if reply.get(k) not in (None, []))


@check("locked-object", "a call on a locked object is refused for it alone, or really changes it", ["035.4", "042.3"],
       needs=["rhino", "rhino-empty"])
def locked_object(ctx):
    from checks_rhino import bake_points, layer, rhino_objects
    ctx.at("035.4")
    home, other = layer(ctx, ctx.n("LK")), layer(ctx, ctx.n("LK2"))
    points = bake_points(ctx, home)
    locked, free, third = points[:3]
    reader = ctx.add("C# Script", "ATTR")
    lock_objects(ctx, [locked])
    try:
        ctx.need(attributes(ctx, reader, locked)[2] and not attributes(ctx, reader, free)[2], "Lock did not lock the one object")
        name, seen = ctx.n("NM"), []
        listed = lambda: rhino_objects(ctx)  # noqa: E731
        for action, extra, changed in (
                ("set_name", {"name": name}, lambda i: listed()[i]["name"] == name),
                ("set_color", {"color": "#FF0000"}, lambda i: attributes(ctx, reader, i)[1] == "#FF0000"),
                ("set_layer", {"layer": other}, lambda i: listed()[i]["layer"] == other),
                ("hide", {}, lambda i: not listed()[i]["visible"])):
            seen.append(on_locked(ctx, action, ctx.scene(action, ids=[locked, free], **extra), locked, free, changed))
        ctx.ok(ctx.scene("show", ids=[free]), "show the free one")  # Rhino deletes no hidden object
        seen.append(on_locked(ctx, "delete", ctx.scene("delete", ids=[locked, free]), locked, free, lambda i: i not in listed()))
        forget(ctx, [i for i in (locked, free) if i not in listed()])
        ctx.note("on a locked object: " + "; ".join(seen))
        again = []
        for action, extra in (("set_name", {"name": ctx.n("SAME")}), ("set_color", {"color": "#00FF00"}), ("set_layer", {"layer": other})):
            ctx.ok(ctx.scene(action, ids=[third], **extra), f"{action} on a free object")
            twice = ctx.scene(action, ids=[third], **extra)
            again.append(f"{action} {'answered success' if twice.ok else 'was refused: ' + twice.error}")
        ctx.note("the same value again on a free object: " + "; ".join(again))
        ctx.at("042.3")
        if locked in listed():
            paint = ctx.n("PAINT")
            ctx.ok(ctx.render("material_create", name=paint, color="#123456"), "material_create")
            applied = ctx.render("material_apply", ids=[locked], material=paint)
            if applied.ok:
                ctx.expect(attributes(ctx, reader, locked)[0] == paint, f"material_apply answered success, and the locked object "
                                                                        f"has {attributes(ctx, reader, locked)[0]!r}")
            else:
                ctx.expect(failed_ids(applied) == [locked], f"material_apply refused: {applied.raw[:300]}")
            ctx.note(f"material_apply on a locked object {'applied it' if applied.ok else 'was refused: ' + applied.error}")
        else:
            raise Unclear("Rhino deleted the locked object, so there is none to apply a material to")
    finally:
        ctx.ok(ctx.scene("script", cmd="_Unlock"), "unlock")


@check("locked-layer-show", "show on a locked layer shows the object or lists it, and show all counts what it showed", ["035.6"],
       needs=["rhino", "rhino-empty"])
def locked_layer_show(ctx):
    from checks_rhino import bake_points, layer, rhino_objects
    home, shut = layer(ctx, ctx.n("SH")), layer(ctx, ctx.n("SHL"))
    box, other = bake_points(ctx, home)[:2]
    ctx.ok(ctx.scene("set_layer", ids=[box], layer=shut), "move one to the layer to lock")
    ctx.ok(ctx.scene("hide", ids=[box]), "hide it")
    ctx.ok(ctx.scene("layer_set", name=shut, locked="true"), "lock its layer")
    visible = lambda i: rhino_objects(ctx)[i]["visible"]  # noqa: E731
    try:
        by_id = ctx.scene("show", ids=[box])
        if by_id.ok:
            ctx.expect(by_id.get("shownCount") == 1 and visible(box), f"show on a locked layer: {by_id.raw[:300]}")
        else:
            ctx.expect(failed_ids(by_id) == [box] and not visible(box), f"show on a locked layer refused: {by_id.raw[:300]}")
        ctx.ok(ctx.scene("hide", ids=[other]), "hide another")
        hidden = [i for i, o in rhino_objects(ctx).items() if not o["visible"]]
        every = ctx.ok(ctx.scene("show", all="true"), "show all")
        skipped = every.get("skipped") or []
        ctx.expect(every.get("shownCount") == sum(visible(i) for i in hidden) and visible(other)
                   and (not skipped or every.get("note")), f"show all: {every.raw[:400]}; hidden before {hidden}")
        ctx.note(f"show by id on a locked layer {'showed it' if by_id.ok else 'was refused: ' + by_id.error}; "
                 f"show all {'skipped ' + str(skipped) + ' with the note ' + repr(every.get('note')) if skipped else 'skipped nothing'}")
    finally:
        ctx.ok(ctx.scene("layer_set", name=shut, locked="false"), "unlock the layer")


@check("current-layer-set", "layer_set on the current layer says what Rhino did not apply, and a colour beside it applies",
       ["042.7"], needs=["rhino"])
def current_layer_set(ctx):
    from checks_rhino import layers
    current = current_layer(ctx)
    start = layers(ctx)[current]
    seen = []
    try:
        for key, value in (("visible", "false"), ("locked", "true")):
            reply = ctx.scene("layer_set", name=current, **{key: value})
            now = layers(ctx)[current]
            if reply.ok:
                ctx.expect(reply.get("modified") == [key] and now[key] == (value == "true"), f"{key} on the current layer: {reply.raw[:300]}")
            else:
                ctx.expect(reply.get("notApplied") == [key] and (reply.get(key), now[key]) == (start[key], start[key])
                           and f"'{current.split('::')[-1]}'" in reply.error and "current layer" in reply.error,
                           f"{key} on the current layer, refused: {reply.raw[:400]}")
            ctx.expect(reply.get(key) == now[key], f"the reply says {key}={reply.get(key)}, the layer table {now[key]}")
            seen.append(f"{key}={value}: {brief(reply)}")
        colour = "#336699" if start["color"].upper() != "#336699" else "#996633"
        both = ctx.scene("layer_set", name=current, locked="true", color=colour)
        now = layers(ctx)[current]
        ctx.expect("color" in (both.get("modified") or []) and (both.get("color"), now["color"]) == (colour, colour),
                   f"a colour beside locked: {both.raw[:400]}; the layer is {now}")
        seen.append(f"locked=true with a colour: {brief(both)}")
        ctx.note("on the current layer " + "; ".join(seen))
    finally:
        ctx.ok(ctx.scene("layer_set", name=current, visible=str(start["visible"]).lower(), locked=str(start["locked"]).lower(),
                         color=start["color"]), "put the current layer back")


@check("layer-set-already", "layer_set answers alreadySet, and under a hidden parent says what the layer will be",
       ["042.8"], needs=["rhino"])
def layer_set_already(ctx):
    from checks_rhino import layer, layers
    plain = layer(ctx, ctx.n("VIS"))
    same = ctx.ok(ctx.scene("layer_set", name=plain, visible="true"), "visible=true on a visible layer")
    ctx.expect((same.get("alreadySet"), same.get("modified")) == (["visible"], []), f"already visible: {same.raw[:300]}")
    parent = layer(ctx, ctx.n("PAR"))
    child = layer(ctx, ctx.n("KID"), parent)
    ctx.ok(ctx.scene("layer_set", name=parent, visible="false"), "hide the parent")
    try:
        shown = ctx.scene("layer_set", name=child, visible="true")
        last = ctx.scene("layer_set", name=child, visible="false")
        ctx.note(f"under a hidden parent, visible=true: {brief(shown)}; then visible=false: {brief(last)}")
    finally:
        ctx.ok(ctx.scene("layer_set", name=parent, visible="true"), "show the parent")
    said = last.get("note") or ""
    if "will be visible" in said or "will be hidden" in said or "will stay hidden" in said:
        ctx.expect(layers(ctx)[child]["visible"] == ("will be visible" in said),
                   f"the note said {said!r}, and the child is visible={layers(ctx)[child]['visible']}")
    else:
        ctx.expect(False, f"the last reply's note does not say what the layer will be: {last.raw[:300]}")


@check("layer-delete-kept", "layer_delete keeps a layer whose objects Rhino would not delete, or whose layers below hold "
       "objects, and says which", ["042.5"], needs=["rhino", "rhino-empty"])
def layer_delete_kept(ctx):
    from checks_rhino import bake_points, layer, layers, rhino_objects
    points = bake_points(ctx, layer(ctx, ctx.n("SRC")))
    where = lambda: {i: o["layer"] for i, o in rhino_objects(ctx).items()}  # noqa: E731
    start = current_layer(ctx)

    def put(ids, on):
        ctx.ok(ctx.scene("set_layer", ids=ids, layer=on), f"put objects on {on}")

    def kept(reply, name, what):
        ctx.refused(reply, f"Layer '{name.split('::')[-1]}' was not deleted and nothing was changed", what=what)

    try:
        d = layer(ctx, ctx.n("D"))
        free, locked, hidden = points[0:3]
        put([free, locked, hidden], d)
        lock_objects(ctx, [locked])
        ctx.ok(ctx.scene("hide", ids=[hidden]), "hide one")
        first = ctx.scene("layer_delete", name=d, deleteObjects="true")
        kept(first, d, "a layer with a locked and a hidden object")
        ctx.expect(sorted(first.get("failed") or []) == sorted([f"{locked}: it is locked", f"{hidden}: it is hidden"])
                   and d in layers(ctx) and all(where().get(i) == d for i in (free, locked, hidden)), f"layer_delete: {first.raw[:500]}")
        ctx.ok(ctx.scene("script", cmd="_Unlock"), "unlock")
        ctx.ok(ctx.scene("show", ids=[hidden]), "show it")
        ctx.ok(ctx.scene("layer_set", name=d, locked="true"), "lock the layer")
        shut = ctx.scene("layer_delete", name=d, deleteObjects="true")
        kept(shut, d, "a locked layer")
        ctx.expect(sorted(shut.get("failed") or []) == sorted(f"{i}: its layer is locked" for i in (free, locked, hidden))
                   and d in layers(ctx), f"layer_delete on a locked layer: {shut.raw[:500]}")
        ctx.ok(ctx.scene("layer_set", name=d, locked="false"), "unlock the layer")
        gone = ctx.ok(ctx.scene("layer_delete", name=d, deleteObjects="true"), "layer_delete once nothing is kept")
        ctx.expect(gone.get("objectsDeleted") == 3 and d not in layers(ctx), f"layer_delete: {gone.raw[:300]}")
        forget(ctx, [i for i in (free, locked, hidden) if i not in rhino_objects(ctx)])

        e = layer(ctx, ctx.n("E"))
        free, locked, hidden = points[3:6]
        put([free, locked, hidden], e)
        lock_objects(ctx, [locked])
        ctx.ok(ctx.scene("hide", ids=[hidden]), "hide one")
        moving = ctx.scene("layer_delete", name=e, deleteObjects="false")
        now = where()
        skipped = moving.get("skipped") or []

        def placed(entry):
            # "<id>: on layer '<path>'", or "<id>: no longer in the document" for one the model has lost.
            id_, _, text = str(entry).partition(": ")
            return id_ in (locked, hidden) and (f"'{now[id_]}'" in text if id_ in now else "no longer in the document" in text)
        ctx.expect(moving.ok == (e not in layers(ctx)) and all(placed(s) for s in skipped),
                   f"layer_delete deleteObjects='false': {moving.raw[:500]}; the objects are on {[now.get(i) for i in (locked, hidden)]}")
        ctx.note(f"deleteObjects='false' on a locked and a hidden object: {brief(moving)}, moved {moving.get('objectsMoved')}, "
                 f"skipped {skipped}; they are now on {[now.get(i) for i in (locked, hidden)]}")
        ctx.ok(ctx.scene("script", cmd="_Unlock"), "unlock")
        ctx.ok(ctx.scene("show", ids=[hidden]), "show it")

        p = layer(ctx, ctx.n("P"))
        empty, full = layer(ctx, "Empty", p), layer(ctx, "Full", p)
        put([points[6]], p)
        put([points[7]], full)
        for below in (full, f"{empty}::Deep"):
            if below != full:
                put([points[7]], below)
                ctx.run.layers.append(below)
            before = (sorted(layers(ctx)), where())
            for flag in ("true", "false"):
                reply = ctx.scene("layer_delete", name=p, deleteObjects=flag)
                kept(reply, p, f"a layer with objects below it, deleteObjects={flag}")
                ctx.expect(f"layers below it have objects on them: '{below}' (1 object)" in reply.error
                           and (sorted(layers(ctx)), where()) == before, f"deleteObjects={flag}: {reply.raw[:400]}")
        ctx.ok(ctx.scene("delete", ids=[points[7]]), "delete the object below")
        forget(ctx, [points[7]])
        ctx.ok(ctx.scene("layer_set", name=empty, locked="true"), "lock a layer below")
        ctx.ok(ctx.scene("script", cmd=f'_-Layer _Current "{full}" _Enter'), "make a layer below current")
        last = ctx.scene("layer_delete", name=p, deleteObjects="true")
        left = [x for x in layers(ctx) if x == p or x.startswith(p + "::")]
        ctx.expect(not left and points[6] not in rhino_objects(ctx), f"after layer_delete, {left} and the object on {p} are still there")
        ctx.expect(sorted(last.get("childLayersDeleted") or []) == sorted([empty, full, f"{empty}::Deep"]), f"childLayersDeleted: {last.raw[:400]}")
        ctx.differs(last.ok and last.get("layerDeleted") is True,
                    f"Rhino deleted '{p}' and every layer below it, and the reply says {last.get('error')!r} with layerDeleted "
                    f"{last.get('layerDeleted')}", "success: true with all three in childLayersDeleted, and the panel shows none")
        forget(ctx, [points[6]])
        ctx.note(f"with a locked layer below and one below current, layer_delete {brief(last)}")

        q = layer(ctx, ctx.n("Q"))
        below = layer(ctx, "Full", q)
        put([points[8]], below)
        rs = ctx.add("python", "RS")
        ctx.ok(ctx.script("set", id=rs, code='import Rhino\nimport scriptcontext as sc\nimport rhinoscriptsyntax as rs\n'
                                            f'sc.doc = Rhino.RhinoDoc.ActiveDoc\ntry:\n    a = str(rs.DeleteLayer("{q}"))\n'
                                            'finally:\n    sc.doc = ghdoc'), "a script that deletes the layer with rhinoscriptsyntax")
        ctx.solve()
        answered = ctx.outputs(rs, "a").get("preview")
        ctx.expect(answered == ["False"] and {q, below} <= set(layers(ctx)),
                   f"rhinoscriptsyntax.DeleteLayer on a layer with an object below answered {answered}")
    finally:
        ctx.ok(ctx.scene("script", cmd="_Unlock"), "unlock")
        for name in [x for x in layers(ctx) if layers(ctx)[x]["locked"]]:
            ctx.ok(ctx.scene("layer_set", name=name, locked="false"), f"unlock {name}")
        ctx.ok(ctx.scene("script", cmd=f'_-Layer _Current "{start}" _Enter'), "put the current layer back")
