using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// The tool classes need the host, so no test can call them. This reads their source instead, and
/// holds the promise that a boolean argument which cannot be read refuses the call before it runs.
/// </summary>
public class BooleanArgumentGuardTests
{
    // A boolean argument arrives as text, and its description says so to the calling agent.
    private static readonly Regex Declared = new(@"\[Description\(""[^""]*\btrue/false\b[^""]*""\)\]\s*string\s+(\w+)", RegexOptions.Compiled);
    private static readonly Regex Lenient = new(@"\bParseBool\s*\(|\bbool\s*\.\s*(Try)?Parse\s*\(|\bConvert\s*\.\s*ToBoolean\s*\(", RegexOptions.Compiled);

    public static IEnumerable<object[]> DispatchersWithBooleans() =>
        ToolSources().Where(file => Declared.IsMatch(File.ReadAllText(file))).Select(file => new object[] { Path.GetFileName(file) });

    [Fact]
    public void TheToolsWithBooleanArgumentsAreFound()
    {
        Assert.Equal(new[] { "GhDocumentTool.cs", "GhInspectTool.cs", "RhinoRenderTool.cs", "RhinoSceneTool.cs" },
            DispatchersWithBooleans().Select(row => (string)row[0]).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(DispatchersWithBooleans))]
    public void EveryBooleanArgument_IsReadStrictly_AndRefusedBeforeTheActionRuns(string file)
    {
        var source = File.ReadAllText(ToolSources().Single(path => Path.GetFileName(path) == file));
        var refusal = source.IndexOf("return ToolHelpers.ErrorResponse(flags.Error);", StringComparison.Ordinal);
        var dispatch = source.IndexOf("return action.ToLowerInvariant() switch", StringComparison.Ordinal);
        Assert.True(refusal >= 0 && refusal < dispatch, $"{file} runs the action before it refuses an unreadable boolean.");

        foreach (Match argument in Declared.Matches(source))
        {
            var name = argument.Groups[1].Value;
            var read = source.IndexOf($"flags.Read(\"{name}\", {name})", StringComparison.Ordinal);
            Assert.True(read >= 0 && read < refusal, $"{file} does not read '{name}' with BoolArguments before it checks for an error.");
        }
    }

    [Fact]
    public void NoToolReadsABooleanAnyOtherWay()
    {
        Assert.Empty(ToolSources().Where(path => Lenient.IsMatch(File.ReadAllText(path))).Select(Path.GetFileName));
    }

    private static IEnumerable<string> ToolSources() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "Cordyceps", "Tools"), "*.cs", SearchOption.AllDirectories);

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "src", "Cordyceps", "Cordyceps.csproj")))
                return dir.FullName;
        throw new InvalidOperationException($"No src/Cordyceps/Cordyceps.csproj above {AppContext.BaseDirectory}: this test reads the plugin's source.");
    }
}
