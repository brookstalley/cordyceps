// Adapted from Hyperceps (https://github.com/yang-yibinn/hyperceps) by Yibin Yang, MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.DataTrees;
using Grasshopper.Kernel;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Tools.Unified
{
    /// <summary>
    /// gh_inspect(action='tree'): branch paths and item counts for outputs or inputs, read from the
    /// canvas without pulling the data. Thin glue: argument rules, notes and wording live in
    /// <c>Core/DataTrees</c>, where they are unit-tested.
    /// </summary>
    public partial class GhInspectTool
    {
        /// <summary>One port to read, resolved before any read happens.</summary>
        private sealed class TreeRead
        {
            public TreeTarget Target;
            public IGH_DocumentObject Object;
            public IGH_ActiveObject Owner;
            public bool IsParameterObject;
            public List<IGH_Param> Ports;
        }

        private string ActionTree(string id, string ids, string param, string side, int limit)
        {
            if (!TreeRequestParser.TryParse(id, ids, param, side, limit, out var request, out var parseError))
                return ToolHelpers.ErrorResponse(parseError);

            // Reading volatile data needs the UI thread; answer at once if it is blocked.
            var liveness = SolverState.Shared.Derive();
            if (liveness.Ui == UiLiveness.Blocked)
                return StatusEnvelope.BusyResult(liveness);

            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var docError))
                    return ToolHelpers.ErrorResponse(docError);

                // Resolve every target first; nothing is read until all of them have been looked at.
                // One lookup for the call, so names cost one snapshot however many targets there are.
                var errors = new List<string>();
                var unresolved = new List<UnresolvedId>();
                var reads = new List<TreeRead>();
                var lookup = new ObjectLookup(doc);
                for (int i = 0; i < request.Targets.Count; i++)
                {
                    var target = request.Targets[i];
                    if (!ToolHelpers.TryGetUnprotectedComponent(lookup, target.Id, out var obj, out var error,
                            worksOn: "tree reads components and parameters"))
                    {
                        errors.Add($"{target.Label}: {error.Message}");
                        unresolved.Add(new UnresolvedId(i, target.Id, error));
                        continue;
                    }
                    var read = Guarded(target, obj, errors, () => Resolve(target, obj, request.InputSide, errors));
                    if (read != null) reads.Add(read);
                }

                // The aborted flag comes from the solve record: doc.SolutionState never reads
                // Aborted after a solve, because Grasshopper overwrites it before the solve returns.
                var lastAborted = SolverState.Shared.LastSolutionAborted(doc.DocumentID);
                var solverOff = TreeStatusText.SolverOff(doc.Enabled, GH_Document.EnableSolutions, lastAborted);

                var trees = new JArray();
                foreach (var read in reads)
                    foreach (var tree in Guarded(read.Target, read.Object, errors,
                                 () => DescribeTrees(read, request, solverOff?.Reason, lastAborted)) ?? new List<JObject>())
                        trees.Add(tree);

                var result = new JObject { ["success"] = errors.Count == 0 };
                if (solverOff != null) result["solver"] = solverOff.Value.Text;
                result["trees"] = trees;
                if (errors.Count > 0) result["errors"] = new JArray(errors);
                if (unresolved.Count > 0) result["unresolved"] = UnresolvedId.ToJson(unresolved);
                return result.ToString(Formatting.None);
            });
        }

        /// <summary>
        /// What <paramref name="read"/> returns. When the object throws, null, and the error is that
        /// target's alone: the caller asked for the others too.
        /// </summary>
        private static T Guarded<T>(TreeTarget target, IGH_DocumentObject obj, List<string> errors, Func<T> read) where T : class =>
            NodeRead.Try(read, ex =>
            {
                DebugLog.Error($"tree: object {obj.InstanceGuid} ({obj.GetType().FullName}) could not be read: {ex}");
                errors.Add($"{target.Label}: the object threw while being read: {NodeRead.MessageOf(ex)}");
                return null;
            });

        private static TreeRead Resolve(TreeTarget target, IGH_DocumentObject obj, bool inputSide, List<string> errors)
        {
            // A group never gets here: the lookup refuses it in tree's own words.

            // A parameter object has one tree, whichever side is asked for.
            var floating = obj as IGH_Param;
            var comp = obj as IGH_Component;
            if (floating == null && comp == null)
            {
                errors.Add($"{target.Label}: {obj.NickName} is neither a component nor a parameter");
                return null;
            }

            var ports = floating != null
                ? new List<IGH_Param> { floating }
                : (inputSide ? comp.Params.Input : comp.Params.Output).ToList();
            if (ports.Count == 0)
            {
                errors.Add($"{target.Label}: {comp.NickName} has no {(inputSide ? "input" : "output")} parameters");
                return null;
            }

            if (target.Param != null)
            {
                // The rule every tool reads a port spec by, so a spec gh_wire refuses is refused here.
                var port = ToolHelpers.ResolveParamOnObject(obj, target.Param, inputSide, "read", "param", out var error);
                if (port == null)
                {
                    errors.Add($"{target.Label}: {error}");
                    return null;
                }
                ports = new List<IGH_Param> { port };
            }

            return new TreeRead
            {
                Target = target, Object = obj, Owner = (IGH_ActiveObject)obj,
                IsParameterObject = floating != null, Ports = ports
            };
        }

        private static List<JObject> DescribeTrees(TreeRead read, TreeRequest request, string solverOffReason, bool lastSolutionAborted)
        {
            var described = new List<(JObject Tree, LabeledTree Labeled)>();
            // The level and its messages come from the shared health rule, as status and outline read
            // them. It is the owner's, so it is the same for every port.
            var health = CanvasReader.Health(read.Owner);
            foreach (var port in read.Ports)
            {
                var branches = DataTreeReader.ReadBranches(port.VolatileData);
                var label = PortLabel(port);

                var tree = new JObject
                {
                    ["target"] = read.Target.Id,
                    ["object"] = read.Object.NickName,
                    ["id"] = read.Object.InstanceGuid.ToString(),
                    ["port"] = label,
                    ["side"] = read.IsParameterObject ? "parameter" : request.InputSide ? "input" : "output",
                    ["type"] = port.TypeName
                };

                var state = OwnerStateOf(read.Owner);
                if (state != OwnerState.Computed)
                    tree["solved"] = false;

                foreach (var kv in TreeSummary.Describe(branches, request.MaxRuns))
                    tree[kv.Key] = kv.Value;

                // A warning or error on the owner usually explains an empty or odd tree. Messages that
                // could not be read are said to be, or the tree would look like a healthy owner's.
                var levelName = health.Status switch
                {
                    HealthStatus.Error => "Error",
                    HealthStatus.Warning => "Warning",
                    HealthStatus.Unreadable => "Messages could not be read",
                    _ => null
                };
                if (levelName != null)
                {
                    var text = TreeStatusText.FormatMessage(levelName, health.Messages.ToList());
                    if (text != null) tree["message"] = text;
                }

                var note = TreeStatusText.OwnerNote(state, solverOffReason, lastSolutionAborted);
                if (note != null) tree["note"] = note;

                described.Add((tree, new LabeledTree(label, branches)));
            }

            // Comparing inputs only means something for several inputs of one component, read together.
            if (request.InputSide && !read.IsParameterObject && read.Target.Param == null && described.Count > 1)
            {
                var alignment = TreeAlignment.Check(described.Select(d => d.Labeled).ToList());
                if (alignment != null)
                {
                    var firstMulti = described.First(d => d.Labeled.Branches.Count > 1);
                    TreeSummary.AddNote(firstMulti.Tree, alignment);
                }
            }

            return described.Select(d => d.Tree).ToList();
        }

        private static string PortLabel(IGH_Param port)
            => port.NickName == port.Name ? port.Name : $"{port.NickName} ({port.Name})";

        private static OwnerState OwnerStateOf(IGH_ActiveObject owner)
        {
            if (owner.Locked) return OwnerState.Locked;
            switch (owner.Phase)
            {
                case GH_SolutionPhase.Computed: return OwnerState.Computed;
                case GH_SolutionPhase.Failed: return OwnerState.Failed;
                case GH_SolutionPhase.Computing: return OwnerState.Computing;
                default: return OwnerState.NotComputed;
            }
        }
    }
}
