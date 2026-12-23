// The resolution design is adapted from Hyperceps (https://github.com/yang-yibinn/hyperceps)
// by Yibin Yang, MIT License (BatchCanvas.Resolve).

using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Naming;

namespace Cordyceps.Core.Canvas
{
    /// <summary>
    /// Marks an object a batch step will create. It has no id to print or pass back: the id it would
    /// get is lost if the batch is refused. Its ref names it, or failing that its step.
    /// </summary>
    public sealed class PendingObject
    {
        public PendingObject(int step, string reference)
        {
            Step = step;
            Ref = reference;
        }

        /// <summary>The 0-based position of the step that creates it.</summary>
        public int Step { get; }

        /// <summary>What the batch calls it; null when the step gives it no ref.</summary>
        public string Ref { get; }
    }

    /// <summary>One nameable canvas object (a node or a group), as the resolver sees it.</summary>
    public sealed class ObjectEntry
    {
        /// <summary>The type name candidate lists print for a group.</summary>
        public const string GroupTypeName = "Group";

        /// <summary>
        /// The name every new group carries until someone names it: <c>new GH_Group()</c> is
        /// constructed as "Group", and <c>group_add</c> without a name uses the same text.
        /// </summary>
        public const string DefaultGroupName = "Group";

        /// <summary>True when a group's name is the one every new group starts with.</summary>
        public static bool IsDefaultGroupName(string name) => string.Equals(name, DefaultGroupName, StringComparison.Ordinal);

        public ObjectEntry(Guid id, string nickName, bool isDefaultNickName, string typeName, bool isGroup, bool nickNameUnread = false,
            PendingObject pending = null, bool defaultNickNameUnread = false)
        {
            Id = id;
            NickName = nickName ?? string.Empty;
            IsDefaultNickName = isDefaultNickName;
            TypeName = typeName ?? string.Empty;
            IsGroup = isGroup;
            NickNameUnread = nickNameUnread;
            Pending = pending;
            DefaultNickNameUnread = defaultNickNameUnread;
        }

        public Guid Id { get; }

        /// <summary>The object's nickname, or a group's name.</summary>
        public string NickName { get; }

        /// <summary>
        /// True when the nickname is the one every new object of the type gets (for a group,
        /// <see cref="DefaultGroupName"/>): a name nobody chose, so it never picks what a
        /// <see cref="ResolveIntent.Destructive"/> call removes.
        /// </summary>
        public bool IsDefaultNickName { get; }
        public string TypeName { get; }
        public bool IsGroup { get; }

        /// <summary>True when asking the object its nickname threw, so any name may be its own.</summary>
        public bool NickNameUnread { get; }

        /// <summary>
        /// True when asking whether the nickname is the type's default threw: <see cref="IsDefaultNickName"/>
        /// is then true because a name nobody can show was chosen must not select what a call removes,
        /// not because every new object of the type gets it.
        /// </summary>
        public bool DefaultNickNameUnread { get; }

        /// <summary>Set while the object exists only in the batch that will create it; null for one on the canvas.</summary>
        public PendingObject Pending { get; }
    }

    /// <summary>
    /// The narrow view of a canvas the resolver reads. <see cref="CanvasSnapshot"/> implements it;
    /// a batch decorates it so the objects it will create can be named before they exist, and the
    /// resolver's rules stay as they are. Implementations exclude
    /// Cordyceps infrastructure from every lookup; the resolver checks
    /// <see cref="IsInfrastructure"/> as well, so a decorator that forgets cannot leak it.
    /// </summary>
    public interface IObjectIndex
    {
        /// <summary>The entry with this id, node or group; null when there is none.</summary>
        ObjectEntry Find(Guid id);

        /// <summary>Non-group entries whose nickname equals <paramref name="nickname"/> exactly (ordinal).</summary>
        IReadOnlyList<ObjectEntry> WithNickname(string nickname);

        /// <summary>Group entries whose name equals <paramref name="name"/> exactly (ordinal).</summary>
        IReadOnlyList<ObjectEntry> WithGroupName(string name);

        /// <summary>Entries, nodes and groups, whose lowercase D-form id starts with the prefix, ignoring case.</summary>
        IReadOnlyList<ObjectEntry> WithPrefix(string prefix);

