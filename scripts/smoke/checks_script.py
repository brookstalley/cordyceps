"""Checks of script components (writing, ports, rebuilds) and of how solves are waited for."""

import collections
import concurrent.futures
import re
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
        ctx.look(f"{what}: verified=false. A difference in the RunScript signature alone is expected; any other is a "
                 f"finding. Compare runningSource by eye: {str(reply.get('runningSource'))[:200]!r}")
    elif "verified" not in reply:
        ctx.note(f"{what}: not verified: {reply.get('verificationSkipped')}")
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


def runs_with(ctx, id_, name):
    """The running program has the port: body-only C# has no RunScript signature to read, so the port is
    used. Code naming a variable the program lacks fails with "The name 'z' does not exist". The code
    the check had written is put back afterwards."""
    kept = ctx.ok(ctx.script("get", id=id_), "gh_script get")["source"]
    ctx.ok(ctx.script("set", id=id_, code=f"a = {name};"), f"set code that uses {name}")
    ctx.solve()
    health = ctx.health_of(id_)
    ctx.expect(f"The name '{name}' does not exist" not in (health.get("message") or ""),
               f"the running program has no port {name}: {health['status']} {health.get('message')}")
    ctx.ok(ctx.script("set", id=id_, code=kept), "put the code back")


def log_entries(ctx):
    return collections.Counter((e["time"], e["message"]) for e in ctx.ok(ctx.inspect("log", limit=500), "log")["entries"])


@check("script-set", "a script write runs on the next solve, and says it rebuilt",
       ["014.csharp", "014.python", "014.truth", "014.latency", "013.cascade", "013.directive"])
def script_set(ctx):
    kinds = (("C# Script", "014.csharp", 'a = "{}";', ""), ("Maths/Python 3 Script", "014.python", 'a = "{}"', ""),
             ("Maths/Script", "013.directive", 'a = "{}"', "#! python 3\n"))
    routes, replies, seconds = {}, [], {}
    for type_, step, body, directive in kinds:
        ctx.at(step)
        made, panel = ctx.add(type_), ctx.add("Panel")
        # The second write leaves the language line out: the component must keep it.
        for wanted, lead in (("smoke-one", directive), ("smoke-two", "")):
            before, start = log_entries(ctx), time.monotonic()
            replies.append((type_, ctx.ok(ctx.script("set", id=made, code=lead + body.format(wanted)), f"set on {type_}")))
            seconds.setdefault(type_, time.monotonic() - start)
            routes.setdefault(type_, []).extend(
                m for _, m in log_entries(ctx) - before if m.startswith("WriteScriptSource: source set on"))
            if wanted == "smoke-one":
                ctx.connect(made, panel, "0", "a")
            ctx.solve()
            ctx.expect(text(ctx, made) == [wanted], f"{type_} gives {text(ctx, made)}, not {wanted!r}")
            shown = ctx.outputs(panel)["preview"]
            ctx.expect(shown == [wanted], f"the panel on {type_} shows {shown}, not {wanted!r}")
            health = ctx.health_of(made)
            ctx.expect(health["status"] == "OK", f"{type_}: {health['status']} {health.get('message')}")

    ctx.at("014.truth")
    for type_, reply in replies:
        rebuilt(ctx, reply, f"set on {type_}")
        if reply.get("verificationSkipped"):
            ctx.look(f"set on {type_} could not verify the running program: {reply['verificationSkipped']}")
    ctx.at("014.latency")
    for type_, took in seconds.items():
        ctx.expect(took < 60, f"the first set on {type_} took {took:.0f}s")
    ctx.note("first writes took " + ", ".join(f"{took:.1f}s ({type_})" for type_, took in seconds.items()))
    ctx.at("013.cascade")
    for type_, lines in routes.items():
        if not lines:
            ctx.unsure(f"the log has no line for the writes on {type_}; the bridge's debug level must be Info")
        ctx.expect(all(m.endswith("via SetSourceMethod") for m in lines), f"{type_} was not written through SetSource: {lines}")


