using System;
using System.Collections.Generic;
using System.Linq;
using Grasshopper.GUI.Base;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace Cordyceps.Core
{
    /// <summary>
    /// The Grasshopper side of <see cref="IControl"/>: reads and writes a panel, slider, toggle,
    /// value list or Expression component. It decides nothing; the rules for setting a control are in
    /// <see cref="ControlChange"/>. UI thread only.
    /// </summary>
    internal sealed class GhControl : IControl
    {
        private readonly Func<ControlState> _read;
        private readonly Action<ControlState> _write;

        private GhControl(ControlKind kind, Func<ControlState> read, Action<ControlState> write)
        {
            Kind = kind;
            _read = read;
            _write = write;
        }

        public ControlKind Kind { get; }
        public decimal Minimum { get; private init; }
        public decimal Maximum { get; private init; }
        public SliderPrecision Precision { get; private init; }
        public IReadOnlyList<(string Name, string Value)> Items { get; private init; }

        private Func<ControlState, ControlState> Adjust { get; init; }

        public ControlState Read() => _read();
        public ControlState Fit(ControlState state) => Adjust == null ? state : Adjust(state);
        public void Write(ControlState state) => _write(state);

        /// <summary>
        /// The number <paramref name="slider"/> would store for <paramref name="value"/>: rounded by
        /// Grasshopper's own function to the slider's accuracy and decimal places, then kept within its
        /// range. It only answers "would this change anything?"; a reply reads the slider back instead.
        /// </summary>
        private static decimal Fit(GH_NumberSlider slider, decimal value)
        {
            var rounded = GH_SliderBase.ProcessNumber(value, slider.Slider.Type, slider.Slider.DecimalPlaces);
            return Math.Min(Math.Max(rounded, slider.Slider.Minimum), slider.Slider.Maximum);
        }

        /// <summary>
        /// Make <paramref name="slider"/> hold <paramref name="value"/> after its range or precision
        /// was set, with its bounds and value fitted to them. Grasshopper's setters leave both as they
        /// were and fit them only at the next solve, so a reply read before that would report numbers
        /// the slider is about to change.
        /// </summary>
        public static void Settle(GH_NumberSlider slider, decimal value)
        {
            slider.Slider.FixDomain();
            slider.SetSliderValue(Fit(slider, value));
        }

        /// <summary>
        /// Whether applying <paramref name="plan"/> and <see cref="Settle"/> would change any setting of
        /// <paramref name="slider"/> that the plan asks for.
        /// </summary>
        public static bool WouldChange(GH_NumberSlider slider, SliderConfigPlan plan)
        {
            var accuracy = slider.Slider.Type;
            var held = new SliderState(slider.Slider.Minimum, slider.Slider.Maximum, slider.Slider.DecimalPlaces, slider.Slider.Value);
            return SliderConfig.Changes(plan, held, NumbersOf(accuracy), (value, decimals) => GH_SliderBase.ProcessNumber(value, accuracy, decimals));
        }

        /// <summary>How <paramref name="slider"/> rounds, as it is set now.</summary>
        public static SliderPrecision PrecisionOf(GH_NumberSlider slider) =>
            new SliderPrecision(NumbersOf(slider.Slider.Type), slider.Slider.DecimalPlaces);

        private static SliderNumbers NumbersOf(GH_SliderAccuracy accuracy) => accuracy switch
        {
            GH_SliderAccuracy.Integer => SliderNumbers.Whole,
            GH_SliderAccuracy.Even => SliderNumbers.Even,
            GH_SliderAccuracy.Odd => SliderNumbers.Odd,
            _ => SliderNumbers.Decimal
        };

        /// <summary>
        /// The control <paramref name="obj"/> is, or false with the reason when it is an object that
        /// has no value to set.
        /// </summary>
        public static bool TryFor(IGH_DocumentObject obj, out GhControl control, out string error)
        {
            error = null;
            switch (obj)
            {
                case GH_Panel panel:
                    control = new GhControl(ControlKind.Panel,
                        () => ControlState.OfText(panel.UserText),
                        state => panel.UserText = state.Text);
                    return true;

                case GH_NumberSlider slider:
                    // Slider.Value, not CurrentValue: CurrentValue is the result of the slider's own
                    // expression when it has one, and writing that back would change the slider.
                    control = new GhControl(ControlKind.Slider,
                        () => ControlState.OfNumber(slider.Slider.Value),
                        state => slider.SetSliderValue(state.Number))
                    {
                        Minimum = slider.Slider.Minimum,
                        Maximum = slider.Slider.Maximum,
                        Precision = PrecisionOf(slider),
                        Adjust = state => ControlState.OfNumber(Fit(slider, state.Number))
                    };
                    return true;

                case GH_BooleanToggle toggle:
                    control = new GhControl(ControlKind.Toggle,
                        () => ControlState.OfToggle(toggle.Value),
                        state => toggle.Value = state.On);
                    return true;

                case GH_ValueList list:
                    // The items' own flags, both ways. GH_ValueList.SelectedItems selects item 0
                    // itself when a dropdown has nothing selected, and SelectItem pushes an undo
                    // record of its own and starts a solve.
                    control = new GhControl(ControlKind.ValueList,
                        () => ControlState.OfSelection(Enumerable.Range(0, list.ListItems.Count).Where(i => list.ListItems[i].Selected)),
                        state =>
                        {
                            for (int i = 0; i < list.ListItems.Count; i++)
                                list.ListItems[i].Selected = state.Selected.Contains(i);
                        })
                    {
                        Items = list.ListItems.Select(i => (i.Name, i.Expression)).ToList()
                    };
                    return true;

                case var expression when ExpressionComponent.Is(expression):
                    control = new GhControl(ControlKind.Expression,
                        () => ControlState.OfText(ExpressionComponent.Read(expression)),
                        state =>
                        {
                            ExpressionComponent.Write(expression, state.Text);
                            // The component draws its formula and is as wide as it.
                            expression.Attributes?.ExpireLayout();
                        });
                    return true;

                default:
                    control = null;
                    error = $"Cannot set value on {obj.GetType().Name}";
                    return false;
            }
        }
    }
}
