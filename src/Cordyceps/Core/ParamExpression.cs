using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;

namespace Cordyceps.Core
{
    /// <summary>
    /// The expression of a parameter: the formula of <c>x</c> on its right-click menu. Number, Integer,
    /// Point, Vector and Complex params have one through <see cref="IGH_ExpressionParameter"/>; a
    /// Number Slider has the same thing as a property of its own, and is no such param. Every reader
    /// and writer asks here, so an action cannot say a slider has none while another applies it.
    ///
    /// <para>Both kinds keep the expression in their saved state, so a generic undo record covers it.</para>
    /// </summary>
    internal sealed class ParamExpression
    {
        private readonly IGH_ExpressionParameter _param;
        private readonly GH_NumberSlider _slider;

        private ParamExpression(IGH_ExpressionParameter param, GH_NumberSlider slider)
        {
            _param = param;
            _slider = slider;
        }

        /// <summary>The parameter's expression, or null when its type cannot have one.</summary>
        public static ParamExpression Of(IGH_Param param) => param switch
        {
            GH_NumberSlider slider => new ParamExpression(null, slider),
            IGH_ExpressionParameter p => new ParamExpression(p, null),
            _ => null
        };

        /// <summary>
        /// The formula; empty when there is none. Empty clears it: Grasshopper stores that as null, as
        /// its own menu does.
        /// </summary>
        public string Text
        {
            get => (_slider != null ? _slider.Expression : _param.Expression) ?? string.Empty;
            set
            {
                var text = string.IsNullOrEmpty(value) ? null : value;
                if (_slider != null) _slider.Expression = text;
                else _param.Expression = text;
            }
        }
    }
}
