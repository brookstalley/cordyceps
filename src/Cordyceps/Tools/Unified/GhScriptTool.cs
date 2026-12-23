using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Cordyceps.Core;
using Cordyceps.Core.Edits;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Microsoft.CSharp.RuntimeBinder;
using Newtonsoft.Json;

namespace Cordyceps.Tools.Unified
{
    /// <summary>
    /// Unified script tool - script component operations (get, set, configure, info)
    /// </summary>
    [McpServerToolType]
    public class GhScriptTool
    {
        private readonly GrasshopperContext _context;

        private static readonly UnifiedToolInfo ToolInfo = new UnifiedToolInfo
        {
            ToolName = "gh_script",
            Description = "Script component operations (C#, Python) - get/set source code, configure parameters",
            Actions = new Dictionary<string, ActionInfo>
            {
                ["get"] = new ActionInfo
                {
                    Name = "get",
                    Description = "Get source code from a script component",
                    Required = new[] { "id" },
                    Example = "action='get', id='abc-123'",
                    Tips = new[] {
                        "'source' is the text stored on the component. Whenever the running program can be read the response carries sourceDiverged (true or false), plus runningSource and divergenceNote when they differ",
                        "If the running program cannot be read — usually because the component has never built — sourceDiverged is absent and runningSourceUnavailable says why. An absent sourceDiverged never means 'they agree'",
                        "Divergence is normal for C# script components: Rhino rewrites the RunScript signature of SDK-mode scripts as it builds them. runningSource is what executes"
                    }
                },
                ["set"] = new ActionInfo
                {
                    Name = "set",
                    Description = "Set source code on a script component",
                    Required = new[] { "id", "code" },
                    Example = "action='set', id='abc', code='print(x)'",
                    Tips = new[] {
                        "Params matching by name keep their wires (LCS diffing)",
                        "Renamed/removed params lose connections — reported in lostConnections",
                        "A C# RunScript signature that drops or renames an existing port removes it and cuts its wires, so that call never selects the component by its default nickname, even a unique one: pass the id the error prints. Code that keeps or only adds ports accepts it",
                        "Use gh_wire(action='connect', connections='<lostConnections>') to restore",
                        "Script language is preserved automatically; start code with '#! python 3' or '// #! csharp' to set it explicitly",
                        "A bare unified 'Script' component (no language picked) returns a languageWarning until code starts with a directive — add '#! python 3' or '// #! csharp'",
                        "runScriptWarning appears when C# code only defines RunScript and never calls it: it compiles, but nothing runs and the outputs stay empty with no error. Write the body as top-level statements (a = x + y;). The code was still stored. An absent warning is not proof that the code runs: only that one shape is recognised",
                        "Components that expose their code as a visible input parameter can't be written directly — the error says so and nothing is changed; remove that parameter, or feed the code through it with gh_wire",
                        "The component is rebuilt from the new source before the call returns: rebuilt=true means it will run the new program on its next solve",
                        "rebuilt=false always carries the reason beside it: rebuildSkipped (nothing needed rebuilding, or the component has no rebuild hooks and recompiles on its own — the string says which) or rebuildFailed (a hook threw; the component is probably still running the old program). Read the reason, not the count",
                        "verified=true means the running program was read back and matches what was written. verified=false adds sourceDiverged and runningSource — expected for C# SDK-mode scripts, whose RunScript signature Rhino rewrites as it builds",
                        "If the program could not be read there is no verified field at all, and verificationSkipped says why — never read an absent verified as a match",
                        "Code that fails to compile still reports success here — the write and the rebuild both succeeded. Build errors surface on the component; after setting code, check gh_inspect(action='status') (it takes no id and lists every component's status and messages) or gh_inspect(action='tree', id=...) (each tree carries its owner's error or warning)",
                        "The compile happens inside this call rather than at the next solve, so the first script write of a session can take noticeably longer",
                        "One undo step: Ctrl+Z restores the previous source and ports, with their wires. A source write or port sync that fails rolls the whole call back (success=false, rolledBack=true): nothing is changed",
                        "Code the component already stores, with ports that already match its RunScript signature, writes nothing and records no undo step, but the program is still rebuilt (rebuilt=true): re-sending the same code is how to force a recompile"
                    }
                },
                ["configure"] = new ActionInfo
                {
                    Name = "configure",
                    Description = "Configure script with inputs, outputs, and full source",
                    Required = new[] { "id" },
                    Optional = new[] { "inputs", "outputs", "code" },
                    Example = "action='configure', id='abc', inputs='[{\"name\":\"x\",\"type\":\"double\"}]', code='...'",
                    Tips = new[] {
                        "inputs: [{name, type, access}]", "outputs: [{name, type}]", "types: int, double, bool, string, Point3d, etc.",
                        "Script components only: any other component is refused before anything changes. To add or remove ports on Merge, Entwine and other variable-parameter components, use gh_canvas(action='zoomable')",
                        "Partial update: omit a side (don't pass inputs/outputs) to leave it untouched; pass [] to clear that side. Passing inputs without outputs no longer wipes outputs.",
                        "Malformed inputs/outputs JSON is rejected with an error before anything changes — it is never treated as an empty array",
                        "Params matching by name keep their wires (like 'set'); renamed/removed params lose connections, reported in lostConnections — pass it to gh_wire(action='connect') to restore",
                        "A call that drops or renames an existing port (including inputs='[]' on a side that has ports) cuts its wires, so it never selects the component by its default nickname, even a unique one: pass the id the error prints. Nothing is changed when it is refused. A call that keeps or only adds ports accepts it",
                        "Script language is preserved automatically; start code with '#! python 3' or '// #! csharp' to set it explicitly",
                        "A bare unified 'Script' component (no language picked) returns a languageWarning until code starts with a directive — add '#! python 3' or '// #! csharp'",
                        "runScriptWarning appears when C# code only defines RunScript and never calls it: it compiles, but nothing runs and the outputs stay empty with no error. Write the body as top-level statements (a = x + y;). The code was still stored. An absent warning is not proof that the code runs: only that one shape is recognised",
                        "A failed source write or port sync rolls the whole call back, ports included (success=false, rolledBack=true): a configure never leaves new ports around old code. codeSet=true means the code was written",
                        "inputs/outputs on a component that cannot vary its parameters refuse the whole call before anything changes, code included: success=false, an error starting 'No configuration applied', parametersApplied=false with parametersError, codeSet=false when code was passed, and no undo. To set only the source, call again without inputs/outputs",
                        "The inputs/outputs echoed back are the component's actual surface, not what you asked for — with parametersApplied=false they are unchanged, so check that field before wiring to a port you assume exists",
                        "Components that expose their code as a visible input parameter can't be written directly — the error says so and nothing is changed",
                        "Any call that changes something — new code, new parameters, or both — rebuilds the component's program and reads it back: rebuilt/rebuildSkipped and verified/runningSource mean exactly what they do for action='set'",
                        "Changing inputs/outputs alone rebuilds too: the build reads the parameters to shape the program's ports, so a program compiled against the old ones is stale. Its verified/sourceDiverged compares the running program against the source already stored on the component",
                        "A call that changed nothing (no code and no inputs/outputs, or one refused up front) returns rebuilt=false with rebuildSkipped and verificationSkipped saying so — every response answers the rebuild question, so an absent rebuilt field is never the answer",
                        "runningSource can arrive WITHOUT a verified field: whenever nothing was verified, the program the component will run is still read and handed back unjudged. Present with verified=false it is the divergence; present with verificationSkipped it is simply what runs",
                        "One undo step: Ctrl+Z restores the source and ports, with their wires. A call that changes nothing records nothing and returns no undo",
                        "A code-only call whose code is already stored, with ports that already match it, changes nothing: success=true, message 'Nothing to change', codeSet=true and no undo, and the program is still rebuilt (rebuilt=true), as in set. A call with inputs or outputs is always applied and recorded, because every port it describes carries a type hint ('object' when none is given) and the current hint cannot be compared"
                    }
                },
                ["info"] = new ActionInfo
                {
                    Name = "info",
                    Description = "Get detailed script info (source, params, errors)",
                    Required = new[] { "id" },
                    Example = "action='info', id='abc-123'",
                    Tips = new[] {
                        "Each input carries access, sourceCount, optional and modifiers; each output carries recipientCount and modifiers. modifiers is {mapping: none|flatten|graft, simplify, reverse}, the same object gh_canvas(action='info') reports, and gh_canvas(action='modifier') sets it"
                    }
                },
                ["help"] = new ActionInfo
                {
                    Name = "help",
                    Description = "Show this help information"
                }
            },
            Notes = new[]
            {
                "Works with C# Script and Python 3 Script components",
                "Source is written through the component's SetSource method when it has one, otherwise its writable Code property; a component with neither fails with an error naming the type and what was probed — never a silent no-op",
                "Neither writing source nor reshaping parameters recompiles on its own — set/configure ask the component to rebuild whenever they changed something, then read the running program back, so 'success' means the new program is the one that will run",
                "access values: 'item' (default), 'list', 'tree'",
                "Ids: 'id' names the script component by its GUID, an 8+ hex GUID prefix, or its unique nickname (exact, case-sensitive); a name two objects share is refused with both ids. A set or configure that removes an existing port never takes a default nickname",
                "A refused name also comes as data: 'code' (ambiguous_name, unknown_object, default_nickname, uncertain_nickname, wrong_kind, id_required) and 'candidates' [{id, nickname, type}], the objects you may have meant; pass one's id.",
                "gh_canvas(action='zoomable') also reshapes a script component's ports, and rebuilds and reports the same way configure does",
                "Undo: set and configure are one Grasshopper undo step each, so a human's Ctrl+Z reverts the whole call; the reply's undo field names the step. Agents restore state with gh_document snapshot/revert"
            }
        };

