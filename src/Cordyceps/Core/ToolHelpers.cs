using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Cordyceps.Core.Canvas;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json;
using Rhino;
using Rhino.Display;

namespace Cordyceps.Core
{
    /// <summary>
    /// Centralized helper methods for MCP tool implementations.
    /// Reduces code duplication across tool classes for common patterns.
    /// </summary>
    public static class ToolHelpers
    {
        #region Document Validation

        /// <summary>
        /// Try to get the active Grasshopper document. Fails while the agent's work is pinned to a
        /// different one (see <see cref="GrasshopperContext.TryGetActiveDocument"/>).
        /// </summary>
        /// <param name="context">The GrasshopperContext to use</param>
        /// <param name="doc">Output: the active document if successful</param>
        /// <param name="error">Output: error message if failed</param>
        /// <returns>True if document exists, false otherwise</returns>
        public static bool TryGetActiveDocument(GrasshopperContext context, out GH_Document doc, out string error)
        {
            if (context != null)
                return context.TryGetActiveDocument(out doc, out error);
            doc = null;
            error = "No active Grasshopper document";
            return false;
        }

        // No document is a reason to have no object, and has no code: it is not about the name.
        private static bool TryGetDocumentForLookup(GrasshopperContext context, out GH_Document doc, out LookupError error)
        {
            var ok = TryGetActiveDocument(context, out doc, out var message);
            error = ok ? null : LookupError.Plain(message);
            return ok;
        }

        #endregion

        #region GUID Parsing

        /// <summary>
        /// Try to parse a string as a GUID. Forwards to <see cref="ParseHelpers.TryParseGuid"/>
        /// (host-free, unit-tested there).
        /// </summary>
        /// <param name="id">The string to parse</param>
        /// <param name="guid">Output: the parsed GUID if successful</param>
        /// <param name="error">Output: error message if failed</param>
        /// <returns>True if parsing succeeded, false otherwise</returns>
        public static bool TryParseGuid(string id, out Guid guid, out string error)
        {
            return ParseHelpers.TryParseGuid(id, out guid, out error);
        }

        #endregion

        #region Component Lookup

        /// <summary>
        /// Try to find a component in the document by GUID.
        /// </summary>
        /// <param name="doc">The document to search</param>
        /// <param name="guid">The GUID to find</param>
        /// <param name="obj">Output: the found object if successful</param>
        /// <param name="error">Output: why there is none if failed</param>
        /// <returns>True if component found, false otherwise</returns>
        public static bool TryFindComponent(GH_Document doc, Guid guid, out IGH_DocumentObject obj, out LookupError error)
        {
            obj = doc?.FindObject(guid, true);
            if (obj == null)
            {
                error = ComponentNotFound(guid);
                return false;
            }
            error = null;
            return true;
        }

        private static LookupError ComponentNotFound(Guid guid) =>
            LookupError.Named(LookupCode.UnknownObject, $"Component not found: {guid}");

        // The caller's text is echoed, whichever way it named the group.
        private static LookupError GroupNotFound(string id) =>
            LookupError.Named(LookupCode.UnknownObject, $"Group not found: {id}");

        #endregion

        #region Display Name Helpers

        /// <summary>
        /// Get a display name for a component, with proper fallback chain:
        /// NickName (if not empty) -> Name (if not empty) -> Type name -> GUID
        /// </summary>
        /// <param name="obj">The document object</param>
        /// <returns>A non-empty display name</returns>
        public static string GetDisplayName(IGH_DocumentObject obj)
        {
            if (obj == null) return "null";

            // Try nickname first
            if (!string.IsNullOrEmpty(obj.NickName))
                return obj.NickName;

            // Then name
            if (!string.IsNullOrEmpty(obj.Name))
                return obj.Name;

            // Then type name
            var typeName = obj.GetType().Name;
            if (!string.IsNullOrEmpty(typeName))
                return typeName;

            // Last resort: GUID
            return obj.InstanceGuid.ToString();
        }

        /// <summary>
        /// Check if a component is the Cordyceps MCP server component (internal, should be filtered from results)
        /// </summary>
        /// <param name="obj">The document object to check</param>
        /// <returns>True if this is the Cordyceps component</returns>
        public static bool IsCordycepsComponent(IGH_DocumentObject obj)
        {
            if (obj == null) return false;

            var typeName = obj.GetType().Name;
            return typeName == "CordycepsComponent" || obj.Name == "Cordyceps" || obj.Name == "MCP";
        }

        /// <summary>
        /// Check if an object is a valid, active document object (not orphaned/phantom).
        /// Filters out objects that may be left over from undo operations or other internal state.
        /// </summary>
        /// <param name="obj">The document object to check</param>
        /// <param name="doc">The expected parent document</param>
        /// <returns>True if the object is valid and active</returns>
        public static bool IsActiveDocumentObject(IGH_DocumentObject obj, GH_Document doc)
        {
            if (obj == null) return false;
            if (obj.Attributes == null) return false;

            // Check if the object's document reference matches the current document
            // OnPingDocument() returns null for orphaned objects
            var objDoc = obj.OnPingDocument();
            if (objDoc == null || objDoc != doc) return false;

            return true;
        }

