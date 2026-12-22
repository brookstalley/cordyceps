using System;
using System.Collections.Generic;
using System.Linq;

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

            if (focused != null && focused.Id == pinned.Id)
            {
                // A "Save As" copy keeps the id, and so does every document made from a template
                // file, so an id match alone does not prove this is the document that was pinned.
                return sharing > 1
                    ? $"This call was not run. Cordyceps is pinned to {pinned}, but {sharing} open documents have that id "
                      + "(a copy of a definition keeps its id), so the pin cannot tell which one is meant. "
                      + "Ask the human to close the others, or move the pin to a different document "
                      + $"(gh_document(action='target') lists them), or {ClearHint}."
                    : null;
            }

            var focus = focused == null
                ? "no Grasshopper document is focused"
                : $"the focused Grasshopper document is {focused}";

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

        private const string ClearHint = "clear the pin with gh_document(action='target', id='none')";
    }
}
