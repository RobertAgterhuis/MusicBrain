// The pure parts of the generator, and of tools/third-party-notices.mjs. Run with `npm test` (node --test, no test framework).
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { test } from "node:test";
import {
  isAccepted,
  licenceIds,
  merge,
  npmName,
  npmPackages,
  nugetPackages,
  nuspecLicence,
  render,
} from "../../tools/third-party-notices.mjs";
import { browserModule, markdown as helpMarkdown, REPO_ROOT } from "../lib/app-help.mjs";
import { renderGuide } from "../lib/guide.mjs";
import { attrs, createSlugger, esc } from "../lib/html.mjs";
import { checkLinks, fileOf, idsOf, referencesOf } from "../lib/links.mjs";
import { renderMarkdown } from "../lib/markdown.mjs";
import { operations, renderOpenApi, typeHtml } from "../lib/openapi.mjs";
import { formatDate, normaliseBase } from "../lib/site.mjs";
import { decodeEntities, trimSlashes, trimTrailingSlashes } from "../lib/text.mjs";
import { cssValue, flatten, TOKEN_FILES, tokensCss } from "../lib/tokens.mjs";

test("entities are decoded once, and slashes are trimmed without a backtracking pattern", () => {
  assert.equal(decodeEntities("a &amp;lt; b &lt;c&gt; &quot;d&quot; &#39;e&#39; &amp;amp;"), "a &lt; b <c> \"d\" 'e' &amp;");
  assert.equal(trimSlashes("//sonstellation///"), "sonstellation");
  assert.equal(trimSlashes("////"), "");
  assert.equal(trimSlashes("a/b"), "a/b");
  assert.equal(trimTrailingSlashes("https://example.org//"), "https://example.org");
  assert.equal(trimTrailingSlashes(`${"/".repeat(200_000)}x`).length, 200_001);
});

test("esc and attrs escape everything that could leave an attribute or a text node", () => {
  assert.equal(esc(`<a href="x">'&'</a>`), "&lt;a href=&quot;x&quot;&gt;&#39;&amp;&#39;&lt;/a&gt;");
  assert.equal(attrs({ href: `a"b`, hidden: true, title: undefined, rel: false }), ` href="a&quot;b" hidden`);
});

test("heading anchors follow GitHub: punctuation dropped, spaces to hyphens, repeats numbered", () => {
  const slug = createSlugger();
  assert.equal(slug("How long it takes"), "how-long-it-takes");
  assert.equal(slug("Changing the web address or port"), "changing-the-web-address-or-port");
  assert.equal(
    slug("Amendment (2026-12-05): ListenBrainz allowed (D-26 revised)"),
    "amendment-2026-12-05-listenbrainz-allowed-d-26-revised",
  );
  assert.equal(slug("A second installation on the same computer"), "a-second-installation-on-the-same-computer");
  assert.equal(slug("Options"), "options");
  assert.equal(slug("Options"), "options-1");
  assert.equal(slug("Stop, start, update"), "stop-start-update");
  assert.equal(slug("`code` & more"), "code--more");
});

test("base paths are normalised to one leading and one trailing slash", () => {
  assert.equal(normaliseBase("sonstellation"), "/sonstellation/");
  assert.equal(normaliseBase("/sonstellation"), "/sonstellation/");
  assert.equal(normaliseBase("/sonstellation/"), "/sonstellation/");
  assert.equal(normaliseBase("/"), "/");
  assert.equal(normaliseBase(""), "/");
  assert.equal(normaliseBase(undefined), "/");
});

test("dates follow the language and do not depend on the build machine's time zone", () => {
  assert.equal(formatDate("2026-12-08T00:30:00+02:00", "en"), "7 Dec 2026");
  assert.equal(formatDate("2026-12-08T09:45:00+01:00", "nl"), "8 dec 2026");
});

test("design tokens become the CSS variables the app uses", () => {
  assert.equal(cssValue("dimension", { value: 15, unit: "px" }), "15px");
  assert.equal(cssValue("fontFamily", ["Instrument Serif", "Georgia", "serif"]), "'Instrument Serif', Georgia, serif");
  assert.equal(cssValue("cubicBezier", [0.4, 0, 0.2, 1]), "cubic-bezier(0.4, 0, 0.2, 1)");
  assert.equal(cssValue("color", "{color.personal.aurora}"), "var(--color-personal-aurora)");
  assert.equal(cssValue("shadow", { blur: 1 }), null);
  assert.deepEqual(flatten({ color: { $type: "color", sky: { 950: { $value: "#05070D", $description: "x" } } } }), [
    ["color-sky-950", "#05070D"],
  ]);
  const css = tokensCss(TOKEN_FILES.map((f) => JSON.parse(readFileSync(join(REPO_ROOT, "packages/design-tokens/tokens", f), "utf8"))));
  for (const line of [
    "--color-sky-950: #05070D;",
    "--color-accent-starlight: #F5C66B;",
    "--font-size-body: 15px;",
    "--radius-card: 12px;",
    "--space-4: 16px;",
  ])
    assert.ok(css.includes(line), line);
  assert.ok(!css.includes("--edge-"), "the graph tokens are not part of the site");
});

