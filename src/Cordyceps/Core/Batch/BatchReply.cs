using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Batch
{
    /// <summary>
    /// One thing wrong with one step: which argument, and the fields the single action's own refusal
    /// has (<c>error</c>, and <c>code</c>, <c>candidates</c> and the rest where it has them).
    /// </summary>
    public sealed class BatchFault
    {
        private readonly JObject _reply;

        private BatchFault(string argument, JObject reply)
        {
            Argument = argument;
            _reply = reply;
        }

        /// <summary>The step's argument at fault; null when it is the step as a whole.</summary>
        public string Argument { get; }

        public string Error => (string)_reply["error"];

        public static BatchFault Of(string argument, string message) => new BatchFault(argument, new JObject { ["error"] = message });

        public static BatchFault Of(string argument, LookupError error) =>
            From(argument ?? error?.Argument, (error ?? throw new ArgumentNullException(nameof(error))).ToReply());

        /// <summary>The refusal a single action would answer with, as a fault of <paramref name="argument"/>.</summary>
        public static BatchFault From(string argument, JObject refusal)
        {
            if (refusal == null) throw new ArgumentNullException(nameof(refusal));
            var fields = (JObject)refusal.DeepClone();
            fields.Remove("success");
            fields.Remove("argument");
            return new BatchFault(argument, fields);
        }

        internal JObject ToJson(BatchStep step, bool detailed)
        {
            var entry = BatchReply.Head(step);
            if (Argument != null) entry["argument"] = Argument;
            foreach (var field in _reply.Properties())
                if (detailed || field.Name is "error" or "code")
                    entry[field.Name] = field.Value.DeepClone();
            return entry;
        }
    }

    /// <summary>
    /// What a batch answers. <c>success: false</c> always means the canvas is as it was, unless a
    /// rollback itself failed, which <c>rolledBack: false</c> says; <c>failed</c> names the steps to
    /// fix, in the same form whether a step was refused or threw while it was applied.
    /// </summary>
    internal static class BatchReply
    {
        /// <summary>
        /// Failures that carry everything the single action would say. Those after it keep their error
        /// and code: one mistake made in every step would otherwise be a reply too long to read.
        /// </summary>
        public const int MaxDetailed = 50;

        /// <summary>A step in a reply: its position, its action, and its ref when it has one.</summary>
        internal static JObject Head(BatchStep step)
        {
            var head = new JObject { ["step"] = step.Index, ["action"] = step.Action };
            if (step.Ref != null) head["ref"] = step.Ref;
            return head;
        }

        /// <summary>The reply when at least one step was refused, so none was applied.</summary>
        /// <param name="total">How many steps the batch had.</param>
        /// <param name="failed">Each refused step with its faults.</param>
        /// <param name="notChecked">Each step set aside, with the steps it depends on.</param>
        public static string Refused(int total, IReadOnlyList<(BatchStep Step, IReadOnlyList<BatchFault> Faults)> failed,
            IReadOnlyList<(BatchStep Step, IReadOnlyList<int> DependsOn)> notChecked)
        {
            if (failed == null || failed.Count == 0) throw new ArgumentException("a refused batch has a refused step", nameof(failed));

            var entries = failed.SelectMany(f => f.Faults.Select(fault => (f.Step, Fault: fault)))
                .Select((f, i) => f.Fault.ToJson(f.Step, detailed: i < MaxDetailed)).ToList();
            var error = $"Nothing was changed: {failed.Count} of {total} step(s) cannot be done (failed).";
            if (notChecked.Count > 0)
                error += $" {notChecked.Count} more could not be checked, because they use an object that such a step would have created (notChecked).";
            error += " Correct them and send the whole batch again.";
            if (entries.Count > MaxDetailed)
                error += $" Only the first {MaxDetailed} entries of failed carry candidates and suggestions.";

            var reply = new JObject { ["success"] = false, ["error"] = error, ["total"] = total, ["failed"] = new JArray(entries) };
            if (notChecked.Count > 0)
                reply["notChecked"] = new JArray(notChecked.Select(n =>
                {
                    var entry = Head(n.Step);
                    entry["dependsOn"] = new JArray(n.DependsOn);
                    return entry;
                }));
            return reply.ToString(Formatting.None);
        }

        /// <summary>
        /// The reply of a batch whose steps were all applied: per step, what the single action replies.
        /// The edit adds <c>undo</c> and <c>solve</c>.
        /// </summary>
        public static string Applied(IReadOnlyList<(BatchStep Step, JObject Reply)> results) =>
            new JObject
            {
                ["success"] = true,
                ["total"] = results.Count,
                ["results"] = new JArray(results.Select(r =>
                {
                    var entry = Head(r.Step);
                    foreach (var field in r.Reply.Properties())
                        if (field.Name != "success") entry[field.Name] = field.Value.DeepClone();
                    return entry;
                }))
            }.ToString(Formatting.None);

        /// <summary>
        /// The edit's reply, finished: a rolled-back one names the step that threw, if one did, and one
        /// whose solve was waited for says how that ended. <c>success</c> stays the edit's own: the
        /// changes were made whatever the solve did.
        /// </summary>
        public static string Finish(string editReply, BatchStep threw, string reason, SolveOutcome solve)
        {
            if (threw == null && solve == null) return editReply;
            var reply = EditReplies.ParseBody(editReply);
            if ((bool?)reply["success"] == true)
            {
                if (solve != null) reply["solve"] = solve.ToField();
            }
            else if (threw != null)
            {
                reply["failed"] = new JArray(BatchFault.Of(null, reason).ToJson(threw, detailed: true));
            }
            return reply.ToString(Formatting.None);
        }
    }
}
