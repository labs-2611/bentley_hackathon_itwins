import { type IModelDb, PhysicalModel, PhysicalPartition, SpatialCategory, withEditTxn } from "@itwin/core-backend";
import type { Id64String } from "@itwin/core-bentley";
import { Code, ColorDef, GeometryStreamBuilder, IModel, type PhysicalElementProps, QueryBinder, QueryRowFormat, SubCategoryAppearance } from "@itwin/core-common";
import { Box, Cone, type GeometryQuery, Point3d, Vector3d } from "@itwin/core-geometry";
import type { RoutingSegment, TerminalRef } from "../common/RoutingContract";
import type { DuctWriteResult, RouteResult } from "../common/RoutingIpc";

// Places a route's segments as elements: one Generic:PhysicalObject per segment, a Cone (round) or a Box (rectangular),
// in the "MEP Routing" model and category. SI units: metres.

export const ROUTING_MODEL_NAME = "MEP Routing";
const ELEMENT_CLASS = "Generic:PhysicalObject";
const MIN_LENGTH = 1e-6;

/** A segment's solid, relative to its start (the element's placement origin). Undefined for a zero-length segment. */
export function segmentGeometry(segment: RoutingSegment): GeometryQuery | undefined {
  const start = Point3d.create(0, 0, 0);
  const end = Point3d.fromJSON(segment.end).minus(Point3d.fromJSON(segment.start));
  if (end.magnitude() < MIN_LENGTH)
    return undefined;
  const top = Point3d.createFrom(end);
  const { section } = segment;
  if (section.shape === "round")
    return Cone.createAxisPoints(start, top, section.diameter / 2, section.diameter / 2, true);

  // Width across the run in plan and height vertical; a riser takes width along x and height along y.
  const along = Vector3d.createFrom(end).normalize() ?? Vector3d.unitZ();
  const vertical = Math.abs(along.z) > 0.99;
  const across = vertical ? Vector3d.unitX() : Vector3d.unitZ().crossProduct(along).normalize() ?? Vector3d.unitX();
  const up = vertical ? along.crossProduct(across) : Vector3d.unitZ(); // keeps (across, up, along) right-handed
  const corner = (p: Point3d) => p.plus2Scaled(across, -section.width / 2, up, -section.height / 2);
  return Box.createDgnBox(corner(start), across, up, corner(top), section.width, section.height, section.width, section.height, true);
}

async function routingElements(db: IModelDb, modelId: Id64String): Promise<{ id: Id64String; system?: string; spike?: string }[]> {
  const ecsql = `SELECT ECInstanceId id, json_extract(JsonProperties, '$.bhomRouting.system') system, json_extract(JsonProperties, '$.bhomRouting.spike') spike
    FROM Generic.PhysicalObject WHERE Model.Id = ?`;
  const result: { id: Id64String; system?: string; spike?: string }[] = [];
  for await (const row of db.createQueryReader(ecsql, QueryBinder.from([modelId]), { rowFormat: QueryRowFormat.UseECSqlPropertyNames }))
    result.push(row.toRow() as { id: Id64String; system?: string; spike?: string });
  return result;
}

/**
 * Writes the route's segments into the "MEP Routing" model and saves, without pushing.
 * It first deletes every element of the same system that an earlier run placed, pushed or not (a pushed option lives on in
 * the iModel's history, and in its Named Version once one is made), and the Phase 0 "Spike B test box" elements. One EditTxn: saved on success, abandoned if anything throws.
 */
export async function placeDucts(db: IModelDb, result: RouteResult): Promise<DuctWriteResult> {
  const { request, response } = result;
  if (db.isReadonly)
    throw new Error("The iModel is open read-only, so the ducts can't be placed.");
  if (request.source?.iModelKey !== undefined && request.source.iModelKey !== db.key)
    throw new Error("This route was read from another iModel: run it again before placing the ducts.");
  if (response.status === "failed" || response.segments.length === 0)
    throw new Error("The route has no segments to place.");

  const partitionCode = PhysicalPartition.createCode(db, IModel.rootSubjectId, ROUTING_MODEL_NAME);
  const existingModel = db.elements.queryElementIdByCode(partitionCode);
  const existing = existingModel ? await routingElements(db, existingModel) : [];
  const replaced = existing.filter((e) => e.system === request.system && !e.spike).map((e) => e.id);
  const spikeBoxes = existing.filter((e) => e.spike === "B").map((e) => e.id);
  const toDelete = [...replaced, ...spikeBoxes];

  // No-ops on iModels with optimistic locking; required where pessimistic locking is on.
  await db.locks.acquireLocks({ shared: [IModel.rootSubjectId, IModel.dictionaryId, ...(existingModel ? [existingModel] : [])], exclusive: toDelete });

  const names = new Map<string, string>(request.stops.map((s) => [s.stopId, s.name]));
  const terminalName = (t: TerminalRef) => (t.kind === "stop" ? names.get(t.stopId) ?? t.stopId : t.kind === "origin" ? request.origin.name : t.kind);
  const run = {
    id: new Date().toISOString(),
    changesetId: request.source?.changesetId,
    stopOrder: response.stopOrder.map((id) => names.get(id) ?? id),
    length: response.totals.length,
    cost: response.totals.cost.total,
  };

  return withEditTxn(db, `BHoM routing: place ${request.system} ${request.outputKind}s`, (txn) => {
    const modelId: Id64String = existingModel ?? PhysicalModel.insert(txn, IModel.rootSubjectId, ROUTING_MODEL_NAME);
    const categoryId: Id64String = SpatialCategory.queryCategoryIdByName(db, IModel.dictionaryId, ROUTING_MODEL_NAME)
      ?? SpatialCategory.insert(txn, IModel.dictionaryId, ROUTING_MODEL_NAME, new SubCategoryAppearance({ color: ColorDef.from(255, 120, 0).toJSON() }));
    if (toDelete.length > 0)
      txn.deleteElement(toDelete);

    let placed = 0;
    let length = 0;
    const perLeg = new Map<number, number>();
    for (const segment of response.segments) {
      const geometry = segmentGeometry(segment);
      if (!geometry)
        continue;
      const leg = response.legs.find((l) => l.index === segment.legIndex);
      const n = (perLeg.get(segment.legIndex) ?? 0) + 1;
      perLeg.set(segment.legIndex, n);
      const builder = new GeometryStreamBuilder();
      builder.appendGeometry(geometry);
      const props: PhysicalElementProps = {
        classFullName: ELEMENT_CLASS,
        model: modelId,
        category: categoryId,
        code: Code.createEmpty(),
        userLabel: `${request.system} leg ${segment.legIndex + 1} ${segment.kind} ${n}`,
        placement: { origin: segment.start, angles: {} },
        geom: builder.geometryStream,
        jsonProperties: {
          bhomRouting: {
            system: request.system,
            kind: segment.kind,
            leg: segment.legIndex + 1,
            from: leg && terminalName(leg.from),
            to: leg && terminalName(leg.to),
            piece: n,
            length: segment.length,
            section: segment.section,
            legLength: leg?.length,
            legCost: leg?.cost.total,
            run,
          },
        },
      };
      txn.insertElement(props);
      placed++;
      length += segment.length;
    }

    return { modelId, categoryId, placed, length, replaced: replaced.length, spikeBoxesDeleted: spikeBoxes.length };
  });
}
