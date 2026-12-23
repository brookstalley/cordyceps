using System;
using System.Drawing;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// The replies of the layer actions, written out whole: agents read the field names and the error
/// sentences, so a change to any of these strings is a change of contract.
/// </summary>
public class LayerRepliesTests
{
    private static readonly Guid A = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid B = new("22222222-2222-2222-2222-222222222222");

    private const string RefusedB = "\"22222222-2222-2222-2222-222222222222: Rhino refused the change\"";

    private static BulkOutcome Objects(BulkAction action, params (Guid Id, BulkStep Step)[] steps)
    {
        var outcome = new BulkOutcome(action);
        outcome.Apply(steps.Select(s => s.Id), id => steps.First(s => s.Id == id).Step);
        return outcome;
    }

    // ---- layer_delete ----

    [Fact]
    public void Deleted_EveryObjectMoved_Succeeds()
    {
        Assert.Equal(
            "{\"success\":true,\"layerDeleted\":true,\"layerName\":\"L\",\"objectsDeleted\":0,\"objectsMoved\":2,"
                + "\"movedToLayer\":\"P::Q\",\"failed\":null,\"error\":null}",
            LayerReplies.Deleted("L", null, Objects(BulkAction.LayerObjectsMove, (A, BulkStep.Done), (B, BulkStep.Done)), true, "P::Q"));
    }

    [Fact]
    public void Deleted_AnEmptyLayer_NamesNoDestination()
    {
        Assert.Equal(
            "{\"success\":true,\"layerDeleted\":true,\"layerName\":\"L\",\"objectsDeleted\":0,\"objectsMoved\":0,"
                + "\"movedToLayer\":null,\"failed\":null,\"error\":null}",
            LayerReplies.Deleted("L", null, Objects(BulkAction.LayerObjectsMove), true, "P::Q"));
    }

    [Fact]
    public void Deleted_ARefusedObjectKeepsTheLayer_IsListedAndExplained()
    {
        Assert.Equal(
            "{\"success\":false,\"layerDeleted\":false,\"layerName\":\"L\",\"objectsDeleted\":1,\"objectsMoved\":0,"
                + "\"movedToLayer\":null,\"failed\":[" + RefusedB + "],\"error\":\"Failed to delete layer 'L': it still contains objects. "
                + "1 of 2 objects on it were not deleted: Rhino refused, as it does for objects that are locked, hidden, or on a locked or hidden layer\"}",
            LayerReplies.Deleted("L", "Failed to delete layer 'L': it still contains objects.",
                Objects(BulkAction.LayerObjectsDelete, (A, BulkStep.Done), (B, BulkStep.Refused)), false, null));
    }

    [Fact]
    public void Deleted_TheLayerWentButAnObjectWasNotMoved_IsAFailure()
    {
        Assert.Equal(
            "{\"success\":false,\"layerDeleted\":true,\"layerName\":\"L\",\"objectsDeleted\":0,\"objectsMoved\":1,"
                + "\"movedToLayer\":\"Q\",\"failed\":[" + RefusedB + "],\"error\":\"Layer 'L' was deleted, but "
                + "1 of 2 objects on it were not moved: Rhino refused the change\"}",
            LayerReplies.Deleted("L", null, Objects(BulkAction.LayerObjectsMove, (A, BulkStep.Done), (B, BulkStep.Refused)), true, "Q"));
    }

    [Fact]
    public void Deleted_TheLayerIsKeptForAnotherReason_SaysOnlyThat()
    {
        var reply = JObject.Parse(LayerReplies.Deleted("L", "Failed to delete layer 'L': it is still the current layer.",
            Objects(BulkAction.LayerObjectsDelete, (A, BulkStep.Done)), false, null));
        Assert.False((bool)reply["success"]);
        Assert.Equal("Failed to delete layer 'L': it is still the current layer.", (string)reply["error"]);
        Assert.Equal(JTokenType.Null, reply["failed"].Type);
    }

