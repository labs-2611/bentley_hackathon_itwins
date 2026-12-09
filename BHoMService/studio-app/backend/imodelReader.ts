import type { IModelDb } from "@itwin/core-backend";
import { Placement3d, QueryBinder, QueryRowFormat } from "@itwin/core-common";
import { Point3d, Range3d, YawPitchRollAngles } from "@itwin/core-geometry";
import type { Point2, Point3, Polygon, RoutingColumn, RoutingLinearElement, RoutingSpace, RoutingWarning } from "../common/RoutingContract";
import { jsonPathValue, loadRoutingConfig, type RoutingConfig, spaceAspects, spaceFieldValues, spaceTier } from "./routingConfig";

// Reads the routing inputs from an iModel, driven by routing.config.json. SI units: metres, world coordinates.
// Geometry comes from each element's Placement (origin, yaw/pitch/roll, local bounding box), so footprints and
// centrelines are exact for box-shaped elements; real polygon extraction is a later stretch goal.

/** One element row: placement and parsed JsonProperties. */
export interface ElementRow {
  id: string;
  parentId?: string;
  label?: string;
  code?: string;
  json: unknown;
  /** Placement origin, in metres. */
  origin: Point3;
  /** Placement angles, in degrees as stored by the iModel. */
  yaw: number;
  pitch: number;
  roll: number;
  /** Local (element-aligned) bounding box; missing when the element has no geometry. */
  low?: Point3;
  high?: Point3;
}

export interface BuildingLayout {
  extent: { min: Point2; max: Point2 };
  spaces: RoutingSpace[];
  walls: RoutingLinearElement[];
  beams: RoutingLinearElement[];
  columns: RoutingColumn[];
  warnings: RoutingWarning[];
}

/** Rounds to 1 µm so floating-point noise from transforms doesn't reach the JSON. */
export const round = (v: number) => Math.round(v * 1e6) / 1e6 + 0;
const xy = (p: Point3d): Point2 => [round(p.x), round(p.y)];

/** ECSQL returns points as { X, Y, Z }. */
const toPoint3 = (p?: Record<string, number>): Point3 | undefined => p ? [p.X, p.Y, p.Z] : undefined;

/** Element rows of one class, in id order; with where, only those whose JsonProperties hold that value at that path.
 * The class name was checked by loadRoutingConfig, so it is safe in ECSQL; the path and value are bound. */
export async function queryElements(db: IModelDb, className: string, where?: { path: string; equals: string }): Promise<ElementRow[]> {
  const filter = where ? "WHERE json_extract(JsonProperties, ?) = ?" : "";
  const ecsql = `SELECT ECInstanceId id, Parent.Id parentId, UserLabel label, CodeValue code, JsonProperties json, Origin origin, Yaw yaw, Pitch pitch, Roll roll, BBoxLow low, BBoxHigh high FROM ${className} ${filter} ORDER BY ECInstanceId`;
  const rows: ElementRow[] = [];
  for await (const row of db.createQueryReader(ecsql, where ? QueryBinder.from([where.path, where.equals]) : undefined, { rowFormat: QueryRowFormat.UseECSqlPropertyNames })) {
    const value = row.toRow();
    rows.push({
      id: value.id, parentId: value.parentId, label: value.label, code: value.code,
      json: value.json ? JSON.parse(value.json) : undefined,
      origin: toPoint3(value.origin) ?? [0, 0, 0],
      yaw: value.yaw ?? 0, pitch: value.pitch ?? 0, roll: value.roll ?? 0,
      low: toPoint3(value.low), high: toPoint3(value.high),
    });
  }
  return rows;
}

/** The element's placement, or undefined when it has no geometry (no or empty bounding box). */
export function placementOf(row: ElementRow): Placement3d | undefined {
  if (!row.low || !row.high)
    return undefined;
  // An empty element range is stored with low above high; Range3d.fromJSON would silently reorder it.
  const { low, high } = row;
  if (low.some((v, i) => v > high[i]))
    return undefined;
  return new Placement3d(
    Point3d.fromJSON(row.origin),
    YawPitchRollAngles.createDegrees(row.yaw, row.pitch, row.roll),
    Range3d.fromJSON({ low, high }));
}

/** Plan footprint: the bottom face of the local bounding box in world coordinates, counter-clockwise. */
export function footprintOf(placement: Placement3d): Polygon {
  const { low, high } = placement.bbox;
  const corners = [Point3d.create(low.x, low.y, low.z), Point3d.create(high.x, low.y, low.z), Point3d.create(high.x, high.y, low.z), Point3d.create(low.x, high.y, low.z)];
  return corners.map((p) => xy(placement.transform.multiplyPoint3d(p)));
}

/** Centreline in plan along the local bounding box's long axis, and the box's short side as the width. */
export function centrelineOf(placement: Placement3d): { start: Point2; end: Point2; width: number } {
  const { low, high } = placement.bbox;
  const alongX = high.x - low.x >= high.y - low.y;
  const mid = alongX ? (low.y + high.y) / 2 : (low.x + high.x) / 2;
  const [a, b] = alongX
    ? [Point3d.create(low.x, mid, low.z), Point3d.create(high.x, mid, low.z)]
    : [Point3d.create(mid, low.y, low.z), Point3d.create(mid, high.y, low.z)];
  return {
    start: xy(placement.transform.multiplyPoint3d(a)),
    end: xy(placement.transform.multiplyPoint3d(b)),
    width: round(alongX ? high.y - low.y : high.x - low.x),
  };
}

/** World z range of the placed box. */
function zRange(placement: Placement3d): { zMin: number; zMax: number } {
  const range = placement.calculateRange();
  return { zMin: round(range.low.z), zMax: round(range.high.z) };
}

