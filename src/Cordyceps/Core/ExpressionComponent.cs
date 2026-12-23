using System;
using System.Reflection;

namespace Cordyceps.Core
{
    /// <summary>
    /// Grasshopper's Expression component (Maths/Script), whose formula is a public string property.
    /// Its assembly, <c>MathComponents.gha</c>, is not in the Grasshopper package the plugin compiles
    /// against, so the component is recognised by its full type name and the property is reached by
    /// reflection. That also keeps this file host-free, so it is tested against a stand-in type.
    /// </summary>
    public static class ExpressionComponent
    {
        /// <summary>
        /// The full name, not the short one: the obsolete function components are other types that
        /// keep their formula differently.
        /// </summary>
        public const string TypeName = "MathComponents.ExpressionComponents.Component_Expression";

        private const string FormulaMember = "Expression";

        /// <summary>True when <paramref name="obj"/> is an Expression component.</summary>
        public static bool Is(object obj) => obj != null && obj.GetType().FullName == TypeName;

        /// <summary>The component's formula, as stored; empty when it has none.</summary>
        public static string Read(object component) => (string)Formula(component).GetValue(component) ?? string.Empty;

        /// <summary>Store <paramref name="formula"/> exactly as given. The next solve parses it.</summary>
        public static void Write(object component, string formula) => Formula(component).SetValue(component, formula ?? string.Empty);

        /// <summary>
        /// Throws when this Grasshopper's component has no such property: answering with no formula
        /// would say the component is empty, which is a different fact.
        /// </summary>
        private static PropertyInfo Formula(object component)
        {
            if (component == null) throw new ArgumentNullException(nameof(component));
            var property = component.GetType().GetProperty(FormulaMember, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || property.PropertyType != typeof(string) || !property.CanRead || !property.CanWrite)
                throw new InvalidOperationException(
                    $"This version of Grasshopper's Expression component ({component.GetType().FullName}) has no readable and writable '{FormulaMember}' text, so its formula cannot be reached.");
            return property;
        }
    }
}
