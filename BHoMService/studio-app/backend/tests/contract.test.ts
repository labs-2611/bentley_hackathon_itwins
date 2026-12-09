import * as path from "path";
import type { RoutingRequest } from "../../common/RoutingContract";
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
