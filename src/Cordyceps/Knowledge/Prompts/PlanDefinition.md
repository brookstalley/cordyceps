# Planning a Grasshopper Definition

**Goal:** {goal}

Before building, analyze what you need following this structured approach:

## Step 1: Read How to Work and How to Lay Out
```
resources/read: gh://docs/best-practices
resources/read: gh://docs/canvas-layout
```

## Step 2: Check for Patterns
Read the built-in pattern resources for common structures:
```
resources/read: gh://patterns/linear-array
resources/read: gh://patterns/grid-array
```
If the goal matches one of these patterns (repeated geometry along a line, or a 2D grid), follow the pattern's guidance for component choice and layout.

The component columns below are written as `gh_canvas(action='add', type=...)` takes them. Type
names are exact (case ignored) and never matched partially; where a component and a parameter share
a name, the category is included (`Curve/Circle`). If an add is refused, the error lists the
candidates or near names with a `use` spelling for each.

## Step 3: Identify Inputs
What parameters should be adjustable?

| Input Type | Component | Typical Position |
|------------|-----------|------------------|
| Numeric value | Number Slider | x=50, y=50/120/190... |
| Point | Params/Point | x=50 |
| Text | Panel | x=50 |
| Boolean | Boolean Toggle | x=50 |
| Selection | Value List | x=50 |

**Layout Rule:** Stack sliders vertically with 70px gaps. Sliders need ~200px width.

## Step 4: Identify Transformations
What operations are needed?

| Operation Type | Components | Position |
|----------------|------------|----------|
| Mathematical | Addition, Multiplication, Division, Pi | x=250 |
| Sequences | Series, Range, Repeat Data | x=400 |
| Geometric | Move, Transform/Rotate, Scale, Mirror | x=550 |
| Data | Merge, Graft Tree, Flatten Tree, Cross Reference | x=550 |

**Layout Rule:** 150px horizontal gaps between columns.

## Step 5: Identify Outputs
What geometry is created?

| Output Type | Components |
|-------------|------------|
| Curves | Curve/Circle, Curve/Arc, Curve/Line, Curve/Polyline, Curve/Interpolate |
| Surfaces | Extrude, Loft, Revolution, Pipe |
| Solids | Center Box, Cylinder, Sphere, Solid Union |
| Points | Construct Point, Divide Curve |

**Layout Rule:** Output components at rightmost position (x=700+).

## Step 6: Sketch Layout

```
x=50          x=250        x=400         x=550         x=700
INPUTS        MATH         SEQUENCES     TRANSFORM     OUTPUT
├─[Slider1]   ├─[Pi]       ├─[Series]    ├─[Rotate]    ├─[Geometry]
├─[Slider2]   ├─[Divide]   │             ├─[Move]      │
├─[Slider3]   │            │             │             │
│             │            │             │             │
├─[Const 0]   │            │             │             │
├─[Const 1]   │            │             │             │
└─[Const 2]   │            │             │             │
```

## Step 7: Build with Solver Disabled

Build and check one stage at a time (say, inputs to sequences first), so a wrong list is found before
anything depends on it. One `gh_canvas(action='batch', steps='[...]')` with a `timeout` can make a stage without
switching the solver off (`gh://docs/getting-started`). With single calls, for each stage:

```
gh_document(action='solver', enabled='false')
```

Add components in left-to-right order:
1. Add all input sliders at x=50
2. Add constants below inputs
3. Add processing components in middle columns
4. Add output geometry on right
5. Wire all connections using gh_wire with connections array for bulk
6. Enable solver and verify

```
gh_document(action='solver', enabled='true')
gh_inspect(action='status')
```

The solver call waits for the solve: read `solve.state` in its reply before trusting `status`
(`over_budget` means it is still running; poll `gh_inspect(action='connection')` first). Then check that
the stage's last component has the item count you planned: `gh_inspect(action='tree', id='...')`.

## Step 8: Validate and Organize

```
gh_canvas(action='validate')
```

If there are overlaps, adjust positions with:
```
gh_canvas(action='move', id=[id], x=[new_x], y=[new_y])
```

Then organize with groups:
```
gh_canvas(action='group_create', name='Inputs', ids='[...]', color='#4CAF50')
gh_canvas(action='group_create', name='Processing', ids='[...]', color='#2196F3')
gh_canvas(action='group_create', name='Output', ids='[...]', color='#FF9800')
```

## Common Mistakes to Avoid

1. **Sliders too close:** Leave 200px for slider width
2. **Vertical cramping:** Use 70px vertical gaps
3. **Forgetting constants:** 0, 1, 2, Pi often needed
4. **Wrong component:** Check deprecation with gh_canvas(action='search')
5. **Layout not validated:** Always run gh_canvas(action='validate') after building