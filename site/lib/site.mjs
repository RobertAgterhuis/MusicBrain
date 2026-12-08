// Builds the whole site in memory: a map of output path → content (ADR 0020). Pure apart from reading the repository: the same sources
// and options give the same files, byte for byte. `build.mjs` writes the map to disk; the tests read it directly.
//
// Page addresses carry no language for English and start with `nl/` for Dutch. Every link is written with the configured base path
// (`/sonstellation/` for the project site, `/` for a custom domain), so the same generator serves both.
import { existsSync, readFileSync, readdirSync, statSync } from "node:fs";
import { join, posix } from "node:path";
import { build as buildText, home as homeText, LANG_TAG, LOCALES, strings, use as useText } from "../content/strings.mjs";
import {
  browserModule,
  glossary as glossaryLib,
  glossaryMeta,
  guides as guidesLib,
  markdown as helpMarkdown,
  releases as releasesLib,
  search as searchLib,
} from "./app-help.mjs";
import { figuresOf, renderGlossary, renderGuide, renderInline, renderReleases } from "./guide.mjs";
import { attrs, esc, fingerprint } from "./html.mjs";
import { renderPage } from "./layout.mjs";
import { renderMarkdown } from "./markdown.mjs";
import { renderOpenApi } from "./openapi.mjs";
import { trimSlashes, trimTrailingSlashes } from "./text.mjs";
import { TOKEN_FILES, tokensCss } from "./tokens.mjs";

/** The help guides that are for administrators and developers; every other Markdown guide is for end users. */
const BUILD_GUIDES = ["administration", "architecture"];

/** English-only pages made from one Markdown file of the repository: source → address. */
const DOCS = [
  ["docs/install.md", "build/install/"],
  ["docs/domain-model.md", "build/domain-model/"],
  ["docs/Terminology.md", "build/terminology/"],
  ["CONTRIBUTING.md", "build/contributing/"],
  ["SECURITY.md", "build/security/"],
  ["SUPPORT.md", "build/support/"],
  ["CODE_OF_CONDUCT.md", "build/code-of-conduct/"],
  ["NOTICE.md", "build/licences/"],
  ["THIRD-PARTY-NOTICES.md", "build/licences/third-party/"],
  ["docs/privacy/processing-register.md", "build/processing-register/"],
];

/** The address the site is published at, as the repository's documents write it. */
const PUBLISHED_SITE = "https://robertagterhuis.github.io/sonstellation/";

const byCodePoint = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const stripDecisionMarks = (text) => text.replace(/\s*\[D-\d+(?:, D-\d+)*\]/g, "");

/** `/sonstellation/` from "sonstellation", "/sonstellation" or "/sonstellation/"; `/` from "" or "/". */
export function normaliseBase(base) {
  const trimmed = trimSlashes(base ?? "");
  return trimmed ? `/${trimmed}/` : "/";
}

