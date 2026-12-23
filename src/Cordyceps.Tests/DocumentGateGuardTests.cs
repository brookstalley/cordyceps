using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Holds the document pin's coverage. An action that reaches the canvas or the document server
    /// on its own would ignore the pin, and an agent trusts the pin, so this reads the plugin's
    /// source and fails on any such use that is not listed here with its reason.
    ///
    /// <para>To act on the focused document, use <c>ToolHelpers.TryGetActiveDocument</c> or
    /// <c>_context.TryGetActiveCanvas</c>. Add an entry only for code that acts on no document
    /// for a tool.</para>
    /// </summary>
    public class DocumentGateGuardTests
    {
        // Number of uses per file. A count, so a new use in a listed file fails too.
        private static readonly Dictionary<string, (int Uses, string Why)> Allowed = new()
        {
            ["Core/GrasshopperContext.cs"] = (3, "the gate itself: the focused document, the canvas, and the open documents"),
            ["Core/SolveCoordinator.cs"] = (2, "finds, by id, the document whose solve a call has just waited for"),
            ["Core/SolutionWatcher.cs"] = (4, "watches every open document's solves; changes none"),
            ["CordycepsComponent.cs"] = (1, "the heartbeat caches the focused document's id, name and file for the status block"),
            ["Tools/Unified/GhDocumentTool.cs"] = (1, "revert swaps documents in the server, after the gate gave it the current one"),
        };

        // The member names alone, so a "using static", an alias of Instances, or an expression
        // broken over lines is seen too.
        private static readonly Regex HostAccess = new(@"\b(ActiveCanvas|DocumentServer|DocumentEditor)\b", RegexOptions.Compiled);
        private static readonly Regex Repaint = new(@"\bActiveCanvas\s*\?\s*\.\s*Invalidate\s*\(\s*\)", RegexOptions.Compiled);
        private static readonly Regex PinIgnored = new(@"\bFocusedDocumentIgnoringPin\s*\(", RegexOptions.Compiled);

        [Fact]
        public void OnlyTheGateReachesTheCanvasOrTheDocumentServer()
        {
            var found = Count(HostAccess);

            foreach (var (file, uses) in found)
            {
                Assert.True(Allowed.TryGetValue(file, out var allowed),
                    $"{file} reads the canvas or the document server directly, which ignores the document pin. Use ToolHelpers.TryGetActiveDocument or _context.TryGetActiveCanvas.");
                Assert.True(uses == allowed.Uses,
                    $"{file} has {uses} direct uses of the canvas or the document server; {allowed.Uses} expected ({allowed.Why}).");
            }
            // An entry whose file no longer needs it would let a new use in unseen.
            Assert.Equal(Allowed.Keys.OrderBy(k => k, StringComparer.Ordinal), found.Keys.OrderBy(k => k, StringComparer.Ordinal));
        }

        [Fact]
        public void OnlyRepliesThatReportAcrossDocumentsIgnoreThePin()
        {
            var inTools = Count(PinIgnored).Where(kv => kv.Key.StartsWith("Tools/", StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key, kv => kv.Value);

            Assert.Equal(new Dictionary<string, int> { ["Tools/Unified/GhDocumentTool.cs"] = 1 }, inTools);
        }

        [Theory]
        [InlineData("var c = Instances.ActiveCanvas;", 1)]
        [InlineData("var d = Grasshopper.Instances.ActiveCanvas?.Document;", 1)]
        [InlineData("foreach (var d in Instances.DocumentServer) { }", 1)]
        [InlineData("var d = Instances\n    .ActiveCanvas\n    .Document;", 1)]
        [InlineData("using static Grasshopper.Instances;\nvar d = ActiveCanvas.Document;", 1)]
        [InlineData("var u = \"http://x\"; var d = Instances.ActiveCanvas;", 1)]
        [InlineData("Instances.ActiveCanvas?.Invalidate();", 0)]
        [InlineData("_context.TryGetActiveCanvas(out var canvas, out var error)", 0)]
        [InlineData("// Instances.ActiveCanvas is read here", 0)]
        public void TheScanSeesADirectReadAndNothingElse(string source, int expected)
        {
            Assert.Equal(expected, Uses(source, HostAccess));
        }

        private static Dictionary<string, int> Count(Regex pattern)
        {
            var root = Path.Combine(RepoRoot(), "src", "Cordyceps");
            var result = new Dictionary<string, int>();
            foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (relative.StartsWith("obj/", StringComparison.Ordinal) || relative.StartsWith("bin/", StringComparison.Ordinal))
                    continue;
                var uses = Uses(File.ReadAllText(path), pattern);
                if (uses > 0)
                    result[relative] = uses;
            }
            return result;
        }

        // Repainting the canvas after an edit reaches no document, so it does not count.
        private static int Uses(string source, Regex pattern)
        {
            // Line comments only, and not the "//" of a URL in a string: anything else that names
            // the canvas should fail and be looked at rather than be skipped.
            var code = Regex.Replace(source, @"(?<!:)//.*", "");
            return pattern.Matches(Repaint.Replace(code, "")).Count;
        }

        private static string RepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "src", "Cordyceps", "Cordyceps.csproj")))
                    return dir.FullName;
            throw new InvalidOperationException($"No src/Cordyceps/Cordyceps.csproj above {AppContext.BaseDirectory}: this test reads the plugin's source.");
        }
    }
}
