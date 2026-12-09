# Plan: BHoM duct routing service for iTwin Studio (User B)

## Context

Three people share a workflow:
- **User A** draws a single-floor layout (Spaces, Walls, Beams) in iTwin Studio / Curtis.
- **User B (us)** turns that iModel into a graph, runs BHoM shortest-path routing with penalties, and writes the resulting ductwork back as iModel elements.
- **User C** compares the options and their versions.

The aim is a working **hackathon demo**: one floor, one duct run, a custom (non-BIS) conversion, and a structure that can later become a proper BHoM Toolkit.

Decisions so far:
- BHoM runs in a **local .NET helper process**.
- The ducts go into a **separate iModel created as a copy of User A's**, inside an "MEP Routing" model.
- Route endpoints are **elements in the iModel**.
- Routing is on a **flat plane at ceiling-void height**, and crossing a beam or wall adds a penalty.
- The code lives in a **new repo**.

## The big picture: where, how, what languages

| Piece | Where it runs | Language / tech | Why |
|---|---|---|---|
| **Studio app (frontend)** | Inside Curtis (Electron renderer) | TypeScript + React, `@itwin/studio-apps-frontend-api`, `@itwin/appui-react` | Panel to set up the route, start it and show results |
| **Studio app (backend)** | Inside Curtis (Node 22/24 process) | TypeScript, `@itwin/studio-apps-backend-api` (`StudioHost.getActiveBriefcase()`), `@itwin/core-backend`, `@itwin/core-geometry` | Reads the iModel (ECSQL), runs the helper, writes duct elements |
| **Routing helper** | Same PC, child process started by the app backend | **C# .NET 9 console app** referencing `C:\ProgramData\BHoM\Assemblies\*.dll` (netstandard2.0, so compatible) | Builds the grid, BHoM `Graph`, `AStarShortestPath` / `DijkstraShortestPath`, penalties, then converts the result to `BH.oM.MEP.System.Duct` |
| **Data contract** | Shared between both sides | JSON Schema, with TS types and C# records | The "custom convert" layer. No BIS↔BHoM mapping yet |
| **iModel / versions** | iTwin Platform (cloud) | iModels API + Curtis collaboration app (`iTwinStudio apps install imodel-collaboration`) | Push changesets, add Named Versions per option for User C |

```
Curtis (iTwin Studio)
 ├─ Frontend (React widget) ──RPC/IPC──► Backend (Node, TS)
 │                                         │ 1. ECSQL: Spaces, Walls, Beams, endpoint markers
 │                                         │ 2. Build RoutingRequest JSON (metres)
 │                                         │ 3. Start child process, JSON over stdin/stdout
 │                                         ▼
 │                               Routing helper (.NET 9 + BHoM DLLs)
 │                                 grid → BHoM Graph → penalties → A*/Dijkstra
 │                                 → ShortestPathResult → MEP Ducts → RoutingResponse JSON
 │                                         │
 │                                         ▼
 │                                 4. Insert Generic:PhysicalObject ducts into the "MEP Routing" model
 │                                 5. saveChanges → push (collaboration app) → Named Version
 └─ Viewer shows the ducts, grid overlay and cost breakdown
```

**Transport choice:** use a **JSON-lines worker over stdin/stdout**. The backend starts it once and keeps it alive. That avoids ports, firewall prompts and authentication. A localhost HTTP version (ASP.NET minimal API) is the fallback if stdio proves awkward.

## Key technical findings (from the code)

- **BIS** is the base schema of every iModel. User A's elements are probably:
  - Spaces: `BuildingSpatial:Space`
  - Walls: `ArchitecturalPhysical:Wall`
  - Beams: `StructuralPhysical:Beam`
  - or all three as `Generic:PhysicalObject` with custom properties.

  The reader therefore uses a **config file** that maps the class and property names for each role.
- **BHoM A\*** (`BHoM_Engine/Analytical_Engine/Query/Graph/AStarShortestPath.cs`):
  - Edge cost is `RelationLength × Weight`, and the heuristic is straight-line distance. So **weights must be ≥ 1** for the heuristic to stay valid.
  - The search needs entities that implement `IElement0D`. **`BH.oM.MEP.System.Node`** (an `INode`, with `Position`) works through `Analytical_Engine/Query/Geometry.cs` `Geometry(this INode)`.
