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
| `--json FILE` | also write the JSON result to FILE |
| `--port N` | the bridge's port, if not 26929 |
| `--self-test` | test the harness itself; no Rhino |

Exit code: 0 nothing failed, 1 a check failed, the run stopped early, or something was left behind,
2 not run. A 0 can still leave steps undetermined or waiting for a look.

## What it will not do

- It refuses a canvas that is not empty, and a solver that is off or locked. If it cannot tell what
  is open, it refuses too.
- It runs the Rhino checks only in an empty model. Hidden and locked objects and lights count, and so
  does a hidden layer, which may hold objects Rhino does not list.
- It never saves or closes a document. It reverts or clears one only if that definition was empty
  and unsaved when the run began, and looks again right before: if the definition has been saved, or
  holds an object the run did not make, neither is sent.
- It deletes only what it created, by id or by its `SMK_…` name, after each check. What could not be
  removed is tried again after each later check. Anything still there at the end, or that appeared
  during the run, is listed and left alone.
- It sends Rhino's Undo only in a model that started empty, and looks again right before each one: if
  the model holds an object the run did not make, no Undo is sent.
- It marks the Rhino model with an empty layer, `SMK_model_…`, removed at the end. If the active model
  lacks that layer, it is another model: the run stops and sends nothing more.
- If you switch to another definition, it stops and sends nothing more.
- If the connection to the bridge is lost and does not come back within 15 seconds, it stops, says so
  and at which check, and lists what it could not clean up. The checks after that are `not run`. It
  stops the same way if a dialog stays open in Rhino, a call gets no answer in time, or Lock Solver is
  left on.

Do not edit the definition or the model during a run, beyond what the script asks for.

With `--allow-nonempty` your objects are not edited, but some checks turn the document's solver off
and on and recompute it, and the undo list gains the run's steps.

## Reading the result

Each check has a status, and each queue step it covers has its own, decided only by the expectations
about that step. One failure does not mark the check's other steps as failed.

- `failed`: an answer was not what the check expects. The older checks' expected replies were worked
  out from the tool code; those in `checks_replies.py` are replies a live run gave. Either way, check
  whether the harness or the product is wrong.
- A line `KNOWN PRODUCT DIFFERENCE` is a failure the harness expects: a live run showed the product
  doing other than the queue step intends, and the check (`ctx.differs`) expects what the step says.
  The result lists them first, under `productDifferences`. When the product is fixed, the check passes
  and its note says the mark can come off.
- `not run`: never tried, because the check or the run ended first. Not a failure.
- `undetermined` (a check: `inconclusive`): tried, but the evidence does not decide it, for example
  because the connection broke, or the failure belongs to several steps at once. Not a failure.
- `needs a look`: nothing failed, but a person must judge what the text describes, such as a script
  write that replied `verified: false`. Not a pass until someone has.
- `observed`: a probe. It reports what happened and does not judge it.
- `passed, part by hand`: the script's part passed; the text names the rest.
- `by hand`: a step no check covers, with the reason.

## If Rhino dies

Force-quit Rhino, then open it on an empty model and give Grasshopper a new definition holding only the
bridge, without a dialog:

1. Write an empty model once, with any Python that has `rhino3dm` or inside Rhino
   (`Rhino.FileIO.File3dm().Write(path, 8)`), and open it: `open -a "Rhino 8" empty.3dm`.
2. Run a script in Rhino with `"/Applications/Rhino 8.app/Contents/Resources/bin/rhinocode" script up.py`.
   Its output goes to Rhino, not the terminal, so have it write what it did to a file. Inside
   `RhinoApp.InvokeOnUiThread`, it loads Grasshopper's editor (`LoadEditor()`, `ShowEditor()`), makes a
   document with `Instances.DocumentServer.AddNewDocument()`, sets `Instances.ActiveCanvas.Document` to
   it, and adds the bridge with `Instances.ComponentServer.EmitObjectProxy(Guid("c0d1c3e5-0001-0001-0001-000000000001"))`,
   placed and added to that document.

Do not use `RhinoDoc.Create(None)` or AppleScript's `make new document`. The plugin loads from the main
checkout's `releases/`.

## Benchmark

`python3 scripts/smoke/benchmark.py` replays a sequence of tool calls for each of a few small tasks (build,
rewire, explore a parameter, recover from a refused name) and prints the calls, errors and characters it
took, and whether the canvas ended as asked. It needs the same empty definition and removes what it made.
It does not run an agent: `--list` prints the tasks to give one, and `--task NAME --calls FILE` replays the
calls it made. The top of the file says what is counted. The self-test runs every task against the fake
server; that proves the runner, and says nothing about real performance.

## Change it

A check is a function with `@check(name, title, [steps it covers])` in a `checks_*.py` file. When it
covers several steps, `ctx.at("NNN.step")` says which one the next expectations decide. The steps are
in `vrf_map.py`; what a check does not do must be named there as left for a person. A new queue entry needs a line there, or the self-test fails and
prints the line to add.
`fake_server.py` parses the tools' argument names and actions from the C# source, and each action's
required and optional arguments from its `ActionInfo`, so a check that sends an argument no tool has,
or one its action does not take, fails without Rhino. The rest of the fake is written by hand: where a
live run shows the product or Grasshopper answering otherwise, change the fake with the check, or the
self-test keeps passing on an expectation the product does not meet. Where the fake answers a known
product difference as the host does, add the check to `KNOWN_DIFFERENCES` in `selftest.py`: the whole
run then allows that check's failure, and only that one.
