# Creating Parametric {geometry_type}

Follow these steps to create parametric geometry with adjustable inputs (number of inputs: {parameter_count}):

## Step 1: Disable Solver
```
gh_document(action='solver', enabled='false')
```
This prevents recomputation after each step. If you will make Steps 2 to 4 in one batch given a
`timeout` (see the end of Step 4), skip this call and the solver call in Step 5: the batch solves once and
waits for it.

## Step 2: Create Input Parameters
Add Number Sliders for each parameter you need:
```
gh_canvas(action='add', type='Number Slider', x=50, y=50, min=0, max=100, value=50)
```
The range and value go in the same call. If the reply has `requested`, the slider rounded: `value` is what it holds.

Don't rename the sliders — group them with a label instead once they're placed:
```
gh_canvas(action='group_create', name='Parameters', ids='[slider_ids]')
```

## Step 3: Create Geometry Component
Based on your geometry type, add the appropriate component. Type names are exact — `Circle` alone
is ambiguous (a component and a parameter share it), so the category is part of the name:
- Circle: `gh_canvas(action='add', type='Curve/Circle', x=300, y=50)`
- Box: `gh_canvas(action='add', type='Center Box', x=300, y=50)`
- Curve: `gh_canvas(action='add', type='Curve/Interpolate', x=300, y=50)`

If an add fails, the error lists the matching types (or near names) with a `use` spelling for each —
retry with one of those, or find the exact name with `gh_canvas(action='search', query='...')`.

## Step 4: Create Connections
Connect sliders to geometry inputs. Name a port by its exact name or nickname, or by index;
`gh_canvas(action='info', id=...)` lists them. For the Circle:
```
gh_wire(action='connect', sourceId=[slider_id], sourceParam='0', targetId=[geometry_id], targetParam='Radius')
```
(Center Box takes `X`, `Y`, `Z`; Interpolate takes `Vertices`.) For several wires, send them in one call
with `connections='[...]'`; if some fail, `results` says which, and the others are already made.

Steps 2 to 4 can be one call: `gh_canvas(action='batch', timeout=30, steps='[...]')` adds, wires and groups,
changes nothing if any step is wrong, and with `timeout` waits for the solve (read `solve.state`). See
`gh://docs/getting-started`.

## Step 5: Enable Solver and Verify
```
gh_document(action='solver', enabled='true')
gh_inspect(action='status')
```

Turning the solver on waits for the solve and reports it in `solve.state`. When it is `completed`,
check the status output for errors and warnings. When it is `over_budget`, the solve is still
running: poll `gh_inspect(action='connection')` until `solving` is false, then read status.

No errors does not mean the geometry is right. Check that the item count is the one you expect:
```
gh_inspect(action='tree', id=[geometry_id])
```
