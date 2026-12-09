import type { IModelDb } from "@itwin/core-backend";
import { PolygonOps } from "@itwin/core-geometry";
import type {
  Point3, PositionSource, RoutingAlgorithm, RoutingMode, RoutingRequest, RoutingSpace, RoutingStop, RoutingTerminal, RoutingWarning,
} from "../common/RoutingContract";
import { type ElementRow, placementOf, queryElements, readBuildingElements, round } from "./imodelReader";
import { jsonPathValue, loadRoutingConfig, type MarkerRule, type RoutingConfig, systemSettings } from "./routingConfig";

// Builds the RoutingRequest for one system from an iModel: the building layout plus the routing markers.
// A marker is an equipment element (e.g. the FP riser Valve, or stop Valves S1, S2 …) found by its arcRole, and its
// child port gives the exact connection point. SI units: metres, world coordinates.

export interface RequestOptions {
  system?: string;
  mode?: RoutingMode;
  algorithm?: RoutingAlgorithm;
  source?: RoutingRequest["source"];
}

/** A marker element with its connection point. */
interface Marker {
  row: ElementRow;
  name: string;
  portId?: string;
  position: Point3;
  positionSource: PositionSource;
}

const isPoint3 = (value: unknown): value is Point3 =>
  Array.isArray(value) && value.length === 3 && value.every((v) => typeof v === "number" && Number.isFinite(v));

/** The Spaces whose footprint contains the point in plan, boundary included, in Space order. */
export function spacesContaining(spaces: RoutingSpace[], position: Point3): RoutingSpace[] {
  return spaces.filter((space) =>
    (PolygonOps.classifyPointInPolygon(position[0], position[1], space.footprint.map(([x, y]) => ({ x, y }))) ?? -1) >= 0);
}

/** The markers of one rule for one system, each positioned by its port, else its position property, else its box centre. */
async function readMarkers(db: IModelDb, config: RoutingConfig, rule: MarkerRule, system: string, warnings: RoutingWarning[]): Promise<Marker[]> {
  const { rolePath, systemPath } = config.markers;
  const rows = (await queryElements(db, rule.class, { path: rolePath, equals: rule.role }))
    .filter((row) => jsonPathValue(row.json, systemPath) === system);
  const ports = rule.port ? await queryElements(db, rule.port.class, { path: rolePath, equals: rule.port.role }) : [];

  const markers: Marker[] = [];
  for (const row of rows) {
    const name = row.label ?? row.code ?? row.id;
    const port = ports.find((p) => p.parentId === row.id);
    if (port) {
      markers.push({ row, name, portId: port.id, position: port.origin.map(round) as Point3, positionSource: "port" });
      continue;
    }
    const missing = rule.port ? `has no ${rule.port.role} port` : "has no port rule";
    const property = rule.positionPath ? jsonPathValue(row.json, rule.positionPath) : undefined;
    if (isPoint3(property)) {
      warnings.push({ code: "markerPositionFallback", message: `${name} ${missing}; using ${rule.positionPath}.`, elementId: row.id });
      markers.push({ row, name, position: property.map(round) as Point3, positionSource: "property" });
      continue;
    }
    const placement = placementOf(row);
    if (placement) {
      const centre = placement.calculateRange().center;
      warnings.push({ code: "markerPositionFallback", message: `${name} ${missing} and no position property; using its box centre.`, elementId: row.id });
      markers.push({ row, name, position: [round(centre.x), round(centre.y), round(centre.z)], positionSource: "bbox" });
      continue;
    }
    warnings.push({ code: "markerNoPosition", message: `${name} has no port, position property or geometry and was skipped.`, elementId: row.id });
  }
  return markers;
}

