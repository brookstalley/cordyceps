using System;
using System.Collections.Generic;

namespace Cordyceps.Core
{
    /// <summary>
    /// The data-mapping modifier a parameter can carry, mirroring Grasshopper's
    /// <c>GH_DataMapping</c> without referencing it. Kept host-free so the parse/plan policy
    /// behind <c>gh_canvas(action='modifier')</c> can be unit-tested in <c>Cordyceps.Tests</c>,
    /// which cannot load Grasshopper types.
    ///
    /// <para>The host maps to and from <c>GH_DataMapping</c> by name, never by numeric value —
    /// a cast would silently bind this enum's ordering to Grasshopper's.</para>
    /// </summary>
    public enum DataMappingChoice
    {
        None,
        Flatten,
        Graft
    }

    /// <summary>
    /// Which of a parameter's data modifiers a caller's raw arguments ask to change, and to what.
    ///
    /// <para>Partial-update semantics, matching <c>gh_script(action='configure')</c>: an omitted
    /// argument leaves that modifier untouched. When nothing is set and the arguments are valid,
    /// <see cref="IsRead"/> is true and the caller reports current state instead of mutating —
    /// that is how the same action serves both reading and writing.</para>
    /// </summary>
    public sealed class DataModifierPlan
    {
        internal DataModifierPlan(
            bool setMapping, DataMappingChoice mapping,
            bool setSimplify, bool simplify,
            bool setReverse, bool reverse,
            string expression,
            string error)
        {
            SetMapping = setMapping;
            Mapping = mapping;
            SetSimplify = setSimplify;
            Simplify = simplify;
            SetReverse = setReverse;
            Reverse = reverse;
            Expression = expression;
            Error = error;
        }

        /// <summary>True when <c>mapping</c> was supplied and should be applied.</summary>
        public bool SetMapping { get; }

        /// <summary>The requested mapping; meaningful only when <see cref="SetMapping"/> is true.</summary>
        public DataMappingChoice Mapping { get; }

        /// <summary>True when <c>simplify</c> was supplied and should be applied.</summary>
        public bool SetSimplify { get; }

        /// <summary>The requested simplify state; meaningful only when <see cref="SetSimplify"/> is true.</summary>
        public bool Simplify { get; }

        /// <summary>True when <c>reverse</c> was supplied and should be applied.</summary>
        public bool SetReverse { get; }

        /// <summary>The requested reverse state; meaningful only when <see cref="SetReverse"/> is true.</summary>
        public bool Reverse { get; }

        /// <summary>True when <c>expression</c> was supplied, including as the empty text that clears it.</summary>
        public bool SetExpression => Expression != null;

        /// <summary>The requested expression: empty to clear it, null when not supplied.</summary>
        public string Expression { get; }

        /// <summary>Caller-facing message describing every unparseable argument, or null when valid.</summary>
        public string Error { get; }

        /// <summary>False when any supplied argument failed to parse — reject before mutating.</summary>
        public bool IsValid => Error == null;

        /// <summary>True when at least one modifier should be written.</summary>
        public bool HasAny => SetMapping || SetSimplify || SetReverse || SetExpression;

        /// <summary>
        /// True when the arguments are valid but ask for no change, i.e. the caller wants to read
        /// the parameter's current modifier state.
        /// </summary>
        public bool IsRead => IsValid && !HasAny;
    }

    /// <summary>
    /// Pure, host-free policy for the per-parameter data modifiers Grasshopper exposes on a port's
    /// right-click menu — Flatten/Graft (<c>DataMapping</c>), Simplify, Reverse and Expression.
    /// </summary>
    public static class DataModifiers
    {
        /// <summary>
        /// Compute which modifiers to write from raw tool arguments. Null, empty, or
        /// whitespace-only arguments mean "not provided" and leave that modifier alone, except that an
        /// empty <paramref name="expression"/> clears the expression: it is free text, so no word is
        /// left to ask for that. A substantive but unparseable argument is an error, never a silent
        /// no-op.
        /// </summary>
        /// <param name="mapping">Requested mapping: <c>none</c>, <c>flatten</c>, or <c>graft</c>.</param>
        /// <param name="simplify">Requested simplify state as a boolean string (true/false, 1/0, yes/no).</param>
        /// <param name="reverse">Requested reverse state as a boolean string (true/false, 1/0, yes/no).</param>
        /// <param name="expression">
        /// Requested expression, kept exactly as given; empty to clear it, null to leave it. Text of
        /// only spaces is refused: Grasshopper would store and evaluate it.
        /// </param>
        public static DataModifierPlan Plan(string mapping, string simplify, string reverse, string expression = null)
        {
            var errors = new List<string>();

            bool setMapping = false;
            var mappingChoice = DataMappingChoice.None;
            if (!string.IsNullOrWhiteSpace(mapping))
            {
                if (TryParseMapping(mapping, out mappingChoice))
                    setMapping = true;
                else
                    errors.Add($"Invalid 'mapping' value: '{mapping}'. Use 'none', 'flatten', or 'graft'.");
            }

            bool setSimplify = TryParseFlag("simplify", simplify, errors, out bool simplifyValue);
            bool setReverse = TryParseFlag("reverse", reverse, errors, out bool reverseValue);

            if (!string.IsNullOrEmpty(expression) && string.IsNullOrWhiteSpace(expression))
                errors.Add("Invalid 'expression' value: it is only spaces. Pass a formula of x such as 'x*2', or '' to clear the expression.");

            return new DataModifierPlan(
                setMapping, mappingChoice,
                setSimplify, simplifyValue,
                setReverse, reverseValue,
                expression,
                errors.Count == 0 ? null : string.Join(" ", errors));
        }

