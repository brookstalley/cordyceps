using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>
    /// The arguments one call gave. Null is an argument left out, and so is empty text: no action
    /// reads empty text as something to do for an argument it does not take. (A required argument is
    /// another matter: empty text satisfies it, because <c>value=''</c> clears a panel.)
    /// </summary>
    public sealed class GivenArguments
    {
        private readonly IReadOnlyDictionary<string, object> _values;

        public GivenArguments(IReadOnlyDictionary<string, object> values)
        {
            _values = values ?? throw new ArgumentNullException(nameof(values));
        }

        public IEnumerable<string> Names => _values.Keys.Where(Has);

        public bool Has(string name) => Text(name).Length > 0;

        /// <summary>Whether the argument says <paramref name="value"/>, ignoring case and surrounding spaces, and reading a boolean in any of its spellings.</summary>
        public bool Says(string name, string value)
        {
            var text = Text(name).Trim();
            return string.Equals(text, value, StringComparison.OrdinalIgnoreCase)
                || (BoolArguments.TryParse(text, out var given) && BoolArguments.TryParse(value, out var wanted) && given == wanted);
        }

        // Invariant: a number is compared with another, or with a literal, as it was written, under any Rhino locale.
        internal string Text(string name) => _values.TryGetValue(name, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "" : "";
    }

    /// <summary>
    /// When an action does not use an argument that it takes: another argument of the same call takes
    /// its place, or it belongs to something the call does not ask for. Only what the call alone
    /// decides; what depends on the object is for the action's own code to refuse.
    /// </summary>
    public sealed class UnusedWhen
    {
        private readonly Func<GivenArguments, bool> _applies;

        private UnusedWhen(string other, string when, Func<GivenArguments, bool> applies, string[] arguments)
        {
            if (arguments == null || arguments.Length == 0) throw new ArgumentException("name the arguments that are not used", nameof(arguments));
            Other = other;
            When = when;
            _applies = applies;
            Arguments = arguments;
        }

        /// <summary><paramref name="arguments"/> are not used beside <paramref name="other"/>.</summary>
        public static UnusedWhen Given(string other, params string[] arguments) =>
            new UnusedWhen(other, $"when '{other}' is given", g => g.Has(other), arguments);

        /// <summary><paramref name="arguments"/> are used only beside <paramref name="other"/>.</summary>
        public static UnusedWhen NotGiven(string other, params string[] arguments) =>
            new UnusedWhen(other, $"without '{other}'", g => !g.Has(other), arguments);

        /// <summary><paramref name="arguments"/> are not used when <paramref name="other"/> is <paramref name="value"/>.</summary>
        public static UnusedWhen Is(string other, string value, params string[] arguments) =>
            new UnusedWhen(other, $"when {other}='{value}'", g => g.Says(other, value), arguments);

        /// <summary><paramref name="arguments"/> are used only when <paramref name="other"/> is <paramref name="value"/>.</summary>
        public static UnusedWhen IsNot(string other, string value, params string[] arguments) =>
            new UnusedWhen(other, $"unless {other}='{value}'", g => !g.Says(other, value), arguments);

        /// <summary>The argument that decides it.</summary>
        public string Other { get; }

        /// <summary>The condition, to follow "is not used".</summary>
        public string When { get; }

        public IReadOnlyList<string> Arguments { get; }

        internal bool Applies(GivenArguments given) => _applies(given);

        /// <summary>The line the help prints.</summary>
        public override string ToString() => $"{string.Join(", ", Arguments)}: not used {When}";
    }

    /// <summary>
    /// The rule that a call uses every argument it is given: one it does not use is refused, never
    /// ignored, because a reply of success would say that it had been honoured. A tool's action and a
    /// step of a batch are both held to it here.
    /// </summary>
    public static class ActionArguments
    {
        /// <summary>The given arguments that <paramref name="action"/> has no use for, in the order they were given.</summary>
        public static IReadOnlyList<string> NotTaken(ActionInfo action, GivenArguments given) =>
            given.Names.Where(n => !action.Required.Contains(n) && !action.Optional.Contains(n)).ToList();

        /// <summary>Why the call must be refused, or null when it uses every argument it was given.</summary>
        /// <param name="action">What the action takes.</param>
        /// <param name="given">What the call gave.</param>
        /// <param name="hints">By argument, a sentence to add when an action that does not take it is given it; or null.</param>
        /// <param name="unused">The arguments at fault, each once.</param>
        public static string Refusal(ActionInfo action, GivenArguments given, IReadOnlyDictionary<string, string> hints, out IReadOnlyList<string> unused)
        {
            var names = NotTaken(action, given).ToList();
            var sentences = new List<string>();
            if (names.Count > 0)
            {
                sentences.Add(NoSuchArgument(action, names, null));
                sentences.AddRange(names.Where(n => hints != null && hints.ContainsKey(n)).Select(n => hints[n]));
            }

            foreach (var rule in action.NotUsed.Where(r => r.Applies(given)))
            {
                var ignored = rule.Arguments.Where(n => given.Has(n) && !names.Contains(n)).ToList();
                if (ignored.Count == 0) continue;
                sentences.Add($"{Quoted(ignored)} {(ignored.Count == 1 ? "is" : "are")} not used {rule.When}.");
                names.AddRange(ignored);
            }

            // The same value under both names loses nothing.
            foreach (var alias in action.Aliases.Where(a => given.Has(a.Key) && given.Has(a.Value) && given.Text(a.Key) != given.Text(a.Value)))
            {
                sentences.Add($"'{alias.Key}' is another name for '{alias.Value}', and the call gives them different values.");
                names.Add(alias.Key);
            }

            unused = names;
            return names.Count == 0 ? null : string.Join(" ", sentences);
        }

        /// <summary><c>'save' has no argument 'timeout' (hint). It takes path.</c></summary>
        public static string NoSuchArgument(ActionInfo action, IReadOnlyList<string> names, string hint) =>
            $"'{action.Name}' has no argument{(names.Count == 1 ? "" : "s")} {Quoted(names)}{(hint == null ? "" : $" ({hint})")}. It takes {Taken(action)}.";

        /// <summary><c>type, x, y, and optionally nickname</c></summary>
        public static string Taken(ActionInfo action)
        {
            var required = string.Join(", ", action.Required);
            var optional = string.Join(", ", action.Optional);
            if (required.Length == 0) return optional.Length == 0 ? "no arguments" : $"optionally {optional}";
            return optional.Length == 0 ? required : $"{required}, and optionally {optional}";
        }

        /// <summary>
        /// The reply to a call that gives arguments its object has no use for.
        /// </summary>
        /// <param name="unused">The arguments.</param>
        /// <param name="message">Why, naming them and what they do apply to.</param>
        public static JObject Reply(IEnumerable<string> unused, string message)
        {
            var reply = LookupError.UnusedArgument(message).ToReply();
            reply["unused"] = new JArray(unused);
            return reply;
        }

        internal static string Quoted(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"'{n}'"));
    }
}