        /// <summary>The object an earlier step of the same batch creates under this ref (ordinal); null outside a batch.</summary>
        ObjectEntry WithRef(string text) => null;

        bool IsInfrastructure(Guid id);

        /// <summary>Every entry, in document order (nodes first, then groups); used for suggestions.</summary>
        IEnumerable<ObjectEntry> Entries { get; }
    }

    /// <summary>Which kind of thing a call names.</summary>
    public enum ResolveScope
    {
        /// <summary>
        /// Object actions. Names match non-group nicknames only; a GUID or prefix reaches any
        /// object, groups included.
        /// </summary>
        Objects,

        /// <summary>Group actions. Names match group names only; a GUID or prefix must land on a group.</summary>
        Groups
    }

    /// <summary>
    /// What the caller will do with the object it names. Where many ids are resolved at once the
    /// intent is a required argument; the single lookups have an explicit-intent overload, and the
    /// overloads without it mean <see cref="Ordinary"/>.
    /// </summary>
    public enum ResolveIntent
    {
        /// <summary>Reads, edits, moves, wiring: every reading resolves, a default nickname included.</summary>
        Ordinary,

        /// <summary>
        /// The call removes something (an object, a group, wires). A nickname reading that lands on
        /// a default nickname is refused even when it is unique: it names whichever object of that
        /// type happens to be alone right now. So is any nickname while some object's own nickname
        /// cannot be read, because that object may carry it too. A GUID, a GUID prefix and otherwise a
        /// chosen nickname resolve.
        /// </summary>
        Destructive
    }

    /// <summary>Which reading of the text named the object.</summary>
    public enum MatchedBy
    {
        Guid,
        GuidPrefix,
        Nickname,
        GroupName,

        /// <summary>The ref an earlier step of the same batch gave it.</summary>
        BatchRef
    }

    /// <summary>The outcome of resolving one name: either an entry or why there is none, never both.</summary>
    public sealed class Resolution
    {
        private Resolution(ObjectEntry entry, MatchedBy matchedBy, LookupError failure)
        {
            Entry = entry;
            MatchedBy = matchedBy;
            Failure = failure;
        }

        public ObjectEntry Entry { get; }
        public MatchedBy MatchedBy { get; }

        /// <summary>Why the name was refused, with its code and candidates; null when it resolved.</summary>
        public LookupError Failure { get; }

        /// <summary>The sentence of <see cref="Failure"/>; null when the name resolved.</summary>
        public string Error => Failure?.Message;
        public bool IsResolved => Failure == null;

        public static Resolution Resolved(ObjectEntry entry, MatchedBy matchedBy) => new Resolution(entry, matchedBy, null);
        public static Resolution Failed(LookupError failure) =>
            new Resolution(null, default, failure ?? throw new ArgumentNullException(nameof(failure)));
    }

    /// <summary>One entry of a many-id call, resolved against the same index as its siblings.</summary>
    public sealed class ResolvedEntry
    {
        public ResolvedEntry(int index, string text, Resolution resolution, int? duplicateOf)
        {
            Index = index;
            Text = text;
            Resolution = resolution;
            DuplicateOf = duplicateOf;
        }

        /// <summary>The entry's 0-based position in the caller's list.</summary>
        public int Index { get; }

        /// <summary>The caller's text, unchanged.</summary>
        public string Text { get; }

        public Resolution Resolution { get; }

        /// <summary>The 0-based position of an earlier entry that resolved to the same object; null otherwise.</summary>
        public int? DuplicateOf { get; }

        /// <summary><c>same object as entry i</c> when this entry repeats an earlier one; null otherwise.</summary>
        public string Note => DuplicateOf.HasValue ? $"same object as entry {DuplicateOf.Value}" : null;
    }

