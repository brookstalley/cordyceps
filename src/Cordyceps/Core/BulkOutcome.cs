using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>What one bulk action did about one object.</summary>
    public enum BulkStep
    {
        /// <summary>The host made the change.</summary>
        Done,

        /// <summary>The object was already as requested, so nothing was asked of the host.</summary>
        Already,

        /// <summary>The id names nothing in the document that the action works on.</summary>
        Missing,

        /// <summary>The host was asked to change the object and refused.</summary>
        Refused,

        /// <summary>None of the requested properties apply to the object, so the host was not asked.</summary>
        Inapplicable
    }

    /// <summary>
    /// What one bulk action calls the parts of its reply. Callers read these field names and
    /// sentences, so changing one changes the tool's contract.
    /// </summary>
    public sealed class BulkAction
    {
        private const string NoSuchObjects = "none of the given ids exist in the document";
        private const string NoSuchLights = "none of the given ids match lights in the document";
        private const string RhinoRefused = "Rhino refused the change";
        private const string SomeDoNotExist = "{0} of {1} do not exist in the document";
        private const string SomeAreNoLight = "{0} of {1} match no light in the document";
        private const string AttributesRejected = "the attribute change was rejected for every object";

        public static readonly BulkAction Select = new BulkAction(
            "selectedCount", "No objects selected", "Not every object was selected", NoSuchObjects,
            "the matching objects are locked or hidden", refusedField: "notSelectable",
            refusedReason: null, partlyRefused: "{0} of {1} are locked or hidden");

        /// <summary><c>select</c> by type or layer: the caller names a filter, not objects.</summary>
        public static readonly BulkAction SelectMatching = new BulkAction(
            "selectedCount", refusedField: "notSelectable", refusedReason: null,
            skippedNote: "{0} of {1} matching objects were skipped: they are locked or hidden",
            listsNotFound: true);

        public static readonly BulkAction SetLayer = new BulkAction(
            "movedCount", "No objects were moved", "Not every object was moved", NoSuchObjects,
            AttributesRejected, detailField: "layer");

        public static readonly BulkAction SetName = new BulkAction(
            "renamedCount", "No objects were renamed", "Not every object was renamed", NoSuchObjects,
            AttributesRejected, detailField: "name");

        public static readonly BulkAction SetColor = new BulkAction(
            "coloredCount", "No objects were recolored", "Not every object was recolored", NoSuchObjects,
            AttributesRejected, detailField: "color");

        public static readonly BulkAction Hide = new BulkAction(
            "hiddenCount", "No objects were hidden", "Not every object was hidden", NoSuchObjects,
            "the matching objects could not be hidden (e.g. locked)", alreadyField: "alreadyHidden");

        /// <summary><c>hide selected=true</c>: the caller names the selection, not objects.</summary>
        public static readonly BulkAction HideSelected = new BulkAction(
            "hiddenCount", refusedField: "skipped", refusedReason: RhinoRefused,
            skippedNote: "{0} of {1} selected objects were skipped: Rhino refused to hide them (e.g. locked)",
            listsNotFound: false);

        public static readonly BulkAction Show = new BulkAction(
            "shownCount", "No objects were shown", "Not every object was shown", NoSuchObjects,
            "the matching objects could not be shown", alreadyField: "alreadyVisible");

        /// <summary><c>show all=true</c>: the caller names every hidden object, not particular ones.</summary>
        public static readonly BulkAction ShowAll = new BulkAction(
            "shownCount", refusedField: "skipped", refusedReason: RhinoRefused,
            skippedNote: "{0} of {1} hidden objects were skipped: Rhino refused to show them",
            listsNotFound: false);

        public static readonly BulkAction Delete = new BulkAction(
            "deletedCount", "No objects were deleted", "Not every object was deleted", NoSuchObjects,
            "the matching objects could not be deleted (e.g. locked)");

        public static readonly BulkAction LightSet = new BulkAction(
            "modifiedCount", "No lights were modified", "Not every light was modified", NoSuchLights,
            "the light table rejected every change", detailField: "modified", partlyMissing: SomeAreNoLight,
            noneApply: "none of the requested properties apply to the matching lights' types (see failed)",
            someDoNotApply: "the light table rejected some changes, and none of the requested properties apply to the other lights (see failed)");

        public static readonly BulkAction LightDelete = new BulkAction(
            "deletedCount", "No lights were deleted", "Not every light was deleted", NoSuchLights,
            "the light table rejected every delete", partlyMissing: SomeAreNoLight);

        public static readonly BulkAction MaterialApply = new BulkAction(
            "succeeded", "The material was applied to no object", "The material was not applied to every object",
            NoSuchObjects, AttributesRejected, detailField: "material", totalField: "total");

        /// <summary><c>bbox</c>: nothing is changed; an object is "refused" when it has no box to measure.</summary>
        public static readonly BulkAction Bbox = new BulkAction(
            "objectCount", "No objects were measured", "Not every object was measured", NoSuchObjects,
            "the matching objects have no valid bounding box", refusedReason: "no valid bounding box",
            partlyRefused: "{0} of {1} have no valid bounding box");

        /// <summary><c>zoom</c> given ids: an object is "refused" when it has no box to fit the view to.</summary>
        public static readonly BulkAction Zoom = new BulkAction(
            "objectCount", "The view was not changed", "The view was not fitted to every object", NoSuchObjects,
            "the matching objects have no valid bounding box", refusedReason: "no valid bounding box",
            partlyRefused: "{0} of {1} have no valid bounding box");

        /// <summary>
        /// The objects on a layer <c>layer_delete deleteObjects=true</c> removes: the caller names the
        /// layer. <see cref="LayerReplies.WhyNotDeletable"/> has already refused the call for an object
        /// Rhino was sure to keep, so one skipped here is a surprise.
        /// </summary>
        public static readonly BulkAction LayerObjectsDelete = new BulkAction(
            "objectsDeleted", refusedField: "skipped", refusedReason: null,
            skippedNote: "Rhino refused to delete {0} of {1} objects on the layer; skipped says where each is now",
            listsNotFound: false);

        /// <summary>The objects <c>layer_delete</c> moves off the layer first: the caller names the layer.</summary>
        public static readonly BulkAction LayerObjectsMove = new BulkAction(
            "objectsMoved", refusedField: "skipped", refusedReason: null,
            skippedNote: "Rhino refused to move {0} of {1} objects on the layer; skipped says where each is now",
            listsNotFound: false);

        /// <summary>The old pictures <c>place_image replace=true</c> removes: the caller names them by name, not id.</summary>
        public static readonly BulkAction ReplacePictures = new BulkAction(
            "replaced", refusedField: "notReplaced", refusedReason: null,
            skippedNote: "{0} of {1} earlier objects with this name were not replaced and are still there: "
                + "Rhino refused, as it does for objects that are locked, hidden, or on a locked or hidden layer",
            listsNotFound: false);

        private BulkAction(string countField, string nothingDone, string notAllDone, string noneExist,
            string otherwise, string detailField = null, string alreadyField = null,
            string refusedField = "failed", string refusedReason = RhinoRefused,
            string partlyRefused = RhinoRefused + " for {0} of {1}",
            string noneApply = null, string someDoNotApply = null,
            string partlyMissing = SomeDoNotExist, string totalField = null)
        {
            CountField = countField;
            NothingDone = nothingDone;
            NotAllDone = notAllDone;
            NoneExist = noneExist;
            Otherwise = otherwise;
            DetailField = detailField;
            AlreadyField = alreadyField;
            RefusedField = refusedField;
            RefusedReason = refusedReason;
            PartlyRefused = partlyRefused;
            ListsNotFound = true;
            NoneApply = noneApply;
            SomeDoNotApply = someDoNotApply;
            PartlyMissing = partlyMissing;
            TotalField = totalField;
        }

        /// <summary>
        /// An action whose caller names a filter or a class of objects. An object the host refuses
        /// is not one the caller named, so it is skipped and reported, and never fails the call.
        /// </summary>
        private BulkAction(string countField, string refusedField, string refusedReason,
            string skippedNote, bool listsNotFound)
        {
            CountField = countField;
            RefusedField = refusedField;
            RefusedReason = refusedReason;
            SkippedNote = skippedNote;
            ListsNotFound = listsNotFound;
        }

        /// <summary>The field holding how many objects were acted on.</summary>
        public string CountField { get; }

        /// <summary>The field holding how many distinct ids were given; null when the action has none.</summary>
        public string TotalField { get; }

        /// <summary>The opening of the error when the call achieved nothing.</summary>
        public string NothingDone { get; }

        /// <summary>The opening of the error when the call achieved something and some object still failed.</summary>
        public string NotAllDone { get; }

        /// <summary>The reason given when every requested id names nothing.</summary>
        public string NoneExist { get; }

        /// <summary>The reason given when nothing was done although some id does name something.</summary>
        public string Otherwise { get; }

        /// <summary>A field of the action's own, written when something was done; null when it has none.</summary>
        public string DetailField { get; }

        /// <summary>The count of objects already as requested; null when the action has none.</summary>
        public string AlreadyField { get; }

        /// <summary>The list of objects that exist and were not changed.</summary>
        public string RefusedField { get; }

        /// <summary>What follows the id of a refused object; null when the field name says it all.</summary>
        public string RefusedReason { get; }

        /// <summary>The reason given when some objects were refused: {0} refused of {1} requested.</summary>
        public string PartlyRefused { get; }

        /// <summary>The reason given when some ids name nothing the action works on: {0} missing of {1} requested.</summary>
        public string PartlyMissing { get; }

        /// <summary>
        /// The <c>note</c> of an action whose caller names a filter or a class: {0} skipped of {1}
        /// matched. Null when the caller names ids, where a refused object fails the call instead.
        /// </summary>
        public string SkippedNote { get; }

        /// <summary>Whether the reply has a <c>notFound</c> list.</summary>
        public bool ListsNotFound { get; }

        /// <summary>
        /// The reason given when nothing was done because no requested property applies to any object
        /// found; null when the action's properties apply to every object.
        /// </summary>
        public string NoneApply { get; }

        /// <summary>The reason given when nothing was done, partly for that and partly because the host refused.</summary>
        public string SomeDoNotApply { get; }
    }

    /// <summary>
    /// The bookkeeping of one call to an action that acts on each of a set of objects: which ids
    /// name nothing, which objects were not changed and why, whether the call succeeded, and the
    /// reply that says so. A list with nothing in it is written as null, never left out.
    /// </summary>
    public sealed class BulkOutcome
    {
        /// <summary>
        /// How many skipped ids a filter or class call lists. Such a call can match a whole document,
        /// and its <c>note</c> has the full count. Ids the caller named are always all listed.
        /// </summary>
        public const int MaxListedSkips = 50;

        private readonly BulkAction _action;
        private readonly HashSet<Guid> _requested = new HashSet<Guid>();
        private readonly List<string> _notFound = new List<string>();
        private readonly List<string> _failed = new List<string>();
        private readonly List<Guid> _refused = new List<Guid>();
        private int _done;
        private int _already;
        private int _inapplicable;

        public BulkOutcome(BulkAction action)
        {
            _action = action ?? throw new ArgumentNullException(nameof(action));
        }

        /// <summary>Whether the host changed any object.</summary>
        public bool ChangedAny => _done > 0;

        /// <summary>How many objects the host changed.</summary>
        public int DoneCount => _done;

        /// <summary>
        /// The ids a filter or class call skipped, at most <see cref="MaxListedSkips"/>; null when it
        /// skipped none. With <see cref="Note"/>, for an action whose reply is more than this one.
        /// </summary>
        public IReadOnlyList<string> Skipped =>
            _failed.Count > 0 ? _failed.Take(MaxListedSkips).ToList() : null;

        /// <summary>The objects the host refused to change, all of them, in the order they were tried.</summary>
        public IReadOnlyList<Guid> Refused => _refused;

        /// <summary>
        /// How many objects a filter or class call skipped, and why; null when it skipped none or
        /// when the caller named ids.
        /// </summary>
        public string Note => _failed.Count > 0 && _action.SkippedNote != null ? SkippedNote() : null;

        /// <summary>The step for a change the host was asked to make and answered.</summary>
        public static BulkStep Changed(bool accepted) => accepted ? BulkStep.Done : BulkStep.Refused;

        /// <summary>
        /// Act once on each distinct id, in order, and record what happened. A repeated id is not
        /// acted on again: the second attempt would read as a refusal or a second success.
        /// </summary>
        public void Apply(IEnumerable<Guid> ids, Func<Guid, BulkStep> act)
        {
            if (ids == null) throw new ArgumentNullException(nameof(ids));
            if (act == null) throw new ArgumentNullException(nameof(act));
            foreach (var id in ids)
            {
                if (_requested.Add(id))
                    Record(id, act(id));
            }
        }

        private void Record(Guid id, BulkStep step)
        {
            switch (step)
            {
                case BulkStep.Done:
                    _done++;
                    break;
                case BulkStep.Already when _action.AlreadyField != null:
                    _already++;
                    break;
                case BulkStep.Missing when _action.ListsNotFound:
                    _notFound.Add(id.ToString());
                    break;
                case BulkStep.Refused:
                    _refused.Add(id);
                    _failed.Add(_action.RefusedReason == null ? id.ToString() : $"{id}: {_action.RefusedReason}");
                    break;
                case BulkStep.Inapplicable when _action.NoneApply != null:
                    _inapplicable++;
                    _failed.Add($"{id}: none of the requested properties apply to this light type");
                    break;
                default:
                    throw new InvalidOperationException($"a '{_action.CountField}' reply cannot report {step}");
            }
        }

        /// <summary>
        /// The reply. A call given ids failed when any of them names nothing or names an object
        /// that was not changed as asked; a partly failed call still says what it did. A call given a filter or a class
        /// succeeds, and its <c>note</c> says how many matches were skipped and why.
        /// </summary>
        /// <param name="detail">The value of <see cref="BulkAction.DetailField"/>.</param>
        /// <param name="result">
        /// An object whose properties become fields of the reply when something was done, for an action
        /// that answers with more than one value.
        /// </param>
        public string Reply(object detail = null, object result = null)
        {
            bool byIds = _action.SkippedNote == null;
            bool nothing = byIds && _done == 0 && _already == 0 && _requested.Count > 0;
            bool success = !byIds || (_failed.Count == 0 && _notFound.Count == 0);

            var reply = new JObject { ["success"] = success };
            if (!success)
                reply["error"] = nothing
                    ? $"{_action.NothingDone}: {WhyNothing()}"
                    : $"{_action.NotAllDone}: {WhyNotAll()}";
            if (_action.TotalField != null)
                reply[_action.TotalField] = _requested.Count;
            reply[_action.CountField] = _done;
            if (!nothing)
            {
                if (_action.AlreadyField != null)
                    reply[_action.AlreadyField] = _already > 0 ? new JValue(_already) : JValue.CreateNull();
                if (_action.DetailField != null)
                    reply[_action.DetailField] = detail == null ? JValue.CreateNull() : JToken.FromObject(detail);
                if (result != null)
                    reply.Merge(JObject.FromObject(result));
            }
            if (_action.ListsNotFound)
                reply["notFound"] = ListOrNull(_notFound);
            if (byIds)
            {
                reply[_action.RefusedField] = ListOrNull(_failed);
            }
            else
            {
                reply[_action.RefusedField] = ListOrNull(Skipped);
                reply["note"] = Note;
            }

            return JsonConvert.SerializeObject(reply);
        }

        private string WhyNothing()
        {
            if (_notFound.Count == _requested.Count) return _action.NoneExist;
            if (_inapplicable == 0) return _action.Otherwise;
            return _inapplicable == _failed.Count ? _action.NoneApply : _action.SomeDoNotApply;
        }

        private string SkippedNote() =>
            CapNote(string.Format(_action.SkippedNote, _failed.Count, _requested.Count), _failed.Count, _action.RefusedField);

        /// <summary>
        /// A skip note's ending: when more than <see cref="MaxListedSkips"/> were skipped, says that
        /// only the first are listed in <paramref name="listField"/>. One wording for every reply that
        /// caps a skip list.
        /// </summary>
        public static string CapNote(string note, int skippedCount, string listField) =>
            skippedCount > MaxListedSkips
                ? $"{note} (the first {MaxListedSkips} are listed in {listField})"
                : note;

        private string WhyNotAll()
        {
            var reasons = new List<string>();
            if (_failed.Count > 0)
                reasons.Add($"{WhyUnchanged()} (see {_action.RefusedField})");
            if (_notFound.Count > 0)
                reasons.Add($"{string.Format(_action.PartlyMissing, _notFound.Count, _requested.Count)} (see notFound)");
            return string.Join("; ", reasons);
        }

        private string WhyUnchanged()
        {
            if (_inapplicable == 0)
                return string.Format(_action.PartlyRefused, _failed.Count, _requested.Count);
            return _inapplicable == _failed.Count
                ? $"none of the requested properties apply to {_inapplicable} of {_requested.Count}"
                : $"{_failed.Count} of {_requested.Count} were not changed";
        }

        private static JToken ListOrNull(IReadOnlyList<string> items) =>
            items?.Count > 0 ? new JArray(items) : (JToken)JValue.CreateNull();
    }
}
