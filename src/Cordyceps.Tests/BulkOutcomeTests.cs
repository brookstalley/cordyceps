using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// The replies of the Rhino bulk actions, written out whole: agents read the field names and the
/// error sentences, so a change to any of these strings is a change of contract.
/// </summary>
public class BulkOutcomeTests
{
    private static readonly Guid A = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid B = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid C = new("33333333-3333-3333-3333-333333333333");

    private const string IdA = "\"11111111-1111-1111-1111-111111111111\"";
    private const string IdB = "\"22222222-2222-2222-2222-222222222222\"";

    private const string RefusedB = "\"22222222-2222-2222-2222-222222222222: Rhino refused the change\"";
    private const string InapplicableB =
        "\"22222222-2222-2222-2222-222222222222: none of the requested properties apply to this light type\"";

    private static BulkOutcome Outcome(BulkAction action, params (Guid Id, BulkStep Step)[] steps)
    {
        var outcome = new BulkOutcome(action);
        outcome.Apply(steps.Select(s => s.Id), id => steps.First(s => s.Id == id).Step);
        return outcome;
    }

    private static (Guid, BulkStep) Done(Guid id) => (id, BulkStep.Done);
    private static (Guid, BulkStep) Already(Guid id) => (id, BulkStep.Already);
    private static (Guid, BulkStep) Missing(Guid id) => (id, BulkStep.Missing);
    private static (Guid, BulkStep) Refused(Guid id) => (id, BulkStep.Refused);
    private static (Guid, BulkStep) Inapplicable(Guid id) => (id, BulkStep.Inapplicable);

    // ---- the loop ----

    [Fact]
    public void Apply_ActsOnceOnARepeatedId()
    {
        var asked = new List<Guid>();
        var outcome = new BulkOutcome(BulkAction.Delete);
        outcome.Apply(new[] { A, B, A }, id =>
        {
            asked.Add(id);
            return BulkStep.Done;
        });

        Assert.Equal(new[] { A, B }, asked);
        Assert.Equal("{\"success\":true,\"deletedCount\":2,\"notFound\":null,\"failed\":null}", outcome.Reply());
    }

    [Fact]
    public void Changed_ClassifiesWhatTheHostAnswered()
    {
        Assert.Equal(BulkStep.Done, BulkOutcome.Changed(true));
        Assert.Equal(BulkStep.Refused, BulkOutcome.Changed(false));
    }

