using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>A call uses every argument it was given, or is refused naming each one that it does not.</summary>
    public class ActionArgumentsTests
    {
        private static readonly UnifiedToolInfo Tool = new()
        {
            ToolName = "gh_sample",
            ArgumentHints = new Dictionary<string, string> { ["id"] = "Pin it first." },
            Actions = new Dictionary<string, ActionInfo>
            {
                ["save"] = new() { Name = "save", Required = new[] { "path" }, Example = "action='save', path='a.gh'" },
                ["info"] = new() { Name = "info" },
                ["search"] = new()
                {
                    Name = "search", Required = new[] { "query" }, Optional = new[] { "type", "limit" },
                    Aliases = new Dictionary<string, string> { ["type"] = "query" }
                },
                ["move"] = new() { Name = "move", Optional = new[] { "id", "x", "y", "moves" }, NotUsed = new[] { UnusedWhen.Given("moves", "id", "x", "y") } },
                ["solver"] = new() { Name = "solver", Required = new[] { "enabled" }, Optional = new[] { "timeout" }, NotUsed = new[] { UnusedWhen.Is("enabled", "false", "timeout") } },
                ["ports"] = new()
                {
                    Name = "ports", Required = new[] { "id" }, Optional = new[] { "operation", "count", "index" },
                    NotUsed = new[] { UnusedWhen.IsNot("operation", "set_count", "count"), UnusedWhen.Is("operation", "set_count", "index") }
                },
                ["render"] = new() { Name = "render", Optional = new[] { "wait", "timeout" }, NotUsed = new[] { UnusedWhen.NotGiven("wait", "timeout") } }
            }
        };

        private static JObject Check(string action, params (string Name, object Value)[] given)
        {
            var error = UnifiedToolHelpers.ValidateAction(Tool, action, UnifiedToolHelpers.BuildParams(given));
            return error == null ? null : JObject.Parse(error);
        }

        private static string[] Unused(JObject reply) => reply["unused"].Select(u => (string)u).ToArray();

        [Fact]
        public void AnArgumentTheActionDoesNotTake_IsRefused_WithWhatItDoesTake() =>
            Assert.Equal(JObject.Parse(@"{
                'success': false,
                'error': ""'save' has no argument 'timeout'. It takes path. Nothing was run."",
                'code': 'unused_argument',
                'unused': ['timeout'],
                'required': ['path'],
                'example': ""action='save', path='a.gh'""}").ToString(),
                Check("save", ("path", "a.gh"), ("timeout", "5")).ToString());

        [Fact]
        public void EveryArgumentAtFault_IsNamedAtOnce_BesideWhatIsMissing()
        {
            var reply = Check("save", ("timeout", "5"), ("x", 1.0));

            Assert.Equal(new[] { "timeout", "x" }, Unused(reply));
            Assert.Equal("Missing required params for 'save': path. 'save' has no arguments 'timeout', 'x'. It takes path. Nothing was run.", (string)reply["error"]);
        }

        [Fact]
        public void AnActionThatTakesNothing_SaysSo() =>
            Assert.Equal("'info' has no argument 'x'. It takes no arguments. Nothing was run.", (string)Check("info", ("x", 0.0))["error"]);

        [Fact]
        public void AHint_IsAdded_OnlyForItsOwnArgument()
        {
            Assert.Contains("Pin it first.", (string)Check("info", ("id", "a"))["error"]);
            Assert.DoesNotContain("Pin it first.", (string)Check("info", ("x", 1.0))["error"]);
        }

        [Fact]
        public void NullAndEmptyText_AreNotGiven_ButEmptyTextSatisfiesARequiredArgument()
        {
            Assert.Null(Check("info", ("x", null), ("id", "")));
            Assert.Null(Check("save", ("path", "")));
        }

        [Fact]
        public void FalseAndZero_AreGiven()
        {
            Assert.Equal(new[] { "enabled", "x" }, Unused(Check("info", ("enabled", "false"), ("x", 0.0))));
        }

        [Fact]
        public void TheActionsCase_DoesNotMatter() => Assert.Equal(new[] { "x" }, Unused(Check("INFO", ("x", 1.0))));

        [Fact]
        public void AnArgumentAnotherOneReplaces_IsRefused()
        {
            Assert.Null(Check("move", ("id", "a"), ("x", 1.0), ("y", 1.0)));
            Assert.Null(Check("move", ("moves", "[]")));

            var reply = Check("move", ("moves", "[]"), ("id", "a"), ("x", 1.0));
            Assert.Equal(new[] { "id", "x" }, Unused(reply));
            Assert.StartsWith("'id', 'x' are not used when 'moves' is given.", (string)reply["error"]);
        }

        [Theory]
        [InlineData("false")]
        [InlineData("No")]
        [InlineData("0")]
        public void AConditionOnABoolean_ReadsEverySpelling(string off)
        {
            Assert.Equal(new[] { "timeout" }, Unused(Check("solver", ("enabled", off), ("timeout", "60"))));
            Assert.Null(Check("solver", ("enabled", "true"), ("timeout", "60")));
        }

        [Fact]
        public void AConditionOnAValue_AppliesWhenItIsLeftOutToo()
        {
            Assert.Equal(new[] { "count" }, Unused(Check("ports", ("id", "a"), ("count", 3))));
            Assert.Null(Check("ports", ("id", "a"), ("operation", "Set_Count"), ("count", 3)));
            Assert.Equal(new[] { "index" }, Unused(Check("ports", ("id", "a"), ("operation", "set_count"), ("count", 3), ("index", 0))));
        }

        [Fact]
        public void AnArgumentThatNeedsAnother_IsRefusedWithoutIt()
        {
            Assert.Null(Check("render", ("wait", 10), ("timeout", 60)));
            Assert.Equal("'timeout' is not used without 'wait'. Nothing was run.", (string)Check("render", ("timeout", 60))["error"]);
        }

        [Fact]
        public void TwoNamesOfOneArgument_MayAgree_ButNotDiffer()
        {
            Assert.Null(Check("search", ("query", "circle"), ("type", "circle")));

            var reply = Check("search", ("query", "circle"), ("type", "line"));
            Assert.Equal(new[] { "type" }, Unused(reply));
            Assert.Contains("'type' is another name for 'query'", (string)reply["error"]);
        }

        [Fact]
        public void TheHelp_ListsTheConditions()
        {
            var actions = JObject.Parse(UnifiedToolHelpers.GenerateHelp(Tool))["actions"];

            Assert.Equal(new[] { "type: another name for query" }, actions["search"]["conditions"].Select(c => (string)c));
            Assert.Equal(new[] { "id, x, y: not used when 'moves' is given" }, actions["move"]["conditions"].Select(c => (string)c));
            Assert.Null(actions["info"]["conditions"]);
        }

        [Fact]
        public void ANumberReadsAsItWasWritten_UnderAnyLocale()
        {
            // A Rhino running in German would otherwise read 1.5 as "1,5" and see two different values.
            var saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("1.5", new GivenArguments(new Dictionary<string, object> { ["zoom"] = 1.5 }).Text("zoom"));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }
    }
}
