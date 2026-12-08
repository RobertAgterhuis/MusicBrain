// Production entry point of the web image (frontend/Dockerfile): starts Next.js's standalone server.js, stamping every request with the TCP
// peer it came from (header x-sonstellation-peer: "<token> <address>"), so route handlers — which cannot see the socket — know the client
// address when no reverse proxy sits in front (SONSTELLATION_TRUSTED_PROXY_HOPS=0; NFR-05 rate limits, D-52 setup only from this computer).
// Any copy the caller sent is removed first, and the token is random per process: a forged stamp never counts (src/lib/client-ip.ts).
// A request that arrives with a header a proxy, tunnel or CDN adds is marked as well (x-sonstellation-forwarded: "<token>"; rule
// setup-access-v3): Next.js adds x-forwarded-* headers of its own before a route handler runs, so only here can the two be told apart.
// next dev and next start get the same stamp through scripts/next-with-peer.cjs.
"use strict";
/* eslint-disable @typescript-eslint/no-require-imports -- a CommonJS entry point: it must patch node:http before server.js loads. */

const crypto = require("node:crypto");
const http = require("node:http");
const path = require("node:path");

const PEER_HEADER = "x-sonstellation-peer";
const FORWARDED_MARK_HEADER = "x-sonstellation-forwarded";
/** The same list as FORWARDING_HEADERS in src/lib/setup-access.ts and SetupAccess.ForwardingHeaders in the API (a test compares them). */
const FORWARDING_HEADERS = [
  "x-forwarded-for",
  "forwarded",
  "x-forwarded-host",
  "x-forwarded-proto",
  "x-real-ip",
  "via",
  "cf-connecting-ip",
  "true-client-ip",
];
const INSTALLED = Symbol.for("sonstellation.peer-stamp");

function removeHeader(request, name) {
  delete request.headers[name];
  for (let i = request.rawHeaders.length - 2; i >= 0; i -= 2) {
    if (String(request.rawHeaders[i]).toLowerCase() === name) request.rawHeaders.splice(i, 2);
  }
}

function setHeader(request, name, value) {
  request.headers[name] = value;
  request.rawHeaders.push(name, value);
}

/**
 * Replaces whatever the caller sent under PEER_HEADER with this process's stamp of the socket's peer address, and under
 * FORWARDED_MARK_HEADER with this process's mark when the request carries a forwarding header.
 */
function stampPeer(request, token) {
  removeHeader(request, PEER_HEADER);
  removeHeader(request, FORWARDED_MARK_HEADER);
  const address = request.socket && request.socket.remoteAddress;
  if (typeof address === "string" && address.length > 0) setHeader(request, PEER_HEADER, `${token} ${address}`);
  if (FORWARDING_HEADERS.some((name) => request.headers[name] !== undefined)) setHeader(request, FORWARDED_MARK_HEADER, token);
}

/** Makes every HTTP server created from now on stamp its requests before any other listener sees them. Once per http module. */
function installPeerStamp(token, httpModule = http) {
  if (httpModule[INSTALLED]) return;
  const createServer = httpModule.createServer;
  httpModule.createServer = function createStampingServer(...args) {
    const server = createServer.apply(this, args);
    server.prependListener("request", (request) => stampPeer(request, token));
    return server;
  };
  httpModule[INSTALLED] = true;
}

module.exports = { PEER_HEADER, FORWARDED_MARK_HEADER, FORWARDING_HEADERS, stampPeer, installPeerStamp };

if (require.main === module) {
  const token = crypto.randomBytes(32).toString("base64url");
  process.env.SONSTELLATION_PEER_TOKEN = token;
  installPeerStamp(token);
  require(path.join(__dirname, "server.js"));
}
