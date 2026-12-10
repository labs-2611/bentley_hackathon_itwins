import * as fs from "fs";
import * as path from "path";
import { IModelHost, type StandaloneDb } from "@itwin/core-backend";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import type { RoutingRequest } from "../../common/RoutingContract";
import type { RouteSettings, RoutingProgress } from "../../common/RoutingIpc";
import { HelperClient } from "../helperClient";
import { applySettings, routeBriefcase, routeDefaults } from "../routeRun";
import { readJson } from "./contractSchemas";
import { cacheDirFor, liveBim, openTempCopy } from "./testData";

const helperExe = path.resolve(__dirname, "../../assets/helper/win-x64/Routing.Helper.exe");
const arcRequest = readJson(path.resolve(__dirname, "../../../test-data/arc-request.json")) as RoutingRequest;

describe("routeDefaults", () => {
  it("gives the panel the config defaults the test request was read with, and every configured system", () => {
    const defaults = routeDefaults();

    expect({ ...arcRequest.grid, ...defaults.grid }).toEqual(arcRequest.grid);
    expect(defaults).toMatchObject({ system: "fire-protection", algorithm: "astar", penalties: arcRequest.penalties });
    expect(Object.keys(defaults.systems)).toEqual(["fire-protection", "hvac-supply", "hvac-return"]);
    expect(defaults.systems["fire-protection"]).toEqual({ outputKind: "pipe", section: arcRequest.section });
  });
});

describe("applySettings", () => {
  it("puts the panel's values on top of the config defaults and ignores undefined ones", () => {
    const settings: RouteSettings = {
      grid: { legSpacing: 0.5, matrixSpacing: undefined },
      penalties: { beamPenetration: 10, elbow: undefined, tierMultipliers: { low: 6 } },
      section: { shape: "rectangular", width: 0.4, height: 0.3 },
    };

    const request = applySettings(arcRequest, settings);

    expect(request.grid).toEqual({ ...arcRequest.grid, legSpacing: 0.5 });
    expect(request.penalties).toEqual({
      ...arcRequest.penalties, beamPenetration: 10, tierMultipliers: { ...arcRequest.penalties.tierMultipliers, low: 6 },
    });
    expect(request.section).toEqual(settings.section);
    expect(request.stops).toBe(arcRequest.stops);
  });

  it("keeps every default for empty settings", () => {
    expect(applySettings(arcRequest, {})).toEqual(arcRequest);
  });
});

// Needs the live snapshot (tools/snapshot-briefcase) and the published helper (pnpm build:helper).
(fs.existsSync(liveBim) && fs.existsSync(helperExe) ? describe : describe.skip)("routeBriefcase on a copy of the live snapshot", () => {
  let db: StandaloneDb;
  let file: string;
  const helper = new HelperClient();

  beforeAll(async () => {
    await IModelHost.startup({ cacheDir: cacheDirFor("route") });
    ({ db, file } = openTempCopy(liveBim));
  });

  afterAll(async () => {
    helper.stop();
    db?.close();
    await IModelHost.shutdown();
    fs.rmSync(file, { force: true });
  });

  it("reads the briefcase with the settings, routes the loop and passes the progress on; a second run waits its turn", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const progress: RoutingProgress[] = [];

    const run = routeBriefcase(db, helper, { penalties: { elbow: 3 } }, (p) => progress.push(p));
    await expect(routeBriefcase(db, helper, {})).rejects.toThrow("A route is already running.");
    const { request, response } = await run;

    // The same layout and markers as the committed test request, with the panel's elbow penalty.
    expect({ ...request, source: arcRequest.source }).toEqual({ ...arcRequest, penalties: { ...arcRequest.penalties, elbow: 3 } });
    expect(request.source).toMatchObject({ iModelKey: db.key });
    expect(response.status).toBe("ok");
    expect(response.stopOrder).toHaveLength(12);
    expect(response.legs).toHaveLength(13);
    expect(progress).toHaveLength(78 + 13);
    expect(progress[progress.length - 1]).toEqual({ stage: "legs", done: 13, total: 13 });
  }, 150000);
});
