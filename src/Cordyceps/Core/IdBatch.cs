using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>One entry of a many-id call after resolution: an object id or why there is none, never both.</summary>
    public sealed class IdOutcome
    {
        public IdOutcome(int index, string text, Guid? id, LookupError failure, int? duplicateOf)
        {
            Index = index;
            Text = text;
            Id = id;
            Failure = failure;
            DuplicateOf = duplicateOf;
        }

        /// <summary>The entry's 0-based position in the caller's list.</summary>
        public int Index { get; }

        /// <summary>The caller's text, unchanged; failure entries echo this.</summary>
        public string Text { get; }

        /// <summary>The resolved object; null when the entry failed.</summary>
        public Guid? Id { get; }

        /// <summary>Why the entry failed, with the code and candidates of a refused name; null when it resolved.</summary>
        public LookupError Failure { get; }

        public string Error => Failure?.Message;
        public bool IsResolved => Failure == null;

        /// <summary>The 0-based position of an earlier entry that resolved to the same object; null otherwise.</summary>
        public int? DuplicateOf { get; }

        /// <summary><c>same object as entry i</c> when this entry repeats an earlier one; null otherwise.</summary>
        public string Note => DuplicateOf.HasValue ? $"same object as entry {DuplicateOf.Value}" : null;

        /// <summary>True for an entry the caller's action should apply to: resolved, and not a repeat.</summary>
        public bool ActOn => IsResolved && !DuplicateOf.HasValue;
    }

    /// <summary>What an action that reports on each entry has to say: one result per entry, and the counts.</summary>
    public sealed class EntryReport
    {
        public EntryReport(IReadOnlyList<object> results, int succeeded, IReadOnlyList<Guid> applied, LookupError firstFailure)
        {
            Results = results;
            Succeeded = succeeded;
            Applied = applied;
            FirstFailure = firstFailure;
        }

        /// <summary>One serialisable result per entry, in the caller's order.</summary>
        public IReadOnlyList<object> Results { get; }

        /// <summary>Entries that succeeded, counting a repeat of one that did.</summary>
        public int Succeeded { get; }

        public int Failed => Results.Count - Succeeded;

        /// <summary>The objects acted on, each once, in the caller's order.</summary>
        public IReadOnlyList<Guid> Applied { get; }

        /// <summary>Why the first failed entry failed; null when none did.</summary>
        public LookupError FirstFailure { get; }

        /// <summary>The first failed entry's error; null when none failed.</summary>
        public string FirstError => FirstFailure?.Message;
    }

    /// <summary>
    /// The host-free half of every call that names several canvas objects at once (<c>ids</c>,
    /// <c>moves</c>, member arrays). Every entry is resolved before the caller changes anything, so
    /// a typo in entry five can never leave entries one to four half-applied; a repeat of an earlier
    /// entry is marked so the object is acted on once. The per-text resolution itself (GUID, prefix,
    /// nickname) is passed in, so this file never sees Grasshopper.
    /// </summary>
    public static class IdBatch
    {
        /// <summary>
        /// Resolve every text with <paramref name="resolve"/>, which returns either an id or why there is none.
        /// Call this before the first mutation.
        /// </summary>
        public static IReadOnlyList<IdOutcome> Collect(IReadOnlyList<string> texts, Func<string, (Guid? Id, LookupError Error)> resolve)
        {
            if (resolve == null) throw new ArgumentNullException(nameof(resolve));
            var outcomes = new List<IdOutcome>();
            var first = new Dictionary<Guid, int>();
            for (int i = 0; i < (texts?.Count ?? 0); i++)
            {
                var (id, error) = resolve(texts[i]);
                if (error == null && !id.HasValue)
                    error = LookupError.Named(LookupCode.UnknownObject, "Component not found");
                if (error != null)
                {
                    outcomes.Add(new IdOutcome(i, texts[i], null, error, null));
                    continue;
                }

                int? dup = null;
                if (first.TryGetValue(id.Value, out var earlier)) dup = earlier;
                else first[id.Value] = i;
                outcomes.Add(new IdOutcome(i, texts[i], id, null, dup));
            }
            return outcomes;
        }

        /// <summary>
        /// For an all-or-nothing action: null when every entry resolved, else one message naming every
        /// entry that did not, by position and text, and saying that nothing was changed. The reply's
        /// <c>unresolved</c> has each one's own code and candidates.
        /// </summary>
        public static LookupError AllOrNothingError(IReadOnlyList<IdOutcome> outcomes, string field)
        {
            var failed = (outcomes ?? Array.Empty<IdOutcome>()).Where(o => !o.IsResolved).ToList();
            if (failed.Count == 0) return null;
            var parts = failed.Select(o => $"{field}[{o.Index}] '{o.Text}': {o.Error}");
            return LookupError.Several(
                $"Nothing was changed: {failed.Count} of {outcomes.Count} {field} did not resolve. {string.Join("; ", parts)}",
                failed.Select(o => new UnresolvedId(o.Index, o.Text, o.Failure)).ToList());
        }

        /// <summary>
        /// For an action whose entries each carry their own payload (<c>moves</c>: a position per
        /// entry), two entries for one object are two different requests, so acting once would drop
        /// one silently. Every repeat becomes a failed entry,
        /// <c>same object as entry i: {reason}</c>; the first entry for the object is unchanged
        /// and still acted on. Idempotent actions (delete, preview, enable) keep
        /// <see cref="Collect"/>'s act-once-with-a-note instead.
        /// <see cref="ReportMoves"/> applies this itself.
        /// </summary>
        public static IReadOnlyList<IdOutcome> RefuseRepeats(IReadOnlyList<IdOutcome> outcomes, string reason)
        {
            if (string.IsNullOrEmpty(reason)) throw new ArgumentException("a reason is required", nameof(reason));
            return (outcomes ?? Array.Empty<IdOutcome>())
                .Select(o => o.DuplicateOf.HasValue && o.IsResolved
                    ? new IdOutcome(o.Index, o.Text, null, LookupError.Plain($"{o.Note}: {reason}"), o.DuplicateOf)
                    : o)
                .ToList();
        }

        /// <summary>
        /// For <c>moves</c>: an entry that is not an object names nothing, so looking its id up can only
        /// say that an id is missing. Its own error is the outcome instead, with no code, as a
        /// malformed entry of <c>connections</c> has none.
        /// </summary>
        public static IReadOnlyList<IdOutcome> RefuseMalformed(IReadOnlyList<IdOutcome> outcomes, IReadOnlyList<MoveEntry> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            return (outcomes ?? Array.Empty<IdOutcome>())
                .Select(o => entries[o.Index].IsObject
                    ? o
                    : new IdOutcome(o.Index, o.Text, null, LookupError.Plain(entries[o.Index].Error), null))
                .ToList();
        }

        /// <summary>The ids to act on, in the caller's order, each once.</summary>
        public static IReadOnlyList<Guid> DistinctIds(IReadOnlyList<IdOutcome> outcomes) =>
            (outcomes ?? Array.Empty<IdOutcome>()).Where(o => o.ActOn).Select(o => o.Id.Value).ToList();

        /// <summary>How <c>delete</c> ends the error of a repeat whose first entry failed.</summary>
        public const string RepeatOfUndeleted = "which was not deleted";

        /// <summary>How <c>preview</c> and <c>enable</c> end the same error.</summary>
        public const string RepeatOfFailure = "which failed";

        /// <summary>
        /// Walk the entries of an idempotent action (<c>delete</c>, <c>preview</c>, <c>enable</c>) and
        /// report each as <c>{id, success}</c>. An unresolved entry reports its error; a repeat
        /// reports what happened to the first entry for the object, with a note; every other entry
        /// is handed to <paramref name="act"/>, which returns null once it has acted or why it
        /// cannot. A failure echoes the caller's text; a success names the resolved id. A refused name
        /// has its code and candidates on its entry; any other failure has the error alone.
        /// </summary>
        public static EntryReport ReportChanges(IReadOnlyList<IdOutcome> outcomes, string repeatFailure,
            Func<IdOutcome, string> act)
        {
            if (string.IsNullOrEmpty(repeatFailure)) throw new ArgumentException("a repeat wording is required", nameof(repeatFailure));
            if (act == null) throw new ArgumentNullException(nameof(act));
            return Walk(outcomes,
                outcome =>
                {
                    var error = act(outcome);
                    return error == null ? (new { id = outcome.Id.Value.ToString(), success = true }, null) : ((object)null, error);
                },
                text => new JObject { ["id"] = text, ["success"] = false },
                repeatFailure);
        }

        /// <summary>
        /// A call that named one object and failed has its <c>error</c>, and a refused name's
        /// <c>code</c> and <c>candidates</c>, at the top of the reply, where an agent reads a single
        /// failure, whatever the action. The entry in <c>results</c> keeps them too. Adds nothing to a
        /// call that named several objects, or one that succeeded.
        /// </summary>
        public static JObject AddSingleFailure(JObject reply, EntryReport report)
        {
            if (reply == null) throw new ArgumentNullException(nameof(reply));
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (report.Results.Count != 1 || report.FirstFailure == null) return reply;
            reply["error"] = report.FirstError;
            report.FirstFailure.AddTo(reply);
            return reply;
        }

        /// <summary>
        /// The reply of <c>move</c>. A call that moved one object and succeeded answers with that
        /// entry alone; every other call answers with the counts and one result per entry, and one
        /// object that failed also has its error at the top (<see cref="AddSingleFailure"/>).
        /// </summary>
        public static string MoveReply(EntryReport report)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (report.Results.Count == 1 && report.Succeeded == 1)
                return JsonConvert.SerializeObject(report.Results[0]);

            var reply = new JObject
            {
                ["success"] = report.Failed == 0,
                ["total"] = report.Results.Count,
                ["succeeded"] = report.Succeeded,
                ["failed"] = report.Failed
            };
            AddSingleFailure(reply, report);
            reply["results"] = JArray.FromObject(report.Results);
            return reply.ToString(Formatting.None);
        }

        /// <summary>
        /// The reply of <c>preview</c> and <c>enable</c>: the state asked for, the counts and one result
        /// per entry. <c>error</c> says how many failed; for one object it is that object's own error,
        /// with a refused name's <c>code</c> and <c>candidates</c> beside it.
        /// </summary>
        /// <param name="flagField">The name of the state asked for (<c>previewEnabled</c>, <c>enabled</c>).</param>
        /// <param name="flag">The state asked for.</param>
        public static string ToggleReply(EntryReport report, string flagField, bool flag)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (string.IsNullOrEmpty(flagField)) throw new ArgumentException("a field name is required", nameof(flagField));

            var reply = new JObject
            {
                ["success"] = report.Failed == 0,
                [flagField] = flag,
                ["changedCount"] = report.Applied.Count,
                ["failedCount"] = report.Failed,
                ["results"] = JArray.FromObject(report.Results),
                ["error"] = report.Failed > 0 ? $"{report.Failed} of {report.Results.Count} id(s) failed — see results" : null
            };
            return AddSingleFailure(reply, report).ToString(Formatting.None);
        }

        /// <summary>
        /// The reply of <c>delete</c>. One id answers with what became of it, a refused name's code
        /// and candidates included; several answer with one result each.
        /// </summary>
        public static string DeleteReply(EntryReport report)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            var deletedIds = report.Applied.Select(g => g.ToString()).ToList();
            if (report.Results.Count == 1)
            {
                var reply = new JObject
                {
                    ["success"] = report.Succeeded == 1,
                    ["deleted"] = deletedIds.FirstOrDefault(),
                    ["error"] = null
                };
                return AddSingleFailure(reply, report).ToString(Formatting.None);
            }
            return JsonConvert.SerializeObject(new { success = report.Failed == 0, total = report.Results.Count, succeeded = report.Succeeded, failed = report.Failed, deletedIds, results = report.Results });
        }

        /// <summary>
        /// Walk the entries of <c>move</c> and report each as <c>{success, id}</c>, with the position
        /// on a success. Repeats are refused first (<see cref="RefuseRepeats"/>), since each entry
        /// carries its own position. <paramref name="act"/> returns the position it takes the object
        /// to, or why it cannot.
        /// </summary>
        public static EntryReport ReportMoves(IReadOnlyList<IdOutcome> outcomes,
            Func<IdOutcome, (double X, double Y, string Error)> act)
        {
            if (act == null) throw new ArgumentNullException(nameof(act));
            return Walk(RefuseRepeats(outcomes, "give one position per object"),
                outcome =>
                {
                    var (x, y, error) = act(outcome);
                    return error == null ? (new { success = true, id = outcome.Id.Value.ToString(), x, y }, null) : ((object)null, error);
                },
                text => new JObject { ["success"] = false, ["id"] = text },
                repeatFailure: null); // no repeat reaches the walk as one: each is already a failed entry
        }

        /// <summary>
        /// The one loop over resolved entries: unresolved, repeat of an earlier entry, act.
        /// <paramref name="failed"/> starts a failed entry; its error, and a refused name's code and
        /// candidates, are added here.
        /// </summary>
        private static EntryReport Walk(IReadOnlyList<IdOutcome> outcomes,
            Func<IdOutcome, (object Result, string Error)> act,
            Func<string, JObject> failed,
            string repeatFailure)
        {
            var results = new List<object>();
            var applied = new List<Guid>();
            var done = new HashSet<Guid>();
            int succeeded = 0;
            LookupError firstFailure = null;

            JObject Fail(string text, LookupError error)
            {
                var result = failed(text);
                result["error"] = error.Message;
                results.Add(error.AddTo(result));
                firstFailure ??= error;
                return result;
            }

            foreach (var outcome in outcomes ?? Array.Empty<IdOutcome>())
            {
                if (!outcome.IsResolved)
                {
                    Fail(outcome.Text, outcome.Failure);
                }
                else if (!outcome.ActOn)
                {
                    // The object was acted on once, by the earlier entry, so report that outcome.
                    if (done.Contains(outcome.Id.Value))
                    {
                        results.Add(new { id = outcome.Id.Value.ToString(), success = true, note = outcome.Note });
                        succeeded++;
                    }
                    else
                    {
                        Fail(outcome.Text, LookupError.Plain($"{outcome.Note}, {repeatFailure}"))["note"] = outcome.Note;
                    }
                }
                else
                {
                    var (result, error) = act(outcome);
                    if (error != null)
                    {
                        Fail(outcome.Text, LookupError.Plain(error));
                        continue;
                    }
                    results.Add(result);
                    succeeded++;
                    done.Add(outcome.Id.Value);
                    applied.Add(outcome.Id.Value);
                }
            }
            return new EntryReport(results, succeeded, applied, firstFailure);
        }

        /// <summary>Why a move cannot take an object that has no canvas attributes.</summary>
        public static string NoPositionError(string nickname, Guid id) =>
            $"'{nickname}' ({id}) has no canvas attributes, so it has no position to set";

        /// <summary>
        /// Why a move cannot take a group, to follow "X is a group;": Grasshopper draws a group around its
        /// members and ignores a position set on it, so a move would answer success and do nothing.
        /// </summary>
        public const string GroupHasNoPosition =
            "Grasshopper draws it around its members, so it has no position to set. Move the members with gh_canvas(action='group_move', id='...', dx=..., dy=...)";

        /// <summary><c>field[i]: same object as entry j</c> for every repeated entry; empty when there are none.</summary>
        public static IReadOnlyList<string> DuplicateNotes(IReadOnlyList<IdOutcome> outcomes, string field) =>
            (outcomes ?? Array.Empty<IdOutcome>()).Where(o => o.DuplicateOf.HasValue).Select(o => $"{field}[{o.Index}]: {o.Note}").ToList();
    }
}
