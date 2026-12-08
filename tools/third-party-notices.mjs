// Writes THIRD-PARTY-NOTICES.md from the lock files (ADR 0020): every npm and NuGet package the repository resolves, with its version and
// licence, split into what ships with the application and what is only used to build and test it.
//
//   node tools/third-party-notices.mjs            write THIRD-PARTY-NOTICES.md
//   node tools/third-party-notices.mjs --check    compare only; exit 1 when the file is out of date
//
// Sources, read and never changed:
//   package-lock.json, site/package-lock.json     npm: the lock file itself carries each package's licence
//   backend/**/packages.lock.json                 NuGet: the package list; the licence comes from each package's .nuspec in the NuGet
//                                                 package folder (NUGET_PACKAGES, else ~/.nuget/packages) — run `dotnet restore` first
//
// The script stops with exit code 1 when a package has no licence or one that is not on the list below. That list is the project's
// judgement of what may be combined with and shipped next to code under AGPL-3.0-only (see NOTICE.md for the reasoning and sources); a
// new licence is a decision for a person, not something to wave through.
//
// Deterministic: the output depends only on the lock files and the licence metadata; no dates, sorted by code point, LF line endings.
import { existsSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, join, relative } from "node:path";
import { fileURLToPath } from "node:url";

export const ACCEPTED_LICENCES = [
  "0BSD",
  "Apache-2.0",
  "BSD-2-Clause",
  "BSD-3-Clause",
  "BlueOak-1.0.0",
  "CC-BY-4.0",
  "CC0-1.0",
  "ISC",
  "LGPL-3.0-or-later",
  "MIT",
  "MPL-2.0",
  "PostgreSQL",
  "Python-2.0",
];

/** Licences given only as a URL in an old .nuspec, read by a person once (the URL stays in the output). */
export const LICENCE_URLS = {
  "https://raw.githubusercontent.com/xunit/xunit/master/license.txt": "Apache-2.0",
};

const byCodePoint = (a, b) => (a < b ? -1 : a > b ? 1 : 0);

/** The licence ids in an SPDX expression: "(MIT OR CC0-1.0)" → ["MIT", "CC0-1.0"]. */
export function licenceIds(expression) {
  return expression
    .replace(/[()]/g, " ")
    .split(/\s+(?:AND|OR|WITH)\s+|\s+/)
    .filter(Boolean);
}

/** True when every id of the expression is accepted (stricter than SPDX "OR", on purpose). */
export function isAccepted(expression, accepted = ACCEPTED_LICENCES) {
  const ids = licenceIds(expression);
  return ids.length > 0 && ids.every((id) => accepted.includes(id));
}

/** The package name of a lock-file path: "node_modules/a/node_modules/@scope/b" → "@scope/b". */
export function npmName(path) {
  return path.slice(path.lastIndexOf("node_modules/") + "node_modules/".length);
}

/**
 * The third-party packages of one npm lock file (lockfileVersion 3). `direct` holds the names the workspace's own package.json files ask for.
 * A package that is `dev` in the lock file is only installed for building and testing; everything else can end up in an image.
 */
export function npmPackages(lock, direct) {
  const out = [];
  for (const [path, entry] of Object.entries(lock.packages ?? {})) {
    if (!path.includes("node_modules/") || entry.link) continue;
    const name = npmName(path);
    out.push({
      ecosystem: "npm",
      name,
      version: entry.version,
      licence: typeof entry.license === "string" ? entry.license : "",
      shipped: entry.dev !== true,
      direct: direct.has(name),
    });
  }
  return out;
}

/** The licence of a .nuspec: an SPDX expression, a licence file inside the package, or (old packages) only a URL. */
export function nuspecLicence(xml) {
  const tag = /<license\s+type="(expression|file)"[^>]*>([^<]+)<\/license>/.exec(xml);
  if (tag?.[1] === "expression") return { licence: tag[2].trim(), note: "" };
  if (tag?.[1] === "file") return { licence: "", note: `licence file ${tag[2].trim()} in the package` };
  const url = /<licenseUrl>([^<]+)<\/licenseUrl>/.exec(xml)?.[1]?.trim();
  if (url && LICENCE_URLS[url]) return { licence: LICENCE_URLS[url], note: url };
  return { licence: "", note: url ?? "" };
}