    [Fact]
    public void AStepTheActionCannotReport_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Outcome(BulkAction.Delete, Already(A)));
        Assert.Throws<InvalidOperationException>(() => Outcome(BulkAction.HideSelected, Missing(A)));
        Assert.Throws<InvalidOperationException>(() => Outcome(BulkAction.LightDelete, Inapplicable(A)));
    }

    // ---- select ----

    [Fact]
    public void Select_ListsStaleAndUnselectableIds_AndFails()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was selected: 1 of 3 are locked or hidden (see notSelectable); 1 of 3 do not exist in the document (see notFound)\","
                + "\"selectedCount\":1,\"notFound\":[" + IdA + "],\"notSelectable\":[" + IdB + "]}",
            Outcome(BulkAction.Select, Missing(A), Refused(B), Done(C)).Reply());
    }

    [Fact]
    public void Select_NothingSelected_EveryIdStale()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects selected: none of the given ids exist in the document\","
                + "\"selectedCount\":0,\"notFound\":[" + IdA + "],\"notSelectable\":null}",
            Outcome(BulkAction.Select, Missing(A)).Reply());
    }

    [Fact]
    public void Select_NothingSelected_SomeLockedOrHidden()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects selected: the matching objects are locked or hidden\","
                + "\"selectedCount\":0,\"notFound\":[" + IdA + "],\"notSelectable\":[" + IdB + "]}",
            Outcome(BulkAction.Select, Missing(A), Refused(B)).Reply());
    }

    [Fact]
    public void Select_ByFilter_SkipsWhatRhinoWouldNotSelect_AndSaysSo()
    {
        Assert.Equal(
            "{\"success\":true,\"selectedCount\":1,\"notFound\":null,\"notSelectable\":[" + IdB + "],"
                + "\"note\":\"1 of 2 matching objects were skipped: they are locked or hidden\"}",
            Outcome(BulkAction.SelectMatching, Done(A), Refused(B)).Reply());
        Assert.Equal(
            "{\"success\":true,\"selectedCount\":0,\"notFound\":null,\"notSelectable\":[" + IdB + "],"
                + "\"note\":\"1 of 1 matching objects were skipped: they are locked or hidden\"}",
            Outcome(BulkAction.SelectMatching, Refused(B)).Reply());
    }

    [Fact]
    public void Select_ByFilter_NothingSkipped_HasNoNote()
    {
        Assert.Equal(
            "{\"success\":true,\"selectedCount\":1,\"notFound\":null,\"notSelectable\":null,\"note\":null}",
            Outcome(BulkAction.SelectMatching, Done(A)).Reply());
        Assert.Equal(
            "{\"success\":true,\"selectedCount\":0,\"notFound\":null,\"notSelectable\":null,\"note\":null}",
            Outcome(BulkAction.SelectMatching).Reply());
    }

    [Fact]
    public void Select_ByFilter_ListsAtMostFiftySkips_AndCountsThemAll()
    {
        var ids = Enumerable.Range(0, BulkOutcome.MaxListedSkips + 1).Select(_ => Guid.NewGuid()).ToList();

        var filter = new BulkOutcome(BulkAction.SelectMatching);
        filter.Apply(ids, _ => BulkStep.Refused);
        var reply = JObject.Parse(filter.Reply());
        Assert.Equal(ids.Take(50).Select(id => id.ToString()), reply["notSelectable"].Select(id => (string)id));
        Assert.Equal(
            "51 of 51 matching objects were skipped: they are locked or hidden (the first 50 are listed in notSelectable)",
            (string)reply["note"]);

        var named = new BulkOutcome(BulkAction.Select);
        named.Apply(ids, _ => BulkStep.Refused);
        Assert.Equal(51, JObject.Parse(named.Reply())["notSelectable"].Count());
    }

    [Fact]
    public void ChangedAny_IsTrueOnlyWhenTheHostChangedSomething()
    {
        Assert.True(Outcome(BulkAction.SetLayer, Refused(A), Done(B)).ChangedAny);
        Assert.False(Outcome(BulkAction.SetLayer, Missing(A), Refused(B)).ChangedAny);
        Assert.False(Outcome(BulkAction.Hide, Already(A)).ChangedAny);
    }

    // ---- set_layer, set_name, set_color ----

    [Fact]
    public void SetLayer_Replies()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was moved: 1 of 2 do not exist in the document (see notFound)\",\"movedCount\":1,\"layer\":\"A::B\",\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.SetLayer, Missing(A), Done(B)).Reply("A::B"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were moved: none of the given ids exist in the document\","
                + "\"movedCount\":0,\"notFound\":[" + IdA + "," + IdB + "],\"failed\":null}",
            Outcome(BulkAction.SetLayer, Missing(A), Missing(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were moved: the attribute change was rejected for every object\","
                + "\"movedCount\":0,\"notFound\":[" + IdA + "],\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.SetLayer, Missing(A), Refused(B)).Reply("A::B"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was moved: Rhino refused the change for 1 of 2 (see failed)\","
                + "\"movedCount\":1,\"layer\":\"A::B\",\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.SetLayer, Done(A), Refused(B)).Reply("A::B"));
    }

    [Fact]
    public void SetLayer_WithNothingToMoveAndNoLayer_SaysNoLayer()
    {
        Assert.Equal(
            "{\"success\":true,\"movedCount\":0,\"layer\":null,\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.SetLayer).Reply());
    }

    [Fact]
    public void SetName_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"renamedCount\":2,\"name\":\"2026-01-01T00:00:00\",\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.SetName, Done(A), Done(B)).Reply("2026-01-01T00:00:00"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was renamed: Rhino refused the change for 1 of 2 (see failed)\","
                + "\"renamedCount\":1,\"name\":\"n\",\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.SetName, Done(A), Refused(B)).Reply("n"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were renamed: the attribute change was rejected for every object\","
                + "\"renamedCount\":0,\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.SetName, Refused(B)).Reply("n"));
    }

    [Fact]
    public void SetColor_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"coloredCount\":1,\"color\":\"#FF0000\",\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.SetColor, Done(A)).Reply("#FF0000"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was recolored: Rhino refused the change for 1 of 2 (see failed)\","
                + "\"coloredCount\":1,\"color\":\"#FF0000\",\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.SetColor, Done(A), Refused(B)).Reply("#FF0000"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were recolored: none of the given ids exist in the document\","
                + "\"coloredCount\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.SetColor, Missing(A)).Reply("#FF0000"));
    }

    // ---- hide, show ----

    [Fact]
    public void Hide_Replies()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was hidden: 1 of 2 do not exist in the document (see notFound)\",\"hiddenCount\":1,\"alreadyHidden\":null,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.Hide, Missing(A), Done(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were hidden: the matching objects could not be hidden (e.g. locked)\","
                + "\"hiddenCount\":0,\"notFound\":[" + IdA + "],\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.Hide, Missing(A), Refused(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were hidden: none of the given ids exist in the document\","
                + "\"hiddenCount\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.Hide, Missing(A)).Reply());
    }

    [Fact]
    public void Hide_ObjectsAlreadyHidden_CountAsSuccess()
    {
        Assert.Equal(
            "{\"success\":true,\"hiddenCount\":0,\"alreadyHidden\":2,\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.Hide, Already(A), Already(B)).Reply());
    }

    [Fact]
    public void Hide_ARefusalBesideAnAlreadyHiddenObject_StillFails()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was hidden: Rhino refused the change for 1 of 2 (see failed)\","
                + "\"hiddenCount\":0,\"alreadyHidden\":1,\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.Hide, Already(A), Refused(B)).Reply());
    }

    [Fact]
    public void HideSelected_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"hiddenCount\":0,\"skipped\":null,\"note\":null}",
            Outcome(BulkAction.HideSelected).Reply());
        Assert.Equal(
            "{\"success\":true,\"hiddenCount\":1,\"skipped\":[" + RefusedB + "],"
                + "\"note\":\"1 of 2 selected objects were skipped: Rhino refused to hide them (e.g. locked)\"}",
            Outcome(BulkAction.HideSelected, Done(A), Refused(B)).Reply());
        Assert.Equal(
            "{\"success\":true,\"hiddenCount\":0,\"skipped\":[" + RefusedB + "],"
                + "\"note\":\"1 of 1 selected objects were skipped: Rhino refused to hide them (e.g. locked)\"}",
            Outcome(BulkAction.HideSelected, Refused(B)).Reply());
    }

    [Fact]
    public void Show_Replies()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was shown: 1 of 2 do not exist in the document (see notFound)\",\"shownCount\":0,\"alreadyVisible\":1,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.Show, Missing(A), Already(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were shown: the matching objects could not be shown\","
                + "\"shownCount\":0,\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.Show, Refused(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were shown: none of the given ids exist in the document\","
                + "\"shownCount\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.Show, Missing(A)).Reply());
    }

    [Fact]
    public void ShowAll_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"shownCount\":1,\"skipped\":null,\"note\":null}",
            Outcome(BulkAction.ShowAll, Done(A)).Reply());
        Assert.Equal(
            "{\"success\":true,\"shownCount\":0,\"skipped\":[" + RefusedB + "],"
                + "\"note\":\"1 of 1 hidden objects were skipped: Rhino refused to show them\"}",
            Outcome(BulkAction.ShowAll, Refused(B)).Reply());
    }

    // ---- delete ----

    [Fact]
    public void Delete_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"deletedCount\":1,\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.Delete, Done(A)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was deleted: Rhino refused the change for 1 of 2 (see failed)\","
                + "\"deletedCount\":1,\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.Delete, Done(A), Refused(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were deleted: the matching objects could not be deleted (e.g. locked)\","
                + "\"deletedCount\":0,\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.Delete, Refused(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were deleted: none of the given ids exist in the document\","
                + "\"deletedCount\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.Delete, Missing(A)).Reply());
    }

    [Fact]
    public void AnEmptyIdList_IsNotAFailure()
    {
        Assert.Equal(
            "{\"success\":true,\"deletedCount\":0,\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.Delete).Reply());
    }

    // ---- light_set, light_delete ----

    [Fact]
    public void LightSet_Replies()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every light was modified: 1 of 2 match no light in the document (see notFound)\",\"modifiedCount\":1,\"modified\":[\"color\",\"intensity\"],\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.LightSet, Missing(A), Done(C)).Reply(new List<string> { "color", "intensity" }));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were modified: the light table rejected every change\","
                + "\"modifiedCount\":0,\"notFound\":[" + IdA + "],\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.LightSet, Missing(A), Refused(B)).Reply(new List<string>()));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were modified: none of the given ids match lights in the document\","
                + "\"modifiedCount\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.LightSet, Missing(A)).Reply(new List<string>()));
    }

    [Fact]
    public void LightSet_NoPropertyApplies_DoesNotBlameTheLightTable()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were modified: none of the requested properties apply to the matching lights' types (see failed)\","
                + "\"modifiedCount\":0,\"notFound\":[" + IdA + "],\"failed\":[" + InapplicableB + "]}",
            Outcome(BulkAction.LightSet, Missing(A), Inapplicable(B)).Reply(new List<string>()));
    }

    [Fact]
    public void LightSet_SomeInapplicableAndSomeRejected_SaysBoth()
    {
        Assert.Contains(
            "\"error\":\"No lights were modified: the light table rejected some changes, and none of the requested properties apply to the other lights (see failed)\"",
            Outcome(BulkAction.LightSet, Refused(A), Inapplicable(B)).Reply(new List<string>()));
    }

    [Fact]
    public void LightSet_PartlyFailed_SaysWhyAndStillWhatWasModified()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every light was modified: none of the requested properties apply to 1 of 2 (see failed)\","
                + "\"modifiedCount\":1,\"modified\":[\"spotAngle\"],\"notFound\":null,\"failed\":[" + InapplicableB + "]}",
            Outcome(BulkAction.LightSet, Done(A), Inapplicable(B)).Reply(new List<string> { "spotAngle" }));
        Assert.Contains(
            "\"error\":\"Not every light was modified: Rhino refused the change for 1 of 2 (see failed)\"",
            Outcome(BulkAction.LightSet, Done(A), Refused(B)).Reply(new List<string>()));
        Assert.Contains(
            "\"error\":\"Not every light was modified: 2 of 3 were not changed (see failed)\"",
            Outcome(BulkAction.LightSet, Done(A), Refused(B), Inapplicable(C)).Reply(new List<string>()));
    }

    [Fact]
    public void LightSet_AnEmptyModifiedList_IsWrittenAsAnArray()
    {
        Assert.Equal(
            "{\"success\":true,\"modifiedCount\":0,\"modified\":[],\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.LightSet).Reply(new List<string>()));
    }

    [Fact]
    public void LightDelete_Replies()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every light was deleted: 1 of 2 match no light in the document (see notFound)\",\"deletedCount\":1,\"notFound\":[" + IdB + "],\"failed\":null}",
            Outcome(BulkAction.LightDelete, Done(A), Missing(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every light was deleted: Rhino refused the change for 1 of 2 (see failed)\","
                + "\"deletedCount\":1,\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.LightDelete, Done(A), Refused(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were deleted: none of the given ids match lights in the document\","
                + "\"deletedCount\":0,\"notFound\":[" + IdB + "],\"failed\":null}",
            Outcome(BulkAction.LightDelete, Missing(B)).Reply());
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were deleted: the light table rejected every delete\","
                + "\"deletedCount\":0,\"notFound\":null,\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.LightDelete, Refused(B)).Reply());
    }

    // ---- material_apply ----

    [Fact]
    public void MaterialApply_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"total\":2,\"succeeded\":2,\"material\":\"Red\",\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.MaterialApply, Done(A), Done(B)).Reply("Red"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"The material was not applied to every object: Rhino refused the change for 1 of 3 (see failed); 1 of 3 do not exist in the document (see notFound)\","
                + "\"total\":3,\"succeeded\":1,\"material\":\"Red\",\"notFound\":[" + IdA + "],\"failed\":[" + RefusedB + "]}",
            Outcome(BulkAction.MaterialApply, Missing(A), Refused(B), Done(C)).Reply("Red"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"The material was applied to no object: none of the given ids exist in the document\","
                + "\"total\":1,\"succeeded\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.MaterialApply, Missing(A)).Reply("Red"));
    }

    // ---- bbox ----

    [Fact]
    public void Bbox_Replies()
    {
        var box = new { min = new { x = 0.0 }, max = new { x = 2.5 } };
        const string Unmeasured = "\"22222222-2222-2222-2222-222222222222: no valid bounding box\"";

        Assert.Equal(
            "{\"success\":true,\"objectCount\":1,\"min\":{\"x\":0.0},\"max\":{\"x\":2.5},\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.Bbox, Done(A)).Reply(result: box));
        Assert.Equal(
            "{\"success\":false,\"error\":\"Not every object was measured: 1 of 3 have no valid bounding box (see failed); 1 of 3 do not exist in the document (see notFound)\","
                + "\"objectCount\":1,\"min\":{\"x\":0.0},\"max\":{\"x\":2.5},\"notFound\":[" + IdA + "],\"failed\":[" + Unmeasured + "]}",
            Outcome(BulkAction.Bbox, Missing(A), Refused(B), Done(C)).Reply(result: box));
    }

    [Fact]
    public void Bbox_WithNothingMeasured_GivesNoBox()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were measured: none of the given ids exist in the document\","
                + "\"objectCount\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.Bbox, Missing(A)).Reply(result: new { min = 1 }));
        Assert.Contains(
            "\"error\":\"No objects were measured: the matching objects have no valid bounding box\"",
            Outcome(BulkAction.Bbox, Missing(A), Refused(B)).Reply(result: new { min = 1 }));
    }

    // ---- zoom ----

    [Fact]
    public void Zoom_Replies()
    {
        var view = new { view = "Top" };
        const string Unmeasured = "\"22222222-2222-2222-2222-222222222222: no valid bounding box\"";

        Assert.Equal(
            "{\"success\":true,\"objectCount\":1,\"view\":\"Top\",\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.Zoom, Done(A)).Reply(result: view));
        Assert.Equal(
            "{\"success\":false,\"error\":\"The view was not fitted to every object: 1 of 3 have no valid bounding box (see failed); 1 of 3 do not exist in the document (see notFound)\","
                + "\"objectCount\":1,\"view\":\"Top\",\"notFound\":[" + IdA + "],\"failed\":[" + Unmeasured + "]}",
            Outcome(BulkAction.Zoom, Missing(A), Refused(B), Done(C)).Reply(result: view));
        Assert.Equal(
            "{\"success\":false,\"error\":\"The view was not changed: none of the given ids exist in the document\","
                + "\"objectCount\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.Zoom, Missing(A)).Reply());
    }

    // ---- the parts a composed reply reads ----

    [Fact]
    public void ReplacePictures_CountsAndListsWhatIsStillThere()
    {
        var outcome = Outcome(BulkAction.ReplacePictures, Done(A), Refused(B));
        Assert.Equal(1, outcome.DoneCount);
        Assert.Equal(new[] { B.ToString() }, outcome.Skipped);
        Assert.Equal(
            "1 of 2 earlier objects with this name were not replaced and are still there: Rhino refused, "
                + "as it does for objects that are locked, hidden, or on a locked or hidden layer",
            outcome.Note);
    }

    [Fact]
    public void SkippedAndNote_AreNull_WhenNothingWasSkipped()
    {
        Assert.Null(Outcome(BulkAction.ReplacePictures, Done(A)).Skipped);
        Assert.Null(Outcome(BulkAction.ReplacePictures, Done(A)).Note);
        Assert.Null(Outcome(BulkAction.Delete, Refused(A)).Note);
    }
}
