import { type IModelDb, PhysicalModel, PhysicalPartition, SpatialCategory, withEditTxn } from "@itwin/core-backend";
import { type Id64String } from "@itwin/core-bentley";
import { Code, ColorDef, GeometryStreamBuilder, IModel, type PhysicalElementProps, QueryRowFormat, SubCategoryAppearance } from "@itwin/core-common";
import { Box, Point3d, Range3d } from "@itwin/core-geometry";
import type { BriefcasePushResult, BriefcaseReadResult, BriefcaseWriteResult } from "../common/RoutingIpc";

import { ROUTING_MODEL_NAME } from "./ductWriter";

export { ROUTING_MODEL_NAME };

async function rows(db: IModelDb, ecsql: string): Promise<Record<string, any>[]> {
  const result: Record<string, any>[] = [];
  for await (const row of db.createQueryReader(ecsql, undefined, { rowFormat: QueryRowFormat.UseECSqlPropertyNames }))
    result.push(row.toRow());
  return result;
}

function parseJson(value: unknown): unknown {
  return typeof value === "string" ? JSON.parse(value) : value;
}

/** Spike B read: counts and JsonProperties.arc for one Space, the Valve and its PipingPort. */
export async function readBriefcase(db: IModelDb): Promise<BriefcaseReadResult> {
  const classes: Record<string, string> = {
    spaces: "BuildingSpatial.Space",
    walls: "ArchitecturalPhysical.Wall",
    beams: "StructuralPhysical.Beam",
    columns: "StructuralPhysical.Column",
  };
  const counts: Record<string, number> = {};
  for (const [key, className] of Object.entries(classes))
    counts[key] = (await rows(db, `SELECT COUNT(*) n FROM ${className}`))[0].n;
  counts.stops = (await rows(db,
    "SELECT COUNT(*) n FROM PipeworkPhysical.Valve WHERE json_extract(JsonProperties, '$.arc.arcRole') = 'routingStop'"))[0].n;

  const [space] = await rows(db,
    "SELECT ECInstanceId id, UserLabel label, JsonProperties json, BBoxLow low, BBoxHigh high FROM BuildingSpatial.Space ORDER BY ECInstanceId LIMIT 1");
  const [valve] = await rows(db,
    "SELECT ECInstanceId id, UserLabel label, JsonProperties json, Origin origin, BBoxLow low, BBoxHigh high FROM PipeworkPhysical.Valve WHERE json_extract(JsonProperties, '$.arc.arcRole') = 'routingOrigin' LIMIT 1");
  const [port] = await rows(db,
    "SELECT ECInstanceId id, Parent.Id parentId, UserLabel label, JsonProperties json, Origin origin FROM PipeworkPhysical.PipingPort WHERE json_extract(JsonProperties, '$.arc.arcRole') = 'routingOutlet' LIMIT 1");

  const withArc = (row?: Record<string, any>) => row && { ...row, json: undefined, arc: (parseJson(row.json) as any)?.arc };
  return { iModelKey: db.key, counts, space: withArc(space), valve: withArc(valve), port: withArc(port) };
}

/** Spike B write: "MEP Routing" PhysicalModel + SpatialCategory, one Generic:PhysicalObject box, saveChanges. */
export async function writeTestBox(db: IModelDb): Promise<BriefcaseWriteResult> {
  // No-ops on iModels with optimistic locking; required where pessimistic locking is on.
  await db.locks.acquireLocks({ shared: [IModel.rootSubjectId, IModel.dictionaryId] });

  const partitionCode = PhysicalPartition.createCode(db, IModel.rootSubjectId, ROUTING_MODEL_NAME);

  // One explicit EditTxn (iTwin.js 5.9+): saved on success, abandoned if anything throws.
  const { modelId, categoryId, elementId } = withEditTxn(db, "BHoM routing Spike B: test box", (txn) => {
    const model: Id64String = db.elements.queryElementIdByCode(partitionCode)
      ?? PhysicalModel.insert(txn, IModel.rootSubjectId, ROUTING_MODEL_NAME);
    const category: Id64String = SpatialCategory.queryCategoryIdByName(db, IModel.dictionaryId, ROUTING_MODEL_NAME)
      ?? SpatialCategory.insert(txn, IModel.dictionaryId, ROUTING_MODEL_NAME, new SubCategoryAppearance({ color: ColorDef.from(255, 120, 0).toJSON() }));

    // A 1 x 0.2 x 0.2 m box near the riser outlet (7, 18), at the default routing height of 3.15 m.
    const box = Box.createRange(Range3d.createXYZXYZ(-0.5, -0.1, -0.1, 0.5, 0.1, 0.1), true);
    if (!box)
      throw new Error("Could not create the test box geometry");
    const builder = new GeometryStreamBuilder();
    builder.appendGeometry(box);
    const props: PhysicalElementProps = {
      classFullName: "Generic:PhysicalObject",
      model,
      category,
      code: Code.createEmpty(),
      userLabel: "Spike B test box",
      placement: { origin: Point3d.create(7.5, 18, 3.15), angles: {} },
      geom: builder.geometryStream,
      jsonProperties: { bhomRouting: { spike: "B", createdAt: new Date().toISOString() } },
    };
    return { modelId: model, categoryId: category, elementId: txn.insertElement(props) };
  });

  return {
    modelId,
    categoryId,
    elementId,
    hasPendingTxns: db.isBriefcaseDb() ? db.txns.hasPendingTxns : false,
    isReadonly: db.isReadonly,
  };
}

/** Spike B push: send the briefcase's saved, unpushed changes to the iTwin Platform as one changeset.
 * The access token comes from Studio's own sign-in (IModelHost.authorizationClient), so no collaboration app is needed. */
export async function pushPendingChanges(db: IModelDb, description: string): Promise<BriefcasePushResult> {
  if (!db.isBriefcaseDb() || db.isStandalone)
    throw new Error("The active iModel is not a briefcase of an iTwin Platform iModel, so there is nothing to push to.");
  if (db.txns.hasUnsavedChanges)
    throw new Error("The briefcase has unsaved changes; save them before pushing.");

  const before = { id: db.changeset.id, index: db.changeset.index };
  if (!db.txns.hasPendingTxns)
    return { pushed: false, changesetBefore: before, changesetAfter: before, pushMs: 0, hasPendingTxns: false };

  const started = Date.now();
  await db.pushChanges({ description });
  return {
    pushed: true,
    changesetBefore: before,
    changesetAfter: { id: db.changeset.id, index: db.changeset.index },
    pushMs: Date.now() - started,
    hasPendingTxns: db.txns.hasPendingTxns,
  };
}