test("Markdown: title, heading anchors, sections, escaped HTML, tables and resolved links", () => {
  const doc = renderMarkdown(
    [
      "# The title",
      "",
      "Lead with <b>raw</b> & `a<b` and [a doc](other.md#part) and [gone](javascript:alert(1)).",
      "",
      "<!-- a comment -->",
      "",
      "## First part",
      "",
      "| | |",
      "|---|---|",
      "| Docker | Desktop |",
      "",
      "| A | B |",
      "|---|--:|",
      "| 1 | 2 |",
      "",
      "### Detail",
      "",
      "```mermaid",
      "graph <x>",
      "```",
      "",
      "## First part",
    ].join("\n"),
    {
      resolveLink: (href) => (/^(?:javascript|data|vbscript):/i.test(href) ? null : { href: `/base/${href}`, external: false }),
      diagramNote: "NOTE",
    },
  );
  assert.equal(doc.title, "The title");
  assert.ok(!doc.html.includes("<h1"));
  assert.ok(doc.html.includes("&lt;b&gt;raw&lt;/b&gt; &amp; <code>a&lt;b</code>"));
  assert.ok(doc.html.includes(`<a href="/base/other.md#part">a doc</a>`));
  assert.ok(doc.html.includes("gone") && !doc.html.includes("javascript:"));
  assert.ok(!doc.html.includes("a comment"));
  assert.ok(doc.html.includes(`<h2 id="first-part">`) && doc.html.includes(`<h2 id="first-part-1">`));
  assert.ok(doc.html.includes(`<th scope="row">Docker</th><td>Desktop</td>`), "a table without header texts names its rows");
  assert.ok(doc.html.includes(`<th scope="col">A</th><th scope="col" class="ta-right">B</th>`));
  assert.ok(
    doc.html.includes(
      `<figure class="diagram-source"><figcaption>NOTE</figcaption><pre tabindex="0"><code class="language-mermaid">graph &lt;x&gt;</code></pre>`,
    ),
  );
  assert.deepEqual(
    doc.headings.map((h) => [h.depth, h.id]),
    [
      [2, "first-part"],
      [3, "detail"],
      [2, "first-part-1"],
    ],
  );
  assert.equal(doc.sections[0].id, "");
  assert.ok(doc.sections[0].text.startsWith("Lead with"));
  assert.ok(doc.sections[1].text.includes("Docker Desktop") && doc.sections[1].text.includes("Detail"));
  assert.ok(!/\sstyle=/.test(doc.html), "no inline styles: the content security policy forbids them");
});

test("Markdown: an unsupported construct stops the build instead of being dropped", () => {
  assert.throws(() => renderMarkdown("[ref]: http://example.org\n\ntext\n\n<div>\n\n</div>\n\n- a\n\nTerm\n: def"), undefined);
});

test("help dialect: the app's parser feeds the page; figures, ids, notes and links keep their meaning", () => {
  const guide = helpMarkdown.parseGuide(
    [
      "---",
      "title: Routes",
      "summary: About routes.",
      "---",
      "",
      "Intro with **bold**.",
      "",
      "## Find a route {#find-route}",
      "",
      "1. Open [the sky](/help/explore#sky), see [here](#rule) or [the app](/me/maps) or [out](https://example.org/x).",
      "",
      "![The route page](shot:path)",
      "",
      "> A note.",
      "",
      "### The rule {#rule}",
      "",
      "{{diagram:functional}}",
    ].join("\n"),
  );
  const unlinked = [];
  const { html, toc } = renderGuide(guide, {
    strings: { table: "Table", diagramInApp: "Drawn in the app." },
    unlinked,
    shot: (name) => `/b/help/en/${name}.png`,
    resolveHelp: (href) => (href.startsWith("/help/explore") ? `/b/use/guides/explore/${href.slice(href.indexOf("#"))}` : null),
  });
  assert.ok(html.includes(`<section id="find-route" aria-labelledby="find-route-title">`));
  assert.ok(html.includes(`<h2 id="find-route-title">Find a route</h2>`));
  assert.ok(html.includes(`<h3 id="rule">The rule</h3>`));
  assert.ok(html.includes(`<a href="/b/use/guides/explore/#sky">the sky</a>`));
  assert.ok(html.includes(`<a href="#rule">here</a>`));
  assert.ok(html.includes(`<a href="https://example.org/x" rel="noopener noreferrer">out</a>`));
  assert.ok(html.includes("or the app or"), "a page of the app is shown as text");
  assert.deepEqual(unlinked, ["/me/maps"]);
  assert.ok(html.includes(`<img src="/b/help/en/path.png" alt="The route page" width="1280" height="800"`));
  assert.ok(html.includes(`<aside class="note"><p>A note.</p></aside>`));
  assert.ok(html.includes("Drawn in the app."));
  assert.deepEqual(toc, [
    { depth: 2, id: "find-route", text: "Find a route" },
    { depth: 3, id: "rule", text: "The rule" },
  ]);
});

