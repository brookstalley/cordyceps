"""Checks of the bridge's protocol, the canvas, wires, names, trees and the outline."""

import concurrent.futures
import re
import uuid

from client import ProtocolError
from runner import Unclear, check

# type spec -> (name, category or None when any will do)
ALIASES = {
    "c#": "C# Script", "csharp": "C# Script", "csharp script": "C# Script",
    "python": "Python 3 Script", "python script": "Python 3 Script", "ghpython": "Python 3 Script",
    "plane": "XY Plane", "xyplane": "XY Plane", "xy": "XY Plane", "xzplane": "XZ Plane", "xz": "XZ Plane",
    "yzplane": "YZ Plane", "yz": "YZ Plane", "cube": "Box", "rect": "Rectangle", "circ": "Circle",
    "ln": "Line", "cyl": "Cylinder", "pt": "Point", "crv": "Curve", "num": "Number", "int": "Integer",
    "bool": "Boolean", "str": "Text", "string": "Text", "slider": "Number Slider",
    "numberslider": "Number Slider", "filter": "Stream Filter", "streamfilter": "Stream Filter",
}
# type -> (category, subcategory), where the queue names one
PLACES = {"Box": ("Params", "Geometry"), "Point": ("Params", "Geometry"), "Curve": ("Params", "Geometry"),
          "Rectangle": ("Params", None), "Circle": ("Params", None), "Line": ("Params", None),
          "Number": ("Params", "Primitive"), "Integer": ("Params", "Primitive"), "Boolean": ("Params", "Primitive"),
          "Text": ("Params", "Primitive"), "Cylinder": ("Surface", "Primitive"),
          **{f"{n} Plane": ("Vector", "Plane") for n in ("XY", "XZ", "YZ")}}
PINNED = {
    "Panel": ("Panel", "59e0b89a-e487-49f8-bab8-b5bab16be14c"),
    "Number Slider": ("Number Slider", "57da07bd-ecab-415d-9d86-af36d7073abc"),
    "C# Script": ("C# Script", "b6ba1144-02d6-4a2d-b53c-ec62e290eeb7"),
    "Python 3 Script": ("Python 3 Script", "719467e6-7cf5-4848-99b0-c5dd57e5442c"),
    "Stream Filter": ("Stream Filter", "eeafc956-268e-461d-8e73-ee05c6f72c01"),
    # Not pinned: the unified component is reached by its own name.
    "Maths/Script": ("Script", "c9b2d725-6f87-4b07-af90-bd9aefef68eb"),
}
GUIDE_TYPES = ["Revolution", "Cylinder", "Sphere", "Solid Union", "Mirror", "Scale", "Range", "Length", "Area",
               "Distance", "Repeat Data", "Boolean Toggle", "Center Box", "Cull Pattern", "Merge", "Addition",
               "Curve/Circle", "Curve/Interpolate", "Transform/Rotate"]
RESOLVING_TYPES = ["Number Slider", "Panel", "python", "c#", "csharp Script", "filter", "Merge", "Curve/Circle",
                   "Circle (Curve)", "Curve/Primitive/Circle", "Center Box", "Curve/Interpolate", "Transform/Rotate"]


# ---- protocol ----

@check("version", "initialize names the exact build", ["014.version"])
def version(ctx):
    info = ctx.client.rpc("initialize", {})["result"]["serverInfo"]
    ctx.expect(re.match(r"^\d+\.\d+\.\d+(-[\w.]+)?\+build\d+$", info["version"]),
               f"serverInfo.version is {info['version']!r}, not X.Y.Z+build<stamp>")
    ctx.note(f"serverInfo.version: {info['version']}")


@check("jsonrpc", "string and large request ids are echoed, and Accept */* works", ["008.jsonrpc", "017.3"])
def jsonrpc(ctx):
    params = {"name": "gh_inspect", "arguments": {"action": "connection"}}
    ctx.at("008.jsonrpc")
    for rpc_id in ("smoke-id", 9007199254740993, 7):
        got = ctx.client.rpc("tools/call", params, rpc_id=rpc_id)
        ctx.expect(got.get("id") == rpc_id and "result" in got, f"id {rpc_id!r} came back as {got.get('id')!r}")
    got = ctx.client.rpc("tools/call", params, accept="*/*")
    ctx.expect("result" in got, "Accept: */* did not get a result")
    ctx.at("017.3")
    ctx.ok(ctx.inspect("connection"), "a call with only an action")


@check("unknown-arguments", "an argument no tool declares is an error naming the right one", ["017.1"])
def unknown_arguments(ctx):
    one = ctx.wire("list", sourceid="x")
    ctx.refused(one, "Unknown argument: 'sourceid' (did you mean 'sourceId'?)", "Valid parameters:")
    two = ctx.wire("list", sourceid="x", targetid="y")
    ctx.refused(two, "Unknown arguments: 'sourceid' (did you mean 'sourceId'?), "
                     "'targetid' (did you mean 'targetId'?)")


@check("command-counter", "the command count is exact under parallel calls", ["003.counter"])
def command_counter(ctx):
    calls = 40
    before = ctx.client.health()["commandCount"]
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda _: ctx.client.call("gh_inspect", "connection"), range(calls)))
    counted = ctx.client.health()["commandCount"] - before
    if counted > calls:
        raise Unclear(f"{counted} calls were counted for {calls} sent: another client is connected")
    ctx.expect(counted == calls, f"{calls} calls were sent and {counted} were counted")


@check("snapshot-listing", "listing snapshots while others are written returns whole entries", ["003.snapshots"])
def snapshot_listing(ctx):
    listing = ctx.ok(ctx.doc("snapshots"), "snapshots")
    if listing["count"] + 4 > listing["maxSnapshots"]:
        raise Unclear("the snapshot store is nearly full, and writing more would evict the operator's oldest")
    names = [ctx.n(f"snap{i}") for i in range(4)]
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        reads = [pool.submit(ctx.client.call, "gh_document", "snapshots") for _ in range(12)]
        for name in names:
            ctx.ok(ctx.doc("snapshot", name=name), f"snapshot {name}")
        for read in reads:
            reply = read.result()
            ctx.expect(reply.ok and all(s["name"] and s["documentId"] and s["sizeBytes"] > 0
                                        for s in reply["snapshots"]), f"a partial listing: {reply.raw[:200]}")
    after = {s["name"] for s in ctx.ok(ctx.doc("snapshots"), "snapshots")["snapshots"]}
    ctx.expect(set(names) <= after, f"missing after the writes: {sorted(set(names) - after)}")


@check("status-block", "every kind of reply carries the host status block", ["012.status-block"])
def status_block(ctx):
    slider, script = ctx.add("slider"), ctx.add("C# Script")
    for reply in (ctx.canvas("list"), ctx.wire("list"), ctx.doc("info"), ctx.canvas("get", id=slider),
                  ctx.canvas("info", id="no_such_object_here"), ctx.render("modes"), ctx.scene("layers"),
                  ctx.script("get", id=script), ctx.inspect("disconnected"), ctx.inspect("status")):
        block = reply.get("host_status") or reply.get("status")
        if ctx.expect(isinstance(block, dict) and "ui" in block, f"no status block in {reply.raw[:150]}"):
            # Grasshopper ends a modified document's display name with "*".
            ctx.expect((block.get("document") or "").rstrip("*") == ctx.run.document["name"].rstrip("*"),
                       f"status names {block.get('document')!r}, not {ctx.run.document['name']!r}")
    # The probe answers in full instead of carrying the compact block.
    probe = ctx.inspect("connection")
    ctx.expect(probe["grasshopper"]["solving"] or probe["rhino"]["ui_responsive"],
               f"an idle canvas reads as blocked: {probe['hint']}")


# ---- sliders ----

