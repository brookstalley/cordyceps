using System;
using System.Collections.Generic;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// The replies of the nine Rhino bulk id actions, written out whole: agents read the field names
/// and the error sentences, so a change to any of these strings is a change of contract.
/// </summary>
public class BulkOutcomeTests
{
    private static readonly Guid A = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid B = new("22222222-2222-2222-2222-222222222222");

    private const string IdA = "\"11111111-1111-1111-1111-111111111111\"";
    private const string IdB = "\"22222222-2222-2222-2222-222222222222\"";

    private static BulkOutcome Outcome(BulkAction action, params Guid[] missing)
    {
        var outcome = new BulkOutcome(action);
        foreach (var id in missing) outcome.Missing(id);
        return outcome;
    }

    // ---- select ----

    [Fact]
    public void Select_ListsStaleAndUnselectableIds()
    {
        var outcome = Outcome(BulkAction.Select, A);
        outcome.Refused(B.ToString());

        Assert.Equal(
            "{\"success\":true,\"selectedCount\":1,\"notFound\":[" + IdA + "],\"notSelectable\":[" + IdB + "]}",
            outcome.Reply(requested: 3, done: 1));
    }

    [Fact]
    public void Select_NothingSelected_EveryIdStale()
    {
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects selected: none of the given ids exist in the document\","
                + "\"selectedCount\":0,\"notFound\":[" + IdA + "],\"notSelectable\":null}",
            Outcome(BulkAction.Select, A).Reply(requested: 1, done: 0));
    }

    [Fact]
    public void Select_NothingSelected_SomeLockedOrHidden()
    {
        var outcome = Outcome(BulkAction.Select, A);
        outcome.Refused(B.ToString());

        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects selected: the matching objects are locked or hidden\","
                + "\"selectedCount\":0,\"notFound\":[" + IdA + "],\"notSelectable\":[" + IdB + "]}",
            outcome.Reply(requested: 2, done: 0));
    }

    [Fact]
    public void Select_AFilterThatMatchesNothing_IsNotAFailure()
    {
        Assert.Equal(
            "{\"success\":true,\"selectedCount\":0,\"notFound\":null,\"notSelectable\":null}",
            Outcome(BulkAction.Select).Reply(requested: 0, done: 0));
    }

    // ---- set_layer, set_name, set_color ----

    [Fact]
    public void SetLayer_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"movedCount\":1,\"layer\":\"A::B\",\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.SetLayer, A).Reply(requested: 2, done: 1, detail: "A::B"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were moved: none of the given ids exist in the document\","
                + "\"movedCount\":0,\"notFound\":[" + IdA + "," + IdB + "]}",
            Outcome(BulkAction.SetLayer, A, B).Reply(requested: 2, done: 0, detail: "A::B"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were moved: the attribute change was rejected for every object\","
                + "\"movedCount\":0,\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.SetLayer, A).Reply(requested: 2, done: 0, detail: "A::B"));
    }

    [Fact]
    public void SetName_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"renamedCount\":2,\"name\":\"2026-01-01T00:00:00\",\"notFound\":null}",
            Outcome(BulkAction.SetName).Reply(requested: 2, done: 2, detail: "2026-01-01T00:00:00"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were renamed: the attribute change was rejected for every object\","
                + "\"renamedCount\":0,\"notFound\":null}",
            Outcome(BulkAction.SetName).Reply(requested: 1, done: 0, detail: "n"));
    }

    [Fact]
    public void SetColor_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"coloredCount\":1,\"color\":\"#FF0000\",\"notFound\":null}",
            Outcome(BulkAction.SetColor).Reply(requested: 1, done: 1, detail: "#FF0000"));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were recolored: none of the given ids exist in the document\","
                + "\"coloredCount\":0,\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.SetColor, A).Reply(requested: 1, done: 0, detail: "#FF0000"));
    }

    // ---- hide, show ----

    [Fact]
    public void Hide_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"hiddenCount\":1,\"alreadyHidden\":null,\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.Hide, A).Reply(requested: 2, done: 1));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were hidden: the matching objects could not be hidden (e.g. locked)\","
                + "\"hiddenCount\":0,\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.Hide, A).Reply(requested: 2, done: 0));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were hidden: none of the given ids exist in the document\","
                + "\"hiddenCount\":0,\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.Hide, A).Reply(requested: 1, done: 0));
    }

    [Fact]
    public void Hide_ObjectsAlreadyHidden_CountAsSuccess()
    {
        Assert.Equal(
            "{\"success\":true,\"hiddenCount\":0,\"alreadyHidden\":2,\"notFound\":null}",
            Outcome(BulkAction.Hide).Reply(requested: 2, done: 0, already: 2));
    }

    [Fact]
    public void Show_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"shownCount\":0,\"alreadyVisible\":1,\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.Show, A).Reply(requested: 2, done: 0, already: 1));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were shown: the matching objects could not be shown\","
                + "\"shownCount\":0,\"notFound\":null}",
            Outcome(BulkAction.Show).Reply(requested: 1, done: 0));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were shown: none of the given ids exist in the document\","
                + "\"shownCount\":0,\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.Show, A).Reply(requested: 1, done: 0));
    }

    // ---- delete ----

    [Fact]
    public void Delete_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"deletedCount\":1,\"notFound\":null}",
            Outcome(BulkAction.Delete).Reply(requested: 1, done: 1));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were deleted: the matching objects could not be deleted (e.g. locked)\","
                + "\"deletedCount\":0,\"notFound\":null}",
            Outcome(BulkAction.Delete).Reply(requested: 1, done: 0));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No objects were deleted: none of the given ids exist in the document\","
                + "\"deletedCount\":0,\"notFound\":[" + IdA + "]}",
            Outcome(BulkAction.Delete, A).Reply(requested: 1, done: 0));
    }

    [Fact]
    public void AnEmptyIdList_IsNotAFailure()
    {
        Assert.Equal(
            "{\"success\":true,\"deletedCount\":0,\"notFound\":null}",
            Outcome(BulkAction.Delete).Reply(requested: 0, done: 0));
    }

    // ---- light_set, light_delete ----

    [Fact]
    public void LightSet_Replies()
    {
        var outcome = Outcome(BulkAction.LightSet, A);
        outcome.Refused("reason");
        Assert.Equal(
            "{\"success\":true,\"modifiedCount\":1,\"modified\":[\"color\",\"intensity\"],\"notFound\":[" + IdA + "],\"failed\":[\"reason\"]}",
            outcome.Reply(requested: 3, done: 1, detail: new List<string> { "color", "intensity" }));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were modified: the light table rejected every change\","
                + "\"modifiedCount\":0,\"notFound\":[" + IdA + "],\"failed\":[\"reason\"]}",
            outcome.Reply(requested: 2, done: 0, detail: new List<string>()));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were modified: none of the given ids match lights in the document\","
                + "\"modifiedCount\":0,\"notFound\":[" + IdA + "],\"failed\":null}",
            Outcome(BulkAction.LightSet, A).Reply(requested: 1, done: 0, detail: new List<string>()));
    }

    [Fact]
    public void LightSet_NoPropertyApplies_DoesNotBlameTheLightTable()
    {
        var outcome = Outcome(BulkAction.LightSet, A);
        outcome.Inapplicable(B);

        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were modified: none of the requested properties apply to the matching lights' types (see failed)\","
                + "\"modifiedCount\":0,\"notFound\":[" + IdA + "],"
                + "\"failed\":[\"22222222-2222-2222-2222-222222222222: none of the requested properties apply to this light type\"]}",
            outcome.Reply(requested: 2, done: 0, detail: new List<string>()));
    }

    [Fact]
    public void LightSet_SomeInapplicableAndSomeRejected_SaysBoth()
    {
        var outcome = Outcome(BulkAction.LightSet);
        outcome.Inapplicable(B);
        outcome.Refused(A.ToString());

        Assert.Contains(
            "\"error\":\"No lights were modified: the light table rejected some changes, and none of the requested properties apply to the other lights (see failed)\"",
            outcome.Reply(requested: 2, done: 0, detail: new List<string>()));
    }

    [Fact]
    public void Inapplicable_InAnActionWhosePropertiesAlwaysApply_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => new BulkOutcome(BulkAction.LightDelete).Inapplicable(A));
    }

    [Fact]
    public void LightSet_AnEmptyModifiedList_IsWrittenAsAnArray()
    {
        Assert.Equal(
            "{\"success\":true,\"modifiedCount\":0,\"modified\":[],\"notFound\":null,\"failed\":null}",
            Outcome(BulkAction.LightSet).Reply(requested: 0, done: 0, detail: new List<string>()));
    }

    [Fact]
    public void LightDelete_Replies()
    {
        Assert.Equal(
            "{\"success\":true,\"deletedCount\":1,\"notFound\":[" + IdB + "]}",
            Outcome(BulkAction.LightDelete, B).Reply(requested: 2, done: 1));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were deleted: none of the given ids match lights in the document\","
                + "\"deletedCount\":0,\"notFound\":[" + IdB + "]}",
            Outcome(BulkAction.LightDelete, B).Reply(requested: 1, done: 0));
        Assert.Equal(
            "{\"success\":false,\"error\":\"No lights were deleted: the light table rejected every delete\","
                + "\"deletedCount\":0,\"notFound\":null}",
            Outcome(BulkAction.LightDelete).Reply(requested: 1, done: 0));
    }

    [Fact]
    public void Refused_InAnActionThatListsNone_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => new BulkOutcome(BulkAction.Delete).Refused("x"));
    }
}
