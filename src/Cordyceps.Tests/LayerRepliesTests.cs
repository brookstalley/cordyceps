using System;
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
}
