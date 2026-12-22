using System;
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
        /// empty, so one bad object can never hide the others.
        /// </summary>
        public static CanvasNode Read(Guid id, NodeKind kind, bool hasSolveState,
            Func<CanvasNode> read, Func<string> nickName, Func<string> typeName, Func<string> category,
            bool keepUnreadable)
        {
            try
            {
                return read();
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- reported on the node or rethrown naming the object; third-party components can throw anything
            {
                var nick = OrEmpty(nickName);
                var error = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
                if (!keepUnreadable)
                    throw new InvalidOperationException($"Could not read canvas object '{nick}' ({id}): {error}", ex);

                return new CanvasNode
                {
                    Id = id,
                    Kind = kind,
                    TypeName = OrEmpty(typeName),
                    NickName = nick,
                    Category = OrEmpty(category),
                    HasSolveState = hasSolveState,
                    ReadError = error
                };
            }
        }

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

        private static string OrEmpty(Func<string> read)
        {
            try
            {
                return read() ?? string.Empty;
            }
            catch (Exception) // prawduct:allow prawduct/broad-except -- the object is already being reported as unreadable; its id still names it
            {
                return string.Empty;
            }
        }
    }
}
