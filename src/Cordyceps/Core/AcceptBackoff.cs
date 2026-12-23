using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cordyceps.Core
{
    /// <summary>
    /// How long the listener loop waits after it fails to accept a connection. Without a wait, a
    /// failure that lasts turns the loop into one that burns a core and pushes everything else out of
    /// the bounded log. The first failure is retried at once, so a single bad connection does not
    /// delay the next client; each one after it without a success between waits twice as long as the
    /// last, up to <see cref="Longest"/>.
    /// </summary>
    /// <remarks>Used by one loop; not thread-safe.</remarks>
    public sealed class AcceptBackoff
    {
        /// <summary>The wait after the second failure in a row.</summary>
        public static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(100);

        /// <summary>The longest wait: how late the server can be to notice that accepting works again.</summary>
        public static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);

        /// <summary>How many accepts have failed since the last one that worked.</summary>
        public int Failures { get; private set; }

        /// <summary>A connection was accepted: the next failure is a first one again.</summary>
        public void Succeeded() => Failures = 0;

        /// <summary>An accept failed. Returns how long to wait before trying again.</summary>
        public TimeSpan Failed()
        {
            if (Failures < int.MaxValue) Failures++;
            return DelayAfter(Failures);
        }

        /// <summary>The wait after this many failures in a row.</summary>
        public static TimeSpan DelayAfter(int failures)
        {
            if (failures <= 1) return TimeSpan.Zero;
            var delay = Shortest;
            for (int i = 2; i < failures && delay < Longest; i++)
                delay += delay;
            return delay < Longest ? delay : Longest;
        }

        /// <summary>
        /// Wait, but no longer than until <paramref name="stop"/> is cancelled. False when it was, so
        /// that a stop never waits out a delay.
        /// </summary>
        public static async Task<bool> WaitAsync(TimeSpan delay, CancellationToken stop)
        {
            try
            {
                await Task.Delay(delay, stop).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }
}
