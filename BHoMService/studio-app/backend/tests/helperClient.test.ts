import * as fs from "fs";
import * as path from "path";
import { StudioHost } from "@itwin/studio-apps-backend-api";
import type { RoutingResponse } from "../../common/RoutingContract";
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

  it("routes test-data/arc-request.json into a schema-valid response that visits all 12 stops", async () => {
    jest.mocked(StudioHost).resolveAssetPath.mockReturnValue(helperExe);
    const client = new HelperClient();

    const reply = await client.request({ op: "route", request: readJson(arcRequestFile) }, 90000);
    client.stop();

    expect(reply).toMatchObject({ ok: true });
    const response = reply.response as RoutingResponse;
    const validate = compileSchema("routing-response.schema.json");
    expect(validate(response) ? [] : describeErrors(validate.errors)).toEqual([]);
    expect(response.status).toBe("ok");
    expect(response.stopOrder).toHaveLength(12);
    expect(response.legs).toHaveLength(13);
    expect(response.warnings.filter((w) => w.code === "stopInProhibitedSpace")).toHaveLength(3);
  }, 120000);
});