@check("slider-add", "add applies a slider's range, value and decimals in one call", ["004.all", "018.1"])
def slider_add(ctx):
    ctx.at("004.all")
    wanted = {"min": 0, "max": 100, "value": 50, "decimals": 2}
    made = ctx.add("slider", **wanted)
    parity = ctx.add("slider")
    config = ctx.ok(ctx.canvas("config", id=parity, **wanted), "config")
    ctx.expect(all(float(config[k]) == v for k, v in wanted.items()), f"config reports {config.raw[:200]}")
    # An empty config changes nothing and reports the settings.
    same = ctx.ok(ctx.canvas("config", id=made, decimals=2), "config of the added slider")
    for key, value in wanted.items():
        ctx.expect(float(same[key]) == value, f"the added slider's {key} is {same[key]}, not {value}")
    teens = ctx.add("slider", min=10, max=20, value=15)
    ctx.expect(float(ctx.canvas("get", id=teens)["value"]) == 15, "value 15 was clamped to a stale range")
    # Slider settings on another kind are refused, not ignored, and nothing is added.
    before = len(ctx.objects())
    panel = ctx.canvas("add", type="panel", x=0, y=0, **wanted)
    ctx.refused(panel, "are not used when adding 'Panel'", what="add a panel with slider settings")
    ctx.expect(panel.get("code") == "unused_argument" and panel.get("unused") == list(wanted),
               f"add a panel with slider settings: {panel.raw[:300]}")
    ctx.expect(len(ctx.objects()) == before, "the refused add left a panel on the canvas")
    ctx.at("018.1")
    plain = ctx.add("Number Slider")
    ctx.expect(float(ctx.canvas("get", id=plain)["value"]) == 0.5, "a plain slider is not at 0.5")
    limits = ctx.ok(ctx.canvas("config", id=plain, value=0.5), "config")
    ctx.expect((float(limits["min"]), float(limits["max"])) == (0, 1), f"a plain slider's range: {limits.raw[:200]}")


@check("slider-look", "the added slider shows 0-100, 50.00 on the canvas", ["004.look"], kind="eyes")
def slider_look(ctx):
    slider = ctx.add("slider", min=0, max=100, value=50, decimals=2)
    ctx.canvas("zoom", id=slider)
    ctx.ask("Look at the one Number Slider on the canvas (zoomed to it).",
            "Does it read 50.00, with a range of 0 to 100 (double-click to see the range)?")


# ---- wires and ports ----

@check("port-index", "an out-of-range or partial port refuses and wires nothing", ["015.all", "018.6", "018.7"])
def port_index(ctx):
    ctx.at("015.all")
    slider, merge = ctx.add("slider", "S"), ctx.add("Merge", "M")
    ports = ctx.ports(merge)
    past = len(ports)
    bad = ctx.wire("connect", sourceId=slider, targetId=merge, targetParam=str(past))
    ctx.refused(bad, f"Target: Parameter index {past} is out of range for the input side (0-{past - 1}). Available:")
    ctx.expect(all(p["sourceCount"] == 0 for p in ctx.ports(merge)), "the refused connect made a wire")
    ctx.connect(slider, merge, "1")
    ctx.expect([p["sourceCount"] for p in ctx.ports(merge)][:2] == [0, 1], "index 1 did not reach the second port")
    ctx.refused(ctx.wire("disconnect", sourceId=merge, sourceParam="", targetId=slider, targetParam="0"),
                "Source: 'sourceParam' is required for a component")
    # Wiring Merge's last input makes Grasshopper add another, so the count is read again.
    past = len(ctx.ports(merge))
    ctx.refused(ctx.canvas("modifier", id=merge, side="input", param=str(past)), "out of range")

    ctx.at("018.6")
    circle = ctx.add("Curve/Circle", "C")
    for port in ("R", "radius", "1"):
        ctx.connect(slider, circle, port)
        ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 1, f"{port!r} did not reach Radius")
        ctx.ok(ctx.wire("clear", id=circle), "clear")
    ctx.refused(ctx.wire("connect", sourceId=slider, targetId=circle, targetParam="Rad"), "Did you mean 'R'")
    ctx.expect(all(p["sourceCount"] == 0 for p in ctx.ports(circle)), "'Rad' made a wire")
    ctx.at("018.7")
    cull = ctx.add("Cull Pattern")
    ctx.refused(ctx.wire("connect", sourceId=slider, targetId=cull, targetParam="Pattern"), "'P'")
    ctx.refused(ctx.canvas("modifier", id=circle, side="input", param="Rad", mapping="graft"), "Did you mean 'R'")


@check("disconnect-exists", "disconnecting a wire that is not there names the real sources", ["008.disconnect"])
def disconnect_exists(ctx):
    a, b, circle = ctx.add("slider", "A"), ctx.add("slider", "B"), ctx.add("Curve/Circle")
    ctx.connect(a, circle, "R")
    wrong = ctx.wire("disconnect", sourceId=b, sourceParam="0", targetId=circle, targetParam="R")
    ctx.refused(wrong)
    ctx.expect([s["componentId"] for s in wrong.get("currentSources", [])] == [a], "currentSources is not the real source")
    ctx.ok(ctx.wire("disconnect", sourceId=a, sourceParam="0", targetId=circle, targetParam="R"), "the real disconnect")
    ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 0, "the wire is still there")


@check("bulk-recompute", "bulk connect and enable reach every target", ["008.bulk"])
def bulk_recompute(ctx):
    # No recompute here: it would reach every object whether or not the bulk call did.
    slider = ctx.add("slider", min=0, max=9, value=3)
    adders = [ctx.add("Addition") for _ in range(3)]
    ctx.ok(ctx.wire("connect", connections=[{"sourceId": slider, "sourceParam": "0", "targetId": i, "targetParam": p}
                                            for i in adders for p in ("A", "B")]), "bulk connect")
    ctx.settle()
    for i in adders:
        ctx.expect([float(v) for v in ctx.outputs(i)["preview"]] == [6], f"after connect, {i} reads {ctx.outputs(i)['preview']}")
    ctx.ok(ctx.canvas("enable", ids=adders, enabled="false"), "disable")
    ctx.ok(ctx.canvas("set", id=slider, value="4"), "set")
    ctx.ok(ctx.canvas("enable", ids=adders, enabled="true"), "enable")
    ctx.settle()
    for i in adders:
        ctx.expect([float(v) for v in ctx.outputs(i)["preview"]] == [8], f"after enable, {i} reads {ctx.outputs(i)['preview']}")
    feeds, fed = [ctx.add("slider"), ctx.add("slider")], [ctx.add("Addition"), ctx.add("Addition")]
    ctx.ok(ctx.wire("connect", connections=[{"sourceId": s, "sourceParam": "0", "targetId": i, "targetParam": p}
                                            for f, i in zip(feeds, fed) for s, p in ((f, "A"), (slider, "B"))]), "bulk connect")
    ctx.settle()
    ctx.expect(all(ctx.outputs(i)["count"] == 1 for i in fed), "the second pair did not solve")
    ctx.ok(ctx.canvas("delete", ids=feeds), "bulk delete")
    ctx.settle()
    # Addition passes a lone operand through, so B's 4 is right; data from the deleted 0.5 would make 4.5.
    for i in fed:
        shown = [float(v) for v in ctx.outputs(i)["preview"]]
        ctx.expect(shown == [4], f"{i} reads {shown} after its A source was deleted, not [4]: stale data, or no solve")


@check("preview-ids", "preview and enable report an id that matches nothing", ["007.preview"])
def preview_ids(ctx):
    circle = ctx.add("Curve/Circle")
    for action in ("preview", "enable"):
        bogus = ctx.canvas(action, id=str(uuid.uuid4()), enabled="false")
        ctx.refused(bogus, what=action)
        ctx.expect(any(not r["success"] for r in bogus.get("results", [])), f"{action}: no per-id error")
        ctx.ok(ctx.canvas(action, id=circle, enabled="false"), action)


# ---- types ----

