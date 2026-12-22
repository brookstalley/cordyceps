"""Checks of script components (writing, ports, rebuilds) and of how solves are waited for."""

import concurrent.futures
import time

from checks_canvas import digest
from runner import Unclear, check

# C# goes in as top-level statements: a body that only defines RunScript is never invoked.
SLEEP = "System.Threading.Thread.Sleep((int)(System.Convert.ToDouble(x) * 1000)); a = x;"


def port(name, type_="double"):
    return {"name": name, "type": type_}


def names(ports):
    return [p["name"] for p in ports]


def text(ctx, id_, output="a"):
    return ctx.outputs(id_, output)["preview"]


def rebuilt(ctx, reply, what):
    """A successful write says it rebuilt, and whether the running program matched."""
    ctx.ok(reply, what)
    ctx.expect(reply.get("rebuilt") is True, f"{what}: rebuilt is {reply.get('rebuilt')}: {reply.get('rebuildSkipped')}")
    ctx.expect("verified" in reply or reply.get("verificationSkipped"), f"{what}: neither verified nor a reason why not")
    if reply.get("verified") is False:
        ctx.expect(reply.get("runningSource"), f"{what}: verified=false without the running source")
        ctx.note(f"{what}: verified=false; compare runningSource by eye: {str(reply.get('runningSource'))[:200]!r}")
    return reply


def wired_script(ctx, type_="C# Script", inputs=("x", "y"), name=None):
    """A script with a slider wired into each input. Returns its id and the sliders'."""
    made = ctx.add(type_, name)
    ctx.ok(ctx.script("configure", id=made, inputs=[port(i) for i in inputs]), "configure")
    sliders = []
    for name_ in inputs:
        sliders.append(ctx.add("slider", min=0, max=10, value=len(sliders) + 2))
        ctx.connect(sliders[-1], made, name_)
    return made, sliders


@check("script-set", "a script write runs on the next solve, and says it rebuilt",
       ["014.csharp", "014.truth", "014.python", "014.latency", "013.cascade", "013.directive"])
def script_set(ctx):
    for type_, first, second in (
            ("C# Script", 'a = "smoke-one";', 'a = "smoke-two";'),
            ("Maths/Python 3 Script", 'a = "smoke-one"', 'a = "smoke-two"'),
            ("Script", '#! python 3\na = "smoke-one"', '#! python 3\na = "smoke-two"')):
        made, panel = ctx.add(type_), ctx.add("Panel")
        for code, wanted in ((first, "smoke-one"), (second, "smoke-two")):
            start = time.monotonic()
            rebuilt(ctx, ctx.script("set", id=made, code=code), f"set on {type_}")
            seconds = time.monotonic() - start
            ctx.expect(seconds < 60, f"set on {type_} took {seconds:.0f}s")
            if wanted == "smoke-one":
                ctx.note(f"first set on {type_}: {seconds:.1f}s")
                ctx.connect(made, panel, "0", "a")
            ctx.solve()
            shown = ctx.ok(ctx.inspect("tree", id=panel), "the panel's tree")["trees"][0]
            ctx.expect(text(ctx, made) == [wanted] and shown["items"] == 1, f"{type_} gives {text(ctx, made)}, not {wanted!r}")
            health = ctx.health_of(made)
            ctx.expect(health["status"] == "OK", f"{type_}: {health['status']} {health.get('message')}")
    log = " ".join(e["message"] for e in ctx.ok(ctx.inspect("log", limit=500), "log")["entries"])
    if "WriteScriptSource: source set on" not in log:
        raise Unclear("the log no longer holds a WriteScriptSource line")
    ctx.expect("via SetSourceMethod" in log, "no write went through SetSource; the log names another route")


@check("script-only", "gh_script refuses what is not a script", ["013.gate", "022.2", "007.configure"])
def script_only(ctx):
    merge = ctx.add("Merge")
    ctx.connect(ctx.add("slider"), merge)
    before = digest(ctx)
    ctx.refused(ctx.script("configure", id=merge, inputs=[port("x")]), "is not a script component",
                "gh_canvas(action='zoomable')")
    for type_ in ("Curve/Circle", "Panel", "slider", "Addition"):
        ctx.refused(ctx.script("set", id=ctx.add(type_), code="a = 1;"), "is not a script component", what=type_)
    now = digest(ctx)
    ctx.expect(now["objects"][merge] == before["objects"][merge] and now["wires"] == before["wires"], "the Merge changed")
    made, _ = wired_script(ctx)
    before = digest(ctx)
    ctx.refused(ctx.script("configure", id=made, inputs='[{"name":"x"'), "Invalid inputs JSON:")
    ctx.expect(digest(ctx) == before, "malformed inputs JSON changed the component")


