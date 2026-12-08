// The frame of every page: head (language, alternates, Open Graph, content security policy), header with the audience split, section
// navigation, contents of the page, footer with the build stamp. No inline styles or scripts anywhere: the policy forbids them.
import { LANG_TAG, OG_LOCALE, strings } from "../content/strings.mjs";
import { attrs, esc } from "./html.mjs";

/**
 * As strict as a `<meta>` policy can be on GitHub Pages: everything from this site only, nothing inline, no forms, no plug-ins.
 * `frame-ancestors` and `sandbox` cannot be set from a `<meta>` tag; Pages offers no response headers (ADR 0020, known limitations).
 */
export const CSP =
  "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'none'";

const LOGO = `<svg class="logo-mark" viewBox="0 0 24 24" width="22" height="22" aria-hidden="true" focusable="false"><path fill="currentColor" d="M12 0c.6 6.4 5 11 12 12-7 1-11.4 5.6-12 12-.6-6.4-5-11-12-12 7-1 11.4-5.6 12-12Z"/></svg>`;

function tocHtml(toc, label) {
  const items = toc.filter((t) => t.depth === 2 || t.depth === 3);
  if (items.length < 2) return "";
  return `<nav class="toc" aria-label="${esc(label)}"><h2 class="eyebrow">${esc(label)}</h2><ul>${items
    .map((t) => `<li class="d${t.depth}"><a href="#${esc(t.id)}">${esc(t.text)}</a></li>`)
    .join("")}</ul></nav>`;
}

function sectionNavHtml(groups, page, site, s) {
  if (!groups.length) return "";
  const list = groups
    .map((g) => {
      const items = g.items
        .map((i) => {
          const current = i.path === page.path;
          const foreign = i.locale && i.locale !== page.locale ? ` <span class="lang-note">(${esc(s.englishOnly)})</span>` : "";
          return `<li><a${attrs({ href: site.url(i.path), "aria-current": current ? "page" : undefined, hreflang: i.locale !== page.locale ? i.locale : undefined })}>${esc(i.title)}</a>${foreign}</li>`;
        })
        .join("");
      return g.title ? `<li class="group"><span class="eyebrow">${esc(g.title)}</span><ul>${items}</ul></li>` : items;
    })
    .join("");
  return `<details class="sidenav"><summary>${esc(s.navSection)}</summary><nav aria-label="${esc(s.navSection)}"><ul>${list}</ul></nav></details>`;
}

