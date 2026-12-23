using System;
using System.Collections.Generic;
using Cordyceps.Core.Canvas;

namespace Cordyceps.Core.Batch
{
    /// <summary>What checking one step found: how to make it, or what is wrong with it.</summary>
    /// <typeparam name="TApply">What makes the step once every step has passed.</typeparam>
    public sealed class BatchVerdict<TApply>
    {
        private BatchVerdict(TApply apply, IReadOnlyList<BatchFault> faults)
        {
            Apply = apply;
            Faults = faults;
        }

        public TApply Apply { get; }

        /// <summary>Empty when the step can be made.</summary>
        public IReadOnlyList<BatchFault> Faults { get; }

        public static BatchVerdict<TApply> Ready(TApply apply) => new BatchVerdict<TApply>(apply, Array.Empty<BatchFault>());

        public static BatchVerdict<TApply> Refused(IReadOnlyList<BatchFault> faults) =>
            faults == null || faults.Count == 0
                ? throw new ArgumentException("a refused step says what is wrong with it", nameof(faults))
                : new BatchVerdict<TApply>(default, faults);
    }

    /// <summary>
    /// Whether a batch may be applied. Every step is looked at, in order, whatever became of the ones
    /// before it, so one reply can name several at fault; and nothing is ready to apply unless all are.
    /// The reply does not promise every fault: a step that uses a refused step's object is set aside,
    /// one fault in a step can hide another in it, and a refused wire can hide a loop that a later wire
    /// would close.
    /// </summary>
    public static class BatchCheck
    {
        /// <summary>
        /// Check every step. True with one entry per step in <paramref name="ready"/>, or false with
        /// <paramref name="refusal"/>, the call's reply, and nothing ready.
        /// </summary>
        /// <param name="steps">The batch, as <see cref="BatchRequest"/> read it.</param>
        /// <param name="index">The canvas as the steps accepted so far will leave it. Asked again for each step.</param>
        /// <param name="plan">Judges one step against the canvas. Called only for a step with no fault of its own whose objects can all be known.</param>
        /// <param name="threw">Told of a step whose <paramref name="plan"/> threw, for the log.</param>
        /// <param name="ready">What to apply, in order; null when the batch is refused.</param>
        /// <param name="refusal">The reply; null when the batch may be applied.</param>
        public static bool TryRun<TApply>(IReadOnlyList<BatchStep> steps, Func<IObjectIndex> index,
            Func<BatchStep, BatchVerdict<TApply>> plan, Action<BatchStep, Exception> threw,
            out IReadOnlyList<(BatchStep Step, TApply Apply)> ready, out string refusal)
        {
            if (steps == null) throw new ArgumentNullException(nameof(steps));
            if (index == null) throw new ArgumentNullException(nameof(index));
            if (plan == null) throw new ArgumentNullException(nameof(plan));

            var accepted = new List<(BatchStep, TApply)>(steps.Count);
            var failed = new List<(BatchStep, IReadOnlyList<BatchFault>)>();
            var notChecked = new List<(BatchStep, IReadOnlyList<int>)>();
            var dependencies = new BatchDependencies(steps);

            foreach (var step in steps)
            {
                // What is wrong with the step's own text is reported even when it also depends on a
                // refused step: it needs correcting either way.
                var faults = step.Faults;
                if (faults.Count == 0)
                {
                    var dependsOn = dependencies.DependsOn(step);
                    if (dependsOn.Count > 0)
                    {
                        notChecked.Add((step, dependsOn));
                        dependencies.Missing(step);
                        continue;
                    }
                    faults = dependencies.UsedTooEarly(step, index());
                }

                if (faults.Count == 0)
                {
                    var verdict = Judge(step, plan, threw);
                    if (verdict.Faults.Count == 0)
                    {
                        accepted.Add((step, verdict.Apply));
                        continue;
                    }
                    faults = verdict.Faults;
                }
                failed.Add((step, faults));
                dependencies.Missing(step);
            }

            bool passed = failed.Count == 0;
            ready = passed ? accepted : null;
            refusal = passed ? null : BatchReply.Refused(steps.Count, failed, notChecked);
            return passed;
        }

        private static BatchVerdict<TApply> Judge<TApply>(BatchStep step, Func<BatchStep, BatchVerdict<TApply>> plan, Action<BatchStep, Exception> threw)
        {
            try
            {
                return plan(step);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- a plugin's object can throw anything while it is built or read; nothing has changed yet, so it is that step's refusal and the other steps are still checked
            {
                threw?.Invoke(step, ex);
                return BatchVerdict<TApply>.Refused(new[] { BatchFault.Of(null, $"The object threw while the step was checked: {ex.Message}") });
            }
        }
    }
}
