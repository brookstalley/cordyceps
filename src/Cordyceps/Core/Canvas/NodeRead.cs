using System;
using System.Collections.Generic;
using System.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>
    /// What happens when reading one canvas object fails. Host-free: the reader passes in what to
    /// read, and the rule here decides whether the failure ends the read or marks the one object.
    /// Third-party components can throw from any member, their name included.
    /// </summary>
    public static class NodeRead
    {
        /// <summary>The most objects <see cref="UnreadableText"/> names.</summary>
        public const int NamedCap = 10;

        /// <summary>
        /// The node <paramref name="read"/> returns. When it throws and <paramref name="keepUnreadable"/>
        /// is set, a node that holds only the object's identity and <see cref="CanvasNode.ReadError"/>;
        /// otherwise an exception naming the object. A name, type or category that throws too is left
        /// empty, so one bad object can never hide the others. A kept failure goes to
        /// <paramref name="onKept"/> whole, because the node holds only its message.
        /// </summary>
        public static CanvasNode Read(Guid id, NodeKind kind, bool hasSolveState,
            Func<CanvasNode> read, Func<string> nickName, Func<string> typeName, Func<string> category,
            bool keepUnreadable, Action<Exception> onKept = null, Func<bool> isDefaultNickName = null) =>
            Try(read, ex =>
            {
                bool nickNameUnread = false, defaultUnread = false;
                var nick = Try(nickName, _ => { nickNameUnread = true; return string.Empty; }) ?? string.Empty;
                // When it cannot be told, nobody can say the name was chosen, so it is treated as
                // the default: such a name never selects what a call removes.
                var isDefault = isDefaultNickName != null && Try(isDefaultNickName, _ => { defaultUnread = true; return true; });
                var error = MessageOf(ex);
                if (!keepUnreadable)
                    throw new InvalidOperationException($"Could not read canvas object '{nick}' ({id}): {error}", ex);

                onKept?.Invoke(ex);
                return new CanvasNode
                {
                    Id = id,
                    Kind = kind,
                    TypeName = OrEmpty(typeName),
                    NickName = nick,
                    NickNameUnread = nickNameUnread,
                    IsDefaultNickName = isDefault,
                    DefaultNickNameUnread = defaultUnread,
                    Category = OrEmpty(category),
                    HasSolveState = hasSolveState,
                    ReadError = error
                };
            });

        /// <summary>
        /// What <paramref name="read"/> returns, or what <paramref name="onFailure"/> makes of the
        /// exception. The one catch around a read of a canvas object's own members.
        /// </summary>
        public static T Try<T>(Func<T> read, Func<Exception, T> onFailure)
        {
            try
            {
                return read();
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- handed whole to the caller, which must answer for it; third-party components can throw anything
            {
                return onFailure(ex);
            }
        }

        /// <summary>The exception's message, or its type name when it has none.</summary>
        public static string MessageOf(Exception ex) =>
            string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;

        /// <summary>
        /// The objects with solve state that could not be read, each named with its error; null when
        /// there are none. Past <see cref="NamedCap"/> the rest are counted.
        /// </summary>
        public static string UnreadableText(CanvasSnapshot snapshot)
        {
            var failed = snapshot.Nodes.Where(n => n.ReadError != null && ObjectHealth.IsSubject(n)).ToList();
            if (failed.Count == 0) return null;
            var named = failed.Take(NamedCap)
                .Select(n => $"'{ObjectHealth.LabelFor(n.NickName, n.TypeName)}' ({n.Id}): {n.ReadError}")
                .ToList();
            if (failed.Count > NamedCap)
                named.Add($"+{failed.Count - NamedCap} more, which gh_inspect(action='status') lists");
            return string.Join("; ", named);
        }

        /// <summary>
        /// The <c>unread</c> statement of a view that prints wiring: the wires the reader could not
        /// place, and the objects that threw, whose own wires are unknown. Null when the canvas was
        /// read whole.
        /// </summary>
        public static string UnreadText(CanvasSnapshot snapshot)
        {
            var wires = OutlineView.UnreadText(snapshot.UnreadWires);
            var objects = UnreadableText(snapshot);
            if (objects != null) objects = "wires into these objects are missing because they threw while being read: " + objects;
            return wires != null && objects != null ? $"{wires}. Also, {objects}" : wires ?? objects;
        }

        /// <summary>
        /// The <c>unread</c> statement about what the document holds but does not show, so that a reply
        /// which leaves it out says so; null when there is none. Its id is all that is given: an object
        /// in this state is left behind by an undo or a script, and is not one to ask.
        /// </summary>
        /// <param name="ids">The objects left out.</param>
        /// <param name="kind">What they are: <c>group(s)</c>, <c>object(s)</c>.</param>
        /// <param name="consequence">What the reply therefore does not do with them.</param>
        public static string NotShownText(IReadOnlyList<Guid> ids, string kind, string consequence)
        {
            if (ids.Count == 0) return null;
            var named = ids.Take(NamedCap).Select(id => id.ToString()).ToList();
            if (ids.Count > NamedCap) named.Add($"+{ids.Count - NamedCap} more");
            return $"{ids.Count} {kind} are held by the document but not shown on the canvas, so they are not {consequence}: {string.Join("; ", named)}";
        }

        /// <summary>What was left out, then what threw, as one <c>unread</c> text; null when there is neither.</summary>
        public static string Both(string notShown, string threw) =>
            notShown != null && threw != null ? $"{notShown}. Also, {threw}" : notShown ?? threw;

        // The object is already being reported as unreadable, and its id still names it.
        private static string OrEmpty(Func<string> read) => Try(read, _ => string.Empty) ?? string.Empty;
    }

    /// <summary>
    /// The parts of one object, each read on its own: a part that throws is noted with its error and
    /// the rest are still read.
    /// </summary>
    public sealed class PartReads
    {
        private readonly Dictionary<NodePart, string> _unread = new Dictionary<NodePart, string>();
        private readonly Action<Exception> _onFailure;

        /// <param name="onFailure">Given each exception whole, for the log.</param>
        public PartReads(Action<Exception> onFailure = null)
        {
            _onFailure = onFailure;
        }

        /// <summary>The parts that threw, each with its first error.</summary>
        public IReadOnlyDictionary<NodePart, string> Unread => _unread;

        /// <summary>What <paramref name="read"/> returns, or <paramref name="fallback"/> when it throws.</summary>
        public T Read<T>(NodePart part, Func<T> read, T fallback) => NodeRead.Try(read, ex =>
        {
            _onFailure?.Invoke(ex);
            if (!_unread.ContainsKey(part)) _unread[part] = NodeRead.MessageOf(ex);
            return fallback;
        });
    }

    /// <summary>
    /// The exceptions one canvas read survived, for the log. The reply carries only messages, so
    /// this is where the type and stack of a failing component are kept.
    /// </summary>
    public sealed class ReadFailures
    {
        /// <summary>The most exceptions <see cref="LogText"/> prints, so a bad document cannot flood the log.</summary>
        public const int Cap = 10;

        private readonly List<(string What, Exception Error, Guid? About)> _items = new List<(string, Exception, Guid?)>();

        /// <param name="what">What was being read, for the log line.</param>
        /// <param name="error">The exception, whole.</param>
        /// <param name="about">
        /// The object that threw, when it is known: readers word <paramref name="what"/> differently, and
        /// its id is how <see cref="LoggedFailures"/> knows they met the same failure.
        /// </param>
        public void Add(string what, Exception error, Guid? about = null) => _items.Add((what, error, about));

        /// <summary>One log entry for the whole read, each exception with its type and stack; null when nothing failed.</summary>
        public string LogText()
        {
            if (_items.Count == 0) return null;
            var lines = _items.Take(Cap).Select(i => $"{i.What}: {i.Error}").ToList();
            if (_items.Count > Cap) lines.Add($"+{_items.Count - Cap} more");
            return $"{_items.Count} canvas read(s) failed: " + string.Join(Environment.NewLine, lines);
        }

        /// <summary>
        /// The same entry without the failures <paramref name="logged"/> already has; null when it has
        /// them all. What is printed here is noted there, so write the text to its log straight away.
        /// </summary>
        public string LogText(LoggedFailures logged)
        {
            if (logged == null) throw new ArgumentNullException(nameof(logged));
            var fresh = new ReadFailures();
            var seen = new HashSet<string>();
            var keys = new List<string>();
            foreach (var item in _items)
            {
                var key = LoggedFailures.KeyOf(item.About?.ToString() ?? item.What, item.Error);
                if (logged.Has(key) || !seen.Add(key)) continue;
                fresh._items.Add(item);
                keys.Add(key);
            }
            // The ones past the cap are only counted, so they are still to be logged.
            logged.Note(keys.Take(Cap));
            return fresh.LogText();
        }
    }

    /// <summary>
    /// Which failed reads a log already holds in full. One object that throws is met again by every
    /// lookup by name, and its exception and stack written each time would push everything else out
    /// of the log. A failure whose entry has been dropped or cleared is no longer held, so it is
    /// written again: the log can always say why an object is unreadable.
    /// </summary>
    public sealed class LoggedFailures
    {
        private readonly LogBuffer _log;
        private readonly Dictionary<string, long> _entryOf = new Dictionary<string, long>();

        public LoggedFailures(LogBuffer log)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>
        /// One failure: the object, the exception's type and where it was thrown, down to the first
        /// Cordyceps frame, so that every reader that asks the object the same thing meets the same one.
        /// The message is left out because it can differ each time.
        /// </summary>
        internal static string KeyOf(string subject, Exception error)
        {
            var frames = (error.StackTrace ?? string.Empty).Split('\n').Select(f => f.Trim());
            var own = frames.Take(1).Concat(frames.Skip(1).TakeWhile(f => !f.Contains(" Cordyceps.")));
            return string.Join("\n", own.Prepend(error.GetType().FullName).Prepend(subject));
        }

        internal bool Has(string key)
        {
            lock (_entryOf) return _entryOf.TryGetValue(key, out var number) && _log.Holds(number);
        }

        /// <summary>Note that the next entry of the log holds these.</summary>
        internal void Note(IEnumerable<string> keys)
        {
            lock (_entryOf)
            {
                foreach (var gone in _entryOf.Where(e => !_log.Holds(e.Value)).Select(e => e.Key).ToList())
                    _entryOf.Remove(gone);
                // Another thread may write first; the number is then an older entry's, and the worst
                // that does is log the failure again a little early.
                var next = _log.Added;
                foreach (var key in keys) _entryOf[key] = next;
            }
        }
    }

    /// <summary>
    /// The objects a listing could not describe in full, for its <c>unread</c> field: the listing
    /// answers for every other object and names these.
    /// </summary>
    public sealed class UnreadObjects
    {
        private readonly List<(Guid Id, string Error)> _objects = new List<(Guid, string)>();

        /// <summary>The exceptions themselves, for the log.</summary>
        public ReadFailures Failures { get; } = new ReadFailures();

        /// <summary>
        /// What <paramref name="read"/> returns, or <paramref name="fallback"/> when it throws. An
        /// object is named once however many of its reads throw, with the first error.
        /// </summary>
        public T Read<T>(Guid id, Func<T> read, T fallback) => NodeRead.Try(read, ex =>
        {
            Failures.Add($"object {id}", ex, id);
            Add(id, NodeRead.MessageOf(ex));
            return fallback;
        });

        /// <summary>
        /// Name an object when one of <paramref name="parts"/> is among those it did not give; with no
        /// parts, when any is.
        /// </summary>
        public void AddParts(Guid id, IReadOnlyDictionary<NodePart, string> unread, params NodePart[] parts)
        {
            foreach (var part in unread.Where(u => parts.Length == 0 || parts.Contains(u.Key)))
                Add(id, part.Value);
        }

        private void Add(Guid id, string error)
        {
            if (_objects.All(o => o.Id != id)) _objects.Add((id, error));
        }

        /// <summary>
        /// The <c>unread</c> field: <paramref name="consequence"/> and the objects with their errors,
        /// up to <see cref="NodeRead.NamedCap"/>. Past that it says where the rest are listed, unless
        /// <paramref name="inStatus"/> is false: <c>status</c> lists no groups and no scribbles. Null when
        /// every object was read.
        /// </summary>
        public string Text(string consequence, bool inStatus = true)
        {
            if (_objects.Count == 0) return null;
            var named = _objects.Take(NodeRead.NamedCap).Select(o => $"{o.Id}: {o.Error}").ToList();
            if (_objects.Count > NodeRead.NamedCap)
                named.Add($"+{_objects.Count - NodeRead.NamedCap} more{(inStatus ? ", which gh_inspect(action='status') lists" : "")}");
            return $"{_objects.Count} object(s) threw while being read, so {consequence}: {string.Join("; ", named)}";
        }
    }
}
