import * as fs from "fs";
import * as os from "os";
import * as path from "path";
import { IModelHost, StandaloneDb } from "@itwin/core-backend";
import type { Point3, Polygon } from "../../common/RoutingContract";
import { type BuildingLayout, centrelineOf, type ElementRow, footprintOf, placementOf, readBuildingElements } from "../imodelReader";

// Offline reader tests on temp copies of test-data files; each block is skipped when its file is missing.
// liveBim: snapshot of the live iModel "Arc Drawing - BHoM routing" (tools/snapshot-briefcase); expectations are for changeset 7.
// oldBim: copy of the original Arch/Arc Drawing.bim, which predates User A's ArcRouting schema.
const liveBim = path.resolve(__dirname, "../../../test-data/Arc Drawing - live.bim");
const oldBim = path.resolve(__dirname, "../../../test-data/Arc Drawing - copy.bim");
// Its own IModelHost cache: jest runs test files in parallel, and two hosts sharing a cache folder lock each other out.
const cacheDir = path.join(os.tmpdir(), "bhom-routing-cache-reader");

/** Copies a test-data file to a temp standalone file, so the source is never opened or changed. */
function openTempCopy(source: string): { db: StandaloneDb; file: string } {
  const file = path.join(os.tmpdir(), `arc-reader-${Date.now()}-${path.basename(source).replace(/\W+/g, "-")}`);
  fs.copyFileSync(source, file);
  StandaloneDb.convertToStandalone(file);
  return { db: StandaloneDb.openFile(file), file };
}

/** Signed area in plan: positive for counter-clockwise. */
const signedArea = (polygon: Polygon) =>
  polygon.reduce((sum, [x1, y1], i) => {
    const [x2, y2] = polygon[(i + 1) % polygon.length];
    return sum + (x1 * y2 - x2 * y1) / 2;
  }, 0);

const row = (yaw: number, low: Point3, high: Point3, origin: Point3 = [0, 0, 0]): ElementRow =>
  ({ id: "0x1", json: undefined, origin, yaw, pitch: 0, roll: 0, low, high });

/** placementOf, failing the test when the element has no geometry. */
const placed = (element: ElementRow) => {
  const placement = placementOf(element);
  if (!placement)
    throw new Error("expected a placement");
  return placement;
};

describe("imodelReader geometry", () => {
  it("places the bounding box by origin and yaw, keeping footprints counter-clockwise", () => {
    // A 4 x 0.2 m wall along local x, placed at (10, 5) and turned 90°: it runs north from (10, 3) to (10, 7).
    const placement = placed(row(90, [-2, -0.1, 0], [2, 0.1, 3], [10, 5, 0]));
    const footprint = footprintOf(placement);
    expect(footprint).toEqual([[10.1, 3], [10.1, 7], [9.9, 7], [9.9, 3]]);
    expect(signedArea(footprint)).toBeCloseTo(0.8, 9);
    expect(centrelineOf(placement)).toEqual({ start: [10, 3], end: [10, 7], width: 0.2 });
  });

  it("takes the long axis of the box as the centreline", () => {
    expect(centrelineOf(placed(row(0, [5.85, 0, 3], [6.15, 38, 3.6])))).toEqual({ start: [6, 0], end: [6, 38], width: 0.3 });
  });

  it("treats an element without a bounding box as having no geometry", () => {
    expect(placementOf({ ...row(0, [0, 0, 0], [1, 1, 1]), low: undefined, high: undefined })).toBeUndefined();
    expect(placementOf(row(0, [1, 1, 1], [0, 0, 0]))).toBeUndefined();
  });
});

const tierCounts = (layout: BuildingLayout) => {
  const count = (tier: string) => layout.spaces.filter((s) => s.tier === tier).length;
  return { preferred: count("preferred"), high: count("high"), low: count("low"), prohibited: count("prohibited") };
};