        /// <summary>
        /// Parse a mapping name case-insensitively. Accepts exactly the three names the tool
        /// documents and reports, so an <c>info</c> response round-trips back in as an argument.
        /// </summary>
        public static bool TryParseMapping(string value, out DataMappingChoice mapping)
        {
            mapping = DataMappingChoice.None;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            switch (value.Trim().ToLowerInvariant())
            {
                case "none":
                    mapping = DataMappingChoice.None;
                    return true;
                case "flatten":
                    mapping = DataMappingChoice.Flatten;
                    return true;
                case "graft":
                    mapping = DataMappingChoice.Graft;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The wire name for a mapping — the single source of truth for what both
        /// <c>action='modifier'</c> and <c>action='info'</c> emit, and what <see cref="TryParseMapping"/>
        /// accepts back.
        /// </summary>
        public static string MappingName(DataMappingChoice mapping)
        {
            switch (mapping)
            {
                case DataMappingChoice.Flatten: return "flatten";
                case DataMappingChoice.Graft: return "graft";
                case DataMappingChoice.None: return "none";
                default: return "none";
            }
        }

        /// <summary>
        /// A parameter's modifiers as replies report them, in the words the arguments take, so a
        /// reported state can be passed back.
        /// </summary>
        /// <param name="expression">
        /// The parameter's expression, empty when it has none; null when its type cannot have one, which
        /// leaves the field out.
        /// </param>
        public static Dictionary<string, object> Describe(DataMappingChoice mapping, bool simplify, bool reverse, string expression)
        {
            var info = new Dictionary<string, object>
            {
                ["mapping"] = MappingName(mapping),
                ["simplify"] = simplify,
                ["reverse"] = reverse
            };
            if (expression != null) info["expression"] = expression;
            return info;
        }

        /// <summary>
        /// Fit a valid <paramref name="plan"/> to the parameter it is for. On a type that cannot have
        /// an expression, a formula is refused and an empty one is dropped: that param already has
        /// none, and clients that send <c>""</c> for every unset argument must still be able to set
        /// its other modifiers, or read them.
        /// </summary>
        /// <param name="takesExpression">Whether the parameter's type can have an expression.</param>
        /// <param name="refusal">Makes the caller-facing refusal; see <see cref="NoExpressionError"/>.</param>
        public static bool TryFit(DataModifierPlan plan, bool takesExpression, Func<string> refusal,
            out DataModifierPlan fitted, out string error)
        {
            fitted = plan;
            error = null;
            if (takesExpression || !plan.SetExpression) return true;
            if (plan.Expression.Length > 0)
            {
                fitted = null;
                error = refusal();
                return false;
            }
            fitted = new DataModifierPlan(plan.SetMapping, plan.Mapping, plan.SetSimplify, plan.Simplify,
                plan.SetReverse, plan.Reverse, expression: null, error: null);
            return true;
        }

        /// <summary>
        /// The parameter types that can have an expression, as every text a client reads names them. The
        /// two guides hold the same words, and a test compares them.
        /// </summary>
        public const string ExpressionTypes = "Number Slider, Number, Integer, Point, Vector and Complex";

        /// <summary>The refusal for an <c>expression</c> on a parameter whose type cannot have one.</summary>
        /// <param name="name">The parameter's name.</param>
        /// <param name="typeName">Its class name, because types that cannot have one can share a type name with those that can.</param>
        /// <param name="onExpressionComponent">True for a port of an Expression component, where the formula is probably what was meant.</param>
        public static string NoExpressionError(string name, string typeName, bool onExpressionComponent) =>
            $"'{name}' ({typeName}) does not support an expression, so nothing was changed. " +
            $"Supported parameter types: {ExpressionTypes}." +
            (onExpressionComponent
                ? " To set the Expression component's own formula, use action='set' with value."
                : "");

        private static bool TryParseFlag(string argName, string raw, List<string> errors, out bool value)
        {
            value = false;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            if (ParseHelpers.TryParseBool(raw, out value))
                return true;

            errors.Add(BoolArguments.Unreadable(argName, raw));
            value = false;
            return false;
        }
    }
}