/** "6 Dec 2026" / "6 dec 2026" from an ISO date, in UTC so the build machine's time zone does not matter. */
export function formatDate(iso, locale) {
  return new Intl.DateTimeFormat(LANG_TAG[locale], { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" }).format(
    new Date(iso),
  );
}

/**
 * Builds the site.
 *
 * options: root (repository), base, origin (`https://host`, no trailing slash), repoUrl, sourceRef (branch the source links point at),
 * commit, commitDate (ISO), dirty.
 */
export async function buildSite(options) {
  const root = options.root;
  const base = normaliseBase(options.base);
  const origin = trimTrailingSlashes(options.origin);
  const repoUrl = trimTrailingSlashes(options.repoUrl);
  const read = (path) => readFileSync(join(root, path), "utf8").replace(/\r\n/g, "\n");
  const exists = (path) => existsSync(join(root, path));
  const files = new Map(); // output path → string | Buffer
  const assets = new Map(); // asset name → fingerprint
  const problems = [];

  const site = {
    base,
    repoUrl,
    commit: options.commit,
    commitDate: options.commitDate,
    dirty: Boolean(options.dirty),
    formatDate,
    url: (path) => `${base}${path}`,
    absolute: (path) => `${origin}${base}${path}`,
    asset: (name, versioned = true) => {
      if (!assets.has(name)) throw new Error(`Unknown asset "${name}"`);
      return versioned ? `assets/${name}?v=${assets.get(name)}` : `assets/${name}`;
    },
    sourceUrl: (path) => `${repoUrl}/${path.endsWith("/") ? "tree" : "blob"}/${options.sourceRef}/${path.replace(/\/$/, "")}`,
    sectionNav: (page) => sectionNav(page),
  };
  async function addAsset(name, content) {
    assets.set(name, await fingerprint(content));
    files.set(`assets/${name}`, content);
  }

  // ---- Sources ------------------------------------------------------------------------------------------------------------------------
  const guideSlugs = guidesLib.MARKDOWN_GUIDES;
  const guides = {};
  for (const locale of LOCALES) {
    guides[locale] = {};
    for (const slug of guideSlugs) guides[locale][slug] = helpMarkdown.parseGuide(read(`frontend/content/help/${locale}/${slug}.md`));
  }
  const terminology = glossaryLib.parseTerminology(read("docs/Terminology.md"));
  const dutchDefinitions = glossaryLib.parseDutchDefinitions(read("docs/Terminology.nl.md"));
  const releaseNotes = { en: releasesLib.parseReleaseNotes(read("release.md")), nl: releasesLib.parseReleaseNotes(read("release.nl.md")) };
  const adrFiles = readdirSync(join(root, "docs/adr"))
    .filter((f) => /^\d{4}-.+\.md$/.test(f))
    .sort(byCodePoint);

  // ---- Addresses ----------------------------------------------------------------------------------------------------------------------
  const prefixOf = (locale) => (locale === "en" ? "" : `${locale}/`);
  /** The address of a help guide of the app, without the language. */
  const helpPath = (slug) =>
    slug === "glossary"
      ? "use/glossary/"
      : slug === "releases"
        ? "use/release-notes/"
        : BUILD_GUIDES.includes(slug)
          ? `build/${slug}/`
          : `use/guides/${slug}/`;
  /** Repository file → page address (English pages; `release.nl.md` is the one Dutch source with a page of its own). */
  const sourcePages = new Map([
    ...DOCS,
    ["LICENSE", "build/licences/agpl-3.0/"],
    ["contracts/openapi.json", "build/api/"],
    ["docs/adr/README.md", "build/adr/"],
    ["docs/adr/", "build/adr/"],
    ["release.md", "use/release-notes/"],
    ["release.nl.md", "nl/use/release-notes/"],
    ["quality/tiers.json", "build/quality/"],
    ...adrFiles.map((f) => [`docs/adr/${f}`, `build/adr/${f.replace(/\.md$/, "")}/`]),
    ...guideSlugs.flatMap((slug) => LOCALES.map((l) => [`frontend/content/help/${l}/${slug}.md`, `${prefixOf(l)}${helpPath(slug)}`])),
  ]);

  /** A link in an ordinary Markdown document of the repository (see markdown.mjs). */
  const docLinkResolver = (sourcePath) => (href) => {
    // A document that names the published site (as SUPPORT.md does, for readers on GitHub) links to this build of it.
    if (href.startsWith(PUBLISHED_SITE)) return { href: site.url(href.slice(PUBLISHED_SITE.length)), external: false };
    if (/^https?:\/\//i.test(href)) return { href, external: true };
    if (/^mailto:/i.test(href)) return { href, external: false };
    if (href.startsWith("#")) return { href, external: false };
    if (/^[a-z][a-z0-9+.-]*:/i.test(href)) return null; // any other scheme is never a link
    const [target, fragment = ""] = href.split("#");
    const repoPath = target.startsWith("/") ? target.slice(1) : posix.normalize(posix.join(posix.dirname(sourcePath), target));
    if (repoPath.startsWith("..")) {
      problems.push(`${sourcePath}: link "${href}" leaves the repository`);
      return null;
    }
    const hash = fragment ? `#${fragment}` : "";
    const page = sourcePages.get(repoPath) ?? sourcePages.get(`${repoPath.replace(/\/$/, "")}/`);
    if (page !== undefined) return { href: `${site.url(page)}${hash}`, external: false };
    if (!exists(repoPath)) {
      problems.push(`${sourcePath}: link "${href}" points at "${repoPath}", which is not in the repository`);
      return null;
    }
    const isDirectory = statSync(join(root, repoPath)).isDirectory();
    return { href: `${site.sourceUrl(isDirectory ? `${repoPath.replace(/\/$/, "")}/` : repoPath)}${hash}`, external: true };
  };

  /** A link in a help guide: `/help/paths#rule` → the site's page for that guide in the same language. */
  const helpContext = (locale, sourcePath) => ({
    strings: strings[locale],
    unlinked: [],
    shot: (name) => {
      const file = `frontend/public/help/${locale}/${name}.png`;
      if (!exists(file)) problems.push(`${sourcePath}: screenshot "${name}" has no file ${file}`);
      shots.add(`${locale}/${name}.png`);
      return site.url(`help/${locale}/${name}.png`);
    },
    resolveHelp: (href) => {
      if (href.startsWith("site:")) return site.url(sitePath(locale, href.slice(5)));
      const ref = guidesLib.parseHelpRef(href);
      if (!ref || !guidesLib.GUIDES.some((g) => g.slug === ref.slug)) return null;
      return `${site.url(`${prefixOf(locale)}${helpPath(ref.slug)}`)}${ref.section ? `#${ref.section}` : ""}`;
    },
    sectionTitle: (href) => {
      const ref = guidesLib.parseHelpRef(href);
      const guide = ref && guides[locale][ref.slug];
      if (!guide) return null;
      if (!ref.section) return guide.title;
      for (const s of guide.sections) {
        if (s.id === ref.section) return `${guide.title} › ${s.title}`;
        for (const b of s.blocks) if (b.t === "h3" && b.id === ref.section) return `${guide.title} › ${helpMarkdown.inlineText(b.c)}`;
      }
      return guide.title;
    },
  });
  const shots = new Set();

  // ---- Pages --------------------------------------------------------------------------------------------------------------------------
  const pages = [];
  const pageByPath = new Map();
  function addPage(page) {
    if (pageByPath.has(page.path)) throw new Error(`Two pages share the address "${page.path}"`);
    pageByPath.set(page.path, page);
    pages.push(page);
    return page;
  }
  /** `use/guides/paths/` in the page's language when that page exists there, else the English page. */
  function sitePath(locale, path) {
    const [bare, hash = ""] = path.split("#");
    const localised = `${prefixOf(locale)}${bare}`;
    return `${pageByPath.has(localised) || localisedPaths.has(localised) ? localised : bare}${hash ? `#${hash}` : ""}`;
  }
  // Addresses that exist in Dutch, known before the pages are made (pages link to each other).
  const localisedPaths = new Set([
    "nl/",
    "nl/use/",
    "nl/build/",
    "nl/use/glossary/",
    "nl/use/release-notes/",
    ...guideSlugs.map((s) => `nl/${helpPath(s)}`),
  ]);
  const bilingual = (path) => ({ en: path, nl: `nl/${path}` });

  // Help guides (both languages).
  for (const locale of LOCALES)
    for (const slug of guideSlugs) {
      const guide = guides[locale][slug];
      const source = `frontend/content/help/${locale}/${slug}.md`;
      const ctx = helpContext(locale, source);
      const { html, toc } = renderGuide(guide, ctx);
      for (const href of ctx.unlinked) problems.push(`${source}: "${href}" is a page of the app, not of this site; it is shown as text`);
      addPage({
        kind: "doc",
        path: `${prefixOf(locale)}${helpPath(slug)}`,
        locale,
        section: BUILD_GUIDES.includes(slug) ? "build" : "use",
        alternates: bilingual(helpPath(slug)),
        title: guide.title,
        summary: guide.summary,
        body: html,
        toc,
        source,
        search: searchLib.indexGuide(slug, guide).map((e) => ({ anchor: e.anchor, topic: e.topic, subtopic: e.subtopic, text: e.text })),
      });
    }

  // Glossary and release notes (both languages).
  for (const locale of LOCALES) {
    const s = strings[locale];
    const terms = glossaryLib.buildGlossary(locale, terminology, dutchDefinitions, glossaryMeta.GLOSSARY_META);
    const glossarySource = locale === "nl" ? "docs/Terminology.nl.md" : "docs/Terminology.md";
    const glossaryCtx = helpContext(locale, glossarySource);
    const glossaryPage = renderGlossary(terms, glossaryLib, glossaryCtx);
    addPage({
      kind: "doc",
      path: `${prefixOf(locale)}use/glossary/`,
      locale,
      section: "use",
      alternates: bilingual("use/glossary/"),
      title: s.glossary,
      summary: "",
      body: glossaryPage.html,
      toc: [],
      source: glossarySource,
      search: terms.map((t) => ({ anchor: glossaryLib.termId(t.key), topic: t.term, subtopic: null, text: t.definition })),
    });
    const notes = releaseNotes[locale];
    const releaseSource = locale === "nl" ? "release.nl.md" : "release.md";
    const releasePage = renderReleases(notes, helpContext(locale, releaseSource));
    addPage({
      kind: "doc",
      path: `${prefixOf(locale)}use/release-notes/`,
      locale,
      section: "use",
      alternates: bilingual("use/release-notes/"),
      title: s.releaseNotes,
      summary: "",
      body: releasePage.html,
      toc: releasePage.toc,
      source: releaseSource,
      search: notes.releases.map((r) => ({
        anchor: r.anchor,
        topic: r.version,
        subtopic: null,
        text: r.groups.flatMap((g) => g.items.map(helpMarkdown.inlineText)).join(" "),
      })),
    });
  }

  // Ordinary Markdown documents (English).
  const en = strings.en;
  function addDoc(source, path, overrides = {}) {
    if (!exists(source)) {
      problems.push(`${source} is missing, so ${path} cannot be made`);
      return null;
    }
    const diagramNote = `${esc(en.diagramSource)}<a href="${esc(site.sourceUrl(source))}" rel="noopener noreferrer">${esc(en.diagramSourceLink)}</a>.`;
    const doc = renderMarkdown(read(source), { resolveLink: docLinkResolver(source), diagramNote });
    return addPage({
      kind: "doc",
      path,
      locale: "en",
      section: "build",
      alternates: { en: path },
      title: overrides.title ?? doc.title,
      summary: overrides.summary ?? en.docSummaries[path] ?? "",
      body: doc.html,
      toc: doc.headings,
      source,
      search: doc.sections.map((s) => ({ anchor: s.id, topic: s.title || (overrides.title ?? doc.title), subtopic: null, text: s.text })),
    });
  }
  for (const [source, path] of DOCS) addDoc(source, path);

  // Architecture decisions: the list is made from the records themselves, so a record cannot be missing from it.
  const adrRows = [];
  for (const file of adrFiles) {
    const source = `docs/adr/${file}`;
    const page = addDoc(source, sourcePages.get(source));
    const text = read(source);
    const status = /^- \*\*Status:\*\*\s*(.+)$/m.exec(text)?.[1]?.trim() ?? "";
    const number = file.slice(0, 4);
    const title = page.title.replace(/^\d{4}\s*[—–-]\s*/, "");
    adrRows.push({ number, title, status, path: page.path });
  }
  addPage({
    kind: "doc",
    path: "build/adr/",
    locale: "en",
    section: "build",
    alternates: { en: "build/adr/" },
    title: en.adrTitle,
    summary: en.adrSummary,
    body: `<p>${esc(en.adrIntro)}</p>
<div class="table-wrap" tabindex="0" role="group" aria-label="${esc(en.table)}"><table><thead><tr><th scope="col">${esc(en.adrNumber)}</th><th scope="col">${esc(en.adrDecision)}</th><th scope="col">${esc(en.adrStatus)}</th></tr></thead>
<tbody>
${adrRows.map((r) => `<tr><td>${esc(r.number)}</td><th scope="row"><a href="${esc(site.url(r.path))}">${esc(r.title)}</a></th><td>${esc(r.status)}</td></tr>`).join("\n")}
</tbody></table></div>\n`,
    toc: [],
    source: "docs/adr/",
    search: adrRows.map((r) => ({ anchor: "", topic: `ADR ${r.number}`, subtopic: null, text: `${r.title} ${r.status}` })),
  });

  // API reference.
  const api = renderOpenApi(JSON.parse(read("contracts/openapi.json")), en);
  addPage({
    kind: "doc",
    path: "build/api/",
    locale: "en",
    section: "build",
    alternates: { en: "build/api/" },
    title: en.apiTitle,
    summary: en.apiSummary,
    body: api.html,
    toc: api.toc,
    source: "contracts/openapi.json",
    search: api.sections.map((s) => ({ anchor: s.id, topic: s.title, subtopic: null, text: s.text })),
  });

  // Quality gates: tiers from quality/tiers.json, jobs from the CI workflow.
  addPage(qualityPage());

  // The licence text, verbatim.
  addPage({
    kind: "doc",
    path: "build/licences/agpl-3.0/",
    locale: "en",
    section: "build",
    alternates: { en: "build/licences/agpl-3.0/" },
    title: en.licenceTextTitle,
    summary: en.licenceTextSummary,
    body: `<p>${esc(en.licenceTextIntro)}</p>\n<pre class="licence" tabindex="0">${esc(read("LICENSE"))}</pre>\n`,
    toc: [],
    source: "LICENSE",
    search: [],
  });

  // Hand-written pages: home, "Use it", "Run or build it", in both languages.
  for (const locale of LOCALES) {
    const ctx = helpContext(locale, "site/content/strings.mjs");
    const rich = (text) => renderRich(helpMarkdown.parseInline(stripDecisionMarks(text)), locale, ctx);
    const p = prefixOf(locale);
    addPage({
      kind: "home",
      path: p,
      locale,
      section: "home",
      alternates: bilingual(""),
      title: homeText[locale].title,
      summary: strings[locale].description,
      body: homeBody(locale, ctx, rich),
      search: [],
    });
    addPage({
      kind: "landing",
      path: `${p}use/`,
      locale,
      section: "use",
      alternates: bilingual("use/"),
      title: useText[locale].title,
      summary: useText[locale].summary,
      body: useBody(locale, ctx, rich),
      search: [],
    });
    addPage({
      kind: "landing",
      path: `${p}build/`,
      locale,
      section: "build",
      alternates: bilingual("build/"),
      title: buildText[locale].title,
      summary: buildText[locale].summary,
      body: buildBody(locale, rich),
      search: [],
    });
  }
  addPage({
    kind: "notfound",
    path: "404.html",
    locale: "en",
    section: "home",
    alternates: undefined,
    title: en.notFoundTitle,
    summary: "",
    body: notFoundBody(),
    search: [],
  });

  /** The hand-written pages use `[text](site:path)`, which the help dialect does not know; those links are written here. */
  function renderRich(nodes, locale, ctx) {
    return nodes
      .map((n) => {
        if (n.t === "strong") return `<strong>${renderRich(n.c, locale, ctx)}</strong>`;
        if (n.t === "em") return `<em>${renderRich(n.c, locale, ctx)}</em>`;
        if (n.t !== "link" || !n.href.startsWith("site:")) return renderInline([n], ctx);
        const path = sitePath(locale, n.href.slice(5));
        const foreign = locale !== "en" && !path.startsWith(prefixOf(locale));
        return `<a${attrs({ href: site.url(path), hreflang: foreign ? "en" : undefined })}>${renderRich(n.c, locale, ctx)}</a>`;
      })
      .join("");
  }

  function homeBody(locale, ctx, rich) {
    const t = homeText[locale];
    const s = strings[locale];
    const figure = figuresOf(guides[locale][t.shot.guide]).find((f) => f.name === t.shot.name) ?? { caption: [] };
    if (!figure.caption.length)
      problems.push(
        `site/content/strings.mjs: the home page shows screenshot "${t.shot.name}", which the ${locale} guide "${t.shot.guide}" does not have`,
      );
    const cards = t.audiences
      .map(
        (a) =>
          `<li class="audience audience-${a.key}"><h2><a href="${esc(ctx.resolveHelp(a.href))}">${esc(a.title)}</a></h2><p>${esc(a.text)}</p><p class="action" aria-hidden="true">${esc(a.action)} →</p></li>`,
      )
      .join("\n");
    return `<section class="hero" aria-labelledby="hero-title">
<p class="eyebrow">${esc(s.siteName)}</p>
<h1 id="hero-title">${esc(s.tagline)}</h1>
<p class="lead">${esc(t.lead)}</p>
<ul class="audiences">
${cards}
</ul>
</section>
<figure class="shot hero-shot"><img${attrs({ src: ctx.shot(t.shot.name), alt: helpMarkdown.inlineText(figure.caption), width: 1280, height: 800 })}><figcaption>${renderInline(figure.caption, ctx)}</figcaption></figure>
<section class="band" aria-labelledby="what-title"><h2 id="what-title">${esc(t.whatTitle)}</h2>
<dl class="features">
${t.what.map(([term, text]) => `<div><dt>${esc(term)}</dt><dd>${esc(text)}</dd></div>`).join("\n")}
</dl></section>
<section class="band" aria-labelledby="know-title"><h2 id="know-title">${esc(t.knowTitle)}</h2>
<ul class="know">
${t.know.map((k) => `<li>${rich(k)}</li>`).join("\n")}
</ul></section>
<section class="band" aria-labelledby="status-title"><h2 id="status-title">${esc(t.statusTitle)}</h2>
<dl class="status">
${t.status.map(([term, text]) => `<div><dt>${esc(term)}</dt><dd>${rich(text)}</dd></div>`).join("\n")}
</dl></section>\n`;
  }

  function useBody(locale, ctx, rich) {
    const t = useText[locale];
    const all = guideSlugs.flatMap((slug) => figuresOf(guides[locale][slug]));
    const tour = t.tour
      .map((name) => {
        const figure = all.find((f) => f.name === name);
        if (!figure) {
          problems.push(`site/content/strings.mjs: the tour names screenshot "${name}", which no ${locale} guide shows`);
          return "";
        }
        return `<li><figure class="shot"><img${attrs({ src: ctx.shot(name), alt: helpMarkdown.inlineText(figure.caption), width: 1280, height: 800, loading: "lazy", decoding: "async" })}><figcaption>${renderInline(figure.caption, ctx)}</figcaption></figure></li>`;
      })
      .join("\n");
    const blocks = t.blocks
      .map(
        (b) =>
          `<section aria-labelledby="${b.id}"><h2 id="${b.id}">${esc(b.title)}</h2>\n${b.text.map((x) => `<p>${rich(x)}</p>`).join("\n")}\n<ul class="more">${b.more
            .map(([text, href]) => `<li><a href="${esc(ctx.resolveHelp(href))}">${esc(text)}</a></li>`)
            .join("")}</ul></section>`,
      )
      .join("\n");
    const card = (slug) => {
      const page = pageByPath.get(`${prefixOf(locale)}${helpPath(slug)}`);
      return `<li><a href="${esc(site.url(page.path))}">${esc(page.title)}</a>${page.summary ? `<p>${esc(page.summary)}</p>` : ""}</li>`;
    };
    const userGuides = guidesLib.GUIDES.filter((g) => g.source === "markdown" && !BUILD_GUIDES.includes(g.slug)).map((g) => g.slug);
    return `<header class="doc-head"><h1>${esc(t.title)}</h1><p class="lead">${rich(t.lead)}</p></header>
<section aria-labelledby="tour"><h2 id="tour">${esc(t.tourTitle)}</h2>
<ol class="tour">
${tour}
</ol></section>
${blocks}
<section aria-labelledby="guides"><h2 id="guides">${esc(t.guidesTitle)}</h2>
<p>${rich(t.guidesIntro)}</p>
<ul class="cards">
${userGuides.map(card).join("\n")}
</ul></section>
<section aria-labelledby="reference"><h2 id="reference">${esc(t.referenceTitle)}</h2>
<ul class="cards">
${["glossary", "releases"].map(card).join("\n")}
</ul></section>\n`;
  }

  function buildBody(locale, rich) {
    const t = buildText[locale];
    const link = (path) => {
      const page = pageByPath.get(path);
      if (!page) {
        problems.push(`site/content/strings.mjs: "${path}" is not a page of the site`);
        return "";
      }
      return `<li><a href="${esc(site.url(page.path))}"${page.locale === locale ? "" : ` hreflang="${page.locale}"`}>${esc(page.title)}</a>${page.summary ? `<p>${esc(page.summary)}</p>` : ""}</li>`;
    };
    if (locale === "nl")
      return `<header class="doc-head"><h1>${esc(t.title)}</h1><p class="lead">${rich(t.lead)}</p></header>
<p>${rich(t.language)}</p>
<section aria-labelledby="dutch"><h2 id="dutch">${esc(t.dutchTitle)}</h2>
<ul class="cards">
${BUILD_GUIDES.map((slug) => link(`nl/build/${slug}/`)).join("\n")}
</ul></section>
<section aria-labelledby="english"><h2 id="english">${esc(t.englishTitle)}</h2>
<ul class="more">
${t.english.map(([text, path]) => `<li><a href="${esc(site.url(path))}" hreflang="en">${esc(text)}</a></li>`).join("\n")}
</ul></section>\n`;
    return `<header class="doc-head"><h1>${esc(t.title)}</h1><p class="lead">${rich(t.lead)}</p></header>
<p>${rich(t.language)}</p>
${t.groups
  .map(
    (g) => `<section aria-labelledby="${g.id}"><h2 id="${g.id}">${esc(g.title)}</h2>
<p>${rich(g.text)}</p>
<ul class="cards">
${g.pages.map(link).join("\n")}
</ul>
${g.notes.map((n) => `<p class="note">${rich(n)}</p>`).join("\n")}</section>`,
  )
  .join("\n")}
<p>${rich(t.releases)}</p>\n`;
  }

  function notFoundBody() {
    // One file serves every unknown address, so it speaks both languages.
    return `<section class="hero"aria-labelledby="nf-title">
<h1 id="nf-title">${esc(strings.en.notFoundTitle)}</h1>
<p class="lead">${esc(strings.en.notFoundText)}</p>
<ul class="more"><li><a href="${esc(site.url(""))}">${esc(strings.en.home)}</a></li><li><a href="${esc(site.url("use/"))}">${esc(strings.en.use)}</a></li><li><a href="${esc(site.url("build/"))}">${esc(strings.en.build)}</a></li></ul>
<div lang="${LANG_TAG.nl}"><h2>${esc(strings.nl.notFoundTitle)}</h2>
<p class="lead">${esc(strings.nl.notFoundText)}</p>
<ul class="more"><li><a href="${esc(site.url("nl/"))}" hreflang="nl">${esc(strings.nl.home)}</a></li><li><a href="${esc(site.url("nl/use/"))}" hreflang="nl">${esc(strings.nl.use)}</a></li><li><a href="${esc(site.url("nl/build/"))}" hreflang="nl">${esc(strings.nl.build)}</a></li></ul></div>
</section>\n`;
  }

  function qualityPage() {
    const tiers = JSON.parse(read("quality/tiers.json"));
    const workflow = read(".github/workflows/ci.yml");
    // Job names: the `name:` line directly under a job id (two spaces in, at the top of `jobs:`).
    const jobs = [...workflow.slice(workflow.indexOf("\njobs:")).matchAll(/^ {2}([A-Za-z0-9_-]+):\n {4}name: (.+)$/gm)].map((m) => ({
      id: m[1],
      name: m[2].trim(),
    }));
    if (!jobs.length) problems.push(".github/workflows/ci.yml: no job names found for the quality page");
    const pct = (v) => (v === undefined ? "—" : `${v} %`);
    const wrap = (table) => `<div class="table-wrap" tabindex="0" role="group" aria-label="${esc(en.table)}">${table}</div>`;
    const body = `<p>${esc(en.qualityIntro)}</p>
<h2 id="thresholds">${esc(en.qualityThresholds)}</h2>
${wrap(`<table><thead><tr><th scope="col">${esc(en.qualityTier)}</th><th scope="col">${esc(en.qualityBranch)}</th><th scope="col">${esc(en.qualityLine)}</th><th scope="col">${esc(en.qualityMutation)}</th></tr></thead>
<tbody>
${Object.entries(tiers.thresholds)
  .map(([tier, t]) =>
    t.reportOnly
      ? `<tr><th scope="row">${esc(tier)}</th><td colspan="3">${esc(en.qualityReportOnly)}</td></tr>`
      : `<tr><th scope="row">${esc(tier)}</th><td>${pct(t.branch)}</td><td>${pct(t.line)}</td><td>${pct(t.mutation)}</td></tr>`,
  )
  .join("\n")}
</tbody></table>`)}
<h2 id="projects">${esc(en.qualityProjects)}</h2>
${wrap(`<table><thead><tr><th scope="col">${esc(en.qualityProject)}</th><th scope="col">${esc(en.qualityTier)}</th></tr></thead>
<tbody>
${Object.entries(tiers.projects)
  .map(([project, tier]) => `<tr><th scope="row"><code>${esc(project)}</code></th><td>${esc(tier)}</td></tr>`)
  .join("\n")}
</tbody></table>`)}
<h2 id="critical">${esc(en.qualityCritical)}</h2>
${wrap(`<table><thead><tr><th scope="col">${esc(en.qualityPattern)}</th><th scope="col">${esc(en.qualityWhy)}</th></tr></thead>
<tbody>
${tiers.critical.map((c) => `<tr><th scope="row"><code>${esc(c.pattern)}</code></th><td>${esc(c.why)}</td></tr>`).join("\n")}
</tbody></table>`)}
<h2 id="ci-jobs">${esc(en.qualityJobs)}</h2>
<ul>
${jobs.map((j) => `<li>${esc(j.name)} <span class="meta">(<code>${esc(j.id)}</code>)</span></li>`).join("\n")}
</ul>
<p>${esc(en.qualityLocal)}</p>\n`;
    return {
      kind: "doc",
      path: "build/quality/",
      locale: "en",
      section: "build",
      alternates: { en: "build/quality/" },
      title: en.qualityTitle,
      summary: en.qualitySummary,
      body,
      toc: [
        { depth: 2, id: "thresholds", text: en.qualityThresholds },
        { depth: 2, id: "projects", text: en.qualityProjects },
        { depth: 2, id: "critical", text: en.qualityCritical },
        { depth: 2, id: "ci-jobs", text: en.qualityJobs },
      ],
      source: "quality/tiers.json",
      search: [
        {
          anchor: "critical",
          topic: en.qualityCritical,
          subtopic: null,
          text: tiers.critical.map((c) => `${c.pattern} ${c.why}`).join(" "),
        },
      ],
    };
  }

  // ---- Section navigation --------------------------------------------------------------------------------------------------------------
  function sectionNav(page) {
    const locale = page.locale;
    const p = prefixOf(locale);
    const item = (path, title) => {
      const target = pageByPath.get(path);
      return target ? { path, title: title ?? target.title, locale: target.locale } : null;
    };
    const groups = [];
    if (page.section === "use") {
      const group = (name) =>
        guidesLib.GUIDES.filter((g) => g.group === name && !BUILD_GUIDES.includes(g.slug)).map((g) => item(`${p}${helpPath(g.slug)}`));
      groups.push({ title: "", items: [item(`${p}use/`, strings[locale].use)] });
      groups.push({ title: "", items: group("start") });
      groups.push({ title: "", items: group("functions") });
      groups.push({ title: "", items: group("reference") });
    } else if (page.section === "build") {
      const dutch = (path) => (locale === "nl" && pageByPath.has(`nl/${path}`) ? `nl/${path}` : path);
      groups.push({ title: "", items: [item(dutch("build/"), strings[locale].build)] });
      for (const g of buildText.en.groups)
        groups.push({ title: locale === "en" ? g.title : "", items: g.pages.map((path) => item(dutch(path))) });
    }
    return groups.map((g) => ({ ...g, items: g.items.filter(Boolean) })).filter((g) => g.items.length);
  }

  // ---- Assets and static files ---------------------------------------------------------------------------------------------------------
  const siteDir = join(root, "site");
  const tokens = tokensCss(TOKEN_FILES.map((f) => JSON.parse(read(`packages/design-tokens/tokens/${f}`))));
  await addAsset("site.css", `${tokens}\n${readFileSync(join(siteDir, "assets/site.css"), "utf8").replace(/\r\n/g, "\n")}`);
  await addAsset("icon.svg", read("frontend/src/app/icon.svg"));
  await addAsset("og.png", readFileSync(join(siteDir, "assets/og.png")));
  // The search scorer is the app's own (frontend/src/lib/help/search.ts), shipped as a browser module next to the site's script.
  const helpModules = ["markdown", "search"].map((name) => [name, browserModule(name)]);
  const helpVersion = await fingerprint(helpModules.map(([, code]) => code).join("\n"));
  for (const [name, code] of helpModules) files.set(`assets/help-${helpVersion}/${name}.js`, code);
  await addAsset(
    "site.js",
    readFileSync(join(siteDir, "assets/site.js"), "utf8")
      .replace(/\r\n/g, "\n")
      .replace("./help/search.js", `./help-${helpVersion}/search.js`),
  );

  // Search index per language: the pages of that language, plus (for Dutch) the English-only pages, marked as such.
  for (const locale of LOCALES) {
    const entries = [];
    for (const page of pages) {
      if (page.kind === "notfound" || !page.search?.length) continue;
      const own = page.locale === locale;
      if (!own && (page.locale !== "en" || pageByPath.has(`${prefixOf(locale)}${page.path}`))) continue;
      const guideTitle = own ? page.title : `${page.title} (${strings[locale].englishOnly})`;
      for (const e of page.search)
        entries.push({ guide: page.path, guideTitle, anchor: e.anchor, topic: e.topic, subtopic: e.subtopic, text: e.text });
    }
    await addAsset(`search-index.${locale}.json`, `${JSON.stringify(entries)}\n`);
  }

  // ---- Write the pages -----------------------------------------------------------------------------------------------------------------
  for (const page of pages)
    files.set(page.path.endsWith("/") || page.path === "" ? `${page.path}index.html` : page.path, renderPage(page, site));
  for (const shot of [...shots].sort(byCodePoint)) {
    const file = join(root, "frontend/public/help", shot);
    if (existsSync(file)) files.set(`help/${shot}`, readFileSync(file));
  }
  const listed = pages.filter((p) => p.kind !== "notfound").sort((a, b) => byCodePoint(a.path, b.path));
  files.set(
    "sitemap.xml",
    `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">\n${listed
      .map(
        (p) =>
          `<url><loc>${esc(site.absolute(p.path))}</loc>${Object.entries(p.alternates ?? {})
            .map(([l, path]) => `<xhtml:link rel="alternate" hreflang="${l}" href="${esc(site.absolute(path))}"/>`)
            .join("")}</url>`,
      )
      .join("\n")}\n</urlset>\n`,
  );
  // robots.txt is only read at the root of a host; under a project path it is harmless and ready for a custom domain.
  files.set("robots.txt", `User-agent: *\nAllow: /\n\nSitemap: ${site.absolute("sitemap.xml")}\n`);
  files.set(".nojekyll", "");
  files.set(
    "build.json",
    `${JSON.stringify({ commit: site.commit, commitDate: site.commitDate, dirty: site.dirty, base, origin, pages: listed.length }, null, 2)}\n`,
  );

  return { files, pages, problems, site };
}
