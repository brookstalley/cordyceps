using System;
using System.Collections.Generic;
using System.Linq;

namespace Cordyceps.Core
{
    /// <summary>The controls <c>gh_canvas(action='set')</c> can set, by what they hold.</summary>
    public enum ControlKind
    {
        /// <summary>A panel's text.</summary>
        Panel,

        /// <summary>A number slider's value.</summary>
        Slider,

        /// <summary>A Boolean toggle's state.</summary>
        Toggle,

        /// <summary>Which of a value list's items are selected.</summary>
        ValueList,

        /// <summary>An Expression component's formula.</summary>
        Expression
    }

    /// <summary>
    /// Everything a control holds that setting it can change, so that writing a state back puts the
    /// control as it was. Immutable; two states are equal when they hold the same.
    /// </summary>
    public sealed class ControlState : IEquatable<ControlState>
    {
        private ControlState(string text, decimal number, bool on, IReadOnlyList<int> selected)
        {
            Text = text;
            Number = number;
            On = on;
            Selected = selected;
        }

        /// <summary>A panel's text or a formula. Null is the empty text, as both read it.</summary>
        public static ControlState OfText(string text) => new ControlState(text ?? string.Empty, 0m, false, null);

        /// <summary>A slider's own value, before any expression the slider applies to it.</summary>
        public static ControlState OfNumber(decimal number) => new ControlState(null, number, false, null);

        /// <summary>A toggle's state.</summary>
        public static ControlState OfToggle(bool on) => new ControlState(null, 0m, on, null);

        /// <summary>
        /// The indices of a value list's selected items. All of them, not the one a reply names: a
        /// check list can have several, and a dropdown none.
        /// </summary>
        public static ControlState OfSelection(IEnumerable<int> selected)
        {
            if (selected == null) throw new ArgumentNullException(nameof(selected));
            return new ControlState(null, 0m, false, selected.Distinct().OrderBy(i => i).ToList());
        }

        public string Text { get; }
        public decimal Number { get; }
        public bool On { get; }
        public IReadOnlyList<int> Selected { get; }

        public bool Equals(ControlState other)
        {
            if (other is null) return false;
            return string.Equals(Text, other.Text, StringComparison.Ordinal)
                && Number == other.Number
                && On == other.On
                && (Selected == null) == (other.Selected == null)
                && (Selected == null || Selected.SequenceEqual(other.Selected));
        }

        public override bool Equals(object obj) => Equals(obj as ControlState);

        public override int GetHashCode() => HashCode.Combine(Text, Number, On, Selected?.Count);
    }

    /// <summary>
    /// A control as <see cref="ControlChange"/> needs it. The Grasshopper side is
    /// <c>GhControl</c>, which only reads and writes; every decision is made here.
    /// </summary>
    public interface IControl
    {
        ControlKind Kind { get; }

        /// <summary>A slider's lower bound. Read only for <see cref="ControlKind.Slider"/>.</summary>
        decimal Minimum { get; }

        /// <summary>A slider's upper bound. Read only for <see cref="ControlKind.Slider"/>.</summary>
        decimal Maximum { get; }

        /// <summary>How a slider rounds. Read only for <see cref="ControlKind.Slider"/>.</summary>
        SliderPrecision Precision { get; }

        /// <summary>A value list's items, in order. Read only for <see cref="ControlKind.ValueList"/>.</summary>
        IReadOnlyList<(string Name, string Value)> Items { get; }

        /// <summary>What the control holds now.</summary>
        ControlState Read();

        /// <summary>
        /// What the control would hold after <see cref="Write"/> of <paramref name="state"/>: the same,
        /// except where the control adjusts it, as a slider rounds.
        /// </summary>
        ControlState Fit(ControlState state);

        /// <summary>Make the control hold <paramref name="state"/>, as nearly as it can.</summary>
        void Write(ControlState state);
    }

    /// <summary>
    /// One validated change to one control, not yet applied: how <c>gh_canvas(action='set')</c>
    /// changes a control. <c>add</c> and <c>config</c> set a slider together with its range, through
    /// <see cref="SliderConfig.Plan"/>; <c>config</c> asks <see cref="Changes"/> whether its value
    /// would change anything, so both answer that alike.
    ///
    /// <para>For several changes in one edit: <see cref="TryPlan"/> each one before the edit opens
    /// and report every error, then <see cref="Apply"/> each inside it. A change is compared with
    /// what the control holds when it is applied, so two changes to one control act in order.</para>
    ///
    /// <para>To try values and put the control back: take <see cref="ToCurrent"/> first, and apply
    /// it in a <c>finally</c>.</para>
    /// </summary>
    public sealed class ControlChange
    {
        private readonly IControl _control;

        private ControlChange(IControl control, ControlState target)
        {
            _control = control;
            Target = target;
        }

