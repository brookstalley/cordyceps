using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Grasshopper;
using Grasshopper.Kernel;
using Newtonsoft.Json;

namespace Cordyceps.Tools.Unified
{
    /// <summary>
    /// Unified wire tool - connection operations (connect, disconnect, list, validate, clear)
    /// </summary>
    [McpServerToolType]
    public class GhWireTool
    {
        private readonly GrasshopperContext _context;

        private static readonly UnifiedToolInfo ToolInfo = new UnifiedToolInfo
        {
            ToolName = "gh_wire",
            Description = "Connection (wiring) operations between components",
            Actions = new Dictionary<string, ActionInfo>
            {
                ["connect"] = new ActionInfo
                {
                    Name = "connect",
                    Description = "Create wire(s) between components",
                    Required = new string[0],
                    Optional = new[] { "sourceId", "sourceParam", "targetId", "targetParam", "connections" },
                    Example = "action='connect', sourceId='a', sourceParam='0', targetId='b', targetParam='R'",
                    Tips = new[] { "Name a port by its exact name or nickname, or by 0-based index. Case is ignored only when that leaves one match; partial names are never matched, and the error suggests the port you probably meant and lists every port on that side", "On a component, an index that does not exist is refused with the valid range — it never falls back to a name match. A free-floating param object is its own single port: give 0 or its own name or nickname; any other spec is refused", "For bulk: connections='[{sourceId,sourceParam,targetId,targetParam},...]'", "Bulk: an entry that fails to resolve is reported in results and never wired; the wires that are made are one undo step", "A wire that already exists changes nothing and records nothing, so a call that adds no new wire returns no undo", "Refused before anything is wired: a target that takes no input (slider, toggle, value list, button; a panel does take input), a source that gives no output, either end being the placeholder Grasshopper shows for an object whose plugin is not loaded, and a wire that would make an object depend on itself, directly or through others. The error names the loop. In bulk, entries are judged in order and each counts the ones accepted before it, so of two entries that only loop together the first is wired and the second refused: success=false, with one result per entry in the order sent. There is no override; a person can draw a loop by hand for a feedback component that needs one" }
                },
                ["disconnect"] = new ActionInfo
                {
                    Name = "disconnect",
                    Description = "Remove a wire between components",
                    Required = new[] { "sourceId", "sourceParam", "targetId", "targetParam" },
                    Example = "action='disconnect', sourceId='a', sourceParam='0', targetId='b', targetParam='R'",
                    Tips = new[] { "Removes a wire, so sourceId and targetId never resolve by a default nickname (one every new object of the type gets, like 'Circle'), even a unique one: pass the GUID or prefix the error prints, or a nickname you set with gh_canvas(action='rename')", "If the wire doesn't exist, the error lists the target input's current sources (currentSources) so you can correct the call, and nothing is recorded", "On a component, an index that does not exist is refused with the valid range — it never falls back to a name match. A free-floating param object is its own single port: give 0 or its own name or nickname; any other spec is refused" }
                },
                ["list"] = new ActionInfo
                {
                    Name = "list",
                    Description = "List all connections on canvas",
                    Optional = new[] { "componentId" },
                    Example = "action='list' OR action='list', componentId='abc' (filter by component)",
                    Tips = new[] { "unread appears only when some objects threw while being read, and names them: a wire to or from one may be missing or have a null name. Every other wire is listed." }
                },
                ["clear"] = new ActionInfo
                {
                    Name = "clear",
                    Description = "Clear all inputs on a component",
                    Required = new[] { "id" },
                    Example = "action='clear', id='abc-123'",
                    Tips = new[] { "Removes wires, so id never resolves by a default nickname (one every new object of the type gets, like 'Circle'), even a unique one: pass the GUID or prefix the error prints, or a nickname you set with gh_canvas(action='rename')", "One undo step restores every wire it removed. A component with no wired inputs records nothing and returns no undo" }
                },
                ["validate"] = new ActionInfo
                {
                    Name = "validate",
                    Description = "Check if a connection is valid before creating it, without changing anything",
                    Required = new[] { "sourceId" },
                    Optional = new[] { "sourceParam", "targetId", "targetParam" },
                    Example = "action='validate', sourceId='a', targetId='b'",
                    Tips = new[] { "Runs connect's own checks: a wire connect would refuse answers success=false with the same error, and success=true with valid=true means connect will make it. compatibility describes the types and never blocks a wire", "Without targetId, lists the outputs of the source" }
                },
                ["help"] = new ActionInfo
                {
                    Name = "help",
                    Description = "Show this help information"
                }
            },
            Notes = new[]
            {
                "On a component, parameters are specified by exact name or nickname, or by 0-based index; an index outside the port list is refused with the valid range rather than matched as a name. Case is ignored only when that leaves one match; a partial or ambiguous name is refused with the candidates, never guessed. sourceParam is always an output and targetParam always an input. A free-floating param object is its own single port: omit the spec (connect, validate) or give 0 or its own name or nickname; any other spec is refused",
                "Disable solver before bulk wiring: gh_document(action='solver', enabled=false)",
                "Ids: an object is named by its GUID, an 8+ hex GUID prefix, or its unique nickname (exact, case-sensitive). A name two objects share is refused with both ids. disconnect and clear remove wires, so a default nickname never selects their objects, even when unique; bulk connect resolves every connection before adding any wire. list with an id that names nothing is an error, not an empty list",
                "A refused name also comes as data: 'code' (ambiguous_name, unknown_object, default_nickname, uncertain_nickname, wrong_kind, id_required) and 'candidates' [{id, nickname, type}], the objects you may have meant; pass one's id. For sourceId and targetId, 'argument' says which one was refused; in bulk they are on each failed entry",
                "Undo: each connect, disconnect or clear is one Grasshopper undo step, so a human's Ctrl+Z reverts the whole call; the reply's undo field names the step (absent when nothing changed). A call that fails partway rolls back and answers success=false with rolledBack. Agents restore state with gh_document snapshot/revert, not undo"
            }
        };