/** Reads the layout and markers and assembles a RoutingRequest. Throws when the origin or the stops are missing. */
export async function buildRoutingRequest(db: IModelDb, options: RequestOptions = {}, config: RoutingConfig = loadRoutingConfig()): Promise<RoutingRequest> {
  const system = options.system ?? config.defaults.system;
  const { outputKind, section } = systemSettings(config, system);
  const layout = await readBuildingElements(db, config);
  const warnings = [...layout.warnings];

  /** Places a marker in the Space that contains it; a Space key on the marker (arc.spaceId) is checked, not trusted. */
  const terminal = (marker: Marker, spaceKey?: string): RoutingTerminal | undefined => {
    const containing = spacesContaining(layout.spaces, marker.position);
    const keyed = spaceKey ? layout.spaces.find((s) => s.spaceKey === spaceKey) : undefined;
    const space = keyed && containing.includes(keyed) ? keyed : containing[0];
    if (!space) {
      warnings.push({ code: "markerOutsideSpaces", message: `${marker.name} at ${JSON.stringify(marker.position)} is in no Space and was skipped.`, elementId: marker.row.id });
      return undefined;
    }
    if (spaceKey && space !== keyed)
      warnings.push({ code: "markerSpaceMismatch", message: `${marker.name} lies in '${space.name}', but its Space key '${spaceKey}' names ${keyed ? `'${keyed.name}'` : "no Space"}; using '${space.name}'.`, elementId: marker.row.id });
    return {
      id: marker.row.id, ...(marker.portId ? { portId: marker.portId } : {}), name: marker.name,
      position: marker.position, positionSource: marker.positionSource, spaceId: space.id,
    };
  };

  const single = async (key: "origin" | "return") => {
    const rule = config.markers[key];
    const markers = rule ? await readMarkers(db, config, rule, system, warnings) : [];
    if (markers.length > 1)
      throw new Error(`Found ${markers.length} ${rule?.role} markers for ${system} (${markers.map((m) => m.name).join(", ")}); expected one.`);
    return markers.length === 1 ? terminal(markers[0]) : undefined;
  };
  const origin = await single("origin");
  if (!origin)
    throw new Error(`No usable ${config.markers.origin.role} marker for ${system}.`);
  // No return marker: the loop closes at the origin, as with the FP riser.
  const loopReturn = await single("return");

  const stopRule = config.markers.stop;
  const stops: RoutingStop[] = [];
  for (const marker of await readMarkers(db, config, stopRule, system, warnings)) {
    const text = (path?: string) => {
      const value = path ? jsonPathValue(marker.row.json, path) : undefined;
      return typeof value === "string" && value.length > 0 ? value : undefined;
    };
    const stopId = text(stopRule.stopIdPath);
    if (!stopId) {
      warnings.push({ code: "stopNoId", message: `${marker.name} has no ${stopRule.stopIdPath} and was skipped.`, elementId: marker.row.id });
      continue;
    }
    const placed = terminal(marker, text(stopRule.spaceKeyPath));
    if (!placed)
      continue;
    const space = layout.spaces.find((s) => s.id === placed.spaceId);
    if (space?.tier === "prohibited")
      warnings.push({ code: "stopInProhibitedSpace", message: `${marker.name} is in '${space.name}', which is no-route; the router must open it for this stop.`, elementId: marker.row.id });
    const sequence = stopRule.sequencePath ? jsonPathValue(marker.row.json, stopRule.sequencePath) : undefined;
    stops.push({ ...placed, stopId, ...(Number.isInteger(sequence) ? { sequence: sequence as number } : {}) });
  }
  if (stops.length === 0)
    throw new Error(`No usable ${stopRule.role} markers for ${system}.`);

  return {
    schemaVersion: "1.0",
    units: "m",
    ...(options.source ? { source: options.source } : {}),
    system,
    outputKind,
    mode: options.mode ?? config.defaults.mode,
    algorithm: options.algorithm ?? config.defaults.algorithm,
    grid: { extent: layout.extent, ...config.defaults.grid },
    penalties: config.defaults.penalties,
    section,
    spaces: layout.spaces,
    walls: layout.walls,
    beams: layout.beams,
    columns: layout.columns,
    origin,
    ...(loopReturn ? { return: loopReturn } : {}),
    stops,
    warnings,
  };
}
