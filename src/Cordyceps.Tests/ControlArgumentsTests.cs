using System;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>The settings only one kind of object uses are refused for the others, naming each.</summary>
    public class ControlArgumentsTests
    {
        private static string[] Unused(JObject reply)
        {
            Assert.False((bool)reply["success"]);
            Assert.Equal("unused_argument", (string)reply["code"]);
            return reply["unused"].Select(u => (string)u).ToArray();
        }

        [Fact]
        public void OnlyTheSettingsACallGives_AreNamed()
        {
            Assert.Empty(ControlArguments.SliderSettings(double.NaN, double.NaN, null, -1));
            Assert.Empty(ControlArguments.SliderSettings(double.NaN, double.NaN, "", -1));
            Assert.Equal(new[] { "min", "max", "value", "decimals" }, ControlArguments.SliderSettings(0, 0, "0", 0));
        }

        [Fact]
        public void SliderSettings_AreRefusedWhenAddingAnythingElse()
        {
            Assert.Null(ControlArguments.RefuseOnAdd("Panel", Array.Empty<string>()));

            var reply = ControlArguments.RefuseOnAdd("Panel", new[] { "value" });
            Assert.Equal(new[] { "value" }, Unused(reply));
            Assert.Contains("when adding 'Panel'", (string)reply["error"]);
            Assert.Contains("Number Slider only", (string)reply["error"]);
            Assert.Contains("action='set'", (string)reply["error"]);

            reply = ControlArguments.RefuseOnAdd("Circle", new[] { "min", "max", "decimals" });
            Assert.Equal(new[] { "min", "max", "decimals" }, Unused(reply));
            Assert.DoesNotContain("action='set'", (string)reply["error"]);
        }

        [Fact]
        public void Items_AreRefusedOnASlider()
        {
            Assert.Null(ControlArguments.RefuseOnSlider(null));
            Assert.Null(ControlArguments.RefuseOnSlider(""));
            Assert.Equal(new[] { "items" }, Unused(ControlArguments.RefuseOnSlider("[]")));
        }

        [Fact]
        public void SliderSettings_AreRefusedOnAValueList()
        {
            Assert.Null(ControlArguments.RefuseOnValueList(Array.Empty<string>()));
            var reply = ControlArguments.RefuseOnValueList(new[] { "max", "value" });
            Assert.Equal(new[] { "max", "value" }, Unused(reply));
            Assert.StartsWith("'max', 'value' are not used on a value list", (string)reply["error"]);
        }
    }
}
