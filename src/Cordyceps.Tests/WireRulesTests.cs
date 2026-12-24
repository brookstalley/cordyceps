using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Canvas;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// The wires gh_wire refuses although both ports exist: <see cref="WireLoopCheck"/> finds the
    /// loop a wire would close, over the canvas plus the wires the same call has already accepted,
    /// and <see cref="WireRefusal"/> words each refusal.
    /// </summary>
    public class WireRulesTests
    {
        /// <summary>A canvas of single-letter objects, written as the wires on it: <c>"A>B B>C"</c>.</summary>
        private sealed class Canvas
        {
            private readonly Dictionary<Guid, List<Guid>> _feeders = new Dictionary<Guid, List<Guid>>();
            public int Reads { get; private set; }

            public Canvas(string wires = "")
            {
                foreach (var wire in wires.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    Wire(Id(wire[0]), Id(wire[2]));
            }

            public void Wire(Guid from, Guid to)
            {
                if (!_feeders.TryGetValue(to, out var list)) _feeders[to] = list = new List<Guid>();
                list.Add(from);
            }

            public WireLoopCheck Check() => new WireLoopCheck(id =>
            {
                Reads++;
                return _feeders.TryGetValue(id, out var list) ? list : null;
            });
        }

        private static Guid Id(char letter) => new Guid(letter, 0, 0, new byte[8]);

        private static Guid Id(int n) => new Guid(n, 1, 0, new byte[8]);

        private static string Letters(WireLoop loop) =>
            loop == null ? null : string.Concat(loop.Path.Select(id => (char)BitConverter.ToInt32(id.ToByteArray(), 0)));

        [Fact]
        public void AnObjectWiredToItselfIsALoopOfOne()
        {
            var loop = new Canvas().Check().Find(Id('A'), Id('A'));

            Assert.Equal("A", Letters(loop));
            Assert.False(loop.UsesAcceptedWires);
        }

        [Theory]
        // canvas, wire from, wire to, the loop from the target round to the source
        [InlineData("A>B", 'B', 'A', "AB")]
        [InlineData("A>B B>C C>D", 'D', 'A', "ABCD")]
        [InlineData("A>B B>C C>D", 'D', 'B', "BCD")]
        [InlineData("A>B B>C C>D A>D", 'D', 'A', "AD")] // the shortest way round
        [InlineData("X>B A>B Y>C B>C", 'C', 'A', "ABC")] // other feeders are searched and left out
        public void AWireBackUpstreamClosesALoop(string wires, char from, char to, string expected)
        {
            var loop = new Canvas(wires).Check().Find(Id(from), Id(to));

            Assert.Equal(expected, Letters(loop));
            Assert.False(loop.UsesAcceptedWires);
        }

        [Theory]
        [InlineData("", 'A', 'B')]
        [InlineData("A>B", 'A', 'B')] // the wire is already there
        [InlineData("A>B B>C", 'A', 'C')] // a shortcut downstream
        [InlineData("A>B A>C B>D", 'C', 'D')] // a diamond
        [InlineData("A>B C>D", 'D', 'A')] // separate chains joined end to start
        public void AWireDownstreamOrAcrossIsNotALoop(string wires, char from, char to)
        {
            Assert.Null(new Canvas(wires).Check().Find(Id(from), Id(to)));
        }

        [Fact]
        public void TwoWiresOfOneCallThatOnlyLoopTogetherAreCaughtAtTheSecond()
        {
            var check = new Canvas().Check();

            Assert.Null(check.Find(Id('A'), Id('B')));
            check.Accept(Id('A'), Id('B'));

            var loop = check.Find(Id('B'), Id('A'));
            Assert.Equal("AB", Letters(loop));
            Assert.True(loop.UsesAcceptedWires);
        }

        [Fact]
        public void ALoopThroughBothCanvasAndAcceptedWiresIsFoundAndSaysSo()
        {
            // B>C is on the canvas; A>B and C>D are this call's.
            var check = new Canvas("B>C").Check();
            check.Accept(Id('A'), Id('B'));
            check.Accept(Id('C'), Id('D'));

            var loop = check.Find(Id('D'), Id('A'));

            Assert.Equal("ABCD", Letters(loop));
            Assert.True(loop.UsesAcceptedWires);
        }

        [Fact]
        public void AcceptingAWireTheCanvasAlreadyHasDoesNotBlameThisCall()
        {
            var check = new Canvas("A>B").Check();
            check.Accept(Id('A'), Id('B'));

            Assert.False(check.Find(Id('B'), Id('A')).UsesAcceptedWires);
        }

        [Fact]
        public void AWireThatWasOnlyAskedAboutIsNotCounted()
        {
            // A refused entry is never accepted, so it must not make a later valid one look like a loop.
            var check = new Canvas("A>B").Check();

            Assert.NotNull(check.Find(Id('B'), Id('A')));
            Assert.Null(check.Find(Id('A'), Id('C')));
            check.Accept(Id('A'), Id('C'));
            Assert.Null(check.Find(Id('C'), Id('B')));
        }

        [Fact]
        public void ALoopAlreadyUpstreamEndsTheWalkAndBlocksOnlyItself()
        {
            // B and C feed each other. Wiring out of that loop is not closing one.
            var canvas = new Canvas("A>B C>B B>C");

            Assert.Null(canvas.Check().Find(Id('C'), Id('D')));
            Assert.Equal("ABC", Letters(canvas.Check().Find(Id('C'), Id('A'))));
        }

        [Fact]
        public void AVeryLongChainIsWalkedWithoutRecursionAndEachObjectIsReadOnce()
        {
            const int length = 100_000;
            var canvas = new Canvas();
            for (int i = 1; i < length; i++) canvas.Wire(Id(i - 1), Id(i));
            var check = canvas.Check();

            Assert.Equal(length, check.Find(Id(length - 1), Id(0)).Path.Count);
            Assert.Null(check.Find(Id(length - 1), Id(length)));
            Assert.Equal(length, canvas.Reads);
        }

        [Fact]
        public void TakesNoInput_NamesTheObjectAndItsTypeAndWhatToDo()
        {
            var text = WireRefusal.TakesNoInput("Radius", "Number Slider");

            Assert.StartsWith("'Radius' is a Number Slider, which takes no input wire", text);
            Assert.Contains("gh_canvas(action='set')", text);
        }

        [Fact]
        public void GivesNoOutput_NamesTheObjectAndItsType()
        {
            Assert.StartsWith("'Graph' is a Quick Graph, which gives no output wire",
                WireRefusal.GivesNoOutput("Graph", "Quick Graph"));
        }

        [Fact]
        public void ClosesLoop_PrintsTheWayRoundBackToTheStart()
        {
            var text = WireRefusal.ClosesLoop(new[] { "A", "B", "C" }, usesAcceptedWires: false);

            Assert.StartsWith("This wire closes a loop: A → B → C → A. ", text);
            Assert.DoesNotContain("earlier entries", text);
        }

        [Fact]
        public void ClosesLoop_SaysWhenThisCallWiredPartOfIt()
        {
            Assert.Contains("A → B → A (part of it is wired by earlier entries of this call).",
                WireRefusal.ClosesLoop(new[] { "A", "B" }, usesAcceptedWires: true));
        }

        [Fact]
        public void ClosesLoop_OfOneObject_SaysItWouldFeedItself()
        {
            Assert.StartsWith("This wire would feed Sum (Addition) its own output. ",
                WireRefusal.ClosesLoop(new[] { "Sum (Addition)" }, usesAcceptedWires: false));
        }
    }

    /// <summary>
    /// A wire that closes a loop is refused unless the caller asks for it. The decision is
    /// <see cref="WireLoopPolicy"/>'s, over the loops <see cref="WireLoopCheck"/> finds; these run both
    /// the way <c>connect</c> does, entry by entry with each accepted wire counted for the next.
    /// </summary>
    public class WireLoopPolicyTests
    {
        private static Guid Id(char letter) => new Guid(letter, 0, 0, new byte[8]);

        private static string Name(Guid id) => ((char)BitConverter.ToInt32(id.ToByteArray(), 0)).ToString();

        /// <summary>The replies of a bulk call over an empty canvas: each entry is "from>to", judged in order.</summary>
        private static List<WireLoopVerdict> Bulk(string entries, bool allowLoop)
        {
            var check = new WireLoopCheck(_ => null);
            var replies = new List<WireLoopVerdict>();
            foreach (var entry in entries.Split(' '))
            {
                var (from, to) = (Id(entry[0]), Id(entry[2]));
                var loop = check.Find(from, to);
                var verdict = loop == null
                    ? null
                    : WireLoopPolicy.Judge(loop, loop.Path.Select(Name).ToList(), allowLoop, sameParameter: false);
                replies.Add(verdict);
                if (verdict == null || verdict.Refusal == null) check.Accept(from, to);
            }
            return replies;
        }

        [Fact]
        public void TwoEntriesThatOnlyLoopTogether_SecondIsRefusedWithoutTheArgument_AndNamesIt()
        {
            var replies = Bulk("A>B B>A", allowLoop: false);

            Assert.Null(replies[0]);
            Assert.NotNull(replies[1].Refusal);
            Assert.Null(replies[1].ClosedLoop);
            Assert.Contains("A → B → A (part of it is wired by earlier entries of this call)", replies[1].Refusal);
            Assert.EndsWith("If you want the loop, gh_wire(action='connect') makes it with allowLoop=true", replies[1].Refusal);
        }

        [Fact]
        public void TwoEntriesThatOnlyLoopTogether_AreBothWiredWithTheArgument_AndTheSecondNamesTheLoop()
        {
            var replies = Bulk("A>B B>A", allowLoop: true);

            Assert.Null(replies[0]);
            Assert.Null(replies[1].Refusal);
            Assert.Equal("A → B → A (part of it is wired by earlier entries of this call)", replies[1].ClosedLoop);
        }

        [Fact]
        public void TheArgumentCoversEveryEntryOfTheCall()
        {
            // B>A closes a loop with A>B; C>C feeds itself. One flag lets both through.
            var replies = Bulk("A>B B>A C>C", allowLoop: true);

            Assert.All(replies.Skip(1), r => Assert.Null(r.Refusal));
            Assert.Equal("C feeds itself", replies[2].ClosedLoop);
        }

        [Fact]
        public void AnAllowedLoopIsReportedInOneFieldAndNothingElse()
        {
            var verdict = WireLoopPolicy.Judge(OneObjectLoop(), new[] { "Sum (Addition)", "Hoop (HoopSnake)" }, allowLoop: true, sameParameter: false);

            Assert.Equal("Sum (Addition) → Hoop (HoopSnake) → Sum (Addition)", verdict.ClosedLoop);
            Assert.Null(verdict.Refusal);
        }

        [Fact]
        public void AParameterWiredToItself_IsRefusedWhateverIsAsked_AndOffersNothingItCannotDo()
        {
            var loop = OneObjectLoop();

            var plain = WireLoopPolicy.Judge(loop, new[] { "Count" }, allowLoop: false, sameParameter: true);
            Assert.DoesNotContain("allowLoop", plain.Refusal);
            Assert.DoesNotContain("ignores", plain.Refusal);

            var asked = WireLoopPolicy.Judge(loop, new[] { "Count" }, allowLoop: true, sameParameter: true);
            Assert.Null(asked.ClosedLoop);
            Assert.EndsWith("Grasshopper ignores a wire from a parameter to itself, so none can be made", asked.Refusal);
            Assert.DoesNotContain("allowLoop", asked.Refusal);
        }

        [Fact]
        public void TheRefusalWithoutTheArgument_IsTheOneThatNamesItMinusItsLastSentence()
        {
            var names = new[] { "A", "B" };
            var without = WireRefusal.ClosesLoop(names, usesAcceptedWires: false);
            var with = WireRefusal.ClosesLoop(names, usesAcceptedWires: false, offerAllowLoop: true);

            Assert.Equal(without + ". If you want the loop, gh_wire(action='connect') makes it with allowLoop=true", with);
        }

        /// <summary>A loop to hand to the policy: the wire from A to itself.</summary>
        private static WireLoop OneObjectLoop() => new WireLoopCheck(_ => null).Find(Id('A'), Id('A'));
    }

    /// <summary>What marks a missing plugin's object, and why <c>connect</c> refuses one.</summary>
    public class MissingPluginTests
    {
        // Grasshopper's own marker is internal, so the rule goes by its name; this one has that name.
        private interface IGH_PlaceholderObject { }
        private class Placeholder : IGH_PlaceholderObject { }
        private sealed class Derived : Placeholder { }
        private sealed class GH_PlaceholderLookalike : IDisposable { public void Dispose() { } }

        [Fact]
        public void APlaceholder_IsKnownByItsInterface_AndNothingElseIs()
        {
            Assert.True(MissingPlugin.IsPlaceholder(new Placeholder()));
            Assert.True(MissingPlugin.IsPlaceholder(new Derived()));
            Assert.False(MissingPlugin.IsPlaceholder(new GH_PlaceholderLookalike()));
            Assert.False(MissingPlugin.IsPlaceholder(null));
        }

        [Theory]
        [InlineData("Loop Start", "'a1b2c3d4' is a placeholder for 'Loop Start', an object whose plugin is not loaded. ")]
        [InlineData("", "'a1b2c3d4' is a placeholder for an object whose plugin is not loaded. ")]
        public void TheRefusal_NamesTheTypeAndWhatToDo(string typeName, string start)
        {
            var text = WireRefusal.IsPlaceholder("a1b2c3d4", typeName);
            Assert.StartsWith(start, text);
            Assert.EndsWith("Install the plugin and reopen the file, or wire to an installed component instead", text);
        }
    }

    /// <summary>The order a wire's ends are judged in. An end here is a name, and a question refuses the names it is given.</summary>
    public class WireEndsTests
    {
        private readonly List<string> _asked = new List<string>();

        private Func<string, string> Question(string name, params string[] refuses) => end =>
        {
            _asked.Add($"{name} {end}");
            return refuses.Contains(end) ? $"{name}: {end}" : null;
        };

        private IReadOnlyList<string> Ask(bool everyEnd, params Func<string, string>[] questions) =>
            WireEnds.Ask(new[] { "source", "target" }, questions, everyEnd);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EndsWithNothingWrong_AreAskedEverything_AndHaveNoFault(bool everyEnd)
        {
            Assert.Empty(Ask(everyEnd, Question("object"), Question("port")));
            Assert.Equal(new[] { "object source", "object target", "port source", "port target" }, _asked);
        }

        [Fact]
        public void ASingleRefusal_IsTheMostBasicThingWrong_WhicheverEndHasIt()
        {
            Assert.Equal(new[] { "object: target" }, Ask(everyEnd: false, Question("object", "target"), Question("port", "source")));
            Assert.Equal(new[] { "object source", "object target" }, _asked);
        }

        [Fact]
        public void EveryEnd_GivesOneFaultForEach_SourceFirst_EvenFromDifferentQuestions()
        {
            Assert.Equal(new[] { "port: source", "object: target" }, Ask(everyEnd: true, Question("object", "target"), Question("port", "source", "target")));
            // The target has no object, so its port is not asked for.
            Assert.DoesNotContain("port target", _asked);
        }
    }
}
