"""Checks of the December sweep's canvas and wire replies: what a call says it did and did not do.

Every expectation here is a reply a live Grasshopper gave (Rhino 8, macOS), not a reading of the
code. Where the host and a queue step disagree and the product is at fault, the check expects what
the step says with ctx.differs, so the run lists it as a known product difference.
"""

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
    ctx.expect(wires(ctx) == 0, "a refused wire was made")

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
    feed_by_script(ctx, r, source)
    ctx.at("031.7")
    up = ctx.ok(ctx.inspect("trace", id=r, direction="upstream"), "trace upstream from the slider")
    ctx.expect([t["id"] for t in up["trace"]] == [source], f"trace from the fed slider: {up.raw[:300]}")
    around = ctx.ok(ctx.canvas("outline", id=r), "outline around the slider")
    ctx.expect(any(line.startswith(n("R")) and f"← {n('SRC')}" in line for line in around["objects"]),
               f"outline around the fed slider: {around.raw[:300]}")
    ctx.at("028.8")
    ctx.ok(ctx.wire("clear", id=n("R")), "clear the slider")
    ctx.expect(wires(ctx) == 0, "clear left the wire into the slider")
    feed_by_script(ctx, r, source)
    ctx.ok(ctx.wire("disconnect", sourceId=source, sourceParam="0", targetId=n("R"), targetParam="0"), "disconnect it")
    ctx.expect(wires(ctx) == 0, "disconnect left the wire into the slider")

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
    listed = ctx.ok(ctx.inspect("reports"), "reports")["reports"]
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
        held = ctx.ok(ctx.canvas("config", id=typed), "config")
        ctx.need((held.get("min"), held.get("max")) == (2, high), f"the script did not set the {kind} slider: {held.raw[:300]}")
        kept = ctx.ok(ctx.canvas("config", id=typed, max=2), f"config max=2 on a {kind} slider")
        ctx.expect(kept.get("max") == high and "undo" not in kept, f"config max=2 on a {kind} slider: {kept.raw[:300]}")
        odd = ctx.ok(ctx.canvas("config", id=typed, value=3 if kind == "Even" else 2.5), f"config an odd value on a {kind} slider")
        ctx.expect(f"holds only {word} numbers" in (odd.get("note") or ""), f"the {kind} slider's note: {odd.raw[:400]}")
