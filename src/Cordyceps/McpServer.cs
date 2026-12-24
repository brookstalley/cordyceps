using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Cordyceps.Core;
using Cordyceps.Prompts;
using Cordyceps.Resources;
using Rhino;

namespace Cordyceps
{
    /// <summary>
    /// MCP Server using HttpListener with Streamable HTTP transport.
    /// Implements the MCP 2025-06-18 specification with stateless mode.
    /// Discovers tools via reflection on [McpServerTool] attributes.
    /// </summary>
    public class McpServer : IDisposable
    {
        // Configuration constants
        private const int DEFAULT_PORT = 26929;
        private const int SHUTDOWN_TIMEOUT_SECONDS = 2;
        private const int LOG_TRUNCATE_LENGTH = 200;

        private HttpListener _listener;
        private CancellationTokenSource _cts;
        private Task _listenerTask;
        private int _port;
        // volatile: written on the UI thread (Start) and nulled by Stop()'s background teardown
        // task, read once (captured into a local, null-guarded) on HTTP worker threads.
        private volatile GrasshopperContext _context;
        private readonly List<ToolInfo> _tools = new List<ToolInfo>();
        // In-flight request handlers, tracked so Stop() can drain them before tearing down
        // shared state instead of detaching them mid-request.
        private readonly Core.InFlightRequests _inFlight = new Core.InFlightRequests();
        // Set once, on the UI thread. Kept beside _state rather than folded into it: see
        // ServerStateTransitions.CanStart.
        private volatile bool _disposed;
        private DateTime _startTime;

        /// <summary>
        /// Lifecycle single source of truth (MCP-9F3Q). All lifecycle reads and writes go
        /// through this field; <see cref="IsRunning"/> is derived from it. Written on the UI
        /// thread (Start, and Stop's synchronous half) and by Stop()'s background teardown task
        /// (the final Stopped transition); read from worker threads — hence volatile.
        /// </summary>
        private volatile Core.ServerState _state = Core.ServerState.Stopped;

        /// <summary>
        /// Current lifecycle state of the server.
        /// </summary>
        public Core.ServerState State => _state;

        /// <summary>
        /// Whether the server is currently running (derived from <see cref="State"/>)
        /// </summary>
        public bool IsRunning => _state == Core.ServerState.Running;

        /// <summary>
        /// Actionable reason the last <see cref="Start"/> failed (e.g. the port is held by another
        /// application), or <c>null</c> if the server started cleanly. Lets the host component
        /// surface a real cause instead of a bare "NOT RUNNING".
        /// </summary>
        public string StartError { get; private set; }

        /// <summary>
        /// Thread-safe activity counters. <see cref="RecordCommand"/> runs on concurrent HTTP
        /// worker threads while the status/health readers run elsewhere, so the counter and
        /// last-command label go through <see cref="Core.CommandStats"/> rather than unsynchronized
        /// fields (which lost increments and risked stale reads).
        /// </summary>
        private readonly Core.CommandStats _commandStats = new Core.CommandStats();

        /// <summary>
        /// Total number of commands received
        /// </summary>
        public int CommandCount => _commandStats.Count;

        /// <summary>
        /// Last command received (type and timestamp)
        /// </summary>
        public string LastCommand => _commandStats.Last;

        /// <summary>
        /// Current port the server is listening on
        /// </summary>
        public int Port => _port;