/** The whole HTML document of a page. */
export function renderPage(page, site) {
  const s = strings[page.locale];
  const prefix = page.locale === "en" ? "" : `${page.locale}/`;
  const title = page.kind === "home" ? page.title : `${page.title} — ${s.siteName}`;
  const canonical = site.absolute(page.path);
  const alternates = Object.entries(page.alternates ?? {})
    .map(([locale, path]) => `<link rel="alternate" hreflang="${locale}" href="${esc(site.absolute(path))}">`)
    .concat(
      page.alternates?.en !== undefined
        ? [`<link rel="alternate" hreflang="x-default" href="${esc(site.absolute(page.alternates.en))}">`]
        : [],
    )
    .join("\n");
  const other = page.locale === "en" ? "nl" : "en";
  const otherPath = page.alternates?.[other];
  const langLinks = ["en", "nl"]
    .map((locale) => {
      if (locale === page.locale)
        return `<li><span aria-current="true" lang="${LANG_TAG[locale]}">${esc(s.languageNames[locale])}</span></li>`;
      const href = site.url(otherPath ?? (locale === "en" ? "" : "nl/"));
      const missing = otherPath === undefined ? ` title="${esc(s.otherLanguageMissing)}"` : "";
      return `<li><a href="${esc(href)}" hreflang="${locale}" lang="${LANG_TAG[locale]}"${missing}>${esc(s.languageNames[locale])}</a></li>`;
    })
    .join("");
  const nav = [
    ["use", `${prefix}use/`, s.use],
    ["build", `${prefix}build/`, s.build],
    ["releases", `${prefix}use/release-notes/`, s.releaseNotes],
  ]
    .map(
      ([key, path, text]) =>
        `<li><a${attrs({ href: site.url(path), "aria-current": page.path === path ? "page" : page.section === key ? "true" : undefined })}>${esc(text)}</a></li>`,
    )
    .join("");
  const sectionNav = page.kind === "home" || page.kind === "notfound" ? "" : sectionNavHtml(site.sectionNav(page), page, site, s);
  const toc = page.kind === "doc" ? tocHtml(page.toc ?? [], s.navPage) : "";
  const source = page.source
    ? `<p class="source">${esc(s.generatedFrom)} <a href="${esc(site.sourceUrl(page.source))}" rel="noopener noreferrer" title="${esc(s.viewSource)}"><code>${esc(page.source)}</code></a></p>`
    : "";
  const main =
    page.kind === "doc"
      ? `<article class="doc"><header class="doc-head"><h1>${esc(page.title)}</h1>${page.summary ? `<p class="summary">${esc(page.summary)}</p>` : ""}</header>\n${page.body}\n${source}</article>`
      : page.body;
  const stamp = `${esc(s.footerBuilt)} <a href="${esc(`${site.repoUrl}/commit/${site.commit}`)}" rel="noopener noreferrer"><code>${esc(site.commit.slice(0, 7))}</code></a> ${esc(s.footerOf)} <time datetime="${esc(site.commitDate)}">${esc(site.formatDate(site.commitDate, page.locale))}</time>${site.dirty ? ` (${esc(s.footerLocal)})` : ""}`;

  return `<!doctype html>
<html lang="${LANG_TAG[page.locale]}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="${CSP}">
<meta name="referrer" content="no-referrer">
<meta name="color-scheme" content="dark">
<title>${esc(title)}</title>
<meta name="description" content="${esc(page.summary || s.description)}">
${page.kind === "notfound" ? `<meta name="robots" content="noindex">` : `<link rel="canonical" href="${esc(canonical)}">`}
${alternates}
<meta property="og:type" content="website">
<meta property="og:site_name" content="${esc(s.siteName)}">
<meta property="og:title" content="${esc(title)}">
<meta property="og:description" content="${esc(page.summary || s.description)}">
<meta property="og:url" content="${esc(canonical)}">
<meta property="og:locale" content="${OG_LOCALE[page.locale]}">
<meta property="og:image" content="${esc(site.absolute(site.asset("og.png", false)))}">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
<meta property="og:image:alt" content="${esc(s.tagline)}">
<meta name="twitter:card" content="summary_large_image">
<link rel="icon" href="${esc(site.url(site.asset("icon.svg")))}" type="image/svg+xml">
<link rel="stylesheet" href="${esc(site.url(site.asset("site.css")))}">
<script type="module" src="${esc(site.url(site.asset("site.js")))}"></script>
</head>
<body class="kind-${page.kind}" data-base="${esc(site.base)}" data-locale="${page.locale}" data-index="${esc(site.url(site.asset(`search-index.${page.locale}.json`)))}">
<a class="skip" href="#main">${esc(s.skip)}</a>
<header class="site-header">
<div class="bar">
<a class="logo" href="${esc(site.url(prefix))}">${LOGO}<span>${esc(s.siteName)}</span></a>
<nav class="main-nav" aria-label="${esc(s.navMain)}"><ul>${nav}</ul></nav>
<form class="search" role="search" hidden><label class="visually-hidden" for="site-search">${esc(s.searchLabel)}</label><input id="site-search" type="search" autocomplete="off" spellcheck="false" maxlength="200" placeholder="${esc(s.searchPlaceholder)}" aria-controls="search-results" data-none="${esc(s.searchNone)}" data-count="${esc(s.searchCount)}" data-one="${esc(s.searchOne)}" data-loading="${esc(s.searchLoading)}" data-failed="${esc(s.searchFailed)}"></form>
<nav class="lang" aria-label="${esc(s.language)}"><ul>${langLinks}</ul></nav>
<a class="repo" href="${esc(site.repoUrl)}" rel="noopener noreferrer">${esc(s.source)}</a>
</div>
<div id="search-results" class="search-results" hidden><p class="status" role="status"></p><ol></ol><button type="button" class="close">${esc(s.searchClose)}</button></div>
</header>
<div class="page${sectionNav ? " with-nav" : ""}${toc ? " with-toc" : ""}">
${sectionNav}
<main id="main" tabindex="-1">
${main}
</main>
${toc}
</div>
<footer class="site-footer">
<p>${esc(s.footerLicence)} <a href="${esc(site.url("build/licences/"))}"${page.locale === "en" ? "" : ' hreflang="en"'}>${esc(s.footerLicenceLink)}</a></p>
<p>${stamp}. ${esc(s.footerNoTracking)}</p>
</footer>
</body>
</html>
`;
}
