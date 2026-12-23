using System.Globalization;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Unit tests for <see cref="SliderConfig"/>, the host-free policy that both
    /// <c>gh_canvas(action='add')</c> and <c>gh_canvas(action='config')</c> use to decide which
    /// Number Slider settings to apply. The defining regression (GHC-7X4B) is that <c>add</c> used
    /// to drop min/max/value/decimals entirely — covered by <see cref="Plan_WithAllParams_AppliesAll"/>.
    /// </summary>
    public class SliderConfigTests
    {
        // Sentinels matching the gh_canvas tool's parameter defaults for "not provided".
        private const double NoMin = double.NaN;
        private const double NoMax = double.NaN;
        private const int NoDecimals = -1;
        private const string NoValue = null;

        [Fact]
        public void Plan_WithAllParams_AppliesAll()
        {
            // GHC-7X4B regression: add(slider, min=0, max=100, value=50, decimals=2) must carry all four.
            var plan = SliderConfig.Plan(min: 0, max: 100, value: "50", decimals: 2);

            Assert.True(plan.HasAny);
            Assert.True(plan.SetMinimum);
            Assert.Equal(0m, plan.Minimum);
            Assert.True(plan.SetMaximum);
            Assert.Equal(100m, plan.Maximum);
            Assert.True(plan.SetDecimals);
            Assert.Equal(2, plan.Decimals);
            Assert.True(plan.SetValue);
            Assert.Equal(50m, plan.Value);
        }

        [Fact]
        public void Plan_WithNoParams_AppliesNothing()
        {
            // A plain add (no slider params) must leave the slider at its component defaults.
            var plan = SliderConfig.Plan(NoMin, NoMax, NoValue, NoDecimals);

            Assert.False(plan.HasAny);
            Assert.False(plan.SetMinimum);
            Assert.False(plan.SetMaximum);
            Assert.False(plan.SetDecimals);
            Assert.False(plan.SetValue);
        }

        [Fact]
        public void Plan_OnlyMin_AppliesOnlyMin()
        {
            var plan = SliderConfig.Plan(min: 5, max: NoMax, value: NoValue, decimals: NoDecimals);

            Assert.True(plan.SetMinimum);
            Assert.Equal(5m, plan.Minimum);
            Assert.False(plan.SetMaximum);
            Assert.False(plan.SetDecimals);
            Assert.False(plan.SetValue);
        }

        [Fact]
        public void Plan_OnlyMax_AppliesOnlyMax()
        {
            var plan = SliderConfig.Plan(min: NoMin, max: 42, value: NoValue, decimals: NoDecimals);

            Assert.False(plan.SetMinimum);
            Assert.True(plan.SetMaximum);
            Assert.Equal(42m, plan.Maximum);
            Assert.False(plan.SetDecimals);
            Assert.False(plan.SetValue);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(2, true)]
        [InlineData(8, true)]     // Grasshopper's most decimal places
        [InlineData(-1, false)]   // sentinel: not provided
        public void Plan_Decimals_HonorsNonNegativeSentinel(int decimals, bool expectedSet)
        {
            var plan = SliderConfig.Plan(NoMin, NoMax, NoValue, decimals);

            Assert.Equal(expectedSet, plan.SetDecimals);
            if (expectedSet)
                Assert.Equal(decimals, plan.Decimals);
        }

        [Theory]
        [InlineData("50", true, 50)]
        [InlineData("3.14", true, 3.14)]      // invariant decimal point parses regardless of locale
        [InlineData("-7.5", true, -7.5)]
        [InlineData("0", true, 0)]
        [InlineData(null, false, 0)]
        [InlineData("", false, 0)]
        [InlineData("abc", false, 0)]         // non-numeric → left as-is, no throw
        [InlineData("   ", false, 0)]
        public void Plan_Value_ParsedOnlyWhenNumeric(string value, bool expectedSet, double expected)
        {
            var plan = SliderConfig.Plan(NoMin, NoMax, value, NoDecimals);

            Assert.Equal(expectedSet, plan.SetValue);
            if (expectedSet)
                Assert.Equal((decimal)expected, plan.Value);
        }

        [Theory]
        [InlineData("abc", true)]      // substantive but unparseable → caller error
        [InlineData("1,5x", true)]
        [InlineData(null, false)]      // not provided
        [InlineData("", false)]        // not provided
        [InlineData("   ", false)]     // whitespace counts as not provided, not invalid
        [InlineData("50", false)]      // parses → valid
        [InlineData("3.14", false)]
        public void Plan_UnparseableValue_RefusesOnlySubstantiveValues(string value, bool expectedInvalid)
        {
            var plan = SliderConfig.Plan(NoMin, NoMax, value, NoDecimals);

            if (expectedInvalid)
            {
                Assert.Equal($"Invalid number: {value}", plan.Error);
                Assert.False(plan.SetValue); // invalid implies not applied
            }
            else
            {
                Assert.Null(plan.Error);
            }
        }

        [Fact]
        public void Plan_NegativeRange_IsApplied()
        {
            // Negative min/max are valid slider bounds — NaN is the only "not provided" signal.
            var plan = SliderConfig.Plan(min: -100, max: -10, value: NoValue, decimals: NoDecimals);

            Assert.True(plan.SetMinimum);
            Assert.Equal(-100m, plan.Minimum);
            Assert.True(plan.SetMaximum);
            Assert.Equal(-10m, plan.Maximum);
        }

        [Fact]
        public void Plan_FractionalBounds_PreservedAsDecimal()
        {
            var plan = SliderConfig.Plan(min: 0.25, max: 9.75, value: NoValue, decimals: NoDecimals);

            Assert.Equal(0.25m, plan.Minimum);
            Assert.Equal(9.75m, plan.Maximum);
        }

        [Fact]
        public void Plan_Accepted_HasNoError()
        {
            Assert.Null(SliderConfig.Plan(min: 0, max: 100, value: "50", decimals: 2, 0m, 1m).Error);
        }

        [Fact]
        public void Plan_InvalidValue_IsRefusedWithItsText()
        {
            var plan = SliderConfig.Plan(NoMin, NoMax, "abc", NoDecimals);

            Assert.Equal("Invalid number: abc", plan.Error);
            Assert.False(plan.HasAny);
        }

        // A slider holds decimals, and casting any of these to decimal throws OverflowException;
        // the plan refuses them instead, so neither caller needs a catch.
        [Theory]
        [InlineData(1e30, double.NaN, "min")]
        [InlineData(-1e30, double.NaN, "min")]
        [InlineData(double.PositiveInfinity, double.NaN, "min")]
        [InlineData(double.NegativeInfinity, double.NaN, "min")]
        [InlineData(double.NaN, 1e30, "max")]
        [InlineData(double.NaN, double.PositiveInfinity, "max")]
        [InlineData(double.NaN, double.MaxValue, "max")]
        public void Plan_BoundThatDoesNotFitADecimal_IsRefused(double min, double max, string named)
        {
            var plan = SliderConfig.Plan(min, max, NoValue, NoDecimals);

            Assert.NotNull(plan.Error);
            Assert.StartsWith($"{named} must be a finite number", plan.Error);
            Assert.False(plan.HasAny);
        }

        [Theory]
        [InlineData("1e30")]
        [InlineData("-1e30")]
        [InlineData("1e400")]       // parses as infinity
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("-Infinity")]
        public void Plan_ValueThatDoesNotFitADecimal_IsRefused(string value)
        {
            var plan = SliderConfig.Plan(NoMin, NoMax, value, NoDecimals);

            Assert.NotNull(plan.Error);
            Assert.StartsWith("value must be a finite number", plan.Error);
            Assert.Contains(value, plan.Error);
            Assert.False(plan.HasAny);
            Assert.DoesNotContain("Invalid number", plan.Error); // it is a number, just not one a slider holds
        }

        [Fact]
        public void Plan_LargestDecimalSizedBounds_AreAccepted()
        {
            var plan = SliderConfig.Plan(min: -7.9e28, max: 7.9e28, value: NoValue, decimals: NoDecimals);

            Assert.Null(plan.Error);
            Assert.True(plan.SetMinimum);
            Assert.True(plan.SetMaximum);
        }

        [Theory]
        [InlineData(9)]
        [InlineData(28)]
        [InlineData(int.MaxValue)]
        public void Plan_DecimalsAboveEight_AreRefused(int decimals)
        {
            // Grasshopper clamps decimal places to 8, so a larger request would silently become 8.
            var plan = SliderConfig.Plan(NoMin, NoMax, NoValue, decimals);

            Assert.NotNull(plan.Error);
            Assert.StartsWith("decimals must be 0 to 8", plan.Error);
            Assert.False(plan.HasAny);
        }

        [Theory]
        [InlineData(-2)]
        [InlineData(-5)]
        [InlineData(int.MinValue)]
        public void Plan_NegativeDecimals_OtherThanNotGiven_AreRefused(int decimals)
        {
            // Only SliderConfig.DecimalsNotGiven means "left out"; any other negative was asked for,
            // and ignoring it would answer success for a setting that was never made.
            var plan = SliderConfig.Plan(NoMin, NoMax, NoValue, decimals);

            Assert.StartsWith("decimals must be 0 to 8", plan.Error);
            Assert.Equal("decimals", plan.ErrorArgument);
            Assert.False(plan.HasAny);
        }

        [Fact]
        public void Plan_MinAboveMax_IsRefused()
        {
            var plan = SliderConfig.Plan(min: 10, max: 5, value: NoValue, decimals: NoDecimals);

            Assert.Equal("min (10) is greater than max (5); a slider's min must not exceed its max.", plan.Error);
            Assert.False(plan.HasAny);
        }

        [Theory]
        [InlineData(1e30, double.NaN, "", -1, "min")]
        [InlineData(double.NaN, 1e30, "", -1, "max")]
        [InlineData(double.NaN, double.NaN, "abc", -1, "value")]
        [InlineData(double.NaN, double.NaN, "1e30", -1, "value")]
        [InlineData(double.NaN, double.NaN, "50", -1, "value")]
        [InlineData(double.NaN, double.NaN, "", 9, "decimals")]
        [InlineData(5, double.NaN, "", -1, "min")]
        [InlineData(10, 5, "", -1, "min")]
        [InlineData(double.NaN, -5, "", -1, "max")]
        public void ARefusedPlan_NamesTheArgumentToCorrect(double min, double max, string value, int decimals, string argument)
        {
            var plan = SliderConfig.Plan(min, max, value, decimals, currentMinimum: 0m, currentMaximum: 1m);

            Assert.NotNull(plan.Error);
            Assert.Equal(argument, plan.ErrorArgument);
        }

        [Fact]
        public void Plan_MinEqualToMax_IsAccepted()
        {
            Assert.Null(SliderConfig.Plan(min: 5, max: 5, value: NoValue, decimals: NoDecimals).Error);
        }

        [Fact]
        public void Plan_LoneMinAboveTheCurrentMax_IsRefused()
        {
            // A new slider is 0–1: min=5 alone would leave it with a min above its max.
            var plan = SliderConfig.Plan(min: 5, max: NoMax, value: NoValue, decimals: NoDecimals,
                currentMinimum: 0m, currentMaximum: 1m);

            Assert.NotNull(plan.Error);
            Assert.StartsWith("min (5) is greater than the slider's max (1)", plan.Error);
            Assert.Contains("pass max as well", plan.Error);
            Assert.False(plan.HasAny);
        }

        [Fact]
        public void Plan_LoneMaxBelowTheCurrentMin_IsRefused()
        {
            var plan = SliderConfig.Plan(min: NoMin, max: -5, value: NoValue, decimals: NoDecimals,
                currentMinimum: 0m, currentMaximum: 1m);

            Assert.NotNull(plan.Error);
            Assert.StartsWith("max (-5) is less than the slider's min (0)", plan.Error);
            Assert.Contains("pass min as well", plan.Error);
        }

        [Fact]
        public void Plan_BothBoundsReplacingTheCurrentRange_IsCheckedOnlyAgainstEachOther()
        {
            // min=5, max=10 on a 0–1 slider moves the whole range; the old max is irrelevant.
            var plan = SliderConfig.Plan(min: 5, max: 10, value: NoValue, decimals: NoDecimals,
                currentMinimum: 0m, currentMaximum: 1m);

            Assert.Null(plan.Error);
            Assert.Equal(5m, plan.Minimum);
            Assert.Equal(10m, plan.Maximum);
        }

        [Fact]
        public void Plan_NoBoundGiven_DoesNotJudgeAnAlreadyInvertedRange()
        {
            // The call does not move the range, so a value is still applied to such a slider.
            var plan = SliderConfig.Plan(NoMin, NoMax, "3", NoDecimals,
                currentMinimum: 10m, currentMaximum: 1m);

            Assert.Null(plan.Error);
            Assert.True(plan.SetValue);
        }

        // Grasshopper clamps a value into the slider's range, so one outside the range the call
        // leaves the slider with is refused: the slider would hold a number nobody asked for.

        [Theory]
        [InlineData("50", "Value 50 out of range [0, 1]")]
        [InlineData("-0.5", "Value -0.5 out of range [0, 1]")]
        [InlineData("1.0001", "Value 1.0001 out of range [0, 1]")]
        public void Plan_ValueOutsideTheCurrentRange_IsRefusedWithTheRange(string value, string error)
        {
            var plan = SliderConfig.Plan(NoMin, NoMax, value, NoDecimals, currentMinimum: 0m, currentMaximum: 1m);

            Assert.Equal(error, plan.Error);
            Assert.False(plan.HasAny);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("1")]
        [InlineData("0.5")]
        public void Plan_ValueWithinTheCurrentRange_BoundsIncluded_IsAccepted(string value)
        {
            var plan = SliderConfig.Plan(NoMin, NoMax, value, NoDecimals, currentMinimum: 0m, currentMaximum: 1m);

            Assert.Null(plan.Error);
            Assert.True(plan.SetValue);
        }

        [Fact]
        public void Plan_ValueIsJudgedAgainstThePassedRange_NotTheOneItReplaces()
        {
            var inside = SliderConfig.Plan(0, 100, "50", NoDecimals, 0m, 1m);
            var outside = SliderConfig.Plan(0, 100, "150", NoDecimals, 0m, 1m);

            Assert.Null(inside.Error);
            Assert.Equal(50m, inside.Value);
            Assert.Equal("Value 150 out of range [0, 100]", outside.Error);
            Assert.False(outside.HasAny);
        }

        [Fact]
        public void Plan_ValueIsJudgedAgainstOnePassedBoundAndOneCurrent()
        {
            Assert.Null(SliderConfig.Plan(NoMin, 10, "5", NoDecimals, 0m, 1m).Error);
            Assert.Equal("Value 0.2 out of range [0.5, 1]",
                SliderConfig.Plan(0.5, NoMax, "0.2", NoDecimals, 0m, 1m).Error);
        }

        [Fact]
        public void Plan_PassedRange_JudgesTheValue_WithNoCurrentBounds()
        {
            Assert.Equal("Value 11 out of range [0, 10]", SliderConfig.Plan(0, 10, "11", NoDecimals).Error);
        }

        [Theory]
        [InlineData("123456789.12345678")]    // the max: its double converts to a decimal just above it
        [InlineData("-123456789.12345678")]   // the min: just below it
        public void Plan_ValueEqualToABoundWithMoreDigitsThanTheConversionKeeps_IsTheBound(string value)
        {
            const decimal bound = 123456789.12345678m;
            var plan = SliderConfig.Plan(NoMin, NoMax, value, NoDecimals, -bound, bound);

            Assert.Null(plan.Error);
            Assert.True(plan.SetValue);
            Assert.Equal(value[0] == '-' ? -bound : bound, plan.Value);
        }

        [Fact]
        public void Plan_ValueEqualToABoundPassedInTheSameCall_IsTheStoredBound()
        {
            // A slider stores 3.14159265358979 for this max, just below the value as written.
            var atMax = SliderConfig.Plan(0, 3.141592653589793, "3.141592653589793", NoDecimals, 0m, 1m);
            var atMin = SliderConfig.Plan(-3.141592653589793, 0, "-3.141592653589793", NoDecimals, 0m, 1m);

            Assert.Null(atMax.Error);
            Assert.Equal(atMax.Maximum, atMax.Value);
            Assert.Null(atMin.Error);
            Assert.Equal(atMin.Minimum, atMin.Value);
        }

        [Fact]
        public void Plan_InvertedRequestedRange_IsReportedBeforeTheValue()
        {
            var plan = SliderConfig.Plan(min: 10, max: 5, value: "7", decimals: NoDecimals, 0m, 1m);

            Assert.StartsWith("min (10) is greater than max (5)", plan.Error);
        }

        [Fact]
        public void OutOfRangeError_ReadsTheSameUnderACommaDecimalCulture()
        {
            var before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("Value 2.5 out of range [0.25, 1.5]", SliderConfig.OutOfRangeError(2.5, 0.25m, 1.5m));
                Assert.Equal("Value 2.5 out of range [0.25, 1.5]",
                    SliderConfig.Plan(NoMin, NoMax, "2.5", NoDecimals, 0.25m, 1.5m).Error);
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        [Fact]
        public void Plan_LoneMinWithinTheCurrentRange_IsAccepted()
        {
            var plan = SliderConfig.Plan(min: 0.5, max: NoMax, value: NoValue, decimals: NoDecimals,
                currentMinimum: 0m, currentMaximum: 1m);

            Assert.Null(plan.Error);
            Assert.Equal(0.5m, plan.Minimum);
        }

        #region What a reply says about the stored value

        private static readonly SliderPrecision TwoDecimals = new SliderPrecision(SliderNumbers.Decimal, 2);

        [Theory]
        [InlineData("2.7", "2.7")]
        [InlineData("2.70", "2.7")]
        [InlineData("1,000", "1000")]
        [InlineData("0.1", "0.1")]
        [InlineData("123456789.12345678", "123456789.12345678")]
        [InlineData("0", "0")]
        // What a double computation leaves: 0.1 + 0.2, 1.1 * 3, 0.1 added ten times, 3 * -0.1.
        [InlineData("0.30000000000000004", "0.3")]
        [InlineData("3.3000000000000003", "3.3")]
        [InlineData("0.9999999999999999", "1")]
        [InlineData("-0.30000000000000004", "-0.3")]
        public void AddAdjustment_WhenTheSliderHoldsTheRequest_AddsNothing(string requested, string stored)
        {
            var reply = new System.Collections.Generic.Dictionary<string, object>();

            SliderConfig.AddAdjustment(reply, requested, decimal.Parse(stored, CultureInfo.InvariantCulture), TwoDecimals);

            Assert.Empty(reply);
        }

        [Fact]
        public void AddAdjustment_WhenTheSliderHoldsAnotherNumber_GivesBoth()
        {
            var reply = new System.Collections.Generic.Dictionary<string, object>();

            SliderConfig.AddAdjustment(reply, "0.126", 0.13m, TwoDecimals);

            Assert.Equal("0.126", reply["requested"]);
            Assert.StartsWith("Requested 0.126, but the slider holds 0.13:", (string)reply["note"]);
            Assert.Equal(2, reply.Count);
        }

        [Theory]
        [InlineData("0.30000001", "0.3")]
        [InlineData("0.0000000001", "0")]
        [InlineData("12345678901234567", "12345678901234600")]
        public void AddAdjustment_ReportsASmallDifferenceThatIsNotRoundingError(string requested, string stored)
        {
            var reply = new System.Collections.Generic.Dictionary<string, object>();

            SliderConfig.AddAdjustment(reply, requested, decimal.Parse(stored, CultureInfo.InvariantCulture), TwoDecimals);

            Assert.Equal(requested, reply["requested"]);
        }

        [Theory]
        [InlineData(SliderNumbers.Decimal, 7, "a slider keeps only what its range and precision allow. Change those with action='config' (min, max, decimals).")]
        [InlineData(SliderNumbers.Decimal, 8, "a slider keeps at most 8 decimal places and about 15 digits in all, and this one is set to 8.")]
        [InlineData(SliderNumbers.Whole, 1, "its slider type in Grasshopper holds only whole numbers, whatever its decimals. action='config' cannot change the type; use the number it holds, or add a new slider, which holds decimals.")]
        [InlineData(SliderNumbers.Even, 1, "its slider type in Grasshopper holds only even numbers, whatever its decimals. action='config' cannot change the type; use the number it holds, or add a new slider, which holds decimals.")]
        [InlineData(SliderNumbers.Odd, 1, "its slider type in Grasshopper holds only odd numbers, whatever its decimals. action='config' cannot change the type; use the number it holds, or add a new slider, which holds decimals.")]
        public void AddAdjustment_AdvisesOnlyWhatWorksOnThatSlider(SliderNumbers numbers, int decimals, string why)
        {
            var reply = new System.Collections.Generic.Dictionary<string, object>();

            SliderConfig.AddAdjustment(reply, "2.7", 3m, new SliderPrecision(numbers, decimals));

            Assert.Equal("Requested 2.7, but the slider holds 3: " + why, reply["note"]);
        }

        [Theory]
        [InlineData("3.00", "3")]
        [InlineData("0.00000001", "0.00000001")]
        [InlineData("-12.50", "-12.5")]
        [InlineData("0", "0")]
        [InlineData("79228162514264337593543950335", "79228162514264337593543950335")]
        public void NumberText_IsPlainAndInvariant(string number, string expected)
        {
            var before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(expected, SliderConfig.NumberText(decimal.Parse(number, CultureInfo.InvariantCulture)));
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        #endregion

        #region Changes: does a config call record anything

        private static bool Changes(SliderState held, SliderNumbers numbers = SliderNumbers.Decimal,
            double min = NoMin, double max = NoMax, string value = NoValue, int decimals = NoDecimals)
        {
            var plan = SliderConfig.Plan(min, max, value, decimals, held.Minimum, held.Maximum);
            Assert.Null(plan.Error);
            // Grasshopper's own rounding, by type.
            return SliderConfig.Changes(plan, held, numbers, (v, d) => numbers switch
            {
                SliderNumbers.Decimal => System.Math.Round(v, d, System.MidpointRounding.AwayFromZero),
                SliderNumbers.Whole => System.Math.Round(v, System.MidpointRounding.AwayFromZero),
                SliderNumbers.Even => 2m * System.Math.Round(v / 2m),
                _ => 2m * System.Math.Floor(v / 2m) + 1m
            });
        }

        private static readonly SliderState ZeroToTen = new SliderState(0m, 10m, 1, 5m);

        [Fact]
        public void Changes_IsFalse_WhenEveryNumberRoundsToTheOneHeld()
        {
            Assert.False(Changes(ZeroToTen, max: 10.04));
            Assert.False(Changes(ZeroToTen, min: -0.04));
            Assert.False(Changes(ZeroToTen, value: "5.04"));
            Assert.False(Changes(ZeroToTen, min: 0.01, max: 9.96, value: "4.96", decimals: 1));
            Assert.False(Changes(new SliderState(0m, 10m, 3, 5m), SliderNumbers.Whole, max: 10.4));
        }

        [Fact]
        public void Changes_IsFalse_WhenEverySettingIsTheOneHeld()
        {
            Assert.False(Changes(ZeroToTen));
            Assert.False(Changes(ZeroToTen, min: 0, max: 10, value: "5", decimals: 1));
            // Bounds that its precision does not fit, as a person can leave them, are not this call's to change.
            Assert.False(Changes(new SliderState(0.123m, 9.87m, 1, 5m), min: 0.123, decimals: 1));
        }

        [Fact]
        public void Changes_IgnoresABoundTheCallDoesNotName_EvenOneItsPrecisionDoesNotFit()
        {
            var unfit = new SliderState(0.123m, 9.87m, 1, 5m);

            Assert.False(Changes(unfit, value: "5.04"));
            Assert.False(Changes(new SliderState(0m, 9.87m, 1, 5m), min: 0.01));
            Assert.True(Changes(unfit, value: "5.1"));
            Assert.True(Changes(unfit, max: 9.9));
        }

        [Fact]
        public void Changes_IsTrue_ForEachSettingThatMoves()
        {
            Assert.True(Changes(ZeroToTen, max: 10.06));
            Assert.True(Changes(ZeroToTen, min: 0.05));
            Assert.True(Changes(ZeroToTen, value: "5.1"));
            Assert.True(Changes(ZeroToTen, decimals: 2));
            // The bound rounds to the one held only at the old precision.
            Assert.True(Changes(ZeroToTen, max: 10.04, decimals: 2));
            // The value is carried along by the new bound.
            Assert.True(Changes(ZeroToTen, max: 4));
        }

        [Theory]
        [InlineData(SliderNumbers.Whole, 3)]
        [InlineData(SliderNumbers.Even, 4)]
        public void Changes_KnowsThatTheMaximumStaysAboveTheMinimum(SliderNumbers numbers, int heldMaximum)
        {
            var held = new SliderState(2m, heldMaximum, 0, 2m);

            // Grasshopper puts the maximum back where it was.
            Assert.False(Changes(held, numbers, max: 2));
            Assert.True(Changes(held, numbers, max: heldMaximum + 2));
        }

        [Fact]
        public void Changes_AnInvertedRange_IsPutRightByANewValue()
        {
            Assert.True(Changes(new SliderState(10m, 0m, 1, 5m), value: "6"));
        }

        #endregion

        #region A slider's own expression

        [Fact]
        public void AddExpression_TellsTheResultFromTheNumberSet()
        {
            var reply = new System.Collections.Generic.Dictionary<string, object> { ["value"] = 10.0 };

            SliderConfig.AddExpression(reply, "x*2", 5m);

            Assert.Equal("{\"value\":10.0,\"expression\":\"x*2\",\"sliderValue\":5.0}", Newtonsoft.Json.JsonConvert.SerializeObject(reply));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void AddExpression_AddsNothing_WhenThereIsNone(string expression)
        {
            var reply = new System.Collections.Generic.Dictionary<string, object>();

            SliderConfig.AddExpression(reply, expression, 5m);

            Assert.Empty(reply);
        }

        #endregion
    }
}
