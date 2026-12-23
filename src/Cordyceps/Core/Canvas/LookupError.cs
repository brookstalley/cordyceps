using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>
    /// The <c>code</c> values of a refused object or group name. Callers branch on them, so a value
    /// never changes meaning. Every code any tool emits is listed in
    /// <c>.prawduct/artifacts/api-contract.md</c> and in the common errors guide; a test holds both
    /// to this list.
    /// </summary>
    public static class LookupCode
    {
        /// <summary>
        /// The text fits more than one object. The spelling a component type's name uses too
        /// (<c>TypeNameRule</c>).
        /// </summary>
        public const string AmbiguousName = "ambiguous_name";

        /// <summary>The text fits no object or group. Candidates, if any, are near misses.</summary>
        public const string UnknownObject = "unknown_object";

        /// <summary>A name every new object gets was given to a call that removes something.</summary>
        public const string DefaultNickname = "default_nickname";

        /// <summary>
        /// A nickname was given to a call that removes something while another object's nickname
        /// cannot be read, so it cannot be shown to be the only one.
        /// </summary>
        public const string UncertainNickname = "uncertain_nickname";

        /// <summary>
        /// The text names, by name or id, a group where the action takes only components and
        /// parameters, or an object where it takes a group. Candidates, if any, are near misses of the
        /// kind it takes.
        /// </summary>
        public const string WrongKind = "wrong_kind";

        /// <summary>No text was given where an id belongs.</summary>
        public const string IdRequired = "id_required";

        /// <summary>
        /// A call that needs every id in a list was given some that do not resolve, and did nothing.
        /// <c>unresolved</c> says which, each with its own code and candidates.
        /// </summary>
        public const string UnresolvedIds = "unresolved_ids";
    }

    /// <summary>
    /// The <c>code</c> values of a call that was given no document or canvas to work on, whatever it
    /// names. Under the same rules as <see cref="LookupCode"/>, but with no <c>candidates</c>: another
    /// name would not help.
    /// </summary>
    public static class DocumentCode
    {
        /// <summary>
        /// Work is pinned to a document, and the focused one is not it or cannot be told from it. The
        /// call answers the same until the focus or the pin changes.
        /// </summary>
        public const string PinMismatch = "pin_mismatch";

        /// <summary>Grasshopper has no document open, or no canvas.</summary>
        public const string NoDocument = "no_document";
    }

    /// <summary>
    /// The <c>code</c> values of a call refused for what it was given, whatever it names. Under the same
    /// rules as <see cref="LookupCode"/>, with no <c>candidates</c>.
    /// </summary>
    public static class ArgumentCode
    {
        /// <summary>
        /// The call gave an argument it would not have used: the action does not take it, or something
        /// else in the call, or the object, rules it out. The reply's <c>unused</c> names each.
        /// </summary>
        public const string UnusedArgument = "unused_argument";
    }

    /// <summary>One object a refused name could have meant.</summary>
    public sealed class LookupCandidate
    {
        public LookupCandidate(ObjectEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            Id = entry.Id;
            NickName = entry.NickNameUnread ? null : entry.NickName;
            TypeName = entry.TypeName.Length == 0 ? null : entry.TypeName;
            IsGroup = entry.IsGroup;
            Pending = entry.Pending;
        }

        public Guid Id { get; }

        /// <summary>The nickname, or a group's name; null when the object threw when asked for it.</summary>
        public string NickName { get; }

        /// <summary>The type's name (<c>Number Slider</c>, <c>Group</c>); null when it could not be read.</summary>
        public string TypeName { get; }

        public bool IsGroup { get; }

        /// <summary>Set for an object the same batch creates: it has no id yet, and is named by its ref.</summary>
        public PendingObject Pending { get; }

        // The full id, not the short one the message prints: a prefix that is unique now may not be
        // when it is sent back.
        internal JObject ToJson()
        {
            var json = new JObject
            {
                ["id"] = Pending == null ? Id.ToString() : null,
                ["nickname"] = NickName,
                ["type"] = TypeName
            };
            if (Pending != null)
            {
                json["step"] = Pending.Step;
                json["ref"] = Pending.Ref;
            }
            return json;
        }
    }

    /// <summary>One id of a list that did not resolve.</summary>
    public sealed class UnresolvedId
    {
        public UnresolvedId(int index, string text, LookupError error)
        {
            Index = index;
            Text = text;
            Error = error ?? throw new ArgumentNullException(nameof(error));
        }

        /// <summary>The entry's 0-based position in the caller's list.</summary>
        public int Index { get; }

        /// <summary>The caller's text, unchanged.</summary>
        public string Text { get; }

        public LookupError Error { get; }

        /// <summary>The <c>unresolved</c> field: <c>[{index, id, error, code, candidates}]</c>.</summary>
        public static JArray ToJson(IEnumerable<UnresolvedId> entries) => new JArray(entries.Select(e =>
            e.Error.AddTo(new JObject { ["index"] = e.Index, ["id"] = e.Text, ["error"] = e.Error.Message })));
    }

    /// <summary>
    /// Why a call has no object to act on. A refused name carries a <see cref="Code"/> and the
    /// <see cref="Candidates"/> it could have meant; a call refused before any name was looked at,
    /// because of the document or of an argument it does not use, carries a <see cref="DocumentCode"/>
    /// or an <see cref="ArgumentCode"/> and nothing beside it; any other reason (a malformed
    /// list) is the message alone. Every reply writes the fields through <see cref="AddTo"/>, so they mean
    /// the same wherever a name is resolved.
    /// </summary>
    public sealed class LookupError
    {
        /// <summary>
        /// What the help of every tool that takes object names says of these fields. A list that must
        /// resolve whole (<see cref="LookupCode.UnresolvedIds"/>) is said by the tools that take one,
        /// after this note, because the others never answer it.
        /// </summary>
        public const string HelpNote =
            "A refused name also comes as data: 'code' (" + LookupCode.AmbiguousName + ", " + LookupCode.UnknownObject + ", "
            + LookupCode.DefaultNickname + ", " + LookupCode.UncertainNickname + ", " + LookupCode.WrongKind + ", " + LookupCode.IdRequired
            + ") and 'candidates' [{id, nickname, type}], the objects you may have meant; pass one's id. A call refused because of the document"
            + " answers 'code' " + DocumentCode.PinMismatch + " or " + DocumentCode.NoDocument + ", and one given an argument it does not use "
            + ArgumentCode.UnusedArgument + " with 'unused'; neither has candidates, and nothing was run.";

        private static readonly IReadOnlyList<LookupCandidate> NoCandidates = Array.Empty<LookupCandidate>();

        private readonly IReadOnlyList<UnresolvedId> _unresolved;
        private readonly bool _codeAlone;

        private LookupError(string message, string code, IReadOnlyList<LookupCandidate> candidates, string argument,
            IReadOnlyList<UnresolvedId> unresolved = null, bool codeAlone = false)
        {
            Message = message ?? throw new ArgumentNullException(nameof(message));
            Code = code;
            Candidates = candidates ?? NoCandidates;
            Argument = argument;
            _unresolved = unresolved;
            _codeAlone = codeAlone;
        }

        /// <summary>The sentence for the reply's <c>error</c>.</summary>
        public string Message { get; }

        /// <summary>One of <see cref="LookupCode"/>, <see cref="DocumentCode"/> or <see cref="ArgumentCode"/>; null for any other failure.</summary>
        public string Code { get; }

        /// <summary>
        /// The objects the name could have meant, best first, all of them; <see cref="AddTo"/> caps
        /// the list. Only objects the refused action would accept, because a candidate is there to be
        /// passed back.
        /// </summary>
        public IReadOnlyList<LookupCandidate> Candidates { get; }

        /// <summary>Which argument held the name, for a tool that takes more than one; null otherwise.</summary>
        public string Argument { get; }

        /// <summary>A failure with no code: the reply gets the sentence and no more.</summary>
        public static LookupError Plain(string message) => new LookupError(message, null, null, null);

        /// <summary>A call refused because of the document, before any name was looked at.</summary>
        /// <param name="code">One of <see cref="DocumentCode"/>.</param>
        /// <param name="message">The sentence.</param>
        public static LookupError Document(string code, string message)
        {
            if (string.IsNullOrEmpty(code)) throw new ArgumentException("a code is required", nameof(code));
            return new LookupError(message, code, null, null, codeAlone: true);
        }

        /// <summary>A call refused because it gave an argument it would not have used.</summary>
        public static LookupError UnusedArgument(string message) =>
            new LookupError(message, ArgumentCode.UnusedArgument, null, null, codeAlone: true);

        /// <summary>A refused name.</summary>
        public static LookupError Named(string code, string message, IEnumerable<ObjectEntry> candidates = null, string argument = null)
        {
            if (string.IsNullOrEmpty(code)) throw new ArgumentException("a code is required", nameof(code));
            return new LookupError(message, code, candidates?.Select(e => new LookupCandidate(e)).ToList(), argument);
        }

        /// <summary>
        /// Ids of a list that a call needs whole. One code cannot say why several failed, so each
        /// keeps its own in <c>unresolved</c> and there are no <c>candidates</c> beside it.
        /// </summary>
        public static LookupError Several(string message, IReadOnlyList<UnresolvedId> unresolved, string argument = null)
        {
            if (unresolved == null || unresolved.Count == 0) throw new ArgumentException("at least one id is required", nameof(unresolved));
            return new LookupError(message, LookupCode.UnresolvedIds, null, argument, unresolved);
        }

        /// <summary>The same failure in a caller's own sentence, which should contain this one.</summary>
        public LookupError Reworded(string message) => new LookupError(message, Code, Candidates, Argument, _unresolved, _codeAlone);

        /// <summary>The same failure, saying which argument held the name; the sentence starts with <paramref name="label"/>.</summary>
        public LookupError In(string argument, string label) => new LookupError($"{label}: {Message}", Code, Candidates, argument, _unresolved, _codeAlone);

        /// <summary>
        /// The same failure for an action that takes no groups, so none is offered. An unknown name
        /// that offered a group is that group's name, which here is the wrong kind, as its id would be.
        /// </summary>
        public LookupError WithoutGroups()
        {
            if (!Candidates.Any(c => c.IsGroup)) return this;
            var code = Code == LookupCode.UnknownObject ? LookupCode.WrongKind : Code;
            return new LookupError(Message, code, Candidates.Where(c => !c.IsGroup).ToList(), Argument, _unresolved);
        }

        /// <summary>
        /// Add <c>code</c>, <c>argument</c> (when there is one), <c>candidates</c> and, when the list
        /// was capped, <c>candidatesOmitted</c> to a reply or an entry of one. Adds nothing when the
        /// failure has no code. <c>candidates</c> is there whenever a name was refused, empty when
        /// there is nothing to offer, except that <see cref="Several"/> writes <c>unresolved</c> instead.
        /// </summary>
        public JObject AddTo(JObject reply)
        {
            if (reply == null) throw new ArgumentNullException(nameof(reply));
            if (Code == null) return reply;

            reply["code"] = Code;
            if (_codeAlone) return reply;
            if (Argument != null) reply["argument"] = Argument;
            if (_unresolved != null)
            {
                reply["unresolved"] = UnresolvedId.ToJson(_unresolved);
                return reply;
            }
            reply["candidates"] = new JArray(Candidates.Take(ObjectResolver.MaxCandidatesListed).Select(c => c.ToJson()));
            int omitted = Candidates.Count - ObjectResolver.MaxCandidatesListed;
            if (omitted > 0) reply["candidatesOmitted"] = omitted;
            return reply;
        }

        /// <summary><c>{success: false, error, …}</c>: a whole reply, or one entry of a list.</summary>
        public JObject ToReply() => AddTo(new JObject { ["success"] = false, ["error"] = Message });

        /// <summary>The sentence, for a log line. A reply uses <see cref="AddTo"/> or <see cref="ToReply"/>.</summary>
        public override string ToString() => Message;
    }
}
