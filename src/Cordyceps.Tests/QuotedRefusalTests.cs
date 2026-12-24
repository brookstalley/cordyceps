using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// The common-errors guide is looked up by the words of an <c>error</c>: an agent searches it for the
/// sentence it was given. A row that quotes a refusal in words the code no longer builds is a row no
/// agent finds. Each message here is built by the host-free function that produces it, and the place an
/// agent reads must hold its fixed part (everything but the caller's names, the counts and the ids) on
/// one line, so rewording either side alone fails this test.
/// </summary>
public class QuotedRefusalTests
{
    private const string Guide = "CommonErrorsGuide.md";
    private const string Instructions = "the server instructions";

    /// <summary>
    /// A quoted message: where it is quoted, the message as the code builds it, its fixed parts, and how
    /// the place writes a part (as it is, unless the place sets it off as code).
    /// </summary>
    private sealed record Quote(string Place, string Message, IReadOnlyList<string> Fixed, Func<string, string> Written = null)
    {
        public IEnumerable<string> InPlace => Fixed.Select(Written ?? (part => part));
    }

    private static readonly Dictionary<string, Func<Quote>> Quotes = new()
    {
        ["layer name several layers share"] = () =>
        {
            var match = RhinoNames.Layer("Zqw", new[] { "A::Zqw", "B::Zqw" }, p => p, Leaf);
            return InGuide(match.Error, "A::Zqw", "B::Zqw", "Zqw", "2");
        },
        ["layer paths that differ only by case"] = () =>
        {
            var match = RhinoNames.Layer("Zqw::Sub", new[] { "Zqw::Sub", "zqw::sub" }, p => p, Leaf);
            return InGuide(match.Error, "Zqw::Sub", "zqw::sub", "2");
        },
        ["layer not found"] = () =>
            InGuide(RhinoNames.Layer("Zqw", Array.Empty<string>(), p => p, Leaf).Error, "Zqw"),

        ["material name several materials share"] = () => Shared(kind: "material", existing: false),
        ["environment name several environments share"] = () => Shared(kind: "environment", existing: false),
        ["new material's name several materials share"] = () => Shared(kind: "material", existing: true),
        ["new environment's name several environments share"] = () => Shared(kind: "environment", existing: true),
        ["material not found"] = () => NotFound("material"),
        ["environment not found"] = () => NotFound("environment"),

        ["bake that baked nothing"] = () =>
        {
            var outcome = new BakeOutcome();
            outcome.Record("R", 0, "Number", BakeStep.NotGeometry);
            return InGuide((string)JObject.Parse(outcome.Reply(null))["error"], "1");
        },
        ["bake that baked some"] = () =>
        {
            var outcome = new BakeOutcome();
            outcome.Record("P", 0, "Point", BakeStep.Baked, Guid.NewGuid().ToString());
            outcome.Record("R", 0, "Number", BakeStep.NotGeometry);
            // The guide quotes the note's opening and leaves the rest to "…".
            return InGuide(UpTo(outcome.Note, "were not baked"), "1", "2");
        },

        ["loop refusal's offer of allowLoop"] = () =>
            new Quote(Guide, AllowLoopSentence(), new[] { AllowLoopSentence() }),
        ["loop refusal's offer of allowLoop, in the server instructions"] = () =>
            new Quote(Instructions, AllowLoopSentence(), new[] { Regex.Match(AllowLoopSentence(), @"allowLoop=\w+").Value }),
        ["loop partly wired by the same call"] = () =>
            InGuide(UpTo(WireRefusal.ClosesLoop(new[] { "Qa", "Qb" }, usesAcceptedWires: true), "this call)"), "Qa", "Qb"),
        ["wire that feeds an object its own output"] = () =>
            InGuide(UpTo(WireRefusal.ClosesLoop(new[] { "Qa" }, usesAcceptedWires: false), "its own output"), "Qa"),
        ["wire from a parameter to itself"] = () =>
            new Quote(Guide, WireRefusal.ParameterIsNotItsOwnSource, new[] { WireRefusal.ParameterIsNotItsOwnSource }),

        ["render value out of range"] = () =>
        {
            // The guide quotes this one whole, value and all.
            SunSettings.TryParse(null, 400, Unset, Unset, Unset, Unset, null, out _, out var error);
            return new Quote(Guide, error, new[] { error });
        },
        ["sunAltitude's range"] = () => Range("sunAltitude", Sun(altitude: 100)),
        ["latitude's range"] = () => Range("latitude", Sun(latitude: 95)),
        ["longitude's range"] = () => Range("longitude", Sun(longitude: 200)),
        ["intensity's range"] = () => Range("intensity", Sun(intensity: -1)),
        ["shadowIntensity's range"] = () =>
        {
            SkylightSettings.TryParse(null, -1, null, out _, out var error);
            return Range("shadowIntensity", error);
        },
        ["groundAltitude's range"] = () =>
        {
            GroundSettings.TryParse(null, double.PositiveInfinity, null, null, null, out _, out var error);
            return Range("groundAltitude", error);
        },

        ["layer path with an empty segment"] = () =>
        {
            LayerTarget.TryResolve(new Layers(), "New::", true, out _, out _, out var error);
            return InGuide(error, "New::");
        },
        ["layer path with a name the host refuses"] = () =>
        {
            LayerTarget.TryResolve(new Layers(), "Top::[bad", true, out _, out _, out var error);
            return InGuide(error, "Top::[bad", "[bad");
        },
        ["layer the host refuses to create"] = () =>
        {
            LayerTarget.TryResolve(new Layers { RefusesAdd = true }, "Top", true, out _, out _, out var error);
            return InGuide(error, "Top");
        },
    };

