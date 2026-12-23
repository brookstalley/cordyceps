"""Every pending entry of .prawduct/operator-verification.md, broken into steps.

A step is (key, what it proves, what is left for a person). Checks name the steps they cover as
"<entry>.<key>". A step with nothing left is settled when all its checks pass, so what the
checks do not do must be named here; a step no check covers must say why. The self-test holds this
map to the queue: an entry added there and not here fails it.
"""

import pathlib
import re

QUEUE = pathlib.Path(__file__).resolve().parents[2] / ".prawduct" / "operator-verification.md"

WEDGE = "it needs a wedged Rhino, which ends in a forced restart"
CLUSTER = "it needs a cluster open in its editor, which no tool can open"
BRIDGE = "it removes, moves or duplicates the bridge the harness talks through"
TWO_DOCS = "it needs two definitions and a tab switch, which stops this bridge"
REAL_FILES = "it needs real definitions and a reader's judgment"
NO_CHECK = "no check covers this yet: follow the entry's step"
TWO_BRIDGES = "it needs two bridges on two ports, and the harness talks to one"
RELEASE = "it publishes to GitHub, or needs the build it published"
OLD_BUILD = "it compares replies with an older build, on the same saved definition"
RECORD = "the entry asks for a record of what the host does; no check makes one yet"

