using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// An argument an action does not take is refused by what the action's help declares, so the help has
    /// to be what the code reads. The tools cannot be loaded without Grasshopper and Rhino, so this reads
    /// their source (<see cref="ToolSource"/>): what each action declares, what the switch hands to its
    /// method, and whether the method uses it.
    ///
    /// <para>What it cannot see: an argument that is used only for some objects or for some values of
    /// another argument. Those the call itself decides are declared with the action, and checked by
    /// tests of their own; those that depend on the object are the action's code to refuse. "Used" means
    /// that the method's body mentions the argument, and that every method of the tool it is
    /// passed on to does so too; what a <c>Core</c> class makes of it is for that class's own tests.</para>
    /// </summary>
    public class ActionArgumentGuardTests
    {
        private static readonly IReadOnlyList<ToolSource> Tools = ToolSource.All();

        public static IEnumerable<object[]> ToolNames => Tools.Select(t => new object[] { t.ToolName });

        private static ToolSource Tool(string name) => Tools.Single(t => t.ToolName == name);

        [Theory]
        [MemberData(nameof(ToolNames))]
        public void EveryAction_DeclaresExactlyTheArgumentsItsCodeIsHanded(string name) =>
            Assert.Empty(Differences(Tool(name)));

        [Theory]
        [MemberData(nameof(ToolNames))]
        public void EveryArgumentAMethodIsHanded_IsUsedInIt(string name) =>
            Assert.Empty(Tool(name).Methods.SelectMany(m => m.Parameters
                .Where(p => !Regex.IsMatch(m.Body, $@"\b{p.Name}\b")).Select(p => $"{m.Name} never uses {p.Name}")));

        [Theory]
        [MemberData(nameof(ToolNames))]
        public void EveryArgument_IsPassedToTheCheck_UnderItsOwnName(string name)
        {
            var tool = Tool(name);
            Assert.Equal(tool.Parameters.Select(p => p.Name).Where(n => n != "action").OrderBy(n => n, StringComparer.Ordinal),
                tool.Given.Select(g => g.Name).OrderBy(n => n, StringComparer.Ordinal));
            Assert.Empty(tool.Given.Select(g => WrongValue(tool.Parameters.Single(p => p.Name == g.Name), g.Expression)).Where(e => e != null));
        }

        [Theory]
        [MemberData(nameof(ToolNames))]
        public void ARequiredArgument_HasNoDefault_ThatWouldReadAsMissing(string name)
        {
            var tool = Tool(name);
            var withDefault = tool.Given.Where(g => g.Expression != g.Name && g.Expression != $"UnifiedToolHelpers.Given({g.Name})").Select(g => g.Name);
            Assert.Empty(tool.Actions.Values.SelectMany(a => a.Required).Intersect(withDefault));
        }

        [Theory]
        [MemberData(nameof(ToolNames))]
        public void ABooleanWithADefault_CountsAsLeftOut_WhenItSaysThatDefault(string name)
        {
            var tool = Tool(name);
            var given = tool.Given.ToDictionary(g => g.Name, g => g.Expression);
            foreach (Match read in Regex.Matches(tool.Body, @"\.Read\(""\s*"", (\w+)\) \?\? (true|false)"))
            {
                var (argument, value) = (read.Groups[1].Value, read.Groups[2].Value);
                // layer_create makes a visible layer when it is left out; layer_set leaves the layer as it is.
                if (name == "rhino_scene" && argument == "visible") continue;
                Assert.Equal($"UnifiedToolHelpers.GivenFlag({argument}, {value})", given[argument]);
            }
        }

        [Theory]
        [MemberData(nameof(ToolNames))]
        public void NoToolKeepsAnArgumentInAField(string name) =>
            // The switch is then the only way an argument reaches an action.
            Assert.Equal(new[] { "_context" }, Tool(name).InstanceFields);

        // ---- the scan sees what it is there to see ----

        private const string Sample = @"
            class Sample {
                private readonly GrasshopperContext _context;
                private static readonly UnifiedToolInfo ToolInfo = new UnifiedToolInfo {
                    ToolName = ""sample"",
                    Actions = new Dictionary<string, ActionInfo> {
                        [""go""] = new ActionInfo { Name = ""go"", Required = new[] { ""id"" }, Optional = new[] { ""fast"", ""wait"" }, Tips = new[] { ""} not a brace ("" } },
                        [""made""] = MadeActionInfo(),
                        [""help""] = new ActionInfo { Name = ""help"" }
                    }
                };
                private static ActionInfo MadeActionInfo()
                {
                    return new ActionInfo { Optional = new[] { ""path"" } };
                }
                [McpServerTool, Description(""Actions: go|made (both)"")]
                public string Sample(
                    [Description(""x, or y"")] string action,
                    [Description(""An id"")] string id = null, // the object
                    string fast = null, int wait = 30, string path = null)
                {
                    var given = UnifiedToolHelpers.BuildParams((""id"", id), (""fast"", UnifiedToolHelpers.GivenFlag(fast, false)), (""wait"", UnifiedToolHelpers.Given(wait, 30)), (""path"", path));
                    bool fastBool = flags.Read(""fast"", fast) ?? false;
                    if (!TryRead(wait, out var seconds)) return null;
                    return action.ToLowerInvariant() switch
                    {
                        ""go"" => ActionGo(id, fastBool, seconds),
                        ""made"" => ActionMade(path),
                        _ => null
                    };
                }
                private string ActionGo(string id, bool fast, int wait) { return $""{id} {(fast ? ""quick"" : ""slow"")}"" + wait; }
                private string ActionMade(string path) => path; // path
            }";

        private static ToolSource Read(string from = "", string to = "") =>
            new("Sample", from.Length == 0 ? Sample : Sample.Contains(from) ? Sample.Replace(from, to) : throw new ArgumentException(from));

        [Fact]
        public void TheSampleHasNoDifference()
        {
            Assert.Empty(Differences(Read()));
            Assert.Equal(new[] { "fast", "id", "wait" }, Read().Reaching("go"));
            Assert.Equal(new[] { "_context" }, Read().InstanceFields);
        }

        [Theory]
        [InlineData(@"""fast"", ""wait""", @"""fast""", "go is handed wait, which its help does not declare")]
        [InlineData(@"""fast"", ""wait""", @"""fast"", ""wait"", ""path""", "go declares path, which its code is not handed")]
        [InlineData(@"{ ""path"" }", @"{ }", "made is handed path, which its help does not declare")]
        [InlineData(@"ActionGo(id, fastBool, seconds)", @"ActionGo(id, fastBool, 5)", "go declares wait, which its code is not handed")]
        [InlineData(@"""made"" => ActionMade(path),", "", "made has help and no code")]
        [InlineData(@"_ => null", @"""more"" => ActionMade(path), _ => null", "more has code and no help")]
        public void TheScanSeesADifference(string from, string to, string expected) =>
            Assert.Contains(expected, Differences(Read(from, to.Replace(", _ =>", ",\n_ =>"))));

        [Theory]
        [InlineData("wait; }", "1; }", "wait")]
        [InlineData("(fast ?", "(true ?", "fast")]
        [InlineData("=> path;", "=> null;", "path")]
        public void TheScanSeesAnUnusedParameter(string from, string to, string unused) =>
            Assert.Contains(unused, Read(from, to).Methods.SelectMany(m => m.Parameters.Where(p => !Regex.IsMatch(m.Body, $@"\b{p.Name}\b"))).Select(p => p.Name));

        [Theory]
        [InlineData("double", "double.NaN", "UnifiedToolHelpers.Given(x)", true)]
        [InlineData("double", "double.NaN", "x", false)]
        [InlineData("int", "30", "UnifiedToolHelpers.Given(x, 30)", true)]
        [InlineData("int", "30", "UnifiedToolHelpers.Given(x, 50)", false)]
        [InlineData("int", "30", "x", false)]
        [InlineData("string", "\"all\"", "x", false)]
        [InlineData("string", "\"all\"", "UnifiedToolHelpers.Given(x, \"all\")", true)]
        [InlineData("string", "null", "x", true)]
        [InlineData("string", "null", "UnifiedToolHelpers.Given(x, \"up\")", true)]
        [InlineData("string", "null", "UnifiedToolHelpers.GivenFlag(x, true)", true)]
        [InlineData("string", "null", "x ?? y", false)]
        [InlineData("string", "null", "y", false)]
        public void TheScanSeesAnArgumentPassedWrongly(string type, string whenOmitted, string expression, bool right) =>
            Assert.Equal(right, WrongValue(new ToolSource.Parameter("x", type, whenOmitted, ""), expression) == null);

        // ---- the rules ----

        private static IReadOnlyList<string> Differences(ToolSource tool)
        {
            var found = tool.Actions.Keys.Except(tool.Dispatch.Keys).Select(a => $"{a} has help and no code")
                .Concat(tool.Dispatch.Keys.Except(tool.Actions.Keys).Select(a => $"{a} has code and no help")).ToList();
            foreach (var action in tool.Actions.Keys.Intersect(tool.Dispatch.Keys))
            {
                var info = tool.Actions[action];
                var declared = info.Required.Concat(info.Optional).ToList();
                var handed = tool.Reaching(action);
                found.AddRange(handed.Except(declared).Select(n => $"{action} is handed {n}, which its help does not declare"));
                found.AddRange(declared.Except(handed).Select(n => $"{action} declares {n}, which its code is not handed"));
                found.AddRange(declared.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => $"{action} declares {g.Key} twice"));
                found.AddRange(info.Aliases.Where(a => !info.Optional.Contains(a.Key) || !declared.Contains(a.Value)).Select(a => $"{action} has an alias {a.Key} for {a.Value}, and does not declare both"));
            }
            found.AddRange(tool.Parameters.Select(p => p.Name).Where(n => n != "action")
                .Except(tool.Actions.Values.SelectMany(a => a.Required.Concat(a.Optional))).Select(n => $"no action takes {n}"));
            return found;
        }

        /// <summary>What is wrong with how an argument is passed to the check, or null: a default must become null, and nothing else may.</summary>
        private static string WrongValue(ToolSource.Parameter parameter, string expression)
        {
            var (name, value) = (parameter.Name, parameter.Default);
            var allowed = value switch
            {
                "double.NaN" => new[] { $@"UnifiedToolHelpers\.Given\({name}\)" },
                "null" => new[] { name, $@"UnifiedToolHelpers\.Given\({name}, ""[^""]+""\)", $@"UnifiedToolHelpers\.GivenFlag\({name}, (true|false)\)" },
                _ => new[] { $@"UnifiedToolHelpers\.Given\({name}, {Regex.Escape(value ?? "")}\)" }
            };
            return allowed.Any(pattern => Regex.IsMatch(expression, $"^{pattern}$")) ? null : $"{name} = {value} is passed as {expression}";
        }
    }
}
