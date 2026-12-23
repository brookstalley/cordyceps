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
/// A boolean argument is one the code reads as a boolean, so the arguments are found by the calls
/// that read them, and any way of reading one other than the two strict calls fails.
/// </summary>
public class BooleanArgumentGuardTests
{
    /// <summary>An optional argument: <c>reader.Read("name", name)</c> on a <c>BoolArguments</c>.</summary>
    private static readonly Regex Collected = new(@"\b(?<reader>\w+)\.Read\(""(?<name>\w+)"",\s*(?<argument>\w+)\)", RegexOptions.Compiled);

    /// <summary>A required argument: <c>TryParseBool(name, …)</c>.</summary>
    private static readonly Regex Parsed = new(@"\bTryParseBool\(\s*(?<argument>\w+)\s*,", RegexOptions.Compiled);
    private static readonly Regex ParsedOrRefused = new(
        @"!ParseHelpers\.TryParseBool\(\s*(?<argument>\w+)\s*,[^\n]*\)\)\s*return ResponseHelpers\.ErrorResponse\(BoolArguments\.Unreadable\(""\k<argument>"", \k<argument>\)\);",
        RegexOptions.Compiled);

    private static readonly Regex OtherReads = new(
        @"\bParseBool\s*\(|\b(bool|Boolean)\s*\.\s*(Try)?Parse\b|\bToBoolean\s*\(|(==|!=|\bis|\bcase|\bEquals\s*\()\s*""(true|false|yes|no|1|0)""|""(true|false|yes|no)""\s*(==|!=|\.\s*Equals)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // What an argument's description says of it is what the calling agent goes by.
    private static readonly Regex DescribedAsBoolean = new(@"\[Description\(""[^""]*\btrue/false\b[^""]*""\)\]\s*string\s+(\w+)", RegexOptions.Compiled);

    [Fact]
    public void EveryOptionalBooleanArgument_IsRefusedBeforeTheActionRuns()
    {
        var files = new List<string>();
        foreach (var (file, source) in ToolSources())
        {
            var reads = Collected.Matches(source);
            if (reads.Count == 0) continue;
            files.Add(file);

            var dispatch = source.IndexOf("return action.ToLowerInvariant() switch", StringComparison.Ordinal);
            foreach (Match read in reads)
            {
                var (reader, name) = (read.Groups["reader"].Value, read.Groups["name"].Value);
                Assert.True(name == read.Groups["argument"].Value, $"{file} reports '{read.Groups["argument"].Value}' as '{name}'.");
                var refusal = source.IndexOf($"return ResponseHelpers.ErrorResponse({reader}.Error);", read.Index, StringComparison.Ordinal);
                Assert.True(refusal >= 0 && refusal < dispatch, $"{file} runs the action before it refuses an unreadable '{name}'.");
            }
        }
        Assert.Equal(new[] { "GhDocumentTool.cs", "GhInspectTool.cs", "RhinoRenderTool.cs", "RhinoSceneTool.cs" }, files);
    }

    [Fact]
    public void EveryRequiredBooleanArgument_IsRefusedWhereItIsRead()
    {
        var found = 0;
        foreach (var (file, source) in ToolSources())
        {
            var reads = Parsed.Matches(source).Select(m => m.Groups["argument"].Value).ToList();
            Assert.True(reads.SequenceEqual(ParsedOrRefused.Matches(source).Select(m => m.Groups["argument"].Value)),
                $"{file} reads one of these without refusing it when it is unreadable: {string.Join(", ", reads)}.");
            found += reads.Count;
        }
        Assert.True(found > 0, "No required boolean argument was found: the pattern no longer matches the code.");
    }

    [Fact]
    public void NoToolReadsABooleanAnyOtherWay()
    {
        Assert.Empty(ToolSources().SelectMany(t => OtherReads.Matches(t.Source).Select(m => $"{t.File}: {m.Value}")));
    }

    [Fact]
    public void AnArgumentDescribedAsBoolean_IsReadAsOne_AndAnOptionalOneIsDescribedSo()
    {
        foreach (var (file, source) in ToolSources())
        {
            var described = DescribedAsBoolean.Matches(source).Select(m => m.Groups[1].Value).OrderBy(n => n, StringComparer.Ordinal);
            var optional = Collected.Matches(source).Select(m => m.Groups["name"].Value)
                .Except(Parsed.Matches(source).Select(m => m.Groups["argument"].Value)).OrderBy(n => n, StringComparer.Ordinal);
            Assert.Equal(optional, described);
        }
    }

    [Theory]
    [InlineData("bool on = ToolHelpers.ParseBool(x, true);")]
    [InlineData("bool.TryParse(x, out var on)")]
    [InlineData("var on = Convert.ToBoolean(x);")]
    [InlineData("var on = x == \"true\";")]
    [InlineData("var on = string.Equals(x, \"a\") || x.Equals(\"Yes\");")]
    [InlineData("var on = x is \"1\";")]
    public void TheScanSeesABooleanReadAnotherWay(string source)
    {
        Assert.Matches(OtherReads, source);
    }

    private static List<(string File, string Source)> ToolSources() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "Cordyceps", "Tools"), "*.cs", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => (Path.GetFileName(path), Regex.Replace(File.ReadAllText(path), @"(?<!:)//.*", "")))
            .ToList();

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "src", "Cordyceps", "Cordyceps.csproj")))
                return dir.FullName;
        throw new InvalidOperationException($"No src/Cordyceps/Cordyceps.csproj above {AppContext.BaseDirectory}: this test reads the plugin's source.");
    }
}
