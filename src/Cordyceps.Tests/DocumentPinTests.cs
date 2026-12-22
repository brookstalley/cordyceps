using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Tests for the document pin: whether a call may act on the focused document, and what a
    /// refusal tells the agent to do. Which tool paths ask is held by <see cref="DocumentGateGuardTests"/>.
    /// </summary>
    public class DocumentPinTests
    {
        private static readonly DocumentRef Wall = new DocumentRef(new Guid("aaaaaaaa-0000-0000-0000-000000000001"), "wall-study", "/work/wall-study.gh");
        private static readonly DocumentRef Roof = new DocumentRef(new Guid("bbbbbbbb-0000-0000-0000-000000000002"), "roof", "/work/roof.gh");

        private static string Refusal(DocumentRef pinned, DocumentRef focused, params DocumentRef[] open) =>
            DocumentPinRule.Refusal(pinned, focused, () => open);

        // --- the rule ---

        [Fact]
        public void NoPin_AllowsAnyDocument_WithoutListingTheOpenOnes()
        {
            Func<IReadOnlyList<DocumentRef>> mustNotBeAsked = () => throw new InvalidOperationException("listed the open documents");

            Assert.Null(DocumentPinRule.Refusal(null, Roof, mustNotBeAsked));
            Assert.Null(DocumentPinRule.Refusal(null, null, mustNotBeAsked));
        }

        [Fact]
        public void PinnedDocumentFocused_IsAllowed()
        {
            Assert.Null(Refusal(Wall, Wall, Wall, Roof));
        }

        [Fact]
        public void PinnedDocument_IsMatchedByIdAlone_SoARenameOrARevertKeepsIt()
        {
            var renamed = new DocumentRef(Wall.Id, "wall-study-v2", "/work/wall-study-v2.gh");
            Assert.Null(Refusal(Wall, renamed, renamed, Roof));
        }

        [Fact]
        public void AnotherDocumentFocused_IsRefused_NamingBothAndEveryWayOut()
        {
            var error = Refusal(Wall, Roof, Wall, Roof);

            Assert.Contains(Wall.ToString(), error);
            Assert.Contains(Roof.ToString(), error);
            Assert.Contains("focus the 'wall-study' tab", error);
            Assert.Contains($"gh_document(action='target', id='{Roof.Id}')", error);
            Assert.Contains("gh_document(action='target', id='none')", error);
            Assert.DoesNotContain("not open", error);
        }

        [Fact]
        public void TwoUnsavedDocumentsWithOneName_AreToldApartById()
        {
            var first = new DocumentRef(Guid.NewGuid(), "unnamed");
            var second = new DocumentRef(Guid.NewGuid(), "unnamed");

            var error = Refusal(first, second, first, second);

            Assert.Contains(first.Id.ToString(), error);
            Assert.Contains(second.Id.ToString(), error);
        }

        [Fact]
        public void ARenamedPinnedDocument_IsCalledByTheNameItsTabShowsNow()
        {
            var renamed = new DocumentRef(Wall.Id, "wall-study-v2*");
            Assert.Contains("focus the 'wall-study-v2' tab", Refusal(Wall, Roof, renamed, Roof));
        }

        [Fact]
        public void NothingFocused_IsRefused_AndPointsAtTheListInsteadOfAnId()
        {
            var error = Refusal(Wall, null, Wall);

            Assert.Contains("no Grasshopper document is focused", error);
            Assert.Contains("gh_document(action='target') lists them", error);
            Assert.Contains("id='none'", error);
        }

        [Fact]
        public void PinnedDocumentClosed_IsRefused_AndSaysSoWithEveryWayOut()
        {
            var error = Refusal(Wall, Roof, Roof);

            Assert.Contains($"{Wall}, which is not open", error);
            Assert.Contains("open it again", error);
            Assert.DoesNotContain("focus the 'wall-study' tab", error);
            Assert.Contains($"id='{Roof.Id}'", error);
            Assert.Contains("id='none'", error);
        }

        [Fact]
        public void AnOpenCopyWithThePinnedId_RefusesEvenTheFocusedMatch()
        {
            var copy = new DocumentRef(Wall.Id, "wall-study-copy", "/work/wall-study-copy.gh");

            var error = Refusal(Wall, copy, Wall, copy, Roof);

            Assert.Contains("2 open documents have that id", error);
            Assert.Contains("close the others", error);
            Assert.Contains("id='none'", error);
        }

        [Fact]
        public void CopiesOfADocumentThatIsNotPinned_DoNotMatter()
        {
            Assert.Null(Refusal(Wall, Wall, Wall, Roof, new DocumentRef(Roof.Id, "roof-copy")));
        }

        // --- the store ---

        [Fact]
        public void Pin_IsSetMovedAndCleared()
        {
            var pin = new DocumentPin();
            Assert.Null(pin.Current);

            pin.Set(Wall);
            Assert.Same(Wall, pin.Current);
            pin.Set(Roof);
            Assert.Same(Roof, pin.Current);
            pin.Clear();
            Assert.Null(pin.Current);
        }

        [Fact]
        public void Pin_CannotBeSetToNothing()
        {
            Assert.Throws<ArgumentNullException>(() => new DocumentPin().Set(null));
        }
    }
}
