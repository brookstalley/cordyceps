using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>
    /// <c>gh_inspect(action='status')</c> as a projection of the snapshot outline reads, so the two
    /// list the same objects with the same health. Host-free.
    /// </summary>
    public static class StatusView
    {
        /// <summary>
        /// The whole reply: every object with solve state (<see cref="ObjectHealth.IsSubject(CanvasNode)"/>)
        /// in document order, and counts over the same list. <paramref name="category"/> keeps only
        /// objects from that ribbon tab, case ignored; null or empty keeps all. An object that could not
        /// be read is listed as UNREADABLE with its error, and only then does the reply carry
        /// <c>summary.unreadable</c> and <c>unread</c>. Needs a Full snapshot.
        /// </summary>
        public static JObject Reply(CanvasSnapshot snapshot, string category = null)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            int ok = 0, errors = 0, warnings = 0, disconnected = 0, unreadable = 0;
            // "components" is the key callers read; parameter objects are listed under it too.
            var components = new JArray();
            foreach (var node in snapshot.Nodes.Where(ObjectHealth.IsSubject))
            {
                // An unreadable object whose tab is unknown too may belong to this one, so it is kept.
                bool tabUnknown = node.ReadError != null && node.Category.Length == 0;
                if (!string.IsNullOrEmpty(category) && !tabUnknown
                    && !string.Equals(node.Category, category, StringComparison.OrdinalIgnoreCase)) continue;

                var health = ObjectHealth.Classify(node);
                switch (health.Status)
                {
                    case HealthStatus.Error: errors++; break;
                    case HealthStatus.Warning: warnings++; break;
                    case HealthStatus.Disconnected: disconnected++; break;
                    case HealthStatus.Unreadable: unreadable++; break;
                    default: ok++; break;
                }

                components.Add(new JObject
                {
                    ["id"] = node.Id.ToString(),
                    ["name"] = ObjectHealth.LabelFor(node.NickName, node.TypeName),
                    ["type"] = node.TypeName,
                    ["status"] = health.StatusText,
                    ["message"] = health.Message
                });
            }

            var summary = new JObject
            {
                ["total"] = components.Count,
                ["ok"] = ok,
                ["error"] = errors,
                ["warning"] = warnings,
                ["disconnected"] = disconnected
            };
            var reply = new JObject { ["success"] = true, ["summary"] = summary, ["components"] = components };
            if (unreadable > 0)
            {
                summary["unreadable"] = unreadable;
                reply["unread"] = $"{unreadable} object(s) threw while being read, so their health is unknown; each is listed with status UNREADABLE and its error";
            }
            return reply;
        }
    }
}