/** The packages of one NuGet lock file; project references are ours and left out. */
export function nugetPackages(lock, shipped) {
  const out = [];
  for (const framework of Object.values(lock.dependencies ?? {}))
    for (const [id, entry] of Object.entries(framework)) {
      if (entry.type === "Project") continue;
      out.push({ ecosystem: "nuget", name: id, version: entry.resolved, shipped, direct: entry.type === "Direct" });
    }
  return out;
}

/** One row per package and version; shipped or direct anywhere wins. */
export function merge(packages) {
  const map = new Map();
  for (const p of packages) {
    const key = `${p.ecosystem}:${p.name.toLowerCase()}@${p.version}`;
    const seen = map.get(key);
    if (!seen) map.set(key, { ...p });
    else {
      seen.shipped ||= p.shipped;
      seen.direct ||= p.direct;
    }
  }
  return [...map.values()].sort(
    (a, b) => byCodePoint(a.name.toLowerCase(), b.name.toLowerCase()) || byCodePoint(a.version, b.version) || byCodePoint(a.name, b.name),
  );
}

const packageUrl = (p) =>
  p.ecosystem === "npm"
    ? `https://www.npmjs.com/package/${p.name}/v/${p.version}`
    : `https://www.nuget.org/packages/${p.name}/${p.version}`;

function table(rows) {
  if (!rows.length) return "*None.*\n";
  const lines = ["| Package | Version | Licence | Asked for directly |", "|---|---|---|---|"];
  for (const p of rows) lines.push(`| [${p.name}](${packageUrl(p)}) | ${p.version} | ${p.licence} | ${p.direct ? "yes" : ""} |`);
  return `${lines.join("\n")}\n`;
}

function summary(packages) {
  const counts = new Map();
  for (const p of packages) {
    const row = counts.get(p.licence) ?? { shipped: 0, tooling: 0 };
    if (p.shipped) row.shipped++;
    else row.tooling++;
    counts.set(p.licence, row);
  }
  const lines = ["| Licence | Shipped with the application | Build and test only |", "|---|---|---|"];
  for (const [licence, row] of [...counts].sort((a, b) => byCodePoint(a[0], b[0])))
    lines.push(`| ${licence} | ${row.shipped} | ${row.tooling} |`);
  return `${lines.join("\n")}\n`;
}

/** The whole document. Pure: the same packages give the same text. */
export function render(packages) {
  const npm = packages.filter((p) => p.ecosystem === "npm");
  const nuget = packages.filter((p) => p.ecosystem === "nuget");
  return `# Third-party notices

<!-- Generated by tools/third-party-notices.mjs from the lock files. Do not edit: run \`node tools/third-party-notices.mjs\`. -->

Sonstellation's own code is licensed under AGPL-3.0-only ([LICENSE](LICENSE)). It is built on the packages below, each under its own
licence; their authors keep their copyright. What these licences mean for Sonstellation, the fonts, the container images and the music
data is in [NOTICE.md](NOTICE.md).

*Shipped with the application* means the package can be part of an image or of what a browser downloads. *Build and test only* means it
is installed to compile, check or test and is not part of what runs. The licence is the one each package declares in its own metadata
(npm: \`package-lock.json\`; NuGet: the package's \`.nuspec\`); the link leads to the package's page, where its licence text and source
are found.

${packages.length} packages: ${npm.length} from npm, ${nuget.length} from NuGet.

## Licences in use

${summary(packages)}
## Shipped with the application

### npm (web tier, design tokens, API client)

${table(npm.filter((p) => p.shipped))}
### NuGet (API and worker)

${table(nuget.filter((p) => p.shipped))}
## Build and test only

### npm

${table(npm.filter((p) => !p.shipped))}
### NuGet

${table(nuget.filter((p) => !p.shipped))}`;
}