@check("script-only", "gh_script refuses what is not a script", ["013.gate", "022.2", "007.configure"])
def script_only(ctx):
    ctx.at("022.2")
    merge = ctx.add("Merge")
    ctx.connect(ctx.add("slider"), merge)
    before = digest(ctx)
    ctx.refused(ctx.script("configure", id=merge, inputs=[port("x")]), "is not a script component",
                "gh_canvas(action='zoomable')")
    now = digest(ctx)
    ctx.expect(now["objects"][merge] == before["objects"][merge] and now["wires"] == before["wires"], "the Merge changed")
    ctx.at("013.gate")
    for type_ in ("Curve/Circle", "Panel", "slider", "Addition"):
        ctx.refused(ctx.script("set", id=ctx.add(type_), code="a = 1;"), "is not a script component", what=type_)
    ctx.at("007.configure")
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
    ctx.expect("a" not in names(ctx.ports(made, "outputs")), "outputs=[] left the output")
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

    def inputs(id_):
        return names(ctx.ports(id_))
    cs_nick, py_nick, merge_nick = nick(cs), nick(py), nick(merge)

    ctx.at("022.1")
    rebuilt(ctx, ctx.script("set", id=cs, code="a = x;"), "set")
    grown = rebuilt(ctx, ctx.script("configure", id=cs, inputs=[port("x"), port("y"), port("z")]), "configure without code")
    ctx.expect("codeSet" not in grown, "codeSet is present without code")
    runs_with(ctx, cs, "z")
    panel = ctx.add("Panel")
    ctx.connect(cs, panel, "0", "a")
    ctx.solve()
    ctx.expect([float(v) for v in ctx.outputs(panel)["preview"]] == [2], f"the panel shows {ctx.outputs(panel)['preview']}, not 2")
    ctx.expect([float(v) for v in text(ctx, cs)] == [2], f"after the port change x gives {text(ctx, cs)}, not 2")

    ctx.at("022.3")
    added = rebuilt(ctx, ctx.canvas("zoomable", id=py_nick, side="input", operation="add"), "zoomable add on Python")
    rebuilt(ctx, ctx.script("set", id=py, code=f'a = str({added["parameterName"]}) + "!"'), "set on Python")
    ctx.solve()
    ctx.expect(text(ctx, py) == ["None!"], f"the new Python port gives {text(ctx, py)}")
    rebuilt(ctx, ctx.canvas("zoomable", id=py, side="input", operation="add"), "a second zoomable add")
    ctx.solve()
    ctx.expect(ctx.health_of(py)["status"] != "ERROR", f"after a port was added: {ctx.health_of(py)}")

    ctx.at("022.4")
    more = rebuilt(ctx, ctx.canvas("zoomable", id=cs_nick, side="input", operation="add"), "zoomable add on C#")
    runs_with(ctx, cs, more["parameterName"])
    same = ctx.ok(ctx.canvas("zoomable", id=cs, side="input", operation="set_count", count=len(inputs(cs))), "set_count to the same")
    ctx.expect(same.get("rebuilt") is False and same.get("rebuildSkipped"), f"an unchanged count: {same.raw[:200]}")

    ctx.at("022.5")
    plain = ctx.ok(ctx.canvas("zoomable", id=merge_nick, side="input", operation="add"), "zoomable add on Merge")
    ctx.expect({"id", "operation", "side", "index", "parameterName", "newCount"} <= set(plain)
               and not {"rebuilt", "verified", "rebuildSkipped"} & set(plain), f"Merge's reply: {plain.raw[:200]}")

    says = ("This call removes input", "so nothing was changed", "default nickname")
    ctx.at("022.8")  # by the default nickname, none of these removes a port
    ctx.ok(ctx.canvas("zoomable", id=merge_nick, side="input", operation="add"), "add on Merge")
    ctx.ok(ctx.canvas("zoomable", id=py_nick, side="input", operation="add"), "add on Python")
    ctx.ok(ctx.canvas("zoomable", id=merge_nick, side="input", operation="set_count", count=len(inputs(merge)) + 1), "grow Merge")
    ctx.ok(ctx.script("configure", id=cs_nick, inputs=[*map(port, inputs(cs)), port("extra")]), "configure keeping every input")
    keeps = ", ".join(f"double {n}" for n in inputs(cs))
    ctx.ok(ctx.script("configure", id=cs_nick, code=f"private void RunScript({keeps}, ref object a)\n{{\n  a = x;\n}}"),
           "configure with code that keeps the ports")
    ctx.ok(ctx.script("set", id=py_nick, code="a = 1"), "set on Python")
    ctx.ok(ctx.script("set", id=cs_nick, code="a = x + y;"), "top-level statements")
    ctx.solve()
    ctx.expect([float(v) for v in text(ctx, cs)] == [5], f"x + y gives {text(ctx, cs)}, not 5")
    ctx.refused(ctx.canvas("zoomable", id=merge_nick, side="input", operation="remove", index=99), "Invalid index")

    ctx.at("022.6")
    before = digest(ctx)
    ctx.refused(ctx.canvas("zoomable", id=merge_nick, side="input", operation="remove"), *says, what="remove by nickname")
    ctx.refused(ctx.canvas("zoomable", id=merge_nick, side="input", operation="set_count", count=1), *says[1:],
                *(f"'{p['nickname']}'" for p in ctx.ports(merge)[1:]), what="set_count=1 by nickname")
    ctx.expect(digest(ctx) == before, "a refused removal changed the canvas")
    count = len(inputs(merge))
    ctx.ok(ctx.canvas("zoomable", id=merge, side="input", operation="remove"), "remove by id")
    ctx.expect(len(inputs(merge)) == count - 1, "remove by id left the port")
    ctx.ok(ctx.canvas("zoomable", id=merge, side="input", operation="set_count", count=1), "set_count=1 by id")
    ctx.expect(len(inputs(merge)) == 1, "set_count=1 left another count")

    ctx.at("022.7")
    before = digest(ctx)
    fewer = "private void RunScript(double x, ref object a)\n{\n  a = x;\n}"
    kept = [port(n) for n in inputs(cs) if n != "y"]
    ctx.refused(ctx.script("configure", id=cs_nick, inputs=kept), *says, "'y'", what="configure without y")
    ctx.refused(ctx.script("configure", id=cs_nick, inputs=[*kept, port("renamed")]), *says, "'y'", what="configure renaming y")
    ctx.refused(ctx.script("configure", id=cs_nick, inputs=[]), *says, *(f"'{n}'" for n in inputs(cs)), what="inputs=[]")
    ctx.refused(ctx.script("set", id=cs_nick, code=fewer), *says, what="set with fewer inputs")
    ctx.expect(digest(ctx) == before, "a refused removal changed the canvas")
    ports = inputs(cs)
    ctx.expect(ctx.ok(ctx.script("set", id=cs, code=fewer), "drop ports by id").get("lostConnections"),
               "dropping a wired port by id reported no lost wire")

    ctx.at("022.9")
    ctx.note(f"inputs before that set: {ports}; after: {inputs(cs)}; outputs {names(ctx.ports(cs, 'outputs'))}")
    ctx.ok(ctx.script("configure", id=cs, code="a = x;"), "code-only configure")
    ctx.note(f"inputs after a code-only configure: {inputs(cs)}")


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
    ctx.at("023.6")
    off = ctx.doc("recompute")
    ctx.expect(off["solve"]["state"] == "solver_disabled" and "enabled=true" in off["solve"].get("remedy", ""),
               f"recompute with the solver off: {off.raw[:300]}")
    on = ctx.ok(ctx.doc("solver", enabled="true", timeout=60), "solver on")
    ctx.expect(on["solve"]["state"] == "completed" and on["solve"]["elapsedMs"] >= 1900, f"solver on: {on['solve']}")
    ctx.ok(ctx.doc("solver", enabled="false"), "solver off")
    ctx.ok(ctx.canvas("set", id=slider, value="3"), "set")
    late = ctx.doc("solver", enabled="true", timeout=1)
    ctx.expect(late["solve"]["state"] == "over_budget" and late["solverEnabled"] is True, f"timeout=1: {late['solve']}")
    ctx.need(ctx.run.wait_idle(), "the solve did not end")
    ctx.at("023.1")
    done = ctx.solve()
    solve = done["solve"]
    ctx.expect(done["recomputed"] and solve["state"] == "completed", f"recompute: {done.raw[:200]}")
    ctx.expect(solve["elapsedMs"] >= 2900 and solve["solveMs"] <= solve["elapsedMs"], f"a 3 s solve: {solve}")
    summary = ctx.inspect("status")["summary"]
    ctx.expect((solve["errors"], solve["warnings"]) == (summary["error"], summary["warning"]),
               f"recompute counts {solve} against status {summary}")
    ctx.at("001.normal")
    for what, call in (("gh_canvas list", lambda: ctx.canvas("list")), ("rhino_scene layers", lambda: ctx.scene("layers")),
                       ("gh_canvas move", lambda: ctx.canvas("move", id=slider, x=0, y=0))):
        start = time.monotonic()
        ctx.ok(call(), what)
        ctx.note(f"{what} took {1000 * (time.monotonic() - start):.0f} ms")


