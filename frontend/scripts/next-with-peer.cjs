// `npm run dev` and `npm start` (and Playwright's web server): runs the Next.js CLI with the same peer stamp as the production image
// (scripts/peer-server.cjs). Without it a route handler cannot tell who connected, so nothing is vouched for: the per-client rate limit falls
// back to one shared partition and the first-run setup (D-52) answers nobody — `next dev` listens on every interface, so "the API sees
// loopback" proves nothing about the browser (ADR 0018 "Review of 4.2", C-M2).
"use strict";
/* eslint-disable @typescript-eslint/no-require-imports -- a CommonJS launcher: it must patch node:http before Next.js loads. */

const crypto = require("node:crypto");
const path = require("node:path");
const { installPeerStamp } = require("./peer-server.cjs");

/**
 * Gives this process and its children the token and the preload, and points argv at the Next.js CLI. Returns the token.
 * NODE_OPTIONS takes the path in double quotes with forward slashes (a backslash would be read as an escape).
 */
function prepareNext(env, argv, scriptsDir, nextBin) {
  const token = env.SONSTELLATION_PEER_TOKEN || crypto.randomBytes(32).toString("base64url");
  env.SONSTELLATION_PEER_TOKEN = token;
  const preload = `${scriptsDir.replace(/\\/g, "/")}/peer-preload.cjs`;
  env.NODE_OPTIONS = `${env.NODE_OPTIONS ?? ""} --require "${preload}"`.trim();
  argv.splice(1, 1, nextBin);
  return { token };
}

module.exports = { prepareNext };

if (require.main === module) {
  const nextBin = require.resolve("next/dist/bin/next");
  const { token } = prepareNext(process.env, process.argv, path.resolve(__dirname), nextBin);
  installPeerStamp(token);
  require(nextBin);
}