        /// <summary>
        /// Get only the active, valid objects from a document, filtering out phantoms/orphans. An
        /// object that throws when asked whether it is one is kept: the document holds it, and
        /// leaving it out would hide it.
        /// </summary>
        /// <param name="doc">The Grasshopper document</param>
        /// <param name="infraIds">Pre-computed set of Cordyceps infrastructure IDs to exclude</param>
        /// <param name="failures">Where a throw is recorded for the caller to log; null logs it here</param>
        /// <returns>Enumerable of active document objects</returns>
        public static IEnumerable<IGH_DocumentObject> GetActiveObjects(GH_Document doc, HashSet<Guid> infraIds, ReadFailures failures = null)
        {
            if (doc == null) yield break;

            var found = failures ?? new ReadFailures();
            foreach (var obj in doc.Objects)
            {
                // Skip Cordyceps infrastructure
                if (IsCordycepsInfrastructure(obj, infraIds)) continue;

                // Skip orphaned/phantom objects
                if (!NodeRead.Try(() => IsActiveDocumentObject(obj, doc), ex =>
                    {
                        found.Add($"whether object {obj.InstanceGuid} ({obj.GetType().FullName}) is in the document", ex);
                        return true;
                    })) continue;

                yield return obj;
            }
            if (failures == null) LogReadFailures(found);
        }

        /// <summary>
        /// Get the set of GUIDs for the Cordyceps component, all components directly connected to it,
        /// and any groups containing those components.
        /// These are internal infrastructure components that should be filtered from user-facing results.
        /// <para>Every component is asked its name here, so one that throws must not end the scan: it
        /// would fail each action that filters by these ids, whatever object that action is about.</para>
        /// </summary>
        /// <param name="doc">The Grasshopper document</param>
        /// <param name="failures">Where a throw is recorded for the caller to log; null logs it here</param>
        /// <returns>HashSet of GUIDs to filter out</returns>
        public static HashSet<Guid> GetCordycepsInfrastructureIds(GH_Document doc, ReadFailures failures = null)
        {
            if (doc == null) return new HashSet<Guid>();

            var found = failures ?? new ReadFailures();
            // Every Cordyceps bridge component is infrastructure, not just the first.
            var bridges = new List<BridgeLinks>();
            var groups = new List<GroupMembers>();
            foreach (var obj in doc.Objects)
            {
                // A component whose name throws is not a bridge: a bridge is known by its .NET type
                // before its name is asked. Whoever reads that object reports the throw.
                if (obj is IGH_Component comp && NodeRead.Try(() => IsCordycepsComponent(comp), _ => false))
                    bridges.Add(new BridgeLinks(comp.InstanceGuid,
                        OwnerIds(comp.Params.Input.SelectMany(i => i.Sources), found),
                        OwnerIds(comp.Params.Output.SelectMany(o => o.Recipients), found)));
                else if (obj is Grasshopper.Kernel.Special.GH_Group group)
                    groups.Add(new GroupMembers(group.InstanceGuid, group.ObjectIDs));
            }
            if (failures == null) LogReadFailures(found);

            return InfrastructureIds.Compute(bridges, groups);
        }

        private static List<Guid> OwnerIds(IEnumerable<IGH_Param> wired, ReadFailures failures) =>
            wired.Select(p => NodeRead.Try(() => p.Attributes?.GetTopLevel?.DocObject?.InstanceGuid, ex =>
                {
                    failures.Add("the owner of a wire on the Cordyceps component", ex);
                    return null;
                }))
                .Where(id => id.HasValue).Select(id => id.Value).ToList();

        /// <summary>Write what a guarded read survived to the debug log, in one entry; nothing when it survived nothing.</summary>
        internal static void LogReadFailures(ReadFailures failures)
        {
            var text = failures.LogText();
            if (text != null) DebugLog.Error(text);
        }

        /// <summary>
        /// Check if a component is part of the Cordyceps infrastructure (the component itself or connected to it)
        /// </summary>
        /// <param name="obj">The document object to check</param>
        /// <param name="infraIds">Pre-computed set of infrastructure IDs from GetCordycepsInfrastructureIds</param>
        /// <returns>True if this component should be filtered</returns>
        public static bool IsCordycepsInfrastructure(IGH_DocumentObject obj, HashSet<Guid> infraIds)
        {
            if (obj == null) return false;
            return infraIds.Contains(obj.InstanceGuid);
        }

        /// <summary>
        /// Check if a GUID refers to Cordyceps infrastructure.
        /// </summary>
        public static bool IsProtectedId(GH_Document doc, Guid guid)
        {
            if (doc == null) return false;
            var infraIds = GetCordycepsInfrastructureIds(doc);
            return infraIds.Contains(guid);
        }

        /// <summary>What an action that takes no groups says when it is handed one, unless it words its own.</summary>
        public const string DefaultGroupRefusal = "this action works on components and parameters, not groups";

        /// <summary>
        /// Resolve the text a caller passes as an object id, for an action that works on components
        /// and parameters: a group's id is refused with an error that names the group and says
        /// <paramref name="worksOn"/> (default <see cref="DefaultGroupRefusal"/>), never answered
        /// with an empty success. Protected infrastructure fails as "not found", so the caller gets
        /// the same error whether the object does not exist or is Cordyceps' own. A full GUID builds
        /// no snapshot; any other text (a GUID prefix of 8+ hex digits, or a nickname) is resolved
        /// by <see cref="ObjectResolver"/> in the Objects scope against a names-only snapshot.
        /// Actions that act on groups too use <see cref="TryGetUnprotectedObject(GrasshopperContext, string, out IGH_DocumentObject, out LookupError)"/>.
        /// Must be called on the UI thread.
        /// </summary>
        public static bool TryGetUnprotectedComponent(GrasshopperContext context, string id,
            out IGH_DocumentObject obj, out LookupError error, string worksOn = null)
        {
            return TryGetUnprotectedComponentWithDoc(context, id, out _, out obj, out error, worksOn);
        }

        /// <summary>
        /// <see cref="TryGetUnprotectedComponent(GrasshopperContext, string, out IGH_DocumentObject, out LookupError, string)"/>,
        /// also returning the active document.
        /// </summary>
        public static bool TryGetUnprotectedComponentWithDoc(GrasshopperContext context, string id,
            out GH_Document doc, out IGH_DocumentObject obj, out LookupError error, string worksOn = null) =>
            TryGetUnprotectedComponentWithDoc(context, id, ResolveIntent.Ordinary, out doc, out obj, out error, worksOn);

