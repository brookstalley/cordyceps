using System;
using System.Collections.Generic;
using System.Drawing;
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
        /// <see cref="CanvasDetail.Listing"/> what the listing actions print;
        /// <see cref="CanvasDetail.Full"/> fills everything. Must be called on the UI thread.
        /// <para>An object that throws while being read fails the whole read, naming it. With
        /// <paramref name="keepUnreadable"/> it becomes a node carrying
        /// <see cref="CanvasNode.ReadError"/> instead; pass it only to a consumer that reports those, or
        /// that resolves names (<see cref="ObjectResolver"/> says when one could not be read). At Listing
        /// detail it makes no difference: each node says which of its parts threw.</para>
        /// </summary>
        public static CanvasSnapshot Read(GH_Document doc, CanvasDetail detail, bool keepUnreadable = false)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));

            var failures = new ReadFailures();
            var infra = ToolHelpers.GetCordycepsInfrastructureIds(doc, failures);
            var objects = ToolHelpers.GetActiveObjects(doc, infra, failures).ToList();
            var defaults = ReadTypeDefaults();
            var byName = detail == CanvasDetail.Listing ? ReadTypesByName() : null;

            var nodeIds = new HashSet<Guid>(objects.Where(o => !(o is GH_Group)).Select(o => o.InstanceGuid));
            var groupIds = new HashSet<Guid>(objects.OfType<GH_Group>().Select(g => g.InstanceGuid));

            var dropped = new List<UnplacedWire>();
            var nodes = new List<CanvasNode>();
            var groups = new List<CanvasGroup>();
            for (int i = 0; i < objects.Count; i++)
            {
                var obj = objects[i];
                if (obj is GH_Group g)
                    groups.Add(ReadGroup(doc, g, i, detail, nodeIds, groupIds, infra, failures));
                else
                    nodes.Add(detail switch
                    {
                        CanvasDetail.Full => ReadFullNodeOrMark(obj, defaults, nodeIds, infra, dropped, failures, keepUnreadable),
                        CanvasDetail.Listing => ReadListedNode(obj, i, defaults, byName, nodeIds, infra, dropped, failures),
                        _ => ReadNamed(obj, defaults, () => ReadNameNode(obj, defaults), keepUnreadable, KeptBy(obj, failures))
                    });
            }

            var hiddenGroups = new List<Guid>();
            var hiddenObjects = new List<Guid>();
            if (detail == CanvasDetail.Listing)
                ReadHidden(doc, nodeIds, groupIds, infra, dropped, hiddenGroups, hiddenObjects, failures);

            // One line per read, not per wire, so a bad document cannot flood the log.
            if (dropped.Count > 0)
                DebugLog.Debug($"CanvasReader: skipped {dropped.Count} wire source(s) it could not place: {string.Join("; ", dropped.Take(10).Select(d => d.Reason))}{(dropped.Count > 10 ? "; ..." : "")}");

            // The read went on, so no caller will log these: a tool that fails logs its own exception.
            ToolHelpers.LogReadFailures(failures);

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

            // They travel with the snapshot so the views can tell the caller, not only the log.
            return new CanvasSnapshot(doc.DisplayName, solver, detail, nodes, groups, infra, unplacedWires: dropped, hiddenGroupIds: hiddenGroups, hiddenObjectIds: hiddenObjects);
        }

        /// <summary>
        /// What <see cref="ToolHelpers.GetActiveObjects"/> passes over: an object the document holds
        /// but does not show (no attributes, or it does not report itself as in the document), which an
        /// undo can leave behind. It is not listed, so it and the wires into it are noted for the listing
        /// to say what it left out.
        /// </summary>
        private static void ReadHidden(GH_Document doc, HashSet<Guid> nodeIds, HashSet<Guid> groupIds, HashSet<Guid> infra,
            List<UnplacedWire> dropped, List<Guid> hiddenGroups, List<Guid> hiddenObjects, ReadFailures failures)
        {
            foreach (var obj in doc.Objects)
            {
                if (obj == null) continue;
                var id = obj.InstanceGuid;
                if (infra.Contains(id) || nodeIds.Contains(id) || groupIds.Contains(id)) continue;
                if (obj is GH_Group)
                {
                    hiddenGroups.Add(id);
                    continue;
                }
                hiddenObjects.Add(id);
                NodeRead.Try(() =>
                {
                    IEnumerable<IGH_Param> inputs = obj is IGH_Component comp
                        ? comp.Params.Input
                        : obj is IGH_Param param ? new[] { param } : Array.Empty<IGH_Param>();
                    foreach (var source in inputs.SelectMany(i => i.Sources))
                    {
                        // Infrastructure drops out silently, as it does everywhere.
                        var owner = NodeRead.Try(() => source.Attributes?.GetTopLevel?.DocObject?.InstanceGuid, ex =>
                        {
                            failures.Add($"source {source.InstanceGuid} of object {id}", ex);
                            return null;
                        });
                        if (owner.HasValue && infra.Contains(owner.Value)) continue;
                        dropped.Add(new UnplacedWire(id, $"the document holds this object but does not show it on the canvas; the wire comes from {owner?.ToString() ?? "an unknown object"}"));
                    }
                    return true;
                }, ex =>
                {
                    dropped.Add(new UnplacedWire(id, $"the document holds this object but does not show it on the canvas, and its wires could not all be read: {NodeRead.MessageOf(ex)}"));
                    KeptBy(obj, failures)(ex);
                    return false;
                });
            }
        }

        /// <summary>
        /// The health of a live object by the shared rule, for a caller that already holds the object
        /// and needs no snapshot (<c>tree</c>). One that throws when asked is UNREADABLE, and the
        /// exception goes to the log. Must be called on the UI thread.
        /// </summary>
        public static HealthResult Health(IGH_ActiveObject obj)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            return NodeRead.Try(() => ReadHealth(obj), ex =>
            {
                ToolHelpers.LogReadFailure($"the health of object {obj.InstanceGuid} ({obj.GetType().FullName})", ex, obj.InstanceGuid);
                return new HealthResult(HealthStatus.Unreadable, new[] { NodeRead.MessageOf(ex) }, null);
            });
        }

        private static HealthResult ReadHealth(IGH_ActiveObject obj)
        {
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
            HashSet<Guid> nodeIds, HashSet<Guid> infra, List<UnplacedWire> dropped, ReadFailures failures, bool keepUnreadable) =>
            ReadNamed(obj, defaults,
                read: () =>
                {
                    // Kept apart until the read succeeds: an unreadable object reports itself, not
                    // the wires it got through before it threw.
                    var ownDropped = new List<UnplacedWire>();
                    var node = ReadFullNode(obj, defaults, nodeIds, infra, ownDropped, failures);
                    dropped.AddRange(ownDropped);
                    return node;
                },
                keepUnreadable,
                onKept: KeptBy(obj, failures));

        // Third-party code answers every one of these, so each is asked on its own.
        private static CanvasNode ReadListedNode(IGH_DocumentObject obj, int documentIndex,
            Dictionary<Guid, TypeDefaults> defaults, Dictionary<string, TypeDefaults> byName,
            HashSet<Guid> nodeIds, HashSet<Guid> infra, List<UnplacedWire> dropped, ReadFailures failures)
        {
            var parts = new PartReads(KeptBy(obj, failures));
            var nick = parts.Read(NodePart.NickName, () => obj.NickName, null) ?? string.Empty;

            CanvasPort Listed(IGH_Param p, bool withSources) => new CanvasPort
            {
                Name = parts.Read(NodePart.PortNames, () => p.Name, null),
                SourceCount = withSources ? parts.Read(NodePart.Ports, () => p.SourceCount, 0) : 0,
                Sources = withSources
                    ? parts.Read(NodePart.Wires, () => ReadSources(obj.InstanceGuid, p, nodeIds, infra, dropped, failures), new List<PortSource>())
                    : new List<PortSource>()
            };

            var inputs = new List<CanvasPort>();
            var outputs = new List<CanvasPort>();
            var none = new List<IGH_Param>();
            int recipients = 0;
            var level = MessageLevel.None;
            if (obj is IGH_Component comp)
            {
                level = parts.Read(NodePart.MessageLevel, () => ToLevel(comp.RuntimeMessageLevel), MessageLevel.None);
                inputs.AddRange(parts.Read(NodePart.Ports, () => comp.Params.Input, none).Select(p => Listed(p, withSources: true)));
                outputs.AddRange(parts.Read(NodePart.Ports, () => comp.Params.Output, none).Select(p => Listed(p, withSources: false)));
            }
            else if (obj is IGH_Param param)
            {
                // Its own port on both sides, whatever grips it draws: a listing shows wires, not grips.
                var port = Listed(param, withSources: true);
                inputs.Add(port);
                outputs.Add(port);
                recipients = parts.Read(NodePart.Ports, () => param.Recipients.Count, 0);
            }

            var pivot = parts.Read(NodePart.Position, () => obj.Attributes.Pivot, PointF.Empty);
            // No listing prints it. When it cannot be told, the answer is the one that never lets a
            // nickname select what a call removes, and the node says it was assumed.
            var defaultUnread = false;
            var isDefault = NodeRead.Try(() => IsDefaultNickName(obj, defaults), ex =>
            {
                KeptBy(obj, failures)(ex);
                defaultUnread = true;
                return true;
            });
            return new CanvasNode
            {
                Id = obj.InstanceGuid,
                Kind = KindOf(obj),
                DocumentIndex = documentIndex,
                ClassName = obj.GetType().Name,
                Listed = obj is IGH_Component || obj is IGH_Param
                    ? parts.Read(NodePart.Category, () => ListedTypeOf(obj,
                        id => defaults.TryGetValue(id, out var type) ? type : null,
                        name => byName.TryGetValue(name, out var type) ? type : null), null)
                    : null,
                X = pivot.X,
                Y = pivot.Y,
                MessageLevel = level,
                RecipientCount = recipients,
                TypeName = parts.Read(NodePart.Name, () => obj.Name, null) ?? string.Empty,
                NickName = nick,
                NickNameUnread = parts.Unread.ContainsKey(NodePart.NickName),
                IsDefaultNickName = isDefault,
                DefaultNickNameUnread = defaultUnread,
                Inputs = inputs,
                Outputs = outputs,
                Unread = parts.Unread,
                Detail = CanvasDetail.Listing
            };
        }

        /// <summary>
        /// Where one live component or parameter sits on the ribbon, by the rule the listings use, for a
        /// caller that already holds the object and needs no snapshot (<c>info</c>). Must be called on
        /// the UI thread.
        /// </summary>
        public static ListedType ListedTypeOf(IGH_DocumentObject obj)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            TypeDefaults? First(Func<IGH_ObjectProxy, bool> match)
            {
                var proxy = Instances.ComponentServer.ObjectProxies.FirstOrDefault(p => p?.Desc != null && match(p));
                return proxy == null ? null : new TypeDefaults(proxy.Desc);
            }
            return ListedTypeOf(obj, id => First(p => p.Guid == id), name => First(p => p.Desc.Name == name));
        }

        private static ListedType ListedTypeOf(IGH_DocumentObject obj, Func<Guid, TypeDefaults?> byId, Func<string, TypeDefaults?> byName)
        {
            (string, string)? Place(TypeDefaults? type) => type.HasValue ? (type.Value.Category, type.Value.SubCategory) : null;
            return ListedType.Of(
                isParameter: !(obj is IGH_Component),
                byId: Place(byId(obj.ComponentGuid)),
                byName: () => obj.Name is { } name ? Place(byName(name)) : null,
                own: () => (obj.Category, obj.SubCategory));
        }

        private static Action<Exception> KeptBy(IGH_DocumentObject obj, ReadFailures failures) =>
            ex => failures.Add($"object {obj.InstanceGuid} ({obj.GetType().FullName})", ex, obj.InstanceGuid);

        // The rule for a failed read, given what names this object. Its id is the one thing that is
        // not guarded: Grasshopper itself cannot hold an object that has none.
        private static CanvasNode ReadNamed(IGH_DocumentObject obj, Dictionary<Guid, TypeDefaults> defaults,
            Func<CanvasNode> read, bool keepUnreadable, Action<Exception> onKept) =>
            NodeRead.Read(obj.InstanceGuid, KindOf(obj), obj is IGH_ActiveObject, read,
                nickName: () => obj.NickName,
                typeName: () => obj.Name,
                category: () => CategoryOf(obj, defaults),
                keepUnreadable: keepUnreadable,
                onKept: onKept,
                isDefaultNickName: () => IsDefaultNickName(obj, defaults));

        private static CanvasNode ReadFullNode(IGH_DocumentObject obj, Dictionary<Guid, TypeDefaults> defaults,
            HashSet<Guid> nodeIds, HashSet<Guid> infra, List<UnplacedWire> dropped, ReadFailures failures)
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
                foreach (var p in comp.Params.Input) inputs.Add(ReadPort(obj.InstanceGuid, p, nodeIds, infra, dropped, failures));
                foreach (var p in comp.Params.Output) outputs.Add(ReadPort(obj.InstanceGuid, p, nodeIds, infra, dropped, failures));
            }
            else if (obj is IGH_Param param)
            {
                // A parameter object is its own port on both sides. Read once, or a wire into it
                // that cannot be placed would be counted twice.
                var port = ReadPort(obj.InstanceGuid, param, nodeIds, infra, dropped, failures);
                if (CanvasNode.ParameterHasInput(param.Attributes?.HasInputGrip, param.SourceCount))
                    inputs.Add(port);
                if (CanvasNode.ParameterHasOutput(param.Attributes?.HasOutputGrip, param.Recipients.Count, param is GH_ClusterOutputHook))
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

        private static List<PortSource> ReadSources(Guid ownerId, IGH_Param p, HashSet<Guid> nodeIds, HashSet<Guid> infra,
            List<UnplacedWire> dropped, ReadFailures failures)
        {
            var sources = new List<PortSource>();
            foreach (var s in p.Sources)
            {
                // Placing a source asks the object at the other end. When that throws, the wire is
                // lost, not this port's own object, which is healthy.
                var source = NodeRead.Try(() => PlaceSource(ownerId, p, s, nodeIds, infra, dropped), ex =>
                {
                    dropped.Add(new UnplacedWire(ownerId, $"{LabelOf(p)} source {s.InstanceGuid} could not be read: {NodeRead.MessageOf(ex)}"));
                    failures.Add($"source {s.InstanceGuid} of {LabelOf(p)}", ex);
                    return null;
                });
                if (source != null) sources.Add(source);
            }
            return sources;
        }

        // For a message about something else that went wrong, so it must not throw itself.
        private static string LabelOf(IGH_Param p) => NodeRead.Try(() => $"'{p.NickName}'", _ => $"port {p.InstanceGuid}");

        private static CanvasPort ReadPort(Guid ownerId, IGH_Param p, HashSet<Guid> nodeIds, HashSet<Guid> infra, List<UnplacedWire> dropped, ReadFailures failures)
        {
            var sources = ReadSources(ownerId, p, nodeIds, infra, dropped, failures);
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
        private static PortSource PlaceSource(Guid ownerId, IGH_Param p, IGH_Param s, HashSet<Guid> nodeIds, HashSet<Guid> infra, List<UnplacedWire> dropped)
        {
            var owner = s.Attributes?.GetTopLevel?.DocObject;
            if (owner == null)
            {
                dropped.Add(new UnplacedWire(ownerId, $"{LabelOf(p)} source {s.InstanceGuid} has no attributes or owner"));
                return null;
            }
            // Infrastructure is not a node and drops out silently, by design.
            if (infra.Contains(owner.InstanceGuid)) return null;
            if (!nodeIds.Contains(owner.InstanceGuid))
            {
                dropped.Add(new UnplacedWire(ownerId, $"{LabelOf(p)} source owner {owner.InstanceGuid} is not on the canvas"));
                return null;
            }
            int index = owner is IGH_Component sc ? sc.Params.Output.IndexOf(s) : -1;
            if (owner is IGH_Component && index < 0)
            {
                dropped.Add(new UnplacedWire(ownerId, $"{LabelOf(p)} source {s.InstanceGuid} is not an output of its owner {owner.InstanceGuid}"));
                return null;
            }
            return new PortSource(owner.InstanceGuid, index);
        }

        private static CanvasGroup ReadGroup(GH_Document doc, GH_Group g, int documentIndex, CanvasDetail detail, HashSet<Guid> nodeIds, HashSet<Guid> groupIds,
            HashSet<Guid> infra, ReadFailures failures)
        {
            var members = new List<Guid>();
            var children = new List<Guid>();
            var ids = g.ObjectIDs ?? new List<Guid>();
            foreach (var id in ids)
            {
                if (nodeIds.Contains(id)) { if (!members.Contains(id)) members.Add(id); }
                else if (groupIds.Contains(id) && id != g.InstanceGuid) { if (!children.Contains(id)) children.Add(id); }
            }

            // Computed from the members' own bounds, so a member can throw here. Only a listing prints
            // them; elsewhere they order the group.
            var parts = new PartReads(ex => failures.Add($"the position of group {g.InstanceGuid}", ex));
            var bounds = parts.Read(NodePart.Bounds, () => g.Attributes?.Bounds ?? RectangleF.Empty, RectangleF.Empty);
            bool listing = detail == CanvasDetail.Listing;
            var listed = listing ? ids.Where(id => !infra.Contains(id)).ToList() : new List<Guid>();
            return new CanvasGroup
            {
                Id = g.InstanceGuid,
                NickName = g.NickName ?? string.Empty,
                X = bounds.X,
                Y = bounds.Y,
                MemberIds = members,
                ChildGroupIds = children,
                DocumentIndex = documentIndex,
                ClassName = g.GetType().Name,
                TypeName = g.Name ?? string.Empty,
                Pivot = listing ? parts.Read(NodePart.Position, () => g.Attributes.Pivot, PointF.Empty) : PointF.Empty,
                ListedIds = listed,
                // Asked of the document, as group_remove does, and not of the snapshot: an object it holds
                // but does not show is not one that is gone.
                StaleIds = listed.Distinct().Where(id => !nodeIds.Contains(id) && !groupIds.Contains(id) && doc.FindObject(id, true) == null).ToList(),
                Color = listing ? ColorTranslator.ToHtml(g.Colour) : string.Empty,
                Bounds = bounds,
                Unread = parts.Unread
            };
        }

        /// <summary>What the component server says about an installed type.</summary>
        private readonly struct TypeDefaults
        {
            public TypeDefaults(IGH_InstanceDescription type)
            {
                NickName = type.NickName;
                Category = type.Category;
                SubCategory = type.SubCategory;
            }

            public string NickName { get; }
            public string Category { get; }
            public string SubCategory { get; }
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
                if (!d.ContainsKey(p.Guid)) d[p.Guid] = new TypeDefaults(p.Desc);
            }
            return d;
        }

        // The first type of each name, for an object whose own type is not installed.
        private static Dictionary<string, TypeDefaults> ReadTypesByName()
        {
            var d = new Dictionary<string, TypeDefaults>(StringComparer.Ordinal);
            foreach (var p in Instances.ComponentServer.ObjectProxies)
                if (p?.Desc?.Name != null && !d.ContainsKey(p.Desc.Name)) d[p.Desc.Name] = new TypeDefaults(p.Desc);
            return d;
        }
    }
}
