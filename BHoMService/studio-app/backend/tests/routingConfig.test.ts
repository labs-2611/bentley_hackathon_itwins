import * as path from "path";
import type { RoutingRequest } from "../../common/RoutingContract";
import rawConfig from "../../routing.config.json";
import { jsonPathValue, loadRoutingConfig, spaceAspects, spaceFieldValues, spaceTier, systemSettings } from "../routingConfig";
import { compileSchema, contractDir, describeErrors, readJson } from "./contractSchemas";

describe("routing.config.json", () => {
  const config = loadRoutingConfig();

  it("loads, in SI units, with the test case's classes and marker roles", () => {
    expect(config.units).toBe("m");
    expect(config.spaces.class).toBe("BuildingSpatial.Space");
    expect(config.walls.class).toBe("ArchitecturalPhysical.Wall");
    expect(config.beams.class).toBe("StructuralPhysical.Beam");
    expect(config.columns.class).toBe("StructuralPhysical.Column");
    expect(config.markers.rolePath).toBe("$.arc.arcRole");
    expect(config.markers.origin).toMatchObject({ class: "PipeworkPhysical.Valve", role: "routingOrigin", port: { role: "routingOutlet" } });
    expect(config.markers.stop).toMatchObject({ class: "PipeworkPhysical.Valve", role: "routingStop", port: { role: "routingStopInlet" } });
  });

  it("has the planned defaults: 2 m matrix, 1 m legs, 3.15 m routing height, fire protection as round pipe", () => {
    expect(config.defaults.grid).toMatchObject({ matrixSpacing: 2, legSpacing: 1, routingHeight: 3.15, offsetHalfSpacing: true, columnClearance: 0.15 });
    expect(config.defaults.penalties.tierMultipliers).toEqual({ preferred: 1, high: 1.5, low: 4 });
    expect(systemSettings(config, config.defaults.system)).toEqual({ outputKind: "pipe", section: { shape: "round", diameter: 0.1 } });
    expect(() => systemSettings(config, "chilled-water")).toThrow("known systems: fire-protection");
  });

  it("reads routeClassification from the ArcRouting.SpaceRouting aspect and spaceUse from JsonProperties", () => {
    expect(config.spaces.fields).toEqual({
      routeClassification: { aspect: "ArcRouting.SpaceRouting", property: "routeClassification", fallbackPath: "$.arc.routeClassification" },
      spaceUse: { path: "$.arc.spaceUse" },
    });
    expect([...spaceAspects(config)]).toEqual([["ArcRouting.SpaceRouting", ["routeClassification"]]]);
  });

  it.each([
    ["corridor", "route", "preferred"],
    ["room", "route", "high"],
    ["room", "conditional", "low"],
    ["corridor", "conditional", "low"],
    ["room", "no-route", "prohibited"],
  ])("maps spaceUse %s + routeClassification %s to %s", (spaceUse, routeClassification, tier) => {
    expect(spaceTier(config, { spaceUse, routeClassification })).toEqual({ tier, matched: true });
  });

  it.each([
    ["an empty classification", { spaceUse: "room" }],
    ["the code unclassified", { spaceUse: "corridor", routeClassification: "unclassified" }],
    ["no data at all", {}],
  ])("treats %s as Unclassified: low, and says so", (_name, values) => {
    expect(spaceTier(config, values)).toEqual({ tier: "low", matched: false });
  });

  describe("resolving Space fields", () => {
    const json = { arc: { spaceUse: "room", routeClassification: "route" } };
    const aspect = (routeClassification?: string) =>
      ({ "ArcRouting.SpaceRouting": routeClassification === undefined ? {} : { routeClassification } });

    it("prefers the aspect over JsonProperties", () => {
      expect(spaceFieldValues(config, json, aspect("no-route")))
        .toEqual({ values: { routeClassification: "no-route", spaceUse: "room" }, fromFallback: [] });
    });

    it("keeps an empty aspect property empty (User A set Unclassified), without falling back", () => {
      const { values, fromFallback } = spaceFieldValues(config, json, aspect());
      expect(values.routeClassification).toBeUndefined();
      expect(fromFallback).toEqual([]);
      expect(spaceTier(config, values).tier).toBe("low");
    });

    it("falls back to JsonProperties only when the Space has no aspect, and reports it", () => {
      expect(spaceFieldValues(config, json, {}))
        .toEqual({ values: { routeClassification: "route", spaceUse: "room" }, fromFallback: ["routeClassification"] });
    });
  });

  it("reads JSON paths, and gives undefined for a missing step", () => {
    const json = { arc: { outlet: [7, 18, 1], name: "FP riser" } };
    expect(jsonPathValue(json, "$.arc.outlet")).toEqual([7, 18, 1]);
    expect(jsonPathValue(json, "$.arc.missing.deeper")).toBeUndefined();
    expect(jsonPathValue(undefined, "$.arc.name")).toBeUndefined();
  });

  it("gives defaults that make a valid RoutingRequest", () => {
    const example = readJson(path.join(contractDir, "routing-request.example.json")) as RoutingRequest;
    const { system, mode, algorithm, grid, penalties } = config.defaults;
    const request: RoutingRequest = {
      ...example, system, mode, algorithm, penalties,
      grid: { ...grid, extent: example.grid.extent },
      ...systemSettings(config, system),
    };
    const validate = compileSchema("routing-request.schema.json");
    expect(validate(request)).toBe(true);
    expect(describeErrors(validate.errors)).toEqual([]);
  });

  it.each<[string, (c: any) => void, string]>([
    ["a class that is not Schema.Class", (c) => { c.walls.class = "ArchitecturalPhysical.Wall WHERE 1=1"; }, "$.walls.class"],
    ["a role with a quote", (c) => { c.markers.stop.role = "routingStop' OR '1'='1"; }, "$.markers.stop.role"],
    ["a path without $.", (c) => { c.markers.rolePath = "arc.arcRole"; }, "$.markers.rolePath"],
    ["a tier rule on an undefined field", (c) => { c.spaces.tierRules[0].when = { "$.arc.routeClassification": "no-route" }; }, "$.spaces.tierRules[0].when"],
    ["an aspect that is not Schema.Class", (c) => { c.spaces.fields.routeClassification.aspect = "SpaceRouting"; }, "$.spaces.fields.routeClassification.aspect"],
    ["an aspect property with a quote", (c) => { c.spaces.fields.routeClassification.property = "x' OR '1'='1"; }, "$.spaces.fields.routeClassification.property"],
    ["a field with neither path nor aspect", (c) => { c.spaces.fields.spaceUse = { source: "json" }; }, "$.spaces.fields.spaceUse"],
    ["a field path without $.", (c) => { c.spaces.fields.spaceUse.path = "arc.spaceUse"; }, "$.spaces.fields.spaceUse.path"],
    ["an unknown unclassified tier", (c) => { c.spaces.unclassifiedTier = "avoid"; }, "$.spaces.unclassifiedTier"],
    ["an unknown tier", (c) => { c.spaces.tierRules[1].tier = "avoid"; }, "$.spaces.tierRules[1].tier"],
    ["a non-SI unit", (c) => { c.units = "mm"; }, "$.units"],
    ["a tier multiplier below 1", (c) => { c.defaults.penalties.tierMultipliers.high = 0.8; }, "$.defaults.penalties.tierMultipliers.high"],
    ["a zero grid spacing", (c) => { c.defaults.grid.legSpacing = 0; }, "$.defaults.grid.legSpacing"],
    ["a default system with no settings", (c) => { c.defaults.system = "chilled-water"; }, "$.defaults.system"],
    ["a stop rule without stopIdPath", (c) => { delete c.markers.stop.stopIdPath; }, "$.markers.stop.stopIdPath"],
  ])("rejects %s", (_name, change, errorPath) => {
    const broken = structuredClone(rawConfig);
    change(broken);
    expect(() => loadRoutingConfig(broken)).toThrow(`${errorPath}:`);
  });

  it("lists every problem in one error", () => {
    const broken: any = structuredClone(rawConfig);
    broken.units = "mm";
    broken.beams.class = "Beam";
    let message = "";
    try {
      loadRoutingConfig(broken);
    } catch (error) {
      message = (error as Error).message;
    }
    expect(message).toContain("$.units:");
    expect(message).toContain("$.beams.class:");
  });
});