- **Dijkstra** (`DijkstraShortestPath.cs`) is non-spatial: length is counted as 1 per hop and cost uses weight only. Treat it as a comparison algorithm.
- **No turn awareness.** Cost is tracked per node, so **elbow penalties need a direction-expanded graph**: each grid point becomes one node per arrival direction (E/W/N/S). Straight edges cost the segment length, and switching direction costs `length + elbowPenalty`. The stock BHoM A* and Dijkstra then work unchanged.
- **Performance.** Each step runs `Relations.FindAll` plus a full `OrderBy`, which is roughly O(V·E). Keep the expanded graph to a few thousand nodes for the demo (grid of 300–500 mm, clipped to the floor's extent).
- **Shared state.** Static fields (`m_Fragments`, `m_GeometricGraph`) mean **one route at a time** per helper process. That's fine for a single worker.
- **Output objects:**
  - `ShortestPathResult.Curves` gives the polyline (A* only).
  - Merge collinear segments, then turn each run into a `BH.oM.MEP.System.Duct` (`StartPoint`, `EndPoint`, `SectionProperty`).
  - Count elbows and penetrations for the results panel.

## Routing model (inside the helper)

1. **Grid.** Square grid at `spacing` over the floor's extent, at elevation `z = ceilingVoidHeight`. Each node is a `BH.oM.MEP.System.Node`, tagged with its containing Space and that Space's preference.
2. **Room preference to node or edge weight multiplier:**
   - `High` = 1.0
   - `Low` = configurable (default 3.0)
   - `Prohibited` = node removed (`Graph.RemoveEntity`, or simply never created)
   - An edge takes the higher multiplier of its two end nodes.
3. **Walls and beams.** Reduce each to a centreline. An edge that crosses a wall line gets `+ wallPenetrationPenalty`. An edge that crosses a beam line gets `+ beamPenetrationPenalty`. Crossing is tested with a 2D segment intersection.
4. **Elbows.** Use the direction-expanded graph as above, with `elbowPenalty` added on any change of direction.
5. **Endpoints.** Snap each endpoint marker element to its nearest valid grid node. Start and end are virtual nodes joined to all four direction copies at zero cost.
6. **Solve.** Run with `algorithm ∈ {AStar, Dijkstra}` from BHoM. A stretch goal is our own heap-based, turn-aware A* behind the same interface, for benchmarking.
7. **Result.** Return:
   - the polyline
   - length
   - total cost and its breakdown (length, elbows, penetrations, room penalty)
   - nodes visited
   - solve time
   - the list of ducts

   All penalties come from the request, so User C can compare runs with different settings.

## Repo layout (new repo: `C:\Users\pnugent\Documents\GitHub\iTwinRouting_Toolkit`)

```
contract/            routing-request.schema.json, routing-response.schema.json, example JSON
studio-app/          scaffolded with: npx @itwin/studio-apps-cli@latest apps init --template=viewer
  backend/           index.ts (activateBackend), imodelReader.ts, helperClient.ts, ductWriter.ts
  frontend/          index.tsx, RoutingWidget.tsx (config, run, results), decorators for grid/path
  common/            contract TS types, RPC/IPC interface
  routing.config.json  class/property mapping for Spaces/Walls/Beams/endpoints + default penalties
dotnet/
  Routing.Helper/    .NET 9 console: stdin/stdout JSON-lines loop
  Routing.Engine/    GridBuilder, PenaltyModel, TurnExpandedGraph, Solve, ToDucts (BHoM-style static classes)
  Routing.Tests/     xUnit: tiny graphs with known answers
tools/seed-imodel/   script or dev command that writes a test floor plan following our contract
```

`Routing.Engine` follows BHoM conventions (static partial `Create`/`Query`/`Compute`/`Convert`, `[Description]` attributes). That keeps the later move to a BHoM Toolkit easy.

## Phases

**Phase 0: setup and spikes.** These settle the three unknowns. Do them first and change the plan if any fails.
1. Install pnpm 11, then run `iTwinStudio developer enable` (needs admin). Scaffold the `viewer` template and run it with `pnpm dev` + `pnpm start`.
2. **Spike A: process spawn.** Check that the Studio backend can `child_process.spawn` a .NET exe and exchange JSON. The Studio docs don't cover it.
   - Fallback 1: a localhost HTTP helper that the user starts.
   - Fallback 2: in-process `node-api-dotnet`.
3. **Spike B: write and push.** Check the backend can, through `getActiveBriefcase()`:
   - run ECSQL
   - create a `PhysicalModel` + `SpatialCategory`
   - insert one `Generic:PhysicalObject` box
   - `saveChanges`
   - push through the collaboration app

   Fallback: write from the frontend through `BriefcaseConnection` + `EditTools`, or with a standalone Node script.
4. **Spike C: BHoM headless.** A .NET 9 console builds a 3×3 `Graph` of MEP `Node`s and runs `AStarShortestPath`. It must confirm that `RunExtensionMethod` resolves `Geometry(INode)` (assemblies loaded from ProgramData).

**Phase 1: contract and test data.**
- Write the JSON schemas and `routing.config.json`.
- Build a seed floor plan (about 6 rooms, a corridor, walls, 2 beams, source and target markers) in our copy iModel. Store the enum and endpoint roles as properties, ideally in a tiny custom `BHRouting` ECSchema, which we then offer to User A as the proposed contract.

**Phase 2: routing helper (C#).**
- GridBuilder, PenaltyModel, TurnExpandedGraph, the BHoM A*/Dijkstra wrappers, and ToDucts.
- xUnit tests on hand-checkable layouts: a straight corridor, a forced detour around a prohibited room, an elbow-versus-penetration trade-off.
- A CLI mode that reads a JSON file, so it can be tested without Studio.

**Phase 3: Studio app.**
- **Backend:**
  - `imodelReader`: ECSQL using `Origin`, `Yaw`, `BBoxLow/High` for footprints and centrelines. Real polygon extraction is a stretch goal.
  - `helperClient`: spawn, request and response, timeout.
  - `ductWriter`: per merged segment, a `Box` (rectangular) or `Cone` (round) from `@itwin/core-geometry`, written into the "MEP Routing" model, with route metadata in `jsonProperties` and `UserLabel`.
- **Frontend widget:**
  - pick the algorithm, grid spacing, penalties and duct size
  - Run, with a progress indicator
  - results table (length, cost breakdown, elbows, penetrations, time)
  - a viewer decorator to toggle the grid and path
  - "Commit option": write the ducts, save, then prompt to push and name the version

**Phase 4: handoff to User C.**
- Each option is a changeset plus a **Named Version** in User B's iModel, which is a copy of A's made with iModels API `fromiModelVersion`. Record which version of A it came from.
- Agree with User C on the per-option metadata they'll compare.

**Stretch goals:**
- multiple runs in sequence, removing used nodes
- the two-level (under or through beams) grid
- the custom fast turn-aware A*
- mapping ducts to a BIS MEP domain schema
- contributing a faster priority-queue A* and turn penalties to BHoM_Engine

## Open items to settle with others

- **User A:** the actual classes and properties, the enum spelling (we assume `High` / `Low` / `Prohibited`; the brief says "low" twice), and the endpoint marker type.
- **Duct section:** round or rectangular, default size, and the ceiling-void elevation.
- **User C:** who creates the copy iModel and the Named Versions, and how options are compared.

## Verification

1. `dotnet test` on Routing.Tests (known-answer graphs, including elbow and penetration trade-offs).
2. Helper CLI: `Routing.Helper --file contract/examples/seed-request.json` gives the expected path, cost and duct count.
3. In Studio (`pnpm dev` + `pnpm start` on the seed iModel):
   - Run the route and check the path avoids the prohibited room.
   - Raise `elbowPenalty` and check the number of elbows falls.
   - Raise `beamPenetrationPenalty` and check the number of beam crossings falls.
4. Commit an option, push it, and confirm the changeset and Named Version appear on the iModel (portal or `GET /imodels/{id}/changesets`). Reopen it in Curtis and confirm the ducts show in the "MEP Routing" model.