    [Fact]
    public void Deleted_ListsAtMostFiftyRefusals_AndCountsThemAll()
    {
        var ids = Enumerable.Range(0, BulkOutcome.MaxListedSkips + 1).Select(_ => Guid.NewGuid()).ToList();
        var objects = new BulkOutcome(BulkAction.LayerObjectsMove);
        objects.Apply(ids, _ => BulkStep.Refused);

        var reply = JObject.Parse(LayerReplies.Deleted("L", "Failed.", objects, true, "Q"));

        Assert.Equal(50, reply["failed"].Count());
        Assert.Equal(
            "Failed. 51 of 51 objects on it were not moved: Rhino refused the change (the first 50 are listed in failed)",
            (string)reply["error"]);
        Assert.Equal(JTokenType.Null, reply["movedToLayer"].Type);
    }

    // ---- layer_set ----

    private static LayerSettings Settings(string color, string visible, string locked)
    {
        Assert.True(LayerSettings.TryParse(color, visible, locked, out var settings, out var error), error);
        return settings;
    }

    private static LayerState Layer(int argb = 0, bool visible = true, bool locked = false, bool current = false,
        bool parentHidden = false, bool parentLocked = false) => new()
    {
        Name = "L",
        FullPath = "P::L",
        Color = Color.FromArgb(argb),
        Visible = visible,
        Locked = locked,
        IsCurrent = current,
        ParentHidden = parentHidden,
        ParentLocked = parentLocked
    };

    [Fact]
    public void Set_NamesWhatChangedApartFromWhatWasAlreadySo()
    {
        Assert.Equal(
            "{\"success\":true,\"error\":null,\"index\":3,\"name\":\"L\",\"fullPath\":\"P::L\",\"color\":\"#FF0000\",\"visible\":true,\"locked\":true,"
                + "\"modified\":[\"color\",\"locked\"],\"alreadySet\":[\"visible\"],\"notApplied\":null}",
            LayerReplies.Set(3, Settings("#FF0000", "true", "true"), Layer(), Layer(unchecked((int)0xFFFF0000), locked: true)));
    }

    [Fact]
    public void Set_AnIgnoredSetting_FailsAndReportsWhatTheLayerReallyIs()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Rhino did not apply visible, locked to layer 'L': it is the current layer, which Rhino does not hide or lock. Make another layer current first\","
                + "\"index\":0,\"name\":\"L\",\"fullPath\":\"P::L\",\"color\":\"#FF0000\",\"visible\":true,\"locked\":false,"
                + "\"modified\":[\"color\"],\"alreadySet\":null,\"notApplied\":[\"visible\",\"locked\"]}",
            LayerReplies.Set(0, Settings("#FF0000", "false", "true"), Layer(current: true), Layer(0xFF0000, current: true)));
    }

    [Fact]
    public void Set_AParentHoldsTheSetting_SaysWhichParentState()
    {
        string Error(LayerSettings settings, LayerState layer) =>
            (string)JObject.Parse(LayerReplies.Set(0, settings, layer, layer))["error"];

        Assert.Equal("Rhino did not apply visible to layer 'L': its parent layer is hidden. Show the parent first",
            Error(Settings(null, "true", null), Layer(visible: false, parentHidden: true)));
        Assert.Equal("Rhino did not apply locked to layer 'L': its parent layer is locked. Unlock the parent first",
            Error(Settings(null, null, "false"), Layer(locked: true, parentLocked: true)));
        Assert.Equal("Rhino did not apply locked to layer 'L'",
            Error(Settings(null, null, "true"), Layer()));
        // Being current, or having a hidden parent, explains nothing about the other settings.
        Assert.Equal("Rhino did not apply color to layer 'L'",
            Error(Settings("#FF0000", null, null), Layer(current: true, parentHidden: true, parentLocked: true)));
    }

    [Fact]
    public void Set_NothingAsked_ListsNothing()
    {
        var reply = JObject.Parse(LayerReplies.Set(0, Settings(null, null, null), Layer(), Layer()));
        Assert.True((bool)reply["success"]);
        Assert.Empty(reply["modified"]);
        Assert.Equal(JTokenType.Null, reply["alreadySet"].Type);
    }
}
