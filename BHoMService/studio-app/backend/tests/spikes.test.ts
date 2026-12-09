import * as fs from "fs";
import * as os from "os";
import * as path from "path";
import { IModelHost, StandaloneDb } from "@itwin/core-backend";
import { OpenMode } from "@itwin/core-bentley";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import { pushPendingChanges, readBriefcase, ROUTING_MODEL_NAME, writeTestBox } from "../briefcaseSpike";
import { HelperClient } from "../helperClient";

// Phase 0 offline checks. Each one skips when its input is missing (helper not published, or no test-data copy).
const helperExe = path.resolve(__dirname, "../../assets/helper/win-x64/Spike.BHoM.exe");
const sourceBim = path.resolve(__dirname, "../../../test-data/Arc Drawing - copy.bim");

(fs.existsSync(helperExe) ? describe : describe.skip)("Spike A: helper process", () => {
  it("spawns the published helper and exchanges one JSON line", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const client = new HelperClient();

    const response = await client.request({ op: "route", size: 3 });
    client.stop();

    expect(response).toMatchObject({ id: 1, ok: true, pathNodes: 5, length: 4 });
    expect(String(response.bhomEngineFrom).toLowerCase()).toContain(path.dirname(helperExe).toLowerCase());
  }, 60000);

  it("works when resolveAssetPath returns a relative path, as it does in Curtis", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(path.relative(process.cwd(), helperExe));
    const client = new HelperClient();

    const response = await client.request({ op: "route", size: 3 });
    client.stop();

    expect(path.isAbsolute(client.helperPath)).toBe(true);
    expect(response).toMatchObject({ ok: true, pathNodes: 5 });
  }, 60000);

  it("starts a fresh helper after a failed spawn instead of waiting on a dead one", async () => {
    // A file that exists but can't be executed makes spawn fail after locate() succeeds.
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(path.resolve(__dirname, "../../package.json"));
    const client = new HelperClient();
    await expect(client.request({ op: "route", size: 3 }, 5000)).rejects.toThrow();

    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const response = await client.request({ op: "route", size: 3 }, 30000);
    client.stop();

    expect(response).toMatchObject({ ok: true, pathNodes: 5 });
  }, 60000);
});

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
