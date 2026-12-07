// Production entry point of the web image (frontend/Dockerfile): starts Next.js's standalone server.js, stamping every request with the TCP
// peer it came from (header x-sonstellation-peer: "<token> <address>"), so route handlers — which cannot see the socket — know the client
// address when no reverse proxy sits in front (SONSTELLATION_TRUSTED_PROXY_HOPS=0; NFR-05 rate limits, D-52 setup only from this computer).
// Any copy the caller sent is removed first, and the token is random per process: a forged stamp never counts (src/lib/client-ip.ts).
"use strict";
/* eslint-disable @typescript-eslint/no-require-imports -- a CommonJS entry point: it must patch node:http before server.js loads. */

const crypto = require("node:crypto");
const http = require("node:http");
const path = require("node:path");

const PEER_HEADER = "x-sonstellation-peer";

/** Replaces whatever the caller sent under PEER_HEADER with this process's stamp of the socket's peer address. */
function stampPeer(request, token) {
  delete request.headers[PEER_HEADER];
  for (let i = request.rawHeaders.length - 2; i >= 0; i -= 2) {
    if (String(request.rawHeaders[i]).toLowerCase() === PEER_HEADER) request.rawHeaders.splice(i, 2);
  }
  const address = request.socket && request.socket.remoteAddress;
  if (typeof address === "string" && address.length > 0) {
    request.headers[PEER_HEADER] = `${token} ${address}`;
    request.rawHeaders.push(PEER_HEADER, request.headers[PEER_HEADER]);
  }
}

/** Makes every HTTP server created from now on stamp its requests before any other listener sees them. */
function installPeerStamp(token, httpModule = http) {
  const createServer = httpModule.createServer;
  httpModule.createServer = function createStampingServer(...args) {
    const server = createServer.apply(this, args);
    server.prependListener("request", (request) => stampPeer(request, token));
    return server;
  };
}

module.exports = { PEER_HEADER, stampPeer, installPeerStamp };

if (require.main === module) {
  const token = crypto.randomBytes(32).toString("base64url");
  process.env.SONSTELLATION_PEER_TOKEN = token;
  installPeerStamp(token);
  require(path.join(__dirname, "server.js"));
}
