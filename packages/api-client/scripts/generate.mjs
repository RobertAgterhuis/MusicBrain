// Generates src/schema.d.ts from the committed contract ../../contracts/openapi.json (ADR 0010).
// `npm run generate` fails with a clear message when the contract does not exist yet;
// `--if-present` (used by build/typecheck) skips quietly so the workspace builds before the backend has produced the spec.
import { existsSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import openapiTS, { astToString } from "openapi-typescript";

const here = dirname(fileURLToPath(import.meta.url));
const spec = resolve(here, "../../../contracts/openapi.json");
const out = resolve(here, "../src/schema.d.ts");
const ifPresent = process.argv.includes("--if-present");

if (!existsSync(spec)) {
  if (ifPresent) {
    console.log(`[api-client] ${spec} not found yet — skipping generation (the backend build writes it).`);
    process.exit(0);
  }
  console.error(
    `[api-client] Contract not found: ${spec}\nBuild the backend first (dotnet build backend/Sonstellation.slnx) — it writes contracts/openapi.json.`,
  );
  process.exit(1);
}
const ast = await openapiTS(pathToFileURL(spec));
const header = "/* Generated from contracts/openapi.json by @sonstellation/api-client — do not edit. */\n";
writeFileSync(out, header + astToString(ast));
console.log(`[api-client] wrote ${out}`);
