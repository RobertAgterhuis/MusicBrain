// Fixture server for the setup journey (setup.spec.ts; ADR 0018 "Slice 4.2"): serves the packed fixtures under the paths the worker asks
// for when Worker__FixtureOrigin points here (only accepted with SONSTELLATION_ENVIRONMENT=Testing):
//   /musicbrainz/<path>                      static files (LATEST, SHA256SUMS, archives), like data.metabrainz.org
//   /discogs/?prefix=data/<year>/             a listing with the releases dump, like data.discogs.com
//   /discogs/?download=data/<year>/<name>     the file itself
// HEAD answers the length (the probe and the download read it), and a single byte range is honoured (resumed downloads). Nothing else.
import { createReadStream, statSync } from "node:fs";
import { createServer } from "node:http";
import { join, normalize } from "node:path";

const root = process.argv[2] ?? "/out";
const port = Number(process.env.PORT ?? 8080);

function file(relative) {
  const path = normalize(join(root, relative));
  if (!path.startsWith(normalize(root))) return null;
  try {
    const stat = statSync(path);
    return stat.isFile() ? { path, size: stat.size } : null;
  } catch {
    return null;
  }
}

function send(request, response, found) {
  if (!found) {
    response.writeHead(404).end();
    return;
  }
  const range = /^bytes=(\d+)-$/.exec(request.headers.range ?? "");
  const start = range ? Number(range[1]) : 0;
  if (start >= found.size && found.size > 0) {
    response.writeHead(416, { "Content-Range": `bytes */${found.size}` }).end();
    return;
  }
  const headers = { "Content-Length": String(found.size - start), "Accept-Ranges": "bytes", "Content-Type": "application/octet-stream" };
  if (range) headers["Content-Range"] = `bytes ${start}-${found.size - 1}/${found.size}`;
  response.writeHead(range ? 206 : 200, headers);
  if (request.method === "HEAD") response.end();
  else createReadStream(found.path, { start }).pipe(response);
}

createServer((request, response) => {
  const url = new URL(request.url ?? "/", "http://fixtures");
  if (request.method !== "GET" && request.method !== "HEAD") return void response.writeHead(405).end();
  if (url.pathname.startsWith("/musicbrainz/"))
    return send(request, response, file(join("musicbrainz", url.pathname.slice("/musicbrainz/".length))));
  if (url.pathname === "/discogs/") {
    const prefix = url.searchParams.get("prefix");
    if (prefix !== null) {
      const year = /^data\/(\d{4})\/$/.exec(prefix)?.[1];
      const dump = file("discogs/discogs_20261201_releases.xml.gz");
      // Like the real listing: the month's checksum file next to its dump (the resolver skips a month without one, slice 4.3).
      const body =
        year === "2026" && dump && file("discogs/discogs_20261201_CHECKSUM.txt")
          ? `<a href="?download=data%2F2026%2Fdiscogs_20261201_CHECKSUM.txt">discogs_20261201_CHECKSUM.txt</a>\n` +
            `<a href="?download=data%2F2026%2Fdiscogs_20261201_releases.xml.gz">discogs_20261201_releases.xml.gz</a>`
          : "<p>No files</p>";
      response.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Content-Length": String(Buffer.byteLength(body)) });
      return void response.end(request.method === "HEAD" ? undefined : body);
    }
    const key = /^data\/2026\/(discogs_\d{8}_[A-Za-z]+\.(?:xml\.gz|txt))$/.exec(url.searchParams.get("download") ?? "")?.[1];
    return send(request, response, key ? file(join("discogs", key)) : null);
  }
  response.writeHead(404).end();
}).listen(port, () => console.log(`fixture server on ${port}, serving ${root}`));
