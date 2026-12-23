using System.Globalization;

namespace Cordyceps.Core
{
    /// <summary>
    /// What a canvas coordinate can be. Grasshopper keeps positions as <see cref="float"/> and checks
    /// none: a number beyond that range becomes infinity, and an object placed there can no longer be
    /// drawn, zoomed to or moved by an offset. So every coordinate a call gives is checked here first.
    /// </summary>
    public static class CanvasPosition
    {
        /// <summary>
        /// Why the first coordinate at fault cannot be used, with its name in <paramref name="argument"/>;
        /// null when all can. NaN is a coordinate that was not given, and passes.
        /// </summary>
        public static string Refusal(out string argument, params (string Name, double Value)[] coordinates)
        {
            foreach (var (name, value) in coordinates)
            {
                if (!float.IsInfinity((float)value)) continue;
                argument = name;
                return $"'{name}' is {value.ToString("G6", CultureInfo.InvariantCulture)}, which is beyond what the canvas can hold (3.4E+38 either way)";
            }
            argument = null;
            return null;
        }

        public static string Refusal(params (string Name, double Value)[] coordinates) => Refusal(out _, coordinates);
    }
}
