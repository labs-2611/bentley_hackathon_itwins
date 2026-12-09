# Plan: BHoM duct routing service for iTwin Studio (User B)

## Context

Three people share a workflow:
- **User A** draws a single-floor layout (Spaces, Walls, Beams, and marker elements) in iTwin Studio / Curtis.
- **User B (us)** turns that iModel into a graph, runs BHoM shortest-path routing with penalties, and writes the resulting ductwork back as iModel elements.
- **User C** compares the options and their versions.

The aim is a working **hackathon demo**: one floor and one service run. The run starts at the plant room, visits several required stops (HVAC terminals, sprinklers), prefers corridors, avoids no-go rooms, and returns to the plant room. It uses a custom (non-BIS) conversion and is structured so it can later become a proper BHoM Toolkit.

**Test case:** `bentley_hackathon_itwins/Arch/Arc Drawing.bim`, User A's sample "Fire protection routing sample". See "Test case" below.

Decisions so far:
- BHoM runs in a **local .NET helper process** that **ships inside the Studio app**. BHoM comes from **NuGet**, not from `C:\ProgramData\BHoM`.
- The ducts go into a **separate iModel created as a copy of User A's**, inside an "MEP Routing" model.
- **Marker elements** in the iModel mark the source, the return and the stops. User A places a marker where the duct must plug into each room.
- Routing is on a **flat plane at ceiling-void height**. Crossing a beam or wall adds a penalty.
- **The beam penetration penalty is a user input** in the panel. So are the wall, elbow and room-tier values.
- **Columns are no-go**: grid points inside a column's footprint (plus clearance) are never created.
- **Room tiers come from User A's existing data** (`spaceUse`, `routeClassification`), so no extra tier value is needed.
- The code lives in `bentley_hackathon_itwins/BHoMService`. Work stays on `main`; commits are made by hand, not by the agent.

## The big picture: where, how, what languages

| Piece | Where it runs | Language / tech | Why |
|---|---|---|---|
| **Studio app (frontend)** | Inside Curtis (Electron renderer) | TypeScript + React, `@itwin/studio-apps-frontend-api`, `@itwin/appui-react` | Panel to set up the run, start it and show results |
| **Studio app (backend)** | Inside Curtis (Node 22/24 process) | TypeScript, `@itwin/studio-apps-backend-api` (`StudioHost.getActiveBriefcase()`), `@itwin/core-backend`, `@itwin/core-geometry` | Reads the iModel (ECSQL), runs the helper, writes duct elements |
| **Routing helper** | Same PC, child process started by the app backend, shipped in the app package | **C# .NET 9 console app**, self-contained publish, BHoM from NuGet (`BHoM`, `BHoM.Engine`, netstandard2.0) | Builds the grid and BHoM `Graph`, orders the stops, runs `AStarShortestPath` / `DijkstraShortestPath` per leg, converts the result to `BH.oM.MEP.System.Duct` |
| **Data contract** | Shared between both sides | JSON Schema, with TS types and C# records | The "custom convert" layer. No BIS↔BHoM mapping yet |
| **iModel / versions** | iTwin Platform (cloud) | iModels API + Curtis collaboration app (`iTwinStudio apps install imodel-collaboration`) | Push changesets, add Named Versions per option for User C |

```
Curtis (iTwin Studio)
 ├─ Frontend (React widget) ──RPC/IPC──► Backend (Node, TS)
 │                                         │ 1. ECSQL: Spaces, Walls, Beams, markers (Source/Return/Stop)
 │                                         │ 2. Build RoutingRequest JSON (metres)
 │                                         │ 3. Spawn <app install dir>/helper/Routing.Helper.exe
 │                                         │    JSON over stdin/stdout
 │                                         ▼
 │                               Routing helper (.NET 9 + bundled BHoM DLLs)
 │                                 grid → cost matrix → stop order → per-leg BHoM A*
 │                                 → ShortestPathResults → stitched loop → MEP Ducts → RoutingResponse
 │                                         │
 │                                         ▼
 │                                 4. Insert Generic:PhysicalObject ducts into the "MEP Routing" model
 │                                 5. saveChanges → push (collaboration app) → Named Version
 └─ Viewer shows the ducts, grid overlay, stop order and cost breakdown
```

