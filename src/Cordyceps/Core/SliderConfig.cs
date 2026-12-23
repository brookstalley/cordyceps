using System;
using System.Collections.Generic;
using System.Globalization;

namespace Cordyceps.Core
{
    /// <summary>Which numbers a slider can hold: Grasshopper's "Slider type".</summary>
    public enum SliderNumbers
    {
        /// <summary>Any number, rounded to the slider's decimal places ("Floating point").</summary>
        Decimal,

        /// <summary>Whole numbers, whatever the slider's decimal places say.</summary>
        Whole,

        /// <summary>Even whole numbers.</summary>
        Even,

        /// <summary>Odd whole numbers.</summary>
        Odd
    }

    /// <summary>What decides how a slider rounds: its type, and its decimal places, which only <see cref="SliderNumbers.Decimal"/> uses.</summary>
    public readonly record struct SliderPrecision(SliderNumbers Numbers, int Decimals);

    /// <summary>Everything <c>config</c> can change about a slider, as it holds it.</summary>
    public readonly record struct SliderState(decimal Minimum, decimal Maximum, int Decimals, decimal Value);

    /// <summary>
    /// Pure, host-free policy for which Number Slider settings a caller's raw
    /// <c>min</c>/<c>max</c>/<c>value</c>/<c>decimals</c> arguments should apply, decoupled from the
    /// Grasshopper <c>GH_NumberSlider</c> host type so it can be unit-tested in <c>Cordyceps.Tests</c>.
    ///
    /// <para>Single source of truth shared by <c>gh_canvas(action='add')</c> and
    /// <c>gh_canvas(action='config')</c>: <c>add</c> historically dropped these four params entirely
    /// (GHC-7X4B), so a slider always landed at the default 0–1 range / 0.5 value. Both actions now
    /// compute the same <see cref="SliderConfigPlan"/> and apply it identically, giving <c>add</c>
    /// parity with <c>config</c>.</para>
    ///
    /// <para>"Not provided" sentinels match the tool's parameter defaults exactly:
    /// <c>min</c>/<c>max</c> = <c>double.NaN</c>, <c>decimals</c> = <see cref="DecimalsNotGiven"/>, and a null, empty or
    /// whitespace <c>value</c> string. Anything else a slider cannot hold is refused by the plan
    /// itself (<see cref="SliderConfigPlan.Error"/>), before either action touches the document.</para>
    ///
    /// <para>The caller applies the plan in field order — minimum, maximum, decimals, then value —
    /// because setting the value clamps it to the slider's current range, so the range must be set
    /// first for an explicit value to survive on a freshly-added (default 0–1) slider.</para>
    /// </summary>
    public static class SliderConfig
    {
        /// <summary>
        /// The most decimal places a Grasshopper slider keeps: <c>GH_SliderBase.DecimalPlaces</c>
        /// clamps anything above it to this, so a larger request would silently become 8.
        /// </summary>
        public const int MaxDecimals = 8;

        /// <summary>The <c>decimals</c> of a call that gives none: the tool parameter's default.</summary>
        public const int DecimalsNotGiven = -1;

