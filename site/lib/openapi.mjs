// The API contract (contracts/openapi.json, OpenAPI 3.1, generated from the .NET endpoints — ADR 0010) as one static reference page:
// operations grouped by tag, then every schema. No viewer library: the page must work without scripts and under the site's CSP.
import { esc } from "./html.mjs";

const METHODS = ["get", "put", "post", "patch", "delete", "head", "options"];
const byCodePoint = (a, b) => (a < b ? -1 : a > b ? 1 : 0);

export const schemaId = (name) => `schema-${name}`;
export const tagId = (name) => `tag-${name.toLowerCase().replace(/[^a-z0-9]+/g, "-")}`;
export const operationId = (op, method, path) => `op-${op.operationId ?? `${method}-${path}`.replace(/[^A-Za-z0-9]+/g, "-")}`;

/** A schema as a short type, with links to named schemas: `array of ArtistSummaryDto`, `string (uuid) | null`. */
export function typeHtml(schema) {
  if (!schema || typeof schema !== "object") return "any";
  if (schema.$ref) {
    const name = schema.$ref.replace("#/components/schemas/", "");
    return `<a href="#${esc(schemaId(name))}">${esc(name)}</a>`;
  }
  for (const key of ["oneOf", "anyOf", "allOf"])
    if (Array.isArray(schema[key])) return schema[key].map(typeHtml).join(key === "allOf" ? " &amp; " : " | ");
  if (Array.isArray(schema.enum)) return schema.enum.map((v) => `<code>${esc(JSON.stringify(v))}</code>`).join(" | ");
  const types = Array.isArray(schema.type) ? schema.type : schema.type ? [schema.type] : [];
  if (!types.length) return schema.properties ? "object" : "any";
  return types
    .map((t) => {
      if (t === "array") return `array of ${typeHtml(schema.items)}`;
      if (t === "object" && schema.additionalProperties && typeof schema.additionalProperties === "object")
        return `map of ${typeHtml(schema.additionalProperties)}`;
      return t !== "null" && schema.format ? `${esc(t)} (${esc(schema.format)})` : esc(t);
    })
    .join(" | ");
}

function contentHtml(content) {
  const entries = Object.entries(content ?? {});
  if (!entries.length) return "";
  return entries.map(([type, media]) => `<code>${esc(type)}</code>: ${typeHtml(media.schema)}`).join("<br>");
}

function table(strings, head, rows) {
  return `<div class="table-wrap" tabindex="0" role="group" aria-label="${esc(strings.table)}"><table><thead><tr>${head
    .map((h) => `<th scope="col">${esc(h)}</th>`)
    .join(
      "",
    )}</tr></thead>\n<tbody>\n${rows.map((r) => `<tr>${r.map((c) => `<td>${c}</td>`).join("")}</tr>`).join("\n")}\n</tbody></table></div>`;
}

/** Every operation of the document: `{ tag, method, path, op }`, in the order of the document's paths. */
export function operations(doc) {
  const out = [];
  for (const [path, item] of Object.entries(doc.paths ?? {}))
    for (const method of METHODS) {
      const op = item[method];
      if (!op) continue;
      const shared = item.parameters ?? [];
      out.push({ tag: op.tags?.[0] ?? "Other", method, path, op: { ...op, parameters: [...shared, ...(op.parameters ?? [])] } });
    }
  return out;
}

