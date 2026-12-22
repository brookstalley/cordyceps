using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Contract tests for <see cref="RunScriptCheck"/>. The must-not-warn half is the larger one on
    /// purpose: a warning on a correct script is worse than the silence it replaces.
    /// </summary>
    public class RunScriptCheckTests
    {
        private const string CSharp = "CSharpComponent";
        private const string Unified = "ScriptComponent";

        // ---- The trap ----

        [Theory]
        // The form it was first reported in, and the form agents copy from the class template.
        [InlineData("void RunScript(object x, object y, out object a, out object b) { a = x; b = y; }")]
        [InlineData("private void RunScript(double x, ref object a)\n{\n    a = x;\n}\n")]
        [InlineData("using System;\nusing System.Collections.Generic;\nusing Rhino.Geometry;\n\nprivate void RunScript(List<Point3d> pts, ref object A)\n{\n    if (pts.Count > 0) { A = pts[0]; }\n}")]
        [InlineData("using static System.Math;\nusing P = Rhino.Geometry.Point3d;\nusing D = System.Collections.Generic.Dictionary<string, int>;\nvoid RunScript(double x, out object a) { a = Abs(x); }")]
        [InlineData("#region Usings\nusing System;\n#endregion\n#nullable disable\nvoid RunScript(out object a) { a = 1; }")]
        [InlineData("// #! csharp\n// #r \"nuget: Foo\"\n#r \"Bar.dll\"\nvoid RunScript(out object a) { a = 1; }")]
        [InlineData("static object RunScript(double x) => x * 2;")]
        [InlineData("async Task<List<int>> RunScript(int[] x) { return null; }")]
        [InlineData("\uFEFFvoid RunScript(out object a) { a = 1; }")]
        // Neither a comment nor a string is code, whatever it says.
        [InlineData("// RunScript(x, out a);\nvoid RunScript(object x, out object a) { a = x; } /* class RunScript; a = 1; */")]
        [InlineData("void RunScript(out object a) { a = \"class RunScript } \\\" }\"; }")]
        [InlineData("void RunScript(out object a) { a = @\"C:\\\" + \"}\" + '}' + '\\'' + '\\u007D'; }")]
        [InlineData("void RunScript(double x, out object a) { a = $\"{{ {x:F2} }}\" + $@\"\"\"{x}\"\" \\\"; }")]
        public void Warning_OnlyADefinition_Warns(string code)
        {
            var warning = RunScriptCheck.Warning(CSharp, code);

            Assert.NotNull(warning);
            Assert.Contains("never calls it", warning);
            Assert.Contains("top-level statements", warning);
        }

        [Fact]
        public void Warning_TheUnifiedComponent_IsJudgedOnlyWhenItsSourceSaysCSharp()
        {
            const string code = "void RunScript(object x, out object a) { a = x; }";

            Assert.NotNull(RunScriptCheck.Warning(Unified, "// #! csharp\n" + code));
            // With no language it has a languageWarning, and nothing here is known to be C#.
            Assert.Null(RunScriptCheck.Warning(Unified, code));
            Assert.Null(RunScriptCheck.Warning(Unified, "#! python 3\n" + code));
        }

        // ---- What Rhino itself writes ----

        [Fact]
        public void Warning_TheDefaultCSharpTemplate_IsSilent()
        {
            const string template = "// Grasshopper Script\nusing System;\n\na = \"Hello C# Scripting!\";\n\nConsole.WriteLine(a);\n";

            Assert.Null(RunScriptCheck.Warning(CSharp, template));
            Assert.Null(RunScriptCheck.Warning(Unified, "// #! csharp\n" + template));
        }

        // Rhino's "Script Instance" template: SDK mode, where Rhino calls RunScript itself.
        private const string ScriptInstance = """
            // Grasshopper Script Instance
            #region Usings
            using System;
            using System.Linq;
            using System.Collections.Generic;
            using Rhino;
            using Rhino.Geometry;
            using Grasshopper;
            using Grasshopper.Kernel;
            #endregion

            public class Script_Instance : GH_ScriptInstance
            {
                #region Notes
                /*
                  Members:
                    RhinoDoc RhinoDocument
                  Methods (Virtual & overridable):
                    Print(string text)
                */
                #endregion

                private void RunScript(object x, object y, out object a)
                {
                    // Write your logic here
                    a = null;
                }
            {MORE}
            }
            """;

        [Theory]
        [InlineData("")]
        [InlineData("    public override void BeforeRunScript()\n    {\n    }\n    public override BoundingBox ClippingBox => BoundingBox.Empty;")]
        public void Warning_TheScriptInstanceTemplates_AreSilent(string more)
        {
            var template = ScriptInstance.Replace("{MORE}", more);

            Assert.Null(RunScriptCheck.Warning(CSharp, template));
            Assert.Null(RunScriptCheck.Warning(Unified, "// #! csharp\n" + template));
        }

        // ---- Correct scripts ----

        [Theory]
        // It is called, before or after the definition, plainly or through a name.
        [InlineData("RunScript(x, out a);\nvoid RunScript(object x, out object a) { a = x; }")]
        [InlineData("void RunScript(object x, out object a) { a = x; }\nRunScript(x, out a);")]
        [InlineData("a = RunScript(x);\nobject RunScript(object x) => x;")]
        [InlineData("void RunScript(object x) { Print(x); }\nSystem.Action<object> f = RunScript; f(x);")]
        [InlineData("void Solve() { RunScript(x, out a); }\nvoid RunScript(object x, out object a) { a = x; }\nSolve();")]
        [InlineData("void RunScript(out object a) { a = 1; }\nConsole.WriteLine($\"{RunScript(x)}\");")]
        // Something else runs.
        [InlineData("void RunScript(object x, out object a) { a = x; }\na = 1;")]
        [InlineData("var k = 2;\nvoid RunScript(object x, out object a) { a = k; }")]
        [InlineData("using var s = Open();\nvoid RunScript(out object a) { a = 1; }")]
        [InlineData("using (var s = Open()) { a = 1; }\nvoid RunScript(out object a) { a = 1; }")]
        [InlineData("a = x + 1;")]
        [InlineData("// RunScript is not used here\na = x;")]
        [InlineData("a = \"void RunScript() { }\";")]
        // Not the one shape judged: another definition, an attribute, a tuple, a class of any name.
        [InlineData("void Helper() { }\nvoid RunScript(out object a) { a = 1; }")]
        [InlineData("void RunScript(out object a) { a = 1; }\nvoid RunScript(int x, out object a) { a = x; }")]
        [InlineData("class Foo { void RunScript(out object a) { a = 1; } }")]
        [InlineData("[Obsolete] void RunScript(out object a) { a = 1; }")]
        [InlineData("a = new RunScript() { };")]
        [InlineData("new RunScript() { };")]
        [InlineData("void RunScript(out object a);")]
        [InlineData("void RunScripts(out object a) { a = 1; }")]
        public void Warning_AnyOtherCode_IsSilent(string code)
        {
            Assert.Null(RunScriptCheck.Warning(CSharp, code));
        }

        // ---- Text it cannot be sure of ----

        [Theory]
        [InlineData("#if DEBUG\na = 1;\n#endif\nvoid RunScript(out object a) { a = 1; }")]
        [InlineData("#load \"main.csx\"\nvoid RunScript(out object a) { a = 1; }")]
        [InlineData("void RunScript(out object a) { a = \"\"\"raw\"\"\"; }")]
        [InlineData("void RunScript(out object a) { a = $\"{(x ? \"p\" : \"q\")}\"; }")]
        [InlineData("void RunScript(out object a) { a = $$\"\"\"{{x}}\"\"\"; }")]
        [InlineData("void RunScript(out object @class) { @class = 1; }")]
        [InlineData("void RunScript(out object a) { a = \"open; }\na = 1;")]
        [InlineData("void RunScript(out object a) { a = 'ab'; }")]
        [InlineData("void RunScript(out object a) { a = 1; ")]
        [InlineData("void RunScript(out object a { a = 1; }")]
        [InlineData("void RunScript(out object a) { a = 1; } }")]
        [InlineData("void RunScript(out object a) { a = 1; } /* open")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void Warning_TextItCannotReadForCertain_IsSilent(string code)
        {
            Assert.Null(RunScriptCheck.Warning(CSharp, code));
        }

        [Theory]
        [InlineData("Python3Component", "def RunScript(self, x):\n    return x")]
        [InlineData("Python3Component", "void RunScript(object x) { }")]
        [InlineData("CSharpComponent", "#! python 3\nvoid RunScript(object x) { }")]
        // The older C# component wraps its source in a class of its own.
        [InlineData("Component_CSNET_Script", "void RunScript(object x) { }")]
        [InlineData(null, "void RunScript(object x) { }")]
        public void Warning_AnythingButACSharpComponentHoldingCSharp_IsSilent(string typeName, string code)
        {
            Assert.Null(RunScriptCheck.Warning(typeName, code));
        }
    }
}
