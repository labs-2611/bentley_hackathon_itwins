// Writes the RoutingRequest that Studio would send to the routing helper, read from a local iModel file, so the
// helper can be developed and tested without Studio. It uses the studio-app reader itself (backend/routingRequest.ts
// and routing.config.json), bundled with esbuild; @itwin/* packages are loaded from studio-app's node_modules.
// The source file is copied to a temp file and never opened in place. No access token and no iTwin Platform call.
//
// Usage (PowerShell, from the repo root):
//   node BHoMService/tools/dump-request/dump-request.mjs [--bim <file>] [--out <file>] [--system <name>] [--mode loop|tree] [--algorithm astar|dijkstra]
//
//   --bim     default BHoMService/test-data/Arc Drawing - live.bim (made by tools/snapshot-briefcase)
//   --out     default BHoMService/test-data/arc-request.json (committed)
//   --system, --mode, --algorithm   default to routing.config.json's defaults

import { copyFileSync, mkdirSync, rmSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { dirname, join, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const serviceDir = resolve(here, "..", "..");
const appDir = join(serviceDir, "studio-app");
const defaults = {
  bim: join(serviceDir, "test-data", "Arc Drawing - live.bim"),
  out: join(serviceDir, "test-data", "arc-request.json"),
};
const options = ["bim", "out", "system", "mode", "algorithm"];

function parseArgs(argv) {
  const args = { ...defaults };
  for (let i = 0; i < argv.length; i++) {
    const key = argv[i].replace(/^--/, "");
    if (!argv[i].startsWith("--") || !options.includes(key) || i + 1 >= argv.length)
      throw new Error(`Unknown or incomplete argument: ${argv[i]}. Options: ${options.map((o) => `--${o}`).join(", ")}`);
    args[key] = argv[++i];
  }
  return { ...args, bim: resolve(args.bim), out: resolve(args.out) };
}

/** Bundles backend/routingRequest.ts to CommonJS inside studio-app's node_modules, so @itwin/* resolve from there. */
async function loadReader(require) {
  const outfile = join(appDir, "node_modules", ".cache", "bhom-dump-request", "routingRequest.cjs");
  await require("esbuild").build({
    entryPoints: [join(appDir, "backend", "routingRequest.ts")],
    outfile, bundle: true, platform: "node", format: "cjs", target: "node22", logLevel: "warning",
    external: ["@itwin/*"],
  });
  return require(outfile);
}

/** Indented JSON with each array of numbers (a point) on one line, so the file reads and diffs well. */
function toJson(value) {
  const json = JSON.stringify(value, undefined, 2);
  return `${json.replace(/\[\s+(-?[\d.e+-]+(?:,\s+-?[\d.e+-]+)*)\s+\]/g, (_, numbers) => `[${numbers.split(/,\s+/).join(", ")}]`)}\n`;
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  const require = createRequire(join(appDir, "package.json"));
  const { buildRoutingRequest } = await loadReader(require);
  const { IModelHost, StandaloneDb } = require("@itwin/core-backend");

  const temp = join(tmpdir(), `dump-request-${Date.now()}.bim`);
  copyFileSync(args.bim, temp);
  await IModelHost.startup({ cacheDir: join(tmpdir(), "bhom-routing-cache-dump-request") });
  try {
    StandaloneDb.convertToStandalone(temp);
    const db = StandaloneDb.openFile(temp);
    try {
      const source = { name: db.name, iModelKey: db.iModelId, ...(db.changeset.id ? { changesetId: db.changeset.id } : {}) };
      const request = await buildRoutingRequest(db, { system: args.system, mode: args.mode, algorithm: args.algorithm, source });
      mkdirSync(dirname(args.out), { recursive: true });
      writeFileSync(args.out, toJson(request));
      console.log(`iModel:   "${db.name}", changeset ${db.changeset.index ?? "?"} (${db.changeset.id || "none"})`);
      console.log(`Request:  ${relative(process.cwd(), args.out)}`);
      console.log(`Contents: ${request.system} ${request.mode}, ${request.spaces.length} Spaces, ${request.walls.length} Walls, ${request.beams.length} Beams, ` +
        `${request.columns.length} Columns, ${request.stops.length} stops`);
      for (const warning of request.warnings ?? [])
        console.log(`Warning:  ${warning.code}: ${warning.message}`);
    } finally {
      db.close();
    }
  } finally {
    await IModelHost.shutdown();
    rmSync(temp, { force: true });
  }
}

main().catch((error) => {
  console.error(error instanceof Error ? error.message : error);
  process.exit(1);
});
