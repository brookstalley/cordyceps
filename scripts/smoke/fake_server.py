"""An in-process stand-in for the bridge, so the harness can be tested without Rhino.

It keeps a small canvas and answers in the shapes and words of the tool code under
src/Cordyceps/Tools. It proves the harness, never the product: a check that passes here has
only been shown to ask well-formed questions and to read the answers it expects.

Three things come from the source instead of being copied: each tool's argument names and its action
list are parsed from the C# signatures, so a check that sends an argument no tool declares fails; and
each action's required and optional arguments are parsed from its ActionInfo, so a check that sends an
argument the action does not take is refused with `unused_argument`, as the product refuses it.
"""

import copy
import decimal
import functools
import http.server
import json
import math
import pathlib
import re
import threading
import time
import uuid

TOOLS = pathlib.Path(__file__).resolve().parents[2] / "src" / "Cordyceps" / "Tools"
REGISTRY = TOOLS.parent / "Resources" / "ResourceRegistry.cs"
# The five prompt templates and their arguments, as the live host listed them (VRF-048 step 2).
PROMPTS = {"create_parametric_geometry": ["geometry_type", "parameter_count"], "debug_data_mismatch": ["component_id"],
           "setup_script_component": ["language", "purpose"], "optimize_canvas": [], "plan_definition": ["goal"]}
# Sentences of the help the live host gave (VRF-048 step 5); the fake's help is otherwise its ActionInfo tables.
HELP_NOTES = {"gh_canvas": ["'Panel', 'Number Slider', 'C# Script', 'Python 3 Script' and 'Stream Filter' always mean the built-in "
                            "Grasshopper type.", "A call refused because of the document answers 'code' pin_mismatch or no_document, "
                            "and one given an argument it does not use unused_argument with 'unused'; neither has candidates, and "
                            "nothing was run."],
              "gh_document": ["One sweep at a time in this Rhino: another is refused, with nothing changed, while one is running "
                              "(wait for its reply) or has not yet put its control back because a solve holds Rhino."]}


def guides():
    """{uri: (path, description)} of the embedded guides, read from ResourceRegistry as the build embeds them."""
    found = re.findall(r'RegisterEmbeddedResource\("([^"]+)",\s*"Knowledge\.([^"]+)\.md",\s*"[^"]*",\s*"([^"]*)"',
                       REGISTRY.read_text(encoding="utf-8"))
    return {uri: (TOOLS.parent / "Knowledge" / (name.replace(".", "/") + ".md"), about) for uri, name, about in found}


def read_contract():
    """{tool: (argument names, actions)} from the [McpServerTool] methods."""
    contract = {}
    for path in sorted(TOOLS.glob("*.cs")):
        source = path.read_text(encoding="utf-8")
        for match in re.finditer(r'\[McpServerTool, Description\("[^"]*Actions: ([\w|]+)"\)\]\s*public string (\w+)\((.*?)\n        \{',
                                 source, re.S):
            body = re.sub(r'"(?:[^"\\]|\\.)*"', '""', match.group(3))
            names = re.findall(r"\b(?:string|double|int|bool)\s+(\w+)\s*(?:=|,|\))", body)
            tool = re.sub(r"(?<!^)(?=[A-Z])", "_", match.group(2)).lower()
            contract[tool] = (names, set(match.group(1).split("|")))
    return contract


def read_takes():
    """{(tool, action): (required, optional)} from each tool's ActionInfo table."""
    takes = {}
    for path in sorted(TOOLS.glob("*.cs")):
        tool = re.sub(r"(?<!^)(?=[A-Z])", "_", path.name.split(".")[0].removesuffix("Tool")).lower()
        parts = re.split(r'\["(\w+)"\]\s*=\s*new ActionInfo', path.read_text(encoding="utf-8"))
        for action, block in zip(parts[1::2], parts[2::2]):
            found = []
            for key in ("Required", "Optional"):
                listed = re.search(key + r"\s*=\s*new(?: string)?\[\]\s*\{([^}]*)\}", block)
                found.append(re.findall(r'"(\w+)"', listed.group(1)) if listed else [])
            takes[(tool, action)] = tuple(found)
    return takes


def read_given_rules():
    """{(tool, action): [(trigger, names)]} from each ActionInfo's UnusedWhen.Given rules: names that
    are not used when trigger is given."""
    rules = {}
    for path in sorted(TOOLS.glob("*.cs")):
        tool = re.sub(r"(?<!^)(?=[A-Z])", "_", path.name.split(".")[0].removesuffix("Tool")).lower()
        parts = re.split(r'\["(\w+)"\]\s*=\s*new ActionInfo', path.read_text(encoding="utf-8"))
        for action, block in zip(parts[1::2], parts[2::2]):
            block = block.split("new ActionInfo")[0]
            for given in re.findall(r'UnusedWhen\.Given\(([^)]*)\)', block):
                trigger, *names = re.findall(r'"(\w+)"', given)
                rules.setdefault((tool, action), []).append((trigger, names))
    return rules


def beyond(name, value):
    """CanvasPosition.Refusal, as the live host worded it, or None: the canvas holds a float."""
    if abs(float(value)) > 3.4e38:
        return f"'{name}' is {float(value):G}, which is beyond what the canvas can hold (3.4E+38 either way)"
    return None


def taken(required, optional):
    """What ActionArguments.Taken prints: `type, x, y, and optionally nickname`."""
    if not required:
        return f"optionally {', '.join(optional)}" if optional else "no arguments"
    return ", ".join(required) + (f", and optionally {', '.join(optional)}" if optional else "")


def quoted(names):
    return ", ".join(f"'{n}'" for n in names)


def unused(names, error):
    return {"success": False, "error": error, "code": "unused_argument", "unused": list(names)}


def ports(text):
    """'Plane/P Radius/R' -> [(name, nickname)]; '_' stands for a space."""
    return [tuple(p.replace("_", " ").split("/")) for p in text.split()]


# Inputs that are required and have no default, so an unwired one is missing (ObjectHealth.IsMissing)
# and Grasshopper warns that it failed to collect data. Every other input is optional or has a default:
# Move's Geometry is optional and its Motion has a default.
REQUIRED = {"Line": ("A", "B"), "Evaluate Curve": ("C", "t")}

# What the live host's bake reported an item as, where the item's text does not say: Grasshopper's type name.
ITEM_TYPES = {("Evaluate Curve", "T"): "Vector", ("Unit X", "V"): "Vector"}

# SolverState.DefaultHeartbeatStaleAfter, in seconds of the product's clock.
HEARTBEAT_STALE_AFTER = 5.0

# name, category, subcategory, default nickname, inputs, outputs, deprecated
CATALOGUE = [
    ("Number Slider", "Params", "Input", "Slider", None, None, False),
    ("Panel", "Params", "Input", "Panel", None, None, False),
    ("Boolean Toggle", "Params", "Input", "Toggle", None, None, False),
    ("Value List", "Params", "Input", "List", None, None, False),
    ("Button", "Params", "Input", "Button", None, None, False),
    ("Quick Graph", "Display", "Graphs", "Graph", None, None, False),  # a parameter with no output grip, as on the live host
    *[(n, "Params", "Geometry", k, None, None, False) for n, k in
      (("Point", "Pt"), ("Curve", "Crv"), ("Circle", "Circle"), ("Line", "Line"), ("Rectangle", "Rec"), ("Box", "Box"))],
    *[(n, "Params", "Primitive", k, None, None, False) for n, k in
      (("Number", "Num"), ("Integer", "Int"), ("Boolean", "Bool"), ("Text", "Txt"))],
    ("Circle", "Curve", "Primitive", "Cir", "Plane/P Radius/R", "Circle/C", False),
    ("Evaluate Curve", "Curve", "Analysis", "Eval", "Curve/C Parameter/t", "Point/P Tangent/T Angle/A", False),
    ("Line", "Curve", "Primitive", "Ln", "Start_Point/A End_Point/B", "Line/L", False),
    ("Rectangle", "Curve", "Primitive", "Rectangle", "Plane/P", "Rectangle/R", False),
    ("Interpolate", "Curve", "Spline", "IntCrv", "Vertices/V", "Curve/C", False),
    ("Length", "Curve", "Analysis", "Len", "Curve/C", "Length/L", False),
    ("Merge", "Sets", "Tree", "Merge", "Data_1/D1 Data_2/D2", "Result/R", False),
    ("Merge", "Sets", "Tree", "Merge", "A/A B/B", "Result/R", True),
    ("Old Merge", "Sets", "Tree", "M", "A/A", "R/R", True),
    ("Stream Filter", "Sets", "Tree", "Filter", "Gate/G", "Stream/S", False),
    ("Series", "Sets", "Sequence", "Series", "Start/S Step/N Count/C", "Series/S", False),
    ("Range", "Sets", "Sequence", "Range", "Domain/D Steps/N", "Range/R", False),
    ("Repeat Data", "Sets", "Sequence", "Repeat", "Data/D Length/L", "Data/D", False),
    ("Cull Pattern", "Sets", "Sequence", "Cull", "List/L Cull_Pattern/P", "List/L", False),
    ("Partition List", "Sets", "List", "Partition", "List/L Size/S", "Chunks/C", False),
    ("Cross Reference", "Sets", "List", "CrossRef", "List_(A)/A List_(B)/B", "List_(A)/A List_(B)/B", False),
    ("Addition", "Maths", "Operators", "A+B", "A/A B/B", "Result/R", False),
    ("Multiplication", "Maths", "Operators", "A×B", "A/A B/B", "Result/R", False),
    ("Addition", "Maths", "Operators", "Add", "A/A B/B", "Result/R", True),
    ("Expression", "Maths", "Script", "Expression", "x/x y/y", "Result/R", False),
    ("Division", "Maths", "Operators", "A/B", "A/A B/B", "Result/R", False),
    ("C# Script", "Maths", "Script", "C#", "x/x y/y", "out/out a/a", False),
    ("Script", "Maths", "Script", "Script", "x/x y/y", "out/out a/a", False),
    ("Python 3 Script", "Maths", "Script", "Py3", "x/x y/y", "out/out a/a", False),
    ("Move", "Transform", "Euclidean", "Move", "Geometry/G Motion/T", "Geometry/G Transform/X", False),
    ("Rotate", "Transform", "Euclidean", "Rotate", "Geometry/G Angle/A Plane/P", "Geometry/G", False),
    ("Mirror", "Transform", "Euclidean", "Mirror", "Geometry/G Plane/P", "Geometry/G", False),
    ("Mirror", "Transform", "Euclidean", "Mirror", "Geometry/G", "Geometry/G", True),
    ("Scale", "Transform", "Affine", "Scale", "Geometry/G Center/C Factor/F", "Geometry/G", False),
    ("Rotate", "Vector", "Vector", "VRot", "Vector/V", "Vector/V", False),
    ("Unit X", "Vector", "Vector", "X", "Factor/F", "Unit_vector/V", False),
    ("Construct Point", "Vector", "Point", "Pt", "X_coordinate/X Y_coordinate/Y Z_coordinate/Z", "Point/Pt", False),
    ("Distance", "Vector", "Point", "Dist", "Point_A/A Point_B/B", "Distance/D", False),
    *[(f"{n} Plane", "Vector", "Plane", n, "Origin/O", "Plane/P", False) for n in ("XY", "XZ", "YZ")],
    ("Rectangular", "Vector", "Grid", "RecGrid", "Plane/P Size_X/Sx Size_Y/Sy Extent_X/Ex Extent_Y/Ey", "Cells/C Points/P", False),
    ("Hexagonal", "Vector", "Grid", "HexGrid", "Plane/P Size/S Extent_X/Ex Extent_Y/Ey", "Cells/C Points/P", False),
    ("Cylinder", "Surface", "Primitive", "Cyl", "Base/B Radius/R Length/L", "Cylinder/C", False),
    ("Sphere", "Surface", "Primitive", "Sph", "Base/B Radius/R", "Sphere/S", False),
    ("Center Box", "Surface", "Primitive", "Box", "Base/B X/X Y/Y Z/Z", "Box/B", False),
    ("Revolution", "Surface", "Freeform", "RevSrf", "Profile_curve/P Axis/A", "Surface/S", False),
    ("Area", "Surface", "Analysis", "Area", "Geometry/G", "Area/A Centroid/C", False),
    ("Solid Union", "Intersect", "Shape", "SUnion", "Breps/B", "Result/R", False),
]
GUIDS = {("Panel", "Params"): "59e0b89a-e487-49f8-bab8-b5bab16be14c",
         ("Number Slider", "Params"): "57da07bd-ecab-415d-9d86-af36d7073abc",
         ("C# Script", "Maths"): "b6ba1144-02d6-4a2d-b53c-ec62e290eeb7",
         ("Script", "Maths"): "c9b2d725-6f87-4b07-af90-bd9aefef68eb",
         ("Python 3 Script", "Maths"): "719467e6-7cf5-4848-99b0-c5dd57e5442c",
         ("Stream Filter", "Sets"): "eeafc956-268e-461d-8e73-ee05c6f72c01"}
ALIAS = {"python": "Python 3 Script", "python script": "Python 3 Script", "ghpython": "Python 3 Script",
         "c#": "C# Script", "csharp": "C# Script", "csharp script": "C# Script", "slider": "Number Slider",
         "numberslider": "Number Slider", "plane": "XY Plane", "xyplane": "XY Plane", "xy": "XY Plane", "xzplane": "XZ Plane",
         "xz": "XZ Plane", "yzplane": "YZ Plane", "yz": "YZ Plane", "cube": "Params/Box", "rect": "Params/Rectangle",
         "circ": "Params/Circle", "ln": "Params/Line", "cyl": "Cylinder", "pt": "Params/Point", "crv": "Params/Curve",
         "num": "Number", "int": "Integer", "bool": "Boolean", "str": "Text", "string": "Text", "filter": "Stream Filter",
         "streamfilter": "Stream Filter"}
SCRIPTS = ("C# Script", "Script", "Python 3 Script")
# RunScriptCheck's one shape: using lines, one RunScript definition, nothing else.
RUN_SCRIPT_ONLY = re.compile(r"\s*(using [^;]+;\s*)*((public|private|protected|internal|static|async|unsafe)\s+)*"
                             r"void RunScript\([^)]*\)\s*\{[^{}]*\}\s*")
RUN_SCRIPT_WARNING = ("This code only defines RunScript and never calls it, so the component runs nothing: its outputs stay empty "
                      "and no error is reported. Write the body as top-level statements instead (the inputs are already variables; "
                      "assign each output by name, e.g. a = x + y;) and send the code again. The ports stay as they are. Rhino calls "
                      "RunScript itself only inside 'public class Script_Instance : GH_ScriptInstance { ... }'.")
NULL = object()  # a script output that holds a null item
SLIDER_KEEPS = "a slider keeps only what its range and precision allow. Change those with action='config' (min, max, decimals)."
# As the live host refused them: these have no input grip, and a Quick Graph has no output grip.
NO_INPUT_GRIP = ("Number Slider", "Boolean Toggle", "Value List", "Button")
NO_OUTPUT_GRIP = ("Quick Graph",)
VARIABLE = SCRIPTS + ("Merge",)


class Kind:
    def __init__(self, row):
        self.name, self.category, self.sub, self.nick, inputs, outputs, self.deprecated = row
        self.is_param = inputs is None
        self.inputs, self.outputs = ports(inputs or ""), ports(outputs or "")
        key = (self.name, self.category)
        self.guid = GUIDS.get(key) if not self.deprecated and key in GUIDS else \
            str(uuid.uuid5(uuid.NAMESPACE_OID, "/".join(map(str, row))))

    def card(self):
        return {"name": self.name, "use": f"{self.category}/{self.name}", "category": self.category, "subcategory": self.sub,
                "role": "parameter" if self.is_param else "component", "plugin": None, "guid": self.guid,
                "deprecated": self.deprecated, "description": self.name, "upgradeTo": None, "upgradeToGuid": None}


KINDS = [Kind(row) for row in CATALOGUE]


class Refusal(Exception):
    def __init__(self, error, **extra):
        super().__init__(error)
        self.reply = {"success": False, "error": error, **extra}


def new_port(name, nick=None):
    return {"name": name, "nick": nick or name, "sources": [], "mapping": "none", "simplify": False, "reverse": False,
            "type": "object"}


class Obj:
    def __init__(self, kind, x, y):
        self.id, self.kind, self.x, self.y = str(uuid.uuid4()), kind, x, y
        self.nick, self.enabled, self.hidden = kind.nick, True, False
        self.inputs = [new_port(*p) for p in kind.inputs] or ([new_port(kind.name)] if kind.is_param else [])
        self.outputs = [new_port(*p) for p in kind.outputs]
        self.value = {"Number Slider": 0.5, "Boolean Toggle": False, "Panel": ""}.get(kind.name)
        self.low, self.high, self.decimals = 0.0, 1.0, 1  # a new slider on the live host has one decimal
        self.items, self.selected = [{"name": n, "value": v} for n, v in (("One", "1"), ("Two", "2"), ("Three", "3"))], 0
        self.source = ""
        self.level, self.message, self.trees = "Blank", None, []

    @property
    def is_script(self):
        return self.kind.name in SCRIPTS


def branches(sources):
    out = {}
    for tree in sources:
        for path, items in tree.items():
            out.setdefault(path, []).extend(items)
    return out


def expressed(tree, port):
    """A port's expression, which calls each item x (VRF-037 saw x*2 double a radius)."""
    text = port.get("expression")
    if not text:
        return tree
    return {path: [float(eval(text, {"__builtins__": {}}, {"x": number(i) or 0.0})) for i in items]  # noqa: S307 - the checks' own text
            for path, items in tree.items()}


# What the live host refused an expression on, by the port's Grasshopper class (VRF-037 step 9). Every
# other port of these kinds holds numbers and takes one.
NO_EXPRESSION = {("Circle", "output", "C"): "Param_Circle", ("Expression", "input", "x"): "VariantParameter",
                 ("Expression", "input", "y"): "VariantParameter", ("Division", "output", "R"): "Param_GenericObject",
                 ("Addition", "output", "R"): "Param_GenericObject", ("Expression", "output", "R"): "Param_GenericObject"}
EXPRESSION_PARAMS = ("Number Slider", "Number", "Integer", "Point")
EXPRESSION_KINDS = ("Circle", "Series", "Division", "Expression", "Addition")


def modified(tree, port):
    tree = expressed(tree, port)
    if port["mapping"] == "graft":
        return {path + (i,): [item] for path, items in tree.items() for i, item in enumerate(items)}
    if port["mapping"] == "flatten":
        return {(0,): [item for items in tree.values() for item in items]} if tree else {}
    return tree


