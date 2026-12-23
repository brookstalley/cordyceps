using System.Globalization;

namespace Cordyceps.Core
{
    /// <summary>
    /// Whole-number arguments with a lower bound. An action that reads anything below the bound as
    /// "not given" (falls back to its default, clamps, or skips the step) would answer success for a
    /// setting it never made, so a value below it is refused instead. Only the value that stands for
    /// "left out" passes: a tool method cannot tell it from an argument that was not sent.
    /// </summary>
    public static class WholeArguments
    {
        /// <summary>
        /// Why <paramref name="value"/>, given as <paramref name="name"/>, is below
        /// <paramref name="least"/>, or null. <paramref name="notGiven"/> always passes.
        /// </summary>
        /// <param name="leaveOut">What leaving the argument out does, as a sentence.</param>
        public static string AtLeast(string name, int value, int least, int notGiven, string leaveOut) =>
            value == notGiven || value >= least
                ? null
                : $"'{name}' must be {least.ToString(CultureInfo.InvariantCulture)} or more; got {value.ToString(CultureInfo.InvariantCulture)}. {leaveOut}";

        /// <summary>
        /// The <c>index</c> of <c>gh_canvas zoomable</c>: where a port is inserted, or which one is
        /// removed; -1 is the index left out, which means the last position. An index past the end is
        /// the component's to refuse, because only it knows how many ports it can take.
        /// </summary>
        public static string PortIndex(int index) =>
            AtLeast("index", index, 0, -1, "Leave it out for the last position.");
    }
}