function findLockFiles(dir, out = []) {
  for (const entry of readdirSync(dir, { withFileTypes: true }).sort((a, b) => byCodePoint(a.name, b.name))) {
    if (["node_modules", "bin", "obj"].includes(entry.name)) continue;
    const path = join(dir, entry.name);
    if (entry.isDirectory()) findLockFiles(path, out);
    else if (entry.name === "packages.lock.json") out.push(path);
  }
  return out;
}

const json = (path) => JSON.parse(readFileSync(path, "utf8"));

/** Reads everything from the repository at `root`; `problems` collects what a person must look at. */
export function collect(root, nugetFolder, problems) {
  const packages = [];
  for (const lockPath of ["package-lock.json", "site/package-lock.json"]) {
    if (!existsSync(join(root, lockPath))) continue;
    const lock = json(join(root, lockPath));
    const direct = new Set();
    const base = dirname(join(root, lockPath));
    for (const [path, entry] of Object.entries(lock.packages)) {
      if (path.includes("node_modules/")) continue; // "" and the workspace folders: our own package.json files
      const own = existsSync(join(base, path, "package.json")) ? json(join(base, path, "package.json")) : entry;
      for (const group of ["dependencies", "devDependencies", "optionalDependencies", "peerDependencies"])
        for (const name of Object.keys(own[group] ?? {})) direct.add(name);
    }
    // The site is a tool of the repository: nothing of site/node_modules is shipped with the application.
    const shippable = lockPath === "package-lock.json";
    packages.push(...npmPackages(lock, direct).map((p) => ({ ...p, shipped: p.shipped && shippable })));
  }
  const nuget = [];
  for (const lockPath of findLockFiles(join(root, "backend"))) {
    const shipped = relative(join(root, "backend"), lockPath).replaceAll("\\", "/").startsWith("src/");
    nuget.push(...nugetPackages(json(lockPath), shipped));
  }
  for (const p of merge(nuget)) {
    const id = p.name.toLowerCase();
    const nuspec = join(nugetFolder, id, p.version.toLowerCase(), `${id}.nuspec`);
    if (!existsSync(nuspec)) {
      problems.push(`${p.name} ${p.version}: no .nuspec in ${nugetFolder} — run \`dotnet restore backend/Sonstellation.slnx\` first`);
      continue;
    }
    const { licence, note } = nuspecLicence(readFileSync(nuspec, "utf8"));
    if (!licence) problems.push(`${p.name} ${p.version}: no licence expression in its .nuspec${note ? ` (${note})` : ""}`);
    packages.push({ ...p, licence });
  }
  const merged = merge(packages);
  for (const p of merged)
    if (p.ecosystem === "npm" && !p.licence) problems.push(`${p.name} ${p.version}: no licence in the lock file`);
    else if (p.licence && !isAccepted(p.licence))
      problems.push(`${p.name} ${p.version}: licence "${p.licence}" is not on the accepted list`);
  return merged;
}

function main() {
  const root = join(dirname(fileURLToPath(import.meta.url)), "..");
  const nugetFolder = process.env.NUGET_PACKAGES || join(homedir(), ".nuget", "packages");
  const problems = [];
  const text = render(collect(root, nugetFolder, problems));
  if (problems.length) {
    console.error(`Third-party notices: ${problems.length} package(s) need a decision:\n- ${problems.join("\n- ")}`);
    process.exit(1);
  }
  const target = join(root, "THIRD-PARTY-NOTICES.md");
  if (process.argv.includes("--check")) {
    const current = existsSync(target) ? readFileSync(target, "utf8").replace(/\r\n/g, "\n") : "";
    if (current !== text) {
      console.error("THIRD-PARTY-NOTICES.md is out of date: run `node tools/third-party-notices.mjs`.");
      process.exit(1);
    }
    console.log("THIRD-PARTY-NOTICES.md is up to date.");
  } else {
    writeFileSync(target, text);
    console.log(`THIRD-PARTY-NOTICES.md written.`);
  }
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) main();
