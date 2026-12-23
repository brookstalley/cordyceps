using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Unit tests for <see cref="ControlChange"/>, how <c>set</c> changes a control: how text is
    /// read for each kind of control, when a change is recorded and written, and how a control is
    /// put back. The texts and the reply are the contract of <c>gh_canvas(action='set')</c>, so they
    /// are literals here.
    /// </summary>
    public class ControlChangeTests
    {
        /// <summary>
        /// A control that keeps what it is given, except that a slider can round, as Grasshopper's
        /// does.
        /// </summary>
        private sealed class FakeControl : IControl
        {
            private ControlState _state;

            public FakeControl(ControlKind kind, ControlState state)
            {
                Kind = kind;
                _state = state;
            }

            public ControlKind Kind { get; }
            public decimal Minimum { get; set; }
            public decimal Maximum { get; set; } = 10m;
            public int? Decimals { get; set; }
            public SliderNumbers Numbers { get; set; }
            public SliderPrecision Precision => new SliderPrecision(Numbers, Decimals ?? SliderConfig.MaxDecimals);
            public IReadOnlyList<(string Name, string Value)> Items { get; set; }
            public List<string> Log { get; } = new List<string>();

            public ControlState Read() => _state;

            public void Write(ControlState state)
            {
                Log.Add("write");
                _state = Fit(state);
            }

            public ControlState Fit(ControlState state) => Decimals.HasValue
                ? ControlState.OfNumber(Math.Round(state.Number, Decimals.Value, MidpointRounding.AwayFromZero))
                : state;

            public ControlState Apply(ControlChange change) => change.Apply(() => Log.Add("record"));
        }

        private static FakeControl Slider(decimal value) => new FakeControl(ControlKind.Slider, ControlState.OfNumber(value));

        private static FakeControl Panel(string text) => new FakeControl(ControlKind.Panel, ControlState.OfText(text));

        private static FakeControl Formula(string text) => new FakeControl(ControlKind.Expression, ControlState.OfText(text));

        private static FakeControl Toggle(bool on) => new FakeControl(ControlKind.Toggle, ControlState.OfToggle(on));

        private static FakeControl List(params int[] selected) =>
            new FakeControl(ControlKind.ValueList, ControlState.OfSelection(selected))
            {
                Items = new[] { ("Low", "1"), ("Mid", "2"), ("High", "3") }
            };

        private static ControlChange Plan(IControl control, string value)
        {
            Assert.True(ControlChange.TryPlan(control, value, out var change, out var error), error);
            Assert.Null(error);
            return change;
        }

        private static string Refusal(IControl control, string value)
        {
            Assert.False(ControlChange.TryPlan(control, value, out var change, out var error));
            Assert.Null(change);
            return error;
        }

        #region Reading text

        [Theory]
        [InlineData("2.5", "2.5")]
        [InlineData("1e1", "10")]
        [InlineData(" 7 ", "7")]
        [InlineData("0", "0")]
        [InlineData("10", "10")]
        public void Slider_ReadsAnInvariantNumberWithinItsRange(string value, string expected)
        {
            Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Plan(Slider(1m), value).Target.Number);
        }

        [Theory]
        [InlineData("abc", "Invalid number: abc")]
        [InlineData("", "Invalid number: ")]
        [InlineData(null, "Invalid number: ")]
        [InlineData("NaN", "Invalid number: NaN")]
        [InlineData("Infinity", "Invalid number: Infinity")]
        [InlineData("10.5", "Value 10.5 out of range [0, 10]")]
        [InlineData("-1", "Value -1 out of range [0, 10]")]
        [InlineData("1e30", "Value 1E+30 out of range [0, 10]")]
        public void Slider_RefusesWhatItCannotHold(string value, string expected)
        {
            Assert.Equal(expected, Refusal(Slider(1m), value));
        }

        [Fact]
        public void Slider_WithAnInvertedRange_TakesNoValue()
        {
            var slider = Slider(1m);
            slider.Minimum = 10m;
            slider.Maximum = 1m;

            Assert.Equal("Value 3 out of range [10, 1]", Refusal(slider, "3"));
        }

        [Fact]
        public void Slider_TakesItsOwnBoundWithMoreDigitsThanTheConversionKeeps()
        {
            var slider = Slider(1m);
            slider.Maximum = 123456789.12345678m;

            Assert.Equal(123456789.12345678m, Plan(slider, "123456789.12345678").Target.Number);
        }

        [Theory]
        [InlineData("true", true)]
        [InlineData("YES", true)]
        [InlineData("1", true)]
        [InlineData("false", false)]
        [InlineData("no", false)]
        [InlineData("0", false)]
        public void Toggle_ReadsTheWordsForTrueAndFalse(string value, bool expected)
        {
            Assert.Equal(expected, Plan(Toggle(!expected), value).Target.On);
        }

        [Fact]
        public void Toggle_RefusesAnyOtherWord()
        {
            Assert.Equal("Invalid toggle value: 'on'. Use true/false, 1/0, or yes/no.", Refusal(Toggle(false), "on"));
        }

        [Theory]
        [InlineData("Mid", 1)]
        [InlineData("mid", 1)]
        [InlineData("3", 2)]
        public void ValueList_FindsAnItemByNameOrValue_AndSelectsOnlyIt(string value, int expected)
        {
            Assert.Equal(new[] { expected }, Plan(List(0, 1), value).Target.Selected);
        }

        [Fact]
        public void ValueList_TakesTheFirstItemThatMatchesEitherWay()
        {
            var list = List();
            list.Items = new[] { ("A", "B"), ("B", "x") };

            Assert.Equal(new[] { 0 }, Plan(list, "B").Target.Selected);
        }

        [Fact]
        public void ValueList_RefusesAnUnknownItem_AndListsTheNames()
        {
            Assert.Equal("Value 'Max' not found in list. Available: Low, Mid, High", Refusal(List(0), "Max"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("  two\nlines ")]
        public void Panel_TakesAnyTextAsIs(string value)
        {
            Assert.Equal(value, Plan(Panel("before"), value).Target.Text);
        }

        [Theory]
        [InlineData("-x*2")]
        [InlineData("If(x ≤ 1, \"a\", y)")]
        [InlineData("x *")]
        [InlineData("")]
        public void Expression_TakesAnyFormulaAsIs_IncludingOneThatWillNotParse(string value)
        {
            Assert.Equal(value, Plan(Formula("x"), value).Target.Text);
        }

        #endregion

        #region Applying

        [Fact]
        public void Apply_RecordsBeforeItWrites_AndReturnsWhatTheControlHolds()
        {
            var slider = Slider(1m);

            var held = slider.Apply(Plan(slider, "4"));

            Assert.Equal(new[] { "record", "write" }, slider.Log);
            Assert.Equal(4m, held.Number);
        }

        [Fact]
        public void Apply_ReturnsTheStoredValue_NotTheRequestedOne()
        {
            var slider = Slider(1m);
            slider.Decimals = 0;

            Assert.Equal(3m, slider.Apply(Plan(slider, "2.7")).Number);
        }

        public static IEnumerable<object[]> Unchanged() => new[]
        {
            new object[] { Slider(2.50m), "2.5" },
            new object[] { Panel("same"), "same" },
            new object[] { Panel(null), "" },
            new object[] { Formula("-x*2"), "-x*2" },
            new object[] { Toggle(true), "yes" },
            new object[] { List(1), "Mid" },
        };

        [Theory]
        [MemberData(nameof(Unchanged))]
        public void Apply_OfTheValueAlreadyHeld_NeitherRecordsNorWrites(object control, string value)
        {
            var fake = (FakeControl)control;

            fake.Apply(Plan(fake, value));

            Assert.Empty(fake.Log);
        }

        [Fact]
        public void Apply_OfAValueThatRoundsToTheOneHeld_NeitherRecordsNorWrites()
        {
            var slider = Slider(3m);
            slider.Decimals = 0;

            Assert.Equal(3m, slider.Apply(Plan(slider, "2.7")).Number);
            Assert.Empty(slider.Log);
        }

        [Theory]
        [InlineData("3", false)]
        [InlineData("2.7", false)]
        [InlineData("3.6", true)]
        public void Changes_IsFalse_ForWhatTheControlHoldsOrWouldRoundToIt(string value, bool expected)
        {
            var slider = Slider(3m);
            slider.Decimals = 0;

            Assert.Equal(expected, ControlChange.Changes(slider, Plan(slider, value).Target));
        }

        [Fact]
        public void Changes_IsFalse_WhenTheHeldValueIsFinerThanTheControlWouldNowKeep()
        {
            // A slider whose decimals were lowered keeps its old value until it is written again.
            var slider = Slider(2.55m);
            slider.Decimals = 1;

            Assert.False(ControlChange.Changes(slider, ControlState.OfNumber(2.55m)));
        }

        [Fact]
        public void Apply_SelectingOneOfSeveralSelectedItems_IsAChange()
        {
            var list = List(0, 1);

            Assert.Equal(new[] { 1 }, list.Apply(Plan(list, "Mid")).Selected);
            Assert.Equal(new[] { "record", "write" }, list.Log);
        }

        [Fact]
        public void Apply_DoesNotWrite_WhenRecordingFails()
        {
            var slider = Slider(1m);

            Assert.Throws<InvalidOperationException>(() =>
                Plan(slider, "4").Apply(() => throw new InvalidOperationException()));
            Assert.Equal(1m, slider.Read().Number);
        }

        [Fact]
        public void TwoChangesToOneControl_PlannedTogether_ActInOrder()
        {
            // The second asks for the value held when both were planned. Deciding "unchanged" then
            // would skip it and leave the first one's value.
            var slider = Slider(3m);
            var first = Plan(slider, "5");
            var second = Plan(slider, "3");

            slider.Apply(first);
            slider.Apply(second);

            Assert.Equal(3m, slider.Read().Number);
        }

        #endregion

        #region Putting a control back

        [Fact]
        public void ToCurrent_RestoresTheControl_WhenAStepThrows()
        {
            var slider = Slider(2.25m);

            void Sweep()
            {
                var original = ControlChange.ToCurrent(slider);
                try
                {
                    slider.Apply(Plan(slider, "9"));
                    throw new TimeoutException();
                }
                finally
                {
                    slider.Apply(original);
                }
            }

            Assert.Throws<TimeoutException>(Sweep);
            Assert.Equal(2.25m, slider.Read().Number);
        }

        [Fact]
        public void ToCurrent_RestoresEverySelectedItem()
        {
            var list = List(0, 2);
            var original = ControlChange.ToCurrent(list);

            list.Apply(Plan(list, "Mid"));
            list.Apply(original);

            Assert.Equal(new[] { 0, 2 }, list.Read().Selected);
        }

        [Fact]
        public void ToCurrent_RestoresAnEmptySelection()
        {
            var list = List();
            var original = ControlChange.ToCurrent(list);

            list.Apply(Plan(list, "Mid"));
            list.Apply(original);

            Assert.Empty(list.Read().Selected);
        }

        [Fact]
        public void ToCurrent_AppliedToAnUntouchedControl_WritesNothing()
        {
            var toggle = Toggle(true);

            toggle.Apply(ControlChange.ToCurrent(toggle));

            Assert.Empty(toggle.Log);
        }

        [Fact]
        public void ARestoreTheControlDoesNotTakeExactly_ShowsInWhatIsReadBack()
        {
            // A slider can hold a value finer than its decimals when the decimals were lowered later.
            var slider = Slider(2.7m);
            slider.Decimals = 0;
            var original = ControlChange.ToCurrent(slider);

            slider.Apply(Plan(slider, "5"));
            var held = slider.Apply(original);

            Assert.NotEqual(original.Target, held);
        }

        #endregion

        #region Reply

        private static string SetReply(FakeControl control, string type, string value)
        {
            var change = Plan(control, value);
            return JsonConvert.SerializeObject(change.Reply("the-id", type, value, control.Apply(change)));
        }

        public static IEnumerable<object[]> EchoedKinds() => new[]
        {
            new object[] { Panel(""), "Panel", "a\"b", "a\\\"b" },
            new object[] { Toggle(false), "Boolean Toggle", "yes", "yes" },
            new object[] { List(0), "Value List", "mid", "mid" },
        };

        [Theory]
        [MemberData(nameof(EchoedKinds))]
        public void Reply_OfAKindThatHoldsWhatItIsGiven_KeepsTheCallersSpelling(object control, string type, string value, string json)
        {
            Assert.Equal(
                "{\"success\":true,\"id\":\"the-id\",\"type\":\"" + type + "\",\"value\":\"" + json + "\"}",
                SetReply((FakeControl)control, type, value));
        }

        [Theory]
        [InlineData("4", "4")]
        [InlineData("2.50", "2.5")]
        [InlineData("1e1", "10")]
        public void Reply_OfASliderThatHoldsTheRequest_IsTheNumberAndNothingMore(string value, string stored)
        {
            Assert.Equal(
                "{\"success\":true,\"id\":\"the-id\",\"type\":\"Number Slider\",\"value\":\"" + stored + "\"}",
                SetReply(Slider(1m), "Number Slider", value));
        }

        [Fact]
        public void Reply_OfASliderThatRounded_GivesTheStoredNumber_AndSaysSo()
        {
            var slider = Slider(1m);
            slider.Decimals = 0;

            Assert.Equal(
                "{\"success\":true,\"id\":\"the-id\",\"type\":\"Number Slider\",\"value\":\"3\",\"requested\":\"2.7\"," +
                "\"note\":\"Requested 2.7, but the slider holds 3: a slider keeps only what its range and precision allow. " +
                "Change those with action='config' (min, max, decimals).\"}",
                SetReply(slider, "Number Slider", "2.7"));
        }

        [Fact]
        public void Reply_OfAWholeNumberSlider_DoesNotAdviseRaisingDecimals()
        {
            var slider = Slider(1m);
            slider.Decimals = 0;
            slider.Numbers = SliderNumbers.Whole;

            var reply = SetReply(slider, "Number Slider", "2.7");

            Assert.Contains("holds only whole numbers", reply);
            Assert.DoesNotContain("(min, max, decimals)", reply);
        }

        [Fact]
        public void Reply_OfAnExpression_GivesTheFormulaReadBack()
        {
            var formula = Formula("x");
            var change = Plan(formula, "-x*2");

            Assert.Equal(
                "{\"success\":true,\"id\":\"the-id\",\"type\":\"Expression\",\"value\":\"stored\"}",
                JsonConvert.SerializeObject(change.Reply("the-id", "Expression", "-x*2", ControlState.OfText("stored"))));
        }

        [Fact]
        public void Reply_SaysSo_WhenTheRoundedValueWasAlreadyHeld()
        {
            var slider = Slider(3m);
            slider.Decimals = 0;

            Assert.Contains("\"requested\":\"2.7\"", SetReply(slider, "Number Slider", "2.7"));
        }

        #endregion
    }
}