@check("types", "names, aliases and pins create the type they say", ["018.1", "018.5", "018.9", "018.11"])
def types(ctx):
    guid_of = {}
    for step, specs in (("018.1", RESOLVING_TYPES), ("018.9", GUIDE_TYPES)):
        ctx.at(step)
        for spec in specs:
            reply = ctx.canvas("add", type=spec, x=0, y=0)
            ctx.expect(reply.ok, f"add {spec!r}: {reply.error[:200]}")
    ctx.at("018.11")
    for spec, wanted in ALIASES.items():
        reply = ctx.canvas("add", type=spec, x=0, y=0)
        if ctx.expect(reply.ok, f"add {spec!r}: {reply.error[:200]}"):
            ctx.expect(reply["type"] == wanted, f"{spec!r} created {reply['type']!r}, not {wanted!r}")
            category, sub = PLACES.get(wanted, (None, None))
            ctx.expect(category in (None, reply["category"]) and sub in (None, reply["subcategory"]),
                       f"{spec!r} is in {reply['category']}/{reply['subcategory']}, not {category}/{sub or '…'}")
    # The add reply has no component GUID, so a pin is proved by the catalogue entry its name and
    # category select.
    ctx.at("018.5")
    for spec, (name, guid) in PINNED.items():
        reply = ctx.canvas("add", type=spec, x=0, y=0)
        if not ctx.expect(reply.ok, f"add {spec!r}: {reply.error[:200]}"):
            continue
        ctx.expect(reply["type"] == name, f"{spec!r} created {reply['type']!r}, not {name!r}")
        if name not in guid_of:
            found = ctx.ok(ctx.canvas("search", query=name, limit=100), "search")["components"]
            guid_of[name] = {c["guid"] for c in found if c["name"] == name and not c["deprecated"]}
        ctx.expect(guid_of[name] == {guid}, f"no single current {name!r} has the pinned GUID {guid}; found {guid_of[name]}")


@check("types-refused", "an unclear type is refused with choices and adds nothing", ["018.2", "018.3", "018.4", "018.9"])
def types_refused(ctx):
    def added_nothing():
        ctx.expect(len(ctx.objects()) == before, "a refused add left an object on the canvas")
    ctx.at("018.2")
    before = len(ctx.objects())
    circle = ctx.canvas("add", type="Circle", x=0, y=0)
    ctx.refused(circle)
    ctx.expect(circle.get("code") == "ambiguous_name", f"Circle: code {circle.get('code')!r}")
    ctx.expect({"Curve", "Params"} <= {m["category"] for m in circle.get("matches", [])}
               and all(m.get("use") for m in circle.get("matches", [])), "Circle's matches lack a category or 'use'")
    added_nothing()
    ctx.at("018.3")
    cull = ctx.canvas("add", type="Cull", x=0, y=0)
    ctx.expect(cull.get("code") == "unknown_type" and "Cull Pattern" in [s["name"] for s in cull.get("suggestions", [])],
               f"Cull: {cull.raw[:200]}")
    added_nothing()
    ctx.at("018.4")
    spec = "NoSuchPlugin/Goals-Pt/Anchor"
    ctx.expect(ctx.canvas("add", type=spec, x=0, y=0).get("code") == "unknown_category", f"{spec}: not unknown_category")
    ctx.expect(ctx.canvas("add", type=str(uuid.uuid4()), x=0, y=0).get("code") == "guid_not_installed",
               "a random GUID: not guid_not_installed")
    added_nothing()
    ctx.add(PINNED["Panel"][1])
    ctx.at("018.9")
    ctx.expect(ctx.canvas("add", type="Rotate", x=0, y=0).get("code") == "ambiguous_name", "Rotate is not ambiguous")


@check("types-deprecated", "search and add agree about deprecated types", ["018.10", "018.13"])
def types_deprecated(ctx):
    ctx.at("018.13")
    only_old = None
    for query in ("Merge", "Addition", "Mirror", "Circle", "Point", "Script"):
        found = ctx.ok(ctx.canvas("search", query=query, limit=200), "search")["components"]
        exact = [c for c in found if c["name"] == query]
        if query in ("Merge", "Addition", "Mirror"):
            current = [c for c in exact if not c["deprecated"]]
            ctx.expect(len(current) == 1, f"search shows {len(current)} current {query!r}; add takes exactly one")
        names = {c["name"] for c in found}
        only_old = only_old or next((n for n in sorted(names)
                                     if all(c["deprecated"] for c in found if c["name"] == n)), None)
    ctx.at("018.10")
    if not only_old:
        raise Unclear("no name in the sampled searches exists only as a deprecated type")
    reply = ctx.canvas("add", type=only_old, x=0, y=0)
    if reply.get("code") == "ambiguous_name":
        raise Unclear(f"{only_old!r} has several deprecated types, so add asks which")
    ctx.ok(reply, f"add {only_old}")
    ctx.expect(reply.get("deprecated") is True and reply.get("warning"), f"{only_old}: no deprecation warning")


@check("component-docs", "docs and the component resource resolve strictly", ["018.8"])
def component_docs(ctx):
    ctx.ok(ctx.inspect("docs", component="Curve/Circle"), "docs Curve/Circle")
    ctx.expect(ctx.inspect("docs", component="Circle").get("code") == "ambiguous_name", "docs Circle is not ambiguous")
    for uri in ("gh://component/Curve/Circle", "gh://component/Number%20Slider"):
        got = ctx.client.rpc("resources/read", {"uri": uri})
        ctx.expect("result" in got and got["result"]["contents"][0].get("text"), f"{uri} did not render")


@check("grid-guide", "the grid guide's components and ports connect", ["018.12"])
def grid_guide(ctx):
    plane, slider = ctx.add("XY Plane"), ctx.add("slider", min=1, max=9, value=3, decimals=0)
    ctx.add("Hexagonal")
    where = ctx.ok(ctx.canvas("add", type="Rectangular", x=0, y=0), "add Rectangular")
    ctx.expect((where["category"], where["subcategory"]) == ("Vector", "Grid"), f"Rectangular: {where.raw[:200]}")
    for ports in (["Plane", "Extent X", "Extent Y", "Size X", "Size Y"], ["P", "Ex", "Ey", "Sx", "Sy"]):
        grid = ctx.add("Rectangular")
        for port in ports:
            ctx.connect(plane if port in ("Plane", "P") else slider, grid, port)
    series, cross, point = ctx.add("Series"), ctx.add("Cross Reference"), ctx.add("Construct Point")
    for target, ports in ((series, ["Start", "Step", "Count"]), (cross, ["A", "B"]), (point, ["X", "Y", "Z"])):
        for port in ports:
            ctx.connect(slider, target, port)


# ---- names ----

def placed(ctx, id_):
    info = ctx.ok(ctx.canvas("info", id=id_), "info")
    return info["x"], info["y"]


def flags(ctx):
    """How many objects are disabled and how many have their preview off."""
    summary = ctx.ok(ctx.canvas("outline"), "outline")["summary"]
    return tuple(int(re.search(rf"(\d+) {word}", summary).group(1)) for word in ("disabled", "preview off"))


@check("resolve", "ids resolve by GUID, prefix or exact nickname",
       ["019.1", "019.3", "019.4", "019.5", "019.7", "019.8", "019.9", "019.10", "019.18", "019.20", "019.21", "019.23",
        "019.24"])
