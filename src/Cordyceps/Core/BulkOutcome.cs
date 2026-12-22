using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>
    /// What one bulk id action calls the parts of its reply. Callers read these field names and
    /// sentences, so changing one changes the tool's contract.
    /// </summary>
    public sealed class BulkAction
    {
        private const string NoSuchObjects = "none of the given ids exist in the document";
        private const string NoSuchLights = "none of the given ids match lights in the document";
        private const string AttributesRejected = "the attribute change was rejected for every object";

        public static readonly BulkAction Select = new BulkAction(
            "selectedCount", "No objects selected", NoSuchObjects,
            "the matching objects are locked or hidden", refusedField: "notSelectable");

        public static readonly BulkAction SetLayer = new BulkAction(
            "movedCount", "No objects were moved", NoSuchObjects, AttributesRejected, detailField: "layer");

        public static readonly BulkAction SetName = new BulkAction(
            "renamedCount", "No objects were renamed", NoSuchObjects, AttributesRejected, detailField: "name");

        public static readonly BulkAction SetColor = new BulkAction(
            "coloredCount", "No objects were recolored", NoSuchObjects, AttributesRejected, detailField: "color");

        public static readonly BulkAction Hide = new BulkAction(
            "hiddenCount", "No objects were hidden", NoSuchObjects,
            "the matching objects could not be hidden (e.g. locked)", alreadyField: "alreadyHidden");

        public static readonly BulkAction Show = new BulkAction(
            "shownCount", "No objects were shown", NoSuchObjects,
            "the matching objects could not be shown", alreadyField: "alreadyVisible");

        public static readonly BulkAction Delete = new BulkAction(
            "deletedCount", "No objects were deleted", NoSuchObjects,
            "the matching objects could not be deleted (e.g. locked)");

        public static readonly BulkAction LightSet = new BulkAction(
            "modifiedCount", "No lights were modified", NoSuchLights,
            "the light table rejected every change", detailField: "modified", refusedField: "failed",
            noneApply: "none of the requested properties apply to the matching lights' types (see failed)",
            someDoNotApply: "the light table rejected some changes, and none of the requested properties apply to the other lights (see failed)");

        public static readonly BulkAction LightDelete = new BulkAction(
            "deletedCount", "No lights were deleted", NoSuchLights,
            "the light table rejected every delete");

        private BulkAction(string countField, string nothingDone, string noneExist, string otherwise,
            string detailField = null, string alreadyField = null, string refusedField = null,
            string noneApply = null, string someDoNotApply = null)
        {
            CountField = countField;
            NothingDone = nothingDone;
            NoneExist = noneExist;
            Otherwise = otherwise;
            DetailField = detailField;
            AlreadyField = alreadyField;
            RefusedField = refusedField;
            NoneApply = noneApply;
            SomeDoNotApply = someDoNotApply;
        }

        /// <summary>The field holding how many objects were acted on.</summary>
        public string CountField { get; }

        /// <summary>The opening of the error when the call achieved nothing.</summary>
        public string NothingDone { get; }

        /// <summary>The reason given when every requested id names nothing.</summary>
        public string NoneExist { get; }

        /// <summary>The reason given when nothing was done although some id does name something.</summary>
        public string Otherwise { get; }

        /// <summary>A field of the action's own, written on success only; null when it has none.</summary>
        public string DetailField { get; }

        /// <summary>The count of objects already as requested, written on success only; null when the action has none.</summary>
        public string AlreadyField { get; }

        /// <summary>The list of objects the host refused; null when the action keeps none.</summary>
        public string RefusedField { get; }

        /// <summary>
        /// The reason given when nothing was done because no requested property applies to any object
        /// found; null when the action's properties apply to every object.
        /// </summary>
        public string NoneApply { get; }

        /// <summary>The reason given when nothing was done, partly for that and partly because the host refused.</summary>
        public string SomeDoNotApply { get; }
    }

    /// <summary>
    /// The bookkeeping of one call to an action that takes a list of ids and acts on each: which
    /// ids name nothing, which objects were refused, whether the call achieved anything, and the
    /// reply that says so. A list with nothing in it is written as null, never left out.
    /// </summary>
    public sealed class BulkOutcome
    {
        private readonly BulkAction _action;
        private readonly List<string> _notFound = new List<string>();
        private readonly List<string> _refused = new List<string>();
        private int _inapplicable;

        public BulkOutcome(BulkAction action)
        {
            _action = action ?? throw new ArgumentNullException(nameof(action));
        }

        /// <summary>Record an id that names nothing in the document.</summary>
        public void Missing(Guid id) => _notFound.Add(id.ToString());

        /// <summary>Record an object the action could not act on, in an action that lists them.</summary>
        public void Refused(string entry)
        {
            if (_action.RefusedField == null)
                throw new InvalidOperationException($"'{_action.CountField}' replies list no refused objects");
            _refused.Add(entry);
        }

        /// <summary>
        /// Record an object no requested property applies to. The host was never asked to change it,
        /// so it is listed with the refused ones under its own reason.
        /// </summary>
        public void Inapplicable(Guid id)
        {
            if (_action.NoneApply == null)
                throw new InvalidOperationException($"every property of a '{_action.CountField}' action applies to every object");
            _inapplicable++;
            _refused.Add($"{id}: none of the requested properties apply to this light type");
        }

        /// <summary>
        /// The reply. The call failed when it was asked to act on something and no object was
        /// acted on or already as requested.
        /// </summary>
        /// <param name="requested">How many objects the call was asked to act on.</param>
        /// <param name="done">How many it acted on.</param>
        /// <param name="already">How many were already as requested.</param>
        /// <param name="detail">The value of <see cref="BulkAction.DetailField"/>.</param>
        public string Reply(int requested, int done, int already = 0, object detail = null)
        {
            bool failed = done == 0 && already == 0 && requested > 0;

            var reply = new JObject { ["success"] = !failed };
            if (failed)
            {
                var reason = _notFound.Count == requested ? _action.NoneExist
                    : _inapplicable == 0 ? _action.Otherwise
                    : _inapplicable == _refused.Count ? _action.NoneApply
                    : _action.SomeDoNotApply;
                reply["error"] = $"{_action.NothingDone}: {reason}";
            }
            reply[_action.CountField] = done;
            if (!failed)
            {
                if (_action.AlreadyField != null)
                    reply[_action.AlreadyField] = already > 0 ? new JValue(already) : JValue.CreateNull();
                if (_action.DetailField != null)
                    reply[_action.DetailField] = detail == null ? JValue.CreateNull() : JToken.FromObject(detail);
            }
            reply["notFound"] = ListOrNull(_notFound);
            if (_action.RefusedField != null)
                reply[_action.RefusedField] = ListOrNull(_refused);

            return JsonConvert.SerializeObject(reply);
        }

        private static JToken ListOrNull(List<string> items) =>
            items.Count > 0 ? new JArray(items) : (JToken)JValue.CreateNull();
    }
}
