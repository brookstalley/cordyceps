using System;
using System.Collections.Generic;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

public class MaterialColorTests
{
    private static void NoError(string name, Exception ex) => Assert.Fail($"{name}: {ex.Message}");

    [Fact]
    public void TryApply_StopsAtTheFirstNameAccepted()
    {
        var tried = new List<string>();

        Assert.True(MaterialColor.TryApply(name => { tried.Add(name); return name == "diffuse"; }, NoError));
        Assert.Equal(new[] { "color", "diffuse" }, tried);
    }

    [Fact]
    public void TryApply_IsFalseWhenNoNameIsAccepted()
    {
        var tried = new List<string>();

        Assert.False(MaterialColor.TryApply(name => { tried.Add(name); return false; }, NoError));
        Assert.Equal(MaterialColor.ParameterNames, tried);
    }

    [Fact]
    public void TryApply_ANameThatThrowsIsReportedAndTheNextIsTried()
    {
        var errors = new List<string>();

        Assert.True(MaterialColor.TryApply(
            name => name == "color" ? throw new InvalidOperationException("no such field") : name == "diffuse",
            (name, ex) => errors.Add($"{name}: {ex.Message}")));
        Assert.Equal(new[] { "color: no such field" }, errors);
    }

    [Fact]
    public void TryApply_IsFalseWhenEveryNameThrows()
    {
        var errors = new List<string>();

        Assert.False(MaterialColor.TryApply(
            _ => throw new InvalidOperationException("x"), (name, _) => errors.Add(name)));
        Assert.Equal(MaterialColor.ParameterNames, errors);
    }
}