def matched(a, b, combine):
    out = {}
    pa, pb = list(a.items()), list(b.items())
    if not pa or not pb:
        return {}
    longer = pa if len(pa) >= len(pb) else pb
    for i in range(len(longer)):
        left, right = pa[min(i, len(pa) - 1)][1], pb[min(i, len(pb) - 1)][1]
        out[longer[i][0]] = [combine(left[min(k, len(left) - 1)], right[min(k, len(right) - 1)])
                             for k in range(max(len(left), len(right)))]
    return out


def show(item):
    return f"{item:g}" if isinstance(item, float) else str(item)


def digits(number_):
    """A number as the product prints it: invariant, no exponent, no trailing zeros."""
    return format(decimal.Decimal(repr(float(number_))).normalize(), "f")


def held(number_, decimals):
    """What a Grasshopper slider keeps of a number: its decimals, at most about 15 digits in all, and
    a half rounded away from zero (the live host held 2.5 as 3)."""
    whole = len(str(int(abs(number_)))) if abs(number_) >= 1 else 0
    places = max(0, min(decimals, 15 - whole))
    return float(decimal.Decimal(repr(number_)).quantize(decimal.Decimal(1).scaleb(-places), decimal.ROUND_HALF_UP))


def flag(a, *keys):
    """BoolArguments: a flag that is not true/false, 1/0 or yes/no is refused, naming it, before anything runs."""
    for key in keys:
        if a.get(key) is not None and str(a[key]).lower() not in ("true", "false", "1", "0", "yes", "no"):
            raise Refusal(f"Invalid '{key}' value: '{a[key]}'. Use true/false, 1/0, or yes/no.")
    return {k: str(a[k]).lower() in ("true", "1", "yes") for k in keys if a.get(k) is not None}


def number(item):
    try:
        return float(item)
    except (TypeError, ValueError):
        return None


def distance(a, b):
    """Edits between two names, as NameSuggestions counts them."""
    row = list(range(len(b) + 1))
    for i, x in enumerate(a, 1):
        last, row[0] = row[0], i
        for j, y in enumerate(b, 1):
            last, row[j] = row[j], min(row[j] + 1, row[j - 1] + 1, last + (x != y))
    return row[-1]


def path_text(path):
    return "{" + ";".join(map(str, path)) + "}"


def reads(function):
    """Runs on the fake's UI thread, so it waits out a solve."""
    @functools.wraps(function)
    def inner(self, a):
        with self.ui:
            return function(self, a)
    return inner


def edits(function):
    """An edit: one undo step, rolled back on a refusal, then a solve."""
    @functools.wraps(function)
    def inner(self, a):
        with self.ui:
            before = copy.deepcopy((self.objects, self.groups))
            try:
                reply = function(self, a)
            except Refusal:
                self.objects, self.groups = before
                raise
            if self.state((self.objects, self.groups)) != self.state(before):
                self.undo_stack.append(before)
                self.redo_stack.clear()
                self.modified = True
                reply["undo"] = f"Cordyceps: {self.tool} {self.action}"
                if self.solver_on and not self.locked:
                    self.solve_now()
                else:
                    reply["solve"] = {"state": self.refusal_state(), "remedy": "gh_document(action='solver', enabled=true)"}
            return reply
    return inner