        public GhWireTool(GrasshopperContext context)
        {
            _context = context;
        }

        [McpServerTool, Description("Connection operations. Actions: connect|disconnect|list|clear|validate|help")]
        public string GhWire(
            [Description("Action to perform")] string action,
            [Description("Source object: GUID, 8+ hex GUID prefix, or unique nickname (for disconnect, not a default nickname)")] string sourceId = null,
            [Description("Source output port: exact name or nickname, or 0-based index")] string sourceParam = null,
            [Description("Target object: GUID, 8+ hex GUID prefix, or unique nickname (for disconnect, not a default nickname)")] string targetId = null,
            [Description("Target input port: exact name or nickname, or 0-based index")] string targetParam = null,
            [Description("JSON array of connections for bulk connect: [{sourceId,sourceParam,targetId,targetParam},...]; each id is an object: GUID, 8+ hex GUID prefix, or unique nickname")] string connections = null,
            [Description("Object: GUID, 8+ hex GUID prefix, or unique nickname, for list filter or clear (for clear, not a default nickname)")] string id = null,
            [Description("Alias for id (for list filter). Object: GUID, 8+ hex GUID prefix, or unique nickname")] string componentId = null)
        {
            if (string.Equals(action, "help", StringComparison.OrdinalIgnoreCase))
                return UnifiedToolHelpers.GenerateHelp(ToolInfo);

            var providedParams = UnifiedToolHelpers.BuildParams(
                ("sourceId", sourceId),
                ("sourceParam", sourceParam),
                ("targetId", targetId),
                ("targetParam", targetParam),
                ("connections", connections),
                ("id", id ?? componentId),
                ("componentId", componentId ?? id)
            );

            var validationError = UnifiedToolHelpers.ValidateAction(ToolInfo, action, providedParams);
            if (validationError != null)
                return validationError;

            return action.ToLowerInvariant() switch
            {
                "connect" => ActionConnect(sourceId, sourceParam, targetId, targetParam, connections),
                "disconnect" => ActionDisconnect(sourceId, sourceParam, targetId, targetParam),
                "list" => ActionList(id ?? componentId),
                "clear" => ActionClear(id ?? componentId),
                "validate" => ActionValidate(sourceId, sourceParam, targetId, targetParam),
                _ => JsonConvert.SerializeObject(new { success = false, error = $"Unknown action: {action}" })
            };
        }

