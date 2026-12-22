using System;
using System.Text.Json;

namespace Cordyceps.Core
{
    /// <summary>
    /// One JSON-RPC 2.0 request read from an HTTP body, or the reason the body is not one.
    ///
    /// <para>Everything that depends on what the client sent is read here, up front. The transport
    /// can then answer "your message is malformed" (HTTP 400) only when this fails, and treat every
    /// later failure as the server's own. Judging that from a caught exception does not work: the
    /// same exception types come from reading a bad message and from a bug on our side.</para>
    ///
    /// <para>Host-independent and unit-tested in <c>Cordyceps.Tests</c>, which links this file.
    /// <see cref="Params"/> reads from the parsed document, so keep the request undisposed until
    /// dispatch has finished. <see cref="Id"/> stays valid after disposal.</para>
    /// </summary>
    public sealed class JsonRpcRequest : IDisposable
    {
        private readonly JsonDocument _document;

        private JsonRpcRequest(JsonDocument document, string method, JsonElement parameters, JsonElement? id)
        {
            _document = document;
            Method = method;
            Params = parameters;
            Id = id;
        }

        /// <summary>
        /// The method name, or <c>null</c> when the request names none. A missing method is not
        /// malformed here: dispatch answers it as an unknown method, with the request's id.
        /// </summary>
        public string Method { get; }

        /// <summary>The params as sent, or an <see cref="JsonValueKind.Undefined"/> element when absent.</summary>
        public JsonElement Params { get; }

        /// <summary>The id to echo, or <c>null</c> for a notification. See <see cref="JsonRpcEnvelope.EchoId"/>.</summary>
        public JsonElement? Id { get; }

        /// <summary>True when the request has no id, so it gets no JSON-RPC response.</summary>
        public bool IsNotification => Id == null;

        /// <summary>
        /// Read <paramref name="json"/> as one request. False, with the reason in
        /// <paramref name="error"/>, when it is not JSON, is not a JSON object (a batch array
        /// included: this protocol version has no batches), or holds a method that is not text or an
        /// id that cannot be written back.
        /// </summary>
        public static bool TryParse(string json, out JsonRpcRequest request, out string error)
        {
            request = null;
            error = null;

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json ?? "");
            }
            catch (JsonException ex)
            {
                error = $"The request body is not valid JSON: {ex.Message}";
                return false;
            }

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = $"The request body must be one JSON-RPC request object, not {Describe(root.ValueKind)}.";
                document.Dispose();
                return false;
            }

            try
            {
                string method = null;
                if (root.TryGetProperty("method", out var m) && m.ValueKind != JsonValueKind.Null)
                {
                    if (m.ValueKind != JsonValueKind.String)
                    {
                        error = $"The request's method must be a string, not {Describe(m.ValueKind)}.";
                        document.Dispose();
                        return false;
                    }
                    method = m.GetString();
                }

                var parameters = root.TryGetProperty("params", out var p) ? p : default;
                var id = JsonRpcEnvelope.EchoId(root);

                // Prove now that the id can be written back. An unwritable one would otherwise fail
                // while the response is built, after a tool has already changed the document.
                if (id != null) JsonSerializer.Serialize(id.Value);

                request = new JsonRpcRequest(document, method, parameters, id);
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or JsonException)
            {
                // The parser accepts an escape that is not a whole character ("\ud800" alone), and
                // reading the text is what fails. The serializer wraps that failure in a JsonException.
                error = $"The request body holds text that cannot be read: {(ex.InnerException ?? ex).Message}";
                document.Dispose();
                return false;
            }
        }

        public void Dispose() => _document.Dispose();

        private static string Describe(JsonValueKind kind)
        {
            switch (kind)
            {
                case JsonValueKind.Array: return "an array";
                case JsonValueKind.Object: return "an object";
                case JsonValueKind.String: return "a string";
                case JsonValueKind.Number: return "a number";
                case JsonValueKind.True:
                case JsonValueKind.False: return "a boolean";
                default: return "null";
            }
        }
    }
}
