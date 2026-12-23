using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// The steps for each form of an <c>unused_argument</c> refusal are written out in three places an
    /// agent reads: the server instructions, the common-errors guide and the best-practices guide. An
    /// agent follows the steps for the form its <c>error</c> shows, so a form one of them leaves out, or
    /// words differently from the refusal, sends it to "any other sentence". Each form here is made by
    /// <c>ActionArguments</c> itself, and a new <c>UnusedWhen</c> form fails until it is added here,
    /// and so to every place.
    /// </summary>
    public class UnusedArgumentAdviceTests
    {
        private static readonly UnifiedToolInfo Tool = new()
        {
            ToolName = "gh_sample",
            Actions = new Dictionary<string, ActionInfo>
            {
                ["save"] = new() { Name = "save", Required = new[] { "path" } },
                ["search"] = new() { Name = "search", Optional = new[] { "query", "type" }, Aliases = new Dictionary<string, string> { ["type"] = "query" } },
                ["given"] = new() { Name = "given", Optional = new[] { "id", "ids" }, NotUsed = new[] { UnusedWhen.Given("ids", "id") } },
                ["notgiven"] = new() { Name = "notgiven", Optional = new[] { "targetId", "sourceParam" }, NotUsed = new[] { UnusedWhen.NotGiven("targetId", "sourceParam") } },
                ["is"] = new() { Name = "is", Optional = new[] { "enabled", "timeout" }, NotUsed = new[] { UnusedWhen.Is("enabled", "false", "timeout") } },
                ["isnot"] = new() { Name = "isnot", Optional = new[] { "operation", "count" }, NotUsed = new[] { UnusedWhen.IsNot("operation", "set_count", "count") } }
            }
        };

        /// <summary>Each form: the call that is refused in it, and the words that name it, in the refusal and in each place.</summary>
        private static readonly (string Form, string Action, (string Name, object Value)[] Given, Regex Words)[] Forms =
        {
            ("NoSuchArgument", "save", new (string, object)[] { ("path", "a.gh"), ("timeout", "5") }, new Regex(@"has no argument")),
            ("Alias", "search", new (string, object)[] { ("query", "a"), ("type", "b") }, new Regex(@"is another name for")),
            (nameof(UnusedWhen.Given), "given", new (string, object)[] { ("id", "a"), ("ids", "b") }, new Regex(@"is not used when '?\w+'? is given")),
            (nameof(UnusedWhen.NotGiven), "notgiven", new (string, object)[] { ("sourceParam", "a") }, new Regex(@"is not used without '?\w+")),
            (nameof(UnusedWhen.Is), "is", new (string, object)[] { ("enabled", "false"), ("timeout", "5") }, new Regex(@"is not used when '?\w+'?=")),
            (nameof(UnusedWhen.IsNot), "isnot", new (string, object)[] { ("operation", "add"), ("count", "2") }, new Regex(@"is not used unless '?\w+'?="))
        };

        private static string Plugin => Path.Combine(ToolSource.RepoRoot(), "src", "Cordyceps");

        /// <summary>Where the steps are written, by what an agent reads there.</summary>
        private static IEnumerable<(string Place, string Text)> Places()
        {
            var instructions = File.ReadAllLines(Path.Combine(Plugin, "McpServer.cs")).Where(l => l.Contains("- code unused_argument:")).ToList();
            Assert.Single(instructions);
            yield return ("the server instructions' unused_argument line", instructions[0]);
            yield return ("CommonErrorsGuide.md", File.ReadAllText(Path.Combine(Plugin, "Knowledge", "CommonErrorsGuide.md")));
            yield return ("BestPracticesGuide.md", File.ReadAllText(Path.Combine(Plugin, "Knowledge", "BestPracticesGuide.md")));
        }

        [Fact]
        public void EveryFormOfTheCondition_IsListed()
        {
            var factories = typeof(UnusedWhen).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.ReturnType == typeof(UnusedWhen)).Select(m => m.Name);

            Assert.Equal(factories.OrderBy(n => n, StringComparer.Ordinal),
                Forms.Select(f => f.Form).Where(f => f != "NoSuchArgument" && f != "Alias").OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void EachForm_IsWordedAsTheRefusalWordsIt_InEveryPlaceAgentsRead()
        {
            var places = Places().ToList();
            foreach (var (form, action, given, words) in Forms)
            {
                var reply = JObject.Parse(UnifiedToolHelpers.ValidateAction(Tool, action, UnifiedToolHelpers.BuildParams(given)));
                Assert.Equal("unused_argument", (string)reply["code"]);
                Assert.True(words.IsMatch((string)reply["error"]), $"{form}: the refusal reads \"{reply["error"]}\", which {words} no longer matches.");

                foreach (var (place, text) in places)
                    Assert.True(words.IsMatch(text), $"{form} (\"{reply["error"]}\") has no steps in {place}.");
            }
        }
    }
}