test("the search scorer shipped to the browser is the app's module with its types removed", () => {
  const code = browserModule("search");
  assert.ok(code.includes(`from "./markdown.js"`));
  assert.ok(!/\binterface\s+SearchEntry/.test(code));
  assert.ok(code.includes("export function search("));
  assert.doesNotThrow(() => new Function(code.replace(/^import .*$/gm, "").replace(/^export /gm, "")));
});

test("link check: missing files, missing anchors and links outside the base path are found", () => {
  const files = new Map([
    [
      "index.html",
      `<a href="/s/use/">ok</a><a href="/s/use/#there">ok</a><a href="#top">bad</a><a id="here" href="#here">ok</a><img src="/s/help/a.png">`,
    ],
    [
      "use/index.html",
      `<h2 id="there">x</h2><a href="/s/nope/">bad</a><a href="/s/#nope">bad</a><a href="relative/x">bad</a><a href="https://example.org">skip</a><link href="https://site.example/s/use/"><a href="/s/assets/a.css?v=1">ok</a>`,
    ],
    ["help/a.png", ""],
    ["assets/a.css", ""],
  ]);
  const problems = checkLinks(files, "/s/", "https://site.example");
  assert.equal(problems.length, 4, problems.join("\n"));
  assert.ok(problems.some((p) => p.includes(`href="#top"`)));
  assert.ok(problems.some((p) => p.includes("nope/index.html")));
  assert.ok(problems.some((p) => p.includes(`the anchor "nope"`)));
  assert.ok(problems.some((p) => p.includes("not inside the site's base path")));
  assert.equal(fileOf(""), "index.html");
  assert.equal(fileOf("a/"), "a/index.html");
  assert.equal(fileOf("404.html"), "404.html");
  assert.deepEqual([...idsOf(`<p id="a&amp;b">`)], ["a&b"]);
  assert.deepEqual(referencesOf(`<a href="x?a=1&amp;b=2">`), [{ attribute: "href", value: "x?a=1&b=2" }]);
});

test("API reference: types, operations and schemas", () => {
  assert.equal(typeHtml({ $ref: "#/components/schemas/Thing" }), `<a href="#schema-Thing">Thing</a>`);
  assert.equal(typeHtml({ type: ["null", "string"], format: "uuid" }), "null | string (uuid)");
  assert.equal(typeHtml({ type: "array", items: { $ref: "#/components/schemas/Thing" } }), `array of <a href="#schema-Thing">Thing</a>`);
  assert.equal(typeHtml({ oneOf: [{ type: "null" }, { type: "integer", format: "int32" }] }), "null | integer (int32)");
  assert.equal(typeHtml({ enum: ["a", "b"] }), "<code>&quot;a&quot;</code> | <code>&quot;b&quot;</code>");
  assert.equal(typeHtml({ type: "object", additionalProperties: { type: "string" } }), "map of string");
  assert.equal(typeHtml(undefined), "any");
  const doc = {
    openapi: "3.1.2",
    info: { title: "T", version: "v1", description: "D <x>" },
    tags: [{ name: "Things" }],
    paths: {
      "/things/{id}": {
        parameters: [{ name: "id", in: "path", required: true, schema: { type: "string" } }],
        get: {
          tags: ["Things"],
          operationId: "getThing",
          summary: "One <thing>.",
          responses: { 200: { description: "OK", content: { "application/json": { schema: { $ref: "#/components/schemas/Thing" } } } } },
        },
        delete: { operationId: "dropThing", responses: { 204: { description: "Gone" } } },
      },
    },
    components: {
      schemas: { Thing: { type: "object", required: ["id"], properties: { id: { type: "string", description: "Its id." } } } },
    },
  };
  assert.deepEqual(
    operations(doc).map((o) => [o.tag, o.method, o.op.parameters.length]),
    [
      ["Things", "get", 1],
      ["Other", "delete", 1],
    ],
  );
  const strings = JSON.parse(JSON.stringify(new Proxy({}, { get: (_, key) => String(key) }), ["x"]));
  const names = new Proxy(strings, { get: (_, key) => String(key) });
  const page = renderOpenApi(doc, names);
  assert.ok(page.html.includes(`<h3 id="op-getThing"><span class="method method-get">GET</span> <code>/things/{id}</code></h3>`));
  assert.ok(page.html.includes("One &lt;thing&gt;."));
  assert.ok(page.html.includes(`<h3 id="schema-Thing">`));
  assert.deepEqual(
    page.toc.map((t) => t.id),
    ["tag-things", "tag-other", "schemas"],
  );
  assert.equal(page.sections.length, 3);
});