        /// <summary>
        /// <see cref="TryGetUnprotectedComponentWithDoc(GrasshopperContext, string, out GH_Document, out IGH_DocumentObject, out LookupError, string)"/>
        /// with the caller's <paramref name="intent"/>. An action that removes something calls this
        /// form with <see cref="ResolveIntent.Destructive"/>; the overloads without an intent are ordinary.
        /// </summary>
        public static bool TryGetUnprotectedComponentWithDoc(GrasshopperContext context, string id, ResolveIntent intent,
            out GH_Document doc, out IGH_DocumentObject obj, out LookupError error, string worksOn = null)
        {
            obj = null;
            if (!TryGetDocumentForLookup(context, out doc, out error))
                return false;
            return TryGetUnprotectedComponent(new ObjectLookup(doc), id, intent, out obj, out error, worksOn);
        }

        /// <summary>
        /// The per-call-lookup form of <see cref="TryGetUnprotectedComponent(GrasshopperContext, string, out IGH_DocumentObject, out LookupError, string)"/>,
        /// so a loop over many ids computes infrastructure once and builds at most one snapshot.
        /// </summary>
        public static bool TryGetUnprotectedComponent(ObjectLookup lookup, string id,
            out IGH_DocumentObject obj, out LookupError error, string worksOn = null) =>
            TryGetUnprotectedComponent(lookup, id, ResolveIntent.Ordinary, out obj, out error, worksOn);

        /// <summary>The per-call-lookup component form with the caller's <paramref name="intent"/> (see <see cref="ResolveIntent"/>).</summary>
        public static bool TryGetUnprotectedComponent(ObjectLookup lookup, string id, ResolveIntent intent,
            out IGH_DocumentObject obj, out LookupError error, string worksOn = null)
        {
            if (!TryGetUnprotectedObject(lookup, id, intent, out obj, out error))
            {
                error = error.WithoutGroups();
                return false;
            }
            if (obj is GH_Group group)
            {
                error = LookupError.Named(LookupCode.WrongKind, GroupRefusal(group, worksOn));
                obj = null;
                return false;
            }
            return true;
        }

        /// <summary>
        /// For a call that resolved <paramref name="id"/> ordinarily and then learned, before
        /// changing anything, that it removes ports: re-resolve the id with
        /// <see cref="ResolveIntent.Destructive"/> so a default or doubtful nickname never selects the
        /// component whose wires are cut. An empty <paramref name="removal"/> passes without resolving again,
        /// because a call that removes nothing is not destructive. On refusal the error says which
        /// ports the call would have removed, then the resolver's teaching error. Must be called on
        /// the UI thread, before the first mutation.
        /// </summary>
        public static bool TryConfirmPortRemoval(GH_Document doc, string id, IGH_DocumentObject resolved,
            PortRemoval removal, out LookupError error)
        {
            error = null;
            if (removal == null || removal.IsEmpty)
                return true;

            var lookup = new ObjectLookup(doc);
            if (!TryGetUnprotectedComponent(lookup, id, ResolveIntent.Destructive, out var obj, out var resolverError))
            {
                error = resolverError.Reworded(removal.Refusal(resolverError.Message));
                return false;
            }
            if (obj.InstanceGuid != resolved.InstanceGuid)
            {
                // Intent changes only whether a nickname may select; a different object
                // here means the document changed between the two lookups, so act on neither.
                error = LookupError.Named(LookupCode.AmbiguousName,
                    $"'{id}' resolved to two different objects; nothing was changed. Pass the id {resolved.InstanceGuid}.",
                    new[] { resolved, obj }.Select(o => lookup.Index.Find(o.InstanceGuid)).Where(e => e != null));
                return false;
            }
            return true;
        }

        /// <summary>
        /// Resolve an object id for an action that acts on groups as well as components and
        /// parameters (delete, move, rename, info, bounds, zoom, group member arrays): a group's
        /// GUID or GUID prefix resolves to the group. A nickname never matches a group: names are scoped, ids are not.
        /// Must be called on the UI thread.
        /// </summary>
        public static bool TryGetUnprotectedObject(GrasshopperContext context, string id,
            out IGH_DocumentObject obj, out LookupError error)
        {
            obj = null;
            if (!TryGetDocumentForLookup(context, out var doc, out error))
                return false;
            return TryGetUnprotectedObject(new ObjectLookup(doc), id, out obj, out error);
        }

        /// <summary>The per-call-lookup form of <see cref="TryGetUnprotectedObject(GrasshopperContext, string, out IGH_DocumentObject, out LookupError)"/>, ordinary intent.</summary>
        public static bool TryGetUnprotectedObject(ObjectLookup lookup, string id,
            out IGH_DocumentObject obj, out LookupError error) =>
            TryGetUnprotectedObject(lookup, id, ResolveIntent.Ordinary, out obj, out error);

        /// <summary>The per-call-lookup object form with the caller's <paramref name="intent"/> (see <see cref="ResolveIntent"/>).</summary>
        public static bool TryGetUnprotectedObject(ObjectLookup lookup, string id, ResolveIntent intent,
            out IGH_DocumentObject obj, out LookupError error)
        {
            obj = null;
            if (!TryResolveTarget(lookup, id, ResolveScope.Objects, intent, out var target, out error))
                return false;
            return TryFindComponent(lookup.Document, target, out obj, out error);
        }

        /// <summary><c>'NAME' (GUID) is a group; WORKS ON</c>, or <c>GUID is a group; …</c> for an unnamed group.</summary>
        private static string GroupRefusal(GH_Group group, string worksOn)
        {
            var who = string.IsNullOrEmpty(group.NickName)
                ? group.InstanceGuid.ToString()
                : $"'{group.NickName}' ({group.InstanceGuid})";
            return $"{who} is a group; {worksOn ?? DefaultGroupRefusal}";
        }