        /// <summary>
        /// Compute which slider settings to apply from raw tool arguments, or refuse them. A refused
        /// plan has <see cref="SliderConfigPlan.Error"/> set and applies nothing, so a caller checks
        /// that one property before any change and needs no <c>catch</c>.
        ///
        /// <para>Refused: a <c>value</c> that is not a number; a <c>min</c>, <c>max</c> or
        /// <c>value</c> that is infinite, NaN (for <c>value</c>) or beyond <see cref="decimal"/>'s
        /// range, because a slider holds decimals and the conversion would throw; <c>decimals</c>
        /// below 0 or above <see cref="MaxDecimals"/>; and a range whose minimum exceeds its maximum. The range
        /// is checked on what the slider would hold: a bound not given is the slider's current one
        /// when <paramref name="currentMinimum"/>/<paramref name="currentMaximum"/> are passed, and
        /// unchecked when they are not. Also refused: a <c>value</c> outside that range, which the
        /// slider would clamp to a number the caller did not ask for.</para>
        /// </summary>
        /// <param name="min">Requested minimum, or <c>double.NaN</c> if not provided.</param>
        /// <param name="max">Requested maximum, or <c>double.NaN</c> if not provided.</param>
        /// <param name="value">Requested value as a string; null, empty or whitespace means "leave as-is".</param>
        /// <param name="decimals">Requested decimal places, or <see cref="DecimalsNotGiven"/>.</param>
        /// <param name="currentMinimum">The slider's minimum now, for a call that does not pass <paramref name="min"/>.</param>
        /// <param name="currentMaximum">The slider's maximum now, for a call that does not pass <paramref name="max"/>.</param>
        public static SliderConfigPlan Plan(double min, double max, string value, int decimals,
            decimal? currentMinimum = null, decimal? currentMaximum = null)
        {
            bool setMin = !double.IsNaN(min);
            bool setMax = !double.IsNaN(max);
            bool setDecimals = decimals != DecimalsNotGiven;

            // InvariantCulture keeps parsing deterministic regardless of the Rhino host's locale:
            // MCP/JSON-sourced numeric strings ("3.14") are always invariant.
            double parsedValue = 0;
            bool setValue = !string.IsNullOrEmpty(value)
                && double.TryParse(value, NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture, out parsedValue);

            // A substantive-but-unparseable value ("abc") is a caller error, distinct from
            // "not provided" (null/empty/whitespace): it is refused, never ignored.
            if (!string.IsNullOrWhiteSpace(value) && !setValue)
                return SliderConfigPlan.Refused("value", $"Invalid number: {value}");

            decimal minimum = 0m, maximum = 0m, target = 0m;
            if (setMin && !TryToDecimal(min, out minimum))
                return SliderConfigPlan.Refused("min", NotADecimal("min", min.ToString("R", CultureInfo.InvariantCulture)));
            if (setMax && !TryToDecimal(max, out maximum))
                return SliderConfigPlan.Refused("max", NotADecimal("max", max.ToString("R", CultureInfo.InvariantCulture)));
            if (setValue && !TryToDecimal(parsedValue, out target))
                return SliderConfigPlan.Refused("value", NotADecimal("value", value));

            if (setDecimals && (decimals < 0 || decimals > MaxDecimals))
                return SliderConfigPlan.Refused("decimals",
                    $"decimals must be 0 to {MaxDecimals}; got {decimals}. Grasshopper keeps at most {MaxDecimals} decimal places on a slider.");

            // Only a call that moves a bound is answerable for the range; a slider whose range is
            // already inverted can still take a value or decimals.
            decimal? lower = setMin ? minimum : currentMinimum;
            decimal? upper = setMax ? maximum : currentMaximum;
            if ((setMin || setMax) && lower.HasValue && upper.HasValue && lower.Value > upper.Value)
                return SliderConfigPlan.Refused(setMin ? "min" : "max", RangeError(setMin, setMax, lower.Value, upper.Value));

            // Deliberately skipped when the slider's own range is already inverted, which only a call
            // moving no bound can reach: no value lies inside such a range, so the check would refuse
            // every one for a fault the call did not introduce. Grasshopper then raises the maximum to
            // the minimum, and 'config' reports the bounds and value that leaves.
            if (setValue && lower.HasValue && upper.HasValue && lower.Value <= upper.Value)
            {
                // A bound passed in this call is compared as the caller wrote it, not as rounded.
                if (IsOutOfRange(parsedValue, setMin ? min : (double)lower.Value, setMax ? max : (double)upper.Value))
                    return SliderConfigPlan.Refused("value", OutOfRangeError(parsedValue, lower.Value, upper.Value));
                // The conversion to decimal rounds, which can carry a value equal to a bound just past it.
                target = Math.Min(Math.Max(target, lower.Value), upper.Value);
            }

            return new SliderConfigPlan(
                setMin, minimum,
                setMax, maximum,
                setDecimals, setDecimals ? decimals : 0,
                setValue, target);
        }