def resolve(ctx):
    r, c1 = ctx.n("R"), ctx.n("C1")
    slider, circle = ctx.add("slider", "R"), ctx.add("Curve/Circle", "C1")
    ctx.at("019.1")
    for spec in (r, slider[:8]):
        ctx.expect(ctx.canvas("info", id=spec).get("id") == slider, f"info {spec!r} did not return the slider")

    ctx.at("019.3")
    mixed = ctx.canvas("delete", ids=[r, "no_such_object_here"])
    ctx.refused(mixed)
    ctx.expect(mixed["deletedIds"] == [slider] and "No object named 'no_such_object_here'." in mixed["results"][1]["error"],
               f"mixed delete: {mixed.raw[:300]}")
    ctx.expect(slider not in {o["id"] for o in ctx.objects()}, "the deleted slider is still there")
    ctx.at("019.4")
    slider = ctx.add("slider", "R")
    twice = ctx.ok(ctx.canvas("delete", ids=[r, slider]), "delete the same object twice")
    ctx.expect(twice["results"][1].get("note") == "same object as entry 0" and twice["results"][1]["success"],
               f"no repeat note: {twice.raw[:300]}")
    ctx.at()
    slider = ctx.add("slider", "R")

    ctx.at("019.5")
    ctx.ok(ctx.canvas("move", id=slider, x=77, y=88), "move")
    moved = ctx.canvas("move", moves=[{"id": r, "x": 0, "y": 0}, {"id": "no_such_object_here", "x": 1, "y": 1}])
    ctx.refused(moved)
    ctx.expect(placed(ctx, slider) == (0, 0), f"the slider is at {placed(ctx, slider)}, not 0,0")
    ctx.expect("No object named 'no_such_object_here'." in (moved["results"][1].get("error") or ""), f"{moved.raw[:300]}")
    ctx.at("019.23")
    ctx.ok(ctx.canvas("move", id=slider, x=77, y=88), "move")
    again = ctx.canvas("move", moves=[{"id": r, "x": 0, "y": 0}, {"id": slider[:8], "x": 50, "y": 50}])
    ctx.refused(again)
    ctx.expect("same object as entry 0: give one position per object" in (again["results"][1].get("error") or ""),
               f"a repeated move: {again.raw[:300]}")
    ctx.expect(placed(ctx, slider) == (0, 0), f"the slider is at {placed(ctx, slider)}, not 0,0")

    ctx.at("019.7")
    disabled, hidden = flags(ctx)
    ctx.ok(ctx.canvas("preview", ids=[c1], enabled="false"), "preview by nickname")
    ctx.expect(flags(ctx) == (disabled, hidden + 1), "the preview is not off")
    ctx.ok(ctx.canvas("enable", ids=[c1], enabled="false"), "disable by nickname")
    ctx.expect(flags(ctx)[0] == disabled + 1, "the circle is not disabled")
    ctx.ok(ctx.canvas("enable", ids=[c1], enabled="true"), "enable by nickname")

    ctx.at("019.8")
    near = r.replace("_R_", "_X_")  # one edit from the slider's nickname, two from the circle's
    wired = ctx.wire("connect", connections=[{"sourceId": r, "sourceParam": "0", "targetId": c1, "targetParam": "R"},
                                             *({"sourceId": s, "sourceParam": "0", "targetId": c1, "targetParam": "R"}
                                               for s in (near, "no_such_object_here"))])
    ctx.refused(wired)
    errors = [e.get("error") for e in wired["results"]]
    ctx.expect(errors[1] == f"Source: No object named '{near}'. Did you mean '{r}'?", f"a near miss reads {errors[1]!r}")
    ctx.expect(errors[2] == "Source: No object named 'no_such_object_here'.", f"an unlike id reads {errors[2]!r}")
    ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 1, "the good entry was not wired")
    ctx.at("019.9")
    ctx.refused(ctx.wire("list", componentId="no_such_object_here"), "No object named")
    ctx.at("019.10")
    ctx.ok(ctx.wire("disconnect", sourceId=r, sourceParam="0", targetId=c1, targetParam="R"), "disconnect by nickname")
    ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 0, "the wire is still there")

    ctx.at("019.18")
    script = ctx.add("C# Script", "CS")
    ctx.expect(ctx.script("get", id=ctx.n("CS")).get("id") == script, "gh_script get by nickname")
    ctx.at("019.20")
    for reply in (ctx.canvas("get", id=r), ctx.canvas("set", id=r, value="1"), ctx.canvas("config", id=r, decimals=1),
                  ctx.inspect("outputs", id=c1), ctx.inspect("geometry", id=c1)):
        ctx.expect(reply.get("id") in (slider, circle), f"no full GUID in {reply.raw[:150]}")

    ctx.at("019.21")
    values = ctx.add("Value List")
    before = ctx.ok(ctx.canvas("get", id=values), "get the list").get("value")
    ctx.refused(ctx.canvas("config", id=values, items="null"), what="items=null")
    ctx.expect(ctx.canvas("get", id=values).get("value") == before, "items=null changed the list")

    ctx.at("019.24")
    stamp = "2026-01-01T00:00:00"
    ctx.ok(ctx.canvas("rename", id=slider, nickname=stamp), "rename to a date")
    ctx.ok(ctx.canvas("move", moves=[{"id": stamp, "x": 5, "y": 5}]), "move by a date-shaped name")
    ctx.expect(placed(ctx, slider) == (5, 5), "the date-shaped name moved something else")
    ctx.ok(ctx.wire("connect", connections=[{"sourceId": stamp, "sourceParam": "0", "targetId": c1, "targetParam": "R"}]),
           "connect by a date-shaped name")
    group = ctx.ok(ctx.canvas("group_create", name=stamp + "Z", ids=[slider]), "group_create")["id"]
    ctx.expect(ctx.ok(ctx.canvas("outline", group=[stamp + "Z"]), "outline a date-shaped group")["groups"][0]["id"]
               in (group, group[:8]), "outline found another group")


@check("bridge-hidden", "the bridge cannot be named, listed or moved", ["019.6", "019.19"], needs=["empty"])
def bridge_hidden(ctx):
    ctx.at("019.19")
    ctx.expect(not ctx.objects(), "the empty canvas lists an object, so the bridge is not hidden")
    reply = ctx.canvas("info", id="MCP")
    ctx.refused(reply, "No object named 'MCP'.")
    ctx.expect("Protected" not in reply.raw and "Did you mean 'MCP'" not in reply.error, "the refusal gives the bridge away")
    ctx.at("019.6")
    # A failed single move reports its error in its entry, not at the top.
    bridge = bridge_id(ctx)
    for spec, what in ((str(uuid.uuid4()), "a GUID that names nothing"), (bridge, "the bridge's own GUID")):
        moved = ctx.canvas("move", id=spec, x=1, y=1)
        ctx.refused(moved, what=f"move {what}")
        entry = (moved.get("results") or [{}])[0]
        ctx.expect(f"Component not found: {spec}" in (entry.get("error") or ""), f"move {what}: {moved.raw[:300]}")
        ctx.expect("Protected" not in moved.raw, f"move {what} gives the bridge away: {moved.raw[:300]}")


# Body-only C#: the running document's objects, read by type name, so no Cordyceps assembly is referenced.
FIND_BRIDGE = """
var ids = new System.Collections.Generic.List<string>();
foreach (var o in Grasshopper.Instances.ActiveCanvas.Document.Objects)
  if (o.GetType().Name == "CordycepsComponent") ids.Add(o.InstanceGuid.ToString());
a = ids;
"""


def bridge_id(ctx):
    """The Cordyceps component's GUID. No tool reports it, by design, so a script reads it."""
    finder = ctx.add("C# Script")
    ctx.ok(ctx.script("set", id=finder, code=FIND_BRIDGE), "set the bridge finder")
    ctx.solve()
    found = ctx.outputs(finder, "a")["preview"]
    if len(found) != 1:
        raise Unclear(f"a script looking for the Cordyceps component found {found}, not one, so its own id was not tried")
    return found[0]


@check("groups", "group actions are exact, all-or-nothing and refuse themselves",
       ["008.group", "019.11", "019.12", "019.13", "019.14", "019.15", "019.16", "019.17", "019.22"])
