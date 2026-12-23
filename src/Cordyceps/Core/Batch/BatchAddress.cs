using System;
using System.Collections.Generic;
using Cordyceps.Core.Canvas;

namespace Cordyceps.Core.Batch
{
    /// <summary>
    /// One end of a wire written as <c>OBJECT.PORT</c>, or as <c>OBJECT</c> for its first port. The
    /// object is a ref or anything else that names an object; the port is a name, a nickname or an
    /// index. The text splits at its last dot, but a nickname can hold a dot too, so the whole text is
    /// also read as an object. When only one of the two names an object it is that one; when both do
    /// the address is refused, because picking one could wire the wrong object. The last dot only: a
    /// port whose own name has a dot in it is given by its index.
    /// </summary>
    public sealed class BatchAddress
    {
        private BatchAddress(string obj, string port)
        {
            Object = obj;
            Port = port;
        }

        /// <summary>The text that names the object. It need not resolve; the wire's own check says why not.</summary>
        public string Object { get; }

        /// <summary>The port as written; <c>"0"</c> when none was, as in <c>gh_wire</c>.</summary>
        public string Port { get; }

        public static bool TryRead(IObjectIndex index, string text, out BatchAddress address, out LookupError error)
        {
            if (index == null) throw new ArgumentNullException(nameof(index));
            address = null;
            error = null;

            int dot = text?.LastIndexOf('.') ?? -1;
            if (dot < 0)
            {
                address = new BatchAddress(text, "0");
                return true;
            }

            var whole = ObjectResolver.Resolve(index, text, ResolveScope.Objects);
            string left = text.Substring(0, dot), right = text.Substring(dot + 1);
            if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            {
                if (Names(whole))
                {
                    address = new BatchAddress(text, "0");
                    return true;
                }
                error = LookupError.Plain($"'{text}' is not an address: write OBJECT.PORT, with the port's name or index, or OBJECT alone for its first port");
                return false;
            }

            var split = ObjectResolver.Resolve(index, left, ResolveScope.Objects);
            if (Names(whole) && Names(split))
            {
                error = LookupError.Named(LookupCode.AmbiguousName,
                    $"'{text}' is an object's name, and is also port '{right}' of '{left}'. Name the object by its id or ref instead",
                    whole.IsResolved && split.IsResolved ? new[] { whole.Entry, split.Entry } : null);
                return false;
            }
            address = Names(whole) ? new BatchAddress(text, "0") : new BatchAddress(left, right);
            return true;
        }

        /// <summary>The texts of <paramref name="text"/> that may name an object: all of it, and the part before the last dot.</summary>
        public static IEnumerable<string> ObjectTexts(string text)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            yield return text;
            int dot = text.LastIndexOf('.');
            if (dot > 0) yield return text.Substring(0, dot);
        }

        // A name shared by two objects names something: read as the other half of the address it
        // would be reported as unknown.
        internal static bool Names(Resolution r) => r.IsResolved || r.Failure.Code == LookupCode.AmbiguousName;
    }
}
