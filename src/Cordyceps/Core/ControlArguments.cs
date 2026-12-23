using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>
    /// The arguments of <c>add</c> and <c>config</c> that only one kind of object uses. Which kind the
    /// call works on is known only once the object is there, so what the action declares cannot rule
    /// them out; the refusal is otherwise the one of <see cref="ActionArguments"/>.
    /// </summary>
    public static class ControlArguments
    {
        /// <summary>The slider settings a call gives, in the order the help lists them.</summary>
        public static IReadOnlyList<string> SliderSettings(double min, double max, string value, int decimals) =>
            new[]
            {
                (Name: "min", Given: !double.IsNaN(min)),
                (Name: "max", Given: !double.IsNaN(max)),
                (Name: "value", Given: !string.IsNullOrEmpty(value)),
                (Name: "decimals", Given: decimals != SliderConfig.DecimalsNotGiven)
            }.Where(s => s.Given).Select(s => s.Name).ToList();

        /// <summary>Why <c>config</c> cannot use <paramref name="items"/> on a slider, or null.</summary>
        public static JObject RefuseOnSlider(string items) =>
            string.IsNullOrEmpty(items)
                ? null
                : ActionArguments.Reply(new[] { "items" },
                    "'items' is not used on a slider; it configures a value list. A slider takes min, max, value, decimals. Nothing was changed.");

        /// <summary>Why <c>config</c> cannot use slider settings on a value list, or null.</summary>
        public static JObject RefuseOnValueList(IReadOnlyList<string> settings) =>
            settings.Count == 0
                ? null
                : ActionArguments.Reply(settings,
                    $"{NotUsed(settings)} on a value list; config takes them for a slider. A value list takes items, and action='set' chooses one of them. Nothing was changed.");

        private static string NotUsed(IReadOnlyList<string> names) =>
            $"{ActionArguments.Quoted(names)} {(names.Count == 1 ? "is" : "are")} not used";
    }
}