class Fake:
    """The simulated host. `faults` plants a defect by name, to prove a check would catch it."""

    def __init__(self, faults=(), pace=0.05):
        self.faults, self.pace = set(faults), pace
        self.contract, self.takes, self.given_rules = read_contract(), read_takes(), read_given_rules()
        self.bridge = str(uuid.uuid4())  # the Cordyceps component's own id: no tool lists it or acts on it
        self.ui = threading.RLock()
        self.document = {"id": str(uuid.uuid4()), "name": "Untitled"}
        self.path, self.modified = None, False
        self.objects, self.groups = {}, {}
        self.undo_stack, self.redo_stack, self.snapshots = [], [], {}
        self.solver_on, self.locked, self.aborted = True, False, False
        self.solving_since, self.escape = None, threading.Event()
        self.commands, self.log, self.calls = 0, [], []
        self.rhino, self.rhino_undo = {"objects": {}, "layers": ["Default"], "current": "Default"}, []
        self.hidden_layers, self.modal, self.keep_locked = set(), False, False
        self.locked_layers, self.lights, self.materials = set(), {}, {}
        self.layer_colors = {}
        self.drop_next_reply = False

    def shown(self):
        """The document's display name, which Grasshopper marks once it is modified."""
        return self.document["name"] + ("*" if self.modified else "")

    # ---- plumbing ----

    @staticmethod
    def state(pair):
        objects, groups = pair
        keep = ("nick", "x", "y", "enabled", "hidden", "inputs", "outputs", "value", "low", "high", "decimals", "items", "selected", "source")
        return {i: {k: getattr(o, k) for k in keep} for i, o in objects.items()}, groups

    def refusal_state(self):
        return "solutions_locked" if self.locked else "solver_disabled"

    def handle(self, tool, a):
        self.commands += "lost-count" not in self.faults or self.commands % 5 != 0
        self.calls.append((tool, dict(a)))
        if tool not in self.contract:
            raise LookupError(f"Tool not found: {tool}")
        names, actions = self.contract[tool]
        unknown = [k for k in a if k not in names]
        if unknown:
            told = ", ".join(f"'{k}'" + next((f" (did you mean '{n}'?)" for n in names if n.lower() == k.lower()), "") for k in unknown)
            return {"success": False, "error": f"Unknown argument{'s' if len(unknown) > 1 else ''}: {told}. Valid parameters: {', '.join(names)}"}
        action = a.get("action")
        if action not in actions:
            return {"success": False, "error": f"Unknown action: '{action}'"}
        if (tool, action) in self.takes:
            required, optional = self.takes[(tool, action)]
            extra = [k for k, v in a.items() if k != "action" and v not in (None, "") and k not in required + optional]
            if extra:
                return {**unused(extra, f"'{action}' has no argument{'s' if len(extra) > 1 else ''} {quoted(extra)}. "
                                        f"It takes {taken(required, optional)}. Nothing was run."), "required": required}
            for trigger, names in self.given_rules.get((tool, action), []):
                both = [n for n in names if a.get(trigger) not in (None, "") and a.get(n) not in (None, "")]
                if both:
                    return {**unused(both, f"{quoted(both)} {'is' if len(both) == 1 else 'are'} not used when '{trigger}' is given. "
                                           "Nothing was run."), "required": required, "optional": optional}
        method = getattr(self, f"{tool}__{action}", None)
        if method is None:
            raise LookupError(f"the fake does not implement {tool} {action}")
        self.tool, self.action = tool, action
        try:
            reply = method(a)
        except Refusal as ex:
            reply = ex.reply
        reply = json.loads(json.dumps(reply))
        if (tool, action) != ("gh_inspect", "connection"):
            block = {"document": self.shown(), "ui": "responsive", "solving": self.solving_since is not None}
            reply["host_status" if "status" in reply else "status"] = block
        return reply

    # ---- solving ----

    def evaluate(self, delay=0.0):
        done, visiting, cyclic = {}, set(), set()

        def output(obj, index):
            run(obj)
            return obj.trees[index] if index < len(obj.trees) else {}

        def gather(port):
            return modified(branches([output(self.objects[s], i) for s, i in port["sources"] if s in self.objects]), port)

        def run(obj):
            nonlocal delay
            if obj.id in visiting and obj.id not in done:
                # As the live host reported a loop: the object the solve reached first and met again.
                cyclic.add(obj.id)
            if obj.id in done or obj.id in visiting:
                return
            visiting.add(obj.id)
            obj.level, obj.message = "Blank", None
            inputs = [gather(p) for p in obj.inputs]
            if obj.enabled:
                obj.trees = self.compute(obj, inputs)
                if not obj.kind.is_param:
                    obj.trees = [modified(t, p) for t, p in zip(obj.trees, obj.outputs)]
                delay = max(delay, getattr(obj, "delay", 0) if obj.source.find("Sleep") >= 0 else 0)
            obj.input_trees = inputs
            if obj.id in cyclic and not obj.kind.is_param:
                obj.level, obj.message = "Error", "Recursive data stream found, this component depends on itself"
            done[obj.id] = True
        for obj in list(self.objects.values()):
            run(obj)
        return delay

    def compute(self, obj, trees):
        name = obj.kind.name
        one = lambda v: {(0,): [v]}
        if obj.kind.is_param:
            if obj.inputs[0]["sources"]:
                tree = trees[0]
                if name == "Number":
                    if any(number(i) is None for items in tree.values() for i in items):
                        obj.level, obj.message = "Error", "Data conversion failed from Text to Number"
                        return [{}]
                return [tree]
            if name == "Number Slider":
                return [one(self.slid(obj))]
            if name == "Boolean Toggle":
                return [one(obj.value)]
            if name == "Value List":
                return [one(obj.items[obj.selected]["value"])]
            if name == "Panel":
                # A panel with nothing wired gives its own text: Grasshopper's placeholder until one is set.
                return [one(obj.value if obj.value else "Double click to edit panel content…")]
            return [{}]
        if name == "Series":
            # Item access: the one list a solve makes sits one level below its inputs' {0}.
            got = [next(iter(t.values()))[0] if t else d for t, d in zip(trees, (0.0, 1.0, 10.0))]
            return [{(0, 0): [float(got[0]) + i * float(got[1]) for i in range(int(float(got[2])))]}]
        if name == "Partition List" and all(trees):
            items = [i for v in trees[0].values() for i in v]
            base = next(iter(trees[0]))
            sizes, out, at, k = [int(s) for v in trees[1].values() for s in v], {}, 0, 0
            while at < len(items):
                out[base + (k,)] = items[at:at + sizes[k % len(sizes)]]
                at += sizes[k % len(sizes)]
                k += 1
            return [out]
        if name == "Addition" and all(trees):
            return [matched(trees[0], trees[1], lambda p, q: (number(p) or 0) + (number(q) or 0))]
        if name == "Multiplication" and all(trees):
            return [matched(trees[0], trees[1], lambda p, q: (number(p) or 0) * (number(q) or 0))]
        if name in ("Addition", "Multiplication") and any(trees):
            # One operand alone passes through.
            return [{p: [number(i) for i in v] for p, v in next(t for t in trees if t).items()}]
        if name == "Construct Point":
            return [{p: [f"{{{show(i)}, 0, 0}}" for i in v] for p, v in (trees[0] or {(0,): [0.0]}).items()}]
        if name == "Unit X":
            return [{p: [f"{{{show(i)}, 0, 0}}" for i in v] for p, v in (trees[0] or {(0,): [1.0]}).items()}]
        missing = [p["nick"] for p, t in zip(obj.inputs, trees) if p["nick"] in REQUIRED.get(name, ()) and not t]
        if missing:
            obj.level, obj.message = "Warning", f"Input parameter {missing[0]} failed to collect data"
            return [{} for _ in obj.outputs]
        if name == "Line":
            return [matched(trees[0], trees[1], lambda p, q: f"Line({p}, {q})")]
        if name == "Move":
            if not trees[0]:
                return [{}, {}]
            return [matched(trees[0], trees[1] or {(0,): ["z"]}, lambda p, q: f"{p}+{q}"), {}]
        if name == "Expression":
            return [self.formula(obj, trees)]
        if name == "Evaluate Curve":
            return [{(0,): ["{1, 0, 0}"]}, {(0,): ["{0, 1, 0}"]}, {(0,): [1.570796]}]
        if name == "Circle":
            # As the live host previewed one, in a model whose units are millimetres.
            return [{p: [f"Circle(R:{float(i):.2f} mm)" for i in v] for p, v in (trees[1] or {(0,): [1.0]}).items()}]
        if name == "Merge":
            return [branches(trees)]
        if obj.is_script:
            return self.run_script(obj, trees)
        return [{} for _ in obj.outputs]

    @staticmethod
    def formula(obj, trees):
        """The Expression component as the live host ran it: x and y are its inputs' first items."""
        first = [number(next(iter(t.values()))[0]) if t else None for t in trees]
        try:
            return {(0,): [float(eval(obj.value or "0", {"__builtins__": {}}, {"x": first[0], "y": first[1]}))]}  # noqa: S307
        except SyntaxError:
            obj.level, obj.message = "Error", "Expression generated an error for (x, y): Invalid expression: Premature end of expression"
            return {}
        except TypeError:
            return {}  # an unwired variable: nothing to compute

    def run_script(self, obj, trees):
        first = {p["nick"]: (next(iter(t.values()))[0] if t else None) for p, t in zip(obj.inputs, trees)}
        if obj.kind.name == "C# Script" and RUN_SCRIPT_ONLY.fullmatch(obj.source):
            # As the live host ran it: a top-level local function cannot be private, so that shape does
            # not compile; without a modifier it compiles and runs nothing. Either way a holds one null.
            if re.match(r"\s*(using [^;]+;\s*)*(public|private|protected|internal)\b", obj.source):
                obj.level, obj.message = "Error", "The modifier 'private' is not valid for this item [1:1]"
                return [{(0,): [obj.message]}, {(0,): [None]}]
            return [{(0,): []}, {(0,): [None]}]
        attributes = re.search(r'Objects\.FindId\(new System\.Guid\("([0-9a-f-]+)"\)\)', obj.source)
        if attributes:
            # As RhinoCommon read an object live: its render material, its own colour and whether it is locked.
            o = self.rhino["objects"].get(attributes.group(1), {})
            return [{(0,): []}, {(0,): [f"{o.get('material') or 'none'}|{o.get('color') or '#000000'}|{bool(o.get('locked'))}"]}]
        deleting = re.search(r'rs\.DeleteLayer\("([^"]+)"\)', obj.source)
        if deleting:
            # rhinoscriptsyntax, live: Rhino refuses to delete a layer with objects on a layer below it.
            path = deleting.group(1)
            held = any(o["layer"] == path or o["layer"].startswith(path + "::") for o in self.rhino["objects"].values())
            if not held and path in self.rhino["layers"]:
                self.rhino["layers"] = [p for p in self.rhino["layers"] if p != path and not p.startswith(path + "::")]
            return [{(0,): []}, {(0,): [str(not held)]}]
        if "ComponentGuid" in obj.source:
            # A script that lists each object's instance and type GUIDs, as a test reads them.
            return [{(0,): []}, {(0,): [f"{o.id} {o.kind.guid}" for o in self.objects.values()]}]
        match = re.search(r"\ba = (.*?);?\s*$", obj.source, re.M)
        value = None
        if match:
            text = match.group(1)
            literal = re.fullmatch(r'"(.*)"', text)
            told = re.fullmatch(r'str\((\w+)\) \+ "(.*)"', text)
            if text in ("null", "None"):
                value = NULL
            elif re.fullmatch(r"-?\d+(\.\d+)?", text):
                value = float(text)
            elif re.fullmatch(r"\d+( \+ \d+)+", text):
                value = float(sum(int(n) for n in text.split(" + ")))
            elif literal:
                value = literal.group(1)
            elif told:
                value = str(first.get(told.group(1))) + told.group(2)
            elif re.fullmatch(r"\w+", text):
                value = first.get(text)
            elif re.fullmatch(r"\w+( \+ \w+)+", text):
                value = sum(float(first.get(n) or 0) for n in text.split(" + "))
        typed = re.search(r'Guid\("([0-9a-f-]+)"\).*GH_SliderAccuracy\.(\w+); s\.Slider\.Minimum = ([\d.]+); '
                          r's\.Slider\.Maximum = ([\d.]+);', obj.source, re.S)
        if typed and typed.group(1) in self.objects:
            target = self.objects[typed.group(1)]
            target.numbers = typed.group(2)
            target.low, target.high = float(typed.group(3)), float(typed.group(4))
            target.value = target.low
        inverted = re.search(r'Guid\("([0-9a-f-]+)"\).*Slider\.Minimum = 10; s\.Slider\.Maximum = 1', obj.source, re.S)
        if inverted and inverted.group(1) in self.objects:
            # As the live host did: Grasshopper raises the maximum to the minimum as it is set.
            target = self.objects[inverted.group(1)]
            target.low = target.high = target.value = 10.0
        fed = re.search(r'Guid\("([0-9a-f-]+)"\).*Guid\("([0-9a-f-]+)"\).*t\.AddSource\(f\)', obj.source, re.S)
        if fed and fed.group(1) in self.objects and fed.group(2) in self.objects:
            sources = self.objects[fed.group(1)].inputs[0]["sources"]
            sources.append((fed.group(2), 0)) if (fed.group(2), 0) not in sources else None
        if "CordycepsComponent" in obj.source:
            return [{(0,): [self.bridge]} if p["name"] == "a" else {} for p in obj.outputs]
        alone = re.fullmatch(r"a = (\w+);", obj.source.strip())
        if obj.kind.name == "C# Script" and alone and not re.fullmatch(r"\d+|null", alone.group(1)) and alone.group(1) not in first:
            # Body-only C# runs with the component's ports as its variables, so a name that is not a
            # port does not compile.
            obj.level, obj.message = "Error", f"The name '{alone.group(1)}' does not exist in the current context [1:5]"
            return [{} for _ in obj.outputs]
        if "TryGetCode" in obj.source:
            return [{(0,): self.probe_lines()} if p["name"] == "a" else {} for p in obj.outputs]
        if "DOES_NOT_COMPILE" in obj.source:
            obj.level, obj.message = "Error", "CS0103 The name 'DOES_NOT_COMPILE' does not exist in the current context"
            value = None
        if obj.kind.name == "Script" and obj.source and not obj.source.startswith("#!"):
            obj.level, obj.message = "Error", "Can not determine input code language"
            value = None
        # A script sleeps for the literal it passes Thread.Sleep (in ms) or, without one, for its x in seconds.
        literal = re.search(r"Sleep\((\d+)\)", obj.source)
        obj.delay = (int(literal.group(1)) / 1000 if literal else float(first.get("x") or 0)) if "Sleep" in obj.source else 0
        said = re.findall(r'^print\("(.*)"\)$', obj.source, re.M) if obj.kind.name == "Python 3 Script" else []
        obj.printed = "\n".join(said) or None
        out = [{(0,): [None if value is NULL else value]} if p["name"] == "a" and value is not None else {} for p in obj.outputs]
        if said and obj.outputs and obj.outputs[0]["name"] == "out":
            out[0] = {(0,): [obj.printed]}
        return out

    def probe_lines(self):
        """What the #52 probe script would print if diagnostics are filled in by the rebuild."""
        for obj in self.objects.values():
            if "DOES_NOT_COMPILE" in obj.source:
                return ["TryGetCode: True", "diagnostics: 1", "Error CS0103 the name does not exist"]
        return ["TryGetCode: True", "diagnostics: 0"]

    def solve_now(self):
        self.evaluate()
        self.aborted = False

    def start_solve(self):
        """Begin a solve on its own thread, holding the UI for as long as its scripts sleep."""
        started, finished = threading.Event(), threading.Event()
        result = {}

        def body():
            with self.ui:
                self.solving_since = time.time()
                self.escape.clear()
                started.set()
                delay = self.evaluate()
                result["aborted"] = self.escape.wait(delay * self.pace) if delay else False
                self.aborted = result["aborted"]
                if self.aborted:
                    for obj in self.objects.values():
                        obj.trees = [] if "Sleep" in obj.source else obj.trees
                result["ms"] = int(delay * 1000) + 5
                self.solving_since = None
                finished.set()
        threading.Thread(target=body, daemon=True).start()
        started.wait()
        return finished, result

    def waited(self, a):
        if self.locked or not self.solver_on:
            return {"state": self.refusal_state(), "remedy": "a human must unlock it" if self.locked else "solver enabled=true"}
        finished, result = self.start_solve()
        if not finished.wait(float(a.get("timeout") or 30) * self.pace):
            return {"state": "over_budget", "remedy": "Cordyceps cannot cancel a solve"}
        if result["aborted"]:
            return {"state": "aborted", "remedy": "a human stopped it with Escape", "elapsedMs": result["ms"]}
        counts = self.counts()
        return {"state": "completed", "elapsedMs": result["ms"], "solveMs": result["ms"] - 1,
                "errors": counts["error"], "warnings": counts["warning"]}

    # ---- resolving ----

    def is_default(self, thing):
        return thing.nick == thing.kind.nick

    @staticmethod
    def candidate(o):
        if isinstance(o, dict):
            return {"id": o["id"], "nickname": o["name"], "type": "Group"}
        return {"id": o.id, "nickname": o.nick, "type": o.kind.name}

    def find(self, spec, removing=False, groups=False):
        """ObjectResolver, with the codes and candidates the live host attached to each refusal."""
        spec = "" if spec is None else str(spec)
        if spec in self.objects:
            return self.objects[spec]
        if spec in self.groups:
            if groups:
                return self.groups[spec]
            g = self.groups[spec]
            raise Refusal(f"'{g['name']}' ({spec}) is a group; this action works on components and parameters, not groups",
                          code="wrong_kind", candidates=[])
        if re.fullmatch(r"[0-9a-f]{8}-[0-9a-f-]{27}", spec):
            raise Refusal(f"Component not found: {spec}", code="unknown_object", candidates=[])
        if re.fullmatch(r"[0-9a-f]{8,}", spec):
            hits = [o for o in list(self.objects.values()) + list(self.groups.values())
                    if (o["id"] if isinstance(o, dict) else o.id).startswith(spec)]
            if len(hits) == 1:
                return self.find(hits[0]["id"] if isinstance(hits[0], dict) else hits[0].id, removing, groups)
        hits = [o for o in self.objects.values() if o.nick == spec]
        defaults = [o for o in hits if self.is_default(o)]
        named = [self.candidate(o) for o in hits]
        if len(hits) > 1 and removing and len(defaults) == len(hits):
            raise Refusal(f"'{spec}' is the default nickname of {len(hits)} objects: "
                          + ", ".join(f"{o.id[:8]} {o.kind.name}" for o in hits)
                          + ". A default nickname never selects what this action removes; pass one of these ids",
                          code="default_nickname", candidates=named)
        if len(hits) > 1:
            raise Refusal(f"'{spec}' is the nickname of {len(hits)} objects: "
                          + ", ".join(f"{o.id[:8]} {o.kind.name}" for o in hits) + "; name one by its id",
                          code="ambiguous_name", candidates=named)
        if hits and removing and defaults and "default-removes" not in self.faults:
            short = hits[0].id[:8]
            raise Refusal(f"'{spec}' is the default nickname of {short} {hits[0].kind.name}, which every new {hits[0].kind.name} "
                          f"gets, so it never selects what this action removes. Pass id '{short}', or name it first with "
                          f"gh_canvas(action='rename', id='{short}', nickname='NEW') and pass that name",
                          code="default_nickname", candidates=named)
        if hits:
            return hits[0]
        near = sorted((o.nick for o in self.objects.values() if o.nick and distance(spec, o.nick) <= 2
                       and not (removing and self.is_default(o))), key=lambda nick: distance(spec, nick))
        text = f"No object named '{spec}'." + (f" Did you mean '{near[0]}'?" if near else "")
        for g in self.groups.values():
            if g["name"] == spec:
                # As the live host answered: an action that takes a group's id offers it; one that does not says wrong_kind.
                raise Refusal(f"{text} '{spec}' is a group; group actions take its name, and delete, rename, info, bounds and zoom "
                              f"take its id ({g['id'][:8]}).", code="unknown_object" if groups else "wrong_kind",
                              candidates=[self.candidate(g)] if groups else [])
        raise Refusal(text, code="unknown_object", candidates=[self.candidate(self.objects_by_nick(near[0]))] if near else [])

    def objects_by_nick(self, nick):
        return next(o for o in self.objects.values() if o.nick == nick)

    def group(self, spec):
        spec = str(spec)
        hits = [g for g in self.groups.values() if g["name"] == spec or g["id"].startswith(spec)]
        if len(hits) == 1:
            return hits[0]
        if spec in self.objects:
            raise Refusal(f"Object is not a group: {spec}")
        near = [g["name"] for g in self.groups.values() if g["name"].lower() == spec.lower()]
        raise Refusal(f"No group named '{spec}'." + (f" Did you mean '{near[0]}'?" if near else ""))

    def port(self, obj, spec, inputs=True, prefix=""):
        side = obj.inputs if inputs else (obj.outputs or obj.inputs)
        word = "input" if inputs else "output"
        spec = "" if spec is None else str(spec)
        if obj.kind.is_param:
            # ParamSpecLookup on a free-floating parameter, as the live host answered.
            if spec in ("", "0") or spec.lower() in (obj.kind.name.lower(), obj.nick.lower()):
                return 0
            own = f"'{obj.nick}', a free-floating parameter that is its own single port. Available: 0, '{obj.kind.name}', '{obj.nick}'"
            if re.fullmatch(r"-?\d+", spec):
                raise Refusal(f"{prefix}Parameter index {spec} is out of range for {own}")
            raise Refusal(f"{prefix}Parameter '{spec}' not found on {own}")
        if not spec:
            raise Refusal(f"{prefix}'{'targetParam' if inputs else 'sourceParam'}' is required for a component — name a port")
        listing = ", ".join(p["nick"] for p in side)  # as the live host listed them: "Available: A, B"
        if re.fullmatch(r"-?\d+", spec):
            if 0 <= int(spec) < len(side):
                return int(spec)
            raise Refusal(f"{prefix}Parameter index {spec} is out of range for the {word} side (0-{len(side) - 1}). Available: {listing}")
        for i, p in enumerate(side):
            if spec.lower() in (p["nick"].lower(), p["name"].lower()):
                return i
        for i, p in enumerate(side):
            if spec.lower() in p["name"].lower():
                if "partial-ports" in self.faults:
                    return i
                raise Refusal(f"{prefix}Parameter '{spec}' not found on the {word} side of '{obj.nick}'. … partial names are not "
                              f"matched. Did you mean '{p['nick']}' ({i} {p['nick']} ({p['name']}))? Available: {listing}")
        raise Refusal(f"{prefix}Parameter '{spec}' not found on the {word} side of '{obj.nick}'. A name must equal a parameter's "
                      "name or nickname (case is ignored only when that leaves one match); partial names are not matched. "
                      f"Available: {listing}", **{f"available{'Inputs' if inputs else 'Outputs'}": [p["nick"] for p in side]})

    def kind(self, spec):
        spec = str(spec)
        if re.fullmatch(r"[0-9a-f]{8}-[0-9a-f-]{27}", spec):
            hit = [k for k in KINDS if k.guid == spec]
            if hit:
                return hit[0]
            raise Refusal("not installed", code="guid_not_installed", matchCount=0, matches=[], suggestions=[])
        spec = ALIAS.get(spec.lower(), spec)
        qualified = re.fullmatch(r"(.+) \((\w+)\)", spec)
        parts = [qualified.group(2), qualified.group(1)] if qualified else spec.split("/")
        if len(parts) > 1 and parts[0].lower() not in {k.category.lower() for k in KINDS}:
            raise Refusal(f"No category {parts[0]}", code="unknown_category", matchCount=0, matches=[], suggestions=[])
        hits = [k for k in KINDS if k.name.lower() == parts[-1].lower()
                and (len(parts) < 2 or k.category.lower() == parts[0].lower()) and (len(parts) < 3 or k.sub.lower() == parts[1].lower())]
        hits = [k for k in hits if not k.deprecated] or hits
        if len(hits) == 1:
            return hits[0]
        if hits:
            hits.sort(key=lambda k: k.is_param)  # the live host listed Curve/Circle before Params/Circle
            raise Refusal(f"'{spec}' is ambiguous", code="ambiguous_name", matchCount=len(hits),
                          matches=[k.card() for k in hits], suggestions=[k.card() for k in hits])
        near = [k.card() for k in KINDS if parts[-1].lower() in k.name.lower()]
        raise Refusal(f"No type named '{spec}'", code="unknown_type", matchCount=0, matches=[], suggestions=near)

    # ---- gh_canvas ----

    def card(self, o):
        card = {"id": o.id, "name": o.kind.name, "nickname": o.nick, "type": o.kind.name.replace(" ", ""), "x": o.x, "y": o.y,
                "category": o.kind.category, "subcategory": o.kind.sub, "role": "parameter" if o.kind.is_param else "component"}
        if o.kind.is_param:
            card.update(sourceCount=len(o.inputs[0]["sources"]), recipientCount=self.recipients(o.id))
        else:
            card.update(inputCount=len(o.inputs), outputCount=len(o.outputs), runtimeMessageLevel=o.level)
        return card

    def recipients(self, id_, index=0):
        return sum((id_, index) in map(tuple, p["sources"]) for o in self.objects.values() for p in o.inputs)

    @staticmethod
    def mods(p):
        return {**{k: p[k] for k in ("mapping", "simplify", "reverse")}, **({"expression": p["expression"]} if "expression" in p else {})}

    @staticmethod
    def slid(o):
        """A slider's number after its own expression, which calls the slider's number x."""
        expression = o.inputs[0].get("expression") if o.inputs else ""
        return float(eval(expression, {"__builtins__": {}}, {"x": o.value})) if expression else o.value  # noqa: S307 - the checks' own text

    def with_expression(self, o, reply):
        """SliderConfig.AddExpression: value is the expression's result, and the reply says so."""
        expression = o.inputs[0].get("expression") if o.inputs else ""
        if expression:
            reply.update(value=self.slid(o), expression=expression, sliderValue=o.value)
        return reply

    @edits
    def gh_canvas__add(self, a):
        kind = self.kind(a["type"])
        settings = [k for k in ("min", "max", "value", "decimals") if k in a]
        if settings and kind.name != "Number Slider":
            # ControlArguments.RefuseOnAdd: refused before anything is added.
            return unused(settings, f"{quoted(settings)} {'is' if len(settings) == 1 else 'are'} not used when adding "
                                    f"'{kind.name}'; add takes min, max, value, decimals for a Number Slider only. Add it without them."
                          + (" To give a panel, toggle or value list its value, use action='set' on it afterwards."
                             if "value" in settings else ""))
        o = Obj(kind, a["x"], a["y"])
        o.nick = a.get("nickname") or o.nick
        self.objects[o.id] = o
        held_ = self.configure_slider(o, a) if kind.name == "Number Slider" else {}
        return {"success": True, "id": o.id, "type": kind.name, "nickname": o.nick, "category": kind.category,
                "subcategory": kind.sub, "role": "parameter" if kind.is_param else "component", "x": o.x, "y": o.y,
                **({k: held_[k] for k in ("value", "requested", "note") if k in held_} if "value" in a else {}),
                **({"deprecated": True, "warning": "deprecated"} if kind.deprecated else {})}

    def configure_slider(self, o, a):
        """SliderConfig.Plan as the live host applied it: a value outside the range it would have is
        refused, and one it cannot hold is rounded and reported with requested and note."""
        low, high = float(a.get("min", o.low)), float(a.get("max", o.high))
        decimals = int(a.get("decimals", o.decimals))
        given = a.get("value") not in (None, "")
        value = float(a["value"]) if given else o.value
        if given and low <= high and not low <= value <= high:
            raise Refusal(f"Value {digits(value)} out of range [{digits(held(low, decimals))}, {digits(held(high, decimals))}]")
        kind = getattr(o, "numbers", "Float")
        places = 0 if kind != "Float" else decimals
        o.low, o.high, o.decimals = held(low, places), held(high, places), decimals
        if kind != "Float":
            # GH_SliderBase.FixDomain, as the live host held it: a whole-number slider keeps its maximum
            # one above its minimum, an even one two.
            o.high = max(o.high, o.low + (1 if kind == "Integer" else 2))
        kept = held(value, places) if kind != "Even" else 2 * (value // 2)
        o.value = 0.5 if "slider-value" in self.faults and "min" in a else min(max(kept, o.low), o.high)
        reply = {"success": True, "id": o.id, "type": "slider", "min": o.low, "max": o.high, "value": o.value, "decimals": o.decimals}
        if given and o.value != value:
            why = (SLIDER_KEEPS if kind == "Float" else
                   f"its slider type in Grasshopper holds only {'even' if kind == 'Even' else 'whole'} numbers, whatever its "
                   "decimals. action='config' cannot change the type; use the number it holds, or add a new slider, which holds decimals.")
            reply.update(requested=str(a["value"]), note=f"Requested {a['value']}, but the slider holds {digits(o.value)}: {why}")
        return self.with_expression(o, reply)

    @edits
    def gh_canvas__constant(self, a):
        o = Obj(self.kind("Panel"), a["x"], a["y"])
        o.value, o.nick = str(a["value"]), a.get("nickname") or o.nick
        self.objects[o.id] = o
        return {"success": True, "id": o.id, "type": "Panel", "value": o.value, "nickname": o.nick, "x": o.x, "y": o.y}

    def many(self, specs, act, removing=False, groups=True, refuse=None):
        """IdBatch: one result per entry; a repeat carries a note, and fails with its first entry.
        `refuse` gives an object's own reason it cannot take the change, or None."""
        results, seen = [], {}
        for i, spec in enumerate(specs):
            try:
                thing = self.find(spec, removing, groups)
                id_ = thing["id"] if isinstance(thing, dict) else thing.id
                entry = {"id": id_, "success": True}
                if id_ in seen:
                    entry["note"] = f"same object as entry {seen[id_]}"
                    if not results[seen[id_]][0]["success"]:
                        entry.update(success=False, error=f"same object as entry {seen[id_]}, which failed")
                else:
                    why = refuse(thing) if refuse else None
                    if why:
                        entry.update(success=False, error=why)
                seen.setdefault(id_, i)
                results.append((entry, thing if "note" not in entry and entry["success"] else None))
            except Refusal as ex:
                results.append(({"id": spec, **ex.reply}, None))
        for _, thing in results:
            if thing is not None:
                act(thing)
        entries = [e for e, _ in results]
        good = sum(e["success"] for e in entries)
        ok = good == len(entries) or "silent-ids" in self.faults
        return {"success": ok, "total": len(entries), "succeeded": good, "failed": len(entries) - good, "results": entries,
                "changedCount": sum(thing is not None for _, thing in results), "failedCount": len(entries) - good,
                **({} if ok else self.failure_summary(entries))}

    @staticmethod
    def failure_summary(entries):
        """As the merged build replies: one id that failed puts its error, code and candidates at the
        top; several say how many failed."""
        failed = [e for e in entries if not e["success"]]
        if len(entries) == 1:
            return {k: failed[0][k] for k in ("error", "code", "candidates") if k in failed[0]}
        return {"error": f"{len(failed)} of {len(entries)} id(s) failed \u2014 see results"}

    def specs(self, a):
        return json.loads(a["ids"]) if a.get("ids") else [a["id"]]

    @edits
    def gh_canvas__delete(self, a):
        gone = []

        def drop(thing):
            id_ = thing["id"] if isinstance(thing, dict) else thing.id
            gone.append(id_)
            self.objects.pop(id_, None)
            self.groups.pop(id_, None)
        if not a.get("ids"):
            # As the live host replied to one id: flat, with no results.
            drop(self.find(a["id"], removing=True, groups=True))
            for o in self.objects.values():
                for p in o.inputs:
                    p["sources"] = [s for s in p["sources"] if s[0] not in gone]
            return {"success": True, "deleted": gone[0], "error": None}
        reply = self.many(self.specs(a), drop, removing=True)
        for o in self.objects.values():
            for p in o.inputs:
                p["sources"] = [s for s in p["sources"] if s[0] not in gone]
        # A group keeps listing a member that was deleted, as Grasshopper's does.
        return {**reply, "deletedIds": gone, "deleted": gone[0] if gone else None}

    def gh_canvas__help(self, a):
        """UnifiedToolHelpers' help, from the same ActionInfo tables; it has no success field."""
        actions = {}
        for (tool, action), (required, optional) in self.takes.items():
            if tool != "gh_canvas":
                continue
            rules = [f"{', '.join(names)}: not used when '{trigger}' is given" for trigger, names in self.given_rules.get((tool, action), [])]
            actions[action] = {"description": action, **({"required": required} if required else {}),
                               **({"optional": optional} if optional else {}), **({"conditions": rules} if rules else {})}
        return {"tool": "gh_canvas", "description": "Component operations on the Grasshopper canvas", "actions": actions,
                "notes": HELP_NOTES["gh_canvas"]}

    def gh_document__help(self, a):
        actions = {action: {"description": action, **({"tips": HELP_NOTES["gh_document"]} if action == "sweep" else {})}
                   for (tool, action) in self.takes if tool == "gh_document"}
        return {"tool": "gh_document", "description": "Document operations", "actions": actions}

    @reads
    def gh_canvas__view(self, a):
        """The canvas view; centerX, centerY and zoom move it, and a coordinate beyond a float is refused."""
        for name in ("centerX", "centerY"):
            if a.get(name) is not None and beyond(name, a[name]):
                raise Refusal(beyond(name, a[name]))
        view = self.view = getattr(self, "view", {"centerX": 745.0, "centerY": 311.5, "zoom": 1.0})
        view.update({k: float(a[k]) for k in ("centerX", "centerY", "zoom") if a.get(k) is not None})
        return {"success": True, **view}

    BATCH_STEPS = ("add", "set", "connect", "move", "group_create")

    def gh_canvas__batch(self, a):
        """BatchPlan and its run, as the live host answered: every step is tried in order against the
        state the earlier ones leave; one failure anywhere and nothing is kept. A step that uses an
        object a failed step would have made is notChecked."""
        with self.ui:
            steps = json.loads(a["steps"])
            before = copy.deepcopy((self.objects, self.groups))
            refs, labels, broken, made_wires = {}, {}, {}, []
            results, failed, unchecked = [], [], []

            def named(spec):
                return refs.get(spec, spec)

            def fail(i, step, error, argument=None, **extra):
                failed.append({"step": i, "action": step.get("action"), **({"ref": step["ref"]} if "ref" in step else {}),
                               **({"argument": argument} if argument else {}), "error": error, **extra})

            def end(spec):
                """'OBJECT.PORT' split at its last dot, the object by ref, id or nickname."""
                spec = str(spec)
                thing, _, port = spec.rpartition(".") if "." in spec else (spec, "", None)
                return named(thing), port

            for i, step in enumerate(steps):
                action = step.get("action")
                if action not in self.BATCH_STEPS:
                    fail(i, step, f"'{action}' is not a batch step. A batch takes add, set, connect, move, group_create; "
                                  "make any other change with its own call.", "action")
                    continue
                used = [str(step.get(k)).rpartition(".")[0] or str(step.get(k)) for k in ("id", "from", "to") if k in step]
                used += [str(x) for x in step.get("ids", [])]
                waits = sorted({broken[u] for u in used if u in broken})
                if waits:
                    unchecked.append({"step": i, "action": action, "dependsOn": waits})
                    if "ref" in step:
                        broken[step["ref"]] = i
                    continue
                try:
                    if action == "add":
                        args = {k: v for k, v in step.items() if k not in ("action", "ref")}
                        reply = Fake.gh_canvas__add.__wrapped__(self, args)
                        if reply.get("success") is False:
                            fail(i, step, reply["error"], reply["unused"][0], code=reply["code"], unused=reply["unused"])
                            continue
                    elif action == "set":
                        reply = Fake.gh_canvas__set.__wrapped__(self, {**step, "id": named(step["id"])})
                    elif action == "move":
                        target = named(step["id"])
                        if target in self.groups:
                            fail(i, step, f"'{self.groups[target]['name']}' ({step['id']}) is a group; Grasshopper draws it around "
                                          "its members, so it has no position to set. Move the members with "
                                          "gh_canvas(action='group_move', id='...', dx=..., dy=...)", "id", code="wrong_kind", candidates=[])
                            continue
                        reply = Fake.gh_canvas__move.__wrapped__(self, {**step, "id": target})
                    elif action == "group_create":
                        reply = Fake.gh_canvas__group_create.__wrapped__(self, {**step, "ids": json.dumps([named(x) for x in step["ids"]])})
                    else:
                        (source, sp), (target, tp) = end(step["from"]), end(step["to"])
                        wrong = False
                        for argument, word, spec, inputs, port_ in (("from", "Source: ", source, False, sp), ("to", "Target: ", target, True, tp)):
                            try:
                                o = self.find(spec)
                                if port_ is not None:
                                    self.port(o, port_, inputs, word)
                            except Refusal as ex:
                                wrong = True
                                extra = {k: v for k, v in ex.reply.items() if k not in ("success", "error")}
                                fail(i, step, word + str(ex) if not str(ex).startswith(word) else str(ex), argument, **extra)
                        if wrong:
                            continue
                        reply = self.join({"sourceId": source, "targetId": target, "sourceParam": sp or "0", "targetParam": tp or "0"},
                                          made_wires, labels=labels)
                        made_wires.append((reply["source"]["id"], reply["target"]["id"]))
                except Refusal as ex:
                    error = str(ex)
                    argument = ("value" if error.startswith("Value ") else "type" if action == "add"
                                else "id" if action in ("set", "move") else None)
                    fail(i, step, error, argument, **{k: v for k, v in ex.reply.items() if k not in ("success", "error")})
                    if "ref" in step:
                        broken[step["ref"]] = i
                    continue
                entry = {k: v for k, v in reply.items() if k not in ("success", "undo")}
                if "ref" in step and "id" in reply:
                    refs[step["ref"]] = reply["id"]
                    labels[reply["id"]] = step["ref"]
                results.append({"step": i, "action": action, **({"ref": step["ref"]} if "ref" in step else {}), **entry})
            if failed:
                self.objects, self.groups = before
                more = (f" {len(unchecked)} more step(s) were not checked, because they use an object that such a step would have "
                        "created (notChecked); each may have a fault of its own." if unchecked else "")
                return {"success": False, "error": f"Nothing was changed: {len(failed)} of {len(steps)} step(s) cannot be done (failed)."
                        f"{more} Correct them and send the whole batch again. There can be more faults than are listed, so a "
                        "corrected batch can show another.", "total": len(steps), "failed": failed,
                        **({"notChecked": unchecked} if unchecked else {})}
            self.undo_stack.append(before)
            self.redo_stack.clear()
            self.modified = True
        reply = {"success": True, "total": len(steps), "results": results, "undo": "Cordyceps: gh_canvas batch"}
        if not self.solver_on or self.locked:
            reply["solve"] = {"state": self.refusal_state(), "remedy": "This document's solver is off, so nothing was computed. Turn it on "
                              "with gh_document(action='solver', enabled=true), which solves the document and waits for it."}
        elif a.get("timeout"):
            reply["solve"] = self.waited(a)
        else:
            # As the live host replied: scheduled, and back before the solve has run.
            self.start_solve()
            reply["solve"] = {"state": "scheduled"}
        return reply

    @edits
    def gh_canvas__move(self, a):
        moves = json.loads(a["moves"]) if a.get("moves") else [a]
        results, seen = [], {}
        for i, m in enumerate(moves):
            try:
                if m["id"] == self.bridge and "bridge-moves" in self.faults:
                    results.append({"success": True, "id": m["id"], "x": m["x"], "y": m["y"]})
                    continue
                thing = self.find(m["id"], groups=True)
                if isinstance(thing, dict):
                    raise Refusal(f"'{thing['name']}' ({thing['id']}) is a group; Grasshopper draws it around its members, so it "
                                  "has no position to set. Move the members with gh_canvas(action='group_move', id='...', dx=..., "
                                  "dy=...)", code="wrong_kind")
                if thing.id in seen:
                    raise Refusal(f"same object as entry {seen[thing.id]}: give one position per object")
                seen[thing.id] = i
                far = beyond("x", m["x"]) or beyond("y", m["y"])
                if far and len(moves) == 1:
                    return {"success": False, "error": far}  # as the live host refused one move: flat, no results
                if far:
                    raise Refusal(far)
                thing.x, thing.y = m["x"], m["y"]
                results.append({"success": True, "id": thing.id, "x": m["x"], "y": m["y"]})
            except Refusal as ex:
                results.append({"success": False, "id": m["id"], **ex.reply})
        good = sum(r["success"] for r in results)
        # As the merged build replies: a single move that worked is its one result; otherwise every entry
        # is listed, and one id that failed also puts its error and code at the top.
        if len(results) == 1 and good == 1:
            return results[0]
        return {"success": good == len(results), "total": len(results), "succeeded": good, "failed": len(results) - good,
                **(self.failure_summary(results) if len(results) == 1 else {}), "results": results}

    @edits
    def gh_canvas__rename(self, a):
        o = self.find(a["id"])
        o.nick = a["nickname"]
        return {"success": True, "id": o.id, "nickname": o.nick}

    @reads
    def gh_canvas__search(self, a):
        hits = [k for k in KINDS if a["query"].lower() in k.name.lower()]
        return {"success": True, "count": len(hits), "totalMatches": len(hits), "components": [k.card() for k in hits]}

    @reads
    def gh_canvas__list(self, a):
        found = list(self.objects.values())
        if a.get("group"):
            found = [self.objects[m] for m in self.group(a["group"])["members"] if m in self.objects]
        return {"success": True, "count": len(found), "components": [self.card(o) for o in found]}

    @reads
    def gh_canvas__info(self, a):
        o = self.find(a["id"], groups=True)
        if isinstance(o, dict):
            return {"success": True, "id": o["id"], "name": "Group", "nickname": o["name"]}
        card = {"success": True, **self.card(o)}
        if o.kind.is_param:
            return {**card, "dataCount": 0, "modifiers": self.mods(o.inputs[0])}
        card["inputs"] = [{"name": p["name"], "nickname": p["nick"], "type": p["type"], "sourceCount": len(p["sources"]),
                           "optional": p["nick"] not in REQUIRED.get(o.kind.name, ()), "modifiers": self.mods(p)} for p in o.inputs]
        card["outputs"] = [{"name": p["name"], "nickname": p["nick"], "type": p["type"], "recipientCount": self.recipients(o.id, i),
                            "modifiers": self.mods(p)} for i, p in enumerate(o.outputs)]
        return card

    @reads
    def gh_canvas__get(self, a):
        o = self.find(a["id"])
        value = o.items[o.selected]["name"] if o.kind.name == "Value List" else o.value
        kind = {"Value List": "value_list", "Expression": "expression"}.get(o.kind.name, "slider")
        reply = {"success": True, "id": o.id, "name": o.kind.name, "nickname": o.nick, "valueType": kind, "value": value}
        return self.with_expression(o, reply) if o.kind.name == "Number Slider" else reply

    @edits
    def gh_canvas__set(self, a):
        o = self.find(a["id"])
        reply = {"success": True, "id": o.id, "type": o.kind.name, "value": str(a["value"])}
        if o.kind.name == "Number Slider":
            value = float(a["value"])
            if not o.low <= value <= o.high:
                raise Refusal(f"Value {value:g} out of range [{o.low:g}, {o.high:g}]")
            # As the live host replied: the number the slider holds, as text, and what was asked when it differs.
            o.value = held(value, o.decimals if getattr(o, "numbers", "Float") == "Float" else 0)
            reply["value"] = digits(o.value)
            if o.value != value:
                reply.update(requested=str(a["value"]), note=f"Requested {a['value']}, but the slider holds {digits(o.value)}: {SLIDER_KEEPS}")
        elif o.kind.name == "Value List":
            # An item's name in any case chooses it (VRF-037 step 3); the reply gives the text sent.
            o.selected = [i["name"].lower() for i in o.items].index(str(a["value"]).lower())
            o.picked = True
        else:
            o.value = a["value"] in ("true", "1", "yes") if o.kind.name == "Boolean Toggle" else a["value"]
        return reply

    @edits
    def gh_canvas__config(self, a):
        o = self.find(a["id"])
        if o.kind.name == "Number Slider" and a.get("items") not in (None, ""):
            return unused(["items"], "'items' is not used on a slider; it configures a value list. A slider takes min, max, value, "
                                     "decimals. Nothing was changed.")
        slider_only = [k for k in ("min", "max", "value", "decimals") if a.get(k) not in (None, "")]
        if o.kind.name == "Value List" and slider_only:
            return unused(slider_only, f"{quoted(slider_only)} {'is' if len(slider_only) == 1 else 'are'} not used on a value list; "
                                       "config takes them for a slider. A value list takes items, and action='set' chooses one of "
                                       "them. Nothing was changed.")
        if o.kind.name == "Number Slider":
            return self.configure_slider(o, a)
        items = json.loads(a["items"])
        if not items:
            raise Refusal("Invalid items JSON: expected an array")
        kept = o.items[o.selected]["name"]
        o.items = items
        o.selected = next((i for i, item in enumerate(items) if item["name"] == kept), 0)
        o.picked = True
        return {"success": True, "id": o.id, "type": "value_list", "itemCount": len(items), "items": items}

    @edits
    def gh_canvas__preview(self, a):
        # As the live host refused it: an input parameter (panel, slider, toggle, value list) draws nothing.
        return self.many(self.specs(a), lambda o: setattr(o, "hidden", a["enabled"] == "false"), groups=False,
                         refuse=lambda o: f"Component '{o.nick}' (GH_{o.kind.name.replace(' ', '')}) does not support preview"
                         if o.kind.sub == "Input" else None)

    @edits
    def gh_canvas__enable(self, a):
        return self.many(self.specs(a), lambda o: setattr(o, "enabled", a["enabled"] != "false"), groups=False)

    @reads
    def gh_canvas__zoom(self, a):
        return {"success": True}

    @edits
    def gh_canvas__modifier(self, a):
        o = self.find(a["id"])
        inputs = a.get("side") != "output"
        p = (o.inputs if inputs or o.kind.is_param else o.outputs)[self.port(o, a.get("param"), inputs)]
        write = {k: a[k] for k in ("mapping", "simplify", "reverse", "expression") if k in a}
        side = "output" if not inputs and not o.kind.is_param else "input"
        takes = o.kind.name in EXPRESSION_PARAMS if o.kind.is_param else \
            o.kind.name in EXPRESSION_KINDS and (o.kind.name, side, p["nick"]) not in NO_EXPRESSION
        if "expression" in write and not takes:
            if write["expression"]:
                cls = NO_EXPRESSION.get((o.kind.name, side, p["nick"])) or f"GH_{o.kind.name.replace(' ', '')}"
                extra = (" To set the Expression component's own formula, use action='set' with value."
                         if o.kind.name == "Expression" else "")
                raise Refusal(f"'{p['name']}' ({cls}) does not support an expression, so nothing was changed. Supported parameter "
                              f"types: Number Slider, Number, Integer, Point, Vector and Complex.{extra}")
            del write["expression"]  # an empty one there is no change: the live host read the port
        if "expression" in write:
            p.setdefault("expression", "")
        previous = self.mods(p)
        for k, v in write.items():
            p[k] = v if k in ("mapping", "expression") else v == "true"
        if "partial-resets" in self.faults and write and "mapping" not in write:
            p["mapping"] = "none"
        changed = [k for k in previous if previous[k] != self.mods(p)[k]]
        return {"success": True, "id": o.id, "param": p["name"], **({} if o.kind.is_param else {"side": side}),
                "mode": "write" if write else "read",
                **({"changed": changed, "previous": previous} if write else {}), "modifiers": self.mods(p)}

    @edits
    def gh_canvas__zoomable(self, a):
        operation, index = a["operation"], a.get("index", -1)
        if a.get("index") is not None and int(a["index"]) < 0:
            raise Refusal(f"'index' must be 0 or more; got {a['index']}. Leave it out for the last position.")
        o = self.find(a["id"])
        if o.kind.name not in VARIABLE:
            raise Refusal("Component does not support variable parameters")
        side = o.inputs
        if operation == "remove" and index >= len(side):
            raise Refusal(f"Invalid index {index}", currentCount=len(side), suggestion="use a valid index")
        count = a.get("count", -1)
        gone = {"remove": side[index:][:1], "set_count": side[max(count, 0):]}.get(operation, [])
        self.guard_removal(a["id"], gone)
        base = {"success": True, "id": o.id, "operation": operation, "side": "input"}
        script = {} if not o.is_script else {"rebuilt": True, "verified": True}
        if operation == "add":
            side.append(new_port(f"Data {len(side) + 1}", f"D{len(side) + 1}") if not o.is_script else new_port("xyzuvw"[len(side)]))
            return {**base, "index": len(side) - 1, "parameterName": side[-1]["name"], "newCount": len(side), **script}
        if operation == "remove":
            side.remove(gone[0])
            return {**base, "index": index, "removedParameterName": gone[0]["name"], "newCount": len(side), **script}
        if count == len(side):
            return {**base, "count": count, "message": "Already at target count",
                    **({"rebuilt": False, "rebuildSkipped": "nothing changed"} if script else {})}
        if count == 0 and not o.is_script:
            if "no-rollback" in self.faults:
                del side[1:]
                return {"success": False, "rolledBack": True,
                        "error": "set_count could not reach 0 input parameters: every change was rolled back."}
            raise Refusal("set_count could not reach 0 input parameters: 1 left. Nothing was changed: every change this call had made "
                          "was rolled back.", rolledBack=True)
        while len(side) > count:
            side.pop()
        while len(side) < count:
            side.append(new_port(f"Data {len(side) + 1}", f"D{len(side) + 1}"))
        return {**base, "targetCount": count, "actualCount": count, "added": 0, "removed": 0, "errors": None, **script}

    def guard_removal(self, spec, gone, sides="input"):
        """`gone` is ports, or (side, port) pairs. Worded as the live host refused it:
        "This call removes input 'y' and output 'a', and every wire on them"."""
        if gone:
            try:
                self.find(spec, removing=True)
            except Refusal as ex:
                pairs = [g if isinstance(g, tuple) else (sides, g) for g in gone]
                by_side = {}
                for side, p in pairs:
                    by_side.setdefault(side, []).append(p["nick"])
                what = " and ".join(f"{side}{'s' if len(names) > 1 else ''} " + ", ".join(f"'{n}'" for n in names)
                                    for side, names in by_side.items())
                extra = {k: v for k, v in ex.reply.items() if k not in ("success", "error")}
                raise Refusal(f"This call removes {what}, and every wire on {'them' if len(pairs) > 1 else 'it'}, so nothing was "
                              f"changed. {ex}", **extra) from ex

    @reads
    def gh_canvas__bake(self, a):
        o = self.find(a["id"])
        self.save_rhino()
        # As the live host baked: with no layer, onto Rhino's current layer, which a named one leaves alone.
        where = self.layer_path(a["layer"]) if a.get("layer") else self.rhino["current"]
        items = [(port["nick"], index, item, self.item_type(o, port["nick"], item))
                 for port, tree in zip(o.outputs or [{"nick": o.nick}], o.trees)
                 for index, item in enumerate(i for branch in tree.values() for i in branch)]
        skipped = [{"output": nick, "index": index, "type": kind, "reason": "not geometry, so there is nothing to bake"}
                   for nick, index, _, kind in items if kind not in ("Point", "Curve")]
        geometry = [(item, kind) for _, _, item, kind in items if kind in ("Point", "Curve")]
        # A layer the bake would have made is not made when nothing is baked, and the reply names none.
        known = where if where in self.rhino["layers"] else None
        note = f"{len(skipped)} of {len(items)} items were not baked: see skipped for each one's reason" if skipped else None
        if not items:
            return {"success": True, "bakedCount": 0, "itemCount": 0, "layer": known, "objectIds": [], "skipped": None,
                    "note": "The component's outputs hold no items, so there was nothing to bake. "
                            "Check gh_inspect(action='status') for errors on the component."}
        if not geometry:
            return {"success": False, "error": f"Nothing was baked: none of the {len(items)} items could be baked (see skipped)",
                    "bakedCount": 0, "itemCount": len(items), "layer": known, "objectIds": [], "skipped": skipped, "note": note}
        self.make_layer(where)
        made = [self.draw(where, item=item, kind=kind) for item, kind in geometry]
        return {"success": True, "bakedCount": len(made), "itemCount": len(items), "layer": where, "objectIds": made,
                "skipped": skipped or None, "note": note}

    @staticmethod
    def item_type(o, nick, item):
        """What an item is, as Grasshopper named it in the live host's bake replies."""
        if (o.kind.name, nick) in ITEM_TYPES:
            return ITEM_TYPES[(o.kind.name, nick)]
        if isinstance(item, (int, float)):
            return "Integer" if float(item).is_integer() else "Number"
        text = str(item)
        if text.startswith(("Circle(", "Line(", "Curve", "Rectangle")):
            return "Curve"
        return "Point" if text.startswith("{") else "Text"

    # groups

    def members(self, ids):
        found, bad = [], []
        for i, spec in enumerate(ids):
            try:
                thing = self.find(spec, groups=True)
                found.append(thing["id"] if isinstance(thing, dict) else thing.id)
            except Refusal as ex:
                bad.append({"index": i, "id": spec, **{k: v for k, v in ex.reply.items() if k != "success"}})
        if bad:
            raise Refusal(f"Nothing was changed: {len(bad)} of {len(ids)} ids did not resolve. "
                          + " ".join(f"ids[{b['index']}] '{b['id']}': {b['error']}" for b in bad), code="unresolved_ids", unresolved=bad)
        return found

    @edits
    def gh_canvas__group_create(self, a):
        g = {"id": str(uuid.uuid4()), "name": a["name"], "color": (a.get("color") or "").upper(),  # the live host: "#FF0000", or "" for none
             "members": self.members(json.loads(a["ids"]))}
        self.groups[g["id"]] = g
        return {"success": True, "id": g["id"], "name": g["name"], "color": g["color"], "memberCount": len(g["members"]),
                "memberIds": g["members"]}

    @edits
    def gh_canvas__group_add(self, a):
        g, ids = self.group(a["id"]), self.members(json.loads(a["ids"]))
        if g["id"] in ids:
            raise Refusal(f"Nothing was changed: ids[{ids.index(g['id'])}] '{g['id']}' is the group itself; a group cannot contain itself")
        new = [i for i in ids if i not in g["members"]]
        g["members"] = g["members"] + new
        return {"success": True, "groupId": g["id"], "groupName": g["name"], "addedCount": len(new), "addedIds": new}

    @edits
    def gh_canvas__group_remove(self, a):
        """GroupRemove as the live host answered: a member's full GUID is taken out even when the
        object is gone; an id that names nothing refuses the whole call."""
        g, specs = self.group(a["id"]), json.loads(a["ids"])
        ids, bad = [], []
        for i, spec in enumerate(specs):
            if spec in g["members"]:
                ids.append(spec)
                continue
            try:
                thing = self.find(spec, groups=True)
                ids.append(thing["id"] if isinstance(thing, dict) else thing.id)
            except Refusal as ex:
                bad.append({"index": i, "id": spec, "error": str(ex), "code": "unknown_object", "candidates": []})
        if bad:
            raise Refusal(f"Nothing was changed: {len(bad)} of {len(specs)} ids did not resolve. "
                          + " ".join(f"ids[{b['index']}] '{b['id']}': {b['error']}" for b in bad), code="unresolved_ids", unresolved=bad)
        gone = [i for i in ids if i in g["members"]]
        absent = [i for i in gone if i not in self.objects and i not in self.groups]
        g["members"] = [m for m in g["members"] if m not in gone]
        return {"success": True, "groupId": g["id"], "removedCount": len(gone), "removedIds": gone,
                **({"notOnCanvas": absent} if absent else {}), "notMembers": [i for i in ids if i not in gone]}

    @reads
    def gh_canvas__group_list(self, a):
        def entry(g):
            absent = [m for m in g["members"] if m not in self.objects and m not in self.groups]
            return {"id": g["id"], "name": g["name"], "color": g["color"], "memberCount": len(g["members"]), "memberIds": g["members"],
                    **({"notOnCanvas": absent} if absent else {})}
        return {"success": True, "count": len(self.groups), "groups": [entry(g) for g in self.groups.values()]}

    @edits
    def gh_canvas__group_rename(self, a):
        g = self.group(a["id"])
        old, g["name"] = g["name"], a["name"]
        return {"success": True, "id": g["id"], "oldName": old, "name": g["name"]}

    @edits
    def gh_canvas__group_color(self, a):
        g = self.group(a["id"])
        if not re.fullmatch(r"#[0-9A-Fa-f]{6}", a["color"]):
            raise Refusal(f"Invalid color: {a['color']}")
        g["color"] = a["color"]
        return {"success": True, "id": g["id"], "color": g["color"]}

    @edits
    def gh_canvas__group_move(self, a):
        """GroupMove as the live host replied: movedCount counts objects, nested groups' included;
        nestedGroups and notMoved appear only when there are any."""
        g = self.group(a["id"])
        movable, nested, absent = [], [], []

        def walk(group):
            for m in group["members"]:
                if m in self.groups:
                    nested.append(m)
                    walk(self.groups[m])
                elif m in self.objects:
                    movable.append(m) if m not in movable else None
                else:
                    absent.append({"id": m, "error": "No longer on the canvas, though the group still lists it"})
        walk(g)
        for m in movable:
            o = self.objects[m]
            far = beyond("x", o.x + float(a["dx"])) or beyond("y", o.y + float(a["dy"]))
            if far:
                # GroupMove.OffsetRefusal names the member by its nickname, as the live host printed it.
                raise Refusal(f"The offset would take '{o.nick}' off the canvas: its {far}. Nothing was moved.")
        for m in movable:
            self.objects[m].x += a["dx"]
            self.objects[m].y += a["dy"]
        return {"success": True, "groupId": g["id"], "movedCount": len(movable), **({"nestedGroups": nested} if nested else {}),
                **({"notMoved": absent} if absent else {}), "offset": {"dx": float(a["dx"]), "dy": float(a["dy"])}}

    @edits
    def gh_canvas__group_delete(self, a):
        g = self.group(a["id"])
        if a["id"] == "Group":
            raise Refusal(f"'Group' is the default name of group {g['id'][:8]}, which every new group gets, so it never selects what "
                          f"this action removes. Pass id '{g['id'][:8]}'")
        del self.groups[g["id"]]
        return {"success": True, "deleted": g["id"]}

    # outline

    def label(self, o):
        """The nickname when it can be printed and is one object's alone, else the short id."""
        if isinstance(o, dict):
            return o["name"] if " · " not in o["name"] and o["name"] != "Group" else o["id"][:8]
        shared = sum(other.nick == o.nick for other in self.objects.values()) > 1
        clean = o.nick and not self.is_default(o) and "(" not in o.nick and " · " not in o.nick
        return o.nick if clean and not shared else o.id[:8]

    def labelled(self, reply):
        """Adds `labels`: each id printed in place of a nickname, back to that nickname."""
        printed = set(re.split(r"[^0-9A-Za-z-]+", json.dumps(reply)))
        labels = {o.id[:8]: o.nick for o in self.objects.values()
                  if o.nick and not self.is_default(o) and self.label(o) != o.nick and o.id[:8] in printed}
        labels.update({g["id"][:8]: g["name"] for g in self.groups.values()
                       if g["name"] != "Group" and self.label(g) != g["name"] and g["id"][:8] in printed})
        return {**reply, "labels": labels} if labels else reply

    def line(self, o):
        text = f"{self.label(o)} · {o.kind.name}"
        if o.kind.name == "Number Slider":
            text += f" = {show(float(o.value))} ({show(o.low)}..{show(o.high)})"
        if o.kind.name == "Panel" and o.value and not o.inputs[0]["sources"]:
            text += f' = "{o.value}"'
        return text + (" · disabled" if not o.enabled else "") + (" · preview off" if o.hidden else "") \
            + (f" · {o.level.lower()}: {o.message}" if o.message else "")

    def health(self, o):
        if o.level == "Error":
            return "ERROR"
        if o.level == "Warning":
            return "WARNING"
        if self.missing(o):
            return "DISCONNECTED"
        return "OK"

    @staticmethod
    def missing(o):
        """ObjectHealth.IsMissing: a required input with no source and no data."""
        return [(i, p) for i, p in enumerate(o.inputs) if p["nick"] in REQUIRED.get(o.kind.name, ()) and not p["sources"]]

    def counts(self):
        found = [self.health(o) for o in self.objects.values()]
        return {"total": len(found), "ok": found.count("OK"), "error": found.count("ERROR"), "warning": found.count("WARNING"),
                "disconnected": found.count("DISCONNECTED")}

    def solver_text(self):
        reasons = (["this document's solver is disabled"] if not self.solver_on else []) \
            + (["Grasshopper's solver is disabled"] if self.locked else [])
        if reasons:
            return "off: " + " and ".join(reasons)
        return "on; the last solution was aborted" if self.aborted else None

    def heartbeat_age(self):
        """Seconds since the simulated heartbeat last ticked, on the product's clock. The heartbeat runs
        on the UI thread, which a solve holds, so it stops while one runs."""
        return (time.time() - self.solving_since) / self.pace if self.solving_since is not None else 0.0

    def ui_blocked(self):
        """SolverState.Classify: blocked once the heartbeat is older than its stale-after time."""
        return self.heartbeat_age() > HEARTBEAT_STALE_AFTER

    def busy(self, read=False):
        """StatusEnvelope.BusyResult, from cached state. A read (outline, tree, status) is refused only
        once the UI reads as blocked; before that it waits on the UI thread and answers. recompute and
        sweep refuse as soon as a solve runs."""
        if (self.ui_blocked() if read else self.solving_since is not None):
            raise Refusal("Grasshopper is solving a document and the UI thread is busy with it. Wait and retry — this is a "
                          "busy bridge, not a dead one." if self.ui_blocked() else "Grasshopper is solving a document.",
                          solving=True, solving_since=self.solving_since, status=self.host_view())

    def gh_canvas__outline(self, a):
        self.busy(read=True)
        with self.ui:
            return self.labelled(self.outlined(a))

    def outlined(self, a):
        with self.ui:
            depth = a.get("depth", 0)
            if depth and not a.get("id"):
                raise Refusal("depth only applies with id (an object's neighbourhood)")
            if a.get("id"):
                thing = self.find(a["id"], groups=True)
                if isinstance(thing, dict):
                    if depth:
                        raise Refusal("depth only applies when id names an object; this id is a group, so omit depth")
                    return self.group_detail([thing["id"]])
                return {"success": True, "around": self.label(thing), "depth": depth or 2, "objects": self.around(thing, depth or 2)}
            if a.get("group"):
                text = str(a["group"])
                return self.group_detail(json.loads(text) if text.startswith("[") else [text])
            c, off = self.counts(), self.solver_text()
            things = list(self.objects.values())
            stale = (not self.solver_on or self.locked)
            parts = [(len(things), "object"), (len(self.groups), "group"), (c["error"], "error"), (c["warning"], "warning")]
            summary = " · ".join([f"{n} {w}{'' if n == 1 else 's'}" for n, w in parts] + [
                f"{c['disconnected']} disconnected", f"{sum(not o.enabled for o in things)} disabled",
                "0 not solved", f"{sum(o.hidden for o in things)} preview off"])
            return {"success": True, "document": self.document["name"], "summary": summary, "solver": off or "on",
                    **({"note": "counts are from the last solution and may be out of date"} if stale else {}),
                    "controls": [self.line(o) for o in things if o.kind.name == "Number Slider"],
                    "networks": self.networks(),
                    "groups": [self.group_line(g) for g in self.top_groups()],
                    "disabled": [self.line(o) for o in things if not o.enabled],
                    "problems": [self.line(o) for o in things if o.message],
                    "ungrouped": [self.line(o) for o in things if o.enabled and o.kind.name != "Number Slider"], "next": "…"}

    def around(self, thing, depth):
        """The objects within `depth` wires of one, each line naming what feeds it, as the live host printed them."""
        near, edge = {thing.id}, {thing.id}
        for _ in range(depth):
            edge = {s for o in edge for p in self.objects[o].inputs for s, _ in p["sources"] if s in self.objects} \
                | {t.id for t in self.objects.values() for p in t.inputs for s, _ in p["sources"] if s in edge}
            near |= edge
        lines = []
        for o in self.objects.values():
            if o.id in near:
                sources = [self.label(self.objects[s]) for p in o.inputs for s, _ in p["sources"] if s in self.objects]
                lines.append(self.line(o) + (f" · ← {', '.join(sources)}" if sources else ""))
        return lines

    def ref(self, o):
        count = sum(len(v) for v in o.trees[0].values()) if o.trees else 0
        stale = " stale" if not self.solver_on or self.locked else ""
        return f"{self.label(o)} ({f'{count}{stale}' if o.enabled else 'disabled'})"

    def fed_by(self, o):
        return [t for t in self.objects.values() if any(s == o.id for p in t.inputs for s, _ in p["sources"])]

    def networks(self):
        """OutlineView.NetworkText for the wired objects, as one network:
        network · N objects · inputs: … · named: … · ends: …"""
        wired = [o for o in self.objects.values() if any(p["sources"] for p in o.inputs) or self.fed_by(o)]
        if not wired or self.groups:
            return []

        def ref(o):
            label = self.label(o)
            return f"{label} {o.kind.name}" if label == o.id[:8] else label

        controls = ("Number Slider", "Boolean Toggle", "Value List", "Button")
        inputs = [o for o in wired if not any(p["sources"] for p in o.inputs)
                  and (o.kind.name in controls or (o.kind.name == "Panel" and o.value))]
        ends = [o for o in wired if o not in inputs and not self.fed_by(o) and o.kind.name not in NO_OUTPUT_GRIP]
        named = [o for o in wired if o not in inputs + ends and o.nick and not self.is_default(o)]
        parts = [self.count(len(wired), "object")]
        if inputs:
            parts.append("inputs: " + ", ".join(ref(o) + (f" = {show(float(o.value))} ({show(o.low)}..{show(o.high)})"
                                                          if o.kind.name == "Number Slider" else "") for o in inputs))
        if named:
            parts.append("named: " + ", ".join(ref(o) for o in named))
        if ends:
            stale = " stale" if not self.solver_on or self.locked else ""
            parts.append("ends: " + ", ".join(
                f"{ref(o)} ({sum(len(v) for v in o.trees[0].values()) if o.trees else 0}{stale})" if o.enabled else f"{ref(o)} (disabled)"
                for o in ends))
        return ["network · " + " · ".join(parts)]

    def top_groups(self):
        """The groups no other group holds: the overview prints only these."""
        return [g for g in self.groups.values() if not any(g["id"] in p["members"] for p in self.groups.values())]

    def effective(self, g):
        """A group's objects, its nested groups' objects included, each once."""
        found = []
        for m in g["members"]:
            for o in (self.effective(self.groups[m]) if m in self.groups else [m] if m in self.objects else []):
                found += [o] if o not in found else []
        return found

    @staticmethod
    def count(n, noun):
        return f"{n} {noun}{'' if n == 1 else 's'}"

    def group_line(self, g):
        """OutlineView.GroupLine for a top-level group:
        GROUP · N objects[ · problems][ · contains: …][ · shares K objects with …][ · in ← …][ · out: …]"""
        members = self.effective(g)
        parts = [self.label(g), self.count(len(members), "object")]
        health = [self.health(self.objects[m]) for m in members]
        parts += [self.count(health.count(k), w) for k, w in (("ERROR", "error"), ("WARNING", "warning")) if k in health]
        parts += [f"{health.count('DISCONNECTED')} disconnected"] if "DISCONNECTED" in health else []
        children = [self.groups[m] for m in g["members"] if m in self.groups]
        if children:
            parts.append("contains: " + ", ".join(f"{self.label(c)} ({self.count(len(self.effective(c)), 'object')})" for c in children))
        shares = [f"{self.count(k, 'object')} with {self.label(other)}" for other in self.top_groups() if other is not g
                  for k in [sum(m in self.effective(other) for m in members)] if k]
        if shares:
            parts.append("shares " + ", ".join(shares))
        inbound = []
        for m in members:
            for p in self.objects[m].inputs:
                for source, _ in p["sources"]:
                    if source not in members and source in self.objects and self.label(self.objects[source]) not in inbound:
                        inbound.append(self.label(self.objects[source]))
        if inbound:
            parts.append("in ← " + ", ".join(inbound))
        out = [f"{self.ref(o)} → {', '.join(outside)}" for o in (self.objects[m] for m in members)
               for outside in [[self.label(t) for t in self.fed_by(o) if t.id not in members]] if outside]
        if out:
            parts.append("out: " + "; ".join(out))
        return " · ".join(parts)

    def group_detail(self, specs):
        out = []
        for spec in specs:
            g = self.group(spec)
            parent = next((p["name"] for p in self.groups.values() if g["id"] in p["members"]), None)
            out.append({"group": self.label(g), "id": g["id"][:8],
                        "summary": f"{len(g['members'])} objects" + (f" · inside {parent}" if parent else ""),
                        "objects": [self.line(self.objects[m]) for m in g["members"] if m in self.objects]})
        return {"success": True, "groups": out}

    # ---- gh_wire ----

    def join(self, c, made=(), apply=True, labels=None):
        """One wire, refused as WireRules refused it on the live host. `made` holds the wires earlier
        entries of this call added."""
        ends = []
        for word, key, inputs in (("Source: ", "source", False), ("Target: ", "target", True)):
            try:
                o = self.find(c[f"{key}Id"])
            except Refusal as ex:
                extra = {k: v for k, v in ex.reply.items() if k not in ("success", "error")}
                raise Refusal(word + str(ex), **{**extra, "argument": f"{key}Id"}) from ex
            ends.append(o)
        s, t = ends
        if t.kind.name in NO_INPUT_GRIP:
            raise Refusal(f"Target: '{t.nick}' is a {t.kind.name}, which takes no input wire (it has no input grip on the canvas). "
                          "Wire from it instead, or if it is a slider, toggle or value list set it with gh_canvas(action='set')",
                          availableInputs=[])
        if s.kind.name in NO_OUTPUT_GRIP:
            raise Refusal(f"Source: '{s.nick}' is a {s.kind.name}, which gives no output wire (it has no output grip on the canvas). "
                          "Wire from the object that feeds it instead", availableOutputs=[])
        si, ti = self.port(s, c.get("sourceParam"), False, "Source: "), self.port(t, c.get("targetParam"), True, "Target: ")
        unsolvable = "Grasshopper reports an object that depends on itself as a cyclical data stream error when it solves."
        offer = "If you want the loop, gh_wire(action='connect') makes it with allowLoop=true"
        loops = str(c.get("allowLoop")).lower() == "true"
        if s.id == t.id and (not loops or t.kind.is_param):
            end = ("Grasshopper ignores a wire from a parameter to itself, so none can be made" if loops else offer)
            raise Refusal(f"This wire would feed {t.nick} ({t.kind.name}) its own output. {unsolvable} Wire from a different object. {end}")
        closing = self.downstream_path(t.id, s.id)
        looped = " → ".join(f"{self.objects[i].nick} ({self.objects[i].kind.name})" for i in closing + [t.id]) \
            if loops and closing else None
        path = None if loops else closing
        if path:
            names = " → ".join(f"{(labels or {}).get(i, self.objects[i].nick)} ({self.objects[i].kind.name})" for i in path + [t.id])
            ours = " (part of it is wired by earlier entries of this call)" if any(
                (path[k], path[k + 1]) in made for k in range(len(path) - 1)) else ""
            raise Refusal(f"This wire closes a loop: {names}{ours}. {unsolvable} Wire from an object that is not downstream of "
                          f"the target, or disconnect a wire of the loop first. {offer}")
        if apply and (s.id, si) not in t.inputs[ti]["sources"]:
            t.inputs[ti]["sources"] = t.inputs[ti]["sources"] + [(s.id, si)]
            # Grasshopper's own handler: a Merge whose last input gets a wire grows another input.
            if t.kind.name == "Merge" and ti == len(t.inputs) - 1:
                t.inputs.append(new_port(f"Data {len(t.inputs) + 1}", f"D{len(t.inputs) + 1}"))
        sp = (s.outputs or s.inputs)[si]["name"]
        return {"success": True, "source": {"id": s.id, "name": s.nick, "param": sp},
                "target": {"id": t.id, "name": t.nick, "param": t.inputs[ti]["name"]}, **({"loop": looped} if looped else {})}

    def downstream_path(self, start, goal):
        """The objects from `start` along wires to `goal`, or None when it is not downstream."""
        seen, queue = {start: None}, [start]
        while queue:
            at = queue.pop(0)
            if at == goal:
                path = []
                while at is not None:
                    path.append(at)
                    at = seen[at]
                return path[::-1]
            for o in self.objects.values():
                if o.id not in seen and any(src == at for p in o.inputs for src, _ in p["sources"]):
                    seen[o.id] = at
                    queue.append(o.id)
        return None

    @edits
    def gh_wire__connect(self, a):
        if not a.get("connections"):
            return self.join(a)
        results, made = [], set()
        for c in json.loads(a["connections"]):
            try:
                results.append(self.join(c, made))
                made.add((results[-1]["source"]["id"], results[-1]["target"]["id"]))
            except Refusal as ex:
                results.append({"success": False, "error": str(ex)})
        good = sum(r["success"] for r in results)
        # As the live host replied: a bulk call's failures are only in its entries.
        return {"success": good == len(results), "total": len(results), "succeeded": good, "failed": len(results) - good,
                "results": results}

    @reads
    def gh_wire__validate(self, a):
        reply = self.join(a, apply=False)
        return {**reply, "valid": True, "compatibility": {"level": "exact", "message": "Types match exactly"}}

    @edits
    def gh_wire__disconnect(self, a):
        s = self.find(a["sourceId"])
        si = self.port(s, a.get("sourceParam"), False, "Source: ")
        try:
            t = self.find(a["targetId"], removing=True)
        except Refusal as ex:
            raise Refusal(f"Target: {ex}") from ex
        p = t.inputs[self.port(t, a.get("targetParam"), True, "Target: ")]
        if (s.id, si) not in p["sources"]:
            raise Refusal("No wire from that source", currentSources=[
                {"componentId": i, "componentName": self.objects[i].kind.name, "param": "0"} for i, _ in p["sources"]])
        p["sources"] = [x for x in p["sources"] if x != (s.id, si)]
        return {"success": True, "disconnected": True}

    @reads
    def gh_wire__list(self, a):
        only = self.find(a.get("componentId") or a["id"]).id if a.get("componentId") or a.get("id") else None
        def end(id_, index=None, port=None):
            # As the live host listed a wire: each end's type name and its port's name.
            o = self.objects.get(id_)
            name = port["name"] if port else ((o.outputs or o.inputs)[index]["name"] if o and index < len(o.outputs or o.inputs) else str(index))
            return {"componentId": id_, "name": o.kind.name if o else "", "param": name}
        found = [{"source": end(s, i), "target": end(o.id, port=p)}
                 for o in self.objects.values() for p in o.inputs for s, i in p["sources"] if only in (None, s, o.id)]
        return {"success": True, "count": len(found), "connections": found}

    @edits
    def gh_wire__clear(self, a):
        o = self.find(a["id"], removing=True)
        cleared = sum(len(p["sources"]) for p in o.inputs)
        for p in o.inputs:
            p["sources"] = []
        return {"success": True, "componentId": o.id, "clearedCount": cleared}

    # ---- gh_document ----

    @reads
    def gh_document__save(self, a):
        """A copy at path, as the live host wrote one: the document keeps its own file and name."""
        with open(a["path"], "wb") as file:
            file.write(b"fake definition")
        return {"success": True, "path": a["path"], "format": "binary"}

    @reads
    def gh_document__info(self, a):
        return {"success": True, "displayName": self.shown(), "filePath": self.path, "isModified": True,
                "solverEnabled": self.solver_on, "solutionsLocked": self.locked, "objectCount": len(self.objects),
                "groupCount": len(self.groups), "snapshotCount": len(self.snapshots)}

    @edits
    def gh_document__clear(self, a):
        count = len(self.objects)
        self.objects, self.groups = {}, {}
        return {"success": True, "removedCount": count, "solve": {"state": "scheduled"}}

    def gh_document__solver(self, a):
        with self.ui:
            self.solver_on = a["enabled"] == "true"
        if not self.solver_on:
            return {"success": True, "solverEnabled": False}
        solve = self.waited(a)
        ok = solve["state"] == "completed"
        return {"success": ok, "solverEnabled": True, "solve": solve, **({} if ok else {"error": f"it is {solve['state']}"})}

    def gh_document__recompute(self, a):
        self.busy()
        solve = self.waited(a)
        ok = solve["state"] == "completed"
        return {"success": ok, "recomputed": ok, "solve": solve,
                **({} if ok else {"error": f"The solve did not complete: it is {solve['state']}. See solve.remedy."})}

    def sweep_targets(self, a):
        """The control and what is read, refused as the live host refused them before anything changed."""
        try:
            control = self.find(a["control"])
        except Refusal as ex:
            extra = {k: v for k, v in ex.reply.items() if k not in ("success", "error")}
            raise Refusal(f"control: {ex}", **{**extra, "argument": "control"}) from ex
        read, bad = [], []
        for index, entry in enumerate(json.loads(a["read"])):
            spec = entry["id"] if isinstance(entry, dict) else entry
            try:
                read.append((self.find(spec), entry.get("param") if isinstance(entry, dict) else None))
            except Refusal as ex:
                bad.append({"index": index, "id": spec, **{k: v for k, v in ex.reply.items() if k != "success"}})
        if bad:
            raise Refusal("Nothing was changed. " + "; ".join(f"read[{b['index']}]: {b['error']}" for b in bad),
                          code="unresolved_ids", argument="read", unresolved=bad)
        return control, read

    def downstream_of(self, start):
        seen, queue = {start}, [start]
        while queue:
            at = queue.pop(0)
            for o in self.objects.values():
                if o.id not in seen and any(src == at for p in o.inputs for src, _ in p["sources"]):
                    seen.add(o.id)
                    queue.append(o.id)
        return [self.objects[i] for i in seen if i != start]

    @staticmethod
    def control_text(o):
        """What a sweep calls the control's value, as the live host named it: a fresh value list has none."""
        if o.kind.name == "Number Slider":
            return digits(o.value)
        if o.kind.name == "Boolean Toggle":
            return "true" if o.value else "false"
        if o.kind.name == "Value List":
            return o.items[o.selected]["name"] if getattr(o, "picked", False) else "(none)"
        return str(o.value or "")

    def sweep_set(self, o, value):
        """One value, set as the live host set it; returns the row's value and any rounding note."""
        if o.kind.name == "Number Slider":
            asked = float(value)
            o.value = held(asked, o.decimals if getattr(o, "numbers", "Float") == "Float" else 0)
            if o.value != asked:
                return {"value": digits(o.value), "requested": str(value),
                        "note": f"Requested {value}, but the slider holds {digits(o.value)}: {SLIDER_KEEPS}"}
            return {"value": digits(o.value)}
        if o.kind.name == "Boolean Toggle":
            o.value = str(value).lower() == "true"
            return {"value": "true" if o.value else "false"}
        if o.kind.name == "Value List":
            o.selected = [i["name"].lower() for i in o.items].index(str(value).lower())
            return {"value": str(value)}
        o.value = str(value)
        return {"value": str(value)}

    def gh_document__sweep(self, a):
        """DocumentTools sweep as the live host answered it (VRF-039): refusals before anything is set,
        then one row per value, and the control put back however it ended."""
        self.busy()
        with self.ui:
            control, read = self.sweep_targets(a)
            values = json.loads(a["values"])
            if not control.enabled:
                raise Refusal(f"Nothing was changed. '{control.nick}' is disabled, so it passes nothing on whatever it is set to. "
                              "Enable it first: gh_canvas(action='enable', enabled=true).")
            if self.locked or not self.solver_on:
                state = self.refusal_state()
                raise Refusal(f"Nothing was changed. A sweep solves once per value, and no solve can run now ({state}); solve.remedy "
                              "says what to do.", solve={"state": state, "elapsedMs": 0, "remedy": "This document's solver is off, "
                              "so nothing was computed. Turn it on with gh_document(action='solver', enabled=true), which solves the "
                              "document and waits for it."})
            effects = [{"id": o.id, "name": o.nick, "why": "a script, which can do anything"}
                       for o in self.downstream_of(control.id) if o.is_script and o.enabled]
            allowed = str(a.get("allowSideEffects")).lower() == "true"
            if effects and not allowed:
                raise Refusal(f"Nothing was changed. The {len(effects)} object(s) in sideEffects would solve once per value "
                              f"({len(values)}) and usually once more when the control is put back. Each may write files, change "
                              "the Rhino document, send requests or keep data every time it solves. If repeating that is harmless "
                              "here, call again with allowSideEffects=true; if you cannot tell, ask the human, or disable those "
                              "objects first (gh_canvas(action='enable', enabled=false)).", sideEffects=effects)
            original = self.control_text(control)
            kept = (control.value, control.selected, getattr(control, "picked", False))
        budget, began = float(a.get("timeout") or 30) * self.pace, time.monotonic()
        steps, longest, stopped = [], 0.0, None

        def put_back():
            with self.ui:
                control.value, control.selected, control.picked = kept

        for value in values:
            left = budget - (time.monotonic() - began)
            if steps and left < 2 * longest:
                need = math.ceil(len(values) * longest / self.pace)
                stopped = {"reason": "out_of_time", "message": "the time left did not cover another value and putting the control "
                           f"back (a value took up to {longest / self.pace:.3f} s). To run the values in notRun, pass timeout={need} or more."}
                break
            with self.ui:
                row = self.sweep_set(control, value)
            at = time.monotonic()
            finished, result = self.start_solve()
            if not finished.wait(max(left, 0)):
                tag = uuid.uuid4().hex[:8]
                note = ("Rhino is still busy, usually with the solve, so the control has not been put back yet. That happens when "
                        "Rhino is free, unless someone sets the control first. Do not change the control before then: poll "
                        f"gh_inspect(action='connection') until solving is false, then read the line 'Sweep restore {tag}' in "
                        "gh_inspect(action='log'), which says what became of it. Until that line is there, it has not happened.")

                def late():
                    finished.wait()
                    put_back()
                    self.solve_now()
                    self.log.append({"time": "", "level": "INFO", "message": f"Sweep restore {tag}: restored ('{original}')"})
                threading.Thread(target=late, daemon=True).start()
                steps.append({**row, "solve": {"state": "over_budget", "elapsedMs": int(budget / self.pace * 1000), "remedy":
                              "The solve is still running; Cordyceps cannot cancel it. Poll gh_inspect(action='connection') until "
                              "grasshopper.solving is false, then read results with gh_inspect(action='status')."}})
                why = f"the solve for '{row['value']}' did not complete (over_budget); its solve.remedy says what to do."
                return {"success": False, "error": f"The sweep stopped after setting {len(steps)} of {len(values)} values: {why} {note}",
                        "id": control.id, "type": f"GH_{control.kind.name.replace(' ', '')}", "original": original, "ran": len(steps),
                        "steps": steps, "notRun": [str(v) for v in values[len(steps):]],
                        "stopped": {"reason": "over_budget", "message": why}, "restore": {"state": "pending", "note": note},
                        **({"sideEffects": effects} if effects else {})}
            longest = max(longest, time.monotonic() - at)
            counts = self.counts()
            reads = [{"id": o.id, "name": o.nick, "outputs": self.gh_inspect__outputs({"id": o.id})["outputs"]} for o, _ in read]
            steps.append({**row, "solve": {"state": "completed", "elapsedMs": result["ms"], "solveMs": result["ms"] - 1,
                                           "errors": counts["error"], "warnings": counts["warning"]}, "read": reads})
        put_back()
        if stopped:
            self.start_solve()
            restore = {"state": "restored"}
        else:
            finished, result = self.start_solve()
            finished.wait()
            restore = {"state": "restored", "solve": {"state": "completed", "elapsedMs": result["ms"], "solveMs": result["ms"] - 1,
                                                      "errors": 0, "warnings": 0}}
        reply = {"success": stopped is None, "id": control.id, "type": f"GH_{control.kind.name.replace(' ', '')}",
                 "original": original, "ran": len(steps), "steps": steps, "restore": restore,
                 **({"sideEffects": effects} if effects else {})}
        if stopped:
            reply.update(error=f"The sweep stopped after setting {len(steps)} of {len(values)} values: {stopped['message']} "
                               f"The control is back at '{original}'.", notRun=[str(v) for v in values[len(steps):]], stopped=stopped)
        return reply

    @reads
    def gh_document__snapshot(self, a):
        self.snapshots[a["name"]] = copy.deepcopy((self.objects, self.groups))
        return {"success": True, "name": a["name"], "document": self.document["name"], "sizeBytes": 100,
                "totalSnapshots": len(self.snapshots), "maxSnapshots": 20, "evicted": []}

    def gh_document__snapshots(self, a):
        return {"success": True, "count": len(self.snapshots), "maxSnapshots": 20, "snapshots": [
            {"name": n, "document": self.document["name"], "documentId": self.document["id"], "focused": True, "sizeBytes": 100,
             "createdAtUtc": "2026-01-01T00:00:00Z"} for n in list(self.snapshots)]}

    @reads
    def gh_document__snapshot_delete(self, a):
        if self.snapshots.pop(a["name"], None) is None:
            raise Refusal(f"Snapshot '{a['name']}' not found")
        return {"success": True, "deleted": a["name"], "totalSnapshots": len(self.snapshots)}

    @reads
    def gh_document__revert(self, a):
        self.objects, self.groups = copy.deepcopy(self.snapshots[a["name"]])
        self.undo_stack.clear()
        self.solve_now()
        self.drop_next_reply = "lost-revert" in self.faults
        return {"success": True, "revertedTo": a["name"], "solve": {"state": "completed", "elapsedMs": 5}}

    # ---- gh_inspect ----

    def gh_inspect__connection(self, a):
        if "held-probe" in self.faults:
            with self.ui:  # every call waits for the UI thread before its tool runs, so the probe sees the solve end
                pass
        return self.host_view()

    def host_view(self):
        """The probe's reply, read from cached state only."""
        solving, blocked = self.solving_since is not None, self.ui_blocked()
        document = {**self.document, "name": self.shown()}
        return {"success": True, "healthy": not solving, "hint": "solving" if solving else "ok",
                "rhino": {"alive": True, "ui": "blocked" if blocked else "responsive", "ui_responsive": not blocked,
                          "modal_inferred": self.modal, "last_heartbeat": "", "heartbeat_age_ms": int(self.heartbeat_age() * 1000)},
                "grasshopper": {"solving": solving, "solving_since": self.solving_since, "document": document,
                                "solving_document": document if solving else {"name": None, "id": None}},
                "cordyceps": {"listening": True, "port": 0, "in_flight_requests": 1, "uptime_seconds": 1, "command_count": self.commands}}

    def gh_inspect__status(self, a):
        self.busy(read=True)
        with self.ui:
            found = [o for o in self.objects.values() if a.get("category") in (None, o.kind.category)]
            return {"success": True, "summary": self.counts(), "components": [
                {"id": o.id, "name": o.nick or o.kind.name, "type": o.kind.name, "status": self.health(o), "message": o.message or ""}
                for o in found]}

    @reads
    def gh_inspect__outputs(self, a):
        o = self.find(a["id"])
        found = [(p["name"], t) for p, t in zip(o.outputs or o.inputs, o.trees)]
        def entry(n, t):
            items = [i for v in t.values() for i in v]
            nulls = sum(i is None for i in items)
            return {"name": n, "type": "Data", "count": len(items), **({"nulls": nulls} if nulls else {}), "branches": len(t),
                    "preview": [show(i) for i in items if i is not None][:10], "truncated": len(items) > 10}
        return {"success": True, "id": o.id, "name": o.nick, "outputs": [entry(n, t) for n, t in found]}

    @reads
    def gh_inspect__reports(self, a):
        """A script's 'out' output, which holds what Python printed."""
        found = [{"componentId": o.id, "componentName": o.nick, "param": "out", "report": o.printed}
                 for o in self.objects.values() if o.is_script and getattr(o, "printed", None)]
        return {"success": True, "count": len(found), "reports": found}

    @reads
    def gh_inspect__trace(self, a):
        """TraceView: depth-first, port by port, each object once, as the live host listed them."""
        direction = (a.get("direction") or "upstream").lower()
        if direction not in ("upstream", "downstream"):
            raise Refusal(f"direction must be 'upstream' or 'downstream' (got '{a['direction']}')")
        start = self.find(a["id"])
        found, seen = [], {start.id}

        def name(o, index, inputs):
            side = o.inputs if inputs or not o.outputs else o.outputs
            return side[index]["name"] if index < len(side) else "?"

        def walk(o, depth):
            if direction == "upstream":
                steps = [(self.objects[s], f"{name(self.objects[s], si, False)}->{p['name']}")
                         for p in o.inputs for s, si in p["sources"] if s in self.objects]
            else:
                steps = [(t, f"{name(o, si, False)}->{p['name']}") for t in self.objects.values()
                         for p in t.inputs for s, si in p["sources"] if s == o.id]
            for other, via in steps:
                if other.id in seen:
                    continue
                seen.add(other.id)
                found.append({"id": other.id, "name": other.kind.name, "depth": depth, "via": via})
                walk(other, depth + 1)
        walk(start, 1)
        return {"success": True, "start": {"id": start.id, "name": start.kind.name}, "direction": direction,
                "count": len(found), "trace": found}

    @reads
    def gh_inspect__geometry(self, a):
        return {"success": True, "id": self.find(a["id"]).id}

    @reads
    def gh_inspect__log(self, a):
        flag(a, "clear")
        if a.get("limit", 0) < 0:
            raise Refusal("limit must be 0 or more")
        return {"success": True, "count": len(self.log), "total": len(self.log), "cleared": False, "entries": self.log}

    @reads
    def gh_inspect__disconnected(self, a):
        found = [{"componentId": o.id, "componentName": o.nick or o.kind.name, "inputName": p["name"], "inputIndex": i, "inputType": ""}
                 for o in self.objects.values() if not o.kind.is_param for i, p in self.missing(o)]
        return {"success": True, "count": len(found), "disconnected": found}

    @reads
    def gh_inspect__docs(self, a):
        return {"success": True, **self.kind(a["component"]).card()}

    def gh_inspect__tree(self, a):
        self.busy(read=True)
        with self.ui:
            limit = a.get("limit", 0)
            if limit < 0:
                raise Refusal("limit must be between 1 and 500")
            trees, errors, unresolved = [], [], []
            for index, spec in enumerate(json.loads(a["ids"]) if a.get("ids") else [a["id"]]):
                try:
                    trees += self.trees_of(self.find(spec), a, limit or 20)
                except Refusal as ex:
                    # As the live host listed them: one line per failed id, and no top-level error.
                    errors.append(f"{f'ids[{index}]' if a.get('ids') else 'id'}: "
                                  + re.sub("this action.*", "tree reads components and parameters", str(ex)))
                    if a.get("ids") and ex.reply.get("code"):
                        unresolved.append({"index": index, "id": spec, **{k: v for k, v in ex.reply.items() if k != "success"}})
            solver = self.solver_text()
            return {"success": not errors, "trees": trees, **({"solver": solver} if solver else {}),
                    **({"errors": errors} if errors else {}), **({"unresolved": unresolved} if unresolved else {})}

    def trees_of(self, o, a, limit):
        def port_name(p):  # as the live host printed it: "R (Result)", or "A" when the two agree
            return p["nick"] if p["nick"] == p["name"] else f"{p['nick']} ({p['name']})"
        if o.kind.is_param:
            self.port(o, a.get("param"))
            found = [("parameter", f"{o.nick} ({o.kind.name})", o.trees[0] if o.trees else {})]
        elif a.get("side") == "input":
            found = [("input", port_name(p), t) for p, t in zip(o.inputs, o.input_trees)]
            if a.get("param"):
                found = [found[self.port(o, a["param"])]]
        else:
            found = [("output", port_name(p), t) for p, t in zip(o.outputs, o.trees or [{}] * len(o.outputs))]
            if a.get("param"):
                found = [found[self.port(o, a["param"], False)]]
        many = [(n, len(t)) for _, n, t in found if len(t) > 1]
        out = []
        for side, name, tree in found:
            sizes = [len(v) for v in tree.values()]
            groups = []
            for path, items in tree.items():
                if groups and groups[-1][2] == len(items):
                    groups[-1][1] = path
                else:
                    groups.append([path, path, len(items)])
            paths = [f"{path_text(p)}: {n}" if p == q else f"{path_text(p)}..{path_text(q)}: {n} each" for p, q, n in groups]
            notes = ["one item per branch (grafted shape)"] if len(tree) > 1 and set(sizes) == {1} else []
            if len(many) > 1 and len({n for _, n in many}) > 1 and name == many[0][0]:
                notes.append("inputs don't line up: " + ", ".join(f"{n} has {c} branches" for n, c in many))
            entry = {"target": o.id, "object": o.nick, "id": o.id, "port": name, "side": side, "type": "Data", "branches": len(tree),
                     "items": sum(sizes), "paths": paths[:limit], "notes": notes,
                     "perBranch": sizes[0] if len(set(sizes)) == 1 else {"min": min(sizes, default=0), "max": max(sizes, default=0)}}
            if len(paths) > limit:
                entry["morePathGroups"] = len(paths) - limit
            if not o.enabled:
                entry.update(solved=False, note="the owner is locked (disabled) and the solver skips it, so this tree is not being updated")
            elif self.aborted and not tree:
                entry.update(solved=False, note="not computed: the last solution was aborted before it reached this object")
            if o.message:
                entry["message"] = f"{o.level}: {o.message}"
            out.append(entry)
        return out

    # ---- gh_script ----

    def script(self, spec):
        o = self.find(spec)
        if not o.is_script:
            raise Refusal(f"Component '{o.kind.name}' is not a script component. To add or remove ports use gh_canvas(action='zoomable')")
        return o

    def reshape(self, o, spec, inputs, outputs):
        """Ports by name: kept ones keep their wires; the rest are dropped and reported."""
        lost, skip = [], 1
        plan = [("input", o.inputs, inputs, 0), ("output", o.outputs, outputs, skip)]
        gone = [(side, p) for side, have, want, start in plan if want is not None for p in have[start:] if p["nick"] not in want]
        self.guard_removal(spec, gone)
        for side, have, want, start in plan:
            if want is None:
                continue
            for index, p in list(enumerate(have))[start:]:
                if p["nick"] in want:
                    continue
                if side == "input":
                    lost += [{"sourceId": s, "sourceParam": str(i), "targetId": o.id, "targetParam": p["nick"],
                              "removedParam": p["nick"], "side": "input"} for s, i in p["sources"]]
                else:
                    for other in self.objects.values():
                        for q in other.inputs:
                            if (o.id, index) in q["sources"]:
                                lost.append({"sourceId": o.id, "sourceParam": p["nick"], "targetId": other.id,
                                             "targetParam": q["name"], "removedParam": p["nick"], "side": "output"})
                                q["sources"] = [x for x in q["sources"] if x != (o.id, index)]
            kept = {p["nick"]: p for p in have[start:]} if "drops-wires" not in self.faults else {}
            have[start:] = [kept.get(n) or new_port(n) for n in want]
        return {"lostConnections": lost, "reconnectHint": "These connections were lost due to parameter changes."} if lost else {}

    def write(self, o, code):
        first = o.source.split("\n")[0]
        o.source = f"{first}\n{code}" if first.startswith("#!") and not code.startswith("#!") else code
        self.log.append({"time": "", "level": "INFO", "message": f"WriteScriptSource: source set on {o.kind.name} via SetSourceMethod"})
        declared = re.search(r"void RunScript\((.*?)\)", code)
        if not declared:
            return None, None
        names = [(p.strip().startswith("ref"), p.split()[-1]) for p in declared.group(1).split(",")]
        return [n for r, n in names if not r], [n for r, n in names if r]

    @edits
    def gh_script__set(self, a):
        o = self.script(a["id"])
        lost = self.reshape(o, a["id"], *self.write(o, a["code"]))
        if "stale-program" in self.faults and getattr(o, "written", False):
            o.source = o.written
        o.written = o.source
        warning = {"runScriptWarning": RUN_SCRIPT_WARNING} if o.kind.name == "C# Script" and RUN_SCRIPT_ONLY.fullmatch(o.source) else {}
        return {"success": True, "id": o.id, "codeSet": True, "rebuilt": True, "verified": True, **warning, **lost}

    @reads
    def gh_script__info(self, a):
        o = self.script(a["id"])

        def port(p, i, inputs):
            return {"name": p["name"], "nickname": p["nick"], "type": "Generic Data" if p["name"] != "out" else "Text",
                    **({"access": "item", "sourceCount": len(p["sources"]), "optional": True} if inputs
                       else {"recipientCount": self.recipients(o.id, i)}), "modifiers": self.mods(p)}
        return {"success": True, "id": o.id, "name": o.kind.name, "nickname": o.nick, "componentType": o.kind.name,
                "hasSource": bool(o.source), "source": o.source,
                "inputs": [port(p, i, True) for i, p in enumerate(o.inputs)],
                "outputs": [port(p, i, False) for i, p in enumerate(o.outputs)], "runtimeLevel": o.level or "Blank", "messages": []}

    @edits
    def gh_script__configure(self, a):
        o = self.script(a["id"])
        sides = []
        for key in ("inputs", "outputs"):
            try:
                sides.append([p["name"] for p in json.loads(a[key])] if key in a else None)
            except ValueError as ex:
                raise Refusal(f"Invalid {key} JSON: {ex}") from ex
        lost = self.reshape(o, a["id"], *sides)
        if "code" in a:
            self.write(o, a["code"])
        return {"success": True, "id": o.id, "rebuilt": True, "verified": True, **({"codeSet": True} if "code" in a else {}), **lost}

    @reads
    def gh_script__get(self, a):
        o = self.script(a["id"])
        # As a live run showed: body-only C# runs as written, so there is no divergence and no
        # RunScript signature to read the ports from.
        return {"success": True, "id": o.id, "name": o.nick, "source": o.source, "sourceLength": len(o.source), "sourceDiverged": False}

    # ---- rhino ----

    def save_rhino(self):
        self.rhino_undo.append(copy.deepcopy(self.rhino))

    def make_layer(self, path):
        parts = path.split("::")
        for i in range(len(parts)):
            full = "::".join(parts[:i + 1])
            if full not in self.rhino["layers"]:
                self.rhino["layers"].append(full)

    def draw(self, layer, visible=True, item=None, kind="Point"):
        """One Rhino object; a baked point is where its text says ({x, y, z})."""
        id_ = str(uuid.uuid4())
        numbers = [float(n) for n in re.findall(r"-?\d+(?:\.\d+)?", str(item))][:3] if item is not None else []
        self.rhino["objects"][id_] = {"id": id_, "type": kind, "layer": layer, "name": None, "visible": visible, "selected": False,
                                      "at": tuple(numbers) if len(numbers) == 3 else (0.0, 0.0, 0.0)}
        return id_

    def layer(self, spec):
        """RhinoNames as the live host resolved a layer: a full path, or one short name in any case."""
        if spec in self.rhino["layers"]:
            return spec
        hits = [p for p in self.rhino["layers"] if p.split("::")[-1].lower() == spec.lower()]
        if len(hits) > 1:
            raise Refusal(f"Layer name '{spec}' is ambiguous: {len(hits)} layers have it. Use a full path: "
                          + ", ".join(f"'{h}'" for h in hits))
        return hits[0] if hits else None

    def layer_path(self, spec):
        """A layer to put objects on: refused, before anything changes, if the path cannot be one."""
        for segment in spec.split("::"):
            if not segment:
                raise Refusal(f"Invalid layer path '{spec}': empty segment")
            if segment[0] in "([{" or any(ch in segment for ch in '"'):
                raise Refusal(f"Invalid layer path '{spec}': '{segment}' is not a valid layer name")
        return self.layer(spec) or spec

    @reads
    def rhino_scene__objects(self, a):
        kinds = ("brep", "curve", "mesh", "point", "surface", "annotation", "extrusion", "subd", "pointcloud", "hatch", "light")
        if a.get("type") and a["type"] not in kinds + ("all",):
            raise Refusal(f"Unknown type filter: '{a['type']}'. Use {', '.join(kinds)} — or 'all' to list every type")
        on = None
        if a.get("layer"):
            on = self.layer(a["layer"]) or next((p for p in self.rhino["layers"] if p.lower() == a["layer"].lower()), None)
            if not on:
                raise Refusal(f"Layer '{a['layer']}' not found")
        # As the live host listed them: includeHidden adds hidden objects and those on hidden layers, as visible: false.
        shown = lambda o: o["visible"] and o["layer"] not in self.hidden_layers  # noqa: E731
        found = [{**{k: v for k, v in o.items() if k not in ("locked", "at")}, "layer": o["layer"].split("::")[-1], "visible": shown(o)}
                 for o in self.rhino["objects"].values() if (shown(o) or a.get("includeHidden") == "true")
                 and (on is None or o["layer"] == on)][:a.get("limit", 100)]
        return {"success": True, "count": len(found), "truncated": False, "objects": found}

    @reads
    def rhino_scene__select(self, a):
        if not (a.get("ids") or a.get("type") or a.get("layer")):
            raise Refusal("select requires ids, type, or layer — to select everything pass type='all'")
        if a.get("layer"):
            self.layer(a["layer"])  # a short name two layers share is refused before anything is selected
        ids = json.loads(a["ids"]) if a.get("ids") else list(self.rhino["objects"])
        for i in ids:
            if i in self.rhino["objects"]:
                self.rhino["objects"][i]["selected"] = True
        missing = [i for i in ids if i not in self.rhino["objects"]]
        stuck = [i for i in ids if i not in missing and self.rhino["objects"][i]["layer"] in self.locked_layers]
        return {"success": not missing, **({"error": f"Not every object was selected: {len(missing)} of {len(ids)} do not exist in "
                                                      "the document (see notFound)"} if missing else {}),
                "selectedCount": len(ids) - len(stuck) - len(missing), "notFound": missing or None, "notSelectable": stuck or None}

    @reads
    def rhino_scene__deselect(self, a):
        for o in self.rhino["objects"].values():
            o["selected"] = False
        return {"success": True}

    def on_ids(self, a, act, verb, count, extra=None, skipped=None):
        """BulkOutcome as the live host replied: each id once; the ones that do not exist in notFound;
        `skipped` names the ones already as asked (alreadyHidden, alreadyVisible)."""
        ids = list(dict.fromkeys(json.loads(a["ids"])))
        missing = [i for i in ids if i not in self.rhino["objects"]]
        extra = extra or {}
        if len(missing) == len(ids):
            raise Refusal(f"No objects were {verb}: none of the given ids exist in the document", **{count: 0}, **extra,
                          **({skipped[0]: None} if skipped else {}), notFound=missing, failed=None)
        self.save_rhino()
        done = already = 0
        for i in ids:
            if i in missing:
                continue
            if skipped and skipped[1](self.rhino["objects"][i]):
                already += 1
                continue
            act(i)
            done += 1
        return {"success": not missing, **({"error": f"Not every object was {verb}: {len(missing)} of {len(ids)} do not exist in "
                                                      "the document (see notFound)"} if missing else {}),
                count: done, **extra, **({skipped[0]: already or None} if skipped else {}), "notFound": missing or None, "failed": None}

    def rhino_object(self, i):
        return self.rhino["objects"][i]

    def refusing(self, a, reply, refused, verb, count):
        """A bulk reply with the objects Rhino refused to change in failed, as the live host listed them."""
        if refused:
            total = len(set(json.loads(a["ids"])))
            everything = reply[count] == len(refused) and verb == "deleted"
            reply.update(success=False, **{count: reply[count] - len(refused)},
                         error="No objects were deleted: the matching objects could not be deleted (e.g. locked)" if everything
                         else f"Not every object was {verb}: Rhino refused the change for {len(refused)} of {total} (see failed)",
                         failed=[f"{i}: Rhino refused the change" for i in refused])
        return reply

    @reads
    def rhino_scene__delete(self, a):
        # As the live host refused it: Rhino will not delete a hidden or a locked object.
        refused = [i for i in json.loads(a["ids"]) if i in self.rhino["objects"]
                   and (not self.rhino["objects"][i]["visible"] or self.rhino["objects"][i].get("locked"))]
        reply = self.on_ids(a, lambda i: None if i in refused else self.rhino["objects"].pop(i), "deleted", "deletedCount")
        return self.refusing(a, reply, refused, "deleted", "deletedCount")

    @reads
    def rhino_scene__hide(self, a):
        # As the live host refused it: Rhino will not hide a locked object. A name, colour or layer it changes.
        refused = [i for i in json.loads(a["ids"]) if self.rhino["objects"].get(i, {}).get("locked")]
        reply = self.on_ids(a, lambda i: None if i in refused else self.rhino_object(i).update(visible=False), "hidden", "hiddenCount",
                            skipped=("alreadyHidden", lambda o: not o["visible"]))
        return self.refusing(a, reply, refused, "hidden", "hiddenCount")

    @reads
    def rhino_scene__show(self, a):
        if str(a.get("all")).lower() == "true":
            # As the live host answered: every hidden object is shown, one on a locked layer too.
            hidden = [o for o in self.rhino["objects"].values() if not o["visible"]]
            for o in hidden:
                o["visible"] = True
            return {"success": True, "shownCount": len(hidden), "skipped": None, "note": None}
        return self.on_ids(a, lambda i: self.rhino_object(i).update(visible=True), "shown", "shownCount",
                           skipped=("alreadyVisible", lambda o: o["visible"]))

    @reads
    def rhino_scene__set_name(self, a):
        return self.on_ids(a, lambda i: self.rhino_object(i).update(name=a["name"]), "renamed", "renamedCount", {"name": a["name"]})

    @reads
    def rhino_scene__set_color(self, a):
        return self.on_ids(a, lambda i: self.rhino_object(i).update(color=a["color"]), "recolored", "coloredCount",
                           {"color": a["color"]})

    @reads
    def rhino_scene__set_layer(self, a):
        path = self.layer_path(a["layer"])
        ids = json.loads(a["ids"])
        if not any(i in self.rhino["objects"] for i in ids):
            raise Refusal("No objects were moved: none of the given ids exist in the document", movedCount=0, notFound=ids, failed=None)
        self.make_layer(path)
        return self.on_ids(a, lambda i: self.rhino_object(i).update(layer=path), "moved", "movedCount", {"layer": path})

    @reads
    def rhino_scene__layers(self, a):
        return {"success": True, "count": len(self.rhino["layers"]), "layers": [
            {"name": p.split("::")[-1], "fullPath": p, "index": i, "visible": not self.layer_hidden(p),
             "locked": p in self.locked_layers, "color": self.layer_colors.get(p, "#000000"), "objectCount": sum(o["layer"] == p for o in self.rhino["objects"].values())} for i, p in enumerate(self.rhino["layers"])]}

    @reads
    def rhino_scene__layer_create(self, a):
        if a.get("color") and not re.fullmatch(r"#[0-9A-Fa-f]{6}", a["color"]):
            raise Refusal(f"Invalid color: {a['color']}")
        parent = None
        if a.get("parent"):
            try:
                parent = self.layer(a["parent"]) or a["parent"]
            except Refusal as ex:
                raise Refusal(f"parent: {ex}") from ex
        path = f"{parent}::{a['name']}" if parent else a["name"]
        if path in self.rhino["layers"]:
            # As the live host answered: it looks where it would make the layer, under the parent.
            return {"success": True, "created": False, "alreadyExists": True, "name": a["name"], "fullPath": path}
        self.make_layer(path)
        self.layer_colors[path] = a.get("color") or "#000000"
        return {"success": True, "created": True, "name": a["name"], "fullPath": path}

    def layer_hidden(self, path):
        """Hidden, as Rhino reads a layer: its own flag, or a hidden layer above it."""
        parts = path.split("::")
        return any("::".join(parts[:k]) in self.hidden_layers for k in range(1, len(parts) + 1))

    @reads
    def rhino_scene__layer_set(self, a):
        """As the live host answered: a flag already so is alreadySet; Rhino neither hides nor locks the current
        layer, nor shows a layer under a hidden parent, and those are notApplied."""
        given = flag(a, "visible", "locked")
        path = self.layer(a["name"])
        name = path.split("::")[-1]
        parent_hidden = "::" in path and self.layer_hidden(path.rsplit("::", 1)[0])
        modified, already, refused, error, note = [], [], [], None, None
        if a.get("color"):
            if self.layer_colors.get(path, "#000000") == a["color"]:
                already.append("color")
            else:
                self.layer_colors[path] = a["color"]
                modified.append("color")
        for key in ("visible", "locked"):
            if key not in given:
                continue
            now = not self.layer_hidden(path) if key == "visible" else path in self.locked_layers
            if now == given[key]:
                already.append(key)
            elif path == self.rhino["current"] and given[key] == (key == "locked"):
                refused.append(key)
                error = error or (f"Rhino did not apply {key} to layer '{name}': it is the current layer, which Rhino does not "
                                  "hide or lock. Make another layer current first")
            elif key == "visible" and given[key] and parent_hidden:
                refused.append(key)
                error = error or f"Rhino did not apply visible to layer '{name}': its parent layer is hidden. Show the parent first"
            elif key == "visible":
                (self.hidden_layers.discard if given[key] else self.hidden_layers.add)(path)
                modified.append(key)
            else:
                (self.locked_layers.add if given[key] else self.locked_layers.discard)(path)
                modified.append(key)
        if parent_hidden and path not in self.hidden_layers:
            note = "The parent layer is hidden, which hides this one; once the parent is shown, this layer will be visible"
        return {"success": not refused, "error": error, "index": self.rhino["layers"].index(path), "name": name, "fullPath": path,
                "color": self.layer_colors.get(path, "#000000"), "visible": not self.layer_hidden(path), "locked": path in self.locked_layers,
                "modified": modified, "alreadySet": already or None, "notApplied": refused or None, "note": note}

    @reads
    def rhino_scene__layer_delete(self, a):
        removing = flag(a, "deleteObjects").get("deleteObjects", False)
        path = self.layer(a["name"])
        if not path:
            raise Refusal(f"Layer '{a['name']}' not found")
        name = path.split("::")[-1]
        below = [p for p in self.rhino["layers"] if p.startswith(path + "::")]
        moved = [o for o in self.rhino["objects"].values() if o["layer"] == path]
        kept = {"layerDeleted": False, "layerName": name, "childLayersDeleted": None, "objectsDeleted": 0, "objectsMoved": 0,
                "movedToLayer": None, "skipped": None, "note": None}
        # As the live host refused, before anything changes: objects on a layer below, or ones Rhino would not delete.
        full = [(p, sum(o["layer"] == p for o in self.rhino["objects"].values())) for p in below]
        full = [(p, n) for p, n in full if n]
        if full:
            raise Refusal(f"Layer '{name}' was not deleted and nothing was changed: layers below it have objects on them: "
                          + ", ".join(f"'{p}' ({n} object{'' if n == 1 else 's'})" for p, n in full)
                          + ". Delete those layers first, or move or delete their objects", **kept, failed=None)
        if removing:
            why = [f"{o['id']}: its layer is locked" for o in moved] if path in self.locked_layers else \
                [f"{o['id']}: it is {'locked' if o.get('locked') else 'hidden'}" for o in moved if o.get("locked") or not o["visible"]]
            if why:
                raise Refusal(f"Layer '{name}' was not deleted and nothing was changed: Rhino would not delete {len(why)} of the "
                              f"{len(moved)} objects on it (see failed). Unlock and show what is locked or hidden, then repeat the call",
                              **kept, failed=why)
        self.save_rhino()
        target = next(p for p in self.rhino["layers"] if p != path and p not in below)
        for o in moved:
            if removing:
                self.rhino["objects"].pop(o["id"])
            else:
                o["layer"] = target
        for p in below + [path]:
            self.rhino["layers"].remove(p)
            self.locked_layers.discard(p)
            self.hidden_layers.discard(p)
        if self.rhino["current"] in below + [path]:
            self.rhino["current"] = target
        done = {"objectsDeleted": len(moved) if removing else 0, "objectsMoved": 0 if removing else len(moved),
                "movedToLayer": target if moved and not removing else None, "failed": None, "skipped": None, "note": None}
        if "misplaced-skip" in self.faults and moved and not removing:
            # A planted fault: an object is listed as skipped, in the product's shape, on a layer it is not on.
            done.update(objectsMoved=len(moved) - 1, skipped=[f"{moved[-1]['id']}: on layer 'SMK_nowhere'"])
        if below:
            # As the live host answered (a known product difference): Rhino deleted the layer and the ones below it,
            # and the reply says the layer table rejected the delete.
            return {"success": False, "layerDeleted": False, "layerName": name, "childLayersDeleted": below, **done,
                    "error": f"Failed to delete layer '{name}': the layer table rejected the delete."}
        return {"success": True, "layerDeleted": True, "layerName": name, "childLayersDeleted": None, **done, "error": None}

    @reads
    def rhino_scene__place_image(self, a):
        if not pathlib.Path(a["path"]).read_bytes().startswith(b"\x89PNG"):
            raise Refusal(f"File is not a recognized image: {a['path']}. Its first bytes are not those of an image format "
                          "Cordyceps recognises (such as PNG, JPEG, TIFF, BMP, GIF, WebP, HDR, EXR, TGA or PCX). Nothing was changed")
        self.make_layer(self.layer_path(a["layer"]))
        # Rhino gives every picture frame a render material named after the file, and no reply names it.
        stem = pathlib.Path(a["path"]).stem
        name = stem if stem not in self.materials else f"{stem} (1)"
        self.materials[name] = {"id": str(uuid.uuid4()), "name": name, "type": "RenderMaterial"}
        # replace removes the earlier pictures of this name that Rhino lets it: a locked one stays (VRF-042 step 6).
        earlier = [i for i, o in self.rhino["objects"].items() if a.get("name") and o["name"] == a["name"]] \
            if str(a.get("replace")).lower() == "true" else []
        kept = [i for i in earlier if self.rhino["objects"][i].get("locked")]
        for i in earlier:
            if i not in kept:
                self.rhino["objects"].pop(i)
        made = self.draw(a["layer"])
        self.rhino["objects"][made]["name"] = a.get("name")
        note = (f"{len(kept)} of {len(earlier)} earlier objects with this name were not replaced and are still there: Rhino refused, "
                "as it does for objects that are locked, hidden, or on a locked or hidden layer") if kept else None
        return {"success": True, "objectId": made, "layer": a["layer"].split("::")[-1], "replaced": len(earlier) - len(kept),
                "notReplaced": kept or None, "note": note, "warning": None}

    @reads
    def rhino_scene__script(self, a):
        command = a["cmd"]
        current = re.search(r'_Current "(.+)"', command)
        if command == "_Undo" and "no-rhino-undo" not in self.faults:
            self.rhino = self.rhino_undo.pop()
        elif command in ("_Lock", "_Unlock"):
            # Rhino's Lock locks what is selected; Unlock unlocks every locked object.
            for o in self.rhino["objects"].values():
                if command == "_Unlock" or o["selected"]:
                    o["locked"] = command == "_Lock"
        elif command.startswith("_Point"):
            self.draw(self.rhino["current"])
        elif current:
            self.rhino["current"] = current.group(1)
        return {"success": True, "cmd": command}

    @reads
    def rhino_render__modes(self, a):
        return {"success": True, "modes": ["Shaded"]}

    @reads
    def rhino_render__render(self, a):
        if a.get("wait"):
            raise Refusal("View 'Perspective' is not in Raytraced display mode (current: Shaded) — there are no render passes to wait for.")
        return {"success": True, "isRaytraced": False, "displayMode": "Shaded"}

    @reads
    def rhino_render__light_add(self, a):
        angle = a.get("spotAngle", 45)
        if not 0 < angle <= 90:
            raise Refusal(f"Invalid spotAngle: {angle} (must be > 0 and <= 90 degrees)")
        id_ = str(uuid.uuid4())
        # A new light's colour as the live host gave it (#219: Rhino's default is not quite white).
        self.lights[id_] = {"id": id_, "name": a.get("name"), "lightType": a["type"], "intensity": 1.0, "color": "#FFFEFF",
                            **({"spotAngle": angle} if a["type"] == "spot" else {})}
        return {"success": True, "id": id_, "name": a.get("name"), "lightType": a["type"]}

    @reads
    def rhino_render__light_set(self, a):
        if a.get("color", "#").find("#") != 0:
            raise Refusal(f"Invalid color: {a['color']}")
        ids = list(dict.fromkeys(json.loads(a["ids"])))
        missing = [i for i in ids if i not in self.lights]
        # As the live host answered: a property applies only to the light types that have it (a spot's angle).
        wanted = [k for k in ("intensity", "spotAngle", "color") if a.get(k) is not None]
        failed, changed, modified = [], 0, []
        for i in ids:
            if i in missing:
                continue
            apply = [k for k in wanted if k != "spotAngle" or self.lights[i]["lightType"] == "spot"]
            if not apply:
                failed.append(f"{i}: none of the requested properties apply to this light type")
                continue
            for k in apply:
                self.lights[i][k] = a[k]
                modified += [k] if k not in modified else []
            changed += 1
        if failed and not changed:
            error = "No lights were modified: none of the requested properties apply to the matching lights' types (see failed)"
        elif failed:
            error = f"Not every light was modified: none of the requested properties apply to {len(failed)} of {len(ids)} (see failed)"
        else:
            error = (f"Not every light was modified: {len(missing)} of {len(ids)} match no light in the document (see notFound)"
                     if missing else None)
        return {"success": not (missing or failed), **({"error": error} if error else {}), "modifiedCount": changed,
                **({"modified": modified} if changed else {}), "notFound": missing or None, "failed": failed or None}

    def measured(self, a, verb):
        """The ids that exist, refused as the live host refused them when none do."""
        ids = list(dict.fromkeys(json.loads(a["ids"])))
        found = [i for i in ids if i in self.rhino["objects"]]
        missing = [i for i in ids if i not in found]
        return ids, found, missing

    @reads
    def rhino_scene__bbox(self, a):
        ids, found, missing = self.measured(a, "measured")
        if not found:
            raise Refusal("No objects were measured: none of the given ids exist in the document", objectCount=0, notFound=missing,
                          failed=None)
        at = [self.rhino["objects"][i].get("at", (0.0, 0.0, 0.0)) for i in found]
        low, high = [min(p[k] for p in at) for k in range(3)], [max(p[k] for p in at) for k in range(3)]
        xyz = lambda v: dict(zip("xyz", v))  # noqa: E731
        return {"success": not missing, **({"error": f"Not every object was measured: {len(missing)} of {len(ids)} do not exist in "
                                                      "the document (see notFound)"} if missing else {}),
                "objectCount": len(found), "min": xyz(low), "max": xyz(high), "center": xyz([(p + q) / 2 for p, q in zip(low, high)]),
                "size": xyz([q - p for p, q in zip(low, high)]), "notFound": missing or None, "failed": None}

    @reads
    def rhino_render__material_apply(self, a):
        ids, found, missing = self.measured(a, "applied")
        for i in found:
            self.rhino["objects"][i]["material"] = a["material"]
        return {"success": not missing, **({"error": f"The material was not applied to every object: {len(missing)} of {len(ids)} "
                                                      "do not exist in the document (see notFound)"} if missing else {}),
                "total": len(ids), "succeeded": len(found), "material": a["material"], "notFound": missing or None, "failed": None}

    @reads
    def rhino_render__zoom(self, a):
        ids, found, missing = self.measured(a, "fitted")
        if not found:
            raise Refusal("The view was not changed: none of the given ids exist in the document", objectCount=0, notFound=missing,
                          failed=None)
        x, y, z = self.rhino["objects"][found[0]].get("at", (0.0, 0.0, 0.0))
        self.camera = {"location": f"{x + 0.902:.3f},{y - 1.563:.3f},{z + 1.042:.3f}", "target": f"{x:.3f},{y:.3f},{z:.3f}"}
        return {"success": not missing, **({"error": f"The view was not fitted to every object: {len(missing)} of {len(ids)} do not "
                                                      "exist in the document (see notFound)"} if missing else {}),
                "objectCount": len(found), "view": "Perspective", **self.camera, "notFound": missing or None, "failed": None}

    @reads
    def rhino_render__camera(self, a):
        return {"success": True, "view": "Perspective", **getattr(self, "camera", {"location": "0.000,-10.000,5.000",
                                                                                 "target": "0.000,0.000,0.000"}),
                "lens": 50.0, "isPerspective": True}

    @reads
    def rhino_render__ground(self, a):
        flag(a, "groundEnabled", "autoAltitude", "shadowOnly")
        return {"success": True, "enabled": True, "altitude": 0.0, "autoAltitude": True, "shadowOnly": True, "modified": []}

    @reads
    def gh_document__capture_canvas(self, a):
        flag(a, "fit")
        raise LookupError("the fake writes no canvas capture")

    @reads
    def rhino_render__light_list(self, a):
        return {"success": True, "count": len(self.lights), "lights": list(self.lights.values())}

    @reads
    def rhino_render__light_delete(self, a):
        ids = list(dict.fromkeys(json.loads(a["ids"])))
        gone = [i for i in ids if self.lights.pop(i, None)]
        if not gone:
            raise Refusal("No lights were deleted: none of the given ids match lights in the document", deletedCount=0,
                          notFound=ids, failed=None)
        return {"success": gone == ids, "deletedCount": len(gone), "notFound": [i for i in ids if i not in gone] or None, "failed": None}

    @reads
    def rhino_render__material_create(self, a):
        for key in ("color", "emission"):
            if a.get(key) and not re.fullmatch(r"#[0-9A-Fa-f]{6}", a[key]):
                raise Refusal(f"Invalid color: {a[key]}" + (" (emission)" if key == "emission" else ""))
        made = {"id": str(uuid.uuid4()), "name": a["name"], "type": "RenderMaterial", "baseColor": (a.get("color") or "#FFFFFF").upper(),
                "metallic": a.get("metallic", 0.0), "roughness": a.get("roughness", 0.5)}
        self.materials[a["name"]] = made
        return {"success": True, "created": True, "id": made["id"], "name": a["name"], "color": made["baseColor"],
                "roughness": made["roughness"], "metallic": made["metallic"], "notApplied": None, "note": None}

    @reads
    def rhino_render__material_instantiate(self, a):
        if a.get("color") and not re.fullmatch(r"#[0-9A-Fa-f]{6}", a["color"]):
            raise Refusal(f"Invalid color: {a['color']}")
        made = {"id": str(uuid.uuid4()), "name": a["name"], "type": "RenderMaterial", "baseColor": (a.get("color") or "#FFFFFF").upper()}
        self.materials[a["name"]] = made
        return {"success": True, "created": True, "id": made["id"], "name": a["name"], "type": a["type"],
                "typeGuid": str(uuid.uuid5(uuid.NAMESPACE_OID, a["type"])), "notApplied": None, "note": None}

    @reads
    def rhino_render__material_list(self, a):
        return {"success": True, "materials": list(self.materials.values())}

    @reads
    def rhino_render__material_delete(self, a):
        self.materials.pop(a["name"], None)
        return {"success": True}

    # ---- a person's hands ----

    def undo(self):
        with self.ui:
            self.redo_stack.append(copy.deepcopy((self.objects, self.groups)))
            self.objects, self.groups = self.undo_stack.pop()
            self.solve_now()

    def redo(self):
        with self.ui:
            self.undo_stack.append(copy.deepcopy((self.objects, self.groups)))
            self.objects, self.groups = self.redo_stack.pop()
            self.solve_now()

    def close(self):
        """What closing the definition does: the call in progress gets no reply, and later ones are refused."""
        self.drop_next_reply = True
        self.server.shutdown()
        self.server.server_close()

    def group_by_hand(self):
        with self.ui:
            g = {"id": str(uuid.uuid4()), "name": "Group", "color": None, "members": list(self.objects)}
            self.groups[g["id"]] = g


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *_):
        pass

    def reply(self, body, status=200):
        data = json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        fake = self.server.fake
        self.reply({"status": "ok", "server": "Cordyceps MCP", "commandCount": fake.commands} if self.path == "/health" else {},
                   200 if self.path == "/health" else 405)

    def do_POST(self):
        fake = self.server.fake
        body = self.rfile.read(int(self.headers["Content-Length"]))
        try:
            message = json.loads(body)
        except ValueError:
            # As the live host answered a body that is not JSON (VRF-043 step 1): 400, and a log line naming the port.
            fake.log.append({"time": "", "level": "ERROR", "message": f"Malformed request (port {self.server.server_address[1]}): "
                             f"The request body is not valid JSON: {body[:40]!r}"})
            self.send_response(400)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return None
        method, params, answer = message["method"], message.get("params") or {}, {"jsonrpc": "2.0", "id": message["id"]}
        if not any(t in self.headers.get("Accept", "") for t in ("application/json", "*/*", "application/*")):
            return self.reply({}, 406)
        try:
            if method == "initialize":
                answer["result"] = {"protocolVersion": "2025-06-18", "serverInfo": {"name": "Cordyceps", "version": "9.9.9+build20260101000000"}}
            elif method == "resources/read":
                known = guides().get(params["uri"])
                text = known[0].read_text(encoding="utf-8") if known else "# docs"
                answer["result"] = {"contents": [{"uri": params["uri"], "mimeType": "text/markdown", "text": text}]}
            elif method == "resources/list":
                answer["result"] = {"resources": [{"uri": u, "name": u, "description": d, "mimeType": "text/markdown"}
                                                  for u, (_, d) in guides().items()]}
            elif method == "tools/list":
                answer["result"] = {"tools": [{"name": name} for name in sorted(fake.contract)]}
            elif method == "prompts/list":
                answer["result"] = {"prompts": [{"name": n, "arguments": [{"name": k} for k in ks]} for n, ks in PROMPTS.items()]}
            elif method == "prompts/get":
                if params["name"] not in PROMPTS:
                    raise LookupError(f"Template '{params['name']}' not found.")
                given = params.get("arguments") or {}
                text = f"# {params['name']}\n\n" + "\n".join(f"{k}: {given.get(k, '[' + k + ']')}" for k in PROMPTS[params["name"]])
                answer["result"] = {"description": params["name"], "messages": [{"role": "user", "content": {"type": "text", "text": text}}]}
            elif method == "tools/call":
                result = fake.handle(params["name"], params.get("arguments") or {})
                answer["result"] = {"content": [{"type": "text", "text": json.dumps(result)}], "isError": result.get("success") is False}
            else:
                raise LookupError(f"Method not found: {method}")
        except LookupError as ex:
            answer["error"] = {"code": -32603, "message": f"{type(ex).__name__}: {ex}"}
        if fake.drop_next_reply:
            fake.drop_next_reply = False
            self.close_connection = True
            self.connection.close()
            return None
        return self.reply(answer)


class Server(http.server.ThreadingHTTPServer):
    daemon_threads = True
    request_queue_size = 64

    def handle_error(self, request, client_address):
        """A connection dropped on purpose ends in a write error that is not worth a traceback."""


def start(fake):
    """Serve `fake` on a port the system picks, never the bridge's own; returns the server."""
    server = Server(("127.0.0.1", 0), Handler)
    server.fake, fake.server = fake, server
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server