        /// <summary>
        /// Whether applying <paramref name="plan"/> would change any setting it asks for. False when
        /// every one is the one the slider has, or would be rounded to it: such a call must record
        /// nothing and leave the slider alone.
        /// </summary>
        /// <param name="plan">The accepted plan.</param>
        /// <param name="held">What the slider holds now.</param>
        /// <param name="numbers">The slider's type, which a plan cannot change.</param>
        /// <param name="round">How the slider rounds a number to that type and to some decimal places.</param>
        public static bool Changes(SliderConfigPlan plan, SliderState held, SliderNumbers numbers, Func<decimal, int, decimal> round)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (round == null) throw new ArgumentNullException(nameof(round));

            // Only what the call asks for counts. A slider can hold bounds its precision does not fit
            // until it next solves, and a call that asks for nothing new is not the one to change them.
            var settled = Settled(plan, held, numbers, round);
            return (plan.SetMinimum && plan.Minimum != held.Minimum && settled.Minimum != held.Minimum)
                || (plan.SetMaximum && plan.Maximum != held.Maximum && settled.Maximum != held.Maximum)
                || (plan.SetDecimals && plan.Decimals != held.Decimals)
                || (plan.SetValue && plan.Value != held.Value && settled.Value != held.Value);
        }

        /// <summary>
        /// What the slider holds once the plan is applied, by the rule of Grasshopper's
        /// <c>GH_SliderBase.FixDomain</c> and <c>FixValue</c>: the bounds round first, then the maximum
        /// is kept far enough above the minimum, then the value rounds and is kept within them.
        /// </summary>
        private static SliderState Settled(SliderConfigPlan plan, SliderState held, SliderNumbers numbers, Func<decimal, int, decimal> round)
        {
            int decimals = plan.SetDecimals ? plan.Decimals : held.Decimals;
            decimal minimum = round(plan.SetMinimum ? plan.Minimum : held.Minimum, decimals);
            decimal maximum = round(plan.SetMaximum ? plan.Maximum : held.Maximum, decimals);
            switch (numbers)
            {
                case SliderNumbers.Whole:
                    maximum = Math.Max(maximum, minimum + 1m);
                    break;
                case SliderNumbers.Even:
                case SliderNumbers.Odd:
                    maximum = Math.Max(maximum, minimum + 2m);
                    break;
                default:
                    if (maximum < minimum) maximum = minimum + 0.000001m * (minimum - maximum);
                    break;
            }
            decimal value = round(plan.SetValue ? plan.Value : held.Value, decimals);
            return new SliderState(minimum, maximum, decimals, Math.Min(Math.Max(value, minimum), maximum));
        }

        /// <summary>
        /// Add <c>expression</c> and <c>sliderValue</c> to a reply about a slider that has an expression
        /// of its own; add nothing when it has none. Its <c>value</c> is then the expression's result,
        /// and without these it looks like a slider that does not hold the number it was given. Shared by
        /// <c>get</c> and <c>config</c>.
        /// </summary>
        /// <param name="reply">The reply to add to.</param>
        /// <param name="expression">The slider's expression; blank or null when it has none.</param>
        /// <param name="sliderValue">The number the slider is set to, which the expression calls x.</param>
        public static void AddExpression(IDictionary<string, object> reply, string expression, decimal sliderValue)
        {
            if (reply == null) throw new ArgumentNullException(nameof(reply));
            if (string.IsNullOrWhiteSpace(expression)) return;
            reply["expression"] = expression;
            reply["sliderValue"] = (double)sliderValue;
        }