        /// <summary>
        /// The one owner of "which document object does this text name" for every lookup in this
        /// class. Text that parses as a full GUID is read only as a GUID and builds no snapshot:
        /// infrastructure is refused here (<c>Component not found: {guid}</c>, or
        /// <c>Group not found: {text}</c> in the Groups scope) and existence is left to the caller,
        /// which reads the document. Any other text goes to <see cref="ObjectResolver"/> in
        /// <paramref name="scope"/> and <paramref name="intent"/> over the lookup's names-only
        /// snapshot. Intent never changes the GUID path: a full GUID is precise whatever the action.
        /// </summary>
        private static bool TryResolveTarget(ObjectLookup lookup, string id, ResolveScope scope, ResolveIntent intent,
            out Guid target, out LookupError error)
        {
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            target = Guid.Empty;
            error = null;

            if (TryParseGuid(id, out var guid, out _))
            {
                // Check if protected BEFORE checking if it exists
                if (lookup.Infrastructure.Contains(guid))
                {
                    error = scope == ResolveScope.Groups ? GroupNotFound(id) : ComponentNotFound(guid);
                    return false;
                }
                target = guid;
                return true;
            }

            var r = ObjectResolver.Resolve(lookup.Index, id, scope, intent);
            if (!r.IsResolved)
            {
                error = r.Failure;
                return false;
            }
            target = r.Entry.Id;
            return true;
        }

        /// <summary>
        /// Resolve the text a caller passes as a group id: the group's exact name (ordinal, as
        /// <see cref="ObjectResolver"/> reads it in the Groups scope), its full GUID, or a GUID prefix
        /// of 8+ hex digits. An infrastructure group is "Group not found", like a missing one. A
        /// full GUID takes the direct path (no snapshot). Must be called on the UI thread.
        /// </summary>
        public static bool TryGetUnprotectedGroup(GrasshopperContext context, string id,
            out GH_Document doc, out GH_Group group, out LookupError error) =>
            TryGetUnprotectedGroup(context, id, ResolveIntent.Ordinary, out doc, out group, out error);

        /// <summary>
        /// The group lookup with the caller's <paramref name="intent"/>: <c>group_delete</c> passes
        /// <see cref="ResolveIntent.Destructive"/>, so the default group name never selects the group it removes.
        /// </summary>
        public static bool TryGetUnprotectedGroup(GrasshopperContext context, string id, ResolveIntent intent,
            out GH_Document doc, out GH_Group group, out LookupError error)
        {
            group = null;
            if (!TryGetDocumentForLookup(context, out doc, out error))
                return false;
            return TryGetUnprotectedGroup(new ObjectLookup(doc), id, intent, out group, out error);
        }

        /// <summary>The group overload for a per-call <see cref="ObjectLookup"/>, ordinary intent.</summary>
        public static bool TryGetUnprotectedGroup(ObjectLookup lookup, string id, out GH_Group group, out LookupError error) =>
            TryGetUnprotectedGroup(lookup, id, ResolveIntent.Ordinary, out group, out error);

        /// <summary>The group overload for a per-call <see cref="ObjectLookup"/> with the caller's <paramref name="intent"/>.</summary>
        public static bool TryGetUnprotectedGroup(ObjectLookup lookup, string id, ResolveIntent intent, out GH_Group group, out LookupError error)
        {
            group = null;
            if (!TryResolveTarget(lookup, id, ResolveScope.Groups, intent, out var target, out error))
                return false;

            var obj = lookup.Document.FindObject(target, true);
            if (obj == null)
            {
                error = GroupNotFound(id);
                return false;
            }
            group = obj as GH_Group;
            if (group == null)
            {
                error = LookupError.Named(LookupCode.WrongKind, $"Object is not a group: {id}");
                return false;
            }
            return true;
        }

        /// <summary>
        /// Resolve every text in <paramref name="texts"/> (Objects scope) through one lookup, before
        /// the caller changes anything. Returns the per-entry outcomes (repeats marked, see
        /// <see cref="IdBatch"/>) and the live object for each resolved id. With
        /// <paramref name="acceptGroups"/> false, an entry naming a group fails with the
        /// <see cref="DefaultGroupRefusal"/> text (or <paramref name="worksOn"/>).
        /// <paramref name="intent"/> has no default, like <paramref name="acceptGroups"/>: an action
        /// that removes what it names passes <see cref="ResolveIntent.Destructive"/>, and then an
        /// entry naming an object by its default nickname fails (the others still resolve).
        /// </summary>
        public static IReadOnlyList<IdOutcome> ResolveIds(ObjectLookup lookup, IReadOnlyList<string> texts,
            bool acceptGroups, ResolveIntent intent, out Dictionary<Guid, IGH_DocumentObject> objects, string worksOn = null)
        {
            var found = new Dictionary<Guid, IGH_DocumentObject>();
            var outcomes = IdBatch.Collect(texts, text =>
            {
                IGH_DocumentObject obj;
                LookupError err;
                var ok = acceptGroups
                    ? TryGetUnprotectedObject(lookup, text, intent, out obj, out err)
                    : TryGetUnprotectedComponent(lookup, text, intent, out obj, out err, worksOn);
                if (!ok)
                    return (null, err);
                found[obj.InstanceGuid] = obj;
                return (obj.InstanceGuid, null);
            });
            objects = found;
            return outcomes;
        }

