using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Cordyceps.Core;
using Cordyceps.Core.Batch;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// What <see cref="BatchRequest"/> makes of the <c>steps</c> text: the limits, each step's
    /// arguments, and every mistake that can be found without looking at the canvas, each on its step.
    /// </summary>
    public class BatchRequestTests
    {
        private static IReadOnlyList<BatchStep> Read(string json)
        {
            Assert.True(BatchRequest.TryParse(json, out var steps, out var error), error);
            Assert.Null(error);
            return steps;
        }

        private static string Refused(string json)
        {
            Assert.False(BatchRequest.TryParse(json, out var steps, out var error));
            Assert.Null(steps);
            return error;
        }

        private static BatchFault TheFault(string step)
        {
            return Assert.Single(Assert.Single(Read($"[{step}]")).Faults);
        }

        // ---- the list ----

        [Fact]
        public void EveryKindOfStep_IsReadWithItsArguments()
        {
            var steps = Read(@"[
                {""action"":""add"",""type"":""Number Slider"",""x"":10,""y"":-20.5,""nickname"":""W"",""min"":1,""max"":9,""value"":""3"",""decimals"":2,""ref"":""w""},
                {""action"":""set"",""id"":""COUNT"",""value"":7},
                {""action"":""connect"",""from"":""w"",""to"":""COUNT.N""},
                {""action"":""move"",""id"":""COUNT"",""x"":0,""y"":1},
                {""action"":""group_create"",""name"":""G"",""ids"":[""w"",""COUNT""],""color"":""red"",""ref"":""g""}]");

            Assert.All(steps, s => Assert.Empty(s.Faults));
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, steps.Select(s => s.Index));
            Assert.Equal(BatchRequest.Actions, steps.Select(s => s.Action));
            Assert.Equal(Enum.GetValues<BatchStepKind>(), steps.Select(s => s.Kind));

            var add = steps[0];
            Assert.Equal(("Number Slider", 10.0, -20.5, "W", 1.0, 9.0, "3", 2, "w"),
                (add.Type, add.X, add.Y, add.Nickname, add.Min, add.Max, add.Value, add.Decimals, add.Ref));
            Assert.Equal(("COUNT", "7"), (steps[1].Id, steps[1].Value));
            Assert.Equal(("w", "COUNT.N"), (steps[2].From, steps[2].To));
            Assert.Equal(("COUNT", 0.0, 1.0), (steps[3].Id, steps[3].X, steps[3].Y));
            Assert.Equal(("G", "red", "g"), (steps[4].Name, steps[4].Color, steps[4].Ref));
            Assert.Equal(new[] { "w", "COUNT" }, steps[4].Ids);
        }

        [Fact]
        public void AnArgumentNotGiven_OrNull_HasTheSingleActionsAbsentValue()
        {
            var add = Read(@"[{""action"":""add"",""type"":""Panel"",""x"":0,""y"":0,""value"":null,""decimals"":null,""ref"":null}]")[0];

            Assert.Empty(add.Faults);
            Assert.True(double.IsNaN(add.Min) && double.IsNaN(add.Max));
            Assert.Equal(-1, add.Decimals);
            Assert.Null(add.Value);
            Assert.Null(add.Nickname);
            Assert.Null(add.Ref);
        }

        [Theory]
        [InlineData("1.50", "1.50")]
        [InlineData("true", "true")]
        [InlineData("\"2026-01-01\"", "2026-01-01")]
        [InlineData("\"\"", "")]
        public void AValue_IsTheTextACallWouldGetForIt(string json, string expected)
        {
            Assert.Equal(expected, Read($@"[{{""action"":""set"",""id"":""a"",""value"":{json}}}]")[0].Value);
        }

        [Fact]
        public void NumbersMayBeText_AsInACall_AndTheActionsCaseIsIgnored()
        {
            var step = Read(@"[{""action"":""MOVE"",""id"":""a"",""x"":""100"",""y"":""-2.5""}]")[0];

            Assert.Empty(step.Faults);
            Assert.Equal(("move", 100.0, -2.5), (step.Action, step.X, step.Y));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void NoText_IsRefused(string steps) => Assert.StartsWith("'steps' is empty", Refused(steps));

        [Fact]
        public void BrokenJson_IsRefused_NeverReadAsNoSteps_AndSaysWhere()
        {
            var error = Refused("[{\"action\":\"set\",\n \"id\" \"a\"}]");

            Assert.StartsWith("'steps' is not valid JSON:", error);
            Assert.Contains("LineNumber: 1", error);
        }

        [Theory]
        [InlineData("null", "null")]
        [InlineData("{\"action\":\"set\"}", "an object")]
        [InlineData("\"add\"", "text")]
        [InlineData("7", "a number")]
        public void AnythingButAnArray_IsRefused(string steps, string what) =>
            Assert.StartsWith($"'steps' must be a JSON array of steps, not {what}", Refused(steps));

        [Fact]
        public void AnEmptyArray_IsRefused() => Assert.Contains("no steps", Refused("[]"));

        // ---- the limits ----

        [Fact]
        public void TheStepLimit_IsInclusive()
        {
            string Steps(int n) => "[" + string.Join(",", Enumerable.Repeat(@"{""action"":""set"",""id"":""a"",""value"":1}", n)) + "]";

            Assert.Equal(BatchRequest.MaxSteps, Read(Steps(BatchRequest.MaxSteps)).Count);
            Assert.Contains("201 steps; a batch takes at most 200", Refused(Steps(BatchRequest.MaxSteps + 1)));
        }

        [Fact]
        public void TheSizeLimit_IsCheckedBeforeTheTextIsRead()
        {
            // Not JSON, so a parse would have answered differently.
            Assert.Contains("a batch takes at most 200000", Refused(new string('x', BatchRequest.MaxCharacters + 1)));
            Assert.Contains("not valid JSON", Refused(new string('x', BatchRequest.MaxCharacters)));
        }

        [Fact]
        public void TheGroupLimit_IsOnTheStep()
        {
            string Group(int n) => $@"{{""action"":""group_create"",""name"":""g"",""ids"":[{string.Join(",", Enumerable.Repeat("\"a\"", n))}]}}";

            Assert.Empty(Read($"[{Group(BatchRequest.MaxGroupIds)}]")[0].Faults);
            var fault = TheFault(Group(BatchRequest.MaxGroupIds + 1));
            Assert.Equal("ids", fault.Argument);
            Assert.Contains("lists 201 objects", fault.Error);
        }

        // ---- one step ----

        [Fact]
        public void EveryFaultOfEveryStep_IsKept_AndTheGoodStepsAreStillRead()
        {
            var steps = Read(@"[
                5,
                {""action"":""add"",""type"":""Panel"",""x"":""left"",""colour"":1},
                {""action"":""set"",""id"":""a"",""value"":1}]");

            var whole = Assert.Single(steps[0].Faults);
            Assert.Null(whole.Argument);
            Assert.StartsWith("steps[0] must be an object with an 'action', not a number", whole.Error);

            Assert.Equal(new[] { "colour", "x", "y" }, steps[1].Faults.Select(f => f.Argument));
            Assert.Empty(steps[2].Faults);
        }

        [Fact]
        public void AMisspelledArgument_IsRefused_WithTheNearestName()
        {
            var fault = TheFault(@"{""action"":""move"",""id"":""a"",""x"":0,""y"":0,""nicknam"":""b""}");
            Assert.Equal("'move' has no argument 'nicknam'. It takes id, x, y.", fault.Error);

            fault = TheFault(@"{""action"":""add"",""type"":""Panel"",""x"":0,""y"":0,""nicknam"":""b""}");
            Assert.Contains("'nicknam' (did you mean 'nickname'?)", fault.Error);
        }

        [Theory]
        [InlineData("\"b\"")]
        [InlineData("null")]
        [InlineData("\"\"")]
        public void ANameThatIsNoArgument_IsRefused_WhateverItsValue_AndWithNoCode(string value)
        {
            // unused_argument would say "send it again without it", which loses the nickname meant.
            var step = Assert.Single(Read(@"[{""action"":""add"",""type"":""Panel"",""x"":0,""y"":0,""nicknam"":" + value + "}]"));
            var fault = Assert.Single(step.Faults);
            Assert.Equal("nicknam", fault.Argument);
            Assert.Contains("(did you mean 'nickname'?)", fault.Error);
            Assert.Null(fault.ToJson(step, detailed: true)["code"]);
        }

        [Theory]
        [InlineData(@"{""action"":""move"",""id"":""a"",""x"":1e39,""y"":0}", "x")]
        [InlineData(@"{""action"":""add"",""type"":""Panel"",""x"":0,""y"":-1e39}", "y")]
        public void APositionTheCanvasCannotHold_IsRefused(string step, string argument)
        {
            var fault = TheFault(step);
            Assert.Equal(argument, fault.Argument);
            Assert.Contains("beyond what the canvas can hold", fault.Error);
        }

        [Fact]
        public void AnArgumentTheStepDoesNotTake_IsRefused_AsTheSingleActionRefusesIt()
        {
            var step = Assert.Single(Read(@"[{""action"":""move"",""id"":""a"",""x"":0,""y"":0,""nickname"":""b"",""timeout"":5}]"));

            Assert.Equal(new[] { "nickname", "timeout" }, step.Faults.Select(f => f.Argument));
            Assert.All(step.Faults, f =>
            {
                var entry = f.ToJson(step, detailed: true);
                Assert.Equal("unused_argument", (string)entry["code"]);
                Assert.Equal(new[] { f.Argument }, entry["unused"].Select(u => (string)u));
            });
        }

        [Theory]
        [InlineData("null")]
        [InlineData("\"\"")]
        public void AnArgumentThatGivesNothing_IsNotRefused(string nothing) =>
            Assert.Empty(Assert.Single(Read(@"[{""action"":""move"",""id"":""a"",""x"":0,""y"":0,""nickname"":" + nothing + "}]")).Faults);

        [Theory]
        [InlineData("sourceId", "from='OBJECT.PORT'")]
        [InlineData("targetParam", "to='OBJECT.PORT'")]
        [InlineData("ref", "only a step that creates an object takes a ref")]
        [InlineData("connections", "one step for each")]
        public void AnotherActionsArgument_IsRefused_WithWhatToWriteInstead(string name, string hint)
        {
            var fault = TheFault($@"{{""action"":""connect"",""from"":""a"",""to"":""b"",""{name}"":""c""}}");
            Assert.Equal(name, fault.Argument);
            Assert.Contains(hint, fault.Error);
        }

        [Fact]
        public void TheWireArgumentHints_AreForConnectOnly()
        {
            var fault = TheFault(@"{""action"":""set"",""id"":""a"",""value"":1,""sourceParam"":""c""}");
            Assert.DoesNotContain("from=", fault.Error);
        }

        [Theory]
        [InlineData("group", "did you mean 'group_create'?")]
        [InlineData("conect", "did you mean 'connect'?")]
        [InlineData("delete", "'delete' is not a batch step.")]
        public void AnActionABatchDoesNotHave_IsRefused(string action, string text)
        {
            var fault = TheFault($@"{{""action"":""{action}""}}");
            Assert.Equal("action", fault.Argument);
            Assert.Contains(text, fault.Error);
            Assert.Contains("A batch takes add, set, connect, move, group_create", fault.Error);
        }

        [Fact]
        public void AStepWithNoAction_IsRefused()
        {
            Assert.Contains("needs an 'action'", TheFault(@"{""id"":""a""}").Error);
        }

        [Fact]
        public void AMissingArgument_IsRefused_ButEmptyTextIsAnAnswer()
        {
            var fault = TheFault(@"{""action"":""set"",""id"":""a""}");
            Assert.Equal("value", fault.Argument);
            Assert.Equal("'set' needs 'value' (it takes id, value).", fault.Error);

            Assert.Empty(Read(@"[{""action"":""set"",""id"":""a"",""value"":""""}]")[0].Faults);
        }

        [Fact]
        public void AnArgumentGivenTwice_IsRefused()
        {
            var fault = TheFault(@"{""action"":""set"",""id"":""a"",""value"":1,""value"":2}");
            Assert.Equal("value", fault.Argument);
            Assert.Contains("more than once", fault.Error);
        }

        [Theory]
        [InlineData("1e999")]
        [InlineData("\"NaN\"")]
        [InlineData("\"Infinity\"")]
        public void APositionThatIsNoFiniteNumber_IsRefused(string x)
        {
            Assert.Equal("x", TheFault($@"{{""action"":""move"",""id"":""a"",""x"":{x},""y"":0}}").Argument);
        }

        [Fact]
        public void Ids_MayBeTheTextTheSingleActionTakes()
        {
            Assert.Equal(new[] { "a", "b" }, Read(@"[{""action"":""group_create"",""name"":""g"",""ids"":""[\""a\"",\""b\""]""}]")[0].Ids);
            Assert.Null(Read(@"[{""action"":""group_create"",""name"":""g"",""ids"":""""}]")[0].Ids);
        }

        [Theory]
        [InlineData("['W','M']")]
        [InlineData("[\"W\",\"M\",]")]
        public void IdsAsText_AreReadAsTheSingleActionReadsThem(string text)
        {
            Assert.True(ParseHelpers.TryDeserializeArray<string>(text, out var single, out _));

            var step = Read(new JArray(new JObject { ["action"] = "group_create", ["name"] = "g", ["ids"] = text }).ToString())[0];

            Assert.Empty(step.Faults);
            Assert.Equal(single, step.Ids);
        }

        [Fact]
        public void TheGroupLimit_CountsIdsGivenAsTextToo()
        {
            var many = new JArray(Enumerable.Range(0, BatchRequest.MaxGroupIds + 1).Select(i => $"n{i}")).ToString();

            Assert.Contains("201 objects", TheFault(new JObject { ["action"] = "group_create", ["name"] = "g", ["ids"] = many }.ToString()).Error);
        }

        [Theory]
        [InlineData("\"a\"")]
        [InlineData("\"[null]\"")]
        [InlineData("\"{}\"")]
        [InlineData("{}")]
        [InlineData("[\"a\", null]")]
        [InlineData("[[\"a\"]]")]
        public void IdsThatAreNoListOfNames_AreRefused_NeverReadAsNone(string ids)
        {
            var fault = TheFault($@"{{""action"":""group_create"",""name"":""g"",""ids"":{ids}}}");
            Assert.Equal("ids", fault.Argument);
        }

        [Fact]
        public void MalformedIdsText_IsRefused_WithWhatTheSingleActionSaysOfIt()
        {
            var text = @"[""W"" ""M""]";
            Assert.False(ParseHelpers.TryDeserializeArray<string>(text, out _, out var single));

            var fault = TheFault(new JObject { ["action"] = "group_create", ["name"] = "g", ["ids"] = text }.ToString());
            Assert.Equal("ids", fault.Argument);
            Assert.Contains("must be a JSON array", fault.Error);
            Assert.Contains("Invalid JSON format: ", fault.Error);
            Assert.EndsWith(single, fault.Error);
        }

        // ---- refs ----

        [Theory]
        [InlineData("")]
        [InlineData("my slider")]
        [InlineData("a.b")]
        [InlineData("é")]
        [InlineData("deadbeef")]
        [InlineData("0123456789")]
        [InlineData("11111111-1111-1111-1111-111111111111")]
        public void ARefThatIsNotAPlainWord_OrLooksLikeAnId_IsRefused(string name)
        {
            var fault = TheFault($@"{{""action"":""add"",""type"":""Panel"",""x"":0,""y"":0,""ref"":""{name}""}}");
            Assert.Equal("ref", fault.Argument);
        }

        [Fact]
        public void TheRefLengthLimit_IsInclusive()
        {
            string Add(int n) => $@"{{""action"":""add"",""type"":""Panel"",""x"":0,""y"":0,""ref"":""{new string('w', n)}""}}";

            Assert.Empty(Read($"[{Add(BatchRequest.MaxRefLength)}]")[0].Faults);
            Assert.Equal("ref", TheFault(Add(BatchRequest.MaxRefLength + 1)).Argument);
        }

        [Fact]
        public void ARefUsedTwice_IsTheSecondStepsFault_AndCaseMakesAnotherRef()
        {
            string Add(string name) => $@"{{""action"":""add"",""type"":""Panel"",""x"":0,""y"":0,""ref"":""{name}""}}";
            var steps = Read($"[{Add("a")},{Add("A")},{Add("a")}]");

            Assert.Empty(steps[0].Faults);
            Assert.Empty(steps[1].Faults);
            Assert.Contains("already the ref of step 0", Assert.Single(steps[2].Faults).Error);
        }

        // ---- what the guide teaches ----

        [Fact]
        public void TheExampleInTheGettingStartedGuide_IsABatchWithNothingWrong()
        {
            var guide = File.ReadAllText(Path.Combine(Path.GetDirectoryName(ThisFile()), "..", "Cordyceps", "Knowledge", "GettingStartedGuide.md"));
            var call = guide.IndexOf("gh_canvas(action='batch'", StringComparison.Ordinal);
            var start = guide.IndexOf("steps='", call, StringComparison.Ordinal) + "steps='".Length;
            var steps = Read(guide.Substring(start, guide.IndexOf('\'', start) - start));

            Assert.NotEmpty(steps);
            Assert.All(steps, s => Assert.Empty(s.Faults));
        }

        private static string ThisFile([CallerFilePath] string path = null) => path;
    }
}
