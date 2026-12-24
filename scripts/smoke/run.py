#!/usr/bin/env python3
"""Run the live checks of .prawduct/operator-verification.md against a running Cordyceps bridge.

Open a new, empty Grasshopper definition, place the Cordyceps component, and run:

    python3 scripts/smoke/run.py

See scripts/smoke/README.md.
"""

import argparse
import datetime
import json
import os
import sys
import tempfile
import uuid

sys.dont_write_bytecode = True  # an operator's run leaves no __pycache__ in the working tree
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import checks_canvas  # noqa: E402,F401  (importing a module registers its checks)
import checks_script  # noqa: E402,F401
import checks_rhino  # noqa: E402,F401
import checks_guided  # noqa: E402,F401
import checks_replies  # noqa: E402,F401
import probes  # noqa: E402,F401  (last: the revert probe may take the server down)
import report  # noqa: E402
from client import Client  # noqa: E402
from runner import CALL_FAILED, CHECKS, NoOperator, Operator, Refused, Run, preflight  # noqa: E402

EXIT_OK, EXIT_FAILED, EXIT_REFUSED = 0, 1, 2


def parse(argv):
    parser = argparse.ArgumentParser(description="Live checks for the operator-verification queue.")
    parser.add_argument("--port", type=int, default=26929, help="the bridge's port (default 26929)")
    parser.add_argument("--only", metavar="WORD", action="append",
                        help="run checks whose name contains WORD, or that cover VRF-NNN; repeatable")
    parser.add_argument("--auto-only", action="store_true", help="skip every check that needs a person")
    parser.add_argument("--allow-nonempty", action="store_true",
                        help="run on a canvas that already has objects; the checks that need an empty one are skipped")
    parser.add_argument("--allow-rhino-objects", action="store_true",
                        help="run the Rhino checks in a model that already has objects")
    parser.add_argument("--json", metavar="FILE", help="also write the JSON result to FILE")
    parser.add_argument("--list", action="store_true", help="list the checks and what they cover, and exit")
    parser.add_argument("--self-test", action="store_true", help="test the harness against a fake server; no Rhino needed")
    return parser.parse_args(argv)


def chosen(only):
    if not only:
        return list(CHECKS)

    def wanted(one):
        return any(word.lower() in one.name or any(f"vrf-{c.split('.')[0]}" == word.lower() for c in one.covers)
                   for word in only)
    return [c for c in CHECKS if wanted(c)]


def main(argv=None, operator=None, pace=1.0, log=None):
    options = parse(argv)
    if options.self_test:
        import selftest
        return selftest.main()
    checks = chosen(options.only)
    if options.list:
        for one in checks:
            covers = ", ".join(f"VRF-{c}" for c in one.covers) or ", ".join(one.issues)
            print(f"{one.name:20} {one.kind:7} {one.title}  [{covers}]")
        return EXIT_OK
    if not checks:
        print("no check matches --only; see --list", file=sys.stderr)
        return EXIT_REFUSED
    if operator is None:
        operator = NoOperator() if options.auto_only or not sys.stdin.isatty() else Operator()

    started = datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds")
    with tempfile.TemporaryDirectory(prefix="cordyceps-smoke-") as workdir:
        run = Run(Client(options.port), operator, uuid.uuid4().hex[:6], workdir, log=log, poll=0.4 * pace, pace=pace)
        try:
            granted = preflight(run, options.allow_nonempty, options.allow_rhino_objects)
        except (Refused, *CALL_FAILED) as ex:
            print(f"Not run: {ex}", file=sys.stderr)
            return EXIT_REFUSED
        if options.json:
            try:
                open(options.json, "w", encoding="utf-8").close()
            except OSError as ex:  # better now than after the operator has sat through the run
                print(f"Not run: cannot write --json {options.json}: {ex}", file=sys.stderr)
                return EXIT_REFUSED
        results = run.run_all(checks, granted)
        leftovers = run.leftovers + run.strays()
    result = report.build(run.facts, results, leftovers, started)
    emit(result, options.json)
    return EXIT_OK if result["ok"] else EXIT_FAILED


def emit(result, path):
    """JSON to stdout for a program; for a person the paste text, with the JSON kept in a file."""
    terminal = sys.stdout.isatty()
    if terminal and not path:
        handle, path = tempfile.mkstemp(prefix="cordyceps-smoke-", suffix=".json")
        os.close(handle)
    if path:  # first: a stream that cannot encode a character must not cost the run its result
        with open(path, "w", encoding="utf-8") as file:
            file.write(json.dumps(result, indent=2, ensure_ascii=False) + "\n")
    if terminal:
        print(report.paste(result))
        print(f"\nJSON result: {path}")
    else:
        print(json.dumps(result, indent=2))


if __name__ == "__main__":
    sys.exit(main())