        /// <summary>
        /// All-or-nothing resolution of a JSON array of object ids (member arrays): parse it, resolve
        /// every entry through one lookup, and fail naming every entry that did not resolve, so the
        /// caller changes nothing. On success <paramref name="objects"/> holds each object once, in
        /// the caller's order, and <paramref name="outcomes"/> the per-entry results (for notes).
        /// </summary>
        public static bool TryResolveIdArray(ObjectLookup lookup, string json, string field,
            out List<IGH_DocumentObject> objects, out IReadOnlyList<IdOutcome> outcomes, out LookupError error)
        {
            objects = null;
            outcomes = null;
            if (!ParseHelpers.TryDeserializeArray<string>(json, out var texts, out var parseError))
            {
                error = LookupError.Plain(parseError);
                return false;
            }

            outcomes = ResolveIds(lookup, texts, acceptGroups: true, ResolveIntent.Ordinary, out var found);
            error = IdBatch.AllOrNothingError(outcomes, field);
            if (error != null)
                return false;

            objects = IdBatch.DistinctIds(outcomes).Select(g => found[g]).ToList();
            return true;
        }

        /// <summary>
        /// Check if a component is a compact type that should have relaxed vertical spacing checks
        /// (e.g., Number Slider, Value List)
        /// </summary>
        /// <param name="obj">The document object to check</param>
        /// <returns>True if this is a compact component type</returns>
        public static bool IsCompactComponent(IGH_DocumentObject obj)
        {
            if (obj == null) return false;

            var typeName = obj.GetType().Name;
            var name = obj.Name ?? "";

            // Number sliders and value lists are intentionally compact
            return typeName.Contains("NumberSlider") ||
                   typeName.Contains("ValueList") ||
                   name == "Number Slider" ||
                   name == "Value List" ||
                   typeName == "GH_NumberSlider" ||
                   typeName == "GH_ValueList";
        }

        #endregion

        #region JSON Response Helpers

        // Forwarders to ResponseHelpers (host-free, unit-tested there).

        /// <summary>
        /// Create a success JSON response with optional data.
        /// </summary>
        /// <param name="data">Anonymous object with response data (should include success=true)</param>
        /// <returns>JSON string</returns>
        public static string SuccessResponse(object data)
        {
            return ResponseHelpers.SuccessResponse(data);
        }

        /// <summary>
        /// Create an error JSON response.
        /// </summary>
        /// <param name="message">Error message</param>
        /// <returns>JSON string with success=false and error message</returns>
        public static string ErrorResponse(string message)
        {
            return ResponseHelpers.ErrorResponse(message);
        }

        /// <summary>
        /// The error reply for a call that has no object to act on, with <c>code</c> and
        /// <c>candidates</c> when a name was refused.
        /// </summary>
        public static string ErrorResponse(LookupError error)
        {
            return ResponseHelpers.ErrorResponse(error);
        }

        /// <summary>
        /// Create a simple success response with just success=true.
        /// </summary>
        public static string SimpleSuccess()
        {
            return ResponseHelpers.SimpleSuccess();
        }

        #endregion

        #region Undo Records

        /// <summary>
        /// Run a mutating Rhino action inside one named undo record so a single Ctrl-Z reverts
        /// the whole action instead of one internal step (RSC-6K1W — e.g. a bulk set_layer of
        /// fifty objects previously left fifty undo steps). Must be called on the UI thread
        /// (inside ExecuteOnUiThread), alongside the document mutation it brackets.
        ///
        /// Verified RhinoCommon semantics (api-notes-rhinocommon.md): BeginUndoRecord returns 0
        /// when a record is already active (nesting, or recording disabled) — EndUndoRecord is
        /// skipped in that case, so nested wrappers and native commands' own records stay safe.
        /// </summary>
        /// <param name="doc">The document being mutated; null runs the body unwrapped
        /// (the body reports its own no-document error).</param>
        /// <param name="actionName">Tool action name; the undo record appears in Rhino's undo
        /// stack as "Cordyceps &lt;actionName&gt;".</param>
        /// <param name="body">The action body to bracket.</param>
        public static string WithUndoRecord(Rhino.RhinoDoc doc, string actionName, Func<string> body)
        {
            if (doc == null) return body();

            uint serial = doc.BeginUndoRecord($"Cordyceps {actionName}");
            try
            {
                return body();
            }
            finally
            {
                if (serial != 0) doc.EndUndoRecord(serial);
            }
        }

        #endregion

        #region Component Info Helpers

        /// <summary>
        /// Get category and subcategory information for a component from its proxy.
        /// Uses ComponentGuid for accurate lookup with fallback to name-based lookup.
        /// </summary>
        /// <param name="obj">The document object</param>
        /// <param name="category">Output: the category (may be null)</param>
        /// <param name="subcategory">Output: the subcategory (may be null)</param>
        /// <returns>True if proxy info was found</returns>
        public static bool TryGetProxyInfo(IGH_DocumentObject obj, out string category, out string subcategory)
        {
            category = null;
            subcategory = null;

            if (obj == null) return false;

            IGH_ObjectProxy proxy = null;

            // Try ComponentGuid first (most accurate)
            if (obj is IGH_ActiveObject activeObj)
            {
                proxy = Instances.ComponentServer.ObjectProxies
                    .FirstOrDefault(p => p.Guid == activeObj.ComponentGuid);
            }

            // Fallback to name-based lookup
            if (proxy == null)
            {
                proxy = Instances.ComponentServer.ObjectProxies
                    .FirstOrDefault(p => p.Desc.Name == obj.Name);
            }

            if (proxy != null)
            {
                category = proxy.Desc.Category;
                subcategory = proxy.Desc.SubCategory;
                return true;
            }

            // Fallback for IGH_Component
            if (obj is IGH_Component comp)
            {
                category = comp.Category;
                subcategory = comp.SubCategory;
                return true;
            }

            // Fallback for IGH_Param
            if (obj is IGH_Param)
            {
                category = "Params";
                subcategory = "Unknown";
                return true;
            }

            return false;
        }

