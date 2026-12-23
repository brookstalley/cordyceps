using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json;

namespace Cordyceps.Tools.Unified
{
    public partial class GhCanvasTool
    {
        #region Value Adjustment Actions

        private string ActionGet(string id)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponent(_context, id, out var component, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                object currentValue = null;
                string valueType = "unknown";

                if (component is GH_NumberSlider slider)
                {
                    currentValue = slider.CurrentValue;
                    valueType = "slider";
                }
                else if (component is GH_Panel panel)
                {
                    currentValue = panel.UserText;
                    valueType = "panel";
                }
                else if (component is GH_BooleanToggle toggle)
                {
                    currentValue = toggle.Value;
                    valueType = "toggle";
                }
                else if (component is GH_ValueList valueList)
                {
                    // Read from the items' flags: SelectedItems selects item 0 itself when a
                    // dropdown has nothing selected, and a read must not change the document.
                    int shown = ValueListItems.ReportedIndex(
                        valueList.ListItems.Select(i => i.Selected).ToList(),
                        checkList: valueList.ListMode == GH_ValueListMode.CheckList);
                    currentValue = shown < 0 ? "(none)" : valueList.ListItems[shown].Name;
                    valueType = "value_list";
                }
                else if (ExpressionComponent.Is(component))
                {
                    currentValue = ExpressionComponent.Read(component);
                    valueType = "expression";
                }

                var reply = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["id"] = component.InstanceGuid.ToString(),
                    ["name"] = component.Name,
                    ["nickname"] = component.NickName,
                    ["valueType"] = valueType,
                    ["value"] = currentValue
                };
                if (component is GH_NumberSlider withExpression)
                    SliderConfig.AddExpression(reply, ParamExpression.Of(withExpression).Text, withExpression.Slider.Value);
                return JsonConvert.SerializeObject(reply);
            });
        }

        private string ActionSet(string id, string value)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponentWithDoc(_context, id, out var doc, out var component, out var lookupError))
                    return ResponseHelpers.ErrorResponse(lookupError);

                // The change is validated in full before the edit opens, so a refused value never
                // reaches it. A value equal to the current one changes nothing and records nothing,
                // so the call pushes no undo step.
                if (!GhControl.TryFor(component, out var control, out var error)
                    || !ControlChange.TryPlan(control, value, out var change, out error))
                    return ResponseHelpers.ErrorResponse(error);

                // Recording a generic change expires the control, so it recomputes at commit.
                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "set"), tx =>
                {
                    var held = change.Apply(() => tx.RecordGeneric(component));
                    return JsonConvert.SerializeObject(
                        change.Reply(component.InstanceGuid.ToString(), component.Name, value, held));
                });
            });
        }

        private string ActionConfig(string id, double min, double max, string value, int decimals, string items)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponentWithDoc(_context, id, out var doc, out var component, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                if (component is GH_NumberSlider slider)
                {
                    var unusable = ControlArguments.RefuseOnSlider(items);
                    if (unusable != null)
                        return unusable.ToString(Formatting.None);

                    // Shares Core.SliderConfig and ApplySliderPlan with the 'add' action so both
                    // configure a slider identically. The plan refuses, before any change, whatever
                    // the slider cannot hold, checking the range against the bounds the call leaves
                    // as they are.
                    var plan = SliderConfig.Plan(min, max, value, decimals,
                        slider.Slider.Minimum, slider.Slider.Maximum);
                    if (plan.Error != null)
                        return ResponseHelpers.ErrorResponse(plan.Error);

                    // When nothing asked for would change, the call records nothing and pushes no undo step.
                    bool changes = GhControl.WouldChange(slider, plan);

                    return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "config"), tx =>
                    {
                        if (changes)
                        {
                            tx.RecordGeneric(slider);
                            ApplySliderPlan(slider, plan);
                        }

                        var reply = new Dictionary<string, object>
                        {
                            ["success"] = true,
                            ["id"] = component.InstanceGuid.ToString(),
                            ["type"] = "slider",
                            ["min"] = (double)slider.Slider.Minimum,
                            ["max"] = (double)slider.Slider.Maximum,
                            ["value"] = (double)slider.CurrentValue,
                            ["decimals"] = slider.Slider.DecimalPlaces
                        };
                        SliderConfig.AddExpression(reply, ParamExpression.Of(slider).Text, slider.Slider.Value);
                        // Compared with the slider's own value: CurrentValue is the result of the
                        // slider's expression when it has one, which is not an adjusted request.
                        if (plan.SetValue)
                            SliderConfig.AddAdjustment(reply, value, slider.Slider.Value, GhControl.PrecisionOf(slider));
                        return JsonConvert.SerializeObject(reply);
                    });
                }
                else if (component is GH_ValueList valueList)
                {
                    var unusable = ControlArguments.RefuseOnValueList(ControlArguments.SliderSettings(min, max, value, decimals));
                    if (unusable != null)
                        return unusable.ToString(Formatting.None);

                    if (string.IsNullOrEmpty(items))
                        return ResponseHelpers.ErrorResponse("Configuring a value list needs 'items', e.g. items='[{\"name\":\"A\",\"value\":\"1\"}]'");

                    // Every item is checked before the list is touched: replacing the items is
                    // clear-then-add, and a bad item found partway would leave the list empty.
                    if (!ValueListItems.TryParse(items, out var specs, out var itemsError))
                        return ResponseHelpers.ErrorResponse(itemsError);

                    // The selection survives the replace by name where its item still exists. The
                    // flags are read straight from the items: SelectedItems selects item 0 itself
                    // when a dropdown has nothing selected, a change outside any record.
                    var selection = new HashSet<int>(ValueListItems.SelectionAfterReplace(
                        valueList.ListItems.Where(i => i.Selected).Select(i => i.Name).ToList(),
                        specs.Select(s => s.Name).ToList(),
                        multiSelect: valueList.ListMode == GH_ValueListMode.CheckList));

                    // The same items with the same selection change nothing and record nothing.
                    bool unchanged = valueList.ListItems.Count == specs.Count
                        && specs.Select((s, i) =>
                            s.Name == valueList.ListItems[i].Name
                            && s.Expression == valueList.ListItems[i].Expression
                            && valueList.ListItems[i].Selected == selection.Contains(i)).All(same => same);

                    return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "config"), tx =>
                    {
                        if (!unchanged)
                        {
                            // The selection is set on the items directly, not through SelectItem,
                            // which pushes an undo record of its own and starts a solve.
                            tx.RecordGeneric(valueList);
                            valueList.ListItems.Clear();
                            for (int i = 0; i < specs.Count; i++)
                            {
                                valueList.ListItems.Add(new GH_ValueListItem(specs[i].Name, specs[i].Expression)
                                {
                                    Selected = selection.Contains(i)
                                });
                            }
                            valueList.Attributes?.ExpireLayout();
                        }

                        return JsonConvert.SerializeObject(new
                        {
                            success = true,
                            id = component.InstanceGuid.ToString(),
                            type = "value_list",
                            itemCount = valueList.ListItems.Count,
                            items = valueList.ListItems.Select(i => new { name = i.Name, value = i.Expression }).ToList()
                        });
                    });
                }
                else
                {
                    return ResponseHelpers.ErrorResponse($"Cannot configure {component.GetType().Name}. Use config for sliders and value lists.");
                }
            });
        }

        private string ActionPreview(string id, string ids, bool enabled)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                List<string> idList = BuildIdList(id, ids, out var idsError);
                if (idList == null) return ResponseHelpers.ErrorResponse(idsError);

                // Per-id results (mirrors ActionDelete): unresolvable ids and components that
                // don't support preview are reported as failures, not silently skipped.
                // Every id resolves against one lookup before the first change, and a refused id
                // never reaches a recorder; the ids that change commit as one undo step.
                var outcomes = ToolHelpers.ResolveIds(new ObjectLookup(doc), idList, acceptGroups: false, Core.Canvas.ResolveIntent.Ordinary, out var resolved);

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "preview"), tx =>
                {
                    var report = IdBatch.ReportChanges(outcomes, IdBatch.RepeatOfFailure, outcome =>
                    {
                        var comp = resolved[outcome.Id.Value];
                        // Grasshopper's preview undo action is defined on active objects, so an
                        // object must be both to be shown or hidden here.
                        if (!(comp is IGH_PreviewObject preview && comp is IGH_ActiveObject active))
                            return $"Component '{comp.NickName}' ({comp.GetType().Name}) does not support preview";

                        // One already in the requested state counts as changed, as it always has,
                        // but records nothing.
                        if (preview.Hidden != !enabled)
                        {
                            tx.RecordPreview(active);
                            preview.Hidden = !enabled;
                        }
                        return null;
                    });

                    Grasshopper.Instances.ActiveCanvas?.Invalidate();

                    return JsonConvert.SerializeObject(new
                    {
                        success = report.Failed == 0,
                        previewEnabled = enabled,
                        changedCount = report.Applied.Count,
                        failedCount = report.Failed,
                        results = report.Results,
                        error = report.Failed > 0 ? $"{report.Failed} of {idList.Count} id(s) failed — see results" : null
                    });
                });
            });
        }

        private string ActionEnable(string id, string ids, bool enabled)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                List<string> idList = BuildIdList(id, ids, out var idsError);
                if (idList == null) return ResponseHelpers.ErrorResponse(idsError);

                // Per-id results (mirrors ActionDelete): unresolvable ids and components that
                // can't be enabled/disabled are reported as failures, not silently skipped.
                // Every id resolves against one lookup before the first change, and a refused id
                // never reaches a recorder; the ids that change commit as one undo step.
                var outcomes = ToolHelpers.ResolveIds(new ObjectLookup(doc), idList, acceptGroups: false, Core.Canvas.ResolveIntent.Ordinary, out var resolved);

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "enable"), tx =>
                {
                    var report = IdBatch.ReportChanges(outcomes, IdBatch.RepeatOfFailure, outcome =>
                    {
                        var comp = resolved[outcome.Id.Value];
                        if (!(comp is IGH_ActiveObject active))
                            return $"Component '{comp.NickName}' ({comp.GetType().Name}) does not support enable/disable";

                        // Recording expires the object, so every toggled one recomputes at commit.
                        // One already in the requested state counts as changed, as it always has,
                        // but records and recomputes nothing.
                        if (active.Locked != !enabled)
                        {
                            tx.RecordEnabled(active);
                            active.Locked = !enabled;
                        }
                        return null;
                    });

                    return JsonConvert.SerializeObject(new
                    {
                        success = report.Failed == 0,
                        enabled,
                        changedCount = report.Applied.Count,
                        failedCount = report.Failed,
                        results = report.Results,
                        error = report.Failed > 0 ? $"{report.Failed} of {idList.Count} id(s) failed — see results" : null
                    });
                });
            });
        }

        /// <summary>
        /// Apply an accepted <see cref="SliderConfigPlan"/> to a slider: the one apply path for
        /// 'add' and 'config'. The range is set before the value, because a value is kept within
        /// the range the slider has at that moment.
        /// </summary>
        private static void ApplySliderPlan(GH_NumberSlider slider, SliderConfigPlan plan)
        {
            if (plan.SetMinimum) slider.Slider.Minimum = plan.Minimum;
            if (plan.SetMaximum) slider.Slider.Maximum = plan.Maximum;
            if (plan.SetDecimals) slider.Slider.DecimalPlaces = plan.Decimals;
            GhControl.Settle(slider, plan.SetValue ? plan.Value : slider.Slider.Value);
        }

        private List<string> BuildIdList(string id, string ids, out LookupError error)
        {
            error = null;
            if (!string.IsNullOrEmpty(ids))
            {
                List<string> list;
                try { list = JsonConvert.DeserializeObject<List<string>>(ids); }
                catch (JsonException) { error = LookupError.Plain("Invalid ids JSON array"); return null; }
                if (list == null) error = LookupError.Plain("Invalid ids JSON array");
                return list;
            }
            if (!string.IsNullOrEmpty(id))
                return new List<string> { id };

            error = LookupError.Named(LookupCode.IdRequired, "Either 'id' or 'ids' is required");
            return null;
        }

        #endregion
    }
}
