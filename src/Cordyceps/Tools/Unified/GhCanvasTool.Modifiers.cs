using System;
using System.Collections.Generic;
using Cordyceps.Core;
using Cordyceps.Core.Edits;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Newtonsoft.Json;

namespace Cordyceps.Tools.Unified
{
    public partial class GhCanvasTool
    {
        #region Data Modifier Actions

        /// <summary>
        /// Read or write a parameter's data modifiers — the Flatten/Graft (<c>DataMapping</c>),
        /// Simplify, Reverse and Expression options Grasshopper puts on a port's right-click menu.
        ///
        /// <para>Partial update: an omitted modifier is left unchanged. Supplying none of them
        /// reports the parameter's current state instead of mutating it, so the same call shape
        /// serves reading and writing.</para>
        /// </summary>
        private string ActionModifier(string id, string side, string param,
            string mapping, string simplify, string reverse, string expression)
        {
            // Validate every argument before touching the document: a half-applied modifier set
            // is worse than a rejected call, and the plan is host-free so it costs no UI thread.
            var requested = DataModifiers.Plan(mapping, simplify, reverse, expression);
            if (!requested.IsValid)
                return ToolHelpers.ErrorResponse(requested.Error);

            bool isInput = true;
            if (!string.IsNullOrWhiteSpace(side))
            {
                if (side.Trim().Equals("output", StringComparison.OrdinalIgnoreCase))
                    isInput = false;
                else if (!side.Trim().Equals("input", StringComparison.OrdinalIgnoreCase))
                    return ToolHelpers.ErrorResponse($"Invalid side: {side}. Use 'input' or 'output'");
            }

            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponentWithDoc(_context, id, out var doc, out var obj, out var error))
                    return ToolHelpers.ErrorResponse(error);

                var target = ToolHelpers.ResolveParamOnObject(obj, param, isInput, "modify", "param", out var resolveError);
                if (target == null)
                    return ToolHelpers.ErrorResponse(resolveError);

                var withExpression = target as IGH_ExpressionParameter;
                if (!DataModifiers.TryFit(requested, takesExpression: withExpression != null,
                        () => DataModifiers.NoExpressionError(target.Name, target.GetType().Name, ExpressionComponent.Is(obj)),
                        out var plan, out var expressionError))
                    return ToolHelpers.ErrorResponse(expressionError);

                var before = ToolHelpers.BuildModifierInfo(target);

                var response = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["id"] = obj.InstanceGuid.ToString(),
                    ["param"] = target.Name
                };

                // A free-floating param IS the target, so no side applies to it; only a
                // component port belongs to an input or output list.
                if (obj is IGH_Component)
                    response["side"] = isInput ? "input" : "output";

                if (plan.IsRead)
                {
                    response["mode"] = "read";
                    response["modifiers"] = before;
                    return JsonConvert.SerializeObject(response);
                }

                // Which modifiers differ is worked out before the edit opens; one that already has
                // the requested setting is left alone, and a call that changes none records nothing.
                var requestedMapping = plan.SetMapping ? ToolHelpers.ToGhDataMapping(plan.Mapping) : target.DataMapping;
                var changed = new List<string>();
                if (plan.SetMapping && target.DataMapping != requestedMapping) changed.Add("mapping");
                if (plan.SetSimplify && target.Simplify != plan.Simplify) changed.Add("simplify");
                if (plan.SetReverse && target.Reverse != plan.Reverse) changed.Add("reverse");
                bool expressionChanges = plan.SetExpression && (withExpression.Expression ?? string.Empty) != plan.Expression;
                if (expressionChanges) changed.Add("expression");

                // Recording the modifiers expires the param's owning object, so downstream
                // recomputes with the new structure at commit.
                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "modifier"), tx =>
                {
                    if (changed.Count > 0)
                    {
                        // The modifiers record does not hold the expression. The parameter's archive
                        // holds it, or that there was none, and the other three as well.
                        if (expressionChanges) tx.RecordGeneric(target);
                        else tx.RecordDataModifiers(target);

                        if (changed.Contains("mapping")) target.DataMapping = requestedMapping;
                        if (changed.Contains("simplify")) target.Simplify = plan.Simplify;
                        if (changed.Contains("reverse")) target.Reverse = plan.Reverse;
                        // Null is how Grasshopper's own menu clears it.
                        if (expressionChanges) withExpression.Expression = plan.Expression.Length == 0 ? null : plan.Expression;
                    }

                    response["mode"] = "write";
                    response["changed"] = changed;
                    response["previous"] = before;
                    response["modifiers"] = ToolHelpers.BuildModifierInfo(target);
                    return JsonConvert.SerializeObject(response);
                });
            });
        }

        #endregion
    }
}
