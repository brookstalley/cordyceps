"""Checks of the Rhino document tools."""

import base64
import os
import time
import uuid

from runner import Unclear, check

PNG = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==")


def rhino_objects(ctx):
    reply = ctx.ok(ctx.scene("objects", limit=100000, includeHidden="true"), "objects")
    if reply["truncated"]:
        raise Unclear("the model has too many objects to list, so what the check makes could not be told from them")
    return {o["id"]: o for o in reply["objects"]}


def layer(ctx, name, parent=None):
    return ctx.ok(ctx.scene("layer_create", name=name, parent=parent), f"layer {name}")["fullPath"]


def layers(ctx):
    return {entry["fullPath"]: entry for entry in ctx.ok(ctx.scene("layers"), "layers")["layers"]}


def bake_points(ctx, on):
    """Ten points on a layer, baked from a default Series; returns their ids."""
    points = ctx.add("Construct Point")
    ctx.connect(ctx.add("Series"), points, "X")
    ctx.solve()
    ids = ctx.ok(ctx.canvas("bake", id=points, layer=on), "bake")["objectIds"]
    ctx.need(len(ids) == 10, f"baked {len(ids)} points, not 10")
    return ids


@check("select", "select needs a target, and says what it could not select", ["008.select"], needs=["rhino"])
def select(ctx):
    home = layer(ctx, ctx.n("SEL"))
    ids = bake_points(ctx, home)
    ctx.refused(ctx.scene("select"), "pass type='all'")
    ctx.expect(ctx.ok(ctx.scene("select", type="all"), "select all")["selectedCount"] >= 10, "type='all' missed objects")
    ctx.ok(ctx.scene("layer_set", name=home, locked="true"), "lock the layer")
    locked = ctx.scene("select", ids=ids[:1])
    ctx.expect(ids[0] in (locked.get("notSelectable") or []), f"a locked object: {locked.raw[:200]}")
    ctx.ok(ctx.scene("layer_set", name=home, locked="false"), "unlock the layer")
    ctx.ok(ctx.scene("deselect"), "deselect")  # it takes no arguments


@check("nested-layers", "set_layer and place_image create A::B::C; a shared short name is refused", ["008.layers"], needs=["rhino"])
def nested_layers(ctx):
    a, b = ctx.n("LA"), ctx.n("LB")
    ids = bake_points(ctx, layer(ctx, ctx.n("LH")))
    leaf = ctx.n("LEAF")
    deep = f"{a}::{b}::{leaf}"
    ctx.run.layers += [a, f"{a}::{b}", deep]
    ctx.expect(ctx.ok(ctx.scene("set_layer", ids=ids, layer=deep), "set_layer")["layer"] == deep, "set_layer's path")
    ctx.expect({a, f"{a}::{b}", deep} <= set(layers(ctx)), "the hierarchy is not in the layer table")
    middle = f"{b}::{ctx.n('LC')}"
    other = f"{middle}::{leaf}"
    ctx.run.layers += [b, middle, other]
    # Rhino names the picture's render material after the file, so the tag lets the run remove it.
    picture = os.path.join(ctx.run.workdir, f"{ctx.n('one')}.png")
    with open(picture, "wb") as file:
        file.write(PNG)
    placed = ctx.ok(ctx.scene("place_image", path=picture, x=0, y=0, z=0, width=1, height=1, layer=other), "place_image")
    ctx.expect(placed["layer"] == leaf and {b, middle, other} <= set(layers(ctx)), f"place_image used {placed['layer']!r}")
    # The leaf now has two parents. A name that is itself a top-level layer would not be ambiguous:
    # it is an exact full path.
    ctx.refused(ctx.scene("set_layer", ids=ids, layer=leaf), "ambiguous", deep, other)


@check("stale-ids", "actions on ids that no longer exist fail and list them", ["008.notfound"], needs=["rhino"])
def stale_ids(ctx):
    stale = str(uuid.uuid4())
    home = layer(ctx, ctx.n("ST"))
    for action, extra in (("delete", {}), ("hide", {}), ("show", {}), ("set_layer", {"layer": home}),
                          ("set_name", {"name": "x"}), ("set_color", {"color": "#FF0000"})):
        reply = ctx.scene(action, ids=[stale], **extra)
        ctx.refused(reply, what=action)
        ctx.expect(reply.get("notFound") == [stale], f"{action}: notFound is {reply.get('notFound')}")


@check("lights", "light settings are validated before anything changes", ["008.light"], needs=["rhino"])
def lights(ctx):
    ctx.refused(ctx.render("light_add", type="spot", location="0,0,10", target="0,0,0", spotAngle=120), "Invalid spotAngle: 120")
    made = ctx.ok(ctx.render("light_add", type="point", location="0,0,10", name=ctx.n("LT")), "light_add")["id"]

    def intensity():
        return {i["id"]: i["intensity"] for i in ctx.ok(ctx.render("light_list"), "light_list")["lights"]}[made]
    before = intensity()
    ctx.refused(ctx.render("light_set", ids=[made], color="not-a-color", intensity=before / 2), "Invalid color")
    ctx.expect(intensity() == before, "a refused light_set changed the intensity")
    stale = str(uuid.uuid4())
    reply = ctx.render("light_set", ids=[made, stale], intensity=before / 2)
    ctx.expect(intensity() == before / 2, "the light that exists was not changed")
    ctx.expect(stale in (reply.get("notFound") or []), f"a stale light: {reply.raw[:200]}")