        /// <summary>
        /// Read the value <c>set</c> is given for a slider whose range is
        /// <paramref name="minimum"/> to <paramref name="maximum"/>, or say why it is refused. Unlike
        /// <see cref="Plan"/>, a blank value is not "leave as-is" but not a number, and a slider whose
        /// range is inverted takes no value: <c>set</c> changes the value and nothing else.
        /// </summary>
        public static bool TryParseValue(string value, decimal minimum, decimal maximum, out decimal target, out string error)
        {
            target = 0m;
            error = null;

            // Invariant for the reason Plan gives: the text comes from JSON, not from a person's locale.
            if (!double.TryParse(value, NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture, out double number)
                || double.IsNaN(number) || double.IsInfinity(number))
                error = $"Invalid number: {value}";
            else if (IsOutOfRange(number, (double)minimum, (double)maximum))
                error = OutOfRangeError(number, minimum, maximum);
            else if (!TryToDecimal(number, out target))
                error = NotADecimal("value", value);
            if (error != null) return false;

            // The conversion to decimal rounds, which can carry a value equal to a bound just past it.
            target = Math.Min(Math.Max(target, minimum), maximum);
            return true;
        }

        /// <summary>
        /// Whether a value lies outside a slider's range, for <c>set</c>, <c>add</c> and <c>config</c>
        /// alike. Compared as doubles, the type a caller reads the bounds in: converting a double to
        /// decimal keeps about 15 significant digits, so comparing decimals would refuse a bound with
        /// more digits when the caller passes it back.
        /// </summary>
        public static bool IsOutOfRange(double value, double minimum, double maximum) =>
            value < minimum || value > maximum;

        /// <summary>
        /// The refusal for a value outside a slider's range, shared by <c>set</c>, <c>add</c> and
        /// <c>config</c> so all three word it, and name the range, alike.
        /// </summary>
        public static string OutOfRangeError(double value, decimal minimum, decimal maximum) =>
            string.Format(CultureInfo.InvariantCulture, "Value {0} out of range [{1}, {2}]", value, minimum, maximum);

        /// <summary>
        /// Add <c>requested</c> and <c>note</c> to a reply when a slider stored a different number from
        /// the one asked for; add nothing when it stored that number, or one so close that the
        /// difference is a computed double's rounding error (0.1 + 0.2 sent as 0.30000000000000004 and
        /// stored as 0.3). Shared by <c>set</c>, <c>add</c>
        /// and <c>config</c>, so that an adjusted request never reads as done as asked.
        /// </summary>
        /// <param name="reply">The reply to add to.</param>
        /// <param name="requested">The value as the caller sent it, already accepted.</param>
        /// <param name="stored">The slider's own value, read back from it after the change.</param>
        /// <param name="precision">How that slider rounds, so the note advises only what works on it.</param>
        public static void AddAdjustment(IDictionary<string, object> reply, string requested, decimal stored, SliderPrecision precision)
        {
            if (reply == null) throw new ArgumentNullException(nameof(reply));
            // As doubles, for the reason IsOutOfRange gives: the request keeps more digits as a double
            // than the decimal made from it.
            if (double.TryParse(requested, NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture, out double number)
                && Math.Abs(number - (double)stored) <= RoundingError * Math.Abs(number))
                return;

            reply["requested"] = requested;
            reply["note"] = $"Requested {requested}, but the slider holds {NumberText(stored)}: {WhyAdjusted(precision)}";
        }

        private static string WhyAdjusted(SliderPrecision precision)
        {
            switch (precision.Numbers)
            {
                case SliderNumbers.Whole: return OnlyHolds("whole");
                case SliderNumbers.Even: return OnlyHolds("even");
                case SliderNumbers.Odd: return OnlyHolds("odd");
            }
            // Raising decimals is no help at the most a slider keeps.
            return precision.Decimals < MaxDecimals
                ? "a slider keeps only what its range and precision allow. Change those with action='config' (min, max, decimals)."
                : $"a slider keeps at most {MaxDecimals} decimal places and about 15 digits in all, and this one is set to {MaxDecimals}.";
        }

