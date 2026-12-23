using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Cordyceps.Core;

namespace Cordyceps.Tests
{
    /// <summary>
    /// One unified tool, read from its source: the tool classes need Grasshopper and Rhino, so no test
    /// can load them. It knows the shape the seven tools share (a <c>ToolInfo</c>, one public method
    /// that calls <c>BuildParams</c>, a switch that hands each action its arguments, and one method per
    /// action), and throws when a tool no longer has it, so that a guard cannot pass by finding nothing.
    /// </summary>
    internal sealed class ToolSource
    {
        internal sealed record Parameter(string Name, string Type, string Default, string Declaration);

        internal sealed record Method(string Name, IReadOnlyList<Parameter> Parameters, string Body);

        private static readonly Regex Identifier = new(@"(?<![\w.])[A-Za-z_]\w*", RegexOptions.Compiled);

        private readonly string _raw;
        private readonly string _code;

        /// <param name="name">The class, for messages.</param>
        /// <param name="source">The text of all of the class's files, one after another.</param>
        public ToolSource(string name, string source)
        {
            ClassName = name;
            _raw = source;
            _code = CodeOnly(source);

            var tool = Regex.Match(_code, @"\[McpServerTool,.*?\]\s*public string (\w+)\(", RegexOptions.Singleline);
            if (!tool.Success) throw Unreadable("no [McpServerTool] method");
            _classDepth = Depth(tool.Index);
            int open = tool.Index + tool.Length - 1;
            Parameters = ReadParameters(open);
            int bodyStart = _code.IndexOf('{', Close(open));
            Body = _code.Substring(bodyStart, Close(bodyStart) - bodyStart + 1);
            _bodyRaw = _raw.Substring(bodyStart, Body.Length);

            Actions = ReadActions();
            Given = ReadGiven();
            Dispatch = ReadDispatch();
            Methods = ReadMethods();
            ToolName = Regex.Match(_raw, @"ToolName = ""(\w+)""").Groups[1].Value;
            if (ToolName.Length == 0) throw Unreadable("no ToolName");
        }

        private readonly string _bodyRaw;
        private readonly int _classDepth;

        public string ClassName { get; }

        /// <summary>The text of the class's files, as written.</summary>
        public string Source => _raw;

        public string ToolName { get; }

        /// <summary>The arguments the tool declares, <c>action</c> first.</summary>
        public IReadOnlyList<Parameter> Parameters { get; }

        /// <summary>The tool method's body, with comments and the text of strings blanked.</summary>
        public string Body { get; }

        /// <summary>What the help declares, <c>help</c> itself left out.</summary>
        public IReadOnlyDictionary<string, ActionInfo> Actions { get; }

        /// <summary>What <c>BuildParams</c> is given: each name with its value's expression, strings included.</summary>
        public IReadOnlyList<(string Name, string Expression)> Given { get; }

        /// <summary>Per action, the method it runs and the expression of each argument handed to it.</summary>
        public IReadOnlyDictionary<string, (string Method, IReadOnlyList<string> Arguments)> Dispatch { get; }

        /// <summary>Every method of the class that has a body in braces.</summary>
        public IReadOnlyList<Method> Methods { get; }

        /// <summary>The class's own fields that belong to an instance; those of a class nested in it are left out.</summary>
        public IReadOnlyList<string> InstanceFields =>
            Regex.Matches(_code, @"^[ \t]*(?:private|internal|public|protected) (?!static|const|sealed|class|override|partial|record|enum|struct)(?:readonly )?[\w.<>\[\],? ]+ (\w+)\s*(?:=[^>]|;)", RegexOptions.Multiline)
                .Where(m => Depth(m.Index) == _classDepth).Select(m => m.Groups[1].Value).ToList();

        private int Depth(int position) => _code.Take(position).Sum(c => c == '{' ? 1 : c == '}' ? -1 : 0);

        /// <summary>The help and the rest of the class's strings, as they read at run time.</summary>
        public IReadOnlyList<string> Strings => Regex.Matches(_raw, @"""((?:[^""\\\r\n]|\\.)*)""").Select(m => Unescape(m.Groups[1].Value)).ToList();

