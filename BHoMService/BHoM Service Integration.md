# Plan: BHoM duct routing service for iTwin Studio (User B)

## Context

Three people share a workflow:
- **User A** draws a single-floor layout (Spaces, Walls, Beams, and marker elements) in iTwin Studio / Curtis.
- **User B (us)** turns that iModel into a graph, runs BHoM shortest-path routing with penalties, and writes the resulting ductwork back as iModel elements.
- **User C** compares the options and their versions.

The aim is a working **hackathon demo**: one floor and one service run. The run starts at the plant room, visits several required stops (HVAC terminals, sprinklers), prefers corridors, avoids no-go rooms, and returns to the plant room. It uses a custom (non-BIS) conversion and is structured so it can later become a proper BHoM Toolkit.

**Test case:** the live iModel **"Arc Drawing - BHoM routing"** in the iTwin "Test", which User A edits directly. It was created from `Arch/Arc Drawing.bim`, User A's "Fire protection routing sample" with 12 routing stops. Offline tests use a local snapshot of it (see "Test case" below). The `.bim` copy is no longer the test case.

**Status:** Phase 0 is done. Spikes A, B and C are all a go, including inside Curtis, and the push from our backend works. Evidence and timings are in `phase0-results.md`. Phase 1 is done: the request and response contract, `routing.config.json`, the reader and the committed test request `test-data/arc-request.json` (see "Data contract", "Routing configuration" and "Test case"). Phase 2 is done: `Routing.Helper` routes `test-data/arc-request.json` in loop mode, visiting all 12 stops and returning to the riser, and the app's `build:helper` and `HelperClient` now use it (see "Phases → Phase 2"). Phase 3, the Studio app, is under way: chunks 3.1 (no diagonal links or spurs), 3.2 (progress and timeouts), 3.3 (the backend `route`), 3.4 (the `RoutingWidget`), 3.5 (the viewer decorators) and 3.6 (the duct writer) are done, and 3.7 (the commit option) was replaced by a decision to push from Studio's Version control tab. Its chunks, status and the decisions taken at the end of Phase 2 are under "Phases → Phase 3".

Decisions so far:
- BHoM runs in a **local .NET helper process** that **ships inside the Studio app**. BHoM comes from **NuGet**, not from `C:\ProgramData\BHoM`.
- The ducts go into a **separate iModel created as a copy of User A's**, inside an "MEP Routing" model.
- **Marker elements** in the iModel mark the source, the return and the stops. User A places a marker where the duct must plug into each room.
- Routing is on a **flat plane at ceiling-void height**. Crossing a beam or wall adds a penalty.
- **The beam penetration penalty is a user input** in the panel. So are the wall, elbow and room-tier values.
- **Columns are no-go**: grid points inside a column's footprint (plus clearance) are never created.
- **Room tiers come from User A's existing data**: `routeClassification` on the `ArcRouting.SpaceRouting` aspect, plus `spaceUse`. No extra tier value is needed, and an Unclassified Space is treated as `Low`.
- The code lives in `bentley_hackathon_itwins/BHoMService`. Work stays on `main`; commits are made by hand, not by the agent.

## The big picture: where, how, what languages

| Piece | Where it runs | Language / tech | Why |
|---|---|---|---|
| **Studio app (frontend)** | Inside Curtis (Electron renderer) | TypeScript + React, `@itwin/studio-apps-frontend-api`, `@itwin/appui-react` | Panel to set up the run, start it and show results |
| **Studio app (backend)** | Inside Curtis (Node 22/24 process) | TypeScript, `@itwin/studio-apps-backend-api` (`StudioHost.getActiveBriefcase()`), `@itwin/core-backend`, `@itwin/core-geometry`. Frontend↔backend calls use an `IpcHandler` on `StudioHost.appChannel("routing")` | Reads the iModel (ECSQL), runs the helper, writes duct elements |
| **Routing helper** | Same PC, child process started by the app backend, shipped in the app package | **C# .NET 9 console app**, self-contained publish, BHoM from NuGet (`BHoM`, `BHoM.Engine`, netstandard2.0) | Builds the grid and BHoM `Graph`, orders the stops, runs `AStarShortestPath` / `DijkstraShortestPath` per leg, converts the result to `BH.oM.MEP.System.Duct` |
| **Data contract** | Shared between both sides | JSON Schema, with TS types and C# records | The "custom convert" layer. No BIS↔BHoM mapping yet |
| **iModel / versions** | iTwin Platform (cloud) | `BriefcaseDb.pushChanges` from our backend, using Studio's sign-in; iModels API for Named Versions. The collaboration app isn't needed | Push changesets, add Named Versions per option for User C |

```
Curtis (iTwin Studio)
 ├─ Frontend (React widget) ──RPC/IPC──► Backend (Node, TS)
 │                                         │ 1. ECSQL: Spaces, Walls, Beams, markers (Source/Return/Stop)
 │                                         │ 2. Build RoutingRequest JSON (metres)
 │                                         │ 3. Spawn <app>/dist/assets/helper/win-x64/Routing.Helper.exe (resolveAssetPath)
 │                                         │    JSON over stdin/stdout
 │                                         ▼
 │                               Routing helper (.NET 9 + bundled BHoM DLLs)
 │                                 grid → cost matrix → stop order → per-leg BHoM A*
 │                                 → ShortestPathResults → stitched loop → MEP Ducts → RoutingResponse
 │                                         │
 │                                         ▼
 │                                 4. Insert Generic:PhysicalObject ducts into the "MEP Routing" model (one EditTxn)
 │                                 5. saveChanges → pushChanges (our backend) → Named Version
 └─ Viewer shows the ducts, grid overlay, stop order and cost breakdown
```

**Transport choice:** use a **JSON-lines worker over stdin/stdout**. The backend starts it once and keeps it alive. That avoids ports, firewall prompts and authentication. Logs go to stderr so stdout carries only responses. A localhost HTTP version (ASP.NET minimal API) is the fallback if stdio proves awkward.
- Proven in Phase 0 outside Curtis: the backend's `HelperClient` spawns the published exe and matches responses to requests by `id`, and the worker survives a malformed line.
- Measured: the first request takes about 55 ms (JIT warm-up), later ones about 1 ms. Process start is 0.3 s warm and about 2 s on the very first run (likely a Defender scan of the new files).
- In Curtis, the first click after a fresh build took **15.8 s** round trip, while the search itself took 140 ms. Almost all of it was the helper loading BHoM's assemblies from a folder of newly built files.
  - Phase 3 starts the helper when the app activates, so this happens before the user's first run.

## Packaging: running from Curtis without your local BHoM install

