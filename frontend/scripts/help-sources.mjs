// Copies the help's sources outside frontend/ (docs/Terminology*.md, release*.md) into src/lib/help/generated/sources.json (D-55).
// The web image is built from the repository root without docs/ (.dockerignore), so the build reads this committed copy; a Vitest test
// (test/help.test.ts, "generated/sources.json") fails when it drifts from the files; that test is the CI guard. Run after editing them:
// `npm run help:sources`; `npm run help:sources:check` only compares.
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const frontend = join(dirname(fileURLToPath(import.meta.url)), "..");
const root = join(frontend, "..");
const read = (p) => readFileSync(join(root, p), "utf8").replace(/\r\n/g, "\n");

const sources = {
  terminology: read("docs/Terminology.md"),
  terminologyNl: read("docs/Terminology.nl.md"),
  releaseEn: read("release.md"),
  releaseNl: read("release.nl.md"),
};
const target = join(frontend, "src/lib/help/generated/sources.json");
const text = `${JSON.stringify(sources, null, 2)}\n`;

if (process.argv.includes("--check")) {
  const current = readFileSync(target, "utf8");
  if (current !== text) {
    console.error("src/lib/help/generated/sources.json is out of date: run `npm run help:sources` in frontend/.");
    process.exit(1);
  }
} else {
  writeFileSync(target, text);
}
