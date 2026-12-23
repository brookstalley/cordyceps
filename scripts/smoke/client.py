"""A minimal MCP client for a running Cordyceps bridge: stateless JSON-RPC over HTTP POST /mcp.

It keeps two failures apart, because the revert probe turns on the difference: a TransportError is
a reply that never arrived, and a Reply with success=false is the tool answering that it refused.
"""

import http.client
import itertools
import json
import socket
import time

LOOPBACK = ("127.0.0.1", "localhost")


class TransportError(Exception):
    """No complete reply arrived. `kind` is refused, reset, timeout, incomplete or http."""

    def __init__(self, kind, detail):
        super().__init__(f"{kind}: {detail}")
        self.kind = kind


class ProtocolError(Exception):
    """A JSON-RPC error object, or a body that is not the MCP shape."""


class Reply(dict):
    """A tool's JSON result. `is_error` is MCP's isError; `raw` is the text as received."""

    def __init__(self, data, is_error=False, raw=""):
        super().__init__(data)
        self.is_error = is_error
        self.raw = raw

    @property
    def ok(self):
        return self.get("success") is True

    @property
    def error(self):
        return self.get("error") or ""


def parse_tool_result(envelope):
    """The Reply inside a tools/call JSON-RPC envelope (see McpServer.HandleToolCallAsync)."""
    if envelope.get("error"):
        raise ProtocolError(envelope["error"].get("message") or json.dumps(envelope["error"]))
    try:
        result = envelope["result"]
        text = result["content"][0]["text"]
    except (KeyError, IndexError, TypeError) as ex:
        raise ProtocolError(f"not a tool result: {json.dumps(envelope)[:300]}") from ex
    try:
        data = json.loads(text)
    except ValueError:
        data = None
    if not isinstance(data, dict):
        data = {"text": text}  # action='help' and other plain-text replies
    return Reply(data, bool(result.get("isError")), text)


class Client:
    def __init__(self, port, host="127.0.0.1", timeout=150):
        if host not in LOOPBACK:
            raise ValueError("the bridge listens on loopback only")
        self.host, self.port, self.timeout = host, port, timeout
        self._ids = itertools.count(1)

    def _http(self, method, path, body=None, headers=None, timeout=None):
        conn = http.client.HTTPConnection(self.host, self.port, timeout=timeout or self.timeout)
        try:
            conn.request(method, path, body, headers or {})
            response = conn.getresponse()
            data = response.read()
        except ConnectionRefusedError as ex:
            raise TransportError("refused", ex) from ex
        except socket.timeout as ex:  # TimeoutError itself only from Python 3.10
            raise TransportError("timeout", ex) from ex
        except http.client.IncompleteRead as ex:
            raise TransportError("incomplete", ex) from ex
        except (OSError, http.client.HTTPException) as ex:
            raise TransportError("reset", f"{type(ex).__name__}: {ex}") from ex
        finally:
            conn.close()
        if response.status != 200:
            raise TransportError("http", f"status {response.status}")
        if not data:
            raise TransportError("incomplete", "status 200 with an empty body")
        try:
            return json.loads(data)
        except ValueError as ex:
            raise TransportError("incomplete", f"the body is not JSON: {data[:120]!r}") from ex

    def rpc(self, method, params=None, rpc_id=None, accept="application/json", http_timeout=None):
        """One JSON-RPC request; returns the whole envelope."""
        message = {"jsonrpc": "2.0", "id": next(self._ids) if rpc_id is None else rpc_id, "method": method}
        if params is not None:
            message["params"] = params
        headers = {"Content-Type": "application/json", "Accept": accept}
        return self._http("POST", "/mcp", json.dumps(message).encode(), headers, http_timeout)

    def call(self, tool, action=None, http_timeout=None, **arguments):
        """tools/call. None arguments are left out; lists and dicts go as JSON text, which is how
        every Cordyceps parameter that takes structure is declared."""
        args = {} if action is None else {"action": action}
        for key, value in arguments.items():
            if value is not None:
                args[key] = json.dumps(value) if isinstance(value, (list, dict)) else value
        return parse_tool_result(self.rpc("tools/call", {"name": tool, "arguments": args}, http_timeout=http_timeout))

    def health(self, timeout=5):
        return self._http("GET", "/health", timeout=timeout)

    def wait_until_up(self, seconds):
        """Seconds until /health answered, or None if it did not within the budget."""
        start = time.monotonic()
        while time.monotonic() - start < seconds:
            try:
                self.health(timeout=2)
                return time.monotonic() - start
            except TransportError:
                time.sleep(0.1)
        return None