    /// <summary>
    /// The one rule that turns the text a caller passes as an object or group id into one canvas
    /// object. Strict: nothing is ever guessed. A name that fits two objects, or two readings that
    /// fit different objects, is an error listing the candidates by an id that works, because a
    /// wrong pick here becomes a wrong delete on someone's canvas.
    /// <list type="number">
    /// <item>Empty or all-whitespace text: <c>Component ID is required</c>.</item>
    /// <item>Text <see cref="Guid.TryParse(string, out Guid)"/> accepts is read only as a GUID.</item>
    /// <item>Otherwise the name reading (nickname, or group name in the Groups scope; exact and
    /// ordinal, never trimmed) and the GUID-prefix reading (8 to 35 hex digits and hyphens, at least
    /// 8 hex digits) are both collected.</item>
    /// <item>Two candidates in one reading, or two readings naming different objects, is an error.</item>
    /// <item>Inside a batch, the ref of an object an earlier step creates is one more reading, under the
    /// same rule: a ref that is also another object's nickname names neither.</item>
    /// <item>Cordyceps infrastructure is absent from every reading, with the same "not found" text
    /// as an object that does not exist.</item>
    /// <item>Under <see cref="ResolveIntent.Destructive"/>, a name reading that lands on a default
    /// nickname (or the default group name) is refused even when it is unique, with an error that
    /// prints the id to pass instead. When the prefix reading names the same object, it resolves
    /// by prefix. A nickname is refused the same way while the index holds an object whose nickname
    /// could not be read (<see cref="ObjectEntry.NickNameUnread"/>).</item>
    /// </list>
    /// </summary>
    public static class ObjectResolver
    {
        /// <summary>How many candidates a message lists before <c>and K more</c>, and a reply's <c>candidates</c> before it counts the rest.</summary>
        public const int MaxCandidatesListed = 10;

        /// <summary>The longest text read as a GUID prefix; 36 characters is a whole D-form GUID.</summary>
        public const int MaxPrefixLength = 35;

        /// <summary>Resolve with <see cref="ResolveIntent.Ordinary"/> intent: for actions that remove nothing.</summary>
        public static Resolution Resolve(IObjectIndex index, string text, ResolveScope scope) =>
            Resolve(index, text, scope, ResolveIntent.Ordinary);

        public static Resolution Resolve(IObjectIndex index, string text, ResolveScope scope, ResolveIntent intent)
        {
            if (index == null) throw new ArgumentNullException(nameof(index));
            var outcome = Decide(index, text, scope, intent);
            if (outcome.Entry != null)
                return Resolution.Resolved(outcome.Entry, outcome.MatchedBy);

            if (outcome.Failure == Failure.NotFound)
                outcome.Near = new NearMisses(index, text, scope, intent);
            return Resolution.Failed(LookupError.Named(CodeFor(outcome, intent), Describe(index, text, scope, intent, outcome),
                CandidatesFor(index, scope, outcome)));
        }

        /// <summary>
        /// Resolve every text against one index, before the caller changes anything. An entry that
        /// resolves to the same object as an earlier one carries <see cref="ResolvedEntry.DuplicateOf"/>,
        /// so the caller acts on the object once.
        /// </summary>
        public static IReadOnlyList<ResolvedEntry> ResolveMany(IObjectIndex index, IReadOnlyList<string> texts, ResolveScope scope) =>
            ResolveMany(index, texts, scope, ResolveIntent.Ordinary);

        /// <summary><see cref="ResolveMany(IObjectIndex, IReadOnlyList{string}, ResolveScope)"/> with an explicit intent.</summary>
        public static IReadOnlyList<ResolvedEntry> ResolveMany(IObjectIndex index, IReadOnlyList<string> texts, ResolveScope scope, ResolveIntent intent)
        {
            if (index == null) throw new ArgumentNullException(nameof(index));
            var results = new List<ResolvedEntry>();
            var firstIndex = new Dictionary<Guid, int>();
            for (int i = 0; i < (texts?.Count ?? 0); i++)
            {
                var r = Resolve(index, texts[i], scope, intent);
                int? dup = null;
                if (r.IsResolved)
                {
                    if (firstIndex.TryGetValue(r.Entry.Id, out var first)) dup = first;
                    else firstIndex[r.Entry.Id] = i;
                }
                results.Add(new ResolvedEntry(i, texts[i], r, dup));
            }
            return results;
        }

