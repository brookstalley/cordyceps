using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Cordyceps.Core.Naming;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json;
using Rhino;

namespace Cordyceps.Tools
{
    /// <summary>
    /// Canvas tool - component operations, value adjustments, and group management
    /// </summary>
    [McpServerToolType]
    public partial class GhCanvasTool
    {
        private readonly GrasshopperContext _context;

        private const string GroupIdTip = "'id' names the group: its exact name (case-sensitive), its GUID, or an 8+ hex GUID prefix. A name two groups share acts on nothing and lists both ids";
        private const string InvalidColorTip = "A 'color' that does not parse (hex #RRGGBB, R,G,B, or a color name) is refused with 'Invalid color: …' and nothing is changed; an omitted 'color' sets no color";
        private const string MembersTip ="Every entry of 'ids' is an object (GUID, 8+ hex GUID prefix, or unique nickname; a group by its id). If any entry does not resolve, the call fails naming it and nothing is changed; a repeated object is acted on once, with a note";

        private static readonly UnifiedToolInfo ToolInfo = new UnifiedToolInfo
        {
            ToolName = "gh_canvas",
            Description = "Component operations on the Grasshopper canvas",
            Actions = new Dictionary<string, ActionInfo>
            {
                ["batch"] = new ActionInfo
                {
                    Name = "batch",
                    Description = "Several edits in one call and one undo step, all or nothing: add, set, connect, move, group_create",
                    Required = new[] { "steps" },
                    Optional = new[] { "timeout" },
                    Example = "action='batch', steps='[{\"action\":\"add\",\"type\":\"Number Slider\",\"x\":0,\"y\":0,\"max\":10,\"value\":4,\"ref\":\"r\"},{\"action\":\"add\",\"type\":\"Curve/Circle\",\"x\":250,\"y\":0,\"ref\":\"c\"},{\"action\":\"connect\",\"from\":\"r\",\"to\":\"c.Radius\"},{\"action\":\"group_create\",\"name\":\"Ring\",\"ids\":[\"r\",\"c\"]}]'",
                    Tips = new[]
                    {
                        "Every step is checked before anything changes. If any cannot be done, nothing is: failed lists the faults found, each as {step, action, argument, error, code, candidates}, and notChecked the steps that use an object a failed step would have created, with dependsOn. Correct them and send the whole batch again. There can be more faults than are listed: one fault in a step can hide another in it, and a refused wire can hide a loop that a later wire would close",
                        "Steps run in order, and each is checked as if the ones before it were done. step counts from 0",
                        "A step takes the arguments of the single action, with the same checks and reply: add {type, x, y, nickname, min, max, value, decimals, ref}, set {id, value}, move {id, x, y}, group_create {name, ids, color, ref}. connect takes {from, to}. An argument the step does not have is refused. Scripts, deletes and everything else are their own calls",
                        "ref names a new object for the later steps of this call: 1-64 letters, digits, '_' or '-'. Use it wherever an object is named. Refs are not kept between calls: results gives each new object's id, for later calls",
                        "from and to are 'OBJECT.PORT': the object's ref, id or nickname, then the port's exact name, nickname or 0-based index. 'OBJECT' alone means its first port. The text splits at its last dot; if a nickname with a dot makes it fit two ways it is refused, so use the id. Give a port whose own name has a dot by index",
                        "A name that is both a ref and another object's nickname is refused as ambiguous_name. A candidate that this batch creates has id null, and its step and ref instead",
                        "Limits: 200 steps, 200000 characters of steps, 200 ids in one group_create",
                        "The reply's results has one entry per step: step, action, ref and what the single action replies",
                        "The canvas is solved once, after the last step. The call does not wait for it (solve.state is scheduled) unless you pass timeout (1-300 seconds); solve then says how it ended. success speaks for the edits alone: with a solve that did not complete it is still true",
                        "A few things show only while the steps are applied: Grasshopper refusing an object, an object changing its ports as it is added, or a plugin throwing. The whole batch is then rolled back (rolledBack: true) and failed names the step"
                    }
                },
                ["add"] = new ActionInfo
                {
                    Name = "add",
                    Description = "Add a component to the canvas",
                    Required = new[] { "type", "x", "y" },
                    Optional = new[] { "nickname", "min", "max", "value", "decimals" },
                    Example = "action='add', type='Curve/Circle', x=200, y=100",
                    Tips = new[] {
                        "type must name exactly one installed type: its exact name (case ignored), 'Category/Name', 'Category/Subcategory/Name', 'Name (Category)', or a GUID. Partial names are never matched.",
                        "Many names exist as both a component and a parameter (e.g. 'Circle', 'Line'): plain 'Circle' is ambiguous, so write 'Curve/Circle' (component) or 'Params/Circle' (parameter).",
                        "A deprecated type is used only when it is the only one with that name; the response then carries deprecated=true and a warning naming any replacement.",
                        "Shorthands are exact whole-name aliases: python, c#, slider, plane (XY Plane), filter (Stream Filter), and pt, crv, ln, circ, rect, cube, num, int, bool, str, which create the parameter (ln = 'Params/Line', circ = 'Params/Circle', rect = 'Params/Rectangle'). 'Panel', 'Number Slider', 'C# Script', 'Python 3 Script' and 'Stream Filter' always mean the built-in Grasshopper type.",
                        "'Python 3 Script' (and python, 'python script', ghpython) creates the dedicated Python 3 Script component (GUID 719467e6-7cf5-4848-99b0-c5dd57e5442c), which runs a plain Python body with no '#!' line. Rhino's unified 'Script' component, which has no language until its code starts with '#! python 3' or '// #! csharp', is 'Maths/Script'.",
                        "Nothing is created unless the name resolves. An ambiguous name returns code='ambiguous_name' with every match and a 'use' spelling for each; an unknown name returns code='unknown_type' with 'suggestions' (each with a 'use' spelling). Retry with one of those, or browse with action='search'.",
                        "A GUID is always exact.",
                        "Adding a slider: pass min/max/value/decimals to configure it in one call (e.g. type='slider', min=0, max=100, value=50, decimals=2). For any other type they are refused (code unused_argument): give a panel, toggle or value list its value with action='set' afterwards.",
                        "value must lie within the range the call leaves the slider with: the min/max you pass, else the new slider's default 0-1. Outside it the call is refused ('Value V out of range [min, max]') and nothing is added. Same slider config as action='config'.",
                        "Adding a slider with a value replies value, the number the slider holds. A slider rounds to its decimals; when that changes the number, the reply adds requested (what you sent) and note.",
                        "A slider value that doesn't parse as a number is an error — the component is NOT added (parity with action='config').",
                        "Also refused before anything is added: decimals outside 0-8, a min, max or value that is not finite or beyond ±7.92E+28, and min greater than max. A lone min or max is checked against the new slider's default 0-1 range, so pass both to move the range; min equal to max is allowed.",
                        "Leave 'nickname' unset during normal building — renamed components are hard to find on the canvas. Annotate with labeled groups (group_create) instead and track the returned id.",
                        "One undo step: Ctrl+Z removes the object. A failure after the object is placed rolls the call back, so nothing is left on the canvas."
                    }
                },
                ["delete"] = new ActionInfo
                {
                    Name = "delete",
                    Description = "Remove component(s) from the canvas",
                    Required = new string[0],
                    Optional = new[] { "id", "ids" },
                    NotUsed = new[] { UnusedWhen.Given("ids", "id") },
                    Example = "action='delete', id='abc-123' OR action='delete', ids='[\"a\",\"b\"]'",
                    Tips = new[] {
                        "Use 'id' for single, 'ids' (JSON array) for bulk",
                        "Each id may be a GUID, an 8+ hex GUID prefix, or a unique nickname you set. Every id is resolved before anything is deleted",
                        "A default nickname (the one every new object of the type gets, like 'Circle') never selects what delete removes, even when only one object has it: the error prints the id to pass, or rename the object first (action='rename') and pass the new name",
                        "A name that fits two objects, a default nickname, an id that fits nothing, or an object that does not report itself as in this document (its removal cannot be recorded for undo), deletes nothing for that entry (an ambiguous name's error lists the candidates by id); the other entries are still deleted (per-id results)",
                        "While some object's nickname cannot be read (it throws), no nickname selects what delete removes, because that object may carry it too: pass the id the error prints. A GUID or a prefix only one object has always works",
                        "A repeated object is deleted once; the later entry carries note 'same object as entry i'",
                        "Everything one call deletes is one undo step: Ctrl+Z brings back the objects and every wire, upstream and downstream. One solve is scheduled for the whole call",
                        "Deleting a Relay drops its wires; unlike Grasshopper's own Delete, it does not reconnect the relay's source to its targets"
                    }
                },
                ["move"] = new ActionInfo
                {
                    Name = "move",
                    Description = "Move component(s) to new position(s)",
                    Required = new string[0],
                    Optional = new[] { "id", "x", "y", "moves" },
                    NotUsed = new[] { UnusedWhen.Given("moves", "id", "x", "y") },
                    Example = "action='move', id='abc', x=100, y=200",
                    Tips = new[] {
                        "Use id/x/y for single, 'moves' JSON array for bulk",
                        "A group is refused (code wrong_kind): it has no position of its own. action='group_move' moves its members by an offset",
                        "Each id may be a GUID, an 8+ hex GUID prefix, or a unique nickname; every entry is resolved before anything moves, and failures are per-entry",
                        "The entries that move are one undo step. An object already at its target is reported as moved but records nothing; an object with no canvas attributes fails its entry. A call that moves nothing returns no undo",
                        "One object that moves answers with its own {success, id, x, y}. A call that fails for one object (id/x/y, or a single entry in moves) has error, and code when a name was refused, at the top of the reply, as delete has; the same fields are in results[0], and total, succeeded and failed are there too. Several entries answer with one result each"
                    }
                },
                ["rename"] = new ActionInfo
                {
                    Name = "rename",
                    Description = "Change a component's nickname (display name)",
                    Required = new[] { "id", "nickname" },
                    Example = "action='rename', id='abc-123', nickname='MyCircle'",
                    Tips = new[]
                    {
                        "Avoid renaming components as part of normal building — renamed components are hard to find on the canvas and it is not the Grasshopper convention. Annotate with labeled groups (group_create), panels, or scribbles instead; only rename when the user explicitly asks for it",
                        "Renaming to the current nickname records nothing and returns no undo"
                    }
                },
                ["find"] = new ActionInfo
                {
                    Name = "find",
                    Description = "Find component(s) by nickname",
                    Required = new[] { "nickname" },
                    Optional = new[] { "exact" },
                    Example = "action='find', nickname='Circle'",
                    Tips = new[] { "Matches default nicknames too (e.g. 'Circle', 'Slider') — no need to rename components to make them findable; prefer tracking the id returned from add", "unread appears only when some objects threw while being read, and names them: one whose nickname threw is not among the matches but may carry it, and a match has null for what it did not give. It also names objects that were not searched because the document holds them but does not show them, which an undo can leave behind", "Cordyceps's own component, the objects wired to it and the groups that list any of them are never searched, and the reply does not mention them" }
                },
                ["search"] = new ActionInfo
                {
                    Name = "search",
                    Description = "Search available component types (not on canvas)",
                    Required = new[] { "query" },
                    Optional = new[] { "type", "category", "limit" },
                    Aliases = new Dictionary<string, string> { ["type"] = "query" },
                    Example = "action='search', query='circle', category='Curve'",
                    Tips = new[] { "'type' is accepted as an alias for 'query'" }
                },
                ["list"] = new ActionInfo
                {
                    Name = "list",
                    Description = "List components currently on the canvas",
                    Optional = new[] { "category", "typeFilter", "type", "group" },
                    Aliases = new Dictionary<string, string> { ["type"] = "typeFilter" },
                    Example = "action='list' OR action='list', category='Curve' OR action='list', typeFilter='Number Slider'",
                    Tips = new[] { "group= takes the group's exact name (case-sensitive, never a substring), its GUID, or an 8+ hex GUID prefix; a name two groups share is an error listing both ids", "An object that threw while being read is listed with null for what it did not give, and named in unread, which appears only then. When what a category or typeFilter compares is what it did not give, it is listed whatever the filter. unread also names objects that are not listed because the document holds them but does not show them, which an undo can leave behind", "Cordyceps's own component, the objects wired to it and the groups that list any of them are never listed, and the reply does not mention them", "category= compares the category the reply prints, ignoring case", "'type' is accepted as an alias for 'typeFilter'" }
                },
                // A method call, not a static field: static initialisers in different partial
                // files have no defined order, so a field there could still be null here.
                ["outline"] = OutlineActionInfo(),
                ["info"] = new ActionInfo
                {
                    Name = "info",
                    Description = "Get detailed info about a component",
                    Required = new[] { "id" },
                    Example = "action='info', id='abc-123'",
                    Tips = new[] { "Each param's modifiers hold mapping, simplify and reverse, and expression where the param's type can have one ('' when it has none). An Expression component's own formula is read with action='get'" }
                },
                ["bounds"] = new ActionInfo
                {
                    Name = "bounds",
                    Description = "Get component bounding box and dimensions",
                    Required = new[] { "id" },
                    Example = "action='bounds', id='abc-123'"
                },
                ["validate"] = new ActionInfo
                {
                    Name = "validate",
                    Description = "Check canvas for overlaps and spacing issues",
                    Example = "action='validate'",
                    Tips = new[] { "unread appears only when some objects threw when asked for their bounds, or for a name this reply prints, and names them. One whose bounds threw was not compared; then isClean is null, not true, unless another overlap was found. null means not known, which is not the same as clean" }
                },
                ["constant"] = new ActionInfo
                {
                    Name = "constant",
                    Description = "Add a pre-configured constant panel",
                    Required = new[] { "value", "x", "y" },
                    Optional = new[] { "nickname" },
                    Example = "action='constant', value='3.14159', x=50, y=100",
                    Tips = new[] { "One undo step: Ctrl+Z removes the panel. A failure after the panel is placed rolls the call back, so nothing is left on the canvas" }
                },
                ["bake"] = new ActionInfo
                {
                    Name = "bake",
                    Description = "Bake component geometry to Rhino document",
                    Required = new[] { "id" },
                    Optional = new[] { "layer", "name" },
                    Example = "action='bake', id='abc-123', layer='Baked'",
                    Tips = new[] {
                        "Creates permanent Rhino objects from component output",
                        "Specify layer to organize baked geometry: a full path 'Parent::Child', or a short name only one layer has. A short name several layers share is refused with their full paths. A path no layer has is created, one layer for each 'Parent::Child' segment that is missing, and only when something is baked onto it. Without layer, objects go on the document's current layer. The reply's layer is the full path of the one used, or null when a new layer was named and nothing was baked, except that when Rhino would not delete a layer made for the bake, layer names the deepest one that stayed",
                        "All baked objects land in one undo record — a single Ctrl-Z in Rhino removes the whole bake",
                        "Every item of every output is tried. The reply has bakedCount, objectIds and itemCount (how many items the outputs held); an item that was not baked is listed in skipped as {output, index, type, reason} (index is its 0-based position among that output's items, nulls not counted), and note counts them. At most 50 are listed",
                        "success is false, with an error, when the outputs held items and none was baked: they are not geometry (numbers, text, vectors), the geometry is not valid, or Rhino refused to add it. If some were baked, success is true: read skipped to see what was left out. An empty component bakes nothing and succeeds with itemCount 0 and a note"
                    }
                },
                ["zoom"] = new ActionInfo
                {
                    Name = "zoom",
                    Description = "Zoom canvas to fit all components or a specific component",
                    Optional = new[] { "id", "padding" },
                    Example = "action='zoom' OR action='zoom', id='abc-123', padding=100",
                    Tips = new[] { "No id = zoom to fit all components", "padding adds margin around content (default 50)", "An object that threw when asked for its position does not stop the zoom: unread names it, and the view may leave it out" }
                },
                ["view"] = new ActionInfo
                {
                    Name = "view",
                    Description = "Get or set canvas view (center point and zoom level)",
                    Optional = new[] { "centerX", "centerY", "zoom" },
                    Example = "action='view' OR action='view', centerX=300, centerY=200, zoom=1.0",
                    Tips = new[] { "No params = get current view", "zoom: 1.0=100%, 0.5=50%, 2.0=200%" }
                },
                ["help"] = new ActionInfo
                {
                    Name = "help",
                    Description = "Show this help information"
                },
                // Value adjustment actions (from gh_adjust)
                ["get"] = new ActionInfo
                {
                    Name = "get",
                    Description = "Read current value(s) from a component",
                    Required = new[] { "id" },
                    Example = "action='get', id='abc-123'",
                    Tips = new[] {
                        "valueType is slider, panel, toggle, value_list or expression; it is unknown, with a null value, for anything else",
                        "For an Expression component, value is its formula, e.g. '-x*2'. One typed in Grasshopper's editor can hold display symbols such as ≤ for <=; set accepts them as they are",
                        "For a slider that has its own expression, value is that expression's result, which is what it outputs; expression is the formula and sliderValue the number it is set to (its x, which set and config change). Read, set or clear the formula with action='modifier'"
                    }
                },
                ["set"] = new ActionInfo
                {
                    Name = "set",
                    Description = "Set value on a component (slider, panel, toggle, value list, Expression component)",
                    Required = new[] { "id", "value" },
                    Example = "action='set', id='abc-123', value='42'",
                    Tips = new[] {
                        "For sliders, value must be a finite number within the slider's range. The reply's value is what the slider holds: it rounds to its decimals (to a whole, even or odd number if that is its slider type), and when that changes the number the reply adds requested (what you sent) and note",
                        "For toggles, value is true/false, 1/0 or yes/no (case-insensitive); anything else is an error, never read as false",
                        "For value lists, value is an item's name or value (case ignored); that item becomes the only one selected",
                        "For an Expression component, value is its formula, e.g. value='-x*2', stored as given and read back in the reply. It is parsed when solved, so check gh_inspect(action='status') for a formula that does not parse. Its variables are the component's input names (x, y; add more with action='zoomable'), and '' leaves it with no formula and no output",
                        "A value equal to the current one, or that a slider rounds to it, records nothing and returns no undo"
                    }
                },
                ["config"] = new ActionInfo
                {
                    Name = "config",
                    Description = "Configure input component constraints",
                    Required = new[] { "id" },
                    Optional = new[] { "min", "max", "value", "decimals", "items" },
                    Example = "action='config', id='abc', min=0, max=100, value=50",
                    Tips = new[] {
                        "min, max, value and decimals configure a slider, items a value list; either given for the other kind is refused (code unused_argument)",
                        "For value lists, items is required: items='[{\"name\":\"A\",\"value\":\"0\"}]'. It must be a non-empty array of objects with only the keys name and value (a missing one defaults to 'Item' / '0'); one bad item refuses the whole list before the list is touched",
                        "A value list keeps its selection by item name where that item still exists; otherwise item 0 is selected",
                        "Refused before anything is applied: a non-numeric 'value' or one outside the range the call leaves the slider with ('Value V out of range [min, max]', parity with action='set'), decimals outside 0-8, a min, max or value that is not finite or beyond ±7.92E+28, and min greater than max. A lone min or max is checked against the slider's current other bound, so pass both to move the range; min equal to max is allowed",
                        "The reply reads min, max, value and decimals back from the slider, which fits them to each other: with decimals=0 a max of 9.6 becomes 10, and a value outside a new range moves to its nearest bound. When the slider holds a different number from the value you passed (it rounds to its decimals, or to a whole, even or odd number if that is its slider type), the reply adds requested and note. For a slider that has its own expression, value is its result, and the reply adds expression and sliderValue, as get does",
                        "Settings equal to the current ones, or that the slider rounds to them, record nothing; a call that changes nothing returns no undo"
                    }
                },
                ["preview"] = new ActionInfo
                {
                    Name = "preview",
                    Description = "Set component preview visibility",
                    Required = new[] { "enabled" },
                    Optional = new[] { "id", "ids" },
                    NotUsed = new[] { UnusedWhen.Given("ids", "id") },
                    Example = "action='preview', id='abc', enabled=false",
                    Tips = new[] {
                        "Returns per-id results with changedCount/failedCount; unresolvable ids or components without preview support are per-id failures and overall success is false",
                        "One id that fails answers with its own error, and code when a name was refused, at the top of the reply (the same fields are in results[0]); with several ids error counts the failures",
                        "enabled accepts true/false, 1/0, yes/no (case-insensitive); anything else is a validation error",
                        "The ids that change are one undo step. An id already in the requested state counts in changedCount but records nothing"
                    }
                },
                ["enable"] = new ActionInfo
                {
                    Name = "enable",
                    Description = "Enable or disable component computation",
                    Required = new[] { "enabled" },
                    Optional = new[] { "id", "ids" },
                    NotUsed = new[] { UnusedWhen.Given("ids", "id") },
                    Example = "action='enable', id='abc', enabled=false",
                    Tips = new[] {
                        "Returns per-id results with changedCount/failedCount; unresolvable ids or components that can't be locked are per-id failures and overall success is false",
                        "One id that fails answers with its own error, and code when a name was refused, at the top of the reply (the same fields are in results[0]); with several ids error counts the failures",
                        "enabled accepts true/false, 1/0, yes/no (case-insensitive); anything else is a validation error",
                        "The ids that change are one undo step. An id already in the requested state counts in changedCount but records nothing"
                    }
                },
                // Group actions (from gh_group)
                ["group_create"] = new ActionInfo
                {
                    Name = "group_create",
                    Description = "Create a visual group",
                    Required = new[] { "name" },
                    Optional = new[] { "ids", "color" },
                    Example = "action='group_create', name='Inputs', ids='[\"a\",\"b\"]', color='#FF6B6B'",
                    Tips = new[] { "Malformed 'ids' JSON is rejected with an error — no group is created", MembersTip, InvalidColorTip }
                },
                ["group_delete"] = new ActionInfo
                {
                    Name = "group_delete",
                    Description = "Delete a visual group (components remain)",
                    Required = new[] { "id" },
                    Example = "action='group_delete', id='abc-123'",
                    Tips = new[] { GroupIdTip, "The default group name 'Group' never selects what group_delete removes, even when only one group has it: the error prints the id to pass, or rename the group first (action='group_rename') and pass the new name", "A group that does not report itself as in this document is refused: its removal cannot be recorded for undo" }
                },
                ["group_add"] = new ActionInfo
                {
                    Name = "group_add",
                    Description = "Add components to a group",
                    Required = new[] { "ids" },
                    Optional = new[] { "id", "name", "color" },
                    NotUsed = new[] { UnusedWhen.Given("id", "name") },
                    Example = "action='group_add', ids='[\"a\",\"b\"]', name='MyGroup'",
                    Tips = new[] { "If 'id' is provided it must resolve to an existing group (error otherwise); omit 'id' to create a new group", GroupIdTip, MembersTip, InvalidColorTip, "Ids already in the group are reported as added. A call where every id is already a member and no new color is given changes nothing and returns no undo" }
                },
                ["group_remove"] = new ActionInfo
                {
                    Name = "group_remove",
                    Description = "Remove components from a group",
                    Required = new[] { "id", "ids" },
                    Example = "action='group_remove', id='group-id', ids='[\"comp-a\"]'",
                    Tips = new[] { GroupIdTip, MembersTip, "An entry that resolves but is not in the group is listed in 'notMembers'. A call where no entry is a member changes nothing and returns no undo", "A member whose object is no longer on the canvas (group_move names it in notMoved) is removed by its full GUID, not by a prefix or a name. The reply lists it in notOnCanvas as well as removedIds; undoing the delete then no longer puts the object back in the group." }
                },
                ["group_list"] = new ActionInfo
                {
                    Name = "group_list",
                    Description = "List all groups on canvas",
                    Example = "action='group_list'",
                    Tips = new[] { "memberIds is every id the group lists, and memberCount counts them. Grasshopper keeps a deleted object's id in its group, so undoing the delete restores the membership; such ids are also in the group's notOnCanvas (absent when there are none). group_remove takes one out by its full GUID", "bounds is null for a group with a member that threw when asked for its own, and unread names those groups. unread also names groups that are not listed because the document holds them but does not show them, which an undo can leave behind. It is absent when there are neither" }
                },
                ["group_rename"] = new ActionInfo
                {
                    Name = "group_rename",
                    Description = "Rename a group",
                    Required = new[] { "id", "name" },
                    Example = "action='group_rename', id='abc-123', name='NewName'",
                    Tips = new[] { GroupIdTip }
                },
                ["group_color"] = new ActionInfo
                {
                    Name = "group_color",
                    Description = "Set group color",
                    Required = new[] { "id", "color" },
                    Example = "action='group_color', id='abc', color='#4ECDC4'",
                    Tips = new[] { GroupIdTip }
                },
                ["group_move"] = new ActionInfo
                {
                    Name = "group_move",
                    Description = "Move every object in a group by an offset, those in nested groups included",
                    Required = new[] { "id", "dx", "dy" },
                    Example = "action='group_move', id='abc', dx=100, dy=50",
                    Tips = new[] { GroupIdTip, "movedCount counts the objects moved, each once, those inside nested groups included; nestedGroups lists the ids of those groups (absent when there are none). Any id left behind is named in notMoved, except Cordyceps's own objects, which are never moved and are not mentioned. notMoved is [{id, error}], and says when a nested group is the one listing it. One no longer on the canvas (Grasshopper keeps a deleted object's id in its group) leaves success true. One that is on the canvas but has no canvas attributes makes success false, with failedCount: the other members still move, as one undo step, so do not repeat the call", "dx=0 and dy=0 moves nothing and returns no undo, with the same movedCount, notMoved, offset and bounds" }
                },
                ["zoomable"] = new ActionInfo
                {
                    Name = "zoomable",
                    Description = "Manage zoomable/variable parameters on components",
                    Required = new[] { "id" },
                    Optional = new[] { "side", "operation", "count", "index" },
                    NotUsed = new[] { UnusedWhen.IsNot("operation", "set_count", "count"), UnusedWhen.Is("operation", "set_count", "index") },
                    Example = "action='zoomable', id='abc', side='input', operation='add'",
                    Tips = new[] {
                        "side: 'input' or 'output' (default: 'input')",
                        "operation: 'add' (the default), 'remove', 'set_count'",
                        "count: target number for 'set_count'",
                        "index: specific position for 'add'/'remove'",
                        "remove, and a set_count below the current count, cut the wires on the ports they remove, so they never select the component by a default nickname (one every new object of the type gets, like 'Merge'), even a unique one: pass the id the error prints. add and a growing set_count accept it",
                        "On a C# or Python script component the program is compiled against its ports, so a reshape rebuilds it before the call returns and the reply carries rebuilt/rebuildSkipped/rebuildFailed and verified/verificationSkipped, meaning exactly what they do for gh_script(action='configure'). Other components (Merge, Entwine, Gate) have no program and get no rebuild fields",
                        "One undo step: Ctrl+Z restores the ports, their wires and, on a script component, its source",
                        "A set_count the component cannot finish (it refuses a port partway) rolls back: success=false, rolledBack=true, and the component is unchanged. A finished set_count replies targetCount, actualCount, added and removed, with errors=null. A set_count already at its count returns no undo"
                    }
                },
                ["modifier"] = new ActionInfo
                {
                    Name = "modifier",
                    Description = "Read or set a parameter's data modifiers (flatten/graft, simplify, reverse) and its expression",
                    Required = new[] { "id" },
                    Optional = new[] { "side", "param", "mapping", "simplify", "reverse", "expression" },
                    Example = "action='modifier', id='abc', side='input', param='P', mapping='graft'",
                    Tips = new[] {
                        "Omit mapping/simplify/reverse/expression to READ the current state; each one you pass is applied, the rest are left unchanged",
                        "mapping: 'none', 'flatten', or 'graft' (Grasshopper's DataMapping)",
                        "simplify/reverse: true or false",
                        "expression: a formula of x applied to each value of the param, e.g. expression='x*2' (Grasshopper's right-click Expression). Unlike the other three, '' is not 'omitted': it clears the expression. Only " + DataModifiers.ExpressionTypes + " params have one; on any other type a formula is refused and '' does nothing, and its reported modifiers have no expression field. It is parsed when solved: check gh_inspect(action='status')",
                        "An Expression component's own formula is not a modifier: read and set it with action='get' and action='set'",
                        "param: the port's exact name or nickname (case ignored only when that leaves one match), or its 0-based index; not needed for a free-floating parameter. Partial names are refused with suggestions.",
                        "side: 'input' or 'output' (default: 'input')",
                        "Clear everything with mapping='none', simplify=false, reverse=false, and expression=''",
                        "action='info' reports the same modifiers for every param of a component",
                        "A write that changes something is one undo step; a read, or a write whose values are already set, records nothing and returns no undo"
                    }
                }
            },
            Notes = new[]
            {
                "Disable solver before bulk operations: gh_document(action='solver', enabled=false)",
                "Recommended spacing: 150px horizontal, 70px vertical between components",
                "Use action='zoom' before capturing to ensure all components are visible",
                "Groups are visual containers - deleting a group doesn't delete its components. Each group action is one undo step; Ctrl+Z restores membership, name, colour and member positions",
                "Ids: an object is named by its GUID, an 8+ hex GUID prefix, or its unique nickname (exact, case-sensitive); a group action's 'id' takes the group's name or id. Nothing is guessed: a name that fits two things acts on nothing and lists their ids, and a near miss gets a 'Did you mean'",
                LookupError.HelpNote + " With several ids they are on each failed entry; a list that must resolve whole answers code 'unresolved_ids' with 'unresolved' [{index, id, error, code, candidates}]",
                "Undo: every call that changes the canvas is one Grasshopper undo step, so a human's Ctrl+Z reverts the whole call. The reply's undo field names the step ('Cordyceps: gh_canvas <action>') and is absent when nothing changed. bake is a Rhino undo record instead; zoom and view change only the view. Agents restore state with gh_document snapshot/revert",
                "A call that fails partway rolls back: success=false, error, rolledBack=true, and the canvas is as it was. rolledBack=false with rollbackFailures means some changes could not be undone: check the canvas, because Ctrl+Z does not cover that call",
                "Per-id actions (delete, move, preview, enable): an id refused at validation is reported in results and never touched, and the rest are one undo step. An unexpected failure while applying rolls the whole call back instead. A call that names one object and fails has its error, and code when a name was refused, at the top of the reply as well as in results[0]",
                "A success can carry warning: the edit was made, but a step after it (restoring the solver, scheduling the solve) failed. Check gh_document(action='info'), then gh_document(action='recompute'). solve appears only when the solve the edit asked for was refused (solver_disabled while you have the solver off is expected); it never fails the edit. See gh://docs/common-errors"
            }
        };