def groups(ctx):
    slider, circle, pt = ctx.add("slider", "R"), ctx.add("Curve/Circle", "C1"), ctx.add("pt")
    posts = ctx.n("POSTS")
    ctx.at("019.11")
    before = ctx.ok(ctx.canvas("group_list"), "group_list")["count"]
    none = ctx.canvas("group_create", name=ctx.n("G"), ids=[slider, "no_such_object_here"])
    ctx.refused(none, "Nothing was changed: 1 of 2 ids did not resolve. ids[1] 'no_such_object_here'")
    ctx.expect(ctx.canvas("group_list")["count"] == before, "a refused group_create made a group")
    ctx.at("008.group")
    ctx.refused(ctx.canvas("group_add", id="no_such_group_here", ids=[slider]), "No group named", what="a typo'd group id")
    ctx.expect(ctx.canvas("group_list")["count"] == before, "a refused group_add made a group")

    ctx.at()
    group = ctx.ok(ctx.canvas("group_create", name=posts, ids=[circle]), "group_create")["id"]
    ctx.at("019.12")
    ctx.expect(ctx.ok(ctx.canvas("group_add", id=posts, ids=[slider]), "group_add")["addedCount"] == 1, "addedCount")
    ctx.refused(ctx.canvas("group_add", id=posts, ids=[group]), "is the group itself; a group cannot contain itself")
    ctx.at("019.13")
    out = ctx.canvas("group_remove", id=posts, ids=[pt])
    ctx.expect(pt in (out.get("notMembers") or []), f"notMembers lacks the point: {out.raw[:200]}")
    ctx.at("019.14")
    x, y = placed(ctx, slider)
    ctx.refused(ctx.canvas("group_move", id=posts.lower(), dx=10, dy=0), "No group named", f"Did you mean '{posts}'?")
    ctx.ok(ctx.canvas("group_move", id=posts, dx=10, dy=0), "group_move")
    ctx.expect(placed(ctx, slider) == (x + 10, y), f"group_move left a member at {placed(ctx, slider)}")
    ctx.at("019.15")
    ctx.refused(ctx.canvas("list", group=posts[:7]), what="list by part of a group name")
    ctx.expect({c["id"] for c in ctx.ok(ctx.canvas("list", group=posts), "list the group")["components"]}
               == {slider, circle}, "list group= is not its members")
    ctx.refused(ctx.canvas("list", group=circle), "Object is not a group:")
    ctx.at("019.16")
    ctx.refused(ctx.canvas("info", id=posts), f"'{posts}' is a group; group actions take its name", "take its id (")
    ctx.at("019.22")
    for reply in (ctx.wire("list", id=group), ctx.inspect("outputs", id=group), ctx.canvas("get", id=group)):
        ctx.refused(reply, "is a group; this action works on components and parameters, not groups", what="a group's GUID")
    moved = ctx.canvas("move", id=group, x=300, y=300)
    ctx.refused(moved, what="move a group by GUID")
    entry = (moved.get("results") or [{}])[0]
    ctx.expect(entry.get("code") == "wrong_kind" and "is a group; Grasshopper draws it around its members" in (entry.get("error") or ""),
               f"move a group by GUID: {moved.raw[:300]}")
    tmp = ctx.ok(ctx.canvas("group_create", name=ctx.n("TMP"), ids=[pt]), "group_create")["id"]
    ctx.ok(ctx.canvas("delete", id=tmp), "delete a group by GUID")
    ctx.expect(tmp not in {g["id"] for g in ctx.canvas("group_list")["groups"]}, "the deleted group is still listed")
    ctx.at("019.17")
    ctx.ok(ctx.canvas("group_rename", id=posts, name=posts + "2"), "group_rename")
    ctx.ok(ctx.canvas("group_rename", id=posts + "2", name=posts), "group_rename back")
    ctx.refused(ctx.canvas("group_color", id=posts, color="not-a-color"), "Invalid color")
    ctx.ok(ctx.canvas("group_color", id=posts, color="#336699"), "group_color")
    ctx.ok(ctx.canvas("group_delete", id=posts), "group_delete")
    ctx.expect({slider, circle} <= {o["id"] for o in ctx.objects()}, "group_delete removed the members")


@check("default-nicknames", "a default nickname never selects what is removed",
       ["019.2", "019.26", "019.27", "019.28", "019.29", "019.30", "019.31"], needs=["empty"])
def default_nicknames(ctx):
    ctx.at("019.2")
    twins = [ctx.add("pt"), ctx.add("pt")]
    shared = ctx.ok(ctx.canvas("info", id=twins[0]), "info")["nickname"]
    ctx.refused(ctx.canvas("info", id=shared), f"'{shared}' is the nickname of 2 objects", "name one by its id",
                *(i[:8] for i in twins))
    ctx.refused(ctx.canvas("delete", id=shared), f"'{shared}' is the default nickname of 2 objects",
                "A default nickname never selects what this action removes; pass one of these ids", *(i[:8] for i in twins))
    ctx.expect(set(twins) <= {o["id"] for o in ctx.objects()}, "a refused delete removed a point")

    ctx.at("019.26")
    slider, circle = ctx.add("slider", "R"), ctx.add("Curve/Circle")
    default = ctx.ok(ctx.canvas("info", id=circle), "info")["nickname"]
    ctx.expect(ctx.canvas("info", id=default).get("id") == circle, f"{default!r} does not resolve for info")
    ctx.ok(ctx.canvas("move", moves=[{"id": default, "x": 600, "y": 0}]), "move by the default nickname")
    ctx.expect(placed(ctx, circle) == (600, 0), "move acted on something else")
    ctx.ok(ctx.wire("connect", sourceId=slider, sourceParam="0", targetId=default, targetParam="R"), "connect")
    ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 1, "connect acted on something else")

    teaches = (f"'{default}' is the default nickname of", "never selects what this action removes. Pass id '",
               "nickname='NEW') and pass that name")
    ctx.at("019.27")
    ctx.refused(ctx.wire("disconnect", sourceId=slider, sourceParam="0", targetId=default, targetParam="R"),
                f"Target: '{default}'", *teaches)
    ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 1, "a refused disconnect cut the wire")
    ctx.ok(ctx.wire("disconnect", sourceId=slider, sourceParam="0", targetId=circle[:8], targetParam="R"), "disconnect by id")
    ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 0, "disconnect left the wire")
    ctx.at("019.28")
    ctx.connect(slider, circle, "R")
    kept = ctx.wire("clear", id=default)
    ctx.refused(kept, *teaches)
    ctx.expect(not kept.error.startswith("Target:"), "clear's refusal has a 'Target:' prefix")
    ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 1, "a refused clear cut the wire")
    for spec in (circle[:8], circle):
        ctx.connect(slider, circle, "R")
        ctx.ok(ctx.wire("clear", id=spec), f"clear by {spec!r}")
        ctx.expect(ctx.ports(circle)[1]["sourceCount"] == 0, "clear left the wire")
    ctx.at("019.29")
    typo = default[:-1]
    ctx.refused(ctx.canvas("delete", id=typo), f"No object named '{typo}'.")
    ctx.expect(f"'{default}'?" not in ctx.canvas("delete", id=typo).error, "delete suggests a default nickname")
    ctx.expect(f"Did you mean '{default}'" in ctx.canvas("info", id=typo).error, "info does not suggest the default nickname")
    ctx.refused(ctx.canvas("delete", id=default), *teaches)
    ctx.ok(ctx.canvas("delete", id=circle[:8]), "delete by the printed id")
    ctx.expect(circle not in {o["id"] for o in ctx.objects()}, "delete by id left the circle")
    ctx.at("019.31")
    circle, named = ctx.add("Curve/Circle"), ctx.add("Curve/Circle", "C3")
    mixed = ctx.canvas("delete", ids=[ctx.n("C3"), default])
    ctx.refused(mixed)
    ctx.expect(mixed["deletedIds"] == [named] and teaches[1] in mixed["results"][1]["error"], f"{mixed.raw[:300]}")
    ctx.at("019.30")
    ctx.ok(ctx.canvas("rename", id=default, nickname=ctx.n("C2")), "rename by the default nickname")
    ctx.ok(ctx.canvas("delete", id=ctx.n("C2")), "delete by the new nickname")
    ctx.expect(circle not in {o["id"] for o in ctx.objects()}, "the renamed circle is still there")


@check("disconnected", "disconnected lists a missing input on an object with a warning", ["019.25"])
def disconnected(ctx):
    # Line's A and B are required and have no default, so with nothing wired a solve warns.
    line = ctx.add("Curve/Primitive/Line")
    ctx.solve()
    entry = ctx.health_of(line)
    listed = {d["inputName"] for d in ctx.ok(ctx.inspect("disconnected"), "disconnected")["disconnected"] if d["componentId"] == line}
    ctx.expect(len(listed) == 2, f"Line with nothing wired (status {entry['status']}) lists {sorted(listed)} as disconnected, not its two inputs")
    if entry["status"] != "WARNING":
        ctx.unsure(f"Line with missing inputs reads {entry['status']}, not WARNING, so an object with both was not tried")


# ---- modifiers and trees ----

def series(ctx, count, name=None):
    slider = ctx.add("slider", min=1, max=500, value=count, decimals=0)
    made = ctx.add("Series", name)
    ctx.connect(slider, made, "Count")
    return made


@check("modifiers", "grafting changes the data, reads back, and survives a partial update",
       ["011.graft", "011.read", "011.info", "011.partial", "011.free"])
