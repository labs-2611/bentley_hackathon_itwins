import * as fs from "fs";
import * as os from "os";
import * as path from "path";
import { StandaloneDb } from "@itwin/core-backend";

// Test iModels in BHoMService/test-data (git-ignored); test blocks that need one are skipped when it is missing.
/** Snapshot of the live iModel "Arc Drawing - BHoM routing" (tools/snapshot-briefcase); expectations are for changeset 7. */
export const liveBim = path.resolve(__dirname, "../../../test-data/Arc Drawing - live.bim");
/** Copy of the original Arch/Arc Drawing.bim, which predates User A's ArcRouting schema. */
export const oldBim = path.resolve(__dirname, "../../../test-data/Arc Drawing - copy.bim");

/** An IModelHost cache folder for one test file: jest runs files in parallel, and hosts sharing a folder lock each other out. */
export const cacheDirFor = (testName: string) => path.join(os.tmpdir(), `bhom-routing-cache-${testName}`);

/** Copies a test iModel to a temp standalone file, so the source is never opened or changed. */
export function openTempCopy(source: string): { db: StandaloneDb; file: string } {
  const file = path.join(os.tmpdir(), `arc-test-${Date.now()}-${path.basename(source).replace(/\W+/g, "-")}`);
  fs.copyFileSync(source, file);
  StandaloneDb.convertToStandalone(file);
  return { db: StandaloneDb.openFile(file), file };
}
