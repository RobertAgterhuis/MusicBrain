// The in-app help as static HTML: guides, glossary and release notes, from the models the app's own parser builds
// (frontend/src/lib/help; see app-help.mjs). The structure and the anchors are the ones of the app's help pages
// (frontend/src/components/help/GuideBody.tsx): a section is `<section id>` with `<h2 id="{id}-title">`, a subtopic is `<h3 id>`.
import { markdown } from "./app-help.mjs";
import { attrs, esc } from "./html.mjs";

const { inlineText, linkTarget } = markdown;

/**
 * Inline nodes of the help dialect. `resolveHelp(href)` turns an app path (`/help/paths#rule`) into a site address, or null when the site
 * has no such page; like the app, anything that is not an http(s) link, an anchor or a known path is shown as text.
 */
export function renderInline(nodes, ctx) {
  return nodes
    .map((n) => {
      switch (n.t) {
        case "text":
          return esc(n.v);
        case "strong":
          return `<strong>${renderInline(n.c, ctx)}</strong>`;
        case "em":
          return `<em>${renderInline(n.c, ctx)}</em>`;
        case "code":
          return `<code>${esc(n.v)}</code>`;
        case "link": {
          const content = renderInline(n.c, ctx);
          const kind = linkTarget(n.href);
          if (kind === "external") return `<a href="${esc(n.href)}" rel="noopener noreferrer">${content}</a>`;
          if (kind === "anchor") return `<a href="${esc(n.href)}">${content}</a>`;
          const href = kind === "internal" ? ctx.resolveHelp(n.href) : null;
          if (href) return `<a href="${esc(href)}">${content}</a>`;
          if (kind === "internal") ctx.unlinked?.push(n.href);
          return content;
        }
        default:
          throw new Error(`Help: inline "${n.t}" is not supported by the site generator`);
      }
    })
    .join("");
}

export function renderBlocks(blocks, ctx) {
  return blocks
    .map((b) => {
      switch (b.t) {
        case "p":
          return `<p>${renderInline(b.c, ctx)}</p>`;
        case "h3":
          return `<h3 id="${esc(b.id)}">${renderInline(b.c, ctx)}</h3>`;
        case "ul":
          return `<ul>\n${b.items.map((i) => `<li>${renderInline(i, ctx)}</li>`).join("\n")}\n</ul>`;
        case "ol":
          return `<ol class="steps">\n${b.items.map((i) => `<li>${renderInline(i, ctx)}</li>`).join("\n")}\n</ol>`;
        case "note":
          return `<aside class="note">${b.paragraphs.map((p) => `<p>${renderInline(p, ctx)}</p>`).join("")}</aside>`;
        case "table":
          return `<div class="table-wrap" tabindex="0" role="group" aria-label="${esc(ctx.strings.table)}"><table><thead><tr>${b.head
            .map((c) => `<th scope="col">${renderInline(c, ctx)}</th>`)
            .join("")}</tr></thead>\n<tbody>\n${b.rows
            .map((r) => `<tr>${r.map((c) => `<td>${renderInline(c, ctx)}</td>`).join("")}</tr>`)
            .join("\n")}\n</tbody></table></div>`;
        case "figure": {
          const src = ctx.shot(b.name);
          return `<figure class="shot"><img${attrs({ src, alt: inlineText(b.caption), width: 1280, height: 800, loading: "lazy", decoding: "async" })}><figcaption>${renderInline(b.caption, ctx)}</figcaption></figure>`;
        }
        case "diagram":
          // The app draws these diagrams in a React component; the site says so instead of copying them (ADR 0020, known limitations).
          return `<aside class="note diagram-note"><p>${esc(ctx.strings.diagramInApp)}</p></aside>`;
        default:
          throw new Error(`Help: block "${b.t}" is not supported by the site generator`);
      }
    })
    .join("\n");
}

/** A guide's body and its contents list (sections and their subtopics). */
export function renderGuide(guide, ctx) {
  const toc = [];
  const intro = guide.intro.length ? `<div class="intro">\n${renderBlocks(guide.intro, ctx)}\n</div>\n` : "";
  const sections = guide.sections
    .map((s) => {
      toc.push({ depth: 2, id: s.id, text: s.title });
      for (const b of s.blocks) if (b.t === "h3") toc.push({ depth: 3, id: b.id, text: inlineText(b.c) });
      return `<section id="${esc(s.id)}" aria-labelledby="${esc(s.id)}-title">\n<h2 id="${esc(s.id)}-title">${esc(s.title)}</h2>\n${renderBlocks(s.blocks, ctx)}\n</section>`;
    })
    .join("\n");
  return { html: `${intro}${sections}\n`, toc };
}

