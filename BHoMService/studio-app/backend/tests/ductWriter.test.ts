import * as fs from "fs";
import * as path from "path";
import { type GeometricElement3d, type IModelDb, IModelHost, StandaloneDb } from "@itwin/core-backend";
import { OpenMode } from "@itwin/core-bentley";
import { QueryRowFormat } from "@itwin/core-common";
import { Box, Cone, Range3d } from "@itwin/core-geometry";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import type { RoutingSegment } from "../../common/RoutingContract";
import type { RouteResult } from "../../common/RoutingIpc";
import { placeDucts, ROUTING_MODEL_NAME, segmentGeometry } from "../ductWriter";
import { HelperClient } from "../helperClient";
import { routeBriefcase } from "../routeRun";
import { cacheDirFor, liveBim, openTempCopy } from "./testData";

const helperExe = path.resolve(__dirname, "../../assets/helper/win-x64/Routing.Helper.exe");

describe("segmentGeometry", () => {
  const segment = (end: [number, number, number], section: RoutingSegment["section"]): RoutingSegment =>
    ({ legIndex: 0, kind: "duct", start: [10, 20, 3], end, length: 0, section });
  const near = (a: Range3d | undefined, b: Range3d) => expect(a?.isAlmostEqual(b)).toBe(true);

  it("gives a round section a capped cone along the segment, relative to its start", () => {
    const cone = segmentGeometry(segment([10, 24, 3], { shape: "round", diameter: 0.2 }));

    expect(cone).toBeInstanceOf(Cone);
    near(cone?.range(), Range3d.createXYZXYZ(-0.1, 0, -0.1, 0.1, 4, 0.1));
  });

  it("gives a rectangular section a box with its width across the run and its height vertical", () => {
    const box = segmentGeometry(segment([13, 20, 3], { shape: "rectangular", width: 0.4, height: 0.3 }));

    expect(box).toBeInstanceOf(Box);
    near(box?.range(), Range3d.createXYZXYZ(0, -0.2, -0.15, 3, 0.2, 0.15));
  });

  it("lays a rectangular riser's width along x and its height along y", () => {
    const box = segmentGeometry(segment([10, 20, 1], { shape: "rectangular", width: 0.4, height: 0.3 }));

    near(box?.range(), Range3d.createXYZXYZ(-0.2, -0.15, -2, 0.2, 0.15, 0));
  });

  it("skips a zero-length segment", () => {
    expect(segmentGeometry(segment([10, 20, 3], { shape: "round", diameter: 0.1 }))).toBeUndefined();
  });
});

async function routingElements(db: IModelDb) {
  const ecsql = `SELECT e.ECInstanceId id, e.UserLabel label, e.JsonProperties json FROM Generic.PhysicalObject e
    JOIN BisCore.PhysicalPartition p ON e.Model.Id = p.ECInstanceId WHERE p.CodeValue = '${ROUTING_MODEL_NAME}'`;
  const rows: { id: string; label: string; json: string }[] = [];
  for await (const row of db.createQueryReader(ecsql, undefined, { rowFormat: QueryRowFormat.UseECSqlPropertyNames }))
    rows.push(row.toRow() as { id: string; label: string; json: string });
  return rows.map((r) => ({ ...r, routing: JSON.parse(r.json).bhomRouting }));
}

// Needs the live snapshot (tools/snapshot-briefcase) and the published helper (pnpm build:helper).
(fs.existsSync(liveBim) && fs.existsSync(helperExe) ? describe : describe.skip)("placeDucts on a copy of the live snapshot", () => {
  let db: StandaloneDb;
  let file: string;
  let result: RouteResult;
  const helper = new HelperClient();

  beforeAll(async () => {
    await IModelHost.startup({ cacheDir: cacheDirFor("ducts") });
    ({ db, file } = openTempCopy(liveBim));
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    result = await routeBriefcase(db, helper, {}, () => {});
  }, 150000);

  afterAll(async () => {
    helper.stop();
    db?.close();
    await IModelHost.shutdown();
    fs.rmSync(file, { force: true });
  });

  it("places a pipe per segment, labelled and tagged with the route, and deletes the Spike B test boxes", async () => {
    const before = await routingElements(db);
    expect(before.map((e) => e.label)).toEqual(["Spike B test box", "Spike B test box"]);

    const written = await placeDucts(db, result);

    const segments = result.response.segments;
    expect(written).toMatchObject({ placed: segments.length, replaced: 0, spikeBoxesDeleted: 2 });
    expect(written.length).toBeCloseTo(segments.reduce((sum, s) => sum + s.length, 0), 6);
    const after = await routingElements(db);
    expect(after).toHaveLength(segments.length);
    expect(after[0].label).toBe("fire-protection leg 1 pipe 1");
    expect(after[0].routing).toMatchObject({
      system: "fire-protection", kind: "pipe", leg: 1, from: "FP riser – L1", piece: 1, section: { shape: "round", diameter: 0.1 },
      run: { stopOrder: ["S8", "S9", "S7", "S2", "S5", "S6", "S12", "S11", "S4", "S10", "S1", "S3"], length: result.response.totals.length },
    });
    const first = db.elements.getElement<GeometricElement3d>(after[0].id);
    expect(first.placement.origin.toArray()).toEqual(segments[0].start);
    expect(first.placement.bbox.isNull).toBe(false);
    expect(db.txns.hasUnsavedChanges).toBe(false);
  });

  it("replaces the same system's earlier run, even after the iModel is reopened, and leaves another system's ducts alone", async () => {
    const segments = result.response.segments;
    const hvac: RouteResult = {
      ...result,
      request: { ...result.request, system: "hvac-supply", outputKind: "duct", section: { shape: "rectangular", width: 0.4, height: 0.3 } },
      response: { ...result.response, segments: segments.map((s) => ({ ...s, kind: "duct", section: { shape: "rectangular", width: 0.4, height: 0.3 } })) },
    };
    expect(await placeDucts(db, hvac)).toMatchObject({ placed: segments.length, replaced: 0, spikeBoxesDeleted: 0 });

    expect(await placeDucts(db, result)).toMatchObject({ placed: segments.length, replaced: segments.length, spikeBoxesDeleted: 0 });

    // Elements that are no longer local changes (pushed, in a briefcase) are replaced too.
    db.close();
    db = StandaloneDb.openFile(file, OpenMode.ReadWrite);
    result = { ...result, request: { ...result.request, source: { ...result.request.source, iModelKey: db.key } } };
    expect(await placeDucts(db, result)).toMatchObject({ placed: segments.length, replaced: segments.length, spikeBoxesDeleted: 0 });

    const elements = await routingElements(db);
    expect(elements.filter((e) => e.routing.system === "fire-protection")).toHaveLength(segments.length);
    expect(elements.filter((e) => e.routing.system === "hvac-supply")).toHaveLength(segments.length);
  });

  it("refuses a route read from another iModel, or one with nothing to place", async () => {
    await expect(placeDucts(db, { ...result, request: { ...result.request, source: { iModelKey: "another" } } })).rejects.toThrow("another iModel");
    await expect(placeDucts(db, { ...result, response: { ...result.response, status: "failed", segments: [] } })).rejects.toThrow("no segments");
  });
});