        /// <summary>The seven tools, by class.</summary>
        public static IReadOnlyList<ToolSource> All()
        {
            var tools = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "Cordyceps", "Tools", "Unified"), "*.cs")
                .OrderBy(path => path, StringComparer.Ordinal)
                .GroupBy(path => Path.GetFileName(path).Split('.')[0])
                .Select(files => new ToolSource(files.Key, string.Join("\n", files.Select(File.ReadAllText))))
                .ToList();
            if (tools.Count != 7) throw new InvalidOperationException($"Seven tools were expected; found {string.Join(", ", tools.Select(t => t.ClassName))}.");
            return tools;
        }

        public static string RepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "src", "Cordyceps", "Cordyceps.csproj")))
                    return dir.FullName;
            throw new InvalidOperationException($"No src/Cordyceps/Cordyceps.csproj above {AppContext.BaseDirectory}: this test reads the repository's files.");
        }

        /// <summary>The tool as the check of a call sees it, without its hints.</summary>
        public UnifiedToolInfo Info => new() { ToolName = ToolName, Actions = Actions.ToDictionary(a => a.Key, a => a.Value) };

        /// <summary>
        /// The tool's arguments that reach <paramref name="action"/>'s method: each one it is handed, and
        /// for a local variable the arguments that the variable was read from.
        /// </summary>
        public IReadOnlyList<string> Reaching(string action) =>
            Dispatch[action].Arguments.SelectMany(Sources).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();

        private IEnumerable<string> Sources(string expression)
        {
            foreach (Match name in Identifier.Matches(expression))
            {
                if (IsArgument(name.Value)) yield return name.Value;
                else
                    foreach (var source in SourcesOfLocal(name.Value)) yield return source;
            }
        }

        /// <summary>What a local variable of the tool method is read from, by <c>= …;</c> or by <c>Try…(argument, out local)</c>.</summary>
        private IEnumerable<string> SourcesOfLocal(string local)
        {
            var assigned = Regex.Matches(Body, $@"\b{local}\s*=(?![=>])([^;]*);").Select(m => m.Groups[1].Value);
            var read = Regex.Matches(Body, $@"\bout (?:var |\w+ )?{local}\b").Select(m => Enclosing(Body, m.Index));
            return assigned.Concat(read).SelectMany(text => Identifier.Matches(text).Select(m => m.Value)).Where(IsArgument).Distinct();
        }

        private bool IsArgument(string name) => name != "action" && Parameters.Any(p => p.Name == name);

        // ---- reading ----

        private IReadOnlyList<Parameter> ReadParameters(int open) =>
            Split(_code, open, declarations: true).Select(part =>
            {
                var code = _code.Substring(part.Start, part.Length);
                // The attribute and its text are not part of the declaration.
                var bare = Regex.Replace(code, @"^\s*\[.*?\]\s*(?=\w)", "", RegexOptions.Singleline).Trim();
                var match = Regex.Match(bare, @"^(?:(?:this|out|ref|params|in)\s+)?(?<type>[\w.<>\[\],?() ]+?)\s+(?<name>\w+)\s*(?:=\s*(?<default>.+))?$", RegexOptions.Singleline);
                if (!match.Success) throw Unreadable($"parameter '{bare}'");
                var raw = _raw.Substring(part.Start, part.Length);
                var value = match.Groups["default"].Success ? raw.Substring(raw.LastIndexOf('=') + 1).Trim() : null;
                return new Parameter(match.Groups["name"].Value, match.Groups["type"].Value, value, raw);
            }).ToList();

        private IReadOnlyDictionary<string, ActionInfo> ReadActions()
        {
            var actions = new Dictionary<string, ActionInfo>();
            foreach (Match entry in Regex.Matches(_raw, @"\[""(\w+)""\] = (?:new ActionInfo\b|(\w+ActionInfo)\(\))"))
            {
                int from = entry.Index;
                if (entry.Groups[2].Success)
                {
                    var made = Regex.Match(_code, $@"ActionInfo {entry.Groups[2].Value}\(\)\s*\{{\s*return new ActionInfo\b");
                    if (!made.Success) throw Unreadable($"the metadata of '{entry.Groups[1].Value}'");
                    from = made.Index + made.Length;
                }
                int open = _code.IndexOf('{', from + (entry.Groups[2].Success ? 0 : entry.Length));
                var block = _raw.Substring(open, Close(open) - open + 1);
                actions.Add(entry.Groups[1].Value, ReadAction(entry.Groups[1].Value, block));
            }
            if (!actions.Remove("help")) throw Unreadable("no 'help' action");
            return actions;
        }

        private static ActionInfo ReadAction(string name, string block) => new()
        {
            Name = name,
            Required = Names(Regex.Match(block, @"\bRequired = new\[\] \{([^}]*)\}").Groups[1].Value),
            Optional = Names(Regex.Match(block, @"\bOptional = new\[\] \{([^}]*)\}").Groups[1].Value),
            Aliases = Regex.Matches(Regex.Match(block, @"\bAliases = new Dictionary<string, string> \{([^}]*)\}").Groups[1].Value, @"\[""(\w+)""\] = ""(\w+)""")
                .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value),
            NotUsed = Regex.Matches(block, @"\bUnusedWhen\.(\w+)\(([^)]*)\)").Select(m => ReadCondition(m.Groups[1].Value, Names(m.Groups[2].Value))).ToArray(),
            Example = Unescape(Regex.Match(block, @"\bExample = ""((?:[^""\\]|\\.)*)""").Groups[1].Value)
        };

        private static UnusedWhen ReadCondition(string kind, string[] words) => kind switch
        {
            nameof(UnusedWhen.Given) => UnusedWhen.Given(words[0], words[1..]),
            nameof(UnusedWhen.NotGiven) => UnusedWhen.NotGiven(words[0], words[1..]),
            nameof(UnusedWhen.Is) => UnusedWhen.Is(words[0], words[1], words[2..]),
            nameof(UnusedWhen.IsNot) => UnusedWhen.IsNot(words[0], words[1], words[2..]),
            _ => throw new InvalidOperationException($"UnusedWhen.{kind} is new; teach ToolSource to read it.")
        };

        private static string[] Names(string list) => Regex.Matches(list, @"""(\w+)""").Select(m => m.Groups[1].Value).ToArray();

        private IReadOnlyList<(string, string)> ReadGiven()
        {
            int call = Body.IndexOf("UnifiedToolHelpers.BuildParams(", StringComparison.Ordinal);
            if (call < 0) throw Unreadable("no BuildParams call");
            int open = Body.IndexOf('(', call);
            return Split(Body, open).Select(part =>
            {
                var pair = Regex.Match(_bodyRaw.Substring(part.Start, part.Length).Trim(), @"^(?://[^\n]*\s+)*\(""(\w+)"",\s*(.*)\)$", RegexOptions.Singleline);
                if (!pair.Success) throw Unreadable($"BuildParams entry '{_bodyRaw.Substring(part.Start, part.Length).Trim()}'");
                return (pair.Groups[1].Value, pair.Groups[2].Value.Trim());
            }).ToList();
        }

        private IReadOnlyDictionary<string, (string, IReadOnlyList<string>)> ReadDispatch()
        {
            int start = Body.IndexOf("return action.ToLowerInvariant() switch", StringComparison.Ordinal);
            if (start < 0) throw Unreadable("no action switch");
            var arms = new Dictionary<string, (string, IReadOnlyList<string>)>();
            foreach (Match arm in Regex.Matches(_bodyRaw.Substring(start), @"^\s*""(\w+)"" => (\w+)\(", RegexOptions.Multiline))
            {
                int open = start + arm.Index + arm.Length - 1;
                arms.Add(arm.Groups[1].Value, (arm.Groups[2].Value, Split(Body, open).Select(p => Body.Substring(p.Start, p.Length).Trim()).ToList()));
            }
            if (arms.Count == 0) throw Unreadable("no arm in the action switch");
            return arms;
        }

        private IReadOnlyList<Method> ReadMethods()
        {
            var methods = new List<Method>();
            foreach (Match method in Regex.Matches(_code, @"\b(?:private|internal|public)(?: static)? (?:\([^)\n]*\)|[\w.<>\[\],? ]+?) (\w+)(?:<\w+>)?\("))
            {
                int open = method.Index + method.Length - 1;
                int close = Close(open);
                var after = _code.Substring(close + 1).TrimStart();
                string body;
                if (after.StartsWith("{", StringComparison.Ordinal))
                {
                    int brace = _code.IndexOf('{', close);
                    body = _code.Substring(brace, Close(brace) - brace + 1);
                }
                else if (after.StartsWith("=>", StringComparison.Ordinal))
                    body = after.Substring(0, after.IndexOf(';') + 1);
                else
                    continue;
                methods.Add(new Method(method.Groups[1].Value, ReadParameters(open), body));
            }
            return methods;
        }

        // ---- the text ----

        private InvalidOperationException Unreadable(string what) =>
            new($"{ClassName}: {what}. The tool no longer has the shape this reads; teach ToolSource the new one.");

        private int Close(int open) => Close(_code, open);

        private static int Close(string code, int open)
        {
            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] is '(' or '{' or '[') depth++;
                else if (code[i] is ')' or '}' or ']' && --depth == 0) return i;
            }
            throw new InvalidOperationException($"No end to '{code.Substring(open, Math.Min(60, code.Length - open))}'.");
        }

        /// <summary>
        /// The parts between the commas of the bracketed list that opens at <paramref name="open"/>. In
        /// <paramref name="declarations"/> a '&lt;' opens a list of types; elsewhere it compares.
        /// </summary>
        private static IReadOnlyList<(int Start, int Length)> Split(string code, int open, bool declarations = false)
        {
            int close = Close(code, open), depth = 0, from = open + 1;
            var parts = new List<(int, int)>();
            for (int i = open + 1; i < close; i++)
            {
                if (code[i] is '(' or '{' or '[' || (declarations && code[i] == '<')) depth++;
                else if (code[i] is ')' or '}' or ']' || (declarations && code[i] == '>')) depth--;
                else if (code[i] == ',' && depth == 0) { parts.Add((from, i - from)); from = i + 1; }
            }
            if (code.Substring(from, close - from).Trim().Length > 0) parts.Add((from, close - from));
            return parts;
        }

        /// <summary>The inside of the innermost brackets around <paramref name="position"/>.</summary>
        private static string Enclosing(string code, int position)
        {
            int depth = 0;
            for (int i = position; i >= 0; i--)
            {
                if (code[i] == ')') depth++;
                else if (code[i] == '(' && depth-- == 0) return code.Substring(i, Close(code, i) - i);
            }
            return "";
        }

        /// <summary>
        /// The same text, position for position, with comments and the text of strings blanked. What an
        /// interpolated string computes stays, because it is code.
        /// </summary>
        internal static string CodeOnly(string source)
        {
            var code = new StringBuilder(source);
            int i = 0;
            Code(untilBrace: false);
            return code.ToString();

            void Blank() { if (source[i] != '\n' && source[i] != '\r') code[i] = ' '; i++; }

            void Code(bool untilBrace)
            {
                int depth = 0;
                while (i < source.Length)
                {
                    char c = source[i], next = i + 1 < source.Length ? source[i + 1] : '\0';
                    if (untilBrace && c == '}' && depth == 0) return;
                    if (c == '{') depth++;
                    if (c == '}') depth--;
                    if (c == '/' && next == '/') while (i < source.Length && source[i] != '\n') Blank();
                    else if (c == '/' && next == '*')
                    {
                        while (i < source.Length && !(source[i] == '*' && source[i + 1] == '/')) Blank();
                        Blank(); Blank();
                    }
                    else if (c == '\'')
                    {
                        i++;
                        while (source[i] != '\'') { if (source[i] == '\\') Blank(); Blank(); }
                        i++;
                    }
                    else if (c == '"') Text(verbatim: false, interpolated: false);
                    else if (c is '$' or '@' && Regex.Match(source.Substring(i, Math.Min(3, source.Length - i)), @"^(\$@|@\$|\$|@)""") is { Success: true } prefix)
                    {
                        i += prefix.Length - 1;
                        Text(prefix.Value.Contains('@'), prefix.Value.Contains('$'));
                    }
                    else i++;
                }
            }

            void Text(bool verbatim, bool interpolated)
            {
                i++;
                while (i < source.Length)
                {
                    char c = source[i], next = i + 1 < source.Length ? source[i + 1] : '\0';
                    if (c == '"' && !(verbatim && next == '"')) { i++; return; }
                    if (c == '"' || (!verbatim && c == '\\') || (interpolated && c == '{' && next == '{')) { Blank(); Blank(); }
                    else if (interpolated && c == '{') { i++; Code(untilBrace: true); i++; }
                    else Blank();
                }
            }
        }

        private static string Unescape(string literal) => Regex.Replace(literal, @"\\(.)", "$1");
    }
}