@check("configure-wires", "configure keeps wires by name and reports the ones it cuts", ["005.all"])
def configure_wires(ctx):
    made, sliders = wired_script(ctx)
    adder = ctx.add("Addition")
    ctx.connect(made, adder, "A", "a")

    def sources():
        return {p["name"]: p["sourceCount"] for p in ctx.ports(made)}
    kept = ctx.ok(ctx.script("configure", id=made, inputs=[port("x"), port("y"), port("z")]), "add an input")
    ctx.expect(sources() == {"x": 1, "y": 1, "z": 0} and not kept.get("lostConnections"), f"after adding z: {sources()}")
    ctx.expect(ctx.ports(adder)[0]["sourceCount"] == 1, "configuring inputs cut an output's wire")

    renamed = ctx.ok(ctx.script("configure", id=made, inputs=[port("x"), port("w"), port("z")]), "rename an input")
    lost = renamed.get("lostConnections") or []
    ctx.expect(len(lost) == 1 and renamed.get("reconnectHint"), f"rename: {renamed.raw[:300]}")
    hint = [{**c, "targetParam": "w"} if c.get("targetParam") == "y" else c for c in lost]
    ctx.ok(ctx.wire("connect", connections=hint), "reconnect from lostConnections")
    ctx.expect(sources()["w"] == 1, "the hint did not restore the wire")

    cleared = ctx.ok(ctx.script("configure", id=made, outputs=[]), "outputs=[]")
    ctx.expect(cleared.get("lostConnections"), "clearing the outputs reported no lost wire")
    ctx.expect(sources()["x"] == 1, "clearing the outputs touched the inputs")
    dropped = ctx.ok(ctx.script("set", id=made, code="private void RunScript(double x, ref object a)\n{\n  a = x;\n}"),
                     "set with fewer ports")
    if dropped.get("lostConnections"):
        ctx.expect(set(dropped["lostConnections"][0]) == set(lost[0]) and dropped.get("reconnectHint"),
                   f"set and configure report lost wires differently: {dropped['lostConnections'][0]} / {lost[0]}")
    else:
        ctx.expect(False, "set dropped a wired input and reported no lost wire")


@check("script-ports", "changing ports rebuilds; removing one needs the id",
       ["022.1", "022.3", "022.4", "022.5", "022.6", "022.7", "022.8", "022.9"], needs=["empty"])
