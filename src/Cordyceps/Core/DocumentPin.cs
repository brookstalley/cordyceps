using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>An open Grasshopper document as the pin sees it: its id, and what to call it.</summary>
    public sealed class DocumentRef
    {
        public DocumentRef(Guid id, string name, string filePath = null)
        {
            Id = id;
            Name = SnapshotStore.NormalizeDocumentName(name);
            FilePath = string.IsNullOrEmpty(filePath) ? null : filePath;
        }

        /// <summary>Grasshopper's <c>DocumentID</c>: saved in the file, kept by a revert, and shared by copies.</summary>
        public Guid Id { get; }

        /// <summary>The display name, without the "*" Grasshopper adds while the document is modified.</summary>
        public string Name { get; }

        /// <summary>Null for a document that has never been saved.</summary>
        public string FilePath { get; }

        /// <summary>Name and id. Names are not unique (unsaved tabs share one), so a message carries both.</summary>
        public override string ToString() => $"'{Name}' ({Id})";
    }

    /// <summary>
    /// The document an agent asked to work on, or none. Process-wide on purpose: a tab switch can
    /// stop one bridge and start another on the same port, and the client carries on without
    /// noticing, so a pin kept by a server or a component would be lost at the one moment it is for.
    ///
    /// <para>Only <c>gh_document(action='target')</c> writes it, on the UI thread, where every
    /// document call also reads it. The liveness probe reads it from an HTTP thread, so the
    /// reference is volatile and the value immutable.</para>
    /// </summary>
    public sealed class DocumentPin
    {
        /// <summary>The one pin of this Rhino process.</summary>
        public static readonly DocumentPin Shared = new DocumentPin();

        private volatile DocumentRef _current;

        /// <summary>The pinned document as it was when pinned; null when nothing is pinned.</summary>
        public DocumentRef Current => _current;

        public void Set(DocumentRef document) =>
            _current = document ?? throw new ArgumentNullException(nameof(document));

        public void Clear() => _current = null;
    }

    /// <summary>
    /// Whether a call may act on the focused document while a pin is set. Host-free, so the decision
    /// and its messages are tested without Grasshopper; <see cref="GrasshopperContext"/> asks it
    /// before handing any tool a document or the canvas.
    ///
    /// <para>The answer is allow or refuse, never "act on the pinned document instead": Grasshopper
    /// disables a document that is not on the canvas, so an edit there would not solve.</para>
    /// </summary>
    public static class DocumentPinRule
    {
        /// <summary>
        /// Null when the call may go ahead; otherwise the error to answer with.
        /// </summary>
        /// <param name="pinned">The pin, or null when none is set, which allows everything.</param>
        /// <param name="focused">The document on the canvas, or null when there is none.</param>
        /// <param name="open">Every open document, one entry per document even when ids repeat.
        /// Asked for only while a pin is set.</param>
        public static string Refusal(DocumentRef pinned, DocumentRef focused, Func<IReadOnlyList<DocumentRef>> open)
        {
            if (pinned == null) return null;

            var openDocuments = open();
            var sharing = openDocuments.Count(d => d.Id == pinned.Id);

            var focus = focused == null
                ? "no Grasshopper document is focused"
                : $"the focused Grasshopper document is {focused}";

            // A "Save As" copy keeps the id, and so does every document made from a template file,
            // so an id match alone does not prove a document is the one that was pinned. Said
            // whatever is focused: focusing the pinned tab would not help while a copy is open.
            if (sharing > 1)
                return $"This call was not run. Cordyceps is pinned to {pinned}, but {sharing} open documents have that id "
                    + $"(a copy of a definition keeps its id), so the pin cannot tell which one is meant; {focus}. "
                    + "Ask the human to close the others, or move the pin to a different document "
                    + $"(gh_document(action='target') lists them), or {ClearHint}.";

            if (focused != null && focused.Id == pinned.Id) return null;

            // The open document's name is current; the pin's is the one from when it was set.
            var name = openDocuments.FirstOrDefault(d => d.Id == pinned.Id) ?? pinned;
            var recover = sharing > 0
                ? $"Ask the human to focus the '{name.Name}' tab in Grasshopper"
                : "Ask the human to open it again (a saved definition keeps its id, so the pin still fits)";
            var state = sharing > 0 ? "" : ", which is not open";
            var move = focused == null
                ? "move the pin to an open document (gh_document(action='target') lists them)"
                : $"if you mean to work on '{focused.Name}', move the pin with gh_document(action='target', id='{focused.Id}')";

            return $"This call was not run. Cordyceps is pinned to {name}{state}, and {focus}. "
                + $"{recover}; or {move}; or {ClearHint}.";
        }

        internal const string ClearHint = "clear the pin with gh_document(action='target', id='none')";
    }

    /// <summary>
    /// <c>gh_document(action='target')</c>: reads, sets, moves and clears the pin, and describes it.
    /// Host-free; the tool passes in the open documents. This action is never refused by the pin,
    /// so an agent can always get out of one.
    /// </summary>
    public static class DocumentTarget
    {
        /// <summary>The <c>id</c> that clears the pin.</summary>
        public const string ClearWord = "none";

        /// <summary>
        /// Act on the caller's <paramref name="id"/>: null only reads, <see cref="ClearWord"/>
        /// clears, and an open document's full id sets or moves the pin. Returns the error, or null.
        /// On an error the pin is as it was.
        ///
        /// <para>There is no way to pin "whatever is focused": the focus can change between the
        /// agent's last read and this call, which is the accident the pin is for.</para>
        /// </summary>
        public static string Apply(DocumentPin pin, string id, IReadOnlyList<DocumentRef> open)
        {
            if (id == null) return null;

            var text = id.Trim();
            if (string.Equals(text, ClearWord, StringComparison.OrdinalIgnoreCase))
            {
                pin.Clear();
                return null;
            }

            if (!Guid.TryParse(text, out var guid))
                return $"Invalid document id: '{id}'. Pass the full id of an open document, or '{ClearWord}' to clear the pin. "
                    + $"The pin was not changed. {OpenList(open)}";

            var matches = open.Where(d => d.Id == guid).ToList();
            if (matches.Count == 0)
                return $"No open document has the id {guid}. The pin was not changed. {OpenList(open)}";
            if (matches.Count > 1)
                return $"{matches.Count} open documents have the id {guid} ({string.Join(", ", matches.Select(d => $"'{d.Name}'"))}): "
                    + "a copy of a definition keeps its id, so a pin could not tell which one is meant. "
                    + "The pin was not changed. Ask the human to close the others first.";

            pin.Set(matches[0]);
            return null;
        }

        /// <summary>
        /// The action's reply: the pin, the focused document and every open document.
        /// <paramref name="focused"/> is the entry of <paramref name="open"/> on the canvas, or null.
        /// While calls would be refused, <c>note</c> says why and what to do.
        /// </summary>
        public static string Reply(DocumentRef pinned, DocumentRef focused, IReadOnlyList<DocumentRef> open)
        {
            var reply = new JObject
            {
                ["success"] = true,
                ["pinned"] = pinned == null ? JValue.CreateNull() : Identity(pinned),
                ["focused"] = focused == null ? JValue.CreateNull() : Identity(focused),
            };

            var refusal = DocumentPinRule.Refusal(pinned, focused, () => open);
            if (pinned != null)
                reply["callsAllowed"] = refusal == null;

            reply["documents"] = new JArray(open.Select(d =>
            {
                var entry = Identity(d);
                if (d.FilePath != null) entry["filePath"] = d.FilePath;
                // By reference: copies share an id, and only one of them is on the canvas.
                entry["focused"] = ReferenceEquals(d, focused);
                entry["pinned"] = pinned != null && d.Id == pinned.Id;
                return entry;
            }));

            if (refusal != null)
                reply["note"] = "The pin is set, and until this is put right a call that uses a Grasshopper document answers: " + refusal;
            return reply.ToString(Formatting.None);
        }

        /// <summary>
        /// The error for an <c>id</c> given to another <c>gh_document</c> action, or null. Those
        /// actions work on the focused document; ignoring the id would let <c>revert</c> with
        /// one document's id replace another.
        /// </summary>
        public static string MisplacedId(string action, string id) =>
            id == null || string.Equals(action, "target", StringComparison.OrdinalIgnoreCase)
                ? null
                : $"'id' is only for action='target'. '{action}' works on the focused document and cannot be given another; nothing was run. "
                  + $"To be sure which document that is, pin it first: gh_document(action='target', id='...').";

        /// <summary>
        /// What the liveness probe says about the pin; null when nothing is pinned. Reads the cached
        /// status only, so it answers while the UI thread is stuck, and is up to a heartbeat old.
        /// </summary>
        public static JObject ProbeField(DocumentRef pinned, HostStatus status)
        {
            if (pinned == null || status == null) return null;

            // Before the first heartbeat nothing is known about the focus, which is not a mismatch.
            bool? matches = status.LastHeartbeatUtc == null ? (bool?)null : status.DocumentId == pinned.Id;
            var field = new JObject
            {
                ["name"] = pinned.Name,
                ["id"] = pinned.Id.ToString(),
                ["focused_matches"] = matches,
            };
            if (matches == false)
                field["hint"] = "Calls that use a Grasshopper document are refused: the pinned document is not the focused one. "
                    + "gh_document(action='target') lists the open documents; focus the pinned one, move the pin, or " + DocumentPinRule.ClearHint + ".";
            return field;
        }

        private static JObject Identity(DocumentRef document) => new JObject
        {
            ["id"] = document.Id.ToString(),
            ["name"] = document.Name,
        };

        private static string OpenList(IReadOnlyList<DocumentRef> open) =>
            open.Count == 0 ? "No Grasshopper document is open." : $"Open documents: {string.Join(", ", open)}.";
    }
}
