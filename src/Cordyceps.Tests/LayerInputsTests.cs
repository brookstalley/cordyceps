using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>What <c>layer_set</c> and the layer find-or-create refuse, and that they refuse before changing anything.</summary>
public class LayerInputsTests
{
    // ---- layer_set values ----

    [Fact]
    public void LayerSettings_ParsesWhatIsGiven_AndLeavesTheRestNull()
    {
        Assert.True(LayerSettings.TryParse("#FF0000", "False", null, out var settings, out var error));
        Assert.Null(error);
        Assert.Equal(255, settings.Color.Value.R);
        Assert.False(settings.Visible);
        Assert.Null(settings.Locked);

        Assert.True(LayerSettings.TryParse("", null, "true", out settings, out _));
        Assert.Null(settings.Color);
        Assert.Null(settings.Visible);
        Assert.True(settings.Locked);

        Assert.True(LayerSettings.TryParse(null, "no", "1", out settings, out _));
        Assert.False(settings.Visible);
        Assert.True(settings.Locked);
    }

    [Theory]
    [InlineData("nope", "true", "true", "Invalid color: nope")]
    [InlineData("#FF0000", "nope", "true", "Invalid 'visible' value: 'nope'. Use true/false, 1/0, or yes/no.")]
    [InlineData("#FF0000", "true", "2", "Invalid 'locked' value: '2'. Use true/false, 1/0, or yes/no.")]
    [InlineData("#FF0000", "nope", "2", "Invalid 'visible' value: 'nope'. Invalid 'locked' value: '2'. Use true/false, 1/0, or yes/no.")]
    public void LayerSettings_OneBadValue_RefusesThemAll(string color, string visible, string locked, string expected)
    {
        Assert.False(LayerSettings.TryParse(color, visible, locked, out var settings, out var error));
        Assert.Null(settings);
        Assert.Equal(expected, error);
    }

    // ---- find or create ----

    private sealed class Node
    {
        public Node(Node parent, string name) { Parent = parent; Name = name; }
        public Node Parent { get; }
        public string Name { get; }
        public string Path => Parent == null ? Name : Parent.Path + "::" + Name;
    }

    private sealed class Table : ILayerTable<Node>
    {
        private readonly List<Node> _nodes = new();
        public List<string> Changes { get; } = new();
        public string Refuses { get; set; }

        public Table(params string[] paths)
        {
            foreach (var path in paths)
            {
                Node parent = null;
                foreach (var segment in path.Split("::"))
                    parent = FindChild(parent, segment) ?? Put(parent, segment);
            }
        }

        public string[] Paths => _nodes.Select(n => n.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();

        public Node Find(string name, out string ambiguity)
        {
            ambiguity = null;
            var byPath = _nodes.FirstOrDefault(n => n.Path == name);
            if (byPath != null) return byPath;
            var byName = _nodes.Where(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byName.Count > 1) ambiguity = "ambiguous: " + string.Join(", ", byName.Select(n => n.Path));
            return byName.Count == 1 ? byName[0] : null;
        }

        public Node FindChild(Node parent, string name) =>
            _nodes.FirstOrDefault(n => n.Parent == parent && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));

        public bool IsValidName(string name) => !name.StartsWith("(");

        public Node Add(Node parent, string name)
        {
            if (name == Refuses) return null;
            Changes.Add("add " + name);
            return Put(parent, name);
        }

        public void Remove(Node layer)
        {
            Changes.Add("remove " + layer.Name);
            _nodes.Remove(layer);
        }

        private Node Put(Node parent, string name)
        {
            var node = new Node(parent, name);
            _nodes.Add(node);
            return node;
        }
    }

    [Theory]
    [InlineData("New::")]
    [InlineData("::New")]
    [InlineData("New::::Sub")]
    [InlineData("New:: ::Sub")]
    public void Resolve_AnEmptySegmentAnywhere_CreatesNothing(string path)
    {
        var table = new Table();

        Assert.False(LayerTarget.TryResolve(table, path, createIfMissing: true, out var layer, out _, out var error));

        Assert.Null(layer);
        Assert.Equal($"Invalid layer path '{path}': empty segment", error);
        Assert.Empty(table.Changes);
    }