        /// <summary>
        /// Build a list of parameter info objects for inputs or outputs.
        /// </summary>
        /// <param name="parameters">The parameter list</param>
        /// <param name="isInput">True for input params (include sourceCount), false for output (include recipientCount)</param>
        /// <returns>List of anonymous objects with parameter info</returns>
        public static List<object> BuildParameterList(IList<IGH_Param> parameters, bool isInput)
        {
            var result = new List<object>();
            foreach (var param in parameters)
            {
                if (isInput)
                {
                    result.Add(new
                    {
                        name = param.Name,
                        nickname = param.NickName,
                        type = param.TypeName,
                        sourceCount = param.SourceCount,
                        optional = param.Optional,
                        modifiers = BuildModifierInfo(param)
                    });
                }
                else
                {
                    result.Add(new
                    {
                        name = param.Name,
                        nickname = param.NickName,
                        type = param.TypeName,
                        recipientCount = param.Recipients.Count,
                        modifiers = BuildModifierInfo(param)
                    });
                }
            }
            return result;
        }

        /// <summary>
        /// Resolve the port a call names on one side of an object, or report why it cannot be. A
        /// free-floating param is itself the target, on either side. The spec is read by
        /// <see cref="ParamSpecLookup"/>, so every tool that takes a port spec refuses the same specs
        /// with the same words; what lives here is only the part that needs Grasshopper types.
        /// </summary>
        /// <param name="obj">The object the caller named.</param>
        /// <param name="paramSpec">The caller's port spec: a 0-based index, a name, or a nickname.</param>
        /// <param name="isInput">Which side of a component to search.</param>
        /// <param name="verb">What the tool does to the port ("wire", "modify"), for the message when the object has none.</param>
        /// <param name="specArgName">The tool argument the spec arrived in, for the messages.</param>
        /// <param name="error">Why the port did not resolve; null when it did.</param>
        /// <returns>The live param, or null with <paramref name="error"/> set.</returns>
        public static IGH_Param ResolveParamOnObject(IGH_DocumentObject obj, string paramSpec, bool isInput,
            string verb, string specArgName, out string error)
        {
            error = null;

            if (obj is IGH_Param floating)
            {
                error = ParamSpecLookup.ResolveFloating(paramSpec, new ParamIdentity(floating.Name, floating.NickName)).Error;
                return error == null ? floating : null;
            }

            if (!(obj is IGH_Component comp))
            {
                error = $"Object '{obj.NickName}' has no parameters to {verb}";
                return null;
            }

            var list = isInput ? comp.Params.Input : comp.Params.Output;
            var lookup = ParamSpecLookup.Resolve(
                paramSpec,
                list.Select(p => new ParamIdentity(p.Name, p.NickName)).ToList(),
                isInput,
                comp.NickName,
                specArgName);

            if (!lookup.IsResolved)
            {
                error = lookup.Error;
                return null;
            }

            return list[lookup.Index];
        }

        /// <summary>
        /// Whether a wire can end at this param. It is the canvas's own test: a control such as a
        /// slider or toggle draws no input grip, so nothing can be dropped on it, though
        /// <c>AddSource</c> would accept the wire. A param with no attributes has not been drawn and
        /// is taken at its word. A panel does have the grip, so "free-floating" is not the test.
        /// </summary>
        public static bool TakesInput(IGH_Param param) => param.Attributes == null || param.Attributes.HasInputGrip;

        /// <summary>Whether a wire can start at this param; the output half of <see cref="TakesInput"/>.</summary>
        public static bool GivesOutput(IGH_Param param) => param.Attributes == null || param.Attributes.HasOutputGrip;

        /// <summary>
        /// Report a parameter's data modifiers — the Flatten/Graft/Simplify/Reverse/Expression options
        /// Grasshopper puts on a port's right-click menu. Without this, a document round-tripped
        /// through the API silently loses them and a caller cannot even detect that a Graft exists.
        /// </summary>
        /// <remarks>
        /// Emits the same lowercase mapping names <c>gh_canvas(action='modifier')</c> accepts, so
        /// a reported state feeds straight back in as an argument.
        /// </remarks>
        public static object BuildModifierInfo(IGH_Param param)
        {
            // Grasshopper stores a cleared expression as null; only a type without one reports none.
            string expression = param is IGH_ExpressionParameter e ? e.Expression ?? string.Empty : null;
            return DataModifiers.Describe(ToMappingChoice(param.DataMapping), param.Simplify, param.Reverse, expression);
        }

        /// <summary>
        /// Bridge Grasshopper's <see cref="GH_DataMapping"/> to the host-free
        /// <see cref="DataMappingChoice"/>. Mapped by name rather than cast, so the host-free
        /// enum never becomes silently coupled to Grasshopper's member ordering.
        /// </summary>
        public static DataMappingChoice ToMappingChoice(GH_DataMapping mapping)
        {
            switch (mapping)
            {
                case GH_DataMapping.Flatten: return DataMappingChoice.Flatten;
                case GH_DataMapping.Graft: return DataMappingChoice.Graft;
                default: return DataMappingChoice.None;
            }
        }

        /// <summary>
        /// Bridge the host-free <see cref="DataMappingChoice"/> back to Grasshopper's
        /// <see cref="GH_DataMapping"/>.
        /// </summary>
        public static GH_DataMapping ToGhDataMapping(DataMappingChoice choice)
        {
            switch (choice)
            {
                case DataMappingChoice.Flatten: return GH_DataMapping.Flatten;
                case DataMappingChoice.Graft: return GH_DataMapping.Graft;
                default: return GH_DataMapping.None;
            }
        }

