using System;
using System.Collections.Generic;

namespace Cordyceps.Core
{
    /// <summary>
    /// The boolean arguments of one tool call, which arrive as text. An argument that is not given
    /// reads as null, so the caller applies its own default; one that is given and cannot be read
    /// makes <see cref="Error"/> non-null, so the call is refused before it changes anything. Read
    /// every argument first, then check <see cref="Error"/> once: it names all of the unreadable ones.
    /// </summary>
    /// <remarks>
    /// Null and the empty string mean "not given", as they do for every other optional argument.
    /// Text of only spaces is given and unreadable.
    /// </remarks>
    public sealed class BoolArguments
    {
        /// <summary>The accepted spellings as an error message lists them; the parse is <see cref="TryParse"/>.</summary>
        public const string Spellings = "true/false, 1/0, or yes/no";

        private readonly List<string> _unreadable = new List<string>();

        /// <summary>The refusal of one unreadable argument, the same wherever a boolean is read.</summary>
        public static string Unreadable(string name, string text) => $"{Invalid(name, text)} Use {Spellings}.";

        private static string Invalid(string name, string text) => $"Invalid '{name}' value: '{text}'.";

        /// <summary>The value of one argument, or null when it is not given or cannot be read.</summary>
        /// <param name="name">The argument's name as the caller writes it; an error uses it.</param>
        /// <param name="text">The argument's text.</param>
        public bool? Read(string name, string text)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("an argument name is required", nameof(name));
            if (string.IsNullOrEmpty(text)) return null;
            if (TryParse(text, out var value)) return value;
            _unreadable.Add(Invalid(name, text));
            return null;
        }

        /// <summary>Why the call must be refused, naming every unreadable argument; null when there is none.</summary>
        public string Error => _unreadable.Count == 0
            ? null
            : $"{string.Join(" ", _unreadable)} Use {Spellings}.";

        /// <summary>
        /// Read one boolean: true/false, 1/0 or yes/no, whatever the case, with surrounding spaces
        /// ignored. Anything else, nothing at all included, is false with <paramref name="value"/> false.
        /// </summary>
        public static bool TryParse(string text, out bool value)
        {
            value = false;
            if (string.IsNullOrWhiteSpace(text)) return false;
            switch (text.Trim().ToLowerInvariant())
            {
                case "true":
                case "1":
                case "yes":
                    value = true;
                    return true;
                case "false":
                case "0":
                case "no":
                    return true;
                default:
                    return false;
            }
        }
    }
}
