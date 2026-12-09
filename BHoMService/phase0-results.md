# Phase 0 results: setup and spikes

Date: 2026-12-09. Machine: Windows 11, .NET SDK 9.0.321, Node 22.23.5, pnpm 11.29.0, iTwin Studio 1.15.2 (iTwin.js 5.15.1, AppUI 5.36.0), Curtis (`itwin-studio-app`) 0.0.24.

## Verdict

| Spike | Verdict | What is proven | What is still open |
|---|---|---|---|
| **C** BHoM from NuGet, headless, bundled | **GO** | Pinned NuGet BHoM works headless and self-contained. Nothing loads from ProgramData. A* is fast enough at 1 m. Paths are optimal on the direction-expanded graph. | Nothing. One BHoM bug to work around (see C.4). |
| **A** Process spawn and packaging | **GO** | A Node process spawns the helper through the app's `HelperClient` and exchanges JSON lines, both under jest and inside Curtis (see A.4 and A.5). `pnpm package` ships the helper in `dist/assets/helper/win-x64/`. The helper runs from the extracted ZIP. | Optionally, installing the ZIP into Studio. |
| **B** Read, write, push through the briefcase | **GO** | In Curtis, "Read iModel" passed on "Arc Drawing - BHoM routing" (B.5), "Write test box" passed on the active briefcase (B.4), and "Push changes" pushed changeset 1 in 1.9 s from our own backend (B.6). | Nothing. |

No fallback from the plan is needed so far. If the Curtis run of A fails, use **Fallback 1** (a localhost HTTP helper). If writing through `getActiveBriefcase()` fails in Curtis (for example, a read-only briefcase), use the plan's fallback: **write from the frontend through `BriefcaseConnection` + `EditTools`**.

## Setup

| Step | Result | Evidence |
|---|---|---|
| pnpm 11 | **pass** (already present) | `pnpm --version` → `11.29.0`, a user-level npm global in `%APPDATA%\npm`. No elevation needed. |
| Scaffold | **pass** | `npx @itwin/studio-apps-cli@latest apps init --name=bhom-routing --template=viewer` in 15 s. The CLI uses `--name` as the folder name too, so it created `bhom-routing/`, which was renamed to `studio-app/`. The app id stays `bhom-routing`. |
| `pnpm install` | **pass** | 56 s. |
| `pnpm build` (template) | **pass, with warnings** | 60 s. The template pins `@itwin/core-*` 5.15.2 and AppUI 5.37.1, which are newer than this Studio's runtime (5.15.1 / 5.36.0): "could cause issues". The backend bundle is tiny because Studio supplies the `@itwin` packages at runtime, so this only affects types. Pin down if anything misbehaves in Curtis. |
| `pnpm dev` | **pass** | Watch build reports "Compiled frontend and backend. Ready for iTwin Studio." |
| `pnpm start` in Curtis | **not run** | Needs your sign-in. See "What you need to do next". |
| `iTwinStudio developer enable` | **not needed for Phase 0** | The template README says Curtis loads local apps without developer support. Developer support (admin) is needed only for "Debug in Studio" (debugger attach and auto-reload). |

## Spike C: BHoM from NuGet, headless and bundled (GO)

### C.1 Packages and pinning
- `dotnet/Directory.Packages.props` uses central package management with `BHoM` and `BHoM.Engine` pinned to `[10.0.0-alpha.5.0]`. `dotnet/Directory.Build.props` sets `RestorePackagesWithLockFile`, plus `RestoreLockedMode` when `ContinuousIntegrationBuild=true`. `dotnet/nuget.config` clears machine feeds and uses nuget.org only. `global.json` pins SDK 9.0.321 (`latestFeature`).
- `packages.lock.json` resolves exactly `10.0.0-alpha.5.0` for both packages, with content hashes. `BHoM.Engine` pulls in `CompareNETObjects`, `MongoDB.Bson`, `Mono.Reflection`, `Microsoft.Windows.Compatibility` and `Microsoft.CSharp`.
- The packages hold 31 oM and 30 Engine DLLs, all netstandard2.0 (more than the plan listed, which is harmless).

### C.2 Headless 3×3 run and assembly audit
`Spike.BHoM.exe` (self-test mode) calls `BH.Engine.Base.Compute.LoadAllAssemblies(AppContext.BaseDirectory)`, builds a 3×3 `Graph` of `BH.oM.MEP.System.Node`, then runs both searches and audits every loaded assembly:

