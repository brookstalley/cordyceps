using System;
using System.Collections.Generic;

namespace Cordyceps.Core
{
    /// <summary>
    /// Setting the color of a material made from a built-in type. Each type names its color
    /// parameter differently and nothing says which name one uses, so the names are tried in turn;
    /// a color none of them takes is reported, because the material exists without it.
    /// </summary>
    public static class MaterialColor
    {
        /// <summary>The names a material type may give its color parameter, in the order tried.</summary>
        public static readonly IReadOnlyList<string> ParameterNames =
            new[] { "color", "diffuse", "diffuse-color", "base-color", "Color" };

        /// <summary>What a reply says beside a color that was not applied.</summary>
        public const string NotAppliedNote =
            "The material was created without the color: this type accepted none of the color parameter names tried. " +
            "Use material_create for a material of that color.";

        /// <summary>
        /// Offer the color under each name until one is accepted. A name that throws is passed to
        /// <paramref name="onError"/> and counts as not accepted. False when no name was accepted.
        /// </summary>
        public static bool TryApply(Func<string, bool> setParameter, Action<string, Exception> onError)
        {
            foreach (var name in ParameterNames)
            {
                try
                {
                    if (setParameter(name))
                        return true;
                }
                catch (Exception ex)
                {
                    onError(name, ex);
                }
            }
            return false;
        }
    }
}
