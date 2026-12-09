import * as fs from "fs";
import { IModelHost, type StandaloneDb } from "@itwin/core-backend";
import type { RoutingRequest, RoutingSpace } from "../../common/RoutingContract";
import { buildRoutingRequest, spacesContaining } from "../routingRequest";
import { compileSchema, describeErrors } from "./contractSchemas";
import { cacheDirFor, liveBim, openTempCopy } from "./testData";

describe("spacesContaining", () => {
  const room = (id: string, x0: number, x1: number): RoutingSpace =>
    ({ id, name: id, tier: "high", footprint: [[x0, 0], [x1, 0], [x1, 4], [x0, 4]], zMin: 0, zMax: 3 });
  const spaces = [room("0x1", 0, 5), room("0x2", 5, 10)];

  it("finds the Space around a point, and both Spaces for a point on their shared wall line", () => {
    expect(spacesContaining(spaces, [2, 2, 1]).map((s) => s.id)).toEqual(["0x1"]);
    expect(spacesContaining(spaces, [5, 2, 1]).map((s) => s.id)).toEqual(["0x1", "0x2"]);
    expect(spacesContaining(spaces, [12, 2, 1])).toEqual([]);
  });
});

(fs.existsSync(liveBim) ? describe : describe.skip)("buildRoutingRequest on the live Arc Drawing snapshot (changeset 7)", () => {
  let db: StandaloneDb;
  let file: string;
  let request: RoutingRequest;
  const spaceName = (id: string) => request.spaces.find((s) => s.id === id)?.name;

  beforeAll(async () => {
    await IModelHost.startup({ cacheDir: cacheDirFor("request") });
    ({ db, file } = openTempCopy(liveBim));
    request = await buildRoutingRequest(db, { source: { name: "Arc Drawing - BHoM routing" } });
  });

  afterAll(async () => {
    db?.close();
    await IModelHost.shutdown();
    fs.rmSync(file, { force: true });
  });

  it("is a valid RoutingRequest", () => {
    const validate = compileSchema("routing-request.schema.json");
    expect(validate(request) ? [] : describeErrors(validate.errors)).toEqual([]);
  });

  it("routes fire protection as a 100 mm round pipe loop on the configured grid", () => {
    expect(request).toMatchObject({
      schemaVersion: "1.0", units: "m", system: "fire-protection", outputKind: "pipe", mode: "loop", algorithm: "astar",
      section: { shape: "round", diameter: 0.1 },
      grid: { extent: { min: [0, 0], max: [60, 38] }, routingHeight: 3.15, matrixSpacing: 2, legSpacing: 1 },
    });
    expect([request.spaces.length, request.walls.length, request.beams.length, request.columns.length]).toEqual([25, 49, 11, 44]);
  });

  it("starts and ends at the FP riser's outlet port, in Plant / riser", () => {
    expect(request.origin).toEqual({
      id: "0xbd", portId: "0xbe", name: "FP riser – L1", position: [7, 18, 1], positionSource: "port", spaceId: "0xae",
    });
    expect(spaceName(request.origin.spaceId)).toBe("Plant / riser");
    // No routingReturn marker: the loop closes at the origin.
    expect(request.return).toBeUndefined();
  });

  it("visits the 12 stop inlet ports S1 to S12, each in the Space its arc.spaceId names", () => {
    expect(request.stops.map((s) => s.name)).toEqual(Array.from({ length: 12 }, (_, i) => `S${i + 1}`));
    expect(request.stops.every((s) => s.positionSource === "port" && s.portId && s.position[2] === 1 && s.sequence === undefined)).toBe(true);
    expect(request.stops[0]).toEqual({
      id: "0xbf", portId: "0xc0", name: "S1", stopId: "routing-stop-44-mxg0am1y",
      position: [22.346632, 30.943372, 1], positionSource: "port", spaceId: request.spaces.find((s) => s.name === "Clean lab")?.id,
    });
    expect(request.stops.map((s) => spaceName(s.spaceId))).toEqual([
      "Clean lab", "Secure archive", "Open office", "Meeting suite", "Workplace", "Served zone",
      "Support", "Meeting rooms", "South cross corridor", "North cross corridor", "North cross corridor", "South cross corridor",
    ]);
  });

  it("warns only that S1, S2 and S3 sit in no-route Spaces", () => {
    expect(request.warnings?.map((w) => [w.code, w.elementId])).toEqual([
      ["stopInProhibitedSpace", "0xbf"], ["stopInProhibitedSpace", "0xc1"], ["stopInProhibitedSpace", "0xc3"],
    ]);
  });

  it("rejects a system with no settings, and one with no markers", async () => {
    await expect(buildRoutingRequest(db, { system: "chilled-water" })).rejects.toThrow("known systems");
    await expect(buildRoutingRequest(db, { system: "hvac-supply" })).rejects.toThrow("No usable routingOrigin marker for hvac-supply");
  });
});
