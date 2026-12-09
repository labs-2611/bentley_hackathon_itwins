import * as fs from "fs";
import * as path from "path";
import Ajv2020, { type ErrorObject, type ValidateFunction } from "ajv/dist/2020";

// Test-only helper: compiles the JSON Schemas in BHoMService/contract with ajv in strict mode.
export const contractDir = path.resolve(__dirname, "../../../contract");

export function readJson(file: string): unknown {
  return JSON.parse(fs.readFileSync(file, "utf8"));
}

/** Compiles one contract schema. Every *.schema.json is loaded first, so cross-schema $refs (by $id) resolve. */
export function compileSchema(fileName: string): ValidateFunction {
  const ajv = new Ajv2020({ allErrors: true, strict: true });
  for (const file of fs.readdirSync(contractDir).filter((f) => f.endsWith(".schema.json")))
    ajv.addSchema(readJson(path.join(contractDir, file)) as object);
  const { $id } = readJson(path.join(contractDir, fileName)) as { $id: string };
  const validate = ajv.getSchema($id);
  if (!validate)
    throw new Error(`Schema ${fileName} (${$id}) did not compile`);
  return validate;
}

/** ajv's errors as short "path: message" lines, so a failing test says what is wrong. */
export function describeErrors(errors: ErrorObject[] | null | undefined): string[] {
  return (errors ?? []).map((e) => `${e.instancePath || "/"}: ${e.message ?? e.keyword}`);
}
