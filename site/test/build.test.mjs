// The whole site, built in memory from the repository's own sources: it must be complete, link-clean, the same twice, and free of
// anything the content security policy forbids or that would leak a local detail.
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { test } from "node:test";
import { REPO_ROOT } from "../lib/app-help.mjs";
import { CSP } from "../lib/layout.mjs";
import { checkLinks } from "../lib/links.mjs";
import { buildSite } from "../lib/site.mjs";

const options = (base) => ({
  root: REPO_ROOT,
  base,
  origin: "https://example.org",
  repoUrl: "https://github.com/RobertAgterhuis/sonstellation",
  sourceRef: "main",
  commit: "0123456789abcdef0123456789abcdef01234567",
  commitDate: "2026-12-08T12:00:00+01:00",
  dirty: false,
});
const digest = (files) => {
  const hash = createHash("sha256");
  for (const [path, content] of [...files].sort(([a], [b]) => (a < b ? -1 : 1)))
    hash.update(path).update("\0").update(content).update("\0");
  return hash.digest("hex");
};
const html = (files) => [...files].filter(([path]) => path.endsWith(".html")).map(([path, content]) => [path, String(content)]);

const project = await buildSite(options("/sonstellation/"));
const root = await buildSite(options("/"));

test("the site builds without problems and every link resolves, under /sonstellation/ and under /", () => {
  for (const [built, base] of [
    [project, "/sonstellation/"],
    [root, "/"],
  ]) {
    assert.deepEqual(built.problems, []);
    assert.deepEqual(checkLinks(built.files, base, "https://example.org"), []);
  }
  assert.equal(project.files.size, root.files.size);
});

test("two builds of the same sources are identical byte for byte", async () => {
  const again = await buildSite(options("/sonstellation/"));
  assert.equal(digest(again.files), digest(project.files));
});

test("the pages the site promises exist, in English and (for the user part) Dutch", () => {
  for (const path of [
    "index.html",
    "nl/index.html",
    "404.html",
    "use/index.html",
    "nl/use/index.html",
    "use/guides/paths/index.html",
    "nl/use/guides/paths/index.html",
    "use/glossary/index.html",
    "nl/use/glossary/index.html",
    "use/release-notes/index.html",
    "nl/use/release-notes/index.html",
    "build/index.html",
    "nl/build/index.html",
    "build/install/index.html",
    "build/administration/index.html",
    "build/architecture/index.html",
    "build/adr/index.html",
    "build/api/index.html",
    "build/quality/index.html",
    "build/contributing/index.html",
    "build/security/index.html",
    "build/licences/index.html",
    "build/licences/third-party/index.html",
    "build/licences/agpl-3.0/index.html",
    "sitemap.xml",
    "robots.txt",
    ".nojekyll",
    "build.json",
    "assets/site.css",
    "assets/site.js",
    "assets/og.png",
    "assets/search-index.en.json",
    "assets/search-index.nl.json",
  ])
    assert.ok(project.files.has(path), path);
});

test("every page carries the policy, a language, one h1, a canonical address and no inline style or script", () => {
  for (const [path, page] of html(project.files)) {
    assert.ok(page.includes(`<meta http-equiv="Content-Security-Policy" content="${CSP}">`), `${path}: policy`);
    assert.match(page, /<html lang="(en-GB|nl-NL)"/, `${path}: lang`);
    assert.equal(page.match(/<h1[\s>]/g)?.length, 1, `${path}: one h1`);
    assert.ok(!/\sstyle="/.test(page), `${path}: inline style`);
    assert.ok(!/<style[\s>]/.test(page), `${path}: style element`);
    assert.ok(!/<script(?![^>]*\ssrc=)[^>]*>/.test(page), `${path}: inline script`);
    assert.ok(!/\son[a-z]+="/.test(page), `${path}: inline handler`);
    assert.ok(!/(src|srcset)="https?:/.test(page), `${path}: a resource from another site`);
    if (path !== "404.html")
      assert.match(page, /<link rel="canonical" href="https:\/\/example\.org\/sonstellation\//, `${path}: canonical`);
  }
});

test("the build stamp names the commit and its date, and translated pages point at each other", () => {
  const home = String(project.files.get("index.html"));
  assert.ok(home.includes("0123456"));
  assert.ok(home.includes("8 Dec 2026"));
  assert.ok(home.includes(`hreflang="nl" href="https://example.org/sonstellation/nl/"`));
  assert.ok(String(project.files.get("nl/index.html")).includes(`hreflang="en" href="https://example.org/sonstellation/"`));
  assert.deepEqual(JSON.parse(String(project.files.get("build.json"))).commit, "0123456789abcdef0123456789abcdef01234567");
});

test("nothing local or internal reaches the site", () => {
  for (const [path, content] of project.files) {
    if (/\.(png|svg)$/.test(path)) continue;
    const text = String(content);
    for (const [what, pattern] of [
      ["a Windows path", /\b[A-Z]:[\\/](?:Users|PERSONAL|AI|DockerDisk)\b/],
      ["a home folder", /[\\/](?:Users|home)[\\/][a-z][a-z0-9_-]+[\\/]/i],
      // A decision record may name the working notes; their text is never a page (the page list above is generated from fixed sources).
      ["the session memory", /\.remember\b/],
      ["an e-mail address", /[a-z0-9._-]+@(?!example\.(?:org|com|invalid)|sonstellation[/\s"])[a-z0-9-]+\.(?:com|nl|org|net|io)\b/i],
    ])
      assert.ok(!pattern.test(text), `${path} contains ${what}: ${text.match(pattern)?.[0]}`);
  }
});

test("only screenshots a page shows are published", () => {
  const pages = html(project.files)
    .map(([, page]) => page)
    .join("\n");
  for (const path of project.files.keys()) if (path.startsWith("help/")) assert.ok(pages.includes(`/sonstellation/${path}`), path);
});