test("third-party notices: names, licences, merging and the rendered document", () => {
  assert.equal(npmName("node_modules/a/node_modules/@scope/b"), "@scope/b");
  assert.deepEqual(licenceIds("(MIT OR CC0-1.0)"), ["MIT", "CC0-1.0"]);
  assert.deepEqual(licenceIds("Apache-2.0 AND LGPL-3.0-or-later AND MIT"), ["Apache-2.0", "LGPL-3.0-or-later", "MIT"]);
  assert.ok(isAccepted("Apache-2.0 AND MIT"));
  assert.ok(!isAccepted("MIT OR GPL-2.0-only"), "every id must be accepted, also behind OR");
  assert.ok(!isAccepted("SSPL-1.0") && !isAccepted("UNLICENSED") && !isAccepted(""));
  assert.deepEqual(nuspecLicence(`<license type="expression">MIT</license><licenseUrl>https://licenses.nuget.org/MIT</licenseUrl>`), {
    licence: "MIT",
    note: "",
  });
  assert.equal(nuspecLicence(`<license type="file">LICENSE.txt</license>`).licence, "");
  assert.equal(
    nuspecLicence(`<licenseUrl>https://raw.githubusercontent.com/xunit/xunit/master/license.txt</licenseUrl>`).licence,
    "Apache-2.0",
  );
  assert.equal(nuspecLicence(`<licenseUrl>https://example.org/eula</licenseUrl>`).licence, "");
  const npm = npmPackages(
    {
      packages: {
        "": { name: "root" },
        frontend: { name: "@x/frontend" },
        "node_modules/@x/frontend": { link: true, resolved: "frontend" },
        "node_modules/next": { version: "16.5.0", license: "MIT" },
        "node_modules/vitest": { version: "5.1.2", license: "MIT", dev: true },
        "node_modules/next/node_modules/sharp": { version: "0.35.6", license: "Apache-2.0", optional: true },
      },
    },
    new Set(["next", "vitest"]),
  );
  assert.deepEqual(
    npm.map((p) => [p.name, p.shipped, p.direct]),
    [
      ["next", true, true],
      ["vitest", false, true],
      ["sharp", true, false],
    ],
  );
  const nuget = [
    ...nugetPackages(
      { dependencies: { "net11.0": { Npgsql: { type: "Direct", resolved: "11.0.0" }, "Sonstellation.Domain": { type: "Project" } } } },
      true,
    ),
    ...nugetPackages(
      { dependencies: { "net11.0": { npgsql: { type: "Transitive", resolved: "11.0.0" }, xunit: { type: "Direct", resolved: "2.9.3" } } } },
      false,
    ),
  ].map((p) => ({ ...p, licence: p.name.toLowerCase() === "npgsql" ? "PostgreSQL" : "Apache-2.0" }));
  const all = merge([...npm, ...nuget]);
  assert.deepEqual(
    all.map((p) => `${p.name}@${p.version}:${p.shipped}:${p.direct}`),
    ["next@16.5.0:true:true", "Npgsql@11.0.0:true:true", "sharp@0.35.6:true:false", "vitest@5.1.2:false:true", "xunit@2.9.3:false:true"],
  );
  const text = render(all);
  assert.equal(render(all), text, "the same packages give the same text");
  assert.ok(text.includes("5 packages: 3 from npm, 2 from NuGet."));
  assert.ok(text.includes("| [Npgsql](https://www.nuget.org/packages/Npgsql/11.0.0) | 11.0.0 | PostgreSQL | yes |"));
  assert.ok(text.includes("| [sharp](https://www.npmjs.com/package/sharp/v/0.35.6) | 0.35.6 | Apache-2.0 |  |"));
  assert.ok(text.includes("| MIT | 1 | 1 |"));
  assert.ok(!text.includes("\r"));
});
