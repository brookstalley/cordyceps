using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>
    /// Metadata for an action within a unified tool
    /// </summary>
    public class ActionInfo
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string[] Required { get; set; } = Array.Empty<string>();
        public string[] Optional { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Second names of arguments, each with the argument it stands for. Either satisfies a
        /// required argument; the second name itself is listed in <see cref="Optional"/>.
        /// </summary>
        public Dictionary<string, string> Aliases { get; set; } = new Dictionary<string, string>();

        /// <summary>When an argument the action takes is not used, and so is refused.</summary>
        public UnusedWhen[] NotUsed { get; set; } = Array.Empty<UnusedWhen>();

        public string Example { get; set; }
        public string[] Tips { get; set; } = Array.Empty<string>();
    }

    /// <summary>
    /// Metadata for a unified tool
    /// </summary>
    public class UnifiedToolInfo
    {
        public string ToolName { get; set; }
        public string Description { get; set; }
        public Dictionary<string, ActionInfo> Actions { get; set; } = new Dictionary<string, ActionInfo>();
        public string[] Notes { get; set; } = Array.Empty<string>();

        /// <summary>By argument, a sentence for the refusal of a call that gives it to an action that does not take it.</summary>
        public Dictionary<string, string> ArgumentHints { get; set; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// Helper methods for unified tool pattern
    /// </summary>
    public static class UnifiedToolHelpers
    {
        /// <summary>
        /// Generate help response for a unified tool
        /// </summary>
        public static string GenerateHelp(UnifiedToolInfo toolInfo)
        {
            var actions = new Dictionary<string, object>();
            foreach (var kvp in toolInfo.Actions)
            {
                var actionObj = new Dictionary<string, object>
                {
                    ["description"] = kvp.Value.Description
                };

                if (kvp.Value.Required.Length > 0)
                    actionObj["required"] = kvp.Value.Required;

                if (kvp.Value.Optional.Length > 0)
                    actionObj["optional"] = kvp.Value.Optional;

                var conditions = kvp.Value.Aliases.Select(a => $"{a.Key}: another name for {a.Value}")
                    .Concat(kvp.Value.NotUsed.Select(r => r.ToString())).ToArray();
                if (conditions.Length > 0)
                    actionObj["conditions"] = conditions;

                if (!string.IsNullOrEmpty(kvp.Value.Example))
                    actionObj["example"] = kvp.Value.Example;

                if (kvp.Value.Tips.Length > 0)
                    actionObj["tips"] = kvp.Value.Tips;

                actions[kvp.Key] = actionObj;
            }

            var result = new Dictionary<string, object>
            {
                ["tool"] = toolInfo.ToolName,
                ["description"] = toolInfo.Description,
                ["actions"] = actions
            };

            if (toolInfo.Notes.Length > 0)
                result["notes"] = toolInfo.Notes;

            return JsonConvert.SerializeObject(result, Formatting.None);
        }

        /// <summary>
        /// Check a call's arguments against what its action declares: every required one is given, and
        /// every one given is used (<see cref="ActionArguments"/>).
        /// Returns null if valid, or an error response string if invalid.
        /// </summary>
        public static string ValidateAction(
            UnifiedToolInfo toolInfo,
            string action,
            Dictionary<string, object> providedParams)
        {
            if (string.IsNullOrEmpty(action))
            {
                return JsonConvert.SerializeObject(new
                {
                    success = false,
                    error = "Missing required parameter: action",
                    availableActions = toolInfo.Actions.Keys.ToArray(),
                    hint = $"Use action='help' to see all {toolInfo.ToolName} actions"
                });
            }

            // Case-insensitive like the dispatch (which lowercases): try the exact key first,
            // then the lowercased form, so "Add"/"ADD" validate the same action they dispatch to.
            if (!toolInfo.Actions.TryGetValue(action, out var actionInfo) &&
                !toolInfo.Actions.TryGetValue(action.ToLowerInvariant(), out actionInfo))
            {
                return JsonConvert.SerializeObject(new
                {
                    success = false,
                    error = $"Unknown action: '{action}'",
                    availableActions = toolInfo.Actions.Keys.ToArray(),
                    hint = $"Use action='help' to see all {toolInfo.ToolName} actions"
                });
            }

            // Check required parameters
            var missing = actionInfo.Required
                .Where(p => !Provides(providedParams, p) && !actionInfo.Aliases.Any(a => a.Value == p && Provides(providedParams, a.Key)))
                .ToArray();

            var refusal = ActionArguments.Refusal(actionInfo, new GivenArguments(providedParams), toolInfo.ArgumentHints, out var unused);
            if (missing.Length == 0 && refusal == null)
                return null; // Valid

            var absent = missing.Length == 0 ? null : $"Missing required params for '{action}': {string.Join(", ", missing)}";
            var result = refusal == null
                ? new JObject { ["success"] = false, ["error"] = absent }
                : ActionArguments.Reply(unused, $"{(absent == null ? "" : absent + ". ")}{refusal} Nothing was run.");

            result["required"] = new JArray(actionInfo.Required);
            if (actionInfo.Optional.Length > 0)
                result["optional"] = new JArray(actionInfo.Optional);
            if (!string.IsNullOrEmpty(actionInfo.Example))
                result["example"] = actionInfo.Example;
            return result.ToString(Formatting.None);
        }

        private static bool Provides(Dictionary<string, object> parameters, string name) =>
            parameters.TryGetValue(name, out var value) && value != null;

        /// <summary>
        /// Parse params from the raw parameter dictionary, handling type conversions
        /// </summary>
        public static T GetParam<T>(Dictionary<string, object> parameters, string name, T defaultValue = default)
        {
            if (!parameters.TryGetValue(name, out var value) || value == null)
                return defaultValue;

            try
            {
                // Handle direct type match
                if (value is T typed)
                    return typed;

                // Handle numeric conversions
                if (typeof(T) == typeof(double) && value is IConvertible)
                    return (T)(object)Convert.ToDouble(value);

                if (typeof(T) == typeof(int) && value is IConvertible)
                    return (T)(object)Convert.ToInt32(value);

                if (typeof(T) == typeof(bool))
                {
                    if (value is bool b)
                        return (T)(object)b;
                    if (value is string s)
                        return (T)(object)(s.ToLower() == "true" || s == "1");
                }

                if (typeof(T) == typeof(string))
                    return (T)(object)value.ToString();

                // For complex types, try JSON conversion
                var json = JsonConvert.SerializeObject(value);
                return JsonConvert.DeserializeObject<T>(json);
            }
            catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or JsonException)
            {
                // Expected when the supplied value can't be coerced to T (bad string, wrong shape,
                // out-of-range); fall back to the default. Unexpected exceptions propagate.
                return defaultValue;
            }
        }

        /// <summary>
        /// The arguments a call gave, for <see cref="ValidateAction"/>, each under its own name. A null
        /// value is an argument that was not given; <see cref="Given(double)"/> and its overloads make
        /// one of an argument that holds its default.
        /// </summary>
        public static Dictionary<string, object> BuildParams(params (string name, object value)[] pairs)
        {
            var dict = new Dictionary<string, object>();
            foreach (var (name, value) in pairs)
            {
                if (value != null)
                    dict[name] = value;
            }
            return dict;
        }

        // A tool method cannot tell an argument left out from one sent with its default, so neither
        // counts as given: the call would do the same without it. A boolean or a word with a default
        // arrives as text, where the two could be told apart, but the same is true of it. An argument
        // whose absence means "leave this as it is" has no default, so it is given whenever it is sent.

        /// <summary>A number with no default: null when it was left out.</summary>
        public static object Given(double value) => double.IsNaN(value) ? null : (object)value;

        /// <summary>A number, or null when it is its default.</summary>
        public static object Given(double value, double whenOmitted) => value.Equals(whenOmitted) ? null : (object)value;

        /// <summary>A whole number, or null when it is its default.</summary>
        public static object Given(int value, int whenOmitted) => value == whenOmitted ? null : (object)value;

        /// <summary>A boolean, or null when it is its default.</summary>
        public static object Given(bool value, bool whenOmitted) => value == whenOmitted ? null : (object)value;

        /// <summary>Text, or null when it is its default, ignoring case and surrounding spaces.</summary>
        public static object Given(string value, string whenOmitted) =>
            string.Equals(value?.Trim(), whenOmitted, StringComparison.OrdinalIgnoreCase) ? null : value;

        /// <summary>
        /// The text of a boolean with a default, or null when it says the default. Text that is no
        /// boolean is given, and refused where it is read.
        /// </summary>
        public static object GivenFlag(string value, bool whenOmitted) =>
            BoolArguments.TryParse(value, out var flag) && flag == whenOmitted ? null : value;

        /// <summary>
        /// The value of an argument with a second name: the first that is not empty, because empty text
        /// means "not given" and must not hide what the other name holds.
        /// </summary>
        public static string FirstGiven(string value, string alias) => !string.IsNullOrEmpty(value) ? value : alias ?? value;
    }
}
