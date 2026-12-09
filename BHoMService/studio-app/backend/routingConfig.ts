import type { OutputKind, RoutingAlgorithm, RoutingGrid, RoutingMode, RoutingPenalties, RoutingSection, Tier } from "../common/RoutingContract";
import rawConfig from "../routing.config.json";

// routing.config.json maps User A's iModel conventions (BIS classes and JsonProperties paths) onto the routing contract,
// so a change on User A's side is a config change, not a code change. SI units: every length is in metres.

/** A JsonProperties path in json_extract syntax, e.g. "$.arc.spaceUse". */
export type JsonPath = string;

export interface TierRule {
  /** Every path must hold exactly this value for the rule to match. Rules are tried in order. */
  when: Record<JsonPath, string>;
  tier: Tier;
}

export interface PortRule {
  class: string;
  role: string;
}

export interface MarkerRule {
  /** ECSQL class name, e.g. "PipeworkPhysical.Valve". */
  class: string;
  /** Value of markers.rolePath that selects this marker. */
  role: string;
  /** Child port that gives the exact connection point. */
  port?: PortRule;
  /** Fallback position ([x, y, z]) on the marker when there is no port. */
  positionPath?: JsonPath;
}

export interface StopRule extends MarkerRule {
  stopIdPath: JsonPath;
  spaceKeyPath?: JsonPath;
  sequencePath?: JsonPath;
}

export interface SystemSettings {
  outputKind: OutputKind;
  section: RoutingSection;
}

export interface RoutingConfig {
  configVersion: "1.0";
  units: "m";
  spaces: { class: string; namePath?: JsonPath; spaceKeyPath?: JsonPath; tierRules: TierRule[]; defaultTier: Tier };
  walls: { class: string; widthPath?: JsonPath };
  beams: { class: string; widthPath?: JsonPath };
  columns: { class: string; labelPath?: JsonPath };
  markers: { rolePath: JsonPath; systemPath: JsonPath; origin: MarkerRule; return?: MarkerRule; stop: StopRule };
  systems: Record<string, SystemSettings>;
  defaults: {
    system: string;
    mode: RoutingMode;
    algorithm: RoutingAlgorithm;
    grid: Omit<RoutingGrid, "extent">;
    penalties: RoutingPenalties;
  };
}

// Class names, paths and roles end up inside ECSQL, so only plain identifiers are allowed.
const EC_CLASS = /^[A-Za-z]\w*\.[A-Za-z]\w*$/;
const JSON_PATH = /^\$(\.[A-Za-z_]\w*)+$/;
const ROLE = /^[\w-]+$/;
const TIERS: readonly Tier[] = ["preferred", "high", "low", "prohibited"];

