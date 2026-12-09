import type { OutputKind, RoutingAlgorithm, RoutingGrid, RoutingMode, RoutingPenalties, RoutingSection, Tier } from "../common/RoutingContract";
import rawConfig from "../routing.config.json";

// routing.config.json maps User A's iModel conventions (BIS classes, aspect properties and JsonProperties paths) onto the routing contract,
// so a change on User A's side is a config change, not a code change. SI units: every length is in metres.

/** A JsonProperties path in json_extract syntax, e.g. "$.arc.spaceUse". */
export type JsonPath = string;

/** Where a Space input comes from: a JsonProperties path, or a property of an aspect on the Space.
 * The aspect is authoritative when the Space has one, even if the property is empty; fallbackPath is read only when it has none. */
export type SpaceField =
  | { path: JsonPath }
  | { aspect: string; property: string; fallbackPath?: JsonPath };

export interface TierRule {
  /** Every named field must hold exactly this value for the rule to match. Rules are tried in order. */
  when: Record<string, string>;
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
  spaces: {
    class: string;
    namePath?: JsonPath;
    spaceKeyPath?: JsonPath;
    fields: Record<string, SpaceField>;
    tierRules: TierRule[];
    /** Tier of a Space that matches no rule, e.g. one User A left Unclassified. */
    unclassifiedTier: Tier;
  };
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
const PROPERTY = /^[A-Za-z_]\w*$/;
const TIERS: readonly Tier[] = ["preferred", "high", "low", "prohibited"];

/** Checks raw config JSON and returns it typed. Throws one error that lists every problem found. */
export function loadRoutingConfig(raw: unknown = rawConfig): RoutingConfig {
  const errors: string[] = [];
  const fail = (at: string, message: string) => errors.push(`${at}: ${message}`);
  const config = raw as RoutingConfig;
  if (typeof raw !== "object" || raw === null)
    throw new Error("routing.config.json: not an object");

  // Every "class", "aspect", "property", "role", "path" and "*Path" value anywhere in the file.
  const walk = (value: unknown, at: string) => {
    if (typeof value !== "object" || value === null)
      return;
    for (const [key, child] of Object.entries(value)) {
      const here = `${at}.${key}`;
      if ((key === "class" || key === "aspect") && !EC_CLASS.test(String(child)))
        fail(here, `"${String(child)}" is not an ECSQL class name (Schema.Class)`);
      else if (key === "property" && !PROPERTY.test(String(child)))
        fail(here, `"${String(child)}" is not a plain property name`);
      else if (key === "role" && !ROLE.test(String(child)))
        fail(here, `"${String(child)}" is not a plain role value`);
      else if ((key === "path" || key.endsWith("Path")) && !JSON_PATH.test(String(child)))
        fail(here, `"${String(child)}" is not a JSON path like $.arc.name`);
      walk(child, here);
    }
  };
  walk(raw, "$");

  if (config.configVersion !== "1.0")
    fail("$.configVersion", `expected "1.0", got ${JSON.stringify(config.configVersion)}`);
  if (config.units !== "m")
    fail("$.units", `expected "m" (SI), got ${JSON.stringify(config.units)}`);

  const fields = config.spaces?.fields ?? {};
  if (Object.keys(fields).length === 0)
    fail("$.spaces.fields", "needs at least one field");
  for (const [name, field] of Object.entries(fields))
    if (!("path" in field) && !("aspect" in field && "property" in field))
      fail(`$.spaces.fields.${name}`, "needs either path, or aspect and property");

  const rules = config.spaces?.tierRules;
  if (!Array.isArray(rules) || rules.length === 0)
    fail("$.spaces.tierRules", "needs at least one rule");
  (Array.isArray(rules) ? rules : []).forEach((rule, i) => {
    const conditions = Object.entries(rule?.when ?? {});
    if (conditions.length === 0)
      fail(`$.spaces.tierRules[${i}].when`, "needs at least one condition");
    for (const [field, value] of conditions) {
      if (!(field in fields))
        fail(`$.spaces.tierRules[${i}].when`, `"${field}" is not one of $.spaces.fields`);
      if (typeof value !== "string")
        fail(`$.spaces.tierRules[${i}].when.${field}`, "must be a string");
    }
    if (!TIERS.includes(rule?.tier))
      fail(`$.spaces.tierRules[${i}].tier`, `must be one of ${TIERS.join(", ")}`);
  });
  if (!TIERS.includes(config.spaces?.unclassifiedTier))
    fail("$.spaces.unclassifiedTier", `must be one of ${TIERS.join(", ")}`);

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

/** The aspect classes the Space fields read, each with the properties needed from it. */
export function spaceAspects(config: RoutingConfig): Map<string, string[]> {
  const aspects = new Map<string, string[]>();
  for (const field of Object.values(config.spaces.fields))
    if ("aspect" in field)
      aspects.set(field.aspect, [...new Set([...(aspects.get(field.aspect) ?? []), field.property])]);
  return aspects;
}

/** Resolves the Space fields from its parsed JsonProperties and its aspects (aspect class -> property values; a class
 * missing from the record means the Space has no such aspect). fromFallback names the fields read from fallbackPath. */
export function spaceFieldValues(config: RoutingConfig, json: unknown, aspects: Record<string, Record<string, unknown>>): { values: Record<string, unknown>; fromFallback: string[] } {
  const values: Record<string, unknown> = {};
  const fromFallback: string[] = [];
  for (const [name, field] of Object.entries(config.spaces.fields)) {
    if ("path" in field) {
      values[name] = jsonPathValue(json, field.path);
    } else if (aspects[field.aspect]) {
      values[name] = aspects[field.aspect][field.property];
    } else if (field.fallbackPath) {
      values[name] = jsonPathValue(json, field.fallbackPath);
      fromFallback.push(name);
    }
  }
  return { values, fromFallback };
}

/** The tier of a Space from its resolved field values. matched is false when no rule applied: the Space is
 * unclassified (or holds a value no rule knows) and gets unclassifiedTier. */
export function spaceTier(config: RoutingConfig, values: Record<string, unknown>): { tier: Tier; matched: boolean } {
  const rule = config.spaces.tierRules.find((r) => Object.entries(r.when).every(([field, value]) => values[field] === value));
  return rule ? { tier: rule.tier, matched: true } : { tier: config.spaces.unclassifiedTier, matched: false };
}

/** Output kind and section for a system. Throws, naming the known systems, when it isn't configured. */
export function systemSettings(config: RoutingConfig, system: string): SystemSettings {
  const settings = config.systems[system];
  if (!settings)
    throw new Error(`System "${system}" is not in routing.config.json; known systems: ${Object.keys(config.systems).join(", ")}`);
  return settings;
}
