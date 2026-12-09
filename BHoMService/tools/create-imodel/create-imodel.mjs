// Creates an iModel in the iTwin Platform from a local .bim baseline file (iModels API v2, creationMode "fromBaseline").
//
// Usage (PowerShell, from the repo root):
//   $env:IMODELS_TOKEN = "<access token, with or without 'Bearer '>"
//   node BHoMService/tools/create-imodel/create-imodel.mjs --find-itwin "Test"
//   node BHoMService/tools/create-imodel/create-imodel.mjs --itwin 1a2b3c4d-... --name "<iModel name>" --file "Arch/Arc Drawing.bim" [--convert] [--dry-run]
//
//   --find-itwin  list your iTwins whose name contains the text (read-only), to get the --itwin id.
//   --convert   upload a standalone copy (BHoMService/test-data/<name>.baseline.bim) instead of the file itself.
//               Use it if the API reports the file "is not a standalone iModel". Needs studio-app's node_modules.
//   --dry-run   check the file and print the request, without calling the API.
//
// The token is read from the environment only, and never printed. The source file is never modified.

import { copyFileSync, mkdirSync, readFileSync, statSync } from "node:fs";
import { createRequire } from "node:module";
import { basename, dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const API = "https://api.bentley.com/imodels";
const ITWINS_API = "https://api.bentley.com/itwins";
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const ACCEPT = "application/vnd.bentley.itwin-platform.v2+json";
const here = dirname(fileURLToPath(import.meta.url));
const serviceDir = resolve(here, "..", "..");

function parseArgs(argv) {
  const args = { convert: false, dryRun: false };
  for (let i = 0; i < argv.length; i++) {
    const key = argv[i];
    if (key === "--convert") args.convert = true;
    else if (key === "--dry-run") args.dryRun = true;
    else if (key === "--find-itwin") args.findItwin = argv[++i] ?? "";
    else if (["--itwin", "--name", "--file", "--description"].includes(key)) args[key.slice(2)] = argv[++i];
    else throw new Error(`Unknown argument: ${key}`);
  }
  if (args.findItwin !== undefined)
    return args;
  for (const required of ["itwin", "name", "file"])
    if (!args[required]) throw new Error(`Missing --${required}`);
  if (!GUID.test(args.itwin))
    throw new Error(`--itwin must be an iTwin id (a GUID), not "${args.itwin}". Use --find-itwin "<name>" to look it up.`);
  return args;
}

async function convertedCopy(source, name) {
  const require = createRequire(join(serviceDir, "studio-app", "package.json"));
  const { IModelHost, StandaloneDb } = require("@itwin/core-backend");
  const target = join(serviceDir, "test-data", `${name.replace(/[^\w.-]+/g, "_")}.baseline.bim`);
  mkdirSync(dirname(target), { recursive: true });
  copyFileSync(source, target);
  await IModelHost.startup();
  StandaloneDb.convertToStandalone(target);
  await IModelHost.shutdown();
  return target;
}

function readToken() {
  const raw = process.env.IMODELS_TOKEN?.trim();
  if (!raw)
    throw new Error("Set $env:IMODELS_TOKEN to an access token first (in this terminal, or open a new one after setting it in Windows).");
  return raw.startsWith("Bearer ") ? raw : `Bearer ${raw}`;
}

async function call(method, url, token, body, accept = ACCEPT) {
  const response = await fetch(url, {
    method,
    headers: { Authorization: token, Accept: accept, ...(body ? { "Content-Type": "application/json" } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  const text = await response.text();
  const json = text ? JSON.parse(text) : {};
  if (!response.ok)
    throw new Error(`${method} ${url} -> ${response.status}: ${JSON.stringify(json.error ?? json)}`);
  return json;
}

async function findITwins(text) {
  // iTwins API "Get my iTwins" (read-only): GET /itwins?$search=...
  const url = `${ITWINS_API}/?$search=${encodeURIComponent(text)}&$top=50`;
  const { iTwins } = await call("GET", url, readToken(), undefined, "application/vnd.bentley.itwin-platform.v1+json");
  if (!iTwins?.length) {
    console.log(`No iTwins found matching "${text}".`);
    return;
  }
  for (const iTwin of iTwins)
    console.log(`${iTwin.id}  ${iTwin.displayName}${iTwin.number && iTwin.number !== iTwin.displayName ? ` (${iTwin.number})` : ""}  [${iTwin.subClass ?? iTwin.class}]`);
}

async function main() {
  const args = parseArgs(process.argv.slice(2));
  if (args.findItwin !== undefined)
    return findITwins(args.findItwin);
  let file = resolve(args.file);
  if (args.convert)
    file = await convertedCopy(file, args.name);
  const size = statSync(file).size;

  const request = {
    iTwinId: args.itwin,
    name: args.name,
    description: args.description ?? `Created from ${basename(args.file)} for BHoM routing`,
    creationMode: "fromBaseline",
    baselineFile: { size },
  };
  console.log(`Baseline file: ${file} (${size} bytes)`);
  console.log(`Request: POST ${API}/ ${JSON.stringify(request)}`);
  if (args.dryRun) {
    console.log("Dry run: no API calls made.");
    return;
  }

  const token = readToken();

  // 1. Create the iModel; it starts as "notInitialized" with upload and complete links.
  const { iModel } = await call("POST", `${API}/`, token, request);
  console.log(`Created iModel ${iModel.id} "${iModel.name}" (state: ${iModel.state})`);

  // 2. Upload the file to the storage URL the API returned.
  const upload = iModel._links?.upload;
  const headers = upload?.storageType === "azure" ? { "x-ms-blob-type": "BlockBlob" } : {};
  const put = await fetch(upload.href, { method: "PUT", headers, body: readFileSync(file) });
  if (!put.ok)
    throw new Error(`Upload failed: ${put.status} ${await put.text()}`);
  console.log(`Uploaded to ${upload.storageType} storage`);

  // 3. Confirm the upload, then wait for initialisation.
  const completeUrl = iModel._links?.complete?.href ?? `${API}/${iModel.id}/baselinefile`;
  await call("POST", completeUrl, token);
  const started = Date.now();
  for (;;) {
    const { baselineFile } = await call("GET", `${API}/${iModel.id}/baselinefile`, token);
    console.log(`Baseline state: ${baselineFile.state} (${Math.round((Date.now() - started) / 1000)} s)`);
    if (baselineFile.state === "initialized")
      break;
    if (baselineFile.state === "fileIsBriefcase")
      throw new Error("The API says the file is not a standalone iModel. Delete this iModel in the portal and rerun with --convert.");
    if (baselineFile.state === "initializationFailed")
      throw new Error("Initialisation failed on the server.");
    if (Date.now() - started > 15 * 60 * 1000)
      throw new Error("Still not initialised after 15 minutes; check the iModel in the portal.");
    await new Promise((r) => setTimeout(r, 5000));
  }
  console.log(`Done. iModel id: ${iModel.id}`);
}

main().catch((error) => {
  console.error(error instanceof Error ? error.message : error);
  process.exit(1);
});