def script_ports(ctx):
    cs, _ = wired_script(ctx)
    py, merge = ctx.add("Maths/Python 3 Script"), ctx.add("Merge")
    ctx.connect(ctx.add("slider"), merge)

    def nick(id_):
        return ctx.ok(ctx.canvas("info", id=id_), "info")["nickname"]
    cs_nick, py_nick, merge_nick = nick(cs), nick(py), nick(merge)

    rebuilt(ctx, ctx.script("set", id=cs, code="a = x;"), "set")
    three = [port("x"), port("y"), port("z")]
    grown = rebuilt(ctx, ctx.script("configure", id=cs_nick, inputs=three), "configure without code")
    ctx.expect("codeSet" not in grown, "codeSet is present without code")
    ctx.ok(ctx.script("configure", id=cs_nick, code="a = x + y;"), "configure with only code")
    ctx.solve()
    ctx.expect([float(v) for v in text(ctx, cs)] == [5], f"x + y gives {text(ctx, cs)}, not 5")

    added = rebuilt(ctx, ctx.canvas("zoomable", id=py_nick, side="input", operation="add"), "zoomable add on Python")
    rebuilt(ctx, ctx.script("set", id=py_nick, code=f'a = str({added["parameterName"]}) + "!"'), "set on Python")
    ctx.solve()
    ctx.expect(text(ctx, py) == ["None!"], f"the new Python port gives {text(ctx, py)}")
    rebuilt(ctx, ctx.canvas("zoomable", id=py, side="input", operation="add"), "a second zoomable add")
    ctx.solve()
    ctx.expect(ctx.health_of(py)["status"] != "ERROR", f"after a port was added: {ctx.health_of(py)}")

    rebuilt(ctx, ctx.canvas("zoomable", id=cs_nick, side="input", operation="add"), "zoomable add on C#")
    count = len(ctx.ports(cs))
    same = ctx.ok(ctx.canvas("zoomable", id=cs, side="input", operation="set_count", count=count), "set_count to the same")
    ctx.expect(same.get("rebuilt") is False and same.get("rebuildSkipped"), f"an unchanged count: {same.raw[:200]}")

    plain = ctx.ok(ctx.canvas("zoomable", id=merge_nick, side="input", operation="add"), "zoomable add on Merge")
    ctx.expect({"id", "operation", "side", "index", "parameterName", "newCount"} <= set(plain)
               and not {"rebuilt", "verified", "rebuildSkipped"} & set(plain), f"Merge's reply: {plain.raw[:200]}")

    before = digest(ctx)
    says = ("This call removes input '", "so nothing was changed", "default nickname")
    ctx.refused(ctx.canvas("zoomable", id=merge_nick, side="input", operation="remove"), *says, what="remove by nickname")
    ctx.refused(ctx.canvas("zoomable", id=merge_nick, side="input", operation="set_count", count=1), *says[1:])
    ctx.refused(ctx.canvas("zoomable", id=merge_nick, side="input", operation="remove", index=99), "Invalid index")
    ctx.refused(ctx.script("configure", id=cs_nick, inputs=[port("x")]), *says[1:])
    ctx.refused(ctx.script("configure", id=cs_nick, inputs=[]), *says[1:])
    fewer = "private void RunScript(double x, ref object a)\n{\n  a = x;\n}"
    ctx.refused(ctx.script("set", id=cs_nick, code=fewer), *says[1:])
    ctx.expect(digest(ctx) == before, "a refused removal changed the canvas")

    ctx.ok(ctx.canvas("zoomable", id=merge_nick, side="input", operation="set_count", count=len(ctx.ports(merge)) + 1),
           "grow by nickname")
    ctx.ok(ctx.canvas("zoomable", id=merge, side="input", operation="remove"), "remove by id")
    ctx.ok(ctx.canvas("zoomable", id=merge, side="input", operation="set_count", count=1), "set_count=1 by id")
    ctx.expect(len(ctx.ports(merge)) == 1, "set_count=1 left another count")
    ctx.ok(ctx.script("set", id=cs_nick, code="a = x;"), "top-level statements by nickname")
    ports = names(ctx.ports(cs))
    dropped = ctx.ok(ctx.script("set", id=cs, code=fewer), "drop ports by id")
    ctx.expect(dropped.get("lostConnections"), "dropping a wired port by id reported no lost wire")
    ctx.note(f"inputs before that set: {ports}; after: {names(ctx.ports(cs))}; outputs {names(ctx.ports(cs, 'outputs'))}")
    ctx.ok(ctx.script("configure", id=cs, code="a = x;"), "code-only configure")
    ctx.note(f"inputs after a code-only configure: {names(ctx.ports(cs))}")


@check("script-unified", "Python in the unified Script component keeps its ports", ["022.10"], needs=["empty"])
def script_unified(ctx):
    made, _ = wired_script(ctx, "Script")
    code = "#! python 3\nimport Grasshopper\nclass MyComponent(Grasshopper.Kernel.GH_ScriptInstance):\n" \
           "    def RunScript(self, x, y):\n        return x\n"
    nick = ctx.ok(ctx.canvas("info", id=made), "info")["nickname"]
    for spec in (made, nick):
        reply = ctx.ok(ctx.script("set", id=spec, code=code), f"set by {spec}")
        ctx.expect(not reply.get("lostConnections"), "a Python set cut wires")
        ctx.expect([p["sourceCount"] for p in ctx.ports(made)] == [1, 1], "an input or its wire is gone")


# ---- solves ----

def slow_chain(ctx, seconds):
    slider = ctx.add("slider", min=0, max=60, value=0, decimals=0)
    slow = ctx.add("C# Script")
    rebuilt(ctx, ctx.script("set", id=slow, code=SLEEP), "set the slow script")
    ctx.connect(slider, slow, "x")
    ctx.solve()
    # With the solver off the new value waits, so the timed recompute is the solve that sleeps.
    ctx.ok(ctx.doc("solver", enabled="false"), "solver off")
    ctx.ok(ctx.canvas("set", id=slider, value=str(seconds)), "set the delay")
    return slider, slow