        public GhCanvasTool(GrasshopperContext context)
        {
            _context = context;
        }

        [McpServerTool, Description("Component operations. Actions: batch|add|delete|move|rename|find|search|list|outline|info|bounds|validate|constant|bake|zoom|view|get|set|config|preview|enable|group_create|group_delete|group_add|group_remove|group_list|group_rename|group_color|group_move|zoomable|modifier|help")]
        public string GhCanvas(
            [Description("Action to perform")] string action,
            [Description("Component type for 'add' (exact name, 'Category/Name', 'Category/Subcategory/Name', or GUID; never matched partially), search query for 'search', or type filter for 'list'")] string type = null,
            [Description("X position")] double x = double.NaN,
            [Description("Y position")] double y = double.NaN,
            [Description("Object: GUID, 8+ hex GUID prefix, or unique nickname; on group_* actions: a group name or id. delete, group_delete and a zoomable call that removes a port never take a default nickname or the default group name 'Group'")] string id = null,
            [Description("JSON array of objects, each a GUID, 8+ hex GUID prefix, or unique nickname (for delete, not a default nickname)")] string ids = null,
            [Description("JSON array of moves: [{id,x,y},...]; each id is an object: GUID, 8+ hex GUID prefix, or unique nickname")] string moves = null,
            [Description("Nickname for rename/find/add")] string nickname = null,
            [Description("Search query")] string query = null,
            [Description("Category filter")] string category = null,
            [Description("Type filter for list")] string typeFilter = null,
            [Description("Group for list/outline: the group's exact name, GUID, or 8+ hex GUID prefix (outline also takes a JSON array of them)")] string group = null,
            [Description("Result limit for search")] int limit = 50,
            [Description("Exact match for find")] bool exact = false,
            [Description("Value to set (for an Expression component, its formula)")] string value = null,
            [Description("Layer for bake (default: the current layer)")] string layer = null,
            [Description("Object name for bake/group")] string name = null,
            [Description("Padding for zoom (default 50)")] int padding = 50,
            [Description("Center X for view")] double centerX = double.NaN,
            [Description("Center Y for view")] double centerY = double.NaN,
            [Description("Zoom level for view (1.0=100%)")] double zoom = double.NaN,
            // Value adjustment params
            [Description("Minimum value for slider")] double min = double.NaN,
            [Description("Maximum value for slider")] double max = double.NaN,
            [Description("Decimal places for slider")] int decimals = -1,
            [Description("Items for value list (JSON)")] string items = null,
            [Description("Preview/enable state")] string enabled = null,
            // Group params
            [Description("Color (hex or name)")] string color = null,
            [Description("X offset for group move")] double dx = double.NaN,
            [Description("Y offset for group move")] double dy = double.NaN,
            // Zoomable params
            [Description("Parameter side: 'input' or 'output'")] string side = null,
            [Description("Operation: 'add', 'remove', 'set_count'")] string operation = null,
            [Description("Target count for set_count")] int count = -1,
            [Description("Index for add/remove")] int index = -1,
            // Data modifier params
            [Description("Port for 'modifier': exact name or nickname, or 0-based index (never matched partially)")] string param = null,
            [Description("Data mapping for 'modifier': 'none', 'flatten', or 'graft'")] string mapping = null,
            [Description("Simplify state for 'modifier': true or false")] string simplify = null,
            [Description("Reverse state for 'modifier': true or false")] string reverse = null,
            [Description("Expression for 'modifier', a formula of x such as 'x*2'; '' clears it (" + DataModifiers.ExpressionTypes + " params)")] string expression = null,
            // Outline params
            [Description("Wires each way for outline id= (1-10, default 2)")] int depth = 0,
            // Batch params
            [Description("Edits for 'batch', a JSON array: [{\"action\":\"add\",\"type\":...,\"x\":...,\"y\":...,\"ref\":\"a\"},{\"action\":\"connect\",\"from\":\"a\",\"to\":\"OBJECT.PORT\"},...]. Actions: add, set, connect, move, group_create")] string steps = null,
            [Description("batch: seconds to wait for the solve, 1-300 (default: do not wait)")] string timeout = null)
        {
            // Handle help action
            if (string.Equals(action, "help", StringComparison.OrdinalIgnoreCase))
            {
                return UnifiedToolHelpers.GenerateHelp(ToolInfo);
            }

            // Build params dictionary for validation
            var providedParams = UnifiedToolHelpers.BuildParams(
                ("type", type),
                ("x", UnifiedToolHelpers.Given(x)),
                ("y", UnifiedToolHelpers.Given(y)),
                ("id", id),
                ("ids", ids),
                ("moves", moves),
                ("nickname", nickname),
                ("query", query),
                ("category", category),
                ("typeFilter", typeFilter),
                ("group", group),
                ("limit", UnifiedToolHelpers.Given(limit, 50)),
                ("exact", UnifiedToolHelpers.Given(exact, false)),
                ("value", value),
                ("layer", layer),
                ("name", name),
                ("padding", UnifiedToolHelpers.Given(padding, 50)),
                ("centerX", UnifiedToolHelpers.Given(centerX)),
                ("centerY", UnifiedToolHelpers.Given(centerY)),
                ("zoom", UnifiedToolHelpers.Given(zoom)),
                // Value adjustment params
                ("min", UnifiedToolHelpers.Given(min)),
                ("max", UnifiedToolHelpers.Given(max)),
                ("decimals", UnifiedToolHelpers.Given(decimals, -1)),
                ("items", items),
                ("enabled", enabled),
                // Group params
                ("color", color),
                ("dx", UnifiedToolHelpers.Given(dx)),
                ("dy", UnifiedToolHelpers.Given(dy)),
                // Zoomable params
                ("side", UnifiedToolHelpers.Given(side, "input")),
                ("operation", UnifiedToolHelpers.Given(operation, "add")),
                ("count", UnifiedToolHelpers.Given(count, -1)),
                ("index", UnifiedToolHelpers.Given(index, -1)),
                // Data modifier params
                ("param", param),
                ("mapping", mapping),
                ("simplify", simplify),
                ("reverse", reverse),
                ("expression", expression),
                ("depth", UnifiedToolHelpers.Given(depth, 0)),
                ("steps", steps),
                ("timeout", timeout)
            );

            // Validate the action and its arguments
            var validationError = UnifiedToolHelpers.ValidateAction(ToolInfo, action, providedParams);
            if (validationError != null)
                return validationError;

            // Parse enabled strictly for preview/enable ('enabled' is required for both):
            // an unrecognized string must be a validation error, not silently coerced to true.
            bool enabledBool = true;
            if (string.Equals(action, "preview", StringComparison.OrdinalIgnoreCase)
                || string.Equals(action, "enable", StringComparison.OrdinalIgnoreCase))
            {
                if (!ParseHelpers.TryParseBool(enabled, out enabledBool))
                    return ResponseHelpers.ErrorResponse(BoolArguments.Unreadable("enabled", enabled));
            }

            // Dispatch to action handler
            return action.ToLowerInvariant() switch
            {
                "batch" => ActionBatch(steps, timeout),
                "add" => ActionAdd(type, x, y, nickname, min, max, value, decimals),
                "delete" => ActionDelete(id, ids),
                "move" => ActionMove(id, x, y, moves),
                "rename" => ActionRename(id, nickname),
                "find" => ActionFind(nickname, exact),
                "search" => ActionSearch(UnifiedToolHelpers.FirstGiven(query, type), category, limit),
                "list" => ActionList(category, UnifiedToolHelpers.FirstGiven(typeFilter, type), group),
                "outline" => ActionOutline(id, group, depth),
                "info" => ActionInfo(id),
                "bounds" => ActionBounds(id),
                "validate" => ActionValidate(),
                "constant" => ActionConstant(value, x, y, nickname),
                "bake" => ActionBake(id, layer, name),
                "zoom" => ActionZoom(id, padding),
                "view" => ActionView(centerX, centerY, zoom),
                // Value adjustment actions
                "get" => ActionGet(id),
                "set" => ActionSet(id, value),
                "config" => ActionConfig(id, min, max, value, decimals, items),
                "preview" => ActionPreview(id, ids, enabledBool),
                "enable" => ActionEnable(id, ids, enabledBool),
                // Group actions
                "group_create" => ActionGroupCreate(name, ids, color),
                "group_delete" => ActionGroupDelete(id),
                "group_add" => ActionGroupAdd(id, ids, name, color),
                "group_remove" => ActionGroupRemove(id, ids),
                "group_list" => ActionGroupList(),
                "group_rename" => ActionGroupRename(id, name),
                "group_color" => ActionGroupColor(id, color),
                "group_move" => ActionGroupMove(id, dx, dy),
                "zoomable" => ActionZoomable(id, side, operation, count, index),
                "modifier" => ActionModifier(id, side, param, mapping, simplify, reverse, expression),
                _ => JsonConvert.SerializeObject(new { success = false, error = $"Unknown action: {action}" })
            };
        }