        private static string OnlyHolds(string kind) =>
            $"its slider type in Grasshopper holds only {kind} numbers, whatever its decimals. action='config' cannot change the type; " +
            "use the number it holds, or add a new slider, which holds decimals.";

        /// <summary>
        /// The largest relative difference that counts as rounding error in <see cref="AddAdjustment"/>:
        /// a few units in a double's last place, and far below anything a slider's own rounding does to
        /// a number people write.
        /// </summary>
        private const double RoundingError = 1e-15;

        /// <summary>A slider's number as text: invariant, never in exponent form, with no trailing zeros.</summary>
        public static string NumberText(decimal number) =>
            number.ToString("0.############################", CultureInfo.InvariantCulture);

        /// <summary>
        /// Convert to the decimal a slider holds: false for NaN, infinity and anything beyond
        /// <see cref="decimal"/>'s range, where the cast throws <see cref="OverflowException"/>.
        /// </summary>
        private static bool TryToDecimal(double number, out decimal result)
        {
            result = 0m;
            if (double.IsNaN(number) || double.IsInfinity(number)) return false;
            try
            {
                result = (decimal)number;
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        private static string NotADecimal(string name, string given) =>
            $"{name} must be a finite number within ±{decimal.MaxValue.ToString("E2", CultureInfo.InvariantCulture)} " +
            $"(a slider holds a decimal); got {given}.";

        private static string RangeError(bool setMin, bool setMax, decimal lower, decimal upper)
        {
            string l = lower.ToString(CultureInfo.InvariantCulture);
            string u = upper.ToString(CultureInfo.InvariantCulture);
            if (setMin && setMax)
                return $"min ({l}) is greater than max ({u}); a slider's min must not exceed its max.";
            if (setMin)
                return $"min ({l}) is greater than the slider's max ({u}); pass max as well to move the whole range, e.g. min={l}, max=<at least {l}>.";
            return $"max ({u}) is less than the slider's min ({l}); pass min as well to move the whole range, e.g. min=<at most {u}>, max={u}.";
        }
    }

    /// <summary>
    /// The settings <see cref="SliderConfig.Plan"/> determined should be applied to a slider. Each
    /// <c>Set*</c> flag gates whether the corresponding value is applied; values are pre-converted to
    /// the <see cref="decimal"/>/<see cref="int"/> types the host slider expects.
    /// </summary>
    public sealed class SliderConfigPlan
    {
        public SliderConfigPlan(
            bool setMinimum, decimal minimum,
            bool setMaximum, decimal maximum,
            bool setDecimals, int decimals,
            bool setValue, decimal value)
        {
            SetMinimum = setMinimum;
            Minimum = minimum;
            SetMaximum = setMaximum;
            Maximum = maximum;
            SetDecimals = setDecimals;
            Decimals = decimals;
            SetValue = setValue;
            Value = value;
        }

        /// <summary>A plan that applies nothing and refuses the call with <paramref name="error"/>.</summary>
        internal static SliderConfigPlan Refused(string argument, string error) =>
            new SliderConfigPlan(false, 0m, false, 0m, false, 0, false, 0m)
            {
                ErrorArgument = argument,
                Error = error
            };

        public bool SetMinimum { get; }
        public decimal Minimum { get; }
        public bool SetMaximum { get; }
        public decimal Maximum { get; }
        public bool SetDecimals { get; }
        public int Decimals { get; }
        public bool SetValue { get; }
        public decimal Value { get; }

        /// <summary>
        /// Why the arguments are refused, written for the caller, or null when the plan can be
        /// applied. A refused plan applies nothing.
        /// </summary>
        public string Error { get; private set; }

        /// <summary>The argument <see cref="Error"/> is about; null when there is no error.</summary>
        public string ErrorArgument { get; private set; }

        /// <summary>True if the plan applies at least one setting (i.e. the caller passed something).</summary>
        public bool HasAny => SetMinimum || SetMaximum || SetDecimals || SetValue;
    }
}