/** The page body, its contents list and one search section per operation and schema. */
export function renderOpenApi(doc, strings) {
  const all = operations(doc);
  const tags = [...new Set([...(doc.tags ?? []).map((t) => t.name), ...all.map((o) => o.tag)])].filter((t) => all.some((o) => o.tag === t));
  const toc = [];
  const sections = [];
  // The contract's own description is not shown: it describes the state of the API when the contract was first written.
  let html = `<dl class="facts"><div><dt>${esc(strings.apiVersion)}</dt><dd>${esc(doc.info?.version ?? "")}</dd></div><div><dt>OpenAPI</dt><dd>${esc(doc.openapi ?? "")}</dd></div><div><dt>${esc(strings.apiOperations)}</dt><dd>${all.length}</dd></div><div><dt>${esc(strings.apiSchemas)}</dt><dd>${Object.keys(doc.components?.schemas ?? {}).length}</dd></div></dl>\n`;

  for (const tag of tags) {
    toc.push({ depth: 2, id: tagId(tag), text: tag });
    html += `<section aria-labelledby="${esc(tagId(tag))}"><h2 id="${esc(tagId(tag))}">${esc(tag)}</h2>\n`;
    for (const { method, path, op } of all.filter((o) => o.tag === tag)) {
      const id = operationId(op, method, path);
      sections.push({
        id,
        title: `${method.toUpperCase()} ${path}`,
        text: `${op.summary ?? ""} ${op.description ?? ""} ${op.operationId ?? ""}`,
      });
      html += `<article class="op" aria-labelledby="${esc(id)}"><h3 id="${esc(id)}"><span class="method method-${method}">${method.toUpperCase()}</span> <code>${esc(path)}</code></h3>\n`;
      if (op.summary) html += `<p>${esc(op.summary)}</p>\n`;
      if (op.description) html += `<p>${esc(op.description)}</p>\n`;
      if (op.parameters.length)
        html += `<h4>${esc(strings.apiParameters)}</h4>\n${table(
          strings,
          [strings.apiName, strings.apiIn, strings.apiType, strings.apiRequired, strings.apiDescription],
          op.parameters.map((p) => [
            `<code>${esc(p.name)}</code>`,
            esc(p.in),
            typeHtml(p.schema),
            p.required ? esc(strings.yes) : "",
            esc(p.description ?? ""),
          ]),
        )}\n`;
      if (op.requestBody)
        html += `<h4>${esc(strings.apiRequestBody)}</h4>\n<p>${contentHtml(op.requestBody.content)}${op.requestBody.required ? ` — ${esc(strings.apiRequiredBody)}` : ""}</p>\n`;
      html += `<h4>${esc(strings.apiResponses)}</h4>\n${table(
        strings,
        [strings.apiStatus, strings.apiDescription, strings.apiBody],
        Object.entries(op.responses ?? {}).map(([status, r]) => [
          `<code>${esc(status)}</code>`,
          esc(r.description ?? ""),
          contentHtml(r.content),
        ]),
      )}\n</article>\n`;
    }
    html += `</section>\n`;
  }

  const schemas = Object.entries(doc.components?.schemas ?? {}).sort((a, b) => byCodePoint(a[0], b[0]));
  if (schemas.length) {
    toc.push({ depth: 2, id: "schemas", text: strings.apiSchemas });
    html += `<section aria-labelledby="schemas"><h2 id="schemas">${esc(strings.apiSchemas)}</h2>\n`;
    for (const [name, schema] of schemas) {
      const id = schemaId(name);
      sections.push({ id, title: name, text: `${schema.description ?? ""} ${Object.keys(schema.properties ?? {}).join(" ")}` });
      html += `<article class="schema" aria-labelledby="${esc(id)}"><h3 id="${esc(id)}"><code>${esc(name)}</code></h3>\n`;
      if (schema.description) html += `<p>${esc(schema.description)}</p>\n`;
      const properties = Object.entries(schema.properties ?? {});
      if (properties.length) {
        const required = new Set(schema.required ?? []);
        html += `${table(
          strings,
          [strings.apiProperty, strings.apiType, strings.apiRequired, strings.apiDescription],
          properties.map(([prop, s]) => [
            `<code>${esc(prop)}</code>`,
            typeHtml(s),
            required.has(prop) ? esc(strings.yes) : "",
            esc(s.description ?? ""),
          ]),
        )}\n`;
      } else html += `<p>${esc(strings.apiType)}: ${typeHtml(schema)}</p>\n`;
      html += `</article>\n`;
    }
    html += `</section>\n`;
  }
  return { html, toc, sections };
}
