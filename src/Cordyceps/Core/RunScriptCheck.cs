using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Cordyceps.Core
{
    /// <summary>
    /// Host-free check for a C# script that defines <c>RunScript</c> and never calls it. Such a
    /// script compiles, and its ports even sync from the signature, but it runs nothing: the
    /// outputs stay empty with no error, and reading the running program back finds it identical
    /// to what was stored.
    /// </summary>
    /// <remarks>
    /// <para>Rhino calls <c>RunScript</c> itself only on a <c>Script_Instance</c> class derived from
    /// <c>GH_ScriptInstance</c>. Without that class the source is a run of top-level statements,
    /// where <c>RunScript</c> is an ordinary function whatever its modifiers.</para>
    /// <para>A warning on a correct script costs more than a missed one, because it teaches the
    /// reader to ignore the field. So this warns about one shape only: <c>using</c> lines, then one
    /// <c>RunScript</c> definition, then nothing. Any other code, and any text this reader is not
    /// sure how to read (raw strings, conditional compilation, unbalanced brackets), is silent.
    /// Python is left out: Rhino rewrites the signature there, so the divergence check reports it.</para>
    /// </remarks>
    public static class RunScriptCheck
    {
        private const string CSharpComponentTypeName = "CSharpComponent";
        private const string MethodName = "RunScript";

        private const string NeverCalledWarning =
            "This code only defines RunScript and never calls it, so the component runs nothing: its outputs "
            + "stay empty and no error is reported. Write the body as top-level statements instead (the inputs "
            + "are already variables; assign each output by name, e.g. a = x + y;) and send the code again. The "
            + "ports stay as they are. Rhino calls RunScript itself only inside "
            + "'public class Script_Instance : GH_ScriptInstance { ... }'.";

        /// <summary>
        /// The warning for source that was stored but will run nothing, or <c>null</c> when it runs
        /// something or cannot be judged.
        /// </summary>
        /// <param name="componentTypeName">The script component's .NET type name.</param>
        /// <param name="finalSource">The source as it was stored, with its language line kept.</param>
        public static string Warning(string componentTypeName, string finalSource) =>
            IsCSharp(componentTypeName, finalSource) && OnlyDefinesRunScript(finalSource) ? NeverCalledWarning : null;

        /// <summary>
        /// True for Rhino 8's C# Script component, and for its unified Script component when the
        /// source names C#. Older C# components wrap their source themselves, so they are not judged.
        /// </summary>
        private static bool IsCSharp(string componentTypeName, string source)
        {
            if (string.IsNullOrEmpty(source) || ScriptSignature.IsPythonSource(source))
                return false;
            if (componentTypeName == CSharpComponentTypeName)
                return true;
            return componentTypeName == ScriptDirective.UnifiedScriptComponentTypeName
                && ScriptDirective.ExtractDirective(source)?.IndexOf("csharp", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private const RegexOptions Options = RegexOptions.CultureInvariant;

        private static readonly Regex ClassWord = new Regex(@"\bclass\b", Options);
        private static readonly Regex MethodWord = new Regex(@"\b" + MethodName + @"\b", Options);

        // A using directive, including an alias. A using statement or declaration does not match: it
        // has a parenthesis, or a second name before the '='.
        private static readonly Regex UsingLine = new Regex(
            @"\G\s*(?:global\s+)?using\s+(?:static\s+)?[\w.]+(?:\s*=\s*[^;(){}=]+)?\s*;", Options);

        // Modifiers, a return type, the name and the opening parenthesis. 'new RunScript(' has the
        // same shape as a type and a name, so it is ruled out by hand.
        private static readonly Regex MethodStart = new Regex(
            @"\G\s*(?:(?:public|private|protected|internal|static|async|unsafe)\s+)*"
            + @"(?!(?:new|return|await|throw)\b)[A-Za-z_][\w.]*(?:\s*<[\w\s.,<>\[\]?]*>)?(?:\s*\[[\s,]*\])*\??"
            + @"\s+" + MethodName + @"\s*\(", Options);

        private static bool OnlyDefinesRunScript(string source)
        {
            var code = StripToCode(source);
            if (code == null || ClassWord.IsMatch(code) || MethodWord.Matches(code).Count != 1)
                return false;

            int position = 0;
            for (var line = UsingLine.Match(code, position); line.Success; line = UsingLine.Match(code, position))
                position = line.Index + line.Length;

            var start = MethodStart.Match(code, position);
            if (!start.Success)
                return false;

            int afterParameters = AfterClosing(code, start.Index + start.Length - 1, '(', ')');
            if (afterParameters < 0)
                return false;

            int afterBody = AfterBody(code, SkipSpace(code, afterParameters));
            return afterBody >= 0 && SkipSpace(code, afterBody) == code.Length;
        }

        /// <summary>The index past a block or expression body starting at <paramref name="index"/>, or -1 when none starts there.</summary>
        private static int AfterBody(string code, int index)
        {
            if (index >= code.Length)
                return -1;
            if (code[index] == '{')
                return AfterClosing(code, index, '{', '}');
            if (string.CompareOrdinal(code, index, "=>", 0, 2) != 0)
                return -1;

            int depth = 0;
            for (int i = index + 2; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (c == ';' && depth == 0) return i + 1;
            }
            return -1;
        }

        /// <summary>The index past the bracket that closes the one at <paramref name="open"/>, or -1 when it is never closed.</summary>
        private static int AfterClosing(string code, int open, char opening, char closing)
        {
            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == opening) depth++;
                else if (code[i] == closing && --depth == 0) return i + 1;
            }
            return -1;
        }

        private static int SkipSpace(string code, int index)
        {
            while (index < code.Length && char.IsWhiteSpace(code[index])) index++;
            return index;
        }

        /// <summary>
        /// <paramref name="source"/> with comments and harmless preprocessor lines blanked and every
        /// string and character literal emptied, or <c>null</c> when any of it is not a form this
        /// reads for certain.
        /// </summary>
        private static string StripToCode(string source)
        {
            var code = new StringBuilder(source.Length);
            bool lineHasCode = false;
            int i = source[0] == '\uFEFF' ? 1 : 0;

            while (i < source.Length)
            {
                char c = source[i];
                char next = i + 1 < source.Length ? source[i + 1] : '\0';

                if (c == '\n' || c == '\r')
                {
                    lineHasCode = false;
                    code.Append(c);
                    i++;
                }
                else if (char.IsWhiteSpace(c))
                {
                    code.Append(c);
                    i++;
                }
                else if (c == '/' && next == '/')
                {
                    i = EndOfLine(source, i);
                }
                else if (c == '/' && next == '*')
                {
                    int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0) return null;
                    code.Append(' ');
                    i = end + 2;
                }
                else if (c == '#')
                {
                    int end = EndOfLine(source, i);
                    if (lineHasCode || !HarmlessDirective.IsMatch(source.Substring(i, end - i))) return null;
                    i = end;
                }
                else if (c == '"' || c == '$' || c == '@')
                {
                    i = AfterString(source, i);
                    if (i < 0) return null;
                    code.Append("\"\"");
                    lineHasCode = true;
                }
                else if (c == '\'')
                {
                    i = AfterCharacter(source, i);
                    if (i < 0) return null;
                    code.Append("' '");
                    lineHasCode = true;
                }
                else
                {
                    code.Append(c);
                    lineHasCode = true;
                    i++;
                }
            }

            return code.ToString();
        }

        // Preprocessor lines that neither hide code nor bring any in. '#if' can do the first and
        // '#load' the second.
        private static readonly Regex HarmlessDirective = new Regex(@"^#\s*(?:region|endregion|pragma|nullable|r)\b", Options);

        private static int EndOfLine(string source, int index)
        {
            int end = source.IndexOfAny(new[] { '\r', '\n' }, index);
            return end < 0 ? source.Length : end;
        }

        /// <summary>
        /// The index past the string literal at <paramref name="index"/>, or -1 for a raw string, one
        /// that does not end, an interpolation hole holding a literal of its own, or a '@' or '$'
        /// that starts no string.
        /// </summary>
        private static int AfterString(string source, int index)
        {
            bool verbatim = false, interpolated = false;
            for (; index < source.Length && source[index] != '"'; index++)
            {
                if (source[index] == '@' && !verbatim) verbatim = true;
                else if (source[index] == '$' && !interpolated) interpolated = true;
                else return -1;
            }
            if (index >= source.Length) return -1;
            if (!verbatim && string.CompareOrdinal(source, index, "\"\"\"", 0, 3) == 0) return -1;

            int hole = 0;
            for (int i = index + 1; i < source.Length; i++)
            {
                char c = source[i];
                bool doubled = i + 1 < source.Length && source[i + 1] == c;

                if (hole > 0)
                {
                    if (c == '"' || c == '\'' || c == '\n' || c == '\r') return -1;
                    if (c == '{') hole++;
                    else if (c == '}') hole--;
                }
                else if (c == '"')
                {
                    if (!verbatim || !doubled) return i + 1;
                    i++;
                }
                else if (!verbatim && (c == '\n' || c == '\r'))
                {
                    return -1;
                }
                else if (!verbatim && c == '\\')
                {
                    i++;
                }
                else if (interpolated && (c == '{' || c == '}'))
                {
                    if (doubled) i++;
                    else if (c == '{') hole++;
                    else return -1;
                }
            }
            return -1;
        }

        // One character, or a backslash escape. The first character after the backslash can itself be a quote.
        private static readonly Regex CharacterLiteral = new Regex(@"\G'(?:[^'\\\r\n]|\\.[0-9A-Fa-f]{0,8})'", Options);

        private static int AfterCharacter(string source, int index)
        {
            var literal = CharacterLiteral.Match(source, index);
            return literal.Success ? index + literal.Length : -1;
        }
    }
}