        /// <summary>
        /// Instantiate a component proxy and invoke <paramref name="project"/> with the
        /// resulting <see cref="IGH_Component"/> so callers can read its parameter metadata.
        /// Centralizes the proxy-instantiation scaffold shared by component documentation and
        /// search. On failure it logs and returns without invoking the callback — callers
        /// degrade to whatever info they already have.
        /// </summary>
        /// <returns>
        /// <c>true</c> if the callback ran (the proxy instantiated to an <see cref="IGH_Component"/>);
        /// <c>false</c> if instantiation failed or produced a non-component, so callers can surface a
        /// "parameters unavailable" signal instead of reporting empty params as authoritative.
        /// </returns>
        public static bool WithProxyComponent(IGH_ObjectProxy proxy, Action<IGH_Component> project)
        {
            try
            {
                var instance = proxy.CreateInstance();
                if (instance is IGH_Component comp)
                {
                    project(comp);
                    return true;
                }
                return false;
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- foreign component-proxy instantiation can throw arbitrary plugin/reflection errors; log and degrade to basic info
            {
                DebugLog.Warn($"Failed to instantiate proxy '{proxy?.Desc?.Name}' ({proxy?.Guid}) for parameter enumeration: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Build a basic component info dictionary with common fields.
        /// </summary>
        /// <param name="obj">The document object</param>
        /// <returns>Dictionary with id, name, nickname, type, x, y</returns>
        public static Dictionary<string, object> BuildBasicComponentInfo(IGH_DocumentObject obj)
        {
            return new Dictionary<string, object>
            {
                ["id"] = obj.InstanceGuid.ToString(),
                ["name"] = obj.Name,
                ["nickname"] = obj.NickName,
                ["type"] = obj.GetType().Name,
                ["x"] = obj.Attributes.Pivot.X,
                ["y"] = obj.Attributes.Pivot.Y
            };
        }

        /// <summary>
        /// Build full component info dictionary including inputs/outputs and category.
        /// </summary>
        /// <param name="obj">The document object</param>
        /// <param name="includeSuccess">If true, include success=true in result</param>
        /// <returns>Dictionary with full component information</returns>
        public static Dictionary<string, object> BuildFullComponentInfo(IGH_DocumentObject obj, bool includeSuccess = false)
        {
            var info = BuildBasicComponentInfo(obj);

            if (includeSuccess)
            {
                info["success"] = true;
            }

            // Get category/subcategory from proxy
            TryGetProxyInfo(obj, out var category, out var subcategory);

            if (obj is IGH_Component comp)
            {
                info["category"] = category ?? comp.Category;
                info["subcategory"] = subcategory ?? comp.SubCategory;
                info["role"] = ComponentRegistry.GetRole(
                    info["category"]?.ToString(),
                    info["subcategory"]?.ToString());
                info["inputCount"] = comp.Params.Input.Count;
                info["outputCount"] = comp.Params.Output.Count;
                info["runtimeMessageLevel"] = comp.RuntimeMessageLevel.ToString();
                info["inputs"] = BuildParameterList(comp.Params.Input, true);
                info["outputs"] = BuildParameterList(comp.Params.Output, false);
            }
            else if (obj is IGH_Param param)
            {
                info["category"] = category ?? "Params";
                info["subcategory"] = subcategory ?? "Unknown";
                info["role"] = ComponentRegistry.GetRole(
                    info["category"]?.ToString(),
                    info["subcategory"]?.ToString());
                info["sourceCount"] = param.SourceCount;
                info["recipientCount"] = param.Recipients.Count;
                info["dataCount"] = param.VolatileDataCount;
                info["modifiers"] = BuildModifierInfo(param);
            }

            return info;
        }

        /// <summary>
        /// Build component info for list views (GetAllComponents, GetComponentByNickname).
        /// Includes category/role but not full input/output details.
        /// </summary>
        public static Dictionary<string, object> BuildListComponentInfo(IGH_DocumentObject obj)
        {
            var info = BuildBasicComponentInfo(obj);

            TryGetProxyInfo(obj, out var category, out var subcategory);

            if (obj is IGH_Component comp)
            {
                info["category"] = category ?? comp.Category;
                info["subcategory"] = subcategory ?? comp.SubCategory;
                info["role"] = ComponentRegistry.GetRole(
                    info["category"]?.ToString(),
                    info["subcategory"]?.ToString());
                info["inputCount"] = comp.Params.Input.Count;
                info["outputCount"] = comp.Params.Output.Count;
                info["runtimeMessageLevel"] = comp.RuntimeMessageLevel.ToString();
            }
            else if (obj is IGH_Param param)
            {
                info["category"] = category ?? "Params";
                info["subcategory"] = subcategory ?? "Unknown";
                info["role"] = ComponentRegistry.GetRole(
                    info["category"]?.ToString(),
                    info["subcategory"]?.ToString());
                info["sourceCount"] = param.SourceCount;
                info["recipientCount"] = param.Recipients.Count;
            }

            return info;
        }

        #endregion

        #region JSON Deserialization Helpers

        // Forwarders to ParseHelpers (host-free, unit-tested there).

        /// <summary>
        /// Try to deserialize a JSON string to a list with null checking.
        /// </summary>
        /// <typeparam name="T">Element type</typeparam>
        /// <param name="json">JSON string to parse</param>
        /// <param name="result">Output: the parsed list if successful</param>
        /// <param name="error">Output: error message if failed</param>
        /// <returns>True if deserialization succeeded and result is not null, false otherwise</returns>
        public static bool TryDeserializeList<T>(string json, out List<T> result, out string error)
        {
            return ParseHelpers.TryDeserializeList(json, out result, out error);
        }

        /// <summary>
        /// Try to deserialize a JSON string to an array with null checking.
        /// </summary>
        /// <typeparam name="T">Element type</typeparam>
        /// <param name="json">JSON string to parse</param>
        /// <param name="result">Output: the parsed array if successful</param>
        /// <param name="error">Output: error message if failed</param>
        /// <returns>True if deserialization succeeded and result is not null, false otherwise</returns>
        public static bool TryDeserializeArray<T>(string json, out T[] result, out string error)
        {
            return ParseHelpers.TryDeserializeArray(json, out result, out error);
        }

        /// <summary>
        /// Try to parse a JSON array of GUIDs.
        /// </summary>
        /// <param name="json">JSON array of GUID strings</param>
        /// <param name="guids">Output: list of parsed GUIDs if successful</param>
        /// <param name="error">Output: error message if failed</param>
        /// <returns>True if all GUIDs parsed successfully, false otherwise</returns>
        public static bool TryParseGuidArray(string json, out List<Guid> guids, out string error)
        {
            return ParseHelpers.TryParseGuidArray(json, out guids, out error);
        }

        #endregion

        #region Rhino Document Helpers

        /// <summary>
        /// Try to get the active Rhino document.
        /// </summary>
        /// <param name="doc">Output: the active Rhino document if successful</param>
        /// <param name="error">Output: error message if failed</param>
        /// <returns>True if document exists, false otherwise</returns>
        public static bool TryGetRhinoDoc(out RhinoDoc doc, out string error)
        {
            doc = RhinoDoc.ActiveDoc;
            if (doc == null)
            {
                error = "No active Rhino document";
                return false;
            }
            error = null;
            return true;
        }

        #endregion

        #region Color Utilities

        // ColorToHex(Color), TryParseColor, ParseBool, and TryParseBool forward to
        // ParseHelpers (host-free, unit-tested there).

        /// <summary>
        /// Convert a System.Drawing.Color to hex string (#RRGGBB format).
        /// </summary>
        public static string ColorToHex(Color color)
        {
            return ParseHelpers.ColorToHex(color);
        }

        /// <summary>
        /// Convert a Rhino Color4f to hex string (#RRGGBB format).
        /// </summary>
        public static string ColorToHex(Color4f color)
        {
            return $"#{(int)(color.R * 255):X2}{(int)(color.G * 255):X2}{(int)(color.B * 255):X2}";
        }

        /// <summary>
        /// Parse color from hex (#RRGGBB or RRGGBB), RGB (R,G,B), or named color (Red, Blue, etc.) format.
        /// </summary>
        /// <param name="colorStr">Color string to parse</param>
        /// <param name="color">Output: parsed color if successful</param>
        /// <returns>True if parsing succeeded, false otherwise</returns>
        public static bool TryParseColor(string colorStr, out Color color)
        {
            return ParseHelpers.TryParseColor(colorStr, out color);
        }

        /// <summary>
        /// Parse a boolean string value with a default fallback.
        /// Accepts: "true", "false", "1", "0" (case-insensitive)
        /// </summary>
        /// <param name="value">String value to parse</param>
        /// <param name="defaultValue">Default value if parsing fails</param>
        /// <returns>Parsed boolean or default value</returns>
        public static bool ParseBool(string value, bool defaultValue = false)
        {
            return ParseHelpers.ParseBool(value, defaultValue);
        }

        /// <summary>
        /// Strictly parse a boolean string. Accepts true/false, 1/0, yes/no (case-insensitive,
        /// trimmed); anything else fails. Use this where an unrecognized value must surface as a
        /// validation error; use <see cref="ParseBool"/> where a default is genuinely wanted.
        /// </summary>
        /// <param name="value">String value to parse</param>
        /// <param name="result">Output: parsed boolean if successful</param>
        /// <returns>True if the value was recognized, false otherwise</returns>
        public static bool TryParseBool(string value, out bool result)
        {
            return ParseHelpers.TryParseBool(value, out result);
        }

        /// <summary>
        /// Try to parse a Point3d from a comma-separated string "x,y,z".
        /// Thin Rhino-typed wrapper over <see cref="ParseHelpers.TryParseXyz"/> (host-free,
        /// unit-tested there), which parses components with the invariant culture ('.' decimal
        /// separator) so the wire format is stable regardless of the host machine's locale —
        /// current-culture parsing on comma-decimal locales would mis-split "10.5,0,3.2"
        /// catastrophically.
        /// </summary>
        /// <param name="value">String in "x,y,z" format</param>
        /// <param name="result">Output: parsed Point3d if successful</param>
        /// <returns>True if parsing succeeded, false otherwise</returns>
        public static bool TryParsePoint3d(string value, out Rhino.Geometry.Point3d result)
        {
            if (!ParseHelpers.TryParseXyz(value, out var x, out var y, out var z))
            {
                result = Rhino.Geometry.Point3d.Unset;
                return false;
            }

            result = new Rhino.Geometry.Point3d(x, y, z);
            return true;
        }

        #endregion
    }

    /// <summary>
    /// One call's view of the document for resolving ids. Infrastructure is computed once, at its
    /// first use; the names-only snapshot is read only when a non-GUID id needs it, so a call that
    /// passes full GUIDs builds no snapshot at all. Build one per tool call, on the UI thread, and
    /// resolve every id through it before the first mutation: the snapshot is never refreshed.
    /// </summary>
    public sealed class ObjectLookup
    {
        private HashSet<Guid> _infrastructure;
        private CanvasSnapshot _snapshot;

        public ObjectLookup(GH_Document doc)
        {
            Document = doc ?? throw new ArgumentNullException(nameof(doc));
        }

        public GH_Document Document { get; }

        public HashSet<Guid> Infrastructure => _infrastructure ??= ToolHelpers.GetCordycepsInfrastructureIds(Document);

        /// <summary>An object whose nickname threw is in it by id, so it costs no other object its lookup.</summary>
        public IObjectIndex Index => _snapshot ??= CanvasReader.Read(Document, CanvasDetail.Names, keepUnreadable: true);
    }
}