**Transport choice:** use a **JSON-lines worker over stdin/stdout**. The backend starts it once and keeps it alive. That avoids ports, firewall prompts and authentication. A localhost HTTP version (ASP.NET minimal API) is the fallback if stdio proves awkward.

## Packaging: running from Curtis without your local BHoM install

**Can Curtis call it? Yes, as long as the helper ships inside the app package.** A Studio app is installed from a ZIP (`pnpm package`, then `iTwinStudio apps install`). The backend finds the helper relative to its own install folder (`StudioHost.getLocations().appInstallationDir` or `resolveAssetPath`) and spawns it. Spike A confirms that spawning is allowed and that the package keeps the helper folder.

**Why not reference `C:\ProgramData\BHoM\Assemblies`:**
- It only works on machines where BHoM is installed, at a compatible version.
- A BHoM update could break the app without warning.
- It can't be built on CI or on anyone else's machine.

**Use NuGet instead.** Checked on nuget.org:
- The `BHoM` package contains `BHoM`, `Analytical_oM`, `MEP_oM`, `Geometry_oM` and `Spatial_oM`.
- The `BHoM.Engine` package contains `BHoM_Engine`, `Analytical_Engine`, `MEP_Engine`, `Geometry_Engine`, `Spatial_Engine` and `Serialiser_Engine`.
- All target netstandard2.0.
- **Caveat:** v10 is only out as prereleases. The latest is `10.0.0-alpha.5.0` (published 2026-12-04), and the last stable release, `6.3.0`, is old. Your local install is BHoM 10.0, so pin **exactly** `10.0.0-alpha.5.0` with a lock file (`RestorePackagesWithLockFile`), then move to `10.0.0` once it's released.

**Publish settings:**
- `dotnet publish -c Release -r win-x64 --self-contained true` produces a folder with the exe, the BHoM DLLs and the .NET runtime. The target machine needs neither BHoM nor .NET installed. Expect roughly 70 MB.
- **No single-file publish and no trimming.** BHoM's reflection relies on `Assembly.Location` and on finding extension methods by reflection, and both settings break that.
- At startup the helper calls `BH.Engine.Base.Compute.LoadAllAssemblies(AppContext.BaseDirectory)`, so `RunExtensionMethod` (used by A* to get node positions) finds the bundled Analytical_Engine. `Global.ExtractLoadedAssemblies` indexes whatever is loaded in the process, so ProgramData isn't needed. Spike C checks that every loaded `BH.*` assembly path is inside the app folder.

**Build pipeline:** a `prebuild` script in `studio-app/package.json` publishes the helper into `studio-app/assets/helper/win-x64/`. `pnpm package` then zips it with the app, so a Windows CI runner can produce the installable ZIP.

**Other notes:**
- **Licence:** BHoM is LGPL-3.0. Shipping its DLLs is fine as long as the licence notice goes with them.
- **macOS:** Studio runs on macOS too. Adding an `osx-arm64` publish later should work, since BHoM is netstandard2.0, but it's untested.
- **Corporate laptops:** an unsigned exe started by the app may be blocked by Defender or AppLocker. Test on a colleague's machine early; code signing can come later.

## Key technical findings (from the code)

- **BIS** is the base schema of every iModel. Checked in `bis-schemas`:
  - **Spaces:** `BuildingSpatial:Space` (base `SpatialComposition:Space`). It can be linked to a `BuildingSpatial:SpaceType` via `SpaceIsOfType`, which is a natural place for a "Corridor" type. Note that the schema is marked `NotForProduction`.
  - **Walls:** `ArchitecturalPhysical:Wall` or `StructuralPhysical:Wall`.
  - **Beams:** `StructuralPhysical:Beam`.
  - **No building-ductwork class** exists in the common or discipline layers. There are only the `DistributionSystems` mix-ins (`IDistributionFlowElement`, `DistributionPort`) and Plant-application HVAC classes. So `Generic:PhysicalObject` is the right output for now. A small custom schema that mixes in `IDistributionFlowElement` is the stretch path.
  - The test case confirms User A uses these real BIS classes, but stores the routing data in each element's **JSON properties** (`JsonProperties.arc.*`), not in schema properties. The reader uses a **config file** that maps the class, JSON path and values for each role, so changes on User A's side don't need code changes.
