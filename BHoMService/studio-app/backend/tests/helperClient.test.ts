import * as fs from "fs";
import * as path from "path";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import type { RoutingResponse } from "../../common/RoutingContract";
import type { RoutingProgress } from "../../common/RoutingIpc";
import { HelperClient } from "../helperClient";
import { compileSchema, describeErrors, readJson } from "./contractSchemas";

// Offline checks of the published routing helper (pnpm build:helper). They skip when it hasn't been published.
// The first request pays the helper's cold start (loading BHoM), about 15–20 s.
const helperExe = path.resolve(__dirname, "../../assets/helper/win-x64/Routing.Helper.exe");
const arcRequestFile = path.resolve(__dirname, "../../../test-data/arc-request.json");

(fs.existsSync(helperExe) ? describe : describe.skip)("Routing helper process", () => {
  it("spawns the published helper and loads BHoM from its own folder", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const client = new HelperClient();

    const response = await client.request({ op: "ping" });
    client.stop();

    expect(response).toMatchObject({ id: 1, ok: true });
    expect(String(response.bhomEngineFrom).toLowerCase()).toContain(path.dirname(helperExe).toLowerCase());
  }, 60000);

  it("works when resolveAssetPath returns a relative path, as it does in Curtis", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(path.relative(process.cwd(), helperExe));
    const client = new HelperClient();

    const response = await client.request({ op: "ping" });
    client.stop();

    expect(path.isAbsolute(client.helperPath)).toBe(true);
    expect(response).toMatchObject({ ok: true });
  }, 60000);

  it("starts a fresh helper after a failed spawn instead of waiting on a dead one", async () => {
    // A file that exists but can't be executed makes spawn fail after locate() succeeds.
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(path.resolve(__dirname, "../../package.json"));
    const client = new HelperClient();
    await expect(client.request({ op: "ping" }, 5000)).rejects.toThrow();

    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const response = await client.request({ op: "ping" }, 60000);
    client.stop();

    expect(response).toMatchObject({ ok: true });
  }, 90000);

  it("routes test-data/arc-request.json into a schema-valid response that visits all 12 stops, with progress first", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const client = new HelperClient();
    const progress: RoutingProgress[] = [];

    const reply = await client.request({ op: "route", request: readJson(arcRequestFile) }, undefined, (p) => progress.push(p));
    client.stop();

    // 12 stops and no return marker: 13 × 12 / 2 = 78 matrix searches, then 13 legs.
    expect(progress).toEqual([
      ...Array.from({ length: 78 }, (_, i) => ({ stage: "matrix", done: i + 1, total: 78 })),
      ...Array.from({ length: 13 }, (_, i) => ({ stage: "legs", done: i + 1, total: 13 })),
    ]);

    expect(reply).toMatchObject({ ok: true });
    const response = reply.response as RoutingResponse;
    const validate = compileSchema("routing-response.schema.json");
    expect(validate(response) ? [] : describeErrors(validate.errors)).toEqual([]);
    expect(response.status).toBe("ok");
    expect(response.stopOrder).toHaveLength(12);
    expect(response.legs).toHaveLength(13);
    expect(response.warnings.filter((w) => w.code === "stopInProhibitedSpace")).toHaveLength(3);
  }, 150000);

  it("restarts the timeout on every progress line, so a run longer than the timeout still finishes", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const client = new HelperClient();
    await client.request({ op: "route", request: readJson(arcRequestFile) }); // Cold start, and JIT of the routing code.
    const stamps: number[] = [];

    const started = Date.now();
    const reply = await client.request({ op: "route", request: readJson(arcRequestFile) }, progressTimeoutMs, () => stamps.push(Date.now()));
    const elapsed = Date.now() - started;
    client.stop();

    const gaps = [stamps[0] - started, ...stamps.slice(1).map((t, i) => t - stamps[i])];
    // Measured: the run takes 2.0–6.2 s and the longest wait for a line 0.2–0.8 s. If the run ever finishes inside the timeout, lower it.
    expect(reply).toMatchObject({ ok: true });
    expect(Math.max(...gaps)).toBeLessThan(progressTimeoutMs);
    expect(elapsed).toBeGreaterThan(progressTimeoutMs);
  }, 150000);

  it("fails the request in flight when the helper crashes, then starts and warms up a fresh one", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const client = new HelperClient();
    await client.request({ op: "ping" });
    const crashed = client.pid;
    if (crashed === undefined)
      throw new Error("The helper should be running after a ping.");

    const routing = client.request({ op: "route", request: readJson(arcRequestFile) });
    process.kill(crashed);
    const reply = await routing;
    await client.warming;
    const ping = await client.request({ op: "ping" });
    client.stop();

    expect(reply).toMatchObject({ ok: false, error: expect.stringContaining("helper exited") });
    expect(client.warming).toBeDefined();
    expect(ping).toMatchObject({ ok: true });
  }, 150000);

  it("times out, replaces the helper that stopped answering, and warms up the new one", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const client = new HelperClient();
    await client.request({ op: "ping" });
    const stuck = client.pid;

    // Building the grids takes far longer than 50 ms, so no line arrives in time.
    await expect(client.request({ op: "route", request: readJson(arcRequestFile) }, 50)).rejects.toThrow(/timed out after 50 ms/);
    await waitFor(() => client.pid !== undefined && client.pid !== stuck);
    await client.warming;
    const ping = await client.request({ op: "ping" });
    client.stop();

    expect(ping).toMatchObject({ ok: true });
  }, 150000);
});

// Long enough for any single wait between progress lines on the warm test case, shorter than the whole run.
const progressTimeoutMs = 1500;

async function waitFor(condition: () => boolean, timeoutMs = 30000): Promise<void> {
  const until = Date.now() + timeoutMs;
  while (!condition()) {
    if (Date.now() > until)
      throw new Error("condition not met in time");
    await new Promise((resolve) => setTimeout(resolve, 50));
  }
}
