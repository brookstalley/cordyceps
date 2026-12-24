"""Checks of the December sweep's canvas and wire replies: what a call says it did and did not do.

Every expectation here is a reply a live Grasshopper gave (Rhino 8, macOS), not a reading of the
code. Where the host and a queue step disagree and the product is at fault, the check expects what
the step says with ctx.differs, so the run lists it as a known product difference.
"""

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
