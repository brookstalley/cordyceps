using System;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Which document a status names as the focused one, when nothing is focused. The solving
    /// document stands in only until the first heartbeat says what is focused.
    /// </summary>
    public class SolverStateFocusedDocumentTests
    {
        private static readonly DateTime Now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        private static SolverState NewState() => new SolverState(() => Now);

        [Fact]
        public void AHeartbeatThatSawNothingFocused_IsNotAnsweredWithTheSolvingDocument()
        {
            var state = NewState();
            var solving = Guid.NewGuid();
            state.Heartbeat(null, null);
            state.BeginSolution(solving, "solving.gh");

            var status = state.Derive(new StatusInputs());

            Assert.Null(status.DocumentName);
            Assert.Null(status.DocumentId);
            Assert.Equal("solving.gh", status.SolvingDocumentName);
            Assert.Equal(solving, status.SolvingDocumentId);
        }

        [Fact]
        public void ClosingTheFocusedDocument_DoesNotMakeAnotherSolvingOneTheFocusedOne()
        {
            var state = NewState();
            var focused = Guid.NewGuid();
            state.Heartbeat(focused, "focused.gh");
            state.BeginSolution(Guid.NewGuid(), "solving.gh");

            state.ForgetDocument(focused);
            var status = state.Derive(new StatusInputs());

            Assert.Null(status.DocumentName);
            Assert.Null(status.DocumentId);
        }

        [Fact]
        public void APinnedDocumentThatIsOnlySolving_IsNotReportedAsFocused()
        {
            var state = NewState();
            var pinned = new DocumentRef(Guid.NewGuid(), "pinned.gh");
            state.Heartbeat(null, null);
            state.BeginSolution(pinned.Id, pinned.Name);

            var field = DocumentTarget.ProbeField(pinned, state.Derive(new StatusInputs()));

            Assert.False((bool)field["focused_matches"]);
        }
    }
}
