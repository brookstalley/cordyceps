using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// A Rhino layer, material or environment name resolves to exactly one thing, case ignored, or the
/// call is refused with every thing it fits (data-model.md § Direction).
/// </summary>
public class RhinoNamesTests
{
    private sealed class L
    {
        public L(string fullPath)
        {
            FullPath = fullPath;
            Name = fullPath.Split(new[] { "::" }, StringSplitOptions.None).Last();
        }
        public string FullPath { get; }
        public string Name { get; }
    }

    private sealed class M
    {
        public M(string name, Guid? id = null)
        {
            Name = name;
            Id = id ?? Guid.NewGuid();
        }
        public string Name { get; }
        public Guid Id { get; }
    }

    private static RhinoNameMatch<L> Layer(string wanted, params string[] paths) =>
        RhinoNames.Layer(wanted, paths.Select(p => new L(p)).ToList(), l => l.FullPath, l => l.Name);

    private static RhinoNameMatch<M> Material(string wanted, IEnumerable<M> items) =>
        RhinoNames.Content("material", wanted, items, m => m.Id, m => m.Name);

    // ---- layers ----

    [Fact]
    public void Layer_OneLeafMatch_IsThatLayer_CaseIgnored()
    {
        var found = Layer("WALLS", "Default", "Building::Walls", "Building::Roof");
        Assert.True(found.Found);
        Assert.Equal("Building::Walls", found.Match.FullPath);
        Assert.Null(found.Error);
        Assert.False(found.Ambiguous);
    }

    [Fact]
    public void Layer_FullPath_IsThatLayer_CaseIgnored()
    {
        var found = Layer("building::walls", "Building::Walls", "Site::Walls");
        Assert.True(found.Found);
        Assert.Equal("Building::Walls", found.Match.FullPath);
    }

    [Fact]
    public void Layer_None_IsRefused_NotAmbiguous()
    {
        var found = Layer("Glass", "Default", "Building::Walls");
        Assert.False(found.Found);
        Assert.False(found.Ambiguous);
        Assert.Empty(found.Candidates);
        Assert.Equal("Layer 'Glass' not found", found.Error);
    }

    [Fact]
    public void Layer_SameLeafUnderTwoParents_IsRefusedWithBothFullPaths()
    {
        var found = Layer("Walls", "Building::Walls", "Site::Walls", "Default");
        Assert.False(found.Found);
        Assert.True(found.Ambiguous);
        Assert.Equal(new[] { "Building::Walls", "Site::Walls" }, found.Candidates.Select(c => c.FullPath));
        Assert.Contains("'Building::Walls'", found.Error);
        Assert.Contains("'Site::Walls'", found.Error);
        Assert.Contains("Use a full path", found.Error);
    }

    [Fact]
    public void Layer_TwoThatDifferOnlyByCase_IsRefused_NotResolvedToTheExactCase()
    {
        // Case is ignored for a layer name, so "Glass" fits both; neither is preferred.
        var found = Layer("Glass", "A::glass", "B::Glass");
        Assert.False(found.Found);
        Assert.True(found.Ambiguous);
        Assert.Equal(2, found.Candidates.Count);
    }

    [Fact]
    public void Layer_FullPathsThatDifferOnlyByCase_AreRefused()
    {
        var found = Layer("a::b", "A::b", "a::B");
        Assert.False(found.Found);
        Assert.True(found.Ambiguous);
        Assert.Contains("differ only by case", found.Error);
    }