def modifiers(ctx):
    points, vectors, move = ctx.add("Construct Point"), ctx.add("Unit X"), ctx.add("Move")
    ctx.connect(series(ctx, 4), points, "X")
    ctx.connect(series(ctx, 3), vectors)
    ctx.at("011.graft")
    ctx.connect(points, move, "Geometry")
    ctx.connect(vectors, move, "Motion")
    ctx.solve()
    ctx.expect(ctx.outputs(move)["count"] == 4, f"index-matched output is {ctx.outputs(move)['count']} items, not 4")
    ctx.ok(ctx.canvas("modifier", id=move, side="input", param="Geometry", mapping="graft"), "graft")
    ctx.solve()
    out = ctx.outputs(move)
    ctx.expect((out["count"], out["branches"]) == (12, 4), f"grafted: {out['count']} items in {out['branches']} branches, "
                                                           "not 12 in 4")
    ctx.at("011.read")
    read = ctx.ok(ctx.canvas("modifier", id=move, side="input", param="Geometry"), "read the modifier")
    mapping = read["modifiers"]["mapping"]
    ctx.expect(read["mode"] == "read" and mapping == "graft", f"read back {read.raw[:200]}")
    ctx.ok(ctx.canvas("modifier", id=move, side="input", param="Geometry", mapping=mapping), "write back what was read")
    ctx.at("011.info")
    ctx.expect(all("modifiers" in p for p in ctx.ports(move) + ctx.ports(move, "outputs")) and ctx.ports(move)[0]["modifiers"]["mapping"] == "graft",
               "info does not report the graft")
    ctx.at("011.partial")
    ctx.ok(ctx.canvas("modifier", id=move, side="input", param="Geometry", simplify="true"), "simplify")
    now = ctx.ports(move)[0]["modifiers"]
    ctx.expect(now["mapping"] == "graft" and now["simplify"], f"a partial update left {now}")
    ctx.at("011.free")
    free = ctx.add("pt")
    ctx.ok(ctx.canvas("modifier", id=free, mapping="flatten"), "modifier on a free parameter")
    ctx.expect(ctx.ok(ctx.canvas("info", id=free), "info")["modifiers"]["mapping"] == "flatten", "the free parameter's flag")


@check("graft-icon", "the port shows Grasshopper's graft icon", ["011.icon"], kind="eyes")
def graft_icon(ctx):
    move = ctx.add("Move")
    ctx.ok(ctx.canvas("modifier", id=move, side="input", param="Geometry", mapping="graft"), "graft")
    ctx.canvas("zoom", id=move)
    ctx.ask("Look at the Move component's Geometry (G) input.", "Does it show the graft arrow icon?")


@check("trees", "tree reports paths, shape and alignment",
       ["020.1", "020.2", "020.4", "020.9", "020.10", "020.11"])
def trees(ctx):
    ctx.at("020.1")
    ten = series(ctx, 10, "TEN")
    number = ctx.add("num", "N")
    ctx.connect(ten, number)

    def tree(**a):
        return ctx.ok(ctx.inspect("tree", **a), "tree")["trees"]
    ctx.ok(ctx.canvas("modifier", id=number, mapping="graft"), "graft")
    ctx.solve()
    got = tree(id=number)[0]
    # Series is item-access, so its list sits on {0;0}, and a graft puts each item a level below that.
    ctx.expect(got["paths"] == ["{0;0;0}..{0;0;9}: 1 each"], f"grafted paths: {got['paths']}")
    ctx.expect(any("grafted shape" in n for n in got.get("notes", [])), f"no graft note: {got.get('notes')}")
    ctx.ok(ctx.canvas("modifier", id=number, mapping="flatten"), "flatten")
    ctx.solve()
    ctx.expect(tree(id=number)[0]["paths"] == ["{0}: 10"], f"flattened paths: {tree(id=number)[0]['paths']}")
    size = ctx.add("slider", min=1, max=9, value=3, decimals=0)
    parts = ctx.add("Partition List", "PART")
    ctx.connect(ten, parts, "List")
    ctx.connect(size, parts, "Size")
    ctx.solve()
    part = tree(id=parts, side="output")[0]
    ctx.expect(part["perBranch"] == {"min": 1, "max": 3}, f"partitioned perBranch: {part['perBranch']}")

    ctx.at("020.10")
    add = ctx.add("Addition", "ADD")
    twelve = ctx.add("num")
    ctx.connect(series(ctx, 12), twelve)
    ctx.ok(ctx.canvas("modifier", id=twelve, mapping="graft"), "graft the twelve")
    three = ctx.add("num")
    ctx.connect(series(ctx, 3), three)
    ctx.ok(ctx.canvas("modifier", id=three, mapping="graft"), "graft the three")
    ctx.connect(three, add, "A")
    ctx.connect(twelve, add, "B")
    ctx.solve()
    sides = tree(id=add, side="input")
    notes = [n for t in sides for n in t.get("notes", []) if "line up" in n]
    ctx.expect(notes == ["inputs don't line up: A has 3 branches, B has 12 branches"], f"alignment notes: {notes}")

    ctx.at("020.2")
    ctx.ok(ctx.wire("clear", id=add), "clear")
    ctx.connect(ten, add, "A")
    ctx.connect(ten, add, "B")
    ctx.ok(ctx.canvas("modifier", id=add, side="input", param="B", mapping="graft"), "graft input B")
    ctx.solve()
    b = tree(id=add, side="input", param="B")[0]
    ctx.note(f"input B's tree, read after its graft: {b['paths']} ({b['branches']} branches)")
    ctx.expect(b["branches"] == 10, "an input's tree is not the tree after its own modifier")

    ctx.at("020.4")
    many = ctx.add("num")
    ctx.connect(series(ctx, 400), many)
    jagged = ctx.add("Partition List")
    ctx.connect(many, jagged, "List")
    sizes = series(ctx, 2)  # 1, 2, 1, 2 …: no two neighbouring branches have one length, so each prints alone
    ctx.connect(ctx.add("slider", min=0, max=9, value=1), sizes, "Start")
    ctx.connect(sizes, jagged, "Size")
    ctx.solve()
    shown = len(tree(id=jagged, side="output", limit=500)[0]["paths"])
    capped = tree(id=jagged, side="output", limit=100)[0]
    if shown > 100:
        ctx.expect(len(capped["paths"]) == 100 and capped["morePathGroups"] == shown - 100,
                   f"limit=100 gives {len(capped['paths'])} and morePathGroups {capped.get('morePathGroups')} of {shown}")
    else:
        ctx.unsure(f"the test tree has only {shown} path groups, so limit=100 had nothing to cut")
    ctx.expect(len(tree(id=jagged, side="output", limit=0)[0]["paths"]) == min(20, shown), "limit=0 is not 20")
    ctx.refused(ctx.inspect("tree", id=ten, limit=-1), what="tree limit=-1")
    entries = ctx.ok(ctx.inspect("log"), "log")["total"]
    ctx.refused(ctx.inspect("log", limit=-1, clear="true"), what="log limit=-1")
    ctx.expect(ctx.inspect("log")["total"] >= entries, "a refused log call cleared the log")

    ctx.at("020.9")
    group = ctx.ok(ctx.canvas("group_create", name=ctx.n("GT"), ids=[ten]), "group_create")["id"]
    bad = ctx.inspect("tree", id=group)
    ctx.expect("is a group; tree reads components and parameters" in bad.raw, f"a group's tree: {bad.raw[:200]}")
    ctx.expect(tree(id=size)[0]["side"] == "parameter", "a slider's tree is not side 'parameter'")
    ctx.at("020.11")
    two = tree(ids=[ctx.n("TEN"), ctx.n("ADD")])
    ctx.expect({(t["object"], t["id"]) for t in two} == {(ctx.n("TEN"), ten), (ctx.n("ADD"), add)}, "tree ids= objects")