        /// <summary>
        /// Start the MCP server on the specified port. Does nothing if the server is already
        /// started or still stopping; refuses, with <see cref="StartError"/> set, once disposed.
        /// </summary>
        public void Start(int port = DEFAULT_PORT)
        {
            if (!Core.ServerStateTransitions.CanStart(_state, _disposed))
            {
                // The host component shows StartError, so a refusal says why instead of leaving a
                // bare "NOT RUNNING". The other refusals are a server already up or on its way down.
                if (_disposed)
                    StartError = $"MCP server could not start on port {port}: this server instance has been disposed. Create a new one.";
                Core.DebugLog.WriteLine($"MCP server Start() ignored: state is {_state}, disposed is {_disposed}", "INFO", 1);
                return;
            }

            _state = Core.ServerState.Starting;
            _port = port;
            _cts = new CancellationTokenSource();
            StartError = null;

            try
            {
                // Create context for tool execution
                _context = new GrasshopperContext();

                // Discover tools from assembly
                DiscoverTools();
                Core.DebugLog.WriteLine($"Discovered {_tools.Count} tools", "INFO", 1);

                // Create and start HttpListener (bind to both IPv4 and IPv6)
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://localhost:{port}/");
                _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                _listener.Start();

                // Everything a status reads is in place before the first request is accepted. The
                // start time precedes the Running state (a volatile write), so no reader can see a
                // running server without one. The port is already bound: a client that connects now
                // waits in the listener's queue.
                _startTime = DateTime.UtcNow;
                _state = Core.ServerState.Running;

                // Start listening in background
                var token = _cts.Token;
                _listenerTask = Task.Run(() => ListenLoopAsync(token), token);

                Core.DebugLog.WriteLine($"MCP server started on http://127.0.0.1:{_port}/mcp", "INFO", 0);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- startup boundary: any failure (bind/reflection) must leave the server cleanly not-running with an actionable reason, never crash the host component's solve
            {
                // Surface an actionable reason so the host component can show *why* the server is
                // not running rather than a bare "NOT RUNNING". A bind failure (port held by a
                // non-Cordyceps process) arrives as HttpListenerException.
                StartError = ex is HttpListenerException
                    ? $"MCP server could not start on port {port}: {ex.Message}. The port may be in use by another application — choose a different port (the HttpPort input) or close the process holding it."
                    : $"MCP server failed to start on port {port}: {ex.Message}";

                Core.DebugLog.WriteLine($"Failed to start MCP server: {ex.Message}", "ERROR", 0);
                Core.DebugLog.WriteLine($"Stack trace: {ex.StackTrace}", "ERROR", 1);
                _cts?.Dispose();
                _cts = null;
                _listener?.Close();
                _listener = null;
                _context = null; // Failed carries the same no-live-plumbing invariant as Stopped
                _state = Core.ServerState.Failed;
            }
        }

        /// <summary>
        /// Stop the MCP server. The synchronous half (listener cancel/close) frees the port
        /// before returning so a replacement server can bind immediately; the in-flight-handler
        /// drain and final teardown run on a background task (see MCP-3D8V below). After this
        /// returns the state is <see cref="Core.ServerState.Stopping"/> until the drain
        /// completes, then <see cref="Core.ServerState.Stopped"/>.
        /// </summary>
        public void Stop()
        {
            if (!Core.ServerStateTransitions.CanStop(_state)) return;

            _state = Core.ServerState.Stopping;
            Core.DebugLog.WriteLine($"Stopping MCP server (port {_port})...", "INFO", 1);

            try
            {
                _cts?.Cancel();
                _listener?.Stop();
                _listener?.Close();
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- teardown boundary: a listener stop/close failure must never throw into the host component's solve; log and continue so the background teardown still releases state
            {
                Core.DebugLog.WriteLine($"Error stopping server: {ex.Message}", "ERROR", 0);
            }

            // Hand the disposable pieces to the background task and clear the fields now, so a
            // half-torn-down server never presents live-looking plumbing.
            var cts = _cts;
            var listenerTask = _listenerTask;
            _cts = null;
            _listener = null;
            _listenerTask = null;

            // Drain OFF the calling thread (MCP-3D8V). Stop() is invoked on the UI thread (the
            // component's port-change, RemovedFromDocument, and DocumentContextChanged paths),
            // while an in-flight handler is typically a worker waiting for its work to start on
            // that same UI thread, or to finish there — so a synchronous drain here could never
            // succeed for exactly the handlers it protects and stalled the UI for the full budget.
            // Returning first lets the waiting handler's UI work run, so the drain genuinely
            // observes handlers finishing against a still-valid context; only then is the
            // context released. A handler that outlives the budget is detached; it reads the
            // context defensively (see HandleToolCallAsync), and one whose work has not started
            // gives up within Core.BoundedUiInvoker.DefaultStartBound, so the background wait
            // stays finite unless work that has started never ends.
            Task.Run(() =>
            {
                try
                {
                    try { listenerTask?.Wait(TimeSpan.FromSeconds(SHUTDOWN_TIMEOUT_SECONDS)); }
                    catch (AggregateException ex)
                    {
                        Core.DebugLog.WriteLine($"Shutdown exception (expected): {ex.InnerException?.Message}", "DEBUG", 1);
                    }

                    if (_inFlight.DrainWithin(TimeSpan.FromSeconds(SHUTDOWN_TIMEOUT_SECONDS)))
                        Core.DebugLog.WriteLine($"Shutdown (port {_port}): all in-flight requests drained", "DEBUG", 1);
                    else
                        Core.DebugLog.WriteLine($"Shutdown (port {_port}): {_inFlight.Count} request(s) still in flight after {SHUTDOWN_TIMEOUT_SECONDS}s; detaching", "WARN", 1);
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- background teardown: an unexpected failure here would otherwise vanish as an unobserved task exception; log it, then let finally release state regardless
                {
                    Core.DebugLog.WriteLine($"Shutdown (port {_port}): background teardown error: {ex.Message}", "ERROR", 0);
                }
                finally
                {
                    // State transition BEFORE disposal: if Dispose ever threw, the instance
                    // must not be left stuck in Stopping with the context still pinned.
                    _context = null;
                    _state = Core.ServerState.Stopped;
                    Core.DebugLog.WriteLine($"MCP server (port {_port}) stopped", "INFO", 0);
                    cts?.Dispose();
                }
            });
        }

        /// <summary>
        /// Discover tools via reflection on [McpServerTool] attributes
        /// </summary>
        private void DiscoverTools()
        {
            _tools.Clear();
            var assembly = Assembly.GetExecutingAssembly();

            foreach (var type in assembly.GetTypes())
            {
                // Look for types with [McpServerToolType] attribute
                var toolTypeAttr = type.GetCustomAttribute<McpServerToolTypeAttribute>();
                if (toolTypeAttr == null) continue;

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    var toolAttr = method.GetCustomAttribute<McpServerToolAttribute>();
                    if (toolAttr == null) continue;

                    var descAttr = method.GetCustomAttribute<DescriptionAttribute>();
                    var toolName = ConvertToSnakeCase(method.Name);

                    var parameters = new List<ToolParameter>();
                    foreach (var param in method.GetParameters())
                    {
                        var paramDesc = param.GetCustomAttribute<DescriptionAttribute>();
                        parameters.Add(new ToolParameter
                        {
                            Name = param.Name,
                            Description = paramDesc?.Description ?? "",
                            Type = GetJsonType(param.ParameterType),
                            IsRequired = !param.HasDefaultValue
                        });
                    }

                    _tools.Add(new ToolInfo
                    {
                        Name = toolName,
                        Description = descAttr?.Description ?? "",
                        DeclaringType = type,
                        Method = method,
                        Parameters = parameters
                    });
                }
            }
        }

        // The PascalCase -> snake_case tool-name mapping lives in Core.McpNaming (host-free,
        // unit-tested there — the real tool names are pinned as a contract in Cordyceps.Tests).
        private static string ConvertToSnakeCase(string name) => Core.McpNaming.ToSnakeCase(name);

        private static string GetJsonType(Type type) => Core.JsonTypeConverter.GetJsonType(type);

        /// <summary>
        /// Main HTTP listener loop
        /// </summary>
        private async Task ListenLoopAsync(CancellationToken ct)
        {
            var backoff = new Core.AcceptBackoff();
            while (!ct.IsCancellationRequested && _listener?.IsListening == true)
            {
                try
                {
                    var httpContext = await _listener.GetContextAsync().ConfigureAwait(false);
                    backoff.Succeeded();
                    // Track the handler so Stop() can drain it instead of detaching it.
                    var handlerTask = Task.Run(() => HandleRequestAsync(httpContext, ct), ct);
                    _inFlight.Track(handlerTask);
                }
                catch (HttpListenerException) when (ct.IsCancellationRequested) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- listener-loop boundary: one connection that cannot be accepted must not end the loop, or the server would report Running while answering nobody; logged unless the server is stopping
                {
                    if (ct.IsCancellationRequested) break;
                    var delay = backoff.Failed();
                    Core.DebugLog.WriteLine(
                        $"Listener error (port {_port}, {backoff.Failures} in a row, next try in {delay.TotalMilliseconds:0} ms): {ex.Message}", "ERROR", 0);
                    if (!await Core.AcceptBackoff.WaitAsync(delay, ct).ConfigureAwait(false)) break;
                }
            }
        }

        /// <summary>
        /// Handle an incoming HTTP request (Streamable HTTP transport)
        /// </summary>
        private async Task HandleRequestAsync(HttpListenerContext context, CancellationToken ct)
        {
            var request = context.Request;
            var response = context.Response;

            // Several servers can run at once and the tool classes hold no server reference, so the
            // request itself carries which server's counters a status reports.
            using var serving = Core.SolverState.Shared.ServeRequest(CurrentStatusInputs);

            try
            {
                var path = request.Url?.AbsolutePath ?? "/";
                Core.DebugLog.WriteLine($"{request.HttpMethod} {path} from {request.RemoteEndPoint}", "INFO", 1);

                // Security: Validate Origin header (DNS rebinding protection)
                var validatedOrigin = ValidateOrigin(request, response, out bool isValid);
                if (!isValid)
                    return;

                // CORS preflight
                if (request.HttpMethod == "OPTIONS")
                {
                    HandleCorsPreFlight(response, validatedOrigin);
                    return;
                }

                // Streamable HTTP endpoint (MCP 2025-06-18)
                if (path == "/mcp")
                {
                    if (request.HttpMethod == "POST")
                    {
                        await HandleMcpPostAsync(context, validatedOrigin);
                    }
                    else
                    {
                        // GET and DELETE return 405 in stateless mode
                        response.StatusCode = 405;
                        response.Close();
                    }
                    return;
                }

                // Health check endpoint (keep for debugging)
                if (path == "/" || path == "/health")
                {
                    await HandleHealthCheckAsync(response);
                    return;
                }

                response.StatusCode = 404;
                response.Close();
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- request boundary: a fault while handling one request must answer that client with 500 and be logged, not vanish as an unobserved task exception and leave the client waiting
            {
                Core.DebugLog.WriteLine($"Request error (port {_port}): {ex.Message}", "ERROR", 0);
                Core.DebugLog.WriteLine($"Request error detail (port {_port}): {ex}", "ERROR", 1);
                try
                {
                    response.StatusCode = 500;
                    response.Close();
                }
                catch (Exception closeEx) when (closeEx is HttpListenerException || closeEx is IOException || closeEx is InvalidOperationException)
                {
                    // The client has gone, or the response was already sent or closed (an
                    // ObjectDisposedException is an InvalidOperationException). Nobody is left to tell.
                    Core.DebugLog.WriteLine($"Failed to close error response (port {_port}): {closeEx.Message}", "WARN", 1);
                    // Still release the connection; a no-op when the response is already closed.
                    response.Abort();
                }
            }
        }

        /// <summary>
        /// Validate Origin header to prevent DNS rebinding attacks.
        /// Returns the validated origin (or null if no origin header present).
        /// </summary>
        private string ValidateOrigin(HttpListenerRequest request, HttpListenerResponse response, out bool isValid)
        {
            isValid = true;
            var origin = request.Headers["Origin"];
            if (!string.IsNullOrEmpty(origin))
            {
                try
                {
                    var originUri = new Uri(origin);
                    if (originUri.Host != "127.0.0.1" && originUri.Host != "localhost")
                    {
                        Core.DebugLog.WriteLine($"Rejected request from non-localhost origin (port {_port}): {origin}", "WARN", 1);
                        response.StatusCode = 403;
                        response.Close();
                        isValid = false;
                        return null;
                    }
                    return origin; // Return the validated origin for CORS header
                }
                catch (UriFormatException)
                {
                    Core.DebugLog.WriteLine($"Rejected request with malformed origin (port {_port}): {origin}", "WARN", 1);
                    response.StatusCode = 403;
                    response.Close();
                    isValid = false;
                    return null;
                }
            }
            return null; // No origin header present
        }

        /// <summary>
        /// Handle CORS preflight requests
        /// </summary>
        private void HandleCorsPreFlight(HttpListenerResponse response, string origin)
        {
            // Echo back the validated origin, or use wildcard if no origin header
            response.Headers.Add("Access-Control-Allow-Origin", origin ?? "*");
            response.Headers.Add("Access-Control-Allow-Methods", "POST, OPTIONS");
            response.Headers.Add("Access-Control-Allow-Headers", "Content-Type, Accept");
            response.Headers.Add("Access-Control-Max-Age", "86400");
            response.StatusCode = 204;
            response.Close();
        }

        /// <summary>
        /// Handle health check requests.
        ///
        /// <para>Answers entirely from cached state. It previously read
        /// <c>Instances.ActiveCanvas?.Document</c> directly on this HTTP worker thread — a
        /// Grasshopper read off the UI thread, and one that returns nothing useful precisely when
        /// the host is wedged. The document identity now comes from the UI-thread heartbeat, which
        /// is both thread-correct and the only way this endpoint can keep answering while the UI
        /// thread is blocked.</para>
        /// </summary>
        private async Task HandleHealthCheckAsync(HttpListenerResponse response)
        {
            response.StatusCode = 200;
            response.ContentType = "application/json";

            var status = Core.SolverState.Shared.Derive(CurrentStatusInputs());

            var health = new Newtonsoft.Json.Linq.JObject
            {
                // "ok" means the HTTP endpoint answered. Whether the HOST is healthy is the
                // three-layer block below — conflating the two is what made a wedged Rhino
                // indistinguishable from a healthy one.
                ["status"] = "ok",
                ["server"] = "Cordyceps MCP",
                ["transport"] = "streamable-http",
                ["toolCount"] = _tools.Count,
                ["commandCount"] = status.CommandCount,
                ["uptimeSeconds"] = status.UptimeSeconds,
                ["activeDocument"] = status.DocumentName,
                ["host"] = Core.StatusEnvelope.ToFullJson(status),
            };

            var bytes = Encoding.UTF8.GetBytes(health.ToString(Newtonsoft.Json.Formatting.None));
            await response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            response.Close();
        }

        /// <summary>
        /// Handle POST /mcp requests (Streamable HTTP transport).
        ///
        /// <para>400 means the client's message was malformed, and only that. Any other fault leaves
        /// this method with the response still open, so <see cref="HandleRequestAsync"/> can log it
        /// and answer 500. That is why each path here closes the response itself: closing it in a
        /// finally would send the fault as an empty success.</para>
        /// </summary>
        private async Task HandleMcpPostAsync(HttpListenerContext context, string origin)
        {
            var request = context.Request;
            var response = context.Response;

            // Validate Accept header - require application/json (SSE optional since we're
            // stateless). Wildcards ("*/*", "application/*") accept JSON too.
            var accept = request.Headers["Accept"] ?? "";
            if (!accept.Contains("application/json") && !accept.Contains("*/*") && !accept.Contains("application/*"))
            {
                Core.DebugLog.WriteLine($"Invalid Accept header (port {_port}; must include application/json): {accept}", "WARN", 1);
                response.StatusCode = 406; // Not Acceptable
                response.Close();
                return;
            }

            // Add CORS header for actual requests (echo validated origin)
            response.Headers.Add("Access-Control-Allow-Origin", origin ?? "*");

            // Check request body size limit (10MB) to prevent memory exhaustion.
            // ContentLength64 < 0 means no Content-Length header (e.g. chunked transfer),
            // which would bypass the cap entirely — require a declared length (411).
            const long MAX_BODY_SIZE = 10 * 1024 * 1024;
            if (request.ContentLength64 < 0)
            {
                Core.DebugLog.WriteLine($"Request without Content-Length (chunked?) rejected (port {_port}): body size cap cannot be enforced", "WARN", 1);
                response.StatusCode = 411; // Length Required
                response.Close();
                return;
            }
            if (request.ContentLength64 > MAX_BODY_SIZE)
            {
                Core.DebugLog.WriteLine($"Request body too large (port {_port}): {request.ContentLength64} bytes (max {MAX_BODY_SIZE})", "WARN", 1);
                response.StatusCode = 413; // Payload Too Large
                response.Close();
                return;
            }

            string json;
            using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
                json = await reader.ReadToEndAsync();

            Core.DebugLog.WriteLine($"Received: {json.Substring(0, Math.Min(LOG_TRUNCATE_LENGTH, json.Length))}...", "INFO", 1);

            // Everything the client could have got wrong is read here, before dispatch (host-free,
            // unit-tested in Core.JsonRpcRequest): notifications are ABSENT-id only ("id": null
            // still gets a response), and the id is taken BEFORE dispatch so a malformed id can
            // never destroy the response after the tool's side effects ran.
            if (!Core.JsonRpcRequest.TryParse(json, out var rpc, out var malformed))
            {
                Core.DebugLog.WriteLine($"Malformed request (port {_port}): {malformed}", "ERROR", 0);
                response.StatusCode = 400; // Bad Request
                response.Close();
                return;
            }
            using var parsed = rpc; // Params reads from the parsed document: keep it through dispatch
            var method = rpc.Method;

            object result = null;
            string errorMessage = null;
            int errorCode = 0;

            try
            {
                result = await DispatchMethodAsync(method, rpc.Params);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- dispatch boundary: whatever a protocol method throws (unknown method or tool, missing params, an internal fault) must reach the client as a JSON-RPC error carrying its request id, which an HTTP status alone would lose
            {
                Core.DebugLog.WriteLine($"JSON-RPC method '{method}' failed (port {_port}): {ex}", "WARN", 1);
                errorMessage = ex.Message;
                errorCode = -32603;
            }

            // Notifications return 202 Accepted with empty body (per MCP Streamable HTTP spec)
            if (rpc.IsNotification)
            {
                Core.DebugLog.WriteLine($"Notification '{method}' processed", "INFO", 1);
                response.StatusCode = 202;  // Accepted
                response.Close();
                return;
            }

            // Envelope construction + serialization live in Core.JsonRpcEnvelope
            // (host-free, unit-tested): lossless id echo, "id": null survival under
            // WhenWritingNull, error-vs-result shape.
            var responseObj = Core.JsonRpcEnvelope.Build(rpc.Id, result, errorMessage, errorCode);
            var responseJson = Core.JsonRpcEnvelope.Serialize(responseObj);

            Core.DebugLog.WriteLine($"Responding: {responseJson.Substring(0, Math.Min(LOG_TRUNCATE_LENGTH, responseJson.Length))}...", "INFO", 1);

            // Send response via HTTP
            response.ContentType = "application/json";
            response.StatusCode = 200;
            var bytes = Encoding.UTF8.GetBytes(responseJson);
            await response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            await response.OutputStream.FlushAsync();
            response.Close();
        }

        /// <summary>
        /// Dispatch a JSON-RPC method
        /// </summary>
        private async Task<object> DispatchMethodAsync(string method, JsonElement paramsEl)
        {
            switch (method)
            {
                case "initialize":
                    return HandleInitialize();
                case "initialized":
                case "notifications/initialized":
                    return new { };
                case "tools/list":
                    return HandleToolsList();
                case "tools/call":
                    return await HandleToolCallAsync(paramsEl);
                case "resources/list":
                    return HandleResourcesList();
                case "resources/read":
                    return HandleResourcesRead(paramsEl);
                case "prompts/list":
                    return HandlePromptsList();
                case "prompts/get":
                    return HandlePromptsGet(paramsEl);
                case "ping":
                    return new { };
                default:
                    throw new Exception($"Unknown method: {method}");
            }
        }

        private object HandleInitialize()
        {
            // Informational, not assembly, version: the assembly version drops the pre-release tag,
            // so every 1.5.0 pre-release reports an identical 1.5.0.0 and a tester cannot confirm
            // which build they are on — the thing pre-releases exist to let them do.
            var assembly = Assembly.GetExecutingAssembly();
            var informational = assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var version = BuildVersion.Describe(informational, assembly.GetName().Version);
            return new
            {
                protocolVersion = "2025-06-18",
                capabilities = new
                {
                    tools = new { },
                    resources = new { subscribe = false, listChanged = false },
                    prompts = new { listChanged = false }
                },
                serverInfo = new { name = "Cordyceps", version },
                instructions = GetServerInstructions()
            };
        }

        private string GetServerInstructions()
        {
            return @"Cordyceps: MCP control of Grasshopper (parametric 3D design).

READ FIRST: gh://docs/getting-started (use resources/read)
ORIENT FIRST on an existing definition: gh_canvas(action='outline') - groups, data flow, controls,
counts and problems in one call; then group='NAME' or id='NAME' for detail (gh://docs/canvas-outline)
HOW TO WORK: gh://docs/best-practices - look, plan, change, verify, recover, stop: the call for each step and what to read in its reply

UNIFIED TOOLS (use action='help' for details):
- gh_canvas: batch (add, set, connect, move and group_create steps checked together, then done as one undo step or not at all; best for building several objects), add, delete, move, rename, find, search, list, outline, info, bounds, validate, constant, bake, zoom, view, get, set, config, preview, enable, group_create, group_delete, group_add, group_remove, group_list, group_rename, group_color, group_move, zoomable, modifier
- gh_wire: connect, disconnect, list, clear, validate
- gh_document: info (solverEnabled, solutionsLocked), target (pin your work to one document), save, clear, solver, recompute (waits up to timeout=1-300s, default 30, and reports solve.state: completed | aborted | over_budget | not_started | solver_disabled | solutions_locked | not_watched | document_closed; rejected while a solution is running), sweep, undo, redo (not callable by agents: a human uses Ctrl+Z; you use snapshot/revert), snapshot, revert, snapshots, snapshot_delete (a snapshot belongs to the document it was taken of: revert and snapshot_delete use only the focused document's; max 20 kept across documents, oldest evicted), capture_canvas, capture_viewport, capture_region, capture_views
- gh_script: get, set, configure, info (set/configure rebuild the component whenever they changed its source OR its ports, and every response reports rebuilt/verified — or names why neither happened; runScriptWarning = C# code that only defines RunScript and so runs nothing; gh_canvas zoomable on a script component rebuilds and reports the same way; compile errors surface on the component — check gh_inspect(action='status') after writing code)
- gh_inspect: connection, status, outputs, trace, disconnected, geometry, log, tree (a data tree's shape without its data), reports, categories, docs
- rhino_scene: objects, select, deselect, set_layer, set_name, layers, layer_create, layer_set, layer_delete, hide, show, delete, set_color, bbox, place_image, script
- rhino_render: display, camera, zoom, modes, render, settings, ground, sun, skylight, view_save, view_load, view_list, view_delete, light_add, light_list, light_set, light_delete, material_list, material_library, material_instantiate, material_create, material_texture, material_apply, material_delete, env_list, env_current, env_set, env_create, env_delete

STATUS BLOCK: every tool response carries a compact ""status"" object — {document, ui, solving}, plus
solving_since / modal_inferred / solving_document / hint when something is off. ""document"" is the
.gh file the call acted on; check it, because tools follow whichever canvas tab the human focused.
To be refused instead of following, pin the document: gh_document(action='target') lists the open
ones, id='<document id>' pins one, id='none' clears. A refusal says how to proceed.
Every client shares the pin: if you did not set it, ask the human before moving or clearing it.
""solving_document"" appears only when a DIFFERENT open definition is the one holding the solver.

BUSY IS NOT DEAD. If a call is slow or silent, call gh_inspect(action='connection') — it answers from
cached state and never touches the document, so it replies even when everything else is stuck:
- ui='blocked' + solving=true  -> Grasshopper is mid-solve. WAIT and retry; heavy solves take minutes.
- modal_inferred=true          -> a modal dialog is open in Rhino. Only a HUMAN can clear it. Stop
                                  retrying and tell the user what to dismiss.
- ui='blocked', solving=false, no modal_inferred -> a Cordyceps call holds the UI thread; wait. Past
                                  a minute the hint says a dialog may be open: modal_inferred cannot
                                  see one while Cordyceps holds the thread, so ask a human to check.
- ui='responsive' + solving=true -> a solve is running and has held the UI thread under 5 s. A busy
                                  refusal (recompute, sweep) is expected: poll connection until
                                  solving is false. Reads (outline, tree, status) sent now wait up to
                                  30 s for the solve, then give the busy reply they give at once later.
- ui='responsive', solving=false -> the host is fine; treat any error as a real tool error.
No call waits more than 30 s for Rhino to start it. Then it fails with an error starting
'Rhino did not start this call within 30 s', having done nothing, so it is safe to repeat. The
error says why: solving (poll connection, then call again), another Cordyceps operation (wait), a
dialog (ask a human), or Rhino did not run the request (call again). solve.unread means the solve
ran but its errors and warnings were not counted: read status, do not solve again.

Key points:
- Disable solver: gh_document(action='solver', enabled=false). recompute, solver enabled=true and revert solve and wait (timeout=1-300s, default 30), then report solve: {state, elapsedMs, solveMs, errors, warnings, remedy}; success is true only when solve.state is completed. clear only schedules its solve (solve.state='scheduled') and returns before it runs: recompute before reading results after a clear
- solve.state: aborted = a human pressed Escape (ask before recomputing again); over_budget = the solve is STILL RUNNING and cannot be cancelled (poll gh_inspect(action='connection') until solving is false); not_started = the scheduled solve never ran (check connection/status, retry); solver_disabled = this document's solver is off (solver enabled=true fixes it); solutions_locked = Grasshopper's global solver lock is on, which only a human can clear. solve.remedy says the same in each reply
- Try several values of one control: gh_document(action='sweep', control='Width', values='[2,4,8]', read='[""Area""]') sets, solves and reads each, then puts the control back (check restore.state; it is no undo step, so Ctrl+Z cannot). Refused, naming the objects, when scripts, clusters, plugins or file writers are downstream, unless allowSideEffects=true; also when a Data Dam or Data Recorder would hold back old data
- Undo: every call that changes the Grasshopper canvas is one Grasshopper undo step a human can Ctrl+Z, named in the reply's undo field ('Cordyceps: <tool> <action>'; absent when nothing changed). A call that fails partway rolls back: success=false, rolledBack=true, canvas unchanged (rolledBack=false with rollbackFailures: check the canvas). A success with a warning was made, but a step after it failed: check info, then recompute. To restore state yourself, snapshot before and revert
- Argument names are exact (case-sensitive). An argument that is not a parameter of the tool is an error that names it, suggests the closest parameter, and lists the valid ones - the call is not run
- code unused_argument: the call gave an argument that would have done nothing: the action does not take it, or another argument (or the kind of object) rules it out. Nothing was run; unused names each one, and error says what can change in one sentence per form of the refusal. Do not simply resend without it: that loses what you meant when the name is misspelt or two arguments conflict. 'has no argument Y. It takes ...': do any hint it adds first; correct Y if it misspells one it takes; otherwise drop it (if you meant it for another action, make that call once this one has succeeded). 'Y is not used when Z is given': send only the one you meant (one more object goes into Z's list). 'Y is not used when Z=...': to keep what Y does, send Z with a value that uses it (help's conditions list them; never just leave Z out); otherwise drop Y. 'Y is not used unless Z=...' or 'Y is not used without Z': send Z as named, or drop Y. 'Y is another name for Z': send one. Any other sentence says what to do. An argument left at its documented default, null or empty text counts as not given. action='help' lists each action's required, optional and conditions; gh://docs/best-practices has the full steps
- Names are exact, never guessed. Component types (gh_canvas add type=, gh_inspect docs,
  gh://component/{name}): exact name (case ignored), Category/Name, Category/Subcategory/Name,
  Name (Category), or GUID; a few exact shorthands (python, c#, slider, plane, filter, pt, crv, ln...;
  pt/crv/ln/circ/rect create the parameter). type='Python 3 Script' (and python) creates the dedicated
  Python 3 component, which runs a plain body with no '#!' line.
  A name shared by a component and a parameter (Circle, Line) is ambiguous: write Curve/Circle. An
  ambiguous or unknown name creates nothing; the error lists matches or suggestions, each with a
  'use' spelling to pass back. Partial matching exists only in gh_canvas(action='search')
- Names for canvas objects (id, ids, sourceId, targetId, moves, connections): a GUID, an 8+ hex GUID
  prefix, or a unique nickname (exact, case-sensitive; default nicknames like Circle count, except
  that delete, group_delete and gh_wire disconnect/clear refuse a default nickname or the group name
  'Group', and so does a call that removes an existing port and its wires: gh_canvas zoomable
  remove or a shrinking set_count, gh_script set/configure dropping or renaming a port. Pass the id
  the error prints). Group actions (group_*, group=) take a group's exact name
  or id; a group name is not an object id. A name that fits two things acts on nothing and the
  error lists their ids; outline prints a usable name for every object
- Rhino names (rhino_scene, rhino_render, gh_canvas bake layer=): a layer is a full path 'Parent::Child' or a
  short name only one layer has; a material or environment is its id or a name only one has; case
  ignored. A name several share is refused, listing each (full paths; name and id), and nothing
  changed: pass one back. A number is never a material index. These refusals have no code
- A refused object name replies code (ambiguous_name, unknown_object, default_nickname, uncertain_nickname, wrong_kind, id_required) and candidates [{id, nickname, type}]: pass one's id. In a list, look on each failed entry, or in unresolved
- code pin_mismatch: work is pinned to a Grasshopper document that is not the focused one, or that cannot be told from another open one. The call did nothing and answers the same until the focus or the pin changes, so do not retry it: do what error says. code no_document: no Grasshopper document or canvas is open; ask the human to open one
- A call that removes something also refuses a nickname while another object's nickname cannot be read (code uncertain_nickname): pass the id
- Param specs (param/sourceParam/targetParam) on a COMPONENT: a 0-based index, or the port's exact
  name or nickname (case is ignored only when that leaves one match). A partial or ambiguous name
  is refused with suggestions and the side's port list. sourceParam is always an output,
  targetParam always an input. An index that does not exist is refused and the error names the
  valid range — it is never rescued as a name match, so add the port first (gh_canvas
  action='zoomable') rather than re-asking. A free-floating parameter object has no ports of its
  own, so it IS the target: omit the spec (except in gh_wire disconnect, which needs both), or give
  0 or its own name or nickname; gh_wire, gh_canvas modifier and gh_inspect tree refuse any other
- gh_wire connect refuses a wire that would make an object depend on itself, naming the loop. For a feedback
  component that needs one, connect again with allowLoop=true: the wire is made and the reply's loop names
  it; Grasshopper then reports 'Recursive data stream found' (on a component) or 'Cyclical data stream detected'
  (on a parameter) in it unless a component in the loop is built for one
- bake tries every item and lists the ones it did not bake in skipped ({output, index, type, reason});
  success=false only when it baked none. A layer path no layer has is created, one layer per missing
  'Parent::Child' segment, and only when the outputs hold geometry; layers it made that received nothing are removed
- Spacing: 150px horizontal, 70px vertical
- Annotate with labeled groups (group_create with name/color), panels, or scribbles — do NOT rename components while building; renamed components are hard to find on the canvas and it is not the Grasshopper convention. Track components by the returned id
- CRITICAL: Inside a cluster editor, NEVER advise the user to press F5 or use Grasshopper's native recompute. It will destroy cluster inputs. Use gh_document(action='recompute') instead — it is cluster-safe.

VERIFY PERIODICALLY: After completing a section of work, run gh_inspect(action='status')
to catch errors in components you didn't directly modify. Changes can break downstream components.
status and outline's problems read the same objects (components and parameter objects such as sliders and panels) with the same rule; outline caps its list at 10, status lists them all.

Resources: gh://docs/getting-started, gh://docs/canvas-outline, gh://docs/data-trees, gh://docs/common-errors, gh://component/{name}, gh://patterns/*
";
        }

        private object HandleToolsList()
        {
            var tools = _tools.Select(t => new
            {
                name = t.Name,
                description = t.Description,
                inputSchema = new
                {
                    type = "object",
                    properties = t.Parameters.ToDictionary(
                        p => p.Name,
                        p => new { type = p.Type, description = p.Description }
                    ),
                    required = t.Parameters.Where(p => p.IsRequired).Select(p => p.Name).ToArray()
                }
            }).ToList();

            return new { tools };
        }

        private async Task<object> HandleToolCallAsync(JsonElement paramsEl)
        {
            var name = paramsEl.GetProperty("name").GetString();
            var arguments = paramsEl.TryGetProperty("arguments", out var a) ? a : default;

            // Capture the context once. Stop() releases _context during teardown; a handler still
            // in flight then would otherwise hand a null context to the tool and NRE. Capturing a
            // local (the field read is atomic) and guarding it turns that race into a clean,
            // structured "shutting down" result.
            var ctx = _context;
            if (ctx == null)
            {
                var shuttingDown = Core.McpResultFormatter.FormatExceptionResult(
                    new InvalidOperationException("MCP server is shutting down; the request was not processed."));
                return new
                {
                    content = new[] { new { type = "text", text = WithStatus(shuttingDown) } },
                    isError = true
                };
            }

            RecordCommand(name);

            // Unknown tool stays a protocol error (the client addressed a tool that doesn't
            // exist); everything past this point concerns a KNOWN tool, so failures become
            // structured {success:false} tool results instead.
            var tool = _tools.FirstOrDefault(t => t.Name == name);
            if (tool == null)
                throw new Exception($"Unknown tool: {name}");

            object result;
            try
            {
                // Create tool instance (all tool classes take GrasshopperContext)
                var instance = Activator.CreateInstance(tool.DeclaringType, ctx);

                // Validate and bind arguments: rejects unknown names / non-object arguments
                // before the tool method runs (see Core.ToolArgumentBinder).
                var args = Core.ToolArgumentBinder.Bind(tool.Method, arguments);

                // Invoke the tool method
                result = tool.Method.Invoke(instance, args);

                // Handle async methods
                if (result is Task task)
                {
                    await task;
                    var resultProperty = task.GetType().GetProperty("Result");
                    result = resultProperty?.GetValue(task);
                }
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- tool-invocation boundary: any failure for a KNOWN tool (construction, argument coercion, missing required param, tool body) must become a structured {success:false} result, not a JSON-RPC protocol error (project error-handling contract)
            {
                // Log the full exception (type + stack) operator-side for root-causing; the client
                // payload stays message-only via FormatExceptionResult.
                Core.DebugLog.WriteLine($"Tool '{name}' threw (port {_port}): {ex}", "ERROR", 0);
                var errorText = Core.McpResultFormatter.FormatExceptionResult(ex);
                return new
                {
                    // A failure is exactly when the caller most needs to know whether the host was
                    // busy, wedged, or fine — so the status block rides on errors too.
                    content = new[] { new { type = "text", text = WithStatus(errorText) } },
                    isError = true
                };
            }

            // Format as MCP tool result. isError reflects the tool's own success flag
            // (see Core.McpResultFormatter) so clients see a failed tool result as an error.
            // Status is folded in FIRST so isError is computed from the payload the caller
            // actually receives.
            var resultText = WithStatus(result?.ToString() ?? "");
            return new
            {
                content = new[] { new { type = "text", text = resultText } },
                isError = Core.McpResultFormatter.IsErrorResult(resultText)
            };
        }

        /// <summary>
        /// The single choke point where every tool result gains its compact status block. Doing it
        /// here rather than in each tool is what makes the block always-on: 19 tool files cannot
        /// drift out of sync with one they never mention.
        ///
        /// <para>Never throws and never blocks. It reads only cached liveness state — no marshaling
        /// to the UI thread, no document lock — and any failure returns the original result
        /// untouched, because a diagnostic that can break a tool result is worse than no
        /// diagnostic.</para>
        /// </summary>
        private string WithStatus(string resultText)
        {
            try
            {
                return Core.StatusEnvelope.InjectCompact(resultText, Core.SolverState.Shared.Derive());
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- the status block is advisory: whatever goes wrong deriving or injecting it, the caller must still receive the tool's own result
            {
                Core.DebugLog.WriteLine($"Status injection failed (port {_port}): {ex.Message}", "WARN", 1);
                return resultText;
            }
        }

        /// <summary>
        /// This server's own counters for the Cordyceps layer of the status block. Reads volatile
        /// fields only — it is invoked on HTTP worker threads while answering, so it must stay
        /// allocation-cheap and lock-free.
        /// </summary>
        private Core.StatusInputs CurrentStatusInputs()
        {
            var running = _state == Core.ServerState.Running;
            return new Core.StatusInputs
            {
                ServerListening = running,
                Port = _port,
                InFlightRequests = _inFlight.Count,
                UptimeSeconds = running ? (int)(DateTime.UtcNow - _startTime).TotalSeconds : 0,
                CommandCount = CommandCount,
            };
        }

        /// <summary>
        /// Handle resources/list request
        /// </summary>
        private object HandleResourcesList()
        {
            var resources = ResourceRegistry.Instance.ListResources();
            return new { resources };
        }

        /// <summary>
        /// Handle resources/read request
        /// </summary>
        private object HandleResourcesRead(JsonElement paramsEl)
        {
            var uri = paramsEl.TryGetProperty("uri", out var u) ? u.GetString() : null;

            if (string.IsNullOrEmpty(uri))
            {
                throw new Exception("Resource URI is required");
            }

            var content = ResourceRegistry.Instance.ReadResource(uri);

            if (content == null)
            {
                throw new Exception($"Resource not found: {uri}");
            }

            return new
            {
                contents = new[]
                {
                    new
                    {
                        uri = content.Uri,
                        mimeType = content.MimeType,
                        text = content.Text
                    }
                }
            };
        }

        /// <summary>
        /// Handle prompts/list request
        /// </summary>
        private object HandlePromptsList()
        {
            var prompts = PromptRegistry.Instance.ListPrompts();
            return new { prompts };
        }

        /// <summary>
        /// Handle prompts/get request
        /// </summary>
        private object HandlePromptsGet(JsonElement paramsEl)
        {
            var name = paramsEl.TryGetProperty("name", out var n) ? n.GetString() : null;

            if (string.IsNullOrEmpty(name))
            {
                throw new Exception("Prompt name is required");
            }

            // Extract arguments if provided
            var arguments = new Dictionary<string, string>();
            if (paramsEl.TryGetProperty("arguments", out var argsEl) && argsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in argsEl.EnumerateObject())
                {
                    arguments[prop.Name] = prop.Value.GetString() ?? "";
                }
            }

            var prompt = PromptRegistry.Instance.GetPrompt(name, arguments);

            if (prompt == null)
            {
                throw new Exception($"Prompt not found: {name}");
            }

            return new
            {
                description = prompt.Description,
                messages = new[]
                {
                    new
                    {
                        role = "user",
                        content = new
                        {
                            type = "text",
                            text = prompt.Content
                        }
                    }
                }
            };
        }

        /// <summary>
        /// Record that a command was executed. Runs on the request thread before the tool does, so
        /// it must not wait for the UI thread: the counters are lock-free, and the component's
        /// repaint is only requested (<see cref="CordycepsComponent.RefreshComponent"/> returns at
        /// once, and a repaint may be merged with another or dropped). Anything here that waited
        /// would hold every call, the connection probe included, until a running solve ends.
        /// </summary>
        public void RecordCommand(string commandType)
        {
            _commandStats.Record($"{commandType} @ {DateTime.Now:HH:mm:ss}");
            CordycepsComponent.RefreshComponent();
        }

        // Helper classes

        private class ToolInfo
        {
            public string Name { get; set; }
            public string Description { get; set; }
            public Type DeclaringType { get; set; }
            public MethodInfo Method { get; set; }
            public List<ToolParameter> Parameters { get; set; }
        }

        private class ToolParameter
        {
            public string Name { get; set; }
            public string Description { get; set; }
            public string Type { get; set; }
            public bool IsRequired { get; set; }
        }

        #region IDisposable

        /// <summary>
        /// Dispose resources used by the MCP server
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Dispose implementation
        /// </summary>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;

            // Before Stop(), so there is no moment at which the server is stopped and startable.
            _disposed = true;

            if (disposing)
            {
                Stop();
            }
        }

        #endregion
    }

    // Attributes for tool discovery (matching the MCP SDK pattern)

    /// <summary>
    /// Marks a class as containing MCP server tools
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public class McpServerToolTypeAttribute : Attribute { }

    /// <summary>
    /// Marks a method as an MCP server tool
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public class McpServerToolAttribute : Attribute { }
}
