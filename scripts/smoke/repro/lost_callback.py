#! python3
"""
Try to make Rhino lose a Cordyceps call's UI-thread callback (issue #185), and record what the
call does. Run it on a build before the bounded wait (1.5.0 or earlier) and on one after, with Grasshopper open, a Cordyceps component on the canvas and the server on port 26929:

    "/Applications/Rhino 8.app/Contents/Resources/bin/rhinocode" script scripts/smoke/repro/lost_callback.py

How it tries (read from RhinoCommon's InvokeHelper, identical in 8.0.23304 and 8.38): every
RhinoApp.InvokeOnUiThread call adds its callback to one static list and asks the native side to
run InvokeHelper.InvokeCallback, which takes the WHOLE list and runs it in one try. A callback
that throws ends that loop, and every callback taken with it is dropped, never run. So:

  t=0.0  thread H posts a callback that holds the UI thread for HOLD_S seconds (callbacks posted
         meanwhile pile up in the list);
  t=0.5  thread A posts a callback that raises;
  t=1.0  thread B sends a Cordyceps tool call (gh_document info), whose callback joins the list
         behind A's;
  t=HOLD the UI thread is free: the next InvokeCallback takes [A's, Cordyceps's], A's raises, and
         Cordyceps's callback is dropped.
  t=50   thread C sends a second tool call, to see whether the bridge recovered.

The script returns at once; the threads do the work, so it does not matter whether rhinocode
runs scripts on the UI thread. Output goes to OUT (Rhino swallows stdout), one JSON object per
line, plus "verdict" lines at about 70 s and 180 s.

Seen on macOS, Rhino 8.38, 2026-12-24: before the fix, call 1 had no answer after 150 s and call 2
failed after 120 s with "Document is busy"; after it, call 1 failed at 31 s with "Rhino took the
request off its queue without running it" and call 2 succeeded at once. The first run in a newly
started Rhino missed (the first tool call is slow to reach the queue): run it twice.

What each outcome looks like:
  * Before the fix, a lost callback: call 1 never answers (it is still waiting when the script
    gives up at CALL_TIMEOUT_S), and call 2 fails after 120 s with "Document is busy" (the lock
    is still held by call 1), or never answers either. From outside, `curl
    http://127.0.0.1:26929/health` still answers while a tool call does not. Only a Rhino restart
    clears it: restart Rhino after this run.
  * After the fix: call 1 answers at about 30 s with success=false and an error starting "Rhino
    did not start this call within 30 s: Rhino took the request off its queue without running it";
    call 2 succeeds at once.
  * The drop did not happen (the timing missed, or the callback landed in its own batch): call 1
    succeeds within a few seconds. The "batch" lines say whether A's callback ran and raised.
    Try again, or raise HOLD_S.
"""

import datetime
import json
import os
import tempfile
import threading
import time
import urllib.request

import System
import Rhino

PORT = 26929
OUT = os.path.join(tempfile.gettempdir(), "cordyceps-lost-callback-repro.jsonl")
HOLD_S = 3.0           # how long the UI thread is held; under the 5 s heartbeat staleness
CALL_TIMEOUT_S = 150   # longer than the old 120 s lock timeout, so a hang shows as a hang
SECOND_CALL_AT_S = 50  # after the new 30 s bound, before the old 120 s

_lock = threading.Lock()
_t0 = time.monotonic()


def log(event, **fields):
    fields["event"] = event
    fields["t"] = round(time.monotonic() - _t0, 3)
    fields["wall"] = datetime.datetime.now().isoformat(timespec="milliseconds")
    with _lock:
        with open(OUT, "a") as f:
            f.write(json.dumps(fields) + "\n")


def post(name, callback):
    """InvokeOnUiThread from this (background) thread. On macOS it returns once the main thread has
    processed the native request, which says nothing about whether this callback ran."""
    started = time.monotonic()
    try:
        Rhino.RhinoApp.InvokeOnUiThread(System.Action(callback))
        log("post_returned", who=name, waited_s=round(time.monotonic() - started, 3))
    except Exception as ex:  # report, never raise on a background thread
        log("post_failed", who=name, error=repr(ex))


def hold():
    log("batch", who="H", note="holding the UI thread", seconds=HOLD_S)
    time.sleep(HOLD_S)
    log("batch", who="H", note="released the UI thread")


def throw():
    log("batch", who="A", note="raising inside InvokeCallback; callbacks behind it are dropped")
    raise RuntimeError("deliberate failure to drop the callbacks queued behind this one")


def tool_call(label, name, arguments):
    body = json.dumps({
        "jsonrpc": "2.0", "id": label, "method": "tools/call",
        "params": {"name": name, "arguments": arguments},
    }).encode("utf-8")
    request = urllib.request.Request(
        "http://127.0.0.1:%d/mcp" % PORT, data=body, method="POST",
        headers={"Content-Type": "application/json", "Accept": "application/json, text/event-stream"})
    started = time.monotonic()
    log("call_sent", call=label, tool=name, arguments=arguments)
    try:
        with urllib.request.urlopen(request, timeout=CALL_TIMEOUT_S) as response:
            text = response.read().decode("utf-8")
        took = round(time.monotonic() - started, 3)
        result = json.loads(text).get("result", {})
        payload = (result.get("content") or [{}])[0].get("text", "")
        try:
            parsed = json.loads(payload)
        except ValueError:
            parsed = {"raw": payload[:500]}
        log("call_answered", call=label, took_s=took, isError=result.get("isError"),
            success=parsed.get("success"), error=parsed.get("error"), status=parsed.get("status"))
        return took, parsed
    except Exception as ex:
        took = round(time.monotonic() - started, 3)
        log("call_no_answer", call=label, took_s=took, error=repr(ex))
        return took, None


def health():
    try:
        with urllib.request.urlopen("http://127.0.0.1:%d/health" % PORT, timeout=5) as response:
            log("health", code=response.status, body=response.read().decode("utf-8")[:800])
    except Exception as ex:
        log("health_failed", error=repr(ex))


outcome = {}


def after(delay, fn, *args):
    def run():
        time.sleep(delay)
        fn(*args)
    t = threading.Thread(target=run, daemon=True)
    t.start()
    return t


def first_call():
    outcome["first"] = tool_call(1, "gh_document", {"action": "info"})


def second_call():
    outcome["second"] = tool_call(2, "gh_document", {"action": "info"})


def verdict():
    first = outcome.get("first")
    second = outcome.get("second")

    def describe(result):
        if result is None:
            return "still waiting"
        took, parsed = result
        if parsed is None:
            return "no answer after %.1f s" % took
        return "%s after %.1f s: %s" % ("succeeded" if parsed.get("success") else "failed", took,
                                         (parsed.get("error") or "")[:200])

    log("verdict", first_call=describe(first), second_call=describe(second))


with open(OUT, "w") as f:
    f.write("")
log("start", rhino=str(Rhino.RhinoApp.Version), out=OUT)
health()
after(0.0, post, "H", hold)
after(0.5, post, "A", throw)
after(1.0, first_call)
after(10.0, health)
after(35.0, health)
after(SECOND_CALL_AT_S, second_call)
after(SECOND_CALL_AT_S + 20, verdict)
after(SECOND_CALL_AT_S + 130, verdict)  # after the old 120 s lock timeout, for the build before the fix
log("script_returned")
