// Builds the GitHub Pages site into site/dist (ADR 0020).
//
//   node build.mjs                                  the project site: base path /sonstellation/
//   node build.mjs --base /                         a custom domain
//   node build.mjs --out ../somewhere --origin https://example.org
//
// Options (a flag wins over its environment variable):
//   --base      SITE_BASE         path the site is served under (default /sonstellation/)
//   --origin    SITE_ORIGIN       scheme and host for canonical addresses and the sitemap (default https://robertagterhuis.github.io)
//   --repo      SITE_REPO_URL     the repository the source links point at (default https://github.com/RobertAgterhuis/sonstellation)
//   --ref       SITE_SOURCE_REF   the branch the source links point at (default main)
//   --out                         output folder (default dist, next to this file)
//               SITE_COMMIT, SITE_COMMIT_DATE   the build stamp; read from git when not set
//
// The build stops with exit code 1 when a source cannot be rendered, a link between documents does not resolve, or a generated page
// links to something the site does not have. The output depends only on the sources and these options: two builds of the same commit
// are identical byte for byte.
import { execFileSync } from "node:child_process";
import { mkdirSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { REPO_ROOT } from "./lib/app-help.mjs";
import { checkLinks } from "./lib/links.mjs";
import { buildSite, normaliseBase } from "./lib/site.mjs";

const here = dirname(fileURLToPath(import.meta.url));

function flag(name) {
  const i = process.argv.indexOf(`--${name}`);
  return i > 0 && process.argv[i + 1] !== undefined ? process.argv[i + 1] : undefined;
}
function git(...args) {
  try {
    return execFileSync("git", args, { cwd: REPO_ROOT, encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] }).trim();
  } catch {
    return "";
  }
}

const commit = process.env.SITE_COMMIT || git("rev-parse", "HEAD") || "0000000";
const commitDate = process.env.SITE_COMMIT_DATE || git("log", "-1", "--format=%cI") || "1970-01-01T00:00:00Z";
// With an explicit stamp (CI) the tree is what was checked out; locally, say so when the build includes uncommitted work.
const dirty = !process.env.SITE_COMMIT && git("status", "--porcelain", "--untracked-files=no") !== "";

const options = {
  root: REPO_ROOT,
  base: normaliseBase(flag("base") ?? process.env.SITE_BASE ?? "/sonstellation/"),
  origin: flag("origin") ?? process.env.SITE_ORIGIN ?? "https://robertagterhuis.github.io",
  repoUrl: flag("repo") ?? process.env.SITE_REPO_URL ?? "https://github.com/RobertAgterhuis/sonstellation",
  sourceRef: flag("ref") ?? process.env.SITE_SOURCE_REF ?? "main",
  commit,
  commitDate,
  dirty,
};
const out = resolve(here, flag("out") ?? "dist");

const { files, pages, problems } = await buildSite(options);
problems.push(...checkLinks(files, options.base, options.origin));
if (problems.length) {
  console.error(`The site was not written: ${problems.length} problem(s).\n- ${problems.join("\n- ")}`);
  process.exit(1);
}

rmSync(out, { recursive: true, force: true });
for (const [path, content] of files) {
  const target = join(out, path);
  mkdirSync(dirname(target), { recursive: true });
  writeFileSync(target, content);
}
console.log(
  `Site written to ${out}: ${pages.length} pages, ${files.size} files, base ${options.base}, commit ${commit.slice(0, 7)}${dirty ? " + local changes" : ""}.`,
);
