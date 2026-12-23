"""Probes: they record what the host did, for a decision someone else makes. They never pass or fail."""

import time

from client import TransportError
from runner import Unclear, check

BROKEN = "a = DOES_NOT_COMPILE;"

# Everything past the document lookup is reflection on members found by name, so a host where one is
# missing prints that instead of failing to compile. IScriptObject.TryGetCode and Code.Diagnostics
# exist in the installed Rhino 8.38 assemblies; how they behave is what this asks.
READ_DIAGNOSTICS = """
var lines = new System.Collections.Generic.List<string>();
var target = Grasshopper.Instances.ActiveCanvas.Document.FindObject(new System.Guid("%s"), false);
System.Type face = null;
foreach (var i in target.GetType().GetInterfaces()) if (i.Name == "IScriptObject") face = i;
if (face == null) lines.Add("no IScriptObject on " + target.GetType().FullName);
else {
  var hasErrors = face.GetProperty("HasErrors");
  if (hasErrors != null) lines.Add("HasErrors: " + hasErrors.GetValue(target, null));
  var arguments = new object[] { null };
  var found = face.GetMethod("TryGetCode").Invoke(target, arguments);
  lines.Add("TryGetCode: " + found);
  var code = arguments[0];
  System.Reflection.PropertyInfo property = null;
  if (code != null) foreach (var p in code.GetType().GetProperties()) if (p.Name == "Diagnostics" && property == null) property = p;
  if (property == null) lines.Add("no Diagnostics property on " + (code == null ? "null" : code.GetType().FullName));
  else {
    var set = property.GetValue(code, null) as System.Collections.IEnumerable;
    var all = new System.Collections.Generic.List<string>();
    if (set != null) foreach (var d in set) all.Add(d.ToString());
    lines.Add(set == null ? "Diagnostics is null or not enumerable" : "diagnostics: " + all.Count);
    for (int k = 0; k < all.Count && k < 5; k++) lines.Add(all[k]);
  }
}
a = lines;
// read %d
"""


@check("probe-diagnostics", "are compile diagnostics readable after a rebuild?", kind="probe", issues=["#52"])
def diagnostics(ctx):
    broken, reader = ctx.add("C# Script"), ctx.add("C# Script")
    looks = []

    def look(when):
        # A new source each time, so the reader is certain to run again.
        looks.append(when)
        ctx.ok(ctx.script("set", id=reader, code=READ_DIAGNOSTICS % (broken, len(looks))), "set the reader")
        ctx.solve()
        seen = ctx.outputs(reader, "a")["preview"]
        if not seen:
            seen = [f"the reader printed nothing: {ctx.health_of(reader)['message']}"]
        ctx.note(f"{when}: " + " | ".join(seen))

    # Disabled, the script is rebuilt by the write but no solve ever runs it.
    ctx.ok(ctx.canvas("enable", id=broken, enabled="false"), "disable")
    written = ctx.ok(ctx.script("set", id=broken, code=BROKEN), "set code that does not compile")
    ctx.note(f"the write replied rebuilt={written.get('rebuilt')}, verified={written.get('verified')}")
    look("broken code, rebuilt, never solved")
    ctx.ok(ctx.canvas("enable", id=broken, enabled="true"), "enable")
    ctx.solve()
    ctx.note(f"after a solve, status says {ctx.health_of(broken)['status']}: {ctx.health_of(broken)['message']}")
    look("broken code, after a solve")
    ctx.ok(ctx.canvas("enable", id=broken, enabled="false"), "disable")
    ctx.ok(ctx.script("set", id=broken, code="a = 1;"), "set code that compiles")
    look("good code, rebuilt, not solved")


@check("probe-revert", "does revert's own reply arrive?", ["023.7", "025.3"], kind="probe", needs=["fresh"], issues=["#121"])
def revert(ctx):
    ctx.at("023.7", "025.3")
    listing = ctx.ok(ctx.doc("snapshots"), "snapshots")
    if listing["count"] >= listing["maxSnapshots"]:
        raise Unclear("the snapshot store is full, and a new snapshot would evict the operator's oldest")
    slider = ctx.add("slider", min=0, max=10, value=2)
    name = ctx.n("revert")
    ctx.ok(ctx.doc("snapshot", name=name), "snapshot")
    ctx.ok(ctx.canvas("set", id=slider, value="7"), "set")
    ctx.run.need_sole_owner("revert")
    start = time.monotonic()
    try:
        reply = ctx.client.call("gh_document", "revert", name=name, http_timeout=90)
        ctx.note(f"the reply arrived after {time.monotonic() - start:.2f}s: success={reply.get('success')}, "
                 f"solve={(reply.get('solve') or {}).get('state')}, warning={reply.get('warning')}, error={reply.get('error')}")
    except TransportError as ex:
        ctx.note(f"no reply after {time.monotonic() - start:.2f}s: {ex}")
    back = ctx.client.wait_until_up(60)
    if back is None:
        raise Unclear("the server did not answer /health within 60 s of the revert; look at the Cordyceps component")
    ctx.note(f"the server answered /health {back:.2f}s later")
    value = ctx.ok(ctx.canvas("get", id=slider), "get the slider")["value"]
    ctx.note(f"the slider reads {value} (2 in the snapshot, 7 before the revert)")
