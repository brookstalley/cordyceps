// Adapted from Hyperceps (https://github.com/yang-yibinn/hyperceps) by Yibin Yang, MIT License.

using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json;

namespace Cordyceps.Tools.Unified
{
    /// <summary>
    /// gh_canvas(action='outline'): thin glue. The argument rules live in
    /// <c>Core/Canvas/OutlineRequest.cs</c> and the views in <c>Core/Canvas/OutlineView.cs</c>, where
    /// they are unit-tested; this file only reads the document and hands it over.
    /// </summary>
    public partial class GhCanvasTool
    {
        #region Outline Action

        private static ActionInfo OutlineActionInfo()
        {
            return new ActionInfo
            {
                Name = "outline",
                Description = "Orient on a definition in one call: compact lines for the groups and how data flows between them, controls and their values, item counts and problems. A compact alternative to list + gh_wire list + group_list",
                Optional = new[] { "id", "group", "depth" },
                Example = "action='outline' OR action='outline', group='INPUTS' OR action='outline', group='[\"INPUTS\", \"MATHS\"]' OR action='outline', id='COUNT', depth=3",
                Tips = new[]
                {
                    "No arguments: the overview (summary, solver, controls, one line per top-level group in data-flow order, ungrouped objects, problems, disabled objects). A canvas without groups shows its separate networks instead.",
                    "group: one group name or id, or a JSON array of them, shows each group's objects upstream first with what feeds each input. Group names match exactly (case-sensitive).",
                    "id: an object's name or id shows what feeds it and what it feeds, depth wires each way (depth 1-10, default 2; only with id). A group's id shows that group. id and group together is an error.",
                    "Every object, control and problem line starts 'NAME · Type': the name is everything before the first ' · ', and you can pass it back as an id to any tool that takes an object. A group line starts with the group's name, which group actions and outline group= take; a child group's line reads 'NAME · group · …'. A nickname that could not be cut cleanly out of a line (spaces at either end, a line break, a separator such as ' · ', ', ', '; ', ' ← ', ' → ', ' (', ' [' or ' = ', a leading '[' or '+', a trailing ',' or ';', or ']' in a group name) is printed as the object's id instead, and so is an object with a default nickname or a group still named 'Group'; the name still works as an id where it is unique (a group name starting with '[' goes inside a JSON array). Port names before ← work as param specs. Inside lists a name is printed alone, and a name that is only an id is followed by its type after a space.",
                    "labels maps each id printed in place of a nickname (unprintable or shared) back to that nickname, so you can find a name the user says among its values. Only ids printed in this response are listed, so one match does not mean the nickname is unique, and no match does not mean it is absent from the canvas: to act on it, pass the nickname itself, and if several objects share it the error lists every candidate's id. Default and blank nicknames are not listed, and labels is absent when empty.",
                    "Counts read 'N stale' when the solver is off or the object has not computed in the current solution, and 'disabled' when the object is locked: don't trust a stale 0. The solver field says why.",
                    "problems uses the same rule as gh_inspect(action='status') (ERROR, WARNING, DISCONNECTED, UNREADABLE) over the same objects (components and parameter objects such as sliders, panels and free parameters), capped at 10. When more.problems is set, run status: it lists every one of them. Outline is for orientation; it does not replace status.",
                    "unread appears when some wires could not be read (those inputs may show as unfed, and gh_inspect(action='log') names the wires) or when an object threw while being read. Such an object is listed in problems as 'unreadable: MSG' and everything else is still reported; what is not known about it prints as '?'.",
                    "Caps: 20 controls, 60 group lines, 10 problems, 20 disabled, 10 networks, 150 object lines per group call, 60 objects around an id; more gives the counts left out. Every capped list ends '+N more' except the objects arrays of group= and id=, which report what was left out in more.objects only, so every entry in them is an object line.",
                    "Not shown: stored values on unwired inputs, group colours, and plugin 'wireless' connections (invisible to Grasshopper's wires)."
                }
            };
        }

        private string ActionOutline(string id, string group, int depth)
        {
            // Every argument rule is checked before the document is touched.
            if (!OutlineRequest.TryParse(id, group, depth, out var request, out var parseError))
                return ResponseHelpers.ErrorResponse(parseError);

            // Reading the canvas needs the UI thread; answer at once if it is blocked.
            var liveness = SolverState.Shared.Derive();
            if (liveness.Ui == UiLiveness.Blocked)
                return StatusEnvelope.BusyResult(liveness);

            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var docError))
                    return ResponseHelpers.ErrorResponse(docError);

                var snapshot = CanvasReader.Read(doc, CanvasDetail.Full, keepUnreadable: true);
                if (!request.TryResolve(snapshot, out var target, out var resolveError))
                    return ResponseHelpers.ErrorResponse(resolveError);

                return target.Render(snapshot).ToString(Formatting.None);
            });
        }

        #endregion
    }
}