    [Fact]
    public void Layer_FullPath_BeatsALeafOfTheSameName()
    {
        // A top-level 'Walls' is named exactly by its full path, though a nested layer has the leaf.
        var found = Layer("Walls", "Building::Walls", "Walls");
        Assert.True(found.Found);
        Assert.Equal("Walls", found.Match.FullPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Layer_NoName_IsRefused(string wanted)
    {
        var found = Layer(wanted, "Default");
        Assert.False(found.Found);
        Assert.False(found.Ambiguous);
        Assert.Equal("A layer name is required", found.Error);
    }

    [Fact]
    public void Single_IsTheOnlyFit_ElseNull()
    {
        var layers = new[] { new L("A"), new L("B"), new L("b") };
        Assert.Equal("A", RhinoNames.Single("a", layers, l => l.Name).FullPath);
        Assert.Null(RhinoNames.Single("B", layers, l => l.Name));
        Assert.Null(RhinoNames.Single("C", layers, l => l.Name));
        Assert.Null(RhinoNames.Single("", layers, l => l.Name));
    }

    // ---- materials and environments ----

    [Fact]
    public void Content_OneNameMatch_IsThatOne_CaseIgnored()
    {
        var red = new M("Red Metal");
        var found = Material("red metal", new[] { new M("Glass"), red });
        Assert.Same(red, found.Match);
    }

    [Fact]
    public void Content_None_IsRefused()
    {
        var found = Material("Gold", new[] { new M("Glass") });
        Assert.False(found.Found);
        Assert.False(found.Ambiguous);
        Assert.Equal("Material 'Gold' not found", found.Error);
    }

    [Fact]
    public void Content_TwoThatShareAName_AreRefusedWithBothIds()
    {
        var a = new M("Glass");
        var b = new M("Glass");
        var found = Material("Glass", new[] { a, new M("Steel"), b });
        Assert.False(found.Found);
        Assert.True(found.Ambiguous);
        Assert.Equal(new[] { a, b }, found.Candidates);
        Assert.Contains(a.Id.ToString(), found.Error);
        Assert.Contains(b.Id.ToString(), found.Error);
        Assert.Contains("Pass the id", found.Error);
    }

    [Fact]
    public void Content_TwoThatDifferOnlyByCase_AreRefused()
    {
        var found = Material("GLASS", new[] { new M("Glass"), new M("glass") });
        Assert.True(found.Ambiguous);
        Assert.Equal(2, found.Candidates.Count);
    }

    [Fact]
    public void Content_AnId_PicksOneOfTwoThatShareAName()
    {
        var a = new M("Glass");
        var b = new M("Glass");
        var found = Material(b.Id.ToString(), new[] { a, b });
        Assert.Same(b, found.Match);
    }

    [Fact]
    public void Content_ANumber_IsAName_NeverAnIndex()
    {
        var items = new[] { new M("Glass"), new M("Steel"), new M("Wood"), new M("Brick") };
        var found = Material("3", items);
        Assert.False(found.Found);
        Assert.Equal("Material '3' not found", found.Error);

        var three = new M("3");
        Assert.Same(three, Material("3", items.Append(three)).Match);
    }

    [Fact]
    public void Content_AnUnknownId_IsNotFound()
    {
        var found = Material(Guid.NewGuid().ToString(), new[] { new M("Glass") });
        Assert.False(found.Found);
        Assert.False(found.Ambiguous);
    }

    [Fact]
    public void Content_NamesItsKind()
    {
        var found = RhinoNames.Content("environment", "Sky", new[] { new M("Sky"), new M("sky") }, m => m.Id, m => m.Name);
        Assert.StartsWith("Environment name 'Sky' is ambiguous: 2 environments have it", found.Error);
    }

    [Fact]
    public void ExistingContent_TakesNoId_AndRefusesASharedName()
    {
        var a = new M("Glass");
        Assert.Null(RhinoNames.ExistingContent("material", a.Id.ToString(), new[] { a }, m => m.Id, m => m.Name).Match);
        Assert.Same(a, RhinoNames.ExistingContent("material", "glass", new[] { a }, m => m.Id, m => m.Name).Match);

        var shared = RhinoNames.ExistingContent("material", "Glass", new[] { a, new M("GLASS") }, m => m.Id, m => m.Name);
        Assert.True(shared.Ambiguous);
        Assert.Contains("Choose a name no other material has", shared.Error);
    }
}