**Can Curtis call it? Yes, as long as the helper ships inside the app package.** A Studio app is installed from a ZIP (`pnpm package`, then `iTwinStudio apps install`).
- The backend finds the helper with `StudioHost.resolveAssetPath("assets/helper/win-x64/<exe>")`, which points at `<app>/dist/assets/...`. If that fails, it falls back to `getLocations().appInstallationDir/<appId>/dist/...`.
  - **For a local app, Curtis returns a relative path** (`dist\assets\...`, relative to Curtis's working folder).
  - Always `path.resolve` it before spawning. `spawn` resolves a relative command against its `cwd` option, so a relative path fails with `ENOENT`.
- **The helper must be under `dist/`.** The template's `.npmignore` whitelists only `dist/**`, `README.md`, `package.json` and `frontend/assets/*`, so a top-level `assets/helper/` would be dropped from the ZIP. `apps build --copy assets` copies it into `dist/assets/`.
- `apps package --externalAssets` (alpha) is not used: it puts files next to `package.json`, where `resolveAssetPath` doesn't look.
- Spike A showed the packaged helper runs from the extracted ZIP. Still to confirm: spawning from inside Curtis.

**Why not reference `C:\ProgramData\BHoM\Assemblies`:**
- It only works on machines where BHoM is installed, at a compatible version.
- A BHoM update could break the app without warning.
- It can't be built on CI or on anyone else's machine.

**Use NuGet instead.** Checked on nuget.org:
- The `BHoM` package contains all 31 oM DLLs, including `BHoM`, `Analytical_oM`, `MEP_oM`, `Geometry_oM` and `Spatial_oM`.
- The `BHoM.Engine` package contains all 30 Engine DLLs, including `BHoM_Engine`, `Analytical_Engine`, `MEP_Engine`, `Geometry_Engine`, `Spatial_Engine` and `Serialiser_Engine`. It also pulls in `CompareNETObjects`, `MongoDB.Bson`, `Mono.Reflection`, `Microsoft.Windows.Compatibility` and `Microsoft.CSharp`.
- All target netstandard2.0.
- **Caveat:** v10 is only out as prereleases. The latest is `10.0.0-alpha.5.0` (published 2026-12-04), and the last stable release, `6.3.0`, is old. Move to `10.0.0` once it's released.
- **Pinning, in place:**
  - `dotnet/Directory.Packages.props` uses central package management and pins both packages to `[10.0.0-alpha.5.0]`.
  - `dotnet/Directory.Build.props` sets `RestorePackagesWithLockFile`, and `RestoreLockedMode` when `ContinuousIntegrationBuild=true`.
  - `dotnet/nuget.config` clears machine-level feeds and uses nuget.org only.
  - `dotnet/global.json` pins SDK 9.0.321 (`latestFeature`).

**Publish settings:**
- `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false` produces a folder with the exe, the BHoM DLLs and the .NET runtime. The target machine needs neither BHoM nor .NET installed.
- **Size:** about **90 MB in 291 files**. The app ZIP is about **40 MB**.
- **No single-file publish and no trimming.** BHoM's reflection relies on `Assembly.Location` and on finding extension methods by reflection, and both settings break that.
- At startup the helper calls `BH.Engine.Base.Compute.LoadAllAssemblies(AppContext.BaseDirectory)`, so `RunExtensionMethod` (used by A* to get node positions) finds the bundled Analytical_Engine. `Global.ExtractLoadedAssemblies` indexes whatever is loaded in the process, so ProgramData isn't needed.
  - Confirmed by Spike C: all 61 loaded BHoM assemblies and the .NET runtime come from the publish folder, and none from ProgramData.
  - BHoM_Engine only falls back to the default `…\BHoM\Assemblies` folder when no folder is passed, so always pass one.

**Build pipeline** (in `studio-app/package.json`):
- `build:helper` clears `studio-app/assets/helper/win-x64/`, then runs `dotnet publish` of `Routing.Helper` into it. It passes no `-r`: the win-x64 runtime comes from `Routing.Helper.csproj`, because `-r` on the command line would also restore `Routing.Engine` for win-x64 and rewrite its lock file. That folder is git-ignored. A licence notice belongs one level up, in `assets/helper/`, where the clear doesn't reach it.
- `build` runs `build:helper`, then `studio-apps-cli apps build ... --copy assets`, which copies the helper into `dist/assets/helper/win-x64/`.
- `dev` is the same watch build with `--copy assets`. It doesn't republish the helper, so run `pnpm build:helper` after changing C#.
- `pnpm package` then zips `dist/`, so a Windows CI runner can produce the installable ZIP.
- Run all of these in `studio-app/`, or from the repo root with `pnpm --dir BHoMService/studio-app <script>`.

**Other notes:**
- **Licence:** BHoM is LGPL-3.0. Shipping its DLLs is fine as long as the licence notice goes with them. The ZIP doesn't include one yet: add `assets/helper/THIRD-PARTY-NOTICES.txt` before sharing it.
- **macOS:** Studio runs on macOS too. Adding an `osx-arm64` publish later should work, since BHoM is netstandard2.0, but it's untested. Note that the Studio CLI writes ZIP entries with backslash separators.
- **Corporate laptops:** an unsigned exe started by the app may be blocked by Defender or AppLocker. Test on a colleague's machine early; code signing can come later. On this machine it wasn't blocked, but the first launch of a new build took about 2 s against 0.3 s afterwards.
- **Template versions:** the viewer template pins `@itwin/core-*` 5.15.2 and AppUI 5.37.1. Studio 1.15.2 runs iTwin.js 5.15.1 and AppUI 5.36.0, so the build warns about this. The backend bundle uses Studio's copies at runtime, so only typings differ. Pin down to Studio's versions if anything misbehaves in Curtis.

## Key technical findings (from the code)

- **BIS** is the base schema of every iModel. Checked in `bis-schemas`:
  - **Spaces:** `BuildingSpatial:Space` (base `SpatialComposition:Space`). It can be linked to a `BuildingSpatial:SpaceType` via `SpaceIsOfType`, which is a natural place for a "Corridor" type. Note that the schema is marked `NotForProduction`.
  - **Walls:** `ArchitecturalPhysical:Wall` or `StructuralPhysical:Wall`.
  - **Beams:** `StructuralPhysical:Beam`.
  - **No building-ductwork class** exists in the common or discipline layers. There are only the `DistributionSystems` mix-ins (`IDistributionFlowElement`, `DistributionPort`) and Plant-application HVAC classes. So `Generic:PhysicalObject` is the right output for now. A small custom schema that mixes in `IDistributionFlowElement` is the stretch path.
  - The test case confirms User A uses these real BIS classes, but stores the routing data in each element's **JSON properties** (`JsonProperties.arc.*`), not in schema properties. The reader uses a **config file** that maps the class, JSON path and values for each role, so changes on User A's side don't need code changes.
- **BHoM A\*** (`BHoM_Engine/Analytical_Engine/Query/Graph/AStarShortestPath.cs`):
  - Edge cost is `RelationLength × Weight`, and the heuristic is straight-line distance. So **weights must be ≥ 1** for the heuristic to stay valid. Corridors therefore get the **base weight of 1.0** and every other room is a multiplier above it.
  - The search needs entities that implement `IElement0D`. **`BH.oM.MEP.System.Node`** (an `INode`, with `Position`) works through `Analytical_Engine/Query/Geometry.cs` `Geometry(this INode)`. Confirmed in Spike C.
  - A `Graph` can be built directly: fill `Entities` (Guid → node) and add one `Relation { Source, Target, Weight }` per direction. Relations are directed, so an undirected edge needs two. No `Curve` is needed; the length comes from the node positions.
  - **`ShortestPathResult.Cost` is wrong whenever edge weights differ.** The search stores each edge's cost on the target node, where later expansions overwrite it, and the result sums the predecessor's stale value. On the 1 m turn-expanded grid it reported 210 against a true optimum of 98.
  - **The paths themselves are optimal.** Relaxation uses the freshly written value, and a reference heap-based Dijkstra on the same graphs (uniform, turn-expanded and randomly weighted) matched every path. So use `Path`, `Relations` and `Curves`, but **recompute cost as Σ length × weight over `Relations`**. Worth reporting upstream.
- **Dijkstra** (`DijkstraShortestPath.cs`) is non-spatial: length is counted as 1 per hop and cost uses weight only. Its `Cost` has the same stale-value bug. Treat it as a comparison algorithm.
- **No turn awareness.** Cost is tracked per node, so **elbow penalties need a direction-expanded graph**: each grid point becomes one node per arrival direction (E/W/N/S). Straight edges cost the segment length, switching direction costs `length + elbowPenalty`, and reversing isn't allowed. The stock BHoM A* and Dijkstra then work unchanged.
  - Confirmed in Spike C: the plain grid gives staircase routes (73 elbows corner to corner at 1 m), while the expanded grid gives the single-elbow L.
  - Virtual start and end nodes join the direction copies of the terminal points.
- **Performance.** Each step runs `Relations.FindAll` plus a full `OrderBy`, which is roughly O(V·E). Measured on 60 × 38 m, corner to corner (the worst case), in a Release build:

  | Grid | Nodes | A* time |
  |---|---|---|
  | plain 2 m | 570 | 10–15 ms |
  | plain 1 m | 2,280 | ~150 ms |
  | turn-expanded 2 m | 2,282 | ~0.2 s |
  | turn-expanded 1 m | 9,122 | ~1.8 s |

  This is fast enough to keep BHoM as the only solver. See the speed controls under "Multi-stop routing".
- **Writing to the iModel (iTwin.js 5.9+).** Direct `Model.insert(db, …)`, `db.elements.insertElement` and `db.saveChanges` are deprecated, and the iTwin.js lint rejects them. Use one `withEditTxn(db, description, txn => …)` per commit: it saves on success and abandons on any throw. Take shared locks on the parent Subject and the dictionary first. That's a no-op on optimistic-locking iModels and required on pessimistic ones. Proven on a standalone copy in Spike B.
  - In iTwin.js 5.15 `withEditTxn`, `EditTxn` and the `txn` overloads of `PhysicalModel.insert` / `SpatialCategory.insert` are **beta**. The Studio build warns about them, but they're the only alternative to the deprecated calls, so accept the warnings.
- **Shared state.** Static fields (`m_Fragments`, `m_GeometricGraph`) mean **one search at a time** per helper process. Legs therefore run one after another.
- **Output objects:**
  - `ShortestPathResult.Curves` gives each leg's polyline (A* only).
  - Merge collinear segments, then turn each run into a `BH.oM.MEP.System.Duct` for air systems or a `BH.oM.MEP.System.Pipe` for water systems such as fire protection, chosen by the marker's `system` value. Both have `StartPoint`, `EndPoint` and `SectionProperty`.
  - Count elbows and penetrations for the results panel.

## Test case: "Arc Drawing - BHoM routing" (live iModel)

The iModel `0bbafb07-5647-40e1-8cbb-bf393844055b` in the iTwin "Test". It was created in Phase 0 from `Arch/Arc Drawing.bim` (User A's commits "Added Routing Stop Elements" and "Added Secondary Structure"), and **User A now edits it live**. Single floor (L1), 60 × 38 m.

**Offline snapshot for tests and tools.** `tools/snapshot-briefcase` copies the local briefcase that Curtis keeps (`%LOCALAPPDATA%\iModelJs\imodels\<id>\briefcases\Studio\`, plus its `-wal`) to `test-data/Arc Drawing - live.bim` and converts the copy to standalone.
- It needs no token and makes no iTwin Platform call, but Curtis must have opened the iModel and pulled the changes you want.
- The jest expectations are pinned to the snapshot they were written against, currently **changeset 7** (`4cebc101…`). After refreshing the snapshot, a failing test means User A's data changed.
- `tools/dump-request` writes `test-data/arc-request.json` from the snapshot, using the app's own reader and config. The file is committed, so the helper can be built and tested without Studio or the snapshot. A jest test fails when the file no longer matches what the reader gives, so regenerate it after changing the reader, the config or the snapshot.
- The `Arc Drawing - copy.bim` of the original file is now used only by the reader's JSON-fallback test (an iModel without the `ArcRouting` schema).

**Changes in the live iModel since `Arc Drawing.bim`** (changeset 7):
- A new schema **`ArcRouting` 1.0.0** adds the `SpaceRouting` aspect (an `ElementUniqueAspect`, owned through `SpaceOwnsRouting`) on all 25 Spaces. Its properties are `routeClassification` and `ClassifiedBy`. It's the "Space Routing" group in the Properties panel.
  - `routeClassification` uses the **strict string enumeration `RoutingClassification`**: `route` ("Route allowed"), `conditional` ("Conditional") and `no-route` ("No route").
  - Unclassified is not a value, so an unclassified Space has an empty property or no aspect.
  - `JsonProperties.arc.routeClassification` is still kept in step (all 25 agree). `spaceUse` exists only in `JsonProperties.arc`.
- **Open office is now `no-route`** (`ClassifiedBy` "Arc manual edit"), so S3 is in a no-route Space.
- 2 `ArchitecturalPhysical:Furniture` elements (a chair in Open office and a table in Clean lab) and our 2 Phase 0 "Spike B test box" elements. Neither is needed for routing.
- Walls, Beams, Columns and the 26 marker elements are unchanged.

**Models:** "Arc Physical" (`PhysicalModel`) and "Arc Spatial" (`SpatialLocationModel`).

**Schemas present:** ArchitecturalPhysical, StructuralPhysical, BuildingSpatial, SpatialComposition, PipeworkPhysical, DistributionSystems, Generic, AecUnits, and `ArcRouting` in the live iModel.

| Role | BIS class | Count | Data under `JsonProperties.arc` | Geometry |
|---|---|---|---|---|
| Space | `BuildingSpatial:Space` | 25 | `spaceUse` (`corridor` / `room`), `routeClassification` (`route` / `conditional` / `no-route`), `area`, `name`, `storeyElementId` | rectangles, z 0–3.6 |
| Space routing | `ArcRouting:SpaceRouting` aspect (live iModel) | 25 | none: schema properties `routeClassification` (enumeration as above) and `ClassifiedBy` | none |
| Wall | `ArchitecturalPhysical:Wall` | 49 | `thickness` 0.2, `height` 3.6 | full height, axis-aligned, 1.5 m gaps for doorways |
| Beam | `StructuralPhysical:Beam` | 11 | `width` 0.3, `depth` 0.6, `tier`, `gridLabel` A–K | all run N–S at x = 0, 6, … 60, full depth, z 3.0–3.6 |
| Column | `StructuralPhysical:Column` | 44 | `size` 0.35, `gridRef` (e.g. `B/2`) | at grid intersections, full height |
| Routing origin | `PipeworkPhysical:Valve` "FP riser – L1" | 1 | `arcRole: routingOrigin`, `system: fire-protection`, `outlet: [7,18,1]` | small box at (7, 18, 0.8–1.0), Placement origin left at 0,0,0 |
| Routing outlet | `PipeworkPhysical:PipingPort` (child of the Valve) | 1 | `arcRole: routingOutlet`, `system: fire-protection` | Placement origin (7, 18, 1.0), no geometry |
| Routing stop | `PipeworkPhysical:Valve` "S1"–"S12" | 12 | `arcRole: routingStop`, `system: fire-protection`, `spaceId` (matches a Space's `arc.spaceId`), `routingStopId`, `inlet: [x, y, 1]`. No `sequence` | small box, z 0.8–1.0, Placement origin left at 0,0,0 |
| Stop inlet | `PipeworkPhysical:PipingPort` (child of each stop Valve) | 12 | `arcRole: routingStopInlet`, `system: fire-protection` | Placement origin = inlet point, no geometry |
| Slab / Ceiling | `StructuralPhysical:Slab` ×2, `ArchitecturalPhysical:Ceiling` | 3 | `thickness`, `ceilingBelow` | L2 slab z 3.3–3.6; ceiling z 3.55–3.6 |
| Grid lines | `BisCore:VolumeElement` | 15 | `arcRole: grid`, `label`, `axis` | not needed for routing |
| Storeys | `BuildingSpatial:RegularStory` | 2 | `code` L1/L2, `elevation`, `height` | |

**Reading rules:**
- All placements have origin 0,0,0, Yaw 0 and bounding boxes in world coordinates, so the **bounding box is the exact footprint**. Polygon extraction isn't needed for this file.
  - `imodelReader` still applies each element's Placement (origin, yaw, pitch, roll) to its local bounding box, so turned box-shaped elements read correctly too. A tilted element gets a `notLevel` warning, and one with no geometry is skipped with a `noGeometry` warning.
- **Wall and beam centrelines** come from the bounding box's long axis. The width is the `arc` value (`thickness` or `width`), or the box's short side when that's missing.
- Read from the live snapshot (changeset 7): the 25 Space footprints tile the 60 × 38 m floor exactly (16 preferred, 4 high, 2 low, 3 prohibited). 10 Spaces carry `arc.spaceId`: the 8 rooms and the 2 cross corridors.
- **Space tiers come from the `ArcRouting.SpaceRouting` aspect**, which is User A's source of truth. `spaceUse` still comes from `JsonProperties.arc`.
  - A Space that has the aspect uses it, even when the property is empty.
  - Only a Space with no aspect falls back to `arc.routeClassification` (warning `spaceFieldFallback`).
  - An iModel without the `ArcRouting` schema gives one `aspectClassMissing` warning and uses the JSON values. The old `.bim` copy is tested this way (16 / 5 / 2 / 2).
- **The origin marker is the Valve + PipingPort pair.** The Valve (`routingOrigin`) identifies the equipment and the system. Its child PipingPort (`routingOutlet`) is the exact connection point, and is the BIS `DistributionPort` concept. Take the position from the port's Placement origin. If there's no port, fall back to the Valve's `outlet` property, then to its bounding-box centre. Never use the Valve's Placement origin, which is 0,0,0.
- **Stop markers follow the same pattern.** The Valve has `routingStop` and its child PipingPort has `routingStopInlet`. Take the position from the port's Placement origin, then the Valve's `inlet`, then its bounding-box centre. Find the Space by point-in-footprint; `spaceId` is only a cross-check, because only some Spaces (rooms and the two cross corridors) carry `arc.spaceId`.
- **Select markers by `arcRole`, never by class alone.** 13 Valves now share the class. ECSQL: `json_extract(JsonProperties, '$.arc.arcRole') = 'routingStop'`. Markers of other systems (`arc.system`) are ignored.
- **The FP riser is both start and end.** There is no `routingReturn` marker, so the request has no `return` and the loop closes at the riser's outlet port.
- Read from the live snapshot (`buildRoutingRequest`):
  - The origin is at (7, 18, 1) in Plant / riser.
  - All 12 stops are positioned by their inlet ports, at z = 1.0, and each lies in the Space its `arc.spaceId` names.
  - The only warnings are three `stopInProhibitedSpace`, for S1, S2 and S3.
  - `stopId` is `arc.routingStopId` (e.g. `routing-stop-44-mxg0am1y`), and the label "S1" is the stop's `name`.
  - Marker warnings: `markerPositionFallback` (no port), `markerNoPosition`, `markerOutsideSpaces`, `markerSpaceMismatch` (`arc.spaceId` disagrees with the footprint; the footprint wins) and `stopNoId`. A missing origin, more than one origin or return, or no stops throws an error.

**Mapping to routing tiers:**

| `spaceUse` + `routeClassification` | Tier | Spaces in the sample |
|---|---|---|
| `corridor` + `route` | Preferred | perimeters, cross corridors, passages |
| `room` + `route` | High | Plant / riser, Workplace, Support, Served zone |
| `conditional` | Low | Meeting suite, Meeting rooms |
| `no-route` | Prohibited | Clean lab, Secure archive, Open office (since changeset 7) |
| Unclassified: empty, no aspect, or any other value | Low (`unclassifiedTier`) | none at changeset 7 |

These rules are the `spaces.tierRules` in `routing.config.json`, tried in order, over the named `spaces.fields`. They match the enumeration's stored codes, not its labels ("Route allowed" is `route`). A Space that matches none is **Unclassified**: it gets `unclassifiedTier` (`low`, User B's decision), and the reader adds a `spaceUnclassified` warning.

**What the sample tells us:**
- **12 stop markers exist**, so no extra test stops are needed:

  | Tier | Stops |
  |---|---|
  | `route` rooms | S5 Workplace, S6 Served zone, S7 Support |
  | `conditional` | S4 Meeting suite, S8 Meeting rooms |
  | corridors | S9 and S12 South cross corridor, S10 and S11 North cross corridor |
  | **`no-route`** | **S1 Clean lab**, **S2 Secure archive** and **S3 Open office**, which exercise the stop exception three times |
- **Beams cross every east–west route**, once every 6 m. The north–south passages (x 0–2, 19–21, 37–39, 58–60) are free of beams. That makes the beam penetration penalty (`penalties.beamPenetration`) the most influential user input, and it's worth demoing a sweep of it.
- **Height.** Beam soffits are at 3.0 m and the L2 slab soffit at 3.3 m. The ceiling element (3.55–3.6) sits inside the slab, which looks like a modelling slip, so there's no clear void below the beams. **Default routing height: 3.15 m** (in the beam zone, consistent with the penetration model). It's a user input. The origin outlet is at 1.0 m, so the route needs a vertical rise from 1.0 m to the routing height.
- **The system is `fire-protection`**, so the output is pipework (`BH.oM.MEP.System.Pipe`), not ductwork.

## Routing model (inside the helper)

Penalty names in this section map to the contract's `penalties` fields: `wallPenetrationPenalty` is `wallPenetration`, `beamPenetrationPenalty` is `beamPenetration`, `elbowPenalty` is `elbow`, `crossoverPenalty` is `crossover`.

1. **Base grid (`GridModel`, `BH.oM.Routing`)**, built by `Create.GridModel(request, spacing)` once per spacing: the matrix spacing and the leg spacing. The contract already uses the name `RoutingGrid` for the grid settings.
   - A square grid at `spacing` over the floor's extent, at elevation `z = routingHeight`. **The default for the test case is 1.0 m, offset by half a spacing** (points at x = 0.5, 1.5, …), so points sit inside spaces rather than on their edges, and walls and beams fall cleanly between points. That's about 2,300 points, or about 9,000 in the turn-aware version.
   - **Columns are no-go.** Points within a column footprint plus `columnClearance` (default 0.15 m) are never nodes. Only columns whose `zMin`–`zMax` contains the routing height count. Points outside every Space, or in a `Prohibited` Space, aren't nodes either. A stop inside a prohibited Space reaches the grid by a spur instead (see "Stops in no-go rooms").
   - Each point records its Space (`SpaceIndex`, or -1 outside every Space, kept even when the point isn't a node) and whether it is a node (`IsNode`). The tier comes from the Space. Spaces are tested in plan only.
   - A point strictly inside a Space belongs to it. A point on a shared edge (possible only without the half-spacing offset) belongs to a routable Space in preference to a prohibited one. Containment and distance use BHoM's `IsContaining(Polyline, …)` and `Distance(Point, Polyline)`.
   - On `arc-request.json` the 1 m grid has 60 × 38 points and 1,822 nodes; the 2 m grid has 30 × 19 points and 471 nodes. At these spacings no point falls within a column's clearance, and only the three prohibited Spaces remove nodes. Building the 1 m grid takes about 0.2 s.
   - `PenaltyModel` (below) adds each point's multiplier and each edge's wall and beam crossings; occupancy comes later.
   - It is stored in our own compact arrays, not as a BHoM `Graph`. Each search gets a **BHoM `Graph` built from it** (`ToBHoMGraph(grid, filter, turnExpanded)`), which makes per-leg changes cheap (opening a room, occupancy rules) while BHoM stays the solver.
2. **Room tiers to weight multipliers.** All are user inputs; these are the defaults:

   | Tier | Multiplier |
   |---|---|
   | `Preferred` (corridor) | 1.0 |
   | `High` (can route) | 1.5 |
   | `Low` (avoid) | 4.0 |
   | `Prohibited` (no go) | excluded. See the stop exception below |

   An edge takes the higher multiplier of its two end points.
3. **Walls and beams.** An edge that crosses a wall centreline gets `+ wallPenetrationPenalty`. An edge that crosses a beam centreline gets `+ beamPenetrationPenalty`. **Both are user inputs.** Crossing is tested with a 2D segment intersection (BHoM `LineIntersection`, after a cheap bounding-box check). Doorway gaps carry no penalty. Only walls and beams whose `zMin`–`zMax` contains the routing height count.
   - `Create.PenaltyModel(grid, request)` (`BH.oM.Routing.PenaltyModel`) stores each point's tier multiplier and, per east and north edge, the `Crossing`s: kind, element id and position, which later feed `penetrations`. Building it for the 1 m test-case grid takes about 0.2 s.
   - `Query.EdgeCost(model, from, to)` returns the edge's `CostBreakdown`: `Room` = (higher multiplier of the two points − 1) × length, plus `Wall` and `Beam` per crossing. Elbow and reuse are added by the graph builder. A prohibited Space's points take the `low` multiplier, used only on the stop spur.
   - On `arc-request.json` the South cross corridor row (y = 13.5) crosses the 9 beams at x = 6 … 54 and no walls.
4. **Elbows.** Use the direction-expanded graph as above, with `elbowPenalty` (a user input) added on any change of direction.
   - `Convert.ToBHoMGraph(penaltyModel, turnExpanded)` builds the BHoM `Graph` of MEP `Node`s for one search, returned as a `RoutingGraph` (`BH.oM.Routing`).
     - Plain: one node per grid node and a Relation each way along each edge.
     - Turn-expanded: one node per grid node and arrival direction (index 4k + d: east, west, north, south). Going straight costs the edge, turning adds `elbow`, and reversing has no Relation. A 3 × 3 room gives 36 nodes and 72 Relations.
   - `RoutingGraph.Costs` holds each Relation's `CostBreakdown`, whose `Total` equals its length × `Weight`. `Query.PathCost(graph, result.Relations)` sums a path part by part, so `ShortestPathResult.Cost` is never used.
   - The graph is rebuilt for each search. Occupancy (chunk 8) and terminals (chunk 5) are added when a leg's graph is built.
5. **Fixed penalties become weights.** BHoM A* works out cost only as `length × weight`, so every fixed penalty is folded into the edge weight: `weight = roomMultiplier + (wall + beam + elbow + crossover penalties) / edgeLength`. That keeps weight ≥ 1 and the A* heuristic valid. In code this is `Query.Weight(cost)` = `Total / Length`, with every part already in the edge's `CostBreakdown`.
6. **Markers become terminals.** Each marker becomes its own node at its exact XY position (at routing height), taken from its PipingPort (see "Reading rules"). It links to the grid nodes at the corners of its grid cell **in the same Space** (up to 4; only one when it sits on a grid point; the nearest node when the cell has none). So no link jumps over a grid point or runs beyond its own cell. The pipe or duct therefore ends exactly where User A wants it to plug in. The vertical segment from the marker's real height (e.g. 1.0 m at the riser) to the routing height is added as a straight riser segment in the output.
   - `Modify.AddTerminal(graph, terminal, isStart)` adds the marker to a search's `RoutingGraph` (`TerminalNode`). Links are directed: they leave a start and reach an end. Each piece costs its length × the grid node's multiplier, plus any wall or beam it crosses (`Query.SegmentCost`).
   - **No diagonals** (decided for Phase 3, done in chunk 3.1). Every pipe or duct is square to the grid:
     - A link from a marker to a corner node is L-shaped: two straight, axis-aligned pieces through a bend node, offered in both orders (x first, y first). The bend nodes are where the marker's axis lines meet its cell's edges, so a marker inside a cell has 4, shared by the links to the 4 corners. A marker in line with a node needs no bend; one on a grid point links to every direction copy at no cost.
     - In the turn-expanded graph a start link reaches only the direction copy it arrives in (4k + d). An end link leaves every copy of the node except the one that would reverse, with an elbow when it turns. The bend costs `elbow`, so the search counts the extra elbows.
     - The spur also runs axis-aligned (see "Stops in no-go rooms"). The link from its end never runs back along the spur, and turning off it costs `elbow`. With the half-spacing offset the links carry straight on; on the 2 m grid, where the passage nodes lie on S1's boundary at x = 21, they turn along the boundary row at an elbow.

## Multi-stop routing (plant room → stops → plant room)

**Marker contract.** This follows User A's `arc` convention, which the test file already uses for both the origin and the stops. JSON paths are mapped in config.

| `arc` property | Values | Meaning |
|---|---|---|
| `arcRole` | `routingOrigin` + child `routingOutlet`; `routingStop` + child `routingStopInlet` (both in the test file as Valve + PipingPort); `routingReturn` (optional, not used yet) | Origin = plant/riser equipment, and its outlet port is the start point. Stop = required connection point, and its inlet port is where the pipe or duct ends. Return defaults to the origin outlet |
| `system` | e.g. `fire-protection`, `hvac-supply` | The panel routes one system at a time, picking up only the matching stops. It also chooses Pipe or Duct output |
| `inlet` / `outlet` | `[x, y, z]` on the Valve | Fallback position when the child port is missing |
| `spaceId` | Space `arc.spaceId` (on stops) | Cross-check for the stop's Space |
| `routingStopId` | string (on stops) | Stable id for the stop, used in results and warnings |
| `sequence` | integer (optional, not in the test file) | Fixes the visit order when given. Otherwise the helper picks the order |

**Algorithm (loop mode, which is what the brief describes):**
1. **Cost matrix.** For every pair of terminals (Source, Return and k Stops), run a leg search on the **plain grid (not direction-expanded)**. That's (k+2)(k+1)/2 searches. The plain grid has 4× fewer nodes, so it's much faster, and it's accurate enough for choosing an order.
   - Without a return marker the return is the origin, so its row is copied: (k+1)k/2 searches, **78 for the test file's 12 stops**. They take about 0.4 s on the 2 m grid.
   - `Compute.CostMatrix(model, origin, stops, return)` gives a `CostMatrix` (origin, stops, return), holding each pair's search cost with no risers or elbows. An unreachable pair is `PositiveInfinity`.
2. **Order the stops.** Use `Sequence` if every stop has one. Otherwise solve the open tour Source → all stops → Return: exactly (Held–Karp) for up to **15** stops, or nearest-neighbour plus 2-opt beyond that. 12 stops is about 0.6 million steps. `Compute.TourOrder(matrix)` does this. An unreachable pair counts as 10⁶ m, so the reachable stops are still ordered well and the failing legs are reported when they are routed.
3. **Route the legs** in that order on the **direction-expanded grid** with BHoM A*, so the final ducts include elbow costs. After each leg, its points are marked as occupied. The next leg's graph treats them as follows. Note that the weight goes **up**, not down: a low weight would pull the next leg onto the existing duct.

   | Situation | Rule | Why |
   |---|---|---|
   | Running **along** an existing duct (edge between two occupied points in the same direction) | edge removed | two runs can't share a position |
   | **Crossing** an existing duct at right angles | `+ crossoverPenalty` (user input) | needs a hop over, i.e. two extra elbows |
   | Running **beside** one, closer than duct width + clearance | × `adjacencyMultiplier` (default 1.5) | keeps parallel runs spaced; fine in corridors |
   | Inside the origin/return Space | no penalty | the first and last legs both have to reach the plant room |

   This stops the return leg running back along the outbound duct, and it's the same "remove used nodes" idea as sequential multi-run routing. The turn-aware graph already knows each edge's direction, so telling "along" from "across" is cheap.
   - In code: `Create.Occupancy(grid, request)` starts a run, `Modify.Occupy(occupancy, grid, leg)` adds each routed leg, and `Convert.ToBHoMGraph(model, turnExpanded, occupancy)` applies `Query.OccupancyCost` to every grid edge.
   - "Along" is an edge an earlier leg used. "Crossing" is entering a point an earlier leg passes through, charged once in `Reuse` and counted in `counts.crossings`.
   - "Beside" is an edge whose two points are both closer than the section width + `columnClearance` to an occupied point. With the defaults (0.1 m pipe, 1 m grid) it never applies; it does on a 0.5 m grid with a 0.4 m duct.
   - Edges touching the origin's or return's Space are exempt. The spur and the marker links are not grid edges, so they are never affected.
   - When the plant room is reached through a single grid point, the return leg pays one crossover to step onto it.
4. **Stitch** the legs into one loop. An elbow is counted where the duct turns into and out of each stop.
   - `Compute.Route(request)` runs the whole loop and returns the `RoutingResponse`. Each leg is its own polyline from marker to marker, risers included, as in the response example. Every bend in it is an elbow fitting, so a stop's two risers each give one per leg.
   - `penetrations` are the wall and beam crossings of each leg, in path order. The reader's `stopInProhibitedSpace` warnings are replaced by the router's own, which name the spur legs; other reader warnings pass through.
5. **Stops in no-go rooms (the spur).** A sprinkler may be needed in a room that ducts must not pass through. The room is **not opened**. Instead the stop reaches the grid by a **spur**: a single straight line of nodes from the stop along +x, −x, +y or −y to the first boundary edge it meets (BHoM `LineIntersection` with each footprint edge), taking the shortest of the four.
   - A direction counts only when the edge it meets adjoins a routable Space with grid nodes. The test is a probe half a grid spacing beyond the edge, along the spur. So a spur never heads for an outer wall. For the test case's rectangular rooms the spurs are the same as the perpendicular `ClosestPoint` spurs of Phase 2.
   - Spur nodes are at most one grid spacing apart. The spur is costed at the `low` multiplier plus any wall or beam it crosses, and its end links L-shaped to the corner grid nodes of its cell in the neighbouring Space (see "Routing model", step 6).
   - A crossing at a segment's start is not counted, so the wall on the boundary is counted once, whichever way the leg runs.
   - Both legs that touch the stop use the same spur. The spur is **exempt from the occupancy rules** (chunk 8), so in loop mode the leg in and the leg out both run along it, and `segments` shows two overlapping pipes there.
   - Each such leg lists the room in `openedSpaceIds`, and the response warns `stopInProhibitedSpace`. The cost matrix uses the same spur for any pair involving the stop.
   - The test file needs this for S1 (Clean lab), S2 (Secure archive) and S3 (Open office). On the 1 m grid the spurs are:
     - S1: about 1.35 m west to x = 21 (North passage 2)
     - S2: about 1.48 m east to x = 30 (Central passage 3), meeting the x = 30 beam there
     - S3: about 4.94 m south to y = 26 (North cross corridor)
   - A stop in a prohibited room with no routable neighbour cannot be linked, and its legs fail.
6. **Failures** are reported per leg, e.g. "Stop 4 is unreachable: Space 'Server Room' is enclosed by Prohibited spaces". The run returns the legs that did succeed.
   - A failed leg has `status: failed`, its `message` and an empty path. A `legUnreachable` warning names the leg. The run is `partial`, or `failed` when no leg routed. The totals count only the legs that routed.
   - Tree mode and a request with no stops fail with an `error`.

**Tree mode (option, same machinery).** Real supply ductwork is usually a branching tree, not a loop. To build one, start with the Source and repeatedly connect the cheapest unconnected stop to **any node already in the tree**. That uses one search from a virtual start node joined to every tree node at zero cost. The output is the branches plus tee-fitting locations. It costs little to add once loop mode works, and it lets User C compare loop and tree options.

**Speed controls** (BHoM search is roughly O(V·E); timings under "Key technical findings"):
- The cost matrix runs on the plain grid. Only the final legs use the direction-expanded grid (k+1 searches).
- Separate grid spacings for the matrix and for the final legs. **Defaults: 2 m for the matrix and 1 m for the final legs.** For the test file's 12 stops, worst case:

  | Step | Searches | Estimate |
  |---|---|---|
  | matrix on plain 2 m | 91 | ≈ 1.4 s |
  | matrix on plain 1 m (optional setting) | 91 | ≈ 14 s |
  | final legs on turn-expanded 1 m | 13 | ≤ 1.9 s each, ≤ 25 s in total |

  Real legs are shorter, and removed nodes (walls, columns, prohibited rooms) shrink the graph, so expect less. The panel shows a progress bar over the matrix searches and the legs.
- A 0.5 m grid on the 60 × 38 m sample would be about 37,000 turn-aware nodes. The timings above grow about 10× for every 4× more nodes, which suggests about 20 s per worst-case leg, or several minutes for a full run. So it isn't a default.
- **Our own heap-based A* isn't needed for the demo.** It stays a stretch goal for the cost matrix only. Spike C's reference Dijkstra now lives in `Routing.Engine` as `Compute.ReferenceShortestPathCost`, and tests use it to check BHoM's paths are optimal. On the test case's 2 m grid, plain and turn-expanded, BHoM A*'s recomputed cost from Plant / riser to the Meeting suite equals the reference optimum.

**Result** (per run):
- the stop order
- per leg and in total: polyline, length, cost breakdown (length, elbows, wall and beam penetrations, room penalty, reuse penalty) and solve time
- warnings
- the ducts

All penalties come from the request, so User C can compare runs with different settings.

## Data contract

The JSON Schemas in `contract/` (draft 2020-12) are the source of truth. `studio-app/common/RoutingContract.ts` mirrors them in TypeScript, and the records in `dotnet/Routing.Engine/Contract/` (namespace `BH.Routing.Contract`, same type names as the TypeScript) mirror them in C#. Change the schema first, then both sets of types.
- The C# side reads and writes the JSON with `BH.Engine.Routing.Convert.ToRoutingRequest`, `ToRoutingResponse` and `ToJson`: camelCase names, enum values as the schema's strings, null optional fields left out. Unknown properties, a `schemaVersion` other than "1.0" and units other than "m" are rejected, with a BHoM error and a null result. The JSON Schema keeps the field descriptions; the records carry a `[Description]` per type.
- **SI units throughout**, as in BHoM: coordinates and lengths in metres (the iModel's world coordinates), penalties and costs in equivalent metres of length, times in seconds, multipliers dimensionless. Both documents carry `units: "m"` and the schemas reject anything else.
- Element ids are Id64 strings (`0x…`), so results and warnings can point back at iModel elements.
- Jest validates against the schemas with `ajv` (a devDependency, used only in tests and tools) in strict mode.

**Request** (`routing-request.schema.json`, example in `routing-request.example.json`):

| Field | Content |
|---|---|
| `schemaVersion`, `units`, `source` | `"1.0"`, `"m"`; `source` (iModel name, key, changeset) is informational |
| `system`, `outputKind` | the one service routed, e.g. `fire-protection`; `pipe` or `duct` |
| `mode`, `algorithm` | `loop` or `tree`; `astar` or `dijkstra` |
| `grid` | `extent` (union of the Spaces), `routingHeight`, `matrixSpacing`, `legSpacing`, `offsetHalfSpacing`, `columnClearance` |
| `penalties` | `tierMultipliers` (`preferred`, `high`, `low`, each ≥ 1), `wallPenetration`, `beamPenetration`, `elbow`, `crossover`, `adjacencyMultiplier` |
| `section` | `round` (`diameter`) or `rectangular` (`width`, `height`) |
| `spaces` | `id`, `name`, `spaceKey` (`arc.spaceId`, optional), `tier` (`preferred` / `high` / `low` / `prohibited`), `footprint` polygon, `zMin`, `zMax` |
| `walls`, `beams` | centreline `start` / `end` in plan, `width` (thickness), `zMin`, `zMax` |
| `columns` | `footprint` polygon, `label` (grid reference), `zMin`, `zMax` |
| `origin`, `return` | equipment `id`, `portId`, `name`, `position` [x, y, z], `positionSource` (`port` / `property` / `bbox`), `spaceId`. `return` is optional and defaults to the origin |
| `stops` | as `origin`, plus `stopId` (`arc.routingStopId`, e.g. `routing-stop-44-mxg0am1y`; the label "S1" is `name`) and an optional `sequence` |
| `warnings` | problems the reader found: `code`, `message`, `elementId` |

Footprints are polygons (counter-clockwise, first point not repeated) even though the test case only has rectangles, so real polygon extraction can come later without a contract change.

**Response** (`routing-response.schema.json`, example in `routing-response.example.json`). It reuses the request schema's `Id64`, `Point3` and `Section` by `$ref`, so validators load both schemas.

| Field | Content |
|---|---|
| `status`, `error` | `ok`, `partial` (some legs failed; the rest are returned) or `failed` (nothing routed; `error` says why) |
| `stopOrder` | `stopId`s in visiting (loop) or connection (tree) order |
| `legs` | `index`, `from` / `to` (`origin`, `return`, `stop` + `stopId`, or `branch` for a tree leg that starts on an earlier leg), `status`, `message`, `path` (polyline including the risers), `length`, `cost`, `counts`, `openedSpaceIds` (the stop exception), `solveTime` |
| `cost` | equivalent metres: `total` = `length` + `room` (tier multipliers above 1) + `elbow` + `wall` + `beam` + `reuse` (crossover and adjacency). Recomputed from the path, never from BHoM's `ShortestPathResult.Cost` |
| `counts` | `elbows`, `wallPenetrations`, `beamPenetrations`, `crossings` |
| `segments` | merged straight runs, one Pipe or Duct each: `legIndex`, `kind`, `start`, `end`, `length`, `section` |
| `fittings` | `elbow` or `tee` at a `position`, per leg |
| `penetrations` | `wall` or `beam`, the `elementId` crossed, `position`, per leg |
| `totals` | `length`, `cost`, `counts`, `solveTime`, summed over the legs that routed |
| `warnings` | `code` (e.g. `stopInProhibitedSpace`, `legUnreachable`), `message`, optional `stopId`, `legIndex`, `elementId` |
| `timings` | `costMatrix`, `legs`, `total`, in seconds |

The response example is the loop through the request example (origin → S1 in the Clean lab → S2 → return), worked by hand. Its numbers add up (path lengths, cost parts, totals, fittings and penetration counts), and a jest test checks that, so it can serve as a reference for Phase 2. It isn't solver output, so it needn't be the optimum.

## Routing configuration (`studio-app/routing.config.json`)

This maps User A's conventions onto the contract, so a change on their side is a config edit and a rebuild, not a code change. The backend bundles it, and `backend/routingConfig.ts` loads and checks it. SI units, as in the contract.

| Section | Content for the test case |
|---|---|
| `spaces` | `BuildingSpatial.Space`; name from `$.arc.name`, `spaceKey` from `$.arc.spaceId`. `fields`: `routeClassification` from the aspect `ArcRouting.SpaceRouting` (fallback `$.arc.routeClassification`), `spaceUse` from `$.arc.spaceUse`. `tierRules` over those fields (see "Mapping to routing tiers"); `unclassifiedTier` `low` |
| `walls`, `beams`, `columns` | `ArchitecturalPhysical.Wall` (width `$.arc.thickness`), `StructuralPhysical.Beam` (`$.arc.width`), `StructuralPhysical.Column` (label `$.arc.gridRef`). Geometry comes from the bounding boxes |
| `markers` | selected by `rolePath` `$.arc.arcRole`, system from `$.arc.system`. `origin`: Valve `routingOrigin`, port PipingPort `routingOutlet`, fallback `$.arc.outlet`. `stop`: Valve `routingStop`, port `routingStopInlet`, fallback `$.arc.inlet`, `stopIdPath` `$.arc.routingStopId`, `spaceKeyPath` `$.arc.spaceId`, `sequencePath` `$.arc.sequence`. `return`: Valve `routingReturn`, fallback `$.arc.inlet`, with no port role yet because the test file has no return marker |
| `systems` | per system: `outputKind` and `section`. `fire-protection`: pipe, round 0.1 m. `hvac-supply` and `hvac-return`: duct, 0.4 × 0.3 m |
| `defaults` | system `fire-protection`, mode `loop`, algorithm `astar`; grid: routing height 3.15 m, matrix 2 m, legs 1 m, half-spacing offset, column clearance 0.15 m; penalties: tiers 1 / 1.5 / 4, wall 5 m, beam 3 m, elbow 2 m, crossover 4 m (two elbows), adjacency × 1.5 |

The penalty defaults are starting points, and every one is a panel input. The loader:
- accepts only `Schema.Class` class and aspect names, plain property names, plain role values and `$.a.b` paths, because they are placed in ECSQL
- checks that each field has a path or an aspect and property, and that tier rules name only defined fields
- checks tier names, units, spacings > 0 and multipliers ≥ 1, and that the default system has settings
- reports every problem in one error

## Folder layout (`bentley_hackathon_itwins/BHoMService`)

```
BHoM Service Integration.md   this plan
phase0-results.md    Phase 0 evidence: commands, output, timings
.gitignore           dotnet bin/obj, test-data/*.bim
contract/            routing-request.schema.json + routing-request.example.json, routing-response.schema.json + example
studio-app/          scaffolded with: npx @itwin/studio-apps-cli@latest apps init --name=bhom-routing --template=viewer
                     (the CLI names the folder after --name; renamed to studio-app, app id stays bhom-routing)
  backend/           index.ts (activateBackend, IpcHandler), helperClient.ts, routeRun.ts (one run: read, route, progress), routingConfig.ts,
                     imodelReader.ts, routingRequest.ts, ductWriter.ts
    tests/           jest: the published helper (helperClient.test.ts: ping, spawn recovery, arc-request.json → progress and a schema-valid response, timeouts, crash restart),
                     ductWriter.test.ts, routeRun.test.ts,
                     contract schemas (contract.test.ts, contractSchemas.ts: ajv helper), routingConfig.test.ts,
                     imodelReader.test.ts, routingRequest.test.ts (on temp copies of the test iModels; testData.ts),
                     arcRequest.test.ts (test-data/arc-request.json is valid and up to date),
                     routeRun.test.ts (settings on top of the defaults; a run on a temp copy with the published helper)
  frontend/          index.tsx, RoutingWidget.tsx (settings, Run, progress bar) + RoutingWidget.css, RoutingResults.tsx (results table, warnings),
                     RoutingDecorator.ts (paths, numbered stops and the leg grid in the view)
    tests/           jest (jsdom): index.test.tsx, RoutingWidget.test.tsx (settings, progress and results with a faked IPC),
                     RoutingDecorator.test.ts
  common/            RoutingIpc.ts (IPC interface), RoutingContract.ts (contract TS types)
  assets/helper/     published helper, win-x64 (build output, git-ignored); copied into dist/assets/helper
  routing.config.json  class/JSON-path mapping for Spaces/Walls/Beams/Columns/markers, tier rules, systems, defaults
                     (loaded and checked by backend/routingConfig.ts)
dotnet/
  global.json, nuget.config, Directory.Build.props (lock files)
  Directory.Packages.props   pins BHoM / BHoM.Engine 10.0.0-alpha.5.0
  Routing.Helper/    .NET 9 console: --file <request.json> (response JSON on stdout) and --serve (JSON lines: route, ping, shutdown)
  Routing.Engine/    net9.0. Contract/: C# contract records (BH.Routing.Contract). oM/: GridModel, PenaltyModel, RoutingGraph,
                     TerminalNode, LegRoute, CostMatrix, Occupancy (BH.oM.Routing). BHoM-style static classes in BH.Engine.Routing:
                     Create (GridModel, PenaltyModel, Occupancy), Convert (JSON, ToBHoMGraph), Modify (AddTerminal, Occupy),
                     Query (EdgeCost, SegmentCost, PathCost, OccupancyCost, …), Compute (RouteLeg, CostMatrix, TourOrder, Route).
                     TreeRouter only on request
  Routing.Tests/     NUnit 3, as BHoM's Test_Toolkit and BHoM_Engine tests use (namespace BH.Tests.Engine.Routing):
                     contract round trips, then tiny layouts with known answers
tools/
  create-imodel/     Node script: creates an iModel in an iTwin from a local .bim baseline (iModels API, token from env)
  dump-request/      Node script: opens a .bim snapshot, runs the same reader as the app, writes a RoutingRequest JSON
  snapshot-briefcase/  Node script: copies Curtis's local briefcase of the live iModel to test-data as a standalone .bim
test-data/           Arc Drawing - live.bim (snapshot of the live iModel) and Arc Drawing - copy.bim (the original file, without the ArcRouting schema),
                     both git-ignored; arc-request.json (committed)
```

`Routing.Engine` follows BHoM conventions (static partial `Create`/`Query`/`Compute`/`Convert`, `[Description]` attributes). That keeps the later move to a BHoM Toolkit easy.

## Phases

**Phase 0: setup and spikes.** These settle the unknowns. Evidence is in `phase0-results.md`.
1. **Setup — done.**
   - pnpm 11.29 was already installed.
   - The `viewer` template is scaffolded into `studio-app/`; `pnpm install` (56 s), `pnpm build` and `pnpm dev` all work.
   - `iTwinStudio developer enable` (admin) is **optional**: Curtis loads local apps without it. It's only needed for "Debug in Studio" (debugger attach, auto-reload).
   - **Open:** confirm the app loads in Curtis with `pnpm dev` + `pnpm start` (needs sign-in).
   - **Close Curtis completely before `pnpm start`.** If Curtis is already running, `pnpm start` only hands over to that window and quits, so the local app isn't loaded. The log shows "another instance of profile 'itwin-studio-app' is running. Quitting".
2. **Spike A: process spawn and packaging — GO, including in Curtis.**
   - `backend/helperClient.ts` spawns the helper found through `resolveAssetPath` and exchanges JSON lines. This is tested under jest against the published exe.
   - `pnpm package` ships the helper in `dist/assets/helper/win-x64/` (see "Packaging"), and it runs from the extracted ZIP.
   - First Curtis run failed with `spawn … ENOENT` because of the relative-path issue (see "Packaging").
     - It also exposed a client bug: after a failed spawn, the next request waited on the dead process and timed out. A failed spawn now leaves no stale process.
     - Both are fixed and covered by jest tests.
   - **Curtis rerun — pass.**
     - The helper ran from `studio-app\dist\assets\helper\win-x64\`, and BHoM loaded from that same folder.
     - Spawn took 989 ms and the round trip 15.8 s, which was a cold first call (see "Key technical findings"). The 3×3 A* gave the expected 5-node path.
   - **Optional:** install the ZIP with `iTwinStudio apps install` to test the installed path.
   - Fallback 1, if the Curtis run fails: a localhost HTTP helper that the user starts.
   - Fallback 2: in-process `node-api-dotnet`.
3. **Spike B: read, write and push — GO, including in Curtis.** Check the backend can, through `getActiveBriefcase()`:
   - run ECSQL — **pass** on a copy
   - create a `PhysicalModel` + `SpatialCategory` — **pass** on a copy
   - insert one `Generic:PhysicalObject` box — **pass** on a copy
   - `saveChanges`, through `withEditTxn` — **pass** on a copy, and the box survives a reopen
   - push with `BriefcaseDb.pushChanges` from our backend — **pass** in Curtis. It uses Studio's own sign-in, so the collaboration app isn't needed.

   `backend/briefcaseSpike.ts` has been run with jest on a standalone copy of Arc Drawing (`StandaloneDb.convertToStandalone`).
   - **Write in Curtis — pass.** On "Arc Drawing - BHoM routing", "Write test box" took 867 ms the first time and 24 ms the second.
     - It returned model `0x20000000001`, category `0x20000000002` and element `0x20000000004`, with `hasPendingTxns: true` and `isReadonly: false`.
     - The briefcase is writable, the IDs carry briefcase prefix 2, and `withEditTxn` didn't clash with Curtis.
   - **Read in Curtis — pass.** On "Arc Drawing - BHoM routing" it took 22 ms.
     - Counts: 25 Spaces, 49 Walls, 11 Beams, 44 Columns and 12 stops.
     - The riser Valve (`0xbd`) and its outlet port (`0xbe`, at 7, 18, 1) were found by `arcRole`.
   - **Push in Curtis — pass.** "Push changes" took 1.9 s.
     - The iModel went from no changesets to changeset 1, and nothing was left pending.
     - It went to "Arc Drawing - BHoM routing", which now has an "MEP Routing" model and category, and two "Spike B test box" elements (`[2-4]`, `[2-5]`).
     - Phase 3 reuses that model and category, and deletes the two test boxes.
     - "Test Model" wasn't needed.
   - **How a `.bim` becomes an iModel:** an iModel can only be seeded with a `.bim` at creation time (iModels API `creationMode: "fromBaseline"`); an empty iModel can't take one later.
     - `tools/create-imodel` does the create, upload, confirm and wait steps with a token from `$env:IMODELS_TOKEN`.
     - The file must be a standalone iModel, not a briefcase. The `Arc Drawing.bim` snapshot was accepted as-is. `--convert` (upload a standalone copy) is kept for files that get rejected.
     - Done: **"Arc Drawing - BHoM routing"** in the iTwin "Test", initialised in 11 s. It's used for the read test and later phases.

   Fallback: write from the frontend through `BriefcaseConnection` + `EditTools`, or with a standalone Node script.
4. **Spike C: BHoM from NuGet, headless and bundled — go.**
   - `dotnet/Spike.BHoM` (deleted in Phase 2, replaced by `Routing.Helper`) built a 3×3 `Graph` of MEP `Node`s, and A* and Dijkstra both returned the 5-node path.
   - The self-contained publish loads all 61 BHoM assemblies and the runtime from its own folder.
   - Benchmark: see "Performance" under "Key technical findings".
     - The direction-expanded graph gives optimal single-elbow routes.
     - BHoM A* is fast enough, so the custom fast solver isn't needed.
     - `ShortestPathResult.Cost` is unreliable and must be recomputed.

**Phase 1: contract and test data — done.**
- **Request and response contract — done.** Schemas, examples, TS types and jest checks. See "Data contract".
- **`routing.config.json` — done.** Pre-filled with the test case's mapping: classes, `arc.*` JSON paths, tier rules, the origin, outlet, stop and inlet rules, systems and defaults. It has a checked, typed loader. See "Routing configuration".
- **Use the live iModel "Arc Drawing - BHoM routing" as the test case**, through its local snapshot `test-data/Arc Drawing - live.bim`, instead of building a seed floor plan. Its 12 stops cover every tier, including three `no-route` stops (changeset 7), so **no test stops need adding**. Add a stop to a copy only if a test needs `sequence`.
- **Live test data — done.** `tools/snapshot-briefcase` makes the snapshot from Curtis's local briefcase (see "Test case").
- **Reader — done.** `backend/imodelReader.ts` and `backend/routingRequest.ts` grew out of Phase 0's `briefcaseSpike.ts` read code (ECSQL, selection by `arcRole`). They're tested with jest on temp copies of the test iModels (`backend/tests/testData.ts`).
  - **Spaces, Walls, Beams and Columns — done** (`readBuildingElements`): footprints, centrelines, tiers (from the `ArcRouting` aspect) and the floor extent, driven by `routing.config.json`. It's tested on the live snapshot, with a JSON-fallback test on the old copy. See "Reading rules".
  - **Markers and the `RoutingRequest` — done** (`backend/routingRequest.ts`, `buildRoutingRequest`): the origin and stops from their ports, their Spaces by point-in-footprint, and config defaults for the system, grid and penalties. On the live snapshot the request validates against the schema. See "Reading rules".
- **`test-data/arc-request.json` — done.** `tools/dump-request` produces it with that reader (fire protection, loop, 12 stops, changeset 7), and jest validates it against the schema. The helper can now be developed and tested without Studio.

**Phase 2: routing helper (C#) — done.**
- RoutingGrid, PenaltyModel, ToBHoMGraph, TurnExpansion, LegRouter (BHoM A*/Dijkstra), CostMatrix, TourOrder, stitching and ToDucts — done, as the chunks below. TreeRouter comes after loop mode works, on request.
- Starting points from Spike C:
  - `ToBHoMGraph` and its turn expansion started from Spike C's `GridGraph`; the spike project is deleted, and its evidence stays in `phase0-results.md`.
  - LegRouter computes each leg's cost from `ShortestPathResult.Relations`, never `.Cost`.
- `Routing.Helper` replaces `Spike.BHoM` — done (chunk 12). `build:helper` and `HelperClient` use `Routing.Helper.exe`, and the spike project is deleted.
- NUnit tests on hand-checkable layouts, all in `Routing.Tests`:
  - a straight corridor
  - a forced detour around a prohibited room
  - an elbow-versus-penetration trade-off
  - a corridor preferred over a shorter route through a `High` room
  - a 3-stop order with a known best answer
  - a no-go-room stop exception
  - occupancy: the return leg doesn't run along the outbound leg, and a crossing costs `crossoverPenalty`
  - columns: no grid point inside a column footprint plus clearance
  - leg cost: the reported cost equals Σ length × weight of the path, and equals the reference Dijkstra optimum. This guards against the BHoM `Cost` bug.
  - test case smoke test: `arc-request.json` routes from the riser outlet at (7, 18) and visits all 12 stops. It enters Clean lab, Secure archive and Open office only on the legs to S1, S2 and S3, with a warning for each. Beam crossings fall as `penalties.beamPenetration` rises.
- A CLI mode (`--file`) that reads a request JSON, so it can be tested without Studio. Its main input is `test-data/arc-request.json` from Phase 1.
- C# records mirror the contract schemas, as `common/RoutingContract.ts` does; the schemas stay the source of truth. **Done** (chunks 1b and 1c).
- **Test stack:** NUnit 3 (`NUnit` 3.14.0, `NUnit3TestAdapter` 6.4.0, `NUnit.Analyzers` 3.10.0, `Microsoft.NET.Test.Sdk` 18.13.0, pinned in `Directory.Packages.props`), matching BHoM's Test_Toolkit and BHoM_Engine `.ci/unit-tests`. The tests can then move into a Toolkit later. Test_Toolkit's `NUnitTest` base class isn't on NuGet, so a `[SetUpFixture]` calls `LoadAllAssemblies` instead. NUnit runs tests one at a time by default, which BHoM's static search state needs. No BHoM repository uses a Routing namespace, so `BH.Engine.Routing`, `BH.oM.Routing` and `BH.Tests.Engine.Routing` don't clash.
- **No BHoM copyright headers** in the new C# files.
- **Status:**
  - Chunk 1a, skeleton — done. `Routing.Engine` (empty, references BHoM), `Routing.Helper` (placeholder `Main`) and `Routing.Tests`, which loads the BHoM assemblies and finds the contract files.
  - Chunk 1b, request records — done. `arc-request.json` and `contract/routing-request.example.json` round-trip through `RoutingRequest` unchanged; an unknown property or units other than metres give null.
  - Chunk 1c, response records — done. `contract/routing-response.example.json` round-trips through `RoutingResponse` unchanged, and an unknown property gives null.
  - Chunk 2, routing grid — done. `GridModel`, `Create.GridModel`, `Query.Position` and `Convert.ToPolyline`, tested on small layouts (offset, edges, prohibited Space, column clearance and height) and on `arc-request.json`.
  - Chunk 3, penalty model — done. `PenaltyModel`, `Crossing`, `Create.PenaltyModel`, `Query.EdgeCost`, `Query.Crossings` and `Query.Weight`, tested on wall, doorway, beam height, tier and validation cases, and on `arc-request.json` (every weight ≥ 1).
  - Chunk 4, BHoM graph — done. `RoutingGraph`, `Convert.ToBHoMGraph` (plain and turn-expanded), `Query.Neighbour`, `Query.PathCost` and `Compute.ReferenceShortestPathCost`. Tested on graph structure and weights, on corner-to-corner A* in an open room (8 m plain; 10 = 8 m + one elbow, turn-expanded), and on `arc-request.json` against the reference.
  - Chunk 5, terminals and the stop spur — done.
    - `TerminalNode`, `Modify.AddTerminal` and `Modify.AddRelation`; `Query.Crossings` / `Query.SegmentCost` for any segment; `Query.SpaceIndex` and `Query.Multiplier`. The PenaltyModel now keeps the wall and beam centrelines.
    - Tested on links to the four nearest nodes in the same Space, A* terminal to terminal against the reference, and a spur to a corridor that counts the wall once in either direction.
    - Also tested: a spur that avoids the outer wall, a room with no routable neighbour, and S1, S2 and S3 on `arc-request.json`.
  - Chunk 6, leg router — done.
    - `Compute.RouteLeg(model, from, to, turnExpanded, algorithm)` returns a `LegRoute`. It builds the leg's graph, adds both markers, and runs BHoM A* or Dijkstra.
    - BHoM's search returns a path to the closest node it reached when the end is unreachable, so a leg routes only when the path ends at the end marker. Otherwise it fails with a message.
    - The reported cost follows the response example: `Length` includes the risers, and every bend in the 3D path, risers included, is an elbow. `SearchCost` keeps the search's own sum.
    - Tested on a straight corridor, a detour around a prohibited room, wall-versus-doorway (elbow 2 goes through the wall, elbow 0 through the door), a corridor preferred over a High room, unreachable ends, and A* = Dijkstra from the riser to S1.
  - Chunk 7, cost matrix and stop order — done.
    - `CostMatrix`, `Compute.CostMatrix`, `Compute.TourOrder` and `Compute.TourCost`.
    - Tested on three stops along a corridor, `sequence`, Held–Karp against every permutation of 7 random stops, 2-opt on 20 stops along a line, an unreachable stop, and the `arc-request.json` matrix on the 2 m grid (all finite and symmetric).
    - On `arc-request.json` the order is S8 S9 S7 S5 S6 S12 S11 S4 S10 S2 S1 S3, with a matrix tour cost of 461.7.
  - Chunk 8, occupancy rules — done.
    - `Occupancy`, `Create.Occupancy`, `Modify.Occupy`, `Query.OccupancyCost` and `Query.IsCrossover`. `ToBHoMGraph` and `RouteLeg` take the occupancy, and `LegRoute.Crossovers` counts the crossings.
    - Tested: no run along an occupied row; a crossing costs the crossover once; adjacency on a 0.5 m grid; a crossing leg; and a return leg that runs in the other lane and gets back into a one-point plant room only through the exemption.
  - Chunk 9, loop router — done.
    - `Compute.Route(request)` produces the response's stop order, legs, fittings, penetrations, warnings, totals and timings.
    - Tested on a two-stop corridor loop (order, leg ends, totals = sum of the legs, one fitting per elbow), a stop in a prohibited lab (spur on both legs, one warning), an isolated stop (`partial`, two `legUnreachable` warnings), and tree mode and no stops (`failed`).
  - Chunk 10, Pipe/Duct output and the smoke test — done.
    - Each straight run of a leg, risers included, is one `segments` entry of the request's `outputKind` and `section`.
    - Smoke test on `arc-request.json`: status ok, all 12 stops, 13 legs from and back to the riser outlet at (7, 18, 1). Clean lab, Secure archive and Open office are entered only on the legs to and from S1, S2 and S3, with one warning each. Segment lengths add up to the total length; one fitting per elbow; one penetration per wall or beam crossing.
    - Result: order S8 S9 S7 S5 S6 S12 S11 S4 S10 S2 S1 S3, 281.6 m, cost 676.7, 77 elbows, 9 wall and 18 beam crossings, no crossovers. It takes about 2–3 s (matrix 0.3–0.4 s, legs 1.4–1.9 s), well under the estimate under "Speed controls".
    - **Beam crossings cannot fall on the test case.** Every beam at x = 6 … 54 spans the floor's full depth, the riser is at x = 7 and the stops reach x = 57. So the loop must cross the beams from x = 12 to 54 twice each (16), and S2's spur, which leaves Secure archive eastwards across the x = 30 beam, adds 2. 18 is the layout's minimum, and the route already has it. A beam penalty of 30 keeps 18 crossings; it lengthened the Phase 2 route to 284.6 m, and leaves the chunk 3.1 route at 278.0 m.
    - So the beam-penalty behaviour is tested on a small layout with a gap at one end of the beam: at 3 the leg passes under the beam, at 30 it goes round. On `arc-request.json` the test checks that crossings don't rise.
  - Chunk 11, `Routing.Helper` — done.
    - `--file <request.json>` writes the response as one JSON line on stdout. Exit codes: 0 when ok or partial, 1 when failed, 2 for bad arguments.
    - `--serve` reads one JSON object per line on stdin and writes one per line on stdout, matched by `id`:
      - `{"op": "route", "request": {…}}` gives `{"ok": true, "response": {…}}`.
      - `ping` gives `helperDir`, `bhomEngineFrom` and `routingEngineFrom`, for the packaging checks.
      - `shutdown` replies and exits.
      - A line that can't be handled gives `ok: false` and an `error`. A routing failure is a response with status `failed`.
    - A request that can't be read (bad JSON, other units) gives a failed response with BHoM's reason.
    - `Program.Run` is tested in-process.
    - From the command line, `Routing.Helper --file test-data/arc-request.json` gives status ok, 12 stops, 13 legs, 90 segments, 77 fittings, 27 penetrations and 281.6 m. Routing takes 2.1 s, but the process takes about 18 s, because the cold start (loading BHoM, JIT) dominates, as in Spike A. `--serve` pays it once.
  - Chunk 12, switch-over — done.
    - `build:helper` publishes `Routing.Helper` (self-contained win-x64, not single-file, not trimmed), clearing `assets/helper/win-x64` first so no spike files are packaged.
    - `HelperClient` spawns `Routing.Helper.exe --serve`. `Spike.BHoM` is deleted.
    - The jest helper tests moved to `helperClient.test.ts`. They ping the published helper (BHoM loads from its own folder), recover after a failed spawn, and route `arc-request.json` through `HelperClient` into a response that ajv validates against the response schema: status ok, 12 stops, 13 legs, three spur warnings.
  - TreeRouter only on request.

**Phase 3: Studio app.** The router runs from the viewer app we already have: the user clicks a button to run it.
- **Decisions (end of Phase 2):**
  - **Run from the viewer app with a button.** `RoutingWidget.tsx` replaces Phase 0's `RoutingSpikeWidget.tsx` on the same frontstage.
  - **Timeouts.** The backend pings the helper when it activates, to pay the 15–20 s cold start before the first run, with a 120 s timeout. The first `route` request also gets 120 s. With progress messages (below), the timeout restarts on every message, so a long run doesn't time out while it is still making progress.
  - **Progress bar.** The helper sends progress lines while it routes, and the panel shows a progress bar: cost matrix searches, then legs (78 + 13 = 91 steps on the test case), labelled e.g. "Cost matrix 40 / 78" and "Leg 5 / 13". It uses the HTML `<progress>` element, so no new dependency.
  - **Duplicate pieces are fine.** At each stop the riser appears in both legs, and a spur is run twice. We are demoing duct placement on the optimal route, not a detailed design, so the writer places every segment as returned.
  - **No diagonals.** Marker links and spurs are axis-aligned (see "Routing model", step 6).
  - **Licence notice.** Add `assets/helper/THIRD-PARTY-NOTICES.txt` (BHoM, LGPL-3.0) before the ZIP is shared.
  - **Pushing stays in Studio's Version control tab** (decided during chunk 3.7). "Place pipes" only saves to the briefcase; the user reviews and pushes from Version control, and names versions there. The deliberate step before the shared model changes is wanted. Automating push and naming from our panel can be revisited.
  - **Commits.** The user makes every commit. Each chunk ends with a hand-off: files, verify commands, plan updates, a commit message file and the `git add` command.
- **Helper protocol for progress.** While a `route` request runs, the helper writes `{"id", "progress": {"stage": "matrix" | "legs", "done", "total"}}` lines before the final `{"id", "ok", "response"}`. `Compute.Route` takes an optional progress callback. `HelperClient.request` takes an `onProgress` callback: lines with `progress` go to it, and the reply with `ok` resolves the request.
- **Backend:**
  - reader (done in Phase 1): `buildRoutingRequest` on the active briefcase, with the panel's settings on top — done in chunk 3.3. Real polygon extraction is a stretch goal.
  - `helperClient` (from Phase 0): restart-on-crash, progress lines and the timeouts above, on top of the spawn and id matching — done in chunk 3.2.
  - `ductWriter` — done in chunk 3.6:
    - per segment, a `Box` (rectangular) or `Cone` (round) from `@itwin/core-geometry`
    - written into the "MEP Routing" model, with route metadata (service, leg, order, costs) in `jsonProperties` and `UserLabel`
    - a new run of the same system replaces every element of that system an earlier run placed, pushed or not (decision below)
    - uses the Phase 0 write path: shared locks, then one `withEditTxn` per committed option
    - on "Arc Drawing - BHoM routing", deletes the two Phase 0 "Spike B test box" elements (`[2-4]`, `[2-5]`) the first time it writes
  - push: not in our app (decision below). The user pushes from Studio's Version control tab; Phase 0's `pushPendingChanges` was removed in chunk 3.7.
  - IPC: `route(settings)` on `common/RoutingIpc.ts` and the backend `IpcHandler`, with progress sent from the backend to the frontend (`IpcHost.send` → `IpcApp.addListener` on the app channel `routing-progress`) — done in chunk 3.3. The Phase 0 spike methods and widget were removed in chunk 3.4.
- **Frontend widget** (`RoutingWidget.tsx` replaced Phase 0's `RoutingSpikeWidget.tsx` in chunk 3.4, registered the same way on the viewer frontstage; settings, Run, progress bar and results are done):
  - pick the service type, algorithm, grid spacings (defaults: 2 m for the matrix, 1 m for the legs), penalties and duct size. Mode is loop only until TreeRouter is asked for.
  - Run, with the progress bar
  - results table (order, per-leg and total length and costs, elbows, penetrations, warnings, time)
  - viewer decorators: grid, numbered stops, path — done in chunk 3.5
  - "Place pipes" / "Place ducts": write the elements and save — done in chunk 3.6. Pushing and naming versions are left to Studio's Version control tab (chunk 3.7).
- **Chunks**, each small and reviewable, committed by the user:
  1. **3.1 Orthogonal marker links and spurs** (C#): L-shaped links through a bend node, the arrival-direction copy only, the bend costed as an elbow; axis-aligned spurs. Update the terminal and leg tests, and rerun the `arc-request.json` smoke test.
  2. **3.2 Progress and timeouts**: progress callback in `Compute.Route`, progress lines from `--serve`, `HelperClient` `onProgress` with the timeout restarting on each line, restart-on-crash, the warm-up ping at activation and 120 s for the first route.
  3. **3.3 Backend `route`**: `RoutingIpc.route(settings)` reads the active briefcase with `buildRoutingRequest`, sends it to the helper and returns the response, pushing progress to the frontend. Jest on a temp copy of the live snapshot with the published helper.
  4. **3.4 `RoutingWidget`**: settings, Run, progress bar, results table and warnings. Replaces `RoutingSpikeWidget` and removes the spike IPC methods.
  5. **3.5 Viewer decorators**: the path per leg, numbered stops, and optionally the grid.
  6. **3.6 `ductWriter`**: segments to `Cone`s or `Box`es in the "MEP Routing" model, replacing the system's earlier runs; deletes the Spike B boxes once. Jest on a temp copy.
  7. **3.7 Commit option** — replaced by a decision: pushing stays in Studio's Version control tab. Removes the Phase 0 spike code, which was kept only for the push.
  8. **3.8 Packaging**: `assets/helper/THIRD-PARTY-NOTICES.txt`, `pnpm package`, and a check that the ZIP holds the helper and the notice.
  9. **3.9 Stretch: auto-route on model changes** (below).
- **Status:**
  - Chunk 3.1, orthogonal marker links and spurs — done.
    - `Modify.AddTerminal` builds the L-shaped links and axis-aligned spurs described under "Routing model", step 6, and "Stops in no-go rooms".
    - Tested: L-shaped links to the four corners through four shared bend nodes, each reaching only its arrival-direction copy, the bend costing an elbow; a link that turns off a spur ending in line with grid nodes costs an elbow; terminal-to-terminal A* in an open room is the Manhattan length and the reference optimum; every A* path in the terminal tests is axis-aligned; the S1, S2 and S3 spurs end where they did in Phase 2.
    - Smoke test on `arc-request.json`: status ok, no diagonal segments (26 before, all marker links and spur ends). The cheaper Manhattan links change the cost matrix, and with it the order: S8 S9 S7 **S2** S5 S6 S12 S11 S4 S10 S1 S3 (S2 now comes between S7 and S5). 278.0 m (was 281.6), cost 669.5 (was 676.7), 72 elbows (was 77), 85 segments (was 90), 9 wall and 18 beam crossings and no crossovers, as before. Routing takes about 2.3 s, and the published helper's `--file` run gives the same result.
  - Chunk 3.2, progress and timeouts — done.
    - `Compute.Route(request, progress)` and `Compute.CostMatrix(…, progress)` report each matrix search and each leg. `--serve` turns them into the progress lines under "Helper protocol for progress", flushed as they happen.
    - `HelperClient.request(body, timeoutMs?, onProgress?)`: progress lines go to `onProgress` and restart the timeout. The default timeout is 120 s (`COLD_TIMEOUT_MS`) until the running helper has answered anything, then 60 s (`WARM_TIMEOUT_MS`), so the first route after a start gets 120 s.
    - A request that times out kills the helper, since it may be stuck in a search and would hold up every later request. When the helper exits unexpectedly (crash, kill or timeout), anything waiting gets `{ ok: false, error }`, and a fresh helper is started and warmed up. After 3 failed restarts in a row it waits for the next request; any reply resets the count. Concurrent starts share one process.
    - `activateBackend` calls `helper.warmUp()` (a ping with 120 s, not awaited), so the cold start is paid before the first Run.
    - Tested in NUnit: `Route`'s progress calls on a two-stop loop with a return (6 searches, then 3 legs), and `--serve`'s progress lines before the reply. In jest, on the published helper:
      - `arc-request.json` gives 78 matrix lines, then 13 leg lines, then the reply.
      - A warm run with a 1.5 s timeout finishes, because the timeout restarts on each line: the run takes 2.0–6.2 s, and the longest wait for a line is 0.2–0.8 s.
      - Killing the helper mid-route fails that request, and a fresh helper is warmed up and answers.
      - A 50 ms timeout rejects the request and replaces the helper.
      - `activateBackend` starts the warm-up.
  - Chunk 3.3, backend `route` — done.
    - `RoutingIpc.route(settings)` reads the active briefcase and routes it, returning a `RouteResult`: the request, the helper's response, and the read and route times. Each progress line goes to the frontend as a `RoutingProgress` on `StudioHost.appChannel("routing-progress")` (`ROUTING_PROGRESS_CHANNEL`).
    - `RouteSettings` are the panel's values: system, algorithm, grid, penalties (tier multipliers one by one) and section. Anything left out, or undefined, keeps its `routing.config.json` default. Mode is always loop.
    - `backend/routeRun.ts` holds the logic, so the handler stays thin:
      - `applySettings` puts the settings on top of the defaults.
      - `readRequest` builds the request, with `source` set to the briefcase's name, key and changeset. Auto-route (3.9) can reuse it to compare requests.
      - `routeBriefcase` runs one route at a time and refuses a second while one is running. It throws when the briefcase can't be read or the helper can't handle the request; a routing failure comes back as a response with status `failed`.
    - Tested in jest:
      - `applySettings` keeps the defaults and ignores undefined values.
      - On a temp copy of the live snapshot with the published helper, a run with `elbow` 3 reads the same layout and markers as `test-data/arc-request.json` (with that elbow penalty), routes all 12 stops in 13 legs, and passes on 78 + 13 progress lines. A second run started during it is refused.
  - Chunk 3.4, `RoutingWidget` — done.
    - The "BHoM routing" widget replaces the Phase 0 spike widget in the right panel of the viewer frontstage. `RoutingSpikeWidget.tsx` and its CSS are deleted, as are the spike IPC methods (`runHelper`, `readBriefcase`, `writeTestBox`, `pushChanges`) and `HelperSpikeResult`. `briefcaseSpike.ts` stays for chunks 3.6 and 3.7, still covered by `spikes.test.ts`.
    - `RoutingIpc.routeDefaults()` gives the panel the `routing.config.json` defaults and systems (`routeDefaults` in `backend/routeRun.ts`).
    - Settings: service (its section comes with it), algorithm (A* or Dijkstra), grid spacings, penalties, the three tier multipliers and adjacency, and the section (round diameter, or rectangular width and height). Mode is shown as Loop. The fields are plain HTML in a `<form>`.
      - Sliders, with the value beside them: matrix spacing 0.5–4 m (step 0.5), leg spacing 0.5–2 m (step 0.25; 0.5 m takes minutes on the test case), wall, beam and crossover penalties 0–20 and elbow 0–10 (step 0.5). A range stretches to take in a config default outside it.
      - Number fields, with `min` limits (multipliers ≥ 1, section sizes ≥ 0.01 m), so the browser blocks Run while a value is invalid.
      - The dropdowns use the theme's colours (`--iui-color-background` and `--iui-color-text`, falling back to black and white). A transparent `<select>` left its option list white on white in Studio's dark theme.
    - Run sends the settings to `route`. While it runs, the form is locked and a `<progress>` bar shows "Reading the iModel and starting the router…" (indeterminate), then "Cost matrix n / 78" and "Leg n / 13", from the `routing-progress` events.
    - Results (`RoutingResults.tsx`): status, routing time and iModel read time (ms), the stop order by name, a row per leg (from → to, length, cost, elbows, wall and beam penetrations, crossings, solve time) with a totals row, the cost breakdown, and the warnings. A failed leg's row is red, with its message as a tooltip. An error from the backend shows in red.
    - Tested in jest (jsdom, with the IPC proxy and progress listener faked, on the contract's example request and response): the form starts from the defaults and sends the edited settings, changing the service resets the section, the progress labels and bar follow the events, and the results table, totals row and warnings appear. `routeDefaults` is tested in the backend. `pnpm build` bundles the widget and its CSS.
    - **Curtis check — pass** (2026-12-10, on the live "Arc Drawing - BHoM routing"). The warm-up paid the cold start at activation (`helper warm-up: ok after 15231 ms`). Run showed the progress bar and then the results: status ok, the order S8 S9 S7 S2 S5 S6 S12 S11 S4 S10 S1 S3, 13 legs, 264.4 m, cost 639.5, 69 elbows, 11 wall and 18 beam crossings, and no crossovers. The iModel was read in 36 ms and routed in 2.9 s.
      - That differs from the snapshot because User A has reclassified the live model since changeset 7: Open office is no longer `no-route`, so S3 has no spur or warning (two `stopInProhibitedSpace` warnings, for S1 and S2), and leg 1 now crosses a wall.
      - **Decision:** Curtis runs on the live model and may differ from the tests. The jest and NUnit expectations stay pinned to the changeset 7 snapshot and `test-data/arc-request.json`, which remain the test case.
  - Chunk 3.5, viewer decorators — done.
    - `RoutingDecorator` (`frontend/RoutingDecorator.ts`) is added to the view manager when the app activates and removed when it deactivates. After each Run the widget hands it the `RouteResult`, and it draws in spatial views:
      - each routed leg's `path` as a 4 px line, in six colours cycled by leg, so neighbouring legs differ. Failed legs have no path.
      - a marker per terminal: the origin as a green square "O", each stop as a blue circle numbered in visiting order, and a stop the order leaves out as a grey "–". Hovering shows the name ("3: S7").
      - optionally ("Show the 1 m leg grid in the view", under Run), the leg grid's nodes as grey dots.
    - Paths and grid are world overlays, drawn over the model: at 3.15 m the routes sit in the beam zone, under the L2 slab and inside the ceiling, so depth-tested graphics would be hidden in most views.
    - The grid is worked out in the frontend from the run's request, with the same rules as `Create.GridModel` (Space containment with routable Spaces winning on shared edges, prohibited Spaces and column clearance removed). On `arc-request.json` it gives the router's 1,822 nodes at 1 m and 471 at 2 m, which the test checks, so the two can't drift apart unnoticed.
    - The decorator keeps the last result: closing and reopening the panel shows the same results, and changing iModel clears them.
    - Tested in jest: the grid counts above; a path and colour per routed leg; the origin and stop labels, including a stop left out of the order; the decorator draws a path per leg and a marker per terminal, the grid only when asked, and nothing before a run, after clearing or in a drawing view; activation adds the decorator and deactivation removes it; the widget hands over the result and switches the grid.
  - Chunk 3.6, `ductWriter` — done.
    - `placeDucts(db, result)` (`backend/ductWriter.ts`) writes one `Generic:PhysicalObject` per segment of the response, risers included, into the "MEP Routing" model and category (created if missing), and saves. It doesn't push; that's chunk 3.7.
      - Geometry, relative to the segment's start (the placement origin): a capped `Cone` for a round section; a capped `Box` for a rectangular one, its width across the run in plan and its height vertical (a riser lays its width along x). Zero-length segments are skipped.
      - `UserLabel`: "fire-protection leg 1 pipe 1" (system, leg, kind, piece in the leg).
      - `jsonProperties.bhomRouting`: system, kind, leg, from and to (names), piece, length, section, the leg's length and cost, and the run (time, changeset, stop order by name, total length and cost).
      - First, in the same `EditTxn`: deletes every element of the same system placed by an earlier run, pushed or not, and any element marked `bhomRouting.spike = "B"` (the two Phase 0 test boxes, `[2-4]` and `[2-5]`). Other systems' ducts stay. Shared locks on the root Subject, dictionary and model, and exclusive locks on what it deletes, as in Phase 0.
      - Refuses a read-only iModel, a route read from another iModel (`source.iModelKey`), and a route with no segments.
    - IPC: `placeDucts(result)` returns a `DuctWriteResult` (placed, length, replaced, Spike B boxes deleted). The widget sends back the `RouteResult` it shows, so the backend keeps no state between Run and Place.
    - Widget: a "Place pipes" (or "Place ducts") button under the results. It reports, for example, "Placed 85 pipes (278.0 m) in the MEP Routing model, replacing 85 from the last run. Saved in the briefcase, not pushed."
    - Tested in jest on a temp copy of the live snapshot, routed with the published helper: 85 pipes placed, labelled and tagged with the route, and the two Spike B boxes deleted; nothing left unsaved; the first pipe's origin is its segment's start. An HVAC run placed alongside is left alone when the fire-protection run is placed again, which replaces its own 85. Routes from another iModel or with no segments are refused. The cone and box geometry, the riser orientation and the zero-length skip are tested on their own. The widget test checks the button and its report.
    - **Curtis check — pass** (2026-12-10, live model): "Place pipes" placed 82 pipes and deleted the two Spike B boxes; in a later session, placing again replaced the run within the session ("78 placed, 78 replaced").
      - The pipes are selectable `Generic:PhysicalObject` elements under MEP Routing › Physical Object.
      - Pushing is done from Studio's **Version control** tab, outside our app: Place pipes only saves to the briefcase, and the user pushes to share with the other users. The first run went out as one changeset (with the box deletions), the later one as changeset #12.
      - Found by that check: the first version replaced only unpushed elements (`txns.queryLocalChanges`), so a run after a push left the pushed pipes in place and the options piled up (160 pipes in the briefcase). Confirmed on a read-only copy of the briefcase: only the second session's two transactions were pending.
      - **Decision:** a run replaces all of its system's elements in MEP Routing, pushed or not. A pushed option lives on in the iModel's history (and its Named Version, once made). Tested by placing, reopening the file and placing again.
  - Chunk 3.7, commit option — replaced by a decision.
    - Pushing and naming versions stay in Studio's Version control tab (see the decisions above), so the panel has no push button.
    - Removed the Phase 0 spike code, which was kept only for this push: `backend/briefcaseSpike.ts` (`readBriefcase`, `writeTestBox`, `pushPendingChanges`), `backend/tests/spikes.test.ts`, and the `Briefcase*Result` types in `common/RoutingIpc.ts`. Its read and write code lives on in `imodelReader` and `ductWriter`; the Phase 0 evidence stays in `phase0-results.md`.
- **Stretch: auto-route on model changes.** A user changes the room layout or the room classification in the iModel, and the app reroutes by itself.
  - An "Auto-route" toggle in the widget, off by default.
  - The backend listens for changes to the active briefcase: local transactions (`TxnManager` events such as `onCommitted` and `onChangesApplied`) and pulled changesets. Confirm the exact events in `@itwin/core-backend` 5.15 at the start of the chunk.
  - Each change restarts a 120 s timer. When 120 s pass with no change, the backend re-reads the `RoutingRequest`. If it differs from the last run's request (ignoring `source`), it routes again and the widget refreshes the results, the decorators and the progress bar. Comparing requests, rather than filtering change events, also means our own duct writes never trigger a run, and changes that don't touch routing (e.g. a label) are ignored.
  - It catches changes to Spaces (footprint, tier from the `ArcRouting` aspect), Walls, Beams, Columns and the markers, because they all feed the request.
  - An automatic run refreshes the preview only. Writing ducts and pushing stay buttons, so the model is never changed behind the user's back. If you'd rather auto-run also place the ducts, that's a small switch on top.
  - A run already in progress isn't interrupted. A change during a run restarts the timer, and the next run starts after it.

**Phase 4: handoff to User C.**
- Each option is a changeset plus a **Named Version** in User B's iModel, which is a copy of A's made with iModels API `fromiModelVersion`. Record which version of A it came from.
- Agree with User C on the per-option metadata they'll compare.

**Next steps carried from Phase 2:**
- The reader's `stopInProhibitedSpace` message still says "the router must open it". Reword it for the spur in `backend/routingRequest.ts`, and regenerate `test-data/arc-request.json` with `tools/dump-request` (this needs the `test-data/Arc Drawing - live.bim` snapshot).
- Helper cold start of about 18 s, mostly loading BHoM: measure where it goes; try loading only the assemblies routing needs, and a ReadyToRun publish.
- Grid and terminal speed: cache Space bounds before BHoM `IsContaining`; `AddTerminal` scans every grid point to find a cell's corners, which could be computed directly.
- Move `Routing.Engine` to netstandard2.0, as BHoM toolkits are, before it moves into a BHoM Toolkit.
- Check the local BHoM_Engine clone used to look up methods against the NuGet `10.0.0-alpha.5.0` build, and move to BHoM `10.0.0` once it's released.
- Without the half-spacing offset, grid points can sit inside a wall's thickness or edges can run along a centreline. The default offset avoids both; handle them if the offset is ever turned off.
- jest sometimes prints "a worker process has failed to exit gracefully". The tests pass; find the open handle.
- Raise the `ShortestPathResult.Cost` bug on BHoM_Engine (also under "Open items").
- TreeRouter, only on request.

**Stretch goals:**
- several services routed one after another (HVAC, then sprinklers), with each run penalising the nodes earlier runs used
- vertical drops to each marker's real height
- the two-level (under or through beams) grid
- a fully turn-aware fast A* (Spike C showed BHoM A* is fast enough for the demo)
- mapping ducts to BIS (custom schema mixing in `DistributionSystems:IDistributionFlowElement`)
- contributing to BHoM_Engine: the fix for the `ShortestPathResult.Cost` bug, a faster priority-queue A*, and turn penalties
- an `osx-arm64` helper build

## Open items to settle with others

- **User A:**
  - stop markers are in (Valve + `routingStopInlet` PipingPort). Confirm the class names and `arc` JSON keys stay as they are in `Arc Drawing.bim`, and whether stops will ever carry `sequence`.
  - S1 (Clean lab), S2 (Secure archive) and S3 (Open office) are in `no-route` rooms; Open office was reclassified by hand at changeset 7. Is that intended as a test of the stop exception?
  - what did "Added Secondary Structure" change? Beam and column counts are unchanged.
  - the ceiling element sits inside the L2 slab (3.55–3.6 m): is that intended, and what is the real ceiling or void height? We default to routing at 3.15 m.
- **Arc Drawing iModel:** "Arc Drawing - BHoM routing" exists in the iTwin "Test". Does it become User B's working copy, or stay a test? Phase 4 plans User B's copy as `fromiModelVersion` of User A's hosted iModel; that only works if User A's model is in the iTwin Platform rather than only a local `.bim`.
- **BHoM:** raise the `ShortestPathResult.Cost` bug on BHoM_Engine (see "Key technical findings").
- **Engineering intent:** a loop (supply and return, or a ring main) versus a branching tree for each system. Fire-protection sprinkler mains are often trees or ring mains. Both are planned, with loop first.
- **Section sizes:** pipe or duct size per system and column clearance (we default to 0.15 m).
- **User C:** who creates the copy iModel and the Named Versions, and how options are compared.

## Verification

1. `dotnet test` on Routing.Tests (the known-answer layouts listed in Phase 2).
2. `pnpm test` in `studio-app` (jest): contract, config, reader and writer on temp copies of the test iModels, `arc-request.json` validity, and the helper round trip against the published exe. These need no Studio sign-in.
3. Helper CLI: `Routing.Helper --file test-data/arc-request.json` gives the expected stop order, path, cost and duct count.
4. Packaging: `pnpm package`, check the ZIP holds `dist\assets\helper\win-x64\` and the licence notice, install it on a machine **without BHoM installed** (or with ProgramData BHoM inaccessible), then run a route.
5. In Studio (`pnpm dev` + `pnpm start` on the live iModel "Arc Drawing - BHoM routing"):
   - Check the loop leaves the riser outlet in Plant / riser, visits all 12 fire-protection stops, comes back, and avoids Clean lab, Secure archive and Open office. The S1, S2 and S3 stops are reached through the exception, each with a warning.
   - Check the route uses the corridors and passages rather than cutting through `route` rooms, enters the Meeting suite only to reach its stop, and never passes through a column.
   - Raise `penalties.elbow` and check the number of elbows falls.
   - Raise `penalties.beamPenetration` and check the number of beam crossings falls. On "Arc Drawing - BHoM routing" it stays at 18, the layout's minimum (see Phase 2, chunk 10), so check it on a layout with a way round a beam.
   - Watch the progress bar run through the cost matrix and the legs.
   - The app's backend log lines (tagged `|bhom-routing|`: the warm-up, and a `route:` line per run) are in `%LOCALAPPDATA%\Bentley\Logs\iTwinStudio\itwin-studio-app\itwin-studio-app.<date>.log`.
   - Tree mode: only once TreeRouter is asked for.
   - Stretch: with Auto-route on, change a Space's classification, wait 120 s, and check the route updates on its own.
6. Commit an option, push it, and confirm the changeset and Named Version appear on the iModel (portal or `GET /imodels/{id}/changesets`). Reopen it in Curtis and confirm the ducts show in the "MEP Routing" model.
