using System;
using System.Collections.Generic;
using System.Drawing;

namespace Cordyceps.Core
{
    /// <summary>
    /// The values of one <c>layer_set</c> call, parsed together so that a bad one refuses the call
    /// before any of the others has been applied. Null means the value was not given.
    /// </summary>
    public sealed class LayerSettings
    {
        private LayerSettings(Color? color, bool? visible, bool? locked)
        {
            Color = color;
            Visible = visible;
            Locked = locked;
        }

        public Color? Color { get; }
        public bool? Visible { get; }
        public bool? Locked { get; }

        /// <summary>Parse every value; false with <paramref name="error"/> naming the first bad one.</summary>
        public static bool TryParse(string color, string visible, string locked,
            out LayerSettings settings, out string error)
        {
            settings = null;
            if (!ParseHelpers.TryParseOptionalColor(color, out var parsedColor, out error))
                return false;
            if (!TryParseSwitch("visible", visible, out var parsedVisible, out error))
                return false;
            if (!TryParseSwitch("locked", locked, out var parsedLocked, out error))
                return false;
            settings = new LayerSettings(parsedColor, parsedVisible, parsedLocked);
            return true;
        }

        private static bool TryParseSwitch(string field, string text, out bool? value, out string error)
        {
            value = null;
            error = null;
            if (string.IsNullOrEmpty(text))
                return true;
            if (bool.TryParse(text, out var parsed))
            {
                value = parsed;
                return true;
            }
            error = $"Invalid {field}: {text}";
            return false;
        }
    }

    /// <summary>The layer table as <see cref="LayerTarget"/> needs it.</summary>
    public interface ILayerTable<TLayer> where TLayer : class
    {
        /// <summary>
        /// The existing layer a full path or short name stands for, or null. A name several layers
        /// share returns null with <paramref name="ambiguity"/> saying which they are.
        /// </summary>
        TLayer Find(string name, out string ambiguity);

        /// <summary>The layer of this name directly under <paramref name="parent"/> (null: top level), or null.</summary>
        TLayer FindChild(TLayer parent, string name);

        /// <summary>Create a layer under <paramref name="parent"/> (null: top level); null when the host refuses.</summary>
        TLayer Add(TLayer parent, string name);

        /// <summary>Remove a layer this call created.</summary>
        void Remove(TLayer layer);
    }

    /// <summary>
    /// The layer an action puts objects on, created when it is missing. Everything that can refuse
    /// the call is decided before the first layer is created.
    /// </summary>
    public static class LayerTarget
    {
        /// <summary>
        /// Find <paramref name="path"/>, or create it segment by segment ("::" is illegal inside a
        /// layer name, so each segment is its own layer under the one before). The order is: the
        /// lookup (an ambiguous short name creates nothing), then every segment of the path, then
        /// creation. If the host refuses a segment, the ones created before it are removed.
        /// </summary>
        /// <param name="layers">The layer table.</param>
        /// <param name="path">A short name or a "Parent::Child" path.</param>
        /// <param name="createIfMissing">
        /// False when the call has nothing to put on the layer: the path is still checked, and a
        /// missing layer then succeeds with <paramref name="layer"/> null.
        /// </param>
        /// <param name="layer">The layer; null on failure, or when it is missing and not created.</param>
        /// <param name="error">Why the call must be refused; null on success.</param>
        public static bool TryResolve<TLayer>(ILayerTable<TLayer> layers, string path, bool createIfMissing,
            out TLayer layer, out string error) where TLayer : class
        {
            if (layers == null) throw new ArgumentNullException(nameof(layers));
            if (path == null) throw new ArgumentNullException(nameof(path));

            layer = layers.Find(path, out error);
            if (layer != null)
                return true;
            if (error != null)
                return false;

            var segments = path.Split(new[] { "::" }, StringSplitOptions.None);
            foreach (var segment in segments)
            {
                if (string.IsNullOrWhiteSpace(segment))
                {
                    error = $"Invalid layer path '{path}': empty segment";
                    return false;
                }
            }

            if (!createIfMissing)
                return true;

            var created = new List<TLayer>();
            TLayer current = null;
            for (int i = 0; i < segments.Length; i++)
            {
                // Scoped to the parent, so an existing 'a::b' serves a request for 'A::B::c'.
                var next = layers.FindChild(current, segments[i]);
                if (next == null)
                {
                    next = layers.Add(current, segments[i]);
                    if (next == null)
                    {
                        for (int c = created.Count - 1; c >= 0; c--)
                            layers.Remove(created[c]);
                        error = $"Failed to create layer '{string.Join("::", segments, 0, i + 1)}'";
                        return false;
                    }
                    created.Add(next);
                }
                current = next;
            }

            layer = current;
            return true;
        }
    }
}