STEPS = {
    "001": [("normal", "ordinary calls work, and how long they take", "judge the noted times: a script has no earlier build to compare with"),
            ("wedge", "a wedged document answers busy, not a hang", WEDGE)],
    "002": [("bind", "a port in use shows a reason on the component", BRIDGE),
            ("teardown", "removing the bridge under load drains cleanly, and leaks no port", BRIDGE)],
    "003": [("counter", "the command count is exact under load", "read the component's Status line and Last command"),
            ("snapshots", "listing snapshots during a write is whole", None)],
    "004": [("all", "add applies range, value and decimals, in that order", None),
            ("look", "the slider reads so on the canvas", None)],
    "005": [("all", "configure keeps, omits, clears and reports wires as described", None)],
    "006": [("release", "release.sh prep and publish", "it is a release, not a Rhino check")],
    "007": [("reopen", "the server survives close, reopen and a tab switch", TWO_DOCS),
            ("configure", "malformed inputs JSON changes nothing", None),
            ("preview", "preview and enable report a bad id", None),
            ("current-layer", "deleting the current layer moves its objects",
             "deleting the only layer: needs a model with one layer"),
            ("material", "material_create keeps metallic and roughness", None),
            ("material-look", "the preview looks metallic", None),
            ("image", "a failed image replace keeps the old one", None)],
    "008": [("select", "select safety", None), ("disconnect", "disconnect existence check", None),
            ("clear", "clear keeps cluster hooks", CLUSTER), ("layers", "nested and ambiguous layers", None),
            ("group", "a typo'd group id makes no group", "refusing the bridge's own group: group the bridge by hand"),
            ("bulk", "bulk actions recompute every target", "the same inside a cluster editor"),
            ("render-shaded", "wait on a Shaded view fails at once", "wait on a Raytraced view"),
            ("sun", "a dateTime call returns the sun to computed mode", "the harness could not put the sun back"),
            ("light", "light validation", None), ("notfound", "stale ids are listed in notFound", None),
            ("jsonrpc", "string and large ids, and Accept */*", None)],
    "009": [("teardown", "teardown under load does not freeze Rhino; restart while draining", BRIDGE)],
    "010": [("set_layer", "one Undo command takes back a bulk set_layer", "the same with the undo key, and the Undo menu's wording"),
            ("layer_delete", "one Undo command restores a layer and its objects", "the same with the undo key"),
            ("bake", "one Undo command removes a whole bake", "the same with the undo key"),
            ("error", "a failed action leaves no open undo record", "it is seen in how later edits by hand undo"),
            ("script", "a scripted command keeps its own undo record", "compare by hand"),
            ("settings", "whether render settings take part in undo", "the harness does not change render settings")],
    "011": [("graft", "grafting turns N into N x M", None), ("icon", "the graft icon shows", None),
            ("read", "read mode round-trips", None), ("info", "info reports modifiers", None),
            ("partial", "a partial update keeps the graft", None), ("free", "a free parameter is its own target", None),
            ("cluster", "the graft inside a cluster", CLUSTER)],
    "012": [("dialog", "no 'expired during a solution' dialog", None), ("probe", "the probe answers during a solve", None),
            ("busy", "a busy recompute is refused, not queued", None),
            ("recovers", "the heartbeat recovers after a solve", "an endless script: " + WEDGE),
            ("documents", "a solve in another document is reported", TWO_DOCS),
            ("own-work", "a long call of ours is not read as a dialog", "it needs a definition heavy enough to hold the UI for 5 s"),
            ("modal", "an ordinary dialog is inferred", "open a Save dialog by hand and call connection"),
            ("status-block", "every reply carries the status block", None)],
    "013": [("cascade", "writes go through SetSource", None),
            ("directive", "a Python body with no directive still solves", None),
            ("visible", "a visible code input gives a clear error", "show the component's code input by hand first"),
            ("gate", "non-script components are refused", None)],
    "014": [("csharp", "a C# write shows on a Panel", None), ("truth", "the reply says rebuilt and verified", None),
            ("python", "Python 3 behaves the same", None), ("cluster", "the same inside a cluster", CLUSTER),
            ("latency", "a first write takes seconds", None), ("version", "initialize names the build", None)],
    "015": [("all", "an out-of-range port refuses and wires nothing", None)],
    "016": [("all", "two bridges, their neighbours and group are protected", "a second bridge would be protected from cleanup too")],
    "017": [("1", "unknown arguments are errors", None), ("2", "the client in use still works", "call any tool from that client"),
            ("3", "a call with only an action works", None)],
    "018": [("1", "the listed names resolve", None), ("2", "Circle is ambiguous and adds nothing", None),
            ("3", "Cull suggests Cull Pattern", None), ("4", "unknown category and GUID", None),
            ("5", "the pinned names create the pinned types", None), ("6", "ports by nickname, name and index", None),
            ("7", "partial port names are refused", None), ("8", "docs and the component resource", None),
            ("9", "the guides' names resolve", None), ("10", "a deprecated-only type warns", None),
            ("11", "every alias creates its type", None), ("12", "the grid guide's ports connect", None),
            ("13", "search and add agree on deprecation", None)],
    "019": [*[(str(i), f"step {i}", {
                6: "move the bridge by its own GUID, which no tool reveals"}.get(i)) for i in range(1, 33)],
            ("reader", "the reader facts", "several need a comma-decimal locale, an unpainted canvas or a debugger")],
    "020": [("1", "graft, flatten and partition shapes", None), ("2", "an input's tree is after its modifier", None),
            ("3", "solver off, document route", None), ("3-lock", "solver off, Lock Solver route", "both routes at once"),
            ("4", "limits", None), ("5", "null and invalid items are counted", "feed a null and an invalid curve by hand"),
            ("6", "paths and counts match the data", "compare one tree with a Panel by eye"),
            ("7", "a locked owner says so", "a failed and an expired owner's notes"),
            ("8", "several warnings show (+K more)", "it needs a component that raises several"),
            ("9", "a group is refused; a slider is a parameter", None), ("10", "inputs that do not line up", None),
            ("11", "two trees by nickname", None)],
    "021": [("1", "real definitions read well", REAL_FILES), ("2", "outline's size against list", REAL_FILES),
            ("3", "every printed name resolves", "repeat on a real definition, with the tags and port names on each line"),
            ("4", "solver off, document route", None), ("4-lock", "solver off, Lock Solver route", None),
            ("5", "a disabled component", None), ("6", "an expired object's phase", "it needs a solve caught in the middle"),
            ("7", "preview off", None), ("8", "nested groups", None), ("9", "overlapping groups", None),
            ("10", "default nicknames across installed types", REAL_FILES), ("11", "a comma-decimal locale", "it needs another OS locale"),
            ("12", "panel text", None), ("13", "an input wired to the bridge", "wire the bridge by hand"),
            ("14", "status lists parameters", None), ("15", "outline during a solve is refused at once", None),
            ("16", "depth and group ids", None), ("17", "status by category", None), ("18", "status agrees with outline", None),
            ("19", "phantom objects", "it needs an object list does not show"), ("20", "awkward nicknames print as ids", None),
            ("21", "a cleared nickname prints the type", None)],
    "022": [*[(str(i), f"step {i}", None) for i in range(1, 9)],
            ("9", "ports Rhino itself changes", "read the check's notes: they record what was seen"),
            ("10", "Python in the unified Script keeps its ports", None)],
    "023": [("1", "recompute reports completed", None), ("2", "Escape reports aborted", None), ("3", "over budget, probe live", None),
            ("4", "no lock is held while waiting", None), ("5", "Lock Solver reports locked", None),
            ("5a", "over_budget only while solving", "not_started: a script cannot make a scheduled solve that never runs"), ("6", "the document's solver switch", None),
            ("7", "clear schedules, revert waits", "read the revert probe; the rest is by hand"),
            ("8", "inside a cluster", CLUSTER), ("9", "an exception dialog", "it opens a modal dialog that only a person can close")],
    "024": [("replies", "replies name the undo step", None), ("1", "wires", None), ("2", "objects", None), ("2-clear", "clear", None),
            ("3", "values and state", "get on a value list with nothing selected: no tool can clear the selection"),
            ("4", "groups", None), ("5", "ports and scripts", "whether the script runs the restored source right after an undo"),
            ("6", "a forced rollback", "the Edit menu's Redo list"), ("7", "redo", "an agent call after an undo clears the Edit menu's Redo list"),
            ("8-off", "edits with the solver off", None), ("8", "the preview does not flicker", "watch the viewport during ten sets"),
            ("9", "inside a cluster", CLUSTER), ("10", "after an edit by hand", "move an object by hand between two agent edits"),
            ("11", "a third-party object", "it needs an installed plugin"), ("12", "what is not recorded", "read the Edit menu"),
            ("archive", "an archive comparison", "the harness compares what the tools report, not the .ghx archives")],
    "025": [("3", "revert in place, and its reply", "the probe records the reply on an unsaved definition; the entry asks for a saved one"),
            ("rest", "two saved definitions with a bridge each", TWO_DOCS)],
    "026": [("1", "every outline view maps printed ids to nicknames", None), ("2", "a listed id resolves", None),
            ("3", "a shared nickname is refused with every id", None), ("4", "labels is absent when nothing needs it", None)],
    "027": [("1", "a refused slider add leaves nothing", NO_CHECK),
            ("2", "an add with a range, value and decimals", "004.all checks the values; no check compares it with this entry's step"),
            ("3", "a refused config or set leaves the slider", NO_CHECK),
            ("4", "group_move names an absent member and succeeds", NO_CHECK + "; it also needs the undo key"),
            ("5", "a zero offset and a clean group", NO_CHECK), ("6", "group_move moves what a nested group holds", NO_CHECK),
            ("7", "per-entry replies of preview, enable, delete and move", NO_CHECK),
            ("8", "an inverted range and a long bound", "it needs a script that sets the slider's bounds directly"),
            ("9", "what a slider holds for a value its decimals cannot show", RECORD)],
    "028": [("1", "a slider, toggle, value list or button takes no wire", NO_CHECK), ("2", "a panel takes a wire", NO_CHECK),
            ("3", "Quick Graph gives no output", NO_CHECK), ("4", "a wire into its own object is refused", NO_CHECK),
            ("5", "a longer loop is refused, naming it", NO_CHECK),
            ("6", "a bulk call that closes a loop wires the first entry only", NO_CHECK + "; it also needs the undo key"),
            ("7", "validate gives connect's refusals", NO_CHECK),
            ("8", "an impossible wire can be removed", "it needs a wire made by a script or an older build"),
            ("9", "port specs on a free-floating parameter", NO_CHECK), ("10", "cluster ports and hooks", CLUSTER),
            ("11", "lostConnections still reconnect", NO_CHECK)],
    "029": [("1", "filter creates the built-in Stream Filter", "018.5 and 018.11 check it through the catalogue; read the object's own GUID by hand"),
            ("2", "the python names create the Python 3 Script component", "018.5 and 018.11 check it through the catalogue; read the object's own GUID and outputs by hand"),
            ("3", "a plain Python body runs, and configure keeps out first", NO_CHECK),
            ("4", "a RunScript that is never called warns", NO_CHECK), ("5", "correct scripts do not warn", NO_CHECK),
            ("6", "both routes keep the built-in output and the wires", NO_CHECK + "; it also needs the undo key"),
            ("7", "removal by default nickname is refused on both routes", "022.7 covers part of it; follow the entry's step"),
            ("8", "script info reports modifiers and optional", NO_CHECK),
            ("windows", "steps 1 and 2 on Windows", "it needs a Windows install")],
    "030": [("1", "each server reports itself", TWO_BRIDGES),
            ("2", "removing the second leaves the first's report alone", TWO_BRIDGES),
            ("3", "removing the first leaves the second's", TWO_BRIDGES), ("4", "a port change is reported", TWO_BRIDGES),
            ("5", "a busy reply names the port asked", TWO_BRIDGES), ("6", "UI work and /health on each port", TWO_BRIDGES)],
    "031": [("1", "outputs on a grafted tree matches the old build", OLD_BUILD),
            ("2", "geometry and reports match the old build", OLD_BUILD),
            ("3", "status matches the old build, by category too", OLD_BUILD),
            ("4", "trace lists each object of a diamond once", NO_CHECK),
            ("5", "downstream order is the document's, and survives a reload", "it needs the definition saved and reopened"),
            ("6", "trace never lists the bridge", "it needs an object wired to the bridge by hand"),
            ("7", "trace and outline show a wire into a slider", "it needs a wire made by a script"),
            ("8", "speed on 500 or more objects", REAL_FILES),
            ("9", "an object that throws is listed as unreadable", "it needs a plugin component that throws when read"),
            ("10", "trace by nickname, prefix and GUID", NO_CHECK)],
    "032": [("1", "material_instantiate refuses a bad color", NO_CHECK),
            ("2", "material_create refuses a bad emission", NO_CHECK), ("3", "valid colors apply", NO_CHECK),
            ("4", "an ambiguous short layer name is refused", "008.layers covers set_layer's refusal; place_image, and that nothing moved, by hand"),
            ("5", "a missing layer is created, then reused", NO_CHECK),
            ("6", "bulk replies with a stale id", "008.notfound covers calls with only stale ids; follow the entry's step for the rest"),
            ("7", "light_set and light_delete failures", NO_CHECK),
            ("8", "which material types take no color", "the materials' colors are judged by eye")],
    "033": [("1", "a dry run names the next rc and its commit", "it is a release command, not a Rhino check"),
            ("2", "a pre-release is published with its asset", RELEASE),
            ("3", "the latest download link does not move", RELEASE), ("4", "nothing is left behind", RELEASE),
            ("5", "a re-run replaces the asset", RELEASE), ("6", "the downloaded build reports its version", RELEASE),
            ("7", "the same from Windows", RELEASE), ("8", "the next stable publish checks its tag", RELEASE)],
    "034": [("run", "the first live run of this harness", "it is the harness's own first run: follow the entry")],
    "035": [("1", "layer_set refuses whole", NO_CHECK),
            ("2", "a bad layer path creates nothing", NO_CHECK + "; compare the name with Rhino's own Layers panel"),
            ("3", "stale ids create no layer", NO_CHECK), ("4", "a locked object is listed as failed", RECORD),
            ("5", "a locked layer, and select by filter", "008.select covers one locked id; follow the entry's step for the rest"),
            ("6", "what show does on a locked layer", RECORD), ("7", "deleted and repeated ids", NO_CHECK),
            ("8", "light_set and light_delete say why", NO_CHECK)],
    "036": [("1", "unpinned, calls follow the tab", TWO_DOCS), ("2", "target lists and pins", TWO_DOCS),
            ("3", "calls on another definition are refused", TWO_DOCS), ("4", "what still answers", TWO_DOCS),
            ("5", "focusing the pinned definition again", TWO_DOCS), ("6", "revert keeps the pin", TWO_DOCS),
            ("7", "close and reopen", TWO_DOCS), ("8", "a copy, a save, a Save As and a template", TWO_DOCS),
            ("9", "a cluster editor", TWO_DOCS), ("10", "move and clear the pin", TWO_DOCS)],
}


def unmapped(queue):
    """What to do about each pending entry STEPS lacks, or None when it lacks none."""
    missing = sorted(set(queue) - set(STEPS))
    if not missing:
        return None
    lines = [f'    "{n}": [("1", "{queue[n]}", "why a script cannot settle it, or None")],' for n in missing]
    return "\n".join([
        f"{', '.join('VRF-' + n for n in missing)}: pending in .prawduct/operator-verification.md and not in STEPS.",
        "Add each to the STEPS dict in scripts/smoke/vrf_map.py, one tuple per step of the entry:",
        *lines,
        "The tuple is (key, what the step proves, why it needs a person). When the third is None, a check in",
        'scripts/smoke/checks_*.py must list "<entry>.<key>" among the steps it covers.'])


def pending(text=None):
    """{number: title} of the entries the queue lists as pending."""
    if text is None:
        text = QUEUE.read_text(encoding="utf-8")
    found = {}
    for part in re.split(r"^## VRF-", text, flags=re.M)[1:]:
        head = part.splitlines()[0]
        if re.search(r"^\*\*Status:\*\*\s*pending", part, re.M):
            number, _, title = head.partition(" ")
            found[number] = title.lstrip("— ").strip()
    return found