```
Runtime        : .NET 9.0.23, runtime dir ...\scratchpad\spike-publish\     <- self-contained runtime
LoadAllAssemblies returned 62 assemblies
3x3 A*       : nodes 5, length 4, cost 4, curves 4, path 0,0 > 1,0 > 1,1 > 2,1 > 2,2
3x3 Dijkstra : nodes 5, length 4, cost 4
BHoM assemblies loaded in process: 61; outside base directory: 0
Any assembly from ProgramData: 0
SELFTEST PASS
```

- `RunExtensionMethod` (used by A* to get node positions through `Analytical_Engine`) works off the bundled DLLs. Relations had no `Curve`, so the reflection path was exercised.
- The only ProgramData-shaped strings in `BHoM_Engine.dll` are the default `Assemblies` / `Settings` folder names, which are used when `LoadAllAssemblies` is called without a folder. We always pass a folder.

### C.3 Publish
`dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false`

| Measure | Value |
|---|---|
| Publish time (warm) | 2–4 s |
| Folder size | **90 MB**, 291 files (the plan estimated about 70 MB) |
| Cold start of the self-test (first run, new files, likely a Defender scan) | 2.1 s |
| Warm start of the self-test | 0.27–0.30 s |
| Same self-test from the extracted `pnpm package` ZIP | PASS, 0 assemblies outside the folder |

### C.4 BHoM bug: `ShortestPathResult.Cost` is wrong when weights vary
The benchmark first showed cost 210 for the 1 m expanded grid, where the optimum is 98. The cause, from `BHoM_Engine/Analytical_Engine/Query/Graph/AStarShortestPath.cs` (develop):
- The edge cost is stored on the **target node** (`m_Fragments[r.Target].Cost = length * r.Weight`), and every later expansion overwrites it.
- `AStarResult` then sums the **predecessor's** stale `Cost`. `DijkstraShortestPath` has the same pattern.
- The **search itself is still correct**, because relaxation uses the value it has just written. Checked against a heap-based reference Dijkstra on the same graph (table below): every path BHoM returned is optimal, including on randomly weighted grids.

