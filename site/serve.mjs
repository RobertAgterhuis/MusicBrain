// A small static server for looking at the built site and for the browser tests: serves site/dist under the base path, as GitHub Pages
// does (directory → index.html, unknown address → 404.html with status 404). Loopback only. Not used in production.
//
//   node serve.mjs                         http://127.0.0.1:43117/sonstellation/
//   node serve.mjs --base / --port 43118 --dir dist-root
import { createReadStream, existsSync, statSync } from "node:fs";
import { createServer } from "node:http";
import { dirname, extname, join, normalize, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
function flag(name, fallback) {
  const i = process.argv.indexOf(`--${name}`);
  return i > 0 && process.argv[i + 1] !== undefined ? process.argv[i + 1] : fallback;
}
const trimmed = flag("base", "/sonstellation/").replace(/^\/+|\/+$/g, "");
const base = trimmed ? `/${trimmed}/` : "/";
const port = Number(flag("port", "43117"));
const dir = resolve(here, flag("dir", "dist"));

const TYPES = {
  ".html": "text/html; charset=utf-8",
  ".css": "text/css; charset=utf-8",
  ".js": "text/javascript; charset=utf-8",
  ".json": "application/json; charset=utf-8",
  ".xml": "application/xml; charset=utf-8",
  ".txt": "text/plain; charset=utf-8",
  ".svg": "image/svg+xml",
  ".png": "image/png",
};

function send(response, status, file) {
  response.writeHead(status, { "Content-Type": TYPES[extname(file)] ?? "application/octet-stream", "Cache-Control": "no-store" });
  createReadStream(file).pipe(response);
}

createServer((request, response) => {
  const path = decodeURIComponent(new URL(request.url, "http://localhost").pathname);
  const notFound = () => send(response, 404, join(dir, "404.html"));
  if (path === base.slice(0, -1)) {
    response.writeHead(301, { Location: base });
    return response.end();
  }
  if (!path.startsWith(base)) return notFound();
  const file = normalize(join(dir, path.slice(base.length)));
  if (file !== dir && !file.startsWith(dir + sep)) return notFound();
  if (existsSync(file) && statSync(file).isDirectory()) {
    if (!path.endsWith("/")) {
      response.writeHead(301, { Location: `${path}/` });
      return response.end();
    }
    const index = join(file, "index.html");
    return existsSync(index) ? send(response, 200, index) : notFound();
  }
  return existsSync(file) ? send(response, 200, file) : notFound();
}).listen(port, "127.0.0.1", () => console.log(`Serving ${dir} at http://127.0.0.1:${port}${base}`));