        /// <summary>
        /// Text the prefix reading applies to: 8 to 35 characters, each an ASCII hex digit or a
        /// hyphen, with at least 8 hex digits. Hyphens are not checked against D-form positions; a
        /// misplaced one simply matches nothing.
        /// </summary>
        public static bool IsGuidPrefixShaped(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length < GuidPrefixIndex.MinimumLength || text.Length > MaxPrefixLength)
                return false;
            int hex = 0;
            foreach (var c in text)
            {
                if (c == '-') continue;
                if (!IsHex(c)) return false;
                hex++;
            }
            return hex >= GuidPrefixIndex.MinimumLength;
        }

        private static bool IsHex(char c) =>
            (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

        // ---- the rule ----

        private enum Failure
        {
            None,
            Required,
            GuidNotFound,
            GroupNotFound,
            NotAGroup,
            AmbiguousName,
            DefaultName,
            NameInDoubt,
            AmbiguousPrefix,
            TwoReadings,
            RefAndName,
            NotFound
        }

        private sealed class Outcome
        {
            public ObjectEntry Entry;
            public MatchedBy MatchedBy;
            public Failure Failure;
            public Guid Guid;
            public List<ObjectEntry> Names = new List<ObjectEntry>();
            public List<ObjectEntry> Prefixed = new List<ObjectEntry>();
            public ObjectEntry ByRef;

            /// <summary>Set for <see cref="Failure.NotFound"/> once the reply needs it; the decision does not.</summary>
            public NearMisses Near;
        }

        /// <summary>
        /// The decision alone, with no message text. Kept apart from <see cref="Describe"/> because a
        /// message lists candidates by their display id, and computing a display id resolves again.
        /// </summary>
        private static Outcome Decide(IObjectIndex index, string text, ResolveScope scope, ResolveIntent intent)
        {
            var o = new Outcome();
            if (string.IsNullOrWhiteSpace(text))
            {
                o.Failure = Failure.Required;
                return o;
            }

            if (Guid.TryParse(text, out var guid))
            {
                o.Guid = guid;
                var hit = index.IsInfrastructure(guid) ? null : index.Find(guid);
                if (scope == ResolveScope.Objects)
                {
                    if (hit != null) Resolve(o, hit, MatchedBy.Guid);
                    else o.Failure = Failure.GuidNotFound;
                }
                else
                {
                    if (hit == null) o.Failure = Failure.GroupNotFound;
                    else if (!hit.IsGroup) o.Failure = Failure.NotAGroup;
                    else Resolve(o, hit, MatchedBy.Guid);
                }
                return o;
            }

            var names = scope == ResolveScope.Objects ? index.WithNickname(text) : index.WithGroupName(text);
            o.Names = names
                .Where(e => !index.IsInfrastructure(e.Id) && e.IsGroup == (scope == ResolveScope.Groups) && e.NickName.Length > 0)
                .ToList();
            if (IsGuidPrefixShaped(text))
                o.Prefixed = index.WithPrefix(text).Where(e => !index.IsInfrastructure(e.Id)).ToList();

            o.ByRef = index.WithRef(text);
            if (o.ByRef != null)
            {
                if (o.Names.Concat(o.Prefixed).Any(e => e.Id != o.ByRef.Id)) o.Failure = Failure.RefAndName;
                else if (scope == ResolveScope.Groups && !o.ByRef.IsGroup) o.Failure = Failure.NotAGroup;
                else Resolve(o, o.ByRef, MatchedBy.BatchRef);
                return o;
            }

            if (o.Names.Count > 1) { o.Failure = Failure.AmbiguousName; return o; }
            if (o.Prefixed.Count > 1) { o.Failure = Failure.AmbiguousPrefix; return o; }

            var byName = o.Names.FirstOrDefault();
            var byPrefix = o.Prefixed.FirstOrDefault();
            if (byName != null && byPrefix != null && byName.Id != byPrefix.Id) { o.Failure = Failure.TwoReadings; return o; }

            if (byName != null)
            {
                // Another object may carry the same nickname without being able to say so. Groups are
                // Grasshopper's own and always give their name.
                bool refused = intent == ResolveIntent.Destructive
                    && (byName.IsDefaultNickName || (scope == ResolveScope.Objects && Unnamed(index).Count > 0));
                if (refused && byPrefix == null)
                {
                    o.Failure = byName.IsDefaultNickName ? Failure.DefaultName : Failure.NameInDoubt;
                    return o;
                }
                // A refused name that is also a prefix of the same object's id resolves by the prefix.
                Resolve(o, byName, refused ? MatchedBy.GuidPrefix
                    : scope == ResolveScope.Objects ? MatchedBy.Nickname : MatchedBy.GroupName);
                return o;
            }
            if (byPrefix != null)
            {
                if (scope == ResolveScope.Groups && !byPrefix.IsGroup) o.Failure = Failure.NotAGroup;
                else Resolve(o, byPrefix, MatchedBy.GuidPrefix);
                return o;
            }

            o.Failure = Failure.NotFound;
            return o;
        }

        private static void Resolve(Outcome o, ObjectEntry entry, MatchedBy by)
        {
            o.Entry = entry;
            o.MatchedBy = by;
            o.Failure = Failure.None;
        }

        // ---- code and candidates ----

        private static string CodeFor(Outcome o, ResolveIntent intent)
        {
            switch (o.Failure)
            {
                case Failure.Required: return LookupCode.IdRequired;
                case Failure.NotAGroup: return LookupCode.WrongKind;
                case Failure.DefaultName: return LookupCode.DefaultNickname;
                case Failure.NameInDoubt: return LookupCode.UncertainNickname;
                case Failure.AmbiguousName: return OnlyDefaultNames(o, intent) ? LookupCode.DefaultNickname : LookupCode.AmbiguousName;
                case Failure.AmbiguousPrefix:
                case Failure.RefAndName:
                case Failure.TwoReadings: return LookupCode.AmbiguousName;
                case Failure.NotFound when o.Near.NamesAnObject: return LookupCode.WrongKind;
                default: return LookupCode.UnknownObject;
            }
        }

        // Being shared is not what is wrong with such a name: it would be refused with one owner too.
        private static bool OnlyDefaultNames(Outcome o, ResolveIntent intent) =>
            intent == ResolveIntent.Destructive && o.Names.All(e => e.IsDefaultNickName);

        /// <summary>
        /// The objects the text could have meant, best first. In the Groups scope only groups, since a
        /// group action takes nothing else.
        /// </summary>
        private static IEnumerable<ObjectEntry> CandidatesFor(IObjectIndex index, ResolveScope scope, Outcome o)
        {
            IEnumerable<ObjectEntry> found;
            switch (o.Failure)
            {
                case Failure.AmbiguousName:
                case Failure.DefaultName:
                    found = o.Names;
                    break;
                case Failure.AmbiguousPrefix:
                    found = o.Prefixed;
                    break;
                case Failure.TwoReadings:
                    found = o.Names.Concat(o.Prefixed);
                    break;
                case Failure.RefAndName:
                    found = new[] { o.ByRef }.Concat(OtherThanTheRef(o));
                    break;
                case Failure.NameInDoubt:
                    // The one object known to carry the name, then those that may.
                    found = o.Names.Concat(Unnamed(index));
                    break;
                case Failure.NotFound:
                    found = o.Near.SameNameGroups.Concat(o.Near.Closest).Concat(o.Near.Unnamed);
                    break;
                default:
                    return Enumerable.Empty<ObjectEntry>();
            }
            return scope == ResolveScope.Groups ? found.Where(e => e.IsGroup) : found;
        }

        // A ref can be given to an object that also has it for a nickname; that is one object.
        private static List<ObjectEntry> OtherThanTheRef(Outcome o) =>
            o.Names.Concat(o.Prefixed).Where(e => e.Id != o.ByRef.Id).ToList();

        /// <summary>What is near a name that fits nothing: read by the message and the candidates alike.</summary>
        private sealed class NearMisses
        {
            public NearMisses(IObjectIndex index, string text, ResolveScope scope, ResolveIntent intent)
            {
                var visible = index.Entries.Where(e => !index.IsInfrastructure(e.Id)).ToList();

                // Under destructive intent a default name would only be refused, so it is never suggested.
                var inScope = visible
                    .Where(e => e.IsGroup == (scope == ResolveScope.Groups) && e.NickName.Length > 0
                                && !(intent == ResolveIntent.Destructive && e.IsDefaultNickName))
                    .ToList();
                var refs = visible.Where(e => e.Pending?.Ref != null && (scope == ResolveScope.Objects || e.IsGroup)).ToList();
                ClosestName = NameSuggestions.Closest(text, inScope.Select(e => e.NickName).Concat(refs.Select(e => e.Pending.Ref)));
                Closest = inScope.Where(e => string.Equals(e.NickName, ClosestName, StringComparison.Ordinal))
                    .Union(refs.Where(e => string.Equals(e.Pending.Ref, ClosestName, StringComparison.Ordinal))).ToList();

                bool objects = scope == ResolveScope.Objects;
                SameNameGroups = objects
                    ? visible.Where(e => e.IsGroup && string.Equals(e.NickName, text, StringComparison.Ordinal)).ToList()
                    : new List<ObjectEntry>();
                NamesAnObject = !objects && visible.Any(e => !e.IsGroup && string.Equals(e.NickName, text, StringComparison.Ordinal));
                Unnamed = objects ? ObjectResolver.Unnamed(index) : new List<ObjectEntry>();
            }

            /// <summary>The nearest name in the scope; null when none is near.</summary>
            public string ClosestName { get; }

            /// <summary>Everything in the scope that carries <see cref="ClosestName"/>.</summary>
            public List<ObjectEntry> Closest { get; }

            /// <summary>Objects scope: the groups that carry the text as their name.</summary>
            public List<ObjectEntry> SameNameGroups { get; }

            /// <summary>Groups scope: the text is some object's nickname.</summary>
            public bool NamesAnObject { get; }

            /// <summary>Objects scope: the objects whose nickname could not be read.</summary>
            public List<ObjectEntry> Unnamed { get; }
        }

        // ---- messages ----

        private static string Describe(IObjectIndex index, string text, ResolveScope scope, ResolveIntent intent, Outcome o)
        {
            var display = new DisplayNames(index);
            switch (o.Failure)
            {
                case Failure.DefaultName:
                    return DefaultNameRefusal(display, text, o.Names[0]);
                case Failure.NameInDoubt:
                    var unnamed = Unnamed(index);
                    return $"'{text}' is the nickname of {Candidate(display, o.Names[0])}, but {unnamed.Count} object(s) could not be read and may carry it too ({Ids(unnamed)}), "
                           + $"so it does not select what this action removes. Pass id '{display.DisplayId(o.Names[0].Id)}'";
                case Failure.AmbiguousName when OnlyDefaultNames(o, intent):
                    return scope == ResolveScope.Objects
                        ? $"'{text}' is the default nickname of {o.Names.Count} objects: {Candidates(display, o.Names)}. "
                          + "A default nickname never selects what this action removes; pass one of these ids"
                        : $"'{text}' is the default name of {o.Names.Count} groups: {Candidates(display, o.Names)}. "
                          + "A default group name never selects what this action removes; pass one of these ids";
                case Failure.Required:
                    return "Component ID is required";
                case Failure.GuidNotFound:
                    return $"Component not found: {o.Guid:D}";
                case Failure.GroupNotFound:
                    return $"Group not found: {text}";
                case Failure.NotAGroup:
                    return $"Object is not a group: {text}";
                case Failure.AmbiguousName:
                    return scope == ResolveScope.Objects
                        ? $"'{text}' is the nickname of {o.Names.Count} objects: {Candidates(display, o.Names)}; {NameOne(o.Names)}"
                        : $"'{text}' is the name of {o.Names.Count} groups: {Candidates(display, o.Names)}; {NameOne(o.Names)}";
                case Failure.AmbiguousPrefix:
                    return $"GUID prefix '{text}' matches {o.Prefixed.Count} objects: {Candidates(display, o.Prefixed)}; give more characters";
                case Failure.TwoReadings:
                    var nameWord = scope == ResolveScope.Objects ? "nickname" : "group name";
                    return $"'{text}' names two objects: {nameWord} → {Candidate(display, o.Names[0])}; "
                           + $"GUID prefix → {Candidate(display, o.Prefixed[0])}. Use a longer GUID prefix";
                case Failure.RefAndName:
                    return $"'{text}' is the ref of the {o.ByRef.TypeName} that step {o.ByRef.Pending.Step} creates, and also names {Candidates(display, OtherThanTheRef(o))}. "
                           + "Choose another ref, or name the other object by its id";
                default:
                    return NotFound(display, text, scope, o.Near);
            }
        }

        private static string NameOne(IEnumerable<ObjectEntry> sharers) =>
            sharers.Any(e => e.Pending != null)
                ? "name one by its id, or by a ref if this batch creates it"
                : "name one by its id";

        /// <summary>
        /// The refusal of a unique default name under destructive intent. It prints the id that
        /// works and the rename call that makes a name work, so the next call can be the right one.
        /// </summary>
        private static string DefaultNameRefusal(DisplayNames display, string text, ObjectEntry e)
        {
            var id = display.DisplayId(e.Id);
            if (e.DefaultNickNameUnread)
                // The check reads the type's name and id, not the nickname, so a rename would throw the same.
                return $"'{text}' is the nickname of {id}{(e.TypeName.Length == 0 ? "" : " " + e.TypeName)}, which threw when asked whether every new one gets it, "
                    + "so no nickname of it selects what this action removes, and renaming it would not change that. "
                    + $"Pass id '{id}'";
            return e.IsGroup
                ? $"'{text}' is the default name of group {id}, which every new group gets, so it never selects what this action removes. "
                  + $"Pass id '{id}', or name the group first with gh_canvas(action='group_rename', id='{id}', name='NEW') and pass that name"
                : $"'{text}' is the default nickname of {id} {e.TypeName}, which every new {e.TypeName} gets, so it never selects what this action removes. "
                  + $"Pass id '{id}', or name it first with gh_canvas(action='rename', id='{id}', nickname='NEW') and pass that name";
        }

        private static string NotFound(DisplayNames display, string text, ResolveScope scope, NearMisses near)
        {
            var msg = scope == ResolveScope.Objects ? $"No object named '{text}'." : $"No group named '{text}'.";

            if (near.ClosestName != null) msg += $" Did you mean '{near.ClosestName}'?";

            if (near.SameNameGroups.Count > 0)
                msg += $" '{text}' is a group; group actions take its name, and delete, rename, info, bounds and zoom take its id ({string.Join(", ", near.SameNameGroups.Select(g => display.DisplayId(g.Id)))}).";
            if (near.NamesAnObject)
                msg += $" '{text}' is an object's nickname, not a group.";

            // Needs a decimal digit as well: "Add" and "beef" are all hex letters, and telling
            // someone who mistyped a nickname about GUID prefixes sends them the wrong way.
            if (text.Length >= 1 && text.Length < GuidPrefixIndex.MinimumLength && text.All(IsHex)
                && text.Any(c => c >= '0' && c <= '9'))
                msg += $" A GUID prefix needs at least {GuidPrefixIndex.MinimumLength} hex digits.";

            if (near.Unnamed.Count > 0)
                msg += $" {near.Unnamed.Count} object(s) could not be read and may carry that name; pass the id if you mean one: {Ids(near.Unnamed)}.";

            return msg;
        }

        // Objects that threw when asked their nickname. A name that fits none, or only one, of the
        // others may still be theirs.
        private static List<ObjectEntry> Unnamed(IObjectIndex index) =>
            index.Entries.Where(e => e.NickNameUnread && !index.IsInfrastructure(e.Id)).ToList();

        private static string Ids(IReadOnlyList<ObjectEntry> entries) =>
            string.Join(", ", entries.Take(MaxCandidatesListed).Select(e => e.Id))
            + (entries.Count > MaxCandidatesListed ? $", and {entries.Count - MaxCandidatesListed} more" : "");

        private static string Candidate(DisplayNames display, ObjectEntry e) => $"{display.DisplayId(e.Id)} {e.TypeName}";

        private static string Candidates(DisplayNames display, IReadOnlyList<ObjectEntry> entries)
        {
            var shown = entries.Take(MaxCandidatesListed).Select(e => Candidate(display, e));
            var list = string.Join(", ", shown);
            int more = entries.Count - MaxCandidatesListed;
            return more > 0 ? $"{list}, and {more} more" : list;
        }

        /// <summary>True when <paramref name="text"/> resolves to <paramref name="id"/> in the scope; builds no message.</summary>
        internal static bool ResolvesTo(IObjectIndex index, string text, ResolveScope scope, Guid id)
        {
            var o = Decide(index, text, scope, ResolveIntent.Ordinary);
            return o.Entry != null && o.Entry.Id == id;
        }
    }