/** Checks raw config JSON and returns it typed. Throws one error that lists every problem found. */
export function loadRoutingConfig(raw: unknown = rawConfig): RoutingConfig {
  const errors: string[] = [];
  const fail = (at: string, message: string) => errors.push(`${at}: ${message}`);
  const config = raw as RoutingConfig;
  if (typeof raw !== "object" || raw === null)
    throw new Error("routing.config.json: not an object");

  // Every "class", "role" and "*Path" value anywhere in the file, plus the paths used as keys in tier rules.
  const walk = (value: unknown, at: string) => {
    if (typeof value !== "object" || value === null)
      return;
    for (const [key, child] of Object.entries(value)) {
      const here = `${at}.${key}`;
      if (key === "class" && !EC_CLASS.test(String(child)))
        fail(here, `"${String(child)}" is not an ECSQL class name (Schema.Class)`);
      else if (key === "role" && !ROLE.test(String(child)))
        fail(here, `"${String(child)}" is not a plain role value`);
      else if (key.endsWith("Path") && !JSON_PATH.test(String(child)))
        fail(here, `"${String(child)}" is not a JSON path like $.arc.name`);
      walk(child, here);
    }
  };
  walk(raw, "$");

  if (config.configVersion !== "1.0")
    fail("$.configVersion", `expected "1.0", got ${JSON.stringify(config.configVersion)}`);
  if (config.units !== "m")
    fail("$.units", `expected "m" (SI), got ${JSON.stringify(config.units)}`);

  const rules = config.spaces?.tierRules;
  if (!Array.isArray(rules) || rules.length === 0)
    fail("$.spaces.tierRules", "needs at least one rule");
  (Array.isArray(rules) ? rules : []).forEach((rule, i) => {
    const conditions = Object.entries(rule?.when ?? {});
    if (conditions.length === 0)
      fail(`$.spaces.tierRules[${i}].when`, "needs at least one condition");
    for (const [path, value] of conditions) {
      if (!JSON_PATH.test(path))
        fail(`$.spaces.tierRules[${i}].when`, `"${path}" is not a JSON path like $.arc.name`);
      if (typeof value !== "string")
        fail(`$.spaces.tierRules[${i}].when["${path}"]`, "must be a string");
    }
    if (!TIERS.includes(rule?.tier))
      fail(`$.spaces.tierRules[${i}].tier`, `must be one of ${TIERS.join(", ")}`);
  });
  if (!TIERS.includes(config.spaces?.defaultTier))
    fail("$.spaces.defaultTier", `must be one of ${TIERS.join(", ")}`);

  for (const key of ["walls", "beams", "columns"] as const)
    if (typeof config[key]?.class !== "string")
      fail(`$.${key}.class`, "is required");
  for (const key of ["origin", "stop"] as const)
    if (typeof config.markers?.[key]?.class !== "string" || typeof config.markers?.[key]?.role !== "string")
      fail(`$.markers.${key}`, "needs class and role");
  if (typeof config.markers?.stop?.stopIdPath !== "string")
    fail("$.markers.stop.stopIdPath", "is required");

  const defaults = config.defaults;
  if (!config.systems?.[defaults?.system])
    fail("$.defaults.system", `"${defaults?.system}" has no entry in $.systems`);
  const grid = defaults?.grid;
  for (const key of ["matrixSpacing", "legSpacing"] as const)
    if (!(grid?.[key] > 0))
      fail(`$.defaults.grid.${key}`, "must be greater than 0 m");
  const multipliers = defaults?.penalties?.tierMultipliers;
  for (const key of ["preferred", "high", "low"] as const)
    if (!(multipliers?.[key] >= 1))
      fail(`$.defaults.penalties.tierMultipliers.${key}`, "must be at least 1, or the A* heuristic is no longer valid");

  if (errors.length > 0)
    throw new Error(`routing.config.json is invalid:\n  ${errors.join("\n  ")}`);
  return config;
}

/** Reads a "$.a.b" path from parsed JsonProperties; undefined when any step is missing. */
export function jsonPathValue(json: unknown, path: JsonPath): unknown {
  let value: unknown = json;
  for (const step of path.split(".").slice(1)) {
    if (typeof value !== "object" || value === null)
      return undefined;
    value = (value as Record<string, unknown>)[step];
  }
  return value;
}

/** The tier of a Space from its parsed JsonProperties. matched is false when no rule applied and defaultTier was used. */
export function spaceTier(config: RoutingConfig, json: unknown): { tier: Tier; matched: boolean } {
  const rule = config.spaces.tierRules.find((r) => Object.entries(r.when).every(([path, value]) => jsonPathValue(json, path) === value));
  return rule ? { tier: rule.tier, matched: true } : { tier: config.spaces.defaultTier, matched: false };
}

/** Output kind and section for a system. Throws, naming the known systems, when it isn't configured. */
export function systemSettings(config: RoutingConfig, system: string): SystemSettings {
  const settings = config.systems[system];
  if (!settings)
    throw new Error(`System "${system}" is not in routing.config.json; known systems: ${Object.keys(config.systems).join(", ")}`);
  return settings;
}