/** Property values of the aspects the config reads, per owning element: element id -> aspect class -> property -> value.
 * missing lists the aspect classes the iModel doesn't define at all (e.g. an iModel without User A's ArcRouting schema). */
export async function readSpaceAspects(db: IModelDb, config: RoutingConfig): Promise<{ byElement: Map<string, Record<string, Record<string, unknown>>>; missing: string[] }> {
  const byElement = new Map<string, Record<string, Record<string, unknown>>>();
  const missing: string[] = [];
  const run = async (ecsql: string) => {
    const rows: Record<string, unknown>[] = [];
    for await (const row of db.createQueryReader(ecsql, undefined, { rowFormat: QueryRowFormat.UseECSqlPropertyNames }))
      rows.push(row.toRow());
    return rows;
  };
  // Class and property names were checked by loadRoutingConfig, so they are safe in ECSQL.
  for (const [aspect, properties] of spaceAspects(config)) {
    const [schemaName, className] = aspect.split(".");
    const defined = await run(`SELECT 1 x FROM meta.ECClassDef c JOIN meta.ECSchemaDef s ON c.Schema.Id = s.ECInstanceId WHERE s.Name = '${schemaName}' AND c.Name = '${className}'`);
    if (defined.length === 0) {
      missing.push(aspect);
      continue;
    }
    for (const row of await run(`SELECT Element.Id elementId, ${properties.join(", ")} FROM ${aspect}`)) {
      const { elementId, ...values } = row;
      const owner = byElement.get(String(elementId)) ?? {};
      owner[aspect] = values;
      byElement.set(String(elementId), owner);
    }
  }
  return { byElement, missing };
}

/** Reads Spaces, Walls, Beams and Columns. Elements without geometry are skipped with a warning. */
export async function readBuildingElements(db: IModelDb, config: RoutingConfig = loadRoutingConfig()): Promise<BuildingLayout> {
  const warnings: RoutingWarning[] = [];
  const placed = async (className: string) => {
    const result: { row: ElementRow; placement: Placement3d }[] = [];
    for (const row of await queryElements(db, className)) {
      const placement = placementOf(row);
      if (!placement) {
        warnings.push({ code: "noGeometry", message: `${className} ${row.id} has no geometry and was skipped.`, elementId: row.id });
        continue;
      }
      if (row.pitch || row.roll)
        warnings.push({ code: "notLevel", message: `${className} ${row.id} is tilted (pitch ${row.pitch}°, roll ${row.roll}°); its plan footprint is approximate.`, elementId: row.id });
      result.push({ row, placement });
    }
    return result;
  };
  const text = (json: unknown, path?: string) => {
    const value = path ? jsonPathValue(json, path) : undefined;
    return typeof value === "string" && value.length > 0 ? value : undefined;
  };
  const positive = (json: unknown, path?: string) => {
    const value = path ? jsonPathValue(json, path) : undefined;
    return typeof value === "number" && value > 0 ? value : undefined;
  };

  const aspects = await readSpaceAspects(db, config);
  for (const aspect of aspects.missing)
    warnings.push({ code: "aspectClassMissing", message: `The iModel has no ${aspect}; Space fields that read it fall back to JsonProperties.` });

  const spaces = (await placed(config.spaces.class)).map(({ row, placement }): RoutingSpace => {
    const name = text(row.json, config.spaces.namePath) ?? row.label ?? row.code ?? row.id;
    const { values, fromFallback } = spaceFieldValues(config, row.json, aspects.byElement.get(row.id) ?? {});
    // Only worth a warning per Space when other Spaces do have the aspect.
    const fallbackFromPresentAspect = fromFallback.filter((field) => {
      const source = config.spaces.fields[field];
      return "aspect" in source && !aspects.missing.includes(source.aspect);
    });
    if (fallbackFromPresentAspect.length > 0)
      warnings.push({ code: "spaceFieldFallback", message: `Space '${name}' has no aspect for ${fallbackFromPresentAspect.join(", ")}; read from JsonProperties instead.`, elementId: row.id });
    const { tier, matched } = spaceTier(config, values);
    if (!matched)
      warnings.push({ code: "spaceUnclassified", message: `Space '${name}' is unclassified (${JSON.stringify(values)}); using '${tier}'.`, elementId: row.id });
    const spaceKey = text(row.json, config.spaces.spaceKeyPath);
    return { id: row.id, name, ...(spaceKey ? { spaceKey } : {}), tier, footprint: footprintOf(placement), ...zRange(placement) };
  });

  const linear = async (rule: { class: string; widthPath?: string }) => (await placed(rule.class)).map(({ row, placement }): RoutingLinearElement => {
    const { start, end, width } = centrelineOf(placement);
    return { id: row.id, start, end, width: positive(row.json, rule.widthPath) ?? width, ...zRange(placement) };
  });

  const columns = (await placed(config.columns.class)).map(({ row, placement }): RoutingColumn => {
    const label = text(row.json, config.columns.labelPath);
    return { id: row.id, ...(label ? { label } : {}), footprint: footprintOf(placement), ...zRange(placement) };
  });

  const points = spaces.flatMap((s) => s.footprint);
  const extent = {
    min: [Math.min(...points.map((p) => p[0])), Math.min(...points.map((p) => p[1]))] as Point2,
    max: [Math.max(...points.map((p) => p[0])), Math.max(...points.map((p) => p[1]))] as Point2,
  };
  return { extent, spaces, walls: await linear(config.walls), beams: await linear(config.beams), columns, warnings };
}
