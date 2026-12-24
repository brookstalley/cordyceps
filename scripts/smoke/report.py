"""Turns check results into the JSON result and the text to paste into the queue."""

import vrf_map
from runner import (CHECKS, FAIL, NOT_RUN, SKIP, STEP_FAILED, STEP_LOOK, STEP_NOT_RUN, STEP_OBSERVED, STEP_OPEN,
                    STEP_PASSED)

SCHEMA = 1
BY_HAND = "by hand"
PART = "passed, part by hand"

MEANING = """How to record a step: FAILED means the product, or the harness, is wrong. The rest are not failures:
"not run" means it was never tried, so nothing is known about it; "undetermined" means it was tried and
the evidence does not decide it; "needs a look" means a person must judge what is described before it
counts as passed; "observed" reports what happened. Leave those steps open."""


def step_state(states, rest):
    """What the states several checks give one step add up to."""
    states = set(states)
    if not states:
        return BY_HAND
    if STEP_FAILED in states:
        return STEP_FAILED
    if states == {STEP_NOT_RUN}:
        return STEP_NOT_RUN
    if states & {STEP_OPEN, STEP_NOT_RUN}:
        return STEP_OPEN
    for state in (STEP_LOOK, STEP_OBSERVED):
        if state in states:
            return state
    return PART if rest else STEP_PASSED


def entries(results, queue):
    """One record per pending queue entry the map knows."""
    out = []
    scripted = {step for one in CHECKS for step in one.covers}
    for number, title in queue.items():
        if number not in vrf_map.STEPS:
            continue
        steps = []
        for key, what, rest in vrf_map.STEPS[number]:
            found = {r["check"]: r["steps"][f"{number}.{key}"] for r in results if f"{number}.{key}" in r["steps"]}
            if not found and f"{number}.{key}" in scripted:
                found = {"--only": {"state": STEP_NOT_RUN, "why": ["left its check out of this run"]}}
            steps.append({"step": key, "what": what, "state": step_state([f["state"] for f in found.values()], rest),
                          "byHand": rest, "checks": [name for name in found if name != "--only"],
                          "why": [f"{name}: {text}" for name, f in found.items() for text in f["why"]]})
        out.append({"id": f"VRF-{number}", "title": title, "settled": all(s["state"] == STEP_PASSED for s in steps),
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
            "productDifferences": [{"check": r["check"], **known} for r in results for known in r.get("productDifferences", [])],
            "checks": results, "vrf": entries(results, queue), "leftovers": leftovers,
            "unknownEntries": [f"VRF-{n}" for n in queue if n not in vrf_map.STEPS]}


def paste(report):
    """Text for the operator: what each check said, then a block per entry with anything to say."""
    lines = [f"Smoke run {report['startedAt']} · {report.get('server')} · {report.get('platform')}",
             " · ".join(f"{n} {status}" for status, n in sorted(report["tally"].items()))]
    if report["stopped"]:
        lines.append(f"STOPPED EARLY: {report['stopped']}. The checks after it were not run.")
    for text in report["leftovers"]:
        lines.append(f"LEFT BEHIND: {text}")
    for known in report.get("productDifferences", []):
        steps = ", ".join(f"VRF-{s}" for s in known["covers"])
        lines.append(f"KNOWN PRODUCT DIFFERENCE ({steps}, {known['check']}): {known['what']}. The queue step says: {known['step']}")
    lines += ["", MEANING]
    for one in report["checks"]:
        # Why a check did not run is said once per step below, and by the line above when the run stopped.
        if one["detail"] and one["status"] != NOT_RUN and not (one["status"] == SKIP and one["covers"]):
            lines += ["", f"{one['status'].upper()} {one['check']} — {one['title']}"
                          + (f" ({', '.join(one['issues'])})" if one["issues"] else "")]
            lines += [f"  - {d}" for d in one["detail"]]
    settled = [e["id"] for e in report["vrf"] if e["settled"]]
    lines += ["", f"Every step passed: {', '.join(settled) or 'none'}"]
    for entry in report["vrf"]:
        lines += ["", f"### {entry['id']} — {entry['title']}",
                  f"**Smoke run {report['startedAt'][:10]}** ({report.get('server')}, {report.get('platform')}):"]
        for state in (STEP_FAILED, STEP_PASSED, PART, STEP_LOOK, STEP_OBSERVED, STEP_OPEN, STEP_NOT_RUN, BY_HAND):
            lines += [f"- {text}" for text in describe(state, [s for s in entry["steps"] if s["state"] == state])]
        lines += [f"- noted by {text}" for text in notes(entry, report["checks"])]
    if report["unknownEntries"]:
        lines += ["", f"Not known to the harness: {', '.join(report['unknownEntries'])}"]
    return "\n".join(lines)


def notes(entry, checks):
    """What the entry's checks recorded and none of its steps has said."""
    said = " ".join(text for step in entry["steps"] for text in step["why"])
    names = {name for step in entry["steps"] for name in step["checks"]}
    return [f"{c['check']}: {text}" for c in checks if c["check"] in names for text in c.get("notes", [])
            if text.removeprefix("NEEDS A LOOK: ").removeprefix("undetermined: ") not in said]


def describe(state, steps):
    if not steps:
        return []
    if state == STEP_PASSED:
        return ["passed: " + ", ".join(s["step"] for s in steps)]
    if state == STEP_NOT_RUN:
        together = {}
        for s in steps:
            together.setdefault("; ".join(dict.fromkeys(s["why"])), []).append(s["step"])
        return [f"not run {', '.join(keys)}: {why}" for why, keys in together.items()]
    word = "FAILED" if state == STEP_FAILED else state
    out = []
    for s in steps:
        text = f"{word} {s['step']} ({s['what']})"
        if s["why"]:
            text += ": " + "; ".join(s["why"][:3]) + (f" (+{len(s['why']) - 3} more in the JSON)" if len(s["why"]) > 3 else "")
        if s["byHand"]:
            text += f". Left for a person: {s['byHand']}"
        out.append(text)
    return out
