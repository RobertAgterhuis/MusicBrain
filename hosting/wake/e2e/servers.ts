import { readFileSync } from "node:fs";
import { createServer, type Server } from "node:http";
import type { AddressInfo } from "node:net";
import path from "node:path";

const SITE = path.resolve(__dirname, "..");
const APP_PLACEHOLDER = "https://app.example.invalid";
const SIGN_IN_PLACEHOLDER = "https://id.example.invalid";
const TYPES: Record<string, string> = {
  ".html": "text/html; charset=utf-8",
  ".css": "text/css; charset=utf-8",
  ".js": "text/javascript; charset=utf-8",
  ".mjs": "text/javascript; charset=utf-8",
  ".svg": "image/svg+xml",
};

export interface Running {
  origin: string;
  requests: string[];
  close(): Promise<void>;
}

function listen(server: Server, requests: string[]): Promise<Running> {
  return new Promise((resolve) => {
    server.listen(0, "127.0.0.1", () => {
      const { port } = server.address() as AddressInfo;
      resolve({
        origin: `http://127.0.0.1:${port}`,
        requests,
        close: () =>
          new Promise<void>((done) => {
            server.closeAllConnections();
            server.close(() => done());
          }),
      });
    });
  });
}

/**
 * A stand-in for the app behind a scale-to-zero ingress: the first request "wakes" it, and it answers 503 until `readyAfterMs`
 * later (never, for Infinity). `allowOrigin` is the CORS answer the real ingress gives for the front page's origin.
 */
export function startFakeApp(options: { readyAfterMs: number; allowOrigin: () => string }): Promise<Running> {
  let wokenAt = 0;
  const requests: string[] = [];
  const server = createServer((request, response) => {
    requests.push(request.url ?? "");
    if (wokenAt === 0) wokenAt = Date.now();
    const awake = Date.now() - wokenAt >= options.readyAfterMs;
    response.setHeader("Access-Control-Allow-Origin", options.allowOrigin());
    response.setHeader("Cache-Control", "no-store");
    response.setHeader("Content-Type", "text/html; charset=utf-8");
    if (!awake) {
      response.statusCode = 503;
      response.setHeader("Retry-After", "5");
      response.end("<!doctype html><title>starting</title><p>Sonstellation is starting</p>");
      return;
    }
    response.end(
      `<!doctype html><html lang="en"><title>Fake app</title><h1>Fake app</h1><p id="url">${encodeURI(request.url ?? "")}</p></html>`,
    );
  });
  return listen(server, requests);
}

/** A stand-in for the sign-in service: answers anything once it is "up", drops the connection before that. */
export function startFakeSignIn(options: { readyAfterMs: number }): Promise<Running> {
  let wokenAt = 0;
  const requests: string[] = [];
  const server = createServer((request, response) => {
    requests.push(request.url ?? "");
    if (wokenAt === 0) wokenAt = Date.now();
    if (Date.now() - wokenAt < options.readyAfterMs) {
      request.socket.destroy();
      return;
    }
    response.setHeader("Content-Type", "application/json");
    response.end("{}");
  });
  return listen(server, requests);
}

/**
 * Serves hosting/wake the way Azure Static Web Apps does with staticwebapp.config.json: its global headers on every answer, the
 * navigation fallback to index.html, and — in place of the owner's edit before upload — the two placeholder origins replaced by
 * the stand-ins' addresses in config.js, the policy and index.html.
 */
export function startStaticSite(options: {
  appOrigin: string;
  signInOrigin: string;
  settings?: Record<string, unknown>;
}): Promise<Running> {
  const site = JSON.parse(readFileSync(path.join(SITE, "staticwebapp.config.json"), "utf8")) as {
    navigationFallback: { rewrite: string; exclude: string[] };
    globalHeaders: Record<string, string>;
  };
  const fill = (text: string) => text.replaceAll(APP_PLACEHOLDER, options.appOrigin).replaceAll(SIGN_IN_PLACEHOLDER, options.signInOrigin);
  const requests: string[] = [];
  const server = createServer((request, response) => {
    const url = new URL(request.url ?? "/", "http://site.invalid");
    requests.push(url.pathname);
    for (const [name, value] of Object.entries(site.globalHeaders)) response.setHeader(name, fill(value));
    const file = site.navigationFallback.exclude.includes(url.pathname) ? url.pathname : site.navigationFallback.rewrite;
    let body = fill(readFileSync(path.join(SITE, file), "utf8"));
    if (file === "/config.js" && options.settings !== undefined) {
      const settings = { appOrigin: options.appOrigin, signInOrigin: options.signInOrigin, ...options.settings };
      body = `window.SONSTELLATION_WAKE = ${JSON.stringify(settings)};`;
    }
    response.setHeader("Content-Type", TYPES[path.extname(file)] ?? "application/octet-stream");
    response.end(body);
  });
  return listen(server, requests);
}