@check("tree-states", "a tree says when its owner is locked, failed or the solver is off", ["020.7", "020.3"])
def tree_states(ctx):
    add, bad = ctx.add("Addition"), ctx.add("num")
    text = ctx.ok(ctx.canvas("constant", value="not a number", x=0, y=300), "constant")["id"]
    ctx.connect(series(ctx, 3), add, "A")
    ctx.connect(series(ctx, 3), add, "B")
    ctx.connect(text, bad)
    ctx.at("020.7")
    ctx.ok(ctx.canvas("enable", id=add, enabled="false"), "disable")
    ctx.solve()
    locked = ctx.inspect("tree", id=add, side="output")["trees"][0]
    ctx.expect(locked.get("solved") is False and "locked (disabled)" in (locked.get("note") or ""), f"locked: {locked}")
    failed = ctx.inspect("tree", id=bad)["trees"][0]
    ctx.expect(failed.get("message"), f"a failed parameter's tree has no message: {failed}")
    ctx.at("020.3")
    ctx.ok(ctx.doc("solver", enabled="false"), "solver off")
    off = ctx.inspect("tree", id=add, side="output")
    ctx.expect(off.get("solver") == "off: this document's solver is disabled", f"solver reads {off.get('solver')!r}")
    ctx.ok(ctx.doc("solver", enabled="true"), "solver on")


# ---- outline and status ----

SUMMARY = re.compile(r"^\d+ objects? · \d+ groups? · \d+ errors? · \d+ warnings? · \d+ disconnected · "
                     r"\d+ disabled · \d+ not solved · \d+ preview off")


def lines_of(value):
    """Every printed line in an outline reply, whatever section it is in."""
    if isinstance(value, str):
        return [value]
    if isinstance(value, dict):
        return [line for v in value.values() for line in lines_of(v)]
    if isinstance(value, list):
        return [line for v in value for line in lines_of(v)]
    return []


def shows_stale(outline):
    """The counts on the lines read `N stale`; the summary's own counts never do."""
    return any(re.search(r"\b\d+ stale\b", line) for line in lines_of(outline.get("networks")) + lines_of(outline.get("groups")))


@check("outline", "outline summarises a grouped canvas and its names resolve",
       ["021.3", "021.5", "021.7", "021.8", "021.9", "021.12", "021.16", "021.20"],
       needs=["empty"])
def outline(ctx):
    a = ctx.add("slider", "A", min=0, max=100, value=50, decimals=0)
    add, circle = ctx.add("Addition", "SUM"), ctx.add("Curve/Circle", "CIR")
    ctx.connect(a, add, "A")
    ctx.connect(a, add, "B")
    ctx.connect(add, circle, "R")
    memo = ctx.ok(ctx.canvas("constant", value="read me", x=0, y=300, nickname=ctx.n("NOTE")), "constant")["id"]
    wired = ctx.add("Panel", "WIRED")
    ctx.connect(add, wired)
    ctx.connect(circle, ctx.add("Panel", "TAIL"))
    child, parent, light = ctx.n("CHILD"), ctx.n("PARENT"), ctx.n("LIGHT")
    child_id = ctx.ok(ctx.canvas("group_create", name=child, ids=[a, add]), "group_create")["id"]
    ctx.ok(ctx.canvas("group_create", name=parent, ids=[child_id, circle]), "nest a group")
    ctx.ok(ctx.canvas("group_create", name=light, ids=[add, circle]), "overlap a group")
    ctx.solve()
    ctx.ok(ctx.canvas("preview", id=circle, enabled="false"), "preview off")
    ctx.ok(ctx.canvas("enable", id=circle, enabled="false"), "disable")

    top = ctx.ok(ctx.canvas("outline"), "outline")
    ctx.expect(SUMMARY.match(top["summary"]), f"summary: {top['summary']!r}")
    lines = lines_of({k: v for k, v in top.items() if k != "status"})
    whole = ctx.ok(ctx.canvas("outline", group=parent), "outline the parent")["groups"][0]
    ctx.at("021.3")
    slider_line = next((t for t in lines if t.startswith(ctx.n("A") + " · ")), "")
    ctx.expect("Number Slider = 50 (0..100)" in slider_line, f"the slider's line: {slider_line!r}")
    names = {t.split(" · ")[0] for key in ("controls", "disabled", "problems") for t in lines_of(top.get(key))} \
        | {t.split(" · ")[0] for t in lines_of(whole["objects"])}
    for name in names:
        ctx.expect(ctx.canvas("info", id=name).ok or ctx.canvas("outline", group=name).ok,
                   f"the printed name {name!r} does not resolve")
    ctx.at("021.5")
    ctx.expect("1 disabled" in top["summary"], f"{top['summary']!r}")
    ctx.expect(any(f"{ctx.n('CIR')} (disabled)" in t for t in lines_of(top.get("groups"))), f"its count: {top.get('groups')}")
    ctx.expect(any(t.startswith(ctx.n("CIR")) for t in lines_of(top.get("disabled"))), "the disabled circle is not listed")
    state = ctx.ok(ctx.inspect("tree", id=circle, side="output"), "tree")["trees"][0]
    ctx.expect(state.get("solved") is False, f"the disabled circle's tree reads solved={state.get('solved')}")
    ctx.at("021.7")
    ctx.expect("1 preview off" in top["summary"], f"{top['summary']!r}")
    ctx.expect(any(t.startswith(ctx.n("CIR")) and " · preview off" in t for t in lines_of(whole["objects"])),
               "no 'preview off' on the circle's group-detail line")
    ctx.at("021.8")
    group_lines = {name: next((t for t in lines_of(top.get("groups")) if t.startswith(name)), "") for name in (child, parent, light)}
    ctx.expect(f"contains: {child} (2 objects)" in group_lines[parent], f"the parent's line: {group_lines[parent]!r}")
    detail = ctx.ok(ctx.canvas("outline", group=child), "outline the child")["groups"][0]
    ctx.expect(detail["summary"].endswith(f"inside {parent}"), f"the child's summary: {detail['summary']!r}")
    ctx.at("021.9")
    # The overview prints top-level groups only: the nested child has no line of its own there.
    ctx.expect(f"shares 2 objects with {light}" in group_lines[parent] and f"shares 2 objects with {parent}" in group_lines[light],
               f"no 'shares … objects with': {group_lines[parent]!r}, {group_lines[light]!r}")

    ctx.at("021.12")
    around = lines_of(ctx.ok(ctx.canvas("outline", id=memo), "outline the note")) \
        + lines_of(ctx.ok(ctx.canvas("outline", id=wired), "outline the panel"))
    note_lines = [t for t in lines + around if t.startswith(ctx.n("NOTE"))]
    ctx.expect(any('"read me"' in t for t in note_lines), f"the unwired panel's text is not shown: {note_lines}")
    ctx.expect(not any('= "' in t for t in lines + around if t.startswith(ctx.n("WIRED"))), "a wired panel prints a text")

    ctx.at("021.16")
    ctx.refused(ctx.canvas("outline", id=child_id, depth=3), "depth only applies when id names an object")
    ctx.refused(ctx.canvas("outline", depth=3), "depth only applies with id")
    ctx.expect(ctx.ok(ctx.canvas("outline", id=child_id), "outline a group id").get("groups"), "no group detail for its id")

    ctx.at("021.20")
    for odd in (f"Width (m) {ctx.run.tag}", f"A · B {ctx.run.tag}"):
        ctx.ok(ctx.canvas("rename", id=a, nickname=odd), "rename")
        printed = [t for t in lines_of(ctx.canvas("outline").get("controls")) if "Number Slider = 50" in t]
        ctx.expect(printed and printed[0].startswith(a[:8]), f"{odd!r} prints as {printed}")
        ctx.expect(ctx.canvas("info", id=odd).get("id") == a, f"{odd!r} does not resolve")


@check("outline-labels", "outline maps ids printed in place of nicknames back to them",
       ["026.1", "026.2", "026.3", "026.4"], needs=["empty"])