**Consequence:** never read `ShortestPathResult.Cost`. Recompute it from `result.Relations` as Σ length × weight (that's `Query.EdgeCost` in the spike). The path, `Relations` and `Curves` are reliable. Worth raising upstream on BHoM_Engine.

### C.5 Benchmark (60 × 38 m, corner to corner, half-spacing offset, elbow penalty 2 m)
These are worst-case full-diagonal legs on an empty grid, in a published Release build. Times are BHoM `AStarShortestPath` only (graph build listed separately). Where a case ran twice, both times are shown.

| Case | Grid points | Graph nodes | Relations | Build ms | **A\* ms** | Path length | BHoM `Cost` | True cost | Optimal | Elbows |
|---|---|---|---|---|---|---|---|---|---|---|
| plain 2 m | 570 | 570 | 2,182 | 1 | **10 / 15** | 94 | 94 | 94 | 94 | 35 |
| plain 1 m | 2,280 | 2,280 | 8,924 | 13 | **146 / 149** | 96 | 96 | 96 | 96 | 73 |
| expanded 2 m | 570 | 2,282 | 6,552 | 6 | **162 / 210** | 94 | 150 ✗ | 96 | 96 | 1 |
| expanded 1 m | 2,280 | 9,122 | 26,778 | 43 | **1,753 / 1,859** | 96 | 210 ✗ | 98 | 98 | 1 |
| random weights ×[1,4], plain 1 m | 2,280 | 2,280 | 8,924 | 9 | 148 | 96 | 242.41 ✗ | 167.63 | 167.63 | 44 |
| random weights, expanded 2 m | 570 | 2,282 | 6,552 | 10 | 107 | 94 | 466.30 ✗ | 202.21 | 202.21 | 6 |

Commands: `Spike.BHoM.exe --bench plain-2m plain-1m expanded-2m expanded-1m random-1m random-expanded-2m`.

**Reading it:**
- The plain grid gives staircase routes (35 and 73 elbows) because it has no turn cost. The direction-expanded grid gives the single-elbow L. This confirms the plan's turn expansion.
- With the 12 stops now in the test file (see "Test case has changed"), the cost matrix is 14 × 13 / 2 = **91 searches**:
  - plain 2 m: about 91 × 15 ms ≈ **1.4 s**
  - plain 1 m: about 91 × 150 ms ≈ **14 s**
- The final legs are 13 searches on expanded 1 m, **≤ 1.9 s each** in this worst case, so **≤ 25 s** in total. Real legs are shorter, and walls and prohibited rooms remove nodes, so expect less.
- **The custom fast A\* isn't needed for the demo.** Run the cost matrix on plain 2 m, or plain 1 m if you accept about 15 s, and the final legs on expanded 1 m. Show per-leg progress in the panel.

### C.6 JSON-lines worker
`Spike.BHoM.exe --serve` reads one JSON object per line and writes one per line. Logs go to stderr, so stdout stays clean:

```
in : {"id":1,"op":"route","size":3}
out: {"id":1,"ok":true,"op":"route","algorithm":"BH.Engine.Analytical.Query.AStarShortestPath","pathNodes":5,"length":4,"cost":4,"path":["0,0","1,0","1,1","2,1","2,2"],"elapsedMs":55,...,"bhomEngineFrom":"...\\spike-publish\\Analytical_Engine.dll"}
in : not json
out: {"ok":false,"error":"'not json' is an invalid JSON literal. ..."}     <- worker survives bad input
in : {"id":3,"op":"shutdown"}
out: {"id":3,"ok":true}  (exit 0)
```

The first request takes 55 ms (JIT); later ones take about 1 ms.

## Spike A: process spawn and packaging (GO, including in Curtis)

### A.1 What was built (in `studio-app/`)
- `common/RoutingIpc.ts`: the IPC interface (`runHelper`, `readBriefcase`, `writeTestBox`) on channel `StudioHost.appChannel("routing")`.
- `backend/helperClient.ts`: a long-lived JSON-lines child process with a request id map, timeout and exit handling.
  - It finds the helper with `StudioHost.resolveAssetPath("assets/helper/win-x64/Spike.BHoM.exe")`, which resolves to `<app>/dist/assets/...`.
  - If that fails, it falls back to `getLocations().appInstallationDir/<appId>/dist/...`.
- `backend/index.ts`: an `IpcHandler` subclass registered in `activateBackend`. `deactivateBackend` unregisters it and shuts the helper down.
- `frontend/RoutingSpikeWidget.tsx`: a right-panel widget on the viewer frontstage with three buttons, which shows the raw JSON results. It is registered in `frontend/index.tsx` with `UiItemsManager.register(..., { stageIds: [frontstageId] })`.
- `package.json`:
  - `build:helper` runs `dotnet publish ... -o assets/helper/win-x64`.
  - `build` = `build:helper` + `apps build ... --copy assets`.
  - `dev` = watch build with `--copy assets`. It doesn't republish the helper, so run `pnpm build:helper` once first.

### A.2 Evidence
| Check | Result |
|---|---|
| `jest` backend test "Spike A: helper process": `HelperClient` with `resolveAssetPath` mocked to `studio-app/assets/helper/win-x64/Spike.BHoM.exe`, request `{op:"route",size:3}` | **pass**: `{id:1, ok:true, pathNodes:5, length:4}`, and `bhomEngineFrom` is inside the helper folder |
| `pnpm build` (helper publish + app build + copy) | **pass**, 79 s. `dist/assets/helper/win-x64` holds 291 files |
| `pnpm package` | **pass**, 60 s. `bhom-routing-0.0.0.zip` is **40 MB** with 301 entries, **291 under `dist\assets\helper\win-x64\`** |
| Run `Spike.BHoM.exe` from the extracted ZIP | **pass**: SELFTEST PASS, 0 assemblies outside the extracted folder |
| `eslint`, `tsc` (backend and frontend) | clean |
| Inside Curtis (`pnpm start`, click "Run BHoM helper") | **pending: your sign-in** |

### A.3 Findings
- **`.npmignore` whitelists only `dist/**`, `README.md`, `package.json` and `frontend/assets/*`.** A top-level `assets/helper/` would **not** be packaged. The working route is `apps build --copy assets`, which puts the helper under `dist/assets/`, where both `.npmignore` and `resolveAssetPath("assets/...")` expect it.
  - `apps package --externalAssets` (alpha) is an alternative. It puts files next to `package.json` after install, but `resolveAssetPath` wouldn't find them there.
- The ZIP stores paths with backslashes (`dist\assets\...`). That's fine on Windows, but check it if the macOS build is ever attempted.
- The ZIP doesn't yet include a BHoM LGPL-3.0 notice. Add `assets/helper/THIRD-PARTY-NOTICES.txt` before sharing the ZIP.
- No Studio lint rule restricts `child_process`. The only JSX restrictions are on `iframe`/`object`/`script`/`style` tags (CSP).

### A.4 First run in Curtis
Clicking "Run BHoM helper" the first time gave:
```
Spike A: BHoM helper: failed
spawn dist\assets\helper\win-x64\Spike.BHoM.exe ENOENT
```
- **Cause.** For a local app, `StudioHost.resolveAssetPath` returns a path relative to Curtis's working folder. `fs.existsSync` found it, but `spawn` was given `cwd` set to the exe's own folder, and on Windows it resolves a relative command against that `cwd`. It therefore looked for `dist\…\dist\…\Spike.BHoM.exe`.
- **Second bug.** Clicking again gave `helper request 1 timed out after 60000 ms`. After the failed spawn, `HelperClient` kept the dead process as if it were running.
- **Fix** (`backend/helperClient.ts`):
  - `path.resolve` the located path.
  - Keep the child only once `spawn` succeeds.
  - On `error` or `exit`, forget the child and fail any pending requests.
- **Tests.** Two new jest tests cover this: a relative `resolveAssetPath`, and recovery after a failed spawn. With the fix removed, the relative-path test fails with the same `spawn … ENOENT`. With it, all 6 backend tests pass.

### A.5 Rerun in Curtis (after the fix)
"Run BHoM helper" on "Arc Drawing - BHoM routing":
```
Spike A: BHoM helper: ok in 15759 ms
helperPath:  ...\BHoMService\studio-app\dist\assets\helper\win-x64\Spike.BHoM.exe
spawnMs: 989, roundTripMs: 15758
response: ok, AStarShortestPath, pathNodes 5, length 4, cost 4, path 0,0 > 1,0 > 1,1 > 2,1 > 2,2, elapsedMs 140
bhomEngineFrom: ...\studio-app\dist\assets\helper\win-x64\Analytical_Engine.dll
```
- The helper ran from the app's `dist` folder, and BHoM loaded from there, not from ProgramData.
- **Timing.** The search took 140 ms, but the round trip was 15.8 s. This was the first start from a folder of newly built files: the process loads all of BHoM's assemblies, and Defender likely scanned them. Offline, a warm start took 0.3 s.
  - A second click, with the helper already running, should take well under a second.
  - The plan now starts the helper when the app activates, so the user doesn't wait on the first run.

## Spike B: read, write and push through the active briefcase (GO, including in Curtis)

### B.1 What was built
`backend/briefcaseSpike.ts`, called from the IPC handler on `StudioHost.getActiveBriefcase()`:
- **Read.** ECSQL counts of `BuildingSpatial.Space`, `ArchitecturalPhysical.Wall`, `StructuralPhysical.Beam` and `StructuralPhysical.Column`, plus routing stops. It then reads one Space, the origin `PipeworkPhysical.Valve` and its `PipingPort` (filtered by `json_extract(JsonProperties,'$.arc.arcRole')`), with `JsonProperties.arc` parsed.
- **Write.**
  - Takes shared locks on the root Subject and the dictionary. This is a no-op on optimistic-locking iModels and required on pessimistic ones.
  - Reuses or inserts a `PhysicalModel` "MEP Routing" and a `SpatialCategory` "MEP Routing".
  - Inserts one `Generic:PhysicalObject` 1 × 0.2 × 0.2 m box at (7.5, 18, 3.15), with `jsonProperties.bhomRouting`.
  - All of this happens in **one `withEditTxn(db, "…", txn => …)`**, which saves on success and abandons on any throw.

### B.2 Evidence (jest on a copy: `test-data/Arc Drawing - copy.bim` → temp copy → `StandaloneDb.convertToStandalone` → open read-write)
```
counts: { spaces: 25, walls: 49, beams: 11, columns: 44, stops: 12 }
space : 0xa2 "South perimeter", bbox (0,0,0)-(60,2,3.6), arc { spaceUse: "corridor", routeClassification: "route", area: 120, ... }
valve : 0xbd "FP riser – L1", origin (0,0,0), bbox (6.9,17.9,0.8)-(7.1,18.1,1), arc { arcRole: "routingOrigin", system: "fire-protection", outlet: [7,18,1] }
port  : 0xbe "Fire protection routing outlet", parent 0xbd, origin (7,18,1), arc { arcRole: "routingOutlet" }
write : { modelId: "0xd7", categoryId: "0xd8", elementId: "0xda", hasPendingTxns: true, isReadonly: false }
reopen: 1 Generic.PhysicalObject in the "MEP Routing" partition, userLabel "Spike B test box"   -> pass
```

The source file hash is unchanged (`16cd5d3b…b0b3`, the same for `Arch/Arc Drawing.bim` and the copy). All writes went to a temp copy.

### B.3 Findings
- **iTwin.js 5.9+ deprecates direct writes.** `PhysicalModel.insert(db…)`, `SpatialCategory.insert(db…)`, `db.elements.insertElement` and `db.saveChanges` are deprecated in favour of an `EditTxn` scope. iTwin.js lint fails on the old calls. The spike already uses `withEditTxn`, and the Phase 3 `ductWriter` should too.
- Not yet known: whether Curtis opens the active briefcase read-write, and whether its own edit tools hold an `EditTxn` that conflicts. That's what the in-Curtis "Write test box" click will tell us. If the briefcase turns out to be read-only, use the frontend `BriefcaseConnection` + `EditTools` fallback.
- **Push isn't tested yet.** It needs an iModel in the iTwin Platform created from Arc Drawing.bim, plus the collaboration app. Nothing has been created.

### B.4 Write in Curtis
"Write test box" on "Arc Drawing - BHoM routing" in Curtis:
```
Spike B: write: ok in 867 ms
{ "modelId": "0x20000000001", "categoryId": "0x20000000002", "elementId": "0x20000000004", "hasPendingTxns": true, "isReadonly": false }
```
- The briefcase is writable (`isReadonly: false`).
- The new IDs carry briefcase prefix 2 (`0x2000…`), as expected for a briefcase from the iTwin Platform.
- `withEditTxn` saved without clashing with Curtis.
- The change is waiting to be pushed (`hasPendingTxns: true`).

### B.5 Read in Curtis
"Read iModel" on "Arc Drawing - BHoM routing" (briefcase key `8ff1f8ee-…`):
```
Spike B: read: ok in 22 ms
counts: spaces 25, walls 49, beams 11, columns 44, stops 12
space 0xa2 "South perimeter": 0,0,0 to 60,2,3.6; arc.spaceUse corridor, routeClassification route
valve 0xbd "FP riser – L1": arc.arcRole routingOrigin, system fire-protection, outlet [7, 18, 1]
port  0xbe (parent 0xbd) "Fire protection routing outlet" at 7, 18, 1; arc.arcRole routingOutlet
```
- The results match the offline run on the copy exactly, so the platform iModel kept the `arc` JSON properties and the stops.
- The Spaces exist even though the model tree only lists categories. They sit under "Arc Spatial".

### B.6 Push: from our own backend, not the collaboration app
- `BriefcaseDb.pushChanges` takes its access token from Studio's own sign-in (`IModelHost.authorizationClient`). Our backend can therefore push directly, and the collaboration app isn't needed.
- The panel has a new "Push changes to the iTwin Platform" button.
  - It calls `pushPendingChanges` in `backend/briefcaseSpike.ts` and returns the changeset before and after, the push time, and whether anything is left pending.
  - It refuses a standalone file (jest test), and does nothing if there's nothing to push.
- **Result — pass.** After a second "Write test box" (24 ms, element `0x20000000005`), "Push changes" returned:
  ```
  Spike B: push: ok in 1932 ms
  { "pushed": true, "changesetBefore": { "id": "", "index": 0 },
    "changesetAfter": { "id": "ad021b1074be92d12e862fdd711bbf30a610d362", "index": 1 },
    "pushMs": 1931, "hasPendingTxns": false }
  ```
  - The iModel went from no changesets to changeset 1, and nothing is left pending.
  - Studio's sign-in was enough: no token handling in our code, and no collaboration app.
  - The changeset went to **"Arc Drawing - BHoM routing"**. Its model tree now shows Arc Physical, Arc Spatial and **MEP Routing**. MEP Routing has the MEP Routing category and two Physical Objects, "Spike B test box" `[2-4]` and `[2-5]`.
    - Both writes (B.4 and this one) were on that iModel, and the push carried both boxes in one changeset.
    - The second write was fast (24 ms) because the model, category and locks were already in place.
  - "Test Model" was never written to.
  - **Follow-up for Phase 3:** the router reuses the "MEP Routing" model and category. Before its first push, it should delete the two test boxes.

## Test case has changed: stop markers already exist
User A's commits `962c8b7` "Added Routing Stop Elements" and `06fa68d` "Added Secondary Structure" changed `Arch/Arc Drawing.bim` after the plan was written. The current file has:

| Role | Class | Count | `arc` data |
|---|---|---|---|
| Routing stop | `PipeworkPhysical:Valve` | 12 (S1–S12) | `arcRole: routingStop`, `system: fire-protection`, `spaceId` (matches the Space's `arc.spaceId`), `routingStopId`, `inlet: [x,y,1]`; no `sequence` |
| Stop inlet | `PipeworkPhysical:PipingPort` (child of the stop Valve) | 12 | `arcRole: routingStopInlet`; Placement origin = inlet point |

Where the stops are:

| Space | Tier | Stops |
|---|---|---|
| Clean lab | no-route | S1 |
| Secure archive | no-route | S2 |
| Open office | route | S3 |
| Meeting suite | conditional | S4 |
| Workplace | route | S5 |
| Served zone | route | S6 |
| Support | route | S7 |
| Meeting rooms | conditional | S8 |
| South cross corridor | corridor | S9, S12 |
| North cross corridor | corridor | S10, S11 |

Only some Spaces carry `arc.spaceId`. The corridor-type perimeter and passage Spaces don't, but every stop's `spaceId` resolves.

## Arc Drawing iModel in the iTwin Platform
An iModel can only be seeded from a `.bim` when it's created (iModels API `creationMode: "fromBaseline"`). `tools/create-imodel/create-imodel.mjs` does this. You ran it with your own token; the snapshot was accepted without conversion.

```
node BHoMService/tools/create-imodel/create-imodel.mjs --itwin "03f84245-f45d-4f2d-ac8a-4b9cacd6f5c8" --name "Arc Drawing - BHoM routing" --file "Arch/Arc Drawing.bim"
Baseline file: ...\Arch\Arc Drawing.bim (1978368 bytes)
Created iModel 0bbafb07-5647-40e1-8cbb-bf393844055b "Arc Drawing - BHoM routing" (state: notInitialized)
Uploaded to azure storage
Baseline state: initializationScheduled (0 s) ... initialized (11 s)
```

| Item | Value |
|---|---|
| iTwin | "Test", `03f84245-f45d-4f2d-ac8a-4b9cacd6f5c8` |
| Arc Drawing iModel | "Arc Drawing - BHoM routing", `0bbafb07-5647-40e1-8cbb-bf393844055b` |
| Empty iModel | "Test Model" |

The iTwin lookup (`--find-itwin`) uses the iTwins API's `$search` parameter; plain `search` is rejected with a 422.

## Changes to the plan
These findings have been written into the relevant sections of `BHoM Service Integration.md`: Packaging, Key technical findings, Test case, Multi-stop routing, Folder layout, Phases, Open items and Verification.

## Commit chunks

Nothing has been committed by me. Your commits `7dc6ed3` (scaffold) and `b6e68ef` (.NET spike) already hold the scaffold and all of `dotnet/`. However, `b6e68ef` also committed **314 `bin/` and `obj/` files** under `dotnet/Spike.BHoM/`. The new `BHoMService/.gitignore` can't untrack them.

### Phase 0: what's in the working tree now
1. **chore: ignore build output and untrack dotnet bin/obj**
   - `BHoMService/.gitignore` (new: `dotnet/**/bin/`, `dotnet/**/obj/`, `test-data/*.bim`)
   - `studio-app/.gitignore` (adds `assets/helper`, `*.tsbuildinfo`)
   - the `git rm -r --cached` of `dotnet/Spike.BHoM/bin` and `obj` (already run, now staged)
2. **feat(studio-app): spawn BHoM helper over JSON-lines IPC (Spike A)**
   - `common/RoutingIpc.ts`, `backend/helperClient.ts`
   - `backend/index.ts`, `backend/tests/index.test.ts`
   - `package.json` (`build:helper`, `--copy assets`)
3. **feat(studio-app): read/write active briefcase (Spike B)**
   - `backend/briefcaseSpike.ts`, `backend/tests/spikes.test.ts`
4. **feat(studio-app): Phase 0 spike widget**
   - `frontend/RoutingSpikeWidget.tsx`, `frontend/index.tsx`
5. **docs: Phase 0 results and plan update**
   - `phase0-results.md`, `BHoM Service Integration.md`

Chunks 2–4 touch `backend/index.ts` together, so 2 and 3 can be one commit if you prefer.

### Proposed chunks for the later phases
**Phase 1: contract and test data**
1. `contract/` JSON schemas (request and response) and a hand-written example.
2. `studio-app/routing.config.json`: class and `arc` path mapping (origin, outlet, stop, inlet), tier map, default penalties.
3. `backend/imodelReader.ts` + jest tests on the .bim copy. This is the same reader the app uses.
4. `tools/dump-request` (uses the reader) + committed `test-data/arc-request.json`.

**Phase 2: routing helper (C#)**
1. `Routing.Engine` + `Routing.Tests` projects. C# contract records and JSON I/O.
2. `RoutingGrid` + `PenaltyModel` (tiers, column no-go, wall and beam crossings), with tests.
3. `ToBHoMGraph` + `TurnExpansion` + `LegRouter`, with own cost recompute. Tests: straight corridor, detour, elbow versus penetration, corridor preference.
4. `CostMatrix` + `TourOrder` (Held–Karp, nearest-neighbour + 2-opt), with the 3-stop test.
5. Occupancy rules, stop exception and stitching, with tests.
6. `ToDucts` / `ToPipes` + `Routing.Helper` (stdin loop + `--file`). Switch `build:helper` to it and retire `Spike.BHoM`. Smoke test on `arc-request.json`.
7. `TreeRouter`.

**Phase 3: Studio app**
1. `helperClient` hardening (restart, timeouts) + the real `route` IPC method.
2. Request building from `imodelReader` in the backend.
3. `ductWriter` (EditTxn, Box/Cone, metadata), with jest tests on the copy.
4. Routing widget: inputs, run, per-leg progress, results table. Replaces the spike widget.
5. Viewer decorators (grid, numbered stops, path).
6. "Commit option": save, push and Named Version prompt.

**Phase 4: handoff**
1. Named Version workflow + the agreed per-option metadata (doc and code).

## What's left
Nothing for the spikes. Confirm which iModel received changeset 1 (see B.6).

## Commands for you to run
1. Build and run in Curtis. The scripts live in `BHoMService/studio-app`, so either `cd` there first or use `pnpm --dir` from the repo root. In one terminal:
   ```powershell
   pnpm --dir BHoMService/studio-app build:helper
   ```
   ```powershell
   pnpm --dir BHoMService/studio-app dev
   ```
   Once it prints "Ready for iTwin Studio", close every Curtis window (otherwise `start` just hands over to the open one and the app isn't loaded), then in a second terminal:
   ```powershell
   pnpm --dir BHoMService/studio-app start
   ```
   Sign in, open an iTwin, open an iModel (ideally one made from Arc Drawing; any iModel works for the helper button), click the sidebar button, and use the "BHoM routing (Phase 0)" panel:
   - **Run BHoM helper** (Spike A in Curtis)
   - **Read iModel** (Spike B read)
   - **Write test box** (Spike B write; only on a throwaway iModel)

   Send me the panel output, or the log from `%LOCALAPPDATA%\Bentley\Logs\iTwinStudio\itwin-studio-app`.
2. Install the collaboration app (needed for push):
   ```powershell
   iTwinStudio apps install imodel-collaboration
   ```
3. Optional, to prove the installed-ZIP path end to end. This installs our app into your Studio; uninstall it with `iTwinStudio apps uninstall bhom-routing`.
   ```powershell
   iTwinStudio apps install "BHoMService/studio-app/bhom-routing-0.0.0.zip"
   ```
4. Optional, admin, only for debugger attach and auto-reload:
   ```powershell
   iTwinStudio developer enable
   ```
