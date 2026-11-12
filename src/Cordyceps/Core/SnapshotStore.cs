using System;
using System.Collections.Generic;
using System.Linq;

namespace Cordyceps.Core
{
    /// <summary>
    /// Host-free bounded store behind gh_document's snapshots. A snapshot is a full document
    /// serialization, so the store bounds the count with oldest-first eviction (the
    /// <see cref="LogBuffer"/> pattern) and reports what was evicted so the caller can surface it.
    ///
    /// <para>A snapshot belongs to the document it was taken of: entries are keyed by
    /// (document id, name). Revert installs a snapshot into the focused tab, so a store keyed by
    /// name alone would put one definition's content into another definition's tab, and two
    /// documents using the same name would overwrite each other's snapshot. The id is
    /// Grasshopper's <c>DocumentID</c>, which a reverted document keeps (it is read back from the
    /// archive), so a document stays "the same document" across any number of reverts.</para>
    ///
    /// <para>Semantics: re-saving an existing (document, name) replaces its payload and refreshes
    /// its age without evicting anything; saving a new one at capacity evicts the oldest entry
    /// first, whichever document it belongs to, because the cap bounds memory, not names. Listing
    /// returns oldest-first insertion order.</para>
    ///
    /// <para>Host-independent (no Grasshopper/Rhino references, no <c>DebugLog</c>) so the
    /// keying, bound and eviction semantics are unit-tested — <c>Cordyceps.Tests</c> links this file
    /// directly. Thread-safe: written under the UI thread, listed from HTTP worker threads.</para>
    /// </summary>
    public sealed class SnapshotStore
    {
        /// <summary>A snapshot's listing metadata.</summary>
        public sealed class SnapshotInfo
        {
            public string Name { get; set; }
            public Guid DocumentId { get; set; }
            /// <summary>The document's display name when the snapshot was taken.</summary>
            public string DocumentName { get; set; }
            public int SizeBytes { get; set; }
            public DateTime CreatedAtUtc { get; set; }
            /// <summary>Set only by <see cref="ListFor"/>: whether this is the focused document's.</summary>
            public bool Focused { get; set; }
        }

        /// <summary>A save's evictions, split the way the snapshot reply reports them.</summary>
        public sealed class EvictionReport
        {
            /// <summary>Names the saving document lost.</summary>
            public IReadOnlyList<string> FromThisDocument { get; set; }
            /// <summary>Snapshots other documents lost, because the cap spans documents.</summary>
            public IReadOnlyList<SnapshotInfo> FromOtherDocuments { get; set; }
        }

        /// <summary>How a (document, name) lookup came out.</summary>
        public enum LookupKind
        {
            /// <summary>The document holds a snapshot of that name.</summary>
            Found,
            /// <summary>No document holds a snapshot of that name.</summary>
            Missing,
            /// <summary>The document holds no snapshot of that name, but other documents do.</summary>
            HeldByOtherDocuments,
        }

        private readonly struct Key : IEquatable<Key>
        {
            public readonly Guid DocumentId;
            public readonly string Name;

            public Key(Guid documentId, string name)
            {
                DocumentId = documentId;
                Name = name;
            }

            // Ordinal: snapshot names are identifiers the agent chose, so "V" and "v" differ.
            public bool Equals(Key other) =>
                DocumentId == other.DocumentId && string.Equals(Name, other.Name, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is Key other && Equals(other);

            public override int GetHashCode() =>
                HashCode.Combine(DocumentId, StringComparer.Ordinal.GetHashCode(Name));
        }

        private sealed class Entry
        {
            public byte[] Data;
            public string DocumentName;
            public DateTime CreatedAtUtc;
        }

        private readonly object _lock = new object();
        // Insertion/refresh order, oldest first; _entries carries the payloads. Both are
        // maintained together under _lock.
        private readonly List<Key> _order = new List<Key>();
        private readonly Dictionary<Key, Entry> _entries = new Dictionary<Key, Entry>();
        private readonly int _maxSnapshots;

        /// <param name="maxSnapshots">Maximum number of snapshots retained across all documents;
        /// saving a new one beyond this evicts the oldest entry.</param>
        public SnapshotStore(int maxSnapshots)
        {
            if (maxSnapshots < 1) throw new ArgumentOutOfRangeException(nameof(maxSnapshots));
            _maxSnapshots = maxSnapshots;
        }

        /// <summary>Number of snapshots currently stored, across all documents.</summary>
        public int Count
        {
            get { lock (_lock) return _entries.Count; }
        }

        /// <summary>The configured capacity.</summary>
        public int MaxSnapshots => _maxSnapshots;

        /// <summary>
        /// Store (or replace) a document's snapshot. Returns the snapshots evicted to stay within
        /// capacity, from any document — empty for a same-key refresh or when under capacity.
        /// </summary>
        public IReadOnlyList<SnapshotInfo> Save(Guid documentId, string documentName, string name, byte[] data)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("Snapshot name is required", nameof(name));
            if (data == null) throw new ArgumentNullException(nameof(data));

            var key = new Key(documentId, name);
            lock (_lock)
            {
                var evicted = new List<SnapshotInfo>();

                if (_entries.ContainsKey(key))
                {
                    // Refresh: newest content, newest age, no eviction.
                    _order.Remove(key);
                }
                else
                {
                    while (_entries.Count >= _maxSnapshots)
                    {
                        var oldest = _order[0];
                        evicted.Add(Describe(oldest, _entries[oldest]));
                        _order.RemoveAt(0);
                        _entries.Remove(oldest);
                    }
                }

                _order.Add(key);
                _entries[key] = new Entry
                {
                    Data = data,
                    DocumentName = documentName,
                    CreatedAtUtc = DateTime.UtcNow,
                };
                return evicted;
            }
        }

