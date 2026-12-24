using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>What <c>bake</c> did about one item of a component's outputs.</summary>
    public enum BakeStep
    {
        /// <summary>Rhino added the item as a document object.</summary>
        Baked,

        /// <summary>The item is not geometry (a number, text, a vector), so there is nothing to add.</summary>
        NotGeometry,

        /// <summary>The item is geometry that is not valid, and was not added.</summary>
        Invalid,

        /// <summary>The item is valid geometry that cannot be turned into a Rhino object.</summary>
        NotConvertible,

        /// <summary>The item is valid geometry that Rhino was asked to add and refused.</summary>
        Rejected
    }

    /// <summary>
    /// What <c>bake</c> did with each item of a component's outputs: how many became Rhino objects,
    /// which items did not and why, whether the call succeeded, and the reply that says so. A caller
    /// names a component, not objects, so an item that is not baked is skipped and reported, as for the
    /// other calls that name a class of objects (<see cref="BulkOutcome"/>); the call fails only when it
    /// found items and baked none. A list with nothing in it is written as null, never left out.
    /// </summary>
    public sealed class BakeOutcome
    {
        private readonly List<string> _bakedIds = new List<string>();
        private readonly List<JObject> _skipped = new List<JObject>();
        private int _found;

        /// <summary>How many items the component's outputs held.</summary>
        public int Found => _found;

        /// <summary>How many items became Rhino objects.</summary>
        public int BakedCount => _bakedIds.Count;

        /// <summary>How many items were not baked.</summary>
        public int SkippedCount => _skipped.Count;

        /// <summary>The ids of the objects baked, in the order of the items.</summary>
        public IReadOnlyList<string> BakedIds => _bakedIds;

        /// <summary>
        /// The skipped items, at most <see cref="BulkOutcome.MaxListedSkips"/>, each
        /// <c>{output, index, type, reason}</c>; null when none was skipped.
        /// </summary>
        public JArray Skipped => _skipped.Count == 0 ? null : new JArray(_skipped.Take(BulkOutcome.MaxListedSkips));

        /// <summary>How many were skipped and why, with the cap when it was reached; null when none was skipped.</summary>
        public string Note =>
            _skipped.Count == 0
                ? null
                : BulkOutcome.CapNote($"{_skipped.Count} of {_found} items were not baked: see skipped for each one's reason",
                    _skipped.Count, "skipped");

        /// <summary>The call failed: it found items and none of them was baked.</summary>
        public bool NothingBaked => _found > 0 && _bakedIds.Count == 0;

        /// <summary>
        /// What happened to an item, from what is known of it. An item that was added is baked
        /// whatever else is true of it.
        /// </summary>
        /// <param name="isGeometry">The item is a geometric value (a circle, a curve), not a number or text.</param>
        /// <param name="isValid">The geometry reports itself valid.</param>
        /// <param name="isConvertible">The geometry has a Rhino form that could be added.</param>
        /// <param name="added">Rhino added it and returned an object id.</param>
        public static BakeStep Classify(bool isGeometry, bool isValid, bool isConvertible, bool added)
        {
            if (added) return BakeStep.Baked;
            if (!isGeometry) return BakeStep.NotGeometry;
            if (!isValid) return BakeStep.Invalid;
            return isConvertible ? BakeStep.Rejected : BakeStep.NotConvertible;
        }

        /// <summary>The sentence for a skipped item's <c>reason</c>.</summary>
        public static string Reason(BakeStep step, string detail = null)
        {
            switch (step)
            {
                case BakeStep.NotGeometry:
                    return "not geometry, so there is nothing to bake";
                case BakeStep.Invalid:
                    return string.IsNullOrWhiteSpace(detail) ? "the geometry is not valid" : $"the geometry is not valid: {detail}";
                case BakeStep.NotConvertible:
                    return "the geometry cannot be converted to a Rhino object";
                case BakeStep.Rejected:
                    return "Rhino refused to add it";
                default:
                    throw new ArgumentOutOfRangeException(nameof(step), step, "a baked item has no reason");
            }
        }

        /// <summary>Record what became of one item.</summary>
        /// <param name="output">The output the item came from, as the caller knows it.</param>
        /// <param name="index">The item's 0-based position among that output's items.</param>
        /// <param name="type">The item's type, as Grasshopper names it.</param>
        /// <param name="step">What happened.</param>
        /// <param name="objectId">The Rhino object, for a baked item.</param>
        /// <param name="detail">Why an invalid item is invalid, when the host says.</param>
        public void Record(string output, int index, string type, BakeStep step, string objectId = null, string detail = null)
        {
            _found++;
            if (step == BakeStep.Baked)
            {
                if (string.IsNullOrEmpty(objectId))
                    throw new ArgumentException("a baked item has an object id", nameof(objectId));
                _bakedIds.Add(objectId);
                return;
            }
            _skipped.Add(new JObject
            {
                ["output"] = output,
                ["index"] = index,
                ["type"] = type,
                ["reason"] = Reason(step, detail)
            });
        }

        /// <summary>
        /// The reply. <c>success</c> is false when items were found and none was baked, and then
        /// <c>error</c> says so; a call that baked some succeeds and its <c>note</c> counts the rest. A
        /// component whose outputs hold no items succeeds with <c>itemCount</c> 0 and a note saying
        /// there was nothing to bake.
        /// </summary>
        /// <param name="layer">The full path of the layer used.</param>
        public string Reply(string layer)
        {
            var reply = new JObject { ["success"] = !NothingBaked };
            if (NothingBaked)
                reply["error"] = $"Nothing was baked: none of the {_found} items could be baked (see skipped)";
            reply["bakedCount"] = _bakedIds.Count;
            reply["itemCount"] = _found;
            reply["layer"] = layer;
            reply["objectIds"] = new JArray(_bakedIds);
            reply["skipped"] = (JToken)Skipped ?? JValue.CreateNull();
            reply["note"] = _found == 0
                ? "The component's outputs hold no items, so there was nothing to bake. Check gh_inspect(action='status') for errors on the component."
                : Note;
            return JsonConvert.SerializeObject(reply);
        }
    }
}
