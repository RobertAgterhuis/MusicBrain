// Preloaded (NODE_OPTIONS --require) into every Node process that scripts/next-with-peer.cjs starts: next dev serves from a child process,
// which must stamp requests with the same token as its parent set (see scripts/peer-server.cjs).
"use strict";
/* eslint-disable @typescript-eslint/no-require-imports -- a CommonJS preload script. */

const token = process.env.SONSTELLATION_PEER_TOKEN;
if (token) require("./peer-server.cjs").installPeerStamp(token);
