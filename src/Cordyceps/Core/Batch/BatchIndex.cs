using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Canvas;

namespace Cordyceps.Core.Batch
{
    /// <summary>
    /// The canvas as it will be once the steps accepted so far are applied: the canvas's own objects,
    /// then the ones the batch creates, which are named by their ref, or by nickname as they could be
    /// between two calls. An object that does not exist yet has no id to be named by.
    /// </summary>
    public sealed class BatchIndex : IObjectIndex
    {
        private readonly IObjectIndex _canvas;
        private readonly List<ObjectEntry> _pending = new List<ObjectEntry>();

        public BatchIndex(IObjectIndex canvas)
        {
            _canvas = canvas ?? throw new ArgumentNullException(nameof(canvas));
        }

        /// <summary>Count an object that an accepted step creates. Its <see cref="ObjectEntry.Pending"/> says which step.</summary>
        public void Add(ObjectEntry entry)
        {
            if (entry?.Pending == null) throw new ArgumentException("an object the batch creates says which step creates it", nameof(entry));
            _pending.Add(entry);
        }

        public ObjectEntry Find(Guid id) => _pending.FirstOrDefault(e => e.Id == id) ?? _canvas.Find(id);

        public IReadOnlyList<ObjectEntry> WithNickname(string nickname) =>
            With(_canvas.WithNickname(nickname), e => !e.IsGroup && string.Equals(e.NickName, nickname, StringComparison.Ordinal));

        public IReadOnlyList<ObjectEntry> WithGroupName(string name) =>
            With(_canvas.WithGroupName(name), e => e.IsGroup && string.Equals(e.NickName, name, StringComparison.Ordinal));

        public IReadOnlyList<ObjectEntry> WithPrefix(string prefix) => _canvas.WithPrefix(prefix);

        public ObjectEntry WithRef(string text) =>
            _pending.FirstOrDefault(e => string.Equals(e.Pending.Ref, text, StringComparison.Ordinal));

        public bool IsInfrastructure(Guid id) => _canvas.IsInfrastructure(id);

        public IEnumerable<ObjectEntry> Entries => _canvas.Entries.Concat(_pending);

        private IReadOnlyList<ObjectEntry> With(IReadOnlyList<ObjectEntry> canvas, Func<ObjectEntry, bool> matches)
        {
            var added = _pending.Where(matches).ToList();
            return added.Count == 0 ? canvas : canvas.Concat(added).ToList();
        }
    }

    /// <summary>
    /// Which steps cannot be judged. A step that uses an object of a refused step would only be told
    /// the object does not exist, which is the other step's fault, so it is set aside instead, and so
    /// is one that uses its object in turn. A step that uses a ref before the step that makes it is
    /// told that, rather than that the name is unknown.
    /// </summary>
    public sealed class BatchDependencies
    {
        private readonly Dictionary<string, int> _refs = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<int>> _missing = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        public BatchDependencies(IEnumerable<BatchStep> steps)
        {
            foreach (var step in steps.Where(s => s.Ref != null))
                if (!_refs.ContainsKey(step.Ref)) _refs[step.Ref] = step.Index;
        }

        /// <summary>Note that <paramref name="step"/> will create nothing. Its ref and its nickname now name an object that is missing.</summary>
        public void Missing(BatchStep step)
        {
            foreach (var name in new[] { step.WrittenRef, step.Nickname }.Where(n => !string.IsNullOrEmpty(n)).Distinct())
            {
                if (!_missing.TryGetValue(name, out var owners)) _missing[name] = owners = new List<int>();
                owners.Add(step.Index);
            }
        }

        /// <summary>
        /// The refused or set-aside steps whose objects <paramref name="step"/> uses; empty when it can be
        /// judged. For an address that is either reading of it, even when an object has the other: once
        /// the missing object is there too the address fits both ways, so the step cannot be judged
        /// without it.
        /// </summary>
        public IReadOnlyList<int> DependsOn(BatchStep step) =>
            step.ObjectTexts().SelectMany(t => t.Text != null && _missing.TryGetValue(t.Text, out var owners) ? owners : Enumerable.Empty<int>())
                .Distinct().OrderBy(i => i).ToList();

        /// <summary>
        /// The faults of a step that uses the ref of itself or of a later step, where nothing else has that
        /// name. The part of an address before its last dot is no use of a ref when the whole address
        /// names something, because <see cref="BatchAddress.TryRead"/> then reads it as that.
        /// </summary>
        public IReadOnlyList<BatchFault> UsedTooEarly(BatchStep step, IObjectIndex index) =>
            step.ObjectTexts()
                .Where(t => t.Text != null && _refs.TryGetValue(t.Text, out var owner) && owner >= step.Index
                            && !Names(index, t.Text) && !Names(index, t.Whole))
                .Distinct()
                .Select(t => BatchFault.Of(t.Argument, LookupError.Named(LookupCode.UnknownObject,
                    _refs[t.Text] == step.Index
                        ? $"'{t.Text}' is this step's own ref; a step can only use an object that an earlier step creates."
                        : $"'{t.Text}' is the ref of step {_refs[t.Text]}, which comes later. Move the step that creates it before this one.")))
                .ToList();

        // A name two objects share names something too; the step's own check says that it is ambiguous.
        private static bool Names(IObjectIndex index, string text) =>
            BatchAddress.Names(ObjectResolver.Resolve(index, text, ResolveScope.Objects));
    }
}