/** The figures of a guide in reading order: `{ name, caption }` (the tour on the "Use it" page is made of them). */
export function figuresOf(guide) {
  const out = [];
  const walk = (blocks) => {
    for (const b of blocks) if (b.t === "figure") out.push({ name: b.name, caption: b.caption });
  };
  walk(guide.intro);
  for (const s of guide.sections) walk(s.blocks);
  return out;
}

/** The glossary: a letter index and one `<dl>` per letter; every term keeps the anchor id it has in the app (`term-…`). */
export function renderGlossary(terms, lookup, ctx) {
  const { letterOf, termId } = lookup;
  const byKey = new Map(terms.map((t) => [t.key, t]));
  const letters = [...new Set(terms.map((t) => letterOf(t.term)))];
  const letterId = (l) => `letter-${l === "#" ? "other" : l}`;
  const index = `<nav class="letters" aria-label="${esc(ctx.strings.letters)}"><ul>${letters
    .map((l) => `<li><a href="#${letterId(l)}">${esc(l)}</a></li>`)
    .join("")}</ul></nav>`;
  const toc = [];
  const groups = letters
    .map((l) => {
      toc.push({ depth: 2, id: letterId(l), text: l });
      const items = terms
        .filter((t) => letterOf(t.term) === l)
        .map((t) => {
          const explained = ctx.resolveHelp(t.explainedIn);
          const where = ctx.sectionTitle(t.explainedIn);
          const related = t.related
            .map((k) => byKey.get(k))
            .filter(Boolean)
            .map((r) => `<a href="#${termId(r.key)}">${esc(r.term)}</a>`)
            .join(", ");
          return `<div class="term" id="${termId(t.key)}"><dt>${esc(t.term)}</dt><dd><p>${renderInline(markdown.parseInline(t.definition), ctx)}</p>${
            explained && where ? `<p class="meta">${esc(ctx.strings.explainedIn)} <a href="${esc(explained)}">${esc(where)}</a></p>` : ""
          }${related ? `<p class="meta">${esc(ctx.strings.seeAlso)} ${related}</p>` : ""}</dd></div>`;
        })
        .join("\n");
      return `<section aria-labelledby="${letterId(l)}"><h2 id="${letterId(l)}">${esc(l)}</h2>\n<dl>\n${items}\n</dl></section>`;
    })
    .join("\n");
  return { html: `${index}\n${groups}\n`, toc };
}

/** The release notes: the overview table, then every release with its date, summary and groups. */
export function renderReleases(notes, ctx) {
  const toc = [{ depth: 2, id: "all-releases", text: ctx.strings.allReleases }];
  const table = `<section aria-labelledby="all-releases"><h2 id="all-releases">${esc(ctx.strings.allReleases)}</h2>
<div class="table-wrap" tabindex="0" role="group" aria-label="${esc(ctx.strings.table)}"><table><thead><tr><th scope="col">${esc(ctx.strings.version)}</th><th scope="col">${esc(ctx.strings.date)}</th><th scope="col">${esc(ctx.strings.highlights)}</th></tr></thead>
<tbody>
${notes.table
  .map((row) => {
    const release = notes.releases.find((r) => r.version === row.version);
    const version = release ? `<a href="#${esc(release.anchor)}">${esc(row.version)}</a>` : esc(row.version);
    return `<tr><th scope="row">${version}</th><td>${esc(row.date)}</td><td>${renderInline(row.highlights, ctx)}</td></tr>`;
  })
  .join("\n")}
</tbody></table></div></section>`;
  const releases = notes.releases
    .map((r) => {
      toc.push({ depth: 2, id: r.anchor, text: r.version });
      const groups = r.groups
        .map(
          (g) =>
            `<h3>${esc(ctx.strings.releaseGroups[g.kind])}</h3>\n<ul>\n${g.items.map((i) => `<li>${renderInline(i, ctx)}</li>`).join("\n")}\n</ul>`,
        )
        .join("\n");
      return `<section id="${esc(r.anchor)}" aria-labelledby="${esc(r.anchor)}-title"><h2 id="${esc(r.anchor)}-title">${esc(r.version)}</h2>
<p class="meta">${esc(r.date)}</p>
<p>${renderInline(r.summary, ctx)}</p>
${groups}</section>`;
    })
    .join("\n");
  return { html: `<p class="lead">${renderInline(notes.intro, ctx)}</p>\n${table}\n${releases}\n`, toc };
}
