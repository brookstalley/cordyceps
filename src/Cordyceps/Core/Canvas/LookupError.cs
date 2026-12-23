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

        /// <summary>The text names a group where the action takes objects, or the reverse.</summary>
        public const string WrongKind = "wrong_kind";

        /// <summary>No text was given where an id belongs.</summary>
        public const string IdRequired = "id_required";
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
        }

        public Guid Id { get; }

        /// <summary>The nickname, or a group's name; null when the object threw when asked for it.</summary>
        public string NickName { get; }

        /// <summary>The type's name (<c>Number Slider</c>, <c>Group</c>); null when it could not be read.</summary>
        public string TypeName { get; }

        public bool IsGroup { get; }

        // The full id, not the short one the message prints: a prefix that is unique now may not be
        // when it is sent back.
        internal JObject ToJson() => new JObject
        {
            ["id"] = Id.ToString(),
            ["nickname"] = NickName,
            ["type"] = TypeName
        };
    }

    /// <summary>
    /// Why a call has no object to act on. A refused name carries a <see cref="Code"/> and the
    /// <see cref="Candidates"/> it could have meant; any other reason (no document, a malformed list)
    /// is the message alone. Every reply writes the fields through <see cref="AddTo"/>, so they mean
    /// the same wherever a name is resolved.
    /// </summary>
    public sealed class LookupError
    {
        private static readonly IReadOnlyList<LookupCandidate> NoCandidates = Array.Empty<LookupCandidate>();

        private LookupError(string message, string code, IReadOnlyList<LookupCandidate> candidates, string argument)
        {
            Message = message ?? throw new ArgumentNullException(nameof(message));
            Code = code;
            Candidates = candidates ?? NoCandidates;
            Argument = argument;
        }

        /// <summary>The sentence for the reply's <c>error</c>.</summary>
        public string Message { get; }

        /// <summary>One of <see cref="LookupCode"/>; null when the failure is not about a name.</summary>
        public string Code { get; }

        /// <summary>
        /// The objects the name could have meant, best first, all of them; <see cref="AddTo"/> caps
        /// the list. Only objects the refused action would accept, because a candidate is there to be
        /// passed back.
        /// </summary>
        public IReadOnlyList<LookupCandidate> Candidates { get; }

        /// <summary>Which argument held the name, for a tool that takes more than one; null otherwise.</summary>
        public string Argument { get; }

        /// <summary>A failure that is not about a name: the reply gets the sentence and no more.</summary>
        public static LookupError Plain(string message) => new LookupError(message, null, null, null);

        /// <summary>A refused name.</summary>
        public static LookupError Named(string code, string message, IEnumerable<ObjectEntry> candidates = null)
        {
            if (string.IsNullOrEmpty(code)) throw new ArgumentException("a code is required", nameof(code));
            return new LookupError(message, code, candidates?.Select(e => new LookupCandidate(e)).ToList(), null);
        }

        /// <summary>The same failure in a caller's own sentence, which should contain this one.</summary>
        public LookupError Reworded(string message) => new LookupError(message, Code, Candidates, Argument);

        /// <summary>The same failure, saying which argument held the name; the sentence starts with <paramref name="label"/>.</summary>
        public LookupError In(string argument, string label) => new LookupError($"{label}: {Message}", Code, Candidates, argument);

        /// <summary>The same failure for an action that takes no groups, so none is offered.</summary>
        public LookupError WithoutGroups() =>
            Candidates.Any(c => c.IsGroup)
                ? new LookupError(Message, Code, Candidates.Where(c => !c.IsGroup).ToList(), Argument)
                : this;

        /// <summary>
        /// Add <c>code</c>, <c>argument</c> (when there is one), <c>candidates</c> and, when the list
        /// was capped, <c>candidatesOmitted</c> to a reply or an entry of one. Adds nothing when the
        /// failure is not about a name. <c>candidates</c> is there whenever <c>code</c> is, empty when
        /// there is nothing to offer.
        /// </summary>
        public JObject AddTo(JObject reply)
        {
            if (reply == null) throw new ArgumentNullException(nameof(reply));
            if (Code == null) return reply;

            reply["code"] = Code;
            if (Argument != null) reply["argument"] = Argument;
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
