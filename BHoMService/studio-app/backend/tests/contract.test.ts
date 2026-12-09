import * as path from "path";
import { Geometry } from "@itwin/core-geometry";
import type { CostBreakdown, Point3, RoutingRequest, RoutingResponse } from "../../common/RoutingContract";
import { compileSchema, contractDir, describeErrors, readJson } from "./contractSchemas";

describe("Routing request contract", () => {
  const validate = compileSchema("routing-request.schema.json");
  const example = readJson(path.join(contractDir, "routing-request.example.json")) as RoutingRequest;

  it("accepts the hand-written example", () => {
    const valid = validate(example);
    expect(describeErrors(validate.errors)).toEqual([]);
    expect(valid).toBe(true);
  });

  it("accepts the optional parts: a rectangular section, a return terminal and stop sequences", () => {
    // Typed as RoutingRequest, so a type that drifts from the schema fails here or at compile time.
    const variant: RoutingRequest = {
      ...example,
      section: { shape: "rectangular", width: 0.3, height: 0.2 },
      return: { ...example.origin, name: "FP riser return" },
      stops: example.stops.map((stop, i) => ({ ...stop, sequence: i + 1 })),
    };
    expect(validate(variant)).toBe(true);
    expect(describeErrors(validate.errors)).toEqual([]);
  });

  it.each<[string, (r: any) => void, string]>([
    ["a non-SI unit", (r) => { r.units = "mm"; }, "/units"],
    ["no stops", (r) => { r.stops = []; }, "/stops"],
    ["an unknown tier", (r) => { r.spaces[0].tier = "corridor"; }, "/spaces/0/tier"],
    ["a 3D point where 2D is expected", (r) => { r.walls[0].start = [0, 2, 0]; }, "/walls/0/start"],
    ["an element id that is not Id64", (r) => { r.beams[0].id = "48"; }, "/beams/0/id"],
    ["a stop without stopId", (r) => { delete r.stops[0].stopId; }, "/stops/0"],
    ["an unknown property on a stop", (r) => { r.stops[0].inlet = [9, 5, 1]; }, "/stops/0"],
    ["an unknown property on the origin", (r) => { r.origin.outlet = [1.5, 5, 1]; }, "/origin"],
    ["a tier multiplier below 1", (r) => { r.penalties.tierMultipliers.preferred = 0.5; }, "/penalties/tierMultipliers/preferred"],
  ])("rejects %s", (_name, change, errorPath) => {
    const broken = structuredClone(example);
    change(broken);
    expect(validate(broken)).toBe(false);
    expect(validate.errors?.map((e) => e.instancePath)).toContain(errorPath);
  });
});

describe("Routing response contract", () => {
  const validate = compileSchema("routing-response.schema.json");
  const example = readJson(path.join(contractDir, "routing-response.example.json")) as RoutingResponse;

  const sum = (values: number[]) => values.reduce((a, b) => a + b, 0);
  const polylineLength = (points: Point3[]) =>
    sum(points.slice(1).map((p, i) => Geometry.hypotenuseXYZ(p[0] - points[i][0], p[1] - points[i][1], p[2] - points[i][2])));
  const costParts = (c: CostBreakdown) => c.length + c.room + c.elbow + c.wall + c.beam + c.reuse;

  it("accepts the hand-written example", () => {
    const valid = validate(example);
    expect(describeErrors(validate.errors)).toEqual([]);
    expect(valid).toBe(true);
  });

  it("has an example whose numbers add up, so Phase 2 can use it as a reference", () => {
    for (const leg of example.legs) {
      const of = <T extends { legIndex: number }>(items: T[]) => items.filter((x) => x.legIndex === leg.index);
      expect(polylineLength(leg.path)).toBeCloseTo(leg.length, 9);
      expect(leg.cost.length).toBeCloseTo(leg.length, 9);
      expect(costParts(leg.cost)).toBeCloseTo(leg.cost.total, 9);
      expect(sum(of(example.segments).map((s) => s.length))).toBeCloseTo(leg.length, 9);
      expect(of(example.fittings).filter((f) => f.kind === "elbow")).toHaveLength(leg.counts.elbows);
      expect(of(example.penetrations).filter((p) => p.kind === "wall")).toHaveLength(leg.counts.wallPenetrations);
      expect(of(example.penetrations).filter((p) => p.kind === "beam")).toHaveLength(leg.counts.beamPenetrations);
    }
    const { totals, legs } = example;
    expect(totals.length).toBeCloseTo(sum(legs.map((l) => l.length)), 9);
    expect(costParts(totals.cost)).toBeCloseTo(totals.cost.total, 9);
    for (const key of ["total", "length", "room", "elbow", "wall", "beam", "reuse"] as const)
      expect(totals.cost[key]).toBeCloseTo(sum(legs.map((l) => l.cost[key])), 9);
    expect(totals.counts.elbows).toBe(sum(legs.map((l) => l.counts.elbows)));
    expect(totals.solveTime).toBeCloseTo(sum(legs.map((l) => l.solveTime)), 9);
  });

  it("accepts a partial run with a failed leg and a tree-mode branch", () => {
    const failed = { ...example.legs[1], status: "failed" as const, message: "S2 is unreachable", path: [], openedSpaceIds: [] };
    // Typed as RoutingResponse, so a type that drifts from the schema fails here or at compile time.
    const partial: RoutingResponse = {
      ...example,
      status: "partial",
      legs: [example.legs[0], failed, { ...example.legs[2], from: { kind: "branch" } }],
    };
    expect(validate(partial)).toBe(true);
    expect(describeErrors(validate.errors)).toEqual([]);
  });

  it.each<[string, (r: any) => void, string]>([
    ["a non-SI unit", (r) => { r.units = "mm"; }, "/units"],
    ["a stop reference without stopId", (r) => { delete r.legs[0].to.stopId; }, "/legs/0/to"],
    ["an origin reference with a stopId", (r) => { r.legs[0].from.stopId = "S1"; }, "/legs/0/from"],
    ["a negative cost", (r) => { r.legs[0].cost.wall = -1; }, "/legs/0/cost/wall"],
    ["an unknown fitting kind", (r) => { r.fittings[0].kind = "bend"; }, "/fittings/0/kind"],
    ["a 2D path point", (r) => { r.legs[0].path[0] = [1.5, 5]; }, "/legs/0/path/0"],
    ["a non-Id64 penetrated element", (r) => { r.penetrations[0].elementId = "48"; }, "/penetrations/0/elementId"],
    ["a section the request schema rejects", (r) => { r.segments[0].section = { shape: "round" }; }, "/segments/0/section"],
    ["missing totals", (r) => { delete r.totals; }, ""],
  ])("rejects %s", (_name, change, errorPath) => {
    const broken = structuredClone(example);
    change(broken);
    expect(validate(broken)).toBe(false);
    expect(validate.errors?.map((e) => e.instancePath)).toContain(errorPath);
  });
});
