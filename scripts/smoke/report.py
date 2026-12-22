"""Turns check results into the JSON result and the text to paste into the queue."""

import vrf_map
from runner import FAIL, OBSERVED, PASS

SCHEMA = 1


def step_state(checks, rest):
    """What a step's checks add up to. Observations settle nothing on their own."""
    if not checks:
        return "by hand"
    states = {c["status"] for c in checks}
    if FAIL in states:
        return "failed"
    if states == {PASS}:
        return "passed, part by hand" if rest else "passed"
    if states <= {PASS, OBSERVED}:
        return "observed"
    return "open"


def entries(results, queue):
    """One record per pending queue entry the map knows."""
    out = []
    for number, title in queue.items():
        if number not in vrf_map.STEPS:
            continue
        steps = []
        for key, what, rest in vrf_map.STEPS[number]:
            covering = [r for r in results if f"{number}.{key}" in r["covers"]]
            steps.append({"step": key, "what": what, "state": step_state(covering, rest), "byHand": rest,
                          "checks": [r["check"] for r in covering]})
        out.append({"id": f"VRF-{number}", "title": title, "settled": all(s["state"] == "passed" for s in steps),
                    "steps": steps})
    return out


def build(facts, results, leftovers, started, queue=None):
    queue = vrf_map.pending() if queue is None else queue
    tally = {}
    for result in results:
        tally[result["status"]] = tally.get(result["status"], 0) + 1
    stopped = next((r["stopped"] for r in results if r.get("stopped")), None)
    return {"schema": SCHEMA, "tool": "cordyceps-smoke", "startedAt": started, **facts,
            "ok": not tally.get(FAIL) and not leftovers and not stopped, "stopped": stopped, "tally": tally,
            "checks": results, "vrf": entries(results, queue), "leftovers": leftovers,
            "unknownEntries": [f"VRF-{n}" for n in queue if n not in vrf_map.STEPS]}


def paste(report):
    """Text for the operator: failures first, then a block per entry with anything to say."""
    by_name = {c["check"]: c for c in report["checks"]}
    lines = [f"Smoke run {report['startedAt']} · {report.get('server')} · {report.get('platform')}",
             " · ".join(f"{n} {status}" for status, n in sorted(report["tally"].items()))]
    if report["stopped"]:
        lines.append(f"STOPPED EARLY: {report['stopped']}")
    for text in report["leftovers"]:
        lines.append(f"LEFT BEHIND: {text}")
    for one in report["checks"]:
        if one["status"] in (FAIL, OBSERVED):
            lines += ["", f"{one['status'].upper()} {one['check']} — {one['title']}"
                          + (f" ({', '.join(one['issues'])})" if one["issues"] else "")]
            lines += [f"  - {d}" for d in one["detail"]]
    settled = [e["id"] for e in report["vrf"] if e["settled"]]
    lines += ["", f"Every step passed: {', '.join(settled) or 'none'}"]
    for entry in report["vrf"]:
        lines += ["", f"### {entry['id']} — {entry['title']}",
                  f"**Smoke run {report['startedAt'][:10]}** ({report.get('server')}, {report.get('platform')}):"]
        for state in ("failed", "passed", "passed, part by hand", "observed", "open", "by hand"):
            for text in describe(state, [s for s in entry["steps"] if s["state"] == state], by_name):
                lines.append(f"- {text}")
    if report["unknownEntries"]:
        lines += ["", f"Not known to the harness: {', '.join(report['unknownEntries'])}"]
    return "\n".join(lines)


def describe(state, steps, by_name):
    if not steps:
        return []
    if state == "passed":
        return ["passed: " + ", ".join(s["step"] for s in steps)]
    if state == "failed":
        return [f"FAILED {s['step']} ({s['what']}): "
                + "; ".join(d for c in s["checks"] if by_name[c]["status"] == FAIL for d in by_name[c]["detail"][:3])
                for s in steps]
    if state == "open":
        return [f"not decided {s['step']} ({s['what']}): "
                + "; ".join(f"{c} {by_name[c]['status']}" for c in s["checks"] if by_name[c]["status"] != PASS) for s in steps]
    return [f"{state} — {s['step']} ({s['what']})" + (f": {s['byHand']}" if s["byHand"] else "") for s in steps]