@check("solve-completed", "recompute and solver on wait for the solve and report it", ["023.1", "023.6", "001.normal"])
def solve_completed(ctx):
    slider, _ = slow_chain(ctx, 2)
    off = ctx.doc("recompute")
    ctx.expect(off["solve"]["state"] == "solver_disabled" and "enabled" in off["solve"].get("remedy", ""),
               f"recompute with the solver off: {off.raw[:300]}")
    on = ctx.ok(ctx.doc("solver", enabled="true", timeout=60), "solver on")
    ctx.expect(on["solve"]["state"] == "completed" and on["solve"]["elapsedMs"] >= 1900, f"solver on: {on['solve']}")
    ctx.ok(ctx.doc("solver", enabled="false"), "solver off")
    ctx.ok(ctx.canvas("set", id=slider, value="3"), "set")
    late = ctx.doc("solver", enabled="true", timeout=1)
    ctx.expect(late["solve"]["state"] == "over_budget" and late["solverEnabled"] is True, f"timeout=1: {late['solve']}")
    ctx.need(ctx.run.wait_idle(), "the solve did not end")
    done = ctx.solve()
    ctx.expect(done["recomputed"] and done["solve"]["state"] == "completed", f"recompute: {done.raw[:200]}")
    summary = ctx.inspect("status")["summary"]
    ctx.expect((done["solve"]["errors"], done["solve"]["warnings"]) == (summary["error"], summary["warning"]),
               f"recompute counts {done['solve']} against status {summary}")
    start = time.monotonic()
    ctx.ok(ctx.canvas("list"), "list")
    ctx.note(f"an ordinary list call took {1000 * (time.monotonic() - start):.0f} ms")


@check("solve-busy", "the probe answers during a solve, and a second recompute is refused",
       ["012.probe", "012.busy", "012.recovers", "023.3", "023.4", "023.5a", "021.15"])
def solve_busy(ctx):
    slow_chain(ctx, 8)
    late = ctx.doc("solver", enabled="true", timeout=3)
    ctx.expect(late["solve"]["state"] == "over_budget" and late["solve"].get("remedy")
               and "errors" not in late["solve"], f"timeout=3 of an 8 s solve: {late['solve']}")
    during = []
    for call in (lambda: ctx.inspect("connection"), lambda: ctx.doc("recompute"),
                 lambda: ctx.client.call("gh_canvas", "outline")):
        start = time.monotonic()
        during.append((call(), time.monotonic() - start))
    (probe, _), (second, _), (outline, _) = during
    ctx.expect(probe["grasshopper"]["solving"] and probe["grasshopper"]["solving_since"], f"the probe: {probe.raw[:300]}")
    ctx.expect(not probe["rhino"]["modal_inferred"], "a solve reads as a modal dialog")
    ctx.refused(second, what="recompute during a solve")
    ctx.expect(second.get("solving") is True, f"the busy refusal: {second.raw[:200]}")
    ctx.expect(outline.get("success") is False and outline.get("solving"), f"outline during a solve: {outline.raw[:200]}")
    ctx.expect(all(seconds < 2 for _, seconds in during), f"replies took {[round(s, 1) for _, s in during]} s during a solve")
    ctx.need(ctx.run.wait_idle(), "the solve did not end")
    ctx.sleep(2.5)  # the heartbeat ticks once a second, and a refused recompute must not have been queued
    after = ctx.inspect("connection")
    ctx.expect(after["rhino"]["ui_responsive"] and not after["grasshopper"]["solving"], f"afterwards: {after.raw[:300]}")

    slow_chain(ctx, 4)
    with concurrent.futures.ThreadPoolExecutor(1) as pool:
        waiting = pool.submit(ctx.client.call, "gh_document", "solver", enabled="true", timeout=60)
        ctx.sleep(1.5)
        start = time.monotonic()
        probe = ctx.inspect("connection")
        seconds = time.monotonic() - start
        ctx.expect(seconds < 1, f"the probe took {seconds:.1f}s while another call waited")
        ctx.expect(probe["grasshopper"]["solving"], "the probe does not see the solve another call waits for")
        waited = waiting.result()
        ctx.expect(waited["solve"]["state"] == "completed", "the waiting call did not complete")
    ctx.run.track("gh_document", "solver", {}, waited)


@check("no-dialog", "no 'expired during a solution' dialog appeared", ["012.dialog"], kind="eyes")
def no_dialog(ctx):
    slow_chain(ctx, 6)
    ctx.doc("solver", enabled="true", timeout=1)
    for _ in range(5):
        ctx.canvas("list")
    ctx.need(ctx.run.wait_idle(), "the solve did not end")
    ctx.ask("The script just ran a 6 second solve and made five calls during it.",
            "Did Grasshopper stay free of any 'object expired during a solution' dialog?")