    /// <summary>
    /// The names outline and error messages print for objects. Each one is chosen only after
    /// checking that it resolves back to the same object, so every printed name works as an id.
    /// <list type="bullet">
    /// <item><b>ShortId</b>: the shortest prefix of the D form, at least 8 characters, that no other
    /// object in the index shares.</item>
    /// <item><b>DisplayId</b>: the short id when it resolves back (an object: in the Objects scope; a
    /// group: in both scopes, since group lines are passed to object and group actions alike), else
    /// the full GUID.</item>
    /// <item><b>DisplayName</b>: an object's nickname when it is not the type default and resolves
    /// back in the Objects scope; a group's name when it resolves back in the Groups scope; else
    /// the DisplayId. Either is used only when <see cref="OutlineGrammar.IsPrintable"/> says it can
    /// be cut back out of an outline line (no edge whitespace, no control character, no separator).</item>
    /// <item>An object a batch has yet to create has no id: it is printed as its ref, or as
    /// <c>step 3</c> when it has none or its ref names something else too.</item>
    /// </list>
    /// Instances cache, so build one per index and reuse it for a whole view.
    /// </summary>
    public sealed class DisplayNames
    {
        private readonly IObjectIndex _index;
        private GuidPrefixIndex _prefixes;
        private readonly Dictionary<Guid, string> _shortIds = new Dictionary<Guid, string>();
        private readonly Dictionary<Guid, string> _displayIds = new Dictionary<Guid, string>();
        private readonly Dictionary<Guid, string> _displayNames = new Dictionary<Guid, string>();