        /// <summary>What the change makes the control hold.</summary>
        public ControlState Target { get; }

        /// <summary>
        /// Read <paramref name="value"/> as a value for <paramref name="control"/>, or say why it is
        /// not one. Changes nothing.
        /// </summary>
        public static bool TryPlan(IControl control, string value, out ControlChange change, out string error)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            change = null;
            if (!TryParse(control, value, out var target, out error)) return false;
            change = new ControlChange(control, target);
            return true;
        }

        /// <summary>A change to exactly what <paramref name="control"/> holds now: apply it later to put the control back.</summary>
        public static ControlChange ToCurrent(IControl control)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            return new ControlChange(control, control.Read());
        }

        /// <summary>A change to a state taken from this control earlier.</summary>
        public static ControlChange To(IControl control, ControlState state) =>
            new ControlChange(control ?? throw new ArgumentNullException(nameof(control)), state ?? throw new ArgumentNullException(nameof(state)));

        /// <summary>
        /// Make the change and return what the control holds afterwards, read back from it. When the
        /// control already holds the target, or what it would make of the target, nothing is written
        /// and <paramref name="beforeWrite"/> is not called.
        /// </summary>
        /// <param name="beforeWrite">
        /// What must happen before the control changes. Inside an edit, that is recording it
        /// (<c>tx.RecordGeneric</c>), which also makes it recompute at commit.
        /// </param>
        public ControlState Apply(Action beforeWrite)
        {
            if (beforeWrite == null) throw new ArgumentNullException(nameof(beforeWrite));
            if (!Changes(_control, Target)) return _control.Read();

            beforeWrite();
            _control.Write(Target);
            return _control.Read();
        }

        /// <summary>
        /// Whether writing <paramref name="target"/> would change what <paramref name="control"/>
        /// holds: false when it holds the target already, or what it would make of the target.
        /// </summary>
        public static bool Changes(IControl control, ControlState target)
        {
            if (control == null) throw new ArgumentNullException(nameof(control));
            var held = control.Read();
            return !held.Equals(target) && !held.Equals(control.Fit(target));
        }

        private static bool TryParse(IControl control, string value, out ControlState target, out string error)
        {
            target = null;
            error = null;
            switch (control.Kind)
            {
                // Any text is a formula here: whether it parses is known when it is solved.
                case ControlKind.Expression:
                case ControlKind.Panel:
                    target = ControlState.OfText(value);
                    return true;

                case ControlKind.Slider:
                    if (!SliderConfig.TryParseValue(value, control.Minimum, control.Maximum, out var number, out error))
                        return false;
                    target = ControlState.OfNumber(number);
                    return true;

                case ControlKind.Toggle:
                    // Strict, like 'enabled': an unrecognised word is an error, never read as false.
                    if (!ParseHelpers.TryParseBool(value, out bool on))
                    {
                        error = $"Invalid toggle value: '{value}'. Use true/false, 1/0, or yes/no.";
                        return false;
                    }
                    target = ControlState.OfToggle(on);
                    return true;

                case ControlKind.ValueList:
                    for (int i = 0; value != null && i < control.Items.Count; i++)
                    {
                        if (string.Equals(control.Items[i].Name, value, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(control.Items[i].Value, value, StringComparison.OrdinalIgnoreCase))
                        {
                            target = ControlState.OfSelection(new[] { i });
                            return true;
                        }
                    }
                    error = $"Value '{value}' not found in list. Available: {string.Join(", ", control.Items.Select(i => i.Name))}";
                    return false;

                default:
                    throw new ArgumentOutOfRangeException(nameof(control), control.Kind, "No rule for setting this kind of control.");
            }
        }

        /// <summary>The reply of <c>gh_canvas(action='set')</c>.</summary>
        /// <param name="id">The control's full GUID.</param>
        /// <param name="type">The control's type name.</param>
        /// <param name="requested">The value as the caller sent it.</param>
        /// <param name="held">What <see cref="Apply"/> returned.</param>
        public Dictionary<string, object> Reply(string id, string type, string requested, ControlState held)
        {
            if (held == null) throw new ArgumentNullException(nameof(held));
            var reply = new Dictionary<string, object>
            {
                ["success"] = true,
                ["id"] = id,
                ["type"] = type,
                ["value"] = requested
            };

            // A slider rounds, so its reply says what it holds, and a formula is read back so the
            // caller can check the write. The other kinds hold what they were given, and their reply
            // keeps the caller's own spelling of it ("yes", an item's name in any case).
            if (_control.Kind == ControlKind.Slider)
            {
                reply["value"] = SliderConfig.NumberText(held.Number);
                SliderConfig.AddAdjustment(reply, requested, held.Number, _control.Precision);
            }
            else if (_control.Kind == ControlKind.Expression)
            {
                reply["value"] = held.Text;
            }
            return reply;
        }
    }
}
