using System;
using System.Collections.Generic;
using System.Linq;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace Cordyceps.Core
{
    /// <summary>
    /// The Grasshopper side of <see cref="IControl"/>: reads and writes a panel, slider, toggle or
    /// value list. It decides nothing; the rules for setting a control are in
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
        public IReadOnlyList<(string Name, string Value)> Items { get; private init; }

        public ControlState Read() => _read();
        public void Write(ControlState state) => _write(state);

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
                        Maximum = slider.Slider.Maximum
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

                default:
                    control = null;
                    error = $"Cannot set value on {obj.GetType().Name}";
                    return false;
            }
        }
    }
}