        private string ActionConnect(string sourceId, string sourceParam, string targetId, string targetParam, string connections)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ToolHelpers.ErrorResponse(error);

                List<ConnectionEntry> connectionList;
                if (!string.IsNullOrEmpty(connections))
                {
                    // Names stay text (a nickname can look like a date); see Core/BulkEntries.
                    // The JSON literal null, or anything but an array, is a malformed call.
                    if (!BulkEntries.TryParseConnections(connections, out connectionList, out var parseError))
                        return ToolHelpers.ErrorResponse(parseError);
                }
                else if (!string.IsNullOrEmpty(sourceId) && !string.IsNullOrEmpty(targetId))
                {
                    connectionList = new List<ConnectionEntry> { new ConnectionEntry(sourceId, sourceParam ?? "0", targetId, targetParam ?? "0", null) };
                }
                else
                {
                    return ToolHelpers.ErrorResponse("Provide sourceId+targetId for single, or connections array for bulk");
                }

                // Pass 1: judge every connection against one lookup, before the first wire is added.
                // Pass 2 wires only the connections that passed.
                var lookup = new ObjectLookup(doc);
                var loops = new CanvasLoops(lookup);
                var results = new object[connectionList.Count];
                var pending = new List<(int Index, WirePlan Wire)>();
                int successCount = 0, failCount = 0;

                for (int i = 0; i < connectionList.Count; i++)
                {
                    var conn = connectionList[i];
                    WirePlan wire = null;
                    object refusal = conn.Failure?.ToReply();
                    if (refusal == null)
                        wire = PlanWire(lookup, loops, conn.SourceId, conn.SourceParam, conn.TargetId, conn.TargetParam, out refusal);

                    if (wire == null)
                    {
                        results[i] = refusal;
                        failCount++;
                        continue;
                    }

                    // The entries after this one are judged as if its wire were already there.
                    loops.Check.Accept(wire.SourceObject.InstanceGuid, wire.TargetObject.InstanceGuid);
                    pending.Add((i, wire));
                }

                if (pending.Count == 0)
                    return ConnectReply(connectionList.Count, results, successCount, failCount);

