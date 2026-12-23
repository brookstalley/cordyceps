// The idea of a checked, all-or-nothing list of edits with refs is adapted from Hyperceps
// (https://github.com/yang-yibinn/hyperceps) by Yibin Yang, MIT License (gh_batch).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Batch
{
    /// <summary>The edits a batch can hold. Each is one single action, done by that action's own code.</summary>
    public enum BatchStepKind
    {
        /// <summary><c>gh_canvas(action='add')</c></summary>
        Add,

        /// <summary><c>gh_canvas(action='set')</c></summary>
        Set,

        /// <summary><c>gh_wire(action='connect')</c></summary>
        Connect,

        /// <summary><c>gh_canvas(action='move')</c></summary>
        Move,

        /// <summary><c>gh_canvas(action='group_create')</c></summary>
        GroupCreate
    }

    /// <summary>
    /// One step as the caller wrote it, its arguments converted as a call's own would be. An argument
    /// that was not given has the value the single action gives it: null, NaN, or -1 for
    /// <see cref="Decimals"/>.
    /// </summary>
    public sealed class BatchStep
    {
        internal BatchStep(int index) { Index = index; }

        /// <summary>The step's 0-based position in the list.</summary>
        public int Index { get; }

        /// <summary>The step's action, spelled as the help spells it; the caller's own text when it is none of them.</summary>
        public string Action { get; internal set; }

        public BatchStepKind Kind { get; internal set; }

        /// <summary>What later steps call the object this one creates; null when the caller gave no usable one.</summary>
        public string Ref { get; internal set; }

        /// <summary>The ref as the caller wrote it, usable or not: what later steps may use.</summary>
        internal string WrittenRef { get; set; }

        public string Type { get; internal set; }
        public double X { get; internal set; } = double.NaN;
        public double Y { get; internal set; } = double.NaN;
        public string Nickname { get; internal set; }
        public double Min { get; internal set; } = double.NaN;
        public double Max { get; internal set; } = double.NaN;
        public string Value { get; internal set; }
        public int Decimals { get; internal set; } = -1;
        public string Id { get; internal set; }
        public string From { get; internal set; }
        public string To { get; internal set; }
        public string Name { get; internal set; }
        public string Color { get; internal set; }

        /// <summary>A group's members as the caller named them; null when none were given.</summary>
        public IReadOnlyList<string> Ids { get; internal set; }

        /// <summary>What is wrong with the step before the canvas is looked at. A step with any is refused.</summary>
        public IReadOnlyList<BatchFault> Faults => _faults;

        private readonly List<BatchFault> _faults = new List<BatchFault>();

        internal void Refuse(string argument, string message) => _faults.Add(BatchFault.Of(argument, message));

        internal void Refuse(string argument, JObject reply) => _faults.Add(BatchFault.From(argument, reply));

        /// <summary>
        /// Every existing object the step names, with the argument that names it. For an address this
        /// is each text it may be naming (<see cref="BatchAddress.ObjectTexts"/>), beside the whole
        /// address; anywhere else the two are the same.
        /// </summary>
        public IEnumerable<(string Argument, string Text, string Whole)> ObjectTexts()
        {
            switch (Kind)
            {
                case BatchStepKind.Set:
                case BatchStepKind.Move:
                    return new[] { ("id", Id, Id) };
                case BatchStepKind.Connect:
                    return BatchAddress.ObjectTexts(From).Select(t => ("from", t, From))
                        .Concat(BatchAddress.ObjectTexts(To).Select(t => ("to", t, To)));
                case BatchStepKind.GroupCreate:
                    return (Ids ?? Array.Empty<string>()).Select(t => ("ids", t, t));
                default:
                    return Enumerable.Empty<(string, string, string)>();
            }
        }
    }

    /// <summary>
    /// Reads the <c>steps</c> of a batch. Everything that is wrong with the list by itself is found
    /// here: a list that is no list, or is too long, fails the call; a fault in one step is kept on
    /// that step, and the rest are still read, so one reply can name faults in several.
    /// <para>A step's arguments are converted by <see cref="JsonTypeConverter"/>, which converts the
    /// arguments of a call, so <c>"value": 1.50</c> means here what it means there.</para>
    /// </summary>
    public static class BatchRequest
    {
        public const int MaxSteps = 200;

        /// <summary>The most characters of <c>steps</c>, checked before any of it is read.</summary>
        public const int MaxCharacters = 200_000;

        /// <summary>The most <c>ids</c> one <c>group_create</c> step may list.</summary>
        public const int MaxGroupIds = 200;

        public const int MaxRefLength = 64;

        public const string Shape =
            "[{\"action\": \"add\", \"type\": \"Number Slider\", \"x\": 0, \"y\": 0, \"ref\": \"w\"}, "
            + "{\"action\": \"connect\", \"from\": \"w\", \"to\": \"OBJECT.PORT\"}, ...]";

        private sealed class Form
        {
            public readonly BatchStepKind Kind;
            public readonly ActionInfo Info;

            public Form(BatchStepKind kind, string action, string[] required, params string[] optional)
            {
                Kind = kind;
                Info = new ActionInfo { Name = action, Required = required, Optional = optional };
            }

            public string Action => Info.Name;
            public IEnumerable<string> All => new[] { "action" }.Concat(Info.Required).Concat(Info.Optional);
        }

        private static readonly Form[] Forms =
        {
            new Form(BatchStepKind.Add, "add", new[] { "type", "x", "y" }, "nickname", "min", "max", "value", "decimals", "ref"),
            new Form(BatchStepKind.Set, "set", new[] { "id", "value" }),
            new Form(BatchStepKind.Connect, "connect", new[] { "from", "to" }),
            new Form(BatchStepKind.Move, "move", new[] { "id", "x", "y" }),
            new Form(BatchStepKind.GroupCreate, "group_create", new[] { "name" }, "ids", "color", "ref"),
        };

        /// <summary>The step actions, in the order the help lists them.</summary>
        public static IReadOnlyList<string> Actions { get; } = Forms.Select(f => f.Action).ToList();

        /// <summary>
        /// Every argument of <c>gh_canvas</c>, <c>action</c> left out, as its method declares them
        /// (a guard test holds the two equal). A step names one of these, or one a step takes, or none.
        /// </summary>
        public static IReadOnlyCollection<string> ToolArguments { get; } = new HashSet<string>(StringComparer.Ordinal)
        {
            "type", "x", "y", "id", "ids", "moves", "nickname", "query", "category", "typeFilter", "group", "limit",
            "exact", "value", "layer", "name", "padding", "centerX", "centerY", "zoom", "min", "max", "decimals",
            "items", "enabled", "color", "dx", "dy", "side", "operation", "count", "index", "param", "mapping",
            "simplify", "reverse", "expression", "depth", "steps", "timeout"
        };

        private static readonly HashSet<string> KnownArguments =
            new HashSet<string>(ToolArguments.Concat(Forms.SelectMany(f => f.All)), StringComparer.Ordinal);

        /// <summary>What each kind of step takes, <c>action</c> itself left out.</summary>
        public static IReadOnlyList<ActionInfo> StepArguments { get; } = Forms.Select(f => f.Info).ToList();

        /// <summary>
        /// Read <paramref name="json"/>. False with <paramref name="error"/> when it is not a list of
        /// steps at all, or breaks a limit; true otherwise, although steps in it may be refused.
        /// </summary>
        public static bool TryParse(string json, out IReadOnlyList<BatchStep> steps, out string error)
        {
            steps = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = $"'steps' is empty. It must be a JSON array of steps: {Shape}";
                return false;
            }
            if (json.Length > MaxCharacters)
            {
                error = $"'steps' is {N(json.Length)} characters long; a batch takes at most {N(MaxCharacters)}. Nothing was read or changed. Send it as several batches.";
                return false;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                error = $"'steps' is not valid JSON: {ex.Message}";
                return false;
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Array)
                {
                    error = $"'steps' must be a JSON array of steps, not {KindName(root)}: {Shape}";
                    return false;
                }
                int count = root.GetArrayLength();
                if (count == 0)
                {
                    error = $"'steps' has no steps in it. It must be a JSON array of at least one step: {Shape}";
                    return false;
                }
                if (count > MaxSteps)
                {
                    error = $"'steps' has {N(count)} steps; a batch takes at most {N(MaxSteps)}. Nothing was read or changed. Send it as several batches.";
                    return false;
                }

                var read = new List<BatchStep>(count);
                foreach (var element in root.EnumerateArray())
                    read.Add(ReadStep(read.Count, element));
                RefuseRepeatedRefs(read);
                steps = read;
                return true;
            }
        }

        private static BatchStep ReadStep(int index, JsonElement element)
        {
            var step = new BatchStep(index);
            if (element.ValueKind != JsonValueKind.Object)
            {
                step.Refuse(null, $"steps[{N(index)}] must be an object with an 'action', not {KindName(element)}.");
                return step;
            }

            // An explicit null is an argument left out, as it is for a call's own arguments.
            var given = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            var repeated = new List<string>();
            foreach (var property in element.EnumerateObject())
            {
                if (given.ContainsKey(property.Name)) repeated.Add(property.Name);
                given[property.Name] = property.Value;
            }
            foreach (var name in repeated.Distinct())
                step.Refuse(name, $"'{name}' is given more than once.");

            var action = Text(step, given, "action");
            var form = Forms.FirstOrDefault(f => string.Equals(f.Action, action, StringComparison.OrdinalIgnoreCase));
            step.Action = form?.Action ?? action;
            if (form == null)
            {
                if (step.Faults.All(f => f.Argument != "action"))
                    step.Refuse("action", ActionError(action));
                // Later steps may use this one's object, by either name, and are then not blamed for its
                // absence. A ref is always the name of a new object; a nickname can be one the canvas has.
                if (given.ContainsKey("ref")) step.Ref = ReadRef(step, given);
                if (MeantToCreate(action, given)) step.Nickname = Text(step, given, "nickname");
                return step;
            }

            step.Kind = form.Kind;
            // A name that is no argument of gh_canvas or of any step is refused whatever its value, and
            // with no code, as the single call refuses it: following unused_argument's advice to drop
            // it would lose what a misspelt name was meant to set. A real argument that this step does
            // not take is refused only when it gives something, with unused_argument.
            var notTaken = ActionArguments.NotTaken(form.Info, Arguments(given));
            foreach (var name in given.Keys.Where(k => !form.All.Contains(k, StringComparer.Ordinal)))
            {
                if (!KnownArguments.Contains(name))
                    step.Refuse(name, UnknownArgument(form, name));
                else if (notTaken.Contains(name))
                    step.Refuse(name, ActionArguments.Reply(new[] { name }, UnknownArgument(form, name)));
            }

            step.Type = Text(step, given, "type", form);
            step.X = Coordinate(step, given, "x", form);
            step.Y = Coordinate(step, given, "y", form);
            step.Nickname = Text(step, given, "nickname", form);
            step.Min = Number(step, given, "min", form);
            step.Max = Number(step, given, "max", form);
            step.Value = Text(step, given, "value", form);
            step.Decimals = Whole(step, given, "decimals", form, -1);
            step.Id = Text(step, given, "id", form);
            step.From = Text(step, given, "from", form);
            step.To = Text(step, given, "to", form);
            step.Name = Text(step, given, "name", form);
            step.Color = Text(step, given, "color", form);
            if (Has(given, "ids", form)) step.Ids = ReadIds(step, given["ids"]);
            if (Has(given, "ref", form)) step.Ref = ReadRef(step, given);

            foreach (var name in form.Info.Required.Where(r => !Has(given, r, form)))
                step.Refuse(name, $"'{form.Action}' needs '{name}' (it takes {ActionArguments.Taken(form.Info)}).");
            return step;
        }

        /// <summary>
        /// Whether a step whose action is not a batch step was to create the object its nickname names:
        /// it says what type to create, it is a misspelled 'add', or it is the action that makes a panel.
        /// Any other, such as 'find' or 'rename', uses a nickname without creating anything.
        /// </summary>
        private static bool MeantToCreate(string action, Dictionary<string, JsonElement> given) =>
            given.ContainsKey("type")
            || string.Equals(action, "constant", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(action) && ToolArgumentBinder.Suggest(action, Actions) == "add");

        // ---- names of things ----

        private static string ActionError(string action)
        {
            var known = string.Join(", ", Actions);
            if (string.IsNullOrEmpty(action))
                return $"The step needs an 'action': one of {known}.";
            var meant = string.Equals(action, "group", StringComparison.OrdinalIgnoreCase)
                ? "group_create"
                : ToolArgumentBinder.Suggest(action, Actions);
            return $"'{action}' is not a batch step{(meant == null ? "" : $" (did you mean '{meant}'?)")}. A batch takes {known}; make any other change with its own call.";
        }

        private static string UnknownArgument(Form form, string name)
        {
            string hint;
            if (form.Kind == BatchStepKind.Connect && name is "sourceId" or "sourceParam")
                hint = "write the source as from='OBJECT.PORT'";
            else if (form.Kind == BatchStepKind.Connect && name is "targetId" or "targetParam")
                hint = "write the target as to='OBJECT.PORT'";
            else if (name is "moves" or "connections")
                hint = "write one step for each";
            else if (name == "ref")
                hint = "only a step that creates an object takes a ref";
            else
            {
                var meant = ToolArgumentBinder.Suggest(name, form.All.ToList());
                hint = meant == null ? null : $"did you mean '{meant}'?";
            }
            return ActionArguments.NoSuchArgument(form.Info, new[] { name }, hint);
        }

        private static string KindName(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Object => "an object",
            JsonValueKind.Array => "an array",
            JsonValueKind.String => "text",
            JsonValueKind.Number => "a number",
            JsonValueKind.Null => "null",
            _ => "true or false"
        };

        private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

        // ---- values ----

        /// <summary>What the step gives beside its action, as the check of a call's own arguments reads it: null and empty text are left out.</summary>
        private static GivenArguments Arguments(Dictionary<string, JsonElement> given) =>
            new GivenArguments(given.Where(g => g.Key != "action" && g.Value.ValueKind != JsonValueKind.Null)
                .ToDictionary(g => g.Key, g => (object)(g.Value.ValueKind == JsonValueKind.String ? g.Value.GetRawText().Trim('"') : g.Value.GetRawText())));

        private static bool Has(Dictionary<string, JsonElement> given, string name, Form form) =>
            form.All.Contains(name, StringComparer.Ordinal) && given.TryGetValue(name, out var v) && v.ValueKind != JsonValueKind.Null;

        private static string Text(BatchStep step, Dictionary<string, JsonElement> given, string name, Form form = null)
        {
            if (form != null && !Has(given, name, form)) return null;
            if (!given.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
            return (string)Convert(step, name, value, typeof(string));
        }

        private static double Number(BatchStep step, Dictionary<string, JsonElement> given, string name, Form form)
        {
            if (!Has(given, name, form)) return double.NaN;
            if (!(Convert(step, name, given[name], typeof(double)) is double number)) return double.NaN;
            if (!double.IsNaN(number) && !double.IsInfinity(number)) return number;
            step.Refuse(name, $"'{name}' must be a finite number.");
            return double.NaN;
        }

        private static double Coordinate(BatchStep step, Dictionary<string, JsonElement> given, string name, Form form)
        {
            var number = Number(step, given, name, form);
            var refusal = CanvasPosition.Refusal((name, number));
            if (refusal != null) step.Refuse(name, refusal);
            return number;
        }

        private static int Whole(BatchStep step, Dictionary<string, JsonElement> given, string name, Form form, int absent) =>
            Has(given, name, form) && Convert(step, name, given[name], typeof(int)) is int number ? number : absent;

        private static object Convert(BatchStep step, string name, JsonElement value, Type type)
        {
            try
            {
                return JsonTypeConverter.ConvertJsonValue(value, type);
            }
            catch (InvalidOperationException ex) // a value of the wrong type, or text that is not valid Unicode
            {
                step.Refuse(name, $"'{name}': {ex.Message}.");
                return null;
            }
        }

        /// <summary>A JSON array of names, or text holding one, which is how the single action takes it.</summary>
        private static IReadOnlyList<string> ReadIds(BatchStep step, JsonElement value)
        {
            const string shape = "'ids' must be a JSON array of objects, each named by text";
            if (value.ValueKind == JsonValueKind.String)
            {
                var text = (string)Convert(step, "ids", value, typeof(string));
                // The single action reads empty text as no members.
                if (string.IsNullOrEmpty(text)) return null;
                // Read by the single action's own reader, so what it takes is taken here.
                if (!ParseHelpers.TryDeserializeArray<string>(text, out var listed, out var parseError)) return Refused(parseError);
                if (listed.Contains(null)) return Refused();
                return listed.Length > MaxGroupIds ? TooMany(listed.Length) : listed;
            }
            return value.ValueKind == JsonValueKind.Array ? ReadNames(step, value) : Refused();

            IReadOnlyList<string> Refused(string detail = null)
            {
                step.Refuse("ids", shape + "." + (detail == null ? "" : " " + detail));
                return null;
            }

            IReadOnlyList<string> TooMany(int count)
            {
                step.Refuse("ids", $"'ids' lists {N(count)} objects; a group in a batch takes at most {N(MaxGroupIds)}. Add the rest with group_add.");
                return null;
            }

            IReadOnlyList<string> ReadNames(BatchStep owner, JsonElement array)
            {
                int count = array.GetArrayLength();
                if (count > MaxGroupIds) return TooMany(count);
                var names = new List<string>(count);
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String && item.ValueKind != JsonValueKind.Number)
                    {
                        owner.Refuse("ids", $"{shape}; ids[{N(names.Count)}] is {KindName(item)}.");
                        return null;
                    }
                    names.Add((string)Convert(owner, "ids", item, typeof(string)));
                }
                return names;
            }
        }

        private static string ReadRef(BatchStep step, Dictionary<string, JsonElement> given)
        {
            var name = Text(step, given, "ref");
            if (name == null) return null;
            step.WrittenRef = name;
            if (name.Length == 0 || name.Length > MaxRefLength || !name.All(IsRefCharacter))
            {
                step.Refuse("ref", $"A ref is 1 to {N(MaxRefLength)} letters, digits, '_' or '-'.");
                return null;
            }
            // It would be read as an id wherever it is used.
            if (Guid.TryParse(name, out _) || ObjectResolver.IsGuidPrefixShaped(name))
            {
                step.Refuse("ref", $"The ref '{name}' looks like an object id. Use a word.");
                return null;
            }
            return name;
        }

        // ASCII only: a ref needs no quoting or care anywhere it is written, and a dot ends it in an address.
        private static bool IsRefCharacter(char c) =>
            (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';

        private static void RefuseRepeatedRefs(IEnumerable<BatchStep> steps)
        {
            var first = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var step in steps.Where(s => s.Ref != null))
            {
                if (first.TryGetValue(step.Ref, out var owner))
                    step.Refuse("ref", $"The ref '{step.Ref}' is already the ref of step {N(owner)}. Give each object its own.");
                else
                    first[step.Ref] = step.Index;
            }
        }
    }
}
