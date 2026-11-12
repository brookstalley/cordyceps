using System;
using System.Linq;
using System.Threading.Tasks;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Tests for <see cref="SnapshotStore"/> — the bounded, oldest-first-evicting store behind
    /// gh_document snapshots, keyed by (document, name). The document-serialization halves of
    /// snapshot/revert are host-coupled and verified live in Rhino; these tests pin the keying,
    /// bound, eviction and order contract the tool relies on.
    /// </summary>
    public class SnapshotStoreTests
    {
        private static readonly Guid DocA = new Guid("aaaaaaaa-0000-0000-0000-000000000001");
        private static readonly Guid DocB = new Guid("bbbbbbbb-0000-0000-0000-000000000002");
        private static readonly Guid DocC = new Guid("cccccccc-0000-0000-0000-000000000003");

        private static byte[] Payload(int size = 4) => new byte[size];

        private static System.Collections.Generic.IReadOnlyList<SnapshotStore.SnapshotInfo> SaveA(
            SnapshotStore store, string name, byte[] data) => store.Save(DocA, "A", name, data);

        // --- bound, eviction and order (one document) ---

        [Fact]
        public void Save_UnderCapacity_NothingEvicted()
        {
            var store = new SnapshotStore(3);
            Assert.Empty(SaveA(store, "a", Payload()));
            Assert.Empty(SaveA(store, "b", Payload()));
            Assert.Equal(2, store.Count);
        }

        [Fact]
        public void Save_BeyondCapacity_EvictsOldestFirst()
        {
            var store = new SnapshotStore(2);
            SaveA(store, "a", Payload());
            SaveA(store, "b", Payload());

            var evicted = SaveA(store, "c", Payload());

            Assert.Equal(new[] { "a" }, evicted.Select(e => e.Name));
            Assert.Equal(2, store.Count);
            Assert.Equal(new[] { "b", "c" }, store.List().Select(s => s.Name));
            Assert.False(store.TryGet(DocA, "a", out _));
        }

        [Fact]
        public void Save_SameName_RefreshesInPlaceWithoutEviction()
        {
            var store = new SnapshotStore(2);
            SaveA(store, "a", Payload(1));
            SaveA(store, "b", Payload(2));

            // Re-saving "a" at capacity must not evict anything — the count is unchanged —
            // and "a" becomes the newest entry (it would now be the LAST to be evicted).
            var evicted = SaveA(store, "a", Payload(9));

            Assert.Empty(evicted);
            Assert.Equal(2, store.Count);
            Assert.Equal(new[] { "b", "a" }, store.List().Select(s => s.Name));
            Assert.True(store.TryGet(DocA, "a", out var data));
            Assert.Equal(9, data.Length);

            // The refreshed entry aged to newest: the next new-name save evicts "b", not "a".
            Assert.Equal(new[] { "b" }, SaveA(store, "c", Payload()).Select(e => e.Name));
        }

        [Fact]
        public void Remove_ExistingAndMissing()
        {
            var store = new SnapshotStore(2);
            SaveA(store, "a", Payload());

            Assert.True(store.Remove(DocA, "a"));
            Assert.Equal(0, store.Count);
            Assert.False(store.Remove(DocA, "a"));
            Assert.False(store.Remove(DocA, null));
        }

        [Fact]
        public void List_ReportsSizeOrderAndDocument()
        {
            var store = new SnapshotStore(3);
            SaveA(store, "first", Payload(10));
            store.Save(DocB, "B", "second", Payload(20));

            var list = store.List();

            Assert.Equal(new[] { "first", "second" }, list.Select(s => s.Name));
            Assert.Equal(new[] { 10, 20 }, list.Select(s => s.SizeBytes));
            Assert.Equal(new[] { DocA, DocB }, list.Select(s => s.DocumentId));
            Assert.Equal(new[] { "A", "B" }, list.Select(s => s.DocumentName));
            Assert.All(list, s => Assert.True(s.CreatedAtUtc <= DateTime.UtcNow));
        }

        [Fact]
        public void Save_InvalidArguments_Throw()
        {
            var store = new SnapshotStore(1);
            Assert.Throws<ArgumentException>(() => store.Save(DocA, "A", null, Payload()));
            Assert.Throws<ArgumentException>(() => store.Save(DocA, "A", "", Payload()));
            Assert.Throws<ArgumentNullException>(() => store.Save(DocA, "A", "a", null));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotStore(0));
        }

        // --- a snapshot belongs to its document ---

        [Fact]
        public void SameNameInTwoDocuments_IsTwoSnapshots_NeitherOverwritesTheOther()
        {
            var store = new SnapshotStore(5);
            store.Save(DocA, "A", "v", Payload(1));
            var evicted = store.Save(DocB, "B", "v", Payload(2));

            Assert.Empty(evicted);
            Assert.Equal(2, store.Count);
            Assert.True(store.TryGet(DocA, "v", out var a));
            Assert.True(store.TryGet(DocB, "v", out var b));
            Assert.Equal(1, a.Length);
            Assert.Equal(2, b.Length);
        }

        [Fact]
        public void TryGet_AnotherDocumentsSnapshot_IsNotFound()
        {
            // The defect: revert looked a snapshot up by name alone, so a focused document B could
            // install the snapshot taken of A.
            var store = new SnapshotStore(5);
            store.Save(DocA, "A", "v", Payload());

            Assert.False(store.TryGet(DocB, "v", out var data));
            Assert.Null(data);
        }

        [Fact]
        public void Remove_OnlyRemovesTheGivenDocumentsSnapshot()
        {
            var store = new SnapshotStore(5);
            store.Save(DocA, "A", "v", Payload());
            store.Save(DocB, "B", "v", Payload());

            Assert.False(store.Remove(DocC, "v"));
            Assert.True(store.Remove(DocB, "v"));

            Assert.True(store.TryGet(DocA, "v", out _));
            Assert.False(store.TryGet(DocB, "v", out _));
        }

        [Fact]
        public void Eviction_CrossesDocuments_AndReportsTheEvictedSnapshotsDocument()
        {
            // The cap bounds memory, so the oldest snapshot goes whichever document holds it.
            var store = new SnapshotStore(2);
            store.Save(DocA, "A", "a1", Payload());
            store.Save(DocB, "B", "b1", Payload());

            var evicted = store.Save(DocB, "B", "b2", Payload());

            var only = Assert.Single(evicted);
            Assert.Equal("a1", only.Name);
            Assert.Equal(DocA, only.DocumentId);
            Assert.Equal("A", only.DocumentName);
            Assert.False(store.TryGet(DocA, "a1", out _));
        }

        [Fact]
        public void Find_ReportsFoundMissingAndHeldElsewhere()
        {
            var store = new SnapshotStore(5);
            store.Save(DocA, "A", "v", Payload());
            store.Save(DocC, "C", "v", Payload());
            store.Save(DocB, "B", "w", Payload());

            Assert.Equal(SnapshotStore.LookupKind.Found, store.Find(DocA, "v", out var none));
            Assert.Empty(none);

            Assert.Equal(SnapshotStore.LookupKind.Missing, store.Find(DocB, "nope", out var none2));
            Assert.Empty(none2);

            Assert.Equal(SnapshotStore.LookupKind.HeldByOtherDocuments, store.Find(DocB, "v", out var others));
            Assert.Equal(new[] { "A", "C" }, others);

            Assert.Equal(SnapshotStore.LookupKind.Missing, store.Find(DocB, null, out _));
        }

        [Fact]
        public void Find_NamesAreCaseSensitive()
        {
            var store = new SnapshotStore(5);
            store.Save(DocA, "A", "V", Payload());

            Assert.Equal(SnapshotStore.LookupKind.Missing, store.Find(DocA, "v", out _));
        }

        [Fact]
        public void NamesFor_ListsOnlyThatDocumentsSnapshots_OldestFirst()
        {
            var store = new SnapshotStore(5);
            store.Save(DocA, "A", "a1", Payload());
            store.Save(DocB, "B", "b1", Payload());
            store.Save(DocA, "A", "a2", Payload());

            Assert.Equal(new[] { "a1", "a2" }, store.NamesFor(DocA));
            Assert.Equal(new[] { "b1" }, store.NamesFor(DocB));
            Assert.Empty(store.NamesFor(DocC));
        }

        [Fact]
        public void DescribeMiss_HeldElsewhere_NamesTheOwningDocumentAndSaysToFocusIt()
        {
            var store = new SnapshotStore(5);
            store.Save(DocA, "A.gh", "v", Payload());

            var message = store.DescribeMiss(DocB, "B.gh", "v");

            Assert.Contains("'A.gh'", message);
            Assert.Contains("not of 'B.gh'", message);
            Assert.Contains("focus", message);
            Assert.DoesNotContain("not found", message);
        }

        [Fact]
        public void DescribeMiss_Missing_ListsOnlyTheFocusedDocumentsNames()
        {
            var store = new SnapshotStore(5);
            store.Save(DocA, "A.gh", "mine", Payload());
            store.Save(DocB, "B.gh", "theirs", Payload());

            var message = store.DescribeMiss(DocA, "A.gh", "typo");

            Assert.Contains("Snapshot not found: typo", message);
            Assert.Contains("mine", message);
            Assert.DoesNotContain("theirs", message);
        }

        [Fact]
        public void DescribeMiss_Missing_NoSnapshotsSaysNone()
        {
            var store = new SnapshotStore(5);

            Assert.EndsWith("none", store.DescribeMiss(DocA, "A.gh", "v"));
        }

        [Fact]
        public void Find_TwoOwnersWithOneDisplayName_AreReportedTwice()
        {
            // Unsaved tabs share Grasshopper's default name; collapsing owners by name would hide
            // that two documents hold the snapshot.
            var store = new SnapshotStore(5);
            store.Save(DocA, "unnamed", "v", Payload());
            store.Save(DocC, "unnamed", "v", Payload());

            Assert.Equal(SnapshotStore.LookupKind.HeldByOtherDocuments, store.Find(DocB, "v", out var others));
            Assert.Equal(new[] { "unnamed", "unnamed" }, others);
        }

        [Fact]
        public void DescribeMiss_OwnerNamedLikeTheFocusedDocument_IsCalledAnotherDocument()
        {
            // Without this the message would read "taken of 'unnamed', not of 'unnamed'", asking the
            // human to focus the tab that already has focus.
            var store = new SnapshotStore(5);
            store.Save(DocA, "unnamed", "v", Payload());

            var message = store.DescribeMiss(DocB, "unnamed", "v");

            Assert.Contains("another open document also named 'unnamed'", message);
            Assert.DoesNotContain("taken of 'unnamed'", message);
        }

        [Fact]
        public void ListFor_MarksOnlyTheFocusedDocumentsSnapshots()
        {
            var store = new SnapshotStore(5);
            store.Save(DocA, "A", "a1", Payload());
            store.Save(DocB, "B", "b1", Payload());
            store.Save(DocA, "A", "a2", Payload());

            var list = store.ListFor(DocA);

            Assert.Equal(new[] { "a1", "b1", "a2" }, list.Select(s => s.Name));
            Assert.Equal(new[] { true, false, true }, list.Select(s => s.Focused));
            Assert.All(store.ListFor(null), s => Assert.False(s.Focused));
            Assert.All(store.ListFor(DocC), s => Assert.False(s.Focused));
        }

        [Fact]
        public void SplitEvictions_SeparatesThisDocumentsNamesFromOtherDocuments()
        {
            var store = new SnapshotStore(3);
            store.Save(DocA, "A", "a1", Payload());
            store.Save(DocB, "B", "b1", Payload());
            store.Save(DocA, "A", "a2", Payload());

            // Shrink by saving into a full store twice from B: evicts a1 (A's), then b1 (B's own).
            var first = SnapshotStore.SplitEvictions(store.Save(DocB, "B", "b2", Payload()), DocB);
            Assert.Empty(first.FromThisDocument);
            var lost = Assert.Single(first.FromOtherDocuments);
            Assert.Equal("a1", lost.Name);
            Assert.Equal("A", lost.DocumentName);

            var second = SnapshotStore.SplitEvictions(store.Save(DocB, "B", "b3", Payload()), DocB);
            Assert.Equal(new[] { "b1" }, second.FromThisDocument);
            Assert.Empty(second.FromOtherDocuments);

            var none = SnapshotStore.SplitEvictions(null, DocB);
            Assert.Empty(none.FromThisDocument);
            Assert.Empty(none.FromOtherDocuments);
        }

        [Theory]
        [InlineData("A*", "A")]
        [InlineData("A", "A")]
        [InlineData("unnamed*", "unnamed")]
        [InlineData(null, null)]
        public void NormalizeDocumentName_DropsTheModifiedStar(string displayName, string expected)
        {
            // One document must not read as two because it was modified between two snapshots.
            Assert.Equal(expected, SnapshotStore.NormalizeDocumentName(displayName));
        }

        [Fact]
        public async Task ConcurrentSavesAndLists_StayWithinBoundAndDontTear()
        {
            // The tool writes on the UI thread and lists from HTTP worker threads; hammer the
            // store from several tasks (each its own document) and assert the bound and internal
            // consistency hold.
            var store = new SnapshotStore(8);
            var tasks = Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
            {
                var doc = Guid.NewGuid();
                for (int i = 0; i < 200; i++)
                {
                    store.Save(doc, $"D{worker}", $"s{i % 12}", Payload());
                    var list = store.List();
                    Assert.True(list.Count <= 8);
                    Assert.Equal(list.Count, list.Select(s => (s.DocumentId, s.Name)).Distinct().Count());
                }
            }));

            await Task.WhenAll(tasks);
            Assert.True(store.Count <= 8);
        }
    }
}
