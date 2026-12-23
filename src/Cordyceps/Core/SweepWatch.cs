using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>
    /// Which objects a sweep's rows depend on, and which of those would make a row untrue. An agent
    /// reads the rows with nobody checking, so an object that can put another value's result into one
    /// is refused before the sweep starts, not mentioned beside numbers that look right.
    /// </summary>
    public static class SweepHeld
    {
        // A hidden component of Grasshopper's own. Whether it lets data through is a setting in a
        // library the plugin does not reference, so it is taken to hold data back.
        private static readonly Guid DataSignal = new Guid("cdeb9d41-399a-4447-baea-e520ca743e9f");

        /// <summary>
        /// Everything <paramref name="from"/> takes data from, directly or through others, and
        /// <paramref name="from"/> itself. <paramref name="sourcesOf"/> gives one object's direct sources.
        /// The walk does not go past an object <paramref name="stopAt"/> is true for.
        /// </summary>
        public static HashSet<T> Upstream<T>(IEnumerable<T> from, Func<T, IEnumerable<T>> sourcesOf, Func<T, bool> stopAt = null)
        {
            var seen = new HashSet<T>(from);
            var next = new Stack<T>(seen);
            while (next.Count > 0)
            {
                var obj = next.Pop();
                if (stopAt != null && stopAt(obj)) continue;
                foreach (var source in sourcesOf(obj))
                    if (seen.Add(source))
                        next.Push(source);
            }
            return seen;
        }

        /// <summary>
        /// Why what comes after <paramref name="obj"/> can be the result of another value than the one
        /// just set, or null. A disabled dam is no exception: it still does not tell what follows that
        /// its data is old. A disabled recorder is, because it then gives nothing.
        /// </summary>
        public static string Why(SweepObject obj)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            if (obj.DamHolds) return "a Data Dam that is not set to Always: what follows it keeps its old data";
            if (obj.TypeId == DataSignal) return "a Data Signal, which can keep its old data";
            if (obj.IsRecorder && !obj.Disabled)
                return obj.Records
                    ? "a Data Recorder that is recording: it gives the data of every value so far, not of the last one"
                    : "a Data Recorder that is not recording: it gives what it recorded earlier";
            return null;
        }

        /// <summary>
        /// The reply refusing the sweep before anything runs, or null when nothing in
        /// <paramref name="between"/>, the objects on the way from the control to what is read, holds
        /// data back. The caller cannot allow it: allowing would not make a row true.
        /// </summary>
        public static string Refusal(IEnumerable<SweepObject> between)
        {
            var held = SweepEffects.Name(between, Why);
            if (held.Count == 0) return null;
            return new JObject
            {
                ["success"] = false,
                ["error"] = $"Nothing was changed. The {SweepPlan.Text(held.Count)} object(s) in heldBack lie between the control and an object in read, and do not pass each new value on, so a row could show the result of another value. "
                    + "Read an object before them instead, or ask the human to set a Data Dam to Always or to bypass the object. allowSideEffects does not change this.",
                ["heldBack"] = held
            }.ToString(Formatting.None);
        }
    }

    /// <summary>
    /// Notices what recomputes during a sweep without the sweep having asked. Many changes leave no
    /// undo step (a slider drag already under way, the Remote Control Panel, a Button, a trigger), but
    /// Grasshopper expires an object to recompute it, and says so.
    ///
    /// <para>Holds the latest name of each kind, because that one is the cause: an object expires what
    /// follows it before it says that it has expired itself, so the names of a chain arrive from its
    /// far end back to where it began. A chain that ends at an input therefore accounts for the swept
    /// objects named before it, which can be fed by both. Written on the UI thread and read from any.</para>
    /// </summary>
    public sealed class SweepWatch
    {
        private string _input;
        private string _swept;
        private bool _own;

        /// <summary>
        /// An object that something else changed or recomputed, which feeds what is read and which the
        /// control does not feed: rows from before and after differ in more than the swept value. Null
        /// when there is none.
        /// </summary>
        public string Input => Volatile.Read(ref _input);

        /// <summary>
        /// The control, or an object it feeds, that recomputed on its own and not because an input did:
        /// results read before it did may not have been final. Null when there is none.
        /// </summary>
        public string Swept => Volatile.Read(ref _swept);

        /// <summary>
        /// Run <paramref name="change"/>, a change the sweep itself makes, whose expiries are expected.
        /// Grasshopper raises them before it returns. UI thread only.
        /// </summary>
        public void Own(Action change)
        {
            _own = true;
            try
            {
                change();
            }
            finally
            {
                _own = false;
            }
        }

        /// <summary>Grasshopper says a watched object's results have expired.</summary>
        /// <param name="name">The object, for the reply.</param>
        /// <param name="swept">It is the control, or the control feeds it.</param>
        public void Expired(string name, bool swept)
        {
            if (_own) return;
            if (swept) Volatile.Write(ref _swept, name);
            else
            {
                Volatile.Write(ref _input, name);
                Volatile.Write(ref _swept, null);
            }
        }
    }
}
