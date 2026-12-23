using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json;

namespace Cordyceps.Tools.Unified
{
    public partial class GhCanvasTool
    {
        #region Group Actions

        private string ActionGroupCreate(string name, string componentIds, string color)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                // A colour that does not parse is refused, not dropped: a group created without it
                // under success:true would tell the caller the colour was applied.
                if (!ParseHelpers.TryParseOptionalColor(color, out var groupColor, out var colorError))
                    return ResponseHelpers.ErrorResponse(colorError);

                // Resolve every member BEFORE creating the group: a member that does not resolve
                // (malformed JSON, unknown, ambiguous, or infrastructure, which reads as not found)
                // is an error and nothing is created. A group half-built from a typo is a
                // mutation the caller did not ask for; grouping the Cordyceps component would
                // also turn the whole user group into hidden infrastructure.
                var lookup = new ObjectLookup(doc);
                var members = new List<IGH_DocumentObject>();
                IReadOnlyList<IdOutcome> outcomes = null;
                if (!string.IsNullOrEmpty(componentIds))
                {
                    if (!ToolHelpers.TryResolveIdArray(lookup, componentIds, "ids", out members, out outcomes, out var resolveError))
                        return ResponseHelpers.ErrorResponse(resolveError);
                }

                var group = NewGroup(name, groupColor);

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "group_create"), tx =>
                {
                    var result = ApplyGroup(tx, group, members, outcomes);
                    Instances.ActiveCanvas?.Invalidate();
                    return JsonConvert.SerializeObject(result);
                });
            });
        }

        /// <summary>A named group, not yet in the document. Members are given once it is, by <see cref="ApplyGroup"/>.</summary>
        private static GH_Group NewGroup(string name, Color? color)
        {
            var group = new GH_Group();
            group.NickName = name;
            group.Name = name;

            if (color.HasValue)
                group.Colour = color.Value;

            // A new group has none until it joins a document, and a batch's later steps can name the
            // group before it does.
            group.CreateAttributes();
            return group;
        }

        /// <summary>Add a new group and its members inside <paramref name="tx"/> and return the <c>group_create</c> reply.</summary>
        /// <param name="tx">The open edit.</param>
        /// <param name="group">From <see cref="NewGroup"/>.</param>
        /// <param name="members">The members, each already in the document.</param>
        /// <param name="outcomes">How the members were named, for the notes on repeats; null when none were given.</param>
        private static Dictionary<string, object> ApplyGroup(EditTransaction tx, GH_Group group,
            IReadOnlyList<IGH_DocumentObject> members, IReadOnlyList<IdOutcome> outcomes)
        {
            // The group is new, so its membership and colour need no record; the add does.
            tx.AddObject(group);

            foreach (var obj in members)
                group.AddObject(obj.InstanceGuid);
            if (members.Count > 0)
                group.ExpireCaches();

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["id"] = group.InstanceGuid.ToString(),
                ["name"] = group.NickName,
                ["color"] = ColorTranslator.ToHtml(group.Colour),
                ["memberCount"] = members.Count,
                ["memberIds"] = members.Select(o => o.InstanceGuid.ToString()).ToList()
            };
            AddDuplicateNotes(result, outcomes);
            return result;
        }

        private string ActionGroupDelete(string id)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedGroup(_context, id, ResolveIntent.Destructive, out var doc, out var group, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                if (!EditTransaction.CanRemove(doc, group))
                    return ResponseHelpers.ErrorResponse(EditTransaction.NotInDocumentError(group));

                var deletedId = group.InstanceGuid.ToString();
                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "group_delete"), tx =>
                {
                    tx.RemoveObject(group);

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        deleted = deletedId
                    });
                });
            });
        }

        private string ActionGroupAdd(string groupId, string componentIds, string groupName, string color)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                // A colour that does not parse is refused first, before "nothing changes" is
                // decided: read as "no colour", it would answer success for a colour never applied.
                if (!ParseHelpers.TryParseOptionalColor(color, out var parsedColor, out var colorError))
                    return ResponseHelpers.ErrorResponse(colorError);

                // Everything resolves before anything changes: the group (when named) and every
                // member. One member that does not resolve fails the call and nothing is added.
                var lookup = new ObjectLookup(doc);

                GH_Group group = null;
                if (!string.IsNullOrEmpty(groupId))
                {
                    // An explicit groupId must resolve — silently creating a new group here
                    // would hide typos and duplicate groups. Omit groupId to create a group.
                    if (!ToolHelpers.TryGetUnprotectedGroup(lookup, groupId, out group, out var groupError))
                    {
                        var why = groupError.Message;
                        return ResponseHelpers.ErrorResponse(groupError.Reworded(
                            $"{why}{(why.EndsWith(".") || why.EndsWith("?") ? " " : ". ")}Omit 'id' (and pass 'name') to create a new group."));
                    }
                }

                if (!ToolHelpers.TryResolveIdArray(lookup, componentIds, "ids", out var objects, out var outcomes, out var idsError))
                    return ResponseHelpers.ErrorResponse(idsError);

                if (objects.Count == 0)
                    return ResponseHelpers.ErrorResponse("No valid components found");

                if (group != null)
                {
                    var self = outcomes.FirstOrDefault(o => o.Id == group.InstanceGuid);
                    if (self != null)
                        return ResponseHelpers.ErrorResponse($"Nothing was changed: ids[{self.Index}] '{self.Text}' is the group itself; a group cannot contain itself");
                }

                string Reply()
                {
                    var bounds = group.Attributes?.Bounds ?? RectangleF.Empty;
                    var result = new Dictionary<string, object>
                    {
                        ["success"] = true,
                        ["groupId"] = group.InstanceGuid.ToString(),
                        ["groupName"] = group.NickName,
                        ["addedCount"] = objects.Count,
                        ["addedIds"] = objects.Select(o => o.InstanceGuid.ToString()).ToList(),
                        ["bounds"] = new { x = bounds.X, y = bounds.Y, width = bounds.Width, height = bounds.Height }
                    };
                    AddDuplicateNotes(result, outcomes);
                    return JsonConvert.SerializeObject(result);
                }

                // Every id already a member, and no new colour, changes nothing: no edit opens, so
                // no undo step is pushed. The ids are still reported as added, as they always were.
                if (group != null && NoChange.GroupAdd(group.ObjectIDs, objects.Select(o => o.InstanceGuid),
                        group.Colour.ToArgb(), parsedColor?.ToArgb()))
                    return Reply();

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "group_add"), tx =>
                {
                    if (group == null)
                    {
                        group = new GH_Group();
                        group.NickName = groupName ?? Core.Canvas.ObjectEntry.DefaultGroupName;
                        group.Name = groupName ?? Core.Canvas.ObjectEntry.DefaultGroupName;
                        tx.AddObject(group);
                    }
                    else
                    {
                        // Membership and colour live in the group's archive.
                        tx.RecordGeneric(group);
                    }

                    if (parsedColor.HasValue)
                        group.Colour = parsedColor.Value;

                    foreach (var obj in objects)
                        group.AddObject(obj.InstanceGuid);

                    group.ExpireCaches();
                    Instances.ActiveCanvas?.Invalidate();

                    return Reply();
                });
            });
        }

        private string ActionGroupRemove(string groupId, string componentIds)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                // The group and every entry resolve before anything is removed; one entry that
                // names neither an object nor a stale member fails the call and the group is left
                // as it was.
                var lookup = new ObjectLookup(doc);
                if (!ToolHelpers.TryGetUnprotectedGroup(lookup, groupId, out var group, out var groupError))
                    return ResponseHelpers.ErrorResponse(groupError);

                if (!ParseHelpers.TryDeserializeArray<string>(componentIds, out var texts, out var idsError))
                    return ResponseHelpers.ErrorResponse(idsError);

                var memberIds = new HashSet<Guid>(group.ObjectIDs ?? new List<Guid>());
                bool IsStale(Guid id) => !lookup.Infrastructure.Contains(id) && doc.FindObject(id, true) == null;
                var outcomes = GroupRemove.Resolve(texts, memberIds, IsStale, text =>
                    ToolHelpers.TryGetUnprotectedObject(lookup, text, out var obj, out var objectError)
                        ? (obj.InstanceGuid, null)
                        : ((Guid?)null, objectError));
                var unresolved = IdBatch.AllOrNothingError(outcomes, "ids");
                if (unresolved != null)
                    return ResponseHelpers.ErrorResponse(unresolved);

                var plan = GroupRemove.Plan(outcomes, memberIds, IsStale);

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "group_remove"), tx =>
                {
                    // Recorded only when a member will leave: a call that changes nothing pushes nothing.
                    if (plan.Removed.Count > 0)
                        tx.RecordGeneric(group);

                    foreach (var id in plan.Removed)
                        group.RemoveObject(id);

                    group.ExpireCaches();
                    Instances.ActiveCanvas?.Invalidate();

                    var result = new Dictionary<string, object>
                    {
                        ["success"] = true,
                        ["groupId"] = group.InstanceGuid.ToString(),
                        ["removedCount"] = plan.Removed.Count,
                        ["removedIds"] = plan.Removed.Select(id => id.ToString()).ToList()
                    };
                    if (plan.NotOnCanvas.Count > 0) result["notOnCanvas"] = plan.NotOnCanvas.Select(id => id.ToString()).ToList();
                    if (plan.NotMembers.Count > 0) result["notMembers"] = plan.NotMembers.Select(id => id.ToString()).ToList();
                    AddDuplicateNotes(result, outcomes);
                    return JsonConvert.SerializeObject(result);
                });
            });
        }

        /// <summary>Adds <c>notes</c> (<c>ids[i]: same object as entry j</c>) when a member array repeated an object.</summary>
        private static void AddDuplicateNotes(Dictionary<string, object> result, IReadOnlyList<IdOutcome> outcomes)
        {
            if (outcomes == null) return;
            var notes = IdBatch.DuplicateNotes(outcomes, "ids");
            if (notes.Count > 0) result["notes"] = notes;
        }

        private string ActionGroupList()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                return GroupListView.Reply(CanvasReader.Read(doc, CanvasDetail.Listing)).ToString(Formatting.None);
            });
        }

        private string ActionGroupRename(string id, string newName)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedGroup(_context, id, out var doc, out var group, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                string oldName = group.NickName;

                // A rename to the name it already has changes nothing, so it records no undo step,
                // as every other action does when nothing changes.
                if (group.NickName == newName && group.Name == newName)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        id = group.InstanceGuid.ToString(),
                        oldName,
                        name = group.NickName
                    });
                }

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "group_rename"), tx =>
                {
                    // A group's name is two properties (NickName and Name); the generic record
                    // archives both, where the nickname event restores only NickName.
                    tx.RecordGeneric(group);
                    group.NickName = newName;
                    group.Name = newName;
                    Instances.ActiveCanvas?.Invalidate();

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        id = group.InstanceGuid.ToString(),
                        oldName,
                        name = group.NickName
                    });
                });
            });
        }

        private string ActionGroupColor(string id, string color)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedGroup(_context, id, out var doc, out var group, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                if (!ParseHelpers.TryParseColor(color, out var groupColor))
                    return ResponseHelpers.ErrorResponse(ParseHelpers.InvalidColorError(color));

                // The colour it already has changes nothing, so it records no undo step.
                if (group.Colour.ToArgb() == groupColor.ToArgb())
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        id = group.InstanceGuid.ToString(),
                        color = ColorTranslator.ToHtml(group.Colour)
                    });
                }

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "group_color"), tx =>
                {
                    tx.RecordGeneric(group);
                    group.Colour = groupColor;
                    Instances.ActiveCanvas?.Invalidate();

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        id = group.InstanceGuid.ToString(),
                        color = ColorTranslator.ToHtml(group.Colour)
                    });
                });
            });
        }

        private string ActionGroupMove(string groupSpec, double dx, double dy)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (string.IsNullOrEmpty(groupSpec))
                    return ResponseHelpers.ErrorResponse(LookupError.Named(LookupCode.IdRequired, "Group id is required"));

                var offsetError = CanvasPosition.Refusal(("dx", dx), ("dy", dy));
                if (offsetError != null)
                    return ResponseHelpers.ErrorResponse(offsetError);

                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                // Exact name (ordinal), full GUID or 8+ hex GUID prefix; infrastructure is not found.
                var lookup = new ObjectLookup(doc);
                if (!ToolHelpers.TryGetUnprotectedGroup(lookup, groupSpec, out var targetGroup, out var groupError))
                    return ResponseHelpers.ErrorResponse(groupError);

                var memberIds = targetGroup.ObjectIDs?.ToList() ?? new List<Guid>();
                if (memberIds.Count == 0)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        groupId = targetGroup.InstanceGuid.ToString(),
                        movedCount = 0,
                        message = "Group has no members"
                    });
                }

                // Every member is looked up before the first one moves. A zero offset reports the
                // same members and bounds as any other move, without opening an edit.
                var split = GroupMove.Split(targetGroup.InstanceGuid, memberIds, memberId => doc.FindObject(memberId, true),
                    member => member.Attributes != null, member => member.NickName,
                    member => member is GH_Group nested ? nested.ObjectIDs ?? new List<Guid>() : null,
                    lookup.Infrastructure.Contains);

                string Reply()
                {
                    // A group's bounds are drawn from its members', so the inner ones are renewed too.
                    foreach (var (_, nested) in split.NestedGroups) ((GH_Group)nested).ExpireCaches();
                    foreach (var nested in split.HiddenGroups) ((GH_Group)nested).ExpireCaches();
                    targetGroup.ExpireCaches();
                    var bounds = targetGroup.Attributes?.Bounds ?? RectangleF.Empty;
                    return GroupMove.Reply(targetGroup.InstanceGuid, split, dx, dy, bounds);
                }

                // Moving nothing records no undo step.
                if ((dx == 0 && dy == 0) || split.Movable.Count == 0)
                    return Reply();

                var beyond = GroupMove.OffsetRefusal(split.Movable, member => member.Attributes.Pivot, member => member.NickName, dx, dy);
                if (beyond != null)
                    return ResponseHelpers.ErrorResponse(beyond);

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "group_move"), tx =>
                {
                    foreach (var member in split.Movable)
                    {
                        tx.RecordPivot(member);
                        var pivot = member.Attributes.Pivot;
                        member.Attributes.Pivot = new PointF(pivot.X + (float)dx, pivot.Y + (float)dy);
                        member.Attributes.ExpireLayout();
                    }

                    Instances.ActiveCanvas?.Invalidate();
                    return Reply();
                });
            });
        }

        #endregion
    }
}