    public static IEnumerable<object[]> Names() => Quotes.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(Names))]
    public void TheQuotedMessage_IsOnOneLineOfThePlaceAgentsReadIt(string name)
    {
        var quote = Quotes[name]();
        Assert.False(string.IsNullOrEmpty(quote.Message), $"{name}: the code built no message.");
        Assert.NotEmpty(quote.Fixed);
        foreach (var part in quote.Fixed)
            Assert.True(quote.Message.Contains(part, StringComparison.Ordinal),
                $"{name}: \"{part}\" is not part of the message the code builds, \"{quote.Message}\".");

        var lines = Lines(quote.Place);
        Assert.True(lines.Any(line => quote.InPlace.All(part => line.Contains(part, StringComparison.Ordinal))),
            $"{name}: no line of {quote.Place} holds every fixed part of \"{quote.Message}\": "
            + string.Join(" | ", quote.InPlace.Select(p => $"\"{p}\"")));
    }

    [Fact]
    public void EverySkipReason_IsInTheBakeRow()
    {
        // Enumerated, so a new reason fails here until the guide names it.
        var row = Lines(Guide).Single(l => l.Contains("Nothing was baked: none of the", StringComparison.Ordinal));
        foreach (var step in Enum.GetValues<BakeStep>().Where(s => s != BakeStep.Baked))
        {
            var reason = BakeOutcome.Reason(step);
            Assert.True(row.Contains(reason, StringComparison.Ordinal),
                $"The bake row of {Guide} does not name the skip reason \"{reason}\" ({step}).");
        }
    }

    // ---- building the quotes ----

    private const double Unset = double.NaN;

    private static string Leaf(string path) => path.Split("::").Last();

    private sealed record Content(Guid Id, string Name);

    private static Quote Shared(string kind, bool existing)
    {
        var items = new[] { new Content(Guid.NewGuid(), "Zqw"), new Content(Guid.NewGuid(), "zqw") };
        var match = existing
            ? RhinoNames.ExistingContent(kind, "Zqw", items, i => i.Id, i => i.Name)
            : RhinoNames.Content(kind, "Zqw", items, i => i.Id, i => i.Name);
        return InGuide(match.Error, items[0].Id.ToString(), items[1].Id.ToString(), "Zqw", "zqw", "2");
    }

    private static Quote NotFound(string kind) =>
        InGuide(RhinoNames.Content(kind, "Zqw", Array.Empty<Content>(), i => i.Id, i => i.Name).Error, "Zqw");

    /// <summary>The sentence of a loop refusal that names the argument which makes the wire anyway.</summary>
    private static string AllowLoopSentence()
    {
        var refusal = WireRefusal.ClosesLoop(new[] { "Qa", "Qb" }, usesAcceptedWires: false, offerAllowLoop: true);
        return refusal.Split(". ").Single(s => s.Contains("allowLoop", StringComparison.Ordinal));
    }

    private static string Sun(double altitude = Unset, double intensity = Unset, double latitude = Unset, double longitude = Unset)
    {
        SunSettings.TryParse(null, Unset, altitude, intensity, latitude, longitude, null, out _, out var error);
        return error;
    }

    /// <summary>
    /// The guide lists each argument's range beside its name rather than quoting each refusal, so what is
    /// held is the argument and what the refusal says it must be.
    /// </summary>
    private static Quote Range(string argument, string error)
    {
        var must = Regex.Match(error ?? "", $@"Invalid {argument}: .*? \(must be (?<range>[^)]+)\)");
        Assert.True(must.Success, $"\"{error}\" does not say what {argument} must be.");
        var range = must.Groups["range"].Value;
        return new Quote(Guide, error, new[] { argument, range }, part => part == argument ? $"`{part}`" : part);
    }

    /// <summary>The message cut after <paramref name="end"/>, for a row that quotes only its start.</summary>
    private static string UpTo(string message, string end)
    {
        var at = message?.IndexOf(end, StringComparison.Ordinal) ?? -1;
        Assert.True(at >= 0, $"\"{message}\" no longer contains \"{end}\".");
        return message.Substring(0, at + end.Length);
    }

    /// <summary>
    /// A message quoted in the guide, its fixed parts being what is left between the
    /// <paramref name="variables"/> (the caller's names, counts and ids), trimmed of quotes and
    /// punctuation, which the guide writes as its own placeholders.
    /// </summary>
    private static Quote InGuide(string message, params string[] variables)
    {
        Assert.False(string.IsNullOrEmpty(message), "the code built no message");
        var pattern = string.Join("|", variables.OrderByDescending(v => v.Length).Select(Regex.Escape));
        var parts = Regex.Split(message, pattern)
            .Select(p => p.Trim(' ', '\'', '.', ',', ':', '(', ')'))
            .Where(p => p.Any(char.IsLetter))
            .ToList();
        return new Quote(Guide, message, parts);
    }

    /// <summary>A layer table that has no layers, refuses names starting with a bracket, and can refuse to create any.</summary>
    private sealed class Layers : ILayerTable<string>
    {
        public bool RefusesAdd { get; init; }

        public string Find(string name, out string ambiguity)
        {
            ambiguity = null;
            return null;
        }

        public string FindChild(string parent, string name) => null;

        public bool IsValidName(string name) => !name.StartsWith("[", StringComparison.Ordinal);

        public string Add(string parent, string name) => RefusesAdd ? null : (parent == null ? name : parent + "::" + name);

        public void Remove(string layer) { }
    }

    // ---- the places ----

    private static string Plugin => Path.Combine(ToolSource.RepoRoot(), "src", "Cordyceps");

    private static string[] Lines(string place)
    {
        if (place == Guide)
            return File.ReadAllLines(Path.Combine(Plugin, "Knowledge", Guide));

        // The server instructions are one verbatim string in McpServer.cs; only its lines count.
        var source = File.ReadAllText(Path.Combine(Plugin, "McpServer.cs"));
        var method = source.IndexOf("private string GetServerInstructions()", StringComparison.Ordinal);
        Assert.True(method >= 0, "McpServer.cs has no GetServerInstructions().");
        var start = source.IndexOf("@\"", method, StringComparison.Ordinal);
        var end = source.IndexOf("\";", start, StringComparison.Ordinal);
        return source.Substring(start, end - start).Split('\n');
    }
}
