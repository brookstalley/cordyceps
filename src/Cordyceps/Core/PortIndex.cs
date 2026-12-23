using System.Globalization;

namespace Cordyceps.Core
{
    /// <summary>
    /// The <c>index</c> of <c>gh_canvas zoomable</c>: where a port is inserted, or which one is removed.
    /// </summary>
    public static class PortIndex
    {
        /// <summary>The index left out, which means the last position.</summary>
        public const int NotGiven = -1;

        /// <summary>
        /// Why <paramref name="index"/> names no position, or null. Any other negative number was
        /// asked for and means nothing, and reading it as "the last" would report a port added or
        /// removed somewhere the caller did not ask for. An index past the end is the component's
        /// to refuse, because only it knows how many ports it can take.
        /// </summary>
        public static string Refusal(int index) =>
            index < NotGiven
                ? $"'index' must be 0 or more; got {index.ToString(CultureInfo.InvariantCulture)}. Leave it out for the last position."
                : null;
    }
}
