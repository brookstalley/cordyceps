using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Canvas;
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
        /// Whether a document with this id and file is the pinned one. A copy of a definition keeps
        /// its id, so a pin that has a file fits only that file: landing on a copy is the accident
        /// the pin is for, while a document the human saved under a new name costs the agent one
        /// call to pin again. A pin set on a never-saved document has no file to compare, so there
        /// the id alone decides. Case is ignored because both hosts' file systems normally ignore it.
        /// </summary>
        public static bool IsPinned(DocumentRef pinned, Guid? id, string filePath) =>
            id == pinned.Id
            && (pinned.FilePath == null
                || string.Equals(pinned.FilePath, filePath, StringComparison.OrdinalIgnoreCase));

        internal static bool IsPinned(DocumentRef pinned, DocumentRef document) =>
            IsPinned(pinned, document.Id, document.FilePath);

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

            // Refused even when one of them has the pinned file: only an id can be given to
            // 'target', so the agent could not move the pin between them. Said whatever is focused,
            // because focusing the pinned tab would not help while a copy is open.
            if (sharing > 1)
                return $"This call was not run. Cordyceps is pinned to {pinned}, but {sharing} open documents have that id: "
                    + $"{string.Join(", ", openDocuments.Where(d => d.Id == pinned.Id).Select(WithFile))}. A copy of a definition keeps its id, so which one is meant is not certain; {focus}. "
                    + "Ask the human which one you should work on and to close the others, or move the pin to a different document "
                    + $"(gh_document(action='target') lists them), or {ClearHint}. {SharedHint}";

            if (focused != null && IsPinned(pinned, focused)) return null;

            var sameId = openDocuments.FirstOrDefault(d => d.Id == pinned.Id);
            if (sameId != null && !IsPinned(pinned, sameId))
                return $"This call was not run. Cordyceps is pinned to {pinned}, file {pinned.FilePath}, and {focus}. "
                    + $"The open document '{sameId.Name}' has the pinned id but {OtherFile(sameId.FilePath, sameId.Id)}"
                    + (focused != null && focused.Id == sameId.Id ? "" : " and ask the human to focus its tab")
                    + $"; or ask the human to close it and open {pinned.FilePath}; or {ClearHint}. {SharedHint}";

            // The open document's name is current; the pin's is the one from when it was set.
            var name = sameId ?? pinned;
            var recover = sharing > 0
                ? $"Ask the human to focus the '{name.Name}' tab in Grasshopper"
                : "Ask the human to open it again (a saved definition keeps its id, so the pin still fits)";
            var state = sharing > 0 ? "" : ", which is not open";
            var move = focused == null
                ? "move the pin to an open document (gh_document(action='target') lists them)"
                : $"if you mean to work on '{focused.Name}', move the pin with gh_document(action='target', id='{focused.Id}')";

            return $"This call was not run. Cordyceps is pinned to {name}{state}, and {focus}. "
                + $"{recover}; or {move}; or {ClearHint}. {SharedHint}";
        }

        // What the refusal and the probe both say of a document with the pinned id that is not it.
        internal static string OtherFile(string filePath, Guid id) =>
            (string.IsNullOrEmpty(filePath)
                ? "was never saved, so it is not the pinned file: most likely it is a new document made from the same template. "
                : $"is another file, {filePath}: it may be the same document saved under a new name, or a separate copy. ")
            + $"If it is the one to work on, pin it again with gh_document(action='target', id='{id}')";

        // Copies share an id and can share a name, so what tells them apart is the file.
        private static string WithFile(DocumentRef d) => $"'{d.Name}' ({d.FilePath ?? "never saved"})";

        internal const string ClearHint = "clear the pin with gh_document(action='target', id='none')";

        /// <summary>
        /// Goes with every offer to move or clear the pin. The client that is refused need not be
        /// the one that pinned, and lifting another client's pin sends that client's next call to
        /// whatever is focused.
        /// </summary>
        internal const string SharedHint = "If you did not set this pin, another client may be relying on it: ask the human before moving or clearing it.";
    }

    /// <summary>
    /// What a call answers when it is given no document or canvas. Host-free;
    /// <see cref="GrasshopperContext"/> asks for these, so every tool answers alike.
    /// </summary>
    public static class DocumentRefusal
    {
        /// <summary>No document is open.</summary>
        public static readonly LookupError NoDocument = LookupError.Document(DocumentCode.NoDocument, "No active Grasshopper document");

        /// <summary>Grasshopper has not been opened, so there is no canvas either.</summary>
        public static readonly LookupError NoCanvas = LookupError.Document(DocumentCode.NoDocument, "No active Grasshopper canvas");

        /// <summary>
        /// <see cref="DocumentPinRule.Refusal"/> as the call's error, or null when the call may go ahead.
        /// </summary>
        public static LookupError ByPin(DocumentRef pinned, DocumentRef focused, Func<IReadOnlyList<DocumentRef>> open)
        {
            var refusal = DocumentPinRule.Refusal(pinned, focused, open);
            return refusal == null ? null : LookupError.Document(DocumentCode.PinMismatch, refusal);
        }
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
                ["pinned"] = pinned == null ? JValue.CreateNull() : WithFile(Identity(pinned), pinned),
                ["focused"] = focused == null ? JValue.CreateNull() : Identity(focused),
            };

            var refusal = DocumentPinRule.Refusal(pinned, focused, () => open);
            if (pinned != null)
                reply["callsAllowed"] = refusal == null;

            reply["documents"] = new JArray(open.Select(d =>
            {
                var entry = WithFile(Identity(d), d);
                // By reference: copies share an id, and only one of them is on the canvas.
                entry["focused"] = ReferenceEquals(d, focused);
                entry["pinned"] = pinned != null && DocumentPinRule.IsPinned(pinned, d);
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
        /// status only, so it answers while the UI thread is stuck. The focus is known only as of the
        /// last heartbeat, so while the UI thread does not answer, <c>focused_matches</c> is null:
        /// the human may have switched to a definition whose solve is what holds the thread.
        /// </summary>
        public static JObject ProbeField(DocumentRef pinned, HostStatus status)
        {
            if (pinned == null || status == null) return null;

            bool? matches = status.Ui == UiLiveness.Responsive
                ? DocumentPinRule.IsPinned(pinned, status.DocumentId, status.DocumentPath)
                : (bool?)null;
            var field = new JObject
            {
                ["name"] = pinned.Name,
                ["id"] = pinned.Id.ToString(),
            };
            if (pinned.FilePath != null) field["file_path"] = pinned.FilePath;
            field["focused_matches"] = matches;
            if (matches == false && status.DocumentId == pinned.Id)
                field["hint"] = $"Calls that use a Grasshopper document are refused: the focused document has the pinned id but {DocumentPinRule.OtherFile(status.DocumentPath, pinned.Id)}; or {DocumentPinRule.ClearHint}. {DocumentPinRule.SharedHint}";
            else if (matches == false)
                field["hint"] = "Calls that use a Grasshopper document are refused: the pinned document is not the focused one. "
                    + "gh_document(action='target') lists the open documents; focus the pinned one, move the pin, or " + DocumentPinRule.ClearHint + ". " + DocumentPinRule.SharedHint;
            else if (status.Ui == UiLiveness.Blocked)
                field["hint"] = "Whether the pinned document is focused is not known until the Rhino UI thread answers again.";
            return field;
        }

        private static JObject Identity(DocumentRef document) => new JObject
        {
            ["id"] = document.Id.ToString(),
            ["name"] = document.Name,
        };

        private static JObject WithFile(JObject entry, DocumentRef document)
        {
            if (document.FilePath != null) entry["filePath"] = document.FilePath;
            return entry;
        }

        private static string OpenList(IReadOnlyList<DocumentRef> open) =>
            open.Count == 0 ? "No Grasshopper document is open." : $"Open documents: {string.Join(", ", open)}.";
    }
}
