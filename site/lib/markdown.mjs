// Ordinary Markdown documents (docs/install.md, the ADRs, CONTRIBUTING.md …) to HTML. `marked` reads the Markdown into tokens; the HTML is
// written here, so that nothing from a source file passes through unescaped, every heading gets the anchor GitHub gives it, every link
// goes through the site's link resolver, and the page works under the site's content security policy (no inline styles or scripts).
import { marked } from "marked";
import { attrs, createSlugger, esc } from "./html.mjs";

/** Escapes text but keeps an entity the author wrote (`&amp;`, `&#39;`) as it is. */
function escText(text) {
  return text
    .replace(/&(?!#?\w+;)/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

/** The plain text of inline tokens (headings, search index). */
export function plainText(tokens) {
  let out = "";
  for (const t of tokens ?? []) {
    if (t.type === "br") out += " ";
    else if (t.type === "html") continue;
    else if (t.tokens) out += plainText(t.tokens);
    else out += t.text ?? "";
  }
  return out
    .replace(/&amp;/g, "&")
    .replace(/&lt;/g, "<")
    .replace(/&gt;/g, ">")
    .replace(/&quot;/g, '"')
    .replace(/&#39;/g, "'");
}

/**
 * Renders one document.
 *
 * `resolveLink(href)` decides what a link becomes: `{ href, external }`, or null when the target cannot be linked (the text is kept).
 * `diagramNote` is the sentence shown above a fenced `mermaid` block, which is printed as its source (the site loads no diagram library).
 * Returns the title (the first `# heading`, taken out of the body), the HTML, the headings and one search section per `## heading`.
 */
export function renderMarkdown(source, { resolveLink, diagramNote = "" } = {}) {
  const tokens = marked.lexer(source.replace(/\r\n/g, "\n"), { gfm: true });
  const slug = createSlugger();
  const headings = [];
  const sections = [];
  let title = "";
  // Text before the first `## heading` belongs to a section without an anchor: the top of the page.
  let section = { id: "", title: "", text: "" };
  sections.push(section);
  const note = (text) => {
    if (text) section.text = section.text ? `${section.text} ${text}` : text;
  };

  const inline = (list) => (list ?? []).map(inlineToken).join("");
  function inlineToken(t) {
    switch (t.type) {
      case "text":
        return t.tokens ? inline(t.tokens) : escText(t.text);
      case "escape":
        return escText(t.text);
      case "strong":
        return `<strong>${inline(t.tokens)}</strong>`;
      case "em":
        return `<em>${inline(t.tokens)}</em>`;
      case "del":
        return `<del>${inline(t.tokens)}</del>`;
      case "codespan":
        return `<code>${esc(t.text)}</code>`;
      case "br":
        return "<br>";
      case "link": {
        const target = resolveLink ? resolveLink(t.href) : { href: t.href, external: /^https?:/i.test(t.href) };
        if (!target) return inline(t.tokens);
        return `<a${attrs({ href: target.href, rel: target.external ? "noopener noreferrer" : undefined })}>${inline(t.tokens)}</a>`;
      }
      case "image":
        // No source document embeds an image; if one ever does, its description is shown instead of loading a file the site may not hold.
        return esc(t.text);
      case "html":
        return /^<!--/.test(t.text) ? "" : escText(t.text);
      default:
        throw new Error(`Markdown: inline "${t.type}" is not supported by the site generator`);
    }
  }

  const blocks = (list) => (list ?? []).map(block).join("");
  function block(t) {
    switch (t.type) {
      case "space":
        return "";
      case "heading": {
        const text = plainText(t.tokens);
        const id = slug(text);
        if (t.depth === 1 && !title) {
          title = text;
          return "";
        }
        const depth = Math.max(2, t.depth);
        headings.push({ depth, id, text });
        if (depth === 2) {
          section = { id, title: text, text: "" };
          sections.push(section);
        } else note(text);
        return `<h${depth} id="${esc(id)}">${inline(t.tokens)}<a class="anchor" href="#${esc(id)}" aria-label="${esc(`Link to “${text}”`)}">#</a></h${depth}>\n`;
      }
      case "paragraph":
        note(plainText(t.tokens));
        return `<p>${inline(t.tokens)}</p>\n`;
      case "text":
        note(plainText(t.tokens ?? [t]));
        return t.tokens ? inline(t.tokens) : escText(t.text);
      case "list": {
        const tag = t.ordered ? "ol" : "ul";
        const start = t.ordered && t.start !== 1 && t.start !== "" ? t.start : undefined;
        const items = t.items
          .map((item) => {
            const body = item.tokens.filter((x) => x.type !== "checkbox");
            const box = item.task ? `<span class="task">${item.checked ? "☑" : "☐"}</span> ` : "";
            return `<li>${box}${blocks(body).trim()}</li>`;
          })
          .join("\n");
        return `<${tag}${attrs({ start })}>\n${items}\n</${tag}>\n`;
      }
      case "code": {
        note(t.text);
        // A code block scrolls sideways when a line is long, so the keyboard must be able to reach it.
        const code = `<pre tabindex="0"><code${attrs({ class: t.lang ? `language-${t.lang.replace(/[^A-Za-z0-9_-]/g, "")}` : undefined })}>${esc(t.text)}</code></pre>\n`;
        if (t.lang === "mermaid") return `<figure class="diagram-source"><figcaption>${diagramNote}</figcaption>${code}</figure>\n`;
        return code;
      }
      case "blockquote":
        return `<blockquote>\n${blocks(t.tokens)}</blockquote>\n`;
      case "table": {
        const align = (a) => (a === "right" ? "ta-right" : a === "center" ? "ta-center" : undefined);
        const head = t.header.map((c) => `<th${attrs({ scope: "col", class: align(c.align) })}>${inline(c.tokens)}</th>`).join("");
        const rows = t.rows
          .map((r) => `<tr>${r.map((c) => `<td${attrs({ class: align(c.align) })}>${inline(c.tokens)}</td>`).join("")}</tr>`)
          .join("\n");
        note([t.header, ...t.rows].map((r) => r.map((c) => plainText(c.tokens)).join(" ")).join(" "));
        // A table without header texts (install.md's "What you need") is a list of name and value: the first column names the row.
        const headless = t.header.every((c) => !plainText(c.tokens).trim());
        const body = headless
          ? t.rows
              .map(
                (r) =>
                  `<tr>${r.map((c, i) => (i === 0 ? `<th scope="row">${inline(c.tokens)}</th>` : `<td>${inline(c.tokens)}</td>`)).join("")}</tr>`,
              )
              .join("\n")
          : rows;
        return `<div class="table-wrap" tabindex="0" role="group" aria-label="Table"><table>${headless ? "" : `<thead><tr>${head}</tr></thead>`}\n<tbody>\n${body}\n</tbody></table></div>\n`;
      }
      case "hr":
        return "<hr>\n";
      case "html":
        return /^<!--/.test(t.text.trim()) ? "" : `<p>${escText(t.text)}</p>\n`;
      default:
        throw new Error(`Markdown: block "${t.type}" is not supported by the site generator`);
    }
  }

  const html = blocks(tokens);
  return { title, html, headings, sections };
}
