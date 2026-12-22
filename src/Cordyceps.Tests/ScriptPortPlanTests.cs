using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Contract tests for <see cref="ScriptPortPlan"/>: which half of a <c>gh_script</c> call decides
    /// the ports, that the built-in first output is never touched on either route, and that the
    /// ports the plan says it removes are the ports its sync removes. The tool only executes it.
    /// </summary>
    public class ScriptPortPlanTests
    {
        private const string Signature = "private void RunScript(double x, double z, ref object a) { a = x; }";

        private static ScriptPortSurface Surface(string[] inputs, string[] outputs,
            string typeName = "CSharpComponent", bool canVary = true) =>
            new ScriptPortSurface(typeName, canVary, inputs.Select(n => (n, "item")).ToList(), outputs);

        private static ScriptPortSurface Default() => Surface(new[] { "x", "y" }, new[] { "out", "a" });

        private static List<ScriptParamDef> Defs(params string[] names) =>
            names.Select(n => new ScriptParamDef { Name = n, Type = "", Access = "" }).ToList();

        // ---- Which half of the call decides the ports ----

        [Fact]
        public void ForConfigure_NoSides_TheCodeDecides()
        {
            var plan = ScriptPortPlan.ForConfigure(Default(), null, null, Signature);

            Assert.Equal(ScriptPortRoute.Source, plan.Route);
            Assert.Equal(new[] { "x", "z" }, plan.Inputs.Target);
            Assert.True(plan.WritesSource);
            Assert.False(plan.AppliesParameters);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void ForConfigure_AnySide_TheSidesDecide_WhateverTheCodeDeclares(bool withInputs, bool withOutputs)
        {
            var plan = ScriptPortPlan.ForConfigure(Default(),
                withInputs ? Defs("x", "y") : null, withOutputs ? Defs("a") : null, Signature);

            Assert.Equal(ScriptPortRoute.Parameters, plan.Route);
            Assert.True(plan.WritesSource);
            Assert.True(plan.AppliesParameters);
            // The signature drops y. The sides keep it, and they win.
            Assert.False(plan.ChangesPorts);
            Assert.True(plan.Removal.IsEmpty);
        }

        [Fact]
        public void ForConfigure_OneSide_LeavesTheOtherAlone()
        {
            var plan = ScriptPortPlan.ForConfigure(Default(), Defs("x"), null, null);

            Assert.NotNull(plan.Inputs);
            Assert.Null(plan.Outputs);
            Assert.False(plan.WritesSource);
        }

        [Fact]
        public void ForConfigure_AnEmptySide_ClearsIt()
        {
            var plan = ScriptPortPlan.ForConfigure(Default(), Defs(), null, null);

            Assert.Equal(ScriptPortRoute.Parameters, plan.Route);
            Assert.Equal(new[] { "x", "y" }, plan.Removal.Inputs);
        }

        [Fact]
        public void ForConfigure_Nothing_AppliesNothing()
        {
            var plan = ScriptPortPlan.ForConfigure(Default(), null, null, null);

            Assert.Equal(ScriptPortRoute.None, plan.Route);
            Assert.False(plan.Applies);
            Assert.False(plan.WritesSource);
            // It asks for nothing; it does not ask for what is already there.
            Assert.False(plan.ChangesNothing("anything"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(Signature)]
        public void ForConfigure_ASideOnFixedPorts_IsRefusedWhole(string code)
        {
            var surface = Surface(new[] { "x" }, new[] { "out", "a" }, canVary: false);

            var plan = ScriptPortPlan.ForConfigure(surface, Defs("p"), null, code);

            Assert.Equal(ScriptPortRoute.ParametersRefused, plan.Route);
            Assert.False(plan.Applies);
            Assert.False(plan.WritesSource);
            Assert.True(plan.Removal.IsEmpty);
            Assert.False(plan.ChangesNothing(code));
        }

        [Fact]
        public void ForSource_OnFixedPorts_WritesTheCodeAndLeavesThePorts()
        {
            var plan = ScriptPortPlan.ForSource(Surface(new[] { "q" }, new[] { "out" }, canVary: false), Signature);

            Assert.Equal(ScriptPortRoute.Source, plan.Route);
            Assert.True(plan.WritesSource);
            Assert.Null(plan.Inputs);
            Assert.Null(plan.Outputs);
            Assert.True(plan.Removal.IsEmpty);
        }

        [Theory]
        [InlineData("CSharpComponent", "a = x + 1;")]
        [InlineData("Python3Component", "def RunScript(self, q):\n    return q")]
        [InlineData("ScriptComponent", "#! python 3\ndef RunScript(self, q):\n    return q")]
        [InlineData("CSharpComponent", "")]
        public void ForSource_CodeThatDeclaresNoPorts_LeavesThemAlone(string typeName, string code)
        {
            var plan = ScriptPortPlan.ForSource(Surface(new[] { "x", "y" }, new[] { "out", "a" }, typeName), code);

            Assert.True(plan.WritesSource);
            Assert.False(plan.ChangesPorts);
            Assert.Null(plan.Inputs);
            Assert.True(plan.Removal.IsEmpty);
        }

        // ---- Output 0 belongs to the component ----

        [Fact]
        public void BothRoutes_NeverTouchTheBuiltInOutput()
        {
            var fromCode = ScriptPortPlan.ForSource(Default(), "private void RunScript(double x, double y, ref object b) { }");
            var fromSides = ScriptPortPlan.ForConfigure(Default(), null, Defs("b"), null);

            foreach (var plan in new[] { fromCode, fromSides })
            {
                Assert.Equal(new[] { "a" }, plan.Outputs.Existing);
                Assert.Equal(new[] { "b" }, plan.Outputs.Target);
                Assert.Equal(new[] { "a" }, plan.Removal.Outputs);
                // The sync's own indices start past 'out': position 0 is the component's output 1.
                Assert.Equal(1, plan.Outputs.FirstIndex);
                Assert.Equal(new[] { 0 }, plan.Outputs.Sync.RemoveExistingIndicesDescending);
                Assert.Equal(0, Assert.Single(plan.Outputs.Sync.Insertions).TargetIndex);
            }
        }

        [Fact]
        public void BothRoutes_ClearingTheOutputs_KeepsTheBuiltInOne()
        {
            var fromCode = ScriptPortPlan.ForSource(Default(), "private void RunScript(double x, double y) { }");
            var fromSides = ScriptPortPlan.ForConfigure(Default(), null, Defs(), null);

            Assert.Equal(new[] { "a" }, fromCode.Removal.Outputs);
            Assert.Equal(new[] { "a" }, fromSides.Removal.Outputs);
        }

        [Fact]
        public void AScriptOutputNamedLikeTheBuiltInOne_IsItsOwnPort()
        {
            // The rule is position, not name: asking for an 'out' adds one after the built-in.
            var plan = ScriptPortPlan.ForConfigure(Default(), null, Defs("out", "a"), null);

            Assert.True(plan.Removal.IsEmpty);
            Assert.Equal("out", Assert.Single(plan.Outputs.Sync.Insertions).Name);
        }

        [Fact]
        public void Inputs_HaveNoBuiltInPort()
        {
            var plan = ScriptPortPlan.ForConfigure(Default(), Defs("y"), null, null);

            Assert.Equal(0, plan.Inputs.FirstIndex);
            Assert.Equal(new[] { "x" }, plan.Removal.Inputs);
        }

        [Fact]
        public void AComponentWithNoOutputs_HasNothingToSkip()
        {
            var plan = ScriptPortPlan.ForConfigure(Surface(Array.Empty<string>(), Array.Empty<string>()), null, Defs(), null);

            Assert.False(plan.ChangesPorts);
        }

        // ---- The check and the sync read one plan ----

        [Theory]
        [InlineData("x", "a")]
        [InlineData("x,y,z", "a,b")]
        [InlineData("y,x", "b")]
        [InlineData("p,q", "")]
        [InlineData("", "a")]
        public void BothRoutes_ReportExactlyThePortsTheirSyncRemoves(string inputs, string outputs)
        {
            string[] ins = inputs.Split(',', StringSplitOptions.RemoveEmptyEntries);
            string[] outs = outputs.Split(',', StringSplitOptions.RemoveEmptyEntries);
            string code = "private void RunScript("
                + string.Join(", ", ins.Select(n => "object " + n).Concat(outs.Select(n => "ref object " + n))) + ") { }";

            var fromCode = ScriptPortPlan.ForSource(Default(), code);
            var fromSides = ScriptPortPlan.ForConfigure(Default(), Defs(ins), Defs(outs), null);

            foreach (var plan in new[] { fromCode, fromSides })
            {
                Assert.Equal(Removed(plan.Inputs), plan.Removal.Inputs);
                Assert.Equal(Removed(plan.Outputs), plan.Removal.Outputs);
            }
            // The same names give the same outcome whichever half of the call they arrive in.
            Assert.Equal(fromCode.Removal.Inputs, fromSides.Removal.Inputs);
            Assert.Equal(fromCode.Removal.Outputs, fromSides.Removal.Outputs);
            Assert.Equal(fromCode.ChangesPorts, fromSides.ChangesPorts);
        }

        private static List<string> Removed(ScriptPortSide side) =>
            side.Sync.RemoveExistingIndicesDescending.Reverse().Select(i => side.Existing[i]).ToList();

        [Fact]
        public void HasSamePorts_ComparesNamesInOrder_OnBothSides()
        {
            Assert.True(Default().HasSamePorts(Default()));
            Assert.False(Default().HasSamePorts(Surface(new[] { "y", "x" }, new[] { "out", "a" })));
            Assert.False(Default().HasSamePorts(Surface(new[] { "x", "y" }, new[] { "out", "A" })));
            Assert.False(Default().HasSamePorts(null));
        }

        // ---- Nothing to change ----

        [Fact]
        public void ChangesNothing_NeedsTheSameSourceAndTheSamePorts()
        {
            const string code = "private void RunScript(double x, double y, ref object a) { }";

            Assert.True(ScriptPortPlan.ForSource(Default(), code).ChangesNothing(code));
            Assert.False(ScriptPortPlan.ForSource(Default(), code).ChangesNothing("other"));
            Assert.False(ScriptPortPlan.ForSource(Default(), Signature).ChangesNothing(Signature));
        }

        [Fact]
        public void ChangesNothing_OnTheParameterRoute_ComparesTheSidesPastTheBuiltInOutput()
        {
            Assert.True(ScriptPortPlan.ForConfigure(Default(), Defs("x", "y"), Defs("a"), null).ChangesNothing(null));
            Assert.False(ScriptPortPlan.ForConfigure(Default(), Defs("x"), null, null).ChangesNothing(null));
            Assert.False(ScriptPortPlan.ForConfigure(Default(), Defs("x", "y"), null, "new").ChangesNothing("old"));
        }

        // ---- What configure answers ----

        [Fact]
        public void ConfigureMessage_FollowsTheRoute()
        {
            Assert.Equal("Parameters configured (1 inputs, 2 outputs)",
                ScriptPortPlan.ForConfigure(Default(), Defs("x"), null, null).ConfigureMessage(1, 2));
            Assert.Equal("Parameters configured (1 inputs, 2 outputs), source set",
                ScriptPortPlan.ForConfigure(Default(), Defs("x"), null, "a = x;").ConfigureMessage(1, 2));
            Assert.Equal("Source set (2 inputs, 2 outputs)",
                ScriptPortPlan.ForConfigure(Default(), null, null, "a = x;").ConfigureMessage(2, 2));
            Assert.StartsWith("No configuration applied.",
                ScriptPortPlan.ForConfigure(Default(), null, null, null).ConfigureMessage(2, 2));
        }
    }
}