- **BHoM A\*** (`BHoM_Engine/Analytical_Engine/Query/Graph/AStarShortestPath.cs`):
  - Edge cost is `RelationLength × Weight`, and the heuristic is straight-line distance. So **weights must be ≥ 1** for the heuristic to stay valid. Corridors therefore get the **base weight of 1.0** and every other room is a multiplier above it.
  - The search needs entities that implement `IElement0D`. **`BH.oM.MEP.System.Node`** (an `INode`, with `Position`) works through `Analytical_Engine/Query/Geometry.cs` `Geometry(this INode)`.
- **Dijkstra** (`DijkstraShortestPath.cs`) is non-spatial: length is counted as 1 per hop and cost uses weight only. Treat it as a comparison algorithm.
- **No turn awareness.** Cost is tracked per node, so **elbow penalties need a direction-expanded graph**: each grid point becomes one node per arrival direction (E/W/N/S). Straight edges cost the segment length, and switching direction costs `length + elbowPenalty`. The stock BHoM A* and Dijkstra then work unchanged.
- **Performance.** Each step runs `Relations.FindAll` plus a full `OrderBy`, which is roughly O(V·E). Multi-stop routing multiplies the number of searches, so see the speed controls under "Multi-stop routing".
- **Shared state.** Static fields (`m_Fragments`, `m_GeometricGraph`) mean **one search at a time** per helper process. Legs therefore run one after another.
- **Output objects:**
  - `ShortestPathResult.Curves` gives each leg's polyline (A* only).
  - Merge collinear segments, then turn each run into a `BH.oM.MEP.System.Duct` for air systems or a `BH.oM.MEP.System.Pipe` for water systems such as fire protection, chosen by the marker's `system` value. Both have `StartPoint`, `EndPoint` and `SectionProperty`.
  - Count elbows and penetrations for the results panel.

## Test case: `Arc Drawing.bim`

A local snapshot iModel (about 2 MB). Inspected read-only from a copy with SQLite. Single floor (L1), 60 × 38 m.

**Models:** "Arc Physical" (`PhysicalModel`) and "Arc Spatial" (`SpatialLocationModel`).

**Schemas present:** ArchitecturalPhysical, StructuralPhysical, BuildingSpatial, SpatialComposition, PipeworkPhysical, DistributionSystems, Generic, AecUnits.

| Role | BIS class | Count | Data under `JsonProperties.arc` | Geometry |
|---|---|---|---|---|
| Space | `BuildingSpatial:Space` | 25 | `spaceUse` (`corridor` / `room`), `routeClassification` (`route` / `conditional` / `no-route`), `area`, `name`, `storeyElementId` | rectangles, z 0–3.6 |
| Wall | `ArchitecturalPhysical:Wall` | 49 | `thickness` 0.2, `height` 3.6 | full height, axis-aligned, 1.5 m gaps for doorways |
| Beam | `StructuralPhysical:Beam` | 11 | `width` 0.3, `depth` 0.6, `tier`, `gridLabel` A–K | all run N–S at x = 0, 6, … 60, full depth, z 3.0–3.6 |
| Column | `StructuralPhysical:Column` | 44 | `size` 0.35, `gridRef` (e.g. `B/2`) | at grid intersections, full height |
| Routing origin | `PipeworkPhysical:Valve` "FP riser – L1" | 1 | `arcRole: routingOrigin`, `system: fire-protection`, `outlet: [7,18,1]` | small box at (7, 18, 0.8–1.0), Placement origin left at 0,0,0 |
| Routing outlet | `PipeworkPhysical:PipingPort` (child of the Valve) | 1 | `arcRole: routingOutlet`, `system: fire-protection` | Placement origin (7, 18, 1.0), no geometry |
| Slab / Ceiling | `StructuralPhysical:Slab` ×2, `ArchitecturalPhysical:Ceiling` | 3 | `thickness`, `ceilingBelow` | L2 slab z 3.3–3.6; ceiling z 3.55–3.6 |
| Grid lines | `BisCore:VolumeElement` | 15 | `arcRole: grid`, `label`, `axis` | not needed for routing |
| Storeys | `BuildingSpatial:RegularStory` | 2 | `code` L1/L2, `elevation`, `height` | |

