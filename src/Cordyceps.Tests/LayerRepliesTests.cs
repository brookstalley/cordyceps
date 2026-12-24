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

    private static BulkOutcome Objects(BulkAction action, params (Guid Id, BulkStep Step)[] steps)
    {
        var outcome = new BulkOutcome(action);
        outcome.Apply(steps.Select(s => s.Id), id => steps.First(s => s.Id == id).Step);
        return outcome;
    }

    // ---- layer_delete ----

    private static (string Layer, bool Deleted)? NotAsked(Guid id) =>
        throw new InvalidOperationException("only a refused object is looked up again");

    [Fact]
    public void Deleted_EveryObjectMoved_Succeeds()
    {
        Assert.Equal(
            "{\"success\":true,\"layerDeleted\":true,\"layerName\":\"L\",\"childLayersDeleted\":null,\"objectsDeleted\":0,\"objectsMoved\":2,"
                + "\"movedToLayer\":\"P::Q\",\"failed\":null,\"skipped\":null,\"note\":null,\"error\":null}",
            LayerReplies.Deleted("L", null, null, Objects(BulkAction.LayerObjectsMove, (A, BulkStep.Done), (B, BulkStep.Done)), true, "P::Q", NotAsked));
    }

    [Fact]
    public void Deleted_AnEmptyLayer_NamesNoDestination()
    {
        Assert.Equal(
            "{\"success\":true,\"layerDeleted\":true,\"layerName\":\"L\",\"childLayersDeleted\":null,\"objectsDeleted\":0,\"objectsMoved\":0,"
                + "\"movedToLayer\":null,\"failed\":null,\"skipped\":null,\"note\":null,\"error\":null}",
            LayerReplies.Deleted("L", null, null, Objects(BulkAction.LayerObjectsMove), true, "P::Q", NotAsked));
    }

    [Fact]
    public void Deleted_TheLayerWentButAnObjectWasRefused_Succeeds_AndSaysWhereTheObjectIs()
    {
        Assert.Equal(
            "{\"success\":true,\"layerDeleted\":true,\"layerName\":\"L\",\"childLayersDeleted\":null,\"objectsDeleted\":0,\"objectsMoved\":1,"
                + "\"movedToLayer\":\"Q\",\"failed\":null,\"skipped\":[\"" + B + ": on layer 'P::R'\"],"
                + "\"note\":\"Rhino refused to move 1 of 2 objects on the layer; skipped says where each is now\",\"error\":null}",
            LayerReplies.Deleted("L", null, null, Objects(BulkAction.LayerObjectsMove, (A, BulkStep.Done), (B, BulkStep.Refused)), true, "Q",
                _ => ("P::R", false)));
    }

    [Fact]
    public void Deleted_ARefusedObjectThatWentWithTheLayer_IsSaidToBeGoneOrOnTheDeletedLayer()
    {
        var reply = JObject.Parse(LayerReplies.Deleted("L", null, null,
            Objects(BulkAction.LayerObjectsDelete, (A, BulkStep.Refused), (B, BulkStep.Refused)), false, null,
            id => id == A ? null : ("L", true)));

        Assert.True((bool)reply["success"]);
        Assert.Equal(new[] { $"{A}: no longer in the document", $"{B}: still on the deleted layer 'L'" }, reply["skipped"].Values<string>());
        Assert.Equal("Rhino refused to delete 2 of 2 objects on the layer; skipped says where each is now", (string)reply["note"]);
    }

    [Fact]
    public void Deleted_TheLayerWasKept_Fails_AndStillSaysWhatHappenedToTheObjects()
    {
        Assert.Equal(
            "{\"success\":false,\"layerDeleted\":false,\"layerName\":\"L\",\"childLayersDeleted\":null,\"objectsDeleted\":0,\"objectsMoved\":1,"
                + "\"movedToLayer\":\"Q\",\"failed\":null,\"skipped\":[\"" + B + ": on layer 'L'\"],"
                + "\"note\":\"Rhino refused to move 1 of 2 objects on the layer; skipped says where each is now\","
                + "\"error\":\"Failed to delete layer 'L': it still contains objects.\"}",
            LayerReplies.Deleted("L", "Failed to delete layer 'L': it still contains objects.", Array.Empty<string>(),
                Objects(BulkAction.LayerObjectsMove, (A, BulkStep.Done), (B, BulkStep.Refused)), true, "Q", _ => ("L", false)));
    }

    [Fact]
    public void Deleted_ListsAtMostFiftyRefusals_AndCountsThemAll()
    {
        var ids = Enumerable.Range(0, BulkOutcome.MaxListedSkips + 1).Select(_ => Guid.NewGuid()).ToList();
        var objects = new BulkOutcome(BulkAction.LayerObjectsMove);
        objects.Apply(ids, _ => BulkStep.Refused);

        var reply = JObject.Parse(LayerReplies.Deleted("L", "Failed.", null, objects, true, "Q", _ => ("L", false)));

        Assert.Equal(50, reply["skipped"].Count());
        Assert.Equal(
            "Rhino refused to move 51 of 51 objects on the layer; skipped says where each is now (the first 50 are listed in skipped)",
            (string)reply["note"]);
        Assert.Equal(JTokenType.Null, reply["movedToLayer"].Type);
    }

    [Fact]
    public void DeleteRefused_NamesEachObjectAndWhy_AndThatNothingChanged()
    {
        Assert.Equal(
            "{\"success\":false,\"layerDeleted\":false,\"layerName\":\"L\",\"childLayersDeleted\":null,\"objectsDeleted\":0,\"objectsMoved\":0,"
                + "\"movedToLayer\":null,\"failed\":[\"" + A + ": it is locked\",\"" + B + ": it is hidden\"],\"skipped\":null,\"note\":null,"
                + "\"error\":\"Layer 'L' was not deleted and nothing was changed: Rhino would not delete 2 of the 3 objects on it (see failed). "
                + "Unlock and show what is locked or hidden, then repeat the call\"}",
            LayerReplies.DeleteRefused("L", new[] { (A, "it is locked"), (B, "it is hidden") }, 3));
    }

    [Fact]
    public void DeleteRefused_ListsAtMostFifty_AndCountsThemAll()
    {
        var blocked = Enumerable.Range(0, BulkOutcome.MaxListedSkips + 1).Select(_ => (Guid.NewGuid(), "it is locked")).ToList();

        var reply = JObject.Parse(LayerReplies.DeleteRefused("L", blocked, 60));

        Assert.Equal(50, reply["failed"].Count());
        Assert.Contains("51 of the 60 objects on it (the first 50 are listed in failed)", (string)reply["error"]);
    }

    [Fact]
    public void WhyNotDeletable_AnObjectNothingHolds_IsDeletable()
    {
        Assert.Null(LayerReplies.WhyNotDeletable(deletable: true, reference: false, locked: false, hidden: false, layerLocked: false, layerHidden: false));
    }

    [Theory]
    [InlineData(false, false, false, false, false, false, "Rhino does not let this object be deleted")]
    [InlineData(true, true, false, false, false, false, "it belongs to a linked model")]
    [InlineData(true, false, true, false, false, false, "it is locked")]
    [InlineData(true, false, false, true, false, false, "it is hidden")]
    [InlineData(true, false, false, false, true, false, "its layer is locked")]
    [InlineData(true, false, false, false, false, true, "its layer is hidden")]
    // What cannot be put right comes first, then the layer, which holds every object on it.
    [InlineData(false, true, true, false, true, false, "it belongs to a linked model")]
    [InlineData(false, false, true, false, true, false, "Rhino does not let this object be deleted")]
    [InlineData(true, false, true, false, true, false, "its layer is locked")]
    public void WhyNotDeletable_NamesWhatHoldsTheObject(bool deletable, bool reference, bool locked, bool hidden,
        bool layerLocked, bool layerHidden, string why)
    {
        Assert.Equal(why, LayerReplies.WhyNotDeletable(deletable, reference, locked, hidden, layerLocked, layerHidden));
    }

    [Fact]
    public void Deleted_TheEmptyLayersBelowItWentToo_AreNamed()
    {
        var reply = JObject.Parse(LayerReplies.Deleted("L", null, new[] { "L::A", "L::A::B" },
            Objects(BulkAction.LayerObjectsMove), true, null, NotAsked));
        Assert.True((bool)reply["success"]);
        Assert.Equal(new[] { "L::A", "L::A::B" }, reply["childLayersDeleted"].Values<string>());
    }

    [Fact]
    public void DeleteRefused_ForTheLayerItself_SaysWhyAndThatNothingChanged()
    {
        Assert.Equal(
            "{\"success\":false,\"layerDeleted\":false,\"layerName\":\"L\",\"childLayersDeleted\":null,\"objectsDeleted\":0,\"objectsMoved\":0,"
                + "\"movedToLayer\":null,\"failed\":null,\"skipped\":null,\"note\":null,"
                + "\"error\":\"Layer 'L' was not deleted and nothing was changed: it belongs to a linked model\"}",
            LayerReplies.DeleteRefused("L", "it belongs to a linked model"));
    }

    [Fact]
    public void WhyNotRemovable_EmptyLayersBelow_HoldNothingUp()
    {
        Assert.Null(LayerReplies.WhyNotRemovable(false, Array.Empty<(string, bool, int)>()));
        Assert.Null(LayerReplies.WhyNotRemovable(false, new[] { ("L::A", false, 0), ("L::A::B", false, 0) }));
    }

    [Fact]
    public void WhyNotRemovable_NamesOnlyTheLayersBelowThatHoldObjects()
    {
        Assert.Equal(
            "layers below it have objects on them: 'L::A::B' (2 objects), 'L::C' (1 object). Delete those layers first, or move or delete their objects",
            LayerReplies.WhyNotRemovable(false, new[] { ("L::A", false, 0), ("L::A::B", false, 2), ("L::C", false, 1) }));
    }

    [Fact]
    public void WhyNotRemovable_ALinkedModelComesFirst_BecauseEmptyingTheLayersWouldNotHelp()
    {
        Assert.Equal("it belongs to a linked model", LayerReplies.WhyNotRemovable(true, new[] { ("L::A", true, 1) }));
        Assert.Equal("layers below it belong to a linked model: 'L::B'",
            LayerReplies.WhyNotRemovable(false, new[] { ("L::A", false, 1), ("L::B", true, 1) }));
    }

    [Fact]
    public void WhyNotRemovable_NamesAtMostFiftyLayers_AndCountsTheRest()
    {
        var below = Enumerable.Range(0, BulkOutcome.MaxListedSkips + 2).Select(i => ($"L::{i}", false, 1)).ToList();
        var why = LayerReplies.WhyNotRemovable(false, below);
        Assert.Contains("'L::49' (1 object) and 2 more. Delete", why);
        Assert.DoesNotContain("'L::50'", why);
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
                + "\"modified\":[\"color\",\"locked\"],\"alreadySet\":[\"visible\"],\"notApplied\":null,\"note\":null}",
            LayerReplies.Set(3, Settings("#FF0000", "true", "true"), Layer(), Layer(unchecked((int)0xFFFF0000), locked: true)));
    }

    [Fact]
    public void Set_AnIgnoredSetting_FailsAndReportsWhatTheLayerReallyIs()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Rhino did not apply visible, locked to layer 'L': it is the current layer, which Rhino does not hide or lock. Make another layer current first\","
                + "\"index\":0,\"name\":\"L\",\"fullPath\":\"P::L\",\"color\":\"#FF0000\",\"visible\":true,\"locked\":false,"
                + "\"modified\":[\"color\"],\"alreadySet\":null,\"notApplied\":[\"visible\",\"locked\"],\"note\":null}",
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

    [Theory]
    [InlineData(true, "visible")]
    [InlineData(false, "hidden")]
    public void Set_UnderAHiddenParent_SaysWhatTheLayerWillBeOnceItIsShown(bool own, string becomes)
    {
        var layer = Layer(visible: false, parentHidden: true);
        layer.OwnVisible = own;
        var reply = JObject.Parse(LayerReplies.Set(0, Settings(null, "false", null), layer, layer));

        Assert.Equal(new[] { "visible" }, reply["alreadySet"].Values<string>());
        Assert.Equal($"The parent layer is hidden, which hides this one; once the parent is shown, this layer will be {becomes}", (string)reply["note"]);
    }

    [Fact]
    public void Set_UnderALockedParent_SaysWhatTheLayerWillBe_AndOnlyWhenThatWasAsked()
    {
        var layer = Layer(locked: true, parentLocked: true, parentHidden: true);
        Assert.Equal("The parent layer is locked, which locks this one; once the parent is unlocked, this layer will be unlocked",
            (string)JObject.Parse(LayerReplies.Set(0, Settings(null, null, "true"), layer, layer))["note"]);
        Assert.Equal(JTokenType.Null, JObject.Parse(LayerReplies.Set(0, Settings("#000000", null, null), layer, layer))["note"].Type);
    }

    [Fact]
    public void Set_NothingAsked_ListsNothing()
    {
        var reply = JObject.Parse(LayerReplies.Set(0, Settings(null, null, null), Layer(), Layer()));
        Assert.True((bool)reply["success"]);
        Assert.Empty(reply["modified"]);
        Assert.Equal(JTokenType.Null, reply["alreadySet"].Type);
    }

    // Rhino on macOS deletes a layer that has layers below it and still answers false; the reply
    // must follow the table, or a delete that happened is reported as a failure.
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void LayerIsGone_FollowsTheTable_WhenRhinoAnswersFalse(bool answered, bool deletedNow, bool gone) =>
        Assert.Equal(gone, LayerReplies.LayerIsGone(answered, deletedNow));
}