@check("render-wait", "waiting for passes on a view that is not Raytraced fails at once", ["008.render-shaded"], needs=["rhino"])
def render_wait(ctx):
    if ctx.ok(ctx.render("render"), "render status").get("isRaytraced"):
        raise Unclear("the active view is Raytraced; switch it to Shaded and run again")
    start = time.monotonic()
    ctx.refused(ctx.render("render", wait=30), "is not in Raytraced display mode")
    ctx.expect(time.monotonic() - start < 10, "the refusal waited for passes first")


@check("material", "material_create keeps metallic and roughness", ["007.material"], needs=["rhino"])
def material(ctx):
    name = ctx.n("Chrome")
    ctx.ok(ctx.render("material_create", name=name, color="#CCCCCC", metallic=1, roughness=0.05), "material_create")
    listed = [m for m in ctx.ok(ctx.render("material_list"), "material_list")["materials"] if m["name"] == name]
    ctx.need(listed, "the material is not listed")
    ctx.expect(abs(float(listed[0]["metallic"]) - 1) < 0.01 and abs(float(listed[0]["roughness"]) - 0.05) < 0.01,
               f"listed as {listed[0]}")


@check("image-replace", "a failed place_image replace keeps the old picture", ["007.image"], needs=["rhino"])
def image_replace(ctx):
    rhino_objects(ctx)  # before anything is made: a model too large to list ends the check here
    good, bad = (os.path.join(ctx.run.workdir, f"{ctx.n(n)}.png") for n in ("good", "bad"))
    for path, data in ((good, PNG), (bad, b"this is not a picture")):
        with open(path, "wb") as file:
            file.write(data)
    home = layer(ctx, ctx.n("IMG"))
    where = {"x": 0, "y": 0, "z": 0, "width": 1, "height": 1, "layer": home, "name": ctx.n("PIC")}
    first = ctx.ok(ctx.scene("place_image", path=good, **where), "place_image")["objectId"]
    ctx.refused(ctx.scene("place_image", path=bad, replace="true", **where), "File is not a recognized image",
                what="a corrupt replacement")
    ctx.expect(first in rhino_objects(ctx), "the original picture is gone")


def run_command(ctx, command):
    ctx.ok(ctx.scene("script", cmd=command), command)


@check("current-layer", "deleting the current layer moves its objects and picks another", ["007.current-layer"], needs=["rhino"])
def current_layer(ctx):
    home, old = layer(ctx, ctx.n("CUR")), None
    before = set(rhino_objects(ctx))
    run_command(ctx, "_Point 0,0,0")
    drawn = {i: o for i, o in rhino_objects(ctx).items() if i not in before}
    if len(drawn) > 1:
        raise Unclear(f"more than one object appeared while the script drew one point, so none was removed: {', '.join(drawn)}")
    ctx.run.rhino_ids += drawn
    if drawn:
        short = next(iter(drawn.values()))["layer"]
        paths = [p for p, entry in layers(ctx).items() if entry["name"] == short]
        old = paths[0] if len(paths) == 1 else None
    if not old:
        raise Unclear("could not tell which layer is current, so it could not be put back")
    ids = bake_points(ctx, home)
    try:
        run_command(ctx, f'_-Layer _Current "{home}" _Enter')
        gone = ctx.ok(ctx.scene("layer_delete", name=home, deleteObjects="false"), "layer_delete")
        ctx.expect(gone["layerDeleted"] and gone["objectsMoved"] == 10 and gone["movedToLayer"] in layers(ctx),
                   f"layer_delete: {gone.raw[:300]}")
        ctx.expect(home not in layers(ctx), "the layer is still in the table")
        ctx.expect(set(ids) <= set(rhino_objects(ctx)), "objects were lost")
    finally:
        run_command(ctx, f'_-Layer _Current "{old}" _Enter')


@check("rhino-undo", "one Rhino undo takes back a whole bulk action", ["010.set_layer", "010.layer_delete", "010.bake"],
       needs=["rhino", "rhino-empty"])
def rhino_undo(ctx):
    home, away = layer(ctx, ctx.n("U1")), layer(ctx, ctx.n("U2"))
    ids = bake_points(ctx, home)

    def on():
        have = rhino_objects(ctx)
        return {have[i]["layer"] if i in have else None for i in ids}

    def undone(what, reached):
        ctx.run.need_sole_model_owner("Undo")
        run_command(ctx, "_Undo")
        if not reached():
            raise Unclear(f"_Undo sent through RunScript did not take back {what}; press Cmd+Z by hand to tell whether "
                          "the undo record or the scripted command is at fault")
    # Each step undoes only what the step before it did, so a missing record can reach back no
    # further than objects this check made.
    ctx.at("010.set_layer")
    ctx.ok(ctx.scene("set_layer", ids=ids, layer=away), "set_layer")
    ctx.expect(on() == {away}, f"after set_layer the points are on {on()}")
    undone("set_layer", lambda: on() == {home})
    ctx.expect(on() == {home}, "the undo was partial")
    ctx.at("010.layer_delete")
    ctx.ok(ctx.scene("layer_delete", name=home, deleteObjects="false"), "layer_delete")
    undone("layer_delete", lambda: home in layers(ctx) and on() == {home})
    ctx.expect(home in layers(ctx), "the layer is gone again")
    ctx.at("010.bake")
    more = bake_points(ctx, home)
    undone("bake", lambda: not set(more) & set(rhino_objects(ctx)))
    ctx.expect(on() == {home}, "undoing the second bake touched the first")


@check("metal-look", "the metallic material looks metallic", ["007.material-look"], kind="eyes", needs=["rhino"])
def metal_look(ctx):
    name = ctx.n("Chrome2")
    ctx.ok(ctx.render("material_create", name=name, color="#CCCCCC", metallic=1, roughness=0.05), "material_create")
    ctx.ask(f"Open Rhino's Materials panel and select {name!r}.", "Does its preview look like polished metal?")
