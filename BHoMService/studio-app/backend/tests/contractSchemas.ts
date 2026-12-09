import * as fs from "fs";
import * as path from "path";
import Ajv2020, { type ErrorObject, type ValidateFunction } from "ajv/dist/2020";

// Test-only helper: compiles the JSON Schemas in BHoMService/contract with ajv in strict mode.
export const contractDir = path.resolve(__dirname, "../../../contract");

export function readJson(file: string): unknown {
  return JSON.parse(fs.readFileSync(file, "utf8"));
}

export function compileSchema(fileName: string): ValidateFunction {
  const ajv = new Ajv2020({ allErrors: true, strict: true });
  return ajv.compile(readJson(path.join(contractDir, fileName)) as object);
}

/** ajv's errors as short "path: message" lines, so a failing test says what is wrong. */
export function describeErrors(errors: ErrorObject[] | null | undefined): string[] {
  return (errors ?? []).map((e) => `${e.instancePath || "/"}: ${e.message ?? e.keyword}`);
}