        public DisplayNames(IObjectIndex index)
        {
            _index = index ?? throw new ArgumentNullException(nameof(index));
        }

        public string ShortId(Guid id)
        {
            if (_shortIds.TryGetValue(id, out var cached)) return cached;
            // Built lazily, once, over the same ids WithPrefix searches (infrastructure left out).
            _prefixes ??= new GuidPrefixIndex(_index.Entries.Where(e => e.Pending == null && !_index.IsInfrastructure(e.Id)).Select(e => e.Id));
            string result = _prefixes.Shortest(id);
            return _shortIds[id] = result;
        }

        public string DisplayId(Guid id)
        {
            if (_displayIds.TryGetValue(id, out var cached)) return cached;
            var entry = _index.Find(id);
            if (entry?.Pending != null)
                return _displayIds[id] = entry.Pending.Ref != null && ObjectResolver.ResolvesTo(_index, entry.Pending.Ref, ResolveScope.Objects, id)
                    ? entry.Pending.Ref
                    : $"step {entry.Pending.Step}";
            var shortId = ShortId(id);
            bool ok = ObjectResolver.ResolvesTo(_index, shortId, ResolveScope.Objects, id)
                      && (entry == null || !entry.IsGroup || ObjectResolver.ResolvesTo(_index, shortId, ResolveScope.Groups, id));
            return _displayIds[id] = ok ? shortId : id.ToString("D");
        }

        public string DisplayName(Guid id)
        {
            if (_displayNames.TryGetValue(id, out var cached)) return cached;
            var entry = _index.Find(id);
            string result;
            if (entry == null || entry.Pending?.Ref != null)
                result = DisplayId(id);
            else if (entry.IsGroup)
                // A default group name is refused by group_delete, like a default nickname by
                // delete, so it is never printed as a name: every printed name must work everywhere.
                result = !entry.IsDefaultNickName && OutlineGrammar.IsPrintable(entry.NickName, isGroup: true)
                         && ObjectResolver.ResolvesTo(_index, entry.NickName, ResolveScope.Groups, id)
                    ? entry.NickName : DisplayId(id);
            else
                result = !entry.IsDefaultNickName && OutlineGrammar.IsPrintable(entry.NickName, isGroup: false)
                         && ObjectResolver.ResolvesTo(_index, entry.NickName, ResolveScope.Objects, id)
                    ? entry.NickName : DisplayId(id);
            return _displayNames[id] = result;
        }
    }
}