# The timed solve's length. Reads (outline, tree, status) are refused as busy only once the UI thread
# has been held longer than the heartbeat's stale-after time, 5 s; before that they wait for the solve.
# The steps before outline take about 4 s (recompute's timeout=3 and a few calls), and the heartbeat's
# last tick can come up to 1 s before the solve starts, so the UI reads as blocked by about 6 s. 15 s
# leaves about 9 s for the wait and the busy outline, so this is not a race.
BUSY_SOLVE = 15


def ui_blocked_before(ctx, deadline):
    """Poll the probe until the UI reads as blocked, or the solve's time is up; whether it did."""
    while time.monotonic() < deadline:
        probe = ctx.inspect("connection")
        if not probe["grasshopper"]["solving"]:
            return False
        if probe["rhino"]["ui"] == "blocked":
            return True
        time.sleep(ctx.run.poll * ctx.run.pace)
    return False


@check("solve-busy", "the probe answers during a solve, and a second recompute is refused",
       ["012.probe", "012.busy", "012.recovers", "023.3", "023.4", "023.5a", "021.15"])
def solve_busy(ctx):
    slow_chain(ctx, BUSY_SOLVE)
    ctx.ok(ctx.doc("solver", enabled="true", timeout=60), "solver on")

    def timed(call):
        start = time.monotonic()
        reply = call()
        seconds = time.monotonic() - start
        ctx.expect(seconds < 2, f"the reply took {seconds:.1f}s during a solve")
        return reply
    ctx.at("023.3", more=True)
    began = time.monotonic()
    late = ctx.doc("recompute", timeout=3)
    ctx.need(late["solve"]["state"] == "over_budget", f"timeout=3 of a {BUSY_SOLVE} s solve: {late['solve']}")
    ctx.expect("cannot cancel" in late["solve"].get("remedy", "") and not {"errors", "warnings"} & set(late["solve"]),
               f"over budget: {late['solve']}")
    ctx.at("023.5a", "023.3", more=True)
    probe = timed(lambda: ctx.inspect("connection"))
    ctx.at("023.5a")
    ctx.expect(probe["grasshopper"]["solving"], f"over_budget, and the probe says nothing is solving: {probe.raw[:300]}")
    ctx.at("012.probe")
    ctx.expect(probe["grasshopper"]["solving"] and probe["grasshopper"]["solving_since"], f"the probe: {probe.raw[:300]}")
    # What follows needs a solve that is still running. A probe that says none is means either that
    # the probe was held until the solve ended or that it misreads it; either way the steps below
    # were not tried, and a second recompute would start a solve of its own rather than meet one.
    running = bool(probe["grasshopper"]["solving"])
    held = "the probe reported no solve running, so this was not tried"
    ctx.at("023.3", more=True)
    if running:
        ctx.expect(not probe["rhino"]["modal_inferred"], f"the probe infers a modal dialog while a solve runs: {probe.raw[:300]}")
    else:
        ctx.unsure(f"{held}: whether a running solve reads as a modal dialog")
    ctx.at("012.busy", more=True)
    if running:
        second = timed(lambda: ctx.doc("recompute"))
        ctx.refused(second, what="recompute during a solve")
        ctx.expect(second.get("solving") is True, f"the busy refusal: {second.raw[:200]}")
    else:
        ctx.unsure(f"{held}: a second recompute during a solve")
    ctx.at("021.15")
    if running:
        with concurrent.futures.ThreadPoolExecutor(1) as pool:
            # An outline sent while the UI still reads as responsive waits for the solve on the UI
            # thread. Recorded, not judged: whether such a read should wait out a long solve is open.
            early, sent = None, time.monotonic()
            if ctx.inspect("connection")["rhino"]["ui"] == "responsive":
                def outline_timed():
                    start = time.monotonic()
                    return ctx.client.call("gh_canvas", "outline"), time.monotonic() - start
                early = pool.submit(outline_timed)
            if ui_blocked_before(ctx, began + BUSY_SOLVE * ctx.run.pace):
                outline = timed(lambda: ctx.client.call("gh_canvas", "outline"))
                ctx.expect(outline.get("success") is False and outline.get("solving"),
                           f"outline once the UI reads as blocked: {outline.raw[:200]}")
            else:
                ctx.unsure("the solve ended before the UI thread read as blocked, so outline's busy reply was not tried")
            if early is not None:
                reply, took = early.result()
                ctx.note(f"an outline sent {(sent - began) / ctx.run.pace:.1f}s into the solve, while the UI read as responsive, "
                         f"answered after {took / ctx.run.pace:.1f}s with success={reply.get('success')}")
    else:
        ctx.unsure(f"{held}: outline during a solve")

    ctx.at("012.recovers")
    ctx.need(ctx.run.wait_idle(), "the solve did not end")
    ctx.sleep(2.5)  # the heartbeat ticks once a second, and a refused recompute must not have been queued
    after = ctx.inspect("connection")
    ctx.expect(after["rhino"]["ui_responsive"], f"afterwards: {after.raw[:300]}")
    ctx.at("012.busy")
    ctx.expect(not after["grasshopper"]["solving"], "the refused recompute ran after the solve")
    ctx.at("023.3")
    ctx.expect(not after["grasshopper"]["solving"], "the probe does not report idle")

    ctx.at("023.4")
    with concurrent.futures.ThreadPoolExecutor(1) as pool:
        waiting = pool.submit(ctx.client.call, "gh_document", "recompute", timeout=60)
        ctx.sleep(2)
        probe = timed(lambda: ctx.inspect("connection"))
        ctx.expect(probe["grasshopper"]["solving"], "the probe does not see the solve another call waits for")
        ctx.expect(waiting.result()["solve"]["state"] == "completed", "the waiting call did not complete")


@check("no-dialog", "no 'expired during a solution' dialog appeared", ["012.dialog"], kind="eyes")
def no_dialog(ctx):
    slow_chain(ctx, 6)
    ctx.doc("solver", enabled="true", timeout=1)
    # At once, so that all of them arrive during the solve: a call that touches the canvas waits for its end.
    with concurrent.futures.ThreadPoolExecutor(5) as pool:
        for reply in [pool.submit(ctx.client.call, tool, action) for tool, action in (
                ("gh_canvas", "list"), ("gh_wire", "list"), ("gh_document", "info"), ("gh_inspect", "status"), ("rhino_scene", "layers"))]:
            reply.result()
    ctx.need(ctx.run.wait_idle(), "the solve did not end")
    ctx.ask("The script just ran a 6 second solve and made five calls during it.",
            "Did Grasshopper stay free of any 'object expired during a solution' dialog?")
