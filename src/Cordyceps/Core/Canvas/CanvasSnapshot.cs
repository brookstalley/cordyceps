using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>How much of the document a <see cref="CanvasSnapshot"/> holds.</summary>
    public enum CanvasDetail
    {
        /// <summary>
        /// Ids, kinds, type names, nicknames, default-nickname flags, groups and infrastructure only:
        /// enough to resolve names, cheap enough to build on every call that takes an id.
        /// </summary>
        Names,

        /// <summary>
        /// What the listing actions print: names, types, positions, message level, ports and wires;
        /// no values, messages, data counts or solver state. Each part of an object is read on its
        /// own, so one that throws costs that part only (<see cref="CanvasNode.Unread"/>).
        /// </summary>
        Listing,

        /// <summary>Everything, including ports, wires, messages, values and solver state.</summary>
        Full
    }

    /// <summary>A part of an object that <see cref="CanvasDetail.Listing"/> reads on its own.</summary>
    public enum NodePart
    {
        Name,
        NickName,
        Position,

        /// <summary>The ribbon tab and panel.</summary>
        Category,
        MessageLevel,

        /// <summary>Which ports the object has, and their counts.</summary>
        Ports,
        PortNames,

        /// <summary>What is wired into a port.</summary>
        Wires,

        /// <summary>A group's bounds, which are drawn from its members' own.</summary>
        Bounds
    }

    /// <summary>What kind of object a node is; decides how its value is shown.</summary>
    public enum NodeKind
    {
        Component,
        Parameter,
        Slider,
        Toggle,
        ValueList,
        Panel,

        /// <summary>Anything else on the canvas that is not a group (a scribble, a sketch).</summary>
        Other
    }

    /// <summary>
    /// Where an object stands in the solution. Grasshopper's intermediate phases (blank, collecting,
    /// computing) all read as <see cref="NotComputed"/>: the object's data is not from a finished solve.
    /// </summary>
    public enum NodePhase
    {
        Computed,
        NotComputed,
        Failed
    }

    /// <summary>The highest runtime message level an object carries. Remarks never change a status.</summary>
    public enum MessageLevel
    {
        None,
        Remark,
        Warning,
        Error
    }

    /// <summary>The document's solver switches, as the last read found them.</summary>
    public sealed class SolverFlags
    {
        /// <summary>This document's own enabled flag (<c>GH_Document.Enabled</c>).</summary>
        public bool DocumentEnabled { get; init; } = true;

        /// <summary>Grasshopper's global switch (<c>GH_Document.EnableSolutions</c>).</summary>
        public bool SolutionsEnabled { get; init; } = true;

        /// <summary>
        /// The document's last solution was aborted (the human pressed Escape, or something asked
        /// Grasshopper to abort), as the solve record captured it at <c>SolutionEnd</c>.
        /// </summary>
        public bool LastSolutionAborted { get; init; }

        /// <summary>Both switches are on, so counts can be current.</summary>
        public bool IsOn => DocumentEnabled && SolutionsEnabled;
    }

    /// <summary>
    /// One wire arriving at an input: the node it comes from and which of that node's outputs.
    /// </summary>
    public sealed class PortSource
    {
        public PortSource(Guid nodeId, int outputIndex)
        {
            NodeId = nodeId;
            OutputIndex = outputIndex;
        }

        public Guid NodeId { get; }

        /// <summary>
        /// Index into the source component's outputs; -1 when the source is a parameter object,
        /// whose one output is itself.
        /// </summary>
        public int OutputIndex { get; }
    }

    /// <summary>A wire the reader found on a port but could not place on the canvas.</summary>
    public sealed class UnplacedWire
    {
        public UnplacedWire(Guid targetId, string reason)
        {
            TargetId = targetId;
            Reason = reason ?? string.Empty;
        }

        /// <summary>The object whose port the wire arrives at.</summary>
        public Guid TargetId { get; }

        /// <summary>The port, the source's id and why it could not be placed.</summary>
        public string Reason { get; }
    }

    /// <summary>One input or output port. On a parameter object, the parameter is its own port.</summary>
    public sealed class CanvasPort
    {
        /// <summary>The port's name; null at Listing detail when it could not be read.</summary>
        public string Name { get; init; } = string.Empty;
        public string NickName { get; init; } = string.Empty;
        public bool Optional { get; init; }
        public DataMappingChoice Mapping { get; init; }
        public bool Simplify { get; init; }
        public bool Reverse { get; init; }

        /// <summary>
        /// Grasshopper's own source count, infrastructure sources included. The DISCONNECTED rule
        /// reads this rather than <see cref="Sources"/> so it says exactly what <c>status</c> says.
        /// </summary>
        public int SourceCount { get; init; }

        /// <summary>Items in the port's volatile data (from the last solution; not forced).</summary>
        public int VolatileCount { get; init; }

        /// <summary>Wires into this port, in Grasshopper's order, with infrastructure sources removed.</summary>
        public IReadOnlyList<PortSource> Sources { get; init; } = Array.Empty<PortSource>();

        /// <summary>The modifiers in words, in a fixed order: graft, flatten, simplify, reverse.</summary>
        public IReadOnlyList<string> ModifierWords
        {
            get
            {
                var words = new List<string>();
                if (Mapping == DataMappingChoice.Graft) words.Add("graft");
                if (Mapping == DataMappingChoice.Flatten) words.Add("flatten");
                if (Simplify) words.Add("simplify");
                if (Reverse) words.Add("reverse");
                return words;
            }
        }
    }

    /// <summary>
    /// Where an object's type sits on the ribbon, as <c>gh_canvas</c> <c>list</c> and <c>find</c> print
    /// it and as <c>list category=</c> compares it: a caller filters by the tab it was shown.
    /// </summary>
    public sealed class ListedType
    {
        /// <summary>A parameter object's tab and panel when no installed type gives them.</summary>
        private const string ParameterTab = "Params", ParameterPanel = "Unknown";

        private ListedType(string category, string subCategory)
        {
            Category = category;
            SubCategory = subCategory;
        }

        public string Category { get; }
        public string SubCategory { get; }

        /// <summary>
        /// The installed type with the object's component id comes first, then the one with its name, then what the object says of itself. A parameter object is not asked: it is under Params.
        /// </summary>
        public static ListedType Of(bool isParameter, (string Category, string SubCategory)? byId,
            Func<(string Category, string SubCategory)?> byName, Func<(string Category, string SubCategory)> own)
        {
            if (byName == null) throw new ArgumentNullException(nameof(byName));
            if (own == null) throw new ArgumentNullException(nameof(own));

            var shown = byId ?? byName();
            // Asked only when needed: it is third-party code.
            (string Category, string SubCategory) fallback = isParameter
                ? (ParameterTab, ParameterPanel)
                : shown?.Category == null || shown?.SubCategory == null ? own() : default;
            return new ListedType(shown?.Category ?? fallback.Category, shown?.SubCategory ?? fallback.SubCategory);
        }
    }

    /// <summary>One canvas object that is not a group and not Cordyceps infrastructure.</summary>
    public sealed class CanvasNode
    {
        public Guid Id { get; init; }
        public NodeKind Kind { get; init; }

        /// <summary>The object's type as Grasshopper names it: "Addition", "Number Slider", "Panel".</summary>
        public string TypeName { get; init; } = string.Empty;

        public string NickName { get; init; } = string.Empty;

        /// <summary>
        /// The ribbon tab the object's type comes from ("Curve", "Params", a plugin's tab). Full
        /// detail only; empty when unknown.
        /// </summary>
        public string Category { get; init; } = string.Empty;

        /// <summary>The nickname is the type's default (its proxy nickname or its name).</summary>
        public bool IsDefaultNickName { get; init; }

        /// <summary>The object's pivot on the canvas.</summary>
        public float X { get; init; }
        public float Y { get; init; }

        /// <summary>Disabled (Grasshopper's "Enable" unticked).</summary>
        public bool Locked { get; init; }

        /// <summary>Preview turned off; null when the object has no preview at all.</summary>
        public bool? PreviewHidden { get; init; }

        /// <summary>
        /// False for an object that is not an active object (a scribble, a sketch): it never takes
        /// part in a solution, so <see cref="Phase"/> (left at <see cref="NodePhase.NotComputed"/>) says
        /// nothing about it and it is never "not solved". Health reports such an object as OK.
        /// </summary>
        public bool HasSolveState { get; init; } = true;

        /// <summary>
        /// How much of the object was read. A <see cref="CanvasDetail.Names"/> node carries no ports,
        /// messages or phase, so health must not be asked of it.
        /// </summary>
        public CanvasDetail Detail { get; init; } = CanvasDetail.Full;

        /// <summary>
        /// Why the object could not be read, or null when it was. An unreadable node holds its identity
        /// (id, kind, type name, nickname, category) and nothing else: no ports, so wires into it are
        /// unknown, and no messages, so its health is <see cref="HealthStatus.Unreadable"/>. Only a
        /// reader asked to keep such objects produces them.
        /// </summary>
        public string ReadError { get; init; }

        /// <summary>True when the nickname is empty because asking for it threw.</summary>
        public bool NickNameUnread { get; init; }

        /// <summary>
        /// True when asking whether the nickname is the type's default threw, so
        /// <see cref="IsDefaultNickName"/> is true by assumption, not because it is known.
        /// </summary>
        public bool DefaultNickNameUnread { get; init; }

        /// <summary>Listing detail: the object's place in the document, counted across objects and groups.</summary>
        public int DocumentIndex { get; init; }

        /// <summary>Listing detail: the name of the .NET class.</summary>
        public string ClassName { get; init; } = string.Empty;

        /// <summary>
        /// Listing detail: the type's place on the ribbon; null for an object that is neither a
        /// component nor a parameter, and when it could not be read.
        /// </summary>
        public ListedType Listed { get; init; }

        /// <summary>Listing detail: how many inputs a parameter object feeds, infrastructure included.</summary>
        public int RecipientCount { get; init; }

        /// <summary>
        /// Listing detail: the parts that could not be read, each with its error. What they fill is
        /// left at its default, and the rest of the object is as read.
        /// </summary>
        public IReadOnlyDictionary<NodePart, string> Unread { get; init; } = NothingUnread;

        internal static readonly IReadOnlyDictionary<NodePart, string> NothingUnread = new Dictionary<NodePart, string>();

        public NodePhase Phase { get; init; } = NodePhase.NotComputed;
        public MessageLevel MessageLevel { get; init; }
        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();

        /// <summary>
        /// A control's value in invariant text: a slider's number, a toggle's <c>true</c>/<c>false</c>,
        /// a value list's selected item name. Null for anything else, and for a list with nothing selected.
        /// </summary>
        public string ValueText { get; init; }

        /// <summary>A slider's minimum and maximum in invariant text; null for anything else.</summary>
        public string SliderMin { get; init; }
        public string SliderMax { get; init; }

        /// <summary>
        /// An unwired panel's own text, capped at <see cref="CanvasText.PanelTextCap"/> characters;
        /// null for a wired panel (its stored text is not what it shows) and for anything else.
        /// </summary>
        public string PanelText { get; init; }
        public bool PanelTextTruncated { get; init; }

        /// <summary>
        /// Inputs in port order. A parameter object has itself as its one input: always at Listing
        /// detail, and when <see cref="ParameterHasInput"/> says so at Full.
        /// </summary>
        public IReadOnlyList<CanvasPort> Inputs { get; init; } = Array.Empty<CanvasPort>();

        /// <summary>
        /// Outputs in port order. A parameter object has itself as its one output: always at Listing
        /// detail, and when <see cref="ParameterHasOutput"/> says so at Full.
        /// </summary>
        public IReadOnlyList<CanvasPort> Outputs { get; init; } = Array.Empty<CanvasPort>();

        public bool IsControl => Kind == NodeKind.Slider || Kind == NodeKind.Toggle || Kind == NodeKind.ValueList;

        /// <summary>A parameter object (a plain parameter, a control or a panel), not a component.</summary>
        public bool IsParameterObject => Kind == NodeKind.Parameter || Kind == NodeKind.Panel || IsControl;

        /// <summary>
        /// Whether a parameter object is recorded with an input: it draws an input grip (null: no
        /// attributes to ask, so assume it does), or a wire arrives at it anyway. Controls draw no
        /// grip, but a wire made by code can still feed one, and a wire that exists is never left out.
        /// </summary>
        public static bool ParameterHasInput(bool? hasInputGrip, int sourceCount) =>
            hasInputGrip != false || sourceCount > 0;

        /// <summary>
        /// The output half of <see cref="ParameterHasInput"/>. A viewer such as Quick Graph draws no
        /// output grip, so nothing can be wired from it on the canvas. A cluster output hook draws none
        /// either, but what it receives is what the cluster gives out, so it has an output.
        /// </summary>
        public static bool ParameterHasOutput(bool? hasOutputGrip, int recipientCount, bool isClusterOutput) =>
            hasOutputGrip != false || recipientCount > 0 || isClusterOutput;

        /// <summary>The output a <see cref="PortSource"/> on another node names; null when out of range.</summary>
        public CanvasPort OutputFor(int outputIndex)
        {
            int i = outputIndex < 0 ? 0 : outputIndex;
            return i < Outputs.Count ? Outputs[i] : null;
        }
    }

    /// <summary>A canvas group that is not Cordyceps infrastructure.</summary>
    public sealed class CanvasGroup
    {
        public Guid Id { get; init; }
        public string NickName { get; init; } = string.Empty;

        /// <summary>The top-left corner of the group's bounds (a group's own pivot is not meaningful).</summary>
        public float X { get; init; }
        public float Y { get; init; }

        /// <summary>Non-group objects directly in the group, in the group's own order.</summary>
        public IReadOnlyList<Guid> MemberIds { get; init; } = Array.Empty<Guid>();

        /// <summary>Groups directly in this group, in the group's own order.</summary>
        public IReadOnlyList<Guid> ChildGroupIds { get; init; } = Array.Empty<Guid>();

        /// <summary>Listing detail: the group's place in the document, counted across objects and groups.</summary>
        public int DocumentIndex { get; init; }

        /// <summary>Listing detail: the name of the .NET class, and the type's own name.</summary>
        public string ClassName { get; init; } = string.Empty;
        public string TypeName { get; init; } = string.Empty;

        /// <summary>Listing detail: the group's own pivot, which <c>list</c> prints for every object.</summary>
        public PointF Pivot { get; init; }

        /// <summary>
        /// Listing detail: every id the group holds, as it holds them, Cordyceps' infrastructure left
        /// out. Grasshopper keeps the id of a deleted object, so one may name nothing.
        /// </summary>
        public IReadOnlyList<Guid> ListedIds { get; init; } = Array.Empty<Guid>();

        /// <summary>
        /// Listing detail: those of <see cref="ListedIds"/> the document holds no object for, each once.
        /// </summary>
        public IReadOnlyList<Guid> StaleIds { get; init; } = Array.Empty<Guid>();

        /// <summary>Listing detail: the colour as HTML text (<c>#96C8FF</c>, or a colour's name).</summary>
        public string Color { get; init; } = string.Empty;

        /// <summary>Listing detail: the bounds; empty when they could not be read (<see cref="Unread"/>).</summary>
        public RectangleF Bounds { get; init; }

        /// <summary>Listing detail: the parts that could not be read, each with its error.</summary>
        public IReadOnlyDictionary<NodePart, string> Unread { get; init; } = CanvasNode.NothingUnread;
    }

    /// <summary>One wire between two nodes.</summary>
    public sealed class CanvasWire
    {
        public CanvasWire(Guid sourceId, int sourceOutput, Guid targetId, int targetInput)
        {
            SourceId = sourceId;
            SourceOutput = sourceOutput;
            TargetId = targetId;
            TargetInput = targetInput;
        }

        public Guid SourceId { get; }

        /// <summary>The source's output index; -1 for a parameter object.</summary>
        public int SourceOutput { get; }

        public Guid TargetId { get; }
        public int TargetInput { get; }
    }

    /// <summary>
    /// An immutable, host-free picture of one Grasshopper document, read once per call on the UI
    /// thread by <c>CanvasReader</c> and consumed within that call. Its records never change, but
    /// derived lookups such as effective group members are computed on first use and cached without
    /// locking, so a snapshot is not for sharing across threads. Wires are recorded once, on
    /// the receiving input; upstream and downstream are both derived from them. Groups may overlap
    /// and nest under several parents, so membership and nesting are multimaps, and every walk over
    /// them carries a seen-set.
    /// </summary>
    public sealed class CanvasSnapshot : IObjectIndex
    {
        private static readonly IReadOnlyList<Guid> NoIds = Array.Empty<Guid>();

        private readonly Dictionary<Guid, CanvasNode> _nodeById = new Dictionary<Guid, CanvasNode>();
        private readonly Dictionary<Guid, CanvasGroup> _groupById = new Dictionary<Guid, CanvasGroup>();
        private readonly Dictionary<Guid, ObjectEntry> _entryById = new Dictionary<Guid, ObjectEntry>();
        private readonly List<ObjectEntry> _entries = new List<ObjectEntry>();
        private readonly Dictionary<string, List<ObjectEntry>> _byNickname = new Dictionary<string, List<ObjectEntry>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ObjectEntry>> _byGroupName = new Dictionary<string, List<ObjectEntry>>(StringComparer.Ordinal);
        private readonly HashSet<Guid> _infrastructure;
        private readonly GuidPrefixIndex _prefixes;
        private readonly SolverFlags _solver;
        private readonly IReadOnlyList<CanvasWire> _wires;

        private readonly Dictionary<Guid, List<Guid>> _upstream = new Dictionary<Guid, List<Guid>>();
        private readonly Dictionary<Guid, List<Guid>> _downstream = new Dictionary<Guid, List<Guid>>();
        private readonly Dictionary<Guid, List<CanvasWire>> _wiresInto = new Dictionary<Guid, List<CanvasWire>>();
        private readonly Dictionary<Guid, List<CanvasWire>> _wiresFrom = new Dictionary<Guid, List<CanvasWire>>();
        private readonly Dictionary<Guid, List<Guid>> _groupsOfNode = new Dictionary<Guid, List<Guid>>();
        private readonly Dictionary<Guid, List<Guid>> _parentsOfGroup = new Dictionary<Guid, List<Guid>>();
        private readonly Dictionary<Guid, IReadOnlyCollection<Guid>> _effective = new Dictionary<Guid, IReadOnlyCollection<Guid>>();
        private readonly Dictionary<Guid, List<Guid>> _topGroupsOfNode = new Dictionary<Guid, List<Guid>>();

        public CanvasSnapshot(
            string documentName,
            SolverFlags solver,
            CanvasDetail detail,
            IEnumerable<CanvasNode> nodes,
            IEnumerable<CanvasGroup> groups,
            IEnumerable<Guid> infrastructure,
            int unreadWires = 0,
            IReadOnlyList<UnplacedWire> unplacedWires = null,
            IReadOnlyList<Guid> hiddenGroupIds = null,
            IReadOnlyList<Guid> hiddenObjectIds = null)
        {
            if (unreadWires < 0) throw new ArgumentOutOfRangeException(nameof(unreadWires), "cannot be negative");
            DocumentName = documentName ?? string.Empty;
            UnplacedWires = unplacedWires ?? Array.Empty<UnplacedWire>();
            UnreadWires = unplacedWires?.Count ?? unreadWires;
            HiddenGroupIds = hiddenGroupIds ?? Array.Empty<Guid>();
            HiddenObjectIds = hiddenObjectIds ?? Array.Empty<Guid>();
            _solver = solver ?? new SolverFlags();
            Detail = detail;
            _infrastructure = new HashSet<Guid>(infrastructure ?? Enumerable.Empty<Guid>());

            // Infrastructure never enters the snapshot, whoever built the lists.
            var nodeList = new List<CanvasNode>();
            foreach (var n in nodes ?? Enumerable.Empty<CanvasNode>())
            {
                if (n == null || _infrastructure.Contains(n.Id) || _nodeById.ContainsKey(n.Id)) continue;
                _nodeById[n.Id] = n;
                nodeList.Add(n);
            }
            var groupList = new List<CanvasGroup>();
            foreach (var g in groups ?? Enumerable.Empty<CanvasGroup>())
            {
                if (g == null || _infrastructure.Contains(g.Id) || _groupById.ContainsKey(g.Id) || _nodeById.ContainsKey(g.Id)) continue;
                _groupById[g.Id] = g;
                groupList.Add(g);
            }
            Nodes = nodeList;
            Groups = groupList;

            foreach (var n in nodeList)
            {
                var e = new ObjectEntry(n.Id, n.NickName, n.IsDefaultNickName, n.TypeName, isGroup: false, nickNameUnread: n.NickNameUnread,
                    defaultNickNameUnread: n.DefaultNickNameUnread);
                AddEntry(e);
                if (!string.IsNullOrEmpty(n.NickName)) Bucket(_byNickname, n.NickName).Add(e);
            }
            foreach (var g in groupList)
            {
                var e = new ObjectEntry(g.Id, g.NickName, ObjectEntry.IsDefaultGroupName(g.NickName), ObjectEntry.GroupTypeName, isGroup: true);
                AddEntry(e);
                if (!string.IsNullOrEmpty(g.NickName)) Bucket(_byGroupName, g.NickName).Add(e);
            }
            _prefixes = new GuidPrefixIndex(_entries.Select(e => e.Id));

            _wires = BuildWires(nodeList);
            BuildGroupMaps(groupList);
            TopLevelGroups = FindTopLevelGroups(groupList);
            foreach (var top in TopLevelGroups)
                foreach (var m in EffectiveMembers(top.Id))
                    Bucket(_topGroupsOfNode, m).Add(top.Id);
        }

        public string DocumentName { get; }

        /// <summary>
        /// Wire sources the reader found on a port but could not place on the canvas (no owner, an
        /// owner that is not a canvas node, a source that is not an output of its owner, or one that
        /// threw when asked). Those
        /// wires are absent from <see cref="Wires"/>, so an input fed only by them looks unfed;
        /// every view that prints wiring says so when this is not zero. Wires from Cordyceps'
        /// infrastructure are dropped by design and are not counted.
        /// </summary>
        public int UnreadWires { get; }

        /// <summary>The wires <see cref="UnreadWires"/> counts, one by one, when the reader gave them.</summary>
        public IReadOnlyList<UnplacedWire> UnplacedWires { get; }

        /// <summary>
        /// Listing detail: groups the document holds but does not show on the canvas, which are not in
        /// <see cref="Groups"/>.
        /// </summary>
        public IReadOnlyList<Guid> HiddenGroupIds { get; }

        /// <summary>
        /// Listing detail: objects other than groups that the document holds but does not show on the
        /// canvas, which are not in <see cref="Nodes"/>.
        /// </summary>
        public IReadOnlyList<Guid> HiddenObjectIds { get; }

        /// <summary>The solver switches. Full detail only: a Names snapshot never read them.</summary>
        public SolverFlags Solver
        {
            get { RequireFull(nameof(Solver)); return _solver; }
        }

        public CanvasDetail Detail { get; }

        /// <summary>Every node, in document order.</summary>
        public IReadOnlyList<CanvasNode> Nodes { get; }

        /// <summary>Every group, in document order.</summary>
        public IReadOnlyList<CanvasGroup> Groups { get; }

        /// <summary>Every wire between two nodes, in node order then input order.</summary>
        /// <remarks>Not at Names detail, which never read ports.</remarks>
        public IReadOnlyList<CanvasWire> Wires
        {
            get
            {
                if (Detail == CanvasDetail.Names) RequireFull(nameof(Wires));
                return _wires;
            }
        }

        /// <summary>
        /// Groups that sit inside no other group, in document order. A group reachable only through a
        /// nesting cycle is promoted (the first such group in document order), so no group vanishes.
        /// </summary>
        public IReadOnlyList<CanvasGroup> TopLevelGroups { get; }

        public CanvasNode Node(Guid id) => _nodeById.TryGetValue(id, out var n) ? n : null;
        public CanvasGroup Group(Guid id) => _groupById.TryGetValue(id, out var g) ? g : null;

        /// <summary>Nodes wired into this one, each once, in wire order.</summary>
        public IReadOnlyList<Guid> Upstream(Guid nodeId)
        {
            RequireFull(nameof(Upstream));
            return _upstream.TryGetValue(nodeId, out var l) ? l : NoIds;
        }

        /// <summary>Nodes this one feeds, each once, in wire order.</summary>
        public IReadOnlyList<Guid> Downstream(Guid nodeId)
        {
            RequireFull(nameof(Downstream));
            return _downstream.TryGetValue(nodeId, out var l) ? l : NoIds;
        }

        /// <summary>Wires arriving at this node, by input and then in Grasshopper's source order.</summary>
        public IReadOnlyList<CanvasWire> WiresInto(Guid nodeId)
        {
            RequireFull(nameof(WiresInto));
            return _wiresInto.TryGetValue(nodeId, out var l) ? l : (IReadOnlyList<CanvasWire>)Array.Empty<CanvasWire>();
        }

        /// <summary>Wires leaving this node, by output and then by receiving node in document order.</summary>
        public IReadOnlyList<CanvasWire> WiresFrom(Guid nodeId)
        {
            RequireFull(nameof(WiresFrom));
            return _wiresFrom.TryGetValue(nodeId, out var l)
                ? l.OrderBy(w => w.SourceOutput).ToList() // stable, so document order holds within an output
                : (IReadOnlyList<CanvasWire>)Array.Empty<CanvasWire>();
        }

        /// <summary>Groups that directly contain this node, in document order.</summary>
        public IReadOnlyList<Guid> GroupsOf(Guid nodeId) => _groupsOfNode.TryGetValue(nodeId, out var l) ? l : NoIds;

        /// <summary>Groups that directly contain this group, in document order.</summary>
        public IReadOnlyList<Guid> ParentsOf(Guid groupId) => _parentsOfGroup.TryGetValue(groupId, out var l) ? l : NoIds;

        /// <summary>Top-level groups that contain this node directly or through nested groups.</summary>
        public IReadOnlyList<Guid> TopLevelGroupsOf(Guid nodeId) => _topGroupsOfNode.TryGetValue(nodeId, out var l) ? l : NoIds;

        /// <summary>Every node in a group, its nested groups' nodes included; safe on nesting cycles.</summary>
        public IReadOnlyCollection<Guid> EffectiveMembers(Guid groupId)
        {
            if (_effective.TryGetValue(groupId, out var cached)) return cached;

            var result = new HashSet<Guid>();
            var seen = new HashSet<Guid>();
            var stack = new Stack<Guid>();
            stack.Push(groupId);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (!seen.Add(id) || !_groupById.TryGetValue(id, out var g)) continue;
                foreach (var m in g.MemberIds)
                    if (_nodeById.ContainsKey(m)) result.Add(m);
                foreach (var c in g.ChildGroupIds)
                    stack.Push(c);
            }
            _effective[groupId] = result;
            return result;
        }

        // ---- IObjectIndex ----

        public ObjectEntry Find(Guid id) => _entryById.TryGetValue(id, out var e) ? e : null;

        public IReadOnlyList<ObjectEntry> WithNickname(string nickname) =>
            nickname != null && _byNickname.TryGetValue(nickname, out var l) ? l : (IReadOnlyList<ObjectEntry>)Array.Empty<ObjectEntry>();

        public IReadOnlyList<ObjectEntry> WithGroupName(string name) =>
            name != null && _byGroupName.TryGetValue(name, out var l) ? l : (IReadOnlyList<ObjectEntry>)Array.Empty<ObjectEntry>();

        public IReadOnlyList<ObjectEntry> WithPrefix(string prefix) =>
            _prefixes.StartingWith(prefix).Select(id => _entryById[id]).ToList();

        public bool IsInfrastructure(Guid id) => _infrastructure.Contains(id);

        public IEnumerable<ObjectEntry> Entries => _entries;

        // ---- construction ----

        /// <summary>
        /// Refuse a snapshot read at another detail, for a view that prints what only
        /// <see cref="CanvasDetail.Listing"/> fills and would otherwise print defaults as if read.
        /// </summary>
        internal void RequireListing(string view)
        {
            if (Detail != CanvasDetail.Listing)
                throw new InvalidOperationException($"{view} needs a snapshot read at Listing detail, but this one was read at {Detail} detail.");
        }

        private void RequireFull(string member)
        {
            if (Detail != CanvasDetail.Full)
                throw new InvalidOperationException(
                    $"CanvasSnapshot.{member} needs Full detail, but this snapshot was read at {Detail} detail.");
        }

        private void AddEntry(ObjectEntry e)
        {
            _entryById[e.Id] = e;
            _entries.Add(e);
        }

        private static List<V> Bucket<K, V>(Dictionary<K, List<V>> map, K key)
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = new List<V>();
            return list;
        }

        private static void AddOnce(Dictionary<Guid, List<Guid>> map, Guid key, Guid value)
        {
            var list = Bucket(map, key);
            if (!list.Contains(value)) list.Add(value);
        }

        private List<CanvasWire> BuildWires(List<CanvasNode> nodes)
        {
            var wires = new List<CanvasWire>();
            foreach (var n in nodes)
            {
                for (int i = 0; i < n.Inputs.Count; i++)
                {
                    foreach (var s in n.Inputs[i].Sources)
                    {
                        if (!_nodeById.ContainsKey(s.NodeId)) continue;
                        var wire = new CanvasWire(s.NodeId, s.OutputIndex, n.Id, i);
                        wires.Add(wire);
                        Bucket(_wiresInto, n.Id).Add(wire);
                        Bucket(_wiresFrom, s.NodeId).Add(wire);
                        AddOnce(_upstream, n.Id, s.NodeId);
                        AddOnce(_downstream, s.NodeId, n.Id);
                    }
                }
            }
            return wires;
        }

        private void BuildGroupMaps(List<CanvasGroup> groups)
        {
            foreach (var g in groups)
            {
                foreach (var m in g.MemberIds)
                    if (_nodeById.ContainsKey(m)) AddOnce(_groupsOfNode, m, g.Id);
                foreach (var c in g.ChildGroupIds)
                    if (c != g.Id && _groupById.ContainsKey(c)) AddOnce(_parentsOfGroup, c, g.Id);
            }
        }

        private List<CanvasGroup> FindTopLevelGroups(List<CanvasGroup> groups)
        {
            var top = new List<CanvasGroup>();
            var reached = new HashSet<Guid>();

            void Reach(Guid root)
            {
                var stack = new Stack<Guid>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var id = stack.Pop();
                    if (!reached.Add(id) || !_groupById.TryGetValue(id, out var g)) continue;
                    foreach (var c in g.ChildGroupIds)
                        if (c != id && _groupById.ContainsKey(c)) stack.Push(c);
                }
            }

            foreach (var g in groups)
            {
                if (ParentsOf(g.Id).Count > 0) continue;
                top.Add(g);
                Reach(g.Id);
            }
            // Groups only reachable through a nesting cycle: promote the first in document order.
            foreach (var g in groups)
            {
                if (reached.Contains(g.Id)) continue;
                top.Add(g);
                Reach(g.Id);
            }
            var order = new Dictionary<Guid, int>();
            for (int i = 0; i < groups.Count; i++) order[groups[i].Id] = i;
            return top.OrderBy(g => order[g.Id]).ToList();
        }
    }

    /// <summary>Host-free text helpers for values that end up in machine-facing output.</summary>
    public static class CanvasText
    {
        /// <summary>The longest panel text a snapshot keeps.</summary>
        public const int PanelTextCap = 200;

        /// <summary>A decimal in invariant culture, without trailing zeros (<c>0.5</c>, <c>10</c>, <c>-3.25</c>).</summary>
        public static string Number(decimal value) =>
            value.ToString("0.############################", CultureInfo.InvariantCulture);

        /// <summary>A double in invariant culture, round-trippable.</summary>
        public static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        /// <summary><paramref name="text"/> cut to <paramref name="max"/> characters; null stays null.</summary>
        public static string Cap(string text, int max, out bool truncated)
        {
            truncated = false;
            if (text == null) return null;
            if (text.Length <= max) return text;
            truncated = true;
            // Never split a surrogate pair.
            int cut = max;
            if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
            return text.Substring(0, cut);
        }
    }
}