        /// <summary>Retrieve a document's snapshot payload by name.</summary>
        public bool TryGet(Guid documentId, string name, out byte[] data)
        {
            lock (_lock)
            {
                if (name != null && _entries.TryGetValue(new Key(documentId, name), out var entry))
                {
                    data = entry.Data;
                    return true;
                }
                data = null;
                return false;
            }
        }

        /// <summary>
        /// Whether <paramref name="documentId"/> holds a snapshot called <paramref name="name"/>,
        /// and if not, the display names of the other documents that do (in listing order,
        /// distinct). The caller's error needs the second half: "not found" sends an agent looking
        /// for a typo, while "taken of another document" tells it to focus that document.
        /// </summary>
        public LookupKind Find(Guid documentId, string name, out IReadOnlyList<string> otherDocuments)
        {
            lock (_lock)
            {
                otherDocuments = Array.Empty<string>();
                if (name == null) return LookupKind.Missing;
                if (_entries.ContainsKey(new Key(documentId, name))) return LookupKind.Found;

                // One entry per owning document (by id), not per display name: two documents can
                // share a name, and collapsing them would hide that two tabs hold the snapshot.
                var others = _order
                    .Where(k => k.DocumentId != documentId && string.Equals(k.Name, name, StringComparison.Ordinal))
                    .Select(k => _entries[k].DocumentName ?? k.DocumentId.ToString())
                    .ToList();
                if (others.Count == 0) return LookupKind.Missing;

                otherDocuments = others;
                return LookupKind.HeldByOtherDocuments;
            }
        }

        /// <summary>Delete a document's snapshot by name. Returns false if it is not stored.</summary>
        public bool Remove(Guid documentId, string name)
        {
            lock (_lock)
            {
                if (name == null) return false;
                var key = new Key(documentId, name);
                if (!_entries.Remove(key)) return false;
                _order.Remove(key);
                return true;
            }
        }

        /// <summary>All snapshots of every document, oldest first.</summary>
        public IReadOnlyList<SnapshotInfo> List()
        {
            lock (_lock)
            {
                var result = new List<SnapshotInfo>(_order.Count);
                foreach (var key in _order)
                    result.Add(Describe(key, _entries[key]));
                return result;
            }
        }

        /// <summary>The names of one document's snapshots, oldest first.</summary>
        public IReadOnlyList<string> NamesFor(Guid documentId)
        {
            lock (_lock)
                return _order.Where(k => k.DocumentId == documentId).Select(k => k.Name).ToList();
        }

        /// <summary>
        /// The error for a revert or delete whose (document, name) is not stored. A name held by
        /// other documents names them and says to focus one, because the snapshot exists and the
        /// fix is to change tab, not to fix the name; otherwise it lists this document's names.
        /// </summary>
        public string DescribeMiss(Guid documentId, string documentName, string name)
        {
            var kind = Find(documentId, name, out var others);
            var here = string.IsNullOrEmpty(documentName) ? "the focused document" : $"'{documentName}'";

            if (kind == LookupKind.HeldByOtherDocuments)
            {
                // A display name is not unique (unsaved tabs share Grasshopper's default name), so
                // an owner named like the focused document is called out as a different one;
                // otherwise the message would ask the human to focus the tab already focused.
                var owners = string.Join(", ", others.Select(o =>
                    string.Equals(o, documentName, StringComparison.Ordinal)
                        ? $"another open document also named '{o}'"
                        : $"'{o}'"));
                return $"Snapshot '{name}' was taken of {owners}, not of {here}. Snapshots belong to the "
                    + $"document they were taken of: focus that document in Grasshopper to use it.";
            }

            var available = NamesFor(documentId);
            return $"Snapshot not found: {name}. Snapshots of {here}: "
                + (available.Count == 0 ? "none" : string.Join(", ", available));
        }

        /// <summary>
        /// Every snapshot, oldest first, each marked <see cref="SnapshotInfo.Focused"/> when it
        /// belongs to <paramref name="focusedDocumentId"/> — the only ones revert can use. A null
        /// id (no document open) marks none.
        /// </summary>
        public IReadOnlyList<SnapshotInfo> ListFor(Guid? focusedDocumentId)
        {
            var list = List();
            foreach (var info in list)
                info.Focused = focusedDocumentId.HasValue && info.DocumentId == focusedDocumentId.Value;
            return list;
        }

        /// <summary>
        /// Split a save's evictions into the names the saving document lost and the snapshots
        /// other documents lost. The reply's <c>evicted</c> keeps meaning "names this document
        /// lost"; a loss elsewhere is reported apart.
        /// </summary>
        public static EvictionReport SplitEvictions(IReadOnlyList<SnapshotInfo> evicted, Guid savingDocumentId)
        {
            evicted = evicted ?? Array.Empty<SnapshotInfo>();
            return new EvictionReport
            {
                FromThisDocument = evicted.Where(e => e.DocumentId == savingDocumentId).Select(e => e.Name).ToList(),
                FromOtherDocuments = evicted.Where(e => e.DocumentId != savingDocumentId).ToList(),
            };
        }

        /// <summary>
        /// The name a snapshot records for its document: Grasshopper's display name without the
        /// trailing "*" it adds while the document is modified, which would otherwise make one
        /// document read as two in an error or a listing.
        /// </summary>
        public static string NormalizeDocumentName(string displayName) => displayName?.TrimEnd('*');

        private static SnapshotInfo Describe(Key key, Entry entry) => new SnapshotInfo
        {
            Name = key.Name,
            DocumentId = key.DocumentId,
            DocumentName = entry.DocumentName,
            SizeBytes = entry.Data.Length,
            CreatedAtUtc = entry.CreatedAtUtc,
        };
    }
}
