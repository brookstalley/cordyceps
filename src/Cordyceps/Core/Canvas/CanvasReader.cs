using System;
using System.Collections.Generic;
using System.Linq;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace Cordyceps.Core.Canvas
{
    /// <summary>
    /// The one Grasshopper adapter for <see cref="CanvasSnapshot"/>: reads a document into the
    /// host-free model, and nothing else. Every rule that reads the model lives in host-free code
    /// beside it; keep this file to copying values out of Grasshopper.
    /// <para><b>Call on the UI thread only</b> (inside <c>GrasshopperContext.ExecuteOnUiThread</c>):
    /// it walks <c>doc.Objects</c> and reads volatile data, which Grasshopper does not guard.</para>
    /// </summary>
    public static class CanvasReader
    {
        /// <summary>
        /// Read <paramref name="doc"/>. <see cref="CanvasDetail.Names"/> fills ids, kinds, type names,
        /// nicknames, default-nickname flags, groups and infrastructure only, for per-call id lookups;
        /// <see cref="CanvasDetail.Full"/> fills everything. Must be called on the UI thread.
        /// <para>An object that throws while being read fails the whole read, naming it. With
        /// <paramref name="keepUnreadable"/>, at Full detail, it becomes a node carrying
        /// <see cref="CanvasNode.ReadError"/> instead; pass it only for a view that reports those.</para>
        /// </summary>
        public static CanvasSnapshot Read(GH_Document doc, CanvasDetail detail, bool keepUnreadable = false)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            var failures = new ReadFailures();
            var infra = ReadInfrastructure(doc, failures);
            var objects = ReadActiveObjects(doc, infra, failures);
            var defaults = ReadTypeDefaults();

            var nodeIds = new HashSet<Guid>(objects.Where(o => !(o is GH_Group)).Select(o => o.InstanceGuid));
            var groupIds = new HashSet<Guid>(objects.OfType<GH_Group>().Select(g => g.InstanceGuid));

            var dropped = new List<string>();
            var nodes = new List<CanvasNode>();
            var groups = new List<CanvasGroup>();
            foreach (var obj in objects)
            {
                if (obj is GH_Group g)
                    groups.Add(ReadGroup(g, nodeIds, groupIds));
                else
                    nodes.Add(detail == CanvasDetail.Full
                        ? ReadFullNodeOrMark(obj, defaults, nodeIds, infra, dropped, failures, keepUnreadable)
                        : ReadNamed(obj, defaults, () => ReadNameNode(obj, defaults), keepUnreadable: false));
            }

            // One line per read, not per wire, so a bad document cannot flood the log.
            if (dropped.Count > 0)
                DebugLog.Debug($"CanvasReader: skipped {dropped.Count} wire source(s) it could not place: {string.Join("; ", dropped.Take(10))}{(dropped.Count > 10 ? "; ..." : "")}");

            // The read went on, so no caller will log these: a tool that fails logs its own exception.
            var failed = failures.LogText();
            if (failed != null) DebugLog.Error($"CanvasReader: {failed}");

            var solver = detail == CanvasDetail.Full
                ? new SolverFlags
                {
                    DocumentEnabled = doc.Enabled,
                    SolutionsEnabled = GH_Document.EnableSolutions,
                    // From the solve record, not doc.SolutionState: Grasshopper overwrites Aborted
                    // with PostProcess before the solve returns, so the state never shows it.
                    LastSolutionAborted = SolverState.Shared.LastSolutionAborted(doc.DocumentID)
                }
                : new SolverFlags();

            // The count travels with the snapshot so the views can tell the caller, not only the log.
            return new CanvasSnapshot(doc.DisplayName, solver, detail, nodes, groups, infra, unreadWires: dropped.Count);
        }

        /// <summary>
        /// The health of a live object by the shared rule, for a caller that already holds the object
        /// and needs no snapshot (<c>tree</c>). Must be called on the UI thread.
        /// </summary>
        public static HealthResult Health(IGH_ActiveObject obj)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            var level = ToLevel(obj.RuntimeMessageLevel);
            var comp = obj as IGH_Component;
            return ObjectHealth.Classify(
                level,
                level == MessageLevel.Error ? obj.RuntimeMessages(GH_RuntimeMessageLevel.Error) : null,
                level == MessageLevel.Warning ? obj.RuntimeMessages(GH_RuntimeMessageLevel.Warning) : null,
                comp == null ? null : HealthInputs(comp),
                comp != null);
        }

        /// <summary>
        /// What the shared health rule reads about each input of <paramref name="comp"/>, in input
        /// order (so entry i is <c>Params.Input[i]</c>). Must be called on the UI thread.
        /// </summary>
        public static IReadOnlyList<HealthInput> HealthInputs(IGH_Component comp)
        {
            if (comp == null) throw new ArgumentNullException(nameof(comp));
            return comp.Params.Input.Select(i => new HealthInput(i.Name, i.Optional, i.SourceCount, i.VolatileDataCount)).ToList();
        }

        /// <summary>Grasshopper's message level, mapped by name onto the host-free one.</summary>
        public static MessageLevel ToLevel(GH_RuntimeMessageLevel level)
        {
            switch (level)
            {
                case GH_RuntimeMessageLevel.Error: return MessageLevel.Error;
                case GH_RuntimeMessageLevel.Warning: return MessageLevel.Warning;
                case GH_RuntimeMessageLevel.Remark: return MessageLevel.Remark;
                default: return MessageLevel.None;
            }
        }

        private static NodePhase ToPhase(GH_SolutionPhase phase)
        {
            switch (phase)
            {
                case GH_SolutionPhase.Computed: return NodePhase.Computed;
                case GH_SolutionPhase.Failed: return NodePhase.Failed;
                default: return NodePhase.NotComputed;
            }
        }

        private static NodeKind KindOf(IGH_DocumentObject obj)
        {
            switch (obj)
            {
                case GH_NumberSlider _: return NodeKind.Slider;
                case GH_BooleanToggle _: return NodeKind.Toggle;
                case GH_ValueList _: return NodeKind.ValueList;
                case GH_Panel _: return NodeKind.Panel;
                case IGH_Component _: return NodeKind.Component;
                case IGH_Param _: return NodeKind.Parameter;
                default: return NodeKind.Other;
            }
        }

        private static bool IsDefaultNickName(IGH_DocumentObject obj, Dictionary<Guid, TypeDefaults> defaults)
        {
            var nick = obj.NickName ?? string.Empty;
            if (nick == (obj.Name ?? string.Empty)) return true;
            return defaults.TryGetValue(obj.ComponentGuid, out var type) && nick == type.NickName;
        }

        // The installed type's tab, because that is where the ribbon shows it; an object whose type is
        // not installed has only its own.
        private static string CategoryOf(IGH_DocumentObject obj, Dictionary<Guid, TypeDefaults> defaults) =>
            (defaults.TryGetValue(obj.ComponentGuid, out var type) ? type.Category : null) ?? obj.Category ?? string.Empty;

        private static CanvasNode ReadNameNode(IGH_DocumentObject obj, Dictionary<Guid, TypeDefaults> defaults) =>
            new CanvasNode
            {
                Id = obj.InstanceGuid,
                Kind = KindOf(obj),
                TypeName = obj.Name ?? string.Empty,
                NickName = obj.NickName ?? string.Empty,
                IsDefaultNickName = IsDefaultNickName(obj, defaults),
                X = obj.Attributes?.Pivot.X ?? 0,
                Y = obj.Attributes?.Pivot.Y ?? 0,
                Detail = CanvasDetail.Names
            };

        private static CanvasNode ReadFullNodeOrMark(IGH_DocumentObject obj, Dictionary<Guid, TypeDefaults> defaults,
            HashSet<Guid> nodeIds, HashSet<Guid> infra, List<string> dropped, ReadFailures failures, bool keepUnreadable) =>
            ReadNamed(obj, defaults,
                read: () =>
                {
                    // Kept apart until the read succeeds: an unreadable object reports itself, not
                    // the wires it got through before it threw.
                    var ownDropped = new List<string>();
                    var node = ReadFullNode(obj, defaults, nodeIds, infra, ownDropped, failures);
                    dropped.AddRange(ownDropped);
                    return node;
                },
                keepUnreadable,
                onKept: ex => failures.Add($"object {obj.InstanceGuid} ({obj.GetType().FullName})", ex));

        // The rule for a failed read, given what names this object. Its id is the one thing that is
        // not guarded: Grasshopper itself cannot hold an object that has none.
        private static CanvasNode ReadNamed(IGH_DocumentObject obj, Dictionary<Guid, TypeDefaults> defaults,
            Func<CanvasNode> read, bool keepUnreadable, Action<Exception> onKept = null) =>
            NodeRead.Read(obj.InstanceGuid, KindOf(obj), obj is IGH_ActiveObject, read,
                nickName: () => obj.NickName,
                typeName: () => obj.Name,
                category: () => CategoryOf(obj, defaults),
                keepUnreadable: keepUnreadable,
                onKept: onKept);

        /// <summary>
        /// The infrastructure ids, by the shared scan. That scan asks every component its name, so one
        /// that throws there would end the read before any object is reported; the ids are then
        /// collected with each object guarded.
        /// </summary>
        private static HashSet<Guid> ReadInfrastructure(GH_Document doc, ReadFailures failures) =>
            NodeRead.Try(() => ToolHelpers.GetCordycepsInfrastructureIds(doc), _ => ScanInfrastructure(doc, failures));

        // The inputs of the shared rule (InfrastructureIds.Compute), as the shared scan gathers them.
        private static HashSet<Guid> ScanInfrastructure(GH_Document doc, ReadFailures failures)
        {
            var bridges = new List<BridgeLinks>();
            var groups = new List<GroupMembers>();
            foreach (var obj in doc.Objects)
            {
                // A component whose name throws is not a bridge: a bridge is known by its .NET type
                // before its name is asked. The throw is reported when the object itself is read.
                if (obj is IGH_Component comp && NodeRead.Try(() => ToolHelpers.IsCordycepsComponent(comp), _ => false))
                    bridges.Add(new BridgeLinks(comp.InstanceGuid,
                        OwnerIds(comp.Params.Input.SelectMany(i => i.Sources), failures),
                        OwnerIds(comp.Params.Output.SelectMany(o => o.Recipients), failures)));
                else if (obj is GH_Group group)
                    groups.Add(new GroupMembers(group.InstanceGuid, group.ObjectIDs));
            }
            return InfrastructureIds.Compute(bridges, groups);
        }

        private static List<Guid> OwnerIds(IEnumerable<IGH_Param> wired, ReadFailures failures) =>
            wired.Select(p => NodeRead.Try(() => p.Attributes?.GetTopLevel?.DocObject?.InstanceGuid, ex =>
                {
                    failures.Add("the owner of a wire on the Cordyceps component", ex);
                    return null;
                }))
                .Where(id => id.HasValue).Select(id => id.Value).ToList();

        // As ToolHelpers.GetActiveObjects, except that an object which throws when asked whether it is
        // active is kept: the document holds it, and leaving it out would hide it.
        private static List<IGH_DocumentObject> ReadActiveObjects(GH_Document doc, HashSet<Guid> infra, ReadFailures failures) =>
            doc.Objects.Where(o => !ToolHelpers.IsCordycepsInfrastructure(o, infra)
                                   && NodeRead.Try(() => ToolHelpers.IsActiveDocumentObject(o, doc), ex =>
                                   {
                                       failures.Add($"whether object {o.InstanceGuid} ({o.GetType().FullName}) is in the document", ex);
                                       return true;
                                   })).ToList();

        private static CanvasNode ReadFullNode(IGH_DocumentObject obj, Dictionary<Guid, TypeDefaults> defaults,
            HashSet<Guid> nodeIds, HashSet<Guid> infra, List<string> dropped, ReadFailures failures)
        {
            var kind = KindOf(obj);
            var active = obj as IGH_ActiveObject;
            var level = active != null ? ToLevel(active.RuntimeMessageLevel) : MessageLevel.None;

            string valueText = null, sliderMin = null, sliderMax = null, panelText = null;
            bool panelTruncated = false;
            switch (obj)
            {
                case GH_NumberSlider slider:
                    valueText = CanvasText.Number(slider.CurrentValue);
                    sliderMin = CanvasText.Number(slider.Slider.Minimum);
                    sliderMax = CanvasText.Number(slider.Slider.Maximum);
                    break;
                case GH_BooleanToggle toggle:
                    valueText = toggle.Value ? "true" : "false";
                    break;
                case GH_ValueList list:
                {
                    // Read from the items' flags: SelectedItems selects item 0 itself when a
                    // dropdown has nothing selected, and a read must not change the document.
                    int shown = ValueListItems.ReportedIndex(
                        list.ListItems.Select(i => i.Selected).ToList(),
                        checkList: list.ListMode == GH_ValueListMode.CheckList);
                    valueText = shown < 0 ? null : list.ListItems[shown].Name;
                    break;
                }
                case GH_Panel panel:
                    if (panel.SourceCount == 0)
                        panelText = CanvasText.Cap(panel.UserText ?? string.Empty, CanvasText.PanelTextCap, out panelTruncated);
                    break;
            }

            var inputs = new List<CanvasPort>();
            var outputs = new List<CanvasPort>();
            if (obj is IGH_Component comp)
            {
                foreach (var p in comp.Params.Input) inputs.Add(ReadPort(p, nodeIds, infra, dropped, failures));
                foreach (var p in comp.Params.Output) outputs.Add(ReadPort(p, nodeIds, infra, dropped, failures));
            }
            else if (obj is IGH_Param param)
            {
                // A parameter object is its own port on both sides. Read once, or a wire into it
                // that cannot be placed would be counted twice.
                var port = ReadPort(param, nodeIds, infra, dropped, failures);
                if (CanvasNode.ParameterHasInput(param.Attributes?.HasInputGrip, param.SourceCount))
                    inputs.Add(port);
                if (CanvasNode.ParameterHasOutput(param.Attributes?.HasOutputGrip, param.Recipients.Count))
                    outputs.Add(port);
            }

            return new CanvasNode
            {
                Id = obj.InstanceGuid,
                Kind = kind,
                TypeName = obj.Name ?? string.Empty,
                NickName = obj.NickName ?? string.Empty,
                Category = CategoryOf(obj, defaults),
                IsDefaultNickName = IsDefaultNickName(obj, defaults),
                X = obj.Attributes?.Pivot.X ?? 0,
                Y = obj.Attributes?.Pivot.Y ?? 0,
                Locked = active?.Locked ?? false,
                PreviewHidden = obj is IGH_PreviewObject preview ? preview.Hidden : (bool?)null,
                HasSolveState = active != null,
                Phase = active != null ? ToPhase(active.Phase) : NodePhase.NotComputed,
                MessageLevel = level,
                Warnings = active?.RuntimeMessages(GH_RuntimeMessageLevel.Warning).ToList() ?? new List<string>(),
                Errors = active?.RuntimeMessages(GH_RuntimeMessageLevel.Error).ToList() ?? new List<string>(),
                ValueText = valueText,
                SliderMin = sliderMin,
                SliderMax = sliderMax,
                PanelText = panelText,
                PanelTextTruncated = panelTruncated,
                Inputs = inputs,
                Outputs = outputs
            };
        }

        private static CanvasPort ReadPort(IGH_Param p, HashSet<Guid> nodeIds, HashSet<Guid> infra, List<string> dropped, ReadFailures failures)
        {
            var sources = new List<PortSource>();
            foreach (var s in p.Sources)
            {
                // Placing a source asks the object at the other end. When that throws, the wire is
                // lost, not this port's own object, which is healthy.
                var source = NodeRead.Try(() => PlaceSource(p, s, nodeIds, infra, dropped), ex =>
                {
                    dropped.Add($"'{p.NickName}' has a source that could not be read: {NodeRead.MessageOf(ex)}");
                    failures.Add($"a source of '{p.NickName}'", ex);
                    return null;
                });
                if (source != null) sources.Add(source);
            }

            return new CanvasPort
            {
                Name = p.Name ?? string.Empty,
                NickName = p.NickName ?? string.Empty,
                Optional = p.Optional,
                Mapping = ToolHelpers.ToMappingChoice(p.DataMapping),
                Simplify = p.Simplify,
                Reverse = p.Reverse,
                SourceCount = p.SourceCount,
                VolatileCount = p.VolatileDataCount,
                Sources = sources
            };
        }

        // Which node and output a source is; null, with a line in dropped, when it is none on the canvas.
        private static PortSource PlaceSource(IGH_Param p, IGH_Param s, HashSet<Guid> nodeIds, HashSet<Guid> infra, List<string> dropped)
        {
            var owner = s.Attributes?.GetTopLevel?.DocObject;
            if (owner == null)
            {
                dropped.Add($"'{p.NickName}' source {s.InstanceGuid} has no attributes or owner");
                return null;
            }
            // Infrastructure is not a node and drops out silently, by design.
            if (infra.Contains(owner.InstanceGuid)) return null;
            if (!nodeIds.Contains(owner.InstanceGuid))
            {
                dropped.Add($"'{p.NickName}' source owner {owner.InstanceGuid} is not a canvas node");
                return null;
            }
            int index = owner is IGH_Component sc ? sc.Params.Output.IndexOf(s) : -1;
            if (owner is IGH_Component && index < 0)
            {
                dropped.Add($"'{p.NickName}' source {s.InstanceGuid} is not an output of its owner {owner.InstanceGuid}");
                return null;
            }
            return new PortSource(owner.InstanceGuid, index);
        }

        private static CanvasGroup ReadGroup(GH_Group g, HashSet<Guid> nodeIds, HashSet<Guid> groupIds)
        {
            var members = new List<Guid>();
            var children = new List<Guid>();
            foreach (var id in g.ObjectIDs)
            {
                if (nodeIds.Contains(id)) { if (!members.Contains(id)) members.Add(id); }
                else if (groupIds.Contains(id) && id != g.InstanceGuid) { if (!children.Contains(id)) children.Add(id); }
            }

            var bounds = g.Attributes?.Bounds ?? default;
            return new CanvasGroup
            {
                Id = g.InstanceGuid,
                NickName = g.NickName ?? string.Empty,
                X = bounds.X,
                Y = bounds.Y,
                MemberIds = members,
                ChildGroupIds = children
            };
        }

        /// <summary>What the component server says about an installed type.</summary>
        private readonly struct TypeDefaults
        {
            public TypeDefaults(string nickName, string category)
            {
                NickName = nickName;
                Category = category;
            }

            public string NickName { get; }
            public string Category { get; }
        }

        // By component id: the default nickname, so a renamed object can be told from an untouched
        // one, and the ribbon tab.
        // Built per read, never cached: a count-keyed cache goes stale when a plugin loads or swaps
        // proxies without changing the count (ComponentRegistry.BuildCatalog refuses it for that reason).
        private static Dictionary<Guid, TypeDefaults> ReadTypeDefaults()
        {
            var d = new Dictionary<Guid, TypeDefaults>();
            foreach (var p in Instances.ComponentServer.ObjectProxies)
            {
                // One bad proxy must not fail every read.
                if (p?.Desc == null) continue;
                if (!d.ContainsKey(p.Guid)) d[p.Guid] = new TypeDefaults(p.Desc.NickName, p.Desc.Category);
            }
            return d;
        }
    }
}
