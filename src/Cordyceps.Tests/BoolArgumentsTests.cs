using System;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// The boolean arguments of a tool call: what counts as given, what is accepted, and that text which
/// cannot be read is an error naming the argument, never a default. The spellings themselves are
/// covered by the TryParseBool cases in ParseHelpersTests, which run the same parse.
/// </summary>
public class BoolArgumentsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AnArgumentThatIsNotGiven_IsNull_AndNoError(string text)
    {
        var flags = new BoolArguments();
        Assert.Null(flags.Read("replace", text));
        Assert.Null(flags.Error);
    }

    [Theory]
    [InlineData("yes", true)]
    [InlineData(" No ", false)]
    [InlineData("1", true)]
    [InlineData("False", false)]
    public void AReadableArgument_GivesItsValue_AndNoError(string text, bool expected)
    {
        var flags = new BoolArguments();
        Assert.Equal(expected, flags.Read("deleteObjects", text));
        Assert.Null(flags.Error);
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("   ")]
    [InlineData("on")]
    [InlineData("2")]
    [InlineData("null")]
    public void AnUnreadableArgument_IsNull_AndAnErrorNamingItAndTheSpellings(string text)
    {
        var flags = new BoolArguments();
        Assert.Null(flags.Read("deleteObjects", text));
        Assert.Equal($"Invalid 'deleteObjects' value: '{text}'. Use true/false, 1/0, or yes/no.", flags.Error);
    }

    [Fact]
    public void EveryUnreadableArgument_IsNamedInOneError_AndAReadableOneAfterItDoesNotClearIt()
    {
        var flags = new BoolArguments();
        flags.Read("selected", "maybe");
        flags.Read("add", "true");
        flags.Read("all", "2");
        flags.Read("replace", null);
        Assert.Equal(
            "Invalid 'selected' value: 'maybe'. Invalid 'all' value: '2'. Use true/false, 1/0, or yes/no.",
            flags.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AnArgumentNeedsAName(string name)
    {
        Assert.Throws<ArgumentException>(() => new BoolArguments().Read(name, "true"));
    }
}