(fs.existsSync(liveBim) ? describe : describe.skip)("imodelReader on the live Arc Drawing snapshot (changeset 7)", () => {
  let db: StandaloneDb;
  let file: string;
  let layout: BuildingLayout;

  beforeAll(async () => {
    await IModelHost.startup({ cacheDir });
    ({ db, file } = openTempCopy(liveBim));
    layout = await readBuildingElements(db);
  });

  afterAll(async () => {
    db?.close();
    await IModelHost.shutdown();
    fs.rmSync(file, { force: true });
  });

  it("reads 25 Spaces, 49 Walls, 11 Beams and 44 Columns, with no warnings", () => {
    expect([layout.spaces.length, layout.walls.length, layout.beams.length, layout.columns.length]).toEqual([25, 49, 11, 44]);
    expect(layout.warnings).toEqual([]);
  });

  it("takes tiers from the ArcRouting aspect: 16 preferred, 4 high, 2 low, 3 prohibited", () => {
    expect(tierCounts(layout)).toEqual({ preferred: 16, high: 4, low: 2, prohibited: 3 });
    // Open office became no-route in User A's "Arc manual edit".
    expect(layout.spaces.filter((s) => s.tier === "prohibited").map((s) => s.name).sort()).toEqual(["Clean lab", "Open office", "Secure archive"]);
    expect(layout.spaces.find((s) => s.name === "Plant / riser")?.tier).toBe("high");
    expect(layout.spaces.find((s) => s.name === "Meeting suite")?.tier).toBe("low");
  });

  it("reads Space footprints that tile the 60 x 38 m floor", () => {
    expect(layout.extent).toEqual({ min: [0, 0], max: [60, 38] });
    expect(layout.spaces[0]).toEqual({
      id: "0xa2", name: "South perimeter", tier: "preferred",
      footprint: [[0, 0], [60, 0], [60, 2], [0, 2]], zMin: 0, zMax: 3.6,
    });
    for (const space of layout.spaces)
      expect(signedArea(space.footprint)).toBeGreaterThan(0);
    expect(layout.spaces.reduce((sum, s) => sum + signedArea(s.footprint), 0)).toBeCloseTo(60 * 38, 6);
  });

  it("keeps arc.spaceId as spaceKey on the Spaces that have one", () => {
    const keyed = layout.spaces.filter((s) => s.spaceKey);
    // The 8 rooms and the 2 cross corridors; perimeters and passages carry no arc.spaceId.
    expect(keyed).toHaveLength(10);
    expect(layout.spaces.find((s) => s.name === "Clean lab")?.spaceKey).toBe("space-2i-mxg0ag04");
  });

  it("reads walls as 0.2 m axis-aligned centrelines over the full height", () => {
    for (const wall of layout.walls) {
      expect(wall.width).toBe(0.2);
      expect(wall.start[0] === wall.end[0] || wall.start[1] === wall.end[1]).toBe(true);
      expect([wall.zMin, wall.zMax]).toEqual([0, 3.6]);
    }
    expect(layout.walls[0]).toEqual({ id: "0x2d", start: [0, 0], end: [60, 0], width: 0.2, zMin: 0, zMax: 3.6 });
  });

  it("reads beams running north-south at x = 0, 6, ... 60, 0.3 m wide, z 3.0 to 3.6", () => {
    expect(layout.beams.map((b) => b.start[0])).toEqual([0, 6, 12, 18, 24, 30, 36, 42, 48, 54, 60]);
    for (const beam of layout.beams)
      expect(beam).toMatchObject({ start: [beam.start[0], 0], end: [beam.start[0], 38], width: 0.3, zMin: 3, zMax: 3.6 });
  });

  it("reads columns as 0.35 m square footprints with their grid labels", () => {
    expect(layout.columns[0]).toEqual({
      id: "0x67", label: "A/1", footprint: [[-0.175, -0.175], [0.175, -0.175], [0.175, 0.175], [-0.175, 0.175]], zMin: 0, zMax: 3.6,
    });
    for (const column of layout.columns)
      expect(signedArea(column.footprint)).toBeCloseTo(0.35 * 0.35, 9);
    expect(new Set(layout.columns.map((c) => c.label)).size).toBe(44);
  });
});

(fs.existsSync(oldBim) ? describe : describe.skip)("imodelReader on an iModel without the ArcRouting schema", () => {
  let db: StandaloneDb;
  let file: string;
  let layout: BuildingLayout;

  beforeAll(async () => {
    await IModelHost.startup({ cacheDir });
    ({ db, file } = openTempCopy(oldBim));
    layout = await readBuildingElements(db);
  });

  afterAll(async () => {
    db?.close();
    await IModelHost.shutdown();
    fs.rmSync(file, { force: true });
  });

  it("falls back to JsonProperties for routeClassification, with one warning", () => {
    expect(layout.warnings).toEqual([expect.objectContaining({ code: "aspectClassMissing" })]);
    expect(tierCounts(layout)).toEqual({ preferred: 16, high: 5, low: 2, prohibited: 2 });
  });
});