**Reading rules:**
- All placements have Yaw 0 and bounding boxes in world coordinates, so the **bounding box is the exact footprint**. Polygon extraction isn't needed for this file.
- **Wall and beam centrelines** come from the bounding box's long axis.
- **The origin marker is the Valve + PipingPort pair.** The Valve (`routingOrigin`) identifies the equipment and the system. Its child PipingPort (`routingOutlet`) is the exact connection point, and is the BIS `DistributionPort` concept. Take the position from the port's Placement origin. If there's no port, fall back to the Valve's `outlet` property, then to its bounding-box centre. Never use the Valve's Placement origin, which is 0,0,0.

**Mapping to routing tiers:**

| `spaceUse` + `routeClassification` | Tier | Spaces in the sample |
|---|---|---|
| `corridor` + `route` | Preferred | perimeters, cross corridors, passages |
| `room` + `route` | High | Open office, Plant / riser, Workplace, Support, Served zone |
| `conditional` | Low | Meeting suite, Meeting rooms |
| `no-route` | Prohibited | Clean lab, Secure archive |

**What the sample tells us:**
- **There are no stop markers yet.** Phase 1 adds test stops to a copy of the file, and User A is asked to add them the same way (see "Marker contract").
- **Beams cross every east–west route**, once every 6 m. The north–south passages (x 0–2, 19–21, 37–39, 58–60) are free of beams. That makes `beamPenetrationPenalty` the most influential user input, and it's worth demoing a sweep of it.
- **Height.** Beam soffits are at 3.0 m and the L2 slab soffit at 3.3 m. The ceiling element (3.55–3.6) sits inside the slab, which looks like a modelling slip, so there's no clear void below the beams. **Default routing height: 3.15 m** (in the beam zone, consistent with the penetration model). It's a user input. The origin outlet is at 1.0 m, so the route needs a vertical rise from 1.0 m to the routing height.
- **The system is `fire-protection`**, so the output is pipework (`BH.oM.MEP.System.Pipe`), not ductwork.

## Routing model (inside the helper)

1. **Base grid (`RoutingGrid`)**, built once per request.
   - A square grid at `spacing` over the floor's extent, at elevation `z = routingHeight`. **The default for the test case is 1.0 m, offset by half a spacing** (points at x = 0.5, 1.5, …), so points sit inside spaces rather than on their edges, and walls and beams fall cleanly between points. That's about 2,300 points, or about 9,000 in the turn-aware version.
   - **Columns are no-go.** Points within a column footprint plus `columnClearance` (default 0.15 m) are never created. Points outside every Space, or in a `Prohibited` Space, aren't created either, apart from the stop exception below.
   - Each point records its Space, that Space's tier and multiplier, and an occupancy flag (which leg uses it, if any). Each edge records whether it crosses a wall or beam.
   - It is stored in our own compact arrays, not as a BHoM `Graph`. Each search gets a **BHoM `Graph` built from it** (`ToBHoMGraph(grid, filter, turnExpanded)`), which makes per-leg changes cheap (opening a room, occupancy rules) while BHoM stays the solver.
2. **Room tiers to weight multipliers.** All are user inputs; these are the defaults:

   | Tier | Multiplier |
   |---|---|
   | `Preferred` (corridor) | 1.0 |
   | `High` (can route) | 1.5 |
   | `Low` (avoid) | 4.0 |
   | `Prohibited` (no go) | excluded. See the stop exception below |

   An edge takes the higher multiplier of its two end points.
3. **Walls and beams.** An edge that crosses a wall centreline gets `+ wallPenetrationPenalty`. An edge that crosses a beam centreline gets `+ beamPenetrationPenalty`. **Both are user inputs.** Crossing is tested with a 2D segment intersection. Doorway gaps carry no penalty.
4. **Elbows.** Use the direction-expanded graph as above, with `elbowPenalty` (a user input) added on any change of direction.
5. **Fixed penalties become weights.** BHoM A* works out cost only as `length × weight`, so every fixed penalty is folded into the edge weight: `weight = roomMultiplier + (wall + beam + elbow + crossover penalties) / edgeLength`. That keeps weight ≥ 1 and the A* heuristic valid.
6. **Markers become terminals.** Each marker becomes its own node at its exact XY position (at routing height). It links to the nearest valid grid points **in the same Space** (up to 4), at cost `distance × room multiplier`. The pipe or duct therefore ends exactly where User A wants it to plug in. The vertical segment from the marker's real height (e.g. 1.0 m at the riser) to the routing height is added as a straight riser segment in the output.