        public GhScriptTool(GrasshopperContext context)
        {
            _context = context;
        }

        [McpServerTool, Description("Script operations. Actions: get|set|configure|info|help")]
        public string GhScript(
            [Description("Action to perform")] string action,
            [Description("Script component. Object: GUID, 8+ hex GUID prefix, or unique nickname (not a default nickname when set/configure removes a port)")] string id = null,
            [Description("Source code")] string code = null,
            [Description("JSON array of input definitions")] string inputs = null,
            [Description("JSON array of output definitions")] string outputs = null)
        {
            if (string.Equals(action, "help", StringComparison.OrdinalIgnoreCase))
                return UnifiedToolHelpers.GenerateHelp(ToolInfo);

            var providedParams = UnifiedToolHelpers.BuildParams(
                ("id", id),
                ("code", code),
                ("inputs", inputs),
                ("outputs", outputs)
            );

            var validationError = UnifiedToolHelpers.ValidateAction(ToolInfo, action, providedParams);
            if (validationError != null)
                return validationError;

            return action.ToLowerInvariant() switch
            {
                "get" => ActionGet(id),
                "set" => ActionSet(id, code),
                "configure" => ActionConfigure(id, inputs, outputs, code),
                "info" => ActionInfo(id),
                _ => JsonConvert.SerializeObject(new { success = false, error = $"Unknown action: {action}" })
            };
        }

        private string ActionGet(string id)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponent(_context, id, out var component, out var error))
                    return ToolHelpers.ErrorResponse(error);