        private string ActionAdd(string type, double x, double y, string nickname,
            double min, double max, string value, int decimals)
        {
            Core.DebugLog.Info($"gh_canvas add: type='{type}', x={x}, y={y}, nickname='{nickname}'");

            // A component's own constructor or attributes can throw while it is built, before the
            // document is touched; that reaches the tool-invocation boundary, which answers it as a
            // failed call. Everything from the add on runs inside the edit, so a throw there rolls
            // the add back instead of leaving a half-configured object on the canvas.
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var add = PlanAdd(type, x, y, nickname, min, max, value, decimals, catalog: null, out _, out var refusal);
                if (add == null)
                    return refusal;

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "add"),
                    tx => JsonConvert.SerializeObject(ApplyAdd(tx, add)));
            });
        }

        /// <summary>An object built for <c>add</c>, positioned and named, but not yet in the document.</summary>
        private sealed class PlannedAdd
        {
            public IGH_DocumentObject Object;
            public TypeResolution Resolution;

            /// <summary>What to set on a new slider; null for any other object.</summary>
            public SliderConfigPlan Slider;

            /// <summary>The caller's <c>value</c>, for the reply to compare with what the slider holds.</summary>
            public string Value;
        }

        /// <summary>
        /// Build what <c>add</c> would add, without touching the document. Null with
        /// <paramref name="refusal"/>, the call's reply, and the <paramref name="argument"/> it is
        /// about, when the call cannot be done. A component's own constructor can throw.
        /// </summary>
        private static PlannedAdd PlanAdd(string type, double x, double y, string nickname,
            double min, double max, string value, int decimals, TypeCatalog catalog, out string argument, out string refusal)
        {
            var positionError = CanvasPosition.Refusal(out argument, ("x", x), ("y", y));
            refusal = positionError == null ? null : ResponseHelpers.ErrorResponse(positionError);
            if (refusal != null) return null;

            var (component, resolution, typeError) = ComponentRegistry.TryCreate(type, catalog);

            if (component == null)
            {
                argument = "type";
                refusal = JsonConvert.SerializeObject(TypeNameRule.ErrorPayload(resolution, typeError));
                return null;
            }

            if (component.Attributes == null)
                component.CreateAttributes();

            if (!string.IsNullOrEmpty(nickname))
                component.NickName = nickname;

            component.Attributes.Pivot = new PointF((float)x, (float)y);

            // Validate slider configuration BEFORE adding to the document, so a setting the
            // slider cannot hold refuses the call and never leaves a half-configured slider on
            // the canvas. A lone min or max is checked against the new slider's own range.
            SliderConfigPlan sliderPlan = null;
            if (component is GH_NumberSlider newSlider)
            {
                sliderPlan = SliderConfig.Plan(min, max, value, decimals,
                    newSlider.Slider.Minimum, newSlider.Slider.Maximum);
                if (sliderPlan.Error != null)
                {
                    argument = sliderPlan.ErrorArgument;
                    refusal = ResponseHelpers.ErrorResponse(sliderPlan.Error);
                    return null;
                }
            }
            else
            {
                var settings = ControlArguments.SliderSettings(min, max, value, decimals);
                var unusable = ControlArguments.RefuseOnAdd(component.Name, settings);
                if (unusable != null)
                {
                    argument = settings[0];
                    refusal = unusable.ToString(Formatting.None);
                    return null;
                }
            }

            return new PlannedAdd { Object = component, Resolution = resolution, Slider = sliderPlan, Value = value };
        }

        /// <summary>Add a planned object inside <paramref name="tx"/> and return the <c>add</c> reply.</summary>
        private static Dictionary<string, object> ApplyAdd(EditTransaction tx, PlannedAdd add)
        {
            var component = add.Object;
            var resolution = add.Resolution;

            // Tracked, added and recorded by the transaction, which also recomputes it at commit.
            tx.AddObject(component);

            // Apply slider configuration when the caller passed min/max/value/decimals on add.
            // The plan refused them for anything else. Shares the plan and the apply step
            // with the 'config' action so add and config configure a slider identically. The
            // slider is new in this edit, so its range and value need no undo record of
            // their own.
            if (component is GH_NumberSlider addedSlider)
                ApplySliderPlan(addedSlider, add.Slider);

            var bounds = component.Attributes.Bounds;
            int inputCount = 0, outputCount = 0;
            // A created component always comes with a resolved match describing the type
            // created (TryCreate's contract), so its category is authoritative.
            string categoryStr = resolution.Match.Category;
            string subcategory = resolution.Match.SubCategory;

            if (component is IGH_Component ghComp)
            {
                inputCount = ghComp.Params.Input.Count;
                outputCount = ghComp.Params.Output.Count;
            }
            else if (component is IGH_Param)
            {
                outputCount = 1;
            }

            var added = new Dictionary<string, object>
            {
                ["success"] = true,
                ["id"] = component.InstanceGuid.ToString(),
                ["type"] = component.Name,
                ["nickname"] = component.NickName,
                ["category"] = categoryStr,
                ["subcategory"] = subcategory,
                ["role"] = ComponentRegistry.GetRole(categoryStr, subcategory),
                ["x"] = component.Attributes.Pivot.X,
                ["y"] = component.Attributes.Pivot.Y,
                ["width"] = bounds.Width,
                ["height"] = bounds.Height,
                ["inputCount"] = inputCount,
                ["outputCount"] = outputCount
            };

            // What the slider made of the value, read back from it: it rounds to its decimals.
            if (component is GH_NumberSlider valued && add.Slider.SetValue)
            {
                added["value"] = (double)valued.Slider.Value;
                SliderConfig.AddAdjustment(added, add.Value, valued.Slider.Value, GhControl.PrecisionOf(valued));
            }

            // A deprecated type is only ever chosen when it is the sole match; say so, so
            // the caller can move to the replacement deliberately.
            if (resolution.UsedDeprecated)
            {
                added["deprecated"] = true;
                added["warning"] = $"'{resolution.Match.PathText}' is deprecated; it was used because it is the only type with that name." +
                                   (resolution.Match.UpgradeTo != null ? $" Its replacement is '{resolution.Match.UpgradeTo}'." : "");
                if (resolution.Match.UpgradeTo != null)
                {
                    added["upgradeTo"] = resolution.Match.UpgradeTo;
                    added["upgradeToGuid"] = resolution.Match.UpgradeToGuid?.ToString();
                }
            }

            return added;
        }

        private string ActionDelete(string id, string ids)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                List<string> idList;
                if (!string.IsNullOrEmpty(ids))
                {
                    try { idList = JsonConvert.DeserializeObject<List<string>>(ids); }
                    catch (JsonException ex) { return ResponseHelpers.ErrorResponse($"Invalid ids format: {ex.Message}"); }
                    if (idList == null) return ResponseHelpers.ErrorResponse("Invalid ids format: expected a JSON array");
                }
                else if (!string.IsNullOrEmpty(id))
                {
                    idList = new List<string> { id };
                }
                else
                {
                    return ResponseHelpers.ErrorResponse(LookupError.Named(LookupCode.IdRequired, "Either 'id' or 'ids' is required"));
                }

                // Pass 1: every id resolves against one lookup before the first removal, so a bad or
                // ambiguous id, or an object whose removal cannot be recorded, deletes nothing of its
                // own and is reported. Pass 2 removes every id
                // that resolved, as one edit: either all of them go, as one undo step, or an
                // unexpected failure rolls the whole call back.
                var lookup = new ObjectLookup(doc);
                var outcomes = ToolHelpers.ResolveIds(lookup, idList, acceptGroups: true, ResolveIntent.Destructive, out var resolved);

                var toDelete = new List<IGH_DocumentObject>();
                var report = IdBatch.ReportChanges(outcomes, IdBatch.RepeatOfUndeleted, outcome =>
                {
                    // An object that does not report itself as in this document cannot have its
                    // removal recorded; it is that id's error, and the rest still go.
                    var target = resolved[outcome.Id.Value];
                    if (!EditTransaction.CanRemove(doc, target))
                        return EditTransaction.NotInDocumentError(target);
                    toDelete.Add(target);
                    return null;
                });
                if (toDelete.Count == 0)
                    return IdBatch.DeleteReply(report);

                // Each removal records the object's wires (its inputs and every input it feeds)
                // and then the object, so undo brings back the objects and every wire, upstream and
                // downstream. The objects they fed are recomputed once, by one solve at commit.
                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "delete"), tx =>
                {
                    foreach (var obj in toDelete)
                        tx.RemoveObject(obj);
                    return IdBatch.DeleteReply(report);
                });
            });
        }

        private string ActionMove(string id, double x, double y, string moves)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                List<MoveEntry> entries;
                if (!string.IsNullOrEmpty(moves))
                {
                    // Names stay text (a nickname can look like a date); see Core/BulkEntries.
                    if (!BulkEntries.TryParseMoves(moves, out entries, out var movesError))
                        return ResponseHelpers.ErrorResponse(movesError);
                }
                else if (!string.IsNullOrEmpty(id) && !double.IsNaN(x) && !double.IsNaN(y))
                {
                    var positionError = CanvasPosition.Refusal(("x", x), ("y", y));
                    if (positionError != null)
                        return ResponseHelpers.ErrorResponse(positionError);
                    entries = new List<MoveEntry> { new MoveEntry(id, x, y, null) };
                }
                else
                {
                    return ResponseHelpers.ErrorResponse("Provide 'id'+'x'+'y' for single move, or 'moves' array for bulk");
                }

                // Pass 1: resolve every entry's id against one lookup, before anything moves. Each
                // entry carries its own position, so a second entry for one object is a failed
                // entry, never a dropped position (IdBatch.ReportMoves). An object with no
                // attributes has no position to set, so it is refused here, not partway through.
                // Pass 2 moves only the entries that passed, as one undo step.
                var lookup = new ObjectLookup(doc);
                var outcomes = ToolHelpers.ResolveIds(lookup, entries.Select(e => e.Id).ToList(), acceptGroups: false, ResolveIntent.Ordinary, out var resolved, worksOn: IdBatch.GroupHasNoPosition);

                var pending = new List<(IGH_DocumentObject Obj, PointF Pivot)>();
                var report = IdBatch.ReportMoves(IdBatch.RefuseMalformed(outcomes, entries), outcome =>
                {
                    var entry = entries[outcome.Index];
                    if (entry.Error != null)
                        return (0, 0, entry.Error);

                    var component = resolved[outcome.Id.Value];
                    if (component.Attributes == null)
                        return (0, 0, IdBatch.NoPositionError(component.NickName, outcome.Id.Value));

                    pending.Add((component, new PointF((float)entry.X, (float)entry.Y)));
                    return (entry.X, entry.Y, null);
                });

                string Reply() => IdBatch.MoveReply(report);

                // An object already at its position is reported as moved but records nothing, so a
                // call that moves nothing pushes no undo step.
                var moving = pending.Where(p => p.Obj.Attributes.Pivot != p.Pivot).ToList();
                if (moving.Count == 0)
                    return Reply();

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "move"), tx =>
                {
                    foreach (var (obj, pivot) in moving)
                        ApplyMove(tx, obj, pivot);
                    Instances.ActiveCanvas?.Invalidate();
                    return Reply();
                });
            });
        }

        /// <summary>Move one object inside <paramref name="tx"/>. One already there is left alone and records nothing.</summary>
        private static void ApplyMove(EditTransaction tx, IGH_DocumentObject obj, PointF pivot)
        {
            if (obj.Attributes.Pivot == pivot) return;
            tx.RecordPivot(obj);
            obj.Attributes.Pivot = pivot;
            obj.Attributes.ExpireLayout();
        }

        private string ActionRename(string id, string nickname)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);
                if (!ToolHelpers.TryGetUnprotectedObject(new ObjectLookup(doc), id, out var component, out var lookupError))
                    return ResponseHelpers.ErrorResponse(lookupError);

                string Reply() => JsonConvert.SerializeObject(new { success = true, id = component.InstanceGuid.ToString(), nickname });

                // Renaming to the current name changes nothing, so it records nothing and pushes no undo step.
                if (string.Equals(component.NickName, nickname, StringComparison.Ordinal))
                    return Reply();

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "rename"), tx =>
                {
                    tx.RecordNickName(component);
                    component.NickName = nickname;
                    component.Attributes?.ExpireLayout();
                    Instances.ActiveCanvas?.Invalidate();
                    return Reply();
                });
            });
        }

        private string ActionFind(string nickname, bool exact)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                return ListView.FindReply(CanvasReader.Read(doc, CanvasDetail.Listing), nickname, exact).ToString(Formatting.None);
            });
        }

        private string ActionSearch(string query, string category, int limit)
        {
            var limitError = WholeArguments.AtLeast("limit", limit, 1, 50, "Leave it out for 50.");
            if (limitError != null)
                return ResponseHelpers.ErrorResponse(limitError);

            return _context.ExecuteOnUiThread(() =>
            {
                var results = ComponentRegistry.SearchComponents(query);

                if (!string.IsNullOrEmpty(category))
                    results = results.Where(r => string.Equals(r.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();

                var enhanced = results.Take(limit).Select(r => new
                {
                    name = r.Name,
                    description = r.Description,
                    category = r.Category,
                    subcategory = r.SubCategory,
                    role = ComponentRegistry.GetRole(r.Category, r.SubCategory),
                    guid = r.Guid,
                    deprecated = r.Deprecated,
                    upgradeTo = r.UpgradeTo,
                    upgradeToGuid = r.UpgradeToGuid
                }).ToList();

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    count = enhanced.Count,
                    totalMatches = results.Count,
                    note = "Results are sorted with non-deprecated components first. Prefer components where deprecated=false.",
                    components = enhanced
                });
            });
        }

        private string ActionList(string category, string type, string group)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                HashSet<Guid> groupMemberIds = null;
                if (!string.IsNullOrEmpty(group))
                {
                    // The group's exact name (ordinal), full GUID or 8+ hex GUID prefix; never a substring.
                    if (!ToolHelpers.TryGetUnprotectedGroup(new ObjectLookup(doc), group, out var targetGroup, out var groupError))
                        return ResponseHelpers.ErrorResponse(groupError);
                    groupMemberIds = new HashSet<Guid>(targetGroup.ObjectIDs ?? new List<Guid>());
                }

                return ListView.Reply(CanvasReader.Read(doc, CanvasDetail.Listing), category, type, groupMemberIds).ToString(Formatting.None);
            });
        }

        private string ActionInfo(string id)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedObject(_context, id, out var obj, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var info = ToolHelpers.BuildFullComponentInfo(obj, includeSuccess: true);
                return JsonConvert.SerializeObject(info);
            });
        }

        private string ActionBounds(string id)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedObject(_context, id, out var component, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var bounds = component.Attributes.Bounds;
                var pivot = component.Attributes.Pivot;

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    id = component.InstanceGuid.ToString(),
                    name = component.Name,
                    nickname = component.NickName,
                    bounds = new { x = bounds.X, y = bounds.Y, width = bounds.Width, height = bounds.Height },
                    pivot = new { x = pivot.X, y = pivot.Y }
                });
            });
        }

        private string ActionValidate()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var unread = new UnreadObjects();
                var placed = ToolHelpers.PlacedObjects(doc, unread, includeGroups: false);
                var reply = LayoutView.ValidateReply(placed, unread);
                ToolHelpers.LogReadFailures(unread.Failures);
                return reply.ToString(Formatting.None);
            });
        }

        private string ActionConstant(string value, double x, double y, string nickname)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var positionError = CanvasPosition.Refusal(("x", x), ("y", y));
                if (positionError != null)
                    return ResponseHelpers.ErrorResponse(positionError);

                var panel = new GH_Panel();
                panel.CreateAttributes();
                panel.Attributes.Pivot = new PointF((float)x, (float)y);
                // UserText, not SetUserText: SetUserText also calls ExpireSolution(true), which
                // would solve outside the edit. The rest of what it does, expiring the layout so
                // the panel draws the new text, is done here; the commit's solve fills its data.
                panel.UserText = value;
                panel.Attributes.ExpireLayout();
                panel.NickName = nickname ?? "";

                // The panel is new, so its text is set before the add and needs no record; the
                // transaction tracks, adds and records it, and recomputes it at commit.
                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "constant"), tx =>
                {
                    tx.AddObject(panel);

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        id = panel.InstanceGuid.ToString(),
                        type = "Panel",
                        value,
                        nickname = panel.NickName,
                        x = panel.Attributes.Pivot.X,
                        y = panel.Attributes.Pivot.Y
                    });
                });
            });
        }

        private string ActionBake(string id, string layer, string name)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponent(_context, id, out var component, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                if (!(component is IGH_Component ghComp) || ghComp.Params.Output.Count == 0)
                    return ResponseHelpers.ErrorResponse("Component has no bakeable outputs");

                var rhinoDoc = Rhino.RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                // Which layer: with none named, the current one, where Rhino puts any new object; a
                // named one by the rule set_layer and place_image follow, so a short name that fits
                // one nested layer is that layer, one that fits several is refused, and a path no
                // layer has is checked now and created later, once there is something to put on it.
                int layerIndex = rhinoDoc.Layers.CurrentLayerIndex;
                var layers = new RhinoSceneTool.DocLayers(rhinoDoc);
                bool createLayer = false;
                if (!string.IsNullOrEmpty(layer))
                {
                    if (!LayerTarget.TryResolve(layers, layer, createIfMissing: false,
                            out var existing, out _, out var layerError))
                        return ResponseHelpers.ErrorResponse(layerError);
                    if (existing != null)
                        layerIndex = existing.Index;
                    else
                        createLayer = true;
                }

                var items = new List<(string Output, int Index, Grasshopper.Kernel.Types.IGH_Goo Item)>();
                foreach (var output in ghComp.Params.Output)
                {
                    int index = 0;
                    foreach (var item in output.VolatileData.AllData(true))
                        items.Add((output.NickName, index++, item));
                }

                var outcome = new BakeOutcome();

                // With no geometry among the items nothing can be added, so the document is not
                // touched at all: no layer is created and no undo record is opened.
                if (!items.Any(entry => IsBakeGeometry(entry.Item)))
                {
                    foreach (var entry in items)
                        outcome.Record(entry.Output, entry.Index, BakeTypeName(entry.Item), BakeStep.NotGeometry);
                    return outcome.Reply(createLayer ? null : rhinoDoc.Layers[layerIndex].FullPath);
                }

                return ToolHelpers.WithUndoRecord(rhinoDoc, "bake", () =>
                {
                    var createdLayers = new List<Rhino.DocObjects.Layer>();
                    if (createLayer)
                    {
                        if (!LayerTarget.TryResolve(layers, layer, createIfMissing: true,
                                out var target, out createdLayers, out var createError))
                            return ResponseHelpers.ErrorResponse($"{createError}, so nothing was baked");
                        layerIndex = target.Index;
                    }

                    var attr = new Rhino.DocObjects.ObjectAttributes { LayerIndex = layerIndex };
                    if (!string.IsNullOrEmpty(name)) attr.Name = name;

                    foreach (var entry in items)
                    {
                        var step = BakeItem(rhinoDoc, entry.Item, attr, out var objId, out var whyInvalid);
                        outcome.Record(entry.Output, entry.Index, BakeTypeName(entry.Item),
                            step, objId == Guid.Empty ? null : objId.ToString(), whyInvalid);
                    }

                    string layerPath = rhinoDoc.Layers[layerIndex].FullPath;

                    // Layers made for this bake that received nothing are taken away again, so a
                    // call that answers "nothing was baked" leaves the layer table as it found it.
                    // The reply then names no layer, unless Rhino kept one it was asked to remove: then
                    // it names the deepest that stayed, so the caller knows what is left to delete.
                    if (createdLayers.Count > 0 && outcome.BakedCount == 0)
                    {
                        LayerTarget.Discard(layers, createdLayers);
                        var stayed = createdLayers.LastOrDefault(made => !rhinoDoc.Layers[made.Index].IsDeleted);
                        layerPath = stayed == null ? null : rhinoDoc.Layers[stayed.Index].FullPath;
                    }

                    rhinoDoc.Views.Redraw();

                    return outcome.Reply(layerPath);
                });
            });
        }

        /// <summary>The name a skipped item's <c>type</c> carries in the reply.</summary>
        private static string BakeTypeName(Grasshopper.Kernel.Types.IGH_Goo item) =>
            item?.TypeName ?? item?.GetType().Name;

        /// <summary>
        /// Whether an item is geometry, so that baking it can add something to the document. Every
        /// type <see cref="BakeItem"/> adds by a call of its own is geometric goo.
        /// </summary>
        private static bool IsBakeGeometry(Grasshopper.Kernel.Types.IGH_Goo item) =>
            item is Grasshopper.Kernel.Types.IGH_GeometricGoo;

        /// <summary>
        /// Add one item of a component's output to the Rhino document and say what became of it. The
        /// types Rhino adds by a call of their own come first; any other geometric item is cast to
        /// Rhino geometry. An item that is not valid falls to that cast too, which can still add it.
        /// </summary>
        private static BakeStep BakeItem(Rhino.RhinoDoc rhinoDoc, Grasshopper.Kernel.Types.IGH_Goo item, Rhino.DocObjects.ObjectAttributes attr,
            out Guid objId, out string whyInvalid)
        {
            objId = Guid.Empty;
            whyInvalid = null;
            bool convertible = true;

            if (item is Grasshopper.Kernel.Types.GH_Circle ghCircle && ghCircle.Value.IsValid)
            {
                objId = rhinoDoc.Objects.AddCircle(ghCircle.Value, attr);
            }
            else if (item is Grasshopper.Kernel.Types.GH_Arc ghArc && ghArc.Value.IsValid)
            {
                objId = rhinoDoc.Objects.AddArc(ghArc.Value, attr);
            }
            else if (item is Grasshopper.Kernel.Types.GH_Line ghLine && ghLine.Value.IsValid)
            {
                objId = rhinoDoc.Objects.AddLine(ghLine.Value, attr);
            }
            else if (item is Grasshopper.Kernel.Types.GH_Point ghPoint && ghPoint.Value.IsValid)
            {
                objId = rhinoDoc.Objects.AddPoint(ghPoint.Value, attr);
            }
            else if (item is Grasshopper.Kernel.Types.GH_Rectangle ghRect && ghRect.Value.IsValid)
            {
                objId = rhinoDoc.Objects.AddPolyline(ghRect.Value.ToPolyline(), attr);
            }
            else if (item is Grasshopper.Kernel.Types.GH_Box ghBox && ghBox.Value.IsValid)
            {
                var brep = ghBox.Value.ToBrep();
                if (brep != null)
                    objId = rhinoDoc.Objects.AddBrep(brep, attr);
                else
                    convertible = false;
            }
            else if (item is Grasshopper.Kernel.Types.IGH_GeometricGoo geoGoo)
            {
                if (geoGoo.CastTo(out Rhino.Geometry.GeometryBase castGeo) && castGeo != null)
                    objId = rhinoDoc.Objects.Add(castGeo, attr);
                else
                    convertible = false;
            }

            bool isGeometry = IsBakeGeometry(item);
            bool valid = item != null && item.IsValid;
            if (!valid && isGeometry)
            {
                string why = item.IsValidWhyNot;
                whyInvalid = string.IsNullOrWhiteSpace(why) ? null : why;
            }
            return BakeOutcome.Classify(isGeometry, valid, convertible, objId != Guid.Empty);
        }

        private string ActionZoom(string id, int padding)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!_context.TryGetActiveCanvas(out var canvas, out var canvasError))
                    return ResponseHelpers.ErrorResponse(canvasError);

                var doc = canvas.Document;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse(DocumentRefusal.NoDocument);

                RectangleF bounds;
                var unread = new UnreadObjects();

                if (!string.IsNullOrEmpty(id))
                {
                    // Zoom to specific component
                    if (!ToolHelpers.TryGetUnprotectedObject(_context, id, out var component, out var error))
                        return ResponseHelpers.ErrorResponse(error);

                    bounds = component.Attributes.Bounds;
                    bounds.Inflate(padding, padding);
                }
                else
                {
                    // Zoom to fit all components
                    var extent = LayoutView.Extent(ToolHelpers.PlacedObjects(doc, unread, includeGroups: true), padding, unread);
                    ToolHelpers.LogReadFailures(unread.Failures);
                    if (extent == null)
                        return ResponseHelpers.ErrorResponse(LayoutView.NothingToZoomTo(unread));
                    bounds = extent.Value;
                }

                // Calculate center and zoom to fit bounds in viewport
                var center = new PointF(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
                var viewportSize = canvas.Viewport.VisibleRegion;
                float zoomX = viewportSize.Width / bounds.Width;
                float zoomY = viewportSize.Height / bounds.Height;
                float newZoom = Math.Min(zoomX, zoomY) * 0.9f; // 90% to leave margin

                // Clamp zoom to reasonable range
                newZoom = Math.Max(0.1f, Math.Min(5f, newZoom));

                canvas.Viewport.MidPoint = center;
                canvas.Viewport.Zoom = newZoom;
                canvas.Refresh();

                var reply = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["centerX"] = center.X,
                    ["centerY"] = center.Y,
                    ["zoom"] = newZoom,
                    ["bounds"] = new { x = bounds.X, y = bounds.Y, width = bounds.Width, height = bounds.Height }
                };
                var unreadText = unread.Text("the view may leave them out", inStatus: false);
                if (unreadText != null) reply["unread"] = unreadText;
                return JsonConvert.SerializeObject(reply);
            });
        }

        private string ActionView(double centerX, double centerY, double zoom)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!_context.TryGetActiveCanvas(out var canvas, out var canvasError))
                    return ResponseHelpers.ErrorResponse(canvasError);

                // If no parameters provided, return current view state
                if (double.IsNaN(centerX) && double.IsNaN(centerY) && double.IsNaN(zoom))
                {
                    var currentMid = canvas.Viewport.MidPoint;
                    var currentZoom = canvas.Viewport.Zoom;
                    var visible = canvas.Viewport.VisibleRegion;

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        centerX = currentMid.X,
                        centerY = currentMid.Y,
                        zoom = currentZoom,
                        visibleRegion = new { x = visible.X, y = visible.Y, width = visible.Width, height = visible.Height }
                    });
                }

                var centerError = CanvasPosition.Refusal(("centerX", centerX), ("centerY", centerY));
                if (centerError != null)
                    return ResponseHelpers.ErrorResponse(centerError);

                // Set view parameters
                var newCenter = canvas.Viewport.MidPoint;
                if (!double.IsNaN(centerX)) newCenter.X = (float)centerX;
                if (!double.IsNaN(centerY)) newCenter.Y = (float)centerY;
                canvas.Viewport.MidPoint = newCenter;

                if (!double.IsNaN(zoom))
                {
                    // Clamp zoom to reasonable range
                    var newZoom = Math.Max(0.1, Math.Min(5.0, zoom));
                    canvas.Viewport.Zoom = (float)newZoom;
                }

                canvas.Refresh();

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    centerX = canvas.Viewport.MidPoint.X,
                    centerY = canvas.Viewport.MidPoint.Y,
                    zoom = canvas.Viewport.Zoom
                });
            });
        }

        // Value Adjustment Actions - see GhCanvasTool.Values.cs
        // Group Actions - see GhCanvasTool.Groups.cs
        // Zoomable Actions - see GhCanvasTool.Zoomable.cs
    }
}