    [Fact]
    public void Resolve_CreatesOnlyTheMissingSegments()
    {
        var table = new Table("a");

        Assert.True(LayerTarget.TryResolve(table, "A::B::C", createIfMissing: true, out var layer, out _, out _));

        Assert.Equal("a::B::C", layer.Path);
        Assert.Equal(new[] { "add B", "add C" }, table.Changes);
    }

    [Fact]
    public void Resolve_AnExistingLayer_ChangesNothing()
    {
        var table = new Table("A::B");

        Assert.True(LayerTarget.TryResolve(table, "b", createIfMissing: true, out var layer, out _, out _));

        Assert.Equal("A::B", layer.Path);
        Assert.Empty(table.Changes);
    }

    [Fact]
    public void Resolve_AnAmbiguousName_IsRefusedAndCreatesNothing()
    {
        var table = new Table("A::X", "B::X");

        Assert.False(LayerTarget.TryResolve(table, "X", createIfMissing: true, out var layer, out _, out var error));

        Assert.Null(layer);
        Assert.Equal("ambiguous: A::X, B::X", error);
        Assert.Empty(table.Changes);
    }

    [Fact]
    public void Resolve_NothingToPutOnIt_CreatesNothing()
    {
        var table = new Table("A");

        Assert.True(LayerTarget.TryResolve(table, "A::B", createIfMissing: false, out var layer, out _, out var error));
        Assert.Null(layer);
        Assert.Null(error);
        Assert.Empty(table.Changes);

        Assert.True(LayerTarget.TryResolve(table, "A", createIfMissing: false, out layer, out _, out _));
        Assert.Equal("A", layer.Path);
    }

    [Fact]
    public void Resolve_NothingToPutOnIt_StillRefusesABadPath()
    {
        Assert.False(LayerTarget.TryResolve(new Table(), "New::", createIfMissing: false, out _, out _, out var error));
        Assert.Equal("Invalid layer path 'New::': empty segment", error);
    }

    [Fact]
    public void Resolve_ASegmentTheHostRefuses_RemovesWhatThisCallCreated()
    {
        var table = new Table("A") { Refuses = "D" };

        Assert.False(LayerTarget.TryResolve(table, "A::B::C::D", createIfMissing: true, out var layer, out _, out var error));

        Assert.Null(layer);
        Assert.Equal("Failed to create layer 'A::B::C::D'", error);
        Assert.Equal(new[] { "add B", "add C", "remove C", "remove B" }, table.Changes);
        Assert.Equal(new[] { "A" }, table.Paths);
    }

    [Fact]
    public void Resolve_AnInvalidNameLaterInThePath_CreatesNothing()
    {
        var table = new Table();

        Assert.False(LayerTarget.TryResolve(table, "New::(bad", createIfMissing: true, out var layer, out var created, out var error));

        Assert.Null(layer);
        Assert.Empty(created);
        Assert.Equal("Invalid layer path 'New::(bad': '(bad' is not a valid layer name", error);
        Assert.Empty(table.Changes);
    }

    [Fact]
    public void Resolve_AnExistingLayerWithANameRhinoWouldRefuse_IsStillUsed()
    {
        var table = new Table("(old");

        Assert.True(LayerTarget.TryResolve(table, "(old::New", createIfMissing: true, out var layer, out _, out _));

        Assert.Equal("(old::New", layer.Path);
        Assert.Equal(new[] { "add New" }, table.Changes);
    }

    [Fact]
    public void Discard_RemovesOnlyWhatTheCallCreated_InnermostFirst()
    {
        var table = new Table("A");
        Assert.True(LayerTarget.TryResolve(table, "A::B::C", createIfMissing: true, out _, out var created, out _));

        LayerTarget.Discard(table, created);

        Assert.Equal(new[] { "add B", "add C", "remove C", "remove B" }, table.Changes);
        Assert.Equal(new[] { "A" }, table.Paths);
    }

    [Fact]
    public void Discard_AfterFindingAnExistingLayer_RemovesNothing()
    {
        var table = new Table("A");
        Assert.True(LayerTarget.TryResolve(table, "A", createIfMissing: true, out _, out var created, out _));

        LayerTarget.Discard(table, created);

        Assert.Empty(table.Changes);
    }
}
