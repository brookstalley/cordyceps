# Live checks

One command that works through `.prawduct/operator-verification.md` against a running Rhino.

## Run it

1. Open Rhino with an **empty model**, and Grasshopper with a **new, unsaved definition**.
2. Place the Cordyceps component. Add nothing else. Disconnect other MCP clients.
3. Run `python3 scripts/smoke/run.py` in a terminal, and keep Grasshopper visible.

The script runs the automatic checks, asks a few questions, and asks for some key presses (undo,
redo, Escape, Lock Solver, Ctrl+G). Answer `y`, `n` or `s` (skip); text after the letter is kept as a
comment. It then prints a block per queue entry to paste into the queue, and the path of the JSON
result. When stdout is not a terminal, the JSON itself goes to stdout.

| Option | Effect |
|---|---|
| `--auto-only` | skip every check that needs a person |
| `--only WORD` | only checks whose name contains WORD, or that cover `VRF-NNN`; repeatable |
| `--list` | what each check covers |
| `--allow-nonempty` | run on a canvas that has objects (see below) |
| `--allow-rhino-objects` | run the Rhino checks in a model that has objects |
| `--port N` | the bridge's port, if not 26929 |
| `--self-test` | test the harness itself; no Rhino |

Exit code: 0 nothing failed, 1 a check failed or something was left behind, 2 not run.

## What it will not do

- It refuses a canvas that is not empty, and a solver that is off or locked.
- It never saves or closes a document. It reverts or clears one only if that definition was empty
  and unsaved when the run began, and looks again right before: if the definition has been saved, or
  holds an object the run did not make, neither is sent.
- It deletes only what it created, by id or by its `SMK_…` name, after each check. What could not be
  removed is tried again after each later check. Anything still there at the end, or that appeared
  during the run, is listed and left alone.
- It sends Rhino's Undo only in a model that started empty.
- If you switch to another definition, it stops and sends nothing more.

Do not edit the definition or the model during a run, beyond what the script asks for.

With `--allow-nonempty` your objects are not edited, but some checks turn the document's solver off
and on and recompute it, and the undo list gains the run's steps.

## Reading the result

- `fail`: an answer was not what the check expects. The replies were worked out from the tool code,
  not recorded, so on a first run check whether the harness or the product is wrong.
- `inconclusive`: the check ran and could not decide; the detail says why.
- `observed`: a probe. It reports what happened and does not judge it.
- `by hand`: a step no script can settle, with the reason.

## Change it

A check is a function with `@check(name, title, [steps it covers])` in a `checks_*.py` file. The
steps are in `vrf_map.py`. A new queue entry needs a line there, or the self-test fails and
prints the line to add.
`fake_server.py` parses the tools' argument names and actions from the C# source, so a check that
sends an argument no tool has fails without Rhino. The rest of the fake is written by hand.