## Multi-stop routing (plant room → stops → plant room)

**Marker contract.** This follows User A's existing `arc` convention, so the only addition we ask for is stop markers. JSON paths are mapped in config.

| `arc` property | Values | Meaning |
|---|---|---|
| `arcRole` | `routingOrigin` + child `routingOutlet` (exist today); **`routingStop`** (to add); `routingReturn` (optional) | Origin = plant/riser equipment, and its outlet port is the start point. Stop = required connection point in a room, ideally also an element with a child port. Return defaults to the origin outlet |
| `system` | e.g. `fire-protection`, `hvac-supply` | The panel routes one system at a time, picking up only the matching stops. It also chooses Pipe or Duct output |
| `sequence` | integer (optional) | Fixes the visit order when given. Otherwise the helper picks the order |

**Algorithm (loop mode, which is what the brief describes):**
1. **Cost matrix.** For every pair of terminals (Source, Return and k Stops), run a leg search on the **plain grid (not direction-expanded)**. That's (k+2)(k+1)/2 searches, e.g. 28 for 6 stops. The plain grid has 4× fewer nodes, so it's much faster, and it's accurate enough for choosing an order.
2. **Order the stops.** Use `Sequence` if every stop has one. Otherwise solve the open tour Source → all stops → Return: exactly (Held–Karp) for up to about 10 stops, or nearest-neighbour plus 2-opt beyond that.
3. **Route the legs** in that order on the **direction-expanded grid** with BHoM A*, so the final ducts include elbow costs. After each leg, its points are marked as occupied. The next leg's graph treats them as follows. Note that the weight goes **up**, not down: a low weight would pull the next leg onto the existing duct.

   | Situation | Rule | Why |
   |---|---|---|
   | Running **along** an existing duct (edge between two occupied points in the same direction) | edge removed | two runs can't share a position |
   | **Crossing** an existing duct at right angles | `+ crossoverPenalty` (user input) | needs a hop over, i.e. two extra elbows |
   | Running **beside** one, closer than duct width + clearance | × `adjacencyMultiplier` (default 1.5) | keeps parallel runs spaced; fine in corridors |
   | Inside the origin/return Space | no penalty | the first and last legs both have to reach the plant room |

   This stops the return leg running back along the outbound duct, and it's the same "remove used nodes" idea as sequential multi-run routing. The turn-aware graph already knows each edge's direction, so telling "along" from "across" is cheap.
4. **Stitch** the legs into one loop. An elbow is counted where the duct turns into and out of each stop.
5. **Stops in no-go rooms.** A sprinkler may be needed in a room that ducts must not pass through. The rule: that room is **opened, at the `Low` multiplier, only for the two legs that touch that stop**. The result shows a warning.
6. **Failures** are reported per leg, e.g. "Stop 4 is unreachable: Space 'Server Room' is enclosed by Prohibited spaces". The run returns the legs that did succeed.

**Tree mode (option, same machinery).** Real supply ductwork is usually a branching tree, not a loop. To build one, start with the Source and repeatedly connect the cheapest unconnected stop to **any node already in the tree**. That uses one search from a virtual start node joined to every tree node at zero cost. The output is the branches plus tee-fitting locations. It costs little to add once loop mode works, and it lets User C compare loop and tree options.

**Speed controls** (BHoM search is roughly O(V·E)):
- The cost matrix runs on the plain grid. Only the final legs use the direction-expanded grid (k+1 searches).
- Separate grid spacings for the matrix (coarse, e.g. 2 m) and for the final legs (1 m for the test case). A 0.5 m grid on the 60 × 38 m sample would be about 37,000 turn-aware nodes, which is too many for BHoM's search.
- If Spike C's timings show it's still too slow, our own heap-based A* computes the **cost matrix only**. Every final duct leg still comes from BHoM `AStarShortestPath`, and our A* is checked against BHoM's in tests.

**Result** (per run):
- the stop order
- per leg and in total: polyline, length, cost breakdown (length, elbows, wall and beam penetrations, room penalty, reuse penalty) and solve time
- warnings
- the ducts

All penalties come from the request, so User C can compare runs with different settings.

## Folder layout (`bentley_hackathon_itwins/BHoMService`)

