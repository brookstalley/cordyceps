using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// What would make a sweep's row untrue: an object that holds old data back between the control
    /// and what is read, and a recompute the sweep did not ask for.
    /// </summary>
    public class SweepWatchTests
    {
        private static readonly Guid DataSignal = new Guid("cdeb9d41-399a-4447-baea-e520ca743e9f");

        private static SweepObject Plain(string name = "Addition") => new SweepObject { Id = Guid.NewGuid(), Name = name, IsOwnLibrary = true };

        [Fact]
        public void Upstream_ReachesEveryFeeder_AndTheStartItself_AndEndsOnALoop()
        {
            // W and B feed M, M feeds Area; X feeds nothing that is read. M and Loop feed each other.
            var sources = new Dictionary<string, string[]>
            {
                ["Area"] = new[] { "M" }, ["M"] = new[] { "W", "B", "Loop" }, ["Loop"] = new[] { "M" }, ["Other"] = new[] { "X" }
            };
            var found = SweepHeld.Upstream(new[] { "Area" }, o => sources.TryGetValue(o, out var s) ? s : new string[0]);
            Assert.Equal(new[] { "Area", "B", "Loop", "M", "W" }, found.OrderBy(o => o, StringComparer.Ordinal));

            // A dam is reached, and what lies behind it is not.
            found = SweepHeld.Upstream(new[] { "Area" }, o => sources.TryGetValue(o, out var s) ? s : new string[0], stopAt: o => o == "M");
            Assert.Equal(new[] { "Area", "M" }, found.OrderBy(o => o, StringComparer.Ordinal));
        }

        [Fact]
        public void ADam_HoldsBack_DisabledOrNot()
        {
            Assert.Contains("Data Dam", SweepHeld.Why(new SweepObject { IsOwnLibrary = true, DamHolds = true }));
            Assert.NotNull(SweepHeld.Why(new SweepObject { IsOwnLibrary = true, DamHolds = true, Disabled = true }));
            Assert.Contains("Data Signal", SweepHeld.Why(new SweepObject { IsOwnLibrary = true, TypeId = DataSignal }));
        }

        [Fact]
        public void ARecorder_NeverGivesOneValuesResultAlone_UnlessDisabled()
        {
            Assert.Contains("every value so far", SweepHeld.Why(new SweepObject { IsRecorder = true, Records = true }));
            Assert.Contains("recorded earlier", SweepHeld.Why(new SweepObject { IsRecorder = true }));
            // Disabled, it gives nothing, and nothing is not another value's result.
            Assert.Null(SweepHeld.Why(new SweepObject { IsRecorder = true, Disabled = true }));
        }

        [Fact]
        public void WhatPassesEachValueOn_HoldsNothingBack()
        {
            Assert.Null(SweepHeld.Why(Plain()));
            Assert.Null(SweepHeld.Why(new SweepObject { IsScript = true }));
            Assert.Null(SweepHeld.Why(new SweepObject { Disabled = true, IsOwnLibrary = true }));
        }

        [Fact]
        public void Refusal_NamesWhatHoldsBack_AndSaysItCannotBeAllowed()
        {
            var dam = new SweepObject { Id = Guid.NewGuid(), Name = "Dam", IsOwnLibrary = true, DamHolds = true };
            var refusal = JObject.Parse(SweepHeld.Refusal(new[] { Plain(), dam }));

            Assert.Equal(new[] { "success", "error", "heldBack" }, refusal.Properties().Select(p => p.Name));
            Assert.False((bool)refusal["success"]);
            Assert.StartsWith("Nothing was changed. The 1 object(s) in heldBack", (string)refusal["error"]);
            Assert.Contains("allowSideEffects does not change this", (string)refusal["error"]);
            var named = Assert.Single(refusal["heldBack"]);
            Assert.Equal(dam.Id.ToString(), (string)named["id"]);
            Assert.Equal("Dam", (string)named["name"]);
            Assert.Contains("not set to Always", (string)named["why"]);

            Assert.Null(SweepHeld.Refusal(new[] { Plain() }));
        }

        [Fact]
        public void Watch_NamesWhereTheChainBegan_AndIgnoresTheSweepsOwnChanges()
        {
            var watch = new SweepWatch();
            watch.Own(() => { watch.Expired("Width", swept: true); watch.Expired("Depth", swept: false); });
            Assert.Null(watch.Input);
            Assert.Null(watch.Swept);

            // Depth feeds Height: Grasshopper expires what follows first, then the object itself.
            watch.Expired("Height", swept: false);
            watch.Expired("Depth", swept: false);
            Assert.Equal("Depth", watch.Input);
            Assert.Null(watch.Swept);
            watch.Expired("Area", swept: true);
            watch.Expired("Solver", swept: true);
            Assert.Equal("Solver", watch.Swept);
        }

        [Fact]
        public void Watch_AnInputAccountsForTheSweptObjectsItsChainNamedFirst()
        {
            // Depth and Width both feed Area.
            var watch = new SweepWatch();
            watch.Expired("Area", swept: true);
            watch.Expired("Depth", swept: false);
            Assert.Equal("Depth", watch.Input);
            Assert.Null(watch.Swept);

            // A later chain that begins in the swept part is one of its own.
            watch.Expired("Solver", swept: true);
            Assert.Equal("Solver", watch.Swept);
        }

        [Theory]
        [InlineData(false, null, false)]
        [InlineData(false, 1500, false)]
        [InlineData(false, 2500, true)]
        [InlineData(true, 100, true)]
        public void UiHeld_IsACallsOwnWork_OrTwoMissedHeartbeats(bool work, int? age, bool held) =>
            Assert.Equal(held, SweepPlan.UiHeld(new HostStatus { UiWorkInProgress = work, HeartbeatAgeMs = age }));

        [Fact]
        public void Watch_ListensAgain_AfterAChangeOfTheSweepsOwnThrew()
        {
            var watch = new SweepWatch();
            Assert.Throws<InvalidOperationException>(() => watch.Own(() => throw new InvalidOperationException()));
            watch.Expired("Depth", swept: false);
            Assert.Equal("Depth", watch.Input);
        }
    }
}
