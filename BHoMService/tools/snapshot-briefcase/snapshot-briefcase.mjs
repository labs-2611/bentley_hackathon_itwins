// Snapshots the local briefcase that iTwin Studio (Curtis) keeps of an iModel into BHoMService/test-data,
// as a standalone file the offline jest tests and tools can open. Read-only for the briefcase: it is copied,
// never opened in place. No access token and no iTwin Platform call: Curtis must have opened the iModel on
// this machine, and the snapshot holds whatever changesets Curtis has pulled.
//
// Usage (PowerShell, from the repo root):
//   node BHoMService/tools/snapshot-briefcase/snapshot-briefcase.mjs [--imodel <iModel id>] [--out <file>]
//
//   --imodel  default 0bbafb07-5647-40e1-8cbb-bf393844055b ("Arc Drawing - BHoM routing", the live test case)
//   --out     default BHoMService/test-data/Arc Drawing - live.bim (git-ignored)
//
// Pull the latest changes in Curtis first. The copy includes the briefcase's -wal file, so changes Curtis has
// written but not yet checkpointed are kept.

import { copyFileSync, existsSync, readdirSync, rmSync } from "node:fs";
import { createRequire } from "node:module";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const serviceDir = resolve(here, "..", "..");
const defaults = {
  imodel: "0bbafb07-5647-40e1-8cbb-bf393844055b",
  out: join(serviceDir, "test-data", "Arc Drawing - live.bim"),
};

function parseArgs(argv) {
  const args = { ...defaults };
  for (let i = 0; i < argv.length; i++) {
    const key = argv[i];
    if (key === "--imodel" || key === "--out") args[key.slice(2)] = argv[++i];
    else throw new Error(`Unknown argument: ${key}`);
  }
  args.out = resolve(args.out);
  return args;
}

/** The briefcase files iTwin.js keeps under %LOCALAPPDATA%\iModelJs\imodels\<id>\briefcases\<folder>\<id>-*.bim. */
function findBriefcase(iModelId) {
  const root = join(process.env.LOCALAPPDATA ?? "", "iModelJs", "imodels", iModelId, "briefcases");
  if (!existsSync(root))
    throw new Error(`No local briefcase for iModel ${iModelId} under ${root}. Open the iModel in iTwin Studio first.`);
  const found = readdirSync(root, { withFileTypes: true })
    .filter((d) => d.isDirectory())
    .flatMap((d) => readdirSync(join(root, d.name)).filter((f) => f.endsWith(".bim")).map((f) => join(root, d.name, f)));
  if (found.length !== 1)
    throw new Error(`Expected one briefcase for ${iModelId}, found ${found.length}: ${found.join(", ")}`);
  return found[0];
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const briefcase = findBriefcase(args.imodel);
  console.log(`Briefcase: ${briefcase}`);

  // Copy the database and its write-ahead log together; the -shm index is rebuilt by SQLite.
  for (const suffix of ["", "-wal", "-shm"])
    rmSync(args.out + suffix, { force: true });
  copyFileSync(briefcase, args.out);
  if (existsSync(`${briefcase}-wal`))
    copyFileSync(`${briefcase}-wal`, `${args.out}-wal`);

  const require = createRequire(join(serviceDir, "studio-app", "package.json"));
  const { IModelHost, StandaloneDb } = require("@itwin/core-backend");
  const { QueryRowFormat } = require("@itwin/core-common");
  await IModelHost.startup();
  try {
    StandaloneDb.convertToStandalone(args.out);
    const db = StandaloneDb.openFile(args.out);
    try {
      const count = async (ecsql) => {
        for await (const row of db.createQueryReader(ecsql, undefined, { rowFormat: QueryRowFormat.UseECSqlPropertyNames }))
          return row.toRow().n;
        return 0;
      };
      console.log(`Snapshot:  ${args.out}`);
      console.log(`iModel:    "${db.name}", changeset ${db.changeset.index ?? "?"} (${db.changeset.id || "none"})`);
      console.log(`Counts:    ${await count("SELECT COUNT(*) n FROM BuildingSpatial.Space")} Spaces, ${await count("SELECT COUNT(*) n FROM ArchitecturalPhysical.Wall")} Walls, ` +
        `${await count("SELECT COUNT(*) n FROM StructuralPhysical.Beam")} Beams, ${await count("SELECT COUNT(*) n FROM StructuralPhysical.Column")} Columns`);
    } finally {
      db.close();
    }
  } finally {
    await IModelHost.shutdown();
  }
}

main().catch((error) => {
  console.error(error instanceof Error ? error.message : error);
  process.exit(1);
});
