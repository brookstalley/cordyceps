using System;
using System.Collections.Generic;
using System.Linq;

namespace Cordyceps.Core
{
    /// <summary>
    /// What a Rhino name stood for: exactly one thing, or a refusal. A name that fits several things
    /// is never resolved to one of them; <see cref="Candidates"/> holds every one it fits.
    /// </summary>
    public sealed class RhinoNameMatch<T> where T : class
    {
        internal RhinoNameMatch(T match, IReadOnlyList<T> candidates, string error)
        {
            Match = match;
            Candidates = candidates ?? Array.Empty<T>();
            Error = error;
        }

        /// <summary>The one thing the name stands for; null when it was refused.</summary>
        public T Match { get; }

        /// <summary>Every thing the name fits, when it fits more than one; empty otherwise.</summary>
        public IReadOnlyList<T> Candidates { get; }

        /// <summary>Why the name was refused, as the reply's <c>error</c>; null when it resolved.</summary>
        public string Error { get; }

        public bool Found => Match != null;

        /// <summary>The name fits several things. False when it fits none, which a caller that creates what is missing must tell apart.</summary>
        public bool Ambiguous => Candidates.Count > 1;
    }

    /// <summary>
    /// The one rule for Rhino layer, material and environment names (<c>.prawduct/artifacts/data-model.md</c>
    /// § Direction): a name resolves to exactly one thing, case ignored, or it is refused with every
    /// thing it fits listed in a form the caller can send back. The tools hand in the table's entries;
    /// nothing here reads Rhino.
    /// </summary>
    public static class RhinoNames
    {
        /// <summary>
        /// The layer a name stands for. A full path (<c>Parent::Child</c>, or a top-level layer's own
        /// name) that fits one layer is that layer, even when deeper layers share its leaf name: a
        /// full path is the more exact name. Otherwise the leaf name must fit exactly one layer. Case
        /// is ignored throughout.
        /// </summary>
        /// <param name="wanted">The caller's text.</param>
        /// <param name="layers">The layers that can be named: the caller leaves out deleted ones.</param>
        /// <param name="fullPath">A layer's full path.</param>
        /// <param name="name">A layer's own (leaf) name.</param>
        public static RhinoNameMatch<T> Layer<T>(string wanted, IEnumerable<T> layers,
            Func<T, string> fullPath, Func<T, string> name) where T : class
        {
            if (layers == null) throw new ArgumentNullException(nameof(layers));
            if (fullPath == null) throw new ArgumentNullException(nameof(fullPath));
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (string.IsNullOrEmpty(wanted))
                return Refused<T>(null, "A layer name is required");

            var all = layers.ToList();
            var byPath = all.Where(l => Same(fullPath(l), wanted)).ToList();
            if (byPath.Count == 1)
                return new RhinoNameMatch<T>(byPath[0], null, null);
            if (byPath.Count > 1)
                return Refused(byPath, $"Layer '{wanted}' fits {byPath.Count} layers whose full paths differ only by case: "
                    + $"{List(byPath.Select(fullPath))}. Rename one of them in Rhino");

            var byName = all.Where(l => Same(name(l), wanted)).ToList();
            if (byName.Count == 1)
                return new RhinoNameMatch<T>(byName[0], null, null);
            if (byName.Count > 1)
                return Refused(byName, $"Layer name '{wanted}' is ambiguous: {byName.Count} layers have it. "
                    + $"Use a full path: {List(byName.Select(fullPath))}");

            return Refused<T>(null, $"Layer '{wanted}' not found");
        }

        /// <summary>
        /// The one item whose key is <paramref name="wanted"/>, case ignored; null when none is, or
        /// when several are. For a lookup whose caller already holds the scope, such as the layer
        /// directly under one parent when a path is walked, or the full path a new layer would get.
        /// </summary>
        public static T Single<T>(string wanted, IEnumerable<T> items, Func<T, string> key) where T : class
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (string.IsNullOrEmpty(wanted)) return null;
            var fits = items.Where(c => Same(key(c), wanted)).Take(2).ToList();
            return fits.Count == 1 ? fits[0] : null;
        }

        /// <summary>
        /// The render content (a material or an environment) a caller names. Text that is the id of
        /// one is that one; otherwise its name must fit exactly one, case ignored. When two share a
        /// name, the refusal lists each with its id, which tells them apart however alike their
        /// names are.
        /// </summary>
        /// <param name="kind">What is named, singular and in lower case: <c>material</c>, <c>environment</c>.</param>
        /// <param name="wanted">The caller's text.</param>
        /// <param name="items">Everything of that kind that can be named.</param>
        /// <param name="id">An item's id.</param>
        /// <param name="name">An item's name.</param>
        public static RhinoNameMatch<T> Content<T>(string kind, string wanted, IEnumerable<T> items,
            Func<T, Guid> id, Func<T, string> name) where T : class
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (string.IsNullOrEmpty(wanted))
                return Refused<T>(null, $"A {kind} name or id is required");

            var all = items?.ToList() ?? throw new ArgumentNullException(nameof(items));
            if (Guid.TryParse(wanted, out var guid) && all.FirstOrDefault(i => id(i) == guid) is T byId)
                return new RhinoNameMatch<T>(byId, null, null);

            return ByName(kind, wanted, all, name, i => $"'{name(i)}' (id {id(i)})",
                "Pass the id of the one you mean");
        }

        /// <summary>
        /// The existing render content a name for a new one already belongs to, by name alone: the
        /// caller is naming something to create, so an id is not a name here. Several that share the
        /// name are refused, since the call could not say which of them already exists.
        /// </summary>
        public static RhinoNameMatch<T> ExistingContent<T>(string kind, string wanted, IEnumerable<T> items,
            Func<T, Guid> id, Func<T, string> name) where T : class
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (string.IsNullOrEmpty(wanted))
                return Refused<T>(null, $"A {kind} name is required");
            var all = items?.ToList() ?? throw new ArgumentNullException(nameof(items));
            return ByName(kind, wanted, all, name, i => $"'{name(i)}' (id {id(i)})",
                $"Choose a name no other {kind} has");
        }

        private static RhinoNameMatch<T> ByName<T>(string kind, string wanted, List<T> all, Func<T, string> name,
            Func<T, string> describe, string advice) where T : class
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            var fits = all.Where(i => Same(name(i), wanted)).ToList();
            if (fits.Count == 1)
                return new RhinoNameMatch<T>(fits[0], null, null);
            if (fits.Count > 1)
                return Refused(fits, $"{Capital(kind)} name '{wanted}' is ambiguous: {fits.Count} {kind}s have it: "
                    + $"{string.Join(", ", fits.Select(describe))}. {advice}");
            return Refused<T>(null, $"{Capital(kind)} '{wanted}' not found");
        }

        private static RhinoNameMatch<T> Refused<T>(IReadOnlyList<T> candidates, string error) where T : class =>
            new RhinoNameMatch<T>(null, candidates, error);

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string List(IEnumerable<string> paths) => string.Join(", ", paths.Select(p => $"'{p}'"));

        private static string Capital(string kind) =>
            string.IsNullOrEmpty(kind) ? kind : char.ToUpperInvariant(kind[0]) + kind.Substring(1);
    }
}