```
BHoM Service Integration.md   this plan
contract/            routing-request.schema.json, routing-response.schema.json, example JSON
studio-app/          scaffolded with: npx @itwin/studio-apps-cli@latest apps init --template=viewer
  backend/           index.ts (activateBackend), imodelReader.ts, helperClient.ts, ductWriter.ts
  frontend/          index.tsx, RoutingWidget.tsx (service, mode, penalties, run, results), decorators
  common/            contract TS types, RPC/IPC interface
  assets/helper/     published helper (build output, not committed)
  routing.config.json  class/property mapping for Spaces/Walls/Beams/markers, tier regex, default penalties
dotnet/
  Directory.Packages.props   pins BHoM / BHoM.Engine 10.0.0-alpha.5.0
  Routing.Helper/    .NET 9 console: stdin/stdout JSON-lines loop and --file CLI mode
  Routing.Engine/    RoutingGrid, PenaltyModel, ToBHoMGraph, TurnExpansion, CostMatrix, TourOrder,
                     LegRouter, TreeRouter, ToDucts (BHoM-style static classes)
  Routing.Tests/     xUnit: tiny layouts with known answers
tools/
  add-test-stops/    Node script (@itwin/core-backend): copies Arch/Arc Drawing.bim and adds routingStop markers
  dump-request/      Node script: opens a .bim snapshot, runs the same reader as the app, writes a RoutingRequest JSON
test-data/           Arc Drawing + stops.bim (generated, not committed), arc-request.json (committed)
```

`Routing.Engine` follows BHoM conventions (static partial `Create`/`Query`/`Compute`/`Convert`, `[Description]` attributes). That keeps the later move to a BHoM Toolkit easy.

## Phases

**Phase 0: setup and spikes.** These settle the unknowns. Do them first and change the plan if any fails.
1. Install pnpm 11, then run `iTwinStudio developer enable` (needs admin). Scaffold the `viewer` template and run it with `pnpm dev` + `pnpm start`.
2. **Spike A: process spawn and packaging.** Check that the Studio backend can `child_process.spawn` a .NET exe from the app's install folder and exchange JSON. Also check that `pnpm package` keeps `assets/helper/`. The Studio docs cover neither.
   - Fallback 1: a localhost HTTP helper that the user starts.
   - Fallback 2: in-process `node-api-dotnet`.
3. **Spike B: write and push.** Check the backend can, through `getActiveBriefcase()`:
   - run ECSQL
   - create a `PhysicalModel` + `SpatialCategory`
   - insert one `Generic:PhysicalObject` box
   - `saveChanges`
   - push through the collaboration app

   Fallback: write from the frontend through `BriefcaseConnection` + `EditTools`, or with a standalone Node script.
4. **Spike C: BHoM from NuGet, headless and bundled.**
   - A self-contained .NET 9 console using the NuGet `BHoM` + `BHoM.Engine` packages builds a 3×3 `Graph` of MEP `Node`s and runs `AStarShortestPath`.
   - Confirm that every loaded `BH.*` assembly path is in the publish folder, not ProgramData.
   - **Benchmark:** time A* on the test case's size (60 × 38 m) at 1 m and 2 m spacing, on both plain and direction-expanded grids. That sets the grid spacings and decides whether the fast cost-matrix solver is needed.

**Phase 1: contract and test data.**
- Write the JSON schemas and `routing.config.json`, pre-filled with the test case's mapping (classes, `arc.*` JSON paths, tier mapping, origin rules).
- **Use `Arch/Arc Drawing.bim` as the test case** instead of building a seed floor plan.
- `tools/add-test-stops` writes a copy with `routingStop` markers (`system: fire-protection`), each a `Generic:PhysicalObject` with `JsonProperties.arc`, matching User A's style:
  - one each in Open office, Workplace, Served zone and Support (`route` rooms)
  - one in Meeting suite (`conditional`)
  - one in Clean lab (`no-route`), to exercise the stop exception
- `tools/dump-request` produces `test-data/arc-request.json` from that copy. The helper can then be developed and tested without Studio. This also proves the reader logic before it runs inside the app.