def outline_labels(ctx):
    slider = ctx.add("slider")
    sums = [ctx.add("Addition"), ctx.add("Addition")]
    for i in sums:
        ctx.connect(slider, i, "A")
    group = ctx.ok(ctx.canvas("group_create", name=ctx.n("PLAIN"), ids=[slider, *sums]), "group_create")["id"]
    ctx.at("026.4")
    ctx.expect("labels" not in ctx.ok(ctx.canvas("outline"), "outline"), "labels is present with nothing to map")
    ctx.at()

    wide, shared, odd = f"Width (m) {ctx.run.tag}", ctx.n("SUM"), f"A · B {ctx.run.tag}"
    ctx.ok(ctx.canvas("rename", id=slider, nickname=wide), "rename")
    for i in sums:
        ctx.ok(ctx.canvas("rename", id=i, nickname=shared), "rename")
    ctx.ok(ctx.canvas("group_rename", id=group, name=odd), "group_rename")
    ctx.at("026.1")
    wanted = {slider: wide, sums[0]: shared, sums[1]: shared, group: odd}
    listed = {}
    for view, arguments, whose in (("the overview", {}, [slider, group]), ("group=", {"group": group}, list(wanted)),
                                   ("id=", {"id": slider}, [slider])):
        reply = ctx.ok(ctx.canvas("outline", **arguments), f"outline {view}")
        labels = reply.get("labels") or {}
        text = " ".join(lines_of({k: v for k, v in reply.items() if k not in ("labels", "status")}))
        for i in whose:
            printed = next((k for k in labels if i.startswith(k)), None)
            if ctx.expect(printed and labels[printed] == wanted[i], f"{view}: no label for {wanted[i]!r} in {labels}"):
                ctx.expect(printed in text, f"{view}: no line shows the id {printed}")
                listed[printed] = i
    ctx.at("026.2")
    for printed, i in listed.items():
        ctx.expect(ctx.canvas("info", id=printed).get("id") == i, f"the listed id {printed!r} does not resolve")
    ctx.at("026.3")
    ctx.refused(ctx.canvas("info", id=shared), *(i[:8] for i in sums))


@check("status", "status lists parameters and agrees with outline", ["021.14", "021.17", "021.18", "021.21", "021.4"],
       needs=["empty"])
def status(ctx):
    slider, bad, note = ctx.add("slider"), ctx.add("num", "BAD"), ctx.add("Panel")
    text = ctx.ok(ctx.canvas("constant", value="not a number", x=0, y=300), "constant")["id"]
    ctx.connect(text, bad)
    ctx.add("Move")
    ctx.solve()
    ctx.at("021.14")
    got = ctx.ok(ctx.inspect("status"), "status")
    outlined = ctx.ok(ctx.canvas("outline"), "outline")
    by_id = {c["id"]: c for c in got["components"]}
    ctx.expect(by_id[bad]["status"] in ("ERROR", "WARNING") and by_id[bad]["message"], f"the bad number: {by_id[bad]}")
    for healthy in (slider, note):
        ctx.expect(by_id[healthy]["status"] == "OK", f"a healthy parameter: {by_id[healthy]}")
        ctx.expect(by_id[healthy]["name"], "an entry has an empty name")
    ctx.expect(all(set(c) == {"id", "name", "type", "status", "message"} for c in got["components"]), "an entry's fields changed")
    ctx.expect(any(t.startswith(ctx.n("BAD")) for t in lines_of(outlined.get("problems"))),
               f"outline's problems lack the bad number: {outlined.get('problems')}")
    ctx.at("021.17")
    params = ctx.ok(ctx.inspect("status", category="Params"), "status category=Params")["components"]
    ctx.expect({slider, bad, note} <= {c["id"] for c in params} and not any(c["type"] == "Move" for c in params),
               "category='Params' is not the parameters alone")
    ctx.at("021.18")
    top = outlined["summary"]
    counts = {k: int(re.search(rf"(\d+) {k}", top).group(1)) for k in ("error", "warning", "disconnected")}
    ctx.expect(counts == {k: got["summary"][k] for k in counts}, f"status {got['summary']} against outline {top!r}")
    ctx.at("021.21")
    for id_, type_ in ((slider, "Number Slider"), (note, "Panel")):
        ctx.note(f"a fresh {type_} is nicknamed {ctx.ok(ctx.canvas('info', id=id_), 'info')['nickname']!r}")
        ctx.ok(ctx.canvas("rename", id=id_, nickname=""), "clear the nickname")
        ctx.expect(ctx.health_of(id_)["name"] == type_, f"a nameless {type_} reads {ctx.health_of(id_)['name']!r} in status")

    ctx.at("021.4")
    ctx.ok(ctx.doc("solver", enabled="false"), "solver off")
    off = ctx.ok(ctx.canvas("outline"), "outline with the solver off")
    ctx.expect(shows_stale(off) and off["solver"] == "off: this document's solver is disabled",
               f"solver off: {off.raw[:400]}")
    ctx.expect(off.get("note") == "counts are from the last solution and may be out of date", f"note: {off.get('note')!r}")
    ctx.ok(ctx.doc("solver", enabled="true"), "solver on")


# ---- edits ----

def digest(ctx):
    """The canvas as the tools report it, for before and after comparisons."""
    canvas = {}
    for obj in ctx.objects():
        info = ctx.canvas("info", id=obj["id"])
        info = {k: v for k, v in info.items() if k not in ("status", "host_status", "success")}
        for port in info.get("inputs", []) + info.get("outputs", []):
            port.pop("dataCount", None)
        info.pop("dataCount", None)
        info.pop("runtimeMessageLevel", None)
        canvas[obj["id"]] = {"info": info, "value": ctx.canvas("get", id=obj["id"]).get("value")}
        if obj["name"].endswith("Script"):
            canvas[obj["id"]]["source"] = ctx.script("get", id=obj["id"]).get("source")
    wires = sorted(str((c["source"]["componentId"], c["source"]["param"], c["target"]["componentId"], c["target"]["param"]))
                   for c in ctx.ok(ctx.wire("list"), "wires")["connections"])
    found = sorted((g["id"], g["name"], str(g["color"]), tuple(sorted(g["memberIds"])))
                   for g in ctx.canvas("group_list")["groups"])
    # info does not say whether an object is disabled or hidden; outline's summary counts both.
    flags = re.findall(r"\d+ disabled|\d+ preview off", ctx.ok(ctx.canvas("outline"), "outline")["summary"])
    return {"objects": canvas, "wires": wires, "groups": found, "flags": flags}


@check("rollback", "a call that fails partway leaves everything as it was", ["024.6"])
def rollback(ctx):
    merge = ctx.add("Merge")
    while len(ctx.ports(merge)) < 3:
        ctx.ok(ctx.canvas("zoomable", id=merge, side="input", operation="add"), "add an input")
    for port in range(3):
        ctx.connect(ctx.add("slider"), merge, str(port))
    before = digest(ctx)
    reply = ctx.canvas("zoomable", id=merge, side="input", operation="set_count", count=0)
    if reply.ok:
        raise Unclear("this Merge accepted count=0, so nothing had to be rolled back")
    ctx.refused(reply, "set_count could not reach 0 input parameters", "rolled back")
    ctx.expect(reply.get("rolledBack") is True, "rolledBack is not true")
    ctx.expect(digest(ctx) == before, "the canvas is not what it was before the failed call")


@check("edit-replies", "edits name their undo step; calls that change nothing do not", ["024.replies", "024.1", "024.8-off"])
def edit_replies(ctx):
    slider, circle = ctx.add("slider"), ctx.add("Curve/Circle")
    wire = {"sourceId": slider, "sourceParam": "0", "targetId": circle, "targetParam": "R"}
    ctx.at("024.replies")
    ctx.expect(ctx.wire("connect", **wire).get("undo") == "Cordyceps: gh_wire connect", "connect's undo name")
    ctx.at("024.1")
    ctx.expect(not ctx.ok(ctx.wire("connect", connections=[wire]), "reconnect").get("undo"), "an existing wire records an undo")
    ctx.ok(ctx.wire("clear", id=circle), "clear")
    ctx.expect(not ctx.ok(ctx.wire("clear", id=circle), "clear again").get("undo"), "clearing no wires records an undo")
    ctx.at("024.8-off")
    ctx.ok(ctx.doc("solver", enabled="false"), "solver off")
    edit = ctx.ok(ctx.canvas("set", id=slider, value="1"), "set with the solver off")
    ctx.expect((edit.get("solve") or {}).get("state") == "solver_disabled" and edit["solve"].get("remedy"),
               f"an edit with the solver off: {edit.raw[:200]}")
    ctx.ok(ctx.doc("solver", enabled="true"), "solver on")
