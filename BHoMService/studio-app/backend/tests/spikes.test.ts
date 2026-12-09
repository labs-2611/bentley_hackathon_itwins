import * as fs from "fs";
import * as os from "os";
import * as path from "path";
import { IModelHost, StandaloneDb } from "@itwin/core-backend";
import { OpenMode } from "@itwin/core-bentley";
import { pushPendingChanges, readBriefcase, ROUTING_MODEL_NAME, writeTestBox } from "../briefcaseSpike";

// Phase 0 offline check of the briefcase read and write. It skips when the test-data copy is missing.
// The helper process checks (Spike A) are in helperClient.test.ts.
const sourceBim = path.resolve(__dirname, "../../../test-data/Arc Drawing - copy.bim");

(fs.existsSync(sourceBim) ? describe : describe.skip)("Spike B: read and write Arc Drawing", () => {
  let db: StandaloneDb;
  let file: string;

  beforeAll(async () => {
    await IModelHost.startup({ cacheDir: path.join(os.tmpdir(), "bhom-routing-cache") });
    file = path.join(os.tmpdir(), `arc-spike-b-${Date.now()}.bim`);
    fs.copyFileSync(sourceBim, file);
    StandaloneDb.convertToStandalone(file);
    db = StandaloneDb.openFile(file, OpenMode.ReadWrite);
  });

  afterAll(async () => {
    db?.close();
    await IModelHost.shutdown();
  });

  it("reads counts and arc JSON properties", async () => {
    const result = await readBriefcase(db);
    // eslint-disable-next-line no-console
    console.log(JSON.stringify(result, undefined, 2));

    expect(result.counts).toEqual({ spaces: 25, walls: 49, beams: 11, columns: 44, stops: 12 });
    expect(result.space?.arc).toHaveProperty("spaceUse");
    expect(result.valve?.arc).toMatchObject({ arcRole: "routingOrigin", system: "fire-protection" });
    expect(result.port?.arc).toMatchObject({ arcRole: "routingOutlet" });
    expect(result.port?.parentId).toBe(result.valve?.id);
  });

  it("creates the MEP Routing model and a box, and they survive a reopen", async () => {
    const result = await writeTestBox(db);
    // eslint-disable-next-line no-console
    console.log(JSON.stringify(result, undefined, 2));
    db.close();
    db = StandaloneDb.openFile(file, OpenMode.ReadWrite);

    const reader = db.createQueryReader(
      `SELECT COUNT(*) n FROM Generic.PhysicalObject e JOIN BisCore.PhysicalPartition p ON e.Model.Id = p.ECInstanceId WHERE p.CodeValue = '${ROUTING_MODEL_NAME}'`);
    const rows = await reader.toArray();
    expect(rows[0][0]).toBe(1);
    expect(db.elements.getElementProps(result.elementId).userLabel).toBe("Spike B test box");
  });

  it("refuses to push from a standalone file, which has no iModel to push to", async () => {
    await expect(pushPendingChanges(db, "test")).rejects.toThrow("not a briefcase of an iTwin Platform iModel");
  });
});
