// Coverage gate per criticality tier (ADR 0013 §5). Usage: node quality/check-coverage.mjs <merged Cobertura XML>
// Reads quality/tiers.json; a class matching a `critical` pattern is held to the Critical thresholds, otherwise to its project's tier.
// Deterministic: no network, no timestamps; exits 1 with a sorted list of violations.
import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const tiers = JSON.parse(readFileSync(resolve(here, "tiers.json"), "utf8"));
const file = process.argv[2];
if (!file) {
  console.error("usage: node quality/check-coverage.mjs <cobertura.xml>");
  process.exit(2);
}
const xml = readFileSync(file, "utf8");

const glob = (p) => new RegExp("^" + p.replace(/[.+^${}()|[\]\\]/g, "\\$&").replace(/\*/g, ".*") + "$");
const critical = tiers.critical.map((c) => glob(c.pattern));
const attr = (tag, name) => tag.match(new RegExp(`\\b${name}="([^"]*)"`))?.[1];

const totals = new Map(); // key = tier|project → {lines, linesHit, branches, branchesHit}
let pkg = "";
for (const m of xml.matchAll(/<package\b[^>]*>|<class\b[^>]*>[\s\S]*?<\/class>/g)) {
  const tag = m[0];
  if (tag.startsWith("<package")) {
    pkg = attr(tag, "name") ?? "";
    continue;
  }
  const cls = (attr(tag, "name") ?? "").replace(/\/.*$/, "");
  const tier = critical.some((r) => r.test(cls)) ? "Critical" : (tiers.projects[pkg] ?? "Standard");
  const key = `${tier}|${tier === "Critical" ? "critical code" : pkg}`;
  const t = totals.get(key) ?? { lines: 0, linesHit: 0, branches: 0, branchesHit: 0 };
  for (const line of tag.matchAll(/<line\b[^>]*\/?>/g)) {
    t.lines++;
    if (Number(attr(line[0], "hits")) > 0) t.linesHit++;
    const cc = attr(line[0], "condition-coverage")?.match(/\((\d+)\/(\d+)\)/);
    if (cc) {
      t.branchesHit += Number(cc[1]);
      t.branches += Number(cc[2]);
    }
  }
  totals.set(key, t);
}

const pct = (hit, all) => (all === 0 ? 100 : (100 * hit) / all);
const violations = [];
for (const [key, t] of [...totals].sort(([a], [b]) => a.localeCompare(b))) {
  const [tier, scope] = key.split("|");
  const th = tiers.thresholds[tier];
  const line = pct(t.linesHit, t.lines);
  const branch = pct(t.branchesHit, t.branches);
  console.log(`${tier.padEnd(8)} ${scope.padEnd(32)} line ${line.toFixed(1)} %  branch ${branch.toFixed(1)} %`);
  if (th.reportOnly) continue;
  if (line < th.line) violations.push(`${scope} (${tier}): line ${line.toFixed(1)} % < ${th.line} %`);
  if (branch < th.branch) violations.push(`${scope} (${tier}): branch ${branch.toFixed(1)} % < ${th.branch} %`);
}
if (violations.length) {
  console.error("Coverage gate failed:\n  " + violations.join("\n  "));
  process.exit(1);
}
console.log("Coverage gate passed.");
