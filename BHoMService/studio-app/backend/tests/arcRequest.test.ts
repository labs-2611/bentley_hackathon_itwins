import * as fs from "fs";
import * as path from "path";
import { IModelHost, type StandaloneDb } from "@itwin/core-backend";
import type { RoutingRequest } from "../../common/RoutingContract";
import { buildRoutingRequest } from "../routingRequest";
import { compileSchema, describeErrors, readJson } from "./contractSchemas";
import { cacheDirFor, liveBim, openTempCopy } from "./testData";

// test-data/arc-request.json is committed: the routing helper is developed and tested against it without Studio.
// Regenerate it with tools/dump-request after changing the reader, the config or the snapshot.
const arcRequestFile = path.resolve(__dirname, "../../../test-data/arc-request.json");

describe("test-data/arc-request.json", () => {
  const request = readJson(arcRequestFile) as RoutingRequest;

  it("is a valid RoutingRequest", () => {
    const validate = compileSchema("routing-request.schema.json");
    expect(validate(request) ? [] : describeErrors(validate.errors)).toEqual([]);
  });

  it("comes from the live iModel at changeset 7", () => {
    expect(request.source).toEqual({
      name: "Arc Drawing - BHoM routing",
      iModelKey: "0bbafb07-5647-40e1-8cbb-bf393844055b",
      changesetId: "4cebc101d9ccf1ced2d9008c4a92ff0ef7099570",
    });
  });

  it("holds the fire protection loop: riser outlet, 12 stops, 3 of them in no-route Spaces", () => {
    expect([request.system, request.mode, request.origin.name, request.return]).toEqual(["fire-protection", "loop", "FP riser – L1", undefined]);
    expect(request.stops.map((s) => s.name)).toEqual(Array.from({ length: 12 }, (_, i) => `S${i + 1}`));
    expect(request.warnings?.map((w) => w.code)).toEqual(Array(3).fill("stopInProhibitedSpace"));
  });
});

(fs.existsSync(liveBim) ? describe : describe.skip)("test-data/arc-request.json against the live snapshot", () => {
  let db: StandaloneDb;
  let file: string;

  beforeAll(async () => {
    await IModelHost.startup({ cacheDir: cacheDirFor("arc-request") });
    ({ db, file } = openTempCopy(liveBim));
  });

  afterAll(async () => {
    db?.close();
    await IModelHost.shutdown();
    fs.rmSync(file, { force: true });
  });

  it("is up to date: the reader gives the same request (otherwise run tools/dump-request)", async () => {
    const source = { name: db.name, iModelKey: db.iModelId, changesetId: db.changeset.id };
    expect(await buildRoutingRequest(db, { source })).toEqual(readJson(arcRequestFile));
  });
});