                string source = ScriptComponents.ReadSource(component);
                if (source == null)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = false,
                        error = "Could not retrieve source code. Component may not be a script component.",
                        componentType = component.GetType().Name
                    });
                }

                var response = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["id"] = component.InstanceGuid.ToString(),
                    ["name"] = component.Name,
                    ["source"] = source,
                    ["sourceLength"] = source.Length
                };

                // 'source' is the text stored on the component. The program it actually runs is the
                // built code, which Rhino keeps separately — so a clean round-trip of 'source' is
                // not on its own evidence that a write took effect.
                var comparison = ScriptProgram.CompareRunning(component, source);
                ScriptComponents.LogProbes(comparison.Probes);
                if (!comparison.Readable)
                    DebugLog.Info($"[ActionGet] running program unreadable on {component.GetType().Name} — {comparison.Reason}");

                foreach (var field in ScriptProgram.DescribeRead(comparison))
                    response[field.Key] = field.Value;

                return JsonConvert.SerializeObject(response);
            });
        }

        private string ActionSet(string id, string code)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponentWithDoc(_context, id, out var doc, out var component, out var error))
                    return ToolHelpers.ErrorResponse(error);

                if (!ScriptComponents.IsScriptComponent(component))
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = false,
                        error = $"Component '{component.NickName}' is not a script component.",
                        componentType = component.GetType().Name
                    });
                }

                // The ports a C# RunScript signature declares replace the current ones by name, so
                // a signature that drops or renames a port cuts its wires. Decided before the write,
                // so a refused call changes nothing. Both read the source as it will be stored, with
                // the component's language line kept, so Python is never read as a C# signature.
                var finalSource = PreserveLanguageDirective(component, code);
                var plan = ScriptPortPlan.ForSource(ReadPorts(component), finalSource);
                if (!ToolHelpers.TryConfirmPortRemoval(doc, id, component, plan.Removal, out var refusal))
                    return ToolHelpers.ErrorResponse(refusal);

                // The same source, with ports the sync would leave as they are, changes nothing in
                // the document: no edit opens, so no undo step is pushed. The program is still
                // rebuilt, because re-sending the same code is how a caller forces a recompile
                // (after a referenced library changes, say), and a rebuild is not document content.
                if (plan.ChangesNothing(ScriptComponents.ReadSource(component)))
                    return SetReply(component, finalSource, RebuildUnchanged(doc, component, finalSource), null);

                return _context.Edit(doc, EditReplies.RecordName("gh_script", "set"), tx =>
                {
                    // One generic record, before the write, covers the source and every port the
                    // sync below removes or adds, with the wires of each: undo puts the old source
                    // and ports back, and the component rebuilds when it next solves.
                    tx.RecordGeneric(component);

                    WriteScriptSource(component, finalSource);

                    // Surgically sync params instead of SetParametersFromScript(), which rebuilds
                    // all params and destroys cluster input hooks. A sync that throws partway rolls
                    // the whole call back, source included, rather than leaving ports half synced
                    // to a source the reply calls set.
                    SyncPorts(component, plan, out var lostConnections);

                    // Storing source does not recompile: Rhino builds a Code from the script and
                    // keeps running that until something invalidates it, so a write alone leaves the
                    // component executing its previous program. Ask for the rebuild
                    // after the params are settled — the rebuild reads them — and verify the write
                    // landed by reading the running program back. The rebuild is not recorded:
                    // it neither expires nor solves the document, and undo restores the source it
                    // was built from.
                    var rebuildFields = ScriptComponents.RebuildAndVerify(component, finalSource);

                    // No expire or solve here: the generic record has the edit recompute the
                    // component once at commit, as ExpireSolution(false) — never
                    // ExpireSolution(true) or NewSolution, which inside a cluster make the parent
                    // recreate it, orphaning the editor and breaking its input hooks.

                    return SetReply(component, finalSource, rebuildFields, lostConnections);
                });
            });
        }

        /// <summary>
        /// Rebuild a script whose stored source and ports already match the call, outside any edit:
        /// the rebuild changes no document content, so it records no undo step. The component is
        /// expired and a solve scheduled so the rebuilt program runs, as an edit's commit would do.
        /// </summary>
        private static Dictionary<string, object> RebuildUnchanged(GH_Document doc, IGH_DocumentObject component, string finalSource)
        {
            var rebuildFields = ScriptComponents.RebuildAndVerify(component, finalSource);
            if (component is IGH_ActiveObject active)
                active.ExpireSolution(false);
            // A solver switch that is off means the rebuilt program will not run until it is turned
            // on; the reply says which switch, as an edit's reply does.
            var scheduling = SolveCoordinator.Schedule(doc, expireAll: false);
            if (scheduling.Refusal != null)
                rebuildFields["solve"] = scheduling.ToField();
            return rebuildFields;
        }

        /// <summary>
        /// The reply of a <c>set</c> that stands: the component's ports, the rebuild outcome, and the
        /// wires the port sync cut. The same shape whether the call wrote the source or found it
        /// already stored; the rebuild fields say which.
        /// </summary>
        private static string SetReply(IGH_DocumentObject component, string finalSource,
            Dictionary<string, object> rebuildFields, List<object> lostConnections)
        {
            var inputs = new List<object>();
            var outputs = new List<object>();

            if (component is IGH_Component ghComp)
            {
                foreach (var param in ghComp.Params.Input)
                    inputs.Add(new { name = param.Name, type = param.TypeName });
                foreach (var param in ghComp.Params.Output)
                    outputs.Add(new { name = param.Name, type = param.TypeName });
            }

            var response = new Dictionary<string, object>
            {
                ["success"] = true,
                ["id"] = component.InstanceGuid.ToString(),
                ["codeSet"] = true,
                ["inputs"] = inputs,
                ["outputs"] = outputs
            };

            foreach (var field in rebuildFields)
                response[field.Key] = field.Value;

            AddSourceWarnings(response, component, finalSource);
            AddLostConnections(response, lostConnections);

            return JsonConvert.SerializeObject(response);
        }

        private string ActionConfigure(string id, string inputs, string outputs, string code)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponentWithDoc(_context, id, out var doc, out var component, out var error))
                    return ToolHelpers.ErrorResponse(error);

                if (!(component is IGH_Component ghComponent))
                    return ToolHelpers.ErrorResponse("Not an IGH_Component");

                // configure treats output 0 as a script's built-in 'out' and rebuilds a program, so
                // on any other component it would misplace ports; zoomable is the path for those.
                if (!ScriptComponents.IsScriptComponent(component))
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = false,
                        error = $"Component '{component.NickName}' is not a script component. To add or remove ports on other variable-parameter components, use gh_canvas(action='zoomable').",
                        componentType = component.GetType().Name
                    });
                }

                // Partial-update contract: a side is "provided" only when its JSON arg is non-empty.
                // Omitted (null/"") => leave that side (and its wires) untouched; "[]" => clear it.
                // Malformed JSON is a hard error BEFORE any mutation — it must never be read as
                // "empty array", which would wipe that side's params and wires under success:true.
                if (!ScriptParamDefs.TryParse(inputs, out var inputDefs, out var inputsError))
                    return ToolHelpers.ErrorResponse($"Invalid inputs JSON: {inputsError}");
                if (!ScriptParamDefs.TryParse(outputs, out var outputDefs, out var outputsError))
                    return ToolHelpers.ErrorResponse($"Invalid outputs JSON: {outputsError}");

                // Everything below reads this one plan: the refusals, the no-change answer, the edit
                // and the reply. Empty code counts as no code.
                var plan = ScriptPortPlan.ForConfigure(ReadPorts(component), inputDefs, outputDefs,
                    string.IsNullOrEmpty(code) ? null : PreserveLanguageDirective(component, code));

                // A parameter side on a component that cannot vary its parameters is refused whole,
                // here, before the edit opens: writing the code and then answering success:false
                // would leave half a request applied.
                if (plan.Route == ScriptPortRoute.ParametersRefused)
                    return RefuseFixedParameters(ghComponent, plan.FinalSource != null);

                // A configure that drops or renames an existing port cuts its wires, so it is decided
                // here, before the first mutation.
                if (!ToolHelpers.TryConfirmPortRemoval(doc, id, component, plan.Removal, out var refusal))
                    return ToolHelpers.ErrorResponse(refusal);

                // A configure whose code is already stored and whose ports already have the names
                // and access it asks for changes nothing: no edit opens, so no undo step is pushed.
                if (plan.ChangesNothing(ScriptComponents.ReadSource(component)))
                    return ConfigureUnchangedReply(doc, ghComponent, plan);

                return _context.Edit(doc, EditReplies.RecordName("gh_script", "configure"), tx =>
                    ApplyConfigure(tx, ghComponent, plan, inputDefs, outputDefs));
            });
        }

        /// <summary>
        /// The reply of a <c>configure</c> that would change nothing. It has the shape of an applied
        /// one, with the rebuild fields saying nothing was written.
        /// </summary>
        private static string ConfigureUnchangedReply(GH_Document doc, IGH_Component ghComponent, ScriptPortPlan plan)
        {
            // Code that is already stored is still rebuilt, as in set: re-sending it is how a caller
            // forces a recompile. A parameter-only call that changes nothing has nothing to rebuild.
            var rebuildFields = plan.WritesSource
                ? RebuildUnchanged(doc, ghComponent, plan.FinalSource)
                : ScriptProgram.DescribeUnchanged(ScriptConfigurePlan.For(parametersChanged: false, sourceWritten: false).SkipReason);
            return ConfigureReply(ghComponent, plan,
                "Nothing to change: the component already has this configuration", rebuildFields, null);
        }

        /// <summary>
        /// The changing half of <c>configure</c>, run inside its edit once every input has been
        /// checked. The component is recorded before its first change, so the ports, their wires and
        /// the source come back together on undo. A call that would change nothing is answered
        /// before the edit opens (<see cref="ConfigureUnchangedReply"/>), and one that asks for
        /// nothing records nothing, so neither pushes an undo step. A step that throws, the source
        /// write among them, rolls the whole call back: a configure never leaves new ports around
        /// old code.
        /// </summary>
        private string ApplyConfigure(EditTransaction tx, IGH_Component ghComponent, ScriptPortPlan plan,
            List<ScriptParamDef> inputDefs, List<ScriptParamDef> outputDefs)
        {
            var lost = new List<object>();
            if (plan.Applies)
                tx.RecordGeneric(ghComponent);

            if (plan.Route == ScriptPortRoute.Parameters)
            {
                SyncPorts(ghComponent, plan, out lost);
                if (plan.WritesSource)
                    WriteScriptSource(ghComponent, plan.FinalSource);

                // Type hints and access come after the source, because SetSource may reset them.
                ApplyParamHints(ghComponent, inputDefs, outputDefs);
            }
            else if (plan.Route == ScriptPortRoute.Source)
            {
                WriteScriptSource(ghComponent, plan.FinalSource);
                SyncPorts(ghComponent, plan, out lost);

                // Not every script-component type has SyncParameters; one that lacks it fails
                // to bind before anything runs, which is no failure of this call.
                dynamic scriptComp = ghComponent;
                try { scriptComp.SyncParameters(); }
                catch (RuntimeBinderException syncEx) { DebugLog.Debug($"SyncParameters skipped: {syncEx.Message}"); }
            }

            if (plan.Applies && ghComponent is IGH_VariableParameterComponent varParamComp)
                varParamComp.VariableParameterMaintenance();

            // Rebuild last, once the params are final: storing source doesn't recompile, and the
            // rebuild reads the params to shape the code's inputs and outputs, so reshaping those
            // params needs it every bit as much as writing new code does. A call that supplied
            // neither code nor a side gets the reason instead, so a caller never has to read an
            // absent rebuild field as an answer.
            var rebuildFields = ScriptComponents.RebuildForChange(ghComponent, plan.AppliesParameters, plan.FinalSource);

            return ConfigureReply(ghComponent, plan,
                plan.ConfigureMessage(ghComponent.Params.Input.Count, ghComponent.Params.Output.Count),
                rebuildFields, lost);
        }

        /// <summary>
        /// The reply of a <c>configure</c> that was not refused, for whatever its plan did: the
        /// component's ports now, the rebuild outcome, and a field for each half of the call that
        /// was asked for. <c>codeSet</c> and <c>parametersApplied</c> are true or absent here,
        /// because a half that fails rolls the call back.
        /// </summary>
        private static string ConfigureReply(IGH_Component ghComponent, ScriptPortPlan plan, string message,
            Dictionary<string, object> rebuildFields, List<object> lostConnections)
        {
            var response = new Dictionary<string, object>
            {
                ["success"] = plan.Applies,
                ["id"] = ghComponent.InstanceGuid.ToString(),
                ["message"] = message,
                ["inputs"] = DescribeInputs(ghComponent),
                ["outputs"] = DescribeOutputs(ghComponent)
            };
            foreach (var field in rebuildFields)
                response[field.Key] = field.Value;
            if (plan.WritesSource)
                response["codeSet"] = true;
            if (plan.AppliesParameters)
                response["parametersApplied"] = true;
            if (plan.WritesSource)
                AddSourceWarnings(response, ghComponent, plan.FinalSource);
            AddLostConnections(response, lostConnections);
            return JsonConvert.SerializeObject(response);
        }

        /// <summary>
        /// What is wrong with source that was stored without an error: Rhino reports it only when
        /// the component solves, or not at all, so the reply that stored it says so.
        /// </summary>
        private static void AddSourceWarnings(Dictionary<string, object> response, IGH_DocumentObject component, string finalSource)
        {
            // A unified Script component with no language directive compiles to nothing ("Can not
            // determine input code language"), and SetSource reports no error. The failure only
            // surfaces at solve time, which we can't observe here without forcing a
            // (cluster-unsafe) recompute, so flag it up front.
            var languageWarning = ScriptDirective.LanguageWarning(component.GetType().Name, finalSource);
            if (languageWarning != null)
                response["languageWarning"] = languageWarning;

            // A C# script that only defines RunScript gives no later signal at all: it compiles,
            // runs nothing, and the running program matches what was stored.
            var runScriptWarning = RunScriptCheck.Warning(component.GetType().Name, finalSource);
            if (runScriptWarning != null)
                response["runScriptWarning"] = runScriptWarning;
        }

        /// <summary>
        /// The wires the port sync cut, in the shape gh_wire(action='connect') takes back. Absent
        /// when it cut none.
        /// </summary>
        private static void AddLostConnections(Dictionary<string, object> response, List<object> lostConnections)
        {
            if (lostConnections == null || lostConnections.Count == 0)
                return;
            response["lostConnections"] = lostConnections;
            response["reconnectHint"] = ReconnectHint;
        }

        /// <summary>
        /// The answer to <c>configure</c> asking for inputs or outputs on a component that cannot
        /// vary its parameters. Nothing is changed, the code included: the call is refused whole,
        /// before its edit opens. The reply keeps the fields a refused parameter half has always
        /// carried, so a caller reads <c>parametersApplied</c>/<c>parametersError</c> as before,
        /// and echoes the component's unchanged surface.
        /// </summary>
        private static string RefuseFixedParameters(IGH_Component ghComponent, bool codeGiven)
        {
            string parametersError = $"'{ghComponent.GetType().Name}' cannot vary its parameters, "
                + "so the requested inputs/outputs were not applied. The inputs/outputs "
                + "in this response are the component's unchanged surface.";

            var response = new Dictionary<string, object>
            {
                ["success"] = false,
                ["id"] = ghComponent.InstanceGuid.ToString(),
                ["error"] = codeGiven
                    ? $"No configuration applied: {parametersError} The code was not written either; to set only the source, call again without inputs/outputs."
                    : $"No configuration applied: {parametersError} Pass 'code' to set its source instead.",
                ["parametersApplied"] = false,
                ["parametersError"] = parametersError,
                ["inputs"] = DescribeInputs(ghComponent),
                ["outputs"] = DescribeOutputs(ghComponent)
            };
            if (codeGiven)
                response["codeSet"] = false;
            // Nothing changed, so nothing is rebuilt (this reports why without touching the
            // component); every configure reply answers the rebuild question.
            foreach (var field in ScriptComponents.RebuildForChange(ghComponent, parametersChanged: false, writtenSource: null))
                response[field.Key] = field.Value;
            return JsonConvert.SerializeObject(response);
        }

        private static List<object> DescribeInputs(IGH_Component ghComponent) =>
            ghComponent.Params.Input
                .Select(p => (object)new { name = p.Name, type = p.TypeName, access = p.Access.ToString() })
                .ToList();

        private static List<object> DescribeOutputs(IGH_Component ghComponent) =>
            ghComponent.Params.Output
                .Select(p => (object)new { name = p.Name, type = p.TypeName })
                .ToList();

        private const string ReconnectHint = "These connections were lost due to parameter changes. "
            + "To restore, pass the lostConnections array as 'connections' to gh_wire(action='connect'), "
            + "updating targetParam/sourceParam if params were renamed.";

        private string ActionInfo(string id)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponent(_context, id, out var component, out var error))
                    return ToolHelpers.ErrorResponse(error);

                if (!(component is IGH_Component ghComponent))
                    return ToolHelpers.ErrorResponse("Not a component");

                string source = ScriptComponents.ReadSource(component);

                var inputs = new List<object>();
                foreach (var param in ghComponent.Params.Input)
                {
                    inputs.Add(new
                    {
                        name = param.Name,
                        nickname = param.NickName,
                        type = param.TypeName,
                        access = param.Access.ToString(),
                        sourceCount = param.SourceCount,
                        optional = param.Optional,
                        modifiers = ToolHelpers.BuildModifierInfo(param)
                    });
                }

                var outputs = new List<object>();
                foreach (var param in ghComponent.Params.Output)
                {
                    outputs.Add(new
                    {
                        name = param.Name,
                        nickname = param.NickName,
                        type = param.TypeName,
                        recipientCount = param.Recipients.Count,
                        modifiers = ToolHelpers.BuildModifierInfo(param)
                    });
                }

                var messages = new List<object>();
                if (ghComponent.RuntimeMessageLevel != GH_RuntimeMessageLevel.Blank)
                {
                    foreach (var msg in ghComponent.RuntimeMessages(GH_RuntimeMessageLevel.Error))
                        messages.Add(new { level = "error", message = msg });
                    foreach (var msg in ghComponent.RuntimeMessages(GH_RuntimeMessageLevel.Warning))
                        messages.Add(new { level = "warning", message = msg });
                }

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    id = component.InstanceGuid.ToString(),
                    name = component.Name,
                    nickname = component.NickName,
                    componentType = component.GetType().Name,
                    hasSource = source != null,
                    source,
                    inputs,
                    outputs,
                    runtimeLevel = ghComponent.RuntimeMessageLevel.ToString(),
                    messages
                });
            });
        }

        #region Helper Methods

        /// <summary>
        /// The component's ports as <see cref="ScriptPortPlan"/> reads them: every one, the built-in
        /// first output included. Each input's access is its GH_ParamAccess member name, the form
        /// <see cref="ApplyParamHints"/> parses, so the plan compares like for like.
        /// </summary>
        private static ScriptPortSurface ReadPorts(IGH_DocumentObject component)
        {
            var ghComponent = component as IGH_Component;
            return new ScriptPortSurface(component.GetType().Name,
                canVary: ghComponent != null && component is IGH_VariableParameterComponent,
                inputs: ghComponent?.Params.Input.Select(p => (p.NickName, p.Access.ToString())).ToList()
                    ?? new List<(string, string)>(),
                outputs: ghComponent?.Params.Output.Select(p => p.NickName).ToList() ?? new List<string>());
        }

        /// <summary>
        /// Execute the port half of <paramref name="plan"/>, without calling
        /// SetParametersFromScript() which destroys all cluster input hooks: only the ports whose
        /// names differ are removed or inserted, so a port that is kept keeps its wires. Type hints
        /// and access are not set here; <see cref="ApplyParamHints"/> does that after the source is
        /// written. Runs inside an edit, after the component's generic record, which brings back the
        /// ports it removes and their wires.
        /// </summary>
        /// <param name="lostConnections">Connections on removed params, directly usable with gh_wire(action='connect').</param>
        private static void SyncPorts(IGH_DocumentObject component, ScriptPortPlan plan, out List<object> lostConnections)
        {
            lostConnections = new List<object>();

            // Code that declares no ports, or a component that cannot vary them: leave the ports alone.
            if (plan.Inputs == null && plan.Outputs == null)
                return;

            // The call was allowed to remove the ports the plan names and no others. Ports that
            // moved since (a source write that reshapes them) would make its indices name different
            // ones, so nothing is removed on a guess.
            if (!plan.Surface.HasSamePorts(ReadPorts(component)))
                throw new EditRollbackException("The component's ports changed while the call was running, so they were not synced");

            var ghComponent = (IGH_Component)component;
            var varParamComp = (IGH_VariableParameterComponent)component;

            if (plan.Inputs?.Changes == true)
                SyncParamSide(ghComponent, varParamComp, GH_ParameterSide.Input, plan.Inputs, lostConnections);
            if (plan.Outputs?.Changes == true)
                SyncParamSide(ghComponent, varParamComp, GH_ParameterSide.Output, plan.Outputs, lostConnections);

            if (plan.ChangesPorts || plan.AppliesParameters)
                varParamComp.VariableParameterMaintenance();

            DebugLog.Info($"[SyncPorts] {(plan.ChangesPorts ? "Synced" : "Unchanged")}: {ghComponent.Params.Input.Count} inputs, "
                + $"{ghComponent.Params.Output.Count} outputs, {lostConnections.Count} wires lost");
        }

        /// <summary>
        /// Execute one side of the plan: remove the ports it drops, capturing their wires, and insert
        /// the ones it adds. The ports it keeps are not touched.
        /// </summary>
        /// <param name="lostConnections">Receives the connections on removed params.</param>
        private static void SyncParamSide(IGH_Component ghComponent, IGH_VariableParameterComponent varParamComp,
            GH_ParameterSide side, ScriptPortSide plan, List<object> lostConnections)
        {
            var paramList = side == GH_ParameterSide.Input ? ghComponent.Params.Input : ghComponent.Params.Output;
            DebugLog.Info($"[SyncParamSide] {side}: [{string.Join(",", plan.Existing)}] -> [{string.Join(",", plan.Target)}]");

            // Step 1: Remove params not kept (descending indices — shift-safe). Capture wires first.
            foreach (int i in plan.Sync.RemoveExistingIndicesDescending)
            {
                var param = paramList[i + plan.FirstIndex];

                // Capture connections before removal
                if (side == GH_ParameterSide.Input)
                {
                    foreach (var source in param.Sources)
                    {
                        var sourceObj = source.Attributes?.GetTopLevel?.DocObject;
                        if (sourceObj == null) continue;
                        lostConnections.Add(new
                        {
                            sourceId = sourceObj.InstanceGuid.ToString(),
                            sourceParam = source.Name,
                            targetId = ghComponent.InstanceGuid.ToString(),
                            targetParam = param.NickName,
                            removedParam = param.NickName,
                            side = "input"
                        });
                    }
                }
                else
                {
                    foreach (var recipient in param.Recipients)
                    {
                        var targetObj = recipient.Attributes?.GetTopLevel?.DocObject;
                        if (targetObj == null) continue;
                        lostConnections.Add(new
                        {
                            sourceId = ghComponent.InstanceGuid.ToString(),
                            sourceParam = param.NickName,
                            targetId = targetObj.InstanceGuid.ToString(),
                            targetParam = recipient.Name,
                            removedParam = param.NickName,
                            side = "output"
                        });
                    }
                }

                DebugLog.Debug($"[SyncParamSide] Removing {side} '{param.NickName}' at index {i + plan.FirstIndex}");
                if (side == GH_ParameterSide.Input)
                    ghComponent.Params.UnregisterInputParameter(param);
                else
                    ghComponent.Params.UnregisterOutputParameter(param);
            }

            // After removal, the kept params past FirstIndex are in target order.
            // Step 2: Insert new params at their target positions. Insertions are ascending, so
            // applying them left-to-right makes actualIdx = TargetIndex + FirstIndex land each
            // correctly (earlier insertions account for the later ones automatically). A port the
            // component will not take stops the sync and rolls the call back: skipping it would
            // shift every later port off its target index and leave a surface the source does
            // not declare, under a reply that calls it set.
            var sideName = side.ToString().ToLowerInvariant();
            foreach (var insertion in plan.Sync.Insertions)
            {
                int actualIdx = insertion.TargetIndex + plan.FirstIndex;
                if (!varParamComp.CanInsertParameter(side, actualIdx))
                    throw new EditRollbackException($"The component refused a new {sideName} parameter '{insertion.Name}' at index {actualIdx}");

                var newParam = varParamComp.CreateParameter(side, actualIdx);
                if (newParam == null)
                    throw new EditRollbackException($"The component could not create the {sideName} parameter '{insertion.Name}' at index {actualIdx}");

                newParam.Name = insertion.Name;
                newParam.NickName = insertion.Name;

                DebugLog.Debug($"[SyncParamSide] Inserting {side} '{insertion.Name}' at index {actualIdx}");
                if (side == GH_ParameterSide.Input)
                    ghComponent.Params.RegisterInputParam(newParam, actualIdx);
                else
                    ghComponent.Params.RegisterOutputParam(newParam, actualIdx);
            }
        }

        /// <summary>
        /// Write <paramref name="finalSource"/> to a script component through
        /// <see cref="ScriptSourceWriter"/>'s probe cascade, logging the probe trace. Called inside
        /// an edit, after the component is recorded: a failed write throws
        /// <see cref="EditRollbackException"/> with the writer's actionable message, so the call is
        /// rolled back and answered with it. The writer reports a failed host call as a failure
        /// rather than throwing, and that call may have changed the component before it failed.
        /// </summary>
        /// <remarks>
        /// <paramref name="finalSource"/> must already have been through
        /// <see cref="PreserveLanguageDirective"/>: the write replaces the whole body, so a source
        /// missing its language directive strips the component's language and makes it fail at
        /// solve time with "Can not determine input code language".
        /// </remarks>
        private static void WriteScriptSource(IGH_DocumentObject component, string finalSource)
        {
            var result = ScriptSourceWriter.Write(component, finalSource);

            foreach (var probe in result.Probes)
                DebugLog.Debug($"WriteScriptSource: {probe}");

            if (!result.Success)
                throw new EditRollbackException($"Failed to set script code: {result.Error}");

            DebugLog.Info($"WriteScriptSource: source set on {component.GetType().Name} via {result.Method}");
        }

        /// <summary>
        /// Preserve the script component's Rhino 8 language directive (e.g. "#! python 3",
        /// "// #! csharp") when <paramref name="code"/> omits it. SetSource() replaces the whole
        /// body, so a directive-less body would otherwise strip the component's language and
        /// cause "Can not determine input code language" at solve time. A directive already
        /// present in <paramref name="code"/> is respected as-is.
        /// </summary>
        private string PreserveLanguageDirective(IGH_DocumentObject component, string code)
            => ScriptDirective.Preserve(ScriptComponents.ReadSource(component), code);

        /// <summary>
        /// Apply type hints (both sides) and access modes (inputs only) from the provided defs to the
        /// component's params by position. A null def list means the side was omitted — leave it
        /// alone (partial-update contract). After <see cref="SyncPorts"/> the params are in def order,
        /// so def[i] maps to input[i], and to the i-th output past the built-in one.
        /// Called after <c>SetSource</c>, which can reset type hints.
        /// </summary>
        private void ApplyParamHints(IGH_Component ghComponent, List<ScriptParamDef> inputDefs, List<ScriptParamDef> outputDefs)
        {
            if (inputDefs != null)
            {
                for (int i = 0; i < inputDefs.Count && i < ghComponent.Params.Input.Count; i++)
                {
                    var def = inputDefs[i];
                    var param = ghComponent.Params.Input[i];
                    if (!string.IsNullOrEmpty(def.Type))
                        SetParameterTypeHint(param, def.Type);
                    // The access comes from ScriptParamDefs.AccessToWrite, the mapping the no-change
                    // check compares, so the check and this write cannot disagree about the value.
                    var access = ScriptParamDefs.AccessToWrite(def.Access);
                    if (access != null)
                        param.Access = (GH_ParamAccess)Enum.Parse(typeof(GH_ParamAccess), access);
                }
            }

            if (outputDefs != null)
            {
                for (int i = 0; i < outputDefs.Count; i++)
                {
                    int paramIndex = i + ScriptPortPlan.BuiltInOutputs;
                    if (paramIndex < ghComponent.Params.Output.Count)
                    {
                        var def = outputDefs[i];
                        var param = ghComponent.Params.Output[paramIndex];
                        if (!string.IsNullOrEmpty(def.Type))
                        {
                            DebugLog.Debug($"ApplyParamHints: Output '{param.Name}' -> type '{def.Type}'");
                            SetParameterTypeHint(param, def.Type);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Set the TypeHint on a script parameter using Rhino 8's TypeHints.Select(Type) + IScriptParameter.Converter
        /// </summary>
        private void SetParameterTypeHint(IGH_Param param, string typeName)
        {
            if (param == null || string.IsNullOrEmpty(typeName)) return;

            Type targetType = GetRhinoType(typeName);
            if (targetType == null)
            {
                DebugLog.Warn($"Unknown type '{typeName}' for parameter '{param.Name}'");
                return;
            }

            DebugLog.Debug($"SetParameterTypeHint: param='{param.Name}' paramType={param.GetType().Name} targetType={targetType.Name}");

            try
            {
                // Step 1: Get TypeHints collection and select the converter
                var typeHintsProp = param.GetType().GetProperty("TypeHints");
                if (typeHintsProp == null)
                {
                    DebugLog.Warn($"Parameter '{param.Name}' has no TypeHints property (type: {param.GetType().FullName})");
                    return;
                }

                var typeHints = typeHintsProp.GetValue(param);
                if (typeHints == null)
                {
                    DebugLog.Warn($"TypeHints is null for '{param.Name}'");
                    return;
                }

                var selectMethod = typeHints.GetType().GetMethod("Select", new[] { typeof(Type) });
                if (selectMethod == null)
                {
                    DebugLog.Warn($"TypeHints.Select(Type) method not found for '{param.Name}'");
                    return;
                }

                var converter = selectMethod.Invoke(typeHints, new object[] { targetType });
                if (converter == null)
                {
                    DebugLog.Warn($"TypeHints.Select({targetType.Name}) returned null for '{param.Name}'");
                    return;
                }

                // Step 2: Assign converter via IScriptParameter.Converter interface property
                var scriptParamInterface = param.GetType().GetInterfaces()
                    .FirstOrDefault(i => i.Name == "IScriptParameter" || i.FullName?.Contains("IScriptParameter") == true);

                if (scriptParamInterface != null)
                {
                    var converterProp = scriptParamInterface.GetProperty("Converter");
                    if (converterProp != null && converterProp.CanWrite)
                    {
                        converterProp.SetValue(param, converter);
                        DebugLog.Debug($"Set '{param.Name}' type hint to {targetType.Name}");
                        return;
                    }
                    else
                    {
                        DebugLog.Warn($"Converter property not writable for '{param.Name}'");
                    }
                }
                else
                {
                    DebugLog.Warn($"IScriptParameter not found for '{param.Name}'");
                }

                DebugLog.Warn($"Could not assign type hint for '{param.Name}'");
            }
            // The reflection failures a TypeHints API of another shape produces. A missing hint
            // is logged and the call goes on, as for an unknown type name; anything else
            // propagates and rolls the edit back.
            catch (Exception ex) when (ex is TargetInvocationException || ex is TargetException
                || ex is ArgumentException || ex is AmbiguousMatchException
                || ex is MethodAccessException || ex is TargetParameterCountException)
            {
                DebugLog.Error($"SetParameterTypeHint failed for '{param.Name}': {ex.Message}");
            }
        }

        /// <summary>
        /// Get the .NET Type for a given type name
        /// </summary>
        private Type GetRhinoType(string typeName)
        {
            var normalized = typeName.ToLowerInvariant();
            return normalized switch
            {
                "int" or "integer" => typeof(int),
                "double" or "number" or "float" => typeof(double),
                "bool" or "boolean" => typeof(bool),
                "string" or "text" => typeof(string),
                "point" or "point3d" or "pt" => typeof(Rhino.Geometry.Point3d),
                "vector" or "vector3d" or "vec" => typeof(Rhino.Geometry.Vector3d),
                "plane" => typeof(Rhino.Geometry.Plane),
                "mesh" or "msh" => typeof(Rhino.Geometry.Mesh),
                "brep" => typeof(Rhino.Geometry.Brep),
                "curve" or "crv" => typeof(Rhino.Geometry.Curve),
                "surface" or "srf" => typeof(Rhino.Geometry.Surface),
                "line" or "ln" => typeof(Rhino.Geometry.Line),
                "box" => typeof(Rhino.Geometry.Box),
                "circle" or "circ" => typeof(Rhino.Geometry.Circle),
                "arc" => typeof(Rhino.Geometry.Arc),
                "transform" or "xform" => typeof(Rhino.Geometry.Transform),
                "color" or "colour" => typeof(System.Drawing.Color),
                "guid" => typeof(Guid),
                "interval" or "domain" => typeof(Rhino.Geometry.Interval),
                "rectangle" or "rect" => typeof(Rhino.Geometry.Rectangle3d),
                "geometry" or "geom" => typeof(Rhino.Geometry.GeometryBase),
                _ => null
            };
        }

        #endregion
    }
}
