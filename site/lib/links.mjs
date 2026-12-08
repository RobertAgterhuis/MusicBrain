// The link check of the build: every link, image, stylesheet and script of every generated page must lead to a file of the site, and
// every `#anchor` to an id on the page it points at. Other websites are not fetched (a build must not depend on the network); a link
// that is neither inside the base path, nor http(s), nor mailto is an error, so a stray relative link cannot slip through.

const decode = (value) =>
  value
    .replace(/&amp;/g, "&")
    .replace(/&lt;/g, "<")
    .replace(/&gt;/g, ">")
    .replace(/&quot;/g, '"')
    .replace(/&#39;/g, "'");

/** The ids of an HTML document. */
export function idsOf(html) {
  return new Set([...html.matchAll(/\sid="([^"]*)"/g)].map((m) => decode(m[1])));
}

/** Every `href` and `src` of an HTML document, in order: `{ attribute, value }`. */
export function referencesOf(html) {
  return [...html.matchAll(/\s(href|src)="([^"]*)"/g)].map((m) => ({ attribute: m[1], value: decode(m[2]) }));
}

/** The output file an address inside the site names: `use/` → `use/index.html`. */
export function fileOf(path) {
  return path === "" || path.endsWith("/") ? `${path}index.html` : path;
}

/**
 * Checks every HTML file of `files` (output path → content). Returns the problems as sentences; an empty list means the site is whole.
 * `origin` is the site's own origin: an absolute link to it (canonical, alternates, Open Graph) is checked like a local one.
 */
export function checkLinks(files, base, origin = "") {
  const problems = [];
  const ids = new Map();
  const idsFor = (file) => {
    if (!ids.has(file)) ids.set(file, idsOf(String(files.get(file))));
    return ids.get(file);
  };
  for (const [file, content] of files) {
    if (!file.endsWith(".html")) continue;
    for (const { attribute, value } of referencesOf(String(content))) {
      let target = value;
      if (origin && target.startsWith(`${origin}${base}`)) target = target.slice(origin.length);
      if (/^https?:\/\//i.test(target) || /^mailto:/i.test(target)) continue;
      if (target.startsWith("#")) {
        if (target.length > 1 && !idsFor(file).has(target.slice(1)))
          problems.push(`${file}: ${attribute}="${value}" names an anchor that is not on the page`);
        continue;
      }
      if (!target.startsWith(base)) {
        problems.push(`${file}: ${attribute}="${value}" is not inside the site's base path ${base}`);
        continue;
      }
      const [pathAndQuery, fragment] = target.slice(base.length).split("#");
      const path = pathAndQuery.split("?")[0];
      const targetFile = fileOf(path);
      if (!files.has(targetFile)) {
        problems.push(`${file}: ${attribute}="${value}" leads to ${targetFile}, which the site does not have`);
        continue;
      }
      if (fragment && targetFile.endsWith(".html") && !idsFor(targetFile).has(fragment))
        problems.push(`${file}: ${attribute}="${value}" names the anchor "${fragment}", which ${targetFile} does not have`);
    }
  }
  return problems;
}