                // Pass 2, one undo step: each target input's sources are recorded before its first
                // new wire, which also has every distinct target recomputed once at commit.
                return _context.Edit(doc, EditReplies.RecordName("gh_wire", "connect"), tx =>
                {
                    foreach (var (index, wire) in pending)
                    {
                        // AddSource ignores a wire that already exists; such a connection changes
                        // nothing, so it records nothing and an all-existing call pushes no undo step.
                        if (!wire.Input.Sources.Contains(wire.Output))
                        {
                            tx.RecordWires(wire.Input);
                            wire.Input.AddSource(wire.Output);
                        }
                        results[index] = new
                        {
                            success = true,
                            source = new { id = wire.SourceObject.InstanceGuid.ToString(), name = wire.SourceObject.NickName ?? wire.SourceObject.Name, param = wire.Output.Name },
                            target = new { id = wire.TargetObject.InstanceGuid.ToString(), name = wire.TargetObject.NickName ?? wire.TargetObject.Name, param = wire.Input.Name }
                        };
                        successCount++;
                    }
                    return ConnectReply(connectionList.Count, results, successCount, failCount);
                });
            });
        }

        private static string ConnectReply(int total, object[] results, int successCount, int failCount)
        {
            if (total == 1)
                return JsonConvert.SerializeObject(results[0]);

            return JsonConvert.SerializeObject(new { success = failCount == 0, total, succeeded = successCount, failed = failCount, results });
        }

        private string ActionDisconnect(string sourceId, string sourceParam, string targetId, string targetParam)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ToolHelpers.ErrorResponse(error);

                var lookup = new ObjectLookup(doc);
                if (!ToolHelpers.TryGetUnprotectedComponent(lookup, sourceId, ResolveIntent.Destructive, out var srcObj, out var srcError))
                    return ToolHelpers.ErrorResponse(InSource(srcError));

                if (!ToolHelpers.TryGetUnprotectedComponent(lookup, targetId, ResolveIntent.Destructive, out var tgtObj, out var tgtError))
                    return ToolHelpers.ErrorResponse(InTarget(tgtError));

                var sourceOutput = GetOutputParameter(srcObj, sourceParam, "sourceParam", out var sourceParamError);
                if (sourceOutput == null)
                    return ToolHelpers.ErrorResponse($"Source: {sourceParamError}");

                var targetInput = GetInputParameter(tgtObj, targetParam, "targetParam", out var targetParamError);
                if (targetInput == null)
                    return ToolHelpers.ErrorResponse($"Target: {targetParamError}");

                // Verify the wire actually exists before RemoveSource — otherwise report the
                // input's current sources so the caller can correct itself instead of getting
                // a silent no-op success.
                if (!targetInput.Sources.Contains(sourceOutput))
                {
                    var currentSources = targetInput.Sources.Select(s =>
                    {
                        var owner = s.Attributes?.GetTopLevel?.DocObject;
                        return new
                        {
                            componentId = owner?.InstanceGuid.ToString(),
                            componentName = owner == null ? null : (owner.NickName ?? owner.Name),
                            param = s.Name
                        };
                    }).ToList();

                    return JsonConvert.SerializeObject(new
                    {
                        success = false,
                        error = $"No wire from '{sourceOutput.Name}' on {sourceId} to input '{targetInput.Name}' on {targetId}",
                        currentSources
                    });
                }

                return _context.Edit(doc, EditReplies.RecordName("gh_wire", "disconnect"), tx =>
                {
                    tx.RecordWires(targetInput);
                    targetInput.RemoveSource(sourceOutput);

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        disconnected = true,
                        source = new { id = srcObj.InstanceGuid.ToString(), param = sourceOutput.Name },
                        target = new { id = tgtObj.InstanceGuid.ToString(), param = targetInput.Name }
                    });
                });
            });
        }

        private string ActionList(string componentId)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ToolHelpers.ErrorResponse(error);

                // The filter resolves like any object id: an id that names nothing is an error,
                // never an empty list that reads as "no wires".
                Guid? filterGuid = null;
                if (!string.IsNullOrEmpty(componentId))
                {
                    if (!ToolHelpers.TryGetUnprotectedComponent(new ObjectLookup(doc), componentId, out var filterObj, out var filterError))
                        return ToolHelpers.ErrorResponse(filterError);
                    filterGuid = filterObj.InstanceGuid;
                }

                var infraIds = ToolHelpers.GetCordycepsInfrastructureIds(doc);
                var connections = new List<object>();
                var unread = new UnreadObjects();

                // The wires into one object, read together so that one that throws costs only its own.
                List<object> WiresInto(IGH_DocumentObject obj)
                {
                    var wires = new List<object>();
                    IEnumerable<IGH_Param> inputs = obj is IGH_Component comp
                        ? comp.Params.Input
                        : obj is IGH_Param param ? new[] { param } : Array.Empty<IGH_Param>();

                    foreach (var input in inputs)
                    {
                        foreach (var source in input.Sources)
                        {
                            // Null-safe like ToolHelpers.GetActiveObjects: phantom params (left
                            // over from undo/teardown) can have no attributes/owner — skip them.
                            // One that throws here loses its own wire and is named itself: the object
                            // it feeds is healthy, and so are that object's other wires.
                            var sourceObj = unread.Read(source.InstanceGuid, () => source.Attributes?.GetTopLevel?.DocObject, null);
                            if (sourceObj == null) continue;
                            if (ToolHelpers.IsCordycepsInfrastructure(sourceObj, infraIds)) continue;

                            if (filterGuid.HasValue &&
                                sourceObj.InstanceGuid != filterGuid.Value &&
                                obj.InstanceGuid != filterGuid.Value)
                                continue;

                            wires.Add(new
                            {
                                source = End(sourceObj, source),
                                target = End(obj, input)
                            });
                        }
                    }
                    return wires;
                }

                // A wire whose end will not give its name is still a wire, so it is listed without it.
                object End(IGH_DocumentObject owner, IGH_Param port) => new
                {
                    componentId = owner.InstanceGuid.ToString(),
                    name = unread.Read(owner.InstanceGuid, () => owner.Name, null),
                    param = unread.Read(owner.InstanceGuid, () => port.Name, null)
                };

                foreach (var obj in doc.Objects)
                {
                    if (ToolHelpers.IsCordycepsInfrastructure(obj, infraIds)) continue;
                    connections.AddRange(unread.Read(obj.InstanceGuid, () => WiresInto(obj), new List<object>()));
                }
                ToolHelpers.LogReadFailures(unread.Failures);

                var result = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["count"] = connections.Count,
                    ["connections"] = connections
                };
                if (filterGuid.HasValue) result["filteredBy"] = filterGuid.Value.ToString();
                var unreadText = unread.Text("a wire to or from them may be missing here, or have a null name");
                if (unreadText != null) result["unread"] = unreadText;

                return JsonConvert.SerializeObject(result);
            });
        }

        private string ActionClear(string id)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetUnprotectedComponentWithDoc(_context, id, ResolveIntent.Destructive, out var doc, out var component, out var error))
                    return ToolHelpers.ErrorResponse(error);

                IEnumerable<IGH_Param> inputs = component is IGH_Component comp
                    ? comp.Params.Input
                    : component is IGH_Param param ? new[] { param } : null;

                if (inputs == null)
                    return ToolHelpers.ErrorResponse("Component has no inputs");

                // Only inputs that have sources are recorded and cleared, so a component with nothing
                // wired yields no undo record and no solve.
                return _context.Edit(doc, EditReplies.RecordName("gh_wire", "clear"), tx =>
                {
                    int clearedCount = 0;
                    var clearedInputs = new List<string>();

                    foreach (var input in inputs.ToList())
                    {
                        int sourceCount = input.SourceCount;
                        if (sourceCount > 0)
                        {
                            tx.RecordWires(input);
                            input.RemoveAllSources();
                            clearedCount += sourceCount;
                            clearedInputs.Add($"{input.Name} ({sourceCount})");
                        }
                    }

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        componentId = component.InstanceGuid.ToString(),
                        componentName = component.Name,
                        clearedCount,
                        clearedInputs
                    });
                });
            });
        }

        private string ActionValidate(string sourceId, string sourceParam, string targetId, string targetParam)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ToolHelpers.ErrorResponse(error);

                var lookup = new ObjectLookup(doc);

                // If no target specified, list possible outputs from source
                if (string.IsNullOrEmpty(targetId))
                {
                    if (!ToolHelpers.TryGetUnprotectedComponent(lookup, sourceId, out var srcObj, out var srcError))
                        return ToolHelpers.ErrorResponse(InSource(srcError));
                    if (MissingPlugin.IsPlaceholder(srcObj))
                        return ToolHelpers.ErrorResponse($"Source: {WireRefusal.IsPlaceholder(sourceId, srcObj.Name)}");

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        sourceId = srcObj.InstanceGuid.ToString(),
                        sourceName = srcObj.NickName ?? srcObj.Name,
                        outputs = UndoEvents.Outputs(srcObj).Where(ToolHelpers.GivesOutput)
                            .Select(o => new { name = o.Name, nickname = o.NickName, type = o.TypeName }).ToList(),
                        hint = "Specify targetId to validate a specific connection"
                    });
                }

                // The judgement connect makes, so an answer here is the answer connect gives.
                var wire = PlanWire(lookup, new CanvasLoops(lookup), sourceId, sourceParam ?? "0", targetId, targetParam ?? "0", out var refusal);
                if (wire == null)
                    return JsonConvert.SerializeObject(refusal);

                // Basic type compatibility check
                var sourceType = wire.Output.TypeName?.ToLowerInvariant() ?? "";
                var targetType = wire.Input.TypeName?.ToLowerInvariant() ?? "";
                var compatibility = AnalyzeTypeCompatibility(sourceType, targetType);

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    valid = compatibility.Level != "incompatible",
                    source = new { id = wire.SourceObject.InstanceGuid.ToString(), name = wire.SourceObject.NickName ?? wire.SourceObject.Name, param = wire.Output.Name, type = wire.Output.TypeName },
                    target = new { id = wire.TargetObject.InstanceGuid.ToString(), name = wire.TargetObject.NickName ?? wire.TargetObject.Name, param = wire.Input.Name, type = wire.Input.TypeName },
                    compatibility = new { level = compatibility.Level, message = compatibility.Message }
                });
            });
        }

        private (string Level, string Message) AnalyzeTypeCompatibility(string sourceType, string targetType)
        {
            if (string.IsNullOrEmpty(sourceType) || string.IsNullOrEmpty(targetType))
                return ("unknown", "Unable to determine types");

            if (sourceType == targetType)
                return ("exact", "Types match exactly");

            if (targetType.Contains("generic") || targetType == "goo" || targetType == "object")
                return ("compatible", "Target accepts any type");

            if ((sourceType == "integer" || sourceType == "int") && (targetType == "number" || targetType == "double"))
                return ("compatible", "Integer converts to Number");

            if (targetType == "geometry" || targetType == "geometrybase")
            {
                var geoTypes = new[] { "point", "curve", "surface", "brep", "mesh", "line", "circle" };
                if (geoTypes.Any(g => sourceType.Contains(g)))
                    return ("compatible", "Geometry type is compatible");
            }

            if (targetType == "curve")
            {
                var curveTypes = new[] { "line", "circle", "arc", "polyline" };
                if (curveTypes.Any(c => sourceType.Contains(c)))
                    return ("compatible", "Curve subtype is compatible");
            }

            return ("unknown", "Compatibility unknown, Grasshopper will attempt conversion");
        }

        /// <summary>One wire a call may make: both ends resolved, and nothing against it.</summary>
        private sealed class WirePlan
        {
            public IGH_DocumentObject SourceObject;
            public IGH_Param Output;
            public IGH_DocumentObject TargetObject;
            public IGH_Param Input;
        }

        /// <summary>
        /// Judge one wire without making it: both objects and ports exist, neither object stands in
        /// for a missing plugin's, the source gives output, the target takes input, and the wire
        /// closes no loop. Returns null with
        /// <paramref name="refusal"/>, the entry's reply, when any of that fails. <c>connect</c> and
        /// <c>validate</c> both answer from here, so they cannot disagree. <c>disconnect</c> does
        /// not: a wire that should never have been made must still be removable.
        /// </summary>
        private static WirePlan PlanWire(ObjectLookup lookup, CanvasLoops loops, string srcId, string srcParam,
            string tgtId, string tgtParam, out object refusal)
        {
            refusal = null;

            if (!ToolHelpers.TryGetUnprotectedComponent(lookup, srcId, out var srcObj, out var srcLookup))
            {
                refusal = InSource(srcLookup).ToReply();
                return null;
            }
            if (!ToolHelpers.TryGetUnprotectedComponent(lookup, tgtId, out var tgtObj, out var tgtLookup))
            {
                refusal = InTarget(tgtLookup).ToReply();
                return null;
            }

            // Judged before the grips and the ports: a placeholder has both, and none of them works.
            // It has no port names either, so its own refusal is the only useful one.
            if (MissingPlugin.IsPlaceholder(srcObj))
            {
                refusal = new { success = false, error = $"Source: {WireRefusal.IsPlaceholder(srcId, srcObj.Name)}" };
                return null;
            }
            if (MissingPlugin.IsPlaceholder(tgtObj))
            {
                refusal = new { success = false, error = $"Target: {WireRefusal.IsPlaceholder(tgtId, tgtObj.Name)}" };
                return null;
            }

            // Only a free-floating object can lack a grip; a component's port always has the one for
            // its side. The grip is judged before the port spec: correcting the port name of an
            // object that has no such side would only lead to the second refusal.
            IGH_Param output = null, input = null;
            string srcError, tgtError;
            if (srcObj is IGH_Param from && !ToolHelpers.GivesOutput(from))
                srcError = WireRefusal.GivesNoOutput(srcId, srcObj.Name);
            else
                output = GetOutputParameter(srcObj, srcParam, "sourceParam", out srcError);
            if (output == null)
            {
                var available = UndoEvents.Outputs(srcObj).Where(ToolHelpers.GivesOutput).Select(p => p.Name).ToList();
                refusal = new { success = false, error = $"Source: {srcError}", availableOutputs = available };
                return null;
            }

            if (tgtObj is IGH_Param into && !ToolHelpers.TakesInput(into))
                tgtError = WireRefusal.TakesNoInput(tgtId, tgtObj.Name);
            else
                input = GetInputParameter(tgtObj, tgtParam, "targetParam", out tgtError);
            if (input == null)
            {
                var available = UndoEvents.Inputs(tgtObj).Where(ToolHelpers.TakesInput).Select(p => p.Name).ToList();
                refusal = new { success = false, error = $"Target: {tgtError}", availableInputs = available };
                return null;
            }

            var loop = loops.Check.Find(srcObj.InstanceGuid, tgtObj.InstanceGuid);
            if (loop != null)
            {
                refusal = new { success = false, error = WireRefusal.ClosesLoop(loops.Names(loop), loop.UsesAcceptedWires) };
                return null;
            }

            return new WirePlan { SourceObject = srcObj, Output = output, TargetObject = tgtObj, Input = input };
        }

        /// <summary>
        /// Reads the live canvas for <see cref="WireLoopCheck"/> and names the objects of a loop it
        /// finds. One per call, on the UI thread, used only before the call changes a wire.
        /// </summary>
        private sealed class CanvasLoops
        {
            private readonly ObjectLookup _lookup;

            public CanvasLoops(ObjectLookup lookup)
            {
                _lookup = lookup;
                Check = new WireLoopCheck(FeedersOf);
            }

            public WireLoopCheck Check { get; }

            private IEnumerable<Guid> FeedersOf(Guid id)
            {
                var obj = _lookup.Document.FindObject(id, true);
                if (obj == null) return Enumerable.Empty<Guid>();
                // A source with no attributes or owner is a leftover of undo or teardown, not a canvas object.
                return UndoEvents.Inputs(obj)
                    .SelectMany(input => input.Sources)
                    .Select(source => source.Attributes?.GetTopLevel?.DocObject)
                    .Where(owner => owner != null)
                    .Select(owner => owner.InstanceGuid)
                    .Distinct();
            }

            /// <summary>Each object of the loop by a name that resolves back to it, with its type.</summary>
            public List<string> Names(WireLoop loop)
            {
                var names = new DisplayNames(_lookup.Index);
                return loop.Path.Select(id => _lookup.Infrastructure.Contains(id)
                    ? "a protected object"
                    : $"{names.DisplayName(id)} ({_lookup.Document.FindObject(id, true)?.Name})").ToList();
            }
        }

        // A wire has two ends and the caller names both, so the reply says which name to replace.
        private static LookupError InSource(LookupError error) => error.In("sourceId", "Source");

        private static LookupError InTarget(LookupError error) => error.In("targetId", "Target");

        private static IGH_Param GetOutputParameter(IGH_DocumentObject obj, string paramSpec,
            string specArgName, out string error)
            => ToolHelpers.ResolveParamOnObject(obj, paramSpec, isInput: false, "wire", specArgName, out error);

        private static IGH_Param GetInputParameter(IGH_DocumentObject obj, string paramSpec,
            string specArgName, out string error)
            => ToolHelpers.ResolveParamOnObject(obj, paramSpec, isInput: true, "wire", specArgName, out error);
    }
}