**Phase 2: routing helper (C#).**
- RoutingGrid, PenaltyModel, ToBHoMGraph, TurnExpansion, LegRouter (BHoM A*/Dijkstra), CostMatrix, TourOrder, stitching and ToDucts. TreeRouter comes after loop mode works.
- xUnit tests on hand-checkable layouts:
  - a straight corridor
  - a forced detour around a prohibited room
  - an elbow-versus-penetration trade-off
  - a corridor preferred over a shorter route through a `High` room
  - a 3-stop order with a known best answer
  - a no-go-room stop exception
  - occupancy: the return leg doesn't run along the outbound leg, and a crossing costs `crossoverPenalty`
  - columns: no grid point inside a column footprint plus clearance
  - test case smoke test: `arc-request.json` routes from the riser outlet at (7, 18), avoids Clean lab and Secure archive except for the Clean lab stop, and the beam crossings fall as `beamPenetrationPenalty` rises
- A CLI mode (`--file`) that reads a request JSON, so it can be tested without Studio.

**Phase 3: Studio app.**
- **Backend:**
  - `imodelReader`: ECSQL using `Origin`, `Yaw`, `BBoxLow/High` for footprints and centrelines, plus markers and their properties. Real polygon extraction is a stretch goal.
  - `helperClient`: spawn from the install folder, request and response, timeout, restart if it crashes.
  - `ductWriter`: per merged segment, a `Box` (rectangular) or `Cone` (round) from `@itwin/core-geometry`, written into the "MEP Routing" model, with route metadata (service, leg, order, costs) in `jsonProperties` and `UserLabel`.
- **Frontend widget:**
  - pick the service type, mode (loop or tree), algorithm, grid spacings, penalties and duct size
  - Run, with progress per leg
  - results table (order, per-leg and total length and costs, elbows, penetrations, warnings, time)
  - viewer decorators: grid, numbered stops, path
  - "Commit option": write the ducts, save, then prompt to push and name the version

**Phase 4: handoff to User C.**
- Each option is a changeset plus a **Named Version** in User B's iModel, which is a copy of A's made with iModels API `fromiModelVersion`. Record which version of A it came from.
- Agree with User C on the per-option metadata they'll compare.

**Stretch goals:**
- several services routed one after another (HVAC, then sprinklers), with each run penalising the nodes earlier runs used
- vertical drops to each marker's real height
- the two-level (under or through beams) grid
- a fully turn-aware fast A*
- mapping ducts to BIS (custom schema mixing in `DistributionSystems:IDistributionFlowElement`)
- contributing a faster priority-queue A* and turn penalties to BHoM_Engine
- an `osx-arm64` helper build

## Open items to settle with others

- **User A:**
  - add `routingStop` markers (with `system` and an optional `sequence`), ideally as an element with a child `PipingPort`, like the origin
  - confirm the class names and `arc` JSON keys stay as in `Arc Drawing.bim`
  - the ceiling element sits inside the L2 slab (3.55–3.6 m): is that intended, and what is the real ceiling or void height? We default to routing at 3.15 m.
- **Engineering intent:** a loop (supply and return, or a ring main) versus a branching tree for each system. Fire-protection sprinkler mains are often trees or ring mains. Both are planned, with loop first.
- **Section sizes:** pipe or duct size per system and column clearance (we default to 0.15 m).
- **User C:** who creates the copy iModel and the Named Versions, and how options are compared.

## Verification

1. `dotnet test` on Routing.Tests (the known-answer layouts listed in Phase 2).
2. Helper CLI: `Routing.Helper --file contract/examples/seed-request.json` gives the expected stop order, path, cost and duct count.
3. Packaging: `pnpm package`, install the ZIP on a machine **without BHoM installed** (or with ProgramData BHoM inaccessible), then run a route.
4. In Studio (`pnpm dev` + `pnpm start` on an iModel created from `Arc Drawing + stops.bim`):
   - Check the loop leaves the riser outlet in Plant / riser, visits every fire-protection stop, comes back, and avoids Clean lab and Secure archive. The Clean lab stop is reached through the exception, with a warning.
   - Check the route uses the corridors and passages rather than cutting through `route` rooms, enters the Meeting suite only to reach its stop, and never passes through a column.
   - Raise `elbowPenalty` and check the number of elbows falls.
   - Raise `beamPenetrationPenalty` and check the number of beam crossings falls.
   - Switch to tree mode and compare total length.
5. Commit an option, push it, and confirm the changeset and Named Version appear on the iModel (portal or `GET /imodels/{id}/changesets`). Reopen it in Curtis and confirm the ducts show in the "MEP Routing" model.
